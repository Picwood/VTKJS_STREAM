using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using CaeMesh;
using Mustelem.Application;
using Mustelem.Persistence;

namespace Mustelem.Web;

public sealed record OptimizationPreviewRequest(
    VertexMorphRequest? Morph = null,
    MultiSurfaceMorphRequest? MultiMorph = null,
    double? PreviewDeltaT = null);

public sealed record OptimizationPreviewNodeDelta(
    int NodeId,
    double X,
    double Y,
    double Z,
    double Dx,
    double Dy,
    double Dz);

public sealed record OptimizationPreviewModeSummary(
    string Label,
    int MorphFaceCount,
    int ActiveSurfaceNodeCount,
    int PinnedBoundaryNodeCount,
    double SurfaceArea,
    double VolumeRatePerUnitThickness,
    double SafeMinThickness,
    double SafeMaxThickness,
    double RequestedMinThickness,
    double RequestedMaxThickness,
    OptimizationPreviewNodeDelta[] SurfaceDeltas);

public sealed record OptimizationPreviewResponse(
    int MorphFaceCount,
    int[] MorphFaceIds,
    int[][] MorphFaceNodes,
    int ActiveSurfaceNodeCount,
    int[] ActiveSurfaceNodeIds,
    int PinnedBoundaryNodeCount,
    int[] PinnedBoundaryNodeIds,
    int ProtectedNodeCount,
    int[] ProtectedNodeIds,
    int TotalMorphedNodeCount,
    double SurfaceArea,
    double BaselineTouchedVolume,
    double VolumeRatePerUnitThickness,
    double BaselineMinScaledJacobian,
    double SafeMaxThickness,
    double RequestedMaxThickness,
    double PreviewDeltaT,
    double EstimatedAddedVolumeAtPreview,
    OptimizationPreviewNodeDelta[] PreviewSurfaceDeltas,
    double SafeMinThickness = 0.0,
    double RequestedMinThickness = 0.0,
    bool Coupled = false,
    OptimizationPreviewModeSummary[]? Modes = null);

public sealed record OptimizationJobStartRequest(
    string? Name = null,
    VertexMorphRequest? Morph = null,
    MultiSurfaceMorphRequest? MultiMorph = null,
    OptimizationCriterionSpec[]? Criteria = null,
    string? Solver = "pardiso",
    bool ReuseFactor = true,
    bool SymmetricFriction = true,
    int? Threads = null,
    int? TimeoutSeconds = null,
    double? ThicknessTolerance = null,
    int? MaxEvaluations = null);

public sealed record OptimizationVerificationSummary(
    double DeltaT,
    string Solver,
    double ContinuationMaxVmIp,
    double FreshMaxVmIp,
    double VmIpDiffPct,
    double ContinuationMaxVmNodal,
    double FreshMaxVmNodal,
    double VmNodalDiffPct,
    double ContinuationMaxUMag,
    double FreshMaxUMag,
    double UMagDiffPct,
    double ContinuationStrainEnergy,
    double FreshStrainEnergy,
    double StrainEnergyDiffPct,
    double ContinuationWallSeconds,
    double FreshWallSeconds,
    int ContinuationIncrements,
    int FreshIncrements,
    int ContinuationFactorizations,
    int FreshFactorizations,
    double[]? DeltaTVec = null);

public sealed record OptimizationJobRecord(
    Guid JobId,
    Guid OwnerId,
    Guid ProjectId,
    string Name,
    string SourceFileName,
    string InputSha256,
    string Solver,
    bool ReuseFactor,
    bool SymmetricFriction,
    bool HasNlgeom,
    bool HasContact,
    bool HasFriction,
    bool HasBeams,
    int Threads,
    int TimeoutSeconds,
    double RequestedMaxThickness,
    double SafeMaxThickness,
    double SurfaceArea,
    int MorphFaceCount,
    int MorphedNodeCount,
    OptimizationCriterionSpec[] Criteria,
    string Status,
    DateTimeOffset CreatedUtc,
    DateTimeOffset? StartedUtc,
    DateTimeOffset? FinishedUtc,
    double ElapsedSeconds,
    bool Feasible,
    bool AlreadySatisfiedAtBaseline,
    double OptimalDeltaT,
    int BestIterationIndex,
    string? StatusReason,
    MorphEvalMetrics[] History,
    string? VerificationStatus,
    string? VerificationError,
    OptimizationVerificationSummary? Verification,
    int? OpenedRevision,
    int? OpenedIteration,
    string? Error,
    string LogTail,
    double RequestedMinThickness = 0.0,
    double SafeMinThickness = 0.0,
    bool Coupled = false,
    string[]? ModeLabels = null,
    double[]? OptimalDeltaTVec = null,
    double[]? SafeMinThicknesses = null,
    double[]? SafeMaxThicknesses = null);

public sealed record OptimizationJobPublicView(
    Guid JobId,
    string Name,
    string SourceFileName,
    string InputSha256,
    string Solver,
    bool ReuseFactor,
    bool SymmetricFriction,
    bool HasNlgeom,
    bool HasContact,
    bool HasFriction,
    bool HasBeams,
    int Threads,
    int TimeoutSeconds,
    double RequestedMaxThickness,
    double SafeMaxThickness,
    double SurfaceArea,
    int MorphFaceCount,
    int MorphedNodeCount,
    OptimizationCriterionSpec[] Criteria,
    string Status,
    DateTimeOffset CreatedUtc,
    DateTimeOffset? StartedUtc,
    DateTimeOffset? FinishedUtc,
    double ElapsedSeconds,
    bool Feasible,
    bool AlreadySatisfiedAtBaseline,
    double OptimalDeltaT,
    int BestIterationIndex,
    string? StatusReason,
    MorphEvalMetrics[] History,
    string? VerificationStatus,
    string? VerificationError,
    OptimizationVerificationSummary? Verification,
    int? OpenedRevision,
    int? OpenedIteration,
    string? Error,
    string LogTail,
    double RequestedMinThickness = 0.0,
    double SafeMinThickness = 0.0,
    bool Coupled = false,
    string[]? ModeLabels = null,
    double[]? OptimalDeltaTVec = null,
    double[]? SafeMinThicknesses = null,
    double[]? SafeMaxThicknesses = null);

public sealed record OptimizationInspectResponse(
    bool HasInp,
    string? SourceFileName,
    InpOptimizationSummary? Summary,
    bool OptimSolverAvailable,
    string? OptimSolverError,
    string[] SupportedSolvers,
    int MaxThreads,
    int DefaultTimeoutSeconds,
    int MaxTimeoutSeconds,
    OptimizationJobPublicView[] Jobs);

/// <summary>
/// Owner-isolated, server-controlled vertex-morphing thickness optimization runner
/// driving the forked CalculiX solver (Intel MKL PARDISO + PaStiX) via resident
/// stdin/stdout continuation without restarting simulations from scratch.
/// </summary>
public sealed class OptimizationJobManager : IHostedService, IAsyncDisposable
{
    private const int MaxLogTailChars = 64 * 1024;
    private const int MaxJobsPerProject = 30;
    private const int MaxQueuedJobs = 6;
    private const int MaxPreviewSurfaceDeltas = 100000;
    private const int MaxParsedInpCacheEntries = 2;

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private sealed class ParsedInpCacheEntry
    {
        public required string FullPath { get; init; }
        public required long Length { get; init; }
        public required long LastWriteTicks { get; init; }
        public required string DisplayName { get; init; }
        public required InpScannedDeck Deck { get; init; }
        public FeMesh? BaselineMesh { get; set; }
        public long LastUsedTicks { get; set; }
    }

    private readonly string? _configuredOptimCcxPath;
    private readonly int _maxThreads;
    private readonly int _defaultTimeoutSeconds;
    private readonly int _maxTimeoutSeconds;
    private readonly int _maxConcurrentJobs;
    private readonly SemaphoreSlim _concurrencyGate;
    private readonly object _storeLock = new();
    private readonly object _parseCacheLock = new();
    private readonly List<ParsedInpCacheEntry> _parseCache = [];
    private readonly Dictionary<Guid, List<OptimizationJobRecord>> _byProject = [];
    private readonly ConcurrentDictionary<Guid, ActiveRun> _activeRuns = new();
    private int _queuedCount;

    private sealed class ActiveRun
    {
        public CancellationTokenSource Cts { get; } = new();
        public Process? Process { get; set; }
        public bool UserCancelled { get; set; }
        public bool TimedOut { get; set; }
        public object Sync { get; } = new();
    }

    private sealed record MorphNodeBaseline(int NodeId, double X0, double Y0, double Z0, double Dx, double Dy, double Dz);
    private sealed record MorphModeVectorSnapshot(string Label, MorphNodeVector[] Vectors);
    private sealed record MorphVectorSnapshot(
        MorphNodeBaseline[]? Nodes = null,
        Dictionary<int, double[]>? BaselineCoords = null,
        MorphModeVectorSnapshot[]? Modes = null);
    private sealed record ResolvedScopeSnapshot(int[] StressElemIds, int[] DispNodeIds, int[] EnerElemIds);

    public OptimizationJobManager(IConfiguration configuration)
    {
        _configuredOptimCcxPath = string.IsNullOrWhiteSpace((configuration["MUSTELEM_WEB_CCX_OPTIM"] ?? configuration["MUSTELEM_WEB_CCX_OPTIM"]))
            ? null : (configuration["MUSTELEM_WEB_CCX_OPTIM"] ?? configuration["MUSTELEM_WEB_CCX_OPTIM"]);
        _maxThreads = Math.Clamp(ParseInt((configuration["MUSTELEM_WEB_SOLVE_MAX_THREADS"] ?? configuration["PREPOMAX_WEB_SOLVE_MAX_THREADS"]), 4), 1, 16);
        _defaultTimeoutSeconds = Math.Clamp(ParseInt((configuration["MUSTELEM_WEB_OPTIM_DEFAULT_TIMEOUT"] ?? configuration["PREPOMAX_WEB_OPTIM_DEFAULT_TIMEOUT"]), 300), 10, 1800);
        _maxTimeoutSeconds = Math.Clamp(ParseInt((configuration["MUSTELEM_WEB_OPTIM_MAX_TIMEOUT"] ?? configuration["PREPOMAX_WEB_OPTIM_MAX_TIMEOUT"]), 1800), _defaultTimeoutSeconds, 7200);
        _maxConcurrentJobs = Math.Clamp(ParseInt((configuration["MUSTELEM_WEB_MAX_OPTIM_JOBS"] ?? configuration["PREPOMAX_WEB_MAX_OPTIM_JOBS"]), 1), 1, 4);
        _concurrencyGate = new SemaphoreSlim(_maxConcurrentJobs, _maxConcurrentJobs);
    }

    private static int ParseInt(string? raw, int fallback) =>
        int.TryParse(raw, CultureInfo.InvariantCulture, out int v) ? v : fallback;

    private (InpScannedDeck Deck, FeMesh? Mesh) GetOrLoadParsedInp(string inpPath, string displayName, bool needMesh)
    {
        string full = Path.GetFullPath(inpPath);
        var info = new FileInfo(full);
        long len = info.Length;
        long mtime = info.LastWriteTimeUtc.Ticks;

        ParsedInpCacheEntry? cached = null;
        lock (_parseCacheLock)
        {
            cached = _parseCache.FirstOrDefault(e =>
                string.Equals(e.FullPath, full, StringComparison.Ordinal) &&
                e.Length == len &&
                e.LastWriteTicks == mtime &&
                string.Equals(e.DisplayName, displayName, StringComparison.Ordinal));
            if (cached != null)
            {
                cached.LastUsedTicks = Stopwatch.GetTimestamp();
                if (!needMesh || cached.BaselineMesh != null)
                    return (cached.Deck, cached.BaselineMesh);
            }
        }

        var deck = cached?.Deck ?? InpOptimizationScanner.Scan(full, displayName);
        FeMesh? mesh = cached?.BaselineMesh;
        if (needMesh && mesh == null)
            mesh = InpOptimizationScanner.LoadBaselineSolidMesh(full);

        lock (_parseCacheLock)
        {
            var existing = _parseCache.FirstOrDefault(e =>
                string.Equals(e.FullPath, full, StringComparison.Ordinal) &&
                e.Length == len &&
                e.LastWriteTicks == mtime &&
                string.Equals(e.DisplayName, displayName, StringComparison.Ordinal));
            if (existing != null)
            {
                if (mesh != null) existing.BaselineMesh = mesh;
                existing.LastUsedTicks = Stopwatch.GetTimestamp();
                return (existing.Deck, existing.BaselineMesh);
            }

            if (_parseCache.Count >= MaxParsedInpCacheEntries)
            {
                int victim = 0;
                for (int i = 1; i < _parseCache.Count; i++)
                    if (_parseCache[i].LastUsedTicks < _parseCache[victim].LastUsedTicks) victim = i;
                _parseCache.RemoveAt(victim);
            }

            _parseCache.Add(new ParsedInpCacheEntry
            {
                FullPath = full,
                Length = len,
                LastWriteTicks = mtime,
                DisplayName = displayName,
                Deck = deck,
                BaselineMesh = mesh,
                LastUsedTicks = Stopwatch.GetTimestamp()
            });
        }
        return (deck, mesh);
    }

    public OptimizationInspectResponse Inspect(Workspace workspace)
    {
        bool solverOk = ProjectSolverAdapters.TryResolveOptimCalculix(_configuredOptimCcxPath, out _, out string? solverErr);
        InpOptimizationSummary? summary = null;
        string? fileName = null;
        bool hasInp = workspace.TryGetVerbatimInpArtifact(out string inpPath, out string inpName);
        if (hasInp)
        {
            fileName = inpName;
            try
            {
                var (deck, _) = GetOrLoadParsedInp(inpPath, inpName, needMesh: false);
                summary = deck.Summary;
            }
            catch (Exception ex)
            {
                throw new WorkspaceException(400, $"Could not scan the uploaded .inp deck: {ex.Message}");
            }
        }

        var jobs = List(workspace.OwnerId, workspace.ProjectId, workspace.JobsDirectory);
        return new OptimizationInspectResponse(
            HasInp: hasInp,
            SourceFileName: fileName,
            Summary: summary,
            OptimSolverAvailable: solverOk,
            OptimSolverError: solverOk ? null : SanitizeError(solverErr),
            SupportedSolvers: ["pardiso", "pastix"],
            MaxThreads: _maxThreads,
            DefaultTimeoutSeconds: _defaultTimeoutSeconds,
            MaxTimeoutSeconds: _maxTimeoutSeconds,
            Jobs: jobs);
    }

    public OptimizationInspectResponse BindActiveProject(Workspace workspace)
    {
        if (workspace.IsReadOnly)
            throw new WorkspaceException(409, "Cannot bind optimization deck from a read-only project.");
        string sourcePath = workspace.RequireProject();
        var project = StaticProjectArchive.Open(sourcePath);
        string inpText;
        try { inpText = StaticModelMetadata.ExportInput(project.Model); }
        catch (Exception ex) { throw new WorkspaceException(400, $"Could not export active model to CalculiX INP: {ex.Message}"); }

        string tempInp = workspace.NewPath(".inp");
        string candidate = workspace.NewPath();
        string fileName = DurableArtifactStore.SanitizeFileName(
            $"{(string.IsNullOrWhiteSpace(workspace.ProjectName) ? "active-model" : workspace.ProjectName)}-r{workspace.Revision}.inp",
            "active-model.inp");
        try
        {
            File.WriteAllText(tempInp, inpText, new UTF8Encoding(false));
            _ = InpOptimizationScanner.Scan(tempInp, fileName);
            File.Copy(sourcePath, candidate, overwrite: true);
            workspace.Commit(candidate, DurableArtifactStore.KindSourceImport, tempInp, fileName);
            return Inspect(workspace);
        }
        catch (Exception ex) when (ex is InvalidDataException or NotSupportedException or ArgumentException)
        {
            throw new WorkspaceException(400, ex.Message);
        }
        finally
        {
            try { if (File.Exists(tempInp)) File.Delete(tempInp); } catch { }
            try { if (File.Exists(candidate)) File.Delete(candidate); } catch { }
        }
    }

    public (int Revision, int Iteration, OptimizationJobPublicView Job) PromoteIterationToModel(
        Workspace workspace, Guid jobId, int? iteration)
    {
        if (workspace.IsReadOnly)
            throw new WorkspaceException(409, "Cannot promote an optimized mesh onto a read-only project.");
        OptimizationJobRecord job;
        lock (_storeLock)
        {
            var list = EnsureProjectLoadedLocked(workspace.ProjectId, workspace.JobsDirectory);
            job = list.SingleOrDefault(j => j.JobId == jobId && j.OwnerId == workspace.OwnerId && j.ProjectId == workspace.ProjectId)
                ?? throw new WorkspaceException(404, "Optimization job not found in this project.");
        }
        if (job.History.Length == 0)
            throw new WorkspaceException(400, "Optimization job has no evaluated iterations yet.");
        int idx = iteration ?? job.BestIterationIndex;
        if (idx < 0 || idx >= job.History.Length)
            throw new WorkspaceException(400, $"Iteration {idx} does not exist.");
        var entry = job.History[idx];
        if (!entry.Ok)
            throw new WorkspaceException(400, $"Iteration {idx} did not converge.");

        string jobDir = JobDirectory(workspace.JobsDirectory, jobId);
        string vecPath = Path.Combine(jobDir, "morph_vectors.json");
        if (!File.Exists(vecPath))
            throw new WorkspaceException(400, "Saved morph vector snapshot is unavailable.");
        var snapshot = JsonSerializer.Deserialize<MorphVectorSnapshot>(File.ReadAllText(vecPath))
            ?? throw new WorkspaceException(500, "Could not load saved morph vectors.");

        double[] deltaVec = entry.DeltaTVec is { Length: > 0 } ? entry.DeltaTVec : [entry.DeltaT];
        var updated = BuildUpdatedCoordinates(snapshot, deltaVec);
        int revBefore = workspace.Revision;

        workspace.RunCompositeEdit((src, dst) =>
        {
            var project = StaticProjectArchive.Open(src);
            var mesh = project.Model.Mesh;
            int updatedCount = 0;
            foreach (var kv in updated)
            {
                if (mesh.Nodes.TryGetValue(kv.Key, out var node))
                {
                    node.X = kv.Value.X;
                    node.Y = kv.Value.Y;
                    node.Z = kv.Value.Z;
                    updatedCount++;
                }
            }
            if (updatedCount == 0)
                throw new InvalidDataException("Optimized node IDs do not match the active workspace model mesh.");
            mesh.RebuildAfterDirectMeshEdit();
            ProjectEdits.SaveNew(dst, project.Model, project.GeometrySource);
        });

        int rev = workspace.Revision;
        string dtLabel = FormatDeltaTag(deltaVec);
        workspace.RecordJournalIfAllowed("optimize", "promote-mesh",
            $"Applied optimized mesh '{job.Name}' iter {idx} (Δt={dtLabel}) to Model revision {rev}",
            revBefore, rev,
            $"# Promoted optimization job {job.JobId} iter {idx} (deltaT={dtLabel}) into Model Tree r{rev}");

        OptimizationJobRecord? updatedJob = null;
        UpdateJob(workspace.ProjectId, workspace.JobsDirectory, jobId, j => updatedJob = j with
        {
            OpenedRevision = rev,
            OpenedIteration = idx
        });
        return (rev, idx, ToPublic(updatedJob ?? job));
    }

    private static MultiSurfaceMorphRequest NormalizeMorphRequest(VertexMorphRequest? single, MultiSurfaceMorphRequest? multi)
    {
        if (multi != null && multi.Regions is { Length: > 0 })
            return multi;
        if (single != null)
        {
            string lbl = !string.IsNullOrWhiteSpace(single.SurfaceName) ? single.SurfaceName.Trim() : "Surface 1";
            return new MultiSurfaceMorphRequest(
                Regions:
                [
                    new MorphRegionSpec(
                        Label: lbl,
                        SurfaceName: single.SurfaceName,
                        Faces: single.Faces,
                        FaceIds: single.FaceIds,
                        MinThickness: single.MinThickness,
                        MaxThickness: single.MaxThickness)
                ],
                Coupled: false,
                TransitionWidth: single.TransitionWidth,
                BufferLayers: single.BufferLayers,
                SmoothNormals: single.SmoothNormals,
                ProtectBoundaries: single.ProtectBoundaries,
                MinScaledJacobian: single.MinScaledJacobian);
        }
        throw new WorkspaceException(400, "Specify at least one morph surface and vertex-morphing settings.");
    }

    private static OptimizationPreviewNodeDelta[] ExtractSurfaceDeltas(FeMesh mesh, VertexMorphField field, int cap)
    {
        var vecMap = field.Vectors.ToDictionary(v => v.NodeId);
        var deltas = new List<OptimizationPreviewNodeDelta>(Math.Min(field.MorphSurfaceNodeIds.Length, cap));
        foreach (int nid in field.MorphSurfaceNodeIds)
        {
            if (deltas.Count >= cap) break;
            if (!mesh.Nodes.TryGetValue(nid, out var node)) continue;
            if (!vecMap.TryGetValue(nid, out var vec)) continue;
            deltas.Add(new OptimizationPreviewNodeDelta(nid, node.X, node.Y, node.Z, vec.Dx, vec.Dy, vec.Dz));
        }
        return deltas.ToArray();
    }

    public OptimizationPreviewResponse PreviewMorph(Workspace workspace, OptimizationPreviewRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var multiReq = NormalizeMorphRequest(request.Morph, request.MultiMorph);

        if (!workspace.TryGetVerbatimInpArtifact(out string inpPath, out string inpName))
            throw new WorkspaceException(400, "Upload a CalculiX .inp file before previewing vertex morphing.");

        try
        {
            var (deck, loadedMesh) = GetOrLoadParsedInp(inpPath, inpName, needMesh: true);
            var mesh = loadedMesh!;
            var multi = VertexMorphOperator.BuildMulti(mesh, deck, multiReq);
            var first = multi.Modes[0].Field;

            int[] morphFaceIds = multi.AllMorphFaces
                .Select(f => f.ElementId * 10 + FeElement.VtkCellIdFromFaceName(Enum.Parse<FeFaceName>(f.Face, true)))
                .Distinct()
                .ToArray();
            int[][] morphFaceNodes = ProjectMeshNodeSelection.FaceNodes(mesh, morphFaceIds);

            int perModeCap = Math.Max(2000, MaxPreviewSurfaceDeltas / Math.Max(1, multi.Modes.Length));
            var modeSummaries = multi.Modes.Select(m => new OptimizationPreviewModeSummary(
                Label: m.Label,
                MorphFaceCount: m.Field.MorphFaces.Length,
                ActiveSurfaceNodeCount: m.Field.ActiveSurfaceNodeIds.Length,
                PinnedBoundaryNodeCount: m.Field.PinnedBoundaryNodeIds.Length,
                SurfaceArea: m.Field.SurfaceArea,
                VolumeRatePerUnitThickness: m.Field.VolumeRatePerUnitThickness,
                SafeMinThickness: m.Field.SafeMinThickness,
                SafeMaxThickness: m.Field.SafeMaxThickness,
                RequestedMinThickness: m.Field.RequestedMinThickness,
                RequestedMaxThickness: m.Field.RequestedMaxThickness,
                SurfaceDeltas: ExtractSurfaceDeltas(mesh, m.Field, perModeCap))).ToArray();

            double previewDt = request.PreviewDeltaT is double requested && double.IsFinite(requested)
                ? Math.Clamp(requested, first.SafeMinThickness, first.SafeMaxThickness)
                : Math.Min(first.RequestedMaxThickness, first.SafeMaxThickness);
            double estAddedVol = first.VolumeRatePerUnitThickness * previewDt;
            int totalMovedNodes = multi.Modes.SelectMany(m => m.Field.Vectors.Select(v => v.NodeId)).Distinct().Count();

            return new OptimizationPreviewResponse(
                MorphFaceCount: multi.AllMorphFaces.Length,
                MorphFaceIds: morphFaceIds,
                MorphFaceNodes: morphFaceNodes,
                ActiveSurfaceNodeCount: multi.AllActiveSurfaceNodeIds.Length,
                ActiveSurfaceNodeIds: multi.AllActiveSurfaceNodeIds,
                PinnedBoundaryNodeCount: multi.AllPinnedBoundaryNodeIds.Length,
                PinnedBoundaryNodeIds: multi.AllPinnedBoundaryNodeIds,
                ProtectedNodeCount: multi.AllProtectedNodeIds.Length,
                ProtectedNodeIds: multi.AllProtectedNodeIds,
                TotalMorphedNodeCount: totalMovedNodes,
                SurfaceArea: multi.TotalSurfaceArea,
                BaselineTouchedVolume: multi.TotalBaselineTouchedVolume,
                VolumeRatePerUnitThickness: multi.Modes.Sum(m => m.Field.VolumeRatePerUnitThickness),
                BaselineMinScaledJacobian: multi.BaselineMinScaledJacobian,
                SafeMaxThickness: first.SafeMaxThickness,
                RequestedMaxThickness: first.RequestedMaxThickness,
                PreviewDeltaT: previewDt,
                EstimatedAddedVolumeAtPreview: estAddedVol,
                PreviewSurfaceDeltas: modeSummaries[0].SurfaceDeltas,
                SafeMinThickness: first.SafeMinThickness,
                RequestedMinThickness: first.RequestedMinThickness,
                Coupled: multi.Coupled,
                Modes: modeSummaries);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidDataException or NotSupportedException)
        {
            throw new WorkspaceException(400, ex.Message);
        }
    }

    public OptimizationJobPublicView[] List(Guid ownerId, Guid projectId, string jobsDirectory)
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

    public OptimizationJobPublicView Get(Guid ownerId, Guid projectId, string jobsDirectory, Guid jobId)
    {
        lock (_storeLock)
        {
            var list = EnsureProjectLoadedLocked(projectId, jobsDirectory);
            var job = list.SingleOrDefault(j => j.JobId == jobId && j.OwnerId == ownerId && j.ProjectId == projectId)
                ?? throw new WorkspaceException(404, "Optimization job not found in this project.");
            return ToPublic(job);
        }
    }

    public OptimizationJobPublicView Start(Workspace workspace, OptimizationJobStartRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (workspace.IsReadOnly)
            throw new WorkspaceException(409, "Cannot start an optimization job on a read-only project.");
        var multiReq = NormalizeMorphRequest(request.Morph, request.MultiMorph);
        if (request.Criteria is not { Length: > 0 })
            throw new WorkspaceException(400, "Enable at least one optimization criterion.");

        string solver = string.IsNullOrWhiteSpace(request.Solver)
            ? "pardiso"
            : request.Solver.Trim().ToLowerInvariant();
        if (solver is not ("pardiso" or "pastix"))
            throw new WorkspaceException(400, "Solver must be 'pardiso' or 'pastix'.");

        int threads = request.Threads ?? Math.Min(2, _maxThreads);
        if (threads < 1 || threads > _maxThreads)
            throw new WorkspaceException(400, $"CPU threads must be between 1 and {_maxThreads}.");

        int timeoutSeconds = request.TimeoutSeconds ?? _defaultTimeoutSeconds;
        if (timeoutSeconds < 10 || timeoutSeconds > _maxTimeoutSeconds)
            throw new WorkspaceException(400, $"Timeout must be between 10 and {_maxTimeoutSeconds} seconds.");

        double thicknessTol = request.ThicknessTolerance ?? 1e-3;
        if (!double.IsFinite(thicknessTol) || thicknessTol <= 0)
            throw new WorkspaceException(400, "Thickness tolerance must be positive.");

        if (!ProjectSolverAdapters.TryResolveOptimCalculix(_configuredOptimCcxPath, out string? solverExe, out _))
            throw new WorkspaceException(400, "Optimization-enabled CalculiX solver is not available on this server.");

        if (!workspace.TryGetVerbatimInpArtifact(out string sourceInpPath, out string sourceFileName))
            throw new WorkspaceException(400, "Upload a CalculiX .inp file before starting optimization.");

        InpScannedDeck deck;
        FeMesh baselineMesh;
        MultiSurfaceMorphField multiField;
        ResolvedScopeSnapshot scopes;
        try
        {
            var (loadedDeck, loadedMesh) = GetOrLoadParsedInp(sourceInpPath, sourceFileName, needMesh: true);
            deck = loadedDeck;
            if (!deck.Summary.IsSupportedSingleStep)
                throw new WorkspaceException(400, deck.Summary.UnsupportedReason ?? "This .inp deck is not supported for v1 single-step optimization.");

            baselineMesh = loadedMesh!;
            multiField = VertexMorphOperator.BuildMulti(baselineMesh, deck, multiReq);
            scopes = ResolveCriteriaScopes(request.Criteria, deck, baselineMesh, multiField);
        }
        catch (WorkspaceException) { throw; }
        catch (Exception ex) when (ex is ArgumentException or InvalidDataException or NotSupportedException)
        {
            throw new WorkspaceException(400, ex.Message);
        }

        int modeCount = multiField.Modes.Length;
        int maxEvaluations = request.MaxEvaluations ?? (modeCount == 1 ? 10 : 24);
        if (maxEvaluations is < 1 or > 60)
            throw new WorkspaceException(400, "Max evaluations must be between 1 and 60.");

        string[] modeLabels = multiField.Modes.Select(m => m.Label).ToArray();
        double[] safeMinVec = multiField.Modes.Select(m => Math.Max(m.Field.RequestedMinThickness, m.Field.SafeMinThickness)).ToArray();
        double[] safeMaxVec = multiField.Modes.Select(m => Math.Min(m.Field.RequestedMaxThickness, m.Field.SafeMaxThickness)).ToArray();
        if (!safeMinVec.Zip(safeMaxVec, (lo, hi) => hi - lo > 1e-9).Any(ok => ok))
            throw new WorkspaceException(400, "Computed safe thickness range [Δt_min, Δt_max] is zero; reduce transition curvature, increase buffer layers, or check baseline mesh quality.");

        if (Interlocked.Increment(ref _queuedCount) > MaxQueuedJobs + _maxConcurrentJobs)
        {
            Interlocked.Decrement(ref _queuedCount);
            throw new WorkspaceException(429, "Too many optimization jobs are currently queued or running.");
        }

        Guid jobId = Guid.NewGuid();
        string jobDir = JobDirectory(workspace.JobsDirectory, jobId);
        Directory.CreateDirectory(jobDir);

        string modelInpPath = Path.Combine(jobDir, "model.inp");
        File.Copy(sourceInpPath, modelInpPath, overwrite: true);

        // Save baseline coordinates + multi-mode morph unit vectors for lossless export and full-history verification
        var baselineCoords = new Dictionary<int, double[]>();
        foreach (var mode in multiField.Modes)
        {
            foreach (var v in mode.Field.Vectors)
            {
                if (baselineCoords.ContainsKey(v.NodeId)) continue;
                if (!baselineMesh.Nodes.TryGetValue(v.NodeId, out var n)) continue;
                baselineCoords[v.NodeId] = [n.X, n.Y, n.Z];
            }
        }
        var modeSnapshots = multiField.Modes
            .Select(m => new MorphModeVectorSnapshot(m.Label, m.Field.Vectors))
            .ToArray();
        File.WriteAllText(
            Path.Combine(jobDir, "morph_vectors.json"),
            JsonSerializer.Serialize(new MorphVectorSnapshot(BaselineCoords: baselineCoords, Modes: modeSnapshots), JsonOptions),
            new UTF8Encoding(false));
        File.WriteAllText(
            Path.Combine(jobDir, "criteria_scopes.json"),
            JsonSerializer.Serialize(scopes, JsonOptions),
            new UTF8Encoding(false));

        string morphConfigPath = Path.Combine(jobDir, "morph_config.txt");
        WriteMorphConfig(
            morphConfigPath,
            solver,
            request.ReuseFactor,
            scopes.StressElemIds,
            scopes.DispNodeIds,
            scopes.EnerElemIds,
            multiField.Modes);

        var first = multiField.Modes[0].Field;
        string jobName = SanitizeJobName(request.Name, Path.GetFileNameWithoutExtension(sourceFileName), solver);
        var record = new OptimizationJobRecord(
            JobId: jobId,
            OwnerId: workspace.OwnerId,
            ProjectId: workspace.ProjectId,
            Name: jobName,
            SourceFileName: sourceFileName,
            InputSha256: deck.Summary.Sha256,
            Solver: solver,
            ReuseFactor: request.ReuseFactor,
            SymmetricFriction: request.SymmetricFriction,
            HasNlgeom: deck.Summary.HasNlgeom,
            HasContact: deck.Summary.HasContact,
            HasFriction: deck.Summary.HasFriction,
            HasBeams: deck.Summary.HasBeams,
            Threads: threads,
            TimeoutSeconds: timeoutSeconds,
            RequestedMaxThickness: first.RequestedMaxThickness,
            SafeMaxThickness: first.SafeMaxThickness,
            SurfaceArea: multiField.TotalSurfaceArea,
            MorphFaceCount: multiField.AllMorphFaces.Length,
            MorphedNodeCount: baselineCoords.Count,
            Criteria: request.Criteria,
            Status: "Queued",
            CreatedUtc: DateTimeOffset.UtcNow,
            StartedUtc: null,
            FinishedUtc: null,
            ElapsedSeconds: 0,
            Feasible: false,
            AlreadySatisfiedAtBaseline: false,
            OptimalDeltaT: 0,
            BestIterationIndex: 0,
            StatusReason: null,
            History: [],
            VerificationStatus: null,
            VerificationError: null,
            Verification: null,
            OpenedRevision: null,
            OpenedIteration: null,
            Error: null,
            LogTail: "Queued for CalculiX vertex-morphing optimization...\n",
            RequestedMinThickness: first.RequestedMinThickness,
            SafeMinThickness: first.SafeMinThickness,
            Coupled: multiField.Coupled,
            ModeLabels: modeLabels,
            OptimalDeltaTVec: new double[modeCount],
            SafeMinThicknesses: safeMinVec,
            SafeMaxThicknesses: safeMaxVec);

        var run = new ActiveRun();
        _activeRuns[jobId] = run;

        lock (_storeLock)
        {
            var list = EnsureProjectLoadedLocked(workspace.ProjectId, workspace.JobsDirectory);
            list.Add(record);
            PruneOldJobsLocked(list, workspace.JobsDirectory);
            PersistLocked(workspace.ProjectId, workspace.JobsDirectory, list);
        }

        _ = Task.Run(() => ExecuteOptimizationJobAsync(
            record,
            workspace.JobsDirectory,
            jobDir,
            solverExe!,
            morphConfigPath,
            modeLabels,
            safeMinVec,
            safeMaxVec,
            thicknessTol,
            maxEvaluations,
            run));

        return ToPublic(record);
    }

    public OptimizationJobPublicView Cancel(Guid ownerId, Guid projectId, string jobsDirectory, Guid jobId)
    {
        OptimizationJobRecord existing;
        lock (_storeLock)
        {
            var list = EnsureProjectLoadedLocked(projectId, jobsDirectory);
            existing = list.SingleOrDefault(j => j.JobId == jobId && j.OwnerId == ownerId && j.ProjectId == projectId)
                ?? throw new WorkspaceException(404, "Optimization job not found in this project.");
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
            UpdateJob(projectId, jobsDirectory, jobId, j => j with
            {
                Status = "Cancelled",
                FinishedUtc = DateTimeOffset.UtcNow,
                Error = "Cancelled by user."
            });
        }

        return Get(ownerId, projectId, jobsDirectory, jobId);
    }

    public OptimizationJobPublicView StartVerification(Workspace workspace, Guid jobId)
    {
        if (workspace.IsReadOnly)
            throw new WorkspaceException(409, "Cannot verify an optimization job on a read-only project.");

        OptimizationJobRecord job;
        lock (_storeLock)
        {
            var list = EnsureProjectLoadedLocked(workspace.ProjectId, workspace.JobsDirectory);
            job = list.SingleOrDefault(j => j.JobId == jobId && j.OwnerId == workspace.OwnerId && j.ProjectId == workspace.ProjectId)
                ?? throw new WorkspaceException(404, "Optimization job not found in this project.");
        }

        if (job.Status != "Succeeded" || job.History.Length == 0)
            throw new WorkspaceException(400, "Only completed optimization jobs can be verified.");
        if (job.VerificationStatus == "Running")
            return ToPublic(job);
        if (!ProjectSolverAdapters.TryResolveOptimCalculix(_configuredOptimCcxPath, out string? solverExe, out _))
            throw new WorkspaceException(400, "Optimization-enabled CalculiX solver is not available on this server.");

        string jobDir = JobDirectory(workspace.JobsDirectory, jobId);
        string sourceInp = Path.Combine(jobDir, "model.inp");
        string vecPath = Path.Combine(jobDir, "morph_vectors.json");
        string scopePath = Path.Combine(jobDir, "criteria_scopes.json");
        if (!File.Exists(sourceInp) || !File.Exists(vecPath) || !File.Exists(scopePath))
            throw new WorkspaceException(400, "Saved optimization files are no longer available for verification.");

        UpdateJob(workspace.ProjectId, workspace.JobsDirectory, jobId, j => j with
        {
            VerificationStatus = "Running",
            VerificationError = null
        });

        _ = Task.Run(() => ExecuteVerificationAsync(job, workspace.JobsDirectory, jobDir, solverExe!));
        return Get(workspace.OwnerId, workspace.ProjectId, workspace.JobsDirectory, jobId);
    }

    public (int Revision, OptimizationJobPublicView Job) OpenIterationFrd(Workspace workspace, Guid jobId, int iteration)
    {
        if (workspace.IsReadOnly)
            throw new WorkspaceException(409, "Cannot open optimization results on a read-only project.");

        OptimizationJobRecord job;
        lock (_storeLock)
        {
            var list = EnsureProjectLoadedLocked(workspace.ProjectId, workspace.JobsDirectory);
            job = list.SingleOrDefault(j => j.JobId == jobId && j.OwnerId == workspace.OwnerId && j.ProjectId == workspace.ProjectId)
                ?? throw new WorkspaceException(404, "Optimization job not found in this project.");
        }

        if (iteration < 0 || iteration >= job.History.Length)
            throw new WorkspaceException(400, $"Iteration {iteration} does not exist for this optimization job.");
        var entry = job.History[iteration];
        if (!entry.Ok)
            throw new WorkspaceException(400, $"Iteration {iteration} did not converge and has no FRD results.");

        string jobDir = JobDirectory(workspace.JobsDirectory, jobId);
        if (iteration > 0 && string.IsNullOrWhiteSpace(entry.FrdFileName))
            throw new WorkspaceException(400, $"Iteration {iteration} was a sensitivity probe and did not write an FRD snapshot.");
        string frdFile = !string.IsNullOrWhiteSpace(entry.FrdFileName)
            ? Path.GetFileName(entry.FrdFileName)
            : "model.frd";
        string frdPath = Path.Combine(jobDir, frdFile);
        if (!File.Exists(frdPath) || new FileInfo(frdPath).Length == 0)
            throw new WorkspaceException(400, $"The FRD result file for iteration {iteration} is unavailable.");

        string candidate = workspace.NewPath();
        try
        {
            string dtTag = FormatDeltaTag(entry.DeltaTVec ?? [entry.DeltaT]);
            string label = $"{job.Name}_it{iteration}_dt{dtTag}";
            ProjectExternalResults.OpenStandaloneFrdCopy(candidate, frdPath, modelName: label);
            string safeFrdName = DurableArtifactStore.SanitizeFileName($"{label}.frd", $"iter_{iteration}.frd");
            workspace.Commit(candidate, DurableArtifactStore.KindResultFrd, frdPath, safeFrdName);
            int rev = workspace.Revision;
            UpdateJob(workspace.ProjectId, workspace.JobsDirectory, jobId, j => j with
            {
                OpenedRevision = rev,
                OpenedIteration = iteration
            });
            return (rev, Get(workspace.OwnerId, workspace.ProjectId, workspace.JobsDirectory, jobId));
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException or NotSupportedException)
        {
            throw new WorkspaceException(400, $"Could not load iteration {iteration} FRD into viewport: {ex.Message}");
        }
        finally
        {
            if (candidate != workspace.ProjectPath && File.Exists(candidate)) File.Delete(candidate);
        }
    }

    private static string FormatDeltaTag(double[] vec)
    {
        if (vec.Length == 0) return "0";
        return string.Join("_", vec.Take(4).Select(v =>
            v.ToString("0.###", CultureInfo.InvariantCulture)
                .Replace('-', 'm')
                .Replace('.', 'p')));
    }

    private static Dictionary<int, (double X, double Y, double Z)> BuildUpdatedCoordinates(
        MorphVectorSnapshot snapshot,
        double[] deltaTVec)
    {
        if (snapshot.Modes is { Length: > 0 } && snapshot.BaselineCoords != null)
        {
            var updated = new Dictionary<int, (double X, double Y, double Z)>(snapshot.BaselineCoords.Count);
            foreach (var (nid, xyz) in snapshot.BaselineCoords)
            {
                if (xyz.Length >= 3)
                    updated[nid] = (xyz[0], xyz[1], xyz[2]);
            }
            int count = Math.Min(snapshot.Modes.Length, deltaTVec.Length);
            for (int j = 0; j < count; j++)
            {
                double dt = deltaTVec[j];
                if (Math.Abs(dt) <= 1e-18) continue;
                foreach (var v in snapshot.Modes[j].Vectors)
                {
                    if (!updated.TryGetValue(v.NodeId, out var c)) continue;
                    updated[v.NodeId] = (c.X + dt * v.Dx, c.Y + dt * v.Dy, c.Z + dt * v.Dz);
                }
            }
            return updated;
        }

        var legacy = new Dictionary<int, (double X, double Y, double Z)>(snapshot.Nodes?.Length ?? 0);
        double dt0 = deltaTVec.Length > 0 ? deltaTVec[0] : 0.0;
        if (snapshot.Nodes != null)
        {
            foreach (var n in snapshot.Nodes)
                legacy[n.NodeId] = (n.X0 + dt0 * n.Dx, n.Y0 + dt0 * n.Dy, n.Z0 + dt0 * n.Dz);
        }
        return legacy;
    }

    public (string TempFilePath, string FileName) ExportPatchedInpToTempFile(
        Guid ownerId, Guid projectId, string jobsDirectory, Guid jobId, int? iteration)
    {
        OptimizationJobRecord job;
        lock (_storeLock)
        {
            var list = EnsureProjectLoadedLocked(projectId, jobsDirectory);
            job = list.SingleOrDefault(j => j.JobId == jobId && j.OwnerId == ownerId && j.ProjectId == projectId)
                ?? throw new WorkspaceException(404, "Optimization job not found in this project.");
        }

        if (job.History.Length == 0)
            throw new WorkspaceException(400, "Optimization job has no evaluated iterations yet.");

        int idx = iteration ?? job.BestIterationIndex;
        if (idx < 0 || idx >= job.History.Length)
            throw new WorkspaceException(400, $"Iteration {idx} does not exist.");
        var entry = job.History[idx];
        if (!entry.Ok)
            throw new WorkspaceException(400, $"Iteration {idx} did not converge.");

        string jobDir = JobDirectory(jobsDirectory, jobId);
        string sourceInp = Path.Combine(jobDir, "model.inp");
        string vecPath = Path.Combine(jobDir, "morph_vectors.json");
        if (!File.Exists(sourceInp) || !File.Exists(vecPath))
            throw new WorkspaceException(400, "Saved optimization files are no longer available.");

        var snapshot = JsonSerializer.Deserialize<MorphVectorSnapshot>(File.ReadAllText(vecPath))
            ?? throw new WorkspaceException(500, "Could not load saved morph vectors.");

        double[] deltaVec = entry.DeltaTVec is { Length: > 0 } ? entry.DeltaTVec : [entry.DeltaT];
        var updated = BuildUpdatedCoordinates(snapshot, deltaVec);

        string tempOut = Path.Combine(jobDir, $".export-{Guid.NewGuid():N}.inp");
        try
        {
            InpOptimizationScanner.PatchNodeCoordinates(sourceInp, tempOut, updated);
            string stem = Path.GetFileNameWithoutExtension(job.SourceFileName);
            string dtLabel = FormatDeltaTag(deltaVec);
            string fileName = DurableArtifactStore.SanitizeFileName($"{stem}_opt_dt{dtLabel}.inp", "optimized.inp");
            return (tempOut, fileName);
        }
        catch
        {
            if (File.Exists(tempOut)) File.Delete(tempOut);
            throw;
        }
    }

    public (byte[] Bytes, string FileName) ExportPatchedInp(
        Guid ownerId, Guid projectId, string jobsDirectory, Guid jobId, int? iteration)
    {
        var (tempOut, fileName) = ExportPatchedInpToTempFile(ownerId, projectId, jobsDirectory, jobId, iteration);
        try { return (File.ReadAllBytes(tempOut), fileName); }
        finally { if (File.Exists(tempOut)) File.Delete(tempOut); }
    }

    private async Task ExecuteOptimizationJobAsync(
        OptimizationJobRecord initial,
        string jobsDirectory,
        string jobDir,
        string solverExe,
        string morphConfigPath,
        string[] modeLabels,
        double[] safeMinVec,
        double[] safeMaxVec,
        double thicknessTol,
        int maxEvaluations,
        ActiveRun run)
    {
        bool acquiredGate = false;
        var watch = new Stopwatch();
        var logBuffer = new StringBuilder();
        object logSync = new();
        string logFilePath = Path.Combine(jobDir, "optim.log");

        void AppendLog(string line)
        {
            string clean = SanitizePathLeaks(line, jobsDirectory, jobDir, solverExe);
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
            string boundsSummary = string.Join(", ", modeLabels.Select((lbl, i) =>
                string.Create(CultureInfo.InvariantCulture, $"{lbl}:[{safeMinVec[i]:0.###},{safeMaxVec[i]:0.###}]")));
            AppendLog($"Starting vertex-morphing optimization (solver={initial.Solver}, reuse={(initial.ReuseFactor ? "FGMRES" : "low-RAM")}, symFric={(initial.SymmetricFriction ? 1 : 0)}, threads={initial.Threads}, modes={modeLabels.Length}, bounds={boundsSummary})...");
            UpdateJob(initial.ProjectId, jobsDirectory, initial.JobId, j => j with
            {
                Status = "Running",
                StartedUtc = startedUtc,
                LogTail = SnapshotLog()
            });

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(run.Cts.Token);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(initial.TimeoutSeconds));

            using var process = CreateOptimProcess(
                solverExe, jobDir, "model", morphConfigPath,
                initial.Solver, initial.ReuseFactor, initial.SymmetricFriction, initial.Threads);

            lock (run.Sync)
            {
                if (run.UserCancelled)
                {
                    MarkCancelled();
                    return;
                }
                run.Process = process;
            }

            process.Start();

            // Drain stderr continuously to prevent pipe deadlock
            var stderrTask = Task.Run(async () =>
            {
                try
                {
                    string? errLine;
                    while ((errLine = await process.StandardError.ReadLineAsync(timeoutCts.Token)) != null)
                        AppendLog("[stderr] " + errLine);
                }
                catch { }
            });

            // 1. Wait for baseline event
            var liveHistory = new List<MorphEvalMetrics>();
            var baseline = await ReadNextMorphEventAsync(process.StandardOutput, AppendLog, timeoutCts.Token, "baseline");
            if (baseline == null || !baseline.Ok)
            {
                string reason = baseline?.ErrorMessage ?? "Baseline simulation failed to converge or terminated unexpectedly.";
                await TryGracefulShutdownAsync(process);
                MarkFailed(reason);
                return;
            }
            if (baseline.DeltaTVec is not { Length: > 0 })
                baseline = baseline with { DeltaTVec = new double[modeLabels.Length] };

            liveHistory.Add(baseline);
            UpdateJob(initial.ProjectId, jobsDirectory, initial.JobId, j => j with
            {
                ElapsedSeconds = Math.Round(watch.Elapsed.TotalSeconds, 2),
                History = liveHistory.ToArray(),
                LogTail = SnapshotLog()
            });

            // 2. Drive 1D safeguarded secant/bisection (m=1) or multi-surface Trust-Region SLP (m>=2)
            MultiSurfaceOptimizationResult optResult;
            try
            {
                optResult = MultiSurfaceMorphOptimizer.Optimize(
                    initial.Criteria,
                    baseline,
                    modeLabels,
                    safeMinVec,
                    safeMaxVec,
                    evaluate: (deltaTVec, iterIdx, writeFrd) =>
                    {
                        timeoutCts.Token.ThrowIfCancellationRequested();
                        string stemSuffix = writeFrd ? $" iter_{iterIdx}" : "";
                        string cmd;
                        if (deltaTVec.Length == 1)
                        {
                            cmd = string.Create(CultureInfo.InvariantCulture, $"EVAL {deltaTVec[0]:G17}{stemSuffix}\n");
                        }
                        else
                        {
                            string vals = string.Join(" ", deltaTVec.Select(v => v.ToString("G17", CultureInfo.InvariantCulture)));
                            cmd = $"EVALV {deltaTVec.Length} {vals}{stemSuffix}\n";
                        }
                        AppendLog($">>> {cmd.Trim()}");
                        process.StandardInput.Write(cmd);
                        process.StandardInput.Flush();

                        var ev = ReadNextMorphEventAsync(process.StandardOutput, AppendLog, timeoutCts.Token, "eval")
                            .GetAwaiter().GetResult();
                        if (ev == null)
                            throw new InvalidOperationException("CalculiX solver terminated unexpectedly during continuation.");
                        if (ev.DeltaTVec is not { Length: > 0 })
                            ev = ev with { DeltaTVec = deltaTVec.ToArray() };

                        liveHistory.Add(ev);
                        UpdateJob(initial.ProjectId, jobsDirectory, initial.JobId, j => j with
                        {
                            ElapsedSeconds = Math.Round(watch.Elapsed.TotalSeconds, 2),
                            History = liveHistory.ToArray(),
                            LogTail = SnapshotLog()
                        });
                        return ev;
                    },
                    thicknessTol: thicknessTol,
                    marginTol: 5e-3,
                    maxEvaluations: maxEvaluations);
            }
            finally
            {
                await TryGracefulShutdownAsync(process);
                try { await stderrTask.WaitAsync(TimeSpan.FromSeconds(2)); } catch { }
            }

            watch.Stop();
            AppendLog($"Optimization finished: {optResult.StatusReason}");
            double optimalScalar = optResult.OptimalDeltaTVec.Length > 0 ? optResult.OptimalDeltaTVec[0] : 0.0;
            UpdateJob(initial.ProjectId, jobsDirectory, initial.JobId, j => j with
            {
                Status = "Succeeded",
                FinishedUtc = DateTimeOffset.UtcNow,
                ElapsedSeconds = Math.Round(watch.Elapsed.TotalSeconds, 2),
                Feasible = optResult.Feasible,
                AlreadySatisfiedAtBaseline = optResult.AlreadySatisfiedAtBaseline,
                OptimalDeltaT = optimalScalar,
                OptimalDeltaTVec = optResult.OptimalDeltaTVec,
                BestIterationIndex = optResult.BestIterationIndex,
                StatusReason = optResult.StatusReason,
                History = optResult.History,
                Error = null,
                LogTail = SnapshotLog()
            });
        }
        catch (OperationCanceledException)
        {
            watch.Stop();
            lock (run.Sync) { TryKillProcess(run.Process); }
            if (run.UserCancelled)
                MarkCancelled();
            else
                MarkTimedOut();
        }
        catch (Exception ex)
        {
            watch.Stop();
            lock (run.Sync) { TryKillProcess(run.Process); }
            AppendLog($"Optimization failed: {ex.Message}");
            MarkFailed(SanitizeError(ex.Message));
        }
        finally
        {
            if (acquiredGate) _concurrencyGate.Release();
            Interlocked.Decrement(ref _queuedCount);
            _activeRuns.TryRemove(initial.JobId, out _);
            try { run.Cts.Dispose(); } catch { }
        }

        void MarkCancelled()
        {
            AppendLog("Optimization cancelled by user.");
            UpdateJob(initial.ProjectId, jobsDirectory, initial.JobId, j => j with
            {
                Status = "Cancelled",
                FinishedUtc = DateTimeOffset.UtcNow,
                ElapsedSeconds = Math.Round(watch.Elapsed.TotalSeconds, 2),
                Error = "Cancelled by user.",
                LogTail = SnapshotLog()
            });
        }

        void MarkTimedOut()
        {
            AppendLog($"Optimization exceeded timeout ({initial.TimeoutSeconds}s).");
            UpdateJob(initial.ProjectId, jobsDirectory, initial.JobId, j => j with
            {
                Status = "Failed",
                FinishedUtc = DateTimeOffset.UtcNow,
                ElapsedSeconds = Math.Round(watch.Elapsed.TotalSeconds, 2),
                Error = $"Optimization exceeded the {initial.TimeoutSeconds}s timeout.",
                LogTail = SnapshotLog()
            });
        }

        void MarkFailed(string error)
        {
            UpdateJob(initial.ProjectId, jobsDirectory, initial.JobId, j => j with
            {
                Status = "Failed",
                FinishedUtc = DateTimeOffset.UtcNow,
                ElapsedSeconds = Math.Round(watch.Elapsed.TotalSeconds, 2),
                Error = error,
                LogTail = SnapshotLog()
            });
        }
    }

    private async Task ExecuteVerificationAsync(
        OptimizationJobRecord job,
        string jobsDirectory,
        string jobDir,
        string solverExe)
    {
        bool acquired = false;
        try
        {
            await _concurrencyGate.WaitAsync();
            acquired = true;

            string verifyDir = Path.Combine(jobDir, "verify");
            if (Directory.Exists(verifyDir)) Directory.Delete(verifyDir, recursive: true);
            Directory.CreateDirectory(verifyDir);

            string sourceInp = Path.Combine(jobDir, "model.inp");
            var snapshot = JsonSerializer.Deserialize<MorphVectorSnapshot>(File.ReadAllText(Path.Combine(jobDir, "morph_vectors.json")))!;
            var scopes = JsonSerializer.Deserialize<ResolvedScopeSnapshot>(File.ReadAllText(Path.Combine(jobDir, "criteria_scopes.json")))!;

            int bestIdx = Math.Clamp(job.BestIterationIndex, 0, job.History.Length - 1);
            var contEval = job.History[bestIdx];
            double[] deltaVec = contEval.DeltaTVec is { Length: > 0 } ? contEval.DeltaTVec : [contEval.DeltaT];
            double dt = deltaVec[0];

            var updated = BuildUpdatedCoordinates(snapshot, deltaVec);

            string verifyInp = Path.Combine(verifyDir, "verify.inp");
            InpOptimizationScanner.PatchNodeCoordinates(sourceInp, verifyInp, updated);

            string verifyCfg = Path.Combine(verifyDir, "morph_config.txt");
            WriteMorphConfig(
                verifyCfg,
                job.Solver,
                reuseFactor: false,
                scopes.StressElemIds,
                scopes.DispNodeIds,
                scopes.EnerElemIds,
                []);

            using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(job.TimeoutSeconds));
            using var process = CreateOptimProcess(
                solverExe, verifyDir, "verify", verifyCfg,
                job.Solver, reuseFactor: false, job.SymmetricFriction, job.Threads);

            process.Start();
            var stderrTask = process.StandardError.ReadToEndAsync(timeoutCts.Token);

            var fresh = await ReadNextMorphEventAsync(process.StandardOutput, _ => { }, timeoutCts.Token, "baseline");
            await TryGracefulShutdownAsync(process);
            try { await stderrTask.WaitAsync(TimeSpan.FromSeconds(2)); } catch { }

            if (fresh == null || !fresh.Ok)
            {
                UpdateJob(job.ProjectId, jobsDirectory, job.JobId, j => j with
                {
                    VerificationStatus = "Failed",
                    VerificationError = fresh?.ErrorMessage ?? "Fresh full-history verification solve failed to converge."
                });
                return;
            }

            static double RelDiffPct(double a, double b)
            {
                double denom = Math.Max(Math.Abs(b), 1e-12);
                return Math.Round(100.0 * Math.Abs(a - b) / denom, 4);
            }

            var summary = new OptimizationVerificationSummary(
                DeltaT: dt,
                Solver: job.Solver,
                ContinuationMaxVmIp: contEval.MaxVmIp,
                FreshMaxVmIp: fresh.MaxVmIp,
                VmIpDiffPct: RelDiffPct(contEval.MaxVmIp, fresh.MaxVmIp),
                ContinuationMaxVmNodal: contEval.MaxVmNodal,
                FreshMaxVmNodal: fresh.MaxVmNodal,
                VmNodalDiffPct: RelDiffPct(contEval.MaxVmNodal, fresh.MaxVmNodal),
                ContinuationMaxUMag: contEval.MaxUMag,
                FreshMaxUMag: fresh.MaxUMag,
                UMagDiffPct: RelDiffPct(contEval.MaxUMag, fresh.MaxUMag),
                ContinuationStrainEnergy: contEval.StrainEnergy,
                FreshStrainEnergy: fresh.StrainEnergy,
                StrainEnergyDiffPct: RelDiffPct(contEval.StrainEnergy, fresh.StrainEnergy),
                ContinuationWallSeconds: contEval.WallSeconds,
                FreshWallSeconds: fresh.WallSeconds,
                ContinuationIncrements: contEval.Increments,
                FreshIncrements: fresh.Increments,
                ContinuationFactorizations: contEval.Factorizations,
                FreshFactorizations: fresh.Factorizations,
                DeltaTVec: deltaVec);

            UpdateJob(job.ProjectId, jobsDirectory, job.JobId, j => j with
            {
                VerificationStatus = "Succeeded",
                VerificationError = null,
                Verification = summary
            });
        }
        catch (Exception ex)
        {
            UpdateJob(job.ProjectId, jobsDirectory, job.JobId, j => j with
            {
                VerificationStatus = "Failed",
                VerificationError = SanitizeError(ex.Message)
            });
        }
        finally
        {
            if (acquired) _concurrencyGate.Release();
        }
    }

    private static Process CreateOptimProcess(
        string solverExe,
        string workDir,
        string jobStem,
        string morphConfigPath,
        string solver,
        bool reuseFactor,
        bool symmetricFriction,
        int threads)
    {
        var proc = new Process
        {
            StartInfo = new ProcessStartInfo(solverExe)
            {
                WorkingDirectory = workDir,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            }
        };
        proc.StartInfo.ArgumentList.Add("-i");
        proc.StartInfo.ArgumentList.Add(jobStem);
        proc.StartInfo.Environment["CCX_MORPH_CONFIG"] = morphConfigPath;
        proc.StartInfo.Environment["CCX_MORPH_SOLVER"] = solver;
        proc.StartInfo.Environment["CCX_MORPH_REUSE_FACTOR"] = reuseFactor ? "1" : "0";
        proc.StartInfo.Environment["CCX_SYMMETRIC_FRICTION"] = symmetricFriction ? "1" : "0";
        proc.StartInfo.Environment["CCX_NPROC_STIFFNESS"] = "1";
        proc.StartInfo.Environment["CCX_FREE_AU_IN_SOLVER"] = reuseFactor ? "0" : "1";
        proc.StartInfo.Environment["OMP_NUM_THREADS"] = threads.ToString(CultureInfo.InvariantCulture);
        proc.StartInfo.Environment["MKL_NUM_THREADS"] = threads.ToString(CultureInfo.InvariantCulture);
        return proc;
    }

    private static async Task<MorphEvalMetrics?> ReadNextMorphEventAsync(
        StreamReader stdout,
        Action<string> appendLog,
        CancellationToken token,
        string expectedEvent)
    {
        const string prefix = "@@MORPH@@ ";
        while (true)
        {
            string? line = await stdout.ReadLineAsync(token);
            if (line == null) return null;
            appendLog(line);
            if (!line.StartsWith(prefix, StringComparison.Ordinal)) continue;

            string json = line[prefix.Length..].Trim();
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            string evName = root.TryGetProperty("event", out var evProp) ? evProp.GetString() ?? "" : "";
            if (!string.Equals(evName, expectedEvent, StringComparison.OrdinalIgnoreCase) &&
                !(expectedEvent == "eval" && evName == "baseline"))
            {
                // Still return any ok:false error line immediately
                if (!root.TryGetProperty("ok", out var okCheck) || okCheck.GetBoolean())
                    continue;
            }

            bool ok = root.TryGetProperty("ok", out var okProp) && okProp.GetBoolean();
            double GetD(string k) => root.TryGetProperty(k, out var p) && p.TryGetDouble(out double d) ? d : 0.0;
            int GetI(string k) => root.TryGetProperty(k, out var p) && p.TryGetInt32(out int v) ? v : 0;
            string? GetS(string k) => root.TryGetProperty(k, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
            double[]? deltaTVec = null;
            if (root.TryGetProperty("delta_t_vec", out var vecProp) && vecProp.ValueKind == JsonValueKind.Array)
            {
                var arr = new List<double>(vecProp.GetArrayLength());
                foreach (var el in vecProp.EnumerateArray())
                    arr.Add(el.TryGetDouble(out double dv) ? dv : 0.0);
                if (arr.Count > 0) deltaTVec = arr.ToArray();
            }

            return new MorphEvalMetrics(
                Ok: ok,
                DeltaT: GetD("delta_t"),
                MaxVmIp: GetD("max_vm_ip"),
                MaxVmIpElem: GetI("max_vm_ip_elem"),
                MaxVmNodal: GetD("max_vm_nodal"),
                MaxVmNodalNode: GetI("max_vm_nodal_node"),
                MaxUMag: GetD("max_u_mag"),
                MaxUNode: GetI("max_u_node"),
                MaxUx: GetD("max_ux"),
                MaxUy: GetD("max_uy"),
                MaxUz: GetD("max_uz"),
                StrainEnergy: GetD("strain_energy"),
                MorphVolume: GetD("morph_volume"),
                VolumeDelta: GetD("volume_delta"),
                MinXsj: GetD("min_xsj"),
                WallSeconds: GetD("wall_seconds"),
                NewtonIters: GetI("newton_iters"),
                Increments: GetI("increments"),
                Solves: GetI("solves"),
                Factorizations: GetI("factorizations"),
                SymReuses: GetI("sym_reuses"),
                FgmresHits: GetI("fgmres_hits"),
                FgmresIters: GetI("fgmres_iters"),
                FrdFileName: GetS("frd"),
                ErrorCode: GetS("error"),
                ErrorMessage: GetS("message"),
                DeltaTVec: deltaTVec);
        }
    }

    private static async Task TryGracefulShutdownAsync(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                await process.StandardInput.WriteLineAsync("QUIT");
                await process.StandardInput.FlushAsync();
                process.StandardInput.Close();
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await process.WaitForExitAsync(cts.Token);
            }
        }
        catch { }
        finally
        {
            TryKillProcess(process);
        }
    }

    private static ResolvedScopeSnapshot ResolveCriteriaScopes(
        OptimizationCriterionSpec[] criteria,
        InpScannedDeck deck,
        FeMesh mesh,
        MultiSurfaceMorphField morphField)
    {
        (string Kind, string? Name)? stressScope = null;
        (string Kind, string? Name)? dispScope = null;
        (string Kind, string? Name)? enerScope = null;

        static (string Kind, string? Name) NormalizeScope(OptimizationCriterionSpec c) =>
            ((c.ScopeKind ?? "morph_surface").Trim().ToLowerInvariant(), string.IsNullOrWhiteSpace(c.ScopeName) ? null : c.ScopeName.Trim());

        static bool SameScope((string Kind, string? Name) a, (string Kind, string? Name) b) =>
            a.Kind == b.Kind && string.Equals(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);

        foreach (var c in criteria)
        {
            if (!double.IsFinite(c.TargetValue))
                throw new ArgumentException($"Criterion '{c.Kind}' target value must be finite.");
            string kind = (c.Kind ?? "").Trim().ToLowerInvariant();
            if (kind != "stiffness_gain_pct" && c.TargetValue <= 0)
                throw new ArgumentException($"Criterion '{c.Kind}' target value must be positive.");
            if (kind == "stiffness_gain_pct" && c.TargetValue <= 0)
                throw new ArgumentException("Stiffness gain target (%) must be positive.");

            var scope = NormalizeScope(c);
            if (kind is "von_mises_ip" or "von_mises_nodal")
            {
                if (stressScope.HasValue && !SameScope(stressScope.Value, scope))
                    throw new ArgumentException("All active von Mises stress criteria must share the same scope.");
                stressScope = scope;
            }
            else if (kind is "displacement_mag" or "displacement_x" or "displacement_y" or "displacement_z")
            {
                if (dispScope.HasValue && !SameScope(dispScope.Value, scope))
                    throw new ArgumentException("All active displacement criteria must share the same scope.");
                dispScope = scope;
            }
            else if (kind is "strain_energy" or "stiffness_gain_pct")
            {
                if (enerScope.HasValue && !SameScope(enerScope.Value, scope))
                    throw new ArgumentException("All active strain energy / stiffness criteria must share the same scope.");
                enerScope = scope;
            }
            else if (kind != "volume_delta")
            {
                throw new ArgumentException($"Unsupported optimization criterion '{c.Kind}'.");
            }
        }

        int[] stressElems = ResolveElementScope(stressScope, deck, mesh, morphField);
        int[] dispNodes = ResolveNodeScope(dispScope, deck, mesh, morphField);
        int[] enerElems = ResolveElementScope(enerScope, deck, mesh, morphField);
        return new ResolvedScopeSnapshot(stressElems, dispNodes, enerElems);
    }

    private static int[] ResolveElementScope(
        (string Kind, string? Name)? scope,
        InpScannedDeck deck,
        FeMesh mesh,
        MultiSurfaceMorphField morphField)
    {
        if (!scope.HasValue || scope.Value.Kind == "all") return [];
        var (kind, name) = scope.Value;
        if (kind == "morph_surface") return morphField.AllMorphSurfaceElementIds;
        if (kind == "elset")
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("Select an element set name for the criterion scope.");
            if (deck.ElementSets.TryGetValue(name, out int[]? eids) && eids.Length > 0)
                return eids.Where(deck.SolidElementNodes.ContainsKey).Distinct().Order().ToArray();
            throw new ArgumentException($"Element set '{name}' was not found or contains no 3D solid elements.");
        }
        if (kind == "nset")
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("Select a node set name for the criterion scope.");
            if (!deck.NodeSets.TryGetValue(name, out int[]? nids) || nids.Length == 0)
                throw new ArgumentException($"Node set '{name}' was not found.");
            var nset = nids.ToHashSet();
            var matched = new List<int>();
            foreach (var (eid, conn) in deck.SolidElementNodes)
                if (conn.Any(nset.Contains)) matched.Add(eid);
            if (matched.Count == 0)
                throw new ArgumentException($"Node set '{name}' is not attached to any 3D solid elements.");
            return matched.Order().ToArray();
        }
        throw new ArgumentException($"Unsupported scope kind '{kind}'.");
    }

    private static int[] ResolveNodeScope(
        (string Kind, string? Name)? scope,
        InpScannedDeck deck,
        FeMesh mesh,
        MultiSurfaceMorphField morphField)
    {
        if (!scope.HasValue || scope.Value.Kind == "all") return [];
        var (kind, name) = scope.Value;
        if (kind == "morph_surface") return morphField.AllMorphSurfaceNodeIds;
        if (kind == "nset")
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("Select a node set name for the displacement criterion scope.");
            if (deck.NodeSets.TryGetValue(name, out int[]? nids) && nids.Length > 0)
                return nids.Distinct().Order().ToArray();
            throw new ArgumentException($"Node set '{name}' was not found.");
        }
        if (kind == "elset")
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("Select an element set name for the displacement criterion scope.");
            if (!deck.ElementSets.TryGetValue(name, out int[]? eids) || eids.Length == 0)
                throw new ArgumentException($"Element set '{name}' was not found.");
            var nodes = new HashSet<int>();
            foreach (int eid in eids)
                if (deck.SolidElementNodes.TryGetValue(eid, out int[]? conn))
                    nodes.UnionWith(conn);
                else if (mesh.Elements.TryGetValue(eid, out var elem))
                    nodes.UnionWith(elem.NodeIds);
            if (nodes.Count == 0)
                throw new ArgumentException($"Element set '{name}' has no resolvable nodes.");
            return nodes.Order().ToArray();
        }
        throw new ArgumentException($"Unsupported scope kind '{kind}'.");
    }

    private static void WriteMorphConfig(
        string configPath,
        string solver,
        bool reuseFactor,
        int[] stressElems,
        int[] dispNodes,
        int[] enerElems,
        MorphModeField[] modes)
    {
        var culture = CultureInfo.InvariantCulture;
        using var sw = new StreamWriter(configPath, append: false, new UTF8Encoding(false));
        sw.WriteLine($"SOLVER {solver}");
        sw.WriteLine($"REUSE_FACTOR {(reuseFactor ? 1 : 0)}");
        sw.WriteLine("FGMRES_MAXIT 20");
        sw.WriteLine("FGMRES_TOL 1e-10");

        void WriteIntList(string key, int[] ids)
        {
            sw.Write($"{key} {ids.Length}");
            for (int i = 0; i < ids.Length; i++)
            {
                if (i % 16 == 0) sw.WriteLine();
                else sw.Write(' ');
                sw.Write(ids[i].ToString(culture));
            }
            sw.WriteLine();
        }

        WriteIntList("CRIT_STRESS_ELEMS", stressElems);
        WriteIntList("CRIT_DISP_NODES", dispNodes);
        WriteIntList("CRIT_ENER_ELEMS", enerElems);

        if (modes.Length == 0)
        {
            sw.WriteLine("MORPH_NODES 0");
        }
        else if (modes.Length == 1)
        {
            var vectors = modes[0].Field.Vectors;
            sw.WriteLine($"MORPH_NODES {vectors.Length}");
            foreach (var v in vectors)
                sw.WriteLine(string.Create(culture, $"{v.NodeId} {v.Dx:G17} {v.Dy:G17} {v.Dz:G17}"));
        }
        else
        {
            sw.WriteLine($"MORPH_MODES {modes.Length}");
            for (int m = 0; m < modes.Length; m++)
            {
                var vectors = modes[m].Field.Vectors;
                sw.WriteLine($"MORPH_MODE {m} {vectors.Length}");
                foreach (var v in vectors)
                    sw.WriteLine(string.Create(culture, $"{v.NodeId} {v.Dx:G17} {v.Dy:G17} {v.Dz:G17}"));
            }
        }
    }

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken)
    {
        foreach (var (_, run) in _activeRuns)
        {
            lock (run.Sync)
            {
                try { run.Cts.Cancel(); } catch { }
                TryKillProcess(run.Process);
            }
        }
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        _ = StopAsync(CancellationToken.None);
        _concurrencyGate.Dispose();
        return ValueTask.CompletedTask;
    }

    private static string OptimRoot(string jobsDirectory) => Path.Combine(jobsDirectory, "optim");
    private static string JobDirectory(string jobsDirectory, Guid jobId) => Path.Combine(OptimRoot(jobsDirectory), jobId.ToString("N"));
    private static string IndexFilePath(string jobsDirectory) => Path.Combine(OptimRoot(jobsDirectory), "optim-jobs.json");

    private List<OptimizationJobRecord> EnsureProjectLoadedLocked(Guid projectId, string jobsDirectory)
    {
        if (_byProject.TryGetValue(projectId, out var existing))
            return existing;

        var loaded = new List<OptimizationJobRecord>();
        string indexPath = IndexFilePath(jobsDirectory);
        if (File.Exists(indexPath))
        {
            try
            {
                var items = JsonSerializer.Deserialize<OptimizationJobRecord[]>(File.ReadAllText(indexPath));
                if (items != null)
                {
                    foreach (var item in items)
                    {
                        var normalized = item;
                        if (normalized.Status is "Queued" or "Running" && !_activeRuns.ContainsKey(normalized.JobId))
                        {
                            normalized = normalized with
                            {
                                Status = "Failed",
                                FinishedUtc = normalized.FinishedUtc ?? DateTimeOffset.UtcNow,
                                Error = "Interrupted by server restart."
                            };
                        }
                        if (normalized.VerificationStatus == "Running")
                        {
                            normalized = normalized with
                            {
                                VerificationStatus = "Failed",
                                VerificationError = "Interrupted by server restart."
                            };
                        }
                        loaded.Add(normalized);
                    }
                }
            }
            catch { }
        }
        _byProject[projectId] = loaded;
        return loaded;
    }

    private void UpdateJob(Guid projectId, string jobsDirectory, Guid jobId, Func<OptimizationJobRecord, OptimizationJobRecord> update)
    {
        lock (_storeLock)
        {
            var list = EnsureProjectLoadedLocked(projectId, jobsDirectory);
            int idx = list.FindIndex(j => j.JobId == jobId);
            if (idx < 0) return;
            list[idx] = update(list[idx]);
            PersistLocked(projectId, jobsDirectory, list);
        }
    }

    private static void PruneOldJobsLocked(List<OptimizationJobRecord> list, string jobsDirectory)
    {
        while (list.Count > MaxJobsPerProject)
        {
            var oldest = list.Where(j => j.Status is not ("Queued" or "Running"))
                .OrderBy(j => j.CreatedUtc)
                .FirstOrDefault();
            if (oldest == null) break;
            list.Remove(oldest);
            try
            {
                string dir = JobDirectory(jobsDirectory, oldest.JobId);
                if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
            }
            catch { }
        }
    }

    private static void PersistLocked(Guid projectId, string jobsDirectory, List<OptimizationJobRecord> list)
    {
        try
        {
            string root = OptimRoot(jobsDirectory);
            Directory.CreateDirectory(root);
            string target = IndexFilePath(jobsDirectory);
            string temp = target + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(list.ToArray(), JsonOptions), new UTF8Encoding(false));
            File.Move(temp, target, overwrite: true);
        }
        catch { }
    }

    private static OptimizationJobPublicView ToPublic(OptimizationJobRecord r) => new(
        r.JobId, r.Name, r.SourceFileName, r.InputSha256, r.Solver, r.ReuseFactor, r.SymmetricFriction,
        r.HasNlgeom, r.HasContact, r.HasFriction, r.HasBeams, r.Threads, r.TimeoutSeconds,
        r.RequestedMaxThickness, r.SafeMaxThickness, r.SurfaceArea, r.MorphFaceCount, r.MorphedNodeCount,
        r.Criteria, r.Status, r.CreatedUtc, r.StartedUtc, r.FinishedUtc, r.ElapsedSeconds,
        r.Feasible, r.AlreadySatisfiedAtBaseline, r.OptimalDeltaT, r.BestIterationIndex, r.StatusReason,
        r.History, r.VerificationStatus, r.VerificationError, r.Verification,
        r.OpenedRevision, r.OpenedIteration, r.Error, r.LogTail,
        r.RequestedMinThickness, r.SafeMinThickness, r.Coupled, r.ModeLabels,
        r.OptimalDeltaTVec, r.SafeMinThicknesses, r.SafeMaxThicknesses);

    private static string SanitizeJobName(string? requested, string sourceStem, string solver)
    {
        string raw = string.IsNullOrWhiteSpace(requested) ? $"{sourceStem}-opt-{solver}" : requested.Trim();
        raw = Regex.Replace(raw, @"[^\w\-\.\s]+", "_").Trim();
        if (raw.Length == 0) raw = $"optim-{solver}";
        return raw.Length > 80 ? raw[..80] : raw;
    }

    private static string SanitizePathLeaks(string line, string jobsDirectory, string jobDir, string solverExe)
    {
        if (string.IsNullOrEmpty(line)) return "";
        string result = line
            .Replace(jobDir, "<job>", StringComparison.OrdinalIgnoreCase)
            .Replace(jobsDirectory, "<jobs>", StringComparison.OrdinalIgnoreCase)
            .Replace(solverExe, "ccx-optim", StringComparison.OrdinalIgnoreCase);
        return result;
    }

    private static string SanitizeError(string? message)
    {
        if (string.IsNullOrWhiteSpace(message)) return "Optimization error.";
        return Regex.Replace(message, @"/[^\s""']+", "<path>");
    }

    private static void TryKillProcess(Process? process)
    {
        if (process == null) return;
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch { }
    }
}
