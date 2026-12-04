using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using CaeResults;
using Mustelem.Application;
using Mustelem.Persistence;

namespace Mustelem.Web;

public sealed record FatigueBackendDescriptor(
    string Id,
    string Name,
    bool Available,
    bool Qualified,
    string Status,              // available | fallback_cpu | unavailable
    string? FallbackBackend,
    string? Version,
    string Note);

public sealed record FatigueCapabilitiesReport(
    string? PythonPath,
    bool RunnerAvailable,
    string? NumpyVersion,
    bool CupyAvailable,
    bool CudaDeviceAvailable,
    bool OctaveAvailable,
    bool MatlabAvailable,
    bool FatlabDirAvailable,
    int DefaultTimeoutSeconds,
    int MaxTimeoutSeconds,
    int MaxConcurrentJobs,
    FatigueBackendDescriptor[] Backends);

public sealed record FatigueUploadedLoadInfo(
    string FileName,
    long Bytes,
    double Repetitions,
    string[] ComponentNames,
    string[] Units,
    int SampleCount,
    DateTimeOffset UploadedUtc);

public sealed record FatigueJobStartRequest(
    string? Name = null,
    string? Backend = null,
    int? TimeoutSeconds = null,
    bool StrictCuda = false,
    FatigueSetup? SetupOverride = null);

public sealed record FatigueJobRecord(
    Guid JobId,
    Guid OwnerId,
    Guid ProjectId,
    string Name,
    string RequestedBackend,
    string? EffectiveBackend,
    bool CudaFallbackUsed,
    int SourceRevision,
    Guid? SourceStressResultSetId,
    string? SourceStressResultSetName,
    string Status,              // Queued | Running | Succeeded | Failed | Cancelled
    double ProgressPercent,
    string ProgressMessage,
    DateTimeOffset CreatedUtc,
    DateTimeOffset? StartedUtc,
    DateTimeOffset? FinishedUtc,
    double ElapsedSeconds,
    int? ExitCode,
    bool CanOpenResults,
    bool HasPackage,
    int NodeCount,
    int LoadCaseCount,
    double? MaxDamage,
    double? MaxUtilization,
    double? MinLife,
    double? MaxDseq,
    Guid? OutputResultSetId,
    int? OpenedRevision,
    string? Error,
    string LogTail);

public sealed record FatigueJobPublicView(
    Guid JobId,
    string Name,
    string RequestedBackend,
    string? EffectiveBackend,
    bool CudaFallbackUsed,
    int SourceRevision,
    Guid? SourceStressResultSetId,
    string? SourceStressResultSetName,
    string Status,
    double ProgressPercent,
    string ProgressMessage,
    DateTimeOffset CreatedUtc,
    DateTimeOffset? StartedUtc,
    DateTimeOffset? FinishedUtc,
    double ElapsedSeconds,
    int? ExitCode,
    bool CanOpenResults,
    bool HasPackage,
    int NodeCount,
    int LoadCaseCount,
    double? MaxDamage,
    double? MaxUtilization,
    double? MinLife,
    double? MaxDseq,
    Guid? OutputResultSetId,
    int? OpenedRevision,
    string? Error,
    string LogTail);

/// <summary>
/// M12 Controlled Fatigue Job Manager & Relocatable Package Service.
/// Enforces owner/project isolation, bounded concurrency & timeouts, live FATIGUE_PROGRESS tracking,
/// honest CUDA-unavailable -> NumPy/CPU fallback reporting, controlled cancellation, and preservation
/// of the original STRESS result set across repeated fatigue runs.
/// </summary>
public sealed class FatigueJobManager : IHostedService, IAsyncDisposable
{
    private const int MaxLogTailChars = 48 * 1024;
    private const int MaxJobsPerProject = 40;
    private const int MaxQueuedJobs = 8;
    public const long MaxLoadFileBytes = 16L * 1024 * 1024;

    private static readonly Regex ProgressRegex = new(@"^FATIGUE_PROGRESS:([0-9.]+):(.*)$", RegexOptions.Compiled);
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    private readonly string _pythonPath;
    private readonly string? _runnerDir;
    private readonly string? _fatlabDir;
    private readonly string? _octaveExe;
    private readonly string? _matlabExe;
    private readonly int _defaultTimeoutSeconds;
    private readonly int _maxTimeoutSeconds;
    private readonly int _maxConcurrentJobs;
    private readonly SemaphoreSlim _concurrencyGate;
    private readonly object _storeLock = new();
    private readonly Dictionary<Guid, List<FatigueJobRecord>> _byProject = [];
    private readonly Dictionary<Guid, string> _projectScratch = [];
    private readonly ConcurrentDictionary<Guid, ActiveRun> _activeRuns = new();
    private int _queuedCount;
    private FatigueCapabilitiesReport? _cachedCapabilities;

    private sealed class ActiveRun
    {
        public CancellationTokenSource Cts { get; } = new();
        public Process? Process { get; set; }
        public bool UserCancelled { get; set; }
        public bool TimedOut { get; set; }
        public object Sync { get; } = new();
    }

    public FatigueJobManager(IConfiguration configuration)
    {
        _pythonPath = ResolveExecutable((configuration["MUSTELEM_PYTHON"] ?? configuration["MUSTELEM_PYTHON"]) ?? (configuration["MUSTELEM_WEB_PYTHON"] ?? configuration["MUSTELEM_WEB_PYTHON"]), "python3") ?? "python3";
        _runnerDir = ProjectFatigueExporter.ResolveBundledRunnerDirectory((configuration["MUSTELEM_FATIGUE_RUNNER"] ?? configuration["MUSTELEM_FATIGUE_RUNNER"]));
        string? rawFatlab = (configuration["MUSTELEM_FATLAB_DIR"] ?? configuration["MUSTELEM_FATLAB_DIR"]);
        if (!string.IsNullOrWhiteSpace(rawFatlab))
        {
            string full = Path.GetFullPath(rawFatlab.Trim());
            if (File.Exists(full)) full = Path.GetDirectoryName(full)!;
            if (File.Exists(Path.Combine(full, "fatigue_calc.m"))) _fatlabDir = full;
        }
        _octaveExe = ResolveExecutable(configuration["OCTAVE_EXE"], "octave-cli");
        _matlabExe = ResolveExecutable(configuration["MATLAB_EXE"], "matlab");
        _defaultTimeoutSeconds = Math.Clamp(ParseInt((configuration["MUSTELEM_WEB_FATIGUE_DEFAULT_TIMEOUT"] ?? configuration["PREPOMAX_WEB_FATIGUE_DEFAULT_TIMEOUT"]), 180), 10, 900);
        _maxTimeoutSeconds = Math.Clamp(ParseInt((configuration["MUSTELEM_WEB_FATIGUE_MAX_TIMEOUT"] ?? configuration["PREPOMAX_WEB_FATIGUE_MAX_TIMEOUT"]), 600), _defaultTimeoutSeconds, 1800);
        _maxConcurrentJobs = Math.Clamp(ParseInt((configuration["MUSTELEM_WEB_MAX_FATIGUE_JOBS"] ?? configuration["PREPOMAX_WEB_MAX_FATIGUE_JOBS"]), 2), 1, 8);
        _concurrencyGate = new SemaphoreSlim(_maxConcurrentJobs, _maxConcurrentJobs);
    }

    public FatigueCapabilitiesReport Capabilities() => _cachedCapabilities ??= ProbeCapabilities();

    public FatigueCapabilitiesReport ProbeCapabilities()
    {
        string? numpyVersion = null;
        bool cupyAvailable = false;
        bool cudaDeviceAvailable = false;
        bool pythonOk = false;

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = _pythonPath,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add(
                "import json\n" +
                "out={'numpy':None,'cupy':False,'cuda':False}\n" +
                "try:\n" +
                " import numpy; out['numpy']=numpy.__version__\n" +
                "except Exception: pass\n" +
                "try:\n" +
                " import cupy as cp; out['cupy']=True; out['cuda']=cp.cuda.runtime.getDeviceCount()>0\n" +
                "except Exception: pass\n" +
                "print(json.dumps(out))");
            using var proc = Process.Start(psi);
            if (proc != null && proc.WaitForExit(5000) && proc.ExitCode == 0)
            {
                pythonOk = true;
                string txt = proc.StandardOutput.ReadToEnd().Trim();
                using var doc = JsonDocument.Parse(txt);
                if (doc.RootElement.TryGetProperty("numpy", out var nv) && nv.ValueKind == JsonValueKind.String)
                    numpyVersion = nv.GetString();
                if (doc.RootElement.TryGetProperty("cupy", out var cv) && cv.ValueKind == JsonValueKind.True)
                    cupyAvailable = true;
                if (doc.RootElement.TryGetProperty("cuda", out var dv) && dv.ValueKind == JsonValueKind.True)
                    cudaDeviceAvailable = true;
            }
        }
        catch { }

        bool runnerOk = _runnerDir != null && File.Exists(Path.Combine(_runnerDir, "mustelem_fatigue_cuda_runner.py"));
        bool cpuReady = pythonOk && !string.IsNullOrWhiteSpace(numpyVersion) && runnerOk;
        bool cudaReady = cpuReady && cupyAvailable && cudaDeviceAvailable;
        bool octaveReady = _octaveExe != null && _fatlabDir != null && runnerOk;
        bool matlabReady = _matlabExe != null && _fatlabDir != null && runnerOk;

        var backends = new FatigueBackendDescriptor[]
        {
            new(FatigueBackends.PythonCpu, "Python CPU (NumPy)", cpuReady, cpuReady,
                cpuReady ? "available" : "unavailable", null,
                numpyVersion != null ? $"NumPy {numpyVersion}" : null,
                cpuReady
                    ? "Qualified NumPy/CPU fatigue engine (Linear, Bilinear, Nonlinear, Variable/Brake, Critical plane, 11 mean-stress models)."
                    : "Requires python3 + numpy and bundled mustelem_fatigue_cuda_runner.py."),
            new(FatigueBackends.PythonCuda, "Python CUDA (CuPy)", cudaReady, false,
                cudaReady ? "available" : (cpuReady ? "fallback_cpu" : "unavailable"),
                cpuReady ? FatigueBackends.PythonCpu : null,
                cudaReady ? "CuPy/CUDA" : null,
                cudaReady
                    ? "CUDA device detected; numerical qualification requires matching CuPy/CUDA reference run."
                    : "CuPy/CUDA unavailable on this host — automatically falls back to NumPy/CPU with explicit diagnostic notice (unqualified for CUDA)."),
            new(FatigueBackends.FatlabOctave, "FATLAB (GNU Octave)", octaveReady, octaveReady,
                octaveReady ? "available" : "unavailable", null,
                _octaveExe != null ? "octave-cli" : null,
                octaveReady
                    ? "GNU Octave + FATLAB fatigue_calc.m configured (MUSTELEM_FATLAB_DIR)."
                    : (_octaveExe == null
                        ? "Requires octave-cli and MUSTELEM_FATLAB_DIR (containing fatigue_calc.m)."
                        : "octave-cli detected, but MUSTELEM_FATLAB_DIR (containing fatigue_calc.m) is not configured.")),
            new(FatigueBackends.FatlabMatlab, "FATLAB (MATLAB)", matlabReady, false,
                matlabReady ? "available" : "unavailable", null,
                _matlabExe != null ? "matlab" : null,
                matlabReady
                    ? "MATLAB + FATLAB detected; remains unqualified until MATLAB reference parity runs on this host."
                    : "Requires licensed MATLAB executable and MUSTELEM_FATLAB_DIR."),
        };

        return new FatigueCapabilitiesReport(
            PythonPath: pythonOk ? Path.GetFileName(_pythonPath) : null,
            RunnerAvailable: runnerOk,
            NumpyVersion: numpyVersion,
            CupyAvailable: cupyAvailable,
            CudaDeviceAvailable: cudaDeviceAvailable,
            OctaveAvailable: _octaveExe != null,
            MatlabAvailable: _matlabExe != null,
            FatlabDirAvailable: _fatlabDir != null,
            DefaultTimeoutSeconds: _defaultTimeoutSeconds,
            MaxTimeoutSeconds: _maxTimeoutSeconds,
            MaxConcurrentJobs: _maxConcurrentJobs,
            Backends: backends);
    }

    // ---------------------------------------------------------------------
    // PER-PROJECT FATIGUE SETUP & MANAGED LOAD FILES
    // ---------------------------------------------------------------------

    private static string FatigueRootDir(string jobsDirectory)
    {
        string dir = Path.Combine(jobsDirectory, "fatigue");
        DurableArtifactStore.EnsurePrivateDirectory(dir);
        return dir;
    }

    public static string ManagedLoadsDirectory(string jobsDirectory)
    {
        string dir = Path.Combine(FatigueRootDir(jobsDirectory), "loads");
        DurableArtifactStore.EnsurePrivateDirectory(dir);
        return dir;
    }

    public FatigueSetup LoadSetup(Workspace workspace)
    {
        string path = Path.Combine(FatigueRootDir(workspace.JobsDirectory), "fatigue-setup.json");
        FatigueSetup setup;
        if (File.Exists(path))
        {
            try { setup = FatigueSetup.FromJson(File.ReadAllText(path)); }
            catch { setup = FatigueSetup.CreateDefault(); }
        }
        else
        {
            setup = FatigueSetup.CreateDefault();
        }
        EnrichWithProjectContext(workspace, setup);
        return setup;
    }

    public FatigueSetup SaveSetup(Workspace workspace, FatigueSetup incoming)
    {
        ArgumentNullException.ThrowIfNull(incoming);
        var copy = incoming.DeepCopy();
        EnrichWithProjectContext(workspace, copy);
        string[] errs = copy.Validate(requireModelContext: false);
        if (errs.Length > 0)
            throw new WorkspaceException(400, string.Join(" ", errs));

        string path = Path.Combine(FatigueRootDir(workspace.JobsDirectory), "fatigue-setup.json");
        File.WriteAllText(path + ".tmp", copy.ToJson(), new UTF8Encoding(false));
        File.Move(path + ".tmp", path, overwrite: true);
        return copy;
    }

    public FatigueUploadedLoadInfo[] ListUploadedLoads(string jobsDirectory)
    {
        string dir = ManagedLoadsDirectory(jobsDirectory);
        var list = new List<FatigueUploadedLoadInfo>();
        foreach (string file in Directory.GetFiles(dir, "*", SearchOption.TopDirectoryOnly).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var info = new FileInfo(file);
                var parsed = FatigueLoadSignalTools.ParseLoadHistoryCsv(File.ReadAllText(file));
                list.Add(new FatigueUploadedLoadInfo(
                    info.Name, info.Length, parsed.Repetitions, parsed.ComponentNames, parsed.Units,
                    parsed.Time.Length, info.LastWriteTimeUtc));
            }
            catch { }
        }
        return list.ToArray();
    }

    public FatigueUploadedLoadInfo SaveUploadedLoad(string jobsDirectory, string rawFileName, byte[] bytes)
    {
        if (bytes == null || bytes.Length == 0)
            throw new WorkspaceException(400, "Select a non-empty fatigue load CSV/TXT file.");
        if (bytes.Length > MaxLoadFileBytes)
            throw new WorkspaceException(413, $"Fatigue load file exceeds {MaxLoadFileBytes / (1024 * 1024)} MiB limit.");

        string text = Encoding.UTF8.GetString(bytes);
        ParsedLoadHistory parsed;
        try { parsed = FatigueLoadSignalTools.ParseLoadHistoryCsv(text); }
        catch (ArgumentException ex) { throw new WorkspaceException(400, ex.Message); }

        string safeName = DurableArtifactStore.SanitizeFileName(Path.GetFileName(rawFileName), "loads.csv");
        if (!safeName.EndsWith(".csv", StringComparison.OrdinalIgnoreCase) &&
            !safeName.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) &&
            !safeName.EndsWith(".dat", StringComparison.OrdinalIgnoreCase))
        {
            safeName += ".csv";
        }
        string target = Path.Combine(ManagedLoadsDirectory(jobsDirectory), safeName);
        File.WriteAllBytes(target, bytes);
        return new FatigueUploadedLoadInfo(
            safeName, bytes.LongLength, parsed.Repetitions, parsed.ComponentNames, parsed.Units,
            parsed.Time.Length, DateTimeOffset.UtcNow);
    }

    public FatigueLoadPreviewResult PreviewLoads(Workspace workspace, FatigueSetup? setupOverride = null, int componentIndex = 0)
    {
        var setup = setupOverride != null ? setupOverride.DeepCopy() : LoadSetup(workspace);
        setup.Normalize();

        // Uploaded CSV takes precedence when LoadsFileName points to an existing managed file
        string? managedPath = ProjectFatigueExporter.ResolveManagedLoadFile(setup.Loads.LoadsFileName, ManagedLoadsDirectory(workspace.JobsDirectory));
        if (managedPath != null && File.Exists(managedPath))
        {
            var parsed = FatigueLoadSignalTools.ParseLoadHistoryCsv(File.ReadAllText(managedPath));
            int ci = Math.Clamp(componentIndex, 0, parsed.Columns.Length - 1);
            string compName = parsed.ComponentNames[ci];
            var compCfg = setup.Loads.Components.FirstOrDefault(c => FatigueSetup.SameLoadName(c.Name, compName));
            double scale = compCfg?.Scale ?? 1.0;
            double offset = compCfg?.Offset ?? 0.0;
            double[] vals = parsed.Columns[ci].Select(v => v * scale + offset).ToArray();
            return FatigueLoadSignalTools.BuildPreview(
                compName, parsed.Time, vals, parsed.Repetitions,
                setup.Loads.Reduction, setup.Loads.DelM, setup.Loads.DelCycles);
        }

        if (setup.Loads.GeneratedLoads.Count == 0)
            throw new WorkspaceException(400, "Define at least one generated load or upload a load history CSV to preview.");

        int gi = Math.Clamp(componentIndex, 0, setup.Loads.GeneratedLoads.Count - 1);
        var gen = setup.Loads.GeneratedLoads[gi];
        double duration = gen.Cycles / Math.Max(1e-12, gen.Frequency);
        int points = Math.Clamp((int)Math.Ceiling(duration * gen.SamplesPerSecond) + 1, 2, 20000);
        double[] time = new double[points];
        double[] values = new double[points];
        var comp = setup.Loads.Components.FirstOrDefault(c => FatigueSetup.SameLoadName(c.Name, gen.Name));
        double gScale = comp?.Scale ?? 1.0;
        double gOffset = comp?.Offset ?? 0.0;
        for (int i = 0; i < points; i++)
        {
            double t = duration * i / (points - 1);
            time[i] = t;
            values[i] = FatigueLoadSignalTools.EvaluateGeneratedLoad(gen, t) * gScale + gOffset;
        }
        return FatigueLoadSignalTools.BuildPreview(
            gen.Name, time, values, gen.Repetitions,
            setup.Loads.Reduction, setup.Loads.DelM, setup.Loads.DelCycles);
    }

    public object BuildOverview(Workspace workspace, WorkspaceStore store, Guid ownerId)
    {
        var setup = LoadSetup(workspace);
        var stressProject = workspace.ResolveStressResultProject(setup.SourceStressResultSetId, out Guid? stressSetId, out string? stressSetName, out int[] steps, out string[] parts);
        return new
        {
            capabilities = Capabilities(),
            setup,
            hasStressResults = stressProject != null,
            sourceStressResultSet = stressSetId.HasValue
                ? new { id = stressSetId.Value, name = stressSetName ?? "Stress results" }
                : (stressProject != null ? new { id = Guid.Empty, name = stressSetName ?? "Active project stress results" } : null),
            availableSteps = steps,
            visibleParts = parts,
            snCurveDatabase = store.FatigueSnCurves.List(ownerId),
            uploadedLoads = ListUploadedLoads(workspace.JobsDirectory),
            jobs = List(ownerId, workspace.ProjectId, workspace.JobsDirectory),
            vocabularies = new
            {
                backends = FatigueBackends.All,
                stressModes = FatigueBackends.StressModes,
                cycleCounters = FatigueBackends.CycleCounters,
                meanStressModes = FatigueBackends.MeanStressModes,
                multiaxialCriteria = FatigueBackends.MultiaxialCriteria,
                reductionModes = FatigueBackends.ReductionModes,
            }
        };
    }

    // ---------------------------------------------------------------------
    // PORTABLE RELOCATABLE PACKAGE EXPORT (.zip)
    // ---------------------------------------------------------------------

    public (byte[] ZipBytes, string FileName) ExportPackageZip(Workspace workspace, WorkspaceStore store, Guid ownerId, FatigueSetup? setupOverride = null)
    {
        var setup = setupOverride != null ? setupOverride.DeepCopy() : LoadSetup(workspace);
        EnrichWithProjectContext(workspace, setup);
        var stressProject = workspace.ResolveStressResultProject(setup.SourceStressResultSetId, out _, out _, out _, out _)
            ?? throw new WorkspaceException(400, "No STRESS result set is available. Run CalculiX or upload a stress .frd before exporting a fatigue package.");

        string tempDir = Path.Combine(Path.GetTempPath(), "mustelem-fatigue-pkg-" + Guid.NewGuid().ToString("N"));
        try
        {
            var exported = ProjectFatigueExporter.ExportPackageDirectory(
                stressProject,
                setup,
                tempDir,
                managedLoadsDirectory: ManagedLoadsDirectory(workspace.JobsDirectory),
                ownerSnCurveDatabase: store.FatigueSnCurves.List(ownerId),
                runnerDirectoryOverride: _runnerDir,
                fatlabDir: _fatlabDir,
                fatlabExecutable: FatigueBackends.FatlabHost(setup.SnCurve.CalculationBackend) == "matlab" ? _matlabExe : _octaveExe);
            byte[] zip = ProjectFatigueExporter.PackDirectoryToZipBytes(exported.PackageDirectory);
            return (zip, $"fatigue-r{workspace.Revision}-package.zip");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidDataException or FileNotFoundException or InvalidOperationException)
        {
            throw new WorkspaceException(400, ex.Message);
        }
        finally
        {
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    // ---------------------------------------------------------------------
    // CONTROLLED BACKGROUND FATIGUE EXECUTION JOBS
    // ---------------------------------------------------------------------

    public FatigueJobPublicView[] List(Guid ownerId, Guid projectId, string jobsDirectory)
    {
        lock (_storeLock)
        {
            var list = EnsureProjectLoadedLocked(projectId, jobsDirectory);
            return list
                .Where(j => j.OwnerId == ownerId && j.ProjectId == projectId)
                .OrderByDescending(j => j.CreatedUtc)
                .Select(ToPublic)
                .ToArray();
        }
    }

    public FatigueJobPublicView Get(Guid ownerId, Guid projectId, string jobsDirectory, Guid jobId)
    {
        lock (_storeLock)
        {
            var list = EnsureProjectLoadedLocked(projectId, jobsDirectory);
            var job = list.SingleOrDefault(j => j.JobId == jobId && j.OwnerId == ownerId && j.ProjectId == projectId)
                ?? throw new WorkspaceException(404, "Fatigue job not found in this project.");
            return ToPublic(job);
        }
    }

    public FatigueJobPublicView Start(Workspace workspace, WorkspaceStore store, FatigueJobStartRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var setup = request.SetupOverride != null ? request.SetupOverride.DeepCopy() : LoadSetup(workspace);
        if (!string.IsNullOrWhiteSpace(request.Backend))
            setup.SnCurve.CalculationBackend = FatigueBackends.Normalize(request.Backend);
        EnrichWithProjectContext(workspace, setup);

        var caps = Capabilities();
        string requestedBackend = FatigueBackends.Normalize(setup.SnCurve.CalculationBackend);
        if (!caps.RunnerAvailable || string.IsNullOrWhiteSpace(caps.NumpyVersion))
            throw new WorkspaceException(503, "Python/NumPy fatigue runtime is unavailable on this server.");
        if (FatigueBackends.IsFatlab(requestedBackend))
        {
            if (string.IsNullOrWhiteSpace(_fatlabDir))
                throw new WorkspaceException(400, "FATLAB backend selected, but MUSTELEM_FATLAB_DIR is not configured on this server.");
            string? hostExe = FatigueBackends.FatlabHost(requestedBackend) == "matlab" ? _matlabExe : _octaveExe;
            if (string.IsNullOrWhiteSpace(hostExe))
                throw new WorkspaceException(400, $"{requestedBackend} requires {(FatigueBackends.FatlabHost(requestedBackend) == "matlab" ? "MATLAB" : "octave-cli")} on this host.");
        }

        var stressProject = workspace.ResolveStressResultProject(setup.SourceStressResultSetId, out Guid? stressSetId, out string? stressSetName, out _, out _)
            ?? throw new WorkspaceException(400, "No STRESS result set is available. Run CalculiX or upload a stress .frd before starting fatigue.");

        // Persist the resolved source stress result set ID so repeated fatigue runs keep using it!
        if (stressSetId.HasValue && setup.SourceStressResultSetId != stressSetId)
        {
            setup.SourceStressResultSetId = stressSetId;
            try { SaveSetup(workspace, setup); } catch { }
        }

        int timeoutSec = Math.Clamp(request.TimeoutSeconds ?? _defaultTimeoutSeconds, 10, _maxTimeoutSeconds);
        string jobName = string.IsNullOrWhiteSpace(request.Name)
            ? $"Fatigue r{workspace.Revision} ({requestedBackend})"
            : request.Name.Trim();
        if (jobName.Length > 80) jobName = jobName[..80];

        Guid jobId = Guid.NewGuid();
        string jobDir = JobDirectory(workspace.JobsDirectory, jobId);
        string packageDir = Path.Combine(jobDir, "package");
        Directory.CreateDirectory(jobDir);

        FatiguePackageExportResult exported;
        try
        {
            exported = ProjectFatigueExporter.ExportPackageDirectory(
                stressProject,
                setup,
                packageDir,
                managedLoadsDirectory: ManagedLoadsDirectory(workspace.JobsDirectory),
                ownerSnCurveDatabase: store.FatigueSnCurves.List(workspace.OwnerId),
                runnerDirectoryOverride: _runnerDir,
                fatlabDir: _fatlabDir,
                fatlabExecutable: FatigueBackends.FatlabHost(requestedBackend) == "matlab" ? _matlabExe : _octaveExe);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidDataException or FileNotFoundException or InvalidOperationException)
        {
            try { if (Directory.Exists(jobDir)) Directory.Delete(jobDir, recursive: true); } catch { }
            throw new WorkspaceException(400, ex.Message);
        }

        int queuedNow = Interlocked.Increment(ref _queuedCount);
        if (queuedNow > MaxQueuedJobs)
        {
            Interlocked.Decrement(ref _queuedCount);
            try { if (Directory.Exists(jobDir)) Directory.Delete(jobDir, recursive: true); } catch { }
            throw new WorkspaceException(429, "Too many fatigue jobs are already queued. Retry after an active job finishes.");
        }

        var record = new FatigueJobRecord(
            JobId: jobId,
            OwnerId: workspace.OwnerId,
            ProjectId: workspace.ProjectId,
            Name: jobName,
            RequestedBackend: requestedBackend,
            EffectiveBackend: null,
            CudaFallbackUsed: false,
            SourceRevision: workspace.Revision,
            SourceStressResultSetId: stressSetId,
            SourceStressResultSetName: stressSetName,
            Status: "Queued",
            ProgressPercent: 0,
            ProgressMessage: "Queued for fatigue execution",
            CreatedUtc: DateTimeOffset.UtcNow,
            StartedUtc: null,
            FinishedUtc: null,
            ElapsedSeconds: 0,
            ExitCode: null,
            CanOpenResults: false,
            HasPackage: true,
            NodeCount: 0,
            LoadCaseCount: 0,
            MaxDamage: null,
            MaxUtilization: null,
            MinLife: null,
            MaxDseq: null,
            OutputResultSetId: null,
            OpenedRevision: null,
            Error: null,
            LogTail: "");

        lock (_storeLock)
        {
            var list = EnsureProjectLoadedLocked(workspace.ProjectId, workspace.JobsDirectory);
            list.Add(record);
            PruneJobsLocked(list, workspace.JobsDirectory);
            PersistProjectLocked(workspace.ProjectId, workspace.JobsDirectory, list);
        }

        var activeRun = new ActiveRun();
        _activeRuns[jobId] = activeRun;
        _ = Task.Run(() => ExecuteJobAsync(record, workspace.JobsDirectory, exported, timeoutSec, request.StrictCuda, activeRun));
        return ToPublic(record);
    }

    public FatigueJobPublicView Cancel(Guid ownerId, Guid projectId, string jobsDirectory, Guid jobId)
    {
        lock (_storeLock)
        {
            var list = EnsureProjectLoadedLocked(projectId, jobsDirectory);
            var job = list.SingleOrDefault(j => j.JobId == jobId && j.OwnerId == ownerId && j.ProjectId == projectId)
                ?? throw new WorkspaceException(404, "Fatigue job not found in this project.");
            if (job.Status is "Succeeded" or "Failed" or "Cancelled") return ToPublic(job);
        }

        if (_activeRuns.TryGetValue(jobId, out var run))
        {
            lock (run.Sync)
            {
                run.UserCancelled = true;
                try { run.Cts.Cancel(); } catch { }
                try { if (run.Process is { HasExited: false }) run.Process.Kill(entireProcessTree: true); } catch { }
            }
        }
        return Get(ownerId, projectId, jobsDirectory, jobId);
    }

    public (int Revision, DurableResultSetRecord ResultSet, FatigueJobPublicView Job) OpenResults(Workspace workspace, Guid jobId)
    {
        FatigueJobRecord job;
        lock (_storeLock)
        {
            var list = EnsureProjectLoadedLocked(workspace.ProjectId, workspace.JobsDirectory);
            job = list.SingleOrDefault(j => j.JobId == jobId && j.OwnerId == workspace.OwnerId && j.ProjectId == workspace.ProjectId)
                ?? throw new WorkspaceException(404, "Fatigue job not found in this project.");
        }
        if (job.Status != "Succeeded" || !job.CanOpenResults)
            throw new WorkspaceException(409, "Only succeeded fatigue jobs with a valid FATIGUE FRD can be opened.");

        string frdPath = Path.Combine(JobDirectory(workspace.JobsDirectory, jobId), "package", "mustelem_fatigue_results.frd");
        if (!File.Exists(frdPath))
            throw new WorkspaceException(404, "Fatigue result FRD file is no longer available on disk.");

        // Ensure original stress result set is preserved before activating the new FATIGUE result set!
        var setup = LoadSetup(workspace);
        if (!setup.SourceStressResultSetId.HasValue && job.SourceStressResultSetId.HasValue)
        {
            setup.SourceStressResultSetId = job.SourceStressResultSetId;
            try { SaveSetup(workspace, setup); } catch { }
        }

        var resultSet = workspace.RegisterResultSet($"Fatigue · {job.Name}", frdPath, null, "fatigue-job", activate: true);
        FatigueJobRecord updated = MutateJob(workspace.ProjectId, workspace.JobsDirectory, jobId, j => j with
        {
            OutputResultSetId = resultSet.ResultSetId,
            OpenedRevision = workspace.Revision,
        });
        return (workspace.Revision, resultSet, ToPublic(updated));
    }

    public byte[] DownloadJobPackageZip(Guid ownerId, Guid projectId, string jobsDirectory, Guid jobId)
    {
        _ = Get(ownerId, projectId, jobsDirectory, jobId);
        string packageDir = Path.Combine(JobDirectory(jobsDirectory, jobId), "package");
        if (!Directory.Exists(packageDir))
            throw new WorkspaceException(404, "Fatigue package directory was not found for this job.");
        return ProjectFatigueExporter.PackDirectoryToZipBytes(packageDir);
    }

    private async Task ExecuteJobAsync(
        FatigueJobRecord initial,
        string jobsDirectory,
        FatiguePackageExportResult exported,
        int timeoutSeconds,
        bool strictCuda,
        ActiveRun activeRun)
    {
        bool gateAcquired = false;
        var sw = Stopwatch.StartNew();
        var logBuf = new StringBuilder();
        bool cudaFallbackDetected = false;
        string? effectiveBackend = null;

        try
        {
            await _concurrencyGate.WaitAsync(activeRun.Cts.Token);
            gateAcquired = true;

            MutateJob(initial.ProjectId, jobsDirectory, initial.JobId, j => j with
            {
                Status = "Running",
                StartedUtc = DateTimeOffset.UtcNow,
                ProgressPercent = 1,
                ProgressMessage = "Starting fatigue engine…",
            });

            string runnerPy = Path.Combine(exported.PackageDirectory, "mustelem_fatigue_cuda_runner.py");
            var psi = new ProcessStartInfo
            {
                FileName = _pythonPath,
                WorkingDirectory = exported.PackageDirectory,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("-u");
            psi.ArgumentList.Add(runnerPy);
            psi.ArgumentList.Add(exported.HandoffFileName);

            if (FatigueBackends.IsFatlab(initial.RequestedBackend))
            {
                string host = FatigueBackends.FatlabHost(initial.RequestedBackend);
                psi.ArgumentList.Add("--engine");
                psi.ArgumentList.Add("fatlab");
                psi.ArgumentList.Add("--fatlab-host");
                psi.ArgumentList.Add(host);
                if (!string.IsNullOrWhiteSpace(_fatlabDir))
                {
                    psi.ArgumentList.Add("--fatlab-dir");
                    psi.ArgumentList.Add(_fatlabDir);
                }
                string? exe = host == "matlab" ? _matlabExe : _octaveExe;
                if (!string.IsNullOrWhiteSpace(exe))
                {
                    psi.ArgumentList.Add("--fatlab-exe");
                    psi.ArgumentList.Add(exe);
                }
            }
            else
            {
                string backendArg = initial.RequestedBackend == FatigueBackends.PythonCuda
                    ? (strictCuda ? "cuda" : "auto")
                    : "cpu";
                psi.ArgumentList.Add("--backend");
                psi.ArgumentList.Add(backendArg);
            }

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(activeRun.Cts.Token);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
            using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start Python fatigue process.");
            lock (activeRun.Sync) { activeRun.Process = proc; }

            var stderrTask = proc.StandardError.ReadToEndAsync(timeoutCts.Token);
            try
            {
                string? line;
                while ((line = await proc.StandardOutput.ReadLineAsync(timeoutCts.Token)) != null)
                {
                    AppendLogLine(logBuf, SanitizeLogLine(line, exported.PackageDirectory));
                    var pm = ProgressRegex.Match(line);
                    if (pm.Success && double.TryParse(pm.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double pct))
                    {
                        string msg = pm.Groups[2].Value.Trim();
                        MutateJob(initial.ProjectId, jobsDirectory, initial.JobId, j => j with
                        {
                            ProgressPercent = Math.Clamp(pct, 0, 100),
                            ProgressMessage = msg,
                            ElapsedSeconds = Math.Round(sw.Elapsed.TotalSeconds, 2),
                            LogTail = TrimLog(logBuf),
                        });
                        continue;
                    }
                    if (line.Contains("CUDA unavailable; using NumPy/CPU", StringComparison.OrdinalIgnoreCase))
                        cudaFallbackDetected = true;
                    if (line.StartsWith("Python fatigue backend:", StringComparison.OrdinalIgnoreCase))
                        effectiveBackend = line["Python fatigue backend:".Length..].Trim();
                }

                await proc.WaitForExitAsync(timeoutCts.Token);
                string errText = (await stderrTask).Trim();
                if (errText.Length > 0) AppendLogLine(logBuf, "[stderr] " + SanitizeLogLine(errText, exported.PackageDirectory));

                sw.Stop();
                if (proc.ExitCode != 0)
                {
                    MutateJob(initial.ProjectId, jobsDirectory, initial.JobId, j => j with
                    {
                        Status = "Failed",
                        FinishedUtc = DateTimeOffset.UtcNow,
                        ElapsedSeconds = Math.Round(sw.Elapsed.TotalSeconds, 2),
                        ExitCode = proc.ExitCode,
                        EffectiveBackend = effectiveBackend,
                        CudaFallbackUsed = cudaFallbackDetected,
                        CanOpenResults = false,
                        Error = $"Fatigue calculation failed (exit code {proc.ExitCode}). {ExtractShortError(errText, logBuf)}",
                        LogTail = TrimLog(logBuf),
                    });
                    return;
                }

                string jsonPath = Path.Combine(exported.PackageDirectory, "mustelem_fatigue_results.json");
                string frdPath = Path.Combine(exported.PackageDirectory, "mustelem_fatigue_results.frd");
                if (!File.Exists(jsonPath) || !File.Exists(frdPath))
                {
                    MutateJob(initial.ProjectId, jobsDirectory, initial.JobId, j => j with
                    {
                        Status = "Failed",
                        FinishedUtc = DateTimeOffset.UtcNow,
                        ElapsedSeconds = Math.Round(sw.Elapsed.TotalSeconds, 2),
                        ExitCode = proc.ExitCode,
                        CanOpenResults = false,
                        Error = "Fatigue process exited 0 but did not produce mustelem_fatigue_results.json and mustelem_fatigue_results.frd.",
                        LogTail = TrimLog(logBuf),
                    });
                    return;
                }

                using var summaryDoc = JsonDocument.Parse(File.ReadAllText(jsonPath));
                var root = summaryDoc.RootElement;
                string? reportedBackend = root.TryGetProperty("backend", out var bEl) && bEl.ValueKind == JsonValueKind.String
                    ? bEl.GetString() : effectiveBackend;
                if (initial.RequestedBackend == FatigueBackends.PythonCuda &&
                    string.Equals(reportedBackend, "NumPy/CPU", StringComparison.OrdinalIgnoreCase))
                {
                    cudaFallbackDetected = true;
                }

                MutateJob(initial.ProjectId, jobsDirectory, initial.JobId, j => j with
                {
                    Status = "Succeeded",
                    ProgressPercent = 100,
                    ProgressMessage = cudaFallbackDetected ? "Completed on NumPy/CPU (CUDA unavailable fallback)" : "Completed",
                    FinishedUtc = DateTimeOffset.UtcNow,
                    ElapsedSeconds = Math.Round(sw.Elapsed.TotalSeconds, 2),
                    ExitCode = 0,
                    EffectiveBackend = reportedBackend,
                    CudaFallbackUsed = cudaFallbackDetected,
                    CanOpenResults = true,
                    NodeCount = root.TryGetProperty("nodeCount", out var nc) && nc.TryGetInt32(out int ncv) ? ncv : 0,
                    LoadCaseCount = root.TryGetProperty("loadCaseCount", out var lcc) && lcc.TryGetInt32(out int lcv) ? lcv : 1,
                    MaxDamage = ReadNullableDouble(root, "maxDamage"),
                    MaxUtilization = ReadNullableDouble(root, "maxUtilization"),
                    MinLife = ReadNullableDouble(root, "minLife"),
                    MaxDseq = ReadNullableDouble(root, "maxDseq"),
                    LogTail = TrimLog(logBuf),
                });
            }
            catch (OperationCanceledException)
            {
                try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch { }
                sw.Stop();
                bool userCancelled;
                lock (activeRun.Sync) { userCancelled = activeRun.UserCancelled; }
                MutateJob(initial.ProjectId, jobsDirectory, initial.JobId, j => j with
                {
                    Status = userCancelled ? "Cancelled" : "Failed",
                    ProgressMessage = userCancelled ? "Cancelled by user" : "Timed out",
                    FinishedUtc = DateTimeOffset.UtcNow,
                    ElapsedSeconds = Math.Round(sw.Elapsed.TotalSeconds, 2),
                    CanOpenResults = false,
                    Error = userCancelled ? "Fatigue job cancelled by user." : $"Fatigue job exceeded the {timeoutSeconds}s timeout and was terminated.",
                    LogTail = TrimLog(logBuf),
                });
            }
        }
        catch (OperationCanceledException)
        {
            sw.Stop();
            MutateJob(initial.ProjectId, jobsDirectory, initial.JobId, j => j with
            {
                Status = "Cancelled",
                ProgressMessage = "Cancelled before start",
                FinishedUtc = DateTimeOffset.UtcNow,
                ElapsedSeconds = Math.Round(sw.Elapsed.TotalSeconds, 2),
                CanOpenResults = false,
                Error = "Fatigue job cancelled before execution started.",
            });
        }
        catch (Exception ex)
        {
            sw.Stop();
            MutateJob(initial.ProjectId, jobsDirectory, initial.JobId, j => j with
            {
                Status = "Failed",
                FinishedUtc = DateTimeOffset.UtcNow,
                ElapsedSeconds = Math.Round(sw.Elapsed.TotalSeconds, 2),
                CanOpenResults = false,
                Error = SanitizeLogLine(ex.Message, exported.PackageDirectory),
                LogTail = TrimLog(logBuf),
            });
        }
        finally
        {
            if (gateAcquired) _concurrencyGate.Release();
            Interlocked.Decrement(ref _queuedCount);
            _activeRuns.TryRemove(initial.JobId, out _);
            activeRun.Cts.Dispose();
        }
    }

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken)
    {
        foreach (var kv in _activeRuns)
        {
            lock (kv.Value.Sync)
            {
                try { kv.Value.Cts.Cancel(); } catch { }
                try { if (kv.Value.Process is { HasExited: false }) kv.Value.Process.Kill(entireProcessTree: true); } catch { }
            }
        }
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        _concurrencyGate.Dispose();
        return ValueTask.CompletedTask;
    }

    // ---------------------------------------------------------------------
    // HELPERS
    // ---------------------------------------------------------------------

    private static void EnrichWithProjectContext(Workspace workspace, FatigueSetup setup)
    {
        setup.Normalize();
        var stressProject = workspace.ResolveStressResultProject(setup.SourceStressResultSetId, out Guid? stressSetId, out string? stressSetName, out int[] steps, out string[] parts);
        if (stressSetId.HasValue) setup.SourceStressResultSetId = stressSetId;
        if (string.IsNullOrWhiteSpace(setup.Model.AnalysisName))
            setup.Model.AnalysisName = !string.IsNullOrWhiteSpace(stressSetName) ? stressSetName : "WorkspaceModel";
        if (parts.Length > 0 && (setup.Model.VisiblePartNames.Count == 0 || !setup.Model.VisiblePartNames.Any(p => parts.Contains(p, StringComparer.OrdinalIgnoreCase))))
            setup.Model.VisiblePartNames = parts.ToList();
        if (steps.Length > 0 && !steps.Contains(setup.Model.ResultStep))
            setup.Model.ResultStep = steps[0];
        if (stressProject != null && setup.Model.UnitLoadCases.Count == 0)
        {
            string compName = setup.Loads.Components.FirstOrDefault()?.Name ?? "Fx";
            setup.Model.UnitLoadCases.Add(new FatigueUnitLoadCaseSetup { LoadName = compName, LoadValue = 1.0, ResultStep = setup.Model.ResultStep });
        }
        setup.Normalize();
    }

    private static string JobDirectory(string jobsDirectory, Guid jobId)
        => Path.Combine(FatigueRootDir(jobsDirectory), "jobs", jobId.ToString("N"));

    private static string JobsIndexPath(string jobsDirectory)
        => Path.Combine(FatigueRootDir(jobsDirectory), "fatigue-jobs.json");

    private List<FatigueJobRecord> EnsureProjectLoadedLocked(Guid projectId, string jobsDirectory)
    {
        _projectScratch[projectId] = jobsDirectory;
        if (_byProject.TryGetValue(projectId, out var existing)) return existing;
        string path = JobsIndexPath(jobsDirectory);
        List<FatigueJobRecord> loaded = [];
        if (File.Exists(path))
        {
            try
            {
                var arr = JsonSerializer.Deserialize<FatigueJobRecord[]>(File.ReadAllText(path), JsonOptions);
                if (arr != null)
                {
                    foreach (var j in arr)
                    {
                        loaded.Add(j.Status is "Queued" or "Running"
                            ? j with { Status = "Failed", FinishedUtc = DateTimeOffset.UtcNow, CanOpenResults = false, Error = "Interrupted by server restart." }
                            : j);
                    }
                }
            }
            catch { }
        }
        _byProject[projectId] = loaded;
        return loaded;
    }

    private FatigueJobRecord MutateJob(Guid projectId, string jobsDirectory, Guid jobId, Func<FatigueJobRecord, FatigueJobRecord> mutate)
    {
        lock (_storeLock)
        {
            var list = EnsureProjectLoadedLocked(projectId, jobsDirectory);
            int idx = list.FindIndex(j => j.JobId == jobId);
            if (idx < 0) throw new WorkspaceException(404, "Fatigue job not found.");
            var updated = mutate(list[idx]);
            list[idx] = updated;
            PersistProjectLocked(projectId, jobsDirectory, list);
            return updated;
        }
    }

    private static void PruneJobsLocked(List<FatigueJobRecord> list, string jobsDirectory)
    {
        while (list.Count > MaxJobsPerProject)
        {
            int victim = list.FindIndex(j => j.Status is "Succeeded" or "Failed" or "Cancelled");
            if (victim < 0) break;
            Guid id = list[victim].JobId;
            list.RemoveAt(victim);
            try
            {
                string dir = JobDirectory(jobsDirectory, id);
                if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
            }
            catch { }
        }
    }

    private static void PersistProjectLocked(Guid projectId, string jobsDirectory, List<FatigueJobRecord> list)
    {
        string path = JobsIndexPath(jobsDirectory);
        DurableArtifactStore.WriteJsonAtomically(path, list.ToArray(), JsonOptions);
    }

    private static FatigueJobPublicView ToPublic(FatigueJobRecord r) => new(
        r.JobId, r.Name, r.RequestedBackend, r.EffectiveBackend, r.CudaFallbackUsed,
        r.SourceRevision, r.SourceStressResultSetId, r.SourceStressResultSetName,
        r.Status, r.ProgressPercent, r.ProgressMessage, r.CreatedUtc, r.StartedUtc, r.FinishedUtc,
        r.ElapsedSeconds, r.ExitCode, r.CanOpenResults, r.HasPackage,
        r.NodeCount, r.LoadCaseCount, r.MaxDamage, r.MaxUtilization, r.MinLife, r.MaxDseq,
        r.OutputResultSetId, r.OpenedRevision, r.Error, r.LogTail);

    private static double? ReadNullableDouble(JsonElement root, string prop)
        => root.TryGetProperty(prop, out var el) && el.ValueKind == JsonValueKind.Number && el.TryGetDouble(out double v) && double.IsFinite(v)
            ? v : null;

    private static void AppendLogLine(StringBuilder sb, string line)
    {
        if (sb.Length > 0) sb.Append('\n');
        sb.Append(line);
        if (sb.Length > MaxLogTailChars * 2) sb.Remove(0, sb.Length - MaxLogTailChars);
    }

    private static string TrimLog(StringBuilder sb)
        => sb.Length <= MaxLogTailChars ? sb.ToString() : sb.ToString(sb.Length - MaxLogTailChars, MaxLogTailChars);

    private static string SanitizeLogLine(string line, string packageDir)
        => string.IsNullOrEmpty(packageDir) ? line : line.Replace(packageDir, "<fatigue-package>", StringComparison.Ordinal);

    private static string ExtractShortError(string stderr, StringBuilder logBuf)
    {
        string src = !string.IsNullOrWhiteSpace(stderr) ? stderr : logBuf.ToString();
        var lines = src.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim()).Where(l => l.Length > 0).ToArray();
        return lines.Length > 0 ? lines[^1] : "See fatigue log tail for details.";
    }

    private static string? ResolveExecutable(string? configured, string defaultName)
    {
        if (!string.IsNullOrWhiteSpace(configured))
        {
            string full = Path.GetFullPath(configured.Trim());
            return File.Exists(full) ? full : null;
        }
        string? pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrWhiteSpace(pathEnv))
        {
            foreach (string dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                string cand = Path.Combine(dir, defaultName);
                if (File.Exists(cand)) return cand;
            }
        }
        foreach (string dir in new[] { "/usr/bin", "/usr/local/bin" })
        {
            string cand = Path.Combine(dir, defaultName);
            if (File.Exists(cand)) return cand;
        }
        return null;
    }

    private static int ParseInt(string? raw, int fallback)
        => int.TryParse(raw, CultureInfo.InvariantCulture, out int v) ? v : fallback;
}
