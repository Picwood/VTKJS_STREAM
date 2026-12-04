using CaeMesh;
using Mustelem.Persistence;

namespace Mustelem.Application;

public sealed record MeshNodePick(string Mode, int ElementId, int[] TriangleNodes, double[] Point, double Angle = 30);
public sealed record MeshNodeArea(string Mode, int[] NodeIds, int[] ElementIds, bool CompletelyInside = true);

/// <summary>Node-target dispatch from the original controller, without its native UI dependency.</summary>
public static class ProjectMeshNodeSelection
{
    public const int MaximumNodes = 100000;

    public static int[] Initial(string path, string? name) => Initial(StaticProjectArchive.Open(path).Model.Mesh, name);
    public static int[] Initial(FeMesh mesh, string? name) => name == null ? [] : Bounded(mesh.NodeSets.Values
        .SingleOrDefault(set => !set.Internal && set.Name.Equals(name, StringComparison.OrdinalIgnoreCase))?.Labels
        ?? throw new ArgumentException("Select an existing user node set."));

    public static int[] Universe(string path) => Universe(StaticProjectArchive.Open(path).Model.Mesh);
    public static int[] Universe(FeMesh mesh) => Bounded(mesh.Parts.Values.Where(p => p.Visible && p.Active).SelectMany(p => p.NodeLabels));

    public static int[] Ids(string path, string expression) => Ids(StaticProjectArchive.Open(path).Model.Mesh, expression);
    public static int[] Ids(FeMesh mesh, string expression)
    {
        var ids = MeshIdSelection.Parse(expression, "node");
        if (ids.Any(id => !mesh.Nodes.ContainsKey(id))) throw new ArgumentException("Unknown mesh node.");
        var visible = mesh.Parts.Values.Where(p => p.Visible && p.Active).SelectMany(p => p.NodeLabels).ToHashSet();
        return ids.Where(visible.Contains).ToArray();
    }

    public static int[] Pick(string path, MeshNodePick pick) => Pick(StaticProjectArchive.Open(path).Model.Mesh, pick);
    public static int[] Pick(FeMesh mesh, MeshNodePick pick)
    {
        if (pick == null || pick.Point is not { Length: 3 } || pick.Point.Any(v => !double.IsFinite(v)) ||
            pick.TriangleNodes is not { Length: 3 } || pick.TriangleNodes.Distinct().Count() != 3 ||
            !double.IsFinite(pick.Angle) || pick.Angle < 0 || pick.Angle > 180)
            throw new ArgumentException("Select a mesh primitive with a finite point and angle between 0 and 180 degrees.");
        if (!mesh.Elements.TryGetValue(pick.ElementId, out var element)) throw new ArgumentException("Unknown picked element.");
        var part = mesh.GetPartContainingElementId(pick.ElementId);
        if (part == null || !part.Visible || !part.Active) throw new ArgumentException("The picked part is hidden or inactive.");
        // PMA stores the mesh, not visualization caches. Rebuild the same production topology used by the original UI.
        if (part.Visualization.Cells == null || part.Visualization.CellIdsByFace == null || part.Visualization.CellNeighboursOverCellEdge == null)
            mesh.ExtractPartVisualization(part, false, Globals.EdgeAngle);
        if (!mesh.TryGetVisualizationFaceNodeIds(pick.ElementId, pick.TriangleNodes, out int[] face))
            throw new ArgumentException("The rendered triangle does not identify an exterior mesh face.");
        int[] result = pick.Mode switch
        {
            "node" => [mesh.GetCellFaceNodeIdClosestToPoint(pick.Point, face)],
            "element" => element.NodeIds,
            "part" => part.NodeLabels,
            "face" => mesh.GetSurfaceNodeIds(pick.ElementId, face),
            "face-angle" => mesh.GetSurfaceByAngleNodeIds(pick.ElementId, face, pick.Angle),
            "edge" => mesh.GetEdgeNodeIds(pick.ElementId, ClosestEdge(mesh, face, pick.Point)),
            "edge-angle" => mesh.GetEdgeByAngleNodeIds(pick.ElementId, ClosestEdge(mesh, face, pick.Point), pick.Angle),
            _ => throw new ArgumentException("Choose Node, Element, Edge, Face, Edge angle, Face angle or Part for picking.")
        };
        if (result == null || result.Length == 0) throw new ArgumentException("No mesh topology was resolved for this pick. Try another mesh edge or face.");
        return Bounded(result);
    }

    // Element targets follow the original controller: resolve the pick to nodes, then keep the elements
    // that hold one of those nodes (Node), an edge of them (Edge modes) or a whole face of them (Face modes).
    public static int[] PickElements(FeMesh mesh, MeshNodePick pick)
    {
        if (pick?.Mode is "element" or "part")
        {
            Pick(mesh, pick);   // Same validation of the seed, part visibility and exterior face.
            return Bounded(pick.Mode == "element" ? [pick.ElementId] : mesh.GetPartContainingElementId(pick.ElementId).Labels);
        }
        int[] nodes = Pick(mesh, pick!);
        bool edge = pick!.Mode is "edge" or "edge-angle", face = pick.Mode is "face" or "face-angle";
        return VisibleElements(mesh, mesh.GetElementIdsFromNodeIds(nodes, edge, face, false));
    }

    // Face targets follow the original controller's GetVisualizationFaceIdsAtPoint. A face ID is
    // elementId * 10 + VTK cell index, as in Prepomac's own surface selection.
    public static int[] PickFaces(FeMesh mesh, MeshNodePick pick)
    {
        EnsureVisualization(mesh);
        int[] nodes = Pick(mesh, pick);
        var (edge, face, whole) = pick.Mode switch
        {
            "node" => (false, false, false),
            "element" => (false, false, true),
            "edge" or "edge-angle" => (true, false, false),
            "face" or "face-angle" or "part" => (false, true, false),
            _ => throw new ArgumentException("Unknown selection mode.")
        };
        int[] elements = VisibleElements(mesh, mesh.GetElementIdsFromNodeIds(nodes, edge, face, whole));
        // An element selection takes the faces of that element; the other modes keep the faces carrying the
        // picked edge (two or three nodes) or face (three or four nodes) or, for Node, touching the node.
        return VisualizationFaces(mesh, nodes, elements, edge, face || whole);
    }

    /// <summary>Exterior faces of the given elements whose nodes cover an edge or face of the given nodes.</summary>
    internal static int[] VisualizationFaces(FeMesh mesh, int[] nodes, int[] elements, bool edge, bool face)
    {
        EnsureVisualization(mesh);
        if (nodes.Length == 0 || elements.Length == 0) return [];
        return Bounded(mesh.GetVisualizationFaceIds(nodes, elements, edge, face, FrontBackBothFaceSideEnum.Both)
            .Where(id => mesh.Elements.TryGetValue(id / 10, out var element) && element is FeElement3D));
    }

    public static int[] UniverseFaces(FeMesh mesh)
    {
        var parts = mesh.Parts.Values.Where(p => p.Visible && p.Active).ToArray();
        return VisualizationFaces(mesh, parts.SelectMany(p => p.NodeLabels).Distinct().ToArray(), parts.SelectMany(p => p.Labels).ToArray(), false, true);
    }

    public static int[] InitialFaces(FeMesh mesh, string? name)
    {
        if (name == null) return [];
        var surface = mesh.Surfaces.Values.SingleOrDefault(item => !item.Internal && item.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException("Select an existing surface.");
        if (surface.Type != FeSurfaceType.Element || surface.ElementFaces == null)
            throw new ArgumentException("This surface is defined by nodes. Edit its node set instead; only element-face surfaces are selected by face.");
        return Bounded(surface.ElementFaces.SelectMany(entry => ProjectElementSets.Resolve(mesh, mesh.ElementSets[entry.Value])
            .Select(id => id * 10 + FeElement.VtkCellIdFromFaceName(entry.Key))));
    }

    /// <summary>Nodes of each face, in the order of <paramref name="faces"/>, for highlighting.</summary>
    public static int[][] FaceNodes(FeMesh mesh, int[] faces) => faces.Select(id =>
        mesh.Elements.TryGetValue(id / 10, out var element) && element is FeElement3D
            ? element.GetNodeIdsFromFaceName(FeElement.FaceNameFromVtkCellId(id % 10))
            : throw new ArgumentException("Unknown mesh face.")).ToArray();

    public static ProjectElementFace[] ElementFaces(FeMesh mesh, int[] faces)
    {
        FaceNodes(mesh, faces);   // Validates every face ID against its element.
        return faces.Distinct().Select(id => new ProjectElementFace(id / 10, FeElement.FaceNameFromVtkCellId(id % 10).ToString())).ToArray();
    }

    private static void EnsureVisualization(FeMesh mesh)
    {
        // GetVisualizationFaceIds walks every part; build the caches PMA does not store, once per loaded mesh.
        foreach (var part in mesh.Parts.Values)
            if (part.Visualization.Cells == null || part.Visualization.CellIds == null || part.Visualization.CellIdsByFace == null ||
                part.Visualization.CellNeighboursOverCellEdge == null)
                mesh.ExtractPartVisualization(part, false, Globals.EdgeAngle);
    }

    public static int[] InitialElements(FeMesh mesh, string? name) => name == null ? [] : Bounded(ProjectElementSets.Resolve(mesh,
        mesh.ElementSets.Values.SingleOrDefault(set => !set.Internal && set.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
        ?? throw new ArgumentException("Select an existing user element set.")));

    public static int[] UniverseElements(FeMesh mesh) => Bounded(mesh.Parts.Values.Where(p => p.Visible && p.Active).SelectMany(p => p.Labels));

    public static int[] ElementIds(FeMesh mesh, string expression)
    {
        var ids = MeshIdSelection.Parse(expression, "element");
        if (ids.Any(id => !mesh.Elements.ContainsKey(id))) throw new ArgumentException("Unknown mesh element.");
        return VisibleElements(mesh, ids);
    }

    internal static int[] VisibleElements(FeMesh mesh, IEnumerable<int> elements)
    {
        var visible = mesh.Parts.Values.Where(p => p.Visible && p.Active).SelectMany(p => p.Labels).ToHashSet();
        return Bounded(elements.Where(visible.Contains));
    }

    public static int[] Area(string path, MeshNodeArea area) => Area(StaticProjectArchive.Open(path).Model.Mesh, area);
    public static int[] Area(FeMesh mesh, MeshNodeArea area)
    {
        if (area == null || area.NodeIds == null || area.ElementIds == null ||
            area.NodeIds.Length > MaximumNodes || area.ElementIds.Length > MaximumNodes ||
            area.NodeIds.Any(id => !mesh.Nodes.ContainsKey(id)) || area.ElementIds.Any(id => !mesh.Elements.ContainsKey(id)))
            throw new ArgumentException("The area contains invalid mesh IDs or exceeds 100000 items.");
        var parts = mesh.Parts.Values.Where(p => p.Visible && p.Active).ToArray();
        var visibleNodes = parts.SelectMany(p => p.NodeLabels).ToHashSet();
        var visibleElements = parts.SelectMany(p => p.Labels).ToHashSet();
        var nodes = area.NodeIds.Where(visibleNodes.Contains).ToHashSet();
        var elements = area.ElementIds.Where(visibleElements.Contains).ToArray();
        return area.Mode switch
        {
            "node" => Bounded(nodes),
            // Original GetNodeIdsFromFrustum keeps elements whose complete node list lies inside.
            "element" => Bounded(elements.Where(id => mesh.Elements[id].NodeIds.All(nodes.Contains)).SelectMany(id => mesh.Elements[id].NodeIds)),
            "part" => Bounded(parts.Where(p => p.Labels.Intersect(elements).Any()).SelectMany(p => p.NodeLabels)),
            _ => throw new ArgumentException("Rectangle selection is supported in Node, Element and Part modes. Pick a point for edges, faces and angles.")
        };
    }

    // Use the face perimeter, never a diagonal introduced by renderer triangulation.
    private static int[] ClosestEdge(FeMesh mesh, int[] face, double[] point)
    {
        int corners = face.Length switch { 3 or 6 => 3, 4 or 8 => 4, _ => throw new NotSupportedException("Unsupported mesh face topology.") };
        double best = double.PositiveInfinity;
        int[]? selected = null;
        for (int i = 0; i < corners; i++)
        {
            int[] edge = face.Length == corners ? [face[i], face[(i + 1) % corners]] : [face[i], face[corners + i], face[(i + 1) % corners]];
            double distance = double.PositiveInfinity;
            for (int j = 0; j < edge.Length - 1; j++)
            {
                var a = mesh.Nodes[edge[j]].Coor;
                var b = mesh.Nodes[edge[j + 1]].Coor;
                double length = Enumerable.Range(0, 3).Sum(k => (b[k] - a[k]) * (b[k] - a[k]));
                if (length == 0) continue;
                double t = Math.Clamp(Enumerable.Range(0, 3).Sum(k => (point[k] - a[k]) * (b[k] - a[k])) / length, 0, 1);
                distance = Math.Min(distance, Enumerable.Range(0, 3).Sum(k => Math.Pow(point[k] - a[k] - t * (b[k] - a[k]), 2)));
            }
            if (distance < best) { best = distance; selected = edge; }
        }
        return selected ?? throw new ArgumentException("The selected face has no nondegenerate edge.");
    }

    private static int[] Bounded(IEnumerable<int> nodes)
    {
        var result = nodes.Distinct().Take(MaximumNodes + 1).Order().ToArray();
        if (result.Length > MaximumNodes) throw new NotSupportedException("Interactive selection supports at most 100000 items.");
        return result;
    }
}
