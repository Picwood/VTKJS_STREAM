#nullable enable

using System.Collections.Generic;
using CaeGlobals;
using CaeMesh;

namespace CaeResults;

public partial class FeResults
{
    // Used only for private, validated static field selections. Share the node
    // map without retaining elements, history or the undeformed node copy.
    internal FeResults CreateIndexedFieldView() =>
        CreateIndexedFieldView(_fileName, _unitSystem, _mesh.Nodes, _nodeIdsLookUp);

    internal static FeResults CreateIndexedFieldView(string fileName, UnitSystem units,
                                                     Dictionary<int, FeNode> nodes, Dictionary<int, int>? lookup)
        => new FeResults(fileName, units)
    {
        _mesh = new FeMesh(MeshRepresentation.Results) { Nodes = nodes },
        _nodeIdsLookUp = lookup
    };

    internal long IndexedNodeLookupBytes => 64L + 24L * (_nodeIdsLookUp?.EnsureCapacity(0) ?? 0);
    internal IReadOnlyDictionary<int, int>? IndexedNodeLookup => _nodeIdsLookUp;
}
