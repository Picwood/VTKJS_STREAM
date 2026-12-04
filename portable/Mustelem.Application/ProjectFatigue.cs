using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using CaeGlobals;
using CaeMesh;
using CaeModel;
using CaeResults;
using FileInOut.Output;
using FileInOut.Output.Calculix;
using Mustelem.Persistence;

namespace Mustelem.Application;

// =========================================================================
// 1. FATIGUE BACKEND VOCABULARY & SETUP MODELS (UPSTREAM PARITY)
// =========================================================================

public static class FatigueBackends
{
    public const string PythonCpu = "Python CPU";
    public const string PythonCuda = "Python CUDA";
    public const string FatlabOctave = "FATLAB (Octave)";
    public const string FatlabMatlab = "FATLAB (MATLAB)";

    public static readonly string[] All = [PythonCpu, PythonCuda, FatlabOctave, FatlabMatlab];

    public static readonly string[] StressModes =
        ["Pnmax", "Sxx", "Syy", "Szz", "Txy", "Txz", "Tyz", "Von Mises", "Signed von Mises", "Tresca", "Principal stress", "P3", "Critical plane"];

    public static readonly string[] CycleCounters =
        ["Reservoir", "Rainflow", "Rainflow half", "Single cycle"];

    public static readonly string[] MeanStressModes =
        ["None", "Linear", "Bilinear", "Soderberg", "Modified Goodman", "Gerber parabola",
         "Smith-Watson-Topper", "60% Compression", "IIW low RS", "IIW medium RS", "FKM"];

    public static readonly string[] MultiaxialCriteria =
        ["Normal stress", "Modified shear", "IIW equivalent", "Findley", "Dang Van"];

    public static readonly string[] ReductionModes =
        ["Full time series", "All turning points", "Race track filter 5%", "Race track filter 10%", "Single cycle DEL"];

    public static string Normalize(string? backend)
    {
        if (string.IsNullOrWhiteSpace(backend)) return PythonCpu;
        string trimmed = backend.Trim();
        if (string.Equals(trimmed, "MATLAB", StringComparison.OrdinalIgnoreCase)) return FatlabMatlab;
        foreach (string candidate in All)
            if (string.Equals(candidate, trimmed, StringComparison.OrdinalIgnoreCase)) return candidate;
        return trimmed;
    }

    public static bool IsFatlab(string? backend)
    {
        string normalized = Normalize(backend);
        return normalized == FatlabOctave || normalized == FatlabMatlab;
    }

    public static string FatlabHost(string? backend)
        => Normalize(backend) == FatlabMatlab ? "matlab" : "octave";

    public static IEnumerable<string> Validate(FatigueSnCurveSetup sn)
    {
        string backend = Normalize(sn.CalculationBackend);
        if (backend == "FATLAB Runtime")
        {
            yield return "The FATLAB Runtime backend is no longer available: Fatlab.exe is an interactive Windows application without a batch entry point. Select FATLAB (Octave) or FATLAB (MATLAB).";
            yield break;
        }
        if (!All.Contains(backend, StringComparer.Ordinal))
        {
            yield return $"Unknown fatigue calculation backend '{backend}'.";
            yield break;
        }
        if (!IsFatlab(backend)) yield break;

        if (string.Equals(sn.FatigueStress, "Critical plane", StringComparison.OrdinalIgnoreCase) &&
            !new[] { "Normal stress", "Modified shear" }.Contains(sn.MultiaxialCriterion ?? "Normal stress", StringComparer.OrdinalIgnoreCase))
        {
            yield return $"FATLAB evaluates critical planes with the Normal stress or Modified shear criterion only; use a Python backend for {sn.MultiaxialCriterion}.";
        }
        if (backend == FatlabOctave && string.Equals(sn.CycleCounter, "Rainflow half", StringComparison.OrdinalIgnoreCase))
        {
            yield return "FATLAB's Rainflow half counter exists only as a Windows MEX binary; select Reservoir, Rainflow or Single cycle for FATLAB (Octave).";
        }
    }
}

public sealed class FatigueSetup
{
    public FatigueModelSetup Model { get; set; } = new();
    public FatigueLoadsSetup Loads { get; set; } = new();
    public FatigueSnCurveSetup SnCurve { get; set; } = FatigueSnCurveSetup.CreateDefault();
    public List<FatigueSnCurveSetup> SnCurves { get; set; } = [];
    public Guid? SourceStressResultSetId { get; set; }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    public static FatigueSetup CreateDefault()
    {
        var setup = new FatigueSetup();
        setup.Loads.LoadCases.Add(new FatigueLoadCaseSetup());
        setup.Loads.Components.Add(new FatigueLoadComponentSetup { Name = "Fx", Unit = "kN" });
        setup.Loads.GeneratedLoads.Add(new FatigueGeneratedLoadSetup { Name = "Fx", Unit = "kN", Waveform = "Sinusoidal", Amplitude = 1, Mean = 0, Frequency = 1, Cycles = 5, SamplesPerSecond = 200, Repetitions = 1000, ResultStep = 1 });
        setup.Model.UnitLoadCases.Add(new FatigueUnitLoadCaseSetup { LoadName = "Fx", LoadValue = 1, ResultStep = 1 });
        setup.Normalize();
        return setup;
    }

    public FatigueSetup DeepCopy() => FromJson(ToJson());

    public void Normalize()
    {
        Model ??= new FatigueModelSetup();
        Loads ??= new FatigueLoadsSetup();
        SnCurve ??= FatigueSnCurveSetup.CreateDefault();
        SnCurves ??= [];
        Model.VisiblePartNames ??= [];
        Model.UnitLoadCases ??= [];
        Model.PartSnCurves ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        Loads.GeneratedLoads ??= [];
        Loads.LoadCases ??= [];
        Loads.Components ??= [];
        if (!double.IsFinite(Loads.DelM) || Loads.DelM <= 0) Loads.DelM = 4.0;
        if (!double.IsFinite(Loads.DelCycles) || Loads.DelCycles <= 0) Loads.DelCycles = 1.0;
        if (string.IsNullOrWhiteSpace(Loads.Reduction)) Loads.Reduction = "Full time series";
        if (string.IsNullOrWhiteSpace(Loads.Format)) Loads.Format = "CSV";

        SnCurve.Normalize();
        foreach (var extra in SnCurves) extra?.Normalize();
        foreach (var unit in Model.UnitLoadCases) unit.Normalize();

        foreach (var group in Model.UnitLoadCases.GroupBy(u => (u.LoadName ?? "").Trim(), StringComparer.OrdinalIgnoreCase))
        {
            string resolvedType =
                group.Any(u => u.IsVariable) ? FatigueUnitLoadCaseSetup.LoadTypeVariable :
                group.Any(u => u.IsNonlinear) ? FatigueUnitLoadCaseSetup.LoadTypeNonlinear :
                group.Any(u => u.IsDirectional) ? FatigueUnitLoadCaseSetup.LoadTypeBilinear :
                FatigueUnitLoadCaseSetup.LoadTypeLinear;
            foreach (var unit in group) unit.LoadType = resolvedType;
        }
    }

    public FatigueSnCurveSetup ResolveSnCurveForPart(string? partName)
    {
        if (!string.IsNullOrWhiteSpace(partName) && Model.PartSnCurves != null)
        {
            foreach (var entry in Model.PartSnCurves)
            {
                if (string.Equals(entry.Key, partName, StringComparison.OrdinalIgnoreCase) &&
                    !string.IsNullOrWhiteSpace(entry.Value))
                {
                    var found = SnCurves.FirstOrDefault(c => c != null && string.Equals(c.Name, entry.Value, StringComparison.OrdinalIgnoreCase));
                    if (found != null) return found;
                    if (string.Equals(SnCurve.Name, entry.Value, StringComparison.OrdinalIgnoreCase)) return SnCurve;
                }
            }
        }
        return SnCurve;
    }

    public static bool SameLoadName(string? first, string? second)
        => string.Equals((first ?? "").Trim(), (second ?? "").Trim(), StringComparison.OrdinalIgnoreCase);

    public List<FatigueUnitLoadCaseSetup> GetUnitLoadCases(string? loadName)
        => Model.UnitLoadCases.Where(u => SameLoadName(u.LoadName, loadName)).ToList();

    public IEnumerable<string> ValidateUnitLoadRelationships()
    {
        foreach (var group in Model.UnitLoadCases.GroupBy(u => (u.LoadName ?? "").Trim(), StringComparer.OrdinalIgnoreCase))
        {
            string name = group.Key.Length > 0 ? group.Key : "(unnamed)";
            int linear = group.Count(u => u.StressFileKind == FatigueUnitLoadCaseSetup.KindStandard);
            int positive = group.Count(u => u.StressFileKind == FatigueUnitLoadCaseSetup.KindPositive);
            int negative = group.Count(u => u.StressFileKind == FatigueUnitLoadCaseSetup.KindNegative);
            int nonlinear = group.Count(u => u.StressFileKind == FatigueUnitLoadCaseSetup.KindNonlinear);
            int variable = group.Count(u => u.IsVariable);
            int total = group.Count();
            if (total != linear + positive + negative + nonlinear + variable)
            {
                yield return $"Unit load '{name}' has an unsupported stress kind. Use standard, positive, negative, nonlinear or variable/brake.";
                continue;
            }
            int activeFamilies = (linear > 0 ? 1 : 0) + ((positive + negative) > 0 ? 1 : 0) +
                                 (nonlinear > 0 ? 1 : 0) + (variable > 0 ? 1 : 0);
            if (activeFamilies > 1)
            {
                yield return $"Unit load '{name}' mixes incompatible stress kinds (linear, positive/negative, nonlinear, variable/brake).";
                continue;
            }
            if (linear > 1)
                yield return $"Unit load '{name}' has more than one linear stress field.";
            else if (positive + negative > 0 && (positive != 1 || negative != 1))
                yield return $"Unit load '{name}' needs exactly one positive and one negative stress field, and no linear field.";
            else if (nonlinear > 0)
            {
                if (nonlinear < 2)
                    yield return $"Nonlinear unit load '{name}' needs at least two stress points at distinct load values.";
                else if (group.Select(u => u.LoadValue).Distinct().Count() != nonlinear)
                    yield return $"Nonlinear unit load '{name}' has duplicate reference load values.";
            }
            else if (variable > 0)
            {
                if (variable < 2)
                    yield return $"Variable/brake unit load '{name}' needs at least two stress points at distinct variable values.";
                else if (group.Select(u => u.VariableValue).Distinct().Count() != variable)
                    yield return $"Variable/brake unit load '{name}' has duplicate variable values.";
                string? varComp = group.Select(u => (u.VariableComponent ?? "").Trim()).FirstOrDefault(v => v.Length > 0);
                if (!string.IsNullOrEmpty(varComp) && Loads.Components.Count > 0 &&
                    !Loads.Components.Any(c => SameLoadName(c.Name, varComp)))
                    yield return $"Variable/brake unit load '{name}' references unknown variable component '{varComp}'.";
            }

            foreach (var unit in group)
            {
                if (unit.StressFileKind == FatigueUnitLoadCaseSetup.KindPositive && !(unit.LoadValue > 0))
                    yield return $"The positive unit load of '{name}' needs a positive reference load value.";
                if (unit.StressFileKind == FatigueUnitLoadCaseSetup.KindNegative && !(unit.LoadValue < 0))
                    yield return $"The negative unit load of '{name}' needs a negative (signed) reference load value.";
                if (unit.IsVariable && (!double.IsFinite(unit.VariableValue) || !double.IsFinite(unit.LoadValue) || unit.LoadValue == 0))
                    yield return $"Variable/brake unit load '{name}' needs finite variable values and nonzero reference load values.";
            }
        }
        if (Loads.Components.Count > 0)
        {
            foreach (var unit in Model.UnitLoadCases.Where(u => u.IsDirectional || u.IsNonlinear || u.IsVariable))
                if (!Loads.Components.Any(c => SameLoadName(c.Name, unit.LoadName)))
                    yield return $"Unit load '{unit.LoadName}' does not match a load component name.";
        }
    }

    private static void ValidateSnCurve(FatigueSnCurveSetup? sn, List<string> errors)
    {
        if (sn == null) return;
        string prefix = string.IsNullOrWhiteSpace(sn.Name) ? "SN curve" : $"SN curve '{sn.Name}'";
        if (sn.Ds1 <= 0 || sn.N1 <= 0 || sn.N2 <= 0 || sn.M1 <= 0 || sn.M2 <= 0)
            errors.Add($"{prefix} stress ranges, cycles and slopes must be positive.");
        if (sn.Gf <= 0 || sn.AllowableDamage <= 0 || sn.Dal <= 0 || sn.MaxS <= sn.MinS)
            errors.Add($"{prefix} safety factors and allowable damage must be positive, with the upper stress cut-off above the lower cut-off.");
        if (sn.Ps <= 0 || sn.Ps >= 100 || sn.Std < 0)
            errors.Add($"{prefix} probability of survival must be in (0, 100)% and log(N) standard deviation must be non-negative.");
        double[] nums = [sn.Ds1, sn.N1, sn.N2, sn.M1, sn.M2, sn.Gf, sn.AllowableDamage, sn.Dal, sn.MinS, sn.MaxS, sn.M, sn.Re, sn.Rm, sn.Ps, sn.Std];
        if (nums.Any(v => !double.IsFinite(v)))
            errors.Add($"{prefix} parameters must be finite numbers.");
    }

    public string[] Validate(bool requireModelContext = true)
    {
        Normalize();
        var errors = new List<string>();
        if (requireModelContext && string.IsNullOrWhiteSpace(Model.AnalysisName))
            errors.Add("The fatigue model context is not defined.");
        if (requireModelContext && Model.VisiblePartNames.Count == 0)
            errors.Add("At least one visible result part is required for the fatigue model.");
        if (string.IsNullOrWhiteSpace(Loads.LoadsFileName) && Loads.GeneratedLoads.Count == 0)
            errors.Add("Fatigue loads are not defined (upload a load history CSV or add a generated load).");
        if (Loads.LoadCases.Count == 0)
            errors.Add("At least one fatigue load case is required.");
        if (Loads.Components.Count == 0)
            errors.Add("At least one fatigue load component is required.");
        if (Model.UnitLoadCases.Count == 0)
            errors.Add("At least one unit-load result association is required.");

        ValidateSnCurve(SnCurve, errors);
        foreach (var extra in SnCurves) ValidateSnCurve(extra, errors);

        foreach (var unit in Model.UnitLoadCases)
        {
            bool allowZero = unit.IsNonlinear;
            if (unit.ResultStep <= 0 || !double.IsFinite(unit.LoadValue) || (!allowZero && unit.LoadValue == 0))
                errors.Add("Unit loads need a valid result step and a finite nonzero load value (0 is allowed for nonlinear preload points).");
        }
        errors.AddRange(ValidateUnitLoadRelationships());
        errors.AddRange(FatigueBackends.Validate(SnCurve));

        foreach (var lc in Loads.LoadCases)
            if (!double.IsFinite(lc.Repetitions) || lc.Repetitions <= 0 || lc.ResultStep <= 0)
                errors.Add("Load cases need a positive result step and finite positive repetitions.");
        foreach (var comp in Loads.Components)
            if (string.IsNullOrWhiteSpace(comp.Name) || !double.IsFinite(comp.Scale) || !double.IsFinite(comp.Offset))
                errors.Add("Load components need a name and finite scale and offset.");
        foreach (var gen in Loads.GeneratedLoads)
            if (!double.IsFinite(gen.Amplitude) || !double.IsFinite(gen.Mean) || !double.IsFinite(gen.Frequency) ||
                !double.IsFinite(gen.Cycles) || !double.IsFinite(gen.SamplesPerSecond) ||
                !double.IsFinite(gen.Repetitions) || !double.IsFinite(gen.Phase) ||
                gen.Frequency <= 0 || gen.Cycles <= 0 || gen.SamplesPerSecond < 2 || gen.Repetitions <= 0)
                errors.Add("Generated loads need finite values, positive frequency/cycles/repetitions, and at least two samples per second.");

        return errors.ToArray();
    }

    public string ToJson()
    {
        Normalize();
        return JsonSerializer.Serialize(this, JsonOptions);
    }

    public static FatigueSetup FromJson(string json)
    {
        var setup = JsonSerializer.Deserialize<FatigueSetup>(json, JsonOptions)
            ?? throw new ArgumentException("Fatigue setup JSON cannot be null.");
        setup.Normalize();
        return setup;
    }
}

public sealed class FatigueModelSetup
{
    public string AnalysisName { get; set; } = "";
    public string InpFileName { get; set; } = "";
    public string FrdFileName { get; set; } = "";
    public int ResultStep { get; set; } = 1;
    public string Materials { get; set; } = "";
    public double EdgeDetectionAngle { get; set; } = 40;
    public bool KeepMaterialInterfaces { get; set; }
    public bool RequireMatchingAnalysisAndResultNames { get; set; } = true;
    public List<string> VisiblePartNames { get; set; } = [];
    public List<FatigueUnitLoadCaseSetup> UnitLoadCases { get; set; } = [];
    public Dictionary<string, string> PartSnCurves { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class FatigueUnitLoadCaseSetup
{
    public const string KindStandard = "standard";
    public const string KindPositive = "positive";
    public const string KindNegative = "negative";
    public const string KindNonlinear = "nonlinear";
    public const string KindVariable = "variable";
    public const string KindBrake = "brake";
    public const string LoadTypeLinear = "Linear";
    public const string LoadTypeBilinear = "Bilinear";
    public const string LoadTypeNonlinear = "Nonlinear";
    public const string LoadTypeVariable = "Variable";

    public string LoadName { get; set; } = "Load 1";
    public string LoadType { get; set; } = LoadTypeLinear;
    public string StressFileKind { get; set; } = KindStandard;
    public double LoadValue { get; set; } = 1;
    public double VariableValue { get; set; }
    public string VariableComponent { get; set; } = "";
    public string FrdFileName { get; set; } = "";
    public int ResultStep { get; set; } = 1;

    [JsonIgnore] public bool IsDirectional => StressFileKind is KindPositive or KindNegative;
    [JsonIgnore] public bool IsNonlinear => StressFileKind == KindNonlinear;
    [JsonIgnore] public bool IsVariable => StressFileKind is KindVariable or KindBrake;

    public void Normalize()
    {
        string kind = (StressFileKind ?? "").Trim().ToLowerInvariant();
        StressFileKind = kind switch
        {
            "" or "linear" => KindStandard,
            "variable/brake" or "variable-dependent" => KindVariable,
            _ => kind
        };
        VariableComponent ??= "";
        LoadName ??= "Load 1";
        FrdFileName ??= "";
    }
}

public sealed class FatigueLoadsSetup
{
    public string Format { get; set; } = "CSV";
    public string LoadsFileName { get; set; } = "";
    public string Reduction { get; set; } = "Full time series";
    public double DelM { get; set; } = 4.0;
    public double DelCycles { get; set; } = 1.0;
    public List<FatigueLoadCaseSetup> LoadCases { get; set; } = [];
    public List<FatigueLoadComponentSetup> Components { get; set; } = [];
    public List<FatigueGeneratedLoadSetup> GeneratedLoads { get; set; } = [];
}

public sealed class FatigueLoadCaseSetup
{
    public string Name { get; set; } = "Load case 1";
    public double Repetitions { get; set; } = 1;
    public int ResultStep { get; set; } = 1;
}

public sealed class FatigueGeneratedLoadSetup
{
    public string Name { get; set; } = "Fx";
    public string Unit { get; set; } = "kN";
    public string Waveform { get; set; } = "Sinusoidal";
    public double Mean { get; set; }
    public double Amplitude { get; set; } = 1;
    public double Frequency { get; set; } = 1;
    public double Phase { get; set; }
    public double Cycles { get; set; } = 10;
    public double SamplesPerSecond { get; set; } = 200;
    public double Repetitions { get; set; } = 1;
    public int ResultStep { get; set; } = 1;
}

public sealed class FatigueLoadComponentSetup
{
    public string Name { get; set; } = "Load 1";
    public string Unit { get; set; } = "";
    public double Scale { get; set; } = 1;
    public double Offset { get; set; }
    public bool Plot { get; set; } = true;
}

public sealed class FatigueSnCurveSetup
{
    public const double ReferenceSurvivalProbability = 97.7;

    public string Name { get; set; } = "Default";
    public string Comments { get; set; } = "";
    public double Ds1 { get; set; } = 100;
    public double N1 { get; set; } = 2e6;
    public double N2 { get; set; } = 1e7;
    public double M1 { get; set; } = 3;
    public double M2 { get; set; } = 5;
    public double Gf { get; set; } = 1.35;
    public double AllowableDamage { get; set; } = 1;
    public double MinS { get; set; }
    public double MaxS { get; set; } = 10000;
    public string MeanMode { get; set; } = "None";
    public double M { get; set; } = 0.20;
    public double Re { get; set; } = 235;
    public double Rm { get; set; } = 370;
    public bool ObserveYieldLines { get; set; }
    public bool ExtrapolateInCompression { get; set; }
    public double Dal { get; set; } = 1.0;
    public double Ps { get; set; } = ReferenceSurvivalProbability;
    public double Std { get; set; } = 0.2;
    public string CalculationBackend { get; set; } = FatigueBackends.PythonCpu;
    public string FatigueStress { get; set; } = "Pnmax";
    public string CycleCounter { get; set; } = "Reservoir";
    public string MultiaxialCriterion { get; set; } = "Normal stress";
    public int NormalSearchPlanes { get; set; } = 36;
    public int InclinedSearchPlanes { get; set; } = 1;
    public double MultiaxialK1 { get; set; } = 0.3;
    public double MultiaxialK2 { get; set; } = 1;

    public static double InverseNormalCdf(double p)
    {
        if (p <= 0 || p >= 1) throw new ArgumentOutOfRangeException(nameof(p));
        const double a1 = -3.969683028665376e+01, a2 = 2.209460984245205e+02, a3 = -2.759285104469687e+02;
        const double a4 = 1.383577518672690e+02, a5 = -3.066479806614716e+01, a6 = 2.506628277459239e+00;
        const double b1 = -5.447609879822406e+01, b2 = 1.615858368580409e+02, b3 = -1.556989798598866e+02;
        const double b4 = 6.680131188771972e+01, b5 = -1.328068155288572e+01;
        const double c1 = -7.784894002430293e-03, c2 = -3.223964580411365e-01, c3 = -2.400758277161838e+00;
        const double c4 = -2.549732539343734e+00, c5 = 4.374664141464968e+00, c6 = 2.938163982698783e+00;
        const double d1 = 7.784695709041462e-03, d2 = 3.224671290700398e-01, d3 = 2.445134137142996e+00;
        const double d4 = 3.754408661907416e+00;
        const double pLow = 0.02425, pHigh = 1.0 - pLow;
        double q, r;
        if (p < pLow)
        {
            q = Math.Sqrt(-2.0 * Math.Log(p));
            return (((((c1 * q + c2) * q + c3) * q + c4) * q + c5) * q + c6) /
                   ((((d1 * q + d2) * q + d3) * q + d4) * q + 1.0);
        }
        if (p <= pHigh)
        {
            q = p - 0.5;
            r = q * q;
            return (((((a1 * r + a2) * r + a3) * r + a4) * r + a5) * r + a6) * q /
                   (((((b1 * r + b2) * r + b3) * r + b4) * r + b5) * r + 1.0);
        }
        q = Math.Sqrt(-2.0 * Math.Log(1.0 - p));
        return -(((((c1 * q + c2) * q + c3) * q + c4) * q + c5) * q + c6) /
                ((((d1 * q + d2) * q + d3) * q + d4) * q + 1.0);
    }

    public static double SurvivalShiftFactor(double m1, double ps, double std)
    {
        if (std <= 0 || ps <= 0 || ps >= 100 || m1 <= 0 || Math.Abs(ps - ReferenceSurvivalProbability) < 1e-9)
            return 1.0;
        double z = InverseNormalCdf(ps / 100.0);
        double zRef = InverseNormalCdf(ReferenceSurvivalProbability / 100.0);
        return Math.Pow(10.0, -(z - zRef) * std / m1);
    }

    public double EffectiveDs1() => Ds1 * SurvivalShiftFactor(M1, Ps, Std);

    public double EffectiveDs2()
        => EffectiveDs1() / Math.Max(Gf, 1e-12) * Math.Pow(Math.Max(N1, 1e-12) / Math.Max(N2, 1e-12), 1.0 / Math.Max(M1, 1e-12));

    public void Normalize()
    {
        if (string.IsNullOrWhiteSpace(Name)) Name = "Default";
        Comments ??= "";
        if (string.IsNullOrWhiteSpace(MeanMode)) MeanMode = "None";
        if (Ps <= 0 || Ps >= 100 || !double.IsFinite(Ps)) Ps = ReferenceSurvivalProbability;
        if (Std < 0 || !double.IsFinite(Std)) Std = 0.2;
        if (Dal <= 0 && AllowableDamage > 0) Dal = AllowableDamage;
        if (AllowableDamage <= 0 && Dal > 0) AllowableDamage = Dal;
        if (AllowableDamage <= 0) AllowableDamage = 1.0;
        if (Dal <= 0) Dal = AllowableDamage;
        CalculationBackend = FatigueBackends.Normalize(CalculationBackend);
        if (string.IsNullOrWhiteSpace(FatigueStress)) FatigueStress = "Pnmax";
        if (string.IsNullOrWhiteSpace(CycleCounter)) CycleCounter = "Reservoir";
        if (string.IsNullOrWhiteSpace(MultiaxialCriterion)) MultiaxialCriterion = "Normal stress";
        if (NormalSearchPlanes <= 0) NormalSearchPlanes = 36;
        if (InclinedSearchPlanes <= 0) InclinedSearchPlanes = 1;
        if (MultiaxialK1 <= 0) MultiaxialK1 = 0.3;
        if (MultiaxialK2 <= 0) MultiaxialK2 = 1;
    }

    public static FatigueSnCurveSetup CreateDefault()
    {
        var sn = new FatigueSnCurveSetup();
        sn.Normalize();
        return sn;
    }

    public FatigueSnCurveSetup CloneCurveParameters()
    {
        return new FatigueSnCurveSetup
        {
            Name = Name,
            Comments = Comments,
            Ds1 = Ds1,
            N1 = N1,
            N2 = N2,
            M1 = M1,
            M2 = M2,
            Gf = Gf,
            AllowableDamage = AllowableDamage,
            MinS = MinS,
            MaxS = MaxS,
            MeanMode = MeanMode,
            M = M,
            Re = Re,
            Rm = Rm,
            ObserveYieldLines = ObserveYieldLines,
            ExtrapolateInCompression = ExtrapolateInCompression,
            Dal = AllowableDamage > 0 ? AllowableDamage : Dal,
            Ps = Ps,
            Std = Std,
            CalculationBackend = CalculationBackend,
            FatigueStress = FatigueStress,
            CycleCounter = CycleCounter,
            MultiaxialCriterion = MultiaxialCriterion,
            NormalSearchPlanes = NormalSearchPlanes,
            InclinedSearchPlanes = InclinedSearchPlanes,
            MultiaxialK1 = MultiaxialK1,
            MultiaxialK2 = MultiaxialK2,
        };
    }
}

// =========================================================================
// 2. LOAD SIGNAL REDUCTION, CSV PARSING & RADIX-2 FFT TOOLS
// =========================================================================

public sealed record ParsedLoadHistory(
    double Repetitions,
    string[] ComponentNames,
    string[] Units,
    double[] Time,
    double[][] Columns);

public sealed record FatigueLoadPreviewResult(
    string ComponentName,
    int OriginalSamples,
    int ReducedSamples,
    double Repetitions,
    double MinValue,
    double MaxValue,
    double[] Time,
    double[] Values,
    double[] ReducedTime,
    double[] ReducedValues,
    double[] FftFrequencies,
    double[] FftAmplitudes);

public static class FatigueLoadSignalTools
{
    public static bool IsReductionActive(string? reduction)
    {
        if (string.IsNullOrWhiteSpace(reduction)) return false;
        string text = reduction.Trim().ToLowerInvariant();
        return text != "full" && text != "full time series";
    }

    public static double EvaluateGeneratedLoad(FatigueGeneratedLoadSetup load, double time)
    {
        double phaseCycles = load.Phase / 360.0;
        double phaseRadians = load.Phase * Math.PI / 180.0;
        double baseValue;
        if (string.Equals(load.Waveform, "Triangular", StringComparison.OrdinalIgnoreCase))
        {
            double x = load.Frequency * time + phaseCycles;
            baseValue = 2.0 * Math.Abs(2.0 * (x - Math.Floor(x + 0.5))) - 1.0;
        }
        else if (string.Equals(load.Waveform, "Square", StringComparison.OrdinalIgnoreCase))
        {
            baseValue = Math.Sin(2.0 * Math.PI * load.Frequency * time + phaseRadians) >= 0 ? 1.0 : -1.0;
        }
        else
        {
            baseValue = Math.Sin(2.0 * Math.PI * load.Frequency * time + phaseRadians);
        }
        return load.Mean + load.Amplitude * baseValue;
    }

    public static ParsedLoadHistory ParseLoadHistoryCsv(string rawText)
    {
        if (string.IsNullOrWhiteSpace(rawText))
            throw new ArgumentException("Load history file is empty.");

        var lines = rawText.Replace("\r\n", "\n").Replace('\r', '\n')
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Trim())
            .Where(l => l.Length > 0 && !l.StartsWith('#'))
            .ToArray();
        if (lines.Length == 0) throw new ArgumentException("Load history file contains no data rows.");

        static string[] SplitRow(string line)
        {
            if (line.Contains(';')) return line.Split(';').Select(s => s.Trim().Trim('"')).ToArray();
            if (line.Contains(',')) return line.Split(',').Select(s => s.Trim().Trim('"')).ToArray();
            return Regex.Split(line.Trim(), @"\s+").Select(s => s.Trim().Trim('"')).ToArray();
        }

        static bool TryParseNumericRow(string[] cells, out double[] values)
        {
            values = new double[cells.Length];
            if (cells.Length < 2) return false;
            for (int i = 0; i < cells.Length; i++)
            {
                if (!double.TryParse(cells[i], NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
                    return false;
                values[i] = v;
            }
            return true;
        }

        double repetitions = 1.0;
        int idx = 0;
        string[] firstCells = SplitRow(lines[0]);
        if (firstCells.Length >= 2 && firstCells[0].Equals("n", StringComparison.OrdinalIgnoreCase))
        {
            if (!double.TryParse(firstCells[1], NumberStyles.Float, CultureInfo.InvariantCulture, out repetitions) ||
                !double.IsFinite(repetitions) || repetitions <= 0)
                throw new ArgumentException("Invalid repetitions row ('n,<positive number>').");
            idx++;
        }

        string[]? headerNames = null;
        string[]? units = null;
        var numericRows = new List<double[]>();

        for (; idx < lines.Length; idx++)
        {
            string[] cells = SplitRow(lines[idx]);
            if (TryParseNumericRow(cells, out double[] parsed))
            {
                if (parsed.Any(v => !double.IsFinite(v)))
                    throw new ArgumentException("Load history contains NaN or infinite values.");
                numericRows.Add(parsed);
            }
            else if (numericRows.Count == 0)
            {
                if (headerNames == null) headerNames = cells.Skip(1).ToArray();
                else if (units == null) units = cells.Skip(1).ToArray();
                else throw new ArgumentException($"Unexpected non-numeric header line {idx + 1} in load history.");
            }
            else
            {
                throw new ArgumentException($"Non-numeric value encountered on row {idx + 1} of load history.");
            }
        }

        if (numericRows.Count < 2)
            throw new ArgumentException("Loads need at least two finite numeric samples.");
        int colCount = numericRows[0].Length;
        if (colCount < 2 || numericRows.Any(r => r.Length != colCount))
            throw new ArgumentException("All load rows must contain the same number of columns (Time + >=1 component).");

        double[] time = new double[numericRows.Count];
        for (int r = 0; r < numericRows.Count; r++)
        {
            time[r] = numericRows[r][0];
            if (r > 0 && time[r] < time[r - 1])
                throw new ArgumentException("Load history times must be nondecreasing.");
        }

        int nComp = colCount - 1;
        string[] names = headerNames is { Length: > 0 }
            ? headerNames
            : Enumerable.Range(1, nComp).Select(i => $"Load {i}").ToArray();
        if (names.Length != nComp)
            throw new ArgumentException("Load headers and amplitude column count do not match.");

        string[] unitList = units != null && units.Length == nComp
            ? units
            : Enumerable.Repeat("", nComp).ToArray();

        double[][] cols = new double[nComp][];
        for (int c = 0; c < nComp; c++)
        {
            cols[c] = new double[numericRows.Count];
            for (int r = 0; r < numericRows.Count; r++)
                cols[c][r] = numericRows[r][c + 1];
        }
        return new ParsedLoadHistory(repetitions, names, unitList, time, cols);
    }

    public static int[] TurningPointIndices(double[] values)
    {
        if (values == null || values.Length == 0) return [];
        int n = values.Length;
        if (n <= 2) return Enumerable.Range(0, n).ToArray();
        var idx = new List<int> { 0 };
        for (int i = 1; i < n - 1; i++)
        {
            if ((values[i] > values[i - 1] && values[i] > values[i + 1]) ||
                (values[i] < values[i - 1] && values[i] < values[i + 1]))
                idx.Add(i);
        }
        idx.Add(n - 1);
        return idx.ToArray();
    }

    public static int[] RaceTrackFilterIndices(double[] values, double threshold)
    {
        int[] tp = TurningPointIndices(values);
        if (tp.Length < 3 || threshold <= 0) return tp;
        double[] peaks = new double[tp.Length];
        for (int i = 0; i < tp.Length; i++) peaks[i] = values[tp[i]];
        int numPeaks = peaks.Length;
        int i1 = 0, i2 = 1, ind = 1;
        var kept = new List<int>();
        while (ind < numPeaks - 1)
        {
            ind++;
            double diff12 = Math.Abs(peaks[i1] - peaks[i2]);
            double diff23 = Math.Abs(peaks[i2] - peaks[ind]);
            double diff31 = Math.Abs(peaks[ind] - peaks[i1]);
            if (diff12 < threshold)
            {
                if (diff23 >= diff12 && diff23 >= diff31)
                {
                    i1 = i2; i2 = ind;
                    if (diff23 >= threshold) break;
                }
                else if (diff31 >= diff12 && diff31 >= diff23)
                {
                    i2 = ind;
                    if (diff31 >= threshold) break;
                }
            }
            else { ind--; break; }
        }
        while (ind < numPeaks - 1)
        {
            ind++;
            double diff12 = Math.Abs(peaks[i1] - peaks[i2]);
            double diff23 = Math.Abs(peaks[i2] - peaks[ind]);
            if (diff23 >= threshold) { kept.Add(tp[i1]); i1 = i2; i2 = ind; }
            else
            {
                ind++;
                if (ind >= numPeaks) break;
                if (Math.Abs(peaks[i1] - peaks[ind]) > diff12) i2 = ind;
            }
        }
        kept.Add(tp[i1]);
        kept.Add(tp[i2]);
        return kept.Distinct().OrderBy(x => x).ToArray();
    }

    public static double[] ExtractExtrema(double[] values)
    {
        if (values == null || values.Length == 0) return [];
        var compressed = new List<double>(values.Length);
        foreach (double v in values)
            if (compressed.Count == 0 || Math.Abs(v - compressed[^1]) > 1e-12)
                compressed.Add(v);
        if (compressed.Count <= 2) return compressed.ToArray();
        var ext = new List<double> { compressed[0] };
        for (int i = 1; i < compressed.Count - 1; i++)
            if ((compressed[i] - compressed[i - 1]) * (compressed[i + 1] - compressed[i]) < 0)
                ext.Add(compressed[i]);
        ext.Add(compressed[^1]);
        return ext.ToArray();
    }

    public static List<double> CountReservoirRanges(double[] values)
    {
        var ranges = new List<double>();
        double[] ext = ExtractExtrema(values);
        if (ext.Length < 2) return ranges;
        if (ext.Length == 2)
        {
            double r = Math.Abs(ext[1] - ext[0]);
            if (r > 0) ranges.Add(r);
            return ranges;
        }
        int maxIdx = 0;
        for (int i = 1; i < ext.Length; i++)
            if (ext[i] > ext[maxIdx]) maxIdx = i;

        var pts = new List<double>(ext.Length + 1);
        for (int i = maxIdx; i < ext.Length; i++) pts.Add(ext[i]);
        int start = Math.Abs(ext[0] - ext[^1]) <= 1e-12 ? 1 : 0;
        for (int i = start; i <= maxIdx; i++) pts.Add(ext[i]);

        var clean = new List<double>(pts.Count);
        foreach (double p in pts)
            if (clean.Count == 0 || Math.Abs(p - clean[^1]) > 1e-12) clean.Add(p);

        while (clean.Count >= 3)
        {
            int minPos = -1;
            double minVal = double.MaxValue;
            for (int i = 1; i < clean.Count - 1; i++)
            {
                if (clean[i] < clean[i - 1] && clean[i] < clean[i + 1] && clean[i] < minVal)
                {
                    minVal = clean[i];
                    minPos = i;
                }
            }
            if (minPos < 0) break;
            double leftPeak = clean[minPos - 1];
            double rightPeak = clean[minPos + 1];
            double range = Math.Min(leftPeak, rightPeak) - minVal;
            if (range > 0) ranges.Add(range);
            if (leftPeak <= rightPeak && minPos - 1 > 0) { clean.RemoveAt(minPos); clean.RemoveAt(minPos - 1); }
            else if (minPos + 1 < clean.Count - 1) { clean.RemoveAt(minPos + 1); clean.RemoveAt(minPos); }
            else { clean.RemoveAt(minPos); }

            var next = new List<double>(clean.Count);
            foreach (double p in clean)
                if (next.Count == 0 || Math.Abs(p - next[^1]) > 1e-12) next.Add(p);
            if (next.Count >= 3)
            {
                var nextExt = new List<double> { next[0] };
                for (int i = 1; i < next.Count - 1; i++)
                    if ((next[i] - next[i - 1]) * (next[i + 1] - next[i]) < 0) nextExt.Add(next[i]);
                nextExt.Add(next[^1]);
                clean = nextExt;
            }
            else clean = next;
        }
        return ranges;
    }

    public static void ApplyReductionWithTime(double[] time, double[] values, string? reduction, double delM,
                                              double delCycles, out double[] reducedTime, out double[] reducedValues)
    {
        if (time == null || values == null || time.Length == 0 || values.Length == 0)
        {
            reducedTime = [];
            reducedValues = [];
            return;
        }
        int count = Math.Min(time.Length, values.Length);
        if (count <= 2 || !IsReductionActive(reduction))
        {
            reducedTime = time.Take(count).ToArray();
            reducedValues = values.Take(count).ToArray();
            return;
        }
        double[] v = values.Length == count ? values : values.Take(count).ToArray();
        string text = reduction!.Trim().ToLowerInvariant();
        if (text.Contains("turning"))
        {
            int[] idx = TurningPointIndices(v);
            reducedTime = idx.Select(i => time[i]).ToArray();
            reducedValues = idx.Select(i => v[i]).ToArray();
            return;
        }
        if (text.Contains("race"))
        {
            var m = Regex.Match(text, @"(\d+(?:\.\d+)?)");
            double pct = m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed)
                ? parsed / 100.0 : 0.05;
            double ptp = v.Max() - v.Min();
            int[] idx = ptp > 0 ? RaceTrackFilterIndices(v, ptp * pct) : [0, count - 1];
            reducedTime = idx.Select(i => time[i]).ToArray();
            reducedValues = idx.Select(i => v[i]).ToArray();
            return;
        }
        if (text.Contains("del"))
        {
            double mExp = delM > 0 ? delM : 4.0;
            double nEq = delCycles > 0 ? delCycles : 1.0;
            double mean = v.Average();
            double sum = 0;
            foreach (double r in CountReservoirRanges(v))
                if (r > 0) sum += Math.Pow(r, mExp);
            double del = sum > 0 ? Math.Pow(sum / nEq, 1.0 / mExp) : 0.0;
            double t0 = time[0], t1 = time[count - 1];
            reducedTime = [t0, 0.5 * (t0 + t1), t1];
            reducedValues = [mean - 0.5 * del, mean + 0.5 * del, mean - 0.5 * del];
            return;
        }
        reducedTime = time.Take(count).ToArray();
        reducedValues = v;
    }

    public static void ComputeFftSpectrum(double[] time, double[] values, out double[] frequencies, out double[] amplitudes)
    {
        frequencies = [];
        amplitudes = [];
        if (time == null || values == null) return;
        int count = Math.Min(time.Length, values.Length);
        if (count < 4) return;
        double totalTime = time[count - 1] - time[0];
        if (totalTime <= 0) return;
        double fs = (count - 1) / totalTime;
        int n = 1, maxN = Math.Min(count, 4096);
        while ((n << 1) <= maxN) n <<= 1;
        if (n < 4) return;
        double[] real = new double[n];
        double[] imag = new double[n];
        double mean = 0;
        for (int i = 0; i < n; i++) mean += values[i];
        mean /= n;
        for (int i = 0; i < n; i++) real[i] = values[i] - mean;
        Radix2Fft(real, imag);
        int half = n / 2;
        frequencies = new double[half + 1];
        amplitudes = new double[half + 1];
        for (int k = 0; k <= half; k++)
        {
            frequencies[k] = k * fs / n;
            double mag = Math.Sqrt(real[k] * real[k] + imag[k] * imag[k]) / n;
            amplitudes[k] = (k == 0 || k == half) ? mag : 2.0 * mag;
        }
    }

    private static void Radix2Fft(double[] real, double[] imag)
    {
        int n = real.Length, j = 0;
        for (int i = 1; i < n; i++)
        {
            int bit = n >> 1;
            while ((j & bit) != 0) { j ^= bit; bit >>= 1; }
            j ^= bit;
            if (i < j)
            {
                (real[i], real[j]) = (real[j], real[i]);
                (imag[i], imag[j]) = (imag[j], imag[i]);
            }
        }
        for (int len = 2; len <= n; len <<= 1)
        {
            double ang = -2.0 * Math.PI / len;
            double wlenR = Math.Cos(ang), wlenI = Math.Sin(ang);
            int half = len >> 1;
            for (int i = 0; i < n; i += len)
            {
                double wR = 1.0, wI = 0.0;
                for (int k = 0; k < half; k++)
                {
                    int u = i + k, v = u + half;
                    double vr = real[v] * wR - imag[v] * wI;
                    double vi = real[v] * wI + imag[v] * wR;
                    real[v] = real[u] - vr; imag[v] = imag[u] - vi;
                    real[u] += vr; imag[u] += vi;
                    double nextR = wR * wlenR - wI * wlenI;
                    wI = wR * wlenI + wI * wlenR;
                    wR = nextR;
                }
            }
        }
    }

    public static FatigueLoadPreviewResult BuildPreview(
        string componentName,
        double[] time,
        double[] values,
        double repetitions,
        string? reduction,
        double delM,
        double delCycles,
        int maxPlotPoints = 240)
    {
        ApplyReductionWithTime(time, values, reduction, delM, delCycles, out var rt, out var rv);
        ComputeFftSpectrum(time, values, out var freqs, out var amps);
        (double[] dt, double[] dv) = Downsample(time, values, maxPlotPoints);
        (double[] drt, double[] drv) = Downsample(rt, rv, maxPlotPoints);
        (double[] df, double[] da) = Downsample(freqs, amps, 128);
        return new FatigueLoadPreviewResult(
            ComponentName: componentName,
            OriginalSamples: values.Length,
            ReducedSamples: rv.Length,
            Repetitions: repetitions,
            MinValue: values.Length > 0 ? values.Min() : 0,
            MaxValue: values.Length > 0 ? values.Max() : 0,
            Time: dt,
            Values: dv,
            ReducedTime: drt,
            ReducedValues: drv,
            FftFrequencies: df,
            FftAmplitudes: da);
    }

    private static (double[] X, double[] Y) Downsample(double[] x, double[] y, int maxPoints)
    {
        if (x.Length <= maxPoints) return (x, y);
        var ox = new double[maxPoints];
        var oy = new double[maxPoints];
        double step = (double)(x.Length - 1) / (maxPoints - 1);
        for (int i = 0; i < maxPoints; i++)
        {
            int idx = Math.Clamp((int)Math.Round(i * step), 0, x.Length - 1);
            ox[i] = x[idx];
            oy[i] = y[idx];
        }
        return (ox, oy);
    }
}

// =========================================================================
// 3. OWNER-SCOPED DURABLE S-N CURVE DATABASE (6 BUILT-IN PRESETS + CRUD)
// =========================================================================

public sealed class DurableFatigueSnCurveStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    private sealed record SnDatabaseFile(int Version, FatigueSnCurveSetup[] Curves);

    private readonly string _root;
    private readonly object _sync = new();

    public DurableFatigueSnCurveStore(DurableStorageOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();
        _root = Path.Combine(options.StorageRoot, "fatigue");
        DurableArtifactStore.EnsurePrivateDirectory(_root);
    }

    public static List<FatigueSnCurveSetup> CreateBuiltInPresets()
    {
        var presets = new List<FatigueSnCurveSetup> { FatigueSnCurveSetup.CreateDefault() };

        var steelS355 = FatigueSnCurveSetup.CreateDefault();
        steelS355.Name = "Steel S355 (FKM)";
        steelS355.Comments = "Unwelded structural steel S355 baseline (FKM mean stress)";
        steelS355.Ds1 = 210; steelS355.N1 = 2e6; steelS355.N2 = 1e7; steelS355.M1 = 5; steelS355.M2 = 9;
        steelS355.Gf = 1.25; steelS355.MeanMode = "FKM"; steelS355.M = 0.30; steelS355.Re = 355; steelS355.Rm = 510;
        steelS355.ObserveYieldLines = true;
        presets.Add(steelS355);

        var steelWeld = FatigueSnCurveSetup.CreateDefault();
        steelWeld.Name = "Steel Weld FAT90 (IIW)";
        steelWeld.Comments = "IIW welded steel detail class FAT90";
        steelWeld.Ds1 = 90; steelWeld.N1 = 2e6; steelWeld.N2 = 1e7; steelWeld.M1 = 3; steelWeld.M2 = 5;
        steelWeld.Gf = 1.25; steelWeld.MeanMode = "IIW medium RS"; steelWeld.M = 0.20; steelWeld.Re = 355; steelWeld.Rm = 510;
        presets.Add(steelWeld);

        var alu6061 = FatigueSnCurveSetup.CreateDefault();
        alu6061.Name = "Aluminum 6061-T6";
        alu6061.Comments = "Wrought aluminum 6061-T6 baseline (Modified Goodman)";
        alu6061.Ds1 = 96; alu6061.N1 = 2e6; alu6061.N2 = 1e7; alu6061.M1 = 5; alu6061.M2 = 9;
        alu6061.Gf = 1.25; alu6061.MeanMode = "Modified Goodman"; alu6061.M = 0.35; alu6061.Re = 276; alu6061.Rm = 310;
        alu6061.ObserveYieldLines = true;
        presets.Add(alu6061);

        var alu7075 = FatigueSnCurveSetup.CreateDefault();
        alu7075.Name = "Aluminum 7075-T6";
        alu7075.Comments = "High-strength aluminum 7075-T6 baseline (Modified Goodman)";
        alu7075.Ds1 = 159; alu7075.N1 = 2e6; alu7075.N2 = 1e7; alu7075.M1 = 6; alu7075.M2 = 10;
        alu7075.Gf = 1.25; alu7075.MeanMode = "Modified Goodman"; alu7075.M = 0.35; alu7075.Re = 503; alu7075.Rm = 572;
        alu7075.ObserveYieldLines = true;
        presets.Add(alu7075);

        var magAz91 = FatigueSnCurveSetup.CreateDefault();
        magAz91.Name = "Magnesium AZ91D";
        magAz91.Comments = "Die-cast magnesium AZ91D baseline (FKM)";
        magAz91.Ds1 = 75; magAz91.N1 = 2e6; magAz91.N2 = 1e7; magAz91.M1 = 5; magAz91.M2 = 9;
        magAz91.Gf = 1.35; magAz91.MeanMode = "FKM"; magAz91.M = 0.30; magAz91.Re = 160; magAz91.Rm = 240;
        magAz91.ObserveYieldLines = true;
        presets.Add(magAz91);

        return presets;
    }

    public FatigueSnCurveSetup[] List(Guid ownerId)
    {
        lock (_sync)
        {
            var entries = CreateBuiltInPresets();
            string path = OwnerPath(ownerId);
            if (File.Exists(path))
            {
                var file = JsonSerializer.Deserialize<SnDatabaseFile>(File.ReadAllText(path), JsonOptions);
                if (file?.Curves != null)
                {
                    foreach (var curve in file.Curves)
                    {
                        if (curve == null || string.IsNullOrWhiteSpace(curve.Name)) continue;
                        curve.Normalize();
                        int idx = entries.FindIndex(c => string.Equals(c.Name, curve.Name, StringComparison.OrdinalIgnoreCase));
                        if (idx >= 0) entries[idx] = curve;
                        else entries.Add(curve);
                    }
                }
            }
            return entries.ToArray();
        }
    }

    public FatigueSnCurveSetup[] Upsert(Guid ownerId, FatigueSnCurveSetup curve)
    {
        ArgumentNullException.ThrowIfNull(curve);
        if (string.IsNullOrWhiteSpace(curve.Name))
            throw new ArgumentException("SN curve name cannot be empty.");
        curve.Normalize();
        if (curve.Ds1 <= 0 || curve.N1 <= 0 || curve.N2 <= 0 || curve.M1 <= 0 || curve.M2 <= 0 || curve.Gf <= 0)
            throw new ArgumentException("SN curve stress ranges, cycles, slopes and safety factor must be positive.");

        lock (_sync)
        {
            var custom = LoadCustomLocked(ownerId);
            var copy = curve.CloneCurveParameters();
            int idx = custom.FindIndex(c => string.Equals(c.Name, copy.Name, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0) custom[idx] = copy;
            else custom.Add(copy);
            SaveCustomLocked(ownerId, custom);
            return List(ownerId);
        }
    }

    public FatigueSnCurveSetup[] Delete(Guid ownerId, string name)
    {
        string clean = (name ?? "").Trim();
        if (string.Equals(clean, "Default", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("The Default SN curve cannot be deleted.");
        lock (_sync)
        {
            var custom = LoadCustomLocked(ownerId);
            int removed = custom.RemoveAll(c => string.Equals(c.Name, clean, StringComparison.OrdinalIgnoreCase));
            if (removed == 0)
                throw new KeyNotFoundException($"Custom SN curve '{clean}' was not found.");
            SaveCustomLocked(ownerId, custom);
            return List(ownerId);
        }
    }

    private string OwnerPath(Guid ownerId)
    {
        string dir = Path.Combine(_root, ownerId.ToString("N"));
        DurableArtifactStore.EnsurePrivateDirectory(dir);
        return Path.Combine(dir, "sn-curves.json");
    }

    private List<FatigueSnCurveSetup> LoadCustomLocked(Guid ownerId)
    {
        string path = OwnerPath(ownerId);
        if (!File.Exists(path)) return [];
        var file = JsonSerializer.Deserialize<SnDatabaseFile>(File.ReadAllText(path), JsonOptions);
        return (file?.Curves ?? []).ToList();
    }

    private void SaveCustomLocked(Guid ownerId, List<FatigueSnCurveSetup> list)
        => DurableArtifactStore.WriteJsonAtomically(OwnerPath(ownerId), new SnDatabaseFile(1, list.ToArray()), JsonOptions);
}

// =========================================================================
// 4. RELOCATABLE PORTABLE FATIGUE PACKAGE EXPORTER & MESH VALIDATOR
// =========================================================================

public sealed record FatiguePackageExportResult(
    string PackageDirectory,
    string HandoffFileName,
    string PackageManifestFileName,
    string RunScriptFileName,
    int[] ExportedSteps);

public static class ProjectFatigueExporter
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    public static string? ResolveBundledRunnerDirectory(string? configuredPath = null)
    {
        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            string full = Path.GetFullPath(configuredPath.Trim());
            candidates.Add(File.Exists(full) ? Path.GetDirectoryName(full)! : full);
        }
        candidates.Add(Path.Combine(AppContext.BaseDirectory, "ExternalTools", "Fatigue"));
        // Walk up from AppContext.BaseDirectory or CWD to find portable/Mustelem.Web/ExternalTools/Fatigue
        foreach (string start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var dir = new DirectoryInfo(start);
            for (int depth = 0; depth < 8 && dir != null; depth++, dir = dir.Parent)
            {
                candidates.Add(Path.Combine(dir.FullName, "portable", "Mustelem.Web", "ExternalTools", "Fatigue"));
                candidates.Add(Path.Combine(dir.FullName, "ExternalTools", "Fatigue"));
            }
        }
        foreach (string dir in candidates.Distinct(StringComparer.Ordinal))
        {
            if (File.Exists(Path.Combine(dir, "mustelem_fatigue_cuda_runner.py")))
                return dir;
        }
        return null;
    }

    public static void ValidateSourceMesh(FeMesh modelMesh, FeMesh resultMesh, IEnumerable<string> visibleParts)
    {
        ArgumentNullException.ThrowIfNull(modelMesh);
        ArgumentNullException.ThrowIfNull(resultMesh);

        foreach (string partName in visibleParts)
        {
            if (!resultMesh.Parts.TryGetValue(partName, out BasePart? part) || part == null) continue;
            if (part.NodeLabels != null)
            {
                foreach (int id in part.NodeLabels)
                {
                    if (!resultMesh.Nodes.TryGetValue(id, out FeNode resNode)) continue;
                    if (!modelMesh.Nodes.TryGetValue(id, out FeNode modNode) ||
                        !SameFrdCoordinate(resNode.X, modNode.X) ||
                        !SameFrdCoordinate(resNode.Y, modNode.Y) ||
                        !SameFrdCoordinate(resNode.Z, modNode.Z))
                    {
                        throw new InvalidDataException(
                            "The visible stress-result mesh does not match the current FE model. Reopen the matching project/results or rerun the changed model before fatigue.");
                    }
                }
            }
            if (part.Labels != null)
            {
                foreach (int id in part.Labels)
                {
                    if (!resultMesh.Elements.TryGetValue(id, out FeElement? resElem) || resElem == null) continue;
                    if (!modelMesh.Elements.TryGetValue(id, out FeElement? modElem) || modElem == null ||
                        modElem.GetType() != resElem.GetType() ||
                        (!modElem.NodeIds.SequenceEqual(resElem.NodeIds) &&
                         !modElem.NodeIds.OrderBy(v => v).SequenceEqual(resElem.NodeIds.OrderBy(v => v))))
                    {
                        throw new InvalidDataException(
                            "The visible stress-result elements do not match the current FE model. Recompute the changed model before fatigue.");
                    }
                }
            }
        }
    }

    public static bool SameFrdCoordinate(double first, double second)
        => Math.Abs(first - second) <= 5e-6 * Math.Max(Math.Abs(first), Math.Abs(second)) + 1e-10;

    public static FatiguePackageExportResult ExportPackageDirectory(
        ReopenedStaticProject projectWithStressResults,
        FatigueSetup setupInput,
        string destinationDirectory,
        string? managedLoadsDirectory = null,
        FatigueSnCurveSetup[]? ownerSnCurveDatabase = null,
        string? runnerDirectoryOverride = null,
        string? fatlabDir = null,
        string? fatlabExecutable = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(projectWithStressResults);
        ArgumentNullException.ThrowIfNull(setupInput);
        ct.ThrowIfCancellationRequested();

        FeModel model = projectWithStressResults.Model
            ?? throw new InvalidDataException("The project must contain its FE model before exporting fatigue.");
        if (model.Mesh == null || model.Mesh.Nodes.Count == 0)
            throw new InvalidDataException("The project must contain a valid FE mesh before exporting fatigue.");

        if ((projectWithStressResults.Frd == null || projectWithStressResults.Frd.Length == 0) &&
            projectWithStressResults.BinaryResults == null)
            throw new InvalidDataException("Open or attach a stress result (.frd) before exporting or running fatigue.");

        FeResults results = ProjectResults.ReadRaw(projectWithStressResults);
        if (results.Mesh == null || results.Mesh.Nodes.Count == 0)
            throw new InvalidDataException("The associated stress results do not contain a valid mesh.");

        var fieldNames = results.GetAllFieldNames();
        if (fieldNames == null || !fieldNames.Contains(FOFieldNames.Stress, StringComparer.OrdinalIgnoreCase))
            throw new InvalidDataException("The associated result set does not contain a STRESS field. Select a stress result set before running fatigue.");

        var setup = setupInput.DeepCopy();
        setup.Normalize();

        string[] allVisibleParts = results.Mesh.Parts.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToArray();
        if (setup.Model.VisiblePartNames.Count == 0)
            setup.Model.VisiblePartNames = allVisibleParts.ToList();
        string[] visibleParts = setup.Model.VisiblePartNames
            .Where(p => results.Mesh.Parts.ContainsKey(p))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (visibleParts.Length == 0) visibleParts = allVisibleParts;
        setup.Model.VisiblePartNames = visibleParts.ToList();

        if (string.IsNullOrWhiteSpace(setup.Model.AnalysisName))
            setup.Model.AnalysisName = string.IsNullOrWhiteSpace(model.Name) ? "fatigue_model" : model.Name;

        // Validate visible stress-result mesh against current editable model mesh
        ValidateSourceMesh(model.Mesh, results.Mesh, visibleParts);

        string[] validationErrors = setup.Validate(requireModelContext: true);
        if (validationErrors.Length > 0)
            throw new ArgumentException(string.Join(" ", validationErrors));

        string finalDir = Path.GetFullPath(destinationDirectory);
        if (Directory.Exists(finalDir) || File.Exists(finalDir))
            throw new InvalidOperationException($"The fatigue package destination already exists: {finalDir}");
        string parentDir = Path.GetDirectoryName(finalDir)!;
        Directory.CreateDirectory(parentDir);

        string stagedDir = finalDir + ".staging-" + Guid.NewGuid().ToString("N");
        try
        {
            string modelDir = Path.Combine(stagedDir, "model");
            string resultsDir = Path.Combine(stagedDir, "results");
            string loadsDir = Path.Combine(stagedDir, "loads");
            Directory.CreateDirectory(modelDir);
            Directory.CreateDirectory(resultsDir);
            Directory.CreateDirectory(loadsDir);

            string baseName = SanitizeBaseName(setup.Model.AnalysisName);
            string inpFile = Path.Combine(modelDir, baseName + ".inp");
            string inpText = model.Mesh.GetInactivePartNames().Length == 0
                ? CalculixFileWriter.GetInputText(model, ConvertPyramidsToEnum.Wedges)
                : CalculixFileWriter.GetActiveInputText(model, ConvertPyramidsToEnum.Wedges);
            File.WriteAllText(inpFile, inpText, new UTF8Encoding(false));
            ct.ThrowIfCancellationRequested();

            // Export displayed all-steps FRD + per-step FRD files using upstream FrdFileWriter
            string[] supportedFields = [FOFieldNames.Stress, FOFieldNames.Disp, FOFieldNames.ToStrain, FOFieldNames.Forc, FOFieldNames.Contact];
            string[] presentFields = supportedFields.Where(f => fieldNames.Contains(f, StringComparer.OrdinalIgnoreCase)).ToArray();

            int[] availableSteps = results.GetAllStepIds() ?? [];
            if (availableSteps.Length == 0)
                throw new InvalidDataException("The stress results contain no result steps.");

            int defaultStep = availableSteps.Contains(setup.Model.ResultStep) ? setup.Model.ResultStep : availableSteps[0];
            string allResultsFrd = Path.Combine(resultsDir, baseName + "_displayed_all_steps.frd");
            int defaultInc = results.GetStepIncrementIds(defaultStep).LastOrDefault();
            if (defaultInc <= 0) defaultInc = 1;
            FrdFileWriter.WriteDisplayedParts(allResultsFrd, results, visibleParts, presentFields, allStepsAndIncrements: true, defaultStep, defaultInc);

            var requestedSteps = new HashSet<int> { setup.Model.ResultStep };
            foreach (var lc in setup.Loads.LoadCases) if (lc.ResultStep > 0) requestedSteps.Add(lc.ResultStep);
            foreach (var ulc in setup.Model.UnitLoadCases) if (ulc.ResultStep > 0) requestedSteps.Add(ulc.ResultStep);
            foreach (var gen in setup.Loads.GeneratedLoads) if (gen.ResultStep > 0) requestedSteps.Add(gen.ResultStep);

            var stepFiles = new Dictionary<int, string>();
            foreach (int stepId in requestedSteps.OrderBy(s => s))
            {
                if (!availableSteps.Contains(stepId))
                    throw new ArgumentException($"The fatigue setup references missing result step {stepId}. Available steps: {string.Join(", ", availableSteps)}.");
                int incId = results.GetStepIncrementIds(stepId).LastOrDefault();
                if (incId <= 0) incId = 1;
                string stepFrd = Path.Combine(resultsDir, $"{baseName}_displayed_step_{stepId.ToString(CultureInfo.InvariantCulture)}.frd");
                FrdFileWriter.WriteDisplayedParts(stepFrd, results, visibleParts, presentFields, allStepsAndIncrements: false, stepId, incId);
                stepFiles[stepId] = stepFrd;
            }
            ct.ThrowIfCancellationRequested();

            string primaryFrd = stepFiles.TryGetValue(setup.Model.ResultStep, out string? pf) ? pf : allResultsFrd;
            string loadsFile = CreatePackageLoadsFile(setup, loadsDir, managedLoadsDirectory);

            // Bind every unit load case to a strictly package-relative per-step FRD path
            foreach (var unit in setup.Model.UnitLoadCases)
            {
                if (!stepFiles.TryGetValue(unit.ResultStep, out string? unitStepFile))
                    throw new ArgumentException($"No current result step {unit.ResultStep} for unit load '{unit.LoadName}'.");
                unit.FrdFileName = MakePackageRelative(stagedDir, unitStepFile);
            }

            setup.Model.InpFileName = MakePackageRelative(stagedDir, inpFile);
            setup.Model.FrdFileName = MakePackageRelative(stagedDir, primaryFrd);
            setup.Loads.LoadsFileName = MakePackageRelative(stagedDir, loadsFile);

            string handoffPath = Path.Combine(stagedDir, "mustelem_fatigue_handoff.json");
            File.WriteAllText(handoffPath, setup.ToJson(), new UTF8Encoding(false));

            WriteLoadCaseFiles(handoffPath, stagedDir, loadsDir, stepFiles, loadsFile, setup);
            WritePartSnAssignments(handoffPath, stagedDir, modelDir, results, visibleParts, setup, ownerSnCurveDatabase);

            if (FatigueBackends.IsFatlab(setup.SnCurve.CalculationBackend))
                WriteFatlabConfig(handoffPath, setup.SnCurve.CalculationBackend, fatlabDir, fatlabExecutable);

            WritePackageManifest(Path.Combine(stagedDir, "package_manifest.json"), stagedDir, setup, inpFile, allResultsFrd, stepFiles, loadsFile, handoffPath);

            // Bundle upstream Python fatigue runner + FATLAB headless Octave/MATLAB driver
            string? runnerDir = ResolveBundledRunnerDirectory(runnerDirectoryOverride);
            if (runnerDir == null)
                throw new InvalidOperationException("Bundled Mustelem fatigue runner (mustelem_fatigue_cuda_runner.py) was not found.");
            File.Copy(Path.Combine(runnerDir, "mustelem_fatigue_cuda_runner.py"), Path.Combine(stagedDir, "mustelem_fatigue_cuda_runner.py"), overwrite: true);
            string fatlabSrc = Path.Combine(runnerDir, "fatlab");
            if (Directory.Exists(fatlabSrc))
                CopyDirectory(fatlabSrc, Path.Combine(stagedDir, "fatlab"));

            File.WriteAllText(Path.Combine(stagedDir, "requirements.txt"),
                "numpy>=1.24\n# Optional Excel import: pandas, openpyxl, xlrd\n# Optional CUDA acceleration: CuPy matching your installed CUDA runtime\n",
                new UTF8Encoding(false));

            string runSh = Path.Combine(stagedDir, "run_mustelem_fatigue_package.sh");
            File.WriteAllText(runSh,
                "#!/bin/sh\nset -eu\ncd -- \"$(CDPATH= cd -- \"$(dirname -- \"$0\")\" && pwd)\"\n" +
                "exec \"${MUSTELEM_PYTHON:-python3}\" mustelem_fatigue_cuda_runner.py mustelem_fatigue_handoff.json \"$@\"\n",
                new UTF8Encoding(false));
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(runSh, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);

            File.WriteAllText(Path.Combine(stagedDir, "run_mustelem_fatigue_package.bat"),
                "@echo off\r\ncd /d \"%~dp0\"\r\nif not defined MUSTELEM_PYTHON set MUSTELEM_PYTHON=python\r\n" +
                "\"%MUSTELEM_PYTHON%\" mustelem_fatigue_cuda_runner.py mustelem_fatigue_handoff.json %*\r\n",
                new UTF8Encoding(false));

            File.WriteAllText(Path.Combine(stagedDir, "README.txt"),
                "Mustelem relocatable fatigue package\n\n" +
                "Files:\n" +
                "- mustelem_fatigue_handoff.json: calculation parameters and relative artifact paths.\n" +
                "- package_manifest.json: package inventory and result-step mapping.\n" +
                "- model/: exported CalculiX INP model (and optional node_sn_ids.bin).\n" +
                "- results/: all-steps FRD and per-step FRD stress fields.\n" +
                "- loads/: fatigue load histories (CSV).\n" +
                "- mustelem_fatigue_cuda_runner.py & fatlab/: bundled NumPy/CuPy & FATLAB drivers.\n\n" +
                "Run on Linux/macOS: sh run_mustelem_fatigue_package.sh\n" +
                "Run on Windows:     run_mustelem_fatigue_package.bat\n",
                new UTF8Encoding(false));

            ct.ThrowIfCancellationRequested();
            Directory.Move(stagedDir, finalDir);
            return new FatiguePackageExportResult(
                PackageDirectory: finalDir,
                HandoffFileName: Path.Combine(finalDir, "mustelem_fatigue_handoff.json"),
                PackageManifestFileName: Path.Combine(finalDir, "package_manifest.json"),
                RunScriptFileName: Path.Combine(finalDir, "run_mustelem_fatigue_package.sh"),
                ExportedSteps: stepFiles.Keys.OrderBy(k => k).ToArray());
        }
        catch
        {
            try { if (Directory.Exists(stagedDir)) Directory.Delete(stagedDir, recursive: true); } catch { }
            throw;
        }
    }

    public static byte[] PackDirectoryToZipBytes(string packageDirectory)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (string file in Directory.GetFiles(packageDirectory, "*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal))
            {
                string rel = Path.GetRelativePath(packageDirectory, file).Replace('\\', '/');
                var entry = zip.CreateEntry(rel, CompressionLevel.Optimal);
                using var src = File.OpenRead(file);
                using var dst = entry.Open();
                src.CopyTo(dst);
            }
        }
        return ms.ToArray();
    }

    private static string CreatePackageLoadsFile(FatigueSetup setup, string loadsDir, string? managedLoadsDir)
    {
        if (!string.IsNullOrWhiteSpace(setup.Loads.LoadsFileName))
        {
            string? resolved = ResolveManagedLoadFile(setup.Loads.LoadsFileName, managedLoadsDir);
            if (resolved != null && File.Exists(resolved))
            {
                // Validate load file before bundling
                _ = FatigueLoadSignalTools.ParseLoadHistoryCsv(File.ReadAllText(resolved));
                string dst = Path.Combine(loadsDir, Path.GetFileName(resolved));
                File.Copy(resolved, dst, overwrite: true);
                return dst;
            }
            if (setup.Loads.GeneratedLoads.Count == 0)
                throw new FileNotFoundException($"Uploaded load file '{setup.Loads.LoadsFileName}' was not found in this project.");
        }

        if (setup.Loads.GeneratedLoads.Count == 0)
            throw new ArgumentException("Fatigue loads are not defined.");

        string genFile = Path.Combine(loadsDir, "generated_loads.csv");
        WriteGeneratedLoadsCsv(setup.Loads.GeneratedLoads, genFile);
        return genFile;
    }

    public static string? ResolveManagedLoadFile(string rawName, string? managedLoadsDir)
    {
        if (string.IsNullOrWhiteSpace(rawName)) return null;
        if (!string.IsNullOrWhiteSpace(managedLoadsDir))
        {
            string safe = DurableArtifactStore.SanitizeFileName(Path.GetFileName(rawName), "");
            if (safe.Length > 0)
            {
                string candidate = Path.Combine(managedLoadsDir, safe);
                if (File.Exists(candidate)) return candidate;
            }
        }
        return null;
    }

    private static void WriteGeneratedLoadsCsv(List<FatigueGeneratedLoadSetup> generated, string fileName)
    {
        double duration = 0, sps = 0;
        foreach (var load in generated)
        {
            duration = Math.Max(duration, load.Cycles / Math.Max(1e-12, load.Frequency));
            sps = Math.Max(sps, load.SamplesPerSecond);
        }
        int pointCount = Math.Clamp((int)Math.Ceiling(duration * sps) + 1, 2, 1_000_000);
        using var writer = new StreamWriter(fileName, false, new UTF8Encoding(false));
        writer.WriteLine("n," + generated[0].Repetitions.ToString("R", CultureInfo.InvariantCulture));
        writer.WriteLine("Time," + string.Join(",", generated.Select(l => EscapeCsv(l.Name))));
        writer.WriteLine("s," + string.Join(",", generated.Select(l => EscapeCsv(l.Unit))));
        for (int i = 0; i < pointCount; i++)
        {
            double t = pointCount == 1 ? 0 : duration * i / (pointCount - 1);
            writer.Write(t.ToString("R", CultureInfo.InvariantCulture));
            foreach (var load in generated)
            {
                writer.Write(',');
                writer.Write(FatigueLoadSignalTools.EvaluateGeneratedLoad(load, t).ToString("R", CultureInfo.InvariantCulture));
            }
            writer.WriteLine();
        }
    }

    private static void WriteLoadCaseFiles(
        string handoffPath,
        string packageDir,
        string loadsDir,
        Dictionary<int, string> stepFiles,
        string importedLoads,
        FatigueSetup setup)
    {
        JsonNode doc = JsonNode.Parse(File.ReadAllText(handoffPath))!;
        var cases = new JsonArray();
        int genCount = setup.Loads.GeneratedLoads.Count;
        int count = genCount > 0 ? genCount : setup.Loads.LoadCases.Count;

        for (int i = 0; i < count; i++)
        {
            FatigueGeneratedLoadSetup? gen = genCount > 0 ? setup.Loads.GeneratedLoads[i] : null;
            FatigueLoadCaseSetup? lc = i < setup.Loads.LoadCases.Count ? setup.Loads.LoadCases[i] : null;
            int step = lc?.ResultStep ?? gen?.ResultStep ?? setup.Model.ResultStep;
            double reps = lc?.Repetitions ?? gen?.Repetitions ?? 1;
            string component = gen?.Name ?? setup.Loads.Components[0].Name;
            string loadsFile = importedLoads;

            if (gen != null)
            {
                loadsFile = Path.Combine(loadsDir, $"generated_case_{i + 1}.csv");
                double duration = gen.Cycles / gen.Frequency;
                double requested = Math.Ceiling(duration * gen.SamplesPerSecond) + 1;
                if (requested > 1_000_000)
                    throw new ArgumentException("A generated history exceeds 1,000,000 samples. Reduce cycles or sample rate and use repetitions.");
                int points = Math.Max(2, (int)requested);
                using var writer = new StreamWriter(loadsFile, false, new UTF8Encoding(false));
                writer.WriteLine("n," + reps.ToString("R", CultureInfo.InvariantCulture));
                writer.WriteLine("Time," + EscapeCsv(component));
                writer.WriteLine("s," + EscapeCsv(gen.Unit));
                for (int s = 0; s < points; s++)
                {
                    double t = duration * s / (points - 1);
                    writer.WriteLine(
                        t.ToString("R", CultureInfo.InvariantCulture) + "," +
                        FatigueLoadSignalTools.EvaluateGeneratedLoad(gen, t).ToString("R", CultureInfo.InvariantCulture));
                }
            }

            if (!stepFiles.TryGetValue(step, out string? stressFile))
                throw new ArgumentException($"Missing stress result for fatigue load case step {step}.");

            var units = setup.GetUnitLoadCases(component);
            var unit = units.FirstOrDefault();
            bool singleComponent = gen != null || setup.Loads.Components.Count == 1;
            var caseObj = new JsonObject
            {
                ["name"] = lc?.Name ?? $"LC{i + 1}",
                ["loadsFileName"] = MakePackageRelative(packageDir, loadsFile),
                ["component"] = singleComponent ? component : null,
                ["stressFileName"] = MakePackageRelative(packageDir, stressFile),
                ["resultStep"] = step,
                ["repetitions"] = reps,
                ["loadValue"] = unit?.LoadValue ?? 1.0,
                ["loadType"] = unit?.LoadType ?? FatigueUnitLoadCaseSetup.LoadTypeLinear,
            };

            if (singleComponent && (units.Count > 1 || units.Any(u => u.IsDirectional || u.IsNonlinear || u.IsVariable)))
            {
                var ulcArr = new JsonArray();
                foreach (var u in units)
                {
                    ulcArr.Add(new JsonObject
                    {
                        ["stressFileKind"] = u.StressFileKind,
                        ["frdFileName"] = u.FrdFileName,
                        ["resultStep"] = u.ResultStep,
                        ["loadValue"] = u.LoadValue,
                        ["variableValue"] = u.VariableValue,
                        ["variableComponent"] = u.VariableComponent,
                        ["loadType"] = u.LoadType,
                    });
                }
                caseObj["unitLoads"] = ulcArr;
            }
            cases.Add(caseObj);
        }

        doc["loads"]!["caseFiles"] = cases;
        File.WriteAllText(handoffPath, doc.ToJsonString(JsonOptions), new UTF8Encoding(false));
    }

    private static void WritePartSnAssignments(
        string handoffPath,
        string packageDir,
        string modelDir,
        FeResults results,
        string[] visibleParts,
        FatigueSetup setup,
        FatigueSnCurveSetup[]? ownerDb)
    {
        if (setup.Model.PartSnCurves == null || setup.Model.PartSnCurves.Count == 0) return;

        var dbCurves = ownerDb?.ToList() ?? DurableFatigueSnCurveStore.CreateBuiltInPresets();
        var curveTable = new List<FatigueSnCurveSetup> { setup.SnCurve };

        int FindOrAddCurve(string? curveName)
        {
            if (string.IsNullOrWhiteSpace(curveName)) return 0;
            int existing = curveTable.FindIndex(c => string.Equals(c.Name, curveName, StringComparison.OrdinalIgnoreCase));
            if (existing >= 0) return existing;
            var found = setup.SnCurves.FirstOrDefault(c => c != null && string.Equals(c.Name, curveName, StringComparison.OrdinalIgnoreCase))
                ?? dbCurves.FirstOrDefault(c => string.Equals(c.Name, curveName, StringComparison.OrdinalIgnoreCase));
            if (found == null) return 0;
            var copy = found.CloneCurveParameters();
            copy.CalculationBackend = setup.SnCurve.CalculationBackend;
            copy.FatigueStress = setup.SnCurve.FatigueStress;
            copy.CycleCounter = setup.SnCurve.CycleCounter;
            copy.MultiaxialCriterion = setup.SnCurve.MultiaxialCriterion;
            copy.NormalSearchPlanes = setup.SnCurve.NormalSearchPlanes;
            copy.InclinedSearchPlanes = setup.SnCurve.InclinedSearchPlanes;
            copy.MultiaxialK1 = setup.SnCurve.MultiaxialK1;
            copy.MultiaxialK2 = setup.SnCurve.MultiaxialK2;
            curveTable.Add(copy);
            return curveTable.Count - 1;
        }

        var nodeToSnIndex = new Dictionary<int, int>();
        var assignments = new JsonArray();
        foreach (string partName in visibleParts)
        {
            string? assignedName = setup.Model.PartSnCurves
                .FirstOrDefault(kv => string.Equals(kv.Key, partName, StringComparison.OrdinalIgnoreCase)).Value;
            int snIdx = FindOrAddCurve(assignedName);
            assignments.Add(new JsonObject
            {
                ["partName"] = partName,
                ["snCurveName"] = curveTable[snIdx].Name,
                ["snCurveIndex"] = snIdx,
            });
            if (results.Mesh!.Parts.TryGetValue(partName, out BasePart? part) && part?.NodeLabels != null)
            {
                double strength = curveTable[snIdx].EffectiveDs2();
                foreach (int nodeId in part.NodeLabels)
                {
                    if (!nodeToSnIndex.TryGetValue(nodeId, out int curIdx) || strength < curveTable[curIdx].EffectiveDs2())
                        nodeToSnIndex[nodeId] = snIdx;
                }
            }
        }

        if (curveTable.Count <= 1) return;
        string mapFile = Path.Combine(modelDir, "node_sn_ids.bin");
        using (var bw = new BinaryWriter(File.Open(mapFile, FileMode.Create, FileAccess.Write)))
        {
            foreach (var entry in nodeToSnIndex.OrderBy(kv => kv.Key))
            {
                bw.Write(entry.Key);
                bw.Write(entry.Value);
            }
        }

        JsonNode doc = JsonNode.Parse(File.ReadAllText(handoffPath))!;
        doc["snCurves"] = JsonSerializer.SerializeToNode(curveTable, JsonOptions);
        doc["model"]!["partSnAssignments"] = assignments;
        doc["model"]!["nodeSnMapFile"] = MakePackageRelative(packageDir, mapFile);
        File.WriteAllText(handoffPath, doc.ToJsonString(JsonOptions), new UTF8Encoding(false));
    }

    private static void WriteFatlabConfig(string handoffPath, string backend, string? fatlabDir, string? executable)
    {
        if (string.IsNullOrWhiteSpace(fatlabDir) || !File.Exists(Path.Combine(fatlabDir, "fatigue_calc.m")))
            throw new InvalidOperationException("FATLAB backend selected, but MUSTELEM_FATLAB_DIR (containing fatigue_calc.m) is not configured on this server.");
        JsonNode doc = JsonNode.Parse(File.ReadAllText(handoffPath))!;
        doc["fatlab"] = new JsonObject
        {
            ["host"] = FatigueBackends.FatlabHost(backend),
            ["directory"] = Path.GetFullPath(fatlabDir),
            ["executable"] = string.IsNullOrWhiteSpace(executable) ? null : executable,
        };
        File.WriteAllText(handoffPath, doc.ToJsonString(JsonOptions), new UTF8Encoding(false));
    }

    private static void WritePackageManifest(
        string manifestPath,
        string packageDir,
        FatigueSetup setup,
        string inpFile,
        string allFrd,
        Dictionary<int, string> stepFiles,
        string loadsFile,
        string handoffPath)
    {
        var manifest = new
        {
            schema = "mustelem-fatigue-package-v1",
            createdUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
            analysisName = setup.Model.AnalysisName,
            handoff = MakePackageRelative(packageDir, handoffPath),
            modelInp = MakePackageRelative(packageDir, inpFile),
            displayedFrdAllSteps = MakePackageRelative(packageDir, allFrd),
            loadsFile = MakePackageRelative(packageDir, loadsFile),
            resultStepFrdFiles = stepFiles.OrderBy(kv => kv.Key)
                .Select(kv => new { step = kv.Key, file = MakePackageRelative(packageDir, kv.Value) }).ToArray(),
            loadCaseStepMap = setup.Loads.LoadCases
                .Select(lc => new { name = lc.Name, resultStep = lc.ResultStep }).ToArray(),
        };
        File.WriteAllText(manifestPath, JsonSerializer.Serialize(manifest, JsonOptions), new UTF8Encoding(false));
    }

    private static string MakePackageRelative(string packageDir, string filePath)
    {
        string rel = Path.GetRelativePath(Path.GetFullPath(packageDir), Path.GetFullPath(filePath));
        return rel.Replace('\\', '/');
    }

    private static string EscapeCsv(string? value)
        => "\"" + (value ?? "").Replace("\"", "\"\"") + "\"";

    private static string SanitizeBaseName(string? raw)
    {
        string clean = string.IsNullOrWhiteSpace(raw) ? "fatigue_model" : raw.Trim();
        foreach (char c in Path.GetInvalidFileNameChars()) clean = clean.Replace(c, '_');
        clean = Regex.Replace(clean, @"[^A-Za-z0-9._-]+", "_").Trim('_');
        return clean.Length > 0 ? clean : "fatigue_model";
    }

    private static void CopyDirectory(string source, string destination)
    {
        foreach (string file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            string target = Path.Combine(destination, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: true);
        }
    }
}
