using CaeGlobals;
using CaeModel;
using FileInOut.Output.Calculix;
using Mustelem.Persistence;

namespace Mustelem.Application;

public sealed record CalculixKeywordEntryView(int[] Path, string Data, bool Active, string LocationHint);
public sealed record CalculixKeywordsOverview(bool HasActiveUserKeywords, CalculixKeywordEntryView[] Entries);
public sealed record CalculixKeywordEntryInput(int[] Path, string Data, bool Active);

/// <summary>
/// Reads, edits, toggles, or clears custom CalculiX deck user keywords in a controlled way.
/// Clearing all custom keywords automatically restores standard GUI model editing across the tree.
/// </summary>
public static class ProjectCalculixKeywords
{
    public static CalculixKeywordsOverview Read(FeModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var dict = model.CalculixUserKeywords;
        if (dict == null || dict.Count == 0) return new CalculixKeywordsOverview(false, []);

        var list = new List<CalculixKeywordEntryView>();
        foreach (var kv in dict)
        {
            string hint = kv.Key.Length switch
            {
                0 => "Deck root",
                1 => $"Root card #{kv.Key[0]}",
                _ => $"Path [{string.Join(", ", kv.Key)}]"
            };
            list.Add(new CalculixKeywordEntryView(kv.Key.ToArray(), kv.Value.Data ?? "", kv.Value.Active, hint));
        }
        return new CalculixKeywordsOverview(list.Any(e => e.Active), list.ToArray());
    }

    public static CalculixKeywordsOverview SaveCopy(string source, string destination, CalculixKeywordEntryInput[] entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var project = StaticProjectArchive.Open(source);
        var next = new CaeGlobals.OrderedDictionary<int[], CalculixUserKeyword>("CalculixUserKeywords");
        var comparer = StringComparer.Ordinal;
        var seenPaths = new HashSet<string>(comparer);

        foreach (var entry in entries)
        {
            if (entry.Path == null || entry.Path.Length == 0 || entry.Path.Length > 16)
                throw new ArgumentException("Each keyword entry requires a non-empty integer insertion path.");
            string data = (entry.Data ?? "").Replace("\r\n", "\n").TrimEnd();
            if (string.IsNullOrWhiteSpace(data))
                throw new ArgumentException("Keyword card text cannot be empty.");
            string keySig = string.Join(",", entry.Path);
            if (!seenPaths.Add(keySig))
                throw new ArgumentException($"Duplicate keyword insertion path [{keySig}].");
            next.Add(entry.Path.ToArray(), new CalculixUserKeyword(data) { Active = entry.Active });
        }

        project.Model.CalculixUserKeywords = next;
        ProjectEdits.SaveNew(destination, project);
        return Read(project.Model);
    }
}
