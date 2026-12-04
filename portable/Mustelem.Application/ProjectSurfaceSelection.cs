using CaeMesh;

namespace Mustelem.Application;

public sealed record ProjectSurfaceFloodResult(
    ProjectElementFace[] Faces,
    int[][] FaceNodes,
    int[] NodeIds,
    int[] ElementIds,
    int Count);

/// <summary>
/// Topology-aware surface and face selection utilities for CAD/solid/shell meshes
/// using dot-product normal angle tolerance across exterior shared edges.
/// </summary>
public static class ProjectSurfaceSelection
{
    public const int MaxFloodFaces = 25000;

    /// <summary>
    /// Flood-selects connected exterior element faces starting at the picked triangle
    /// whose face normals lie within <paramref name="featureAngleDeg"/> (n_a · n_b >= cos theta).
    /// </summary>
    public static ProjectSurfaceFloodResult FloodFacesByAngle(
        FeMesh mesh,
        int elementId,
        int[] triangleNodeIds,
        double featureAngleDeg)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        if (!double.IsFinite(featureAngleDeg) || featureAngleDeg is < 0 or > 180)
            throw new ArgumentOutOfRangeException(nameof(featureAngleDeg), "Feature angle must be between 0 and 180 degrees.");
        if (triangleNodeIds == null || triangleNodeIds.Length != 3 || triangleNodeIds.Distinct().Count() != 3)
            throw new ArgumentException("A picked triangle requires three distinct source nodes.", nameof(triangleNodeIds));
        if (!mesh.Elements.TryGetValue(elementId, out var seedElement))
            throw new ArgumentException("Unknown element ID for face selection.", nameof(elementId));

        FeFaceName seedFace = ResolveFaceName(seedElement, triangleNodeIds);
        if (seedElement.Dimension == 3 && !IsBoundaryFace(mesh, elementId, seedFace))
            throw new ArgumentException("The picked face is not an exterior boundary face.", nameof(triangleNodeIds));

        var seedKey = (elementId, seedFace);
        var selected = new HashSet<(int ElementId, FeFaceName Face)> { seedKey };
        var queue = new Queue<(int ElementId, FeFaceName Face)>();
        queue.Enqueue(seedKey);
        double minCosTheta = Math.Cos(featureAngleDeg * Math.PI / 180.0) - 1e-10;

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            var curElem = mesh.Elements[current.ElementId];
            int[] curCorners = CornerNodes(curElem.GetNodeIdsFromFaceName(current.Face));
            mesh.GetElementFaceNormal(current.ElementId, current.Face, out double[] curNormal);
            NormalizeInPlace(curNormal);

            for (int edgeIdx = 0; edgeIdx < curCorners.Length; edgeIdx++)
            {
                int[] edge = [curCorners[edgeIdx], curCorners[(edgeIdx + 1) % curCorners.Length]];
                foreach (int adjElemId in mesh.GetElementIdsFromNodeIds(edge, true, false, false, curElem.PartId))
                {
                    if (!mesh.Elements.TryGetValue(adjElemId, out var adjElem)) continue;
                    foreach (FeFaceName adjFace in ValidFaces(adjElem))
                    {
                        var candidate = (adjElemId, adjFace);
                        if (selected.Contains(candidate)) continue;
                        if (adjElem.Dimension == 3 && !IsBoundaryFace(mesh, adjElemId, adjFace)) continue;
                        int[] adjCorners = CornerNodes(adjElem.GetNodeIdsFromFaceName(adjFace));
                        if (!HasUndirectedEdge(adjCorners, edge[0], edge[1])) continue;
                        mesh.GetElementFaceNormal(adjElemId, adjFace, out double[] adjNormal);
                        NormalizeInPlace(adjNormal);
                        double dot = curNormal[0] * adjNormal[0] + curNormal[1] * adjNormal[1] + curNormal[2] * adjNormal[2];
                        if (dot < minCosTheta) continue;
                        selected.Add(candidate);
                        if (selected.Count > MaxFloodFaces)
                            throw new ArgumentException($"Feature-angle flood exceeds {MaxFloodFaces} faces.", nameof(featureAngleDeg));
                        queue.Enqueue(candidate);
                    }
                }
            }
        }

        var ordered = selected.OrderBy(item => item.ElementId).ThenBy(item => item.Face).ToArray();
        var faces = ordered.Select(item => new ProjectElementFace(item.ElementId, item.Face.ToString())).ToArray();
        var faceNodes = ordered.Select(item => CornerNodes(mesh.Elements[item.ElementId].GetNodeIdsFromFaceName(item.Face))).ToArray();
        var nodeIds = ordered.SelectMany(item => mesh.Elements[item.ElementId].GetNodeIdsFromFaceName(item.Face)).Distinct().Order().ToArray();
        var elementIds = ordered.Select(item => item.ElementId).Distinct().Order().ToArray();
        return new ProjectSurfaceFloodResult(faces, faceNodes, nodeIds, elementIds, faces.Length);
    }

    private static FeFaceName ResolveFaceName(FeElement element, int[] triangleNodeIds)
    {
        var picked = triangleNodeIds.ToHashSet();
        if (picked.Any(id => !element.NodeIds.Contains(id)))
            throw new ArgumentException("The picked triangle does not belong to the element.", nameof(triangleNodeIds));
        if (element.Dimension == 2) return FeFaceName.S2;
        var matches = ValidFaces(element).Where(face => picked.IsSubsetOf(element.GetNodeIdsFromFaceName(face))).ToArray();
        if (matches.Length != 1)
            throw new ArgumentException("The picked triangle does not uniquely identify a solid element face.", nameof(triangleNodeIds));
        return matches[0];
    }

    private static bool IsBoundaryFace(FeMesh mesh, int elementId, FeFaceName face)
    {
        int[] nodes = mesh.Elements[elementId].GetNodeIdsFromFaceName(face);
        return mesh.GetElementIdsFromNodeIds(nodes, false, true, false)
            .Count(id => mesh.Elements.TryGetValue(id, out var el) && el.Dimension == 3) == 1;
    }

    private static IEnumerable<FeFaceName> ValidFaces(FeElement element)
    {
        if (element.Dimension == 2)
        {
            yield return FeFaceName.S2;
            yield break;
        }
        foreach (FeFaceName face in Enum.GetValues<FeFaceName>().Where(f => f != FeFaceName.Empty))
        {
            bool supported = true;
            try { element.GetNodeIdsFromFaceName(face); }
            catch (NotSupportedException) { supported = false; }
            if (supported) yield return face;
        }
    }

    private static int[] CornerNodes(int[] nodes) => nodes.Length switch
    {
        3 or 4 => nodes,
        6 or 15 => nodes.Take(3).ToArray(),
        8 or 20 => nodes.Take(4).ToArray(),
        _ => nodes.Take(Math.Min(4, nodes.Length)).ToArray()
    };

    private static bool HasUndirectedEdge(int[] corners, int a, int b)
    {
        for (int i = 0; i < corners.Length; i++)
        {
            int u = corners[i];
            int v = corners[(i + 1) % corners.Length];
            if ((u == a && v == b) || (u == b && v == a)) return true;
        }
        return false;
    }

    private static void NormalizeInPlace(double[] n)
    {
        double len = Math.Sqrt(n[0] * n[0] + n[1] * n[1] + n[2] * n[2]);
        if (!(len > 0)) throw new InvalidDataException("Degenerate face normal encountered.");
        n[0] /= len; n[1] /= len; n[2] /= len;
    }
}
