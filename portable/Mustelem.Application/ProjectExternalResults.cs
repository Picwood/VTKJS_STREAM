using CaeGlobals;
using CaeMesh;
using CaeModel;
using CaeResults;
using Mustelem.Persistence;

namespace Mustelem.Application;

/// <summary>Attach externally computed FRD/DAT results or open standalone FRD result archives with strict validation.</summary>
public static class ProjectExternalResults
{
    private const long MaxUploadBytes = 1024L * 1024 * 1024;

    public static void AttachCopy(string source, string destination, string frdPath, string? datPath = null)
    {
        if (new FileInfo(frdPath).Length is <= 0 or > MaxUploadBytes)
            throw new InvalidDataException("Upload a nonempty FRD file of at most 1024 MiB.");
        byte[]? datBytes = null;
        if (datPath != null) datBytes = ValidateDatFile(datPath);

        var project = StaticProjectArchive.Open(source);
        string temporary = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(destination))!,
            ".results-" + Guid.NewGuid().ToString("N") + ".pma");
        try
        {
            // Existing DAT/binary fields describe the previous run and must not survive FRD replacement unless newly supplied.
            StaticProjectArchive.Save(temporary, project.Model, File.ReadAllBytes(frdPath), dat: datBytes,
                geometrySource: project.GeometrySource, materialIdentities: project.MaterialIdentities,
                sectionIdentities: project.SectionIdentities, nodeSetIdentities: project.NodeSetIdentities,
                elementSetIdentities: project.ElementSetIdentities, surfaceIdentities: project.SurfaceIdentities);
            if (ProjectResults.List(temporary).Length == 0)
                throw new InvalidDataException("The FRD contains no supported static nodal fields.");
            if (datBytes != null) _ = ProjectHistoryResults.List(temporary);
            File.Move(temporary, destination, overwrite: false);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    public static void AttachDatCopy(string source, string destination, string datPath)
    {
        byte[] datBytes = ValidateDatFile(datPath);
        var project = StaticProjectArchive.Open(source);
        string temporary = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(destination))!,
            ".results-dat-" + Guid.NewGuid().ToString("N") + ".pma");
        try
        {
            StaticProjectArchive.Save(temporary, project.Model, frd: project.Frd, dat: datBytes,
                binaryResults: project.BinaryResults, geometrySource: project.GeometrySource,
                materialIdentities: project.MaterialIdentities, sectionIdentities: project.SectionIdentities,
                nodeSetIdentities: project.NodeSetIdentities, elementSetIdentities: project.ElementSetIdentities,
                surfaceIdentities: project.SurfaceIdentities);
            var catalog = ProjectHistoryResults.List(temporary);
            if (catalog.Series.Length == 0)
                throw new InvalidDataException("The DAT file contains no readable history output series.");
            File.Move(temporary, destination, overwrite: false);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    /// <summary>Opens a standalone FRD (with optional companion DAT) as an inspectable project preserving exact node/element IDs.</summary>
    public static void OpenStandaloneFrdCopy(string destination, string frdPath, string? datPath = null, string? modelName = null)
    {
        if (new FileInfo(frdPath).Length is <= 0 or > MaxUploadBytes)
            throw new InvalidDataException("Upload a nonempty FRD file of at most 1024 MiB.");
        byte[] frdBytes = File.ReadAllBytes(frdPath);
        byte[]? datBytes = datPath != null ? ValidateDatFile(datPath) : null;

        var results = FrdFileReader.Read(frdPath)
            ?? throw new InvalidDataException("Standalone FRD results could not be read.");
        var resultMesh = results.Mesh;
        if (resultMesh == null || resultMesh.Nodes.Count == 0 || resultMesh.Elements.Count == 0)
            throw new InvalidDataException("Standalone FRD contains no readable mesh geometry.");

        var nodes = new Dictionary<int, FeNode>(resultMesh.Nodes.Count);
        foreach (var kvp in resultMesh.Nodes)
        {
            var n = kvp.Value;
            if (!double.IsFinite(n.X) || !double.IsFinite(n.Y) || !double.IsFinite(n.Z))
                throw new InvalidDataException("Standalone FRD contains non-finite node coordinates.");
            nodes.Add(n.Id, new FeNode(n.Id, n.X, n.Y, n.Z));
        }

        var elements = new Dictionary<int, FeElement>(resultMesh.Elements.Count);
        foreach (var kvp in resultMesh.Elements)
        {
            FeElement cloned = kvp.Value switch
            {
                LinearTetraElement e => new LinearTetraElement(e.Id, e.NodeIds.ToArray()),
                LinearWedgeElement e => new LinearWedgeElement(e.Id, e.NodeIds.ToArray()),
                LinearHexaElement e => new LinearHexaElement(e.Id, e.NodeIds.ToArray()),
                ParabolicTetraElement e => new ParabolicTetraElement(e.Id, e.NodeIds.ToArray()),
                ParabolicWedgeElement e => new ParabolicWedgeElement(e.Id, e.NodeIds.ToArray()),
                ParabolicHexaElement e => new ParabolicHexaElement(e.Id, e.NodeIds.ToArray()),
                LinearTriangleElement e => new LinearTriangleElement(e.Id, e.NodeIds.ToArray()),
                ParabolicTriangleElement e => new ParabolicTriangleElement(e.Id, e.NodeIds.ToArray()),
                LinearQuadrilateralElement e => new LinearQuadrilateralElement(e.Id, e.NodeIds.ToArray()),
                ParabolicQuadrilateralElement e => new ParabolicQuadrilateralElement(e.Id, e.NodeIds.ToArray()),
                _ => throw new NotSupportedException($"Standalone FRD element type '{kvp.Value.GetType().Name}' is not supported yet.")
            };
            elements.Add(cloned.Id, cloned);
        }

        string safeName = string.IsNullOrWhiteSpace(modelName)
            ? Path.GetFileNameWithoutExtension(frdPath)
            : modelName.Trim();
        if (string.IsNullOrWhiteSpace(safeName) || safeName.Length > 100) safeName = "Standalone FRD";

        var model = new FeModel(safeName, null, false);
        model.Properties.ModelSpace = ModelSpaceEnum.ThreeD;
        var mesh = new FeMesh(nodes, elements, MeshRepresentation.Mesh);
        model.SetMesh(mesh);
        mesh.NodeSets.Add("ALLNODES", new FeNodeSet("ALLNODES", nodes.Keys.Order().ToArray()));

        var material = new Material("STANDALONE_MATERIAL");
        material.AddProperty(new Elastic([[210000d, 0.3d, 0d]]));
        model.Materials.Add(material.Name, material);
        int partIdx = 0;
        foreach (var part in mesh.Parts.Values)
        {
            if (part.PartType == PartType.Shell)
            {
                string secName = "shell-" + ++partIdx;
                model.Sections.Add(secName, new ShellSection(secName, material.Name, part.Name, RegionTypeEnum.PartName, 1, false));
            }
            else
            {
                string secName = "solid-" + ++partIdx;
                model.Sections.Add(secName, new SolidSection(secName, material.Name, part.Name, RegionTypeEnum.PartName, 1, false));
            }
        }
        var step = new StaticStep("result-step", false);
        step.AddFieldOutput(new NodalFieldOutput("displacement", NodalFieldVariable.U));
        step.AddFieldOutput(new ElementFieldOutput("stress", ElementFieldVariable.S));
        model.StepCollection.AddStep(step);

        string temporary = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(destination))!,
            ".standalone-frd-" + Guid.NewGuid().ToString("N") + ".pma");
        try
        {
            StaticProjectArchive.Save(temporary, model, frd: frdBytes, dat: datBytes);
            if (ProjectResults.List(temporary).Length == 0)
                throw new InvalidDataException("The FRD contains no supported static nodal fields.");
            if (datBytes != null) _ = ProjectHistoryResults.List(temporary);
            File.Move(temporary, destination, overwrite: false);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    private static byte[] ValidateDatFile(string datPath)
    {
        if (new FileInfo(datPath).Length is <= 0 or > MaxUploadBytes)
            throw new InvalidDataException("Upload a nonempty DAT file of at most 1024 MiB.");
        var history = DatFileReader.Read(datPath, out _);
        if (history == null || history.Sets.Count == 0)
            throw new InvalidDataException("The DAT file contains no readable history output series.");
        return File.ReadAllBytes(datPath);
    }
}
