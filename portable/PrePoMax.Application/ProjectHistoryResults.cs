using CaeResults;
using PrePoMax.Persistence;

namespace PrePoMax.Application;

public sealed record HistorySeriesSummary(string Set, string Field, string Component, string Unit,
    string[] Entries, int Samples, double? MinimumTime, double? MaximumTime,
    bool IsDerived = false, string XAxisLabel = "Time", string XAxisUnit = "s");
public sealed record HistoryResultCatalog(HistorySeriesSummary[] Series, string[] Diagnostics);
public sealed record HistoryResultTable(string Set, string Field, string Component, string[] Columns,
    object?[][] Rows, string XAxisLabel = "Time", string XAxisUnit = "s");

/// <summary>Production DAT/binary and M09 derived history browsing and CSV export for portable result archives.</summary>
public static class ProjectHistoryResults
{
    private const int MaxSeries = 100_000;
    private const int MaxEntriesPerSeries = 100_000;
    private const long MaxSamples = 5_000_000;
    private const long MaxTableCells = 5_000_000;

    public static HistoryResultCatalog List(string path, PostProcessingState? postProcessing = null)
        => List(StaticProjectArchive.Open(path), postProcessing);

    public static HistoryResultCatalog List(ReopenedStaticProject project, PostProcessingState? postProcessing = null)
    {
        var loaded = Load(project, postProcessing);
        var summaries = new List<HistorySeriesSummary>();
        long totalSamples = 0;
        var history = loaded.Results.GetHistory();
        if (history == null) return new([], loaded.Diagnostics);
        var derivedSetNames = loaded.DerivedNames;
        foreach (var set in history.Sets)
        {
            bool isDerived = derivedSetNames.Contains(set.Key);
            var (xLabel, xUnit) = loaded.XAxisMeta.TryGetValue(set.Key, out var xm) ? xm : ("Time", project.Model.UnitSystem.TimeUnitAbbreviation ?? "s");
            foreach (var field in set.Value.Fields)
            foreach (var component in field.Value.Components)
            {
                ValidateComponent(component.Value, ref totalSamples);
                if (++loaded.SeriesCount > MaxSeries) throw new InvalidDataException("History result contains too many series.");
                double[] times = component.Value.Entries.Values.SelectMany(entry => entry.Time).ToArray();
                summaries.Add(new(set.Key, field.Key, component.Key, component.Value.Unit ?? "",
                    component.Value.Entries.Keys.ToArray(), component.Value.Entries.Values.Sum(entry => entry.Values.Count),
                    times.Length == 0 ? null : times.Min(), times.Length == 0 ? null : times.Max(),
                    isDerived, xLabel, xUnit));
            }
        }
        return new(summaries.ToArray(), loaded.Diagnostics);
    }

    public static HistoryResultTable Read(string path, string setName, string fieldName, string componentName, PostProcessingState? postProcessing = null)
        => Read(StaticProjectArchive.Open(path), setName, fieldName, componentName, postProcessing);

    public static HistoryResultTable Read(ReopenedStaticProject project, string setName, string fieldName, string componentName, PostProcessingState? postProcessing = null)
    {
        var loaded = Load(project, postProcessing);
        var history = loaded.Results.GetHistory();
        if (history == null || !history.Sets.TryGetValue(setName, out var set) ||
            !set.Fields.TryGetValue(fieldName, out var field) ||
            !field.Components.TryGetValue(componentName, out var component))
            throw new ArgumentException("Select an existing history result series.");
        long samples = 0;
        ValidateComponent(component, ref samples);
        long rows = component.Entries.Values.SelectMany(entry => entry.Time).Distinct().LongCount();
        if (rows * (component.Entries.Count + 1L) > MaxTableCells)
            throw new NotSupportedException("The selected history table exceeds 5,000,000 cells.");
        loaded.Results.GetHistoryOutputData(new HistoryResultData(setName, fieldName, componentName),
            out string[] columns, out object[][] values, false);
        var (xLabel, xUnit) = loaded.XAxisMeta.TryGetValue(setName, out var xm) ? xm : ("Time", project.Model.UnitSystem.TimeUnitAbbreviation ?? "s");
        string[] cleanCols = columns.Select(column => column.Replace(Environment.NewLine, " — ")).ToArray();
        if (cleanCols.Length > 0 && xLabel != "Time")
            cleanCols[0] = string.IsNullOrEmpty(xUnit) || xUnit == "/" ? xLabel : $"{xLabel} [{xUnit}]";
        var table = values.Select(row => row.Select(value => (object?)value).ToArray()).ToArray();
        return new(setName, fieldName, componentName, cleanCols, table, xLabel, xUnit);
    }

    public static void Export(string source, string destination, string[]? setNames = null, string delimiter = ",", PostProcessingState? postProcessing = null)
        => Export(StaticProjectArchive.Open(source), destination, setNames, delimiter, postProcessing);

    public static void Export(ReopenedStaticProject project, string destination, string[]? setNames = null, string delimiter = ",", PostProcessingState? postProcessing = null)
    {
        if (delimiter is not ("," or ";" or "\t")) throw new ArgumentException("Delimiter must be comma, semicolon or tab.");
        var loaded = Load(project, postProcessing);
        var history = loaded.Results.GetHistory();
        if (history == null || history.Sets.Count == 0) throw new InvalidDataException("Project contains no history results.");
        string[] selected = setNames is not { Length: > 0 } ? history.Sets.Keys.ToArray() :
            setNames.Distinct(StringComparer.Ordinal).ToArray();
        if (selected.Length == 0 || selected.Length > history.Sets.Count || selected.Any(name => !history.Sets.ContainsKey(name)))
            throw new ArgumentException("Select existing history result sets.");
        long samples = 0, cells = 0;
        foreach (string name in selected)
        foreach (var field in history.Sets[name].Fields.Values)
        foreach (var component in field.Components.Values)
        {
            ValidateComponent(component, ref samples);
            long rows = component.Entries.Values.SelectMany(entry => entry.Time).Distinct().LongCount();
            cells += rows * (component.Entries.Count + 1L);
            if (cells > MaxTableCells) throw new NotSupportedException("The selected history export exceeds 5,000,000 cells.");
        }
        string target = Path.GetFullPath(destination);
        string? directory = Path.GetDirectoryName(target);
        if (directory == null || !Directory.Exists(directory)) throw new DirectoryNotFoundException("Export directory does not exist.");
        string temporary = Path.Combine(directory, ".history-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            ResultHistoryOutputWriter.Write(temporary, selected, delimiter, loaded.Results);
            File.Move(temporary, target, false);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    private sealed class Loaded(FeResults results, string[] diagnostics, HashSet<string> derivedNames,
        Dictionary<string, (string XLabel, string XUnit)> xAxisMeta)
    {
        public FeResults Results { get; } = results;
        public string[] Diagnostics { get; } = diagnostics;
        public HashSet<string> DerivedNames { get; } = derivedNames;
        public Dictionary<string, (string XLabel, string XUnit)> XAxisMeta { get; } = xAxisMeta;
        public int SeriesCount { get; set; }
    }

    private static Loaded Load(ReopenedStaticProject project, PostProcessingState? postProcessing)
    {
        var effective = PostProcessingState.Normalize(postProcessing ?? project.PostProcessing);
        FeResults? results = project.Frd != null || project.BinaryResults != null
            ? ProjectAdvancedPostProcessing.HydrateResults(project, effective, out _, out _)
            : new FeResults(project.Model.Name, project.Model.UnitSystem);
        var combined = ProjectAdvancedPostProcessing.BuildCombinedHistories(project, results, effective,
            out string[] diagnostics, out _, out var xAxisMeta);
        results.SetHistory(combined);
        var derivedNames = effective.DerivedHistories.Select(d => d.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return new(results, diagnostics, derivedNames, xAxisMeta);
    }

    private static void ValidateComponent(HistoryResultComponent component, ref long totalSamples)
    {
        if (component.Entries.Count == 0 || component.Entries.Count > MaxEntriesPerSeries)
            throw new InvalidDataException("History result series has an invalid entry count.");
        foreach (var entry in component.Entries.Values)
        {
            if (entry.Time.Count != entry.Values.Count || entry.Time.Count > MaxSamples ||
                entry.Time.Any(value => !double.IsFinite(value)) || entry.Values.Any(value => !double.IsFinite(value)))
                throw new InvalidDataException("History result series contains invalid samples.");
            totalSamples += entry.Values.Count;
            if (totalSamples > MaxSamples) throw new InvalidDataException("History result exceeds 5,000,000 samples.");
        }
    }
}
