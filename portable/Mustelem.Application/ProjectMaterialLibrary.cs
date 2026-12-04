using CaeGlobals;
using CaeModel;
using Mustelem.Persistence;

namespace Mustelem.Application;

public sealed record MaterialLibraryTemplateView(
    string TemplateId,
    string Name,
    string Category,
    string UnitSystem,
    double E,
    double Nu,
    double Density,
    double ThermalConductivity,
    double SpecificHeat,
    double ThermalExpansion,
    double[][] PlasticCurve,
    string Notes);

/// <summary>
/// Built-in unit-aware engineering material library and project unit-system switcher.
/// </summary>
public static class ProjectMaterialLibrary
{
    private sealed record SiSpec(
        string Id,
        string DefaultName,
        string Category,
        double EPa,
        double Nu,
        double DensityKgM3,
        double ConductivityWMK,
        double SpecificHeatJKgK,
        double AlphaPerK,
        double[][] PlasticPa,
        string Notes);

    private static readonly SiSpec[] Catalog =
    [
        new("steel-s235", "Steel_S235", "Carbon Steel", 210e9, 0.30, 7850, 50.0, 460.0, 1.2e-5,
            [[235e6, 0.0], [360e6, 0.15]], "Structural mild steel (EN 10025 S235JR)"),
        new("steel-304", "Steel_AISI_304", "Stainless Steel", 193e9, 0.29, 8000, 16.2, 500.0, 1.72e-5,
            [[215e6, 0.0], [505e6, 0.35]], "Austenitic stainless steel AISI 304"),
        new("alu-6061-t6", "Aluminum_6061_T6", "Aluminum Alloy", 68.9e9, 0.33, 2700, 167.0, 896.0, 2.36e-5,
            [[276e6, 0.0], [310e6, 0.12]], "Aerospace / structural 6061-T6 aluminum"),
        new("alu-7075-t6", "Aluminum_7075_T6", "Aluminum Alloy", 71.7e9, 0.33, 2810, 130.0, 960.0, 2.32e-5,
            [[503e6, 0.0], [572e6, 0.10]], "High-strength 7075-T6 aluminum"),
        new("ti-6al-4v", "Titanium_Ti6Al4V", "Titanium Alloy", 113.8e9, 0.342, 4430, 6.7, 526.0, 8.6e-6,
            [[880e6, 0.0], [950e6, 0.12]], "Ti-6Al-4V Grade 5 aerospace alloy"),
        new("copper-c110", "Copper_C11000", "Copper Alloy", 117e9, 0.34, 8940, 388.0, 385.0, 1.7e-5,
            [[69e6, 0.0], [220e6, 0.25]], "Electrolytic tough pitch copper C11000"),
    ];

    public static UnitSystemType ParseUnitSystem(string? raw)
    {
        string normalized = (raw ?? "").Trim().Replace('-', '_');
        if (Enum.TryParse<UnitSystemType>(normalized, true, out var parsed) && Enum.IsDefined(parsed) && parsed != UnitSystemType.Undefined)
            return parsed;
        throw new ArgumentException($"Unsupported unit system '{raw}'. Choose M_KG_S_C, MM_TON_S_C, M_TON_S_C, IN_LB_S_F, or UNIT_LESS.");
    }

    public static MaterialLibraryTemplateView[] ListLibrary(UnitSystemType unitSystem)
    {
        var (stressScale, densityScale, condScale, cpScale, alphaScale) = ConversionFactors(unitSystem);
        return Catalog.Select(item => new MaterialLibraryTemplateView(
            item.Id,
            item.DefaultName,
            item.Category,
            unitSystem.ToString(),
            Math.Round(item.EPa * stressScale, 6, MidpointRounding.AwayFromZero),
            item.Nu,
            item.DensityKgM3 * densityScale,
            Math.Round(item.ConductivityWMK * condScale, 6, MidpointRounding.AwayFromZero),
            Math.Round(item.SpecificHeatJKgK * cpScale, 6, MidpointRounding.AwayFromZero),
            item.AlphaPerK * alphaScale,
            item.PlasticPa.Select(row => new[] { Math.Round(row[0] * stressScale, 6, MidpointRounding.AwayFromZero), row[1] }).ToArray(),
            item.Notes)).ToArray();
    }

    public static void ApplyTemplateCopy(
        string source,
        string destination,
        string templateId,
        string? materialName,
        bool includePlastic = true,
        bool includeThermal = true)
    {
        var project = StaticProjectArchive.Open(source);
        var model = project.Model;
        var unitType = model.UnitSystem.UnitSystemType == UnitSystemType.Undefined
            ? UnitSystemType.MM_TON_S_C
            : model.UnitSystem.UnitSystemType;

        var entry = ListLibrary(unitType).FirstOrDefault(t =>
            t.TemplateId.Equals(templateId?.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"Unknown material library template '{templateId}'.", nameof(templateId));

        string baseName = string.IsNullOrWhiteSpace(materialName) ? entry.Name : materialName.Trim();
        if (!NamedClass.CheckName(baseName, null))
            throw new ArgumentException("Enter a valid material name.", nameof(materialName));
        string finalName = baseName;
        int suffix = 2;
        while (model.Materials.ContainsKey(finalName))
            finalName = $"{baseName}_{suffix++}";

        var mat = new Material(finalName);
        mat.AddProperty(new Density([new[] { entry.Density, 0.0 }]));
        mat.AddProperty(new Elastic([new[] { entry.E, entry.Nu, 0.0 }]));
        if (includePlastic && entry.PlasticCurve.Length > 0)
        {
            double[][] plasticRows = entry.PlasticCurve.Select(r => new[] { r[0], r[1], 0.0 }).ToArray();
            mat.AddProperty(new Plastic(plasticRows) { Hardening = PlasticHardening.Isotropic });
        }
        if (includeThermal)
        {
            mat.AddProperty(new ThermalConductivity([new[] { entry.ThermalConductivity, 0.0 }]));
            mat.AddProperty(new SpecificHeat([new[] { entry.SpecificHeat, 0.0 }]));
            mat.AddProperty(new ThermalExpansion([new[] { entry.ThermalExpansion, 0.0 }]) { ZeroTemperature = new EquationContainer(typeof(StringTemperatureConverter), 20.0) });
        }

        model.Materials.Add(mat.Name, mat);
        ProjectEdits.SaveNew(destination, project);
    }

    public static string SetUnitSystemCopy(string source, string destination, string unitSystem)
    {
        var parsed = ParseUnitSystem(unitSystem);
        var project = StaticProjectArchive.Open(source);
        project.Model.UnitSystem = new UnitSystem(parsed);
        project.Model.UnitSystem.SetConverterUnits();
        ProjectEdits.SaveNew(destination, project);
        return parsed.ToString();
    }

    private static (double Stress, double Density, double Conductivity, double SpecificHeat, double Alpha) ConversionFactors(UnitSystemType unitSystem)
    {
        return unitSystem switch
        {
            UnitSystemType.MM_TON_S_C or UnitSystemType.UNIT_LESS => (1e-6, 1e-12, 1.0, 1e6, 1.0),
            UnitSystemType.M_TON_S_C => (1e-3, 1e-3, 1e-3, 1.0, 1.0),
            UnitSystemType.IN_LB_S_F => (1.450377377e-4, 9.35518e-8, 0.13039, 1.550003e3 * 5.0 / 9.0, 5.0 / 9.0),
            _ => (1.0, 1.0, 1.0, 1.0, 1.0), // M_KG_S_C
        };
    }
}
