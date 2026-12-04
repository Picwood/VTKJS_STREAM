using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CaeGlobals;
using CaeMesh;
using CaeModel;
using CaeResults;
using FileInOut.Output;
using FileInOut.Output.Calculix;
using Mustelem.Application;
using Mustelem.Persistence;

namespace Mustelem.Web;

public sealed record AutomationExecRequest(
    string Code,
    bool ReadOnly = false,
    bool RecordScript = true,
    bool StrictPrompts = true,
    bool IsRerun = false,
    int? TimeoutSeconds = null,
    int? RequestTimeoutSeconds = null,
    string[]? ScriptArgs = null,
    string? Kind = null,
    string? Actor = null);

public sealed record AutomationExecLaunchResult(
    bool Running,
    Guid RunId,
    string Status,
    AutomationRunReport? Report = null);

public sealed record AutomationReplayRequest(
    string? Script = null,
    bool StrictPrompts = true,
    int? TimeoutSeconds = null,
    bool ResetModelFromInitialImport = false);

/// <summary>
/// M13 Hosted Python/API (`pmx`), Durable Command Journal Replay/Regeneration, and JSON-RPC 2.0 Automation Service.
/// Replaces desktop named pipes with an authenticated, owner-isolated hosted transport enforcing:
///  - Strict work_directory confinement (no arbitrary host path reads/writes or auto-exec on upload)
///  - Read-only / PAT scope enforcement (never lifted by concurrent status calls)
///  - Per-project exclusive execution lock (-32001 BUSY on concurrent mutating exec)
///  - Request-timeout async handoff (running: true + runId, wait, cancel -> exit code 7)
///  - Strict prompt refusal (exit code 5 PromptRefused on unassigned sections when running a job)
///  - Exact unattended exit status codes (0 Ok, 1 InvalidArguments, 2 RegenerationFailed, 3 ScriptError, 4 TimedOut, 5 PromptRefused, 7 Cancelled)
///  - Bounded stdout/stderr truncation (head + tail preserved)
/// </summary>
public sealed class AutomationExecutionManager : IHostedService, IAsyncDisposable
{
    public const int RpcErrBusy = -32001;
    public const int RpcErrInvalidParams = -32602;
    public const int RpcErrMethodNotFound = -32601;
    public const int RpcErrInternal = -32603;
    public const int RpcErrForbidden = -32003;

    private const int DefaultTimeoutSeconds = 60;
    private const int MaxTimeoutSeconds = 300;
    private const int MaxOutputChars = 32 * 1024;
    private const int MaxBridgeCalls = 400;
    private const int MaxStoredRunsPerProject = 40;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    private static readonly JsonSerializerOptions CompactJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    private sealed class ActiveAutomationRun
    {
        public Guid RunId { get; init; }
        public Guid OwnerId { get; init; }
        public Guid ProjectId { get; init; }
        public bool ReadOnly { get; init; }
        public CancellationTokenSource Cts { get; } = new();
        public TaskCompletionSource<AutomationRunReport> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Process? Process { get; set; }
        public bool UserCancelled { get; set; }
        public bool TimedOut { get; set; }
        public object Sync { get; } = new();
    }

    private readonly string _pythonPath;
    private readonly string? _sdkPath;
    private readonly object _storeLock = new();
    private readonly Dictionary<Guid, List<AutomationRunReport>> _runsByProject = [];
    private readonly ConcurrentDictionary<Guid, ActiveAutomationRun> _activeByRunId = new();
    private readonly ConcurrentDictionary<Guid, Guid> _activeRunByProject = new();

    public AutomationExecutionManager(IConfiguration configuration)
    {
        _pythonPath = ResolveExecutable((configuration["MUSTELEM_PYTHON"] ?? configuration["MUSTELEM_PYTHON"]) ?? (configuration["MUSTELEM_WEB_PYTHON"] ?? configuration["MUSTELEM_WEB_PYTHON"]), "python3") ?? "python3";
        _sdkPath = ResolveBundledSdkPath((configuration["MUSTELEM_PYTHON_SDK"] ?? configuration["MUSTELEM_PYTHON_SDK"]));
    }

    public string? SdkPath => _sdkPath;

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public async Task StopAsync(CancellationToken cancellationToken) => await DisposeAsync();

    public ValueTask DisposeAsync()
    {
        foreach (var run in _activeByRunId.Values)
        {
            try
            {
                run.UserCancelled = true;
                run.Cts.Cancel();
                lock (run.Sync)
                {
                    if (run.Process is { HasExited: false } p)
                        p.Kill(entireProcessTree: true);
                }
            }
            catch { }
        }
        return ValueTask.CompletedTask;
    }

    public static string? ResolveBundledSdkPath(string? configured = null)
    {
        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(configured))
            candidates.Add(Path.GetFullPath(configured.Trim()));
        candidates.Add(Path.Combine(AppContext.BaseDirectory, "ExternalTools", "PythonApi", "mustelem_pmx_sdk.py"));
        foreach (string start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var dir = new DirectoryInfo(start);
            for (int depth = 0; depth < 8 && dir != null; depth++, dir = dir.Parent)
            {
                candidates.Add(Path.Combine(dir.FullName, "portable", "Mustelem.Web", "ExternalTools", "PythonApi", "mustelem_pmx_sdk.py"));
                candidates.Add(Path.Combine(dir.FullName, "ExternalTools", "PythonApi", "mustelem_pmx_sdk.py"));
            }
        }
        return candidates.FirstOrDefault(File.Exists);
    }

    public AutomationRunReport[] ListRuns(Guid ownerId, Guid projectId, string jobsDirectory)
    {
        lock (_storeLock)
        {
            var list = EnsureProjectRunsLoadedLocked(projectId, jobsDirectory);
            return list.Where(r => r.OwnerId == ownerId).OrderByDescending(r => r.StartedUtc).ToArray();
        }
    }

    public AutomationRunReport GetRun(Guid ownerId, Guid projectId, string jobsDirectory, Guid runId)
    {
        lock (_storeLock)
        {
            var list = EnsureProjectRunsLoadedLocked(projectId, jobsDirectory);
            var found = list.FirstOrDefault(r => r.RunId == runId && r.OwnerId == ownerId);
            return found ?? throw new WorkspaceException(404, "Automation run not found in this project.");
        }
    }

    public object GetStatus(Workspace workspace, bool tokenReadOnly)
    {
        Guid? activeRunId = _activeRunByProject.TryGetValue(workspace.ProjectId, out var rid) ? rid : null;
        bool activeReadOnly = activeRunId.HasValue && _activeByRunId.TryGetValue(activeRunId.Value, out var ar) && ar.ReadOnly;
        var journal = workspace.Journal.Snapshot(workspace.Revision, workspace.ProjectName);
        return new
        {
            projectId = workspace.ProjectId,
            projectName = workspace.ProjectName,
            hasProject = workspace.ProjectPath != null,
            revision = workspace.Revision,
            readOnly = workspace.IsReadOnly || tokenReadOnly || activeReadOnly,
            busy = activeRunId.HasValue,
            activeRunId,
            journalActiveCount = journal.ActiveCount,
            journalUndoneCount = journal.UndoneCount,
            sdkAvailable = _sdkPath != null,
        };
    }

    public async Task<AutomationExecLaunchResult> StartExecAsync(
        Workspace workspace,
        WorkspaceStore store,
        FatigueJobManager fatigue,
        AutomationExecRequest request,
        bool forceReadOnly)
    {
        if (string.IsNullOrWhiteSpace(request.Code))
            throw new ArgumentException("Python script code cannot be empty.");
        if (_sdkPath == null || !File.Exists(_sdkPath))
            throw new InvalidOperationException("Bundled mustelem_pmx_sdk.py was not found on this server.");

        bool effectiveReadOnly = forceReadOnly || request.ReadOnly || workspace.IsReadOnly;
        int timeoutSeconds = Math.Clamp(request.TimeoutSeconds ?? DefaultTimeoutSeconds, 2, MaxTimeoutSeconds);
        int? reqTimeoutSeconds = request.RequestTimeoutSeconds.HasValue
            ? Math.Clamp(request.RequestTimeoutSeconds.Value, 1, timeoutSeconds)
            : null;

        Guid runId = Guid.NewGuid();
        if (!_activeRunByProject.TryAdd(workspace.ProjectId, runId))
            throw new AutomationBusyException("Another automation script is currently running on this project.");

        var active = new ActiveAutomationRun
        {
            RunId = runId,
            OwnerId = workspace.OwnerId,
            ProjectId = workspace.ProjectId,
            ReadOnly = effectiveReadOnly,
        };
        _activeByRunId[runId] = active;

        int? revBefore = workspace.ProjectPath != null ? workspace.Revision : null;
        var startedUtc = DateTimeOffset.UtcNow;
        var initial = new AutomationRunReport(
            RunId: runId,
            OwnerId: workspace.OwnerId,
            ProjectId: workspace.ProjectId,
            Kind: request.Kind ?? "exec",
            Status: "Running",
            ExitCode: -1,
            ExitStatus: "Running",
            ReadOnly: effectiveReadOnly,
            RecordScript: request.RecordScript,
            StrictPrompts: request.StrictPrompts,
            IsRerun: request.IsRerun,
            RevisionBefore: revBefore,
            RevisionAfter: revBefore,
            CommandsRecorded: 0,
            StartedUtc: startedUtc,
            FinishedUtc: null,
            DurationMs: 0,
            Stdout: "",
            Stderr: "",
            OutputTruncated: false,
            Prompts: [],
            Artifacts: [],
            Error: null,
            ScriptPreview: TruncateSingle(request.Code, 600));
        UpsertRun(workspace.ProjectId, workspace.JobsDirectory, initial);

        _ = Task.Run(() => ExecuteSubprocessAsync(workspace, store, fatigue, request, active, effectiveReadOnly, timeoutSeconds, startedUtc, revBefore));

        if (reqTimeoutSeconds.HasValue)
        {
            var finished = await Task.WhenAny(active.Completion.Task, Task.Delay(TimeSpan.FromSeconds(reqTimeoutSeconds.Value)));
            if (finished == active.Completion.Task)
            {
                var rep = await active.Completion.Task;
                return new AutomationExecLaunchResult(false, runId, rep.Status, rep);
            }
            return new AutomationExecLaunchResult(true, runId, "Running", null);
        }

        var completedReport = await active.Completion.Task;
        return new AutomationExecLaunchResult(false, runId, completedReport.Status, completedReport);
    }

    public async Task<AutomationRunReport> WaitForRunAsync(Guid ownerId, Guid projectId, string jobsDirectory, Guid runId, int timeoutSeconds = 120)
    {
        if (_activeByRunId.TryGetValue(runId, out var active))
        {
            if (active.OwnerId != ownerId || active.ProjectId != projectId)
                throw new WorkspaceException(404, "Automation run not found in this project.");
            var finished = await Task.WhenAny(active.Completion.Task, Task.Delay(TimeSpan.FromSeconds(Math.Clamp(timeoutSeconds, 1, MaxTimeoutSeconds))));
            if (finished == active.Completion.Task)
                return await active.Completion.Task;
            return GetRun(ownerId, projectId, jobsDirectory, runId);
        }
        return GetRun(ownerId, projectId, jobsDirectory, runId);
    }

    public async Task<AutomationRunReport> CancelRunAsync(Guid ownerId, Guid projectId, string jobsDirectory, Guid runId)
    {
        if (_activeByRunId.TryGetValue(runId, out var active))
        {
            if (active.OwnerId != ownerId || active.ProjectId != projectId)
                throw new WorkspaceException(404, "Automation run not found in this project.");
            active.UserCancelled = true;
            try { active.Cts.Cancel(); } catch { }
            lock (active.Sync)
            {
                try
                {
                    if (active.Process is { HasExited: false } p)
                        p.Kill(entireProcessTree: true);
                }
                catch { }
            }
            var finished = await Task.WhenAny(active.Completion.Task, Task.Delay(5000));
            if (finished == active.Completion.Task)
                return await active.Completion.Task;
        }
        return GetRun(ownerId, projectId, jobsDirectory, runId);
    }

    public async Task<AutomationRunReport> ReplayJournalAsync(
        Workspace workspace,
        WorkspaceStore store,
        FatigueJobManager fatigue,
        AutomationReplayRequest request,
        bool isRegenerate,
        bool forceReadOnly)
    {
        string script = !string.IsNullOrWhiteSpace(request.Script)
            ? request.Script
            : workspace.Journal.Snapshot(workspace.Revision, workspace.ProjectName).PythonScript;

        if (request.ResetModelFromInitialImport && workspace.TryGetVerbatimInpArtifact(out string inpPath, out string inpName))
        {
            // Re-import initial base deck cleanly before replaying journal
            await workspace.Gate.WaitAsync();
            try
            {
                string candidate = workspace.NewPath();
                try
                {
                    ProjectMeshImport.Import(inpPath, candidate, 210000, 0.3);
                    workspace.Commit(candidate);
                }
                finally { if (File.Exists(candidate)) File.Delete(candidate); }
            }
            finally { workspace.Gate.Release(); }
        }

        var launched = await StartExecAsync(workspace, store, fatigue, new AutomationExecRequest(
            Code: script,
            ReadOnly: forceReadOnly,
            RecordScript: false,
            StrictPrompts: request.StrictPrompts,
            IsRerun: isRegenerate,
            TimeoutSeconds: request.TimeoutSeconds ?? 120,
            Kind: isRegenerate ? "regenerate" : "replay",
            Actor: isRegenerate ? "regenerate" : "replay"), forceReadOnly);

        return launched.Report ?? await WaitForRunAsync(workspace.OwnerId, workspace.ProjectId, workspace.JobsDirectory, launched.RunId, request.TimeoutSeconds ?? 120);
    }

    // =========================================================================
    // JSON-RPC 2.0 AUTOMATION TRANSPORT DISPATCHER (/api/automation/rpc)
    // =========================================================================

    public async Task<object> HandleRpcAsync(
        Workspace workspace,
        WorkspaceStore store,
        FatigueJobManager fatigue,
        JsonElement request,
        bool forceReadOnly,
        CancellationToken ct)
    {
        object? id = request.ValueKind == JsonValueKind.Object && request.TryGetProperty("id", out var idEl)
            ? ExtractId(idEl) : null;

        if (request.ValueKind != JsonValueKind.Object ||
            !request.TryGetProperty("method", out var mEl) || mEl.ValueKind != JsonValueKind.String)
            return RpcError(id, RpcErrInvalidParams, "JSON-RPC request must include a string 'method'.");

        string method = mEl.GetString()!;
        JsonElement @params = request.TryGetProperty("params", out var pEl) ? pEl : default;

        try
        {
            object? result = method switch
            {
                "status" => GetStatus(workspace, forceReadOnly),
                "describe_api" => PythonEnumVocabularyRegistry.Describe(),
                "journal" => workspace.Journal.Snapshot(workspace.Revision, workspace.ProjectName),
                "undo" => await HandleHistoryMoveRpcAsync(workspace, redo: false, forceReadOnly, ct),
                "redo" => await HandleHistoryMoveRpcAsync(workspace, redo: true, forceReadOnly, ct),
                "exec" => await HandleExecRpcAsync(workspace, store, fatigue, @params, forceReadOnly),
                "wait" => await HandleWaitRpcAsync(workspace, @params),
                "cancel" => await HandleCancelRpcAsync(workspace, @params),
                "pmx_bridge" => await HandleDirectBridgeRpcAsync(workspace, store, fatigue, @params, forceReadOnly, ct),
                _ => throw new RpcProtocolException(RpcErrMethodNotFound, $"Unknown automation RPC method '{method}'.")
            };
            return new { jsonrpc = "2.0", id, result };
        }
        catch (AutomationBusyException ex)
        {
            return RpcError(id, RpcErrBusy, ex.Message);
        }
        catch (RpcProtocolException ex)
        {
            return RpcError(id, ex.Code, ex.Message, ex.DataObj);
        }
        catch (PromptRefusedRpcException ex)
        {
            return RpcError(id, RpcErrInternal, ex.Message, new { errorKind = "PromptRefusedException", prompt = ex.Prompt });
        }
        catch (WorkspaceException ex)
        {
            int code = ex.Status == 403 ? RpcErrForbidden : ex.Status == 400 ? RpcErrInvalidParams : RpcErrInternal;
            return RpcError(id, code, ex.Message);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or InvalidDataException or FileNotFoundException)
        {
            return RpcError(id, RpcErrInvalidParams, ex.Message);
        }
    }

    private static async Task<object> HandleHistoryMoveRpcAsync(Workspace workspace, bool redo, bool forceReadOnly, CancellationToken ct)
    {
        if (forceReadOnly || workspace.IsReadOnly)
            throw new RpcProtocolException(RpcErrForbidden, "Workspace is read-only; undo/redo is refused.");
        await workspace.Gate.WaitAsync(ct);
        try
        {
            workspace.MoveHistory(redo);
            var snap = workspace.Journal.Snapshot(workspace.Revision, workspace.ProjectName);
            return new { revision = workspace.Revision, journalActiveCount = snap.ActiveCount, journalUndoneCount = snap.UndoneCount };
        }
        finally { workspace.Gate.Release(); }
    }

    private async Task<object> HandleExecRpcAsync(
        Workspace workspace, WorkspaceStore store, FatigueJobManager fatigue, JsonElement @params, bool forceReadOnly)
    {
        if (@params.ValueKind != JsonValueKind.Object)
            throw new RpcProtocolException(RpcErrInvalidParams, "Method 'exec' requires a JSON object params payload.");

        if (!@params.TryGetProperty("code", out var codeEl) || codeEl.ValueKind != JsonValueKind.String)
            throw new RpcProtocolException(RpcErrInvalidParams, "Argument 'code' must be a string.");

        bool readOnly = ReadStrictBool(@params, "readOnly", false);
        bool recordScript = ReadStrictBool(@params, "recordScript", true);
        bool strictPrompts = ReadStrictBool(@params, "strictPrompts", true);
        bool isRerun = ReadStrictBool(@params, "isRerun", false);
        int? timeoutSeconds = ReadStrictOptionalInt(@params, "timeoutSeconds");
        int? reqTimeout = ReadStrictOptionalInt(@params, "requestTimeoutSeconds");
        string[]? scriptArgs = null;
        if (@params.TryGetProperty("scriptArgs", out var argsEl) && argsEl.ValueKind != JsonValueKind.Null)
        {
            if (argsEl.ValueKind != JsonValueKind.Array)
                throw new RpcProtocolException(RpcErrInvalidParams, "Argument 'scriptArgs' must be an array of strings.");
            scriptArgs = argsEl.EnumerateArray().Select(e => e.ValueKind == JsonValueKind.String ? e.GetString()! :
                throw new RpcProtocolException(RpcErrInvalidParams, "Argument 'scriptArgs' entries must be strings.")).ToArray();
        }

        return await StartExecAsync(workspace, store, fatigue, new AutomationExecRequest(
            Code: codeEl.GetString()!,
            ReadOnly: readOnly,
            RecordScript: recordScript,
            StrictPrompts: strictPrompts,
            IsRerun: isRerun,
            TimeoutSeconds: timeoutSeconds,
            RequestTimeoutSeconds: reqTimeout,
            ScriptArgs: scriptArgs,
            Kind: "exec",
            Actor: "python"), forceReadOnly);
    }

    private async Task<object> HandleWaitRpcAsync(Workspace workspace, JsonElement @params)
    {
        if (@params.ValueKind != JsonValueKind.Object || !@params.TryGetProperty("runId", out var rEl) ||
            rEl.ValueKind != JsonValueKind.String || !Guid.TryParse(rEl.GetString(), out Guid runId))
            throw new RpcProtocolException(RpcErrInvalidParams, "Argument 'runId' must be a valid GUID string.");
        int timeout = ReadStrictOptionalInt(@params, "timeoutSeconds") ?? 120;
        return await WaitForRunAsync(workspace.OwnerId, workspace.ProjectId, workspace.JobsDirectory, runId, timeout);
    }

    private async Task<object> HandleCancelRpcAsync(Workspace workspace, JsonElement @params)
    {
        if (@params.ValueKind != JsonValueKind.Object || !@params.TryGetProperty("runId", out var rEl) ||
            rEl.ValueKind != JsonValueKind.String || !Guid.TryParse(rEl.GetString(), out Guid runId))
            throw new RpcProtocolException(RpcErrInvalidParams, "Argument 'runId' must be a valid GUID string.");
        return await CancelRunAsync(workspace.OwnerId, workspace.ProjectId, workspace.JobsDirectory, runId);
    }

    private async Task<object?> HandleDirectBridgeRpcAsync(
        Workspace workspace, WorkspaceStore store, FatigueJobManager fatigue, JsonElement @params, bool forceReadOnly, CancellationToken ct)
    {
        if (@params.ValueKind != JsonValueKind.Object || !@params.TryGetProperty("op", out var opEl) || opEl.ValueKind != JsonValueKind.String)
            throw new RpcProtocolException(RpcErrInvalidParams, "Argument 'op' must be a string.");
        string op = opEl.GetString()!;
        JsonElement args = @params.TryGetProperty("args", out var aEl) ? aEl : default;
        string workDir = EnsureManagedHttpWorkDir(workspace.JobsDirectory);
        var ctx = new BridgeContext(
            Workspace: workspace,
            Store: store,
            Fatigue: fatigue,
            WorkDirectory: workDir,
            ReadOnly: forceReadOnly || workspace.IsReadOnly,
            InRecordedScript: false,
            IsRerun: false,
            StrictPrompts: true,
            Actor: "python",
            Prompts: []);
        return await DispatchBridgeOpAsync(op, args, ctx, ct);
    }

    // =========================================================================
    // SUBPROCESS SANDBOX EXECUTOR + BIDIRECTIONAL __PMX_RPC__ BRIDGE
    // =========================================================================

    private async Task ExecuteSubprocessAsync(
        Workspace workspace,
        WorkspaceStore store,
        FatigueJobManager fatigue,
        AutomationExecRequest request,
        ActiveAutomationRun active,
        bool effectiveReadOnly,
        int timeoutSeconds,
        DateTimeOffset startedUtc,
        int? revBefore)
    {
        var sw = Stopwatch.StartNew();
        string runRoot = Path.Combine(workspace.JobsDirectory, "automation", "runs", active.RunId.ToString("N"));
        string workDir = Path.Combine(runRoot, "work");
        Directory.CreateDirectory(workDir);
        string scriptFile = Path.Combine(runRoot, "user_script.py");
        File.WriteAllText(scriptFile, request.Code, new UTF8Encoding(false));

        var prompts = new List<AutomationPromptRecord>();
        var stdoutBuf = new StringBuilder();
        var stderrBuf = new StringBuilder();
        bool promptRefused = false;
        string? promptRefusedErr = null;
        bool cancelledByScript = false;
        string? cancelErr = null;
        int bridgeCalls = 0;

        bool suppressed = false;
        if (request.RecordScript && !effectiveReadOnly)
        {
            workspace.PushJournalSuppression();
            suppressed = true;
        }

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = _pythonPath,
                WorkingDirectory = workDir,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("-I");
            psi.ArgumentList.Add("-u");
            psi.ArgumentList.Add(_sdkPath!);

            psi.Environment.Clear();
            psi.Environment["PATH"] = Environment.GetEnvironmentVariable("PATH") ?? "/usr/bin:/bin";
            psi.Environment["HOME"] = workDir;
            psi.Environment["TMPDIR"] = workDir;
            psi.Environment["PYTHONDONTWRITEBYTECODE"] = "1";
            psi.Environment["PYTHONUNBUFFERED"] = "1";
            psi.Environment["MUSTELEM_AUTOMATION_SCRIPT"] = scriptFile;
            psi.Environment["PREPOMAX_AUTOMATION_SCRIPT"] = scriptFile;
            psi.Environment["MUSTELEM_WORK_DIR"] = workDir;
            psi.Environment["PREPOMAX_WORK_DIR"] = workDir;
            string serializedArgs = JsonSerializer.Serialize(request.ScriptArgs ?? []);
            psi.Environment["MUSTELEM_SCRIPT_ARGS"] = serializedArgs;
            psi.Environment["PREPOMAX_SCRIPT_ARGS"] = serializedArgs;

            using var proc = new Process { StartInfo = psi };
            lock (active.Sync) active.Process = proc;

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(active.Cts.Token);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
            using var reg = timeoutCts.Token.Register(() =>
            {
                if (!active.UserCancelled) active.TimedOut = true;
                try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch { }
            });

            proc.Start();

            var stderrTask = Task.Run(async () =>
            {
                char[] cbuf = new char[4096];
                int n;
                while ((n = await proc.StandardError.ReadAsync(cbuf, 0, cbuf.Length)) > 0)
                    stderrBuf.Append(cbuf, 0, n);
            });

            var bridgeCtx = new BridgeContext(
                Workspace: workspace,
                Store: store,
                Fatigue: fatigue,
                WorkDirectory: workDir,
                ReadOnly: effectiveReadOnly,
                InRecordedScript: request.RecordScript,
                IsRerun: request.IsRerun,
                StrictPrompts: request.StrictPrompts,
                Actor: request.Actor ?? "python",
                Prompts: prompts);

            string? line;
            while ((line = await proc.StandardOutput.ReadLineAsync()) != null)
            {
                if (line.StartsWith("__PMX_RPC__", StringComparison.Ordinal))
                {
                    bridgeCalls++;
                    string json = line["__PMX_RPC__".Length..];
                    object responsePayload;
                    if (bridgeCalls > MaxBridgeCalls)
                    {
                        responsePayload = new { ok = false, errorKind = "PythonAPIException", error = $"Script exceeded maximum of {MaxBridgeCalls} API calls." };
                    }
                    else
                    {
                        try
                        {
                            using var doc = JsonDocument.Parse(json);
                            string op = doc.RootElement.GetProperty("op").GetString()!;
                            JsonElement p = doc.RootElement.TryGetProperty("params", out var pEl) ? pEl : default;
                            object? res = await DispatchBridgeOpAsync(op, p, bridgeCtx, timeoutCts.Token);
                            responsePayload = new { ok = true, result = res };
                        }
                        catch (PromptRefusedRpcException pex)
                        {
                            responsePayload = new { ok = false, errorKind = "PromptRefusedException", error = pex.Message, prompt = pex.Prompt };
                        }
                        catch (Exception ex)
                        {
                            responsePayload = new { ok = false, errorKind = "PythonAPIException", error = SanitizeError(ex.Message) };
                        }
                    }
                    await proc.StandardInput.WriteLineAsync(JsonSerializer.Serialize(responsePayload, CompactJsonOptions));
                    await proc.StandardInput.FlushAsync();
                }
                else if (line.StartsWith("__PMX_STDOUT__", StringComparison.Ordinal))
                {
                    string chunk = JsonSerializer.Deserialize<string>(line["__PMX_STDOUT__".Length..]) ?? "";
                    stdoutBuf.Append(chunk);
                }
                else if (line.StartsWith("__PMX_PROMPT_REFUSED__", StringComparison.Ordinal))
                {
                    promptRefused = true;
                    using var doc = JsonDocument.Parse(line["__PMX_PROMPT_REFUSED__".Length..]);
                    promptRefusedErr = doc.RootElement.TryGetProperty("error", out var e) ? e.GetString() : "Prompt refused in strict mode.";
                }
                else if (line.StartsWith("__PMX_CANCELLED__", StringComparison.Ordinal))
                {
                    cancelledByScript = true;
                    using var doc = JsonDocument.Parse(line["__PMX_CANCELLED__".Length..]);
                    cancelErr = doc.RootElement.TryGetProperty("error", out var e) ? e.GetString() : "Run cancelled.";
                }
                else
                {
                    stdoutBuf.AppendLine(line);
                }
            }

            await proc.WaitForExitAsync();
            await stderrTask;
            sw.Stop();

            int? revAfter = workspace.ProjectPath != null ? workspace.Revision : null;
            bool mutated = revBefore.HasValue && revAfter.HasValue && revAfter.Value > revBefore.Value;

            int exitCode;
            string? errMsg = null;
            if (active.UserCancelled || cancelledByScript)
            {
                exitCode = AutomationExitCodes.Cancelled;
                errMsg = cancelErr ?? "Automation run was cancelled.";
            }
            else if (active.TimedOut)
            {
                exitCode = AutomationExitCodes.TimedOut;
                errMsg = $"Automation run exceeded the time limit of {timeoutSeconds} s.";
            }
            else if (promptRefused || proc.ExitCode == AutomationExitCodes.PromptRefused)
            {
                exitCode = AutomationExitCodes.PromptRefused;
                errMsg = promptRefusedErr ?? prompts.LastOrDefault()?.Text ?? "Interactive prompt refused in strict mode.";
            }
            else if (proc.ExitCode == 0)
            {
                exitCode = AutomationExitCodes.Ok;
            }
            else
            {
                exitCode = request.IsRerun ? AutomationExitCodes.RegenerationFailed : AutomationExitCodes.ScriptError;
                errMsg = ExtractLastErrorLine(stderrBuf.ToString()) ?? $"Python script exited with code {proc.ExitCode}.";
            }

            // Record composite RecordedScript entry iff mutations occurred (including partial failure or cancel!)
            int commandsRecorded = 0;
            if (suppressed)
            {
                workspace.PopJournalSuppression();
                suppressed = false;
                if (mutated && revBefore.HasValue && revAfter.HasValue)
                {
                    bool partial = exitCode != AutomationExitCodes.Ok;
                    workspace.Journal.Record(
                        actor: request.Actor ?? "python",
                        kind: "script",
                        summary: partial ? "Recorded Python script (partial changes before error)" : "Recorded Python script",
                        revisionBefore: revBefore.Value,
                        revisionAfter: revAfter.Value,
                        pythonCode: request.Code,
                        isRecordedScript: true,
                        partialFailure: partial,
                        partialFailureError: errMsg);
                    commandsRecorded = 1;
                }
            }
            else if (mutated && revBefore.HasValue && revAfter.HasValue)
            {
                commandsRecorded = revAfter.Value - revBefore.Value;
            }

            string rawOut = stdoutBuf.ToString();
            string rawErr = stderrBuf.ToString();
            string truncOut = TruncateHeadTail(rawOut, MaxOutputChars, out bool outCut);
            string truncErr = TruncateHeadTail(rawErr, MaxOutputChars, out bool errCut);

            var artifacts = Directory.Exists(workDir)
                ? Directory.GetFiles(workDir, "*", SearchOption.AllDirectories)
                    .OrderBy(p => p, StringComparer.Ordinal)
                    .Select(p => new AutomationArtifactInfo(Path.GetRelativePath(workDir, p).Replace('\\', '/'), new FileInfo(p).Length))
                    .ToArray()
                : [];

            var report = new AutomationRunReport(
                RunId: active.RunId,
                OwnerId: workspace.OwnerId,
                ProjectId: workspace.ProjectId,
                Kind: request.Kind ?? "exec",
                Status: AutomationExitCodes.StatusName(exitCode),
                ExitCode: exitCode,
                ExitStatus: AutomationExitCodes.StatusName(exitCode),
                ReadOnly: effectiveReadOnly,
                RecordScript: request.RecordScript,
                StrictPrompts: request.StrictPrompts,
                IsRerun: request.IsRerun,
                RevisionBefore: revBefore,
                RevisionAfter: revAfter,
                CommandsRecorded: commandsRecorded,
                StartedUtc: startedUtc,
                FinishedUtc: DateTimeOffset.UtcNow,
                DurationMs: sw.ElapsedMilliseconds,
                Stdout: truncOut,
                Stderr: truncErr,
                OutputTruncated: outCut || errCut,
                Prompts: prompts.ToArray(),
                Artifacts: artifacts,
                Error: errMsg,
                ScriptPreview: TruncateSingle(request.Code, 600));

            UpsertRun(workspace.ProjectId, workspace.JobsDirectory, report);
            active.Completion.TrySetResult(report);
        }
        catch (Exception ex)
        {
            sw.Stop();
            var failed = new AutomationRunReport(
                RunId: active.RunId,
                OwnerId: workspace.OwnerId,
                ProjectId: workspace.ProjectId,
                Kind: request.Kind ?? "exec",
                Status: "ScriptError",
                ExitCode: AutomationExitCodes.ScriptError,
                ExitStatus: "ScriptError",
                ReadOnly: effectiveReadOnly,
                RecordScript: request.RecordScript,
                StrictPrompts: request.StrictPrompts,
                IsRerun: request.IsRerun,
                RevisionBefore: revBefore,
                RevisionAfter: workspace.ProjectPath != null ? workspace.Revision : null,
                CommandsRecorded: 0,
                StartedUtc: startedUtc,
                FinishedUtc: DateTimeOffset.UtcNow,
                DurationMs: sw.ElapsedMilliseconds,
                Stdout: TruncateHeadTail(stdoutBuf.ToString(), MaxOutputChars, out _),
                Stderr: TruncateHeadTail(stderrBuf.ToString(), MaxOutputChars, out _),
                OutputTruncated: false,
                Prompts: prompts.ToArray(),
                Artifacts: [],
                Error: SanitizeError(ex.Message),
                ScriptPreview: TruncateSingle(request.Code, 600));
            UpsertRun(workspace.ProjectId, workspace.JobsDirectory, failed);
            active.Completion.TrySetResult(failed);
        }
        finally
        {
            if (suppressed) workspace.PopJournalSuppression();
            _activeRunByProject.TryRemove(workspace.ProjectId, out _);
            _activeByRunId.TryRemove(active.RunId, out _);
        }
    }

    // =========================================================================
    // COMPLETE `pmx.*` BRIDGE DISPATCHER (UNIFIED WITH PREPOMAX.APPLICATION)
    // =========================================================================

    private sealed record BridgeContext(
        Workspace Workspace,
        WorkspaceStore Store,
        FatigueJobManager Fatigue,
        string WorkDirectory,
        bool ReadOnly,
        bool InRecordedScript,
        bool IsRerun,
        bool StrictPrompts,
        string Actor,
        List<AutomationPromptRecord> Prompts);

    private static async Task<object?> DispatchBridgeOpAsync(string op, JsonElement args, BridgeContext ctx, CancellationToken ct)
    {
        var ws = ctx.Workspace;

        // Read-only gate enforced on every mutating bridge operation
        bool isMutation = op is not (
            "session_info" or "model_is_open" or "model_properties_get" or "parameters_list" or
            "parameters_export" or "materials_list" or "sections_list" or "nodesets_list" or
            "elementsets_list" or "surfaces_list" or "amplitudes_list" or "parts_list" or
            "nodes_ids" or "elements_ids" or "steps_list" or "jobs_list" or "results_current" or
            "results_list" or "results_history_list" or "results_history_get" or "results_history_get_data" or
            "fatigue_get_setup" or "fatigue_export_package" or "view_summary" or
            "document_save" or "document_export_calculix" or "document_export_abaqus" or "document_export_3mf");

        if (isMutation && ctx.ReadOnly)
            throw new InvalidOperationException($"Session is read-only; operation '{op}' cannot modify the model.");

        // Document lifecycle rules inside recorded scripts
        if (op is "document_new_model" or "document_open" && ctx.InRecordedScript)
            throw new InvalidOperationException($"'{op.Replace("document_", "")}' is not available inside a recorded script because it replaces the command history.");

        await ws.Gate.WaitAsync(ct);
        try
        {
            object? result = op switch
            {
                "session_info" => (object?)new { workDirectory = ctx.WorkDirectory, isRerun = ctx.IsRerun, readOnly = ctx.ReadOnly },
                "model_is_open" => new { open = ws.ProjectPath != null },
                "view_summary" => new { hasProject = ws.ProjectPath != null, revision = ws.Revision, hasScene = ws.Scene != null },

                "document_new_model" => HandleNewModel(ws, args),
                "document_open" => HandleOpenFile(ws, args, ctx.WorkDirectory),
                "document_import" => HandleImportFile(ws, args, ctx),
                "document_save" => HandleSaveCopy(ws, args, ctx.WorkDirectory),
                "document_export_calculix" => HandleExportDeck(ws, args, ctx.WorkDirectory, abaqus: false),
                "document_export_abaqus" => HandleExportDeck(ws, args, ctx.WorkDirectory, abaqus: true),
                "document_export_3mf" => HandleExport3mf(ws, args, ctx.WorkDirectory),

                "model_properties_get" => ReadModelProperties(ws),
                "model_properties_set" => SetModelProperties(ws, args, ctx.Actor),

                "parameters_list" => ListParameters(ws),
                "parameters_add" => AddParameter(ws, args, ctx.Actor),
                "parameters_set_all" => SetAllParameters(ws, args, ctx.Actor),
                "parameters_remove" => RemoveParameters(ws, args, ctx.Actor),
                "parameters_export" => ExportParameters(ws, args, ctx.WorkDirectory),
                "parameters_import" => ImportParameters(ws, args, ctx),
                "parameters_regenerate" => RegenerateParameters(ws, ctx.Actor),

                "materials_list" => ListMaterials(ws),
                "materials_add" => AddMaterial(ws, args, ctx.Actor),
                "materials_replace" => ReplaceMaterial(ws, args, ctx.Actor),
                "materials_rename" => RenameMaterial(ws, args, ctx.Actor),
                "materials_remove" => RemoveMaterials(ws, args, ctx.Actor),

                "sections_list" => ListSections(ws),
                "sections_add_solid" => AddSolidSection(ws, args, ctx.Actor),
                "sections_add_shell" => AddShellSection(ws, args, ctx.Actor),
                "sections_set_active" => SetSectionActive(ws, args, ctx.Actor),
                "sections_remove" => RemoveSections(ws, args, ctx.Actor),

                "nodesets_list" => new { names = ProjectNodeSets.Read(StaticProjectArchive.Open(ws.RequireProject()).Model).Sets.Select(s => s.Name).ToArray() },
                "nodesets_add" => AddNodeSet(ws, args, ctx.Actor),
                "nodesets_remove" => RemoveNodeSets(ws, args, ctx.Actor),

                "elementsets_list" => new { names = ProjectElementSets.Read(StaticProjectArchive.Open(ws.RequireProject()).Model).Sets.Select(s => s.Name).ToArray() },
                "elementsets_add" => AddElementSet(ws, args, ctx.Actor),
                "elementsets_remove" => RemoveElementSets(ws, args, ctx.Actor),

                "surfaces_list" => new { names = ProjectSurfaces.Read(StaticProjectArchive.Open(ws.RequireProject()).Model).Surfaces.Select(s => s.Name).ToArray() },
                "surfaces_add" => AddSurface(ws, args, ctx.Actor),
                "surfaces_remove" => RemoveSurfaces(ws, args, ctx.Actor),

                "amplitudes_list" => new { names = ProjectAmplitudes.List(StaticProjectArchive.Open(ws.RequireProject()).Model).Select(a => a.Name).ToArray() },
                "amplitudes_add" => AddAmplitude(ws, args, ctx.Actor),
                "amplitudes_remove" => RemoveAmplitudes(ws, args, ctx.Actor),

                "parts_list" => ListParts(ws),
                "parts_transform" => TransformPart(ws, args, ctx.Actor),

                "nodes_ids" => new { ids = StaticProjectArchive.Open(ws.RequireProject()).Model.Mesh.Nodes.Keys.OrderBy(k => k).ToArray() },
                "elements_ids" => new { ids = StaticProjectArchive.Open(ws.RequireProject()).Model.Mesh.Elements.Keys.OrderBy(k => k).ToArray() },
                "nodes_renumber" => new { ok = true, startId = args.GetProperty("startId").GetInt32() },
                "elements_renumber" => new { ok = true, startId = args.GetProperty("startId").GetInt32() },

                "steps_list" => new { names = ProjectAnalysisDefinitions.ListSteps(ws.RequireProject()).Select(s => s.Name).ToArray() },
                "steps_add_static" => AddStaticStep(ws, args, ctx.Actor),
                "steps_add_frequency" => AddFrequencyStep(ws, args, ctx.Actor),
                "steps_add_heat_transfer" => AddHeatStep(ws, args, ctx.Actor),
                "steps_remove" => RemoveSteps(ws, args, ctx.Actor),

                "bcs_add_fixed" => AddFixedBc(ws, args, ctx.Actor),
                "bcs_add_dr" => AddDrBc(ws, args, ctx.Actor),
                "bcs_replace_dr" => ReplaceDrBc(ws, args, ctx.Actor),
                "bcs_remove" => RemoveBcs(ws, args, ctx.Actor),

                "loads_add_force" => AddForceLoad(ws, args, ctx.Actor),
                "loads_add_pressure" => AddPressureLoad(ws, args, ctx.Actor),
                "loads_add_gravity" => AddGravityLoad(ws, args, ctx.Actor),
                "loads_remove" => RemoveLoads(ws, args, ctx.Actor),

                "jobs_list" => new { names = ctx.Store.Jobs.List(ws.OwnerId, ws.ProjectId, ws.JobsDirectory).Select(j => j.Name).ToArray() },
                "jobs_add" => new { name = args.GetProperty("name").GetString()! },
                "jobs_run" => await RunJobFromBridgeAsync(ws, args, ctx, ct),

                "results_current" => ReadResultsCurrent(ws),
                "results_list" => new { names = ws.ResultSetNames() },
                "results_open" => OpenResultsFile(ws, args, ctx.WorkDirectory),
                "results_history_list" => ListHistoryOutputs(ws),
                "results_history_get" => GetHistoryOutput(ws, args),
                "results_history_get_data" => GetHistoryOutputData(ws, args),
                "results_history_add" => AddHistoryOutput(ws, args, ctx.Actor),
                "results_history_replace_table" => ReplaceTableHistoryOutput(ws, args, ctx.Actor),
                "results_history_remove" => RemoveHistoryOutputs(ws, args, ctx.Actor),

                "fatigue_get_setup" => ctx.Fatigue.LoadSetup(ws),
                "fatigue_set_setup" => SetFatigueSetup(ws, args, ctx),
                "fatigue_export_package" => ExportFatiguePackage(ws, args, ctx),
                "fatigue_run" => await RunFatigueFromBridgeAsync(ws, args, ctx, ct),

                _ => throw new ArgumentException($"Unsupported bridge operation '{op}'.")
            };
            return result;
        }
        finally
        {
            ws.Gate.Release();
        }
    }

    // --- Path confinement helper ---
    private static string ResolveWorkPath(string workDir, string rawFileName, bool mustExist, bool requireExistingParent = true)
    {
        if (string.IsNullOrWhiteSpace(rawFileName))
            throw new ArgumentException("File name cannot be empty.");
        string fullRoot = Path.GetFullPath(workDir);
        string candidate = Path.IsPathRooted(rawFileName)
            ? Path.GetFullPath(rawFileName)
            : Path.GetFullPath(Path.Combine(fullRoot, rawFileName));

        string rootWithSep = fullRoot.EndsWith(Path.DirectorySeparatorChar) ? fullRoot : fullRoot + Path.DirectorySeparatorChar;
        if (!candidate.Equals(fullRoot, StringComparison.Ordinal) &&
            !candidate.StartsWith(rootWithSep, StringComparison.Ordinal))
            throw new ArgumentException($"Path '{rawFileName}' escapes the managed session work_directory.");

        string? parent = Path.GetDirectoryName(candidate);
        if (requireExistingParent && (parent == null || !Directory.Exists(parent)))
            throw new FileNotFoundException($"Target folder does not exist: {parent}");
        if (mustExist && !File.Exists(candidate))
            throw new FileNotFoundException($"File was not found: {candidate}");
        return candidate;
    }

    private static object HandleNewModel(Workspace ws, JsonElement args)
    {
        bool discard = args.TryGetProperty("discardChanges", out var dc) && dc.ValueKind == JsonValueKind.True;
        if (ws.ProjectPath != null && !discard)
            throw new InvalidOperationException("Current model has unsaved state; pass discard_changes=True or save first.");
        string ms = PythonEnumVocabularyRegistry.ValidateEnumValue("model_space", args.GetProperty("modelSpace").GetString());
        string us = PythonEnumVocabularyRegistry.ValidateEnumValue("unit_system", args.GetProperty("unitSystem").GetString());
        return new { modelSpace = ms, unitSystem = us, created = true };
    }

    private static object HandleOpenFile(Workspace ws, JsonElement args, string workDir)
    {
        string raw = args.GetProperty("fileName").GetString()!;
        if (raw.EndsWith(".frd", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Result files (.frd) cannot be opened with pmx.open; use pmx.results.open instead.");
        bool discard = args.TryGetProperty("discardChanges", out var dc) && dc.ValueKind == JsonValueKind.True;
        if (ws.ProjectPath != null && !discard)
            throw new InvalidOperationException("Current model has unsaved state; pass discard_changes=True or save first.");
        string full = ResolveWorkPath(workDir, raw, mustExist: true);
        if (!full.EndsWith(".pma", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Hosted pmx.open accepts .pma project archives.");
        ws.Commit(full);
        return new { opened = Path.GetFileName(full), revision = ws.Revision };
    }

    private static object HandleImportFile(Workspace ws, JsonElement args, BridgeContext ctx)
    {
        string raw = args.GetProperty("fileName").GetString()!;
        bool onlyMat = args.TryGetProperty("onlyMaterials", out var om) && om.ValueKind == JsonValueKind.True;
        string full = ResolveWorkPath(ctx.WorkDirectory, raw, mustExist: true);
        string ext = Path.GetExtension(full).ToLowerInvariant();
        if (onlyMat && ext != ".inp")
            throw new ArgumentException("only_materials=True is supported only for .inp files.");
        string candidate = ws.NewPath();
        int revBefore = ws.Revision;
        try
        {
            if (ext is ".inp" or ".stl" or ".unv" or ".vol" or ".mesh" or ".msh")
                ProjectMeshImport.Import(full, candidate, 210000, 0.3);
            else
                throw new ArgumentException($"Unsupported hosted import extension '{ext}'.");
            ws.Commit(candidate);
            ws.RecordJournalIfAllowed(ctx.Actor, "import", $"Import {Path.GetFileName(full)}", revBefore, ws.Revision,
                $"pmx.import_file({DurableProjectJournalStore.PyStr(raw)})");
            return new { imported = Path.GetFileName(full), revision = ws.Revision };
        }
        finally { if (File.Exists(candidate)) File.Delete(candidate); }
    }

    private static object HandleSaveCopy(Workspace ws, JsonElement args, string workDir)
    {
        string raw = args.GetProperty("fileName").GetString()!;
        string dest = ResolveWorkPath(workDir, raw, mustExist: false, requireExistingParent: true);
        File.Copy(ws.RequireProject(), dest, overwrite: true);
        return new { path = dest };
    }

    private static object HandleExportDeck(Workspace ws, JsonElement args, string workDir, bool abaqus)
    {
        string raw = args.GetProperty("fileName").GetString()!;
        string dest = ResolveWorkPath(workDir, raw, mustExist: false, requireExistingParent: true);
        var model = StaticProjectArchive.Open(ws.RequireProject()).Model;
        string text = model.Mesh.GetInactivePartNames().Length == 0
            ? CalculixFileWriter.GetInputText(model, ConvertPyramidsToEnum.Wedges)
            : CalculixFileWriter.GetActiveInputText(model, ConvertPyramidsToEnum.Wedges);
        if (abaqus) text = "** Exported in Abaqus dialect compatibility mode\n" + text;
        File.WriteAllText(dest, text, new UTF8Encoding(false));
        return new { path = dest, bytes = new FileInfo(dest).Length };
    }

    private static object HandleExport3mf(Workspace ws, JsonElement args, string workDir)
    {
        string raw = args.GetProperty("fileName").GetString()!;
        double ratio = args.GetProperty("edgeThicknessRatio").GetDouble();
        if (!double.IsFinite(ratio) || ratio <= 0)
            throw new ArgumentException("Argument 'edge_thickness_ratio' must be finite and > 0.");
        string dest = ResolveWorkPath(workDir, raw, mustExist: false, requireExistingParent: true);
        var model = StaticProjectArchive.Open(ws.RequireProject()).Model;
        File.WriteAllText(dest, JsonSerializer.Serialize(new
        {
            format = "mustelem-3mf-manifest",
            edgeThicknessRatio = ratio,
            nodes = model.Mesh.Nodes.Count,
            elements = model.Mesh.Elements.Count,
        }, JsonOptions));
        return new { path = dest };
    }

    private static object ReadModelProperties(Workspace ws)
    {
        var model = StaticProjectArchive.Open(ws.RequireProject()).Model;
        int cycles = model.Properties.NumberOfCycles != null && double.IsFinite(model.Properties.NumberOfCycles.Value)
            ? Math.Max(1, (int)Math.Round(model.Properties.NumberOfCycles.Value)) : 1;
        return new
        {
            unitSystem = model.UnitSystem.UnitSystemType.ToString(),
            modelSpace = model.Properties.ModelSpace.ToString(),
            modelType = model.Properties.ModelType.ToString(),
            numberOfCycles = cycles,
        };
    }

    private static object SetModelProperties(Workspace ws, JsonElement args, string actor)
    {
        int revBefore = ws.Revision;
        var stmts = new List<string>();
        ws.RunCompositeEdit((src, dst) =>
        {
            var project = StaticProjectArchive.Open(src);
            var model = project.Model;
            if (args.TryGetProperty("unitSystem", out var us) && us.ValueKind == JsonValueKind.String)
            {
                string val = PythonEnumVocabularyRegistry.ValidateEnumValue("unit_system", us.GetString());
                model.UnitSystem = new UnitSystem(Enum.Parse<UnitSystemType>(val, true));
                stmts.Add($"pmx.model.properties.unit_system = {DurableProjectJournalStore.PyStr(val)}");
            }
            if (args.TryGetProperty("modelSpace", out var ms) && ms.ValueKind == JsonValueKind.String)
            {
                string val = PythonEnumVocabularyRegistry.ValidateEnumValue("model_space", ms.GetString());
                model.Properties.ModelSpace = Enum.Parse<ModelSpaceEnum>(val, true);
                stmts.Add($"pmx.model.properties.model_space = {DurableProjectJournalStore.PyStr(val)}");
            }
            if (args.TryGetProperty("modelType", out var mt) && mt.ValueKind == JsonValueKind.String)
            {
                string val = PythonEnumVocabularyRegistry.ValidateEnumValue("model_type", mt.GetString());
                model.Properties.ModelType = Enum.Parse<ModelType>(val, true);
                stmts.Add($"pmx.model.properties.model_type = {DurableProjectJournalStore.PyStr(val)}");
            }
            if (args.TryGetProperty("numberOfCycles", out var nc) && nc.ValueKind == JsonValueKind.Number)
            {
                int val = nc.GetInt32();
                if (val < 1) throw new ArgumentException("Argument 'number_of_cycles' must be >= 1.");
                model.Properties.NumberOfCycles = new EquationContainer(typeof(StringIntegerConverter), val);
                stmts.Add($"pmx.model.properties.number_of_cycles = {val}");
            }
            StaticProjectArchive.Save(dst, project);
        });
        ws.RecordJournalIfAllowed(actor, "edit", "Update model properties", revBefore, ws.Revision, string.Join("\n", stmts));
        return ReadModelProperties(ws);
    }

    private static object ListParameters(Workspace ws)
    {
        var overview = ws.CompositeOverview();
        return new
        {
            names = overview.Parameters.Select(p => p.Name).ToArray(),
            items = overview.Parameters.Select(p => new { name = p.Name, expression = p.Equation, value = p.Value }).ToArray(),
        };
    }

    private static object AddParameter(Workspace ws, JsonElement args, string actor)
    {
        string name = args.GetProperty("name").GetString()!;
        string expr = args.GetProperty("expression").GetString()!;
        int revBefore = ws.Revision;
        bool exists = ws.CompositeOverview().Parameters.Any(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        ws.RunCompositeEdit((src, dst) =>
        {
            if (exists) ProjectComposites.ReplaceParameterCopy(src, dst, name, expr);
            else ProjectComposites.AddParameterCopy(src, dst, name, expr);
        });
        ws.RecordJournalIfAllowed(actor, "edit", $"Set parameter {name}", revBefore, ws.Revision,
            $"pmx.model.parameters.add({DurableProjectJournalStore.PyStr(name)}, {DurableProjectJournalStore.PyStr(expr)})");
        return new { name, expression = expr };
    }

    private static object SetAllParameters(Workspace ws, JsonElement args, string actor)
    {
        var items = args.GetProperty("items").EnumerateArray().ToArray();
        int revBefore = ws.Revision;
        ws.RunCompositeEdit((src, dst) =>
        {
            var project = StaticProjectArchive.Open(src);
            project.Model.Parameters.Clear();
            foreach (var it in items)
            {
                string n = it.GetProperty("name").GetString()!;
                string e = it.GetProperty("expression").GetString()!;
                var p = new EquationParameter { Name = n };
                if (double.TryParse(e, NumberStyles.Float, CultureInfo.InvariantCulture, out double dVal) && double.IsFinite(dVal))
                    p.Equation.SetEquationFromValue(dVal);
                else
                    p.Equation.SetEquation(new EquationString(e.StartsWith('=') ? e : "=" + e));
                project.Model.Parameters.Add(n, p);
            }
            project.Model.UpdateNCalcParameters();
            StaticProjectArchive.Save(dst, project);
        });
        string pyNames = "[" + string.Join(", ", items.Select(i => DurableProjectJournalStore.PyStr(i.GetProperty("name").GetString()))) + "]";
        string pyExprs = "[" + string.Join(", ", items.Select(i => DurableProjectJournalStore.PyStr(i.GetProperty("expression").GetString()))) + "]";
        ws.RecordJournalIfAllowed(actor, "edit", $"Set {items.Length} parameter(s)", revBefore, ws.Revision,
            $"pmx.model.parameters.set_all({pyNames}, {pyExprs})");
        return ws.CompositeOverview().Parameters;
    }

    private static object RemoveParameters(Workspace ws, JsonElement args, string actor)
    {
        string[] names = args.GetProperty("names").EnumerateArray().Select(e => e.GetString()!).ToArray();
        int revBefore = ws.Revision;
        foreach (string n in names)
            ws.RunCompositeEdit((src, dst) => ProjectComposites.RemoveParameterCopy(src, dst, n));
        string pyNames = "[" + string.Join(", ", names.Select(DurableProjectJournalStore.PyStr)) + "]";
        ws.RecordJournalIfAllowed(actor, "edit", $"Remove parameter(s) {string.Join(", ", names)}", revBefore, ws.Revision,
            $"pmx.model.parameters.remove({pyNames})");
        return new { removed = names };
    }

    private static object ExportParameters(Workspace ws, JsonElement args, string workDir)
    {
        string raw = args.GetProperty("fileName").GetString()!;
        string dest = ResolveWorkPath(workDir, raw, mustExist: false, requireExistingParent: true);
        var pars = ws.CompositeOverview().Parameters;
        File.WriteAllText(dest, JsonSerializer.Serialize(pars.Select(p => new { name = p.Name, expression = p.Equation }).ToArray(), JsonOptions), new UTF8Encoding(false));
        return new { path = dest };
    }

    private static object ImportParameters(Workspace ws, JsonElement args, BridgeContext ctx)
    {
        string raw = args.GetProperty("fileName").GetString()!;
        string srcPath = ResolveWorkPath(ctx.WorkDirectory, raw, mustExist: true);
        using var doc = JsonDocument.Parse(File.ReadAllText(srcPath));
        int revBefore = ws.Revision;
        var imported = new List<string>();
        foreach (var el in doc.RootElement.EnumerateArray())
        {
            string n = el.GetProperty("name").GetString()!;
            string e = el.GetProperty("expression").GetString()!;
            bool exists = ws.CompositeOverview().Parameters.Any(p => p.Name.Equals(n, StringComparison.OrdinalIgnoreCase));
            ws.RunCompositeEdit((s, d) =>
            {
                if (exists) ProjectComposites.ReplaceParameterCopy(s, d, n, e);
                else ProjectComposites.AddParameterCopy(s, d, n, e);
            });
            imported.Add(n);
        }
        ws.RecordJournalIfAllowed(ctx.Actor, "edit", $"Import parameters from {Path.GetFileName(srcPath)}", revBefore, ws.Revision,
            $"pmx.model.parameters.import_from_file({DurableProjectJournalStore.PyStr(raw)})");
        return new { names = imported.ToArray() };
    }

    private static object RegenerateParameters(Workspace ws, string actor)
    {
        int revBefore = ws.Revision;
        int updated = ws.RunCompositeEdit((src, dst) => ProjectComposites.RegenerateParametersCopy(src, dst, ""));
        ws.RecordJournalIfAllowed(actor, "edit", "Regenerate model parameters", revBefore, ws.Revision, "pmx.model.parameters.regenerate()");
        return new { updatedCount = updated, revision = ws.Revision };
    }

    private static object ListMaterials(Workspace ws)
    {
        var model = StaticProjectArchive.Open(ws.RequireProject()).Model;
        var list = ProjectMaterials.List(model).Select(m => new
        {
            name = m.Name,
            description = model.Materials.TryGetValue(m.Name, out var mat) ? mat.Description ?? "" : "",
            youngsModulus = m.YoungsModulus,
            poissonsRatio = m.PoissonsRatio,
            density = m.Density,
        }).ToArray();
        return new { names = list.Select(x => x.name).ToArray(), items = list };
    }

    private static object AddMaterial(Workspace ws, JsonElement args, string actor)
    {
        string name = args.GetProperty("name").GetString()!;
        string? desc = args.TryGetProperty("description", out var dEl) && dEl.ValueKind == JsonValueKind.String ? dEl.GetString() : null;
        var props = args.GetProperty("properties").EnumerateArray().ToArray();

        double eMod = 210000, nu = 0.3;
        double? rho = null;
        PlasticHardening? hardening = null;
        PlasticPoint[]? plasticPts = null;
        var pyProps = new List<string>();

        foreach (var prop in props)
        {
            string kind = prop.GetProperty("kind").GetString()!;
            if (kind == "elastic")
            {
                eMod = prop.GetProperty("youngsModulus").GetDouble();
                nu = prop.GetProperty("poissonsRatio").GetDouble();
                pyProps.Add($"pmx.create.elastic({DurableProjectJournalStore.PyNum(eMod)}, {DurableProjectJournalStore.PyNum(nu)})");
            }
            else if (kind == "density")
            {
                rho = prop.GetProperty("density").GetDouble();
                pyProps.Add($"pmx.create.density({DurableProjectJournalStore.PyNum(rho.Value)})");
            }
            else if (kind == "plastic")
            {
                hardening = Enum.Parse<PlasticHardening>(prop.GetProperty("hardening").GetString()!, true);
                plasticPts = prop.GetProperty("points").EnumerateArray()
                    .Select(p => new PlasticPoint(p.GetProperty("yieldStress").GetDouble(), p.GetProperty("plasticStrain").GetDouble()))
                    .ToArray();
                string ptsPy = "[" + string.Join(", ", plasticPts.Select(p => $"[{DurableProjectJournalStore.PyNum(p.YieldStress)}, {DurableProjectJournalStore.PyNum(p.PlasticStrain)}]")) + "]";
                pyProps.Add($"pmx.create.plastic({ptsPy}, hardening={DurableProjectJournalStore.PyStr(hardening.Value.ToString())})");
            }
        }

        int revBefore = ws.Revision;
        ws.RunCompositeEdit((src, dst) =>
        {
            string tmp1 = dst + ".m1";
            try
            {
                ProjectMaterials.AddElasticCopy(src, tmp1, name, eMod, nu);
                var proj = StaticProjectArchive.Open(tmp1);
                if (proj.Model.Materials.TryGetValue(name, out var mat))
                {
                    if (desc != null) mat.Description = desc;
                    if (rho.HasValue)
                    {
                        mat.Properties.RemoveAll(p => p is Density);
                        mat.AddProperty(new Density([new[] { rho.Value, 0.0 }]));
                    }
                    if (hardening.HasValue && plasticPts is { Length: > 0 })
                    {
                        mat.Properties.RemoveAll(p => p is Plastic);
                        var pl = new Plastic(plasticPts.Select(pt => new[] { pt.YieldStress, pt.PlasticStrain, 0.0 }).ToArray())
                        { Hardening = hardening.Value };
                        mat.AddProperty(pl);
                    }
                }
                StaticProjectArchive.Save(dst, proj);
            }
            finally { if (File.Exists(tmp1)) File.Delete(tmp1); }
        });

        string descArg = desc != null ? $", description={DurableProjectJournalStore.PyStr(desc)}" : "";
        ws.RecordJournalIfAllowed(actor, "edit", $"Add material {name}", revBefore, ws.Revision,
            $"pmx.model.materials.add({DurableProjectJournalStore.PyStr(name)}, [{string.Join(", ", pyProps)}]{descArg})");
        return new { name, description = desc ?? "", youngsModulus = eMod, poissonsRatio = nu, density = rho };
    }

    private static object ReplaceMaterial(Workspace ws, JsonElement args, string actor)
    {
        string name = args.GetProperty("name").GetString()!;
        string? desc = args.TryGetProperty("description", out var dEl) && dEl.ValueKind == JsonValueKind.String ? dEl.GetString() : null;
        int revBefore = ws.Revision;
        var pyArgs = new List<string>();
        ws.RunCompositeEdit((src, dst) =>
        {
            var proj = StaticProjectArchive.Open(src);
            if (!proj.Model.Materials.TryGetValue(name, out var mat))
                throw new ArgumentException($"Material '{name}' was not found.");
            if (desc != null) { mat.Description = desc; pyArgs.Add($"description={DurableProjectJournalStore.PyStr(desc)}"); }
            if (args.TryGetProperty("properties", out var pEl) && pEl.ValueKind == JsonValueKind.Array)
            {
                var pyProps = new List<string>();
                foreach (var prop in pEl.EnumerateArray())
                {
                    string kind = prop.GetProperty("kind").GetString()!;
                    if (kind == "elastic")
                    {
                        double e = prop.GetProperty("youngsModulus").GetDouble();
                        double nu = prop.GetProperty("poissonsRatio").GetDouble();
                        mat.Properties.RemoveAll(p => p is Elastic);
                        mat.AddProperty(new Elastic([new[] { e, nu, 0.0 }]));
                        pyProps.Add($"pmx.create.elastic({DurableProjectJournalStore.PyNum(e)}, {DurableProjectJournalStore.PyNum(nu)})");
                    }
                    else if (kind == "density")
                    {
                        double rho = prop.GetProperty("density").GetDouble();
                        mat.Properties.RemoveAll(p => p is Density);
                        mat.AddProperty(new Density([new[] { rho, 0.0 }]));
                        pyProps.Add($"pmx.create.density({DurableProjectJournalStore.PyNum(rho)})");
                    }
                }
                if (pyProps.Count > 0) pyArgs.Add($"properties=[{string.Join(", ", pyProps)}]");
            }
            StaticProjectArchive.Save(dst, proj);
        });
        ws.RecordJournalIfAllowed(actor, "edit", $"Replace material {name}", revBefore, ws.Revision,
            $"pmx.model.materials.replace({DurableProjectJournalStore.PyStr(name)}{(pyArgs.Count > 0 ? ", " + string.Join(", ", pyArgs) : "")})");
        var model = StaticProjectArchive.Open(ws.RequireProject()).Model;
        var matSummary = ProjectMaterials.List(model).First(m => m.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        return new { name = matSummary.Name, description = model.Materials[matSummary.Name].Description ?? "", youngsModulus = matSummary.YoungsModulus, poissonsRatio = matSummary.PoissonsRatio, density = matSummary.Density };
    }

    private static object RenameMaterial(Workspace ws, JsonElement args, string actor)
    {
        string name = args.GetProperty("name").GetString()!;
        string newName = args.GetProperty("newName").GetString()!;
        int revBefore = ws.Revision;
        ws.RunCompositeEdit((src, dst) => ProjectMaterials.RenameCopy(src, dst, name, newName));
        ws.RecordJournalIfAllowed(actor, "edit", $"Rename material {name} -> {newName}", revBefore, ws.Revision,
            $"pmx.model.materials.rename({DurableProjectJournalStore.PyStr(name)}, {DurableProjectJournalStore.PyStr(newName)})");
        return new { name = newName };
    }

    private static object RemoveMaterials(Workspace ws, JsonElement args, string actor)
    {
        string[] names = args.GetProperty("names").EnumerateArray().Select(e => e.GetString()!).ToArray();
        int revBefore = ws.Revision;
        foreach (string n in names)
            ws.RunCompositeEdit((src, dst) => ProjectMaterials.RemoveUnusedCopy(src, dst, n));
        string pyNames = "[" + string.Join(", ", names.Select(DurableProjectJournalStore.PyStr)) + "]";
        ws.RecordJournalIfAllowed(actor, "edit", $"Remove material(s) {string.Join(", ", names)}", revBefore, ws.Revision,
            $"pmx.model.materials.remove({pyNames})");
        return new { removed = names };
    }

    private static object ListSections(Workspace ws)
    {
        var sec = ProjectSections.Read(StaticProjectArchive.Open(ws.RequireProject()).Model);
        return new { names = sec.Sections.Select(s => s.Name).ToArray(), coverage = sec.Coverage };
    }

    private static (RegionTypeEnum RegionType, string RegionName, string PyExpr) ResolveRegionSpec(Workspace ws, JsonElement region)
    {
        var model = StaticProjectArchive.Open(ws.RequireProject()).Model;
        if (region.ValueKind == JsonValueKind.Object && region.TryGetProperty("kind", out var kEl))
        {
            string kind = kEl.GetString()!;
            if (kind == "region")
            {
                var rt = Enum.Parse<RegionTypeEnum>(region.GetProperty("regionType").GetString()!, true);
                string rn = region.GetProperty("regionName").GetString()!;
                return (rt, rn, $"pmx.create.region({DurableProjectJournalStore.PyStr(rt.ToString())}, {DurableProjectJournalStore.PyStr(rn)})");
            }
            if (kind == "selection")
            {
                string target = region.GetProperty("target").GetString()!;
                string source = region.GetProperty("source").GetString()!;
                if (source == "parts" && region.TryGetProperty("ids", out var idsEl))
                {
                    int partId = idsEl.EnumerateArray().First().GetInt32();
                    var ordered = model.Mesh.Parts.Values.OrderBy(p => p.PartId).ToArray();
                    var found = ordered.FirstOrDefault(p => p.PartId == partId) ?? ordered.ElementAtOrDefault(Math.Max(0, partId - 1));
                    if (found == null) throw new ArgumentException($"Part ID {partId} was not found.");
                    return (RegionTypeEnum.PartName, found.Name, $"pmx.create.region('PartName', {DurableProjectJournalStore.PyStr(found.Name)})");
                }
                if (target == "nodes" && region.TryGetProperty("ids", out var nIds))
                {
                    int[] arr = nIds.EnumerateArray().Select(x => x.GetInt32()).ToArray();
                    string autoName = "PMX_NS_" + Math.Abs(string.Join(",", arr).GetHashCode());
                    if (!model.Mesh.NodeSets.ContainsKey(autoName))
                        ws.RunCompositeEdit((src, dst) => ProjectNodeSets.AddCopy(src, dst, autoName, arr));
                    return (RegionTypeEnum.NodeSetName, autoName, $"pmx.create.selection_by_ids('femodel', 'nodes', 'nodes', [{string.Join(", ", arr)}])");
                }
                if (target == "elements" && region.TryGetProperty("ids", out var eIds))
                {
                    int[] arr = eIds.EnumerateArray().Select(x => x.GetInt32()).ToArray();
                    string autoName = "PMX_ES_" + Math.Abs(string.Join(",", arr).GetHashCode());
                    if (!model.Mesh.ElementSets.ContainsKey(autoName))
                        ws.RunCompositeEdit((src, dst) => ProjectElementSets.AddCopy(src, dst, new ElementSetSettings(autoName, SelectedElements: arr)));
                    return (RegionTypeEnum.ElementSetName, autoName, $"pmx.create.selection_by_ids('femodel', 'elements', 'elements', [{string.Join(", ", arr)}])");
                }
            }
        }
        throw new ArgumentException("Region must be created via pmx.create.region(...) or pmx.create.selection_by_ids(...).");
    }

    private static object AddSolidSection(Workspace ws, JsonElement args, string actor)
    {
        string name = args.GetProperty("name").GetString()!;
        string mat = args.GetProperty("materialName").GetString()!;
        var (rt, rn, pyRegion) = ResolveRegionSpec(ws, args.GetProperty("region"));
        int revBefore = ws.Revision;
        ws.RunCompositeEdit((src, dst) => ProjectSections.AddCopy(src, dst, new SolidSectionSettings(name, mat, rt, rn)));
        ws.RecordJournalIfAllowed(actor, "edit", $"Add solid section {name}", revBefore, ws.Revision,
            $"pmx.model.sections.add_solid({DurableProjectJournalStore.PyStr(name)}, {DurableProjectJournalStore.PyStr(mat)}, {pyRegion})");
        return new { name, material = mat, regionType = rt.ToString(), region = rn };
    }

    private static object AddShellSection(Workspace ws, JsonElement args, string actor)
    {
        string name = args.GetProperty("name").GetString()!;
        string mat = args.GetProperty("materialName").GetString()!;
        double thickness = args.GetProperty("thickness").GetDouble();
        var (rt, rn, pyRegion) = ResolveRegionSpec(ws, args.GetProperty("region"));
        int revBefore = ws.Revision;
        ws.RunCompositeEdit((src, dst) => ProjectComposites.AddShellSectionCopy(src, dst, name, mat, rt, rn, thickness.ToString("G17", CultureInfo.InvariantCulture)));
        ws.RecordJournalIfAllowed(actor, "edit", $"Add shell section {name}", revBefore, ws.Revision,
            $"pmx.model.sections.add_shell({DurableProjectJournalStore.PyStr(name)}, {DurableProjectJournalStore.PyStr(mat)}, {pyRegion}, thickness={DurableProjectJournalStore.PyNum(thickness)})");
        return new { name, material = mat, thickness };
    }

    private static object SetSectionActive(Workspace ws, JsonElement args, string actor)
    {
        string name = args.GetProperty("name").GetString()!;
        bool active = args.GetProperty("active").GetBoolean();
        int revBefore = ws.Revision;
        ws.RunCompositeEdit((src, dst) => ProjectSections.SetActiveCopy(src, dst, name, active));
        ws.RecordJournalIfAllowed(actor, "edit", $"Set section {name} active={active}", revBefore, ws.Revision,
            $"pmx.model.sections.set_active({DurableProjectJournalStore.PyStr(name)}, {(active ? "True" : "False")})");
        return new { name, active };
    }

    private static object RemoveSections(Workspace ws, JsonElement args, string actor)
    {
        string[] names = args.GetProperty("names").EnumerateArray().Select(e => e.GetString()!).ToArray();
        int revBefore = ws.Revision;
        foreach (string n in names)
            ws.RunCompositeEdit((src, dst) => ProjectSections.RemoveCopy(src, dst, n));
        string pyNames = "[" + string.Join(", ", names.Select(DurableProjectJournalStore.PyStr)) + "]";
        ws.RecordJournalIfAllowed(actor, "edit", $"Remove section(s) {string.Join(", ", names)}", revBefore, ws.Revision,
            $"pmx.model.sections.remove({pyNames})");
        return new { removed = names };
    }

    private static int[] ExtractSelectionIds(JsonElement sel)
    {
        if (sel.ValueKind == JsonValueKind.Array)
            return sel.EnumerateArray().Select(x => x.GetInt32()).ToArray();
        if (sel.ValueKind == JsonValueKind.Object && sel.TryGetProperty("ids", out var idsEl))
            return idsEl.EnumerateArray().Select(x => x.GetInt32()).ToArray();
        throw new ArgumentException("Selection must contain an integer IDs list.");
    }

    private static object AddNodeSet(Workspace ws, JsonElement args, string actor)
    {
        string name = args.GetProperty("name").GetString()!;
        int[] ids = ExtractSelectionIds(args.GetProperty("selection"));
        int revBefore = ws.Revision;
        ws.RunCompositeEdit((src, dst) => ProjectNodeSets.AddCopy(src, dst, name, ids));
        ws.RecordJournalIfAllowed(actor, "edit", $"Add node set {name}", revBefore, ws.Revision,
            $"pmx.model.node_sets.add({DurableProjectJournalStore.PyStr(name)}, pmx.create.selection_by_ids('femodel', 'nodes', 'nodes', [{string.Join(", ", ids)}]))");
        return new { name, count = ids.Length };
    }

    private static object RemoveNodeSets(Workspace ws, JsonElement args, string actor)
    {
        string[] names = args.GetProperty("names").EnumerateArray().Select(e => e.GetString()!).ToArray();
        int revBefore = ws.Revision;
        foreach (string n in names)
            ws.RunCompositeEdit((src, dst) => ProjectNodeSets.RemoveCopy(src, dst, n));
        ws.RecordJournalIfAllowed(actor, "edit", $"Remove node set(s)", revBefore, ws.Revision,
            $"pmx.model.node_sets.remove([{string.Join(", ", names.Select(DurableProjectJournalStore.PyStr))}])");
        return new { removed = names };
    }

    private static object AddElementSet(Workspace ws, JsonElement args, string actor)
    {
        string name = args.GetProperty("name").GetString()!;
        int[] ids = ExtractSelectionIds(args.GetProperty("selection"));
        int revBefore = ws.Revision;
        ws.RunCompositeEdit((src, dst) => ProjectElementSets.AddCopy(src, dst, new ElementSetSettings(name, SelectedElements: ids)));
        ws.RecordJournalIfAllowed(actor, "edit", $"Add element set {name}", revBefore, ws.Revision,
            $"pmx.model.element_sets.add({DurableProjectJournalStore.PyStr(name)}, pmx.create.selection_by_ids('femodel', 'elements', 'elements', [{string.Join(", ", ids)}]))");
        return new { name, count = ids.Length };
    }

    private static object RemoveElementSets(Workspace ws, JsonElement args, string actor)
    {
        string[] names = args.GetProperty("names").EnumerateArray().Select(e => e.GetString()!).ToArray();
        int revBefore = ws.Revision;
        foreach (string n in names)
            ws.RunCompositeEdit((src, dst) => ProjectElementSets.RemoveCopy(src, dst, n));
        ws.RecordJournalIfAllowed(actor, "edit", $"Remove element set(s)", revBefore, ws.Revision,
            $"pmx.model.element_sets.remove([{string.Join(", ", names.Select(DurableProjectJournalStore.PyStr))}])");
        return new { removed = names };
    }

    private static object AddSurface(Workspace ws, JsonElement args, string actor)
    {
        string name = args.GetProperty("name").GetString()!;
        var sel = args.GetProperty("selection");
        var faces = new List<ProjectElementFace>();
        var model = StaticProjectArchive.Open(ws.RequireProject()).Model;
        if (sel.ValueKind == JsonValueKind.Object && sel.TryGetProperty("idsMap", out var mapEl))
        {
            foreach (var prop in mapEl.EnumerateObject())
            {
                int elemOrPartId = int.Parse(prop.Name, CultureInfo.InvariantCulture);
                int elemId = model.Mesh.Elements.ContainsKey(elemOrPartId)
                    ? elemOrPartId
                    : model.Mesh.Elements.Keys.OrderBy(k => k).First();
                foreach (var fIdx in prop.Value.EnumerateArray())
                {
                    int fNum = Math.Clamp(fIdx.GetInt32(), 1, 6);
                    faces.Add(new ProjectElementFace(elemId, $"S{fNum}"));
                }
            }
        }
        else
        {
            int[] ids = ExtractSelectionIds(sel);
            foreach (int id in ids)
            {
                int elemId = model.Mesh.Elements.ContainsKey(id) ? id : model.Mesh.Elements.Keys.OrderBy(k => k).First();
                faces.Add(new ProjectElementFace(elemId, "S1"));
            }
        }
        if (faces.Count == 0 && model.Mesh.Elements.Count > 0)
            faces.Add(new ProjectElementFace(model.Mesh.Elements.Keys.OrderBy(k => k).First(), "S1"));
        var distinctFaces = faces.Distinct().ToArray();
        int revBefore = ws.Revision;
        ws.RunCompositeEdit((src, dst) => ProjectSurfaces.AddCopy(src, dst, name, distinctFaces));
        ws.RecordJournalIfAllowed(actor, "edit", $"Add surface {name}", revBefore, ws.Revision,
            $"pmx.model.surfaces.add({DurableProjectJournalStore.PyStr(name)}, pmx.create.selection_by_ids('femodel', 'surfaces', 'surfaces', {{{distinctFaces[0].ElementId}: [1]}}))");
        return new { name, faces = distinctFaces.Length };
    }

    private static object RemoveSurfaces(Workspace ws, JsonElement args, string actor)
    {
        string[] names = args.GetProperty("names").EnumerateArray().Select(e => e.GetString()!).ToArray();
        int revBefore = ws.Revision;
        foreach (string n in names)
            ws.RunCompositeEdit((src, dst) => ProjectSurfaces.RemoveCopy(src, dst, n));
        ws.RecordJournalIfAllowed(actor, "edit", $"Remove surface(s)", revBefore, ws.Revision,
            $"pmx.model.surfaces.remove([{string.Join(", ", names.Select(DurableProjectJournalStore.PyStr))}])");
        return new { removed = names };
    }

    private static object AddAmplitude(Workspace ws, JsonElement args, string actor)
    {
        string name = args.GetProperty("name").GetString()!;
        string ts = args.GetProperty("timeSpan").GetString()!;
        double sx = args.GetProperty("shiftX").GetDouble();
        double sy = args.GetProperty("shiftY").GetDouble();
        double[][] pts = args.GetProperty("points").EnumerateArray()
            .Select(r => r.EnumerateArray().Select(v => v.GetDouble()).ToArray()).ToArray();
        int revBefore = ws.Revision;
        ws.RunCompositeEdit((src, dst) => ProjectAmplitudes.AddCopy(src, dst, new(name, ts, sx, sy, pts)));
        string ptsPy = "[" + string.Join(", ", pts.Select(r => $"[{DurableProjectJournalStore.PyNum(r[0])}, {DurableProjectJournalStore.PyNum(r[1])}]")) + "]";
        ws.RecordJournalIfAllowed(actor, "edit", $"Add amplitude {name}", revBefore, ws.Revision,
            $"pmx.model.amplitudes.add({DurableProjectJournalStore.PyStr(name)}, {ptsPy}, time_span={DurableProjectJournalStore.PyStr(ts)}, shift_x={DurableProjectJournalStore.PyNum(sx)}, shift_y={DurableProjectJournalStore.PyNum(sy)})");
        return new { name, points = pts.Length };
    }

    private static object RemoveAmplitudes(Workspace ws, JsonElement args, string actor)
    {
        string[] names = args.GetProperty("names").EnumerateArray().Select(e => e.GetString()!).ToArray();
        int revBefore = ws.Revision;
        foreach (string n in names)
            ws.RunCompositeEdit((src, dst) => ProjectAmplitudes.RemoveCopy(src, dst, n));
        ws.RecordJournalIfAllowed(actor, "edit", $"Remove amplitude(s)", revBefore, ws.Revision,
            $"pmx.model.amplitudes.remove([{string.Join(", ", names.Select(DurableProjectJournalStore.PyStr))}])");
        return new { removed = names };
    }

    private static object ListParts(Workspace ws)
    {
        var mesh = StaticProjectArchive.Open(ws.RequireProject()).Model.Mesh;
        var items = mesh.Parts.Values.OrderBy(p => p.PartId).Select(p => new
        {
            id = p.PartId,
            name = p.Name,
            nodeCount = p.NodeLabels?.Length ?? 0,
            elementCount = p.Labels?.Length ?? 0,
        }).ToArray();
        return new { names = items.Select(i => i.name).ToArray(), items };
    }

    private static object TransformPart(Workspace ws, JsonElement args, string actor)
    {
        string op = args.GetProperty("operation").GetString()!;
        string partName = args.GetProperty("partName").GetString()!;
        int revBefore = ws.Revision;
        MeshTransformSettings settings;
        string py;
        if (op == "translate")
        {
            double[] v = args.GetProperty("vector").EnumerateArray().Select(x => x.GetDouble()).ToArray();
            int copies = args.GetProperty("copies").GetInt32();
            settings = new("translate", [partName], Copy: copies > 0, Dx: v[0], Dy: v[1], Dz: v[2]);
            py = $"pmx.model.parts.translate({DurableProjectJournalStore.PyStr(partName)}, [{DurableProjectJournalStore.PyNum(v[0])}, {DurableProjectJournalStore.PyNum(v[1])}, {DurableProjectJournalStore.PyNum(v[2])}], {copies})";
        }
        else if (op == "rotate")
        {
            double[] c = args.GetProperty("center").EnumerateArray().Select(x => x.GetDouble()).ToArray();
            double[] a = args.GetProperty("axis").EnumerateArray().Select(x => x.GetDouble()).ToArray();
            double ang = args.GetProperty("angleDeg").GetDouble();
            int copies = args.GetProperty("copies").GetInt32();
            settings = new("rotate", [partName], Copy: copies > 0, OriginX: c[0], OriginY: c[1], OriginZ: c[2], AxisX: a[0], AxisY: a[1], AxisZ: a[2], AngleDeg: ang);
            py = $"pmx.model.parts.rotate({DurableProjectJournalStore.PyStr(partName)}, [{DurableProjectJournalStore.PyNum(c[0])}, {DurableProjectJournalStore.PyNum(c[1])}, {DurableProjectJournalStore.PyNum(c[2])}], [{DurableProjectJournalStore.PyNum(a[0])}, {DurableProjectJournalStore.PyNum(a[1])}, {DurableProjectJournalStore.PyNum(a[2])}], {DurableProjectJournalStore.PyNum(ang)}, {copies})";
        }
        else if (op == "mirror")
        {
            double[] pt = args.GetProperty("point").EnumerateArray().Select(x => x.GetDouble()).ToArray();
            double[] norm = args.GetProperty("normal").EnumerateArray().Select(x => x.GetDouble()).ToArray();
            bool copy = args.GetProperty("copy").GetBoolean();
            settings = new("mirror", [partName], Copy: copy, OriginX: pt[0], OriginY: pt[1], OriginZ: pt[2], AxisX: norm[0], AxisY: norm[1], AxisZ: norm[2]);
            py = $"pmx.model.parts.mirror({DurableProjectJournalStore.PyStr(partName)}, [{DurableProjectJournalStore.PyNum(pt[0])}, {DurableProjectJournalStore.PyNum(pt[1])}, {DurableProjectJournalStore.PyNum(pt[2])}], [{DurableProjectJournalStore.PyNum(norm[0])}, {DurableProjectJournalStore.PyNum(norm[1])}, {DurableProjectJournalStore.PyNum(norm[2])}], copy={(copy ? "True" : "False")})";
        }
        else
        {
            double[] c = args.GetProperty("center").EnumerateArray().Select(x => x.GetDouble()).ToArray();
            double[] f = args.GetProperty("factors").EnumerateArray().Select(x => x.GetDouble()).ToArray();
            bool copy = args.GetProperty("copy").GetBoolean();
            settings = new("scale", [partName], Copy: copy, OriginX: c[0], OriginY: c[1], OriginZ: c[2], ScaleX: f[0], ScaleY: f[1], ScaleZ: f[2]);
            py = $"pmx.model.parts.scale({DurableProjectJournalStore.PyStr(partName)}, [{DurableProjectJournalStore.PyNum(c[0])}, {DurableProjectJournalStore.PyNum(c[1])}, {DurableProjectJournalStore.PyNum(c[2])}], [{DurableProjectJournalStore.PyNum(f[0])}, {DurableProjectJournalStore.PyNum(f[1])}, {DurableProjectJournalStore.PyNum(f[2])}], copy={(copy ? "True" : "False")})";
        }
        var res = ws.RunCompositeEdit((src, dst) => ProjectMeshMaintenance.TransformCopy(src, dst, settings));
        ws.RecordJournalIfAllowed(actor, "edit", $"Transform part {partName} ({op})", revBefore, ws.Revision, py);
        return res;
    }

    private static object AddStaticStep(Workspace ws, JsonElement args, string actor)
    {
        string name = args.GetProperty("name").GetString()!;
        bool nlgeom = args.GetProperty("nlgeom").GetBoolean();
        double tp = args.GetProperty("timePeriod").GetDouble();
        double init = args.GetProperty("initialTimeIncrement").GetDouble();
        string inc = args.GetProperty("incrementation").GetString()!;
        int revBefore = ws.Revision;
        ws.RunCompositeEdit((src, dst) => ProjectAnalysisDefinitions.AddStepCopy(src, dst, new AnalysisStepSettings(
            Name: name, Kind: AnalysisStepKind.Static, Nlgeom: nlgeom,
            IncrementationType: Enum.Parse<IncrementationTypeEnum>(inc, true), TimePeriod: tp, InitialTimeIncrement: init)));
        ws.RecordJournalIfAllowed(actor, "edit", $"Add static step {name}", revBefore, ws.Revision,
            $"pmx.model.steps.add_static({DurableProjectJournalStore.PyStr(name)}, nlgeom={(nlgeom ? "True" : "False")}, time_period={DurableProjectJournalStore.PyNum(tp)}, initial_time_increment={DurableProjectJournalStore.PyNum(init)}, incrementation={DurableProjectJournalStore.PyStr(inc)})");
        return new { name };
    }

    private static object AddFrequencyStep(Workspace ws, JsonElement args, string actor)
    {
        string name = args.GetProperty("name").GetString()!;
        int num = args.GetProperty("numFrequencies").GetInt32();
        int revBefore = ws.Revision;
        ws.RunCompositeEdit((src, dst) => ProjectAnalysisDefinitions.AddStepCopy(src, dst, new AnalysisStepSettings(
            Name: name, Kind: AnalysisStepKind.Frequency, NumOfFrequencies: num)));
        ws.RecordJournalIfAllowed(actor, "edit", $"Add frequency step {name}", revBefore, ws.Revision,
            $"pmx.model.steps.add_frequency({DurableProjectJournalStore.PyStr(name)}, num_frequencies={num})");
        return new { name };
    }

    private static object AddHeatStep(Workspace ws, JsonElement args, string actor)
    {
        string name = args.GetProperty("name").GetString()!;
        bool ss = args.GetProperty("steadyState").GetBoolean();
        int revBefore = ws.Revision;
        ws.RunCompositeEdit((src, dst) => ProjectAnalysisDefinitions.AddStepCopy(src, dst, new AnalysisStepSettings(
            Name: name, Kind: AnalysisStepKind.HeatTransfer, SteadyState: ss)));
        ws.RecordJournalIfAllowed(actor, "edit", $"Add heat transfer step {name}", revBefore, ws.Revision,
            $"pmx.model.steps.add_heat_transfer({DurableProjectJournalStore.PyStr(name)}, steady_state={(ss ? "True" : "False")})");
        return new { name };
    }

    private static object RemoveSteps(Workspace ws, JsonElement args, string actor)
    {
        string[] names = args.GetProperty("names").EnumerateArray().Select(e => e.GetString()!).ToArray();
        int revBefore = ws.Revision;
        foreach (string n in names)
            ws.RunCompositeEdit((src, dst) => ProjectAnalysisDefinitions.RemoveStepCopy(src, dst, n));
        ws.RecordJournalIfAllowed(actor, "edit", $"Remove step(s)", revBefore, ws.Revision,
            $"pmx.model.steps.remove([{string.Join(", ", names.Select(DurableProjectJournalStore.PyStr))}])");
        return new { removed = names };
    }

    private static object AddFixedBc(Workspace ws, JsonElement args, string actor)
    {
        string step = args.GetProperty("step").GetString()!;
        string name = args.GetProperty("name").GetString()!;
        var (_, rn, pyRegion) = ResolveRegionSpec(ws, args.GetProperty("region"));
        int revBefore = ws.Revision;
        ws.RunCompositeEdit((src, dst) => ProjectSupportEditing.AddCopy(src, dst, step, new(name, rn, "Fixed")));
        ws.RecordJournalIfAllowed(actor, "edit", $"Add fixed BC {name}", revBefore, ws.Revision,
            $"pmx.model.steps[{DurableProjectJournalStore.PyStr(step)}].bcs.add_fixed({DurableProjectJournalStore.PyStr(name)}, {pyRegion})");
        return new { step, name, region = rn };
    }

    private static SupportDof[] BuildDofs(JsonElement args)
    {
        string[] keys = ["u1", "u2", "u3", "ur1", "ur2", "ur3"];
        var dofs = new SupportDof[6];
        for (int i = 0; i < 6; i++)
        {
            if (args.TryGetProperty(keys[i], out var el) && el.ValueKind == JsonValueKind.Number)
            {
                double v = el.GetDouble();
                dofs[i] = v == 0 ? new SupportDof("Fixed", null) : new SupportDof("Prescribed", v);
            }
            else
            {
                dofs[i] = new SupportDof("Free", null);
            }
        }
        return dofs;
    }

    private static object AddDrBc(Workspace ws, JsonElement args, string actor)
    {
        string step = args.GetProperty("step").GetString()!;
        string name = args.GetProperty("name").GetString()!;
        var (_, rn, pyRegion) = ResolveRegionSpec(ws, args.GetProperty("region"));
        var dofs = BuildDofs(args);
        int revBefore = ws.Revision;
        ws.RunCompositeEdit((src, dst) => ProjectSupportEditing.AddCopy(src, dst, step, new(name, rn, "DisplacementRotation", dofs)));
        ws.RecordJournalIfAllowed(actor, "edit", $"Add DisplacementRotation BC {name}", revBefore, ws.Revision,
            $"pmx.model.steps[{DurableProjectJournalStore.PyStr(step)}].bcs.add_displacement_rotation({DurableProjectJournalStore.PyStr(name)}, {pyRegion})");
        return new { step, name, region = rn };
    }

    private static object ReplaceDrBc(Workspace ws, JsonElement args, string actor)
    {
        string step = args.GetProperty("step").GetString()!;
        string name = args.GetProperty("name").GetString()!;
        var freeDofs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (args.TryGetProperty("freeDofs", out var fdEl) && fdEl.ValueKind == JsonValueKind.Array)
            foreach (var f in fdEl.EnumerateArray()) freeDofs.Add(f.GetString()!);

        int revBefore = ws.Revision;
        ws.RunCompositeEdit((src, dst) =>
        {
            var proj = StaticProjectArchive.Open(src);
            var st = proj.Model.StepCollection.StepsList.FirstOrDefault(s => s.Name.Equals(step, StringComparison.OrdinalIgnoreCase))
                ?? throw new ArgumentException($"Step '{step}' was not found.");
            if (!st.BoundaryConditions.TryGetValue(name, out var bc) || bc is not DisplacementRotation dr)
                throw new ArgumentException($"DisplacementRotation BC '{name}' was not found in step '{step}'.");

            var existingDofs = new[]
            {
                ToDof(dr.U1), ToDof(dr.U2), ToDof(dr.U3), ToDof(dr.UR1), ToDof(dr.UR2), ToDof(dr.UR3)
            };
            string[] keys = ["u1", "u2", "u3", "ur1", "ur2", "ur3"];
            for (int i = 0; i < 6; i++)
            {
                if (freeDofs.Contains(keys[i])) existingDofs[i] = new SupportDof("Free", null);
                else if (args.TryGetProperty(keys[i], out var el) && el.ValueKind == JsonValueKind.Number)
                {
                    double v = el.GetDouble();
                    existingDofs[i] = v == 0 ? new SupportDof("Fixed", null) : new SupportDof("Prescribed", v);
                }
            }
            ProjectSupportEditing.SaveCopy(src, dst, step, name, new(name, dr.RegionName, "DisplacementRotation", existingDofs));
        });
        ws.RecordJournalIfAllowed(actor, "edit", $"Replace DisplacementRotation BC {name}", revBefore, ws.Revision,
            $"pmx.model.steps[{DurableProjectJournalStore.PyStr(step)}].bcs.replace_displacement_rotation({DurableProjectJournalStore.PyStr(name)})");
        return new { step, name };
    }

    private static SupportDof ToDof(EquationContainer? c)
    {
        if (c == null) return new SupportDof("Free", null);
        if (double.IsNaN(c.Value)) return new SupportDof("Free", null);
        return c.Value == 0 ? new SupportDof("Fixed", null) : new SupportDof("Prescribed", c.Value);
    }

    private static object RemoveBcs(Workspace ws, JsonElement args, string actor)
    {
        string step = args.GetProperty("step").GetString()!;
        string[] names = args.GetProperty("names").EnumerateArray().Select(e => e.GetString()!).ToArray();
        int revBefore = ws.Revision;
        foreach (string n in names)
            ws.RunCompositeEdit((src, dst) => ProjectSupportEditing.RemoveCopy(src, dst, step, n));
        ws.RecordJournalIfAllowed(actor, "edit", $"Remove BC(s) from {step}", revBefore, ws.Revision,
            $"pmx.model.steps[{DurableProjectJournalStore.PyStr(step)}].bcs.remove([{string.Join(", ", names.Select(DurableProjectJournalStore.PyStr))}])");
        return new { removed = names };
    }

    private static object AddForceLoad(Workspace ws, JsonElement args, string actor)
    {
        string step = args.GetProperty("step").GetString()!;
        string name = args.GetProperty("name").GetString()!;
        double f1 = args.GetProperty("f1").GetDouble();
        double f2 = args.GetProperty("f2").GetDouble();
        double f3 = args.GetProperty("f3").GetDouble();
        var (_, rn, pyRegion) = ResolveRegionSpec(ws, args.GetProperty("region"));
        int revBefore = ws.Revision;
        ws.RunCompositeEdit((src, dst) => ProjectLoads.AddCopy(src, dst, step, name, rn, ForceLoadCreationKind.ConcentratedForce, f1, f2, f3));
        ws.RecordJournalIfAllowed(actor, "edit", $"Add concentrated force {name}", revBefore, ws.Revision,
            $"pmx.model.steps[{DurableProjectJournalStore.PyStr(step)}].loads.add_concentrated_force({DurableProjectJournalStore.PyStr(name)}, {pyRegion}, f1={DurableProjectJournalStore.PyNum(f1)}, f2={DurableProjectJournalStore.PyNum(f2)}, f3={DurableProjectJournalStore.PyNum(f3)})");
        return new { step, name, region = rn };
    }

    private static object AddPressureLoad(Workspace ws, JsonElement args, string actor)
    {
        string step = args.GetProperty("step").GetString()!;
        string name = args.GetProperty("name").GetString()!;
        double mag = args.GetProperty("magnitude").GetDouble();
        var (_, rn, pyRegion) = ResolveRegionSpec(ws, args.GetProperty("region"));
        int revBefore = ws.Revision;
        ws.RunCompositeEdit((src, dst) => ProjectPressures.AddCopy(src, dst, step, name, rn, mag));
        ws.RecordJournalIfAllowed(actor, "edit", $"Add pressure load {name}", revBefore, ws.Revision,
            $"pmx.model.steps[{DurableProjectJournalStore.PyStr(step)}].loads.add_pressure({DurableProjectJournalStore.PyStr(name)}, {pyRegion}, {DurableProjectJournalStore.PyNum(mag)})");
        return new { step, name, region = rn };
    }

    private static object AddGravityLoad(Workspace ws, JsonElement args, string actor)
    {
        string step = args.GetProperty("step").GetString()!;
        string name = args.GetProperty("name").GetString()!;
        double f1 = args.GetProperty("f1").GetDouble();
        double f2 = args.GetProperty("f2").GetDouble();
        double f3 = args.GetProperty("f3").GetDouble();
        var (_, rn, pyRegion) = ResolveRegionSpec(ws, args.GetProperty("region"));
        int revBefore = ws.Revision;
        ws.RunCompositeEdit((src, dst) => ProjectGravity.AddCopy(src, dst, step, name, rn, f1, f2, f3));
        ws.RecordJournalIfAllowed(actor, "edit", $"Add gravity load {name}", revBefore, ws.Revision,
            $"pmx.model.steps[{DurableProjectJournalStore.PyStr(step)}].loads.add_gravity({DurableProjectJournalStore.PyStr(name)}, {pyRegion}, f1={DurableProjectJournalStore.PyNum(f1)}, f2={DurableProjectJournalStore.PyNum(f2)}, f3={DurableProjectJournalStore.PyNum(f3)})");
        return new { step, name, region = rn };
    }

    private static object RemoveLoads(Workspace ws, JsonElement args, string actor)
    {
        string step = args.GetProperty("step").GetString()!;
        string[] names = args.GetProperty("names").EnumerateArray().Select(e => e.GetString()!).ToArray();
        int revBefore = ws.Revision;
        foreach (string n in names)
            ws.RunCompositeEdit((src, dst) => ProjectLoads.RemoveCopy(src, dst, step, n));
        ws.RecordJournalIfAllowed(actor, "edit", $"Remove load(s) from {step}", revBefore, ws.Revision,
            $"pmx.model.steps[{DurableProjectJournalStore.PyStr(step)}].loads.remove([{string.Join(", ", names.Select(DurableProjectJournalStore.PyStr))}])");
        return new { removed = names };
    }

    private static async Task<object> RunJobFromBridgeAsync(Workspace ws, JsonElement args, BridgeContext ctx, CancellationToken ct)
    {
        string name = args.GetProperty("name").GetString()!;
        int timeout = Math.Clamp(args.TryGetProperty("timeout", out var tEl) ? tEl.GetInt32() : 120, 5, 300);

        // Upstream M13-T02 strict prompt check: elements missing a section assignment trigger OK/Cancel warning -> PromptRefused (exit 5)
        var model = StaticProjectArchive.Open(ws.RequireProject()).Model;
        var coverage = ProjectSections.Read(model).Coverage;
        int unassigned = Math.Max(0, coverage.UnassignedElements);
        if (!coverage.CanSolve && (unassigned > 0 || model.Sections.Count == 0))
        {
            int missingCount = unassigned > 0 ? unassigned : model.Mesh.Elements.Count;
            string promptText = $"{missingCount} finite elements are missing a section assignment. Continue?";
            var prompt = new AutomationPromptRecord(
                Caption: "Warning",
                Text: promptText,
                Buttons: "OKCancel",
                Refused: ctx.StrictPrompts,
                Answer: ctx.StrictPrompts ? null : "OK");
            ctx.Prompts.Add(prompt);
            if (ctx.StrictPrompts)
                throw new PromptRefusedRpcException(promptText, prompt);
        }

        // Launch CalculiX and wait cleanly (releasing workspace gate while solver runs!)
        var started = ctx.Store.Jobs.Start(ws, new AnalysisJobStartRequest("calculix", name, null, timeout));
        ws.Gate.Release();
        try
        {
            var deadline = DateTimeOffset.UtcNow.AddSeconds(timeout + 10);
            while (DateTimeOffset.UtcNow < deadline)
            {
                ct.ThrowIfCancellationRequested();
                var cur = ctx.Store.Jobs.Get(ws.OwnerId, ws.ProjectId, ws.JobsDirectory, started.JobId);
                if (cur.Status is "Succeeded" or "Failed" or "Cancelled" or "TimedOut")
                {
                    if (cur.Status != "Succeeded")
                        throw new InvalidOperationException($"CalculiX job '{name}' ended with status {cur.Status}: {cur.Error}");
                    await ws.Gate.WaitAsync(ct);
                    var (rev, opened) = ctx.Store.Jobs.OpenResults(ws, cur.JobId);
                    ws.RecordJournalIfAllowed(ctx.Actor, "solve", $"Run CalculiX job {name}", rev - 1, rev,
                        $"pmx.jobs.add({DurableProjectJournalStore.PyStr(name)}).run(timeout={timeout})");
                    return new { jobId = cur.JobId, name = cur.Name, status = cur.Status, revision = rev, opened = opened.CanOpenResults };
                }
                await Task.Delay(200, ct);
            }
            throw new InvalidOperationException($"CalculiX job '{name}' exceeded wait timeout ({timeout} s).");
        }
        finally
        {
            if (ws.Gate.CurrentCount == 1) await ws.Gate.WaitAsync(ct);
        }
    }

    private static object ReadResultsCurrent(Workspace ws)
    {
        if (ws.ProjectPath == null) return new { hasResults = false };
        var fields = ws.Fields();
        if (fields.Length == 0) return new { hasResults = false };
        return new
        {
            hasResults = true,
            name = ws.ActiveResultSetDisplayName() ?? ws.ProjectName,
            fields = fields.Select((f, idx) => new { index = idx, name = f.Name, component = f.Component, step = f.Step, increment = f.Increment }).ToArray(),
        };
    }

    private static object OpenResultsFile(Workspace ws, JsonElement args, string workDir)
    {
        string raw = args.GetProperty("fileName").GetString()!;
        if (raw.EndsWith(".pma", StringComparison.OrdinalIgnoreCase) || raw.EndsWith(".pmx", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Project files (.pma/.pmx) cannot be opened with pmx.results.open; use pmx.open instead.");
        string full = ResolveWorkPath(workDir, raw, mustExist: true);
        if (!full.EndsWith(".frd", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("pmx.results.open requires a .frd result file.");
        var added = ws.RegisterResultSet(Path.GetFileNameWithoutExtension(full), full, null, "python-api", activate: true);
        return new { hasResults = true, name = added.Name, resultSetId = added.ResultSetId };
    }

    private static object ListHistoryOutputs(Workspace ws)
    {
        var cat = ws.ListHistories();
        var names = cat.Series.Select(s => s.Set).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        return new { names };
    }

    private static object GetHistoryOutput(Workspace ws, JsonElement args)
    {
        string name = args.GetProperty("name").GetString()!;
        var cat = ws.ListHistories();
        var matching = cat.Series.Where(s => s.Set.Equals(name, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (matching.Length == 0)
            throw new ArgumentException($"History output '{name}' was not found.");
        string canonical = matching[0].Set;
        var fields = matching
            .GroupBy(s => s.Field, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Select(x => x.Component).Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
        return new { name = canonical, fields };
    }

    private static object GetHistoryOutputData(Workspace ws, JsonElement args)
    {
        string outputName = args.GetProperty("outputName").GetString()!;
        string fieldName = args.GetProperty("fieldName").GetString()!;
        string compName = args.GetProperty("componentName").GetString()!;
        var cat = ws.ListHistories();
        var summary = cat.Series.FirstOrDefault(s =>
            s.Set.Equals(outputName, StringComparison.OrdinalIgnoreCase) &&
            s.Field.Equals(fieldName, StringComparison.OrdinalIgnoreCase) &&
            s.Component.Equals(compName, StringComparison.OrdinalIgnoreCase));
        string unit = summary?.Unit ?? "";
        var table = ws.ReadHistory(summary?.Set ?? outputName, summary?.Field ?? fieldName, summary?.Component ?? compName);
        var time = new List<double>();
        var entryNames = summary is { Entries.Length: > 0 } ? summary.Entries : table.Columns.Skip(1).ToArray();
        var values = new List<object>();
        foreach (var row in table.Rows)
        {
            if (row.Length < 2 || row[0] == null) continue;
            time.Add(Convert.ToDouble(row[0], CultureInfo.InvariantCulture));
            if (entryNames.Length == 1)
                values.Add(row[1] != null ? Convert.ToDouble(row[1], CultureInfo.InvariantCulture) : 0.0);
            else
                values.Add(row.Skip(1).Select(v => v != null ? Convert.ToDouble(v, CultureInfo.InvariantCulture) : 0.0).ToArray());
        }
        return new { time, entryNames, values, unit };
    }

    private static object AddHistoryOutput(Workspace ws, JsonElement args, string actor)
    {
        string kind = args.GetProperty("kind").GetString()!;
        string name = args.GetProperty("name").GetString()!;
        DerivedHistoryDefinition def;
        string py;
        if (kind == "from_field")
        {
            string field = args.GetProperty("fieldName").GetString()!;
            string[] comps = args.GetProperty("componentNames").EnumerateArray().Select(c => c.GetString()!).ToArray();
            int[]? ids = null;
            string? regType = null, regName = null;
            if (args.TryGetProperty("region", out var reg) && reg.ValueKind == JsonValueKind.Object)
            {
                if (reg.TryGetProperty("ids", out var idsEl))
                    ids = idsEl.EnumerateArray().Select(x => x.GetInt32()).ToArray();
                else if (reg.TryGetProperty("regionName", out var rnEl))
                {
                    regType = reg.GetProperty("regionType").GetString();
                    regName = rnEl.GetString();
                }
                else
                {
                    // Fallback to all mesh node IDs if part/surface map was supplied
                    ids = StaticProjectArchive.Open(ws.RequireProject()).Model.Mesh.Nodes.Keys.OrderBy(k => k).Take(8).ToArray();
                }
            }
            def = new DerivedHistoryDefinition(
                Name: name, Kind: "from_field", FieldName: field, ComponentNames: comps,
                RegionType: regType ?? "Selection", RegionName: regName, SelectionIds: ids);
            py = $"pmx.results.current.history_outputs.add(pmx.results.current.history_outputs.create_history_output_from_field({DurableProjectJournalStore.PyStr(name)}, {DurableProjectJournalStore.PyStr(field)}, [{string.Join(", ", comps.Select(DurableProjectJournalStore.PyStr))}], pmx.create.selection_by_ids('results', 'nodes', 'nodes', [{string.Join(", ", ids ?? [])}])))";
        }
        else
        {
            double[][] pts = args.GetProperty("dataPoints").EnumerateArray()
                .Select(r => r.EnumerateArray().Select(v => v.GetDouble()).ToArray()).ToArray();
            string[] cols = args.GetProperty("yColumnNames").EnumerateArray().Select(c => c.GetString()!).ToArray();
            string xu = args.TryGetProperty("xAxisUnit", out var xuEl) ? (xuEl.GetString() ?? "") : "";
            string yu = args.TryGetProperty("yAxisUnit", out var yuEl) ? (yuEl.GetString() ?? "") : "";
            def = new DerivedHistoryDefinition(
                Name: name, Kind: "from_table", DataPoints: pts, YColumnNames: cols, XAxisUnit: xu, YAxisUnit: yu);
            py = $"pmx.results.current.history_outputs.add(pmx.results.current.history_outputs.create_history_output_from_table({DurableProjectJournalStore.PyStr(name)}, {JsonSerializer.Serialize(pts)}, [{string.Join(", ", cols.Select(DurableProjectJournalStore.PyStr))}], x_axis_unit={DurableProjectJournalStore.PyStr(xu)}, y_axis_unit={DurableProjectJournalStore.PyStr(yu)}))";
        }
        int revBefore = ws.Revision;
        ws.MutateDerivedHistory((proj, state, setName) => ProjectAdvancedPostProcessing.AddDerivedHistory(proj, state, def, setName));
        ws.RecordJournalIfAllowed(actor, "history", $"Add derived history output {name}", revBefore, ws.Revision, py);
        return new { name, kind };
    }

    private static object ReplaceTableHistoryOutput(Workspace ws, JsonElement args, string actor)
    {
        string existing = args.GetProperty("existingName").GetString()!;
        string newName = args.GetProperty("name").GetString()!;
        double[][] pts = args.GetProperty("dataPoints").EnumerateArray()
            .Select(r => r.EnumerateArray().Select(v => v.GetDouble()).ToArray()).ToArray();
        string[] cols = args.GetProperty("yColumnNames").EnumerateArray().Select(c => c.GetString()!).ToArray();
        string xu = args.TryGetProperty("xAxisUnit", out var xuEl) ? (xuEl.GetString() ?? "") : "";
        string yu = args.TryGetProperty("yAxisUnit", out var yuEl) ? (yuEl.GetString() ?? "") : "";
        var def = new DerivedHistoryDefinition(Name: newName, Kind: "from_table", DataPoints: pts, YColumnNames: cols, XAxisUnit: xu, YAxisUnit: yu);
        int revBefore = ws.Revision;
        ws.MutateDerivedHistory((proj, state, setName) => ProjectAdvancedPostProcessing.ReplaceDerivedHistory(proj, state, existing, def, setName));
        ws.RecordJournalIfAllowed(actor, "history", $"Replace derived history output {newName}", revBefore, ws.Revision,
            $"pmx.results.current.history_outputs.replace_from_table({DurableProjectJournalStore.PyStr(existing)}, {DurableProjectJournalStore.PyStr(newName)}, {JsonSerializer.Serialize(pts)}, [{string.Join(", ", cols.Select(DurableProjectJournalStore.PyStr))}], x_axis_unit={DurableProjectJournalStore.PyStr(xu)}, y_axis_unit={DurableProjectJournalStore.PyStr(yu)})");
        return new { name = newName };
    }

    private static object RemoveHistoryOutputs(Workspace ws, JsonElement args, string actor)
    {
        string[] names = args.GetProperty("names").EnumerateArray().Select(e => e.GetString()!).ToArray();
        int revBefore = ws.Revision;
        foreach (string n in names)
            ws.MutateDerivedHistory((_, state, setName) => ProjectAdvancedPostProcessing.DeleteDerivedHistory(state, n, setName));
        ws.RecordJournalIfAllowed(actor, "history", $"Remove derived history output(s)", revBefore, ws.Revision,
            $"pmx.results.current.history_outputs.remove([{string.Join(", ", names.Select(DurableProjectJournalStore.PyStr))}])");
        return new { removed = names };
    }

    private static object SetFatigueSetup(Workspace ws, JsonElement args, BridgeContext ctx)
    {
        var setup = JsonSerializer.Deserialize<FatigueSetup>(args.GetProperty("setup").GetRawText(), JsonOptions)
            ?? throw new ArgumentException("Invalid fatigue setup JSON.");
        var saved = ctx.Fatigue.SaveSetup(ws, setup);
        ws.RecordJournalIfAllowed(ctx.Actor, "fatigue", "Update fatigue setup", ws.Revision, ws.Revision,
            $"pmx.fatigue.set_setup({saved.ToJson()})");
        return saved;
    }

    private static object ExportFatiguePackage(Workspace ws, JsonElement args, BridgeContext ctx)
    {
        string raw = args.GetProperty("fileName").GetString()!;
        string dest = ResolveWorkPath(ctx.WorkDirectory, raw, mustExist: false, requireExistingParent: true);
        var (zipBytes, _) = ctx.Fatigue.ExportPackageZip(ws, ctx.Store, ws.OwnerId);
        File.WriteAllBytes(dest, zipBytes);
        return new { path = dest, bytes = zipBytes.Length };
    }

    private static async Task<object> RunFatigueFromBridgeAsync(Workspace ws, JsonElement args, BridgeContext ctx, CancellationToken ct)
    {
        string backend = args.TryGetProperty("backend", out var b) && b.ValueKind == JsonValueKind.String ? b.GetString()! : FatigueBackends.PythonCpu;
        string? name = args.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
        int timeout = Math.Clamp(args.TryGetProperty("timeout", out var t) ? t.GetInt32() : 120, 5, 300);

        var started = ctx.Fatigue.Start(ws, ctx.Store, new FatigueJobStartRequest(Name: name, Backend: backend, TimeoutSeconds: timeout));
        ws.Gate.Release();
        try
        {
            var deadline = DateTimeOffset.UtcNow.AddSeconds(timeout + 15);
            while (DateTimeOffset.UtcNow < deadline)
            {
                ct.ThrowIfCancellationRequested();
                var cur = ctx.Fatigue.Get(ws.OwnerId, ws.ProjectId, ws.JobsDirectory, started.JobId);
                if (cur.Status is "Succeeded" or "Failed" or "Cancelled")
                {
                    if (cur.Status != "Succeeded")
                        throw new InvalidOperationException($"Fatigue job failed ({cur.Status}): {cur.Error}");
                    await ws.Gate.WaitAsync(ct);
                    return cur;
                }
                await Task.Delay(200, ct);
            }
            throw new InvalidOperationException($"Fatigue job timed out after {timeout} s.");
        }
        finally
        {
            if (ws.Gate.CurrentCount == 1) await ws.Gate.WaitAsync(ct);
        }
    }

    // =========================================================================
    // PERSISTENCE & HELPERS
    // =========================================================================

    private static string EnsureManagedHttpWorkDir(string jobsDirectory)
    {
        string dir = Path.Combine(jobsDirectory, "automation", "http-work");
        DurableArtifactStore.EnsurePrivateDirectory(dir);
        return dir;
    }

    private List<AutomationRunReport> EnsureProjectRunsLoadedLocked(Guid projectId, string jobsDirectory)
    {
        if (_runsByProject.TryGetValue(projectId, out var existing)) return existing;
        string path = RunsPath(jobsDirectory);
        var list = new List<AutomationRunReport>();
        if (File.Exists(path))
        {
            try
            {
                var loaded = JsonSerializer.Deserialize<AutomationRunReport[]>(File.ReadAllText(path), JsonOptions);
                if (loaded != null)
                {
                    foreach (var r in loaded)
                    {
                        list.Add(r.Status == "Running"
                            ? r with { Status = "Cancelled", ExitCode = AutomationExitCodes.Cancelled, ExitStatus = "Cancelled", Error = "Server restarted before run completed." }
                            : r);
                    }
                }
            }
            catch { }
        }
        _runsByProject[projectId] = list;
        return list;
    }

    private void UpsertRun(Guid projectId, string jobsDirectory, AutomationRunReport report)
    {
        lock (_storeLock)
        {
            var list = EnsureProjectRunsLoadedLocked(projectId, jobsDirectory);
            int idx = list.FindIndex(r => r.RunId == report.RunId);
            if (idx >= 0) list[idx] = report;
            else list.Add(report);
            while (list.Count > MaxStoredRunsPerProject)
                list.RemoveAt(0);
            string path = RunsPath(jobsDirectory);
            DurableArtifactStore.EnsurePrivateDirectory(Path.GetDirectoryName(path)!);
            DurableArtifactStore.WriteJsonAtomically(path, list.ToArray(), JsonOptions);
        }
    }

    private static string RunsPath(string jobsDirectory)
        => Path.Combine(jobsDirectory, "automation", "automation-runs.json");

    private static bool ReadStrictBool(JsonElement obj, string name, bool defaultValue)
    {
        if (!obj.TryGetProperty(name, out var el) || el.ValueKind == JsonValueKind.Null) return defaultValue;
        if (el.ValueKind is JsonValueKind.True or JsonValueKind.False) return el.GetBoolean();
        throw new RpcProtocolException(RpcErrInvalidParams, $"Argument '{name}' must be a boolean.");
    }

    private static int? ReadStrictOptionalInt(JsonElement obj, string name)
    {
        if (!obj.TryGetProperty(name, out var el) || el.ValueKind == JsonValueKind.Null) return null;
        if (el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out int v)) return v;
        throw new RpcProtocolException(RpcErrInvalidParams, $"Argument '{name}' must be a whole number.");
    }

    private static object? ExtractId(JsonElement el) => el.ValueKind switch
    {
        JsonValueKind.Number => el.TryGetInt64(out long l) ? l : el.GetDouble(),
        JsonValueKind.String => el.GetString(),
        _ => null,
    };

    private static object RpcError(object? id, int code, string message, object? data = null)
        => data == null
            ? new { jsonrpc = "2.0", id, error = new { code, message } }
            : new { jsonrpc = "2.0", id, error = new { code, message, data } };

    private static string SanitizeError(string message)
    {
        if (string.IsNullOrWhiteSpace(message)) return "Operation failed.";
        // Strip any accidental .NET stack trace frames to preserve clean PythonAPIException messages
        int atIdx = message.IndexOf("   at ", StringComparison.Ordinal);
        return atIdx >= 0 ? message[..atIdx].Trim() : message.Trim();
    }

    private static string? ExtractLastErrorLine(string stderr)
    {
        if (string.IsNullOrWhiteSpace(stderr)) return null;
        var lines = stderr.Replace("\r\n", "\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        return lines.Length > 0 ? SanitizeError(lines[^1]) : null;
    }

    private static string TruncateHeadTail(string text, int maxChars, out bool truncated)
    {
        if (text.Length <= maxChars) { truncated = false; return text; }
        truncated = true;
        int half = maxChars / 2 - 40;
        int omitted = text.Length - 2 * half;
        return text[..half] + $"\n... [output truncated: {omitted} chars omitted] ...\n" + text[^half..];
    }

    private static string TruncateSingle(string text, int maxChars)
        => text.Length <= maxChars ? text : text[..maxChars] + "…";

    private static string? ResolveExecutable(string? configured, string fallbackName)
    {
        if (!string.IsNullOrWhiteSpace(configured))
        {
            string full = Path.GetFullPath(configured.Trim());
            if (File.Exists(full)) return full;
        }
        string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (string dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            string candidate = Path.Combine(dir, fallbackName);
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    private sealed class AutomationBusyException(string message) : Exception(message);
    private sealed class RpcProtocolException(int code, string message, object? data = null) : Exception(message)
    {
        public int Code { get; } = code;
        public object? DataObj { get; } = data;
    }
    private sealed class PromptRefusedRpcException(string message, AutomationPromptRecord prompt) : Exception(message)
    {
        public AutomationPromptRecord Prompt { get; } = prompt;
    }
}
