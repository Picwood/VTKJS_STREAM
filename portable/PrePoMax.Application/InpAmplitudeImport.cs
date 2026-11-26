using System.Globalization;
using CaeGlobals;
using CaeModel;

namespace PrePoMax.Application;

/// <summary>Relative, piecewise-linear model-level amplitudes for the bounded static importer.</summary>
internal static class InpAmplitudeImport
{
    internal static void Add(FeModel model, InpAnalysisImport.Block block, InpHistoryDialect dialect,
                             HashSet<string> names, Action<string>? report)
    {
        block.Options.TryGetValue("NAME", out string? name);
        if (name != null && !names.Add(name)) throw new InvalidDataException("Invalid INP duplicate amplitude name.");
        if (names.Count > 1000) throw new NotSupportedException("INP contains more than 1000 amplitudes.");
        string[] allowed = dialect == InpHistoryDialect.Abaqus
            ? ["NAME", "TIME", "SHIFTX", "SHIFTY", "DEFINITION", "VALUE"] : ["NAME", "TIME", "SHIFTX", "SHIFTY"];
        if (block.Options.Keys.Any(key => !allowed.Contains(key)) ||
            block.Options.GetValueOrDefault("DEFINITION", "TABULAR").ToUpperInvariant() != "TABULAR" ||
            block.Options.GetValueOrDefault("VALUE", "RELATIVE").ToUpperInvariant() != "RELATIVE")
        { report?.Invoke("Skipped unsupported INP *AMPLITUDE definition/options; references to it are not imported."); return; }
        if (string.IsNullOrWhiteSpace(name) || name.Length > 80 ||
            !NamedClass.CheckName(name, null) || name.Equals(Amplitude.DefaultAmplitudeName, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Invalid INP amplitude name or duplicate name.");
        var span = block.Options.GetValueOrDefault("TIME", "STEP TIME").ToUpperInvariant() switch
        {
            "STEP TIME" => AmplitudeTimeSpanEnum.StepTime,
            "TOTAL TIME" => AmplitudeTimeSpanEnum.TotalTime,
            _ => throw new InvalidDataException("Invalid INP amplitude time span.")
        };
        double Shift(string key) => block.Options.TryGetValue(key, out string? value) ? Number(value) : 0;
        double shiftX = Shift("SHIFTX"), shiftY = Shift("SHIFTY");
        var points = new List<double[]>();
        foreach (string row in block.Rows)
        {
            var cells = row.TrimEnd(',').Split(',').Select(value => Number(value.Trim())).ToArray();
            if (cells.Length is < 2 or > 8 || cells.Length % 2 != 0) throw new InvalidDataException("Invalid INP amplitude row; require 1–4 time/value pairs.");
            for (int index = 0; index < cells.Length; index += 2)
            {
                double time = cells[index], value = cells[index + 1];
                if (time < 0 || points.Count > 0 && time <= points[^1][0]) throw new InvalidDataException("INP amplitude times must be nonnegative and strictly increasing.");
                if (!double.IsFinite(time + shiftX) || !double.IsFinite(value + shiftY) ||
                    points.Count > 0 && time + shiftX <= points[^1][0] + shiftX)
                    throw new InvalidDataException("Invalid INP shifted amplitude values.");
                points.Add([time, value]);
            }
        }
        if (points.Count == 0) throw new InvalidDataException("INP amplitude requires at least one time/value pair.");
        if (model.Amplitudes.Values.Sum(amplitude => amplitude.TimeAmplitude.Length) + points.Count > 100000)
            throw new NotSupportedException("INP amplitudes exceed 100000 total points.");
        model.Amplitudes.Add(name, new AmplitudeTabular(name, points.ToArray()) { TimeSpan = span, ShiftX = shiftX, ShiftY = shiftY });
    }

    internal static string? Resolve(FeModel model, InpAnalysisImport.Block block, Action<string>? report)
    {
        if (!block.Options.TryGetValue("AMPLITUDE", out string? requested)) return Amplitude.DefaultAmplitudeName;
        string? name = model.Amplitudes.Keys.SingleOrDefault(name => name.Equals(requested, StringComparison.OrdinalIgnoreCase));
        if (name == null) report?.Invoke("Skipped " + block.Keyword + " with unavailable/unsupported AMPLITUDE " + requested + ".");
        return name;
    }

    // A propagated step-time condition holds its actual endpoint, rather than replaying the curve.
    internal static void FreezeStepTime(FeModel model, StaticStep step, double period)
    {
        double? Factor(string name) => model.Amplitudes.TryGetValue(name, out var amplitude) && amplitude.TimeSpan == AmplitudeTimeSpanEnum.StepTime
            ? Evaluate(amplitude, period) : null;
        void Scale(EquationContainer value, double factor)
        {
            if (double.IsNaN(value.Value)) return;
            double result = value.Value * factor;
            if (!double.IsFinite(result)) throw new InvalidDataException("Nonfinite propagated INP amplitude value.");
            value.SetEquationFromValue(result);
        }
        foreach (var bc in step.BoundaryConditions.Values.Cast<DisplacementRotation>())
            if (Factor(bc.AmplitudeName) is double factor)
            {
                foreach (var value in new[] { bc.U1, bc.U2, bc.U3, bc.UR1, bc.UR2, bc.UR3 }) Scale(value, factor);
                bc.AmplitudeName = Amplitude.DefaultAmplitudeName;
            }
        foreach (var load in step.Loads.Values.Cast<CLoad>())
            if (Factor(load.AmplitudeName) is double factor)
            {
                foreach (var value in new[] { load.F1, load.F2, load.F3 }) Scale(value, factor);
                load.AmplitudeName = Amplitude.DefaultAmplitudeName;
            }
    }

    private static double Evaluate(Amplitude amplitude, double time)
    {
        var points = amplitude.TimeAmplitude;
        double x = time - amplitude.ShiftX, result = points[^1][1];
        if (x <= points[0][0]) result = points[0][1];
        else for (int index = 1; index < points.Length; index++)
            if (x <= points[index][0])
            {
                double fraction = (x - points[index - 1][0]) / (points[index][0] - points[index - 1][0]);
                result = (1 - fraction) * points[index - 1][1] + fraction * points[index][1];
                break;
            }
        result += amplitude.ShiftY;
        if (!double.IsFinite(result)) throw new InvalidDataException("Nonfinite INP amplitude endpoint.");
        return result;
    }
    private static double Number(string value) => double.TryParse(value.Replace('D', 'E').Replace('d', 'e'), NumberStyles.Float, CultureInfo.InvariantCulture, out double number) && double.IsFinite(number)
        ? number : throw new InvalidDataException("Invalid INP amplitude numeric value.");
}
