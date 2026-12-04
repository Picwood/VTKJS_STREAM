using System.Globalization;
using CaeGlobals;
using CaeMesh;
using CaeModel;
using FileInOut.Input;
using Mustelem.Persistence;

namespace Mustelem.Application;

/// <summary>Source rules used to reconstruct INP static load histories.</summary>
public enum InpHistoryDialect { Calculix, Abaqus }

/// <summary>Bounded INP, ASCII Medit and ASCII Gmsh MSH 2.2 volume-mesh import into a new static project.</summary>
public static class ProjectMeshImport
{
    public static void Import(string source, string destination, double youngsModulus, double poissonsRatio)
        => Import(source, destination, youngsModulus, poissonsRatio, null, null);

    /// <summary>Imports supported mesh definitions and returns a bounded report of skipped INP features.</summary>
    public static string[] ImportWithReport(string source, string destination, double youngsModulus, double poissonsRatio,
                                            InpHistoryDialect historyDialect = InpHistoryDialect.Calculix)
    {
        var warnings = new List<string>();
        Import(source, destination, youngsModulus, poissonsRatio, null, null,
            message => { if (warnings.Count < 1000) warnings.Add(message); }, historyDialect);
        return warnings.ToArray();
    }

    /// <summary>Imports only the 3D solid visualization mesh/sets/surfaces from an INP, ignoring solver-only analysis keywords.</summary>
    public static string[] ImportMeshOnlyWithReport(string source, string destination, double youngsModulus = 210000, double poissonsRatio = 0.3)
    {
        var warnings = new List<string>();
        var mesh = InpMeshImport.Read(source, message => { if (warnings.Count < 1000) warnings.Add(message); }, allowExtendedSolids: true);
        SaveModel(mesh, destination, youngsModulus, poissonsRatio, null, null);
        return warnings.ToArray();
    }

    internal static void Import(string source, string destination, double youngsModulus, double poissonsRatio,
                                ProjectGeometrySource? geometrySource, ProjectGmshOptions? gmshOptions, Action<string>? report = null,
                                InpHistoryDialect historyDialect = InpHistoryDialect.Calculix)
    {
        if (!Enum.IsDefined(historyDialect)) throw new ArgumentException("Choose Calculix or Abaqus INP history semantics.");
        if (!double.IsFinite(youngsModulus) || youngsModulus <= 0 || !double.IsFinite(poissonsRatio) || poissonsRatio <= -1 || poissonsRatio >= .5)
            throw new ArgumentException("Require finite E > 0 and -1 < nu < 0.5.");
        long maximumBytes = Path.GetExtension(source).Equals(".inp", StringComparison.OrdinalIgnoreCase) ? 512L * 1024 * 1024 : 32L * 1024 * 1024;
        if (new FileInfo(source).Length > maximumBytes) throw new NotSupportedException($"Mesh exceeds {maximumBytes / (1024 * 1024)} MiB.");
        if (Path.GetExtension(source).Equals(".inp", StringComparison.OrdinalIgnoreCase))
        {
            SaveModel(InpMeshImport.Read(source, report), destination, youngsModulus, poissonsRatio, geometrySource, gmshOptions,
                InpAnalysisImport.Read(source, report), report, source, historyDialect);
            return;
        }
        if (Path.GetExtension(source).Equals(".msh", StringComparison.OrdinalIgnoreCase))
        {
            SaveModel(GmshMsh2Reader.Read(source, geometrySource?.Topology), destination, youngsModulus, poissonsRatio, geometrySource, gmshOptions);
            return;
        }
        if (!Path.GetExtension(source).Equals(".mesh", StringComparison.OrdinalIgnoreCase))
            throw new NotSupportedException("Select an INP, ASCII Medit mesh or ASCII Gmsh MSH 2.2 mesh.");
        SaveModel(ReadMeditMesh(source), destination, youngsModulus, poissonsRatio, geometrySource, gmshOptions);
    }

    internal static FeMesh ReadMeshFile(string source, Action<string>? report = null)
    {
        string ext = Path.GetExtension(source).ToLowerInvariant();
        long maximumBytes = ext == ".inp" ? 512L * 1024 * 1024 : 32L * 1024 * 1024;
        if (new FileInfo(source).Length > maximumBytes) throw new NotSupportedException($"Mesh exceeds {maximumBytes / (1024 * 1024)} MiB.");
        return ext switch
        {
            ".inp" => InpMeshImport.Read(source, report),
            ".msh" => GmshMsh2Reader.Read(source, null),
            ".mesh" => ReadMeditMesh(source),
            _ => throw new NotSupportedException("Select an INP, ASCII Medit mesh or ASCII Gmsh MSH 2.2 mesh.")
        };
    }

    private static FeMesh ReadMeditMesh(string source)
    {
        var lines = File.ReadAllLines(source).Select(l => l.Split('#')[0].Trim()).Where(l => l.Length != 0).ToArray();
        var normalized = new List<string>();
        var seen = new HashSet<string>();
        int vertices = 0, tetrahedra = 0;
        for (int i = 0; i < lines.Length; i++)
        {
            var header = lines[i].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            string kind = header[0].ToUpperInvariant();
            if (!seen.Add(kind)) throw new InvalidDataException("Repeated mesh section.");
            if (kind == "END")
            {
                if (header.Length != 1 || i != lines.Length - 1) throw new InvalidDataException("Unexpected trailing mesh data.");
                normalized.Add("End");
                continue;
            }
            string countText = header.Length == 2 ? header[1] : header.Length == 1 && ++i < lines.Length ? lines[i] : throw new InvalidDataException("Missing section count.");
            if (!int.TryParse(countText, NumberStyles.None, CultureInfo.InvariantCulture, out int count)) throw new InvalidDataException("Invalid section count.");
            if (kind is "MESHVERSIONFORMATTED" or "DIMENSION")
            {
                if (kind == "DIMENSION" ? count != 3 : count is not (1 or 2)) throw new NotSupportedException("Require ASCII version 1/2 and dimension 3.");
                normalized.Add(kind + " " + count);
                continue;
            }
            int width = kind switch { "VERTICES" => 4, "TETRAHEDRA" => 5, "TRIANGLES" => 4, "EDGES" => 3,
                _ => throw new NotSupportedException("Unsupported mesh section: " + kind) };
            if (count < 0 || count > 100000 || i + count >= lines.Length) throw new InvalidDataException("Invalid or truncated mesh section.");
            if (kind == "VERTICES") vertices = count;
            else if (vertices == 0) throw new InvalidDataException("Vertices must precede elements.");
            if (kind == "TETRAHEDRA") tetrahedra = count;
            normalized.Add(kind); normalized.Add(count.ToString(CultureInfo.InvariantCulture));
            for (int row = 0; row < count; row++)
            {
                string line = lines[++i];
                var fields = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (fields.Length != width) throw new InvalidDataException("Invalid mesh record width.");
                for (int c = 0; c < width; c++)
                {
                    if (kind == "VERTICES" && c < 3)
                    {
                        if (!double.TryParse(fields[c], NumberStyles.Float, CultureInfo.InvariantCulture, out double value) || !double.IsFinite(value))
                            throw new InvalidDataException("Invalid vertex coordinate.");
                    }
                    else if (!int.TryParse(fields[c], NumberStyles.Integer, CultureInfo.InvariantCulture, out int id) ||
                             (c < width - 1 && (id < 1 || id > vertices)) || (c == width - 1 && (id < 0 || id > 1000000)))
                        throw new InvalidDataException("Invalid mesh index or region reference.");
                }
                if (kind != "VERTICES" && fields.Take(width - 1).Distinct().Count() != width - 1)
                    throw new InvalidDataException("Repeated element node.");
                normalized.Add(line);
            }
        }
        if (!seen.Contains("END") || !seen.Contains("DIMENSION") || !seen.Contains("MESHVERSIONFORMATTED") || vertices == 0 || tetrahedra == 0)
            throw new InvalidDataException("Require a complete tetrahedral volume mesh.");
        string temporary = Path.Combine(Path.GetTempPath(), "mustelem-import-" + Guid.NewGuid().ToString("N") + ".mesh");
        var culture = CultureInfo.CurrentCulture;
        try
        {
            File.WriteAllLines(temporary, normalized);
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            var mesh = MmgFileReader.Read3D(temporary, ElementsToImport.Solid, MeshRepresentation.Mesh);
            if (mesh.Nodes.Count != vertices || mesh.Elements.Count != tetrahedra || mesh.Elements.Values.Any(e =>
                e is not LinearTetraElement tetra || !double.IsFinite(tetra.GetVolume(mesh.Nodes)) || tetra.GetVolume(mesh.Nodes) <= 0))
                throw new InvalidDataException("Imported mesh has missing or degenerate volume elements.");
            return mesh;
        }
        finally { CultureInfo.CurrentCulture = culture; if (File.Exists(temporary)) File.Delete(temporary); }
    }
    private static void SaveModel(FeMesh mesh, string destination, double youngsModulus, double poissonsRatio,
                                  ProjectGeometrySource? geometrySource, ProjectGmshOptions? gmshOptions,
                                  InpAnalysisImport.Definitions? definitions = null, Action<string>? report = null, string? inpSource = null,
                                  InpHistoryDialect historyDialect = InpHistoryDialect.Calculix)
    {
        var model = new FeModel("Imported mesh", null, false);
        model.Properties.ModelSpace = ModelSpaceEnum.ThreeD;
        model.SetMesh(mesh);
        if (gmshOptions != null) ProjectGmshSettings.Apply(model, gmshOptions, geometrySource);
        string allNodes = "ALLNODES";
        while (mesh.NodeSets.Keys.Any(name => name.Equals(allNodes, StringComparison.OrdinalIgnoreCase))) allNodes += "_";
        mesh.NodeSets.Add(allNodes, new FeNodeSet(allNodes, mesh.Nodes.Keys.Order().ToArray()));
        if (definitions != null)
            foreach (var imported in definitions.Materials) model.Materials.Add(imported.Name, imported);
        if (definitions?.HasSections == true) InpAnalysisImport.Assign(model, definitions, report);
        else
        {
            string materialName = "ELASTIC";
            int suffix = 1;
            while (model.Materials.Keys.Any(name => name.Equals(materialName, StringComparison.OrdinalIgnoreCase))) materialName = "ELASTIC-" + suffix++;
            var material = new Material(materialName);
            material.AddProperty(new Elastic(new[] { new[] { youngsModulus, poissonsRatio, 0d } }));
            model.Materials.Add(material.Name, material);
            int index = 0;
            foreach (var part in mesh.Parts.Values)
            {
                if (part.PartType == PartType.Shell)
                {
                    string name = "shell-" + ++index;
                    model.Sections.Add(name, new ShellSection(name, material.Name, part.Name, RegionTypeEnum.PartName, 1, false));
                }
                else
                {
                    string name = "solid-" + ++index;
                    model.Sections.Add(name, new SolidSection(name, material.Name, part.Name, RegionTypeEnum.PartName, 1, false));
                }
            }
            if (definitions?.HasMaterials == true)
                report?.Invoke("No solid sections were declared. Generated solid sections use the entered default material " + materialName + ".");
        }
        bool declaredSteps = inpSource != null && InpStaticImport.Apply(inpSource, model, report, historyDialect);
        if (!declaredSteps)
        {
            var step = new StaticStep("load-1", false);
            step.AddFieldOutput(new NodalFieldOutput("displacement", NodalFieldVariable.U));
            step.AddFieldOutput(new ElementFieldOutput("stress", ElementFieldVariable.S));
            step.AddHistoryOutput(new NodalHistoryOutput("displacements", NodalHistoryVariable.U, allNodes, RegionTypeEnum.NodeSetName));
            model.StepCollection.AddStep(step);
        }
        ProjectEdits.SaveNew(destination, model, geometrySource);
    }

}
