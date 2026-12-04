using CaeGlobals;
using CaeMesh;
using CaeModel;
using FileInOut.Output.Calculix;
using Mustelem.Persistence;

namespace Mustelem.Application;

/// <summary>Object identities and hierarchy shared by native shells; no GTK or renderer state.</summary>
public sealed record ModelTreeNode(string Key, string Kind, string Name, string? Step,
    string DefinitionType, bool? Active, string Details, string? Editor, string? Creator,
    string? RegionKind, string? Region, ModelTreeNode[] Children,
    bool HasWarning = false, string? WarningText = null);

public sealed record ModelTreeSelection(int[] Nodes, ProjectElementFace[] Faces);

public sealed record ModelTreeHighlight(string Kind, int[] Nodes, int[] Elements, int[][] FaceNodes,
    bool Truncated = false, string? Notice = null);

public static class ProjectModelTree
{
    /// <summary>Renderer highlight membership, independent of the bounded marker-preview scene.</summary>
    public static int[] NodeSetHighlight(FeMesh mesh, string key)
    {
        var set = mesh.NodeSets.Values.SingleOrDefault(set => !set.Internal &&
            key == "model/mesh/node-sets/" + Uri.EscapeDataString(set.Name))
            ?? throw new ArgumentException("Select an existing node set in the model tree.");
        if (set.Labels.Length > ProjectMeshNodeSelection.MaximumNodes)
            throw new NotSupportedException("Interactive highlighting supports at most 100000 nodes.");
        return set.Labels.Distinct().Order().ToArray();
    }

    public static ModelTreeNode[] Read(string path) => Build(StaticProjectArchive.Open(path).Model, null, null);

    public static ModelTreeNode[] Read(FeModel model) => Build(model, null, null);

    public static ModelTreeNode[] Read(ReopenedStaticProject project) => Build(project.Model, project.GeometrySource, null);

    public static ModelTreeNode[] Read(ReopenedStaticProject project, ModelTreeNode[]? analysisNodes) =>
        Build(project.Model, project.GeometrySource, analysisNodes);

    private static ModelTreeNode[] Build(FeModel model, ProjectGeometrySource? geometrySource, ModelTreeNode[]? analysisNodes)
    {
        ModelTreeNode Group(string key, string name, IEnumerable<ModelTreeNode> children, string? creator = null, string? step = null,
            bool hasWarning = false, string? warningText = null, string? detailsOverride = null)
        {
            var items = children.ToArray();
            return new(key, "collection", name, step, "", null, detailsOverride ?? $"{items.Length} items",
                null, creator, null, null, items, hasWarning, warningText);
        }
        ModelTreeNode Item(string parent, string kind, NamedClass item, string details = "", string? editor = null,
            string? regionKind = null, string? region = null, string? step = null,
            bool hasWarning = false, string? warningText = null) =>
            new(parent + "/" + Uri.EscapeDataString(item.Name), kind, item.Name, step, item.GetType().Name,
                item.Active, details, editor, null, regionKind, region, [], hasWarning, warningText);

        var mesh = model.Mesh;
        bool RegionExists(RegionTypeEnum rt, string? rn) => rt switch
        {
            RegionTypeEnum.PartName => !string.IsNullOrEmpty(rn) && mesh.Parts.TryGetValue(rn, out var p) && p.Labels.Length > 0,
            RegionTypeEnum.NodeSetName => !string.IsNullOrEmpty(rn) && mesh.NodeSets.TryGetValue(rn, out var ns) && ns.Labels.Length > 0,
            RegionTypeEnum.ElementSetName => !string.IsNullOrEmpty(rn) && mesh.ElementSets.TryGetValue(rn, out var es) && ElementIds(mesh, es).Length > 0,
            RegionTypeEnum.SurfaceName => !string.IsNullOrEmpty(rn) && mesh.Surfaces.TryGetValue(rn, out var s) &&
                ((s.Type == FeSurfaceType.Element && s.ElementFaces is { Count: > 0 } && s.ElementFaces.Values.Any(v => mesh.ElementSets.TryGetValue(v, out var es) && ElementIds(mesh, es).Length > 0)) ||
                 (s.NodeSetName != null && mesh.NodeSets.TryGetValue(s.NodeSetName, out var sns) && sns.Labels.Length > 0)),
            _ => true
        };
        (bool Warn, string? Msg) CheckRegion(RegionTypeEnum rt, string? rn, string objectLabel)
        {
            if (RegionExists(rt, rn)) return (false, null);
            return (true, $"{objectLabel} references an empty or missing {rt}: '{rn}'. Re-pick or assign a valid region.");
        }
        ModelTreeNode? geometryTree = BuildGeometryBranch(model, geometrySource);
        var meshTree = Group("model/mesh", "Mesh", [
            Group("model/mesh/parts", "Parts", mesh.Parts.Values.Select(part =>
                Item("model/mesh/parts", "part", part,
                    $"{part.Labels.Length} elements · {part.NodeLabels.Length} nodes",
                    editor: "part", regionKind: "part", region: part.Name)), "part"),
            Group("model/mesh/node-sets", "Node Sets", mesh.NodeSets.Values.Where(set => !set.Internal).Select(set =>
                Item("model/mesh/node-sets", "node-set", set, $"{set.Labels.Length} nodes", editor: "node-set", regionKind: "node-set", region: set.Name)), "node-set"),
            Group("model/mesh/element-sets", "Element Sets", mesh.ElementSets.Values.Where(set => !set.Internal).Select(set =>
                Item("model/mesh/element-sets", "element-set", set,
                    $"{ElementIds(mesh, set).Length} elements" + (set.CreatedFromParts ? " (from parts)" : ""),
                    editor: "element-set", regionKind: "element-set", region: set.Name)), "element-set"),
            Group("model/mesh/surfaces", "Surfaces", mesh.Surfaces.Values.Where(surface => !surface.Internal).Select(surface =>
                Item("model/mesh/surfaces", "surface", surface, SurfaceDetails(mesh, surface), editor: "surface",
                    regionKind: "surface", region: surface.Name)), "surface")
        ], "mesh");
        string? RegionKind(RegionTypeEnum type) => type switch
        {
            RegionTypeEnum.PartName => "part", RegionTypeEnum.NodeSetName => "node-set",
            RegionTypeEnum.ElementSetName => "element-set", RegionTypeEnum.SurfaceName => "surface", _ => null
        };
        var steps = model.StepCollection.StepsList.Select(step =>
        {
            string key = "model/steps/" + Uri.EscapeDataString(step.Name);
            string stepDetails = step switch
            {
                FrequencyStep fs => $"Frequency · {fs.NumOfFrequencies} modes",
                BuckleStep bs => $"Buckle · {bs.NumOfBucklingFactors} modes",
                CoupledTempDispStep cs => $"Coupled Temp-Disp · {(cs.SteadyState ? "Steady" : "Transient")}",
                UncoupledTempDispStep us => $"Uncoupled Temp-Disp · {(us.SteadyState ? "Steady" : "Transient")}",
                HeatTransferStep hs => $"Heat Transfer · {(hs.SteadyState ? "Steady" : "Transient")}",
                _ => step.RunAnalysis ? "Analysis step" : "Initial step"
            };
            string? stepEditor = step.GetType() == typeof(StaticStep)
                ? "step"
                : step is FrequencyStep or BuckleStep or HeatTransferStep ? "analysis-step" : null;
            bool pureThermalStep = step.GetType() == typeof(HeatTransferStep);
            bool supportsMechanicalLoads = step.IsLoadTypeSupported(typeof(CLoad));
            bool supportsThermalLoads = step.IsLoadTypeSupported(typeof(FilmHeatTransfer));
            string? loadCreator = pureThermalStep ? "thermal-load"
                : supportsMechanicalLoads ? "force"
                : supportsThermalLoads ? "thermal-load" : null;
            return new ModelTreeNode(key, "step", step.Name, step.Name, step.GetType().Name, step.Active,
                stepDetails, stepEditor, null, null, null, [
                Group(key + "/history-outputs", "History Outputs", step.HistoryOutputs.Values.Select(output =>
                    Item(key + "/history-outputs", "history-output", output, editor: "history-output", step: step.Name)), "history-output", step.Name),
                Group(key + "/field-outputs", "Field Outputs", step.FieldOutputs.Values.Select(output =>
                    Item(key + "/field-outputs", "field-output", output, editor: "field-output", step: step.Name)), "field-output", step.Name),
                Group(key + "/bcs", "BCs", step.BoundaryConditions.Values.Select(boundary =>
                {
                    var (bWarn, bMsg) = CheckRegion(boundary.RegionType, boundary.RegionName, boundary.Name);
                    return Item(key + "/bcs", "boundary", boundary,
                        boundary is TemperatureBC tbc ? $"{tbc.RegionType}: {tbc.RegionName} · {tbc.Temperature.Value:G6}" : $"{boundary.RegionType}: {boundary.RegionName}",
                        boundary switch
                        {
                            DisplacementRotation or FixedBC => "boundary",
                            TemperatureBC => "temperature-bc",
                            _ => null
                        },
                        RegionKind(boundary.RegionType), boundary.RegionName, step.Name, bWarn, bMsg);
                }), pureThermalStep ? "temperature-bc" : "boundary", step.Name),
                Group(key + "/loads", "Loads", step.Loads.Values.Select(load =>
                {
                    string? regName = load switch { DLoad d => d.SurfaceName, FilmHeatTransfer f => f.SurfaceName, RadiationHeatTransfer r => r.SurfaceName, DFlux df => df.SurfaceName, _ => load.RegionName };
                    RegionTypeEnum regType = load is DLoad or FilmHeatTransfer or RadiationHeatTransfer or DFlux ? RegionTypeEnum.SurfaceName : load.RegionType;
                    var (lWarn, lMsg) = CheckRegion(regType, regName, load.Name);
                    return Item(key + "/loads", "load", load, load switch
                    {
                        FilmHeatTransfer fht => $"{fht.RegionType}: {fht.SurfaceName} · h={fht.FilmCoefficient.Value:G5}, T={fht.SinkTemperature.Value:G5}",
                        RadiationHeatTransfer rht => $"{rht.RegionType}: {rht.SurfaceName} · ε={rht.Emissivity.Value:G4}, T={rht.SinkTemperature.Value:G5}",
                        CFlux cf => $"{cf.RegionType}: {cf.RegionName} · {cf.Magnitude.Value:G5}",
                        DFlux df => $"{df.RegionType}: {df.SurfaceName} · {df.Magnitude.Value:G5}",
                        BodyFlux bf => $"{bf.RegionType}: {bf.RegionName} · {bf.Magnitude.Value:G5}",
                        _ => $"{load.RegionType}: {load.RegionName}"
                    }, load switch
                    {
                        CLoad or STLoad => "force", GravityLoad => "gravity", CentrifLoad => "centrifugal",
                        DLoad pressure when pressure.GetType() == typeof(DLoad) => "pressure",
                        CFlux or DFlux or BodyFlux or FilmHeatTransfer or RadiationHeatTransfer => "thermal-load",
                        _ => null
                    }, RegionKind(regType), regName, step.Name, lWarn, lMsg);
                }), loadCreator, step.Name),
                Group(key + "/defined-fields", "Defined Fields", step.DefinedFields.Values.Select(field =>
                    field is DefinedTemperature dt
                        ? Item(key + "/defined-fields", "defined-field", dt,
                            $"{dt.RegionType}: {dt.RegionName} · T={dt.Temperature.Value:G6}",
                            editor: "defined-temperature", regionKind: RegionKind(dt.RegionType), region: dt.RegionName, step: step.Name)
                        : Item(key + "/defined-fields", "defined-field", field, $"{field.GetType().Name} (read-only)", step: step.Name)),
                    step.GetType() == typeof(StaticStep) ? "defined-temperature" : null, step.Name)
            ]);
        });
        var modelChildren = new List<ModelTreeNode>();
        if (geometryTree != null) modelChildren.Add(geometryTree);

        var featuresChildren = new List<ModelTreeNode>
        {
            Group("model/features/reference-points", "Reference Points", mesh.ReferencePoints.Values.Select(point =>
                Item("model/features/reference-points", "reference-point", point,
                    $"({point.X.Value:G6}, {point.Y.Value:G6}, {point.Z.Value:G6})", editor: "reference-point")), "reference-point"),
            Group("model/features/coordinate-systems", "Coordinate Systems", mesh.CoordinateSystems.Values.Select(system =>
                Item("model/features/coordinate-systems", "coordinate-system", system,
                    $"{system.Type} @ ({system.X1.Value:G6}, {system.Y1.Value:G6}, {system.Z1.Value:G6})",
                    editor: "coordinate-system")), "coordinate-system")
        };
        if (model.Cylinders.Count > 0)
        {
            featuresChildren.Insert(1, Group("model/features/cylinders", "Cylinders", model.Cylinders.Values.Select(cylinder =>
                Item("model/features/cylinders", "cylinder", cylinder,
                    $"Radius {cylinder.Radius:G5} · Height {cylinder.Height:G5} (read-only)"))));
        }

        // Canonical Engineer Sequence: Geometry -> Mesh -> Features -> Parameters -> Materials -> Sections -> Orientations -> Constraints -> Contacts -> Amplitudes -> Initial Conditions -> Steps -> CalculiX Keywords
        modelChildren.Add(meshTree);
        modelChildren.Add(Group("model/features", "Features", featuresChildren));
        modelChildren.Add(Group("model/parameters", "Parameters", model.Parameters.Values.Select(p =>
            new ModelTreeNode("model/parameters/" + Uri.EscapeDataString(p.Name), "parameter", p.Name, null,
                nameof(EquationParameter), true,
                p.Equation.IsEquation() ? $"{p.Equation.String} (= {p.Value:G6})" : $"{p.Value:G6}",
                "parameter", null, null, null, [])), "parameter"));
        modelChildren.Add(Group("model/materials", "Materials", model.Materials.Values.Select(material =>
            Item("model/materials", "material", material,
                (material.TemperatureDependent ? "T-dep · " : "") + string.Join(", ", material.Properties.Select(p => p.GetType().Name)),
                material.Properties.OfType<ElasticLamina>().Any() ? "material-lamina" :
                !material.TemperatureDependent && material.Properties.OfType<Elastic>().Count() == 1 &&
                material.Properties.OfType<Elastic>().Single().YoungsPoissonsTemp.Length == 1 &&
                material.Properties.OfType<Density>().Count() <= 1 &&
                material.Properties.OfType<Density>().SingleOrDefault()?.DensityTemp.Length is null or 1 ? "material" : "material-thermal")), "material"));

        var sectionCoverage = ProjectSections.Read(model).Coverage;
        bool hasUnassignedSections = !sectionCoverage.CanSolve || sectionCoverage.UnassignedElements > 0;
        string? sectionWarnText = hasUnassignedSections
            ? (sectionCoverage.UnassignedElements > 0
                ? $"{sectionCoverage.UnassignedElements} element(s) lack an active section assignment."
                : "Assign an active section before solving.")
            : null;
        modelChildren.Add(Group("model/sections", "Sections", model.Sections.Values.Select(section =>
            section switch
            {
                CompositeShellSection css => Item("model/sections", "section", css,
                    $"{css.GetSolverLayers().Count} layers · t={css.GetTotalThickness():G5}{(css.Symmetric ? " (sym)" : "")} → {css.RegionType}: {css.RegionName}",
                    "composite-section", RegionKind(css.RegionType), css.RegionName,
                    hasWarning: !RegionExists(css.RegionType, css.RegionName),
                    warningText: CheckRegion(css.RegionType, css.RegionName, css.Name).Msg),
                ShellSection sh => Item("model/sections", "section", sh,
                    $"{sh.MaterialName} · t={sh.Thickness.Value:G5} → {sh.RegionType}: {sh.RegionName}",
                    "shell-section", RegionKind(sh.RegionType), sh.RegionName,
                    hasWarning: !RegionExists(sh.RegionType, sh.RegionName),
                    warningText: CheckRegion(sh.RegionType, sh.RegionName, sh.Name).Msg),
                _ => Item("model/sections", "section", section,
                    $"{section.MaterialName} → {section.RegionType}: {section.RegionName}",
                    section is SolidSection ? "section" : null, RegionKind(section.RegionType), section.RegionName,
                    hasWarning: !RegionExists(section.RegionType, section.RegionName),
                    warningText: CheckRegion(section.RegionType, section.RegionName, section.Name).Msg)
            }), "section", hasWarning: hasUnassignedSections, warningText: sectionWarnText));

        if (model.MaterialOrientations.Count > 0 || mesh.Elements.Values.Any(e => e is FeElement2D))
        {
            modelChildren.Add(Group("model/material-orientations", "Material Orientations", model.MaterialOrientations.Values.Select(o =>
            {
                var (oWarn, oMsg) = CheckRegion(o.RegionType, o.RegionName, o.Name);
                return Item("model/material-orientations", "material-orientation", o,
                    $"{o.CoordinateSystemName} · {o.ReferenceAxis} {(o.RotationAngle.Value >= 0 ? "+" : "")}{o.RotationAngle.Value:G5}° → {o.RegionType}: {o.RegionName}",
                    editor: "material-orientation", regionKind: RegionKind(o.RegionType), region: o.RegionName,
                    hasWarning: oWarn, warningText: oMsg);
            }), "material-orientation"));
        }

        modelChildren.Add(Group("model/constraints", "Constraints", model.Constraints.Values.Select(constraint =>
        {
            var (cWarn, cMsg) = constraint switch
            {
                RigidBody body => CheckRegion(body.RegionType, body.RegionName, body.Name),
                SurfaceSpring spring => CheckRegion(spring.RegionType, spring.RegionName, spring.Name),
                _ => CheckRegion(constraint.MasterRegionType, constraint.MasterRegionName, constraint.Name) is { Warn: true } m
                    ? m : CheckRegion(constraint.SlaveRegionType, constraint.SlaveRegionName, constraint.Name)
            };
            return Item("model/constraints", "constraint", constraint, constraint switch
            {
                RigidBody body => $"{body.ReferencePointName} → {body.RegionType}: {body.RegionName}",
                SurfaceSpring spring => $"{spring.RegionType}: {spring.RegionName}",
                _ => $"{constraint.MasterRegionName} → {constraint.SlaveRegionName}"
            }, editor: constraint is Tie or RigidBody or SurfaceSpring ? "constraint" : null,
            hasWarning: cWarn, warningText: cMsg);
        }), "constraint"));

        modelChildren.Add(Group("model/contacts", "Contacts", [
            Group("model/contacts/interactions", "Surface Interactions", model.SurfaceInteractions.Values.Select(interaction =>
                Item("model/contacts/interactions", "interaction", interaction,
                    string.Join(", ", interaction.Properties.Select(p => p.GetType().Name)), editor: "interaction")), "interaction"),
            Group("model/contacts/pairs", "Contact Pairs", model.ContactPairs.Values.Select(pair =>
            {
                var pWarn = !RegionExists(pair.MasterRegionType, pair.MasterRegionName) || !RegionExists(pair.SlaveRegionType, pair.SlaveRegionName);
                return Item("model/contacts/pairs", "contact-pair", pair,
                    $"{pair.MasterRegionName} → {pair.SlaveRegionName}", editor: "contact-pair",
                    hasWarning: pWarn, warningText: pWarn ? $"Contact '{pair.Name}' references missing master/slave surface." : null);
            }), "contact-pair")
        ], "contact-pair"));

        if (model.Distributions.Count > 0)
        {
            modelChildren.Add(Group("model/distributions", "Distributions", model.Distributions.Values.Select(distribution =>
                Item("model/distributions", "distribution", distribution, $"{distribution.GetType().Name} (read-only)"))));
        }

        modelChildren.Add(Group("model/amplitudes", "Amplitudes", model.Amplitudes.Values.Select(amplitude =>
            Item("model/amplitudes", "amplitude", amplitude, editor: "amplitude")), "amplitude"));
        modelChildren.Add(Group("model/initial-conditions", "Initial Conditions", model.InitialConditions.Values.Select(condition =>
            condition is InitialTemperature it
                ? Item("model/initial-conditions", "initial-condition", it,
                    $"{it.RegionType}: {it.RegionName} · T={it.Temperature.Value:G6}",
                    editor: "initial-temperature", regionKind: RegionKind(it.RegionType), region: it.RegionName,
                    hasWarning: !RegionExists(it.RegionType, it.RegionName),
                    warningText: CheckRegion(it.RegionType, it.RegionName, it.Name).Msg)
                : Item("model/initial-conditions", "initial-condition", condition, $"{condition.GetType().Name} (read-only)")), "initial-temperature"));
        modelChildren.Add(Group("model/steps", "Steps", steps, "step"));

        var keywordCount = model.CalculixUserKeywords?.Count ?? 0;
        var keywordChildren = model.CalculixUserKeywords == null
            ? []
            : model.CalculixUserKeywords
                .Select((kv, idx) => new ModelTreeNode(
                    $"model/keywords/{idx}", "keyword",
                    kv.Value.Data.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim() ?? $"Keyword #{idx + 1}",
                    null, nameof(CalculixUserKeyword), kv.Value.Active,
                    $"Path [{string.Join(",", kv.Key)}]", "keywords", null, null, null, []))
                .ToArray();
        modelChildren.Add(Group("model/keywords", "CalculiX Keywords", keywordChildren, "keywords",
            detailsOverride: keywordCount > 0 ? $"{keywordCount} custom card(s)" : "Inspect / inject cards"));

        return [
            new("model", "model", "Model", null, nameof(FeModel), null, model.Name, null, null, null, null, modelChildren.ToArray()),
            Group("analyses", "Analyses", analysisNodes ?? [], "analysis-job",
                hasWarning: hasUnassignedSections, warningText: sectionWarnText)
        ];
    }

    private static ModelTreeNode? BuildGeometryBranch(FeModel model, ProjectGeometrySource? geometrySource)
    {
        if (geometrySource == null) return null;
        var topology = geometrySource.Topology;
        var physicalMap = new Dictionary<(int Dimension, int Tag), string>();
        if (topology != null)
            foreach (var g in topology.PhysicalGroups)
                physicalMap[(g.Dimension, g.Tag)] = g.Name ?? "";
        var volumeNodes = topology == null ? Array.Empty<ModelTreeNode>() : topology.Entities
            .Where(e => e.Dimension == 3).OrderBy(e => e.Tag).Select(v =>
            {
                string dims = v.Bounds.Length == 6
                    ? $"{v.Bounds[3] - v.Bounds[0]:G4} × {v.Bounds[4] - v.Bounds[1]:G4} × {v.Bounds[5] - v.Bounds[2]:G4}"
                    : "";
                string partName = $"CAD_VOLUME_{v.Tag}";
                string? matchingPart = model.Mesh.Parts.ContainsKey(partName) ? partName : null;
                return new ModelTreeNode(
                    $"model/geometry/volumes/{v.Tag}", "cad-volume", $"Volume {v.Tag}", null, "CadVolume", true,
                    $"{v.BoundaryTags.Length} faces · {dims}", "cad-volume", null,
                    matchingPart != null ? "part" : null, matchingPart, []);
            }).ToArray();
        var faceNodes = topology == null ? Array.Empty<ModelTreeNode>() : topology.Entities
            .Where(e => e.Dimension == 2).OrderBy(e => e.Tag).Select(f =>
            {
                string? surfaceName = ProjectGeometry.ResolveMeshSurfaceName(model.Mesh, f, physicalMap);
                string dims = f.Bounds.Length == 6
                    ? $"{f.Bounds[3] - f.Bounds[0]:G4} × {f.Bounds[4] - f.Bounds[1]:G4} × {f.Bounds[5] - f.Bounds[2]:G4}"
                    : "";
                return new ModelTreeNode(
                    $"model/geometry/faces/{f.Tag}", "cad-face",
                    surfaceName ?? $"Face {f.Tag}", null, "CadFace", true,
                    $"CAD tag {f.Tag} · {dims}", "cad-face", null,
                    surfaceName != null ? "surface" : null, surfaceName, []);
            }).ToArray();
        var setupNodes = model.Mesh.MeshSetupItems.Values.Select(item =>
            new ModelTreeNode(
                "model/geometry/mesh-setup/" + Uri.EscapeDataString(item.Name), "mesh-setup", item.Name, null,
                item.GetType().Name, item.Active, MeshSetupDetails(item), "mesh-setup", null, null, null, [])).ToArray();
        string ext = Path.GetExtension(geometrySource.FileName).TrimStart('.').ToUpperInvariant();
        var sourceNode = new ModelTreeNode("model/geometry/source", "cad-source", geometrySource.FileName, null,
            "CadSource", true, $"{ext} · {geometrySource.Data.LongLength:N0} bytes", "cad-source", null, null, null, []);
        var children = new List<ModelTreeNode>
        {
            sourceNode,
            new("model/geometry/volumes", "collection", "CAD Volumes", null, "", null, $"{volumeNodes.Length} items", null, "geometry", null, null, volumeNodes),
            new("model/geometry/faces", "collection", "CAD Faces", null, "", null, $"{faceNodes.Length} items", null, "geometry", null, null, faceNodes),
            new("model/geometry/mesh-setup", "collection", "Mesh Setup", null, "", null, $"{setupNodes.Length} items", null, "mesh-setup", null, null, setupNodes)
        };
        return new("model/geometry", "collection", "Geometry", null, "", null,
            $"{ext} · {volumeNodes.Length} vol · {faceNodes.Length} faces", null, "geometry", null, null, children.ToArray());
    }

    private static string MeshSetupDetails(MeshSetupItem item) => item switch
    {
        MeshingParameters p => $"Max {p.MaxH:G5}" + (p.MinH > 0 ? $" · Min {p.MinH:G5}" : "") + (p.SecondOrder ? " · 2nd order" : " · 1st order"),
        TetrahedralGmsh t => $"{t.AlgorithmMesh3D}" + (t.OptimizeFirstOrderSolid != CaeMesh.Meshing.GmshOptimizeFirstOrderSolidEnum.None ? " · Optimize" : ""),
        BoxMeshSize b => $"Size {b.MeshSize:G5} · [{b.XMin:G4}..{b.XMax:G4}]",
        CadFaceMeshSize f => $"Face {f.FaceTag} · Size {f.MeshSize:G5} · Dist {f.TransitionDistance:G5}",
        _ => item.GetType().Name
    };

    /// <summary>Resolve identities against the current model, never trust client-provided membership.</summary>
    public static ModelTreeSelection Select(string path, string key) => Select(StaticProjectArchive.Open(path).Model, key);

    public static ModelTreeSelection Select(FeModel meshModel, string key)
    {
        static IEnumerable<ModelTreeNode> Walk(IEnumerable<ModelTreeNode> nodes) =>
            nodes.SelectMany(node => new[] { node }.Concat(Walk(node.Children)));
        var node = Walk(Build(meshModel, null, null)).SingleOrDefault(node => node.Key == key)
            ?? throw new ArgumentException("The selected model object no longer exists.");
        var mesh = meshModel.Mesh;
        var faces = new List<ProjectElementFace>();
        int[] nodes;
        if (node.RegionKind == "node-set") nodes = mesh.NodeSets[node.Region!].Labels;
        else if (node.RegionKind == "surface")
        {
            var surface = mesh.Surfaces[node.Region!];
            if (surface.Type == FeSurfaceType.Element && surface.ElementFaces != null)
                foreach (var face in surface.ElementFaces)
                    foreach (int id in ElementIds(mesh, mesh.ElementSets[face.Value]))
                    {
                        faces.Add(new(id, face.Key.ToString()));
                        if (faces.Count > ProjectSurfaces.MaximumFaces)
                            throw new NotSupportedException("Surface preview supports at most 100 faces. The complete surface remains in the model.");
                    }
            nodes = faces.Count > 0 ? faces.SelectMany(face =>
                mesh.Elements[face.ElementId].GetNodeIdsFromFaceName(Enum.Parse<FeFaceName>(face.Face))).Distinct().ToArray()
                : mesh.NodeSets[surface.NodeSetName].Labels;
        }
        else if (node.RegionKind is "part" or "element-set")
        {
            int[] ids = node.RegionKind == "part" ? mesh.Parts[node.Region!].Labels : ElementIds(mesh, mesh.ElementSets[node.Region!]);
            nodes = ids.SelectMany(id => mesh.Elements[id].NodeIds).Distinct().Take(10001).ToArray();
        }
        else throw new NotSupportedException("This object has no supported mesh region to preview.");
        if (nodes.Length > 10000) throw new NotSupportedException("Region preview supports at most 10000 nodes. The complete region remains in the model.");
        return new(nodes.Distinct().Order().ToArray(), faces.Distinct().ToArray());
    }

    /// <summary>High-capacity renderer highlight membership for tree items (filled faces, elements or nodes).</summary>
    public static ModelTreeHighlight Highlight(FeModel meshModel, string key) => Highlight(meshModel, null, key);

    public static ModelTreeHighlight Highlight(ReopenedStaticProject project, string key) => Highlight(project.Model, project.GeometrySource, key);

    private static ModelTreeHighlight Highlight(FeModel meshModel, ProjectGeometrySource? geometrySource, string key)
    {
        static IEnumerable<ModelTreeNode> Walk(IEnumerable<ModelTreeNode> nodes) =>
            nodes.SelectMany(node => new[] { node }.Concat(Walk(node.Children)));
        var node = Walk(Build(meshModel, geometrySource, null)).SingleOrDefault(node => node.Key == key)
            ?? throw new ArgumentException("The selected model object no longer exists.");
        var mesh = meshModel.Mesh;
        const int limit = ProjectMeshNodeSelection.MaximumNodes;
        if (node.RegionKind == "surface")
        {
            var surface = mesh.Surfaces[node.Region!];
            if (surface.Type == FeSurfaceType.Element && surface.ElementFaces != null)
            {
                var faceNodes = new List<int[]>();
                var nodeIds = new HashSet<int>();
                bool truncated = false;
                foreach (var entry in surface.ElementFaces)
                {
                    foreach (int elementId in ElementIds(mesh, mesh.ElementSets[entry.Value]))
                    {
                        if (faceNodes.Count >= limit) { truncated = true; break; }
                        int[] fn = mesh.Elements[elementId].GetNodeIdsFromFaceName(entry.Key);
                        faceNodes.Add(fn);
                        if (nodeIds.Count < limit)
                            foreach (int nid in fn) nodeIds.Add(nid);
                    }
                    if (truncated) break;
                }
                string? notice = truncated
                    ? $"Preview limited to {limit:N0} faces; the complete surface remains in the model."
                    : null;
                return new("surface", nodeIds.Order().Take(limit).ToArray(), [], faceNodes.ToArray(), truncated, notice);
            }
            int[] rawSurfaceNodes = mesh.NodeSets[surface.NodeSetName].Labels;
            bool nsTruncated = rawSurfaceNodes.Length > limit;
            return new("node", rawSurfaceNodes.Distinct().Order().Take(limit).ToArray(), [], [], nsTruncated,
                nsTruncated ? $"Preview limited to {limit:N0} nodes; the complete surface remains in the model." : null);
        }
        if (node.RegionKind is "part" or "element-set")
        {
            int[] rawElements = node.RegionKind == "part"
                ? mesh.Parts[node.Region!].Labels
                : ElementIds(mesh, mesh.ElementSets[node.Region!]);
            bool truncated = rawElements.Length > limit;
            int[] elements = rawElements.Distinct().Order().Take(limit).ToArray();
            int[] nodes = elements.SelectMany(id => mesh.Elements[id].NodeIds).Distinct().Order().Take(limit).ToArray();
            string? notice = truncated
                ? $"Preview limited to {limit:N0} elements; the complete region remains in the model."
                : null;
            return new("element", nodes, elements, [], truncated, notice);
        }
        if (node.RegionKind == "node-set")
        {
            int[] rawNodes = mesh.NodeSets[node.Region!].Labels;
            bool truncated = rawNodes.Length > limit;
            string? notice = truncated
                ? $"Preview limited to {limit:N0} nodes; the complete node set remains in the model."
                : null;
            return new("node", rawNodes.Distinct().Order().Take(limit).ToArray(), [], [], truncated, notice);
        }
        throw new NotSupportedException("This object has no supported mesh region to preview.");
    }

    private static string SurfaceDetails(FeMesh mesh, FeSurface surface)
    {
        if (surface.Type == FeSurfaceType.Element && surface.ElementFaces != null)
        {
            int count = surface.ElementFaces.Values.Sum(setName =>
                mesh.ElementSets.TryGetValue(setName, out var set) ? ElementIds(mesh, set).Length : 0);
            return $"Element · {count} {(count == 1 ? "face" : "faces")}";
        }
        int nodes = surface.NodeSetName != null && mesh.NodeSets.TryGetValue(surface.NodeSetName, out var ns)
            ? ns.Labels.Length : 0;
        return $"Node · {nodes} {(nodes == 1 ? "node" : "nodes")}";
    }

    private static int[] ElementIds(FeMesh mesh, FeElementSet set) => set.CreatedFromParts
        ? mesh.Parts.Values.Where(part => set.Labels.Contains(part.PartId)).SelectMany(part => part.Labels).Distinct().ToArray()
        : set.Labels;
}
