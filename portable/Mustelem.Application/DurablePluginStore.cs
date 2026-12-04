using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Mustelem.Application;

// =========================================================================
// 1. WORKSPACE PLUGIN MODELS & DURABLE OWNER LIBRARY
// =========================================================================

public sealed record PluginParameterSpec(
    string Key,
    string Label,
    string Type = "string",          // string | number | boolean | select | region | material | multiline
    string? DefaultValue = null,
    string? Description = null,
    string? Unit = null,
    double? Min = null,
    double? Max = null,
    string[]? Options = null,
    bool Required = false);

public sealed record PluginWorkflowStep(
    string Id,
    string Label,
    string Tool,
    Dictionary<string, JsonElement>? Arguments = null,
    bool ContinueOnError = false,
    string? When = null);

public sealed record WorkspacePluginDefinition(
    string Slug,
    string Name,
    string Version,
    string Description,
    string Author,
    string Category,                 // workflow | calculix | postprocess | experimental
    string Runtime,                  // declarative | python_sandbox
    string[] Permissions,            // read_model | mutate_model | run_solver | read_results
    PluginParameterSpec[] Parameters,
    PluginWorkflowStep[] WorkflowSteps,
    string? PythonScript = null,
    string[]? Tags = null,
    bool Enabled = true,
    string? SourceThreadId = null,
    string? SourceThreadTitle = null,
    string? GoalSummary = null);

public sealed record WorkspacePluginRecord(
    Guid PluginId,
    Guid OwnerId,
    string Slug,
    string Name,
    string Version,
    string Description,
    string Author,
    string Category,
    string Runtime,
    string[] Permissions,
    PluginParameterSpec[] Parameters,
    PluginWorkflowStep[] WorkflowSteps,
    string? PythonScript,
    string[] Tags,
    bool Enabled,
    Guid[] PinnedProjectIds,
    DateTimeOffset CreatedUtc,
    DateTimeOffset UpdatedUtc,
    DateTimeOffset? LastRunUtc = null,
    string? SourceThreadId = null,
    string? SourceThreadTitle = null,
    string? GoalSummary = null);

public sealed record PluginTemplateSummary(
    string TemplateId,
    string Name,
    string Category,
    string Runtime,
    string Description,
    string[] Permissions,
    string[] Tags,
    WorkspacePluginDefinition Definition);

public sealed class DurablePluginStore
{
    public const int MaxPluginsPerOwner = 100;
    public const int MaxScriptBytes = 128 * 1024;
    public const int MaxZipBytes = 512 * 1024;
    public const int MaxWorkflowSteps = 64;
    public const int MaxParameters = 40;

    public static readonly string[] ValidCategories = ["workflow", "calculix", "postprocess", "experimental"];
    public static readonly string[] ValidRuntimes = ["declarative", "python_sandbox"];
    public static readonly string[] ValidPermissions = ["read_model", "mutate_model", "run_solver", "read_results"];
    public static readonly string[] ValidParamTypes = ["string", "number", "boolean", "select", "region", "material", "multiline"];

    private static readonly Regex SlugRegex = new("^[a-z0-9][a-z0-9_-]{1,62}$", RegexOptions.Compiled);
    private static readonly Regex KeyRegex = new("^[A-Za-z_][A-Za-z0-9_]{0,63}$", RegexOptions.Compiled);
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private sealed record OwnerPluginFile(int Version, WorkspacePluginRecord[] Plugins);

    private readonly string _pluginsRoot;
    private readonly object _sync = new();

    public DurablePluginStore(DurableStorageOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();
        _pluginsRoot = Path.Combine(options.StorageRoot, "plugins");
        DurableArtifactStore.EnsurePrivateDirectory(_pluginsRoot);
    }

    public static IReadOnlyList<PluginTemplateSummary> StarterTemplates { get; } = BuildStarterTemplates();

    public WorkspacePluginRecord[] List(Guid ownerId, Guid? projectId = null)
    {
        lock (_sync)
        {
            var items = LoadOwnerLocked(ownerId);
            return items
                .OrderByDescending(p => projectId.HasValue && p.PinnedProjectIds.Contains(projectId.Value))
                .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
    }

    public WorkspacePluginRecord? Find(Guid ownerId, string slug)
    {
        if (string.IsNullOrWhiteSpace(slug)) return null;
        string normalized = slug.Trim().ToLowerInvariant();
        lock (_sync)
        {
            return LoadOwnerLocked(ownerId).FirstOrDefault(p => p.Slug.Equals(normalized, StringComparison.OrdinalIgnoreCase));
        }
    }

    public WorkspacePluginRecord Save(Guid ownerId, WorkspacePluginDefinition definition, Guid? pinToProjectId = null)
    {
        var validated = ValidateDefinition(definition);
        lock (_sync)
        {
            var list = LoadOwnerLocked(ownerId);
            int idx = list.FindIndex(p => p.Slug.Equals(validated.Slug, StringComparison.OrdinalIgnoreCase));
            var now = DateTimeOffset.UtcNow;
            WorkspacePluginRecord saved;
            if (idx >= 0)
            {
                var existing = list[idx];
                var pins = existing.PinnedProjectIds.ToHashSet();
                if (pinToProjectId.HasValue) pins.Add(pinToProjectId.Value);
                saved = existing with
                {
                    Name = validated.Name,
                    Version = validated.Version,
                    Description = validated.Description,
                    Author = validated.Author,
                    Category = validated.Category,
                    Runtime = validated.Runtime,
                    Permissions = validated.Permissions,
                    Parameters = validated.Parameters,
                    WorkflowSteps = validated.WorkflowSteps,
                    PythonScript = validated.PythonScript,
                    Tags = validated.Tags ?? [],
                    Enabled = validated.Enabled,
                    PinnedProjectIds = pins.ToArray(),
                    UpdatedUtc = now,
                    SourceThreadId = validated.SourceThreadId ?? existing.SourceThreadId,
                    SourceThreadTitle = validated.SourceThreadTitle ?? existing.SourceThreadTitle,
                    GoalSummary = validated.GoalSummary ?? existing.GoalSummary,
                };
                list[idx] = saved;
            }
            else
            {
                if (list.Count >= MaxPluginsPerOwner)
                    throw new DurableQuotaException(409, $"You have reached the limit of {MaxPluginsPerOwner} plugins per account. Delete an unused plugin first.");
                saved = new WorkspacePluginRecord(
                    PluginId: Guid.NewGuid(),
                    OwnerId: ownerId,
                    Slug: validated.Slug,
                    Name: validated.Name,
                    Version: validated.Version,
                    Description: validated.Description,
                    Author: validated.Author,
                    Category: validated.Category,
                    Runtime: validated.Runtime,
                    Permissions: validated.Permissions,
                    Parameters: validated.Parameters,
                    WorkflowSteps: validated.WorkflowSteps,
                    PythonScript: validated.PythonScript,
                    Tags: validated.Tags ?? [],
                    Enabled: validated.Enabled,
                    PinnedProjectIds: pinToProjectId.HasValue ? [pinToProjectId.Value] : [],
                    CreatedUtc: now,
                    UpdatedUtc: now,
                    LastRunUtc: null,
                    SourceThreadId: validated.SourceThreadId,
                    SourceThreadTitle: validated.SourceThreadTitle,
                    GoalSummary: validated.GoalSummary);
                list.Add(saved);
            }
            SaveOwnerLocked(ownerId, list);
            return saved;
        }
    }

    public WorkspacePluginRecord InstantiateTemplate(Guid ownerId, string templateId, string? customSlug = null, Guid? pinToProjectId = null)
    {
        var template = StarterTemplates.FirstOrDefault(t => t.TemplateId.Equals(templateId, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"Unknown plugin template '{templateId}'.");
        string slug = string.IsNullOrWhiteSpace(customSlug) ? template.Definition.Slug : customSlug.Trim().ToLowerInvariant();
        lock (_sync)
        {
            var existing = LoadOwnerLocked(ownerId);
            if (string.IsNullOrWhiteSpace(customSlug) && existing.Any(p => p.Slug.Equals(slug, StringComparison.OrdinalIgnoreCase)))
            {
                int suffix = 2;
                while (existing.Any(p => p.Slug.Equals($"{slug}-{suffix}", StringComparison.OrdinalIgnoreCase)))
                    suffix++;
                slug = $"{slug}-{suffix}";
            }
        }
        return Save(ownerId, template.Definition with { Slug = slug }, pinToProjectId);
    }

    public WorkspacePluginRecord Duplicate(Guid ownerId, string sourceSlug, string? newSlug = null, string? newName = null)
    {
        lock (_sync)
        {
            var list = LoadOwnerLocked(ownerId);
            var source = list.FirstOrDefault(p => p.Slug.Equals(sourceSlug.Trim(), StringComparison.OrdinalIgnoreCase))
                ?? throw new KeyNotFoundException($"Plugin '{sourceSlug}' was not found.");
            string slug = string.IsNullOrWhiteSpace(newSlug) ? $"{source.Slug}-copy" : newSlug.Trim().ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(newSlug))
            {
                int n = 2;
                while (list.Any(p => p.Slug.Equals(slug, StringComparison.OrdinalIgnoreCase)))
                    slug = $"{source.Slug}-copy-{n++}";
            }
            else if (list.Any(p => p.Slug.Equals(slug, StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentException($"A plugin with slug '{slug}' already exists.");

            string name = string.IsNullOrWhiteSpace(newName) ? $"{source.Name} (Copy)" : newName.Trim();
            var def = new WorkspacePluginDefinition(
                slug, name, source.Version, source.Description, source.Author,
                source.Category, source.Runtime, source.Permissions,
                source.Parameters, source.WorkflowSteps, source.PythonScript,
                source.Tags, source.Enabled,
                source.SourceThreadId, source.SourceThreadTitle, source.GoalSummary);
            return Save(ownerId, def);
        }
    }

    public WorkspacePluginRecord? AttachThreadProvenance(Guid ownerId, string slug, string threadId, string threadTitle, string? goalSummary)
    {
        if (string.IsNullOrWhiteSpace(slug)) return null;
        lock (_sync)
        {
            var list = LoadOwnerLocked(ownerId);
            int idx = list.FindIndex(p => p.Slug.Equals(slug.Trim(), StringComparison.OrdinalIgnoreCase));
            if (idx < 0) return null;
            list[idx] = list[idx] with
            {
                SourceThreadId = threadId,
                SourceThreadTitle = threadTitle,
                GoalSummary = string.IsNullOrWhiteSpace(goalSummary) ? list[idx].GoalSummary : goalSummary.Trim(),
                UpdatedUtc = DateTimeOffset.UtcNow,
            };
            SaveOwnerLocked(ownerId, list);
            return list[idx];
        }
    }

    public WorkspacePluginRecord SetEnabled(Guid ownerId, string slug, bool enabled)
    {
        lock (_sync)
        {
            var list = LoadOwnerLocked(ownerId);
            int idx = list.FindIndex(p => p.Slug.Equals(slug.Trim(), StringComparison.OrdinalIgnoreCase));
            if (idx < 0) throw new KeyNotFoundException($"Plugin '{slug}' was not found.");
            list[idx] = list[idx] with { Enabled = enabled, UpdatedUtc = DateTimeOffset.UtcNow };
            SaveOwnerLocked(ownerId, list);
            return list[idx];
        }
    }

    public WorkspacePluginRecord SetProjectPin(Guid ownerId, string slug, Guid projectId, bool pinned)
    {
        lock (_sync)
        {
            var list = LoadOwnerLocked(ownerId);
            int idx = list.FindIndex(p => p.Slug.Equals(slug.Trim(), StringComparison.OrdinalIgnoreCase));
            if (idx < 0) throw new KeyNotFoundException($"Plugin '{slug}' was not found.");
            var pins = list[idx].PinnedProjectIds.ToHashSet();
            if (pinned) pins.Add(projectId);
            else pins.Remove(projectId);
            list[idx] = list[idx] with { PinnedProjectIds = pins.ToArray(), UpdatedUtc = DateTimeOffset.UtcNow };
            SaveOwnerLocked(ownerId, list);
            return list[idx];
        }
    }

    public void RecordRun(Guid ownerId, string slug)
    {
        lock (_sync)
        {
            var list = LoadOwnerLocked(ownerId);
            int idx = list.FindIndex(p => p.Slug.Equals(slug.Trim(), StringComparison.OrdinalIgnoreCase));
            if (idx < 0) return;
            list[idx] = list[idx] with { LastRunUtc = DateTimeOffset.UtcNow };
            SaveOwnerLocked(ownerId, list);
        }
    }

    public void Delete(Guid ownerId, string slug)
    {
        lock (_sync)
        {
            var list = LoadOwnerLocked(ownerId);
            int removed = list.RemoveAll(p => p.Slug.Equals(slug.Trim(), StringComparison.OrdinalIgnoreCase));
            if (removed == 0) throw new KeyNotFoundException($"Plugin '{slug}' was not found.");
            SaveOwnerLocked(ownerId, list);
        }
    }

    public byte[] ExportZip(Guid ownerId, string slug)
    {
        var plugin = Find(ownerId, slug) ?? throw new KeyNotFoundException($"Plugin '{slug}' was not found.");
        var def = new WorkspacePluginDefinition(
            plugin.Slug, plugin.Name, plugin.Version, plugin.Description, plugin.Author,
            plugin.Category, plugin.Runtime, plugin.Permissions, plugin.Parameters,
            plugin.WorkflowSteps, plugin.Runtime == "python_sandbox" ? null : plugin.PythonScript,
            plugin.Tags, plugin.Enabled,
            plugin.SourceThreadId, plugin.SourceThreadTitle, plugin.GoalSummary);

        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            WriteZipText(zip, "manifest.json", JsonSerializer.Serialize(def, JsonOptions));
            if (!string.IsNullOrEmpty(plugin.PythonScript))
                WriteZipText(zip, "plugin.py", plugin.PythonScript);
            string goalBlock = !string.IsNullOrWhiteSpace(plugin.GoalSummary)
                ? $"- **Engineering Goal:** {plugin.GoalSummary}\n"
                : "";
            string originBlock = !string.IsNullOrWhiteSpace(plugin.SourceThreadTitle)
                ? $"- **Origin Thread:** {plugin.SourceThreadTitle}\n"
                : "";
            WriteZipText(zip, "README.md",
                $"# {plugin.Name} (`{plugin.Slug}` v{plugin.Version})\n\n" +
                $"{plugin.Description}\n\n" +
                goalBlock + originBlock +
                $"- **Runtime:** `{plugin.Runtime}`\n" +
                $"- **Category:** `{plugin.Category}`\n" +
                $"- **Permissions:** {string.Join(", ", plugin.Permissions)}\n" +
                $"- **Import:** Upload this `.zip` in **04 Agents & Plugins → Plugins → Import .zip**.\n");
        }
        return ms.ToArray();
    }

    public WorkspacePluginRecord ImportZip(Guid ownerId, byte[] zipBytes, Guid? pinToProjectId = null)
    {
        ArgumentNullException.ThrowIfNull(zipBytes);
        if (zipBytes.Length == 0 || zipBytes.Length > MaxZipBytes)
            throw new ArgumentException($"Plugin archive must be non-empty and at most {MaxZipBytes / 1024} KiB.");

        string? manifestJson = null;
        string? scriptText = null;
        using (var ms = new MemoryStream(zipBytes, writable: false))
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Read))
        {
            if (zip.Entries.Count == 0 || zip.Entries.Count > 32)
                throw new InvalidDataException("Plugin archive must contain between 1 and 32 entries.");
            long totalExpanded = 0;
            foreach (var entry in zip.Entries)
            {
                string name = entry.FullName.Replace('\\', '/');
                if (name.StartsWith('/') || name.Contains("..", StringComparison.Ordinal))
                    throw new InvalidDataException("Plugin archive contains an unsafe entry path.");
                if (entry.Length > MaxScriptBytes || (totalExpanded += entry.Length) > MaxZipBytes * 2)
                    throw new InvalidDataException("Plugin archive exceeds safe uncompressed size limits.");
                if (name.Equals("manifest.json", StringComparison.OrdinalIgnoreCase))
                    manifestJson = ReadZipText(entry);
                else if (name.Equals("plugin.py", StringComparison.OrdinalIgnoreCase))
                    scriptText = ReadZipText(entry);
            }
        }
        if (string.IsNullOrWhiteSpace(manifestJson))
            throw new InvalidDataException("Plugin archive is missing manifest.json.");

        var def = JsonSerializer.Deserialize<WorkspacePluginDefinition>(manifestJson, JsonOptions)
            ?? throw new InvalidDataException("Invalid manifest.json in plugin archive.");
        if (!string.IsNullOrEmpty(scriptText))
            def = def with { PythonScript = scriptText };
        return Save(ownerId, def, pinToProjectId);
    }

    public static WorkspacePluginDefinition ValidateDefinition(WorkspacePluginDefinition def)
    {
        ArgumentNullException.ThrowIfNull(def);
        string slug = (def.Slug ?? "").Trim().ToLowerInvariant();
        if (!SlugRegex.IsMatch(slug))
            throw new ArgumentException("Plugin slug must be 2–63 lowercase ASCII letters, digits, '-' or '_' starting with a letter/digit.");
        string name = (def.Name ?? "").Trim();
        if (name.Length is < 2 or > 80)
            throw new ArgumentException("Plugin name must be 2 to 80 characters.");
        string version = string.IsNullOrWhiteSpace(def.Version) ? "1.0.0" : def.Version.Trim();
        if (version.Length > 24) throw new ArgumentException("Plugin version must be at most 24 characters.");
        string description = (def.Description ?? "").Trim();
        if (description.Length > 1000) throw new ArgumentException("Plugin description must be at most 1000 characters.");
        string author = string.IsNullOrWhiteSpace(def.Author) ? "Workspace User" : def.Author.Trim();
        if (author.Length > 64) throw new ArgumentException("Plugin author must be at most 64 characters.");

        string category = string.IsNullOrWhiteSpace(def.Category) ? "workflow" : def.Category.Trim().ToLowerInvariant();
        if (!ValidCategories.Contains(category, StringComparer.Ordinal))
            throw new ArgumentException($"Unsupported plugin category '{category}'. Use: {string.Join(", ", ValidCategories)}.");

        string runtime = string.IsNullOrWhiteSpace(def.Runtime) ? "declarative" : def.Runtime.Trim().ToLowerInvariant();
        if (!ValidRuntimes.Contains(runtime, StringComparer.Ordinal))
            throw new ArgumentException($"Unsupported plugin runtime '{runtime}'. Use: {string.Join(", ", ValidRuntimes)}.");

        var perms = (def.Permissions ?? ["read_model"])
            .Select(p => (p ?? "").Trim().ToLowerInvariant())
            .Where(p => p.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (perms.Length == 0) perms = ["read_model"];
        foreach (string perm in perms)
            if (!ValidPermissions.Contains(perm, StringComparer.Ordinal))
                throw new ArgumentException($"Unknown plugin permission '{perm}'. Allowed: {string.Join(", ", ValidPermissions)}.");

        var parameters = def.Parameters ?? [];
        if (parameters.Length > MaxParameters)
            throw new ArgumentException($"A plugin may declare at most {MaxParameters} parameters.");
        var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var cleanParams = new List<PluginParameterSpec>(parameters.Length);
        foreach (var p in parameters)
        {
            string key = (p.Key ?? "").Trim();
            if (!KeyRegex.IsMatch(key))
                throw new ArgumentException($"Invalid parameter key '{p.Key}'. Use letters, digits, and underscores.");
            if (!seenKeys.Add(key))
                throw new ArgumentException($"Duplicate parameter key '{key}'.");
            string pType = string.IsNullOrWhiteSpace(p.Type) ? "string" : p.Type.Trim().ToLowerInvariant();
            if (!ValidParamTypes.Contains(pType, StringComparer.Ordinal))
                throw new ArgumentException($"Unsupported parameter type '{pType}'.");
            cleanParams.Add(p with
            {
                Key = key,
                Label = string.IsNullOrWhiteSpace(p.Label) ? key : p.Label.Trim(),
                Type = pType,
            });
        }

        var steps = def.WorkflowSteps ?? [];
        if (runtime == "declarative")
        {
            if (steps.Length == 0 || steps.Length > MaxWorkflowSteps)
                throw new ArgumentException($"Declarative plugins must define between 1 and {MaxWorkflowSteps} workflow steps.");
            var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var cleanSteps = new List<PluginWorkflowStep>(steps.Length);
            for (int i = 0; i < steps.Length; i++)
            {
                var s = steps[i];
                string sid = string.IsNullOrWhiteSpace(s.Id) ? $"step_{i + 1}" : s.Id.Trim();
                if (!KeyRegex.IsMatch(sid)) throw new ArgumentException($"Invalid workflow step id '{sid}'.");
                if (!seenIds.Add(sid)) throw new ArgumentException($"Duplicate workflow step id '{sid}'.");
                if (string.IsNullOrWhiteSpace(s.Tool)) throw new ArgumentException($"Workflow step '{sid}' must specify a tool name.");
                cleanSteps.Add(s with
                {
                    Id = sid,
                    Label = string.IsNullOrWhiteSpace(s.Label) ? sid : s.Label.Trim(),
                    Tool = s.Tool.Trim(),
                });
            }
            steps = cleanSteps.ToArray();
        }
        else
        {
            if (string.IsNullOrWhiteSpace(def.PythonScript))
                throw new ArgumentException("Python sandbox plugins require a non-empty PythonScript.");
            if (Encoding.UTF8.GetByteCount(def.PythonScript) > MaxScriptBytes)
                throw new ArgumentException($"Python script exceeds the {MaxScriptBytes / 1024} KiB limit.");
        }

        var tags = (def.Tags ?? [])
            .Select(t => (t ?? "").Trim().ToLowerInvariant())
            .Where(t => t.Length is >= 1 and <= 32)
            .Distinct(StringComparer.Ordinal)
            .Take(12)
            .ToArray();

        string? srcThreadId = string.IsNullOrWhiteSpace(def.SourceThreadId) ? null : def.SourceThreadId.Trim();
        string? srcThreadTitle = string.IsNullOrWhiteSpace(def.SourceThreadTitle) ? null : def.SourceThreadTitle.Trim();
        if (srcThreadTitle != null && srcThreadTitle.Length > 120) srcThreadTitle = srcThreadTitle[..120];
        string? goalSummary = string.IsNullOrWhiteSpace(def.GoalSummary) ? null : def.GoalSummary.Trim();
        if (goalSummary != null && goalSummary.Length > 400) goalSummary = goalSummary[..400];

        return new WorkspacePluginDefinition(
            slug, name, version, description, author, category, runtime,
            perms, cleanParams.ToArray(), steps, def.PythonScript, tags, def.Enabled,
            srcThreadId, srcThreadTitle, goalSummary);
    }

    private string OwnerPluginsPath(Guid ownerId)
    {
        string dir = Path.Combine(_pluginsRoot, ownerId.ToString("N"));
        DurableArtifactStore.EnsurePrivateDirectory(dir);
        return Path.Combine(dir, "plugins.json");
    }

    private List<WorkspacePluginRecord> LoadOwnerLocked(Guid ownerId)
    {
        string path = OwnerPluginsPath(ownerId);
        if (!File.Exists(path)) return [];
        var file = JsonSerializer.Deserialize<OwnerPluginFile>(File.ReadAllText(path), JsonOptions)
            ?? throw new InvalidDataException("Invalid workspace plugins registry.");
        if (file.Version != 1) throw new InvalidDataException($"Unsupported plugin registry version {file.Version}.");
        return (file.Plugins ?? []).ToList();
    }

    private void SaveOwnerLocked(Guid ownerId, List<WorkspacePluginRecord> list)
    {
        string path = OwnerPluginsPath(ownerId);
        DurableArtifactStore.WriteJsonAtomically(path, new OwnerPluginFile(1, list.ToArray()), JsonOptions);
    }

    private static void WriteZipText(ZipArchive zip, string entryName, string text)
    {
        var entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        writer.Write(text);
    }

    private static string ReadZipText(ZipArchiveEntry entry)
    {
        using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private static Dictionary<string, JsonElement> Args(params (string Key, object Value)[] pairs)
    {
        var dict = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var (k, v) in pairs)
            dict[k] = JsonSerializer.SerializeToElement(v, JsonOptions);
        return dict;
    }

    private static PluginTemplateSummary[] BuildStarterTemplates()
    {
        var t1 = new WorkspacePluginDefinition(
            Slug: "calculix-preflight-audit",
            Name: "CalculiX Pre-Flight Deck Audit",
            Version: "1.0.0",
            Description: "Inspects the active model summary, exports the CalculiX .inp deck, and runs static card linting (missing materials, rigid-body modes, shell/composite checks, estimated DOFs).",
            Author: "Mustelem Platform",
            Category: "calculix",
            Runtime: "declarative",
            Permissions: ["read_model"],
            Parameters:
            [
                new("includeDeckPreview", "Include deck preview", "boolean", "false", "Attach the first 40 lines of the exported .inp deck in the output.")
            ],
            WorkflowSteps:
            [
                new("summary", "Inspect active workspace summary", "workspace_get_summary", Args()),
                new("lint", "Run CalculiX deck static linter", "calculix_lint_deck", Args(("useActiveModel", true))),
            ],
            Tags: ["calculix", "lint", "qa"]);

        var t2 = new WorkspacePluginDefinition(
            Slug: "parametric-material-solve",
            Name: "Parametric Material Update & Solve",
            Version: "1.0.0",
            Description: "Updates an isotropic material's Young's modulus and Poisson's ratio, lints the CalculiX deck, optionally runs a hosted solve, and queries displacement/stress extrema.",
            Author: "Mustelem Platform",
            Category: "workflow",
            Runtime: "declarative",
            Permissions: ["read_model", "mutate_model", "run_solver", "read_results"],
            Parameters:
            [
                new("materialName", "Material name", "material", "Steel", "Target material to create or update.", Required: true),
                new("youngsModulus", "Young's modulus (E)", "number", "210000", "Elastic modulus in model pressure units.", "MPa", Min: 1, Required: true),
                new("poissonsRatio", "Poisson's ratio (nu)", "number", "0.3", "Must be in (-1, 0.5).", null, Min: 0, Max: 0.499, Required: true),
                new("jobName", "Solver job name", "string", "Plugin_Parametric_Solve", "Name recorded for the hosted CalculiX run.")
            ],
            WorkflowSteps:
            [
                new("update_mat", "Update material elasticity", "workspace_set_material",
                    Args(("name", "{{materialName}}"), ("youngsModulus", "{{youngsModulus}}"), ("poissonsRatio", "{{poissonsRatio}}"))),
                new("lint", "Validate updated CalculiX deck", "calculix_lint_deck", Args(("useActiveModel", true))),
                new("solve", "Run hosted CalculiX solver", "workspace_run_calculix", Args(("jobName", "{{jobName}}"), ("waitForCompletion", true))),
                new("open_res", "Attach solver FRD/DAT results", "workspace_open_job_results", Args(("jobId", "{{steps.solve.jobId}}"))),
                new("query", "Query displacement & stress extrema", "workspace_query_results", Args(("includeFieldStats", true)))
            ],
            Tags: ["parametric", "calculix", "automation"]);

        var t3 = new WorkspacePluginDefinition(
            Slug: "python-deck-inspector",
            Name: "Python CalculiX Deck & Safety Check",
            Version: "1.0.0",
            Description: "Sandboxed Python plugin using the built-in mustelem SDK to export the active .inp deck, lint CalculiX cards, and compute custom KPIs & engineering margins.",
            Author: "Mustelem Platform",
            Category: "experimental",
            Runtime: "python_sandbox",
            Permissions: ["read_model", "read_results"],
            Parameters:
            [
                new("yieldStress", "Allowable yield stress", "number", "235", "Reference yield stress for Von Mises margin-of-safety calculation.", "MPa", Min: 1, Required: true),
                new("targetFactor", "Target safety factor", "number", "1.5", "Minimum required factor of safety.", null, Min: 0.1, Required: true)
            ],
            WorkflowSteps: [],
            PythonScript: """
                # Sandboxed Mustelem Python Plugin (uses the built-in `mustelem` bridge)
                yield_stress = float(mustelem.params.get("yieldStress", 235.0))
                target_fos = float(mustelem.params.get("targetFactor", 1.5))

                summary = mustelem.call_tool("workspace_get_summary", {})
                mustelem.log(f"Project: {summary.get('projectName')} (rev {summary.get('revision')})")

                lint = mustelem.call_tool("calculix_lint_deck", {"useActiveModel": True})
                mustelem.log(f"CalculiX lint: valid={lint.get('valid')}, errors={len(lint.get('errors', []))}, warnings={len(lint.get('warnings', []))}, est_dofs={lint.get('estimatedDofs')}")
                mustelem.set_output("lintValid", lint.get("valid"))
                mustelem.set_output("estimatedDofs", lint.get("estimatedDofs"))
                mustelem.set_output("cardCounts", lint.get("cardCounts", {}))

                results = mustelem.call_tool("workspace_query_results", {"includeFieldStats": True})
                mises_max = None
                for field in results.get("fields", []):
                    if field.get("name") == "STRESS" and field.get("component") == "MISES":
                        mises_max = field.get("max")
                        break

                if mises_max is not None and mises_max > 0:
                    fos = yield_stress / mises_max
                    mustelem.log(f"Peak von Mises = {mises_max:.4g}, FoS = {fos:.3f} (target >= {target_fos})")
                    mustelem.set_output("peakVonMises", round(mises_max, 6))
                    mustelem.set_output("factorOfSafety", round(fos, 4))
                    mustelem.set_output("meetsTargetSafetyFactor", fos >= target_fos)
                else:
                    mustelem.log("No STRESS/MISES result field attached yet — deck audit completed.")
                    mustelem.set_output("meetsTargetSafetyFactor", None)
                """,
            Tags: ["python", "sdk", "calculix", "postprocess"]);

        var t4 = new WorkspacePluginDefinition(
            Slug: "composite-angle-regeneration",
            Name: "Composite Parameter Regeneration & Failure Audit",
            Version: "1.0.0",
            Description: "Regenerates model parameters (e.g. laminate ply angle or thickness), lints the updated composite CalculiX deck, and summarizes shell/composite configuration.",
            Author: "Mustelem Platform",
            Category: "workflow",
            Runtime: "declarative",
            Permissions: ["read_model", "mutate_model"],
            Parameters:
            [
                new("overrides", "Parameter overrides", "multiline", "PlyA=45", "Semicolon or newline-separated NAME=VALUE overrides (e.g. PlyT=0.5; PlyA=45).", Required: true)
            ],
            WorkflowSteps:
            [
                new("regen", "Regenerate model parameters", "workspace_regenerate_parameters", Args(("overrides", "{{overrides}}"))),
                new("lint", "Validate composite CalculiX deck", "calculix_lint_deck", Args(("useActiveModel", true))),
                new("summary", "Capture updated workspace summary", "workspace_get_summary", Args())
            ],
            Tags: ["composites", "parameters", "workflow"]);

        return
        [
            new(t1.Slug, t1.Name, t1.Category, t1.Runtime, t1.Description, t1.Permissions, t1.Tags ?? [], t1),
            new(t2.Slug, t2.Name, t2.Category, t2.Runtime, t2.Description, t2.Permissions, t2.Tags ?? [], t2),
            new(t3.Slug, t3.Name, t3.Category, t3.Runtime, t3.Description, t3.Permissions, t3.Tags ?? [], t3),
            new(t4.Slug, t4.Name, t4.Category, t4.Runtime, t4.Description, t4.Permissions, t4.Tags ?? [], t4),
        ];
    }
}

// =========================================================================
// 2. SCOPED PERSONAL ACCESS TOKENS (FOR MCP & EXTERNAL CODING AGENTS)
// =========================================================================

public sealed record ApiTokenSummary(
    Guid TokenId,
    string Name,
    string Prefix,
    string[] Scopes,
    Guid? ProjectId,
    DateTimeOffset CreatedUtc,
    DateTimeOffset? ExpiresUtc,
    DateTimeOffset? LastUsedUtc,
    bool Revoked);

public sealed record ApiTokenIssued(string Token, ApiTokenSummary Summary);

public sealed record ResolvedApiToken(Guid TokenId, Guid OwnerId, string Username, string[] Scopes, Guid? ProjectId);

public sealed class DurableApiTokenStore
{
    public const int MaxTokensPerOwner = 32;
    public static readonly string[] ValidScopes = ["read", "write", "solve", "plugins"];

    private sealed record TokenRecord(
        Guid TokenId,
        Guid OwnerId,
        string Name,
        string Prefix,
        string TokenSha256,
        string[] Scopes,
        Guid? ProjectId,
        DateTimeOffset CreatedUtc,
        DateTimeOffset? ExpiresUtc,
        DateTimeOffset? LastUsedUtc,
        bool Revoked);

    private sealed record TokenFile(int Version, TokenRecord[] Tokens);

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly string _tokensPath;
    private readonly DurableOwnerStore _owners;
    private readonly object _sync = new();
    private readonly List<TokenRecord> _tokens = [];

    public DurableApiTokenStore(DurableStorageOptions options, DurableOwnerStore owners)
    {
        ArgumentNullException.ThrowIfNull(options);
        _owners = owners ?? throw new ArgumentNullException(nameof(owners));
        string authRoot = Path.Combine(options.StorageRoot, "auth");
        DurableArtifactStore.EnsurePrivateDirectory(authRoot);
        _tokensPath = Path.Combine(authRoot, "api-tokens.json");
        Load();
    }

    public ApiTokenSummary[] List(Guid ownerId)
    {
        lock (_sync)
        {
            return _tokens
                .Where(t => t.OwnerId == ownerId && !t.Revoked)
                .OrderByDescending(t => t.CreatedUtc)
                .Select(ToSummary)
                .ToArray();
        }
    }

    public ApiTokenIssued Issue(Guid ownerId, string name, string[]? scopes = null, Guid? projectId = null, int? expiresInDays = 90)
    {
        string cleanName = (name ?? "").Trim();
        if (cleanName.Length is < 2 or > 64)
            throw new ArgumentException("Token name must be 2 to 64 characters.");

        var normalizedScopes = (scopes is { Length: > 0 } ? scopes : ValidScopes)
            .Select(s => (s ?? "").Trim().ToLowerInvariant())
            .Where(s => s.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (normalizedScopes.Length == 0) normalizedScopes = ["read"];
        foreach (string s in normalizedScopes)
            if (!ValidScopes.Contains(s, StringComparer.Ordinal))
                throw new ArgumentException($"Unsupported token scope '{s}'. Allowed: {string.Join(", ", ValidScopes)}.");

        if (expiresInDays.HasValue && (expiresInDays.Value < 1 || expiresInDays.Value > 365))
            throw new ArgumentException("Token expiration must be between 1 and 365 days.");

        lock (_sync)
        {
            if (_owners.FindOwner(ownerId) == null)
                throw new DurableAuthException(401, "Account not found.");
            int activeCount = _tokens.Count(t => t.OwnerId == ownerId && !t.Revoked);
            if (activeCount >= MaxTokensPerOwner)
                throw new DurableQuotaException(409, $"You have reached the limit of {MaxTokensPerOwner} active API tokens. Revoke an unused token first.");

            byte[] secret = RandomNumberGenerator.GetBytes(32);
            string rawToken = "mst_" + Convert.ToBase64String(secret).Replace('+', '-').Replace('/', '_').TrimEnd('=');
            string prefix = rawToken[..12];
            string hash = DurableOwnerStore.HashToken(rawToken);
            var now = DateTimeOffset.UtcNow;
            var record = new TokenRecord(
                TokenId: Guid.NewGuid(),
                OwnerId: ownerId,
                Name: cleanName,
                Prefix: prefix,
                TokenSha256: hash,
                Scopes: normalizedScopes,
                ProjectId: projectId,
                CreatedUtc: now,
                ExpiresUtc: expiresInDays.HasValue ? now.AddDays(expiresInDays.Value) : null,
                LastUsedUtc: null,
                Revoked: false);
            _tokens.Add(record);
            PersistLocked();
            return new ApiTokenIssued(rawToken, ToSummary(record));
        }
    }

    public ResolvedApiToken? Resolve(string? rawToken)
    {
        if (string.IsNullOrWhiteSpace(rawToken)) return null;
        string trimmed = rawToken.Trim();
        if (!trimmed.StartsWith("mst_", StringComparison.Ordinal) && !trimmed.StartsWith("ppm_", StringComparison.Ordinal)) return null;
        string hash = DurableOwnerStore.HashToken(trimmed);
        lock (_sync)
        {
            int idx = _tokens.FindIndex(t => t.TokenSha256.Equals(hash, StringComparison.Ordinal));
            if (idx < 0) return null;
            var rec = _tokens[idx];
            if (rec.Revoked || (rec.ExpiresUtc.HasValue && rec.ExpiresUtc.Value <= DateTimeOffset.UtcNow))
                return null;
            var owner = _owners.FindOwner(rec.OwnerId);
            if (owner == null) return null;
            var now = DateTimeOffset.UtcNow;
            if (!rec.LastUsedUtc.HasValue || (now - rec.LastUsedUtc.Value) > TimeSpan.FromMinutes(1))
            {
                _tokens[idx] = rec with { LastUsedUtc = now };
                PersistLocked();
            }
            return new ResolvedApiToken(rec.TokenId, rec.OwnerId, owner.Username, rec.Scopes, rec.ProjectId);
        }
    }

    public void Revoke(Guid ownerId, Guid tokenId)
    {
        lock (_sync)
        {
            int idx = _tokens.FindIndex(t => t.TokenId == tokenId && t.OwnerId == ownerId && !t.Revoked);
            if (idx < 0) throw new KeyNotFoundException("API token not found.");
            _tokens[idx] = _tokens[idx] with { Revoked = true };
            PersistLocked();
        }
    }

    private void Load()
    {
        if (!File.Exists(_tokensPath)) return;
        var file = JsonSerializer.Deserialize<TokenFile>(File.ReadAllText(_tokensPath), JsonOptions)
            ?? throw new InvalidDataException("Invalid API token registry.");
        if (file.Version != 1) throw new InvalidDataException($"Unsupported API token registry version {file.Version}.");
        _tokens.Clear();
        _tokens.AddRange(file.Tokens ?? []);
    }

    private void PersistLocked()
        => DurableArtifactStore.WriteJsonAtomically(_tokensPath, new TokenFile(1, _tokens.ToArray()), JsonOptions);

    private static ApiTokenSummary ToSummary(TokenRecord r)
        => new(r.TokenId, r.Name, r.Prefix, r.Scopes, r.ProjectId, r.CreatedUtc, r.ExpiresUtc, r.LastUsedUtc, r.Revoked);
}

// =========================================================================
// 3. ENCRYPTED OWNER AI PROVIDER CONNECTIONS (BYOK: OPENAI/CLAUDE/GEMINI/LOCAL)
// =========================================================================

public sealed record AiProviderConnectionSummary(
    Guid ConnectionId,
    string Name,
    string Provider,                 // openai | anthropic | gemini | openai_compatible | mock_test
    string BaseUrl,
    string Model,
    bool HasApiKey,
    string? MaskedApiKey,
    bool IsDefault,
    bool RequireApprovalForMutations,
    DateTimeOffset CreatedUtc,
    DateTimeOffset UpdatedUtc);

public sealed record AiProviderConnectionSaveRequest(
    Guid? ConnectionId,
    string Name,
    string Provider,
    string? BaseUrl,
    string Model,
    string? ApiKey,
    bool IsDefault = false,
    bool RequireApprovalForMutations = true);

public sealed record ResolvedAiProviderConnection(
    Guid ConnectionId,
    Guid OwnerId,
    string Name,
    string Provider,
    string BaseUrl,
    string Model,
    string? ApiKey,
    bool RequireApprovalForMutations);

public sealed class DurableAiProviderStore
{
    public const int MaxConnectionsPerOwner = 16;
    public static readonly string[] ValidProviders =
        ["openai", "anthropic", "gemini", "openai_compatible", "codex_cli", "claude_code_cli", "gemini_cli", "mock_test"];

    private sealed record ProviderRecord(
        Guid ConnectionId,
        Guid OwnerId,
        string Name,
        string Provider,
        string BaseUrl,
        string Model,
        string? EncryptedApiKeyBase64,
        string? KeyNonceBase64,
        string? KeyTagBase64,
        string? MaskedApiKey,
        bool IsDefault,
        bool RequireApprovalForMutations,
        DateTimeOffset CreatedUtc,
        DateTimeOffset UpdatedUtc);

    private sealed record ProviderFile(int Version, ProviderRecord[] Connections);

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly string _providersPath;
    private readonly byte[] _sealKey;
    private readonly object _sync = new();
    private readonly List<ProviderRecord> _records = [];

    public DurableAiProviderStore(DurableStorageOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        string authRoot = Path.Combine(options.StorageRoot, "auth");
        DurableArtifactStore.EnsurePrivateDirectory(authRoot);
        _providersPath = Path.Combine(authRoot, "ai-providers.json");
        _sealKey = LoadOrCreateSealKey(Path.Combine(authRoot, ".provider-seal.key"));
        Load();
    }

    public AiProviderConnectionSummary[] List(Guid ownerId)
    {
        lock (_sync)
        {
            return _records
                .Where(r => r.OwnerId == ownerId)
                .OrderByDescending(r => r.IsDefault)
                .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
                .Select(ToSummary)
                .ToArray();
        }
    }

    public AiProviderConnectionSummary Save(Guid ownerId, AiProviderConnectionSaveRequest req, bool allowMockTestProvider = false)
    {
        ArgumentNullException.ThrowIfNull(req);
        string name = (req.Name ?? "").Trim();
        if (name.Length is < 2 or > 64)
            throw new ArgumentException("Connection name must be 2 to 64 characters.");
        string provider = (req.Provider ?? "").Trim().ToLowerInvariant();
        if (!ValidProviders.Contains(provider, StringComparer.Ordinal))
            throw new ArgumentException($"Unsupported AI provider '{provider}'. Allowed: openai, anthropic, gemini, openai_compatible.");
        if (provider == "mock_test" && !allowMockTestProvider)
            throw new ArgumentException("The test AI provider is disabled on this server.");

        string model = (req.Model ?? "").Trim();
        if (model.Length is < 1 or > 128)
            throw new ArgumentException("Model name must be 1 to 128 characters.");

        string baseUrl = ResolveBaseUrl(provider, req.BaseUrl);

        lock (_sync)
        {
            var now = DateTimeOffset.UtcNow;
            int idx = req.ConnectionId.HasValue
                ? _records.FindIndex(r => r.ConnectionId == req.ConnectionId.Value && r.OwnerId == ownerId)
                : -1;

            string? enc = null, nonce = null, tag = null, masked = null;
            if (!string.IsNullOrWhiteSpace(req.ApiKey))
            {
                string rawKey = req.ApiKey.Trim();
                if (rawKey.Length > 512) throw new ArgumentException("API key is too long.");
                (enc, nonce, tag) = SealSecret(rawKey);
                masked = MaskSecret(rawKey);
            }
            else if (idx >= 0)
            {
                // Keep previously sealed key on update when left blank
                enc = _records[idx].EncryptedApiKeyBase64;
                nonce = _records[idx].KeyNonceBase64;
                tag = _records[idx].KeyTagBase64;
                masked = _records[idx].MaskedApiKey;
            }
            else if (provider is "openai" or "anthropic" or "gemini")
            {
                throw new ArgumentException($"An API key is required for provider '{provider}'.");
            }

            bool ownerHasAny = _records.Any(r => r.OwnerId == ownerId);
            bool makeDefault = req.IsDefault || !ownerHasAny;
            if (makeDefault)
            {
                for (int i = 0; i < _records.Count; i++)
                    if (_records[i].OwnerId == ownerId && _records[i].IsDefault)
                        _records[i] = _records[i] with { IsDefault = false };
            }

            ProviderRecord saved;
            if (idx >= 0)
            {
                saved = _records[idx] with
                {
                    Name = name,
                    Provider = provider,
                    BaseUrl = baseUrl,
                    Model = model,
                    EncryptedApiKeyBase64 = enc,
                    KeyNonceBase64 = nonce,
                    KeyTagBase64 = tag,
                    MaskedApiKey = masked,
                    IsDefault = makeDefault,
                    RequireApprovalForMutations = req.RequireApprovalForMutations,
                    UpdatedUtc = now,
                };
                _records[idx] = saved;
            }
            else
            {
                int ownerCount = _records.Count(r => r.OwnerId == ownerId);
                if (ownerCount >= MaxConnectionsPerOwner)
                    throw new DurableQuotaException(409, $"You have reached the limit of {MaxConnectionsPerOwner} AI provider connections.");
                saved = new ProviderRecord(
                    ConnectionId: Guid.NewGuid(),
                    OwnerId: ownerId,
                    Name: name,
                    Provider: provider,
                    BaseUrl: baseUrl,
                    Model: model,
                    EncryptedApiKeyBase64: enc,
                    KeyNonceBase64: nonce,
                    KeyTagBase64: tag,
                    MaskedApiKey: masked,
                    IsDefault: makeDefault,
                    RequireApprovalForMutations: req.RequireApprovalForMutations,
                    CreatedUtc: now,
                    UpdatedUtc: now);
                _records.Add(saved);
            }
            PersistLocked();
            return ToSummary(saved);
        }
    }

    public ResolvedAiProviderConnection? Resolve(Guid ownerId, Guid? connectionId = null)
    {
        lock (_sync)
        {
            ProviderRecord? rec = connectionId.HasValue
                ? _records.FirstOrDefault(r => r.OwnerId == ownerId && r.ConnectionId == connectionId.Value)
                : _records.FirstOrDefault(r => r.OwnerId == ownerId && r.IsDefault)
                  ?? _records.FirstOrDefault(r => r.OwnerId == ownerId);
            if (rec == null) return null;
            string? key = rec.EncryptedApiKeyBase64 != null && rec.KeyNonceBase64 != null && rec.KeyTagBase64 != null
                ? UnsealSecret(rec.EncryptedApiKeyBase64, rec.KeyNonceBase64, rec.KeyTagBase64)
                : null;
            return new ResolvedAiProviderConnection(
                rec.ConnectionId, rec.OwnerId, rec.Name, rec.Provider,
                rec.BaseUrl, rec.Model, key, rec.RequireApprovalForMutations);
        }
    }

    public void Delete(Guid ownerId, Guid connectionId)
    {
        lock (_sync)
        {
            int removed = _records.RemoveAll(r => r.OwnerId == ownerId && r.ConnectionId == connectionId);
            if (removed == 0) throw new KeyNotFoundException("AI provider connection not found.");
            PersistLocked();
        }
    }

    private static string ResolveBaseUrl(string provider, string? rawUrl)
    {
        if (provider is "codex_cli" or "claude_code_cli" or "gemini_cli")
            return $"local-cli://{provider}";

        string url = string.IsNullOrWhiteSpace(rawUrl)
            ? provider switch
            {
                "openai" => "https://api.openai.com/v1",
                "anthropic" => "https://api.anthropic.com/v1",
                "gemini" => "https://generativelanguage.googleapis.com/v1beta",
                "mock_test" => "http://localhost/mock-ai",
                _ => throw new ArgumentException("OpenAI-compatible providers require a base URL (e.g. http://localhost:11434/v1).")
            }
            : rawUrl.Trim().TrimEnd('/');

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
            throw new ArgumentException("Provider base URL must be a valid http(s) URL.");
        if (uri.Scheme == Uri.UriSchemeHttp &&
            provider != "mock_test" &&
            !uri.IsLoopback)
            throw new ArgumentException("Remote AI provider URLs must use HTTPS (HTTP is permitted only for localhost endpoints).");
        return url;
    }

    private (string Cipher, string Nonce, string Tag) SealSecret(string plaintext)
    {
        byte[] plainBytes = Encoding.UTF8.GetBytes(plaintext);
        byte[] nonce = RandomNumberGenerator.GetBytes(12);
        byte[] cipher = new byte[plainBytes.Length];
        byte[] tag = new byte[16];
        using var aes = new AesGcm(_sealKey, 16);
        aes.Encrypt(nonce, plainBytes, cipher, tag);
        return (Convert.ToBase64String(cipher), Convert.ToBase64String(nonce), Convert.ToBase64String(tag));
    }

    private string UnsealSecret(string cipherB64, string nonceB64, string tagB64)
    {
        byte[] cipher = Convert.FromBase64String(cipherB64);
        byte[] nonce = Convert.FromBase64String(nonceB64);
        byte[] tag = Convert.FromBase64String(tagB64);
        byte[] plain = new byte[cipher.Length];
        using var aes = new AesGcm(_sealKey, 16);
        aes.Decrypt(nonce, cipher, tag, plain);
        return Encoding.UTF8.GetString(plain);
    }

    private static string MaskSecret(string secret)
    {
        if (secret.Length <= 8) return "••••••••";
        return $"{secret[..4]}…{secret[^4..]}";
    }

    private static byte[] LoadOrCreateSealKey(string path)
    {
        if (File.Exists(path))
        {
            byte[] existing = File.ReadAllBytes(path);
            if (existing.Length == 32) return existing;
        }
        byte[] key = RandomNumberGenerator.GetBytes(32);
        string tmp = path + ".tmp";
        File.WriteAllBytes(tmp, key);
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(tmp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        File.Move(tmp, path, overwrite: true);
        return key;
    }

    private void Load()
    {
        if (!File.Exists(_providersPath)) return;
        var file = JsonSerializer.Deserialize<ProviderFile>(File.ReadAllText(_providersPath), JsonOptions)
            ?? throw new InvalidDataException("Invalid AI provider registry.");
        if (file.Version != 1) throw new InvalidDataException($"Unsupported AI provider registry version {file.Version}.");
        _records.Clear();
        _records.AddRange(file.Connections ?? []);
    }

    private void PersistLocked()
        => DurableArtifactStore.WriteJsonAtomically(_providersPath, new ProviderFile(1, _records.ToArray()), JsonOptions);

    private static AiProviderConnectionSummary ToSummary(ProviderRecord r)
        => new(r.ConnectionId, r.Name, r.Provider, r.BaseUrl, r.Model,
            HasApiKey: r.EncryptedApiKeyBase64 != null, r.MaskedApiKey,
            r.IsDefault, r.RequireApprovalForMutations, r.CreatedUtc, r.UpdatedUtc);
}

// =========================================================================
// 4. DURABLE AGENT THREADS & THREAD-TO-PLUGIN PROMOTION
// =========================================================================

public sealed record AgentThreadToolTrace(
    string ToolName,
    string Status,
    JsonElement? Arguments = null,
    JsonElement? Result = null,
    string? Error = null);

public sealed record AgentThreadMessage(
    Guid MessageId,
    string Role,                      // user | assistant
    string Content,
    DateTimeOffset CreatedUtc,
    AgentThreadToolTrace[]? ToolTraces = null);

public sealed record AgentThreadRecord(
    Guid ThreadId,
    Guid OwnerId,
    Guid? ProjectId,
    string AgentTab,                  // codex | claude | api | gemini
    string Title,
    string Goal,
    AgentThreadMessage[] Messages,
    string[] GeneratedPluginSlugs,
    DateTimeOffset CreatedUtc,
    DateTimeOffset UpdatedUtc);

public sealed class DurableAgentThreadStore
{
    public const int MaxThreadsPerOwner = 100;
    public const int MaxMessagesPerThread = 200;
    public static readonly string[] ValidAgentTabs = ["codex", "claude", "api", "gemini"];

    private sealed record OwnerThreadFile(int Version, AgentThreadRecord[] Threads);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private static readonly HashSet<string> MetaPluginTools = new(StringComparer.OrdinalIgnoreCase)
    {
        "plugin_list", "plugin_save", "plugin_run"
    };

    private readonly string _threadsRoot;
    private readonly object _sync = new();

    public DurableAgentThreadStore(DurableStorageOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();
        _threadsRoot = Path.Combine(options.StorageRoot, "threads");
        DurableArtifactStore.EnsurePrivateDirectory(_threadsRoot);
    }

    public AgentThreadRecord[] List(Guid ownerId, string? agentTab = null, Guid? projectId = null)
    {
        string? tabFilter = string.IsNullOrWhiteSpace(agentTab) ? null : NormalizeAgentTab(agentTab);
        lock (_sync)
        {
            return LoadOwnerLocked(ownerId)
                .Where(t => tabFilter == null || t.AgentTab.Equals(tabFilter, StringComparison.Ordinal))
                .Where(t => !projectId.HasValue || t.ProjectId == projectId.Value || !t.ProjectId.HasValue)
                .OrderByDescending(t => t.UpdatedUtc)
                .ToArray();
        }
    }

    public AgentThreadRecord? Find(Guid ownerId, Guid threadId)
    {
        lock (_sync)
        {
            return LoadOwnerLocked(ownerId).FirstOrDefault(t => t.ThreadId == threadId);
        }
    }

    public AgentThreadRecord Create(Guid ownerId, Guid? projectId, string agentTab, string? title = null, string? goal = null)
    {
        string tab = NormalizeAgentTab(agentTab);
        string cleanTitle = string.IsNullOrWhiteSpace(title) ? "New thread" : TruncateClean(title, 80);
        string cleanGoal = string.IsNullOrWhiteSpace(goal) ? "" : TruncateClean(goal, 360);
        var now = DateTimeOffset.UtcNow;

        lock (_sync)
        {
            var list = LoadOwnerLocked(ownerId);
            if (list.Count >= MaxThreadsPerOwner)
            {
                // Prune oldest empty thread first before throwing quota error
                int emptyIdx = list
                    .Select((t, i) => (t, i))
                    .Where(x => x.t.Messages.Length == 0)
                    .OrderBy(x => x.t.UpdatedUtc)
                    .Select(x => x.i)
                    .DefaultIfEmpty(-1)
                    .First();
                if (emptyIdx >= 0) list.RemoveAt(emptyIdx);
                else throw new DurableQuotaException(409, $"You have reached the limit of {MaxThreadsPerOwner} agent threads. Delete an older thread first.");
            }

            var created = new AgentThreadRecord(
                ThreadId: Guid.NewGuid(),
                OwnerId: ownerId,
                ProjectId: projectId,
                AgentTab: tab,
                Title: cleanTitle,
                Goal: cleanGoal,
                Messages: [],
                GeneratedPluginSlugs: [],
                CreatedUtc: now,
                UpdatedUtc: now);
            list.Add(created);
            SaveOwnerLocked(ownerId, list);
            return created;
        }
    }

    public AgentThreadRecord Update(Guid ownerId, Guid threadId, string? title, string? goal)
    {
        lock (_sync)
        {
            var list = LoadOwnerLocked(ownerId);
            int idx = list.FindIndex(t => t.ThreadId == threadId);
            if (idx < 0) throw new KeyNotFoundException("Agent thread not found.");
            var cur = list[idx];
            string nextTitle = string.IsNullOrWhiteSpace(title) ? cur.Title : TruncateClean(title, 80);
            string nextGoal = goal == null ? cur.Goal : TruncateClean(goal, 360);
            var updated = cur with { Title = nextTitle, Goal = nextGoal, UpdatedUtc = DateTimeOffset.UtcNow };
            list[idx] = updated;
            SaveOwnerLocked(ownerId, list);
            return updated;
        }
    }

    public AgentThreadRecord AppendTurn(
        Guid ownerId,
        Guid threadId,
        string? userPrompt,
        string? assistantReply,
        AgentThreadToolTrace[]? traces = null,
        string[]? linkedPluginSlugs = null)
    {
        lock (_sync)
        {
            var list = LoadOwnerLocked(ownerId);
            int idx = list.FindIndex(t => t.ThreadId == threadId);
            if (idx < 0) throw new KeyNotFoundException("Agent thread not found.");
            var cur = list[idx];
            var now = DateTimeOffset.UtcNow;
            var msgs = cur.Messages.ToList();

            string nextTitle = cur.Title;
            string nextGoal = cur.Goal;

            if (!string.IsNullOrWhiteSpace(userPrompt))
            {
                string trimmedPrompt = userPrompt.Trim();
                msgs.Add(new AgentThreadMessage(Guid.NewGuid(), "user", trimmedPrompt, now, null));
                if (string.Equals(nextTitle, "New thread", StringComparison.OrdinalIgnoreCase))
                    nextTitle = DeriveThreadTitle(trimmedPrompt);
                if (string.IsNullOrWhiteSpace(nextGoal))
                    nextGoal = TruncateClean(trimmedPrompt, 280);
            }

            var slugs = cur.GeneratedPluginSlugs.ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (linkedPluginSlugs != null)
            {
                foreach (string s in linkedPluginSlugs)
                    if (!string.IsNullOrWhiteSpace(s)) slugs.Add(s.Trim().ToLowerInvariant());
            }

            if (traces != null)
            {
                foreach (var tr in traces)
                {
                    if (tr.ToolName.Equals("plugin_save", StringComparison.OrdinalIgnoreCase) &&
                        tr.Status.Equals("executed", StringComparison.OrdinalIgnoreCase))
                    {
                        string? extracted = TryExtractSavedPluginSlug(tr);
                        if (!string.IsNullOrWhiteSpace(extracted)) slugs.Add(extracted);
                    }
                }
            }

            if (!string.IsNullOrWhiteSpace(assistantReply) || (traces is { Length: > 0 }))
            {
                msgs.Add(new AgentThreadMessage(
                    Guid.NewGuid(),
                    "assistant",
                    (assistantReply ?? "").Trim(),
                    now.AddMilliseconds(1),
                    traces is { Length: > 0 } ? traces : null));
            }

            if (msgs.Count > MaxMessagesPerThread)
                msgs = msgs.Skip(msgs.Count - MaxMessagesPerThread).ToList();

            var updated = cur with
            {
                Title = nextTitle,
                Goal = nextGoal,
                Messages = msgs.ToArray(),
                GeneratedPluginSlugs = slugs.OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToArray(),
                UpdatedUtc = now,
            };
            list[idx] = updated;
            SaveOwnerLocked(ownerId, list);
            return updated;
        }
    }

    public AgentThreadRecord LinkPlugin(Guid ownerId, Guid threadId, string pluginSlug)
    {
        if (string.IsNullOrWhiteSpace(pluginSlug)) throw new ArgumentException("Plugin slug is required.");
        lock (_sync)
        {
            var list = LoadOwnerLocked(ownerId);
            int idx = list.FindIndex(t => t.ThreadId == threadId);
            if (idx < 0) throw new KeyNotFoundException("Agent thread not found.");
            var cur = list[idx];
            var slugs = cur.GeneratedPluginSlugs.ToHashSet(StringComparer.OrdinalIgnoreCase);
            slugs.Add(pluginSlug.Trim().ToLowerInvariant());
            var updated = cur with
            {
                GeneratedPluginSlugs = slugs.OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToArray(),
                UpdatedUtc = DateTimeOffset.UtcNow,
            };
            list[idx] = updated;
            SaveOwnerLocked(ownerId, list);
            return updated;
        }
    }

    public void Delete(Guid ownerId, Guid threadId)
    {
        lock (_sync)
        {
            var list = LoadOwnerLocked(ownerId);
            int removed = list.RemoveAll(t => t.ThreadId == threadId);
            if (removed == 0) throw new KeyNotFoundException("Agent thread not found.");
            SaveOwnerLocked(ownerId, list);
        }
    }

    public static WorkspacePluginDefinition BuildPluginFromThread(
        AgentThreadRecord thread,
        string? customName = null,
        string? customSlug = null,
        string? customDescription = null,
        string? author = null)
    {
        ArgumentNullException.ThrowIfNull(thread);
        string name = !string.IsNullOrWhiteSpace(customName)
            ? TruncateClean(customName, 80)
            : (!string.Equals(thread.Title, "New thread", StringComparison.OrdinalIgnoreCase) && thread.Title.Length >= 2
                ? TruncateClean(thread.Title, 80)
                : "Thread Workflow Plugin");

        string slug = !string.IsNullOrWhiteSpace(customSlug)
            ? NormalizeSlug(customSlug)
            : NormalizeSlug(name);

        string goalText = !string.IsNullOrWhiteSpace(thread.Goal)
            ? thread.Goal
            : (thread.Messages.FirstOrDefault(m => m.Role == "user")?.Content ?? name);
        goalText = TruncateClean(goalText, 360);

        string description = !string.IsNullOrWhiteSpace(customDescription)
            ? TruncateClean(customDescription, 900)
            : $"Reusable workflow promoted from {FormatAgentLabel(thread.AgentTab)} thread \"{thread.Title}\". Goal: {goalText}";

        var steps = new List<PluginWorkflowStep>();
        var perms = new HashSet<string>(StringComparer.Ordinal) { "read_model" };
        string? lastSig = null;

        foreach (var msg in thread.Messages)
        {
            if (msg.ToolTraces == null) continue;
            foreach (var tr in msg.ToolTraces)
            {
                if (!tr.Status.Equals("executed", StringComparison.OrdinalIgnoreCase)) continue;
                string tool = (tr.ToolName ?? "").Trim();
                if (string.IsNullOrWhiteSpace(tool) || MetaPluginTools.Contains(tool)) continue;

                Dictionary<string, JsonElement>? argDict = null;
                if (tr.Arguments.HasValue && tr.Arguments.Value.ValueKind == JsonValueKind.Object)
                {
                    argDict = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
                    foreach (var prop in tr.Arguments.Value.EnumerateObject())
                        argDict[prop.Name] = prop.Value.Clone();
                }

                string sig = tool + ":" + (argDict != null ? JsonSerializer.Serialize(argDict, JsonOptions) : "{}");
                if (sig == lastSig) continue;
                lastSig = sig;

                perms.Add(InferPermissionForTool(tool));
                steps.Add(new PluginWorkflowStep(
                    Id: $"step_{steps.Count + 1}",
                    Label: HumanizeToolLabel(tool),
                    Tool: tool,
                    Arguments: argDict));
                if (steps.Count >= 16) break;
            }
            if (steps.Count >= 16) break;
        }

        if (steps.Count == 0)
        {
            steps.Add(new PluginWorkflowStep("step_1", "Inspect active workspace summary", "workspace_get_summary", new()));
            steps.Add(new PluginWorkflowStep("step_2", "Lint active CalculiX deck", "calculix_lint_deck",
                new() { ["useActiveModel"] = JsonSerializer.SerializeToElement(true) }));
        }

        string category = perms.Contains("run_solver") || perms.Contains("mutate_model")
            ? "workflow"
            : (steps.Any(s => s.Tool.StartsWith("calculix_", StringComparison.OrdinalIgnoreCase)) ? "calculix" : "workflow");

        return new WorkspacePluginDefinition(
            Slug: slug,
            Name: name,
            Version: "1.0.0",
            Description: description,
            Author: string.IsNullOrWhiteSpace(author) ? "Workspace User" : author.Trim(),
            Category: category,
            Runtime: "declarative",
            Permissions: perms.ToArray(),
            Parameters:
            [
                new PluginParameterSpec("runNote", "Run note", "string", "", "Optional engineering note attached to this plugin run.", Required: false)
            ],
            WorkflowSteps: steps.ToArray(),
            PythonScript: null,
            Tags: ["from-thread", thread.AgentTab, category],
            Enabled: true,
            SourceThreadId: thread.ThreadId.ToString(),
            SourceThreadTitle: thread.Title,
            GoalSummary: goalText);
    }

    public static string NormalizeAgentTab(string? raw)
    {
        string normalized = (raw ?? "api").Trim().ToLowerInvariant() switch
        {
            "codex" or "codex_cli" => "codex",
            "claude" or "claude_code" or "claude_code_cli" => "claude",
            "gemini" or "gemini_cli" => "gemini",
            "api" or "byok" or "openai" or "anthropic" or "openai_compatible" or "mock_test" => "api",
            var other => other,
        };
        if (!ValidAgentTabs.Contains(normalized, StringComparer.Ordinal))
            throw new ArgumentException($"Unsupported agent tab '{raw}'. Allowed: {string.Join(", ", ValidAgentTabs)}.");
        return normalized;
    }

    public static string? TryExtractSavedPluginSlug(AgentThreadToolTrace trace)
    {
        if (trace.Result.HasValue && trace.Result.Value.ValueKind == JsonValueKind.Object)
        {
            if (trace.Result.Value.TryGetProperty("saved", out var savedEl) && savedEl.ValueKind == JsonValueKind.Object &&
                savedEl.TryGetProperty("slug", out var slugEl) && slugEl.ValueKind == JsonValueKind.String)
                return slugEl.GetString()?.Trim().ToLowerInvariant();
            if (trace.Result.Value.TryGetProperty("slug", out var directSlug) && directSlug.ValueKind == JsonValueKind.String)
                return directSlug.GetString()?.Trim().ToLowerInvariant();
        }
        if (trace.Arguments.HasValue && trace.Arguments.Value.ValueKind == JsonValueKind.Object &&
            trace.Arguments.Value.TryGetProperty("slug", out var argSlug) && argSlug.ValueKind == JsonValueKind.String)
            return argSlug.GetString()?.Trim().ToLowerInvariant();
        return null;
    }

    private static string InferPermissionForTool(string toolName) => toolName.ToLowerInvariant() switch
    {
        "workspace_set_material" or "workspace_set_parameter" or "workspace_regenerate_parameters"
            or "workspace_set_force" or "workspace_set_support" or "workspace_undo" or "workspace_redo" => "mutate_model",
        "workspace_run_calculix" or "workspace_get_job_status" => "run_solver",
        "workspace_open_job_results" or "workspace_query_results" or "workspace_query_composite_layers" => "read_results",
        _ => "read_model",
    };

    private static string HumanizeToolLabel(string toolName) => toolName.ToLowerInvariant() switch
    {
        "workspace_get_summary" => "Inspect active workspace summary",
        "workspace_list_objects" => "List workspace model objects",
        "workspace_export_inp" => "Export CalculiX .inp deck",
        "calculix_lint_deck" => "Lint CalculiX .inp deck",
        "calculix_explain_card" => "Inspect CalculiX card reference",
        "calculix_diagnose_log" => "Diagnose CalculiX solver log",
        "workspace_set_material" => "Update isotropic material properties",
        "workspace_set_parameter" => "Update model parameter",
        "workspace_regenerate_parameters" => "Regenerate parametric model equations",
        "workspace_set_force" => "Update nodal/surface force load",
        "workspace_set_support" => "Update boundary support constraints",
        "workspace_run_calculix" => "Run hosted CalculiX analysis",
        "workspace_open_job_results" => "Attach solver FRD/DAT results",
        "workspace_query_results" => "Query field & stress extrema",
        "workspace_query_composite_layers" => "Query composite ply results",
        _ => toolName.Replace('_', ' '),
    };

    private static string FormatAgentLabel(string agentTab) => agentTab switch
    {
        "codex" => "Codex",
        "claude" => "Claude Code",
        "gemini" => "Gemini",
        _ => "AI API",
    };

    private static string DeriveThreadTitle(string prompt)
    {
        string firstLine = prompt.Replace('\r', '\n').Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim() ?? prompt;
        string collapsed = Regex.Replace(firstLine, "\\s+", " ").Trim();
        return collapsed.Length <= 56 ? collapsed : collapsed[..53].TrimEnd() + "…";
    }

    private static string NormalizeSlug(string raw)
    {
        string cleaned = Regex.Replace(raw.Trim().ToLowerInvariant(), "[^a-z0-9_-]+", "-").Trim('-', '_');
        if (cleaned.Length > 58) cleaned = cleaned[..58].TrimEnd('-', '_');
        return cleaned.Length >= 2 ? cleaned : "thread-workflow";
    }

    private static string TruncateClean(string raw, int max)
    {
        string trimmed = raw.Trim();
        return trimmed.Length <= max ? trimmed : trimmed[..max].TrimEnd();
    }

    private string OwnerThreadsPath(Guid ownerId)
    {
        string dir = Path.Combine(_threadsRoot, ownerId.ToString("N"));
        DurableArtifactStore.EnsurePrivateDirectory(dir);
        return Path.Combine(dir, "threads.json");
    }

    private List<AgentThreadRecord> LoadOwnerLocked(Guid ownerId)
    {
        string path = OwnerThreadsPath(ownerId);
        if (!File.Exists(path)) return [];
        var file = JsonSerializer.Deserialize<OwnerThreadFile>(File.ReadAllText(path), JsonOptions)
            ?? throw new InvalidDataException("Invalid agent threads registry.");
        if (file.Version != 1) throw new InvalidDataException($"Unsupported agent threads version {file.Version}.");
        return (file.Threads ?? []).ToList();
    }

    private void SaveOwnerLocked(Guid ownerId, List<AgentThreadRecord> list)
    {
        string path = OwnerThreadsPath(ownerId);
        DurableArtifactStore.WriteJsonAtomically(path, new OwnerThreadFile(1, list.ToArray()), JsonOptions);
    }
}
