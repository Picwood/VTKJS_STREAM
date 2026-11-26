using CaeMesh;

namespace PrePoMax.Application;

// The renderer needs node coordinates and exterior faces, independent of the
// full volume mesh and its derived adjacency, edge and region data.
internal sealed record ScenePart(string Name, int[][] Cells, int[] CellIds);

internal sealed class SceneTopology(Dictionary<int, FeNode> nodes, ScenePart[] parts)
{
    internal IReadOnlyDictionary<int, FeNode> Nodes => nodes;
    internal ScenePart[] Parts { get; } = parts;

    internal SceneTopology(FeMesh mesh) : this(mesh.Nodes, mesh.Parts.Values.Select(part =>
        new ScenePart(part.Name, part.Visualization?.Cells ?? [], part.Visualization?.CellIds ?? [])).ToArray()) { }

    // Estimate retained storage from actual capacities and array lengths. Allow
    // for 64-bit object headers, alignment and dictionary entry bookkeeping.
    internal long EstimateBytes()
    {
        long bytes = 4096 + 64L * nodes.EnsureCapacity(0);
        foreach (var part in Parts)
        {
            bytes += 192L + 2L * part.Name.Length + 8L * part.Cells.Length + 4L * part.CellIds.Length;
            foreach (var cell in part.Cells) bytes += 32L + 4L * (cell?.Length ?? 0);
        }
        return bytes;
    }
}
