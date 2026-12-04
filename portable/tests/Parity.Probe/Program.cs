using CaeGlobals;
using CaeModel;
using System.Text.Json;
using Mustelem.Application;
using Mustelem.Persistence;

if (args.Length != 3 || args[0] is not ("prepare" or "prepare-material" or "prepare-identity" or "read-material" or "read-identity" or "read-sections" or "read-nodesets" or "prepare-elementsets" or "read-elementsets" or "read-surfaces" or "attach-surface-traction" or "read-inp-analysis" or "read-inp-static" or "read-inp-displacement" or "read-inp-displacement-history" or "read-inp-amplitudes" or "read-inp-displacement-frames" or "read-supports" or "read-step-lifecycle"))
    throw new ArgumentException("Usage: Parity.Probe prepare|prepare-material MESH.inp NEW.pma; read-material PROJECT.pma NEW.json");
string destination = Path.GetFullPath(args[2]);
if (File.Exists(destination)) throw new IOException("Refusing to overwrite probe output.");
if (args[0] == "read-step-lifecycle")
{
    var model = StaticProjectArchive.Open(args[1]).Model;
    double? Value(EquationContainer value) => double.IsNaN(value.Value) ? null : value.Value;
    File.WriteAllText(destination, JsonSerializer.Serialize(new { steps = model.StepCollection.StepsList.Cast<StaticStep>().Select(step => new {
        name = step.Name, active = step.Active, nlgeom = step.Nlgeom, mode = step.IncrementationType.ToString(), period = step.TimePeriod,
        initial = step.InitialTimeIncrement, minimum = step.MinTimeIncrement, maximum = step.MaxTimeIncrement, maxIncrements = step.MaxIncrements,
        direct = step.Direct, solver = step.SolverType.ToString(), frequency = step.OutputFrequency, runAnalysis = step.RunAnalysis,
        boundaries = step.BoundaryConditions.Values.Cast<DisplacementRotation>().Select(bc => new { name = bc.Name, kind = bc.GetType().Name,
            region = bc.RegionName, amplitude = bc.AmplitudeName, active = bc.Active, values = new[] { Value(bc.U1), Value(bc.U2), Value(bc.U3), Value(bc.UR1), Value(bc.UR2), Value(bc.UR3) } }).ToArray(),
        loads = step.Loads.Values.Cast<CLoad>().Select(load => new { name = load.Name, kind = load.GetType().Name, region = load.RegionName,
            amplitude = load.AmplitudeName, active = load.Active, values = new[] { load.F1.Value, load.F2.Value, load.F3.Value } }).ToArray(),
        outputs = step.FieldOutputs.Values.Select(item => new { name = item.Name, kind = item.GetType().Name, active = item.Active,
            variables = item switch { NodalFieldOutput node => (int)node.Variables, ElementFieldOutput element => (int)element.Variables, _ => throw new NotSupportedException() } }).ToArray(),
        history = step.HistoryOutputs.Values.Select(item => new { name = item.Name, kind = item.GetType().Name }).ToArray()
    }).ToArray() }, new JsonSerializerOptions { WriteIndented = true }));
    File.WriteAllBytes(destination + ".inp", AnalysisArchive.Open(args[1]).Input);
    return;
}
if (args[0] == "read-supports")
{
    File.WriteAllText(destination, JsonSerializer.Serialize(new { supports = ProjectSupportEditing.List(args[1]) }, new JsonSerializerOptions { WriteIndented = true }));
    File.WriteAllBytes(destination + ".inp", AnalysisArchive.Open(args[1]).Input);
    return;
}
if (args[0] == "read-inp-displacement-frames")
{
    var fields = ProjectResults.List(args[1]).Where(item => item.Name == "DISP" && item.Component == "U1")
        .OrderBy(item => item.Step).ThenBy(item => item.Increment);
    File.WriteAllText(destination, JsonSerializer.Serialize(fields.Select(field => ProjectResults.Fingerprint(args[1], field)).ToArray(), new JsonSerializerOptions { WriteIndented = true }));
    return;
}
if (args[0] == "read-inp-amplitudes")
{
    var model = StaticProjectArchive.Open(args[1]).Model;
    double? Value(EquationContainer value) => double.IsNaN(value.Value) ? null : value.Value;
    var snapshot = new {
        amplitudes = model.Amplitudes.Values.Select(amp => new { name = amp.Name, timeSpan = amp.TimeSpan.ToString(),
            shiftX = amp.ShiftX, shiftY = amp.ShiftY, points = amp.TimeAmplitude }).ToArray(),
        steps = model.StepCollection.StepsList.Cast<StaticStep>().Select(step => new {
            name = step.Name, nlgeom = step.Nlgeom, timePeriod = step.TimePeriod, initial = step.InitialTimeIncrement,
            minimum = step.MinTimeIncrement, maximum = step.MaxTimeIncrement, maxIncrements = step.MaxIncrements,
            boundaries = step.BoundaryConditions.Values.Cast<DisplacementRotation>().Select(bc => new { region = bc.RegionName,
                amplitude = bc.AmplitudeName, values = new[] { Value(bc.U1), Value(bc.U2), Value(bc.U3), Value(bc.UR1), Value(bc.UR2), Value(bc.UR3) } }).ToArray(),
            loads = step.Loads.Values.Cast<CLoad>().Select(load => new { region = load.RegionName, amplitude = load.AmplitudeName,
                values = new[] { load.F1.Value, load.F2.Value, load.F3.Value } }).ToArray()
        }).ToArray()
    };
    File.WriteAllText(destination, JsonSerializer.Serialize(snapshot, new JsonSerializerOptions { WriteIndented = true }));
    File.WriteAllBytes(destination + ".inp", AnalysisArchive.Open(args[1]).Input);
    return;
}
if (args[0] == "read-inp-displacement-history")
{
    var fields = ProjectResults.List(args[1]).Where(item => item.Name == "DISP" && item.Component == "U1")
        .GroupBy(item => item.Step).OrderBy(group => group.Key).Select(group => group.OrderBy(item => item.Time).Last());
    File.WriteAllText(destination, JsonSerializer.Serialize(fields.Select(field => ProjectResults.Fingerprint(args[1], field)).ToArray(), new JsonSerializerOptions { WriteIndented = true }));
    return;
}
if (args[0] == "read-inp-displacement")
{
    var field = ProjectResults.List(args[1]).Where(item => item.Name == "DISP" && item.Component == "U1").OrderBy(item => item.Time).Last();
    File.WriteAllText(destination, JsonSerializer.Serialize(ProjectResults.Fingerprint(args[1], field), new JsonSerializerOptions { WriteIndented = true }));
    return;
}
if (args[0] == "read-inp-static")
{
    var project = StaticProjectArchive.Open(args[1]);
    var model = project.Model;
    double? Value(EquationContainer component) => double.IsNaN(component.Value) ? null : component.Value;
    File.WriteAllText(destination, JsonSerializer.Serialize(new {
        steps = model.StepCollection.StepsList.OfType<StaticStep>().Select(step => new {
            name = step.Name, nlgeom = step.Nlgeom, perturbation = step.Perturbation, maxIncrements = step.MaxIncrements,
            incrementationType = step.IncrementationType.ToString(), timePeriod = step.TimePeriod, initial = step.InitialTimeIncrement,
            minimum = step.MinTimeIncrement, maximum = step.MaxTimeIncrement,
            boundaries = step.BoundaryConditions.Values.Cast<DisplacementRotation>().Select(bc => new {
                name = bc.Name, kind = bc.GetType().Name, nodes = model.Mesh.NodeSets[bc.RegionName].Labels.Order().ToArray(),
                values = new[] { Value(bc.U1), Value(bc.U2), Value(bc.U3), Value(bc.UR1), Value(bc.UR2), Value(bc.UR3) }
            }).ToArray(),
            loads = step.Loads.Values.Cast<CLoad>().Select(load => new {
                name = load.Name, kind = load.GetType().Name, nodes = model.Mesh.NodeSets[load.RegionName].Labels.Order().ToArray(),
                values = new[] { load.F1.Value, load.F2.Value, load.F3.Value }
            }).ToArray()
        }).ToArray()
    }, new JsonSerializerOptions { WriteIndented = true }));
    File.WriteAllBytes(destination + ".inp", AnalysisArchive.Open(args[1]).Input);
    return;
}
if (args[0] == "read-inp-analysis")
{
    var project = StaticProjectArchive.Open(args[1]);
    var model = project.Model;
    object Property(MaterialProperty value) => new { kind = value.GetType().Name, rows = value switch {
        Elastic elastic => elastic.YoungsPoissonsTemp.Select(row => row.Select(cell => cell.Value).ToArray()).ToArray(),
        Density density => density.DensityTemp.Select(row => row.Select(cell => cell.Value).ToArray()).ToArray(),
        _ => throw new NotSupportedException("Unexpected parity property.") } };
    File.WriteAllText(destination, JsonSerializer.Serialize(new {
        nodes = model.Mesh.Nodes.Values.OrderBy(node => node.Id).Select(node => new { id = node.Id, xyz = new[] { node.X, node.Y, node.Z } }).ToArray(),
        elements = model.Mesh.Elements.Values.OrderBy(element => element.Id).Select(element => new { id = element.Id, kind = element.GetType().Name, nodes = element.NodeIds }).ToArray(),
        materials = model.Materials.Values.Select(material => new { name = material.Name, temperatureDependent = material.TemperatureDependent,
            properties = material.Properties.Select(Property).ToArray() }).ToArray(),
        sections = model.Sections.Values.OfType<SolidSection>().Select(section => new { name = section.Name, material = section.MaterialName,
            region = section.RegionName, regionType = section.RegionType.ToString(), thickness = section.Thickness.Value,
            elements = model.Mesh.ElementSets[section.RegionName].Labels.Order().ToArray() }).ToArray()
    }, new JsonSerializerOptions { WriteIndented = true }));
    File.WriteAllBytes(destination + ".inp", AnalysisArchive.Open(args[1]).Input);
    return;
}
if (args[0] == "attach-surface-traction")
{
    ProjectLoads.AddCopy(args[1], destination, "load-1", "Pull", "SU_CASE", ForceLoadCreationKind.SurfaceTraction, 1, 0, 0);
    return;
}
if (args[0] == "read-surfaces")
{
    var model = StaticProjectArchive.Open(args[1]).Model;
    var mesh = model.Mesh;
    int[]? Faces(string name) => mesh.Surfaces.TryGetValue(name, out var surface)
        ? surface.ElementFaces.SelectMany(pair => mesh.ElementSets[pair.Value].Labels.Select(id => id * 10 + (int)pair.Key - 1)).Order().ToArray() : null;
    File.WriteAllText(destination, JsonSerializer.Serialize(new {
        surfaces = mesh.Surfaces.Values.Where(surface => surface.Name.StartsWith("SU_", StringComparison.Ordinal))
            .Select(surface => new { name = surface.Name, type = surface.Type.ToString(), faces = Faces(surface.Name), area = surface.Area }).ToArray(),
        forces = model.StepCollection.StepsList.SelectMany(step => step.Loads.Values.OfType<STLoad>()).Where(load => load.Name == "Pull")
            .Select(load => new { name = load.Name, region = load.RegionName, faces = Faces(load.RegionName), values = new[] { load.F1.Value, load.F2.Value, load.F3.Value } }).ToArray()
    }, new JsonSerializerOptions { WriteIndented = true }));
    return;
}
if (args[0] == "read-elementsets")
{
    var model = StaticProjectArchive.Open(args[1]).Model;
    int[]? Elements(string name)
    {
        if (!model.Mesh.ElementSets.TryGetValue(name, out var set)) return null;
        if (!set.CreatedFromParts) return set.Labels.Order().ToArray();
        var parts = model.Mesh.Parts.Values.ToDictionary(part => part.PartId);
        return set.Labels.SelectMany(id => parts[id].Labels).Distinct().Order().ToArray();
    }
    File.WriteAllText(destination, JsonSerializer.Serialize(new {
        elementSets = model.Mesh.ElementSets.Values.Where(set => set.Name.StartsWith("ES_", StringComparison.Ordinal))
            .Select(set => new { name = set.Name, createdFromParts = set.CreatedFromParts, elements = Elements(set.Name) }).ToArray(),
        sections = model.Sections.Values.Where(section => section.Name == "COMPARE")
            .Select(section => new { name = section.Name, region = section.RegionName, elements = Elements(section.RegionName), material = section.MaterialName }).ToArray()
    }, new JsonSerializerOptions { WriteIndented = true }));
    return;
}
if (args[0] == "read-nodesets")
{
    var project = StaticProjectArchive.Open(args[1]);
    var model = project.Model;
    int[]? Nodes(string region) => model.Mesh.NodeSets.TryGetValue(region, out var set) ? set.Labels.Order().ToArray() : null;
    var step = model.StepCollection.StepsList.Single(item => item.Name == "load-1");
    File.WriteAllText(destination, JsonSerializer.Serialize(new {
        nodeSets = model.Mesh.NodeSets.Values.Where(set => set.Name.StartsWith("NS_", StringComparison.Ordinal)).Select(set => new { name = set.Name, nodes = set.Labels.Order().ToArray() }).ToArray(),
        supports = step.BoundaryConditions.Values.OfType<FixedBC>().Where(item => item.Name == "Hold").Select(item => new { name = item.Name, region = item.RegionName, nodes = Nodes(item.RegionName) }).ToArray(),
        forces = step.Loads.Values.OfType<CLoad>().Where(item => item.Name == "Pull").Select(item => new { name = item.Name, region = item.RegionName, nodes = Nodes(item.RegionName), values = new[] { item.F1.Value, item.F2.Value, item.F3.Value } }).ToArray()
    }, new JsonSerializerOptions { WriteIndented = true }));
    return;
}
if (args[0] == "read-sections")
{
    var project = StaticProjectArchive.Open(args[1]);
    var mesh = project.Model.Mesh;
    // Compare the elements a section covers, not how each application names its region.
    int[] Elements(Section section)
    {
        if (section.RegionType == RegionTypeEnum.PartName) return mesh.Parts[section.RegionName].Labels.Order().ToArray();
        if (section.RegionType != RegionTypeEnum.ElementSetName) throw new NotSupportedException("Unexpected section region type.");
        var set = mesh.ElementSets[section.RegionName];
        if (!set.CreatedFromParts) return set.Labels.Order().ToArray();
        var parts = mesh.Parts.Values.ToDictionary(part => part.PartId);
        return set.Labels.SelectMany(id => parts[id].Labels).Distinct().Order().ToArray();
    }
    File.WriteAllText(destination, JsonSerializer.Serialize(new
    {
        sections = project.Model.Sections.Values.Select(section => new {
            name = section.Name, material = section.MaterialName, active = section.Active,
            kind = section.GetType().Name, elements = Elements(section) }).ToArray(),
        materials = project.Model.Materials.Values.Select(material => material.Name).ToArray()
    }, new JsonSerializerOptions { WriteIndented = true }));
    return;
}
if (args[0] is "read-material" or "read-identity")
{
    var opened = StaticProjectArchive.Open(args[1]);
    object Property(MaterialProperty property)
    {
        double[][] Table(EquationContainer[][] rows) => rows.Select(row => row.Select(cell => cell.Value).ToArray()).ToArray();
        return property switch
        {
            Elastic item => new { kind = "Elastic", data = Table(item.YoungsPoissonsTemp) },
            Density item => new { kind = "Density", data = Table(item.DensityTemp) },
            Plastic item => new { kind = "Plastic", data = Table(item.StressStrainTemp), hardening = item.Hardening.ToString() },
            ThermalExpansion item => new { kind = "ThermalExpansion", data = Table(item.ThermalExpansionTemp), zeroTemperature = item.ZeroTemperature.Value },
            _ => throw new NotSupportedException("Unexpected fixture property.")
        };
    }
    object Material(Material value) => new {
        name = value.Name, description = value.Description, active = value.Active,
        temperatureDependent = value.TemperatureDependent, properties = value.Properties.Select(Property).ToArray()
    };
    object snapshot = args[0] == "read-material" ? Material(opened.Model.Materials["ELASTIC"]) : new {
        materials = opened.Model.Materials.Values.Select(Material).ToArray(),
        sections = opened.Model.Sections.Values.Select(section => new { name = section.Name, material = section.MaterialName }).ToArray()
    };
    File.WriteAllText(destination, JsonSerializer.Serialize(snapshot, new JsonSerializerOptions { WriteIndented = true }));
    return;
}
string temporary = Path.Combine(Path.GetDirectoryName(destination)!, Guid.NewGuid().ToString("N") + ".pma");
try
{
    ProjectMeshImport.Import(Path.GetFullPath(args[1]), temporary, 1000, 0);
    var project = StaticProjectArchive.Open(temporary);
    // A controlled fixture, not an assertion that the current mesh-import UI offers units.
    // The reference CLI requires a defined unit system; both adapters receive this same state.
    project.Model.UnitSystem = new UnitSystem(UnitSystemType.M_KG_S_C);
    if (args[0] is "prepare-material" or "prepare-identity")
    {
        var material = project.Model.Materials["ELASTIC"];
        material.Description = "keep this description";
        material.Properties.Insert(0, new Density([[2.5, 0]]));
        material.AddProperty(new Plastic([[100, 0, 0], [120, .1, 0]]) { Hardening = PlasticHardening.Combined });
        material.AddProperty(new ThermalExpansion([[1.2e-5, 0]]) { ZeroTemperature = new EquationContainer(typeof(StringTemperatureConverter), -40) });
    }
    if (args[0] == "prepare-identity")
    {
        var other = new Material("OTHER");
        other.AddProperty(new Elastic([[500, .1, 0]]));
        project.Model.Materials.Add(other.Name, other);
    }
    if (args[0] == "prepare-elementsets")
        project.Model.Mesh.ElementSets.Add("ES_PARTS", new CaeMesh.FeElementSet("ES_PARTS", project.Model.Mesh.Elements.Keys.Order().ToArray()));
    StaticProjectArchive.Save(destination, project.Model, materialIdentities: ProjectMaterialIdentities.Reconcile(project.Model, project.MaterialIdentities),
        sectionIdentities: ProjectSectionIdentities.Reconcile(project.Model, project.SectionIdentities),
        nodeSetIdentities: ProjectNodeSetIdentities.Reconcile(project.Model, project.NodeSetIdentities),
        elementSetIdentities: ProjectElementSetIdentities.Reconcile(project.Model, project.ElementSetIdentities),
        surfaceIdentities: ProjectSurfaceIdentities.Reconcile(project.Model, project.SurfaceIdentities));
}
finally { if (File.Exists(temporary)) File.Delete(temporary); }
