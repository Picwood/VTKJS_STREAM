using System.Text.Json.Serialization;
using CaeGlobals;
using CaeMesh;
using CaeModel;
using PrePoMax.Persistence;

namespace PrePoMax.Application;

[JsonConverter(typeof(JsonStringEnumConverter<AnalysisStepKind>))]
public enum AnalysisStepKind
{
    Static,
    Frequency,
    Buckle,
    HeatTransfer,
    UncoupledTempDisp,
    CoupledTempDisp
}

[JsonConverter(typeof(JsonStringEnumConverter<ThermalLoadKind>))]
public enum ThermalLoadKind
{
    CFlux,
    DFlux,
    BodyFlux,
    FilmHeatTransfer,
    RadiationHeatTransfer
}

public sealed record AnalysisStepSettings(
    string Name,
    AnalysisStepKind Kind,
    bool Nlgeom = false,
    bool Perturbation = false,
    [property: JsonConverter(typeof(JsonStringEnumConverter<IncrementationTypeEnum>))]
    IncrementationTypeEnum IncrementationType = IncrementationTypeEnum.Default,
    double TimePeriod = 1,
    double InitialTimeIncrement = 1,
    double MinTimeIncrement = 1e-5,
    double MaxTimeIncrement = 1e30,
    int MaxIncrements = 100,
    string? SolverType = null,
    int? OutputFrequency = null,
    int NumOfFrequencies = 10,
    double? LowerFrequency = null,
    double? UpperFrequency = null,
    bool Storage = false,
    int NumOfBucklingFactors = 1,
    double Accuracy = 0.0001,
    bool SteadyState = true,
    double? Deltmx = null);

public sealed record AnalysisStepSummary(
    string Name,
    string Kind,
    string DefinitionType,
    bool Active,
    bool RunAnalysis,
    bool Nlgeom,
    bool Perturbation,
    string SolverType,
    int OutputFrequency,
    string? IncrementationType,
    double? TimePeriod,
    double? InitialTimeIncrement,
    double? MinTimeIncrement,
    double? MaxTimeIncrement,
    int? MaxIncrements,
    int? NumOfFrequencies,
    double? LowerFrequency,
    double? UpperFrequency,
    bool? Storage,
    int? NumOfBucklingFactors,
    double? Accuracy,
    bool? SteadyState,
    double? Deltmx,
    int Boundaries,
    int Loads,
    int DefinedFields,
    int FieldOutputs,
    int HistoryOutputs,
    bool SupportsMechanicalBCs,
    bool SupportsThermalBCs,
    bool SupportsMechanicalLoads,
    bool SupportsThermalLoads,
    bool SupportsDefinedTemperature);

public sealed record InitialTemperatureSummary(string Name, string Region, string RegionType, double Temperature, bool Active);
public sealed record DefinedTemperatureSummary(string Step, string Name, string Region, string RegionType, double Temperature, string Amplitude, bool Active);
public sealed record TemperatureBCSummary(string Step, string Name, string Region, string RegionType, double Temperature, string Amplitude, bool Active);

public sealed record ThermalLoadSettings(
    string Name,
    ThermalLoadKind Kind,
    string Region,
    string RegionType,
    double Magnitude = 0,
    bool AddFlux = false,
    double SinkTemperature = 20,
    double FilmCoefficient = 10,
    double Emissivity = 0.8,
    bool CavityRadiation = false,
    string? CavityName = null,
    string? Amplitude = null,
    string? SecondaryAmplitude = null);

public sealed record ThermalLoadSummary(
    string Step,
    string Name,
    string Kind,
    string Region,
    string RegionType,
    bool Active,
    double? Magnitude,
    bool? AddFlux,
    double? SinkTemperature,
    double? FilmCoefficient,
    double? Emissivity,
    bool? CavityRadiation,
    string? CavityName,
    string Amplitude,
    string? SecondaryAmplitude);

/// <summary>M08-T01/T02: Broad analysis step types, initial temperatures, defined temperatures, thermal BCs, and thermal loads.</summary>
public static class ProjectAnalysisDefinitions
{
    public static AnalysisStepSummary[] ListSteps(string path) => ListSteps(StaticProjectArchive.Open(path).Model);

    public static AnalysisStepSummary[] ListSteps(FeModel model) =>
        model.StepCollection.StepsList.Select(DescribeStep).ToArray();

    public static AnalysisStepSummary DescribeStep(Step step)
    {
        var kind = StepKind(step);
        var staticLike = step as StaticStep;
        var freq = step as FrequencyStep;
        var buckle = step as BuckleStep;
        var heat = step as HeatTransferStep;
        return new AnalysisStepSummary(
            step.Name,
            kind?.ToString() ?? step.GetType().Name,
            step.GetType().Name,
            step.Active,
            step.RunAnalysis,
            staticLike?.Nlgeom ?? false,
            step.Perturbation,
            step.SolverType.ToString(),
            step.OutputFrequency,
            staticLike?.IncrementationType.ToString(),
            staticLike?.TimePeriod,
            staticLike?.InitialTimeIncrement,
            staticLike?.MinTimeIncrement,
            staticLike?.MaxTimeIncrement,
            staticLike?.MaxIncrements,
            freq?.NumOfFrequencies,
            freq != null && double.IsFinite(freq.LowerFrequency) ? freq.LowerFrequency : null,
            freq != null && double.IsFinite(freq.UpperFrequency) ? freq.UpperFrequency : null,
            freq?.Storage,
            buckle?.NumOfBucklingFactors,
            buckle?.Accuracy,
            heat?.SteadyState,
            heat != null && double.IsFinite(heat.Deltmx) ? heat.Deltmx : null,
            step.BoundaryConditions.Count,
            step.Loads.Count,
            step.DefinedFields.Count,
            step.FieldOutputs.Count,
            step.HistoryOutputs.Count,
            step.IsBoundaryConditionSupported(new FixedBC("_probe", "_probe", RegionTypeEnum.NodeSetName, false)),
            step.IsBoundaryConditionSupported(new TemperatureBC("_probe", "_probe", RegionTypeEnum.NodeSetName, 0, false)),
            step.IsLoadTypeSupported(typeof(CLoad)),
            step.IsLoadTypeSupported(typeof(FilmHeatTransfer)),
            step.IsDefinedFieldSupported(new DefinedTemperature("_probe", "_probe", RegionTypeEnum.NodeSetName, 0)));
    }

    public static void AddStepCopy(string source, string destination, AnalysisStepSettings settings, bool copyPrevious = false)
    {
        ValidateStep(settings);
        var project = Editable(source);
        UniqueStep(project, settings.Name);
        Step created = CreateStep(settings);
        ConfigureStep(created, settings);
        if (copyPrevious && project.Model.StepCollection.StepsList.LastOrDefault() is { } previous)
        {
            var copy = StaticModelMetadata.CopyStep(previous);
            foreach (var bc in copy.BoundaryConditions.Values)
                if (created.IsBoundaryConditionSupported(bc)) created.AddBoundaryCondition(bc);
            foreach (var load in copy.Loads.Values)
                if (created.IsLoadTypeSupported(load.GetType())) created.AddLoad(load);
            foreach (var df in copy.DefinedFields.Values)
                if (created.IsDefinedFieldSupported(df)) created.AddDefinedField(df);
        }
        project.Model.StepCollection.AddStep(created);
        ValidateStepSequence(project);
        ProjectEdits.SaveNew(destination, project);
    }

    public static void SaveStepCopy(string source, string destination, string stepName, AnalysisStepSettings settings)
    {
        ValidateStep(settings);
        var project = Editable(source);
        var existing = FindStep(project, stepName);
        if (StepKind(existing) != settings.Kind)
            throw new NotSupportedException("Keep the existing step type when editing; add a new step to change analysis type.");
        UniqueStep(project, settings.Name, existing);
        ConfigureStep(existing, settings);
        ValidateStepSequence(project);
        ProjectEdits.SaveNew(destination, project);
    }

    public static void SetStepActiveCopy(string source, string destination, string stepName, bool active)
    {
        var project = Editable(source);
        FindStep(project, stepName).Active = active;
        ValidateStepSequence(project);
        ProjectEdits.SaveNew(destination, project);
    }

    public static void DuplicateStepCopy(string source, string destination, string stepName, string newName)
    {
        ValidateName(newName, "step");
        var project = Editable(source);
        UniqueStep(project, newName);
        var duplicate = StaticModelMetadata.CopyStep(FindStep(project, stepName));
        duplicate.Name = newName;
        project.Model.StepCollection.AddStep(duplicate);
        ValidateStepSequence(project);
        ProjectEdits.SaveNew(destination, project);
    }

    public static void RemoveStepCopy(string source, string destination, string stepName)
    {
        var project = Editable(source);
        var step = FindStep(project, stepName);
        project.Model.StepCollection.RemoveStep(step.Name);
        ValidateStepSequence(project);
        ProjectEdits.SaveNew(destination, project);
    }

    // --- Initial Temperatures ---

    public static InitialTemperatureSummary[] ListInitialTemperatures(string path) =>
        ListInitialTemperatures(StaticProjectArchive.Open(path).Model);

    public static InitialTemperatureSummary[] ListInitialTemperatures(FeModel model) =>
        model.InitialConditions.Values.OfType<InitialTemperature>()
            .Select(it => new InitialTemperatureSummary(it.Name, it.RegionName, it.RegionType.ToString(), it.Temperature.Value, it.Active))
            .ToArray();

    public static void AddInitialTemperatureCopy(string source, string destination, string name,
        string region, string regionType, double temperature)
    {
        ValidateName(name, "initial temperature");
        ValidateFinite(temperature, "Initial temperature");
        var project = Editable(source);
        var rt = ParseNodeRegionType(regionType);
        ValidateNodeRegion(project.Model.Mesh, rt, region);
        if (project.Model.InitialConditions.Keys.Any(k => k.Equals(name, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("Initial condition names must be unique, ignoring case.");
        project.Model.InitialConditions.Add(name, new InitialTemperature(name, region, rt, temperature));
        ProjectEdits.SaveNew(destination, project);
    }

    public static void SaveInitialTemperatureCopy(string source, string destination, string oldName,
        string newName, string region, string regionType, double temperature)
    {
        ValidateName(newName, "initial temperature");
        ValidateFinite(temperature, "Initial temperature");
        var project = Editable(source);
        if (!project.Model.InitialConditions.TryGetValue(oldName, out var existing) || existing is not InitialTemperature it)
            throw new ArgumentException("Select an existing initial temperature.");
        var rt = ParseNodeRegionType(regionType);
        ValidateNodeRegion(project.Model.Mesh, rt, region);
        if (project.Model.InitialConditions.Keys.Any(k => k != oldName && k.Equals(newName, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("Initial condition names must be unique, ignoring case.");
        var replacement = new InitialTemperature(newName, region, rt, temperature) { Active = it.Active };
        project.Model.InitialConditions.Replace(oldName, newName, replacement);
        ProjectEdits.SaveNew(destination, project);
    }

    public static void SetInitialTemperatureActiveCopy(string source, string destination, string name, bool active)
    {
        var project = Editable(source);
        if (!project.Model.InitialConditions.TryGetValue(name, out var existing) || existing is not InitialTemperature)
            throw new ArgumentException("Select an existing initial temperature.");
        existing.Active = active;
        ProjectEdits.SaveNew(destination, project);
    }

    public static void RemoveInitialTemperatureCopy(string source, string destination, string name)
    {
        var project = Editable(source);
        if (!project.Model.InitialConditions.TryGetValue(name, out var existing) || existing is not InitialTemperature)
            throw new ArgumentException("Select an existing initial temperature.");
        project.Model.InitialConditions.Remove(name);
        ProjectEdits.SaveNew(destination, project);
    }

    // --- Defined Temperatures (Step Defined Fields) ---

    public static DefinedTemperatureSummary[] ListDefinedTemperatures(string path) =>
        ListDefinedTemperatures(StaticProjectArchive.Open(path).Model);

    public static DefinedTemperatureSummary[] ListDefinedTemperatures(FeModel model) =>
        model.StepCollection.StepsList.SelectMany(step => step.DefinedFields.Values.OfType<DefinedTemperature>()
            .Select(dt => new DefinedTemperatureSummary(step.Name, dt.Name, dt.RegionName, dt.RegionType.ToString(),
                dt.Temperature.Value, dt.AmplitudeName, dt.Active))).ToArray();

    public static void AddDefinedTemperatureCopy(string source, string destination, string stepName,
        string name, string region, string regionType, double temperature, string? amplitude = null)
    {
        ValidateName(name, "defined temperature");
        ValidateFinite(temperature, "Defined temperature");
        var project = Editable(source);
        var step = FindStep(project, stepName);
        var rt = ParseNodeRegionType(regionType);
        ValidateNodeRegion(project.Model.Mesh, rt, region);
        if (step.DefinedFields.Keys.Any(k => k.Equals(name, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("Defined field names must be unique within this step.");
        var created = new DefinedTemperature(name, region, rt, temperature)
        {
            AmplitudeName = ResolveAmplitude(project.Model, amplitude)
        };
        if (!step.AddDefinedField(created))
            throw new NotSupportedException($"Step '{step.Name}' ({step.GetType().Name}) does not support defined temperature fields.");
        ProjectEdits.SaveNew(destination, project);
    }

    public static void SaveDefinedTemperatureCopy(string source, string destination, string stepName,
        string oldName, string newName, string region, string regionType, double temperature, string? amplitude = null)
    {
        ValidateName(newName, "defined temperature");
        ValidateFinite(temperature, "Defined temperature");
        var project = Editable(source);
        var step = FindStep(project, stepName);
        if (!step.DefinedFields.TryGetValue(oldName, out var existing) || existing is not DefinedTemperature dt)
            throw new ArgumentException("Select an existing defined temperature.");
        var rt = ParseNodeRegionType(regionType);
        ValidateNodeRegion(project.Model.Mesh, rt, region);
        if (step.DefinedFields.Keys.Any(k => k != oldName && k.Equals(newName, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("Defined field names must be unique within this step.");
        var replacement = new DefinedTemperature(newName, region, rt, temperature)
        {
            Active = dt.Active,
            AmplitudeName = ResolveAmplitude(project.Model, amplitude)
        };
        if (!step.IsDefinedFieldSupported(replacement))
            throw new NotSupportedException($"Step '{step.Name}' ({step.GetType().Name}) does not support defined temperature fields.");
        step.DefinedFields.Replace(oldName, newName, replacement);
        ProjectEdits.SaveNew(destination, project);
    }

    public static void SetDefinedTemperatureActiveCopy(string source, string destination, string stepName, string name, bool active)
    {
        var project = Editable(source);
        var step = FindStep(project, stepName);
        if (!step.DefinedFields.TryGetValue(name, out var existing) || existing is not DefinedTemperature)
            throw new ArgumentException("Select an existing defined temperature.");
        existing.Active = active;
        ProjectEdits.SaveNew(destination, project);
    }

    public static void RemoveDefinedTemperatureCopy(string source, string destination, string stepName, string name)
    {
        var project = Editable(source);
        var step = FindStep(project, stepName);
        if (!step.DefinedFields.TryGetValue(name, out var existing) || existing is not DefinedTemperature)
            throw new ArgumentException("Select an existing defined temperature.");
        step.DefinedFields.Remove(name);
        ProjectEdits.SaveNew(destination, project);
    }

    // --- Thermal Boundary Conditions (TemperatureBC) ---

    public static TemperatureBCSummary[] ListTemperatureBCs(string path) =>
        ListTemperatureBCs(StaticProjectArchive.Open(path).Model);

    public static TemperatureBCSummary[] ListTemperatureBCs(FeModel model) =>
        model.StepCollection.StepsList.SelectMany(step => step.BoundaryConditions.Values.OfType<TemperatureBC>()
            .Select(bc => new TemperatureBCSummary(step.Name, bc.Name, bc.RegionName, bc.RegionType.ToString(),
                bc.Temperature.Value, bc.AmplitudeName, bc.Active))).ToArray();

    public static void AddTemperatureBCCopy(string source, string destination, string stepName,
        string name, string region, string regionType, double temperature, string? amplitude = null)
    {
        ValidateName(name, "temperature boundary condition");
        ValidateFinite(temperature, "Temperature");
        var project = Editable(source);
        var step = FindStep(project, stepName);
        var rt = ParseNodeRegionType(regionType);
        ValidateNodeRegion(project.Model.Mesh, rt, region);
        if (step.BoundaryConditions.Keys.Any(k => k.Equals(name, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("Boundary condition names must be unique within this step.");
        var created = new TemperatureBC(name, region, rt, temperature, false)
        {
            AmplitudeName = ResolveAmplitude(project.Model, amplitude)
        };
        if (!step.AddBoundaryCondition(created))
            throw new NotSupportedException($"Step '{step.Name}' ({step.GetType().Name}) does not support temperature boundary conditions.");
        ProjectEdits.SaveNew(destination, project);
    }

    public static void SaveTemperatureBCCopy(string source, string destination, string stepName,
        string oldName, string newName, string region, string regionType, double temperature, string? amplitude = null)
    {
        ValidateName(newName, "temperature boundary condition");
        ValidateFinite(temperature, "Temperature");
        var project = Editable(source);
        var step = FindStep(project, stepName);
        if (!step.BoundaryConditions.TryGetValue(oldName, out var existing) || existing is not TemperatureBC bc)
            throw new ArgumentException("Select an existing temperature boundary condition.");
        var rt = ParseNodeRegionType(regionType);
        ValidateNodeRegion(project.Model.Mesh, rt, region);
        if (step.BoundaryConditions.Keys.Any(k => k != oldName && k.Equals(newName, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("Boundary condition names must be unique within this step.");
        var replacement = new TemperatureBC(newName, region, rt, temperature, false)
        {
            Active = bc.Active,
            AmplitudeName = ResolveAmplitude(project.Model, amplitude)
        };
        if (!step.IsBoundaryConditionSupported(replacement))
            throw new NotSupportedException($"Step '{step.Name}' ({step.GetType().Name}) does not support temperature boundary conditions.");
        step.BoundaryConditions.Replace(oldName, newName, replacement);
        ProjectEdits.SaveNew(destination, project);
    }

    public static void SetTemperatureBCActiveCopy(string source, string destination, string stepName, string name, bool active)
    {
        var project = Editable(source);
        var step = FindStep(project, stepName);
        if (!step.BoundaryConditions.TryGetValue(name, out var existing) || existing is not TemperatureBC)
            throw new ArgumentException("Select an existing temperature boundary condition.");
        existing.Active = active;
        ProjectEdits.SaveNew(destination, project);
    }

    public static void RemoveTemperatureBCCopy(string source, string destination, string stepName, string name)
    {
        var project = Editable(source);
        var step = FindStep(project, stepName);
        if (!step.BoundaryConditions.TryGetValue(name, out var existing) || existing is not TemperatureBC)
            throw new ArgumentException("Select an existing temperature boundary condition.");
        step.BoundaryConditions.Remove(name);
        ProjectEdits.SaveNew(destination, project);
    }

    // --- Thermal Loads (CFlux, DFlux, BodyFlux, FilmHeatTransfer, RadiationHeatTransfer) ---

    public static ThermalLoadSummary[] ListThermalLoads(string path) =>
        ListThermalLoads(StaticProjectArchive.Open(path).Model);

    public static ThermalLoadSummary[] ListThermalLoads(FeModel model) =>
        model.StepCollection.StepsList.SelectMany(step => step.Loads.Values.Select(load => load switch
        {
            CFlux cf => new ThermalLoadSummary(step.Name, cf.Name, ThermalLoadKind.CFlux.ToString(), cf.RegionName, cf.RegionType.ToString(),
                cf.Active, cf.Magnitude.Value, cf.AddFlux, null, null, null, null, null, cf.AmplitudeName, null),
            DFlux df => new ThermalLoadSummary(step.Name, df.Name, ThermalLoadKind.DFlux.ToString(), df.SurfaceName, df.RegionType.ToString(),
                df.Active, df.Magnitude.Value, null, null, null, null, null, null, df.AmplitudeName, null),
            BodyFlux bf => new ThermalLoadSummary(step.Name, bf.Name, ThermalLoadKind.BodyFlux.ToString(), bf.RegionName, bf.RegionType.ToString(),
                bf.Active, bf.Magnitude.Value, null, null, null, null, null, null, bf.AmplitudeName, null),
            FilmHeatTransfer fht => new ThermalLoadSummary(step.Name, fht.Name, ThermalLoadKind.FilmHeatTransfer.ToString(), fht.SurfaceName, fht.RegionType.ToString(),
                fht.Active, null, null, fht.SinkTemperature.Value, fht.FilmCoefficient.Value, null, null, null, fht.AmplitudeName, fht.CoefficientAmplitudeName),
            RadiationHeatTransfer rht => new ThermalLoadSummary(step.Name, rht.Name, ThermalLoadKind.RadiationHeatTransfer.ToString(), rht.SurfaceName, rht.RegionType.ToString(),
                rht.Active, null, null, rht.SinkTemperature.Value, null, rht.Emissivity.Value, rht.CavityRadiation, rht.CavityName, rht.AmplitudeName, rht.EmissivityAmplitudeName),
            _ => null
        }).Where(item => item != null).Cast<ThermalLoadSummary>()).ToArray();

    public static void AddThermalLoadCopy(string source, string destination, string stepName, ThermalLoadSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ValidateName(settings.Name, "thermal load");
        var project = Editable(source);
        var step = FindStep(project, stepName);
        if (step.Loads.Keys.Any(k => k.Equals(settings.Name, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("Load names must be unique within this step.");
        Load created = BuildThermalLoad(project.Model, settings);
        if (!step.AddLoad(created))
            throw new NotSupportedException($"Step '{step.Name}' ({step.GetType().Name}) does not support {created.GetType().Name}.");
        ProjectEdits.SaveNew(destination, project);
    }

    public static void SaveThermalLoadCopy(string source, string destination, string stepName, string oldName, ThermalLoadSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ValidateName(settings.Name, "thermal load");
        var project = Editable(source);
        var step = FindStep(project, stepName);
        if (!step.Loads.TryGetValue(oldName, out var existing) || !IsThermalLoad(existing))
            throw new ArgumentException("Select an existing thermal load.");
        if (step.Loads.Keys.Any(k => k != oldName && k.Equals(settings.Name, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("Load names must be unique within this step.");
        Load replacement = BuildThermalLoad(project.Model, settings);
        replacement.Active = existing.Active;
        if (replacement.GetType() != existing.GetType())
            throw new NotSupportedException("Keep the existing thermal load type when editing; create a new thermal load to change type.");
        if (!step.IsLoadTypeSupported(replacement.GetType()))
            throw new NotSupportedException($"Step '{step.Name}' ({step.GetType().Name}) does not support {replacement.GetType().Name}.");
        step.Loads.Replace(oldName, settings.Name, replacement);
        ProjectEdits.SaveNew(destination, project);
    }

    public static void SetThermalLoadActiveCopy(string source, string destination, string stepName, string name, bool active)
    {
        var project = Editable(source);
        var step = FindStep(project, stepName);
        if (!step.Loads.TryGetValue(name, out var existing) || !IsThermalLoad(existing))
            throw new ArgumentException("Select an existing thermal load.");
        existing.Active = active;
        ProjectEdits.SaveNew(destination, project);
    }

    public static void RemoveThermalLoadCopy(string source, string destination, string stepName, string name)
    {
        var project = Editable(source);
        var step = FindStep(project, stepName);
        if (!step.Loads.TryGetValue(name, out var existing) || !IsThermalLoad(existing))
            throw new ArgumentException("Select an existing thermal load.");
        step.Loads.Remove(name);
        ProjectEdits.SaveNew(destination, project);
    }

    private static bool IsThermalLoad(Load load) =>
        load is CFlux or DFlux or BodyFlux or FilmHeatTransfer or RadiationHeatTransfer;

    private static Load BuildThermalLoad(FeModel model, ThermalLoadSettings settings)
    {
        var mesh = model.Mesh;
        string amp = ResolveAmplitude(model, settings.Amplitude);
        switch (settings.Kind)
        {
            case ThermalLoadKind.CFlux:
                ValidateFinite(settings.Magnitude, "Heat flux magnitude");
                if (!mesh.NodeSets.TryGetValue(settings.Region, out var ns) || ns.Labels.Length == 0)
                    throw new ArgumentException("Choose a nonempty node set for concentrated heat flux.");
                return new CFlux(settings.Name, settings.Region, RegionTypeEnum.NodeSetName, settings.Magnitude, false)
                {
                    AddFlux = settings.AddFlux,
                    AmplitudeName = amp
                };
            case ThermalLoadKind.DFlux:
                ValidateFinite(settings.Magnitude, "Surface heat flux magnitude");
                ValidateElementSurface(mesh, settings.Region);
                return new DFlux(settings.Name, settings.Region, RegionTypeEnum.SurfaceName, settings.Magnitude, false)
                {
                    AmplitudeName = amp
                };
            case ThermalLoadKind.BodyFlux:
                ValidateFinite(settings.Magnitude, "Body heat flux magnitude");
                var solidRt = settings.RegionType.Equals("PartName", StringComparison.OrdinalIgnoreCase)
                    ? RegionTypeEnum.PartName : RegionTypeEnum.ElementSetName;
                if (solidRt == RegionTypeEnum.PartName)
                {
                    if (!mesh.Parts.TryGetValue(settings.Region, out var part) || part.Labels.Length == 0)
                        throw new ArgumentException("Choose a nonempty mesh part for body heat flux.");
                }
                else if (!mesh.ElementSets.TryGetValue(settings.Region, out var es) || es.Labels.Length == 0)
                    throw new ArgumentException("Choose a nonempty element set for body heat flux.");
                return new BodyFlux(settings.Name, settings.Region, solidRt, settings.Magnitude, false)
                {
                    AmplitudeName = amp
                };
            case ThermalLoadKind.FilmHeatTransfer:
                ValidateFinite(settings.SinkTemperature, "Sink temperature");
                if (!double.IsFinite(settings.FilmCoefficient) || settings.FilmCoefficient < 0)
                    throw new ArgumentOutOfRangeException(nameof(settings), "Film heat transfer coefficient must be finite and nonnegative.");
                ValidateElementSurface(mesh, settings.Region);
                return new FilmHeatTransfer(settings.Name, settings.Region, RegionTypeEnum.SurfaceName,
                    settings.SinkTemperature, settings.FilmCoefficient, false)
                {
                    AmplitudeName = amp,
                    CoefficientAmplitudeName = ResolveAmplitude(model, settings.SecondaryAmplitude)
                };
            case ThermalLoadKind.RadiationHeatTransfer:
                ValidateFinite(settings.SinkTemperature, "Sink temperature");
                if (!double.IsFinite(settings.Emissivity) || settings.Emissivity is < 0 or > 1)
                    throw new ArgumentOutOfRangeException(nameof(settings), "Emissivity must be between 0 and 1.");
                ValidateElementSurface(mesh, settings.Region);
                string? cavity = null;
                if (settings.CavityRadiation)
                {
                    cavity = (settings.CavityName ?? "").Trim();
                    if (cavity.Length is < 1 or > 3 || !cavity.All(char.IsLetterOrDigit))
                        throw new ArgumentException("Cavity name must be 1–3 alphanumeric characters when cavity radiation is enabled.");
                }
                var rad = new RadiationHeatTransfer(settings.Name, settings.Region, RegionTypeEnum.SurfaceName,
                    settings.SinkTemperature, settings.Emissivity, false)
                {
                    AmplitudeName = amp,
                    EmissivityAmplitudeName = ResolveAmplitude(model, settings.SecondaryAmplitude),
                    CavityRadiation = settings.CavityRadiation
                };
                if (cavity != null) rad.CavityName = cavity;
                return rad;
            default:
                throw new ArgumentException("Choose a supported thermal load type.");
        }
    }

    // --- Helpers ---

    private static AnalysisStepKind? StepKind(Step step) => step.GetType().Name switch
    {
        nameof(StaticStep) => AnalysisStepKind.Static,
        nameof(FrequencyStep) => AnalysisStepKind.Frequency,
        nameof(BuckleStep) => AnalysisStepKind.Buckle,
        nameof(HeatTransferStep) => AnalysisStepKind.HeatTransfer,
        nameof(UncoupledTempDispStep) => AnalysisStepKind.UncoupledTempDisp,
        nameof(CoupledTempDispStep) => AnalysisStepKind.CoupledTempDisp,
        _ => null
    };

    private static Step CreateStep(AnalysisStepSettings settings) => settings.Kind switch
    {
        AnalysisStepKind.Static => new StaticStep(settings.Name),
        AnalysisStepKind.Frequency => new FrequencyStep(settings.Name),
        AnalysisStepKind.Buckle => new BuckleStep(settings.Name),
        AnalysisStepKind.HeatTransfer => new HeatTransferStep(settings.Name),
        AnalysisStepKind.UncoupledTempDisp => new UncoupledTempDispStep(settings.Name),
        AnalysisStepKind.CoupledTempDisp => new CoupledTempDispStep(settings.Name),
        _ => throw new ArgumentException("Select a supported analysis step type.")
    };

    private static void ConfigureStep(Step step, AnalysisStepSettings settings)
    {
        step.Name = settings.Name;
        if (step.IsPerturbationSupported()) step.Perturbation = settings.Perturbation;
        if (settings.SolverType != null) step.SolverType = Enum.Parse<SolverTypeEnum>(settings.SolverType);
        if (settings.OutputFrequency != null) step.OutputFrequency = settings.OutputFrequency.Value;
        switch (step)
        {
            case HeatTransferStep heat:
                heat.SteadyState = settings.SteadyState;
                heat.Deltmx = settings.Deltmx ?? double.PositiveInfinity;
                heat.Nlgeom = step is UncoupledTempDispStep && settings.Nlgeom;
                ConfigureTimeIncrementation(heat, settings);
                break;
            case StaticStep staticStep:
                staticStep.Nlgeom = settings.Nlgeom;
                ConfigureTimeIncrementation(staticStep, settings);
                break;
            case FrequencyStep freq:
                freq.NumOfFrequencies = settings.NumOfFrequencies;
                freq.LowerFrequency = double.NaN;
                freq.UpperFrequency = double.NaN;
                if (settings.LowerFrequency.HasValue) freq.LowerFrequency = settings.LowerFrequency.Value;
                if (settings.UpperFrequency.HasValue) freq.UpperFrequency = settings.UpperFrequency.Value;
                freq.Storage = settings.Storage;
                break;
            case BuckleStep buckle:
                buckle.NumOfBucklingFactors = settings.NumOfBucklingFactors;
                buckle.Accuracy = settings.Accuracy;
                break;
        }
    }

    private static void ConfigureTimeIncrementation(StaticStep step, AnalysisStepSettings settings)
    {
        step.IncrementationType = settings.IncrementationType;
        step.Direct = settings.IncrementationType == IncrementationTypeEnum.Direct;
        step.MaxIncrements = settings.MaxIncrements;
        step.TimePeriod = settings.TimePeriod;
        step.MaxTimeIncrement = settings.MaxTimeIncrement;
        step.MinTimeIncrement = settings.MinTimeIncrement;
        step.InitialTimeIncrement = settings.InitialTimeIncrement;
    }

    private static void ValidateStep(AnalysisStepSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ValidateName(settings.Name, "step");
        if (!Enum.IsDefined(settings.Kind)) throw new ArgumentException("Select a supported analysis step type.");
        if (settings.SolverType != null && (!Enum.TryParse<SolverTypeEnum>(settings.SolverType, out var solver) || !Enum.IsDefined(solver)))
            throw new ArgumentException("Select a valid CalculiX solver type.");
        if (settings.OutputFrequency is int freq && freq != int.MinValue && (freq < 0 || freq > 1_000_000))
            throw new ArgumentException("Output frequency must be between 0 and 1,000,000.");
        switch (settings.Kind)
        {
            case AnalysisStepKind.Static:
            case AnalysisStepKind.HeatTransfer:
            case AnalysisStepKind.UncoupledTempDisp:
            case AnalysisStepKind.CoupledTempDisp:
                if (!Enum.IsDefined(settings.IncrementationType) || settings.MaxIncrements is < 1 or > 1_000_000 ||
                    !new[] { settings.TimePeriod, settings.InitialTimeIncrement, settings.MinTimeIncrement, settings.MaxTimeIncrement }
                        .All(v => double.IsFinite(v) && v > 0) ||
                    settings.IncrementationType != IncrementationTypeEnum.Default && settings.InitialTimeIncrement > settings.TimePeriod ||
                    settings.IncrementationType == IncrementationTypeEnum.Automatic && settings.MinTimeIncrement > settings.TimePeriod)
                    throw new ArgumentException("Provide valid positive time period and increment limits.");
                if (settings.Deltmx.HasValue && (!double.IsFinite(settings.Deltmx.Value) || settings.Deltmx.Value <= 0))
                    throw new ArgumentException("Max allowable temperature change per increment (DELTMX) must be positive.");
                break;
            case AnalysisStepKind.Frequency:
                if (settings.NumOfFrequencies is < 1 or > 500)
                    throw new ArgumentException("Number of frequencies must be between 1 and 500.");
                if (settings.LowerFrequency.HasValue && (!double.IsFinite(settings.LowerFrequency.Value) || settings.LowerFrequency.Value < 0))
                    throw new ArgumentException("Lower frequency must be finite and nonnegative.");
                if (settings.UpperFrequency.HasValue && (!double.IsFinite(settings.UpperFrequency.Value) || settings.UpperFrequency.Value <= 0))
                    throw new ArgumentException("Upper frequency must be finite and positive.");
                if (settings.LowerFrequency.HasValue && settings.UpperFrequency.HasValue && settings.LowerFrequency.Value >= settings.UpperFrequency.Value)
                    throw new ArgumentException("Lower frequency must be smaller than upper frequency.");
                break;
            case AnalysisStepKind.Buckle:
                if (settings.NumOfBucklingFactors is < 1 or > 100)
                    throw new ArgumentException("Number of buckling factors must be between 1 and 100.");
                if (!double.IsFinite(settings.Accuracy) || settings.Accuracy <= 0)
                    throw new ArgumentException("Buckling accuracy must be positive and finite.");
                break;
        }
    }

    private static void ValidateStepSequence(ReopenedStaticProject project)
    {
        bool nonlinear = false;
        foreach (var step in project.Model.StepCollection.StepsList.OfType<StaticStep>().Where(s => s.Active && s.GetType() != typeof(HeatTransferStep)))
        {
            if (nonlinear && !step.Nlgeom)
                throw new NotSupportedException("Turning NLGEOM off after an active nonlinear step cannot be exported faithfully; keep later active mechanical steps nonlinear.");
            nonlinear |= step.Nlgeom;
        }
    }

    private static ReopenedStaticProject Editable(string path)
    {
        var project = StaticProjectArchive.Open(path);
        if (project.Model.CalculixUserKeywords?.Count > 0)
            throw new NotSupportedException("Analysis definition edits with positional CalculiX user keywords require remapping and are not supported yet.");
        return project;
    }

    private static Step FindStep(ReopenedStaticProject project, string name) =>
        project.Model.StepCollection.StepsList.SingleOrDefault(s => s.Name == name)
        ?? throw new ArgumentException("Select an existing analysis step.");

    private static void UniqueStep(ReopenedStaticProject project, string name, Step? except = null)
    {
        if (except == null && project.Model.StepCollection.StepsList.Count >= 1000)
            throw new NotSupportedException("At most 1,000 analysis steps are supported.");
        if (project.Model.StepCollection.StepsList.Any(s => !ReferenceEquals(s, except) && s.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("Step names must be unique, ignoring case.");
    }

    private static void ValidateName(string name, string kind)
    {
        if (string.IsNullOrWhiteSpace(name) || name != name.Trim() || name.Length > 128 ||
            name.Any(char.IsControl) || !NamedClass.CheckName(name, null))
            throw new ArgumentException($"Enter a valid {kind} name (1–128 characters, no surrounding spaces).");
    }

    private static void ValidateFinite(double value, string label)
    {
        if (!double.IsFinite(value)) throw new ArgumentOutOfRangeException(label, $"{label} must be finite.");
    }

    private static RegionTypeEnum ParseNodeRegionType(string regionType) =>
        regionType.Equals("SurfaceName", StringComparison.OrdinalIgnoreCase)
            ? RegionTypeEnum.SurfaceName
            : RegionTypeEnum.NodeSetName;

    private static void ValidateNodeRegion(FeMesh mesh, RegionTypeEnum regionType, string region)
    {
        bool ok = regionType switch
        {
            RegionTypeEnum.NodeSetName => mesh.NodeSets.TryGetValue(region, out var ns) && ns.Labels.Length > 0,
            RegionTypeEnum.SurfaceName => mesh.Surfaces.TryGetValue(region, out var surf) &&
                surf.NodeSetName != null && mesh.NodeSets.TryGetValue(surf.NodeSetName, out var sns) && sns.Labels.Length > 0,
            _ => false
        };
        if (!ok) throw new ArgumentException("Choose a nonempty node set or nodal surface.");
    }

    private static void ValidateElementSurface(FeMesh mesh, string surfaceName)
    {
        if (!mesh.Surfaces.TryGetValue(surfaceName, out var surface) || surface.Type != FeSurfaceType.Element ||
            surface.ElementFaces is not { Count: > 0 } ||
            !surface.ElementFaces.Values.All(setName => mesh.ElementSets.TryGetValue(setName, out var es) && es.Labels.Length > 0))
            throw new ArgumentException("Choose a valid nonempty element surface.");
    }

    private static string ResolveAmplitude(FeModel model, string? amplitude)
    {
        if (string.IsNullOrWhiteSpace(amplitude) || amplitude.Equals(Amplitude.DefaultAmplitudeName, StringComparison.OrdinalIgnoreCase))
            return Amplitude.DefaultAmplitudeName;
        var found = model.Amplitudes.Values.SingleOrDefault(a => a.Name.Equals(amplitude, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"Amplitude '{amplitude}' does not exist.");
        return found.Name;
    }
}
