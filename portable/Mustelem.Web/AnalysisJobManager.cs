using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using CaeJob.Native;
using FileInOut.Output;
using FileInOut.Output.Calculix;
using Mustelem.Application;
using Mustelem.Persistence;

namespace Mustelem.Web;

public sealed record AnalysisJobStartRequest(
    string? SolverId = "calculix",
    string? Name = null,
    int? Threads = null,
    int? TimeoutSeconds = null,
    string? SolverPath = null);

public sealed record AnalysisJobRecord(
    Guid JobId,
    Guid OwnerId,
    Guid ProjectId,
    string Name,
    string SolverId,
    string? SolverVersion,
    int SourceRevision,
    string InputSha256,
    string[] StepKinds,
    int Threads,
    int TimeoutSeconds,
    string Status,
    DateTimeOffset CreatedUtc,
    DateTimeOffset? StartedUtc,
    DateTimeOffset? FinishedUtc,
    double ElapsedSeconds,
    int? ExitCode,
    bool CanOpenResults,
    bool HasFrd,
    bool HasDat,
    long FrdBytes,
    long DatBytes,
    int ResultFieldCount,
    int? OpenedRevision,
    string? Error,
    string LogTail,
    double? ProgressFraction = null,
    string? ConvergenceSummary = null);

public sealed record AnalysisJobPublicView(
    Guid JobId,
    string Name,
    string SolverId,
    string? SolverVersion,
    int SourceRevision,
    string InputSha256,
    string[] StepKinds,
    int Threads,
    int TimeoutSeconds,
    string Status,
    DateTimeOffset CreatedUtc,
    DateTimeOffset? StartedUtc,
    DateTimeOffset? FinishedUtc,
    double ElapsedSeconds,
    int? ExitCode,
    bool CanOpenResults,
    bool HasFrd,
    bool HasDat,
    long FrdBytes,
    long DatBytes,
    int ResultFieldCount,
    int? OpenedRevision,
    string? Error,
    string LogTail,
    double? ProgressFraction = null,
    string? ConvergenceSummary = null);

/// <summary>
/// M08-T04: Owner-isolated, server-controlled CalculiX solver-job runner.
/// Strictly resolves solver executables from server configuration, enforces CPU/timeout/concurrency
/// bounds, retains path-neutral diagnostic logs across restarts, and never publishes failed or
/// zero-exit-missing-FRD runs as accepted workspace results.
/// </summary>
public sealed class AnalysisJobManager : IHostedService, IAsyncDisposable
{
    private const int MaxLogTailChars = 64 * 1024;
    private const int MaxJobsPerProject = 40;
    private const int MaxQueuedJobs = 8;

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly string? _configuredCcxPath;
    private readonly int _maxThreads;
    private readonly int _defaultTimeoutSeconds;
    private readonly int _maxTimeoutSeconds;
    private readonly int _maxConcurrentJobs;
    private readonly SemaphoreSlim _concurrencyGate;
    private readonly object _storeLock = new();
    private readonly Dictionary<Guid, List<AnalysisJobRecord>> _byProject = [];
    private readonly Dictionary<Guid, string> _projectScratch = [];
    private readonly ConcurrentDictionary<Guid, ActiveRun> _activeRuns = new();
    private int _queuedCount;
    private long _stateVersion;
    private SolverCapabilitiesReport? _cachedCapabilities;

    public long StateVersion => Interlocked.Read(ref _stateVersion);

    private sealed class ActiveRun
    {
        public CancellationTokenSource Cts { get; } = new();
        public Process? Process { get; set; }
        public bool UserCancelled { get; set; }
        public bool TimedOut { get; set; }
        public object Sync { get; } = new();
    }

    public AnalysisJobManager(IConfiguration configuration)
    {
        _configuredCcxPath = string.IsNullOrWhiteSpace((configuration["MUSTELEM_WEB_CCX"] ?? configuration["MUSTELEM_WEB_CCX"]))
            ? null : (configuration["MUSTELEM_WEB_CCX"] ?? configuration["MUSTELEM_WEB_CCX"]);
        _maxThreads = Math.Clamp(ParseInt((configuration["MUSTELEM_WEB_SOLVE_MAX_THREADS"] ?? configuration["PREPOMAX_WEB_SOLVE_MAX_THREADS"]), 4), 1, 16);
        _defaultTimeoutSeconds = Math.Clamp(ParseInt((configuration["MUSTELEM_WEB_SOLVE_DEFAULT_TIMEOUT"] ?? configuration["PREPOMAX_WEB_SOLVE_DEFAULT_TIMEOUT"]), 120), 5, 600);
        _maxTimeoutSeconds = Math.Clamp(ParseInt((configuration["MUSTELEM_WEB_SOLVE_MAX_TIMEOUT"] ?? configuration["PREPOMAX_WEB_SOLVE_MAX_TIMEOUT"]), 300), _defaultTimeoutSeconds, 1800);
        _maxConcurrentJobs = Math.Clamp(ParseInt((configuration["MUSTELEM_WEB_MAX_SOLVE_JOBS"] ?? configuration["PREPOMAX_WEB_MAX_SOLVE_JOBS"]), 2), 1, 8);
        _concurrencyGate = new SemaphoreSlim(_maxConcurrentJobs, _maxConcurrentJobs);
    }

    private static int ParseInt(string? raw, int fallback) =>
        int.TryParse(raw, System.Globalization.CultureInfo.InvariantCulture, out int v) ? v : fallback;

    public SolverCapabilitiesReport Capabilities() =>
        _cachedCapabilities ??= ProjectSolverAdapters.ProbeCapabilities(
            _configuredCcxPath, _maxThreads, _defaultTimeoutSeconds, _maxTimeoutSeconds, _maxConcurrentJobs);

    public CalculixLintReport PreFlightLint(Workspace workspace)
    {
        string sourcePath = workspace.RequireProject();
        var project = StaticProjectArchive.Open(sourcePath);
        string inputText = StaticModelMetadata.ExportInput(project.Model);
        return CalculixDomainHarness.LintDeck(inputText);
    }

    public AnalysisJobPublicView[] List(Guid ownerId, Guid projectId, string scratchDirectory)
    {
        lock (_storeLock)
        {
            var list = EnsureProjectLoadedLocked(projectId, scratchDirectory);
            return list
                .Where(j => j.OwnerId == ownerId && j.ProjectId == projectId)
                .OrderByDescending(j => j.CreatedUtc)
                .Select(ToPublic)
                .ToArray();
        }
    }

    public ModelTreeNode[] BuildTreeNodes(Guid ownerId, Guid projectId, string scratchDirectory) =>
        List(ownerId, projectId, scratchDirectory)
            .Select(job => new ModelTreeNode(
                $"analyses/{job.JobId:N}",
                "analysis-job",
                job.Name,
                null,
                job.Status,
                job.Status is "Succeeded" or "Running" or "Queued",
                $"{job.Status} · r{job.SourceRevision} · {job.ElapsedSeconds:0.#}s" +
                    (job.CanOpenResults ? $" · {job.ResultFieldCount} fields" : ""),
                "analysis-job",
                null,
                null,
                null,
                []))
            .ToArray();

    public AnalysisJobPublicView Get(Guid ownerId, Guid projectId, string scratchDirectory, Guid jobId)
    {
        lock (_storeLock)
        {
            var list = EnsureProjectLoadedLocked(projectId, scratchDirectory);
            var job = list.SingleOrDefault(j => j.JobId == jobId && j.OwnerId == ownerId && j.ProjectId == projectId)
                ?? throw new WorkspaceException(404, "Analysis job not found in this project.");
            return ToPublic(job);
        }
    }

    public AnalysisJobPublicView Start(Workspace workspace, AnalysisJobStartRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!string.IsNullOrWhiteSpace(request.SolverPath))
            throw new WorkspaceException(400, "Arbitrary solver executable paths cannot be supplied by clients. Select a server-configured solver ID.");

        string solverId = string.IsNullOrWhiteSpace(request.SolverId)
            ? ProjectSolverAdapters.CalculixId
            : request.SolverId.Trim().ToLowerInvariant();
        if (solverId == ProjectSolverAdapters.CodeAsterId)
            throw new WorkspaceException(400, "Code_Aster is unavailable for hosted execution on this server (blocked_unavailable). Use the bounded Code_Aster handoff download instead.");
        if (solverId != ProjectSolverAdapters.CalculixId)
            throw new WorkspaceException(400, $"Unsupported solver ID '{solverId}'. Only server-configured solver '{ProjectSolverAdapters.CalculixId}' can run hosted jobs.");

        int threads = request.Threads ?? Math.Min(2, _maxThreads);
        if (threads < 1 || threads > _maxThreads)
            throw new WorkspaceException(400, $"CPU threads must be between 1 and {_maxThreads}.");
        int timeoutSeconds = request.TimeoutSeconds ?? _defaultTimeoutSeconds;
        if (timeoutSeconds < 5 || timeoutSeconds > _maxTimeoutSeconds)
            throw new WorkspaceException(400, $"Solver timeout must be between 5 and {_maxTimeoutSeconds} seconds.");

        string solverExe;
        try { solverExe = ProjectSolverAdapters.ResolveConfiguredCalculix(_configuredCcxPath); }
        catch (Exception)
        {
            throw new WorkspaceException(400, "CalculiX (ccx) is not available on this server. External .inp/.zip handoff remains available.");
        }

        string sourcePath = workspace.RequireProject();
        if (workspace.IsReadOnly)
            throw new WorkspaceException(409, "Cannot start a solver job on a read-only project.");

        var project = StaticProjectArchive.Open(sourcePath);
        var model = project.Model;
        var activeSteps = model.StepCollection.StepsList.Where(s => s.Active && s.RunAnalysis).ToArray();
        if (activeSteps.Length == 0)
            throw new WorkspaceException(400, "Add or activate an analysis step before starting a solve.");
        if (!ProjectSections.Coverage(model).CanSolve)
            throw new WorkspaceException(400, "Assign active sections and active materials to every active element before starting a solve.");

        string inputText;
        try
        {
            inputText = StaticModelMetadata.ExportInput(model);
        }
        catch (Exception ex)
        {
            throw new WorkspaceException(400, $"Could not generate CalculiX input deck: {ex.Message}");
        }

        if (Interlocked.Increment(ref _queuedCount) > MaxQueuedJobs + _maxConcurrentJobs)
        {
            Interlocked.Decrement(ref _queuedCount);
            throw new WorkspaceException(429, "Too many solver jobs are currently queued or running. Wait for an active job to finish or cancel one.");
        }

        Guid jobId = Guid.NewGuid();
        string jobDir = JobDirectory(workspace.JobsDirectory, jobId);
        Directory.CreateDirectory(jobDir);

        string inpPath = Path.Combine(jobDir, "analysis.inp");
        byte[] inpBytes = new UTF8Encoding(false).GetBytes(inputText);
        File.WriteAllBytes(inpPath, inpBytes);
        string inputSha = Convert.ToHexString(SHA256.HashData(inpBytes)).ToLowerInvariant();
        string sourceSnapshotCopy = Path.Combine(jobDir, "source.pma");
        File.Copy(sourcePath, sourceSnapshotCopy, overwrite: true);

        string jobName = SanitizeJobName(request.Name, activeSteps[0].Name, workspace.Revision);
        string? solverVersion = Capabilities().Solvers.FirstOrDefault(s => s.Id == solverId)?.Version;
        string[] stepKinds = activeSteps.Select(s => ProjectAnalysisDefinitions.DescribeStep(s).Kind).Distinct().ToArray();

        var record = new AnalysisJobRecord(
            JobId: jobId,
            OwnerId: workspace.OwnerId,
            ProjectId: workspace.ProjectId,
            Name: jobName,
            SolverId: solverId,
            SolverVersion: solverVersion,
            SourceRevision: workspace.Revision,
            InputSha256: inputSha,
            StepKinds: stepKinds,
            Threads: threads,
            TimeoutSeconds: timeoutSeconds,
            Status: "Queued",
            CreatedUtc: DateTimeOffset.UtcNow,
            StartedUtc: null,
            FinishedUtc: null,
            ElapsedSeconds: 0,
            ExitCode: null,
            CanOpenResults: false,
            HasFrd: false,
            HasDat: false,
            FrdBytes: 0,
            DatBytes: 0,
            ResultFieldCount: 0,
            OpenedRevision: null,
            Error: null,
            LogTail: "Queued for server-controlled CalculiX execution...\n");

        var run = new ActiveRun();
        _activeRuns[jobId] = run;

        lock (_storeLock)
        {
            var list = EnsureProjectLoadedLocked(workspace.ProjectId, workspace.JobsDirectory);
            list.Add(record);
            PruneOldJobsLocked(list, workspace.JobsDirectory);
            PersistLocked(workspace.ProjectId, workspace.JobsDirectory, list);
            Interlocked.Increment(ref _stateVersion);
        }

        _ = Task.Run(() => ExecuteJobAsync(record, workspace.JobsDirectory, jobDir, solverExe, sourceSnapshotCopy, run));
        return ToPublic(record);
    }

    public AnalysisJobPublicView Cancel(Guid ownerId, Guid projectId, string scratchDirectory, Guid jobId)
    {
        AnalysisJobRecord existing;
        lock (_storeLock)
        {
            var list = EnsureProjectLoadedLocked(projectId, scratchDirectory);
            existing = list.SingleOrDefault(j => j.JobId == jobId && j.OwnerId == ownerId && j.ProjectId == projectId)
                ?? throw new WorkspaceException(404, "Analysis job not found in this project.");
            if (existing.Status is not ("Queued" or "Running"))
                return ToPublic(existing);
        }

        if (_activeRuns.TryGetValue(jobId, out var run))
        {
            lock (run.Sync)
            {
                run.UserCancelled = true;
                try { run.Cts.Cancel(); } catch { }
                TryKillProcess(run.Process);
            }
        }
        else
        {
            UpdateJob(projectId, scratchDirectory, jobId, j => j with
            {
                Status = "Cancelled",
                FinishedUtc = DateTimeOffset.UtcNow,
                CanOpenResults = false,
                Error = "Cancelled by user."
            });
        }

        return Get(ownerId, projectId, scratchDirectory, jobId);
    }

    public (int Revision, AnalysisJobPublicView Job) OpenResults(Workspace workspace, Guid jobId)
    {
        AnalysisJobRecord job;
        lock (_storeLock)
        {
            var list = EnsureProjectLoadedLocked(workspace.ProjectId, workspace.JobsDirectory);
            job = list.SingleOrDefault(j => j.JobId == jobId && j.OwnerId == workspace.OwnerId && j.ProjectId == workspace.ProjectId)
                ?? throw new WorkspaceException(404, "Analysis job not found in this project.");
        }

        if (job.Status != "Succeeded" || !job.CanOpenResults)
            throw new WorkspaceException(400, $"Results cannot be opened for a job with status '{job.Status}'. Only succeeded jobs with verified FRD results can be attached.");

        string jobDir = JobDirectory(workspace.JobsDirectory, jobId);
        string frdPath = Path.Combine(jobDir, "analysis.frd");
        string datPath = Path.Combine(jobDir, "analysis.dat");
        if (!File.Exists(frdPath) || new FileInfo(frdPath).Length == 0)
            throw new WorkspaceException(400, "The job's FRD result file is no longer available.");

        string source = workspace.RequireProject();
        string candidate = workspace.NewPath();
        string candidateWithDat = workspace.NewPath();
        try
        {
            ProjectExternalResults.AttachCopy(source, candidate, frdPath);
            string commitPath = candidate;
            if (File.Exists(datPath) && new FileInfo(datPath).Length > 0)
            {
                try
                {
                    ProjectExternalResults.AttachDatCopy(candidate, candidateWithDat, datPath);
                    commitPath = candidateWithDat;
                }
                catch { /* Keep FRD results even if .dat has no history blocks */ }
            }
            string safeFrdName = DurableArtifactStore.SanitizeFileName($"{job.Name}.frd", "analysis.frd");
            workspace.Commit(commitPath, DurableArtifactStore.KindResultFrd, frdPath, safeFrdName);
            workspace.RegisterResultSet(job.Name, frdPath, File.Exists(datPath) && new FileInfo(datPath).Length > 0 ? datPath : null, "hosted-calculix", activate: true);
            int rev = workspace.Revision;
            UpdateJob(workspace.ProjectId, workspace.JobsDirectory, jobId, j => j with { OpenedRevision = rev });
            return (rev, Get(workspace.OwnerId, workspace.ProjectId, workspace.JobsDirectory, jobId));
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException or NotSupportedException)
        {
            throw new WorkspaceException(400, $"Could not attach solver results to the current project revision: {ex.Message}");
        }
        finally
        {
            if (candidate != workspace.ProjectPath && File.Exists(candidate)) File.Delete(candidate);
            if (candidateWithDat != workspace.ProjectPath && File.Exists(candidateWithDat)) File.Delete(candidateWithDat);
        }
    }

    private async Task ExecuteJobAsync(AnalysisJobRecord initial, string scratchDir, string jobDir,
        string solverExe, string sourceSnapshotCopy, ActiveRun run)
    {
        bool acquiredGate = false;
        var watch = new Stopwatch();
        var logBuffer = new StringBuilder();
        object logSync = new();
        string logFilePath = Path.Combine(jobDir, "solver.log");

        void AppendLog(string line)
        {
            string clean = SanitizePathLeaks(line, scratchDir, jobDir, solverExe);
            lock (logSync)
            {
                logBuffer.AppendLine(clean);
                if (logBuffer.Length > MaxLogTailChars)
                    logBuffer.Remove(0, logBuffer.Length - MaxLogTailChars);
            }
            try { File.AppendAllText(logFilePath, clean + Environment.NewLine, Encoding.UTF8); } catch { }
        }

        string SnapshotLog()
        {
            lock (logSync) return logBuffer.ToString();
        }

        try
        {
            await _concurrencyGate.WaitAsync(run.Cts.Token);
            acquiredGate = true;
            if (run.UserCancelled || run.Cts.IsCancellationRequested)
            {
                MarkCancelled();
                return;
            }

            watch.Start();
            var startedUtc = DateTimeOffset.UtcNow;
            AppendLog($"Starting CalculiX ({initial.SolverVersion ?? "ccx"}) with {initial.Threads} thread(s), timeout {initial.TimeoutSeconds}s...");
            UpdateJob(initial.ProjectId, scratchDir, initial.JobId, j => j with
            {
                Status = "Running",
                StartedUtc = startedUtc,
                LogTail = SnapshotLog()
            });

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(run.Cts.Token);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(initial.TimeoutSeconds));

            using var process = new Process
            {
                StartInfo = new ProcessStartInfo(solverExe)
                {
                    WorkingDirectory = jobDir,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                }
            };
            process.StartInfo.ArgumentList.Add("-i");
            process.StartInfo.ArgumentList.Add("analysis");
            process.StartInfo.Environment["OMP_NUM_THREADS"] = initial.Threads.ToString(System.Globalization.CultureInfo.InvariantCulture);
            process.StartInfo.Environment["CCX_NPROC_STIFFNESS"] = initial.Threads.ToString(System.Globalization.CultureInfo.InvariantCulture);
            process.StartInfo.Environment["CCX_NPROC_EQUATION_SOLVER"] = initial.Threads.ToString(System.Globalization.CultureInfo.InvariantCulture);

            DateTimeOffset lastPersist = DateTimeOffset.UtcNow;
            void HandleLine(string? data)
            {
                if (data == null) return;
                AppendLog(data);
                if ((DateTimeOffset.UtcNow - lastPersist).TotalMilliseconds >= 500)
                {
                    lastPersist = DateTimeOffset.UtcNow;
                    var (prog, conv) = ReadStaProgress(jobDir);
                    UpdateJob(initial.ProjectId, scratchDir, initial.JobId, j => j with
                    {
                        ElapsedSeconds = Math.Round(watch.Elapsed.TotalSeconds, 2),
                        LogTail = SnapshotLog(),
                        ProgressFraction = prog ?? j.ProgressFraction,
                        ConvergenceSummary = conv ?? j.ConvergenceSummary
                    });
                }
            }

            process.OutputDataReceived += (_, e) => HandleLine(e.Data);
            process.ErrorDataReceived += (_, e) => HandleLine(e.Data);

            lock (run.Sync)
            {
                if (run.UserCancelled || run.Cts.IsCancellationRequested)
                {
                    MarkCancelled();
                    return;
                }
                process.Start();
                run.Process = process;
            }
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            try
            {
                await process.WaitForExitAsync(timeoutCts.Token);
                // Ensure async stdout/stderr callbacks flush before inspecting log/exit code.
                process.WaitForExit();
            }
            catch (OperationCanceledException)
            {
                lock (run.Sync)
                {
                    if (!run.UserCancelled) run.TimedOut = true;
                    TryKillProcess(process);
                }
                try { process.WaitForExit(3000); } catch { }
            }

            watch.Stop();
            double elapsed = Math.Round(watch.Elapsed.TotalSeconds, 2);

            if (run.UserCancelled)
            {
                AppendLog("Solver job cancelled by user.");
                UpdateJob(initial.ProjectId, scratchDir, initial.JobId, j => j with
                {
                    Status = "Cancelled",
                    FinishedUtc = DateTimeOffset.UtcNow,
                    ElapsedSeconds = elapsed,
                    CanOpenResults = false,
                    Error = "Cancelled by user.",
                    LogTail = SnapshotLog()
                });
                return;
            }

            if (run.TimedOut)
            {
                AppendLog($"Solver job exceeded timeout ({initial.TimeoutSeconds}s) and was terminated.");
                UpdateJob(initial.ProjectId, scratchDir, initial.JobId, j => j with
                {
                    Status = "TimedOut",
                    FinishedUtc = DateTimeOffset.UtcNow,
                    ElapsedSeconds = elapsed,
                    CanOpenResults = false,
                    Error = $"Solver job timed out after {initial.TimeoutSeconds}s.",
                    LogTail = SnapshotLog()
                });
                return;
            }

            int exitCode = process.ExitCode;
            string frdPath = Path.Combine(jobDir, "analysis.frd");
            string datPath = Path.Combine(jobDir, "analysis.dat");
            long frdBytes = File.Exists(frdPath) ? new FileInfo(frdPath).Length : 0;
            long datBytes = File.Exists(datPath) ? new FileInfo(datPath).Length : 0;
            string fullLog = SnapshotLog();
            bool hasCcxError = fullLog.Contains("*ERROR", StringComparison.OrdinalIgnoreCase);

            if (exitCode != 0)
            {
                AppendLog($"CalculiX exited with non-zero status {exitCode}.");
                UpdateJob(initial.ProjectId, scratchDir, initial.JobId, j => j with
                {
                    Status = "Failed",
                    FinishedUtc = DateTimeOffset.UtcNow,
                    ElapsedSeconds = elapsed,
                    ExitCode = exitCode,
                    CanOpenResults = false,
                    HasFrd = frdBytes > 0,
                    HasDat = datBytes > 0,
                    FrdBytes = frdBytes,
                    DatBytes = datBytes,
                    Error = $"CalculiX exited with status {exitCode}. Inspect the diagnostic log.",
                    LogTail = SnapshotLog()
                });
                return;
            }

            if (frdBytes == 0)
            {
                AppendLog("CalculiX exited with code 0 but produced no FRD results file.");
                UpdateJob(initial.ProjectId, scratchDir, initial.JobId, j => j with
                {
                    Status = "Failed",
                    FinishedUtc = DateTimeOffset.UtcNow,
                    ElapsedSeconds = elapsed,
                    ExitCode = exitCode,
                    CanOpenResults = false,
                    HasFrd = false,
                    HasDat = datBytes > 0,
                    FrdBytes = 0,
                    DatBytes = datBytes,
                    Error = hasCcxError
                        ? "CalculiX reported *ERROR and produced no FRD results."
                        : "CalculiX exited cleanly (code 0) but produced no FRD results.",
                    LogTail = SnapshotLog()
                });
                return;
            }

            // Strictly validate FRD against source snapshot before allowing result publication.
            int fieldCount;
            string verifyPath = Path.Combine(jobDir, "verified.pma");
            try
            {
                ProjectExternalResults.AttachCopy(sourceSnapshotCopy, verifyPath, frdPath);
                fieldCount = ProjectResults.List(verifyPath).Length;
                if (fieldCount == 0)
                    throw new InvalidDataException("CalculiX FRD file contained zero supported result fields.");
            }
            catch (Exception ex)
            {
                AppendLog($"FRD validation rejected: {SanitizePathLeaks(ex.Message, scratchDir, jobDir, solverExe)}");
                UpdateJob(initial.ProjectId, scratchDir, initial.JobId, j => j with
                {
                    Status = "Failed",
                    FinishedUtc = DateTimeOffset.UtcNow,
                    ElapsedSeconds = elapsed,
                    ExitCode = exitCode,
                    CanOpenResults = false,
                    HasFrd = frdBytes > 0,
                    HasDat = datBytes > 0,
                    FrdBytes = frdBytes,
                    DatBytes = datBytes,
                    Error = $"Result verification failed: {SanitizePathLeaks(ex.Message, scratchDir, jobDir, solverExe)}",
                    LogTail = SnapshotLog()
                });
                return;
            }
            finally
            {
                if (File.Exists(verifyPath)) try { File.Delete(verifyPath); } catch { }
            }

            AppendLog($"Solve succeeded in {elapsed:0.##}s ({fieldCount} result field components ready).");
            UpdateJob(initial.ProjectId, scratchDir, initial.JobId, j => j with
            {
                Status = "Succeeded",
                FinishedUtc = DateTimeOffset.UtcNow,
                ElapsedSeconds = elapsed,
                ExitCode = exitCode,
                CanOpenResults = true,
                HasFrd = true,
                HasDat = datBytes > 0,
                FrdBytes = frdBytes,
                DatBytes = datBytes,
                ResultFieldCount = fieldCount,
                Error = null,
                LogTail = SnapshotLog()
            });
        }
        catch (OperationCanceledException)
        {
            MarkCancelled();
        }
        catch (Exception ex)
        {
            watch.Stop();
            AppendLog($"Job failed unexpectedly: {SanitizePathLeaks(ex.Message, scratchDir, jobDir, solverExe)}");
            UpdateJob(initial.ProjectId, scratchDir, initial.JobId, j => j with
            {
                Status = "Failed",
                FinishedUtc = DateTimeOffset.UtcNow,
                ElapsedSeconds = Math.Round(watch.Elapsed.TotalSeconds, 2),
                CanOpenResults = false,
                Error = "Solver execution failed unexpectedly. Inspect the diagnostic log.",
                LogTail = SnapshotLog()
            });
        }
        finally
        {
            if (File.Exists(sourceSnapshotCopy)) try { File.Delete(sourceSnapshotCopy); } catch { }
            _activeRuns.TryRemove(initial.JobId, out _);
            run.Cts.Dispose();
            if (acquiredGate) _concurrencyGate.Release();
            Interlocked.Decrement(ref _queuedCount);
        }

        void MarkCancelled()
        {
            watch.Stop();
            AppendLog("Solver job cancelled before completion.");
            UpdateJob(initial.ProjectId, scratchDir, initial.JobId, j => j with
            {
                Status = "Cancelled",
                FinishedUtc = DateTimeOffset.UtcNow,
                ElapsedSeconds = Math.Round(watch.Elapsed.TotalSeconds, 2),
                CanOpenResults = false,
                Error = "Cancelled by user.",
                LogTail = SnapshotLog()
            });
        }
    }

    private void UpdateJob(Guid projectId, string scratchDirectory, Guid jobId, Func<AnalysisJobRecord, AnalysisJobRecord> updater)
    {
        lock (_storeLock)
        {
            var list = EnsureProjectLoadedLocked(projectId, scratchDirectory);
            int idx = list.FindIndex(j => j.JobId == jobId);
            if (idx < 0) return;
            list[idx] = updater(list[idx]);
            PersistLocked(projectId, scratchDirectory, list);
            Interlocked.Increment(ref _stateVersion);
        }
    }

    private List<AnalysisJobRecord> EnsureProjectLoadedLocked(Guid projectId, string scratchDirectory)
    {
        _projectScratch[projectId] = scratchDirectory;
        if (_byProject.TryGetValue(projectId, out var loaded)) return loaded;
        var list = new List<AnalysisJobRecord>();
        string manifestPath = JobsManifestPath(scratchDirectory);
        bool dirty = false;
        if (File.Exists(manifestPath))
        {
            try
            {
                var persisted = JsonSerializer.Deserialize<AnalysisJobRecord[]>(File.ReadAllBytes(manifestPath), JsonOptions) ?? [];
                foreach (var item in persisted)
                {
                    if (item.Status is "Queued" or "Running" && !_activeRuns.ContainsKey(item.JobId))
                    {
                        list.Add(item with
                        {
                            Status = "Interrupted",
                            FinishedUtc = DateTimeOffset.UtcNow,
                            CanOpenResults = false,
                            Error = "Server restarted before this solver job completed."
                        });
                        dirty = true;
                    }
                    else if (item.Status == "Succeeded")
                    {
                        string frd = Path.Combine(JobDirectory(scratchDirectory, item.JobId), "analysis.frd");
                        bool hasFrd = File.Exists(frd) && new FileInfo(frd).Length > 0;
                        if (hasFrd != item.CanOpenResults)
                        {
                            list.Add(item with { CanOpenResults = hasFrd, HasFrd = hasFrd });
                            dirty = true;
                        }
                        else list.Add(item);
                    }
                    else list.Add(item);
                }
            }
            catch { /* Corrupted job manifest starts clean without impacting committed project snapshots */ }
        }
        _byProject[projectId] = list;
        if (dirty) PersistLocked(projectId, scratchDirectory, list);
        return list;
    }

    private static void PruneOldJobsLocked(List<AnalysisJobRecord> list, string scratchDirectory)
    {
        while (list.Count > MaxJobsPerProject)
        {
            int victimIdx = list.FindIndex(j => j.Status is not ("Queued" or "Running"));
            if (victimIdx < 0) break;
            var victim = list[victimIdx];
            list.RemoveAt(victimIdx);
            string dir = JobDirectory(scratchDirectory, victim.JobId);
            if (Directory.Exists(dir)) try { Directory.Delete(dir, true); } catch { }
        }
    }

    private static void PersistLocked(Guid projectId, string jobsRoot, List<AnalysisJobRecord> list)
    {
        Directory.CreateDirectory(jobsRoot);
        string target = Path.Combine(jobsRoot, "jobs.json");
        string temp = Path.Combine(jobsRoot, ".jobs-" + Guid.NewGuid().ToString("N") + ".tmp");
        File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(list.ToArray(), JsonOptions));
        File.Move(temp, target, overwrite: true);
    }

    private static string JobsManifestPath(string jobsRoot) =>
        Path.Combine(jobsRoot, "jobs.json");

    private static string JobDirectory(string jobsRoot, Guid jobId) =>
        Path.Combine(jobsRoot, jobId.ToString("N"));

    private static string SanitizeJobName(string? requested, string fallbackStep, int revision)
    {
        string raw = string.IsNullOrWhiteSpace(requested) ? $"{fallbackStep}-r{revision}" : requested.Trim();
        var cleaned = Regex.Replace(raw, @"[^\w\-\.\s]", "_").Trim();
        if (cleaned.Length == 0) cleaned = $"Analysis-r{revision}";
        return cleaned.Length > 64 ? cleaned[..64] : cleaned;
    }

    private static string SanitizePathLeaks(string text, string scratchDir, string jobDir, string solverExe)
    {
        if (string.IsNullOrEmpty(text)) return text;
        string result = text
            .Replace(jobDir, "<job>", StringComparison.OrdinalIgnoreCase)
            .Replace(scratchDir, "<workspace>", StringComparison.OrdinalIgnoreCase)
            .Replace(solverExe, "ccx", StringComparison.OrdinalIgnoreCase);
        return Regex.Replace(result, @"/(?:home|tmp|var|opt|usr|srv|mnt)/[^\s'"",;]+", "<path>");
    }

    private static void TryKillProcess(Process? process)
    {
        if (process == null) return;
        try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
        catch { }
    }

    private static (double? Progress, string? Summary) ReadStaProgress(string jobDir)
    {
        string staPath = Path.Combine(jobDir, "analysis.sta");
        if (!File.Exists(staPath)) return (null, null);
        try
        {
            string[] lines = File.ReadAllLines(staPath);
            for (int i = lines.Length - 1; i >= 0; i--)
            {
                string line = lines[i].Trim();
                if (string.IsNullOrEmpty(line) || !char.IsDigit(line[0])) continue;
                var cols = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (cols.Length >= 8 &&
                    int.TryParse(cols[0], out int step) &&
                    int.TryParse(cols[1], out int inc) &&
                    double.TryParse(cols[6], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double totalTime) &&
                    double.TryParse(cols[7], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double dt))
                {
                    double? prog = double.IsFinite(totalTime) ? Math.Clamp(totalTime, 0.0, 1.0) : null;
                    string summary = $"Step {step} · Inc {inc} · Δt={dt:G4} · Σt={totalTime:G4}";
                    return (prog, summary);
                }
            }
        }
        catch { /* partial write while ccx flushes */ }
        return (null, null);
    }

    private static AnalysisJobPublicView ToPublic(AnalysisJobRecord r) => new(
        r.JobId, r.Name, r.SolverId, r.SolverVersion, r.SourceRevision, r.InputSha256, r.StepKinds,
        r.Threads, r.TimeoutSeconds, r.Status, r.CreatedUtc, r.StartedUtc, r.FinishedUtc, r.ElapsedSeconds,
        r.ExitCode, r.CanOpenResults, r.HasFrd, r.HasDat, r.FrdBytes, r.DatBytes, r.ResultFieldCount,
        r.OpenedRevision, r.Error, r.LogTail, r.ProgressFraction, r.ConvergenceSummary);

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken)
    {
        foreach (var kv in _activeRuns)
        {
            lock (kv.Value.Sync)
            {
                try { kv.Value.Cts.Cancel(); } catch { }
                TryKillProcess(kv.Value.Process);
            }
        }
        return Task.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync(CancellationToken.None);
        _concurrencyGate.Dispose();
    }
}
