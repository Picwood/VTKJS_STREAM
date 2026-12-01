using CaeGlobals;
using CaeMesh;
using CaeModel;
using PrePoMax.Persistence;

namespace PrePoMax.Application;

public sealed record MeshAppendReport(
    int AddedNodes,
    int AddedElements,
    int NodeIdOffset,
    int ElementIdOffset,
    string[] AddedParts,
    Dictionary<string, string> RenamedParts,
    Dictionary<string, string> RenamedNodeSets,
    Dictionary<string, string> RenamedElementSets,
    Dictionary<string, string> RenamedSurfaces,
    string[] Warnings);

/// <summary>Appends a bounded INP, Medit MESH or Gmsh MSH 2.2 mesh into an existing model with explicit ID/name remapping.</summary>
public static class ProjectMeshAppend
{
    private const int MaxCombinedNodes = 10_000_000;
    private const int MaxCombinedElements = 10_000_000;
    private const int MaxCombinedParts = 512;

    public static MeshAppendReport AppendCopy(string sourceProject, string meshFilePath, string destinationProject,
                                              InpHistoryDialect historyDialect = InpHistoryDialect.Calculix)
    {
        if (!Enum.IsDefined(historyDialect))
            throw new ArgumentException("Choose Calculix or Abaqus INP history semantics.");
        var project = StaticProjectArchive.Open(sourceProject);
        var model = project.Model;
        if (model.CalculixUserKeywords?.Count > 0)
            throw new NotSupportedException("Appending meshes is unavailable while positional CalculiX user keywords are present.");
        var warnings = new List<string>();
        FeMesh incoming = ProjectMeshImport.ReadMeshFile(meshFilePath, message => { if (warnings.Count < 1000) warnings.Add(message); });
        if (incoming.Nodes.Count == 0 || incoming.Elements.Count == 0 || incoming.Parts.Count == 0)
            throw new InvalidDataException("The appended file does not contain a supported volume mesh.");

        var target = model.Mesh;
        if (target.Nodes.Count + incoming.Nodes.Count > MaxCombinedNodes ||
            target.Elements.Count + incoming.Elements.Count > MaxCombinedElements)
            throw new NotSupportedException("Combined mesh exceeds workspace node or element limits.");
        if (target.Parts.Count + incoming.Parts.Count > MaxCombinedParts)
            throw new NotSupportedException("Combined mesh exceeds the 512-part limit.");

        int nodeOffset = target.Nodes.Count == 0 ? 0 : target.Nodes.Keys.Max();
        int elementOffset = target.Elements.Count == 0 ? 0 : target.Elements.Keys.Max();
        int nextPartId = target.Parts.Count == 0 ? 1 : target.Parts.Values.Max(part => part.PartId) + 1;

        var occupiedNames = new HashSet<string>(target.GetAllMeshEntityNames(), StringComparer.OrdinalIgnoreCase);
        string AllocateUnique(string desired)
        {
            string baseName = string.IsNullOrWhiteSpace(desired) ? "Appended" : desired.Trim();
            if (occupiedNames.Add(baseName)) return baseName;
            int suffix = 2;
            string candidate;
            do candidate = $"{baseName}_{suffix++}";
            while (!occupiedNames.Add(candidate));
            return candidate;
        }

        // 1. Add incoming nodes with explicit ID offset — never welding coincident coordinates.
        foreach (var node in incoming.Nodes.Values.OrderBy(n => n.Id))
        {
            int newId = checked(node.Id + nodeOffset);
            target.Nodes.Add(newId, new FeNode(newId, node.X, node.Y, node.Z));
        }

        // 2. Remap incoming part IDs and names first so element PartId and CreatedFromParts sets stay coherent.
        var partIdMap = new Dictionary<int, int>();
        var renamedParts = new Dictionary<string, string>(StringComparer.Ordinal);
        var addedParts = new List<string>();
        var partNameMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var oldPart in incoming.Parts.Values)
        {
            int newPartId = nextPartId++;
            partIdMap[oldPart.PartId] = newPartId;
            string newPartName = AllocateUnique(oldPart.Name);
            partNameMap[oldPart.Name] = newPartName;
            addedParts.Add(newPartName);
            if (!newPartName.Equals(oldPart.Name, StringComparison.Ordinal))
                renamedParts[oldPart.Name] = newPartName;
        }

        // 3. Add remapped elements.
        foreach (var element in incoming.Elements.Values.OrderBy(e => e.Id))
        {
            int newId = checked(element.Id + elementOffset);
            int[] newNodes = element.NodeIds.Select(id => checked(id + nodeOffset)).ToArray();
            int newPartId = partIdMap[element.PartId];
            FeElement clone = CloneElement(element, newId, newPartId, newNodes);
            target.Elements.Add(newId, clone);
        }

        // 4. Add remapped MeshParts preserving element type formulations.
        foreach (var oldPart in incoming.Parts.Values)
        {
            int newPartId = partIdMap[oldPart.PartId];
            string newPartName = partNameMap[oldPart.Name];
            int[] newLabels = oldPart.Labels.Select(id => checked(id + elementOffset)).ToArray();
            int[] newNodeLabels = newLabels.SelectMany(id => target.Elements[id].NodeIds).Distinct().Order().ToArray();
            Type[] newElementTypes = newLabels.Select(id => target.Elements[id].GetType()).Distinct().ToArray();
            var newPart = new MeshPart(newPartName, newPartId, newNodeLabels, newLabels, newElementTypes)
            {
                Active = oldPart.Active,
                Visible = oldPart.Visible,
            };
            if (oldPart is MeshPart mp)
            {
                newPart.LinearTetraType = mp.LinearTetraType;
                newPart.LinearHexaType = mp.LinearHexaType;
                newPart.ParabolicTetraType = mp.ParabolicTetraType;
                newPart.ParabolicWedgeType = mp.ParabolicWedgeType;
                newPart.ParabolicHexaType = mp.ParabolicHexaType;
            }
            target.Parts.Add(newPart.Name, newPart);
        }

        // 5. Add remapped node sets (tracking old->new names for surface repair).
        var nodeSetMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var renamedNodeSets = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var set in incoming.NodeSets.Values)
        {
            string newName = AllocateUnique(set.Name);
            nodeSetMap[set.Name] = newName;
            if (!set.Internal && !newName.Equals(set.Name, StringComparison.Ordinal))
                renamedNodeSets[set.Name] = newName;
            int[] remappedLabels = set.Labels.Select(id => checked(id + nodeOffset)).ToArray();
            var copy = new FeNodeSet(newName, remappedLabels)
            {
                Active = set.Active,
                Internal = set.Internal,
            };
            target.UpdateNodeSetCenterOfGravity(copy);
            target.NodeSets.Add(copy.Name, copy);
        }

        // 6. Add remapped element sets (supporting both element ID sets and CreatedFromParts sets).
        var elementSetMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var renamedElementSets = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var set in incoming.ElementSets.Values)
        {
            string newName = AllocateUnique(set.Name);
            elementSetMap[set.Name] = newName;
            if (!set.Internal && !newName.Equals(set.Name, StringComparison.Ordinal))
                renamedElementSets[set.Name] = newName;
            int[] remappedLabels = set.CreatedFromParts
                ? set.Labels.Select(partId => partIdMap[partId]).ToArray()
                : set.Labels.Select(id => checked(id + elementOffset)).ToArray();
            var copy = new FeElementSet(newName, remappedLabels, set.CreatedFromParts)
            {
                Active = set.Active,
                Internal = set.Internal,
            };
            target.ElementSets.Add(copy.Name, copy);
        }

        // 7. Add remapped surfaces, updating every backing node-set and element-set reference.
        var renamedSurfaces = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var surface in incoming.Surfaces.Values)
        {
            string newName = AllocateUnique(surface.Name);
            if (!surface.Internal && !newName.Equals(surface.Name, StringComparison.Ordinal))
                renamedSurfaces[surface.Name] = newName;
            var copy = new FeSurface(newName)
            {
                Active = surface.Active,
                Internal = surface.Internal,
                Type = surface.Type,
                CreatedFrom = surface.CreatedFrom,
                Area = surface.Area,
                NodeSetName = surface.NodeSetName != null && nodeSetMap.TryGetValue(surface.NodeSetName, out var mappedNs)
                    ? mappedNs : surface.NodeSetName,
                CreatedFromNodeSetName = surface.CreatedFromNodeSetName != null && nodeSetMap.TryGetValue(surface.CreatedFromNodeSetName, out var mappedSrcNs)
                    ? mappedSrcNs : surface.CreatedFromNodeSetName,
                FaceIds = null, // Rebuilt from updated mesh visualization on demand
            };
            if (surface.ElementFaces != null)
            {
                foreach (var entry in surface.ElementFaces)
                {
                    string mappedSet = elementSetMap.TryGetValue(entry.Value, out var resolved) ? resolved : entry.Value;
                    copy.AddElementFace(entry.Key, mappedSet);
                }
            }
            target.Surfaces.Add(copy.Name, copy);
        }

        ProjectEdits.SaveNew(destinationProject, project);

        return new MeshAppendReport(
            incoming.Nodes.Count,
            incoming.Elements.Count,
            nodeOffset,
            elementOffset,
            addedParts.ToArray(),
            renamedParts,
            renamedNodeSets,
            renamedElementSets,
            renamedSurfaces,
            warnings.ToArray());
    }

    internal static FeElement CloneElement(FeElement source, int newId, int newPartId, int[] newNodeIds) => source switch
    {
        LinearTetraElement => new LinearTetraElement(newId, newPartId, newNodeIds),
        LinearHexaElement => new LinearHexaElement(newId, newPartId, newNodeIds),
        ParabolicTetraElement => new ParabolicTetraElement(newId, newPartId, newNodeIds),
        ParabolicWedgeElement => new ParabolicWedgeElement(newId, newPartId, newNodeIds),
        ParabolicHexaElement => new ParabolicHexaElement(newId, newPartId, newNodeIds),
        _ => throw new NotSupportedException($"Unsupported element topology: {source.GetType().Name}.")
    };
}
