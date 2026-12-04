using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Mustelem.Application;
using Mustelem.Persistence;

namespace Mustelem.Web;

public sealed record McpToolSpec(
    string Name,
    string Description,
    string RequiredPermission,
    bool MutatesState,
    JsonElement InputSchema);

/// <summary>
/// Shared tool execution surface backing:
/// 1) Streamable HTTP MCP server (/api/mcp) for Antigravity, Claude Code, Codex, and VS Code.
/// 2) Hybrid User Plugin Runtime (declarative + python_sandbox).
/// 3) In-browser BYOK AI Assistant Harness.
/// </summary>
public sealed class WorkspaceToolExecutor : IWorkspaceToolExecutor
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    private readonly WorkspaceStore _store;
    private readonly Guid _ownerId;
    private readonly Guid? _pinnedProjectId;
    private readonly Workspace? _lockedWorkspace;
    private Guid? _activeProjectId;

    public WorkspaceToolExecutor(WorkspaceStore store, Guid ownerId, Guid? activeProjectId, Guid? pinnedProjectId = null, Workspace? lockedWorkspace = null)
    {
        _store = store;
        _ownerId = ownerId;
        _activeProjectId = activeProjectId;
        _pinnedProjectId = pinnedProjectId;
        _lockedWorkspace = lockedWorkspace;
    }

    public static IReadOnlyList<McpToolSpec> Tools { get; } = BuildToolCatalog();

    public static IReadOnlySet<string> PermissionsFromTokenScopes(string[] scopes)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string scope in scopes)
        {
            switch (scope.ToLowerInvariant())
            {
                case "read":
                    set.Add("read_model");
                    set.Add("read_results");
                    break;
                case "write":
                    set.Add("read_model");
                    set.Add("read_results");
                    set.Add("mutate_model");
                    break;
                case "solve":
                    set.Add("read_model");
                    set.Add("read_results");
                    set.Add("run_solver");
                    break;
                case "plugins":
                    set.Add("read_model");
                    set.Add("plugins");
                    break;
            }
        }
        return set;
    }

    public static IReadOnlySet<string> FullOwnerPermissions { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "read_model", "read_results", "mutate_model", "run_solver", "plugins"
    };

    public int? GetCurrentRevision()
    {
        if (_lockedWorkspace != null) return _lockedWorkspace.Revision;
        Guid? pid = _pinnedProjectId ?? _activeProjectId;
        if (pid.HasValue && _store.Durable.FindOwnedProject(_ownerId, pid.Value) is { } m)
            return m.Revision;
        var first = _store.Durable.ListProjects(_ownerId).FirstOrDefault();
        return first?.Revision;
    }

    public async Task<JsonElement> ExecuteToolAsync(
        string toolName,
        JsonElement arguments,
        IReadOnlySet<string> allowedPermissions,
        CancellationToken cancellationToken)
    {
        var spec = Tools.FirstOrDefault(t => t.Name.Equals(toolName, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"Unknown Mustelem/CalculiX tool '{toolName}'.");

        if (!allowedPermissions.Contains(spec.RequiredPermission))
            throw new WorkspaceException(403, $"Tool '{toolName}' requires permission '{spec.RequiredPermission}'.");

        if (toolName is "plugin_save" or "plugin_run" &&
            !allowedPermissions.Contains("plugins") && !allowedPermissions.Contains("mutate_model"))
            throw new WorkspaceException(403, $"Tool '{toolName}' requires 'plugins' or 'mutate_model' permission.");

        return toolName switch
        {
            "workspace_list_projects" => ToEl(new
            {
                activeProjectId = _pinnedProjectId ?? _activeProjectId,
                projects = _store.Durable.ListProjects(_ownerId, _pinnedProjectId ?? _activeProjectId),
            }),
            "workspace_select_project" => SelectProject(arguments),
            "workspace_get_summary" => await WithWorkspaceAsync(ws => Task.FromResult(ToEl(ws.Describe())), cancellationToken),
            "workspace_get_model_tree" => await WithWorkspaceAsync(ws =>
            {
                var desc = JsonSerializer.SerializeToElement(ws.Describe(), JsonOptions);
                return Task.FromResult(desc.TryGetProperty("tree", out var tree)
                    ? ToEl(new { revision = ws.Revision, projectId = ws.ProjectId, tree })
                    : ToEl(new { revision = ws.Revision, projectId = ws.ProjectId, tree = Array.Empty<object>() }));
            }, cancellationToken),
            "workspace_export_inp" => await WithWorkspaceAsync(ws =>
            {
                var bundle = ws.CreateHandoff();
                string inp = Encoding.UTF8.GetString(bundle.InputBytes);
                bool truncate = GetBool(arguments, "truncate", false);
                return Task.FromResult(ToEl(new
                {
                    revision = ws.Revision,
                    inputSha256 = bundle.Manifest.InputSha256,
                    byteLength = bundle.InputBytes.Length,
                    inpText = truncate && inp.Length > 24000 ? inp[..24000] + "\n** ... truncated ..." : inp
                }));
            }, cancellationToken),
            "workspace_set_material" => await WithWorkspaceAsync(ws =>
            {
                string name = RequireString(arguments, "name");
                double e = RequireDouble(arguments, "youngsModulus");
                double nu = RequireDouble(arguments, "poissonsRatio");
                double? density = GetOptionalDouble(arguments, "density");
                var existing = ws.Describe();
                var descEl = JsonSerializer.SerializeToElement(existing, JsonOptions);
                bool exists = descEl.TryGetProperty("materials", out var mats) && mats.ValueKind == JsonValueKind.Array &&
                    mats.EnumerateArray().Any(m => m.TryGetProperty("name", out var n) && string.Equals(n.GetString(), name, StringComparison.OrdinalIgnoreCase));
                string action = exists ? "material" : "material-add";
                string candidate = ws.NewPath();
                try
                {
                    ws.Edit(new EditRequest(action, name, E: e, Nu: nu, Density: density), candidate);
                    ws.Commit(candidate);
                }
                finally { if (File.Exists(candidate)) File.Delete(candidate); }
                return Task.FromResult(ToEl(new { revision = ws.Revision, action, name, youngsModulus = e, poissonsRatio = nu, density }));
            }, cancellationToken),
            "workspace_save_composite_lamina" => await WithWorkspaceAsync(ws =>
            {
                string name = RequireString(arguments, "name");
                double e1 = RequireDouble(arguments, "e1");
                double e2 = RequireDouble(arguments, "e2");
                double nu12 = RequireDouble(arguments, "nu12");
                double g12 = RequireDouble(arguments, "g12");
                double g13 = GetOptionalDouble(arguments, "g13") ?? g12;
                double g23 = GetOptionalDouble(arguments, "g23") ?? g12;
                double? density = GetOptionalDouble(arguments, "density");
                ws.RunCompositeEdit((src, dst) => ProjectComposites.SaveElasticLaminaCopy(src, dst, name, e1, e2, nu12, g12, g13, g23, density));
                if (GetOptionalDouble(arguments, "xt") is double xt &&
                    GetOptionalDouble(arguments, "xc") is double xc &&
                    GetOptionalDouble(arguments, "yt") is double yt &&
                    GetOptionalDouble(arguments, "yc") is double yc &&
                    GetOptionalDouble(arguments, "s12") is double s12)
                {
                    double s23 = GetOptionalDouble(arguments, "s23") ?? s12;
                    double f12 = GetOptionalDouble(arguments, "f12") ?? -0.5;
                    ws.RunCompositeEdit((src, dst) => ProjectComposites.SaveCompositeStrengthCopy(src, dst, name, xt, xc, yt, yc, s12, s23, f12));
                }
                return Task.FromResult(ToEl(new { revision = ws.Revision, materialName = name, composites = ws.CompositeOverview() }));
            }, cancellationToken),
            "workspace_set_parameter" => await WithWorkspaceAsync(ws =>
            {
                string name = RequireString(arguments, "name");
                string val = RequireString(arguments, "value");
                var overview = ws.CompositeOverview();
                bool exists = overview.Parameters.Any(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
                ws.RunCompositeEdit((src, dst) =>
                {
                    if (exists) ProjectComposites.ReplaceParameterCopy(src, dst, name, val);
                    else ProjectComposites.AddParameterCopy(src, dst, name, val);
                });
                return Task.FromResult(ToEl(new { revision = ws.Revision, name, value = val, parameters = ws.CompositeOverview().Parameters }));
            }, cancellationToken),
            "workspace_regenerate_parameters" => await WithWorkspaceAsync(ws =>
            {
                string overrides = RequireString(arguments, "overrides");
                int count = ws.RunCompositeEdit((src, dst) => ProjectComposites.RegenerateParametersCopy(src, dst, overrides));
                return Task.FromResult(ToEl(new { revision = ws.Revision, updatedCount = count, parameters = ws.CompositeOverview().Parameters }));
            }, cancellationToken),
            "workspace_add_boundary_or_load" => await WithWorkspaceAsync(ws =>
            {
                string kind = RequireString(arguments, "kind").ToLowerInvariant();
                string step = GetString(arguments, "step") ?? "load-1";
                string name = RequireString(arguments, "name");
                string region = RequireString(arguments, "region");
                string candidate = ws.NewPath();
                try
                {
                    EditRequest edit = kind switch
                    {
                        "fixed" => new EditRequest("boundary-add", name, Step: step, Region: region, BoundaryKind: "Fixed"),
                        "cload" => new EditRequest("load-add", name, Step: step, Region: region,
                            F1: GetOptionalDouble(arguments, "f1") ?? 0,
                            F2: GetOptionalDouble(arguments, "f2") ?? 0,
                            F3: GetOptionalDouble(arguments, "f3") ?? 0),
                        "traction" => new EditRequest("traction-add", name, Step: step, Region: region,
                            F1: GetOptionalDouble(arguments, "f1") ?? 0,
                            F2: GetOptionalDouble(arguments, "f2") ?? 0,
                            F3: GetOptionalDouble(arguments, "f3") ?? 0),
                        "pressure" => new EditRequest("pressure-add", name, Step: step, Region: region,
                            Magnitude: RequireDouble(arguments, "magnitude")),
                        _ => throw new ArgumentException("kind must be one of: fixed, cload, traction, pressure.")
                    };
                    ws.Edit(edit, candidate);
                    ws.Commit(candidate);
                }
                finally { if (File.Exists(candidate)) File.Delete(candidate); }
                return Task.FromResult(ToEl(new { revision = ws.Revision, kind, step, name, region }));
            }, cancellationToken),
            "workspace_run_calculix" => await RunCalculixToolAsync(arguments, cancellationToken),
            "workspace_get_job_status" => await WithWorkspaceAsync(ws =>
            {
                string? jobIdStr = GetString(arguments, "jobId");
                if (Guid.TryParse(jobIdStr, out var jid))
                {
                    var job = _store.Jobs.Get(_ownerId, ws.ProjectId, ws.JobsDirectory, jid);
                    return Task.FromResult(ToEl(new { job, diagnosis = CalculixDomainHarness.DiagnoseSolverLog(job.LogTail) }));
                }
                var jobs = _store.Jobs.List(_ownerId, ws.ProjectId, ws.JobsDirectory);
                return Task.FromResult(ToEl(new { capabilities = _store.Jobs.Capabilities(), jobs }));
            }, cancellationToken),
            "workspace_open_job_results" => await WithWorkspaceAsync(ws =>
            {
                string jobIdStr = RequireString(arguments, "jobId");
                if (!Guid.TryParse(jobIdStr, out var jid)) throw new ArgumentException("Invalid jobId GUID.");
                var (rev, job) = _store.Jobs.OpenResults(ws, jid);
                return Task.FromResult(ToEl(new { revision = rev, job }));
            }, cancellationToken),
            "workspace_query_results" => await WithWorkspaceAsync(ws =>
            {
                var desc = JsonSerializer.SerializeToElement(ws.Describe(), JsonOptions);
                bool includeStats = GetBool(arguments, "includeFieldStats", true);
                var fieldSummaries = new List<object>();
                if (desc.TryGetProperty("fields", out var fieldsEl) && fieldsEl.ValueKind == JsonValueKind.Array)
                {
                    int idx = 0;
                    foreach (var f in fieldsEl.EnumerateArray())
                    {
                        if (includeStats && idx < 32)
                        {
                            try
                            {
                                var fp = ws.SummarizeField(idx);
                                fieldSummaries.Add(new
                                {
                                    index = idx,
                                    name = f.GetProperty("name").GetString(),
                                    component = f.GetProperty("component").GetString(),
                                    step = f.GetProperty("step").GetInt32(),
                                    increment = f.GetProperty("increment").GetInt32(),
                                    min = fp.Minimum,
                                    max = fp.Maximum,
                                    mean = fp.Mean,
                                    unit = fp.Units,
                                    nodeCount = fp.ValueCount,
                                    missingCount = fp.MissingCount,
                                });
                            }
                            catch
                            {
                                fieldSummaries.Add(new { index = idx, name = f.GetProperty("name").GetString(), component = f.GetProperty("component").GetString() });
                            }
                        }
                        else
                        {
                            fieldSummaries.Add(new { index = idx, name = f.GetProperty("name").GetString(), component = f.GetProperty("component").GetString() });
                        }
                        idx++;
                    }
                }
                object? probe = null;
                if (arguments.ValueKind == JsonValueKind.Object &&
                    arguments.TryGetProperty("probeFieldIndex", out var pfi) && pfi.ValueKind == JsonValueKind.Number &&
                    arguments.TryGetProperty("probeNodeId", out var pni) && pni.ValueKind == JsonValueKind.Number)
                {
                    probe = ws.ProbeField(pfi.GetInt32(), pni.GetInt32(), GetOptionalDouble(arguments, "scale") ?? 0);
                }
                CompositeLayersResult? layers = null;
                try { layers = ws.CompositeLayers(); } catch { }
                return Task.FromResult(ToEl(new
                {
                    revision = ws.Revision,
                    fieldCount = fieldSummaries.Count,
                    fields = fieldSummaries,
                    probe,
                    compositeLayers = layers,
                }));
            }, cancellationToken),
            "workspace_create_derived_field" => await WithWorkspaceAsync(ws =>
            {
                string name = RequireString(arguments, "name");
                string kind = RequireString(arguments, "kind");
                var def = new DerivedFieldDefinition(
                    Name: name,
                    Kind: kind,
                    FieldName: GetString(arguments, "sourceFieldName") ?? GetString(arguments, "fieldName"),
                    ComponentName: GetString(arguments, "sourceComponentName") ?? GetString(arguments, "componentName"),
                    Equation: GetString(arguments, "equation"),
                    Criterion: GetString(arguments, "criterion"));
                var overview = ws.MutateDerivedField((proj, state) => ProjectAdvancedPostProcessing.AddDerivedField(proj, state, def));
                return Task.FromResult(ToEl(new { revision = ws.Revision, derivedFields = overview.DerivedFields }));
            }, cancellationToken),
            "calculix_lint_deck" => await LintDeckToolAsync(arguments, cancellationToken),
            "calculix_explain_card" => ExplainCardTool(arguments),
            "calculix_diagnose_log" => await DiagnoseLogToolAsync(arguments, cancellationToken),
            "plugin_list" => ToEl(new
            {
                plugins = _store.Plugins.List(_ownerId, _pinnedProjectId ?? _activeProjectId),
                templates = DurablePluginStore.StarterTemplates.Select(t => new { t.TemplateId, t.Name, t.Category, t.Runtime, t.Description, t.Permissions }),
            }),
            "plugin_save" => SavePluginTool(arguments),
            "plugin_run" => await RunPluginToolAsync(arguments, allowedPermissions, cancellationToken),
            "automation_describe_api" => ToEl(PythonEnumVocabularyRegistry.Describe()),
            "journal_get" => await WithWorkspaceAsync(ws => Task.FromResult(ToEl(ws.Journal.Snapshot(ws.Revision, ws.ProjectName))), cancellationToken),
            "journal_export_python" => await WithWorkspaceAsync(ws =>
            {
                var snap = ws.Journal.Snapshot(ws.Revision, ws.ProjectName);
                return Task.FromResult(ToEl(new { activeCount = snap.ActiveCount, undoneCount = snap.UndoneCount, script = snap.PythonScript }));
            }, cancellationToken),
            "python_exec" => await RunPythonExecToolAsync(arguments, allowedPermissions, cancellationToken),
            _ => throw new ArgumentException($"Unsupported tool '{toolName}'.")
        };
    }

    private async Task<JsonElement> RunPythonExecToolAsync(JsonElement arguments, IReadOnlySet<string> allowedPermissions, CancellationToken ct)
    {
        string code = RequireString(arguments, "code");
        bool readOnly = GetBool(arguments, "readOnly", !allowedPermissions.Contains("mutate_model"));
        bool forceReadOnly = !allowedPermissions.Contains("mutate_model");
        bool recordScript = GetBool(arguments, "recordScript", true);
        bool strictPrompts = GetBool(arguments, "strictPrompts", true);
        int? timeout = GetOptionalInt(arguments, "timeoutSeconds");
        var ws = _lockedWorkspace ?? _store.OpenWorkspaceForOwner(_ownerId, _pinnedProjectId ?? _activeProjectId);
        var res = await _store.Automation.StartExecAsync(ws, _store, _store.Fatigue, new AutomationExecRequest(
            Code: code, ReadOnly: readOnly, RecordScript: recordScript, StrictPrompts: strictPrompts,
            TimeoutSeconds: timeout, Kind: "exec", Actor: "mcp"), forceReadOnly);
        return ToEl(res.Report ?? (object)res);
    }

    private JsonElement SelectProject(JsonElement arguments)
    {
        if (_pinnedProjectId.HasValue)
            throw new WorkspaceException(403, "This API token is pinned to a single project and cannot switch projects.");
        string raw = RequireString(arguments, "projectId");
        if (!Guid.TryParse(raw, out var pid)) throw new ArgumentException("projectId must be a valid GUID.");
        var manifest = _store.Durable.RequireOwnedProject(_ownerId, pid);
        _activeProjectId = pid;
        return ToEl(new { activeProjectId = pid, projectName = manifest.Name, revision = manifest.Revision });
    }

    private async Task<JsonElement> RunCalculixToolAsync(JsonElement arguments, CancellationToken ct)
    {
        string jobName = GetString(arguments, "jobName") ?? "Agent_CalculiX_Run";
        bool wait = GetBool(arguments, "waitForCompletion", true);
        int? threads = GetOptionalInt(arguments, "threads");
        int? timeout = GetOptionalInt(arguments, "timeoutSeconds");

        AnalysisJobPublicView started = await WithWorkspaceAsync(ws =>
            Task.FromResult(_store.Jobs.Start(ws, new AnalysisJobStartRequest("calculix", jobName, threads, timeout))), ct);

        if (!wait) return ToEl(new { jobId = started.JobId, job = started });

        var deadline = DateTimeOffset.UtcNow.AddSeconds(Math.Clamp(timeout ?? 60, 10, 120));
        Guid projectId = _lockedWorkspace?.ProjectId ?? _pinnedProjectId ?? _activeProjectId
            ?? _store.Durable.ListProjects(_ownerId).First().ProjectId;
        string jobsDir = _store.Durable.ProjectJobsDirectory(projectId);

        var current = started;
        while (current.Status is "Queued" or "Running" && DateTimeOffset.UtcNow < deadline)
        {
            await Task.Delay(250, ct);
            current = _store.Jobs.Get(_ownerId, projectId, jobsDir, started.JobId);
        }
        return ToEl(new
        {
            jobId = current.JobId,
            status = current.Status,
            elapsedSeconds = current.ElapsedSeconds,
            canOpenResults = current.CanOpenResults,
            hasFrd = current.HasFrd,
            hasDat = current.HasDat,
            error = current.Error,
            diagnosis = CalculixDomainHarness.DiagnoseSolverLog(current.LogTail),
        });
    }

    private async Task<JsonElement> LintDeckToolAsync(JsonElement arguments, CancellationToken ct)
    {
        string? inpText = GetString(arguments, "inpText");
        bool useActive = GetBool(arguments, "useActiveModel", string.IsNullOrWhiteSpace(inpText));
        if (useActive && string.IsNullOrWhiteSpace(inpText))
        {
            inpText = await WithWorkspaceAsync(ws =>
            {
                var bundle = ws.CreateHandoff();
                return Task.FromResult(Encoding.UTF8.GetString(bundle.InputBytes));
            }, ct);
        }
        var report = CalculixDomainHarness.LintDeck(inpText ?? "");
        return ToEl(report);
    }

    private static JsonElement ExplainCardTool(JsonElement arguments)
    {
        string? keyword = GetString(arguments, "keyword");
        if (string.IsNullOrWhiteSpace(keyword))
            return ToEl(new { cards = CalculixDomainHarness.ListReferenceCards() });
        var exact = CalculixDomainHarness.ExplainCard(keyword);
        if (exact != null) return ToEl(new { card = exact });
        return ToEl(new { matches = CalculixDomainHarness.ListReferenceCards(keyword) });
    }

    private async Task<JsonElement> DiagnoseLogToolAsync(JsonElement arguments, CancellationToken ct)
    {
        string? logText = GetString(arguments, "logText");
        string? sta = GetString(arguments, "staText");
        string? cvg = GetString(arguments, "cvgText");
        if (string.IsNullOrWhiteSpace(logText))
        {
            logText = await WithWorkspaceAsync(ws =>
            {
                var latest = _store.Jobs.List(_ownerId, ws.ProjectId, ws.JobsDirectory).FirstOrDefault();
                return Task.FromResult(latest?.LogTail ?? "");
            }, ct);
        }
        return ToEl(CalculixDomainHarness.DiagnoseSolverLog(logText ?? "", sta, cvg));
    }

    private JsonElement SavePluginTool(JsonElement arguments)
    {
        var def = JsonSerializer.Deserialize<WorkspacePluginDefinition>(arguments.GetRawText(), JsonOptions)
            ?? throw new ArgumentException("Invalid plugin definition payload.");
        bool pin = GetBool(arguments, "pinToActiveProject", false);
        Guid? pinId = pin ? (_lockedWorkspace?.ProjectId ?? _pinnedProjectId ?? _activeProjectId) : null;
        var saved = _store.Plugins.Save(_ownerId, def, pinId);
        return ToEl(new { saved });
    }

    private async Task<JsonElement> RunPluginToolAsync(JsonElement arguments, IReadOnlySet<string> callerPerms, CancellationToken ct)
    {
        string slug = RequireString(arguments, "slug");
        var plugin = _store.Plugins.Find(_ownerId, slug)
            ?? throw new WorkspaceException(404, $"Plugin '{slug}' was not found.");

        // Intersect plugin's declared permissions with the caller's permissions so plugins cannot escalate privilege
        var effectivePerms = new HashSet<string>(plugin.Permissions.Where(p => callerPerms.Contains(p)), StringComparer.OrdinalIgnoreCase);
        var effectivePlugin = plugin with { Permissions = effectivePerms.ToArray() };

        Dictionary<string, JsonElement>? runParams = null;
        if (arguments.ValueKind == JsonValueKind.Object && arguments.TryGetProperty("parameters", out var pEl) && pEl.ValueKind == JsonValueKind.Object)
        {
            runParams = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
            foreach (var prop in pEl.EnumerateObject())
                runParams[prop.Name] = prop.Value.Clone();
        }
        int timeout = GetOptionalInt(arguments, "timeoutSeconds") ?? PluginExecutionEngine.DefaultTimeoutSeconds;
        var result = await PluginExecutionEngine.RunAsync(effectivePlugin, runParams, this, timeout, ct);
        _store.Plugins.RecordRun(_ownerId, plugin.Slug);
        return ToEl(result);
    }

    private async Task<T> WithWorkspaceAsync<T>(Func<Workspace, Task<T>> action, CancellationToken ct)
    {
        if (_lockedWorkspace != null)
            return await action(_lockedWorkspace);

        var ws = _store.OpenWorkspaceForOwner(_ownerId, _pinnedProjectId ?? _activeProjectId);
        _activeProjectId = ws.ProjectId;
        await ws.Gate.WaitAsync(ct);
        try
        {
            return await action(ws);
        }
        finally
        {
            ws.Gate.Release();
        }
    }

    private static JsonElement ToEl(object value) => JsonSerializer.SerializeToElement(value, JsonOptions);

    private static string RequireString(JsonElement obj, string prop)
    {
        string? val = GetString(obj, prop);
        if (string.IsNullOrWhiteSpace(val)) throw new ArgumentException($"Missing required string argument '{prop}'.");
        return val.Trim();
    }

    private static string? GetString(JsonElement obj, string prop)
    {
        if (obj.ValueKind != JsonValueKind.Object) return null;
        foreach (var p in obj.EnumerateObject())
            if (p.Name.Equals(prop, StringComparison.OrdinalIgnoreCase))
                return p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString() : (p.Value.ValueKind == JsonValueKind.Null ? null : p.Value.ToString());
        return null;
    }

    private static double RequireDouble(JsonElement obj, string prop)
        => GetOptionalDouble(obj, prop) ?? throw new ArgumentException($"Missing required numeric argument '{prop}'.");

    private static double? GetOptionalDouble(JsonElement obj, string prop)
    {
        if (obj.ValueKind != JsonValueKind.Object) return null;
        foreach (var p in obj.EnumerateObject())
        {
            if (!p.Name.Equals(prop, StringComparison.OrdinalIgnoreCase)) continue;
            if (p.Value.ValueKind == JsonValueKind.Number) return p.Value.GetDouble();
            if (p.Value.ValueKind == JsonValueKind.String &&
                double.TryParse(p.Value.GetString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v))
                return v;
        }
        return null;
    }

    private static int? GetOptionalInt(JsonElement obj, string prop)
    {
        double? d = GetOptionalDouble(obj, prop);
        return d.HasValue && double.IsFinite(d.Value) ? (int)Math.Round(d.Value) : null;
    }

    private static bool GetBool(JsonElement obj, string prop, bool fallback)
    {
        if (obj.ValueKind != JsonValueKind.Object) return fallback;
        foreach (var p in obj.EnumerateObject())
        {
            if (!p.Name.Equals(prop, StringComparison.OrdinalIgnoreCase)) continue;
            if (p.Value.ValueKind == JsonValueKind.True) return true;
            if (p.Value.ValueKind == JsonValueKind.False) return false;
            if (p.Value.ValueKind == JsonValueKind.String && bool.TryParse(p.Value.GetString(), out bool parsed)) return parsed;
        }
        return fallback;
    }

    private static JsonElement Schema(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static McpToolSpec[] BuildToolCatalog() =>
    [
        new("workspace_list_projects", "List all FEA projects owned by the authenticated user and identify the active project.", "read_model", false,
            Schema("""{"type":"object","properties":{}}""")),
        new("workspace_select_project", "Switch the active workspace project by projectId GUID.", "mutate_model", true,
            Schema("""{"type":"object","properties":{"projectId":{"type":"string","description":"Project GUID"}},"required":["projectId"]}""")),
        new("workspace_get_summary", "Inspect the active Mustelem project summary: revision, mesh counts, parts, sets, materials, sections, steps, and attached result fields.", "read_model", false,
            Schema("""{"type":"object","properties":{}}""")),
        new("workspace_get_model_tree", "Retrieve the hierarchical Mustelem Model Explorer tree for the active project.", "read_model", false,
            Schema("""{"type":"object","properties":{}}""")),
        new("workspace_export_inp", "Export the current model's CalculiX .inp solver deck along with its SHA-256 hash.", "read_model", false,
            Schema("""{"type":"object","properties":{"truncate":{"type":"boolean","description":"Truncate decks larger than 24 KB"}}}""")),
        new("workspace_set_material", "Create or update an isotropic linear elastic material (with optional density) in the active project.", "mutate_model", true,
            Schema("""{"type":"object","properties":{"name":{"type":"string"},"youngsModulus":{"type":"number"},"poissonsRatio":{"type":"number"},"density":{"type":"number"}},"required":["name","youngsModulus","poissonsRatio"]}""")),
        new("workspace_save_composite_lamina", "Create or update an orthotropic ElasticLamina (and optional CompositeStrength allowables) for composite shell workflows.", "mutate_model", true,
            Schema("""{"type":"object","properties":{"name":{"type":"string"},"e1":{"type":"number"},"e2":{"type":"number"},"nu12":{"type":"number"},"g12":{"type":"number"},"g13":{"type":"number"},"g23":{"type":"number"},"density":{"type":"number"},"xt":{"type":"number"},"xc":{"type":"number"},"yt":{"type":"number"},"yc":{"type":"number"},"s12":{"type":"number"},"s23":{"type":"number"},"f12":{"type":"number"}},"required":["name","e1","e2","nu12","g12"]}""")),
        new("workspace_set_parameter", "Add or update a named equation parameter (e.g. PlyT=0.5, PlyA=45) in the active model.", "mutate_model", true,
            Schema("""{"type":"object","properties":{"name":{"type":"string"},"value":{"type":"string"}},"required":["name","value"]}""")),
        new("workspace_regenerate_parameters", "Batch-regenerate model parameters from semicolon/newline NAME=VALUE overrides (e.g. 'PlyT=0.4; PlyA=45').", "mutate_model", true,
            Schema("""{"type":"object","properties":{"overrides":{"type":"string"}},"required":["overrides"]}""")),
        new("workspace_add_boundary_or_load", "Add a boundary condition or load (kind: fixed | cload | traction | pressure) to an analysis step.", "mutate_model", true,
            Schema("""{"type":"object","properties":{"kind":{"type":"string","enum":["fixed","cload","traction","pressure"]},"step":{"type":"string"},"name":{"type":"string"},"region":{"type":"string"},"f1":{"type":"number"},"f2":{"type":"number"},"f3":{"type":"number"},"magnitude":{"type":"number"}},"required":["kind","name","region"]}""")),
        new("workspace_run_calculix", "Run hosted CalculiX (ccx) on the active project, optionally waiting for completion and returning solver diagnostics.", "run_solver", true,
            Schema("""{"type":"object","properties":{"jobName":{"type":"string"},"waitForCompletion":{"type":"boolean"},"threads":{"type":"integer"},"timeoutSeconds":{"type":"integer"}}}""")),
        new("workspace_get_job_status", "Inspect solver capabilities, job list, or a specific CalculiX job's status and log diagnosis.", "read_results", false,
            Schema("""{"type":"object","properties":{"jobId":{"type":"string"}}}""")),
        new("workspace_open_job_results", "Attach a succeeded CalculiX job's FRD/DAT results to the workspace.", "run_solver", true,
            Schema("""{"type":"object","properties":{"jobId":{"type":"string"}},"required":["jobId"]}""")),
        new("workspace_query_results", "Query attached FRD result fields, min/max/mean/NaN statistics, optional node probes, and expanded composite ply layers.", "read_results", false,
            Schema("""{"type":"object","properties":{"includeFieldStats":{"type":"boolean"},"probeFieldIndex":{"type":"integer"},"probeNodeId":{"type":"integer"},"scale":{"type":"number"}}}""")),
        new("workspace_create_derived_field", "Create a derived post-processing field (equation, limit, envelope, material_axes, shell_plane_stress, or composite_failure).", "mutate_model", true,
            Schema("""{"type":"object","properties":{"name":{"type":"string"},"kind":{"type":"string","enum":["equation","limit","envelope","material_axes","shell_plane_stress","composite_failure"]},"equation":{"type":"string"},"sourceFieldName":{"type":"string"},"sourceComponentName":{"type":"string"},"criterion":{"type":"string","enum":["MaxStress","TsaiHill","TsaiWu","Hashin"]}},"required":["name","kind"]}""")),
        new("calculix_lint_deck", "Run static CalculiX .inp linting on either the active model's exported deck or supplied inpText (checks materials, S8R/S6 composite rules, density, unclosed steps, BCs, and DOF estimate).", "read_model", false,
            Schema("""{"type":"object","properties":{"useActiveModel":{"type":"boolean"},"inpText":{"type":"string"}}}""")),
        new("calculix_explain_card", "Look up CalculiX keyword syntax, common pitfalls, and Online Mustelem tool equivalents (e.g. *SHELL SECTION, *ELASTIC, *CONTACT PAIR).", "read_model", false,
            Schema("""{"type":"object","properties":{"keyword":{"type":"string"}}}""")),
        new("calculix_diagnose_log", "Analyze CalculiX stdout, .sta, or .cvg logs (or the latest hosted solver job) for non-positive Jacobians, zero pivots, cutbacks, and actionable fixes.", "read_model", false,
            Schema("""{"type":"object","properties":{"logText":{"type":"string"},"staText":{"type":"string"},"cvgText":{"type":"string"}}}""")),
        new("plugin_list", "List all user-created plugins saved in the owner's durable library and available starter templates.", "read_model", false,
            Schema("""{"type":"object","properties":{}}""")),
        new("plugin_save", "Create or update a reusable user workspace plugin (declarative workflow recipe or sandboxed Python SDK script) persisted in the owner's library.", "mutate_model", true,
            Schema("""{"type":"object","properties":{"slug":{"type":"string"},"name":{"type":"string"},"version":{"type":"string"},"description":{"type":"string"},"author":{"type":"string"},"category":{"type":"string","enum":["workflow","calculix","postprocess","experimental"]},"runtime":{"type":"string","enum":["declarative","python_sandbox"]},"permissions":{"type":"array","items":{"type":"string"}},"parameters":{"type":"array","items":{"type":"object"}},"workflowSteps":{"type":"array","items":{"type":"object"}},"pythonScript":{"type":"string"},"tags":{"type":"array","items":{"type":"string"}},"pinToActiveProject":{"type":"boolean"}},"required":["slug","name","runtime"]}""")),
        new("plugin_run", "Execute a saved user workspace plugin by slug with typed parameters and return step logs and structured outputs.", "mutate_model", true,
            Schema("""{"type":"object","properties":{"slug":{"type":"string"},"parameters":{"type":"object"},"timeoutSeconds":{"type":"integer"}},"required":["slug"]}""")),
        new("automation_describe_api", "Return the public Mustelem Python `pmx` API catalog and canonical enum vocabulary.", "read_model", false,
            Schema("""{"type":"object","properties":{}}""")),
        new("journal_get", "Return the active and undone entries of the project's durable command journal.", "read_model", false,
            Schema("""{"type":"object","properties":{}}""")),
        new("journal_export_python", "Export the current active command history branch as a deterministic, replayable `pmx` Python journal script.", "read_model", false,
            Schema("""{"type":"object","properties":{}}""")),
        new("python_exec", "Run a `pmx` Python automation script inside the project's sandboxed managed work_directory, sharing the exact same command journal and read-only/prompt guards as the UI.", "mutate_model", true,
            Schema("""{"type":"object","properties":{"code":{"type":"string"},"readOnly":{"type":"boolean"},"recordScript":{"type":"boolean"},"strictPrompts":{"type":"boolean"},"timeoutSeconds":{"type":"integer"}},"required":["code"]}""")),
    ];
}

/// <summary>
/// Standards-compliant JSON-RPC 2.0 Streamable HTTP MCP server (/api/mcp) specialized in
/// Online Mustelem workspaces, CalculiX deck validation/solving, and durable user plugins.
/// </summary>
public static class WorkspaceMcpServer
{
    public const string ProtocolVersion = "2025-03-26";
    public const string ServerName = "mustelem-online-calculix-mcp";
    public const string ServerVersion = "1.0.0";

    public static async Task<object?> HandleJsonRpcAsync(
        JsonElement request,
        WorkspaceToolExecutor executor,
        IReadOnlySet<string> permissions,
        CancellationToken ct)
    {
        if (request.ValueKind != JsonValueKind.Object)
            return ErrorResponse(null, -32600, "Invalid JSON-RPC request object.");

        object? id = request.TryGetProperty("id", out var idEl) ? ExtractId(idEl) : null;
        string method = request.TryGetProperty("method", out var mEl) && mEl.ValueKind == JsonValueKind.String
            ? (mEl.GetString() ?? "")
            : "";
        var @params = request.TryGetProperty("params", out var pEl) ? pEl : default;

        // Notifications have no id and require no JSON-RPC response body
        if (id == null && method.StartsWith("notifications/", StringComparison.Ordinal))
            return null;

        try
        {
            object result = method switch
            {
                "initialize" => new
                {
                    protocolVersion = ProtocolVersion,
                    capabilities = new
                    {
                        tools = new { listChanged = false },
                        resources = new { subscribe = false, listChanged = false },
                        prompts = new { listChanged = false },
                    },
                    serverInfo = new { name = ServerName, version = ServerVersion },
                    instructions = "Online Mustelem & CalculiX MCP Server. Always lint decks with calculix_lint_deck before solving, respect S8R/S6 rules for composite shells, and save repeatable user workflows via plugin_save."
                },
                "ping" => new { ok = true, server = ServerName },
                "tools/list" => new
                {
                    tools = WorkspaceToolExecutor.Tools.Select(t => new
                    {
                        name = t.Name,
                        description = t.Description,
                        inputSchema = t.InputSchema,
                        annotations = new { readOnlyHint = !t.MutatesState, destructiveHint = false }
                    }).ToArray()
                },
                "tools/call" => await HandleToolCallAsync(@params, executor, permissions, ct),
                "resources/list" => new
                {
                    resources = new object[]
                    {
                        new { uri = "mustelem://workspace/summary", name = "Active Workspace Summary", mimeType = "application/json", description = "Current project revision, mesh, materials, sections, steps, and result fields." },
                        new { uri = "mustelem://workspace/model.inp", name = "Active CalculiX Input Deck", mimeType = "text/plain", description = "Exported CalculiX .inp solver deck for the active project." },
                        new { uri = "mustelem://workspace/plugins", name = "Saved Workspace Plugins", mimeType = "application/json", description = "Owner's durable user plugin library and starter templates." },
                        new { uri = "mustelem://calculix/reference", name = "CalculiX Card Reference", mimeType = "application/json", description = "Curated CalculiX keyword syntax, pitfalls, and Mustelem mappings." },
                    }
                },
                "resources/read" => await HandleResourceReadAsync(@params, executor, permissions, ct),
                "prompts/list" => new
                {
                    prompts = new object[]
                    {
                        new { name = "audit-calculix-model", description = "Inspect the active Online Mustelem model, run calculix_lint_deck, and report errors/warnings and modeling recommendations.", arguments = Array.Empty<object>() },
                        new { name = "create-automation-plugin", description = "Design, validate, and save a reusable workspace plugin (declarative workflow or sandboxed Python SDK script) for an engineering task.", arguments = new object[] { new { name = "goal", description = "Engineering workflow to automate", required = true } } },
                        new { name = "debug-calculix-convergence", description = "Inspect the latest hosted CalculiX run logs, diagnose zero pivots / Jacobians / cutbacks, and propose fixes.", arguments = Array.Empty<object>() },
                    }
                },
                "prompts/get" => HandlePromptGet(@params),
                _ => throw new McpMethodNotFoundException($"Unknown MCP method '{method}'.")
            };

            return new { jsonrpc = "2.0", id, result };
        }
        catch (McpMethodNotFoundException ex)
        {
            return ErrorResponse(id, -32601, ex.Message);
        }
        catch (Exception ex) when (ex is ArgumentException or WorkspaceException or InvalidOperationException or KeyNotFoundException)
        {
            return ErrorResponse(id, -32602, ex.Message);
        }
    }

    private static async Task<object> HandleToolCallAsync(
        JsonElement @params,
        WorkspaceToolExecutor executor,
        IReadOnlySet<string> permissions,
        CancellationToken ct)
    {
        if (@params.ValueKind != JsonValueKind.Object || !@params.TryGetProperty("name", out var nameEl) || nameEl.ValueKind != JsonValueKind.String)
            throw new ArgumentException("tools/call requires params.name.");
        string toolName = nameEl.GetString() ?? "";
        var args = @params.TryGetProperty("arguments", out var aEl) ? aEl : default;
        try
        {
            var data = await executor.ExecuteToolAsync(toolName, args, permissions, ct);
            string text = JsonSerializer.Serialize(data, WorkspaceToolExecutor.JsonOptions);
            return new
            {
                content = new object[] { new { type = "text", text } },
                structuredContent = data,
                isError = false,
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new
            {
                content = new object[] { new { type = "text", text = ex.Message } },
                isError = true,
            };
        }
    }

    private static async Task<object> HandleResourceReadAsync(
        JsonElement @params,
        WorkspaceToolExecutor executor,
        IReadOnlySet<string> permissions,
        CancellationToken ct)
    {
        if (@params.ValueKind != JsonValueKind.Object || !@params.TryGetProperty("uri", out var uriEl) || uriEl.ValueKind != JsonValueKind.String)
            throw new ArgumentException("resources/read requires params.uri.");
        string uri = uriEl.GetString() ?? "";
        JsonElement empty = JsonDocument.Parse("{}").RootElement;

        return uri switch
        {
            "mustelem://workspace/summary" or "prepomax://workspace/summary" => new
            {
                contents = new object[]
                {
                    new { uri, mimeType = "application/json", text = JsonSerializer.Serialize(await executor.ExecuteToolAsync("workspace_get_summary", empty, permissions, ct), WorkspaceToolExecutor.JsonOptions) }
                }
            },
            "mustelem://workspace/model.inp" or "prepomax://workspace/model.inp" => new
            {
                contents = new object[]
                {
                    new { uri, mimeType = "text/plain", text = (await executor.ExecuteToolAsync("workspace_export_inp", empty, permissions, ct)).GetProperty("inpText").GetString() ?? "" }
                }
            },
            "mustelem://workspace/plugins" or "prepomax://workspace/plugins" => new
            {
                contents = new object[]
                {
                    new { uri, mimeType = "application/json", text = JsonSerializer.Serialize(await executor.ExecuteToolAsync("plugin_list", empty, permissions, ct), WorkspaceToolExecutor.JsonOptions) }
                }
            },
            "mustelem://calculix/reference" or "prepomax://calculix/reference" => new
            {
                contents = new object[]
                {
                    new { uri, mimeType = "application/json", text = JsonSerializer.Serialize(CalculixDomainHarness.ListReferenceCards(), WorkspaceToolExecutor.JsonOptions) }
                }
            },
            _ => throw new ArgumentException($"Unknown resource URI '{uri}'.")
        };
    }

    private static object HandlePromptGet(JsonElement @params)
    {
        string name = @params.ValueKind == JsonValueKind.Object && @params.TryGetProperty("name", out var nEl)
            ? (nEl.GetString() ?? "")
            : "";
        string goal = @params.ValueKind == JsonValueKind.Object &&
            @params.TryGetProperty("arguments", out var argsEl) &&
            argsEl.ValueKind == JsonValueKind.Object &&
            argsEl.TryGetProperty("goal", out var gEl)
            ? (gEl.GetString() ?? "automate a CalculiX pre/post workflow")
            : "automate a CalculiX pre/post workflow";

        string userPrompt = name switch
        {
            "audit-calculix-model" =>
                "Call workspace_get_summary and calculix_lint_deck(useActiveModel=true). Summarize the mesh, sections, materials, boundary conditions, estimated DOFs, and every CalculiX lint error/warning with concrete remediation steps.",
            "create-automation-plugin" =>
                $"Inspect the active model with workspace_get_summary, then design a reusable Online Mustelem workspace plugin to accomplish: {goal}. Prefer declarative workflowSteps when possible or python_sandbox with the prepomax SDK when custom math/checks are needed. Save it via plugin_save and verify it with plugin_run.",
            "debug-calculix-convergence" =>
                "Call workspace_get_job_status and calculix_diagnose_log to inspect the latest CalculiX solver output, plus calculix_lint_deck to cross-check constraints, materials, and step increments. Report root causes and concrete model fixes.",
            _ => throw new ArgumentException($"Unknown prompt '{name}'.")
        };

        return new
        {
            description = $"Specialized Online Mustelem + CalculiX prompt ({name})",
            messages = new object[]
            {
                new { role = "user", content = new { type = "text", text = userPrompt } }
            }
        };
    }

    private static object? ExtractId(JsonElement el) => el.ValueKind switch
    {
        JsonValueKind.Number => el.TryGetInt64(out long l) ? l : el.GetDouble(),
        JsonValueKind.String => el.GetString(),
        _ => null
    };

    private static object ErrorResponse(object? id, int code, string message) => new
    {
        jsonrpc = "2.0",
        id,
        error = new { code, message }
    };

    private sealed class McpMethodNotFoundException(string message) : Exception(message);
}
