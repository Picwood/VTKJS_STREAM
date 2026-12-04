using System.Buffers.Binary;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using CaeGlobals;
using CaeMesh;
using CaeMesh.Meshing;
using CaeModel;
using FileInOut.Output;
using FileInOut.Output.Calculix;

namespace Mustelem.Persistence;

/// <summary>Versioned analysis-definition metadata for a bounded, numeric static model.</summary>
public static class StaticModelMetadata
{
    /// <summary>Shared lock serializing global MyNCalc.ExistingParameters updates across models.</summary>
    public static readonly object EquationLock = new();

    internal sealed record ArchiveData(byte[] Metadata, byte[] Mesh);
    private sealed record Entity(string Kind, Dictionary<string, JsonElement> Values);
    private readonly record struct Node(int Id, double X, double Y, double Z);
    private readonly record struct Element(int Id, int[] Nodes, string? Kind = null);
    private sealed record EquationValueData(double Value,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Equation = null);
    private sealed record ParameterData(string Name, EquationValueData Value);
    private sealed record CompositeLayerData(string MaterialName, EquationValueData Thickness, EquationValueData Angle);
    private sealed record MaterialOrientationData(string Name, bool Active, string RegionName, RegionTypeEnum RegionType,
        string CoordinateSystemName, MaterialOrientationAxisEnum ReferenceAxis, EquationValueData RotationAngle, int SymbolDensity);
    private sealed record PartData(Entity State, int Id, int[] Elements, FeElementTypeLinearHexa HexaType,
        FeElementTypeLinearTetra TetraType = FeElementTypeLinearTetra.None,
        FeElementTypeParabolicTetra ParabolicTetraType = FeElementTypeParabolicTetra.None,
        FeElementTypeParabolicWedge ParabolicWedgeType = FeElementTypeParabolicWedge.None,
        FeElementTypeParabolicHexa ParabolicHexaType = FeElementTypeParabolicHexa.None,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] FeElementTypeLinearWedge LinearWedgeType = FeElementTypeLinearWedge.None,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] FeElementTypeLinearTria LinearTriaType = FeElementTypeLinearTria.None,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] FeElementTypeParabolicTria ParabolicTriaType = FeElementTypeParabolicTria.None,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] FeElementTypeLinearQuad LinearQuadType = FeElementTypeLinearQuad.None,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] FeElementTypeParabolicQuad ParabolicQuadType = FeElementTypeParabolicQuad.None);
    private sealed record Set(string Name, int[] Labels, bool CreatedFromParts = false);
    private sealed record Surface(string Name, string? NodeSet, string? SourceNodeSet, FeSurfaceType Type, FeSurfaceCreatedFrom CreatedFrom, double Area, int[]? FaceIds, Dictionary<FeFaceName, string>? Faces);
    private sealed record MaterialPropertyData(string Kind, double[][] Data, PlasticHardening? Hardening = null, double? ReferenceTemperature = null);
    private sealed record MaterialData(Entity State, double[][]? Elastic, double[][]? Density = null, bool DensityFirst = false,
        MaterialPropertyData[]? Properties = null);
    private sealed record SurfaceInteractionData(Entity State, Entity[] Properties);
    private sealed record StepData(Entity State, Entity[] Boundaries, Entity[] Loads, Entity[] Fields, Entity[] History,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Entity[]? DefinedFields = null);
    private sealed record UserKeywordData(int[] Path, string Data);
    private sealed record Document(int Version, string Name, UnitSystemType Units, Node[] Nodes, Element[] Elements,
        Entity? Part, Set[] NodeSets, Set[] ElementSets, Surface[] Surfaces, MaterialData[] Materials,
        Entity[] Sections, StepData[] Steps, Entity Properties, PartData[]? Parts = null,
        Entity[]? ReferencePoints = null, Entity[]? Amplitudes = null, Entity[]? Cylinders = null,
        SurfaceInteractionData[]? SurfaceInteractions = null, Entity[]? ContactPairs = null,
        Entity[]? Constraints = null, UserKeywordData[]? UserKeywords = null,
        Entity[]? CoordinateSystems = null, Entity[]? MeshSetupItems = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Entity[]? InitialConditions = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ParameterData[]? Parameters = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] MaterialOrientationData[]? MaterialOrientations = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? NumberOfCycles = null);
    private static readonly JsonSerializerOptions Options = new()
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals
    };
    private static readonly Dictionary<Type, string[]> Fields = new()
    {
        [typeof(Material)] = Split("Name Active Description TemperatureDependent"),
        [typeof(SolidSection)] = Split("Name Active MaterialName RegionName RegionType Thickness"),
        [typeof(StaticStep)] = Split("Name Active RunAnalysis Perturbation Nlgeom MaxIncrements IncrementationType SolverType OutputFrequency TimePeriod InitialTimeIncrement MinTimeIncrement MaxTimeIncrement Direct"),
        [typeof(FrequencyStep)] = Split("Name Active RunAnalysis Perturbation SolverType OutputFrequency NumOfFrequencies LowerFrequency UpperFrequency Storage"),
        [typeof(BuckleStep)] = Split("Name Active RunAnalysis Perturbation SolverType OutputFrequency NumOfBucklingFactors Accuracy"),
        [typeof(HeatTransferStep)] = Split("Name Active RunAnalysis Perturbation Nlgeom MaxIncrements IncrementationType SolverType OutputFrequency TimePeriod InitialTimeIncrement MinTimeIncrement MaxTimeIncrement Direct SteadyState Deltmx"),
        [typeof(UncoupledTempDispStep)] = Split("Name Active RunAnalysis Perturbation Nlgeom MaxIncrements IncrementationType SolverType OutputFrequency TimePeriod InitialTimeIncrement MinTimeIncrement MaxTimeIncrement Direct SteadyState Deltmx"),
        [typeof(CoupledTempDispStep)] = Split("Name Active RunAnalysis Perturbation Nlgeom MaxIncrements IncrementationType SolverType OutputFrequency TimePeriod InitialTimeIncrement MinTimeIncrement MaxTimeIncrement Direct SteadyState Deltmx"),
        [typeof(InitialTemperature)] = Split("Name Active RegionName RegionType NodeId Temperature DistributionName"),
        [typeof(DefinedTemperature)] = Split("Name Active RegionName RegionType AmplitudeName Type NodeId Temperature DistributionName"),
        [typeof(DisplacementRotation)] = Split("Name Active RegionName RegionType AmplitudeName CoordinateSystemName Complex PhaseDeg U1 U2 U3 UR1 UR2 UR3"),
        [typeof(TemperatureBC)] = Split("Name Active RegionName RegionType AmplitudeName CoordinateSystemName Complex PhaseDeg NodeId Temperature DistributionName"),
        [typeof(STLoad)] = Split("Name Active SurfaceName RegionType AmplitudeName CoordinateSystemName Complex PhaseDeg F1 F2 F3 DistributionName"),
        [typeof(DLoad)] = Split("Name Active SurfaceName RegionType AmplitudeName CoordinateSystemName Complex PhaseDeg ElementId ElementFaceName Magnitude DistributionName"),
        [typeof(FixedBC)] = Split("Name Active RegionName RegionType AmplitudeName CoordinateSystemName Complex PhaseDeg"),
        [typeof(CLoad)] = Split("Name Active RegionName RegionType NodeId AmplitudeName CoordinateSystemName Complex PhaseDeg F1 F2 F3"),
        [typeof(GravityLoad)] = Split("Name Active RegionName RegionType AmplitudeName CoordinateSystemName Complex PhaseDeg F1 F2 F3"),
        [typeof(CentrifLoad)] = Split("Name Active RegionName RegionType AmplitudeName CoordinateSystemName Complex PhaseDeg Axisymmetric X Y Z N1 N2 N3 RotationalSpeed"),
        [typeof(CFlux)] = Split("Name Active RegionName RegionType AmplitudeName CoordinateSystemName Complex PhaseDeg AddFlux Magnitude"),
        [typeof(DFlux)] = Split("Name Active SurfaceName RegionType AmplitudeName CoordinateSystemName Complex PhaseDeg Magnitude"),
        [typeof(BodyFlux)] = Split("Name Active RegionName RegionType AmplitudeName CoordinateSystemName Complex PhaseDeg Magnitude"),
        [typeof(FilmHeatTransfer)] = Split("Name Active SurfaceName RegionType AmplitudeName CoordinateSystemName Complex PhaseDeg SinkTemperature FilmCoefficient CoefficientAmplitudeName"),
        [typeof(RadiationHeatTransfer)] = Split("Name Active SurfaceName RegionType AmplitudeName CoordinateSystemName Complex PhaseDeg CavityRadiation CavityName SinkTemperature Emissivity EmissivityAmplitudeName"),
        [typeof(NodalFieldOutput)] = Split("Name Active Variables LastIterations ContactElements Global"),
        [typeof(ElementFieldOutput)] = Split("Name Active Variables Output LastIterations ContactElements Global"),
        [typeof(ContactFieldOutput)] = Split("Name Active Variables LastIterations ContactElements Global"),
        [typeof(NodalHistoryOutput)] = Split("Name Active Variables RegionName RegionType TotalsType Global"),
        [typeof(ElementHistoryOutput)] = Split("Name Active Variables RegionName RegionType TotalsType Global"),
        [typeof(ContactHistoryOutput)] = Split("Name Active Variables RegionName RegionType TotalsType Global"),
        [typeof(SectionHistoryOutput)] = Split("Name Active Variables RegionName RegionType TotalsType Global"),
        [typeof(FeReferencePoint)] = Split("Name Active X Y Z"),
        [typeof(CoordinateSystem)] = Split("Name Active Type X1 Y1 Z1 X2 Y2 Z2 X3 Y3 Z3"),
        [typeof(AmplitudeTabular)] = Split("Name Active TimeSpan ShiftX ShiftY TimeAmplitude"),
        [typeof(FeCylinder)] = Split("Name Active Center Radius Direction Height ExtraRadius Chamfer TargetRadius NumberOfLayers Tolerance"),
        [typeof(SurfaceInteraction)] = Split("Name Active"),
        [typeof(SurfaceBehavior)] = Split("PressureOverclosureType C0 P0 K Sinf PressureOverclosure"),
        [typeof(Friction)] = Split("Coefficient StickSlope"),
        [typeof(GapConductance)] = Split("GapConductanceType ConductnancePressureTemp"),
        [typeof(ContactPair)] = Split("Name Active SurfaceInteractionName Method SmallSliding Adjust AdjustmentSize MasterRegionType MasterRegionName SlaveRegionType SlaveRegionName"),
        [typeof(Tie)] = Split("Name Active MasterRegionName MasterRegionType SlaveRegionName SlaveRegionType PositionTolerance Adjust"),
        [typeof(RigidBody)] = Split("Name Active ReferencePointName RegionName RegionType"),
        [typeof(SurfaceSpring)] = Split("Name Active RegionName RegionType StiffnessPerArea K1 K2 K3"),
        [typeof(MeshingParameters)] = Split("Name Active MaxH MinH SecondOrder RelativeSize"),
        [typeof(CadFaceMeshSize)] = Split("Name Active FaceTag MeshSize TransitionDistance SourceSha256 TopologySha256"),
        [typeof(BoxMeshSize)] = Split("Name Active MeshSize XMin YMin ZMin XMax YMax ZMax"),
        [typeof(TetrahedralGmsh)] = Split("Name Active AlgorithmMesh3D OptimizeFirstOrderSolid NumberOfThreads"),
        [typeof(MeshPart)] = Split("Name Active"),
        [typeof(ModelProperties)] = Split("ModelSpace ModelWorkflow ModelType AbsoluteZero StefanBoltzmann NewtonGravity")
    };
    private static string[] Split(string value) => value.Split(' ');
    private static double Number(EquationContainer value)
    {
        if (value.IsEquation()) throw new NotSupportedException("Model metadata requires numeric values, not equations.");
        return value.Value;
    }
    private static double MaterialNumber(EquationContainer value)
    {
        double number = Number(value);
        if (!double.IsFinite(number)) throw new NotSupportedException("Material metadata requires finite numeric values.");
        return number;
    }
    private static double[][] Values(EquationContainer[][] values) => values.Select(row =>
        row.Select(MaterialNumber).ToArray()).ToArray();
    private static bool FiniteTable(double[][]? table, int width) => table is { Length: > 0 } &&
        table.All(row => row != null && row.Length == width && row.All(double.IsFinite));
    private static Entity Capture(object value)
    {
        Type type = value.GetType();
        if (!Fields.TryGetValue(type, out var names)) throw new NotSupportedException("Unsupported model definition: " + type.Name);
        var fields = new Dictionary<string, JsonElement>();
        foreach (string name in names)
        {
            object? item = type.GetProperty(name)!.GetValue(value);
            fields.Add(name, JsonSerializer.SerializeToElement(item is EquationContainer equation ? Number(equation) : item, Options));
        }
        return new Entity(type.Name, fields);
    }
    private static T Apply<T>(Entity entity, T value) where T : notnull
    {
        Type type = value.GetType();
        if (entity == null || entity.Values == null) throw new InvalidDataException("Missing model entity.");
        if (entity.Kind != type.Name || entity.Values.Count != Fields[type].Length ||
            entity.Values.Keys.Except(Fields[type]).Any()) throw new InvalidDataException("Invalid model entity schema.");
        // StaticStep setters constrain one another. Restore period first and initial
        // last, so JSON property order cannot clip valid stored increments.
        // FrequencyStep LowerFrequency / UpperFrequency also cross-check one another.
        foreach (var field in entity.Values.OrderBy(field => value switch
        {
            StaticStep => field.Key switch { "TimePeriod" => 1, "MaxTimeIncrement" => 2, "MinTimeIncrement" => 3, "InitialTimeIncrement" => 4, _ => 0 },
            FrequencyStep => field.Key switch { "LowerFrequency" => 1, "UpperFrequency" => 2, _ => 0 },
            _ => 0
        }))
        {
            PropertyInfo property = type.GetProperty(field.Key)!;
            if (property.GetValue(value) is EquationContainer equation)
                equation.SetEquationFromValue(field.Value.Deserialize<double>(Options), enableEquationChanged: true);
            else
            {
                object? parsed = field.Value.Deserialize(property.PropertyType, Options);
                if (parsed == null && value is RadiationHeatTransfer && field.Key == "CavityName")
                    continue;
                if (property.PropertyType.IsEnum && parsed != null)
                {
                    long bits = Convert.ToInt64(parsed);
                    bool valid = Enum.IsDefined(property.PropertyType, parsed);
                    if (Attribute.IsDefined(property.PropertyType, typeof(FlagsAttribute)))
                    {
                        long allowed = Enum.GetValues(property.PropertyType).Cast<object>().Aggregate(0L, (mask, item) => mask | Convert.ToInt64(item));
                        valid = (bits & ~allowed) == 0;
                    }
                    if (!valid) throw new InvalidDataException("Invalid enum value: " + field.Key);
                }
                property.SetValue(value, parsed);
            }
        }
        return value;
    }
    private static string Name(Entity value) => value.Values["Name"].GetString()!;
    internal static string CanonicalInput(string input) => Regex.Replace(input.Replace("\r\n", "\n"),
        @"(?m)^Hash: [^,\n]+, Date: \d{4}-\d{2}-\d{2},", "Hash: <id>, Date: <date>,");
    public static string ExportInput(FeModel model)
    {
        lock (EquationLock)
        {
            model.UnitSystem?.SetConverterUnits();
            if (model.Parameters.Values.Count > 0) model.UpdateNCalcParameters();
            return model.Mesh.GetInactivePartNames().Length == 0
                ? CalculixFileWriter.GetInputText(model, ConvertPyramidsToEnum.Wedges)
                : CalculixFileWriter.GetActiveInputText(model, ConvertPyramidsToEnum.Wedges);
        }
    }
    private static string Deck(FeModel model) => CanonicalInput(ExportInput(model));

    private static EquationValueData CaptureEquation(EquationContainer container)
    {
        double value = container.Value;
        if (!double.IsFinite(value))
            throw new NotSupportedException("Model metadata requires finite equation values.");
        return container.IsEquation()
            ? new EquationValueData(value, container.String)
            : new EquationValueData(value);
    }

    private static void ApplyEquation(EquationContainer container, EquationValueData data)
    {
        if (data == null) throw new InvalidDataException("Missing equation metadata.");
        if (data.Equation != null)
        {
            string eq = data.Equation.Trim();
            if (!eq.StartsWith('=') || eq.Length > 512)
                throw new InvalidDataException("Invalid equation syntax in metadata.");
            container.SetEquation(eq, enableEquationChanged: false);
            if (!double.IsFinite(container.Value))
                throw new InvalidDataException("Equation did not evaluate to a finite value.");
        }
        else
        {
            if (!double.IsFinite(data.Value))
                throw new InvalidDataException("Invalid non-finite numeric value in metadata.");
            container.SetEquationFromValue(data.Value, enableEquationChanged: false);
        }
    }

    private static Entity CaptureSection(Section section, int version)
    {
        if (section is SolidSection solid) return Capture(solid);
        if (version < 37) throw new NotSupportedException("Shell and composite sections require metadata v37 or later.");
        if (section is CompositeShellSection composite)
        {
            if (composite.TwoD) throw new NotSupportedException("Only 3D composite shell sections are supported.");
            if (composite.Layers == null || composite.Layers.Count == 0)
                throw new NotSupportedException("Composite shell section must define at least one layer.");
            var layers = composite.Layers.Select(layer =>
                new CompositeLayerData(layer.MaterialName, CaptureEquation(layer.Thickness), CaptureEquation(layer.Angle))).ToArray();
            var values = new Dictionary<string, JsonElement>
            {
                ["Name"] = JsonSerializer.SerializeToElement(composite.Name, Options),
                ["Active"] = JsonSerializer.SerializeToElement(composite.Active, Options),
                ["RegionName"] = JsonSerializer.SerializeToElement(composite.RegionName, Options),
                ["RegionType"] = JsonSerializer.SerializeToElement(composite.RegionType, Options),
                ["Offset"] = JsonSerializer.SerializeToElement(CaptureEquation(composite.Offset), Options),
                ["Symmetric"] = JsonSerializer.SerializeToElement(composite.Symmetric, Options),
                ["Layers"] = JsonSerializer.SerializeToElement(layers, Options),
            };
            return new Entity(nameof(CompositeShellSection), values);
        }
        if (section is ShellSection shell)
        {
            if (shell.TwoD) throw new NotSupportedException("Only 3D shell sections are supported.");
            var values = new Dictionary<string, JsonElement>
            {
                ["Name"] = JsonSerializer.SerializeToElement(shell.Name, Options),
                ["Active"] = JsonSerializer.SerializeToElement(shell.Active, Options),
                ["MaterialName"] = JsonSerializer.SerializeToElement(shell.MaterialName, Options),
                ["RegionName"] = JsonSerializer.SerializeToElement(shell.RegionName, Options),
                ["RegionType"] = JsonSerializer.SerializeToElement(shell.RegionType, Options),
                ["Thickness"] = JsonSerializer.SerializeToElement(CaptureEquation(shell.Thickness), Options),
                ["Offset"] = JsonSerializer.SerializeToElement(CaptureEquation(shell.Offset), Options),
                ["Angle"] = JsonSerializer.SerializeToElement(CaptureEquation(shell.Angle), Options),
                ["Composites"] = JsonSerializer.SerializeToElement(shell.Composites, Options),
            };
            return new Entity(nameof(ShellSection), values);
        }
        throw new NotSupportedException("Unsupported section type: " + section.GetType().Name);
    }

    private static Section RestoreSection(Entity entity, int version, FeModel model)
    {
        if (entity == null || entity.Values == null) throw new InvalidDataException("Missing section metadata.");
        if (entity.Kind == nameof(SolidSection))
            return Apply(entity, new SolidSection(Name(entity), "material", "region", RegionTypeEnum.ElementSetName, 1, false));
        if (version < 37) throw new InvalidDataException("Legacy metadata contains shell or composite sections.");
        if (entity.Kind == nameof(ShellSection))
        {
            string name = entity.Values["Name"].GetString() ?? throw new InvalidDataException("Missing shell section name.");
            bool active = entity.Values["Active"].GetBoolean();
            string materialName = entity.Values["MaterialName"].GetString() ?? throw new InvalidDataException("Missing shell section material.");
            string regionName = entity.Values["RegionName"].GetString() ?? throw new InvalidDataException("Missing shell section region.");
            var regionType = entity.Values["RegionType"].Deserialize<RegionTypeEnum>(Options);
            var thickness = entity.Values["Thickness"].Deserialize<EquationValueData>(Options)!;
            var offset = entity.Values["Offset"].Deserialize<EquationValueData>(Options)!;
            var angle = entity.Values["Angle"].Deserialize<EquationValueData>(Options)!;
            bool composites = entity.Values["Composites"].GetBoolean();
            if (!Enum.IsDefined(regionType)) throw new InvalidDataException("Invalid shell section region type.");
            var shell = new ShellSection(name, materialName, regionName, regionType, 1, false)
            {
                Active = active,
                Composites = composites
            };
            ApplyEquation(shell.Thickness, thickness);
            ApplyEquation(shell.Offset, offset);
            ApplyEquation(shell.Angle, angle);
            shell.CheckEquations();
            return shell;
        }
        if (entity.Kind == nameof(CompositeShellSection))
        {
            string name = entity.Values["Name"].GetString() ?? throw new InvalidDataException("Missing composite section name.");
            bool active = entity.Values["Active"].GetBoolean();
            string regionName = entity.Values["RegionName"].GetString() ?? throw new InvalidDataException("Missing composite section region.");
            var regionType = entity.Values["RegionType"].Deserialize<RegionTypeEnum>(Options);
            var offset = entity.Values["Offset"].Deserialize<EquationValueData>(Options)!;
            bool symmetric = entity.Values["Symmetric"].GetBoolean();
            var layerData = entity.Values["Layers"].Deserialize<CompositeLayerData[]>(Options);
            if (!Enum.IsDefined(regionType) || layerData == null || layerData.Length == 0 || layerData.Length > 500)
                throw new InvalidDataException("Invalid composite shell section definition.");
            var layers = new List<CompositeLayer>(layerData.Length);
            foreach (var item in layerData)
            {
                if (string.IsNullOrWhiteSpace(item.MaterialName) || !model.Materials.ContainsKey(item.MaterialName))
                    throw new InvalidDataException("Composite layer references missing material.");
                var layer = new CompositeLayer(item.MaterialName, 1, 0);
                ApplyEquation(layer.Thickness, item.Thickness);
                ApplyEquation(layer.Angle, item.Angle);
                layer.CheckEquations();
                layers.Add(layer);
            }
            var composite = new CompositeShellSection(name, regionName, regionType, layers, false)
            {
                Active = active,
                Symmetric = symmetric
            };
            ApplyEquation(composite.Offset, offset);
            composite.CheckEquations();
            return composite;
        }
        throw new InvalidDataException("Unsupported section type: " + entity.Kind);
    }

    private static bool SameValue(object? left, object? right)
    {
        if (ReferenceEquals(left, right)) return true;
        if (left is Array leftArray && right is Array rightArray)
            return leftArray.Cast<object?>().SequenceEqual(rightArray.Cast<object?>());
        return Equals(left, right);
    }

    private static bool DefaultExcept(object value, object defaults, params string[] allowed)
    {
        var exceptions = allowed.ToHashSet(StringComparer.Ordinal);
        return value.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public)
            .Where(property => property.GetIndexParameters().Length == 0 && property.CanRead &&
                !exceptions.Contains(property.Name))
            .All(property => SameValue(property.GetValue(value), property.GetValue(defaults)));
    }

    private static bool ValidMeshSetupItem(MeshSetupItem item) => item switch
    {
        MeshingParameters value when value.GetType() == typeof(MeshingParameters) =>
            value.Active && value.CreationIds == null && value.CreationData == null &&
            double.IsFinite(value.MaxH) && value.MaxH > 0 && double.IsFinite(value.MinH) &&
            value.MinH >= 0 && value.MinH <= value.MaxH && !value.RelativeSize &&
            DefaultExcept(value, new MeshingParameters(value.Name), "Name", "Active", "MaxH", "MinH",
                "SecondOrder", "RelativeSize", "CreationIds", "CreationData"),
        CadFaceMeshSize value => value.Active && value.CreationIds == null && value.CreationData == null &&
            value.IsProperlyDefined() && DefaultExcept(value, new CadFaceMeshSize(value.Name),
                "Name", "Active", "FaceTag", "MeshSize", "TransitionDistance", "SourceSha256", "TopologySha256"),
        BoxMeshSize value => value.Active && value.CreationIds == null && value.CreationData == null &&
            value.IsProperlyDefined() && DefaultExcept(value, new BoxMeshSize(value.Name),
                "Name", "Active", "MeshSize", "XMin", "YMin", "ZMin", "XMax", "YMax", "ZMax"),
        TetrahedralGmsh value when value.GetType() == typeof(TetrahedralGmsh) =>
            value.Active && value.CreationIds == null && value.CreationData == null && value.NumberOfThreads == 1 &&
            value.AlgorithmMesh3D is GmshAlgorithmMesh3DEnum.Delaunay or GmshAlgorithmMesh3DEnum.Frontal or
                GmshAlgorithmMesh3DEnum.HXT &&
            value.OptimizeFirstOrderSolid is GmshOptimizeFirstOrderSolidEnum.None or
                GmshOptimizeFirstOrderSolidEnum.Gmsh &&
            DefaultExcept(value, new TetrahedralGmsh(value.Name), "Name", "Active", "AlgorithmMesh3D",
                "OptimizeFirstOrderSolid", "NumberOfThreads", "CreationIds", "CreationData"),
        _ => false
    };

    private static Entity[] CaptureMeshSetup(FeMesh mesh)
    {
        if (mesh.MeshSetupItems.Count == 0) return [];
        if (mesh.MeshSetupItems.Count is < 2 or > 4 ||
            mesh.MeshSetupItems.Values.Count(item => item is BoxMeshSize) > 1 ||
            mesh.MeshSetupItems.Values.Count(item => item is CadFaceMeshSize) > 1 ||
            mesh.MeshSetupItems.Values.Count(item => item is MeshingParameters) != 1 ||
            mesh.MeshSetupItems.Values.Count(item => item is TetrahedralGmsh) != 1 ||
            mesh.MeshSetupItems.Values.Any(item => !ValidMeshSetupItem(item)) || !ValidBoxLimits(mesh))
            throw new NotSupportedException("Require one bounded Gmsh sizing and tetrahedral setup pair with at most one local box and one source-bound CAD face refinement.");
        return mesh.MeshSetupItems.Values.Select(Capture).ToArray();
    }

    private static void RestoreMeshSetup(Entity[] definitions, FeMesh mesh)
    {
        if (definitions.Length == 0) return;
        if (definitions.Length is < 2 or > 4 ||
            definitions.Count(item => item.Kind == nameof(BoxMeshSize)) > 1 ||
            definitions.Count(item => item.Kind == nameof(CadFaceMeshSize)) > 1 ||
            definitions.Count(item => item.Kind == nameof(MeshingParameters)) != 1 ||
            definitions.Count(item => item.Kind == nameof(TetrahedralGmsh)) != 1)
            throw new InvalidDataException("Invalid Gmsh mesh setup.");
        foreach (var definition in definitions)
        {
            MeshSetupItem item = definition.Kind switch
            {
                nameof(MeshingParameters) => Apply(definition, new MeshingParameters(Name(definition))),
                nameof(CadFaceMeshSize) => Apply(definition, new CadFaceMeshSize(Name(definition))),
                nameof(BoxMeshSize) => Apply(definition, new BoxMeshSize(Name(definition))),
                nameof(TetrahedralGmsh) => Apply(definition, new TetrahedralGmsh(Name(definition))),
                _ => throw new InvalidDataException("Unsupported mesh setup item.")
            };
            if (!ValidMeshSetupItem(item) || mesh.MeshSetupItems.ContainsKey(item.Name))
                throw new InvalidDataException("Invalid Gmsh mesh setup.");
            mesh.MeshSetupItems.Add(item.Name, item);
        }
        if (!ValidBoxLimits(mesh)) throw new InvalidDataException("Local mesh size exceeds global min/max limits.");
    }

    private static bool ValidBoxLimits(FeMesh mesh)
    {
        var box = mesh.MeshSetupItems.Values.OfType<BoxMeshSize>().SingleOrDefault();
        var sizing = mesh.MeshSetupItems.Values.OfType<MeshingParameters>().SingleOrDefault();
        var face = mesh.MeshSetupItems.Values.OfType<CadFaceMeshSize>().SingleOrDefault();
        return (box == null || sizing != null && box.MeshSize >= sizing.MinH && box.MeshSize <= sizing.MaxH) &&
            (face == null || sizing != null && face.MeshSize >= sizing.MinH && face.MeshSize <= sizing.MaxH);
    }

    private static bool RequiresM10Schema(FeModel model) =>
        model.Parameters.Values.Count > 0 ||
        model.MaterialOrientations.Count > 0 ||
        model.Mesh.Elements.Values.Any(e => e is FeElement2D) ||
        model.Materials.Values.Any(m => m.Properties.Any(p => p is ElasticLamina or CompositeStrength)) ||
        model.Sections.Values.Any(s => s is ShellSection);

    private static bool RequiresM08Schema(FeModel model) =>
        model.InitialConditions.Count > 0 ||
        model.StepCollection.StepsList.Any(step =>
            step.GetType() != typeof(StaticStep) ||
            step.DefinedFields.Count > 0 ||
            step.BoundaryConditions.Values.Any(bc => bc is TemperatureBC) ||
            step.Loads.Values.Any(load => load is CFlux or DFlux or BodyFlux or FilmHeatTransfer or RadiationHeatTransfer));

    private static int SchemaVersion(FeModel model)
    {
        if (RequiresM10Schema(model)) return 37;
        if (RequiresM08Schema(model)) return 35;
        if (model.Mesh.MeshSetupItems.Values.Any(item => item is CadFaceMeshSize)) return 33;
        if (model.Mesh.MeshSetupItems.Values.Any(item => item is BoxMeshSize)) return 31;
        return model.Mesh.MeshSetupItems.Values.OfType<MeshingParameters>().Any(p => p.SecondOrder) ? 29 : 27;
    }

    private static bool ValidNodeRegion(FeMesh mesh, RegionTypeEnum regionType, string regionName) => regionType switch
    {
        RegionTypeEnum.NodeSetName => mesh.NodeSets.TryGetValue(regionName, out var set) && set.Labels.Length > 0,
        RegionTypeEnum.SurfaceName => mesh.Surfaces.TryGetValue(regionName, out var surface) &&
            surface.NodeSetName != null && mesh.NodeSets.TryGetValue(surface.NodeSetName, out var nodeSet) && nodeSet.Labels.Length > 0,
        _ => false
    };

    private static bool ValidElementSurface(FeMesh mesh, string surfaceName) =>
        mesh.Surfaces.TryGetValue(surfaceName, out var surface) &&
        surface.Type == FeSurfaceType.Element && surface.ElementFaces is { Count: > 0 } &&
        surface.ElementFaces.Values.All(setName => mesh.ElementSets.TryGetValue(setName, out var set) && set.Labels.Length > 0);

    private static bool ValidSolidRegion(FeMesh mesh, RegionTypeEnum regionType, string regionName) => regionType switch
    {
        RegionTypeEnum.ElementSetName => mesh.ElementSets.TryGetValue(regionName, out var set) && set.Labels.Length > 0,
        RegionTypeEnum.PartName => mesh.Parts.TryGetValue(regionName, out var part) && part.Labels.Length > 0,
        _ => false
    };

    private static bool ValidElement(Element element, int version)
    {
        if (element.Id <= 0 || element.Nodes == null || element.Nodes.Distinct().Count() != element.Nodes.Length) return false;
        if (version < 5) return element.Kind == null && (element.Nodes.Length == 8 || version >= 4 && element.Nodes.Length == 4);
        return element.Kind switch
        {
            nameof(LinearTetraElement) => element.Nodes.Length == 4,
            nameof(LinearWedgeElement) => element.Nodes.Length == 6,
            nameof(LinearHexaElement) => element.Nodes.Length == 8,
            nameof(ParabolicTetraElement) => element.Nodes.Length == 10,
            nameof(ParabolicWedgeElement) => element.Nodes.Length == 15,
            nameof(ParabolicHexaElement) => element.Nodes.Length == 20,
            nameof(LinearTriangleElement) when version >= 37 => element.Nodes.Length == 3,
            nameof(ParabolicTriangleElement) when version >= 37 => element.Nodes.Length == 6,
            nameof(LinearQuadrilateralElement) when version >= 37 => element.Nodes.Length == 4,
            nameof(ParabolicQuadrilateralElement) when version >= 37 => element.Nodes.Length == 8,
            _ => false
        };
    }

    private static FeElement CreateElement(Element element) => element.Kind switch
    {
        nameof(LinearTetraElement) => new LinearTetraElement(element.Id, element.Nodes),
        nameof(LinearWedgeElement) => new LinearWedgeElement(element.Id, element.Nodes),
        nameof(LinearHexaElement) or null when element.Nodes.Length == 8 => new LinearHexaElement(element.Id, element.Nodes),
        null when element.Nodes.Length == 4 => new LinearTetraElement(element.Id, element.Nodes),
        nameof(ParabolicTetraElement) => new ParabolicTetraElement(element.Id, element.Nodes),
        nameof(ParabolicWedgeElement) => new ParabolicWedgeElement(element.Id, element.Nodes),
        nameof(ParabolicHexaElement) => new ParabolicHexaElement(element.Id, element.Nodes),
        nameof(LinearTriangleElement) => new LinearTriangleElement(element.Id, element.Nodes),
        nameof(ParabolicTriangleElement) => new ParabolicTriangleElement(element.Id, element.Nodes),
        nameof(LinearQuadrilateralElement) => new LinearQuadrilateralElement(element.Id, element.Nodes),
        nameof(ParabolicQuadrilateralElement) => new ParabolicQuadrilateralElement(element.Id, element.Nodes),
        _ => throw new InvalidDataException("Unsupported element topology.")
    };

    private static Document CaptureDocument(FeModel model, int version, bool externalMesh)
    {
        // V1 is an analysis definition, not UI/geometry/command-history persistence.
        if (model.Geometry.Parts.Count != 0 || model.Mesh.Parts.Count == 0 ||
            (version < 37 && model.Parameters.Values.Count != 0) ||
            (version < 37 && model.MaterialOrientations.Count != 0) ||
            model.UserViews.Count != 0 ||
            model.Distributions.Count != 0 ||
            model.Properties.ModelSpace != ModelSpaceEnum.ThreeD)
            throw new NotSupportedException("Model metadata supports 3D analysis parts without auxiliary definitions.");
        var mesh = model.Mesh;
        if (model.Parameters.Values.Count > 1000)
            throw new NotSupportedException("More than 1000 model parameters are not supported.");
        if (model.MaterialOrientations.Count > 1000)
            throw new NotSupportedException("More than 1000 material orientations are not supported.");
        if (model.Parameters.Values.Count > 0) model.UpdateNCalcParameters();
        var parameters = version >= 37
            ? model.Parameters.Values.Select(p =>
            {
                if (string.IsNullOrWhiteSpace(p.Name) || p.Name.Length > 128)
                    throw new NotSupportedException("Invalid model parameter name.");
                return new ParameterData(p.Name, CaptureEquation(p.Equation));
            }).ToArray()
            : null;
        if (version < 35 && model.InitialConditions.Count != 0)
            throw new NotSupportedException("Initial conditions require metadata v35 or later.");
        var initialConditions = model.InitialConditions.Values.Select(condition =>
        {
            if (condition is not InitialTemperature it || it.GetType() != typeof(InitialTemperature) ||
                it.TwoD || it.NodeId != -1 || it.DistributionName != Distribution.DefaultDistributionName ||
                it.Temperature.IsEquation() || !double.IsFinite(it.Temperature.Value) ||
                !ValidNodeRegion(mesh, it.RegionType, it.RegionName))
                throw new NotSupportedException("Only finite constant 3D initial temperatures on nonempty node sets or nodal surfaces are supported.");
            return Capture(it);
        }).ToArray();
        if (version >= 35)
        {
            bool ValidAmplitudeReference(string name) => name == Amplitude.DefaultAmplitudeName ||
                model.Amplitudes.ContainsKey(name);
            if (model.StepCollection.StepsList.Any(step =>
                    step.BoundaryConditions.Values.Any(value => !ValidAmplitudeReference(value.AmplitudeName)) ||
                    step.Loads.Values.Any(value => !ValidAmplitudeReference(value.AmplitudeName) ||
                        value is FilmHeatTransfer f && !ValidAmplitudeReference(f.CoefficientAmplitudeName) ||
                        value is RadiationHeatTransfer r && !ValidAmplitudeReference(r.EmissivityAmplitudeName)) ||
                    step.DefinedFields.Values.Any(value => !ValidAmplitudeReference(value.AmplitudeName))))
                throw new NotSupportedException("A boundary condition, load or defined field references a missing amplitude.");
        }
        if (mesh.CoordinateSystems.Count > 1000 || mesh.CoordinateSystems.Values.Any(coordinateSystem =>
                coordinateSystem.GetType() != typeof(CoordinateSystem) || coordinateSystem.TwoD ||
                coordinateSystem.CenterCreatedFrom != CsPointCreatedFromEnum.Coordinates ||
                coordinateSystem.PointXCreatedFrom != CsPointCreatedFromEnum.Coordinates ||
                coordinateSystem.PointXYCreatedFrom != CsPointCreatedFromEnum.Coordinates ||
                coordinateSystem.CenterCreationIds != null || coordinateSystem.CenterCreationData != null ||
                coordinateSystem.PointXCreationIds != null || coordinateSystem.PointXCreationData != null ||
                coordinateSystem.PointXYCreationIds != null || coordinateSystem.PointXYCreationData != null ||
                !Enum.IsDefined(coordinateSystem.Type) || !coordinateSystem.IsProperlyDefined(out _) ||
                new[] { coordinateSystem.X1, coordinateSystem.Y1, coordinateSystem.Z1,
                    coordinateSystem.X2, coordinateSystem.Y2, coordinateSystem.Z2,
                    coordinateSystem.X3, coordinateSystem.Y3, coordinateSystem.Z3 }
                    .Any(value => !double.IsFinite(Number(value)))))
            throw new NotSupportedException("Only bounded, finite, coordinate-defined 3D coordinate systems are supported.");
        bool ValidCoordinateSystemReference(string name) => name == CoordinateSystem.DefaultCoordinateSystemName ||
            mesh.CoordinateSystems.ContainsKey(name);
        if (model.StepCollection.StepsList.Any(step =>
                step.BoundaryConditions.Values.Any(value => !ValidCoordinateSystemReference(value.CoordinateSystemName)) ||
                step.Loads.Values.Any(value => !ValidCoordinateSystemReference(value.CoordinateSystemName))))
            throw new NotSupportedException("A load or boundary condition references a missing coordinate system.");
        if (model.StepCollection.StepsList.SelectMany(step => step.Loads.Values).OfType<DLoad>().Any(pressure =>
                pressure.GetType() != typeof(DLoad) || pressure.RegionType != RegionTypeEnum.SurfaceName ||
                !mesh.Surfaces.TryGetValue(pressure.SurfaceName, out var surface) ||
                surface.Type != FeSurfaceType.Element || surface.ElementFaces is not { Count: > 0 } ||
                pressure.ElementId != -1 || pressure.ElementFaceName != FeFaceName.Empty ||
                pressure.DistributionName != Distribution.DefaultDistributionName ||
                pressure.Magnitude.IsEquation() || !double.IsFinite(pressure.Magnitude.Value)))
            throw new NotSupportedException("Only finite, constant pressures on named element surfaces are supported.");
        if (mesh.ReferencePoints.Values.Any(point => point.GetType() != typeof(FeReferencePoint) ||
                !double.IsFinite(MaterialNumber(point.X)) || !double.IsFinite(MaterialNumber(point.Y)) ||
                !double.IsFinite(MaterialNumber(point.Z))))
            throw new NotSupportedException("Only numeric reference-point coordinates are supported.");
        if (model.Amplitudes.Values.Any(amplitude => amplitude.GetType() != typeof(AmplitudeTabular) ||
                amplitude.TimeAmplitude == null || amplitude.TimeAmplitude.Length == 0 ||
                amplitude.TimeAmplitude.Any(row => row == null || row.Length != 2 || row.Any(value => !double.IsFinite(value))) ||
                !double.IsFinite(amplitude.ShiftX) || !double.IsFinite(amplitude.ShiftY)))
            throw new NotSupportedException("Only finite, nonempty tabular amplitudes are supported.");
        if (model.Cylinders.Values.Any(cylinder => cylinder.GetType() != typeof(FeCylinder) ||
                !cylinder.IsProperlyDefined(out _) || cylinder.Center.Any(value => !double.IsFinite(value)) ||
                cylinder.Direction.Any(value => !double.IsFinite(value)) || cylinder.Chamfer.Any(value => !double.IsFinite(value)) ||
                new[] { cylinder.Radius, cylinder.Height, cylinder.ExtraRadius, cylinder.TargetRadius, cylinder.Tolerance }
                    .Any(value => !double.IsFinite(value))))
            throw new NotSupportedException("Only finite, properly defined cylinders are supported.");
        var interactions = model.SurfaceInteractions.Values.Select(interaction =>
        {
            if (interaction.GetType() != typeof(SurfaceInteraction) ||
                interaction.Properties.GroupBy(property => property.GetType()).Any(group => group.Count() != 1))
                throw new NotSupportedException("Unsupported or duplicate surface-interaction property.");
            foreach (var property in interaction.Properties)
            {
                bool valid = property switch
                {
                    SurfaceBehavior value => Enum.IsDefined(value.PressureOverclosureType) &&
                        (double.IsFinite(value.C0) && value.C0 > 0 || double.IsNaN(value.C0)) &&
                        new[] { value.P0, value.K, value.Sinf }.All(number => double.IsFinite(number) && number > 0) &&
                        FiniteTable(value.PressureOverclosure, 2),
                    Friction value => double.IsFinite(value.Coefficient) && value.Coefficient > 0 &&
                        (double.IsFinite(value.StickSlope) && value.StickSlope > 0 || double.IsNaN(value.StickSlope)),
                    GapConductance value => Enum.IsDefined(value.GapConductanceType) &&
                        FiniteTable(value.ConductnancePressureTemp, 3),
                    _ => false
                };
                if (!valid) throw new NotSupportedException("Invalid surface-interaction property.");
            }
            return new SurfaceInteractionData(Capture(interaction), interaction.Properties.Select(Capture).ToArray());
        }).ToArray();
        if (model.ContactPairs.Values.Any(pair => pair.GetType() != typeof(ContactPair) || !Enum.IsDefined(pair.Method) ||
                pair.MasterRegionType != RegionTypeEnum.SurfaceName || pair.SlaveRegionType != RegionTypeEnum.SurfaceName ||
                !mesh.Surfaces.ContainsKey(pair.MasterRegionName) || !mesh.Surfaces.ContainsKey(pair.SlaveRegionName) ||
                !model.SurfaceInteractions.ContainsKey(pair.SurfaceInteractionName) ||
                !(double.IsNaN(pair.AdjustmentSize) || double.IsFinite(pair.AdjustmentSize) && pair.AdjustmentSize >= 0)))
            throw new NotSupportedException("Only named-surface contact pairs with valid interactions are supported.");
        foreach (var constraint in model.Constraints.Values)
        {
            bool valid = constraint switch
            {
                Tie tie when tie.GetType() == typeof(Tie) => tie.MasterRegionType == RegionTypeEnum.SurfaceName &&
                    tie.SlaveRegionType == RegionTypeEnum.SurfaceName && tie.MasterRegionName != tie.SlaveRegionName &&
                    mesh.Surfaces.ContainsKey(tie.MasterRegionName) && mesh.Surfaces.ContainsKey(tie.SlaveRegionName) &&
                    !tie.PositionTolerance.IsEquation() && (double.IsNaN(tie.PositionTolerance.Value) ||
                        double.IsFinite(tie.PositionTolerance.Value) && tie.PositionTolerance.Value >= 0),
                RigidBody body when body.GetType() == typeof(RigidBody) =>
                    mesh.ReferencePoints.ContainsKey(body.ReferencePointName) &&
                    (body.RegionType == RegionTypeEnum.NodeSetName && mesh.NodeSets.ContainsKey(body.RegionName) ||
                     body.RegionType == RegionTypeEnum.SurfaceName && mesh.Surfaces.ContainsKey(body.RegionName)),
                SurfaceSpring spring when spring.GetType() == typeof(SurfaceSpring) =>
                    spring.RegionType == RegionTypeEnum.SurfaceName && mesh.Surfaces.ContainsKey(spring.RegionName) &&
                    new[] { spring.K1, spring.K2, spring.K3 }.All(value => !value.IsEquation() && double.IsFinite(value.Value)),
                _ => false
            };
            if (!valid) throw new NotSupportedException("Unsupported or invalid constraint definition.");
        }
        Type[] supportedElements = version >= 37
            ? [typeof(LinearHexaElement), typeof(LinearTetraElement), typeof(LinearWedgeElement),
               typeof(ParabolicTetraElement), typeof(ParabolicWedgeElement), typeof(ParabolicHexaElement),
               typeof(LinearTriangleElement), typeof(ParabolicTriangleElement),
               typeof(LinearQuadrilateralElement), typeof(ParabolicQuadrilateralElement)]
            : [typeof(LinearHexaElement), typeof(LinearTetraElement), typeof(LinearWedgeElement),
               typeof(ParabolicTetraElement), typeof(ParabolicWedgeElement), typeof(ParabolicHexaElement)];
        if (mesh.Elements.Values.Any(e => !supportedElements.Contains(e.GetType())))
            throw new NotSupportedException("Model metadata supports linear/quadratic solid and shell elements.");
        var partIds = mesh.Parts.Values.Select(part => part.PartId).ToHashSet();
        if (mesh.ElementSets.Values.Any(set => set.Labels.Length == 0 || set.Labels.Distinct().Count() != set.Labels.Length ||
                set.Labels.Any(id => set.CreatedFromParts ? !partIds.Contains(id) : !mesh.Elements.ContainsKey(id))))
            throw new NotSupportedException("Element sets must contain unique existing element or part IDs.");
        var materials = model.Materials.Values.Select(material =>
        {
            bool validElastic = version >= 37
                ? material.Properties.Count(p => p is Elastic or ElasticLamina) == 1
                : material.Properties.Count(p => p is Elastic) == 1;
            if (!validElastic ||
                material.Properties.GroupBy(property => property.GetType()).Any(group => group.Count() != 1))
                throw new NotSupportedException("Exactly one elastic (or elastic lamina) property and at most one of each supported material property is supported.");
            Type[] supported = version >= 37
                ? [typeof(Elastic), typeof(ElasticLamina), typeof(CompositeStrength), typeof(Density), typeof(Plastic),
                   typeof(ThermalExpansion), typeof(ThermalConductivity), typeof(SpecificHeat)]
                : [typeof(Elastic), typeof(Density), typeof(Plastic), typeof(ThermalExpansion),
                   typeof(ThermalConductivity), typeof(SpecificHeat)];
            if (material.Properties.Any(property => !supported.Contains(property.GetType())))
                throw new NotSupportedException("Unsupported material property.");
            var properties = material.Properties.Select(property => property switch
            {
                Elastic value => new MaterialPropertyData(nameof(Elastic), Values(value.YoungsPoissonsTemp)),
                ElasticLamina value => new MaterialPropertyData(nameof(ElasticLamina), Values(value.LaminaConstantsTemp)),
                CompositeStrength value => new MaterialPropertyData(nameof(CompositeStrength),
                    [[MaterialNumber(value.TensileStrength1), MaterialNumber(value.CompressiveStrength1),
                      MaterialNumber(value.TensileStrength2), MaterialNumber(value.CompressiveStrength2),
                      MaterialNumber(value.ShearStrength12), MaterialNumber(value.ShearStrength23),
                      MaterialNumber(value.TsaiWuCoefficient)]]),
                Density value => new MaterialPropertyData(nameof(Density), Values(value.DensityTemp)),
                Plastic value => new MaterialPropertyData(nameof(Plastic), Values(value.StressStrainTemp), value.Hardening),
                ThermalExpansion value => new MaterialPropertyData(nameof(ThermalExpansion), Values(value.ThermalExpansionTemp),
                    ReferenceTemperature: MaterialNumber(value.ZeroTemperature)),
                ThermalConductivity value => new MaterialPropertyData(nameof(ThermalConductivity), Values(value.ThermalConductivityTemp)),
                SpecificHeat value => new MaterialPropertyData(nameof(SpecificHeat), Values(value.SpecificHeatTemp)),
                _ => throw new NotSupportedException("Unsupported material property.")
            }).ToArray();
            return new MaterialData(Capture(material), null, Properties: properties);
        }).ToArray();
        var materialOrientations = version >= 37
            ? model.MaterialOrientations.Values.Select(o =>
            {
                if (o.GetType() != typeof(MaterialOrientation) || !Enum.IsDefined(o.ReferenceAxis) ||
                    !ValidSolidRegion(mesh, o.RegionType, o.RegionName) ||
                    !ValidCoordinateSystemReference(o.CoordinateSystemName) ||
                    o.SymbolDensity is < 0 or > 100)
                    throw new NotSupportedException("Only valid 3D material orientations on parts or element sets are supported.");
                return new MaterialOrientationData(o.Name, o.Active, o.RegionName, o.RegionType,
                    o.CoordinateSystemName, o.ReferenceAxis, CaptureEquation(o.RotationAngle), o.SymbolDensity);
            }).ToArray()
            : null;
        var steps = model.StepCollection.StepsList.Select(step => CaptureStep(step, version, mesh)).ToArray();
        var userKeywords = (model.CalculixUserKeywords ??
            new CaeGlobals.OrderedDictionary<int[], CalculixUserKeyword>("CalculiX user keywords")).Select(entry =>
        {
            var path = entry.Key;
            var keyword = entry.Value;
            if (path == null || path.Length is 0 or > 64 || path.Any(index => index < 0) ||
                keyword == null || keyword.GetType() != typeof(CalculixUserKeyword) ||
                !keyword.Active || keyword.IsSuppressed || keyword.Keywords.Count != 0 ||
                string.IsNullOrEmpty(keyword.Data) || keyword.Data.Contains('\0') ||
                Encoding.UTF8.GetByteCount(keyword.Data) > 1024 * 1024)
                throw new NotSupportedException("Only bounded active, unsuppressed leaf CalculiX user keywords are supported.");
            return new UserKeywordData(path.ToArray(), keyword.Data);
        }).ToArray();
        if (userKeywords.Length > 1000)
            throw new NotSupportedException("More than 1000 CalculiX user keywords are not supported.");
        var document = new Document(version, model.Name, model.UnitSystem.UnitSystemType,
            externalMesh ? [] : mesh.Nodes.Values.Select(n => new Node(n.Id, n.X, n.Y, n.Z)).ToArray(),
            externalMesh ? [] : mesh.Elements.Values.Select(e => new Element(e.Id, e.NodeIds, e switch {
                LinearTetraElement => nameof(LinearTetraElement), LinearWedgeElement => nameof(LinearWedgeElement),
                LinearHexaElement => nameof(LinearHexaElement),
                ParabolicTetraElement => nameof(ParabolicTetraElement), ParabolicWedgeElement => nameof(ParabolicWedgeElement),
                ParabolicHexaElement => nameof(ParabolicHexaElement),
                LinearTriangleElement => nameof(LinearTriangleElement), ParabolicTriangleElement => nameof(ParabolicTriangleElement),
                LinearQuadrilateralElement => nameof(LinearQuadrilateralElement), ParabolicQuadrilateralElement => nameof(ParabolicQuadrilateralElement),
                _ => throw new NotSupportedException("Unsupported element topology.") })).ToArray(), null,
            mesh.NodeSets.Values.Select(s => new Set(s.Name, externalMesh ? [] : s.Labels)).ToArray(),
            mesh.ElementSets.Values.Select(s => new Set(s.Name, externalMesh ? [] : s.Labels, s.CreatedFromParts)).ToArray(),
            mesh.Surfaces.Values.Select(s => new Surface(s.Name, s.NodeSetName, s.CreatedFromNodeSetName, s.Type, s.CreatedFrom, s.Area, externalMesh ? null : s.FaceIds, s.ElementFaces)).ToArray(),
            materials, model.Sections.Values.Select(s => CaptureSection(s, version)).ToArray(), steps, Capture(model.Properties), mesh.Parts.Values.Select(part =>
            {
                if (part is not MeshPart meshPart || part.Labels.Any(id => mesh.Elements[id].PartId != part.PartId) ||
                    !part.NodeLabels.ToHashSet().SetEquals(part.Labels.SelectMany(id => mesh.Elements[id].NodeIds)))
                    throw new NotSupportedException("Inconsistent analysis part membership.");
                return new PartData(Capture(part), part.PartId, externalMesh ? [] : part.Labels, meshPart.LinearHexaType, meshPart.LinearTetraType,
                    meshPart.ParabolicTetraType, meshPart.ParabolicWedgeType, meshPart.ParabolicHexaType, meshPart.LinearWedgeType,
                    meshPart.LinearTriaType, meshPart.ParabolicTriaType, meshPart.LinearQuadType, meshPart.ParabolicQuadType);
            }).ToArray(), mesh.ReferencePoints.Values.Select(Capture).ToArray(),
            model.Amplitudes.Values.Select(Capture).ToArray(), model.Cylinders.Values.Select(Capture).ToArray(),
            interactions, model.ContactPairs.Values.Select(Capture).ToArray(),
            model.Constraints.Values.Select(Capture).ToArray(), userKeywords,
            mesh.CoordinateSystems.Values.Select(Capture).ToArray(), CaptureMeshSetup(mesh),
            version >= 35 ? initialConditions : null,
            parameters, materialOrientations,
            model.Properties.NumberOfCycles != null && double.IsFinite(model.Properties.NumberOfCycles.Value) && (int)Math.Round(model.Properties.NumberOfCycles.Value) > 1
                ? (int)Math.Round(model.Properties.NumberOfCycles.Value) : null);
        return document;
    }

    private static StepData CaptureStep(Step step, int version, FeMesh? mesh)
    {
        Type stepType = step.GetType();
        bool supportedStep = stepType == typeof(StaticStep) ||
            (version >= 35 && (stepType == typeof(FrequencyStep) || stepType == typeof(BuckleStep) ||
                               stepType == typeof(HeatTransferStep) || stepType == typeof(UncoupledTempDispStep) ||
                               stepType == typeof(CoupledTempDispStep)));
        if (!supportedStep || step.GetNumberOfStepControls() != 0 ||
            (version < 35 && step.DefinedFields.Count != 0))
            throw new NotSupportedException("Only supported 3D analysis steps without custom step controls are supported.");
        foreach (var bc in step.BoundaryConditions.Values)
        {
            if (bc is TemperatureBC temp)
            {
                if (version < 35 || temp.GetType() != typeof(TemperatureBC) || temp.TwoD || temp.Complex ||
                    temp.NodeId != -1 || temp.DistributionName != Distribution.DefaultDistributionName ||
                    temp.Temperature.IsEquation() || !double.IsFinite(temp.Temperature.Value) ||
                    (mesh != null && !ValidNodeRegion(mesh, temp.RegionType, temp.RegionName)))
                    throw new NotSupportedException("Only finite constant 3D temperature boundary conditions on valid node regions are supported.");
            }
        }
        foreach (var load in step.Loads.Values)
        {
            bool validThermal = load switch
            {
                CFlux cf when version >= 35 && cf.GetType() == typeof(CFlux) =>
                    !cf.TwoD && !cf.Complex && !cf.Magnitude.IsEquation() && double.IsFinite(cf.Magnitude.Value) &&
                    cf.RegionType == RegionTypeEnum.NodeSetName &&
                    (mesh == null || ValidNodeRegion(mesh, cf.RegionType, cf.RegionName)),
                DFlux df when version >= 35 && df.GetType() == typeof(DFlux) =>
                    !df.TwoD && !df.Complex && !df.Magnitude.IsEquation() && double.IsFinite(df.Magnitude.Value) &&
                    df.RegionType == RegionTypeEnum.SurfaceName &&
                    (mesh == null || ValidElementSurface(mesh, df.SurfaceName)),
                BodyFlux bf when version >= 35 && bf.GetType() == typeof(BodyFlux) =>
                    !bf.TwoD && !bf.Complex && !bf.Magnitude.IsEquation() && double.IsFinite(bf.Magnitude.Value) &&
                    (mesh == null || ValidSolidRegion(mesh, bf.RegionType, bf.RegionName)),
                FilmHeatTransfer fht when version >= 35 && fht.GetType() == typeof(FilmHeatTransfer) =>
                    !fht.TwoD && !fht.Complex && !fht.SinkTemperature.IsEquation() && double.IsFinite(fht.SinkTemperature.Value) &&
                    !fht.FilmCoefficient.IsEquation() && double.IsFinite(fht.FilmCoefficient.Value) && fht.FilmCoefficient.Value >= 0 &&
                    fht.RegionType == RegionTypeEnum.SurfaceName &&
                    (mesh == null || ValidElementSurface(mesh, fht.SurfaceName)),
                RadiationHeatTransfer rht when version >= 35 && rht.GetType() == typeof(RadiationHeatTransfer) =>
                    !rht.TwoD && !rht.Complex && !rht.SinkTemperature.IsEquation() && double.IsFinite(rht.SinkTemperature.Value) &&
                    !rht.Emissivity.IsEquation() && double.IsFinite(rht.Emissivity.Value) && rht.Emissivity.Value is >= 0 and <= 1 &&
                    rht.RegionType == RegionTypeEnum.SurfaceName &&
                    (!rht.CavityRadiation || !string.IsNullOrWhiteSpace(rht.CavityName)) &&
                    (mesh == null || ValidElementSurface(mesh, rht.SurfaceName)),
                CFlux or DFlux or BodyFlux or FilmHeatTransfer or RadiationHeatTransfer => false,
                _ => true
            };
            if (!validThermal) throw new NotSupportedException("Unsupported or invalid thermal load definition.");
        }
        foreach (var field in step.DefinedFields.Values)
        {
            if (field is not DefinedTemperature dt || dt.GetType() != typeof(DefinedTemperature) ||
                dt.Type != DefinedTemperatureTypeEnum.ByValue || dt.NodeId != -1 ||
                dt.DistributionName != Distribution.DefaultDistributionName ||
                dt.Temperature.IsEquation() || !double.IsFinite(dt.Temperature.Value) ||
                (mesh != null && !ValidNodeRegion(mesh, dt.RegionType, dt.RegionName)))
                throw new NotSupportedException("Only finite constant by-value defined temperatures on valid node regions are supported.");
        }
        return new StepData(Capture(step), step.BoundaryConditions.Values.Select(Capture).ToArray(),
            step.Loads.Values.Select(Capture).ToArray(), step.FieldOutputs.Values.Select(Capture).ToArray(),
            step.HistoryOutputs.Values.Select(Capture).ToArray(),
            version >= 35 ? step.DefinedFields.Values.Select(Capture).ToArray() : null);
    }

    /// <summary>Copies the supported static definitions through the same typed codec as project persistence.</summary>
    public static StaticStep CopyStaticStep(StaticStep step) => (StaticStep)RestoreStep(CaptureStep(step, 35, null), 35, null);

    /// <summary>Copies any supported M08 analysis step through the same typed codec as project persistence.</summary>
    public static Step CopyStep(Step step) => RestoreStep(CaptureStep(step, 35, null), 35, null);

    private static Step RestoreStep(StepData data, int version, FeMesh? mesh)
    {
        if (version >= 35 && data.DefinedFields == null)
            throw new InvalidDataException("Missing defined-field metadata.");
        if (version < 35 && data.DefinedFields != null)
            throw new InvalidDataException("Legacy metadata contains defined-field definitions.");
        Step step = data.State.Kind switch
        {
            nameof(StaticStep) => Apply(data.State, new StaticStep(Name(data.State), false)),
            nameof(FrequencyStep) when version >= 35 => ApplyCleared(data.State, new FrequencyStep(Name(data.State))),
            nameof(BuckleStep) when version >= 35 => ApplyCleared(data.State, new BuckleStep(Name(data.State))),
            nameof(HeatTransferStep) when version >= 35 => Apply(data.State, new HeatTransferStep(Name(data.State), false)),
            nameof(UncoupledTempDispStep) when version >= 35 => ApplyCleared(data.State, new UncoupledTempDispStep(Name(data.State))),
            nameof(CoupledTempDispStep) when version >= 35 => ApplyCleared(data.State, new CoupledTempDispStep(Name(data.State))),
            _ => throw new InvalidDataException("Unsupported analysis step type or metadata version.")
        };
        static T ApplyCleared<T>(Entity state, T created) where T : Step
        {
            created.FieldOutputs.Clear();
            return Apply(state, created);
        }
        foreach (var item in data.Boundaries)
        {
            BoundaryCondition boundary = item.Kind switch {
                nameof(DisplacementRotation) => new DisplacementRotation(Name(item), "region", RegionTypeEnum.NodeSetName, false, false, 0),
                nameof(FixedBC) => new FixedBC(Name(item), "region", RegionTypeEnum.NodeSetName, false),
                nameof(TemperatureBC) when version >= 35 => new TemperatureBC(Name(item), "region", RegionTypeEnum.NodeSetName, 0, false),
                _ => throw new InvalidDataException("Unsupported boundary condition.") };
            Apply(item, boundary);
            if (boundary is TemperatureBC temp &&
                (temp.NodeId != -1 || temp.DistributionName != Distribution.DefaultDistributionName ||
                 !double.IsFinite(temp.Temperature.Value) ||
                 (mesh != null && !ValidNodeRegion(mesh, temp.RegionType, temp.RegionName))))
                throw new InvalidDataException("Invalid temperature boundary condition.");
            if (!step.AddBoundaryCondition(boundary))
                throw new InvalidDataException($"Boundary condition {boundary.GetType().Name} is not supported in {step.GetType().Name}.");
        }
        foreach (var item in data.Loads)
        {
            Load load = item.Kind switch {
                nameof(STLoad) => new STLoad(Name(item), "region", RegionTypeEnum.SurfaceName, 0, 0, 0, false, false, 0),
                nameof(DLoad) when version >= 25 => new DLoad(Name(item), "region", RegionTypeEnum.SurfaceName, 0, false, false, 0),
                nameof(CLoad) => new CLoad(Name(item), 1, 0, 0, 0, false, false, 0),
                nameof(GravityLoad) => new GravityLoad(Name(item), "region", RegionTypeEnum.ElementSetName, false, false, 0),
                nameof(CentrifLoad) => new CentrifLoad(Name(item), "region", RegionTypeEnum.ElementSetName, false, false, false, 0),
                nameof(CFlux) when version >= 35 => new CFlux(Name(item), "region", RegionTypeEnum.NodeSetName, 0, false),
                nameof(DFlux) when version >= 35 => new DFlux(Name(item), "region", RegionTypeEnum.SurfaceName, 0, false),
                nameof(BodyFlux) when version >= 35 => new BodyFlux(Name(item), "region", RegionTypeEnum.ElementSetName, 0, false),
                nameof(FilmHeatTransfer) when version >= 35 => new FilmHeatTransfer(Name(item), "region", RegionTypeEnum.SurfaceName, 0, 0, false),
                nameof(RadiationHeatTransfer) when version >= 35 => new RadiationHeatTransfer(Name(item), "region", RegionTypeEnum.SurfaceName, 0, 0, false),
                _ => throw new InvalidDataException("Unsupported load.") };
            Apply(item, load);
            if (!step.AddLoad(load))
                throw new InvalidDataException($"Load {load.GetType().Name} is not supported in {step.GetType().Name}.");
            if (mesh != null && load is DLoad pressure && (pressure.RegionType != RegionTypeEnum.SurfaceName ||
                !mesh.Surfaces.TryGetValue(pressure.SurfaceName, out var surface) ||
                surface.Type != FeSurfaceType.Element || surface.ElementFaces is not { Count: > 0 } ||
                pressure.ElementId != -1 || pressure.ElementFaceName != FeFaceName.Empty ||
                pressure.DistributionName != Distribution.DefaultDistributionName ||
                pressure.Magnitude.IsEquation() || !double.IsFinite(pressure.Magnitude.Value)))
                throw new InvalidDataException("Invalid pressure load.");
            if (mesh != null && load is CFlux cf && (cf.RegionType != RegionTypeEnum.NodeSetName ||
                !ValidNodeRegion(mesh, cf.RegionType, cf.RegionName) || !double.IsFinite(cf.Magnitude.Value)))
                throw new InvalidDataException("Invalid concentrated heat flux load.");
            if (mesh != null && load is DFlux df && (df.RegionType != RegionTypeEnum.SurfaceName ||
                !ValidElementSurface(mesh, df.SurfaceName) || !double.IsFinite(df.Magnitude.Value)))
                throw new InvalidDataException("Invalid surface heat flux load.");
            if (mesh != null && load is BodyFlux bf && (!ValidSolidRegion(mesh, bf.RegionType, bf.RegionName) ||
                !double.IsFinite(bf.Magnitude.Value)))
                throw new InvalidDataException("Invalid body heat flux load.");
            if (mesh != null && load is FilmHeatTransfer fht && (fht.RegionType != RegionTypeEnum.SurfaceName ||
                !ValidElementSurface(mesh, fht.SurfaceName) || !double.IsFinite(fht.SinkTemperature.Value) ||
                !double.IsFinite(fht.FilmCoefficient.Value) || fht.FilmCoefficient.Value < 0))
                throw new InvalidDataException("Invalid convective film heat transfer load.");
            if (mesh != null && load is RadiationHeatTransfer rht && (rht.RegionType != RegionTypeEnum.SurfaceName ||
                !ValidElementSurface(mesh, rht.SurfaceName) || !double.IsFinite(rht.SinkTemperature.Value) ||
                !double.IsFinite(rht.Emissivity.Value) || rht.Emissivity.Value is < 0 or > 1 ||
                (rht.CavityRadiation && string.IsNullOrWhiteSpace(rht.CavityName))))
                throw new InvalidDataException("Invalid radiation heat transfer load.");
        }
        foreach (var item in data.Fields)
        {
            if (item.Kind == nameof(ContactFieldOutput) && version < 19)
                throw new InvalidDataException("Legacy metadata contains contact field output.");
            FieldOutput output = item.Kind switch {
                nameof(NodalFieldOutput) => new NodalFieldOutput(Name(item), NodalFieldVariable.U),
                nameof(ElementFieldOutput) => new ElementFieldOutput(Name(item), ElementFieldVariable.S),
                nameof(ContactFieldOutput) => new ContactFieldOutput(Name(item), ContactFieldVariable.CDIS),
                _ => throw new InvalidDataException("Unsupported field output.") };
            step.AddFieldOutput(Apply(item, output));
        }
        foreach (var item in data.History)
        {
            HistoryOutput output = item.Kind switch {
                nameof(NodalHistoryOutput) => new NodalHistoryOutput(Name(item), NodalHistoryVariable.U, "region", RegionTypeEnum.NodeSetName),
                nameof(ElementHistoryOutput) => new ElementHistoryOutput(Name(item), ElementHistoryVariable.S, "region", RegionTypeEnum.ElementSetName),
                nameof(ContactHistoryOutput) => new ContactHistoryOutput(Name(item), ContactHistoryVariable.CDIS, "region"),
                nameof(SectionHistoryOutput) => new SectionHistoryOutput(Name(item), SectionHistoryVariableEnum.SOF, "region", RegionTypeEnum.SurfaceName),
                _ => throw new InvalidDataException("Unsupported history output.") };
            step.AddHistoryOutput(Apply(item, output));
        }
        if (version >= 35)
        {
            foreach (var item in data.DefinedFields!)
            {
                DefinedField field = item.Kind switch
                {
                    nameof(DefinedTemperature) => new DefinedTemperature(Name(item), "region", RegionTypeEnum.NodeSetName, 0),
                    _ => throw new InvalidDataException("Unsupported defined field.")
                };
                Apply(item, field);
                if (field is DefinedTemperature dt &&
                    (dt.Type != DefinedTemperatureTypeEnum.ByValue || dt.NodeId != -1 ||
                     dt.DistributionName != Distribution.DefaultDistributionName ||
                     !double.IsFinite(dt.Temperature.Value) ||
                     (mesh != null && !ValidNodeRegion(mesh, dt.RegionType, dt.RegionName))))
                    throw new InvalidDataException("Invalid defined temperature.");
                if (!step.AddDefinedField(field))
                    throw new InvalidDataException($"Defined field {field.GetType().Name} is not supported in {step.GetType().Name}.");
            }
        }
        return step;
    }

    public static byte[] Serialize(FeModel model)
    {
        lock (EquationLock)
        {
            model.UnitSystem?.SetConverterUnits();
            var document = CaptureDocument(model, SchemaVersion(model), false);
            byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(document, Options);
            // A second guard against accidentally dropping an analysis-affecting setting.
            if (Deck(model) != Deck(Deserialize(bytes))) throw new NotSupportedException("Model settings exceed metadata; exported input would change.");
            return bytes;
        }
    }

    internal static ArchiveData SerializeArchive(FeModel model)
    {
        lock (EquationLock)
        {
            model.UnitSystem?.SetConverterUnits();
            var document = CaptureDocument(model, SchemaVersion(model) + 1, true);
            byte[] metadata = JsonSerializer.SerializeToUtf8Bytes(document, Options);
            byte[] mesh = WriteExternalMesh(model.Mesh);
            if (metadata.Length > MaximumBytes) throw new InvalidDataException("Model metadata exceeds 32 MiB.");
            if (Deck(model) != Deck(Deserialize(metadata, mesh)))
                throw new NotSupportedException("Model settings exceed metadata; exported input would change.");
            return new ArchiveData(metadata, mesh);
        }
    }

    private static byte[] WriteExternalMesh(FeMesh mesh)
    {
        long values = 0;
        void Ensure(int count, int maximum = 10_000_000)
        {
            if (count < 0 || count > maximum || (values = checked(values + count)) > 100_000_000)
                throw new InvalidDataException("External mesh count exceeds limits.");
        }
        Ensure(mesh.Nodes.Count); Ensure(mesh.Elements.Count); Ensure(mesh.Parts.Count); Ensure(mesh.NodeSets.Count);
        Ensure(mesh.ElementSets.Count); Ensure(mesh.Surfaces.Count);
        foreach (var element in mesh.Elements.Values) Ensure(element.NodeIds.Length, 20);
        foreach (var part in mesh.Parts.Values) Ensure(part.Labels.Length);
        foreach (var set in mesh.NodeSets.Values) Ensure(set.Labels.Length);
        foreach (var set in mesh.ElementSets.Values) Ensure(set.Labels.Length);
        foreach (var surface in mesh.Surfaces.Values) if (surface.FaceIds != null) Ensure(surface.FaceIds.Length);
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
        writer.Write(Encoding.ASCII.GetBytes("PMAMESH1"));
        writer.Write(mesh.Nodes.Count);
        foreach (var node in mesh.Nodes.Values)
        {
            writer.Write(node.Id); writer.Write(node.X); writer.Write(node.Y); writer.Write(node.Z);
        }
        writer.Write(mesh.Elements.Count);
        foreach (var element in mesh.Elements.Values)
        {
            writer.Write(element.Id);
            writer.Write(element switch
            {
                LinearTetraElement => (byte)1, LinearHexaElement => (byte)2, ParabolicTetraElement => (byte)3,
                ParabolicWedgeElement => (byte)4, ParabolicHexaElement => (byte)5, LinearWedgeElement => (byte)6,
                LinearTriangleElement => (byte)7, ParabolicTriangleElement => (byte)8,
                LinearQuadrilateralElement => (byte)9, ParabolicQuadrilateralElement => (byte)10,
                _ => throw new NotSupportedException("Unsupported element topology.")
            });
            WriteIds(writer, element.NodeIds);
        }
        writer.Write(mesh.Parts.Count);
        foreach (var part in mesh.Parts.Values) { writer.Write(part.PartId); WriteIds(writer, part.Labels); }
        writer.Write(mesh.NodeSets.Count);
        foreach (var set in mesh.NodeSets.Values) { WriteName(writer, set.Name); WriteIds(writer, set.Labels); }
        writer.Write(mesh.ElementSets.Count);
        foreach (var set in mesh.ElementSets.Values) { WriteName(writer, set.Name); WriteIds(writer, set.Labels); }
        writer.Write(mesh.Surfaces.Count);
        foreach (var surface in mesh.Surfaces.Values) { WriteName(writer, surface.Name); WriteIds(writer, surface.FaceIds); }
        writer.Flush();
        if (stream.Length > 768L * 1024 * 1024) throw new InvalidDataException("External mesh payload exceeds 768 MiB.");
        return stream.ToArray();
    }

    private static Document ReadExternalMesh(Document document, Stream stream)
    {
        if (stream.Length is 0 or > 768L * 1024 * 1024) throw new InvalidDataException("Invalid external mesh payload size.");
        using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
        if (!reader.ReadBytes(8).SequenceEqual(Encoding.ASCII.GetBytes("PMAMESH1")))
            throw new InvalidDataException("Invalid external mesh signature.");
        long values = 0;
        void Account(int count)
        {
            if ((values = checked(values + count)) > 100_000_000)
                throw new InvalidDataException("External mesh count exceeds limits.");
        }
        int Count(int maximum = 10_000_000)
        {
            int count = reader.ReadInt32();
            if (count < 0 || count > maximum)
                throw new InvalidDataException("External mesh count exceeds limits.");
            Account(count);
            return count;
        }
        var nodes = new Node[Count()];
        const int nodeBytes = sizeof(int) + 3 * sizeof(double);
        const int nodesPerBlock = 4096;
        var nodeBuffer = new byte[Math.Min(nodes.Length, nodesPerBlock) * nodeBytes];
        for (int start = 0; start < nodes.Length; start += nodesPerBlock)
        {
            int count = Math.Min(nodesPerBlock, nodes.Length - start);
            stream.ReadExactly(nodeBuffer.AsSpan(0, count * nodeBytes));
            for (int i = 0; i < count; i++)
            {
                var record = nodeBuffer.AsSpan(i * nodeBytes, nodeBytes);
                nodes[start + i] = new Node(BinaryPrimitives.ReadInt32LittleEndian(record),
                    BinaryPrimitives.ReadDoubleLittleEndian(record[4..]),
                    BinaryPrimitives.ReadDoubleLittleEndian(record[12..]),
                    BinaryPrimitives.ReadDoubleLittleEndian(record[20..]));
            }
        }
        var elements = new Element[Count()];
        for (int i = 0; i < elements.Length; i++)
        {
            int id = reader.ReadInt32();
            string kind = reader.ReadByte() switch
            {
                1 => nameof(LinearTetraElement), 2 => nameof(LinearHexaElement), 3 => nameof(ParabolicTetraElement),
                4 => nameof(ParabolicWedgeElement), 5 => nameof(ParabolicHexaElement), 6 => nameof(LinearWedgeElement),
                7 => nameof(LinearTriangleElement), 8 => nameof(ParabolicTriangleElement),
                9 => nameof(LinearQuadrilateralElement), 10 => nameof(ParabolicQuadrilateralElement),
                _ => throw new InvalidDataException("Unknown external element topology.")
            };
            elements[i] = new Element(id, ReadIds(reader, Account, 20)!, kind);
        }
        if (Count() != document.Parts!.Length) throw new InvalidDataException("External part count mismatch.");
        var parts = new PartData[document.Parts.Length];
        for (int i = 0; i < parts.Length; i++)
        {
            if (reader.ReadInt32() != document.Parts[i].Id) throw new InvalidDataException("External part identity mismatch.");
            parts[i] = document.Parts[i] with { Elements = ReadIds(reader, Account)! };
        }
        Set[] Sets(Set[] definitions)
        {
            if (Count() != definitions.Length) throw new InvalidDataException("External set count mismatch.");
            var sets = new Set[definitions.Length];
            for (int i = 0; i < sets.Length; i++)
            {
                if (ReadName(reader, Account) != definitions[i].Name) throw new InvalidDataException("External set identity mismatch.");
                sets[i] = definitions[i] with { Labels = ReadIds(reader, Account)! };
            }
            return sets;
        }
        Set[] nodeSets = Sets(document.NodeSets), elementSets = Sets(document.ElementSets);
        if (Count() != document.Surfaces.Length) throw new InvalidDataException("External surface count mismatch.");
        var surfaces = new Surface[document.Surfaces.Length];
        for (int i = 0; i < surfaces.Length; i++)
        {
            if (ReadName(reader, Account) != document.Surfaces[i].Name) throw new InvalidDataException("External surface identity mismatch.");
            surfaces[i] = document.Surfaces[i] with { FaceIds = ReadIds(reader, Account, nullable: true) };
        }
        if (stream.Position != stream.Length) throw new InvalidDataException("Trailing external mesh data.");
        return document with { Nodes = nodes, Elements = elements, Parts = parts, NodeSets = nodeSets, ElementSets = elementSets, Surfaces = surfaces };
    }

    private static void WriteIds(BinaryWriter writer, int[]? ids)
    {
        writer.Write(ids?.Length ?? -1);
        if (ids != null) foreach (int id in ids) writer.Write(id);
    }
    private static int[]? ReadIds(BinaryReader reader, Action<int> account, int maximum = 10_000_000, bool nullable = false)
    {
        int length = reader.ReadInt32();
        if (nullable && length == -1) return null;
        if (length < 0 || length > maximum) throw new InvalidDataException("Invalid external mesh array length.");
        account(length);
        var ids = new int[length];
        reader.BaseStream.ReadExactly(MemoryMarshal.AsBytes(ids.AsSpan()));
        if (!BitConverter.IsLittleEndian) BinaryPrimitives.ReverseEndianness(ids, ids);
        return ids;
    }
    private static void WriteName(BinaryWriter writer, string name)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(name);
        if (bytes.Length is 0 or > 4096) throw new InvalidDataException("Invalid external mesh name.");
        writer.Write(bytes.Length); writer.Write(bytes);
    }
    private static string ReadName(BinaryReader reader, Action<int> account)
    {
        int length = reader.ReadInt32();
        if (length is <= 0 or > 4096) throw new InvalidDataException("Invalid external mesh name length.");
        account(length);
        byte[] bytes = reader.ReadBytes(length);
        if (bytes.Length != length) throw new EndOfStreamException();
        return new UTF8Encoding(false, true).GetString(bytes);
    }

    public static FeModel Deserialize(byte[] bytes, byte[]? externalMesh = null)
    {
        using var mesh = externalMesh == null ? null : new MemoryStream(externalMesh, writable: false);
        return DeserializeWithMeshStream(bytes, mesh);
    }

    internal static FeModel DeserializeWithMeshStream(byte[] bytes, Stream? externalMesh)
    {
        if (bytes.Length > MaximumBytes) throw new InvalidDataException("Model metadata exceeds 32 MiB.");
        try
        {
            var d = JsonSerializer.Deserialize<Document>(bytes, Options) ?? throw new InvalidDataException("Missing model metadata.");
            if (d.Version is not (1 or 2 or 3 or 4 or 5 or 6 or 7 or 8 or 9 or 10 or 11 or 12 or 13 or 14 or 15 or 16 or 17 or 18 or 19 or 20 or 21 or 22 or 23 or 24 or 25 or 26 or 27 or 28 or 29 or 30 or 31 or 32 or 33 or 34 or 35 or 36 or 37 or 38)) throw new InvalidDataException("Unsupported model metadata version.");
            if (d.Version is 6 or 8 or 10 or 12 or 14 or 16 or 18 or 20 or 22 or 24 or 26 or 28 or 30 or 32 or 34 or 36 or 38)
            {
                if (externalMesh == null || d.Nodes.Length != 0 || d.Elements.Length != 0 || d.Parts == null ||
                    d.Parts.Any(part => part.Elements.Length != 0) || d.NodeSets.Any(set => set.Labels.Length != 0) ||
                    d.ElementSets.Any(set => set.Labels.Length != 0) || d.Surfaces.Any(surface => surface.FaceIds != null))
                    throw new InvalidDataException("Invalid external mesh metadata.");
                d = ReadExternalMesh(d, externalMesh) with { Version = d.Version switch { 6 => 5, 8 => 7, 10 => 9, 12 => 11, 14 => 13, 16 => 15, 18 => 17, 20 => 19, 22 => 21, 24 => 23, 26 => 25, 30 => 29, 32 => 31, 34 => 33, 36 => 35, 38 => 37, _ => 27 } };
            }
            else if (externalMesh != null) throw new InvalidDataException("Unexpected external mesh payload.");
            if (d.Version >= 9)
            {
                if (d.ReferencePoints == null || d.Amplitudes == null)
                    throw new InvalidDataException("Missing reference-point or amplitude metadata.");
            }
            else if (d.ReferencePoints != null || d.Amplitudes != null)
                throw new InvalidDataException("Legacy metadata contains current definitions.");
            if (d.Version < 11 && d.ElementSets.Any(set => set.CreatedFromParts))
                throw new InvalidDataException("Legacy metadata contains part-derived element sets.");
            if (d.Version >= 13)
            {
                if (d.Cylinders == null) throw new InvalidDataException("Missing cylinder metadata.");
            }
            else if (d.Cylinders != null) throw new InvalidDataException("Legacy metadata contains cylinders.");
            if (d.Version >= 15)
            {
                if (d.SurfaceInteractions == null || d.ContactPairs == null)
                    throw new InvalidDataException("Missing contact metadata.");
            }
            else if (d.SurfaceInteractions != null || d.ContactPairs != null)
                throw new InvalidDataException("Legacy metadata contains contact definitions.");
            if (d.Version >= 17)
            {
                if (d.Constraints == null) throw new InvalidDataException("Missing constraint metadata.");
            }
            else if (d.Constraints != null) throw new InvalidDataException("Legacy metadata contains constraints.");
            if (d.Version >= 21)
            {
                if (d.UserKeywords == null) throw new InvalidDataException("Missing CalculiX user-keyword metadata.");
            }
            else if (d.UserKeywords != null) throw new InvalidDataException("Legacy metadata contains CalculiX user keywords.");
            if (d.Version >= 23)
            {
                if (d.CoordinateSystems == null) throw new InvalidDataException("Missing coordinate-system metadata.");
            }
            else if (d.CoordinateSystems != null) throw new InvalidDataException("Legacy metadata contains coordinate systems.");
            if (d.Version >= 27)
            {
                if (d.MeshSetupItems == null) throw new InvalidDataException("Missing mesh-setup metadata.");
            }
            else if (d.MeshSetupItems is { Length: > 0 })
                throw new InvalidDataException("Legacy metadata contains mesh setup items.");
            if (d.Version >= 35)
            {
                if (d.InitialConditions == null) throw new InvalidDataException("Missing initial-condition metadata.");
            }
            else if (d.InitialConditions != null)
                throw new InvalidDataException("Legacy metadata contains initial conditions.");
            if (d.Version >= 37)
            {
                if (d.Parameters == null || d.MaterialOrientations == null)
                    throw new InvalidDataException("Missing parameter or material-orientation metadata.");
            }
            else if (d.Parameters != null || d.MaterialOrientations != null)
                throw new InvalidDataException("Legacy metadata contains composite/parameter definitions.");
            if (string.IsNullOrWhiteSpace(d.Name) || !Enum.IsDefined(d.Units)) throw new InvalidDataException("Invalid model identity/units.");
            if (d.Version == 1 && (d.Materials.Any(m => m.Density != null || m.DensityFirst) ||
                d.Steps.Any(step => step.Loads.Any(load => load.Kind != nameof(STLoad)) ||
                                   step.Boundaries.Any(bc => bc.Kind != nameof(DisplacementRotation)))))
                throw new InvalidDataException("Metadata version 1 contains version 2 definitions.");
            if (d.Version < 25 && d.Steps.Any(step => step.Loads.Any(load => load.Kind == nameof(DLoad))))
                throw new InvalidDataException("Legacy metadata contains pressure loads.");
            var model = new FeModel(d.Name, new UnitSystem(d.Units), false);
            var nodes = d.Nodes.ToDictionary(n => n.Id, n => new FeNode(n.Id, n.X, n.Y, n.Z));
            if (nodes.Values.Any(n => !double.IsFinite(n.X) || !double.IsFinite(n.Y) || !double.IsFinite(n.Z)) ||
                d.Elements.Any(e => !ValidElement(e, d.Version) || e.Nodes.Any(id => !nodes.ContainsKey(id))))
                throw new InvalidDataException("Invalid model mesh.");
            var elements = d.Elements.ToDictionary(e => e.Id, CreateElement);
            if (d.Version >= 3)
            {
                if (d.Part != null || d.Parts == null || d.Parts.Length == 0 ||
                    d.Parts.Select(p => p.Id).Distinct().Count() != d.Parts.Length)
                    throw new InvalidDataException("Invalid part definitions.");
                var assigned = new HashSet<int>();
                foreach (var definition in d.Parts)
                {
                    if (definition.Id <= 0 || definition.Elements.Length == 0 || !Enum.IsDefined(definition.HexaType) || !Enum.IsDefined(definition.TetraType) ||
                        !Enum.IsDefined(definition.ParabolicTetraType) || !Enum.IsDefined(definition.ParabolicWedgeType) || !Enum.IsDefined(definition.ParabolicHexaType) ||
                        !Enum.IsDefined(definition.LinearTriaType) || !Enum.IsDefined(definition.ParabolicTriaType) ||
                        !Enum.IsDefined(definition.LinearQuadType) || !Enum.IsDefined(definition.ParabolicQuadType))
                        throw new InvalidDataException("Invalid part identity or element type.");
                    foreach (int id in definition.Elements)
                    {
                        if (!elements.TryGetValue(id, out var element) || !assigned.Add(id))
                            throw new InvalidDataException("Invalid or overlapping part membership.");
                        element.PartId = definition.Id;
                    }
                    if (d.Version >= 5 && definition.Elements.Select(id => elements[id]).Any(element => element switch {
                        LinearTetraElement => definition.TetraType == FeElementTypeLinearTetra.None,
                        LinearWedgeElement => definition.LinearWedgeType == FeElementTypeLinearWedge.None,
                        LinearHexaElement => definition.HexaType == FeElementTypeLinearHexa.None,
                        ParabolicTetraElement => definition.ParabolicTetraType == FeElementTypeParabolicTetra.None,
                        ParabolicWedgeElement => definition.ParabolicWedgeType == FeElementTypeParabolicWedge.None,
                        ParabolicHexaElement => definition.ParabolicHexaType == FeElementTypeParabolicHexa.None,
                        LinearTriangleElement when d.Version >= 37 => definition.LinearTriaType == FeElementTypeLinearTria.None,
                        ParabolicTriangleElement when d.Version >= 37 => definition.ParabolicTriaType == FeElementTypeParabolicTria.None,
                        LinearQuadrilateralElement when d.Version >= 37 => definition.LinearQuadType == FeElementTypeLinearQuad.None,
                        ParabolicQuadrilateralElement when d.Version >= 37 => definition.ParabolicQuadType == FeElementTypeParabolicQuad.None,
                        _ => true }))
                        throw new InvalidDataException("Part has no formulation for an assigned element topology.");
                }
                if (assigned.Count != elements.Count) throw new InvalidDataException("Elements missing part assignments.");
            }
            else if (d.Part == null || d.Parts != null) throw new InvalidDataException("Invalid legacy part schema.");
            var mesh = new FeMesh(nodes, elements, MeshRepresentation.Mesh);
            if (d.Version >= 3)
            {
                var parts = mesh.Parts.Values.ToDictionary(part => part.PartId);
                mesh.Parts.Clear();
                foreach (var definition in d.Parts!)
                {
                    var part = (MeshPart)parts[definition.Id];
                    Apply(definition.State, part);
                    part.Labels = definition.Elements.ToArray();
                    part.LinearHexaType = definition.HexaType;
                    if (d.Version >= 4) part.LinearTetraType = definition.TetraType;
                    if (d.Version >= 5)
                    {
                        part.LinearWedgeType = definition.LinearWedgeType;
                        part.ParabolicTetraType = definition.ParabolicTetraType;
                        part.ParabolicWedgeType = definition.ParabolicWedgeType;
                        part.ParabolicHexaType = definition.ParabolicHexaType;
                    }
                    if (d.Version >= 37)
                    {
                        part.LinearTriaType = definition.LinearTriaType;
                        part.ParabolicTriaType = definition.ParabolicTriaType;
                        part.LinearQuadType = definition.LinearQuadType;
                        part.ParabolicQuadType = definition.ParabolicQuadType;
                    }
                    mesh.Parts.Add(part.Name, part);
                }
            }
            else
            {
                if (mesh.Parts.Count != 1) throw new InvalidDataException("Legacy metadata requires one part.");
                var part = mesh.Parts.Values.Single();
                mesh.Parts.Clear(); Apply(d.Part!, part); mesh.Parts.Add(part.Name, part);
            }
            if (d.Version >= 23)
            {
                if (d.CoordinateSystems!.Length > 1000)
                    throw new InvalidDataException("Too many coordinate systems.");
                foreach (var definition in d.CoordinateSystems)
                {
                    var coordinateSystem = Apply(definition, new CoordinateSystem(Name(definition), false));
                    if (coordinateSystem.TwoD || !Enum.IsDefined(coordinateSystem.Type) ||
                        new[] { coordinateSystem.X1.Value, coordinateSystem.Y1.Value, coordinateSystem.Z1.Value,
                            coordinateSystem.X2.Value, coordinateSystem.Y2.Value, coordinateSystem.Z2.Value,
                            coordinateSystem.X3.Value, coordinateSystem.Y3.Value, coordinateSystem.Z3.Value }
                            .Any(value => !double.IsFinite(value)) ||
                        !coordinateSystem.IsProperlyDefined(out _))
                        throw new InvalidDataException("Invalid coordinate-system definition.");
                    mesh.CoordinateSystems.Add(coordinateSystem.Name, coordinateSystem);
                }
            }
            if (d.Version >= 9)
                foreach (var definition in d.ReferencePoints!)
                {
                    var point = Apply(definition, new FeReferencePoint(Name(definition), 0, 0, 0));
                    if (!double.IsFinite(point.X.Value) || !double.IsFinite(point.Y.Value) || !double.IsFinite(point.Z.Value))
                        throw new InvalidDataException("Invalid reference-point coordinates.");
                    mesh.ReferencePoints.Add(point.Name, point);
                }
            foreach (var set in d.NodeSets) mesh.NodeSets.Add(set.Name, new FeNodeSet(set.Name, set.Labels));
            foreach (var set in d.ElementSets) mesh.ElementSets.Add(set.Name,
                new FeElementSet(set.Name, set.Labels, set.CreatedFromParts));
            foreach (var surface in d.Surfaces)
            {
                var value = new FeSurface(surface.Name) { CreatedFrom = surface.CreatedFrom, Type = surface.Type,
                    NodeSetName = surface.NodeSet, CreatedFromNodeSetName = surface.SourceNodeSet,
                    Area = surface.Area, FaceIds = surface.FaceIds };
                if (surface.Faces != null) foreach (var face in surface.Faces) value.AddElementFace(face.Key, face.Value);
                mesh.Surfaces.Add(value.Name, value);
            }
            if (d.NodeSets.Any(set => set.Labels.Any(id => !nodes.ContainsKey(id))) ||
                d.ElementSets.Any(set => set.Labels.Length == 0 || set.Labels.Distinct().Count() != set.Labels.Length ||
                    set.Labels.Any(id => set.CreatedFromParts ? !mesh.Parts.Values.Any(part => part.PartId == id) : !mesh.Elements.ContainsKey(id))) ||
                d.Surfaces.Any(surface => (surface.NodeSet != null && !mesh.NodeSets.ContainsKey(surface.NodeSet)) ||
                    (surface.SourceNodeSet != null && !mesh.NodeSets.ContainsKey(surface.SourceNodeSet)) ||
                    !Enum.IsDefined(surface.Type) || !Enum.IsDefined(surface.CreatedFrom) ||
                    (surface.Faces?.Any(face => !Enum.IsDefined(face.Key) || !mesh.ElementSets.ContainsKey(face.Value)) ?? false)))
                throw new InvalidDataException("Dangling mesh region reference.");
            if (d.Version >= 27) RestoreMeshSetup(d.MeshSetupItems!, mesh);
            if (d.Version < 29 && mesh.MeshSetupItems.Values.OfType<MeshingParameters>().Any(p => p.SecondOrder))
                throw new InvalidDataException("Quadratic Gmsh setup requires metadata v29 or later.");
            if (d.Version < 31 && mesh.MeshSetupItems.Values.Any(item => item is BoxMeshSize))
                throw new InvalidDataException("Local Gmsh sizing requires metadata v31 or later.");
            if (d.Version < 33 && mesh.MeshSetupItems.Values.Any(item => item is CadFaceMeshSize))
                throw new InvalidDataException("CAD face sizing requires metadata v33 or later.");
            model.SetMesh(mesh); Apply(d.Properties, model.Properties);
            if (d.NumberOfCycles is int numberOfCycles)
            {
                if (numberOfCycles < 1) throw new InvalidDataException("Invalid number of cycles.");
                model.Properties.NumberOfCycles = new EquationContainer(typeof(StringIntegerConverter), numberOfCycles);
            }
            if (model.Properties.ModelSpace != ModelSpaceEnum.ThreeD) throw new InvalidDataException("Metadata requires a 3D model.");
            if (d.Version >= 13)
                foreach (var definition in d.Cylinders!)
                {
                    if (definition == null || definition.Values == null ||
                        definition.Values["Center"].Deserialize<double[]>(Options) is not { Length: 3 } center ||
                        definition.Values["Direction"].Deserialize<double[]>(Options) is not { Length: 3 } direction ||
                        definition.Values["Chamfer"].Deserialize<double[]>(Options) is not { Length: 2 } chamfer ||
                        center.Concat(direction).Concat(chamfer).Any(value => !double.IsFinite(value)))
                        throw new InvalidDataException("Invalid cylinder vectors.");
                    var cylinder = Apply(definition, new FeCylinder(Name(definition)));
                    if (!cylinder.IsProperlyDefined(out _) ||
                        new[] { cylinder.Radius, cylinder.Height, cylinder.ExtraRadius, cylinder.TargetRadius, cylinder.Tolerance }
                            .Any(value => !double.IsFinite(value)))
                        throw new InvalidDataException("Invalid cylinder definition.");
                    model.Cylinders.Add(cylinder.Name, cylinder);
                }
            if (d.Version >= 15)
            {
                foreach (var definition in d.SurfaceInteractions!)
                {
                    var interaction = Apply(definition.State, new SurfaceInteraction(Name(definition.State)));
                    if (definition.Properties == null ||
                        definition.Properties.GroupBy(property => property.Kind).Any(group => group.Count() != 1))
                        throw new InvalidDataException("Invalid surface-interaction property schema.");
                    foreach (var property in definition.Properties)
                    {
                        SurfaceInteractionProperty restored = property.Kind switch
                        {
                            nameof(SurfaceBehavior) => Apply(property, new SurfaceBehavior()),
                            nameof(Friction) => Apply(property, new Friction()),
                            nameof(GapConductance) => Apply(property, new GapConductance()),
                            _ => throw new InvalidDataException("Unsupported surface-interaction property.")
                        };
                        bool valid = restored switch
                        {
                            SurfaceBehavior value => Enum.IsDefined(value.PressureOverclosureType) &&
                                (double.IsFinite(value.C0) && value.C0 > 0 || double.IsNaN(value.C0)) &&
                                new[] { value.P0, value.K, value.Sinf }.All(number => double.IsFinite(number) && number > 0) &&
                                FiniteTable(value.PressureOverclosure, 2),
                            Friction value => double.IsFinite(value.Coefficient) && value.Coefficient > 0 &&
                                (double.IsFinite(value.StickSlope) && value.StickSlope > 0 || double.IsNaN(value.StickSlope)),
                            GapConductance value => Enum.IsDefined(value.GapConductanceType) &&
                                FiniteTable(value.ConductnancePressureTemp, 3),
                            _ => false
                        };
                        if (!valid) throw new InvalidDataException("Invalid surface-interaction property data.");
                        interaction.AddProperty(restored);
                    }
                    model.SurfaceInteractions.Add(interaction.Name, interaction);
                }
                foreach (var definition in d.ContactPairs!)
                {
                    var pair = Apply(definition, new ContactPair(Name(definition), "interaction", "master",
                        RegionTypeEnum.SurfaceName, "slave", RegionTypeEnum.SurfaceName));
                    if (pair.MasterRegionType != RegionTypeEnum.SurfaceName || pair.SlaveRegionType != RegionTypeEnum.SurfaceName ||
                        !mesh.Surfaces.ContainsKey(pair.MasterRegionName) || !mesh.Surfaces.ContainsKey(pair.SlaveRegionName) ||
                        !model.SurfaceInteractions.ContainsKey(pair.SurfaceInteractionName) ||
                        !(double.IsNaN(pair.AdjustmentSize) || double.IsFinite(pair.AdjustmentSize) && pair.AdjustmentSize >= 0))
                        throw new InvalidDataException("Invalid contact-pair definition.");
                    model.ContactPairs.Add(pair.Name, pair);
                }
            }
            if (d.Version >= 17)
                foreach (var definition in d.Constraints!)
                {
                    Constraint constraint = definition.Kind switch
                    {
                        nameof(Tie) => Apply(definition, new Tie(Name(definition), "master",
                            RegionTypeEnum.SurfaceName, "slave", RegionTypeEnum.SurfaceName, false)),
                        nameof(RigidBody) => Apply(definition, new RigidBody(Name(definition), "reference",
                            "region", RegionTypeEnum.NodeSetName, false)),
                        nameof(SurfaceSpring) => Apply(definition, new SurfaceSpring(Name(definition), "surface",
                            RegionTypeEnum.SurfaceName, false, false)),
                        _ => throw new InvalidDataException("Unsupported constraint definition.")
                    };
                    bool valid = constraint switch
                    {
                        Tie tie => tie.MasterRegionType == RegionTypeEnum.SurfaceName &&
                            tie.SlaveRegionType == RegionTypeEnum.SurfaceName && tie.MasterRegionName != tie.SlaveRegionName &&
                            mesh.Surfaces.ContainsKey(tie.MasterRegionName) && mesh.Surfaces.ContainsKey(tie.SlaveRegionName) &&
                            (double.IsNaN(tie.PositionTolerance.Value) ||
                                double.IsFinite(tie.PositionTolerance.Value) && tie.PositionTolerance.Value >= 0),
                        RigidBody body => mesh.ReferencePoints.ContainsKey(body.ReferencePointName) &&
                            (body.RegionType == RegionTypeEnum.NodeSetName && mesh.NodeSets.ContainsKey(body.RegionName) ||
                             body.RegionType == RegionTypeEnum.SurfaceName && mesh.Surfaces.ContainsKey(body.RegionName)),
                        SurfaceSpring spring => spring.RegionType == RegionTypeEnum.SurfaceName &&
                            mesh.Surfaces.ContainsKey(spring.RegionName) &&
                            new[] { spring.K1.Value, spring.K2.Value, spring.K3.Value }.All(double.IsFinite),
                        _ => false
                    };
                    if (!valid) throw new InvalidDataException("Invalid constraint definition.");
                    model.Constraints.Add(constraint.Name, constraint);
                }
            if (d.Version >= 9)
                foreach (var definition in d.Amplitudes!)
                {
                    var amplitude = Apply(definition, new AmplitudeTabular(Name(definition), []));
                    if (!double.IsFinite(amplitude.ShiftX) || !double.IsFinite(amplitude.ShiftY) ||
                        amplitude.TimeAmplitude == null || amplitude.TimeAmplitude.Length == 0 ||
                        amplitude.TimeAmplitude.Any(row => row == null || row.Length != 2 || row.Any(value => !double.IsFinite(value))))
                        throw new InvalidDataException("Invalid tabular amplitude.");
                    model.Amplitudes.Add(amplitude.Name, amplitude);
                }
            foreach (var material in d.Materials)
            {
                var value = Apply(material.State, new Material(Name(material.State)));
                if (d.Version >= 7)
                {
                    if (material.Properties == null || material.Elastic != null || material.Density != null || material.DensityFirst)
                        throw new InvalidDataException("Invalid material property schema.");
                    if (material.Properties.Length == 0 ||
                        material.Properties.GroupBy(property => property.Kind).Any(group => group.Count() != 1) ||
                        material.Properties.Any(property => property.Data == null || property.Data.Length == 0 ||
                            property.Data.Any(row => row == null || row.Any(number => !double.IsFinite(number)))))
                        throw new InvalidDataException("Invalid material property data.");
                    foreach (var property in material.Properties)
                    {
                        int width = property.Kind switch
                        {
                            nameof(Elastic) or nameof(Plastic) => 3,
                            nameof(Density) or nameof(ThermalExpansion) or nameof(ThermalConductivity) or nameof(SpecificHeat) => 2,
                            nameof(ElasticLamina) or nameof(CompositeStrength) when d.Version >= 37 => 7,
                            _ => 0
                        };
                        if (width == 0 || property.Data.Any(row => row.Length != width))
                            throw new InvalidDataException("Invalid material property table width.");
                        if (property.Kind == nameof(CompositeStrength) && property.Data.Length != 1)
                            throw new InvalidDataException("CompositeStrength requires a single row of 7 values.");
                        MaterialProperty restored = property.Kind switch
                        {
                            nameof(Elastic) when property.Hardening == null && property.ReferenceTemperature == null => new Elastic(property.Data),
                            nameof(ElasticLamina) when d.Version >= 37 && property.Hardening == null && property.ReferenceTemperature == null =>
                                new ElasticLamina(property.Data),
                            nameof(CompositeStrength) when d.Version >= 37 && property.Hardening == null && property.ReferenceTemperature == null =>
                                new CompositeStrength(property.Data[0][0], property.Data[0][1], property.Data[0][2],
                                    property.Data[0][3], property.Data[0][4], property.Data[0][5], property.Data[0][6]),
                            nameof(Density) when property.Hardening == null && property.ReferenceTemperature == null => new Density(property.Data),
                            nameof(Plastic) when property.Hardening is { } hardening && Enum.IsDefined(hardening) && property.ReferenceTemperature == null =>
                                new Plastic(property.Data) { Hardening = hardening },
                            nameof(ThermalExpansion) when property.Hardening == null && property.ReferenceTemperature is { } reference && double.IsFinite(reference) =>
                                new ThermalExpansion(property.Data) { ZeroTemperature = new EquationContainer(typeof(StringTemperatureConverter), reference) },
                            nameof(ThermalConductivity) when property.Hardening == null && property.ReferenceTemperature == null => new ThermalConductivity(property.Data),
                            nameof(SpecificHeat) when property.Hardening == null && property.ReferenceTemperature == null => new SpecificHeat(property.Data),
                            _ => throw new InvalidDataException("Unsupported material property metadata.")
                        };
                        if (restored is ElasticLamina or CompositeStrength) restored.CheckEquations();
                        value.AddProperty(restored);
                    }
                    bool validElasticCount = d.Version >= 37
                        ? value.Properties.Count(property => property is Elastic or ElasticLamina) == 1
                        : value.Properties.Count(property => property is Elastic) == 1;
                    if (!validElasticCount || value.Properties.Count(property => property is Density) > 1)
                        throw new InvalidDataException("Invalid material property combination.");
                }
                else
                {
                    if (material.Properties != null || material.Elastic == null || material.DensityFirst && material.Density == null)
                        throw new InvalidDataException("Invalid legacy material definition.");
                    if (material.DensityFirst) value.AddProperty(new Density(material.Density));
                    value.AddProperty(new Elastic(material.Elastic));
                    if (material.Density != null && !material.DensityFirst) value.AddProperty(new Density(material.Density));
                }
                model.Materials.Add(value.Name, value);
            }
            lock (EquationLock)
            {
                if (d.Version >= 37)
                {
                    if (d.Parameters!.Length > 1000)
                        throw new InvalidDataException("Too many model parameters.");
                    foreach (var definition in d.Parameters)
                    {
                        if (definition == null || string.IsNullOrWhiteSpace(definition.Name) || definition.Name.Length > 128)
                            throw new InvalidDataException("Invalid model parameter metadata.");
                        var parameter = new EquationParameter { Name = definition.Name };
                        model.UpdateNCalcParameters();
                        ApplyEquation(parameter.Equation, definition.Value);
                        model.Parameters.Add(parameter.Name, parameter);
                    }
                    if (d.Parameters.Length > 0) model.UpdateNCalcParameters();
                }
                foreach (var section in d.Sections)
                {
                    var value = RestoreSection(section, d.Version, model);
                    model.Sections.Add(value.Name, value);
                }
                if (d.Version >= 37)
                {
                    if (d.MaterialOrientations!.Length > 1000)
                        throw new InvalidDataException("Too many material orientations.");
                    foreach (var definition in d.MaterialOrientations)
                    {
                        if (definition == null || string.IsNullOrWhiteSpace(definition.Name) ||
                            !Enum.IsDefined(definition.RegionType) || !Enum.IsDefined(definition.ReferenceAxis) ||
                            !ValidSolidRegion(mesh, definition.RegionType, definition.RegionName) ||
                            (definition.CoordinateSystemName != CoordinateSystem.DefaultCoordinateSystemName &&
                             !mesh.CoordinateSystems.ContainsKey(definition.CoordinateSystemName)) ||
                            definition.SymbolDensity is < 0 or > 100)
                            throw new InvalidDataException("Invalid material orientation metadata.");
                        var orientation = new MaterialOrientation(definition.Name, definition.RegionName, definition.RegionType)
                        {
                            Active = definition.Active,
                            CoordinateSystemName = definition.CoordinateSystemName,
                            ReferenceAxis = definition.ReferenceAxis,
                            SymbolDensity = definition.SymbolDensity
                        };
                        ApplyEquation(orientation.RotationAngle, definition.RotationAngle);
                        orientation.CheckEquations();
                        model.MaterialOrientations.Add(orientation.Name, orientation);
                    }
                }
            }
            if (d.Version >= 35)
            {
                foreach (var definition in d.InitialConditions!)
                {
                    InitialCondition condition = definition.Kind switch
                    {
                        nameof(InitialTemperature) => Apply(definition, new InitialTemperature(Name(definition), "region", RegionTypeEnum.NodeSetName, 0)),
                        _ => throw new InvalidDataException("Unsupported initial condition.")
                    };
                    if (condition is InitialTemperature it &&
                        (it.NodeId != -1 || it.DistributionName != Distribution.DefaultDistributionName ||
                         !double.IsFinite(it.Temperature.Value) || !ValidNodeRegion(mesh, it.RegionType, it.RegionName)))
                        throw new InvalidDataException("Invalid initial temperature definition.");
                    model.InitialConditions.Add(condition.Name, condition);
                }
            }
            foreach (var data in d.Steps)
                model.StepCollection.AddStep(RestoreStep(data, d.Version, mesh));
            if (model.StepCollection.StepsList.Any(step =>
                    step.BoundaryConditions.Values.Any(value => value.CoordinateSystemName != CoordinateSystem.DefaultCoordinateSystemName &&
                        !mesh.CoordinateSystems.ContainsKey(value.CoordinateSystemName)) ||
                    step.Loads.Values.Any(value => value.CoordinateSystemName != CoordinateSystem.DefaultCoordinateSystemName &&
                        !mesh.CoordinateSystems.ContainsKey(value.CoordinateSystemName))))
                throw new InvalidDataException("A load or boundary condition references a missing coordinate system.");
            if (d.Version >= 35)
            {
                bool ValidRestoredAmplitude(string name) => name == Amplitude.DefaultAmplitudeName ||
                    model.Amplitudes.ContainsKey(name);
                if (model.StepCollection.StepsList.Any(step =>
                        step.BoundaryConditions.Values.Any(value => !ValidRestoredAmplitude(value.AmplitudeName)) ||
                        step.Loads.Values.Any(value => !ValidRestoredAmplitude(value.AmplitudeName) ||
                            value is FilmHeatTransfer f && !ValidRestoredAmplitude(f.CoefficientAmplitudeName) ||
                            value is RadiationHeatTransfer r && !ValidRestoredAmplitude(r.EmissivityAmplitudeName)) ||
                        step.DefinedFields.Values.Any(value => !ValidRestoredAmplitude(value.AmplitudeName))))
                    throw new InvalidDataException("A boundary condition, load or defined field references a missing amplitude.");
            }
            if (d.Version >= 21)
            {
                if (d.UserKeywords!.Length > 1000)
                    throw new InvalidDataException("Too many CalculiX user keywords.");
                var insertionTree = CalculixFileWriter.GetModelKeywords(model, ConvertPyramidsToEnum.Wedges);
                var restored = new CaeGlobals.OrderedDictionary<int[], CalculixUserKeyword>("CalculiX user keywords");
                foreach (var definition in d.UserKeywords)
                {
                    if (definition == null || definition.Path == null || definition.Path.Length is 0 or > 64 ||
                        definition.Path.Any(index => index < 0) || string.IsNullOrEmpty(definition.Data) ||
                        definition.Data.Contains('\0') || Encoding.UTF8.GetByteCount(definition.Data) > 1024 * 1024)
                        throw new InvalidDataException("Invalid CalculiX user keyword.");
                    var keyword = new CalculixUserKeyword(definition.Data);
                    if (!CalculixFileWriter.AddUserKeywordByIndices(insertionTree, definition.Path, keyword.CopyForExport()))
                        throw new InvalidDataException("Invalid CalculiX user-keyword insertion path.");
                    restored.Add(definition.Path.ToArray(), keyword);
                }
                model.CalculixUserKeywords = restored;
            }
            return model;
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or CaeException or NullReferenceException or KeyNotFoundException or TargetInvocationException or EndOfStreamException or DecoderFallbackException or OverflowException)
        { throw new InvalidDataException("Invalid static model metadata.", ex); }
    }

    /// <summary>Reads the bounded model identity needed to interpret an independent result payload.</summary>
    internal const int MaximumBytes = 32 * 1024 * 1024;

    public static UnitSystem ReadUnitSystem(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (bytes.Length is 0 or > MaximumBytes)
            throw new InvalidDataException("Model metadata exceeds 32 MiB.");
        try
        {
            var d = JsonSerializer.Deserialize<Document>(bytes, Options) ?? throw new InvalidDataException("Missing model metadata.");
            if (d.Version is < 1 or > 38 || string.IsNullOrWhiteSpace(d.Name) || !Enum.IsDefined(d.Units) ||
                d.Nodes == null || d.Elements == null || d.NodeSets == null || d.ElementSets == null ||
                d.Surfaces == null || d.Materials == null || d.Sections == null || d.Steps == null || d.Properties == null)
                throw new InvalidDataException("Invalid model identity or units.");
            return new UnitSystem(d.Units);
        }
        catch (JsonException ex) { throw new InvalidDataException("Invalid model metadata.", ex); }
    }
}
