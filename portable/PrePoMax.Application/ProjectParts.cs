using CaeGlobals;
using CaeMesh;
using CaeModel;
using PrePoMax.Persistence;

namespace PrePoMax.Application;

public sealed record PartSummary(string Name, int PartId, int Elements, int Nodes, bool Active,
    string ElementTypes, double[] Bounds);

/// <summary>Mesh part inspection, activation toggling and safe reference-preserving renaming.</summary>
public static class ProjectParts
{
    public static PartSummary[] List(string path) => List(StaticProjectArchive.Open(path).Model);

    public static PartSummary[] List(FeModel model)
    {
        var mesh = model.Mesh;
        return mesh.Parts.Values.Select(part =>
        {
            var types = new List<string>();
            if (part is MeshPart mp)
            {
                if (mp.LinearTetraType != FeElementTypeLinearTetra.None) types.Add(mp.LinearTetraType.ToString());
                if (mp.LinearHexaType != FeElementTypeLinearHexa.None) types.Add(mp.LinearHexaType.ToString());
                if (mp.ParabolicTetraType != FeElementTypeParabolicTetra.None) types.Add(mp.ParabolicTetraType.ToString());
                if (mp.ParabolicWedgeType != FeElementTypeParabolicWedge.None) types.Add(mp.ParabolicWedgeType.ToString());
                if (mp.ParabolicHexaType != FeElementTypeParabolicHexa.None) types.Add(mp.ParabolicHexaType.ToString());
            }
            double[] bounds = ComputeBounds(mesh, part);
            return new PartSummary(part.Name, part.PartId, part.Labels.Length, part.NodeLabels.Length,
                part.Active, types.Count > 0 ? string.Join(", ", types) : "Solid", bounds);
        }).ToArray();
    }

    public static void SetActiveCopy(string source, string destination, string name, bool active)
    {
        var project = ProjectRegionReferences.Editable(source);
        var mesh = project.Model.Mesh;
        var part = Find(mesh, name);
        if (!active && mesh.Parts.Values.Count(p => p.Active && !p.Name.Equals(part.Name, StringComparison.OrdinalIgnoreCase)) == 0)
            throw new ArgumentException("At least one mesh part must remain active. Use the visibility eye toggle to hide it in the viewport.");
        part.Active = active;
        ProjectEdits.SaveNew(destination, project);
    }

    public static void RenameCopy(string source, string destination, string name, string newName)
    {
        var project = ProjectRegionReferences.Editable(source);
        var model = project.Model;
        var part = Find(model.Mesh, name);
        ProjectRegionReferences.ValidateName(newName);
        if (!NamedClass.CheckName(newName, null))
            throw new ArgumentException("Enter a valid part name.");
        if (!part.Name.Equals(newName, StringComparison.OrdinalIgnoreCase) &&
            model.Mesh.GetAllMeshEntityNames().Any(existing => existing.Equals(newName, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("Part names must be unique across mesh entities, ignoring case.");
        string previousName = part.Name;
        var uses = ProjectRegionReferences.Collect(model, RegionTypeEnum.PartName).GetValueOrDefault(previousName) ?? [];
        part.Name = newName;
        model.Mesh.Parts.Replace(previousName, newName, part);
        foreach (var use in uses) use.Rename(newName);
        ProjectEdits.SaveNew(destination, project);
    }

    private static BasePart Find(FeMesh mesh, string name) =>
        mesh.Parts.Values.SingleOrDefault(part => part.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
        ?? throw new ArgumentException("Select an existing mesh part.");

    private static double[] ComputeBounds(FeMesh mesh, BasePart part)
    {
        if (part.NodeLabels == null || part.NodeLabels.Length == 0) return [0, 0, 0, 0, 0, 0];
        double minX = double.PositiveInfinity, maxX = double.NegativeInfinity;
        double minY = double.PositiveInfinity, maxY = double.NegativeInfinity;
        double minZ = double.PositiveInfinity, maxZ = double.NegativeInfinity;
        foreach (int id in part.NodeLabels)
        {
            if (!mesh.Nodes.TryGetValue(id, out var node)) continue;
            if (node.X < minX) minX = node.X;
            if (node.X > maxX) maxX = node.X;
            if (node.Y < minY) minY = node.Y;
            if (node.Y > maxY) maxY = node.Y;
            if (node.Z < minZ) minZ = node.Z;
            if (node.Z > maxZ) maxZ = node.Z;
        }
        return double.IsFinite(minX) ? [minX, maxX, minY, maxY, minZ, maxZ] : [0, 0, 0, 0, 0, 0];
    }
}
