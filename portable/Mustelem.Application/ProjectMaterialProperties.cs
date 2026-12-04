using CaeGlobals;
using CaeModel;
using Mustelem.Persistence;

namespace Mustelem.Application;

public sealed record ThermalExpansionData(double ZeroTemperature, double[][] Rows);

public sealed record MaterialFullSummary(
    string Name,
    bool Active,
    bool TemperatureDependent,
    double[][] Elastic,
    double[][] Density,
    double[][] ThermalConductivity,
    double[][] SpecificHeat,
    ThermalExpansionData? ThermalExpansion,
    string? PlasticHardening,
    double[][] Plastic);

public sealed record MaterialPropertyBundle(
    bool TemperatureDependent,
    double[][] Elastic,
    double[][]? Density = null,
    double[][]? ThermalConductivity = null,
    double[][]? SpecificHeat = null,
    ThermalExpansionData? ThermalExpansion = null,
    PlasticHardening? PlasticHardening = null,
    double[][]? Plastic = null);

public sealed record ModelPhysicalConstants(
    double? AbsoluteZero,
    double? StefanBoltzmann,
    double? NewtonGravity,
    string UnitSystem);

/// <summary>M08-T01: Full material property tables (thermal + temperature-dependent) and model physical constants.</summary>
public static class ProjectMaterialProperties
{
    private const int MaxTableRows = 1000;

    public static MaterialFullSummary[] ListAll(string path) => ListAll(StaticProjectArchive.Open(path).Model);

    public static MaterialFullSummary[] ListAll(FeModel model) => model.Materials.Values.Select(material =>
    {
        double[][] Table(EquationContainer[][]? rows) => rows == null
            ? []
            : rows.Select(r => r.Select(c => c.Value).ToArray()).ToArray();
        var elastic = material.Properties.OfType<Elastic>().SingleOrDefault();
        var density = material.Properties.OfType<Density>().SingleOrDefault();
        var conductivity = material.Properties.OfType<ThermalConductivity>().SingleOrDefault();
        var specificHeat = material.Properties.OfType<SpecificHeat>().SingleOrDefault();
        var expansion = material.Properties.OfType<ThermalExpansion>().SingleOrDefault();
        var plastic = material.Properties.OfType<Plastic>().SingleOrDefault();
        return new MaterialFullSummary(
            material.Name,
            material.Active,
            material.TemperatureDependent,
            Table(elastic?.YoungsPoissonsTemp),
            Table(density?.DensityTemp),
            Table(conductivity?.ThermalConductivityTemp),
            Table(specificHeat?.SpecificHeatTemp),
            expansion == null ? null : new ThermalExpansionData(expansion.ZeroTemperature.Value, Table(expansion.ThermalExpansionTemp)),
            plastic?.Hardening.ToString(),
            Table(plastic?.StressStrainTemp));
    }).ToArray();

    public static ModelPhysicalConstants ReadModelProperties(string path) =>
        ReadModelProperties(StaticProjectArchive.Open(path).Model);

    public static ModelPhysicalConstants ReadModelProperties(FeModel model) => new(
        double.IsFinite(model.Properties.AbsoluteZero) ? model.Properties.AbsoluteZero : null,
        double.IsFinite(model.Properties.StefanBoltzmann) ? model.Properties.StefanBoltzmann : null,
        double.IsFinite(model.Properties.NewtonGravity) ? model.Properties.NewtonGravity : null,
        model.UnitSystem.UnitSystemType.ToString());

    public static void SaveModelPropertiesCopy(string source, string destination,
        double? absoluteZero, double? stefanBoltzmann, double? newtonGravity)
    {
        if (absoluteZero.HasValue && !double.IsFinite(absoluteZero.Value))
            throw new ArgumentOutOfRangeException(nameof(absoluteZero), "Absolute zero must be finite.");
        if (stefanBoltzmann.HasValue && (!double.IsFinite(stefanBoltzmann.Value) || stefanBoltzmann.Value <= 0))
            throw new ArgumentOutOfRangeException(nameof(stefanBoltzmann), "Stefan-Boltzmann constant must be positive and finite.");
        if (newtonGravity.HasValue && (!double.IsFinite(newtonGravity.Value) || newtonGravity.Value <= 0))
            throw new ArgumentOutOfRangeException(nameof(newtonGravity), "Newton gravity constant must be positive and finite.");
        var project = StaticProjectArchive.Open(source);
        project.Model.Properties.AbsoluteZero = absoluteZero ?? double.PositiveInfinity;
        project.Model.Properties.StefanBoltzmann = stefanBoltzmann ?? double.PositiveInfinity;
        project.Model.Properties.NewtonGravity = newtonGravity ?? double.PositiveInfinity;
        ProjectEdits.SaveNew(destination, project);
    }

    public static void SavePropertiesCopy(string source, string destination, string materialName, MaterialPropertyBundle bundle)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        var elasticRows = ValidateElasticTable(bundle.Elastic, bundle.TemperatureDependent);
        var densityRows = ValidatePositiveValueTable(bundle.Density, bundle.TemperatureDependent, "Density");
        var conductivityRows = ValidatePositiveValueTable(bundle.ThermalConductivity, bundle.TemperatureDependent, "Thermal conductivity");
        var specificHeatRows = ValidatePositiveValueTable(bundle.SpecificHeat, bundle.TemperatureDependent, "Specific heat");
        ThermalExpansion? expansion = ValidateExpansion(bundle.ThermalExpansion, bundle.TemperatureDependent);
        Plastic? plastic = ValidatePlastic(bundle.PlasticHardening, bundle.Plastic, bundle.TemperatureDependent);

        var project = StaticProjectArchive.Open(source);
        if (!project.Model.Materials.TryGetValue(materialName, out var material))
            throw new ArgumentException("Select an existing material.", nameof(materialName));

        material.TemperatureDependent = bundle.TemperatureDependent;
        material.Properties.Clear();
        if (densityRows != null) material.AddProperty(new Density(densityRows));
        material.AddProperty(new Elastic(elasticRows));
        if (plastic != null) material.AddProperty(plastic);
        if (expansion != null) material.AddProperty(expansion);
        if (conductivityRows != null) material.AddProperty(new ThermalConductivity(conductivityRows));
        if (specificHeatRows != null) material.AddProperty(new SpecificHeat(specificHeatRows));

        ProjectEdits.SaveNew(destination, project);
    }

    private static double[][] ValidateElasticTable(double[][]? rows, bool tempDependent)
    {
        if (rows == null || rows.Length is < 1 or > MaxTableRows)
            throw new ArgumentException("Elastic property requires between 1 and 1,000 rows.");
        if (!tempDependent && rows.Length != 1)
            throw new ArgumentException("Enable temperature-dependent properties to store multiple elastic rows.");
        var result = new double[rows.Length][];
        for (int i = 0; i < rows.Length; i++)
        {
            var row = rows[i];
            if (row == null || row.Length is < 2 or > 3 || row.Any(v => !double.IsFinite(v)))
                throw new ArgumentException("Each elastic row must provide finite [E, nu] or [E, nu, T].");
            double e = row[0], nu = row[1], temp = tempDependent ? (row.Length == 3 ? row[2] : 0d) : 0d;
            if (e <= 0 || nu <= -1 || nu >= 0.5)
                throw new ArgumentOutOfRangeException(nameof(rows), "Require E > 0 and -1 < nu < 0.5.");
            if (tempDependent && i > 0 && temp <= result[i - 1][2])
                throw new ArgumentException("Temperature values in elastic table must strictly increase.");
            result[i] = [e, nu, temp];
        }
        return result;
    }

    private static double[][]? ValidatePositiveValueTable(double[][]? rows, bool tempDependent, string label)
    {
        if (rows == null || rows.Length == 0) return null;
        if (rows.Length > MaxTableRows)
            throw new ArgumentException($"{label} supports at most 1,000 rows.");
        if (!tempDependent && rows.Length != 1)
            throw new ArgumentException($"Enable temperature-dependent properties to store multiple {label.ToLowerInvariant()} rows.");
        var result = new double[rows.Length][];
        for (int i = 0; i < rows.Length; i++)
        {
            var row = rows[i];
            if (row == null || row.Length is < 1 or > 2 || row.Any(v => !double.IsFinite(v)))
                throw new ArgumentException($"Each {label.ToLowerInvariant()} row must provide finite [value] or [value, T].");
            double val = row[0], temp = tempDependent ? (row.Length == 2 ? row[1] : 0d) : 0d;
            if (val <= 0)
                throw new ArgumentOutOfRangeException(nameof(rows), $"{label} values must be positive.");
            if (tempDependent && i > 0 && temp <= result[i - 1][1])
                throw new ArgumentException($"Temperature values in {label.ToLowerInvariant()} table must strictly increase.");
            result[i] = [val, temp];
        }
        return result;
    }

    private static ThermalExpansion? ValidateExpansion(ThermalExpansionData? data, bool tempDependent)
    {
        if (data == null || data.Rows == null || data.Rows.Length == 0) return null;
        if (!double.IsFinite(data.ZeroTemperature))
            throw new ArgumentOutOfRangeException(nameof(data), "Thermal expansion zero temperature must be finite.");
        if (data.Rows.Length > MaxTableRows)
            throw new ArgumentException("Thermal expansion supports at most 1,000 rows.");
        if (!tempDependent && data.Rows.Length != 1)
            throw new ArgumentException("Enable temperature-dependent properties to store multiple thermal expansion rows.");
        var result = new double[data.Rows.Length][];
        for (int i = 0; i < data.Rows.Length; i++)
        {
            var row = data.Rows[i];
            if (row == null || row.Length is < 1 or > 2 || row.Any(v => !double.IsFinite(v)))
                throw new ArgumentException("Each thermal expansion row must provide finite [alpha] or [alpha, T].");
            double alpha = row[0], temp = tempDependent ? (row.Length == 2 ? row[1] : 0d) : 0d;
            if (tempDependent && i > 0 && temp <= result[i - 1][1])
                throw new ArgumentException("Temperature values in thermal expansion table must strictly increase.");
            result[i] = [alpha, temp];
        }
        return new ThermalExpansion(result)
        {
            ZeroTemperature = new EquationContainer(typeof(StringTemperatureConverter), data.ZeroTemperature)
        };
    }

    private static Plastic? ValidatePlastic(PlasticHardening? hardening, double[][]? rows, bool tempDependent)
    {
        if (rows == null || rows.Length == 0) return null;
        var mode = hardening ?? PlasticHardening.Isotropic;
        if (!Enum.IsDefined(mode)) throw new ArgumentOutOfRangeException(nameof(hardening));
        if (rows.Length > MaxTableRows) throw new ArgumentException("Plasticity supports at most 1,000 rows.");
        var result = new double[rows.Length][];
        for (int i = 0; i < rows.Length; i++)
        {
            var row = rows[i];
            if (row == null || row.Length is < 2 or > 3 || row.Any(v => !double.IsFinite(v)))
                throw new ArgumentException("Each plasticity row must provide finite [stress, strain] or [stress, strain, T].");
            double stress = row[0], strain = row[1], temp = tempDependent ? (row.Length == 3 ? row[2] : 0d) : 0d;
            if (stress <= 0 || strain < 0)
                throw new ArgumentOutOfRangeException(nameof(rows), "Yield stress must be positive and plastic strain nonnegative.");
            if (i == 0 && strain != 0)
                throw new ArgumentException("The first plastic strain must be zero.");
            if (i > 0)
            {
                double prevTemp = result[i - 1][2];
                if (tempDependent && temp < prevTemp)
                    throw new ArgumentException("Temperature values in plasticity table must be non-decreasing.");
                if (temp == prevTemp && strain <= result[i - 1][1])
                    throw new ArgumentException("Plastic strain must strictly increase within each temperature group.");
                if (temp > prevTemp && strain != 0)
                    throw new ArgumentException("Each new temperature group in plasticity must start at plastic strain 0.");
            }
            result[i] = [stress, strain, temp];
        }
        return new Plastic(result) { Hardening = mode };
    }
}
