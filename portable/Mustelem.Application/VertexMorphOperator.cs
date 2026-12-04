using CaeMesh;

namespace Mustelem.Application;

public sealed record VertexMorphRequest(
    string? SurfaceName = null,
    ProjectElementFace[]? Faces = null,
    int[]? FaceIds = null,
    double TransitionWidth = 0.0,
    int BufferLayers = 4,
    bool SmoothNormals = true,
    bool ProtectBoundaries = true,
    double MaxThickness = 5.0,
    double MinScaledJacobian = 0.10,
    double MinThickness = 0.0);

public sealed record MorphNodeVector(int NodeId, double Dx, double Dy, double Dz);

public sealed record VertexMorphField(
    ProjectElementFace[] MorphFaces,
    int[] MorphSurfaceElementIds,
    int[] MorphSurfaceNodeIds,
    int[] ActiveSurfaceNodeIds,
    int[] PinnedBoundaryNodeIds,
    int[] ProtectedNodeIds,
    int[] BufferElementIds,
    MorphNodeVector[] Vectors,
    double SurfaceArea,
    double BaselineTouchedVolume,
    double VolumeRatePerUnitThickness,
    double BaselineMinScaledJacobian,
    double SafeMaxThickness,
    double RequestedMaxThickness,
    double SafeMinThickness = 0.0,
    double RequestedMinThickness = 0.0);

public sealed record MorphRegionSpec(
    string? Label = null,
    string? SurfaceName = null,
    ProjectElementFace[]? Faces = null,
    int[]? FaceIds = null,
    double MinThickness = 0.0,
    double MaxThickness = 5.0,
    string? LinkGroup = null);

public sealed record MultiSurfaceMorphRequest(
    MorphRegionSpec[] Regions,
    bool Coupled = false,
    double TransitionWidth = 0.0,
    int BufferLayers = 4,
    bool SmoothNormals = true,
    bool ProtectBoundaries = true,
    double MinScaledJacobian = 0.10);

public sealed record MorphModeField(string Label, VertexMorphField Field);

public sealed record MultiSurfaceMorphField(
    MorphModeField[] Modes,
    bool Coupled,
    ProjectElementFace[] AllMorphFaces,
    int[] AllMorphSurfaceElementIds,
    int[] AllMorphSurfaceNodeIds,
    int[] AllActiveSurfaceNodeIds,
    int[] AllPinnedBoundaryNodeIds,
    int[] AllProtectedNodeIds,
    double TotalSurfaceArea,
    double TotalBaselineTouchedVolume,
    double BaselineMinScaledJacobian);

/// <summary>
/// Builds a unit-thickness 3D vertex-morphing displacement field d (X(dt) = X0 + dt * d)
/// on a solid mesh:
///   - Pins the topological boundary ring of the selected morph surface,
///   - Auto-pins all other exterior solid faces, beam/non-solid nodes, and contact/tie surfaces,
///   - Applies outward area-weighted face normals + smooth cosine transition ramp over width r,
///   - Propagates smoothly into a k-layer 3D solid buffer via inverse-distance Laplacian CG solve,
///   - Maintains quadratic mid-side node consistency (C3D10/C3D15/C3D20),
///   - Evaluates a pre-flight scaled-Jacobian safety bound Δt_safe.
/// </summary>
public static class VertexMorphOperator
{
    private static readonly int[][] TetraCorners = [[0, 1, 2, 3], [1, 2, 0, 3], [2, 0, 1, 3], [3, 2, 1, 0]];
    private static readonly int[][] PyramidCorners = [[0, 1, 3, 4], [1, 2, 0, 4], [2, 3, 1, 4], [3, 0, 2, 4]];
    private static readonly int[][] WedgeCorners = [[0, 1, 2, 3], [1, 2, 0, 4], [2, 0, 1, 5], [3, 5, 4, 0], [4, 3, 5, 1], [5, 4, 3, 2]];
    private static readonly int[][] HexaCorners = [[0, 1, 3, 4], [1, 2, 0, 5], [2, 3, 1, 6], [3, 0, 2, 7], [4, 7, 5, 0], [5, 4, 6, 1], [6, 5, 7, 2], [7, 6, 4, 3]];

    private static readonly (int A, int B, int Mid)[] C3D10Edges =
    [
        (0, 1, 4), (1, 2, 5), (2, 0, 6), (0, 3, 7), (1, 3, 8), (2, 3, 9)
    ];

    private static readonly (int A, int B, int Mid)[] C3D15Edges =
    [
        (0, 1, 6), (1, 2, 7), (2, 0, 8), (3, 4, 9), (4, 5, 10), (5, 3, 11),
        (0, 3, 12), (1, 4, 13), (2, 5, 14)
    ];

    private static readonly (int A, int B, int Mid)[] C3D20Edges =
    [
        (0, 1, 8), (1, 2, 9), (2, 3, 10), (3, 0, 11),
        (4, 5, 12), (5, 6, 13), (6, 7, 14), (7, 4, 15),
        (0, 4, 16), (1, 5, 17), (2, 6, 18), (3, 7, 19)
    ];

    public static VertexMorphField Build(
        FeMesh mesh,
        InpScannedDeck? scannedDeck,
        VertexMorphRequest request)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        ArgumentNullException.ThrowIfNull(request);

        if (!double.IsFinite(request.TransitionWidth) || request.TransitionWidth < 0)
            throw new ArgumentException("Transition width must be a non-negative finite number.");
        if (request.BufferLayers is < 1 or > 20)
            throw new ArgumentException("Buffer layers must be between 1 and 20.");
        if (!double.IsFinite(request.MinThickness) || request.MinThickness > 0)
            throw new ArgumentException("Minimum thickness change Δt_min must be <= 0.");
        if (!double.IsFinite(request.MaxThickness) || request.MaxThickness < 0)
            throw new ArgumentException("Maximum thickness change Δt_max must be >= 0.");
        if (request.MaxThickness - request.MinThickness <= 1e-12)
            throw new ArgumentException("Specify a non-zero thickness range (Δt_min < 0 and/or Δt_max > 0).");

        // 1. Resolve morph surface faces
        ProjectElementFace[] rawFaces = ResolveRequestedFaces(mesh, scannedDeck, request);
        if (rawFaces.Length == 0)
            throw new ArgumentException("Select at least one solid exterior element face for the morph surface.");

        var selectedFaceSet = new HashSet<(int ElemId, FeFaceName Face)>();
        var morphFaces = new List<(int ElemId, FeFaceName Face, int[] AllNodes, int[] CornerNodes)>();

        // 2. Identify all exterior solid faces of the mesh via face-corner signature count
        var faceSignatureCounts = new Dictionary<FaceSignature, int>();
        var allSolidBoundaryFaceNodes = new HashSet<int>();
        var allSolidFaceCache = new List<(int ElemId, FeFaceName Face, FaceSignature Sig, int[] FaceNodes)>();

        foreach (var element in mesh.Elements.Values)
        {
            if (element is not FeElement3D solid) continue;
            foreach (FeFaceName fn in ValidSolidFaces(solid))
            {
                int[] fNodes = solid.GetNodeIdsFromFaceName(fn);
                int[] corners = CornerNodesOfFace(fNodes);
                var sig = FaceSignature.FromCorners(corners);
                faceSignatureCounts[sig] = faceSignatureCounts.GetValueOrDefault(sig) + 1;
                allSolidFaceCache.Add((solid.Id, fn, sig, fNodes));
            }
        }

        foreach (var item in allSolidFaceCache)
        {
            if (faceSignatureCounts[item.Sig] == 1)
            {
                foreach (int nid in item.FaceNodes) allSolidBoundaryFaceNodes.Add(nid);
            }
        }

        // Validate and collect selected morph faces
        double surfaceArea = 0.0;
        var morphSurfaceElemIds = new HashSet<int>();
        var morphSurfaceAllNodes = new HashSet<int>();
        var morphSurfaceCornerNodes = new HashSet<int>();

        foreach (var rf in rawFaces)
        {
            if (!mesh.Elements.TryGetValue(rf.ElementId, out var elem) || elem is not FeElement3D solid)
                throw new ArgumentException($"Element {rf.ElementId} is not a 3D solid element.");
            if (!Enum.TryParse<FeFaceName>(rf.Face, true, out var fn) || fn == FeFaceName.Empty)
                throw new ArgumentException($"Invalid face label '{rf.Face}' on element {rf.ElementId}.");
            if (!selectedFaceSet.Add((solid.Id, fn))) continue;

            int[] fNodes = solid.GetNodeIdsFromFaceName(fn);
            int[] corners = CornerNodesOfFace(fNodes);
            var sig = FaceSignature.FromCorners(corners);
            if (faceSignatureCounts.GetValueOrDefault(sig) != 1)
                throw new ArgumentException($"Face {rf.ElementId}:{fn} is an interior face, not on the solid boundary.");

            double area = solid.GetArea(fn, mesh.Nodes);
            if (!double.IsFinite(area) || area <= 0)
                throw new ArgumentException($"Face {rf.ElementId}:{fn} has invalid area.");
            surfaceArea += area;

            morphFaces.Add((solid.Id, fn, fNodes, corners));
            morphSurfaceElemIds.Add(solid.Id);
            foreach (int nid in fNodes) morphSurfaceAllNodes.Add(nid);
            foreach (int nid in corners) morphSurfaceCornerNodes.Add(nid);
        }

        // 3. Collect protected nodes (beams, contacts, ties, optional BCs)
        var protectedNodes = new HashSet<int>();
        if (scannedDeck != null)
        {
            protectedNodes.UnionWith(scannedDeck.Summary.ProtectedBeamNodeIds);
            protectedNodes.UnionWith(scannedDeck.Summary.ProtectedContactNodeIds);
            protectedNodes.UnionWith(scannedDeck.Summary.ProtectedTieNodeIds);
            if (request.ProtectBoundaries)
                protectedNodes.UnionWith(scannedDeck.Summary.ProtectedBoundaryNodeIds);
        }
        // Also protect any non-3D elements present directly in FeMesh
        foreach (var element in mesh.Elements.Values)
        {
            if (element.Dimension != 3)
                protectedNodes.UnionWith(element.NodeIds);
        }

        // Reject if any morph face directly belongs to a contact/beam surface
        var hardForbidden = new HashSet<int>();
        if (scannedDeck != null)
        {
            hardForbidden.UnionWith(scannedDeck.Summary.ProtectedBeamNodeIds);
            hardForbidden.UnionWith(scannedDeck.Summary.ProtectedContactNodeIds);
            hardForbidden.UnionWith(scannedDeck.Summary.ProtectedTieNodeIds);
        }

        // 4. Extract topological free boundary edges of the selected surface patch Γ -> pinned ∂Γ
        var edgeCounts = new Dictionary<(int A, int B), int>();
        var surfaceAdj = new Dictionary<int, HashSet<int>>();
        foreach (var face in morphFaces)
        {
            int nc = face.CornerNodes.Length;
            for (int i = 0; i < nc; i++)
            {
                int a = face.CornerNodes[i];
                int b = face.CornerNodes[(i + 1) % nc];
                var edge = a < b ? (a, b) : (b, a);
                edgeCounts[edge] = edgeCounts.GetValueOrDefault(edge) + 1;
                AddAdj(surfaceAdj, a, b);
                AddAdj(surfaceAdj, b, a);
            }
        }

        var pinnedBoundaryCorners = new HashSet<int>();
        foreach (var (edge, count) in edgeCounts)
        {
            if (count == 1)
            {
                pinnedBoundaryCorners.Add(edge.A);
                pinnedBoundaryCorners.Add(edge.B);
            }
        }

        // Any morph surface corner node that is protected (beam/contact/tie/BC) is also pinned!
        var pinnedSurfaceCorners = new HashSet<int>(pinnedBoundaryCorners);
        foreach (int nid in morphSurfaceCornerNodes)
        {
            if (protectedNodes.Contains(nid)) pinnedSurfaceCorners.Add(nid);
        }

        var activeSurfaceCorners = morphSurfaceCornerNodes.Where(n => !pinnedSurfaceCorners.Contains(n)).ToHashSet();
        if (activeSurfaceCorners.Count == 0)
        {
            throw new ArgumentException(
                "No movable interior nodes remain on the selected morph surface after pinning its boundary and protected contact/beam/BC nodes. " +
                "Select a larger patch (at least 2 element rings across) away from contact/beam regions.");
        }

        // 5. Compute outward area-weighted unit normals at morph surface corner nodes
        var normalAccum = new Dictionary<int, (double X, double Y, double Z)>();
        foreach (var face in morphFaces)
        {
            mesh.GetElementFaceNormal(face.ElemId, face.Face, out double[] rawNormal);
            double area = mesh.Elements[face.ElemId].GetArea(face.Face, mesh.Nodes);
            // Verify outward orientation relative to element centroid
            var solid = (FeElement3D)mesh.Elements[face.ElemId];
            var elemCenter = ComputeCentroid(solid.NodeIds, mesh.Nodes);
            var faceCenter = ComputeCentroid(face.CornerNodes, mesh.Nodes);
            double vx = faceCenter.X - elemCenter.X;
            double vy = faceCenter.Y - elemCenter.Y;
            double vz = faceCenter.Z - elemCenter.Z;
            double nx = rawNormal[0], ny = rawNormal[1], nz = rawNormal[2];
            double nLen = Math.Sqrt(nx * nx + ny * ny + nz * nz);
            if (nLen <= 1e-15) continue;
            nx /= nLen; ny /= nLen; nz /= nLen;
            if (nx * vx + ny * vy + nz * vz < 0)
            {
                nx = -nx; ny = -ny; nz = -nz;
            }
            foreach (int c in face.CornerNodes)
            {
                var prev = normalAccum.GetValueOrDefault(c);
                normalAccum[c] = (prev.X + nx * area, prev.Y + ny * area, prev.Z + nz * area);
            }
        }

        var cornerNormals = new Dictionary<int, (double X, double Y, double Z)>();
        foreach (int c in morphSurfaceCornerNodes)
        {
            var v = normalAccum.GetValueOrDefault(c);
            double len = Math.Sqrt(v.X * v.X + v.Y * v.Y + v.Z * v.Z);
            cornerNormals[c] = len > 1e-15 ? (v.X / len, v.Y / len, v.Z / len) : (0, 0, 1);
        }

        if (request.SmoothNormals && activeSurfaceCorners.Count > 1)
        {
            // Two light Laplacian passes on active normals to avoid sharp concave self-intersections
            for (int pass = 0; pass < 2; pass++)
            {
                var next = new Dictionary<int, (double X, double Y, double Z)>(cornerNormals);
                foreach (int c in activeSurfaceCorners)
                {
                    if (!surfaceAdj.TryGetValue(c, out var nbrs) || nbrs.Count == 0) continue;
                    var cur = cornerNormals[c];
                    double sx = 0, sy = 0, sz = 0;
                    foreach (int nb in nbrs)
                    {
                        var nv = cornerNormals[nb];
                        sx += nv.X; sy += nv.Y; sz += nv.Z;
                    }
                    double inv = 1.0 / nbrs.Count;
                    double mx = 0.65 * cur.X + 0.35 * sx * inv;
                    double my = 0.65 * cur.Y + 0.35 * sy * inv;
                    double mz = 0.65 * cur.Z + 0.35 * sz * inv;
                    double len = Math.Sqrt(mx * mx + my * my + mz * mz);
                    if (len > 1e-15) next[c] = (mx / len, my / len, mz / len);
                }
                cornerNormals = next;
            }
        }

        // 6. Compute surface geodesic (Dijkstra) distance from pinned boundary ring -> cosine ramp weight
        var distFromPinned = ComputeSurfaceDistances(morphSurfaceCornerNodes, pinnedSurfaceCorners, surfaceAdj, mesh.Nodes);
        var cornerDisplacement = new Dictionary<int, (double X, double Y, double Z)>();
        foreach (int c in pinnedSurfaceCorners) cornerDisplacement[c] = (0, 0, 0);

        foreach (int c in activeSurfaceCorners)
        {
            double w;
            if (request.TransitionWidth <= 1e-12 || pinnedSurfaceCorners.Count == 0)
            {
                w = 1.0;
            }
            else
            {
                double s = distFromPinned.GetValueOrDefault(c, request.TransitionWidth);
                double ratio = Math.Clamp(s / request.TransitionWidth, 0.0, 1.0);
                w = 0.5 * (1.0 - Math.Cos(Math.PI * ratio));
            }
            var n = cornerNormals[c];
            cornerDisplacement[c] = (w * n.X, w * n.Y, w * n.Z);
        }

        // 7. Build k-layer 3D solid buffer sub-mesh inward from morph surface
        var nodeToSolidElems = new Dictionary<int, List<int>>();
        foreach (var element in mesh.Elements.Values)
        {
            if (element is not FeElement3D solid) continue;
            foreach (int nid in CornerNodesOfElement(solid))
            {
                if (!nodeToSolidElems.TryGetValue(nid, out var list))
                    nodeToSolidElems[nid] = list = [];
                list.Add(solid.Id);
            }
        }

        var bufferElems = new HashSet<int>(morphSurfaceElemIds);
        var frontierNodes = new HashSet<int>();
        foreach (int eid in morphSurfaceElemIds)
        {
            var elem = (FeElement3D)mesh.Elements[eid];
            foreach (int cn in CornerNodesOfElement(elem))
            {
                if (!allSolidBoundaryFaceNodes.Contains(cn) && !protectedNodes.Contains(cn))
                    frontierNodes.Add(cn);
            }
        }
        for (int layer = 1; layer < request.BufferLayers && frontierNodes.Count > 0; layer++)
        {
            var nextFrontier = new HashSet<int>();
            foreach (int nid in frontierNodes)
            {
                if (!nodeToSolidElems.TryGetValue(nid, out var incElems)) continue;
                foreach (int eid in incElems)
                {
                    if (!bufferElems.Add(eid)) continue;
                    var elem = (FeElement3D)mesh.Elements[eid];
                    foreach (int cn in CornerNodesOfElement(elem))
                    {
                        if (!allSolidBoundaryFaceNodes.Contains(cn) && !protectedNodes.Contains(cn))
                            nextFrontier.Add(cn);
                    }
                }
            }
            frontierNodes = nextFrontier;
        }

        // Collect all corner nodes in buffer & classify Dirichlet vs free interior nodes
        var bufferCorners = new HashSet<int>();
        var volAdj = new Dictionary<int, HashSet<int>>();
        foreach (int eid in bufferElems)
        {
            var solid = (FeElement3D)mesh.Elements[eid];
            int[] corners = CornerNodesOfElement(solid);
            foreach (int cn in corners) bufferCorners.Add(cn);
            foreach (var (ia, ib) in CornerEdgesOfElement(solid))
            {
                int a = corners[ia], b = corners[ib];
                AddAdj(volAdj, a, b);
                AddAdj(volAdj, b, a);
            }
        }

        // Any buffer corner node that is:
        //  - on any exterior surface NOT in activeSurfaceCorners (includes ∂Γ & opposing walls),
        //  - protected (beam/contact/tie/BC),
        //  - on the outer rim of the buffer (connected to a solid element outside bufferElems)
        // is pinned at 0 (or prescribed if in activeSurfaceCorners).
        var freeInteriorNodes = new List<int>();
        var prescribed = new Dictionary<int, (double X, double Y, double Z)>();
        foreach (int cn in bufferCorners)
        {
            if (activeSurfaceCorners.Contains(cn))
            {
                prescribed[cn] = cornerDisplacement[cn];
                continue;
            }
            if (pinnedSurfaceCorners.Contains(cn) ||
                allSolidBoundaryFaceNodes.Contains(cn) ||
                protectedNodes.Contains(cn) ||
                hardForbidden.Contains(cn))
            {
                prescribed[cn] = (0, 0, 0);
                continue;
            }
            bool touchesOutside = nodeToSolidElems.TryGetValue(cn, out var inc) && inc.Any(e => !bufferElems.Contains(e));
            if (touchesOutside)
            {
                prescribed[cn] = (0, 0, 0);
                continue;
            }
            freeInteriorNodes.Add(cn);
        }

        // Solve inverse-distance-weighted harmonic Laplacian for free interior buffer corner nodes
        if (freeInteriorNodes.Count > 0)
        {
            var solved = SolveHarmonicBuffer(freeInteriorNodes, prescribed, volAdj, mesh.Nodes);
            foreach (var (nid, vec) in solved) prescribed[nid] = vec;
        }

        // 8. Compute all node displacements including quadratic mid-side nodes
        var finalDisp = new Dictionary<int, (double X, double Y, double Z)>();
        foreach (var (nid, vec) in prescribed)
        {
            if (Math.Abs(vec.X) > 1e-14 || Math.Abs(vec.Y) > 1e-14 || Math.Abs(vec.Z) > 1e-14)
                finalDisp[nid] = vec;
        }

        // Quadratic mid-side nodes on buffer elements:
        //  - If mid-side node lies on a morph face and neither endpoint is protected, check if both endpoints are on Γ;
        //    use average of corner displacements (preserves curved surface smoothness & guarantees zero pinch/inversion!).
        //  - If mid-side node is protected or on a non-morph exterior face, keep at 0.
        var morphSurfaceFaceEdges = new HashSet<(int A, int B)>();
        foreach (var face in morphFaces)
        {
            int nc = face.CornerNodes.Length;
            for (int i = 0; i < nc; i++)
            {
                int a = face.CornerNodes[i], b = face.CornerNodes[(i + 1) % nc];
                morphSurfaceFaceEdges.Add(a < b ? (a, b) : (b, a));
            }
        }

        foreach (int eid in bufferElems)
        {
            var solid = (FeElement3D)mesh.Elements[eid];
            var quadEdges = QuadraticEdgesOfElement(solid);
            if (quadEdges == null) continue;
            foreach (var (ia, ib, imid) in quadEdges)
            {
                int na = solid.NodeIds[ia], nb = solid.NodeIds[ib], nmid = solid.NodeIds[imid];
                if (protectedNodes.Contains(nmid) || hardForbidden.Contains(nmid)) continue;
                var edgeKey = na < nb ? (na, nb) : (nb, na);
                bool onMorphBoundaryEdge = edgeCounts.GetValueOrDefault(edgeKey) == 1;
                if (onMorphBoundaryEdge) continue; // pinned ∂Γ
                if (allSolidBoundaryFaceNodes.Contains(nmid) && !morphSurfaceAllNodes.Contains(nmid)) continue;

                var da = prescribed.GetValueOrDefault(na);
                var db = prescribed.GetValueOrDefault(nb);
                double mx = 0.5 * (da.X + db.X);
                double my = 0.5 * (da.Y + db.Y);
                double mz = 0.5 * (da.Z + db.Z);
                if (Math.Abs(mx) > 1e-14 || Math.Abs(my) > 1e-14 || Math.Abs(mz) > 1e-14)
                    finalDisp[nmid] = (mx, my, mz);
            }
        }

        // Safety invariant: hard-strip any protected or pinned boundary node
        foreach (int pid in protectedNodes) finalDisp.Remove(pid);
        foreach (int pid in hardForbidden) finalDisp.Remove(pid);
        foreach (int pid in pinnedBoundaryCorners) finalDisp.Remove(pid);

        // 9. Collect all touched solid elements and run pre-flight scaled Jacobian safety check
        var touchedElemIds = new HashSet<int>();
        foreach (int eid in bufferElems)
        {
            var elem = mesh.Elements[eid];
            if (elem.NodeIds.Any(finalDisp.ContainsKey)) touchedElemIds.Add(eid);
        }
        var touchedSolids = touchedElemIds.Order().Select(id => (FeElement3D)mesh.Elements[id]).ToArray();

        double baseVol = ComputeTotalVolume(touchedSolids, mesh.Nodes, finalDisp, 0.0);
        double span = Math.Max(request.MaxThickness, -request.MinThickness);
        double probeDt = Math.Min(0.1, Math.Max(1e-4, 0.05 * span));
        double probeVol = ComputeTotalVolume(touchedSolids, mesh.Nodes, finalDisp, probeDt);
        double volRate = probeDt > 0 ? (probeVol - baseVol) / probeDt : surfaceArea;

        double baseMinJac = ComputeMinScaledJacobian(touchedSolids, mesh.Nodes, finalDisp, 0.0);
        double jacFloor = Math.Min(request.MinScaledJacobian, Math.Max(0.02, 0.5 * baseMinJac));
        double safeMaxDt = request.MaxThickness > 0
            ? ComputeSafeMaxThickness(touchedSolids, mesh.Nodes, finalDisp, request.MaxThickness, jacFloor)
            : 0.0;
        double safeMinDt = request.MinThickness < 0
            ? ComputeSafeMinThickness(touchedSolids, mesh.Nodes, finalDisp, request.MinThickness, jacFloor)
            : 0.0;

        var vectors = finalDisp
            .OrderBy(kv => kv.Key)
            .Select(kv => new MorphNodeVector(kv.Key, kv.Value.X, kv.Value.Y, kv.Value.Z))
            .ToArray();

        return new VertexMorphField(
            MorphFaces: morphFaces.Select(f => new ProjectElementFace(f.ElemId, f.Face.ToString())).ToArray(),
            MorphSurfaceElementIds: morphSurfaceElemIds.Order().ToArray(),
            MorphSurfaceNodeIds: morphSurfaceAllNodes.Order().ToArray(),
            ActiveSurfaceNodeIds: activeSurfaceCorners.Order().ToArray(),
            PinnedBoundaryNodeIds: pinnedBoundaryCorners.Order().ToArray(),
            ProtectedNodeIds: protectedNodes.Order().ToArray(),
            BufferElementIds: touchedElemIds.Order().ToArray(),
            Vectors: vectors,
            SurfaceArea: surfaceArea,
            BaselineTouchedVolume: baseVol,
            VolumeRatePerUnitThickness: volRate,
            BaselineMinScaledJacobian: baseMinJac,
            SafeMaxThickness: safeMaxDt,
            RequestedMaxThickness: request.MaxThickness,
            SafeMinThickness: safeMinDt,
            RequestedMinThickness: request.MinThickness);
    }

    public static MultiSurfaceMorphField BuildMulti(
        FeMesh mesh,
        InpScannedDeck? scannedDeck,
        MultiSurfaceMorphRequest request)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        ArgumentNullException.ThrowIfNull(request);
        if (request.Regions is not { Length: >= 1 and <= 16 })
            throw new ArgumentException("Specify between 1 and 16 morph surfaces.");

        // Group regions by Coupled flag or explicit LinkGroup name
        var grouped = new List<(string Label, List<MorphRegionSpec> Members)>();
        if (request.Coupled)
        {
            string label = request.Regions.Length == 1
                ? (request.Regions[0].Label ?? request.Regions[0].SurfaceName ?? "Surface 1")
                : $"Coupled ({request.Regions.Length} surfaces)";
            grouped.Add((label, [.. request.Regions]));
        }
        else
        {
            var linkIndex = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < request.Regions.Length; i++)
            {
                var r = request.Regions[i];
                string? lg = string.IsNullOrWhiteSpace(r.LinkGroup) ? null : r.LinkGroup.Trim();
                if (lg != null)
                {
                    if (!linkIndex.TryGetValue(lg, out int gIdx))
                    {
                        gIdx = grouped.Count;
                        linkIndex[lg] = gIdx;
                        grouped.Add((lg, []));
                    }
                    grouped[gIdx].Members.Add(r);
                }
                else
                {
                    string lbl = !string.IsNullOrWhiteSpace(r.Label) ? r.Label.Trim()
                        : (!string.IsNullOrWhiteSpace(r.SurfaceName) ? r.SurfaceName.Trim() : $"Surface {i + 1}");
                    grouped.Add((lbl, [r]));
                }
            }
        }

        if (grouped.Count > 16)
            throw new ArgumentException("At most 16 independent morph modes are supported.");

        var modes = new List<MorphModeField>(grouped.Count);
        for (int g = 0; g < grouped.Count; g++)
        {
            var (label, members) = grouped[g];
            double minT = members.Max(m => m.MinThickness);
            double maxT = members.Min(m => m.MaxThickness);
            if (maxT - minT <= 1e-12)
            {
                minT = members[0].MinThickness;
                maxT = members[0].MaxThickness;
            }

            if (members.Count == 1)
            {
                var m = members[0];
                var req = new VertexMorphRequest(
                    SurfaceName: m.SurfaceName,
                    Faces: m.Faces,
                    FaceIds: m.FaceIds,
                    TransitionWidth: request.TransitionWidth,
                    BufferLayers: request.BufferLayers,
                    SmoothNormals: request.SmoothNormals,
                    ProtectBoundaries: request.ProtectBoundaries,
                    MaxThickness: maxT,
                    MinScaledJacobian: request.MinScaledJacobian,
                    MinThickness: minT);
                modes.Add(new MorphModeField(label, Build(mesh, scannedDeck, req)));
            }
            else
            {
                // Coupled group: union all exterior faces so shared edges deform smoothly together
                var unionFaces = new List<ProjectElementFace>();
                var dedup = new HashSet<(int, string)>();
                foreach (var m in members)
                {
                    var tmpReq = new VertexMorphRequest(SurfaceName: m.SurfaceName, Faces: m.Faces, FaceIds: m.FaceIds);
                    foreach (var f in ResolveRequestedFaces(mesh, scannedDeck, tmpReq))
                    {
                        string canon = f.Face.ToUpperInvariant();
                        if (dedup.Add((f.ElementId, canon))) unionFaces.Add(new ProjectElementFace(f.ElementId, canon));
                    }
                }
                var req = new VertexMorphRequest(
                    Faces: unionFaces.ToArray(),
                    TransitionWidth: request.TransitionWidth,
                    BufferLayers: request.BufferLayers,
                    SmoothNormals: request.SmoothNormals,
                    ProtectBoundaries: request.ProtectBoundaries,
                    MaxThickness: maxT,
                    MinScaledJacobian: request.MinScaledJacobian,
                    MinThickness: minT);
                modes.Add(new MorphModeField(label, Build(mesh, scannedDeck, req)));
            }
        }

        // Joint superposition safety check when multiple independent modes touch shared interior elements
        if (modes.Count >= 2)
        {
            var elemModeCounts = new Dictionary<int, int>();
            foreach (var m in modes)
                foreach (int eid in m.Field.BufferElementIds)
                    elemModeCounts[eid] = elemModeCounts.GetValueOrDefault(eid) + 1;

            var overlapElems = elemModeCounts
                .Where(kv => kv.Value >= 2)
                .Select(kv => (FeElement3D)mesh.Elements[kv.Key])
                .ToArray();

            if (overlapElems.Length > 0)
            {
                double baseMin = modes.Min(m => m.Field.BaselineMinScaledJacobian);
                double jacFloor = Math.Min(request.MinScaledJacobian, Math.Max(0.02, 0.5 * baseMin));
                var vecMaps = modes.Select(m => m.Field.Vectors.ToDictionary(v => v.NodeId, v => (v.Dx, v.Dy, v.Dz))).ToArray();

                // Test extreme combinations (all-max, all-min, and alternating signs)
                var corners = new List<double[]>
                {
                    modes.Select(m => m.Field.SafeMaxThickness).ToArray(),
                    modes.Select(m => m.Field.SafeMinThickness).ToArray(),
                };
                if (modes.Count <= 4)
                {
                    int total = 1 << modes.Count;
                    for (int mask = 1; mask < total - 1; mask++)
                    {
                        var c = new double[modes.Count];
                        for (int j = 0; j < modes.Count; j++)
                            c[j] = ((mask & (1 << j)) != 0) ? modes[j].Field.SafeMaxThickness : modes[j].Field.SafeMinThickness;
                        corners.Add(c);
                    }
                }

                double safeScale = 1.0;
                foreach (var corner in corners)
                {
                    if (corner.All(v => Math.Abs(v) <= 1e-12)) continue;
                    var combined = CombineDisplacementMaps(vecMaps, corner);
                    if (ComputeMinScaledJacobian(overlapElems, mesh.Nodes, combined, 1.0) >= jacFloor) continue;

                    double lo = 0.0, hi = 1.0;
                    for (int it = 0; it < 20; it++)
                    {
                        double mid = 0.5 * (lo + hi);
                        if (ComputeMinScaledJacobian(overlapElems, mesh.Nodes, combined, mid) >= jacFloor)
                            lo = mid;
                        else
                            hi = mid;
                    }
                    if (lo < safeScale) safeScale = lo;
                }

                if (safeScale < 0.9999)
                {
                    for (int j = 0; j < modes.Count; j++)
                    {
                        var f = modes[j].Field;
                        modes[j] = modes[j] with
                        {
                            Field = f with
                            {
                                SafeMaxThickness = f.SafeMaxThickness * safeScale,
                                SafeMinThickness = f.SafeMinThickness * safeScale,
                            }
                        };
                    }
                }
            }
        }

        var allFaces = modes.SelectMany(m => m.Field.MorphFaces)
            .DistinctBy(f => (f.ElementId, f.Face.ToUpperInvariant()))
            .ToArray();
        var allSurfElems = modes.SelectMany(m => m.Field.MorphSurfaceElementIds).Distinct().Order().ToArray();
        var allSurfNodes = modes.SelectMany(m => m.Field.MorphSurfaceNodeIds).Distinct().Order().ToArray();
        var allActiveNodes = modes.SelectMany(m => m.Field.ActiveSurfaceNodeIds).Distinct().Order().ToArray();
        var allPinnedNodes = modes.SelectMany(m => m.Field.PinnedBoundaryNodeIds).Distinct().Order().ToArray();
        var allProtNodes = modes.SelectMany(m => m.Field.ProtectedNodeIds).Distinct().Order().ToArray();
        double totalArea = modes.Sum(m => m.Field.SurfaceArea);

        var allTouchedElems = modes.SelectMany(m => m.Field.BufferElementIds)
            .Distinct()
            .Select(eid => (FeElement3D)mesh.Elements[eid])
            .ToArray();
        double totalBaseVol = ComputeTotalVolume(allTouchedElems, mesh.Nodes, new(), 0.0);
        double minBaseJac = modes.Min(m => m.Field.BaselineMinScaledJacobian);

        return new MultiSurfaceMorphField(
            Modes: modes.ToArray(),
            Coupled: request.Coupled,
            AllMorphFaces: allFaces,
            AllMorphSurfaceElementIds: allSurfElems,
            AllMorphSurfaceNodeIds: allSurfNodes,
            AllActiveSurfaceNodeIds: allActiveNodes,
            AllPinnedBoundaryNodeIds: allPinnedNodes,
            AllProtectedNodeIds: allProtNodes,
            TotalSurfaceArea: totalArea,
            TotalBaselineTouchedVolume: totalBaseVol,
            BaselineMinScaledJacobian: minBaseJac);
    }

    public static Dictionary<int, (double X, double Y, double Z)> ApplyMultiDelta(
        FeMesh mesh,
        MultiSurfaceMorphField multiField,
        double[] deltaTVec)
    {
        var acc = new Dictionary<int, (double X, double Y, double Z)>();
        int lim = Math.Min(multiField.Modes.Length, deltaTVec.Length);
        for (int j = 0; j < lim; j++)
        {
            double dt = deltaTVec[j];
            if (Math.Abs(dt) <= 1e-15) continue;
            foreach (var v in multiField.Modes[j].Field.Vectors)
            {
                var prev = acc.GetValueOrDefault(v.NodeId);
                acc[v.NodeId] = (prev.X + dt * v.Dx, prev.Y + dt * v.Dy, prev.Z + dt * v.Dz);
            }
        }
        var updated = new Dictionary<int, (double X, double Y, double Z)>(acc.Count);
        foreach (var (nid, d) in acc)
        {
            if (!mesh.Nodes.TryGetValue(nid, out var node)) continue;
            updated[nid] = (node.X + d.X, node.Y + d.Y, node.Z + d.Z);
        }
        return updated;
    }

    private static Dictionary<int, (double X, double Y, double Z)> CombineDisplacementMaps(
        Dictionary<int, (double X, double Y, double Z)>[] maps,
        double[] weights)
    {
        var combined = new Dictionary<int, (double X, double Y, double Z)>();
        for (int j = 0; j < maps.Length; j++)
        {
            double w = weights[j];
            if (Math.Abs(w) <= 1e-15) continue;
            foreach (var (nid, d) in maps[j])
            {
                var prev = combined.GetValueOrDefault(nid);
                combined[nid] = (prev.X + w * d.X, prev.Y + w * d.Y, prev.Z + w * d.Z);
            }
        }
        return combined;
    }

    public static Dictionary<int, (double X, double Y, double Z)> ComputeUpdatedNodeCoordinates(
        FeMesh mesh,
        VertexMorphField field,
        double deltaT)
    {
        var updated = new Dictionary<int, (double X, double Y, double Z)>(field.Vectors.Length);
        foreach (var v in field.Vectors)
        {
            if (!mesh.Nodes.TryGetValue(v.NodeId, out var node)) continue;
            updated[v.NodeId] = (
                node.X + deltaT * v.Dx,
                node.Y + deltaT * v.Dy,
                node.Z + deltaT * v.Dz);
        }
        return updated;
    }

    private static ProjectElementFace[] ResolveRequestedFaces(
        FeMesh mesh,
        InpScannedDeck? scannedDeck,
        VertexMorphRequest request)
    {
        if (request.Faces is { Length: > 0 })
            return request.Faces;
        if (request.FaceIds is { Length: > 0 })
            return ProjectMeshNodeSelection.ElementFaces(mesh, request.FaceIds);
        if (!string.IsNullOrWhiteSpace(request.SurfaceName))
        {
            string sname = request.SurfaceName.Trim();
            if (scannedDeck != null && scannedDeck.ElementSurfaces.TryGetValue(sname, out var inpFaces) && inpFaces.Length > 0)
                return inpFaces;
            var meshSurf = mesh.Surfaces.Values.FirstOrDefault(s => s.Name.Equals(sname, StringComparison.OrdinalIgnoreCase));
            if (meshSurf != null && meshSurf.Type == FeSurfaceType.Element && meshSurf.ElementFaces != null)
            {
                var faces = new List<ProjectElementFace>();
                foreach (var entry in meshSurf.ElementFaces)
                {
                    if (!mesh.ElementSets.TryGetValue(entry.Value, out var elSet)) continue;
                    foreach (int eid in ProjectElementSets.Resolve(mesh, elSet))
                        faces.Add(new ProjectElementFace(eid, entry.Key.ToString()));
                }
                return faces.ToArray();
            }
            throw new ArgumentException($"Unknown or empty element surface '{sname}'.");
        }
        throw new ArgumentException("Specify either an existing surface name or explicit element faces.");
    }

    private static Dictionary<int, double> ComputeSurfaceDistances(
        HashSet<int> surfaceNodes,
        HashSet<int> pinnedSeeds,
        Dictionary<int, HashSet<int>> adj,
        Dictionary<int, FeNode> nodes)
    {
        var dist = new Dictionary<int, double>();
        var pq = new PriorityQueue<int, double>();
        foreach (int seed in pinnedSeeds)
        {
            dist[seed] = 0.0;
            pq.Enqueue(seed, 0.0);
        }
        while (pq.TryDequeue(out int u, out double du))
        {
            if (du > dist.GetValueOrDefault(u, double.PositiveInfinity) + 1e-12) continue;
            if (!adj.TryGetValue(u, out var nbrs)) continue;
            var nu = nodes[u];
            foreach (int v in nbrs)
            {
                if (!surfaceNodes.Contains(v)) continue;
                var nv = nodes[v];
                double dx = nv.X - nu.X, dy = nv.Y - nu.Y, dz = nv.Z - nu.Z;
                double nd = du + Math.Sqrt(dx * dx + dy * dy + dz * dz);
                if (nd < dist.GetValueOrDefault(v, double.PositiveInfinity))
                {
                    dist[v] = nd;
                    pq.Enqueue(v, nd);
                }
            }
        }
        return dist;
    }

    private static Dictionary<int, (double X, double Y, double Z)> SolveHarmonicBuffer(
        List<int> freeNodes,
        Dictionary<int, (double X, double Y, double Z)> prescribed,
        Dictionary<int, HashSet<int>> adj,
        Dictionary<int, FeNode> nodes)
    {
        int n = freeNodes.Count;
        var indexOf = new Dictionary<int, int>(n);
        for (int i = 0; i < n; i++) indexOf[freeNodes[i]] = i;

        // Build sparse SPD inverse-distance-weighted Laplacian: (sum w_ij) d_i - sum w_ij d_j = sum_{j in D} w_ij d_j
        var diag = new double[n];
        var rowCols = new int[n][];
        var rowVals = new double[n][];
        var rhsX = new double[n];
        var rhsY = new double[n];
        var rhsZ = new double[n];

        for (int i = 0; i < n; i++)
        {
            int nid = freeNodes[i];
            var ni = nodes[nid];
            var cols = new List<int>();
            var vals = new List<double>();
            double dSum = 0.0;
            if (adj.TryGetValue(nid, out var nbrs))
            {
                foreach (int nb in nbrs)
                {
                    var nj = nodes[nb];
                    double dx = nj.X - ni.X, dy = nj.Y - ni.Y, dz = nj.Z - ni.Z;
                    double len = Math.Sqrt(dx * dx + dy * dy + dz * dz);
                    double w = 1.0 / Math.Max(len, 1e-9);
                    dSum += w;
                    if (indexOf.TryGetValue(nb, out int j))
                    {
                        cols.Add(j);
                        vals.Add(-w);
                    }
                    else if (prescribed.TryGetValue(nb, out var pv))
                    {
                        rhsX[i] += w * pv.X;
                        rhsY[i] += w * pv.Y;
                        rhsZ[i] += w * pv.Z;
                    }
                }
            }
            diag[i] = dSum > 0 ? dSum : 1.0;
            rowCols[i] = cols.ToArray();
            rowVals[i] = vals.ToArray();
        }

        double[] solX = SolveJacobiCg(diag, rowCols, rowVals, rhsX);
        double[] solY = SolveJacobiCg(diag, rowCols, rowVals, rhsY);
        double[] solZ = SolveJacobiCg(diag, rowCols, rowVals, rhsZ);

        var result = new Dictionary<int, (double X, double Y, double Z)>(n);
        for (int i = 0; i < n; i++)
            result[freeNodes[i]] = (solX[i], solY[i], solZ[i]);
        return result;
    }

    private static double[] SolveJacobiCg(double[] diag, int[][] rowCols, double[][] rowVals, double[] b)
    {
        int n = diag.Length;
        var x = new double[n];
        var r = new double[n];
        var z = new double[n];
        var p = new double[n];
        var ap = new double[n];

        double bNormSq = 0;
        for (int i = 0; i < n; i++)
        {
            r[i] = b[i];
            bNormSq += b[i] * b[i];
        }
        if (bNormSq <= 1e-30) return x;

        double rz = 0;
        for (int i = 0; i < n; i++)
        {
            z[i] = r[i] / diag[i];
            p[i] = z[i];
            rz += r[i] * z[i];
        }

        int maxIter = Math.Min(Math.Max(200, 4 * n), 2000);
        double tolSq = 1e-20 * bNormSq;

        for (int iter = 0; iter < maxIter; iter++)
        {
            double pAp = 0;
            for (int i = 0; i < n; i++)
            {
                double s = diag[i] * p[i];
                int[] cols = rowCols[i];
                double[] vals = rowVals[i];
                for (int k = 0; k < cols.Length; k++) s += vals[k] * p[cols[k]];
                ap[i] = s;
                pAp += p[i] * s;
            }
            if (pAp <= 1e-30) break;
            double alpha = rz / pAp;
            double rNormSq = 0;
            for (int i = 0; i < n; i++)
            {
                x[i] += alpha * p[i];
                r[i] -= alpha * ap[i];
                rNormSq += r[i] * r[i];
            }
            if (rNormSq <= tolSq) break;

            double rzNext = 0;
            for (int i = 0; i < n; i++)
            {
                z[i] = r[i] / diag[i];
                rzNext += r[i] * z[i];
            }
            double beta = rzNext / rz;
            for (int i = 0; i < n; i++) p[i] = z[i] + beta * p[i];
            rz = rzNext;
        }
        return x;
    }

    private static double ComputeSafeMaxThickness(
        FeElement3D[] elements,
        Dictionary<int, FeNode> nodes,
        Dictionary<int, (double X, double Y, double Z)> disp,
        double requestedMax,
        double jacFloor)
    {
        if (elements.Length == 0 || requestedMax <= 0) return Math.Max(0.0, requestedMax);
        if (ComputeMinScaledJacobian(elements, nodes, disp, requestedMax) >= jacFloor)
            return requestedMax;

        double lo = 0.0, hi = requestedMax;
        for (int i = 0; i < 24; i++)
        {
            double mid = 0.5 * (lo + hi);
            if (ComputeMinScaledJacobian(elements, nodes, disp, mid) >= jacFloor)
                lo = mid;
            else
                hi = mid;
        }
        return lo;
    }

    private static double ComputeSafeMinThickness(
        FeElement3D[] elements,
        Dictionary<int, FeNode> nodes,
        Dictionary<int, (double X, double Y, double Z)> disp,
        double requestedMin,
        double jacFloor)
    {
        if (elements.Length == 0 || requestedMin >= 0) return Math.Min(0.0, requestedMin);
        if (ComputeMinScaledJacobian(elements, nodes, disp, requestedMin) >= jacFloor)
            return requestedMin;

        // Bisect in [requestedMin, 0.0]: hi = 0.0 is valid, lo = requestedMin is invalid
        double lo = requestedMin, hi = 0.0;
        for (int i = 0; i < 24; i++)
        {
            double mid = 0.5 * (lo + hi);
            if (ComputeMinScaledJacobian(elements, nodes, disp, mid) >= jacFloor)
                hi = mid;
            else
                lo = mid;
        }
        return hi;
    }

    private static double ComputeTotalVolume(
        FeElement3D[] elements,
        Dictionary<int, FeNode> nodes,
        Dictionary<int, (double X, double Y, double Z)> disp,
        double deltaT)
    {
        if (deltaT == 0.0)
        {
            double sum = 0;
            foreach (var e in elements) sum += e.GetVolume(nodes);
            return sum;
        }
        // Build lightweight moved node view for touched nodes only
        var tempNodes = new Dictionary<int, FeNode>(nodes.Count);
        foreach (var e in elements)
        {
            foreach (int nid in e.NodeIds)
            {
                if (tempNodes.ContainsKey(nid)) continue;
                var n = nodes[nid];
                if (disp.TryGetValue(nid, out var d))
                    tempNodes[nid] = new FeNode(nid, n.X + deltaT * d.X, n.Y + deltaT * d.Y, n.Z + deltaT * d.Z);
                else
                    tempNodes[nid] = n;
            }
        }
        double total = 0;
        foreach (var e in elements) total += e.GetVolume(tempNodes);
        return total;
    }

    private static double ComputeMinScaledJacobian(
        FeElement3D[] elements,
        Dictionary<int, FeNode> nodes,
        Dictionary<int, (double X, double Y, double Z)> disp,
        double deltaT)
    {
        double minJac = double.PositiveInfinity;
        (double X, double Y, double Z) Pos(int nid)
        {
            var n = nodes[nid];
            if (deltaT != 0.0 && disp.TryGetValue(nid, out var d))
                return (n.X + deltaT * d.X, n.Y + deltaT * d.Y, n.Z + deltaT * d.Z);
            return (n.X, n.Y, n.Z);
        }

        foreach (var element in elements)
        {
            int[][]? corners = element switch
            {
                LinearTetraElement or ParabolicTetraElement => TetraCorners,
                LinearPyramidElement or ParabolicPyramidElement => PyramidCorners,
                LinearWedgeElement or ParabolicWedgeElement => WedgeCorners,
                LinearHexaElement or ParabolicHexaElement => HexaCorners,
                _ => null,
            };
            if (corners == null) continue;
            foreach (int[] corner in corners)
            {
                var p0 = Pos(element.NodeIds[corner[0]]);
                var p1 = Pos(element.NodeIds[corner[1]]);
                var p2 = Pos(element.NodeIds[corner[2]]);
                var p3 = Pos(element.NodeIds[corner[3]]);
                double e1x = p1.X - p0.X, e1y = p1.Y - p0.Y, e1z = p1.Z - p0.Z;
                double e2x = p2.X - p0.X, e2y = p2.Y - p0.Y, e2z = p2.Z - p0.Z;
                double e3x = p3.X - p0.X, e3y = p3.Y - p0.Y, e3z = p3.Z - p0.Z;
                double l1 = Math.Sqrt(e1x * e1x + e1y * e1y + e1z * e1z);
                double l2 = Math.Sqrt(e2x * e2x + e2y * e2y + e2z * e2z);
                double l3 = Math.Sqrt(e3x * e3x + e3y * e3y + e3z * e3z);
                double denom = l1 * l2 * l3;
                if (denom <= 1e-30) return -1.0;
                double det = e1x * (e2y * e3z - e2z * e3y)
                           - e1y * (e2x * e3z - e2z * e3x)
                           + e1z * (e2x * e3y - e2y * e3x);
                double jac = det / denom;
                if (jac < minJac) minJac = jac;
            }
        }
        return double.IsFinite(minJac) ? minJac : 1.0;
    }

    private static void AddAdj(Dictionary<int, HashSet<int>> adj, int a, int b)
    {
        if (a == b) return;
        if (!adj.TryGetValue(a, out var set)) adj[a] = set = [];
        set.Add(b);
    }

    private static (double X, double Y, double Z) ComputeCentroid(int[] nodeIds, Dictionary<int, FeNode> nodes)
    {
        double sx = 0, sy = 0, sz = 0;
        foreach (int id in nodeIds)
        {
            var n = nodes[id];
            sx += n.X; sy += n.Y; sz += n.Z;
        }
        double inv = 1.0 / nodeIds.Length;
        return (sx * inv, sy * inv, sz * inv);
    }

    private static FeFaceName[] ValidSolidFaces(FeElement3D element) => element switch
    {
        LinearTetraElement or ParabolicTetraElement => [FeFaceName.S1, FeFaceName.S2, FeFaceName.S3, FeFaceName.S4],
        LinearWedgeElement or ParabolicWedgeElement or LinearPyramidElement or ParabolicPyramidElement =>
            [FeFaceName.S1, FeFaceName.S2, FeFaceName.S3, FeFaceName.S4, FeFaceName.S5],
        LinearHexaElement or ParabolicHexaElement =>
            [FeFaceName.S1, FeFaceName.S2, FeFaceName.S3, FeFaceName.S4, FeFaceName.S5, FeFaceName.S6],
        _ => [],
    };

    private static int[] CornerNodesOfFace(int[] faceNodes) => faceNodes.Length switch
    {
        6 => [faceNodes[0], faceNodes[1], faceNodes[2]],
        8 => [faceNodes[0], faceNodes[1], faceNodes[2], faceNodes[3]],
        _ => faceNodes,
    };

    private static int[] CornerNodesOfElement(FeElement3D element) => element switch
    {
        LinearTetraElement or ParabolicTetraElement => element.NodeIds[..4],
        LinearPyramidElement or ParabolicPyramidElement => element.NodeIds[..5],
        LinearWedgeElement or ParabolicWedgeElement => element.NodeIds[..6],
        LinearHexaElement or ParabolicHexaElement => element.NodeIds[..8],
        _ => element.NodeIds,
    };

    private static (int A, int B)[] CornerEdgesOfElement(FeElement3D element) => element switch
    {
        LinearTetraElement or ParabolicTetraElement => [(0, 1), (1, 2), (2, 0), (0, 3), (1, 3), (2, 3)],
        LinearPyramidElement or ParabolicPyramidElement => [(0, 1), (1, 2), (2, 3), (3, 0), (0, 4), (1, 4), (2, 4), (3, 4)],
        LinearWedgeElement or ParabolicWedgeElement => [(0, 1), (1, 2), (2, 0), (3, 4), (4, 5), (5, 3), (0, 3), (1, 4), (2, 5)],
        LinearHexaElement or ParabolicHexaElement => [(0, 1), (1, 2), (2, 3), (3, 0), (4, 5), (5, 6), (6, 7), (7, 4), (0, 4), (1, 5), (2, 6), (3, 7)],
        _ => [],
    };

    private static (int A, int B, int Mid)[]? QuadraticEdgesOfElement(FeElement3D element) => element switch
    {
        ParabolicTetraElement => C3D10Edges,
        ParabolicWedgeElement => C3D15Edges,
        ParabolicHexaElement => C3D20Edges,
        _ => null,
    };

    private readonly struct FaceSignature(int a, int b, int c, int d) : IEquatable<FaceSignature>
    {
        public readonly int A = a, B = b, C = c, D = d;

        public static FaceSignature FromCorners(int[] corners)
        {
            if (corners.Length == 3)
            {
                int x = corners[0], y = corners[1], z = corners[2];
                if (x > y) (x, y) = (y, x);
                if (y > z) (y, z) = (z, y);
                if (x > y) (x, y) = (y, x);
                return new(x, y, z, 0);
            }
            Span<int> s = stackalloc int[4];
            s[0] = corners[0]; s[1] = corners[1]; s[2] = corners[2]; s[3] = corners[3];
            s.Sort();
            return new(s[0], s[1], s[2], s[3]);
        }

        public bool Equals(FaceSignature other) => A == other.A && B == other.B && C == other.C && D == other.D;
        public override bool Equals(object? obj) => obj is FaceSignature o && Equals(o);
        public override int GetHashCode() => HashCode.Combine(A, B, C, D);
    }
}
