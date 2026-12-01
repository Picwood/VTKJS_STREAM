using CaeGlobals;
using CaeMesh;
using CaeModel;
using PrePoMax.Persistence;

namespace PrePoMax.Application;

public sealed record MeshTransformSettings(
    string Operation,
    string[] PartNames,
    bool Copy = false,
    double Dx = 0, double Dy = 0, double Dz = 0,
    double OriginX = 0, double OriginY = 0, double OriginZ = 0,
    double AxisX = 0, double AxisY = 0, double AxisZ = 1,
    double AngleDeg = 0,
    double ScaleX = 1, double ScaleY = 1, double ScaleZ = 1);

public sealed record MeshTransformResult(
    string Operation,
    bool Copy,
    string[] AffectedParts,
    string[] CreatedParts,
    int TransformedNodes,
    int TransformedElements);

public sealed record PartQualitySummary(
    string Name,
    int TotalElements,
    int InvertedCount,
    double MinVolume,
    double MaxVolume,
    double MinScaledJacobian,
    double MaxAspectRatio);

public sealed record MeshQualityReport(
    int TotalElements,
    int SolidElements,
    int InvertedCount,
    int[] InvertedElementIds,
    double MinVolume,
    double MaxVolume,
    double MinScaledJacobian,
    double MaxAspectRatio,
    PartQualitySummary[] Parts);

public sealed record ElementDeleteResult(
    int RemovedElements,
    int RemovedNodes,
    string[] RemovedParts,
    string[] UpdatedElementSets,
    string[] RemovedElementSets,
    string[] UpdatedSurfaces,
    string[] RemovedSurfaces);

/// <summary>Part transforms (translate/rotate/scale/mirror + copy), mesh quality/inverted diagnostics, and element deletion.</summary>
public static class ProjectMeshMaintenance
{
    public static MeshTransformResult TransformCopy(string source, string destination, MeshTransformSettings settings)
    {
        var project = ProjectRegionReferences.Editable(source);
        var model = project.Model;
        var mesh = model.Mesh;

        if (settings.PartNames is not { Length: > 0 })
            throw new ArgumentException("Select at least one mesh part to transform.");
        string op = (settings.Operation ?? "").Trim().ToUpperInvariant();
        if (op is not ("TRANSLATE" or "ROTATE" or "SCALE" or "MIRROR"))
            throw new ArgumentException("Choose Translate, Rotate, Scale or Mirror.");

        double[] nums = [settings.Dx, settings.Dy, settings.Dz, settings.OriginX, settings.OriginY, settings.OriginZ,
            settings.AxisX, settings.AxisY, settings.AxisZ, settings.AngleDeg, settings.ScaleX, settings.ScaleY, settings.ScaleZ];
        if (nums.Any(v => !double.IsFinite(v)))
            throw new ArgumentException("All transform parameters must be finite numbers.");

        var selectedParts = new List<MeshPart>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string rawName in settings.PartNames)
        {
            var found = mesh.Parts.Values.SingleOrDefault(p => p.Name.Equals(rawName, StringComparison.OrdinalIgnoreCase))
                ?? throw new ArgumentException($"Unknown mesh part: {rawName}.");
            if (found is not MeshPart mp)
                throw new NotSupportedException($"Part '{found.Name}' is not an editable mesh part.");
            if (seen.Add(mp.Name)) selectedParts.Add(mp);
        }

        double ax = settings.AxisX, ay = settings.AxisY, az = settings.AxisZ;
        if (op is "ROTATE" or "MIRROR")
        {
            double norm = Math.Sqrt(ax * ax + ay * ay + az * az);
            if (!double.IsFinite(norm) || norm <= 1e-12)
                throw new ArgumentException(op == "ROTATE"
                    ? "Rotation axis direction vector must be non-zero."
                    : "Mirror plane normal vector must be non-zero.");
            ax /= norm; ay /= norm; az /= norm;
        }
        if (op == "SCALE" && (Math.Abs(settings.ScaleX) <= 1e-12 || Math.Abs(settings.ScaleY) <= 1e-12 || Math.Abs(settings.ScaleZ) <= 1e-12))
            throw new ArgumentException("Scale factors must be non-zero.");

        bool invertOrientation = op == "MIRROR" || (op == "SCALE" && settings.ScaleX * settings.ScaleY * settings.ScaleZ < 0);

        double radians = settings.AngleDeg * Math.PI / 180.0;
        double cosA = Math.Cos(radians), sinA = Math.Sin(radians);
        (double X, double Y, double Z) TransformPoint(double x, double y, double z)
        {
            if (op == "TRANSLATE")
                return (x + settings.Dx, y + settings.Dy, z + settings.Dz);
            double px = x - settings.OriginX, py = y - settings.OriginY, pz = z - settings.OriginZ;
            if (op == "ROTATE")
            {
                // Rodrigues rotation formula around unit axis (ax, ay, az)
                double dot = ax * px + ay * py + az * pz;
                double cx = ay * pz - az * py;
                double cy = az * px - ax * pz;
                double cz = ax * py - ay * px;
                double rx = px * cosA + cx * sinA + ax * dot * (1.0 - cosA);
                double ry = py * cosA + cy * sinA + ay * dot * (1.0 - cosA);
                double rz = pz * cosA + cz * sinA + az * dot * (1.0 - cosA);
                return (settings.OriginX + rx, settings.OriginY + ry, settings.OriginZ + rz);
            }
            if (op == "SCALE")
                return (settings.OriginX + px * settings.ScaleX,
                        settings.OriginY + py * settings.ScaleY,
                        settings.OriginZ + pz * settings.ScaleZ);
            // MIRROR across plane (origin, unit normal (ax, ay, az))
            double dist = px * ax + py * ay + pz * az;
            return (x - 2.0 * dist * ax, y - 2.0 * dist * ay, z - 2.0 * dist * az);
        }

        var targetParts = new List<MeshPart>();
        var createdPartNames = new List<string>();

        if (settings.Copy)
        {
            int nextNodeId = mesh.Nodes.Count == 0 ? 1 : mesh.Nodes.Keys.Max() + 1;
            int nextElemId = mesh.Elements.Count == 0 ? 1 : mesh.Elements.Keys.Max() + 1;
            int nextPartId = mesh.Parts.Count == 0 ? 1 : mesh.Parts.Values.Max(p => p.PartId) + 1;
            var occupied = new HashSet<string>(mesh.GetAllMeshEntityNames(), StringComparer.OrdinalIgnoreCase);

            string AllocateCopyName(string baseName)
            {
                string candidate = $"{baseName}_Copy";
                int suffix = 2;
                while (!occupied.Add(candidate)) candidate = $"{baseName}_Copy_{suffix++}";
                return candidate;
            }

            // Shared node mapping across all copied parts preserves inter-part connectivity among copied parts
            var copiedNodes = new Dictionary<int, int>();
            foreach (var part in selectedParts)
            {
                int newPartId = nextPartId++;
                string newPartName = AllocateCopyName(part.Name);
                var newElemLabels = new int[part.Labels.Length];
                for (int i = 0; i < part.Labels.Length; i++)
                {
                    var srcElem = mesh.Elements[part.Labels[i]];
                    int newElemId = nextElemId++;
                    int[] newNodeIds = new int[srcElem.NodeIds.Length];
                    for (int n = 0; n < srcElem.NodeIds.Length; n++)
                    {
                        int srcNodeId = srcElem.NodeIds[n];
                        if (!copiedNodes.TryGetValue(srcNodeId, out int dstNodeId))
                        {
                            dstNodeId = nextNodeId++;
                            copiedNodes[srcNodeId] = dstNodeId;
                            var srcNode = mesh.Nodes[srcNodeId];
                            mesh.Nodes.Add(dstNodeId, new FeNode(dstNodeId, srcNode.X, srcNode.Y, srcNode.Z));
                        }
                        newNodeIds[n] = dstNodeId;
                    }
                    var clonedElem = ProjectMeshAppend.CloneElement(srcElem, newElemId, newPartId, newNodeIds);
                    mesh.Elements.Add(newElemId, clonedElem);
                    newElemLabels[i] = newElemId;
                }
                int[] newNodeLabels = newElemLabels.SelectMany(id => mesh.Elements[id].NodeIds).Distinct().Order().ToArray();
                Type[] newElemTypes = newElemLabels.Select(id => mesh.Elements[id].GetType()).Distinct().ToArray();
                var copiedPart = new MeshPart(newPartName, newPartId, newNodeLabels, newElemLabels, newElemTypes)
                {
                    Active = part.Active,
                    Visible = part.Visible,
                    LinearTetraType = part.LinearTetraType,
                    LinearHexaType = part.LinearHexaType,
                    ParabolicTetraType = part.ParabolicTetraType,
                    ParabolicWedgeType = part.ParabolicWedgeType,
                    ParabolicHexaType = part.ParabolicHexaType,
                };
                mesh.Parts.Add(copiedPart.Name, copiedPart);
                targetParts.Add(copiedPart);
                createdPartNames.Add(copiedPart.Name);
            }
        }
        else
        {
            targetParts.AddRange(selectedParts);
        }

        var nodeIds = new HashSet<int>();
        var elemIds = new HashSet<int>();
        foreach (var part in targetParts)
        {
            foreach (int id in part.NodeLabels) nodeIds.Add(id);
            foreach (int id in part.Labels) elemIds.Add(id);
        }

        foreach (int id in nodeIds)
        {
            var node = mesh.Nodes[id];
            var (nx, ny, nz) = TransformPoint(node.X, node.Y, node.Z);
            if (!double.IsFinite(nx) || !double.IsFinite(ny) || !double.IsFinite(nz))
                throw new ArgumentException("Transform produced non-finite node coordinates.");
            mesh.Nodes[id] = new FeNode(id, nx, ny, nz);
        }

        if (invertOrientation)
        {
            foreach (int id in elemIds) mesh.Elements[id].Mirror();
        }

        RecomputeDerivedMeshProperties(mesh);
        ProjectEdits.SaveNew(destination, project);

        return new MeshTransformResult(
            settings.Operation ?? op,
            settings.Copy,
            targetParts.Select(p => p.Name).ToArray(),
            createdPartNames.ToArray(),
            nodeIds.Count,
            elemIds.Count);
    }

    public static MeshQualityReport InspectQuality(string path) => InspectQuality(StaticProjectArchive.Open(path).Model);

    public static MeshQualityReport InspectQuality(FeModel model)
    {
        var mesh = model.Mesh;
        var inverted = new List<int>();
        var partSummaries = new List<PartQualitySummary>();

        double globalMinVol = double.PositiveInfinity, globalMaxVol = double.NegativeInfinity;
        double globalMinJac = double.PositiveInfinity, globalMaxAspect = 0;
        int totalSolid = 0;

        foreach (var part in mesh.Parts.Values)
        {
            int partInverted = 0;
            double partMinVol = double.PositiveInfinity, partMaxVol = double.NegativeInfinity;
            double partMinJac = double.PositiveInfinity, partMaxAspect = 0;

            foreach (int elemId in part.Labels)
            {
                if (!mesh.Elements.TryGetValue(elemId, out var element)) continue;
                if (element is not FeElement3D solid) continue;
                totalSolid++;
                double jac = ComputeMinScaledJacobian(solid, mesh.Nodes);
                bool isBad = !double.IsFinite(jac) || jac < 1e-6;
                if (isBad)
                {
                    partInverted++;
                    inverted.Add(elemId);
                }
                double vol = solid.GetVolume(mesh.Nodes);
                if (double.IsFinite(vol))
                {
                    if (vol < partMinVol) partMinVol = vol;
                    if (vol > partMaxVol) partMaxVol = vol;
                    if (vol < globalMinVol) globalMinVol = vol;
                    if (vol > globalMaxVol) globalMaxVol = vol;
                }
                if (double.IsFinite(jac))
                {
                    if (jac < partMinJac) partMinJac = jac;
                    if (jac < globalMinJac) globalMinJac = jac;
                }
                double aspect = ComputeEdgeAspectRatio(solid, mesh.Nodes);
                if (double.IsFinite(aspect))
                {
                    if (aspect > partMaxAspect) partMaxAspect = aspect;
                    if (aspect > globalMaxAspect) globalMaxAspect = aspect;
                }
            }

            partSummaries.Add(new PartQualitySummary(
                part.Name,
                part.Labels.Length,
                partInverted,
                double.IsFinite(partMinVol) ? partMinVol : 0,
                double.IsFinite(partMaxVol) ? partMaxVol : 0,
                double.IsFinite(partMinJac) ? partMinJac : 0,
                double.IsFinite(partMaxAspect) ? partMaxAspect : 0));
        }

        return new MeshQualityReport(
            mesh.Elements.Count,
            totalSolid,
            inverted.Count,
            inverted.Order().ToArray(),
            double.IsFinite(globalMinVol) ? globalMinVol : 0,
            double.IsFinite(globalMaxVol) ? globalMaxVol : 0,
            double.IsFinite(globalMinJac) ? globalMinJac : 0,
            double.IsFinite(globalMaxAspect) ? globalMaxAspect : 0,
            partSummaries.ToArray());
    }

    public static int[] CreateInvertedElementSetCopy(string source, string destination, string setName)
    {
        var project = ProjectRegionReferences.Editable(source);
        var report = InspectQuality(project.Model);
        if (report.InvertedElementIds.Length == 0)
            throw new ArgumentException("No inverted or degenerate solid elements were found.");
        ProjectElementSets.AddCopy(source, destination, new ElementSetSettings(setName, SelectedElements: report.InvertedElementIds));
        return report.InvertedElementIds;
    }

    public static ElementDeleteResult DeleteElementsCopy(string source, string destination, int[] elementIds)
    {
        var project = ProjectRegionReferences.Editable(source);
        var model = project.Model;
        var mesh = model.Mesh;

        if (elementIds is not { Length: > 0 })
            throw new ArgumentException("Select at least one element to delete.");
        var toRemove = elementIds.Distinct().ToHashSet();
        foreach (int id in toRemove)
        {
            if (!mesh.Elements.ContainsKey(id))
                throw new ArgumentException($"Unknown element ID: {id}.");
        }
        if (toRemove.Count >= mesh.Elements.Count)
            throw new ArgumentException("Cannot delete every element in the model; at least one element must remain.");

        // 1. Validate part deletions against dependent definitions before mutating.
        var partRefs = ProjectRegionReferences.Collect(model, RegionTypeEnum.PartName);
        var elemSetRefs = ProjectRegionReferences.Collect(model, RegionTypeEnum.ElementSetName);
        var nodeSetRefs = ProjectRegionReferences.Collect(model, RegionTypeEnum.NodeSetName);
        var surfaceRefs = ProjectRegionReferences.Collect(model, RegionTypeEnum.SurfaceName);

        var removedPartNames = new List<string>();
        var removedPartIds = new HashSet<int>();
        foreach (var part in mesh.Parts.Values)
        {
            int remaining = part.Labels.Count(id => !toRemove.Contains(id));
            if (remaining == 0)
            {
                var uses = partRefs.GetValueOrDefault(part.Name) ?? [];
                if (uses.Count > 0)
                    throw new NotSupportedException(
                        $"Deleting these elements would empty part '{part.Name}', which is referenced by: " +
                        string.Join("; ", uses.Select(u => u.Description).Distinct().Take(10)));
                removedPartNames.Add(part.Name);
                removedPartIds.Add(part.PartId);
            }
        }

        // Compute surviving nodes.
        var survivingNodes = new HashSet<int>();
        foreach (var entry in mesh.Elements)
        {
            if (toRemove.Contains(entry.Key)) continue;
            foreach (int nodeId in entry.Value.NodeIds) survivingNodes.Add(nodeId);
        }

        // Validate surfaces that would become empty.
        var removedSurfaces = new List<string>();
        var updatedSurfaces = new List<string>();
        var surfaceRemainingFaces = new Dictionary<string, Dictionary<FeFaceName, int[]>>(StringComparer.OrdinalIgnoreCase);
        foreach (var surface in mesh.Surfaces.Values)
        {
            if (surface.Type == FeSurfaceType.Element && surface.ElementFaces != null)
            {
                var nextFaces = new Dictionary<FeFaceName, int[]>();
                bool changed = false;
                foreach (var entry in surface.ElementFaces)
                {
                    int[] before = ProjectElementSets.Resolve(mesh, mesh.ElementSets[entry.Value]);
                    int[] after = before.Where(id => !toRemove.Contains(id)).ToArray();
                    if (after.Length != before.Length) changed = true;
                    if (after.Length > 0) nextFaces[entry.Key] = after;
                }
                if (nextFaces.Count == 0)
                {
                    var uses = surfaceRefs.GetValueOrDefault(surface.Name) ?? [];
                    if (uses.Count > 0)
                        throw new NotSupportedException(
                            $"Deleting these elements would empty surface '{surface.Name}', which is referenced by: " +
                            string.Join("; ", uses.Select(u => u.Description).Distinct().Take(10)));
                    removedSurfaces.Add(surface.Name);
                }
                else if (changed)
                {
                    updatedSurfaces.Add(surface.Name);
                    surfaceRemainingFaces[surface.Name] = nextFaces;
                }
            }
            else if (surface.NodeSetName != null && mesh.NodeSets.TryGetValue(surface.NodeSetName, out var ns))
            {
                int remaining = ns.Labels.Count(survivingNodes.Contains);
                if (remaining == 0)
                {
                    var uses = surfaceRefs.GetValueOrDefault(surface.Name) ?? [];
                    if (uses.Count > 0)
                        throw new NotSupportedException(
                            $"Deleting these elements would empty node surface '{surface.Name}', which is referenced by: " +
                            string.Join("; ", uses.Select(u => u.Description).Distinct().Take(10)));
                    removedSurfaces.Add(surface.Name);
                }
            }
        }
        var removedSurfaceSet = removedSurfaces.ToHashSet(StringComparer.OrdinalIgnoreCase);

        // Validate user element sets & node sets that would become empty.
        var removedElementSets = new List<string>();
        var updatedElementSets = new List<string>();
        var surfaceBackedElemSetNames = mesh.Surfaces.Values
            .Where(s => s.ElementFaces != null)
            .SelectMany(s => s.ElementFaces!.Values)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var set in mesh.ElementSets.Values)
        {
            if (surfaceBackedElemSetNames.Contains(set.Name)) continue; // handled with surfaces
            int[] after = set.CreatedFromParts
                ? set.Labels.Where(pid => !removedPartIds.Contains(pid)).ToArray()
                : set.Labels.Where(id => !toRemove.Contains(id)).ToArray();
            if (after.Length == 0)
            {
                var uses = (elemSetRefs.GetValueOrDefault(set.Name) ?? []).Where(u => !u.Surface).ToList();
                if (uses.Count > 0)
                    throw new NotSupportedException(
                        $"Deleting these elements would empty element set '{set.Name}', which is referenced by: " +
                        string.Join("; ", uses.Select(u => u.Description).Distinct().Take(10)));
                removedElementSets.Add(set.Name);
            }
            else if (after.Length != set.Labels.Length)
            {
                updatedElementSets.Add(set.Name);
            }
        }

        var removedNodeSets = new List<string>();
        foreach (var set in mesh.NodeSets.Values)
        {
            int[] after = set.Labels.Where(survivingNodes.Contains).ToArray();
            if (after.Length == 0)
            {
                var uses = (nodeSetRefs.GetValueOrDefault(set.Name) ?? [])
                    .Where(u => !removedSurfaceSet.Any(sn => u.Description.EndsWith(": " + sn, StringComparison.OrdinalIgnoreCase)))
                    .ToList();
                if (uses.Count > 0)
                    throw new NotSupportedException(
                        $"Deleting these elements would empty node set '{set.Name}', which is referenced by: " +
                        string.Join("; ", uses.Select(u => u.Description).Distinct().Take(10)));
                removedNodeSets.Add(set.Name);
            }
        }

        // 2. Apply mutations cleanly.
        foreach (int id in toRemove) mesh.Elements.Remove(id);

        int removedNodesCount = 0;
        foreach (int nodeId in mesh.Nodes.Keys.Where(id => !survivingNodes.Contains(id)).ToArray())
        {
            mesh.Nodes.Remove(nodeId);
            removedNodesCount++;
        }

        foreach (string partName in removedPartNames) mesh.Parts.Remove(partName);
        foreach (var part in mesh.Parts.Values)
        {
            int[] nextLabels = part.Labels.Where(id => !toRemove.Contains(id)).ToArray();
            if (nextLabels.Length != part.Labels.Length)
            {
                part.Labels = nextLabels;
                part.NodeLabels = nextLabels.SelectMany(id => mesh.Elements[id].NodeIds).Distinct().Order().ToArray();
            }
        }

        // Update/remove surfaces and their backing sets.
        foreach (string surfaceName in removedSurfaces) mesh.Surfaces.Remove(surfaceName);
        foreach (var (surfaceName, nextFaces) in surfaceRemainingFaces)
        {
            var surface = mesh.Surfaces[surfaceName];
            var newElementFaces = new Dictionary<FeFaceName, string>();
            var faceNodes = new HashSet<int>();
            foreach (var (faceName, survivingIds) in nextFaces)
            {
                string existingSetName = surface.ElementFaces[faceName];
                var backing = mesh.ElementSets[existingSetName];
                // Always create/update a non-part element set when shrinking so shared sets stay clean.
                mesh.ElementSets[existingSetName] = new FeElementSet(existingSetName, survivingIds, false)
                {
                    Active = backing.Active,
                    Internal = backing.Internal,
                };
                if (!backing.Internal && !updatedElementSets.Contains(existingSetName, StringComparer.OrdinalIgnoreCase))
                    updatedElementSets.Add(existingSetName);
                newElementFaces[faceName] = existingSetName;
                foreach (int eid in survivingIds)
                    faceNodes.UnionWith(mesh.Elements[eid].GetNodeIdsFromFaceName(faceName));
            }
            surface.ElementFaces.Clear();
            foreach (var entry in newElementFaces) surface.AddElementFace(entry.Key, entry.Value);
            surface.FaceIds = null;
            if (surface.NodeSetName != null && mesh.NodeSets.TryGetValue(surface.NodeSetName, out var backingNs))
            {
                backingNs.Labels = faceNodes.Order().ToArray();
                mesh.UpdateNodeSetCenterOfGravity(backingNs);
            }
        }

        // Update/remove non-surface element sets.
        foreach (string setName in removedElementSets) mesh.ElementSets.Remove(setName);
        foreach (string setName in updatedElementSets)
        {
            var set = mesh.ElementSets[setName];
            set.Labels = set.CreatedFromParts
                ? set.Labels.Where(pid => !removedPartIds.Contains(pid)).ToArray()
                : set.Labels.Where(id => !toRemove.Contains(id)).ToArray();
        }
        // Clean up any orphaned internal surface backing element sets left empty.
        foreach (var set in mesh.ElementSets.Values.ToArray())
        {
            int[] after = set.CreatedFromParts
                ? set.Labels.Where(pid => !removedPartIds.Contains(pid)).ToArray()
                : set.Labels.Where(id => !toRemove.Contains(id)).ToArray();
            if (after.Length == 0) mesh.ElementSets.Remove(set.Name);
            else if (after.Length != set.Labels.Length) set.Labels = after;
        }

        // Update/remove node sets.
        foreach (string setName in removedNodeSets) mesh.NodeSets.Remove(setName);
        foreach (var set in mesh.NodeSets.Values.ToArray())
        {
            int[] after = set.Labels.Where(survivingNodes.Contains).ToArray();
            if (after.Length == 0) mesh.NodeSets.Remove(set.Name);
            else if (after.Length != set.Labels.Length)
            {
                set.Labels = after;
                mesh.UpdateNodeSetCenterOfGravity(set);
            }
        }

        RecomputeDerivedMeshProperties(mesh);

        // Keep identity arrays in sync with any removed sets/surfaces.
        var removedElemSetLookup = removedElementSets.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var removedNodeSetLookup = removedNodeSets.ToHashSet(StringComparer.OrdinalIgnoreCase);
        project = project with
        {
            NodeSetIdentities = project.NodeSetIdentities.Where(i => !removedNodeSetLookup.Contains(i.Name)).ToArray(),
            ElementSetIdentities = project.ElementSetIdentities.Where(i => !removedElemSetLookup.Contains(i.Name)).ToArray(),
            SurfaceIdentities = project.SurfaceIdentities.Where(i => !removedSurfaceSet.Contains(i.Name)).ToArray(),
        };

        ProjectEdits.SaveNew(destination, project);

        return new ElementDeleteResult(
            toRemove.Count,
            removedNodesCount,
            removedPartNames.ToArray(),
            updatedElementSets.ToArray(),
            removedElementSets.ToArray(),
            updatedSurfaces.ToArray(),
            removedSurfaces.ToArray());
    }

    private static void RecomputeDerivedMeshProperties(FeMesh mesh)
    {
        foreach (var set in mesh.NodeSets.Values) mesh.UpdateNodeSetCenterOfGravity(set);
        foreach (var surface in mesh.Surfaces.Values)
        {
            if (surface.Type == FeSurfaceType.Element && surface.ElementFaces != null)
            {
                double area = 0;
                foreach (var entry in surface.ElementFaces)
                {
                    if (!mesh.ElementSets.TryGetValue(entry.Value, out var elSet)) continue;
                    foreach (int id in ProjectElementSets.Resolve(mesh, elSet))
                    {
                        if (mesh.Elements.TryGetValue(id, out var element))
                        {
                            double faceArea = element.GetArea(entry.Key, mesh.Nodes);
                            if (double.IsFinite(faceArea) && faceArea > 0) area += faceArea;
                        }
                    }
                }
                if (double.IsFinite(area)) surface.Area = area;
            }
        }
    }

    private static readonly int[][] TetraCorners = [[0, 1, 2, 3], [1, 2, 0, 3], [2, 0, 1, 3], [3, 2, 1, 0]];
    private static readonly int[][] PyramidCorners = [[0, 1, 3, 4], [1, 2, 0, 4], [2, 3, 1, 4], [3, 0, 2, 4]];
    private static readonly int[][] WedgeCorners = [[0, 1, 2, 3], [1, 2, 0, 4], [2, 0, 1, 5], [3, 5, 4, 0], [4, 3, 5, 1], [5, 4, 3, 2]];
    private static readonly int[][] HexaCorners = [[0, 1, 3, 4], [1, 2, 0, 5], [2, 3, 1, 6], [3, 0, 2, 7], [4, 7, 5, 0], [5, 4, 6, 1], [6, 5, 7, 2], [7, 6, 4, 3]];

    private static double ComputeMinScaledJacobian(FeElement3D element, Dictionary<int, FeNode> nodes)
    {
        int[][]? corners = element switch
        {
            LinearTetraElement or ParabolicTetraElement => TetraCorners,
            LinearPyramidElement or ParabolicPyramidElement => PyramidCorners,
            LinearWedgeElement or ParabolicWedgeElement => WedgeCorners,
            LinearHexaElement or ParabolicHexaElement => HexaCorners,
            _ => null,
        };
        if (corners == null) return 1;
        double minJac = double.PositiveInfinity;
        foreach (int[] corner in corners)
        {
            var n0 = nodes[element.NodeIds[corner[0]]];
            var n1 = nodes[element.NodeIds[corner[1]]];
            var n2 = nodes[element.NodeIds[corner[2]]];
            var n3 = nodes[element.NodeIds[corner[3]]];
            double e1x = n1.X - n0.X, e1y = n1.Y - n0.Y, e1z = n1.Z - n0.Z;
            double e2x = n2.X - n0.X, e2y = n2.Y - n0.Y, e2z = n2.Z - n0.Z;
            double e3x = n3.X - n0.X, e3y = n3.Y - n0.Y, e3z = n3.Z - n0.Z;
            double l1 = Math.Sqrt(e1x * e1x + e1y * e1y + e1z * e1z);
            double l2 = Math.Sqrt(e2x * e2x + e2y * e2y + e2z * e2z);
            double l3 = Math.Sqrt(e3x * e3x + e3y * e3y + e3z * e3z);
            double denom = l1 * l2 * l3;
            if (denom <= 0) return -1;
            double det = e1x * (e2y * e3z - e2z * e3y)
                       - e1y * (e2x * e3z - e2z * e3x)
                       + e1z * (e2x * e3y - e2y * e3x);
            double jac = det / denom;
            if (jac < minJac) minJac = jac;
        }
        return minJac;
    }

    private static double ComputeEdgeAspectRatio(FeElement3D element, Dictionary<int, FeNode> nodes)
    {
        int[][]? corners = element switch
        {
            LinearTetraElement or ParabolicTetraElement => TetraCorners,
            LinearPyramidElement or ParabolicPyramidElement => PyramidCorners,
            LinearWedgeElement or ParabolicWedgeElement => WedgeCorners,
            LinearHexaElement or ParabolicHexaElement => HexaCorners,
            _ => null,
        };
        if (corners == null) return 1;
        double minLen = double.PositiveInfinity, maxLen = 0;
        foreach (int[] corner in corners)
        {
            var n0 = nodes[element.NodeIds[corner[0]]];
            for (int k = 1; k <= 3; k++)
            {
                var nk = nodes[element.NodeIds[corner[k]]];
                double dx = nk.X - n0.X, dy = nk.Y - n0.Y, dz = nk.Z - n0.Z;
                double len = Math.Sqrt(dx * dx + dy * dy + dz * dz);
                if (len < minLen) minLen = len;
                if (len > maxLen) maxLen = len;
            }
        }
        if (minLen <= 1e-15) return double.PositiveInfinity;
        return maxLen / minLen;
    }
}
