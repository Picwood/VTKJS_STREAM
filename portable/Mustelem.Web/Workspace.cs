using Mustelem.Persistence;
using Mustelem.Application;

namespace Mustelem.Web;

public sealed class Workspace : IAsyncDisposable
{
    public readonly SemaphoreSlim Gate = new(1, 1);
    public Guid ProjectId { get; }
    public Guid OwnerId { get; }
    public bool IsLocalPilot { get; }
    public string ProjectName { get; private set; }
    public string? SelectedTreeKey { get; private set; }
    public string ScratchDirectory { get; }
    public string JobsDirectory { get; }
    public DurableProjectJournalStore Journal { get; }
    private int _journalSuppressionDepth;
    public DateTimeOffset LastAccessedUtc { get; private set; } = DateTimeOffset.UtcNow;

    private readonly DurableProjectStore _store;
    private readonly WorkspaceStore _hostStore;
    private readonly ProjectCommandSession _commands;
    private readonly Dictionary<Guid, DurableReadOnlyMetadata> _readOnlySnapshots = [];
    private readonly List<DurableArtifactRecord> _artifacts = [];
    private DurableProjectManifest _manifest;
    private DurableReadOnlyMetadata? _pendingReadOnly;
    private (string Kind, string SourcePath, string FileName)? _pendingArtifactSource;

    private DurableReadOnlyMetadata? ReadOnlySnapshot =>
        _commands.CurrentSnapshotId is { } id && _readOnlySnapshots.TryGetValue(id, out var value) ? value : null;
    public bool IsReadOnly => ReadOnlySnapshot != null;
    public string? ProjectPath => _commands.ProjectPath;
    public int Revision => _commands.Revision;
    public RendererHost? Renderer { get; private set; }
    public bool HasActiveRenderer => Renderer != null;
    public RendererSceneSummary? Scene { get; private set; }

    // Reuses the validated mesh and topology across picks within one project snapshot.
    private ReopenedStaticProject? _readProject;
    private ReopenedStaticProject? _effectiveResultProject;
    private PostProcessingState _postProcessing = PostProcessingState.Empty;
    private object? _description;
    private long _descriptionJobVersion = -1;
    private ResultField[]? _fields;
    private SceneRequest? _sceneRequest;

    private ReopenedStaticProject ReadProject() => _readProject ??= StaticProjectArchive.Open(RequireProject());

    public ReopenedStaticProject EffectiveResultProject()
    {
        if (_effectiveResultProject != null) return _effectiveResultProject;
        var baseProject = ReadProject();
        if (_manifest.ActiveResultSetId is Guid activeId && _manifest.ResultSets is { Length: > 0 } sets)
        {
            var active = sets.FirstOrDefault(s => s.ResultSetId == activeId);
            if (active != null && _store.Artifacts.TryGetVerifiedPath(active.FrdSha256, out string frdPath, out _))
            {
                byte[] frdBytes = File.ReadAllBytes(frdPath);
                byte[]? datBytes = null;
                if (active.DatSha256 != null && _store.Artifacts.TryGetVerifiedPath(active.DatSha256, out string datPath, out _))
                    datBytes = File.ReadAllBytes(datPath);
                return _effectiveResultProject = baseProject with
                {
                    Frd = frdBytes,
                    Dat = datBytes,
                    BinaryResults = null,
                    PostProcessing = _postProcessing
                };
            }
        }
        return _effectiveResultProject = baseProject with { PostProcessing = _postProcessing };
    }

    public PostProcessingState PostProcessing => _postProcessing;

    public ReopenedStaticProject? ResolveStressResultProject(
        Guid? preferredResultSetId,
        out Guid? resolvedSetId,
        out string? resolvedSetName,
        out int[] availableSteps,
        out string[] visibleParts)
    {
        resolvedSetId = null;
        resolvedSetName = null;
        availableSteps = [];
        visibleParts = [];
        if (ProjectPath == null) return null;

        ReopenedStaticProject baseProject;
        try { baseProject = ReadProject(); }
        catch { return null; }

        bool TryInspect(ReopenedStaticProject candidate, out int[] steps, out string[] parts)
        {
            steps = [];
            parts = [];
            if ((candidate.Frd == null || candidate.Frd.Length == 0) && candidate.BinaryResults == null) return false;
            try
            {
                var res = ProjectResults.ReadRaw(candidate);
                var names = res.GetAllFieldNames();
                if (names == null || !names.Contains(CaeResults.FOFieldNames.Stress, StringComparer.OrdinalIgnoreCase))
                    return false;
                steps = (res.GetAllStepIds() ?? []).OrderBy(s => s).ToArray();
                parts = res.Mesh?.Parts.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToArray() ?? [];
                return steps.Length > 0;
            }
            catch { return false; }
        }

        ReopenedStaticProject? LoadSet(DurableResultSetRecord set)
        {
            if (!_store.Artifacts.TryGetVerifiedPath(set.FrdSha256, out string frdPath, out _)) return null;
            byte[] frdBytes = File.ReadAllBytes(frdPath);
            byte[]? datBytes = null;
            if (set.DatSha256 != null && _store.Artifacts.TryGetVerifiedPath(set.DatSha256, out string datPath, out _))
                datBytes = File.ReadAllBytes(datPath);
            return baseProject with { Frd = frdBytes, Dat = datBytes, BinaryResults = null, PostProcessing = _postProcessing };
        }

        var sets = _manifest.ResultSets ?? [];
        var orderedCandidates = new List<DurableResultSetRecord>();
        if (preferredResultSetId.HasValue)
        {
            var pref = sets.FirstOrDefault(s => s.ResultSetId == preferredResultSetId.Value);
            if (pref != null) orderedCandidates.Add(pref);
        }
        if (_manifest.ActiveResultSetId.HasValue)
        {
            var act = sets.FirstOrDefault(s => s.ResultSetId == _manifest.ActiveResultSetId.Value);
            if (act != null && !orderedCandidates.Contains(act)) orderedCandidates.Add(act);
        }
        foreach (var s in sets.OrderByDescending(x => x.Source != "fatigue-job").ThenByDescending(x => x.CreatedUtc))
            if (!orderedCandidates.Contains(s)) orderedCandidates.Add(s);

        foreach (var set in orderedCandidates)
        {
            var cand = LoadSet(set);
            if (cand != null && TryInspect(cand, out availableSteps, out visibleParts))
            {
                resolvedSetId = set.ResultSetId;
                resolvedSetName = set.Name;
                return cand;
            }
        }

        if (TryInspect(baseProject, out availableSteps, out visibleParts))
        {
            resolvedSetName = baseProject.Model?.Name ?? "Project stress results";
            return baseProject;
        }
        return null;
    }

    internal ResultField[] Fields() => ReadOnlySnapshot?.Fields ?? (_fields ??= ProjectResults.List(EffectiveResultProject(), _postProcessing));

    public Workspace(DurableProjectStore store, WorkspaceStore hostStore, DurableProjectManifest manifest, bool isLocalPilot)
    {
        _store = store;
        _hostStore = hostStore;
        _manifest = manifest;
        ProjectId = manifest.ProjectId;
        OwnerId = manifest.OwnerId;
        IsLocalPilot = isLocalPilot;
        ProjectName = manifest.Name;
        SelectedTreeKey = manifest.SelectedTreeKey;
        ScratchDirectory = store.ProjectScratchDirectory(ProjectId);
        JobsDirectory = store.ProjectJobsDirectory(ProjectId);
        Journal = new DurableProjectJournalStore(JobsDirectory);

        _commands = new ProjectCommandSession(
            ScratchDirectory,
            store.Options.HistoryLimit,
            store.Options.MaxCompletedCommands,
            StoreSnapshotBlob,
            PersistPublishedSession);

        foreach (var entry in manifest.History)
            if (entry.IsReadOnly && entry.ReadOnlyMetadata != null)
                _readOnlySnapshots[entry.SnapshotId] = entry.ReadOnlyMetadata;
        _artifacts.AddRange(manifest.Artifacts);

        var sessionState = new DurableCommandSessionSnapshot(
            manifest.Revision,
            manifest.Position,
            manifest.History.Select(item => new DurableSessionRevision(item.SnapshotId, item.BlobSha256, item.ByteLength, item.CommandId)).ToArray(),
            manifest.CompletedCommands);
        _commands.Restore(sessionState, sha =>
        {
            if (!_store.Artifacts.TryGetVerifiedPath(sha, out string path, out _))
                throw new InvalidDataException("A committed project revision blob is missing or corrupt.");
            return path;
        });
        _postProcessing = _store.LoadPostProcessingState(OwnerId, ProjectId);
    }

    public void Touch() => LastAccessedUtc = DateTimeOffset.UtcNow;

    internal void SyncProjectName(string name)
    {
        ProjectName = name;
        _manifest = _manifest with { Name = name };
        _description = null;
    }

    internal void InvalidateDescriptionCache() => _description = null;

    public void SaveSelectionState(string? selectedKey)
    {
        _manifest = _store.SaveSelectedTreeKey(OwnerId, ProjectId, selectedKey);
        SelectedTreeKey = _manifest.SelectedTreeKey;
        _description = null;
    }

    public ModelTreeSelection SelectObject(string key)
    {
        try { return ProjectModelTree.Select(ReadProject().Model, key); }
        catch (Exception error) when (error is ArgumentException or NotSupportedException)
        { throw new WorkspaceException(400, error.Message); }
    }

    public ModelTreeHighlight SelectHighlight(string key)
    {
        try { return ProjectModelTree.Highlight(ReadProject(), key); }
        catch (Exception error) when (error is ArgumentException or NotSupportedException)
        { throw new WorkspaceException(400, error.Message); }
    }

    public ProjectGeometryInspection InspectGeometry()
    {
        Touch();
        if (ProjectPath == null || IsReadOnly)
        {
            return new ProjectGeometryInspection(
                HasGeometry: false, FileName: null, Format: null, Bytes: 0, Sha256: null,
                SupportsCadEditing: false, SupportsFaceSizing: false, Bounds: null, Dimensions: null,
                TotalVolume: 0, TotalSurfaceArea: 0, CenterOfMass: null, Topology: null,
                Volumes: [], Faces: [], PhysicalGroups: [], MeshingSetup: null,
                PartMeasurements: [], ElementTypes: [], Capabilities: ProjectGeometry.ProbeCapabilities());
        }
        return ProjectGeometry.Inspect(ReadProject());
    }

    public MeshQualityReport InspectQuality()
    {
        Touch();
        if (IsReadOnly)
            throw new WorkspaceException(400, "Mesh quality diagnostics are available on editable projects.");
        return ProjectMeshMaintenance.InspectQuality(ReadProject().Model);
    }

    /// <summary>Resolve a viewport selection to node IDs on the current snapshot. Read-only.</summary>
    public T Select<T>(Func<CaeMesh.FeMesh, T> resolve)
    {
        var mesh = ReadProject().Model.Mesh;
        // These services report path-free, user-actionable reasons; surface them instead of the generic rejection.
        try { return resolve(mesh); }
        catch (Exception error) when (error is ArgumentException or NotSupportedException) { throw new WorkspaceException(400, error.Message); }
    }

    public T ReadModel<T>(Func<CaeModel.FeModel, T> reader)
    {
        var model = ReadProject().Model;
        try { return reader(model); }
        catch (Exception error) when (error is ArgumentException or NotSupportedException) { throw new WorkspaceException(400, error.Message); }
    }

    public ModelSetupGlyphView[] InspectModelGlyphs(string? stepName = null)
        => ProjectPath == null ? [] : ProjectModelGlyphs.Build(ReadProject().Model, stepName);

    public MaterialLibraryTemplateView[] ListMaterialLibrary()
    {
        var unitType = ProjectPath == null
            ? CaeGlobals.UnitSystemType.MM_TON_S_C
            : ReadProject().Model.UnitSystem.UnitSystemType;
        if (unitType == CaeGlobals.UnitSystemType.Undefined) unitType = CaeGlobals.UnitSystemType.MM_TON_S_C;
        return ProjectMaterialLibrary.ListLibrary(unitType);
    }

    public void ApplyLibraryMaterial(string templateId, string? materialName, bool includePlastic, bool includeThermal)
    {
        int revBefore = Revision;
        RunCompositeEdit((src, dst) =>
            ProjectMaterialLibrary.ApplyTemplateCopy(src, dst, templateId, materialName, includePlastic, includeThermal));
        RecordJournalIfAllowed("ui", "material-library", $"Added library material '{templateId}'", revBefore, Revision,
            $"# Material library template {templateId}");
    }

    public string SetUnitSystem(string unitSystem)
    {
        int revBefore = Revision;
        string updated = RunCompositeEdit((src, dst) =>
            ProjectMaterialLibrary.SetUnitSystemCopy(src, dst, unitSystem));
        RecordJournalIfAllowed("ui", "unit-system", $"Switched unit system to {updated}", revBefore, Revision,
            $"# Unit system -> {updated}");
        return updated;
    }

    public CalculixKeywordsOverview ReadCalculixKeywords()
        => ProjectPath == null ? new CalculixKeywordsOverview(false, []) : ProjectCalculixKeywords.Read(ReadProject().Model);

    public CalculixKeywordsOverview SaveCalculixKeywords(CalculixKeywordEntryInput[] entries)
    {
        int revBefore = Revision;
        var result = RunCompositeEdit((src, dst) =>
            ProjectCalculixKeywords.SaveCopy(src, dst, entries));
        RecordJournalIfAllowed("ui", "keywords", $"Updated CalculiX user keywords ({entries.Length} entries)", revBefore, Revision,
            $"# CalculiX keywords updated ({entries.Length} entries)");
        return result;
    }

    public string RequireProject() => ProjectPath ?? throw new WorkspaceException(409, "Open or import a project first.");
    public string NewPath(string extension = ".pma") => Path.Combine(ScratchDirectory, Guid.NewGuid().ToString("N") + extension);

    /// <summary>Returns the verified path and original filename of the most recent verbatim .inp source upload.</summary>
    public bool TryGetVerbatimInpArtifact(out string verifiedPath, out string fileName)
    {
        for (int i = _artifacts.Count - 1; i >= 0; i--)
        {
            var item = _artifacts[i];
            if (string.Equals(item.Kind, DurableArtifactStore.KindSourceImport, StringComparison.OrdinalIgnoreCase) &&
                item.FileName.EndsWith(".inp", StringComparison.OrdinalIgnoreCase) &&
                _store.Artifacts.TryGetVerifiedPath(item.Sha256, out string path, out _))
            {
                verifiedPath = path;
                fileName = item.FileName;
                return true;
            }
        }
        verifiedPath = "";
        fileName = "";
        return false;
    }

    internal long ArchiveUploadLimit()
        => _store.RemainingOwnerUploadBudget(OwnerId, _store.Options.MaxArchiveUploadBytes);

    internal long OrdinaryUploadLimit()
        => Math.Min(_store.Options.MaxOrdinaryUploadBytes, _store.RemainingOwnerUploadBudget(OwnerId, _store.Options.MaxOrdinaryUploadBytes));

    public object AmplitudeDetail(string name) => new { revision = Revision, curve = ProjectAmplitudes.Detail(ReadProject().Model, name) };

    public HandoffBundle CreateHandoff()
    {
        Touch();
        var project = ReadProject();
        var bundle = ProjectHandoff.Build(project, Revision, ProjectId, ProjectName);
        var record = new DurableHandoffRecord(
            bundle.Manifest.Revision,
            bundle.Manifest.InputFileName,
            bundle.Manifest.InputSha256,
            bundle.Manifest.InputBytes,
            bundle.Manifest.UnitSystem,
            bundle.Manifest.ExportedUtc);
        _manifest = _store.SaveLastHandoff(OwnerId, ProjectId, record);
        _description = null;
        return bundle;
    }

    public ResultFingerprint SummarizeField(int fieldIndex)
    {
        Touch();
        var fields = Fields();
        if (fieldIndex < 0 || fieldIndex >= fields.Length)
            throw new WorkspaceException(400, "Select an existing result field.");
        if (IsReadOnly)
            throw new WorkspaceException(400, "Field summary statistics are available on editable and standalone FRD projects.");
        try { return ProjectResults.Summarize(EffectiveResultProject(), fields[fieldIndex], _postProcessing); }
        catch (Exception error) when (error is InvalidDataException or ArgumentException)
        { throw new WorkspaceException(400, error.Message); }
    }

    public ResultNodeProbe ProbeField(int fieldIndex, int nodeId, double scale)
    {
        Touch();
        var fields = Fields();
        if (fieldIndex < 0 || fieldIndex >= fields.Length)
            throw new WorkspaceException(400, "Select an existing result field.");
        if (IsReadOnly)
            throw new WorkspaceException(400, "Node probing is available on editable and standalone FRD projects.");
        try { return ProjectResults.ProbeNode(EffectiveResultProject(), fields[fieldIndex], nodeId, scale, _postProcessing); }
        catch (Exception error) when (error is InvalidDataException or ArgumentException or ArgumentOutOfRangeException)
        { throw new WorkspaceException(400, error.Message); }
    }

    public HistoryResultCatalog ListHistories()
    {
        Touch();
        RequireProject();
        if (IsReadOnly) return new([], []);
        try { return ProjectHistoryResults.List(EffectiveResultProject(), _postProcessing); }
        catch (Exception error) when (error is InvalidDataException or ArgumentException)
        { throw new WorkspaceException(400, error.Message); }
    }

    public HistoryResultTable ReadHistory(string setName, string fieldName, string componentName)
    {
        Touch();
        RequireProject();
        if (IsReadOnly) throw new WorkspaceException(400, "History table reading is not available on large read-only archives.");
        try { return ProjectHistoryResults.Read(EffectiveResultProject(), setName, fieldName, componentName, _postProcessing); }
        catch (Exception error) when (error is InvalidDataException or ArgumentException or NotSupportedException)
        { throw new WorkspaceException(400, error.Message); }
    }

    public void ExportHistory(string destination, string[]? setNames, string delimiter)
    {
        Touch();
        RequireProject();
        if (IsReadOnly) throw new WorkspaceException(400, "History export is not available on large read-only archives.");
        try { ProjectHistoryResults.Export(EffectiveResultProject(), destination, setNames, delimiter, _postProcessing); }
        catch (Exception error) when (error is InvalidDataException or ArgumentException or NotSupportedException)
        { throw new WorkspaceException(400, error.Message); }
    }

    // -------------------------------------------------------------------------
    // M09 Advanced Post-Processing & Multiple Result Sets
    // -------------------------------------------------------------------------

    private void PersistPostProcessing(PostProcessingState next)
    {
        _store.SavePostProcessingState(OwnerId, ProjectId, next);
        _postProcessing = next;
        _effectiveResultProject = null;
        _fields = null;
        _description = null;
        _sceneRequest = null;
        Scene = null;
        Renderer?.ClearResultSession();
    }

    public void SyncPostProcessingFromArchiveIfPresent()
    {
        if (ProjectPath == null || IsReadOnly) return;
        var loaded = ReadProject().PostProcessing;
        if (loaded is { IsDefault: false })
            PersistPostProcessing(loaded);
    }

    public PostProcessingOverview GetPostProcessingOverview()
    {
        Touch();
        if (ProjectPath == null || IsReadOnly)
            return new PostProcessingOverview(
                new ComplexResultStatus(false, "Real", 0, ProjectAdvancedPostProcessing.ComplexResultTypes),
                [], [], [], [], [], new ResultViewSettings());
        return ProjectAdvancedPostProcessing.BuildOverview(EffectiveResultProject(), _postProcessing);
    }

    public object[] ListResultSets()
    {
        Touch();
        var sets = _manifest.ResultSets ?? [];
        return sets.Select(s => (object)new
        {
            id = s.ResultSetId,
            name = s.Name,
            frdFileName = s.FrdFileName,
            frdBytes = s.FrdByteLength,
            frdSha256 = s.FrdSha256,
            datFileName = s.DatFileName,
            datBytes = s.DatByteLength,
            hasDat = s.DatSha256 != null,
            source = s.Source,
            revision = s.Revision,
            createdUtc = s.CreatedUtc,
            hasComplex = s.HasComplex,
            active = _manifest.ActiveResultSetId == s.ResultSetId
        }).ToArray();
    }

    public DurableResultSetRecord RegisterResultSet(string name, string frdPath, string? datPath, string source, bool activate = true)
    {
        Touch();
        var project = ReadProject();
        // Validate compatibility with current editable model mesh before storing
        byte[] frdBytes = File.ReadAllBytes(frdPath);
        byte[]? datBytes = datPath != null && File.Exists(datPath) && new FileInfo(datPath).Length > 0
            ? File.ReadAllBytes(datPath) : null;
        var trialProject = project with { Frd = frdBytes, Dat = datBytes, BinaryResults = null };
        bool hasComplex;
        try
        {
            var hydrated = ProjectAdvancedPostProcessing.HydrateResults(trialProject, PostProcessingState.Empty, out _, out hasComplex);
            if (ProjectResults.Fields(hydrated).Length == 0)
                throw new InvalidDataException("The FRD contains no supported nodal fields.");
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException or NotSupportedException)
        {
            throw new WorkspaceException(400, ex.Message);
        }

        string safeName = string.IsNullOrWhiteSpace(name) ? Path.GetFileNameWithoutExtension(frdPath) : name.Trim();
        if (safeName.Length > 80) safeName = safeName[..80];
        var existingSets = (_manifest.ResultSets ?? []).ToList();
        string uniqueName = safeName;
        int suffix = 2;
        while (existingSets.Any(s => string.Equals(s.Name, uniqueName, StringComparison.OrdinalIgnoreCase)))
            uniqueName = $"{safeName} ({suffix++})";

        long needed = frdBytes.LongLength + (datBytes?.LongLength ?? 0);
        _store.EnsureCanFitAdditionalBytes(OwnerId, needed);
        var frdBlob = _store.Artifacts.StoreFile(frdPath);
        string? datSha = null;
        long datByteLen = 0;
        string? safeDatName = null;
        if (datBytes != null && datPath != null)
        {
            var datBlob = _store.Artifacts.StoreFile(datPath);
            datSha = datBlob.Sha256;
            datByteLen = datBlob.ByteLength;
            safeDatName = DurableArtifactStore.SanitizeFileName(Path.GetFileName(datPath), "results.dat");
        }

        var record = new DurableResultSetRecord(
            Guid.NewGuid(),
            uniqueName,
            frdBlob.Sha256,
            frdBlob.ByteLength,
            DurableArtifactStore.SanitizeFileName(Path.GetFileName(frdPath), "results.frd"),
            datSha,
            datByteLen,
            safeDatName,
            source,
            Revision,
            DateTimeOffset.UtcNow,
            hasComplex);

        existingSets.Add(record);
        Guid? activeId = activate ? record.ResultSetId : _manifest.ActiveResultSetId;
        _manifest = _store.SaveResultSets(OwnerId, ProjectId, existingSets.ToArray(), activeId);
        if (activate)
        {
            _effectiveResultProject = null;
            _fields = null;
            _description = null;
            _sceneRequest = null;
            Scene = null;
            Renderer?.ClearResultSession();
        }
        else _description = null;
        return record;
    }

    public void AttachDatToActiveResultSet(string datPath, string datFileName)
    {
        if (_manifest.ActiveResultSetId is not Guid activeId || _manifest.ResultSets is not { Length: > 0 } sets) return;
        int idx = Array.FindIndex(sets, s => s.ResultSetId == activeId);
        if (idx < 0) return;
        var datBlob = _store.Artifacts.StoreFile(datPath);
        var list = sets.ToArray();
        list[idx] = list[idx] with
        {
            DatSha256 = datBlob.Sha256,
            DatByteLength = datBlob.ByteLength,
            DatFileName = DurableArtifactStore.SanitizeFileName(datFileName, "results.dat")
        };
        _manifest = _store.SaveResultSets(OwnerId, ProjectId, list, activeId);
        _effectiveResultProject = null;
        _description = null;
    }

    public void ActivateResultSet(Guid resultSetId)
    {
        Touch();
        var sets = _manifest.ResultSets ?? [];
        var target = sets.FirstOrDefault(s => s.ResultSetId == resultSetId)
            ?? throw new WorkspaceException(404, "Result set not found in this project.");
        if (!_store.Artifacts.TryGetVerifiedPath(target.FrdSha256, out string frdPath, out _))
            throw new WorkspaceException(404, "Stored FRD blob for this result set is missing.");
        // Verify compatibility with the current editable model mesh before switching
        var baseProject = ReadProject();
        var trial = baseProject with { Frd = File.ReadAllBytes(frdPath), Dat = null, BinaryResults = null };
        try { _ = ProjectResults.List(trial, PostProcessingState.Empty); }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException)
        {
            throw new WorkspaceException(400, $"Result set '{target.Name}' is incompatible with the current model mesh: {ex.Message}");
        }
        _manifest = _store.SaveResultSets(OwnerId, ProjectId, sets, resultSetId);
        _effectiveResultProject = null;
        _fields = null;
        _description = null;
        _sceneRequest = null;
        Scene = null;
        Renderer?.ClearResultSession();
    }

    public void RenameResultSet(Guid resultSetId, string newName)
    {
        Touch();
        string clean = string.IsNullOrWhiteSpace(newName) ? "" : newName.Trim();
        if (clean.Length is 0 or > 80) throw new WorkspaceException(400, "Result set name must be 1–80 characters.");
        var sets = (_manifest.ResultSets ?? []).ToArray();
        int idx = Array.FindIndex(sets, s => s.ResultSetId == resultSetId);
        if (idx < 0) throw new WorkspaceException(404, "Result set not found in this project.");
        if (sets.Where((_, i) => i != idx).Any(s => string.Equals(s.Name, clean, StringComparison.OrdinalIgnoreCase)))
            throw new WorkspaceException(400, $"A result set named '{clean}' already exists.");
        sets[idx] = sets[idx] with { Name = clean };
        _manifest = _store.SaveResultSets(OwnerId, ProjectId, sets, _manifest.ActiveResultSetId);
        _description = null;
    }

    public void DeleteResultSet(Guid resultSetId)
    {
        Touch();
        var sets = (_manifest.ResultSets ?? []).ToList();
        int idx = sets.FindIndex(s => s.ResultSetId == resultSetId);
        if (idx < 0) throw new WorkspaceException(404, "Result set not found in this project.");
        sets.RemoveAt(idx);
        Guid? nextActive = _manifest.ActiveResultSetId == resultSetId
            ? (sets.Count > 0 ? sets[^1].ResultSetId : null)
            : _manifest.ActiveResultSetId;
        _manifest = _store.SaveResultSets(OwnerId, ProjectId, sets.ToArray(), nextActive);
        _effectiveResultProject = null;
        _fields = null;
        _description = null;
        _sceneRequest = null;
        Scene = null;
        Renderer?.ClearResultSession();
    }

    private string? ActiveResultSetName()
    {
        if (_manifest.ActiveResultSetId is Guid id && _manifest.ResultSets is { Length: > 0 } sets)
            return sets.FirstOrDefault(s => s.ResultSetId == id)?.Name;
        return null;
    }

    internal string? ActiveResultSetDisplayName() => ActiveResultSetName();
    internal string[] ResultSetNames() => (_manifest.ResultSets ?? []).Select(s => s.Name).ToArray();

    public PostProcessingOverview SetComplexSettings(string type, double angleDeg)
    {
        Touch();
        RequireEditablePostProcessing();
        try
        {
            var next = ProjectAdvancedPostProcessing.SetComplexSettings(_postProcessing, type, angleDeg);
            PersistPostProcessing(next);
            return GetPostProcessingOverview();
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidDataException)
        { throw new WorkspaceException(400, ex.Message); }
    }

    public PostProcessingOverview MutateDerivedField(Func<ReopenedStaticProject, PostProcessingState, PostProcessingState> op)
    {
        Touch();
        RequireEditablePostProcessing();
        try
        {
            var next = op(EffectiveResultProject(), _postProcessing);
            PersistPostProcessing(next);
            return GetPostProcessingOverview();
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidDataException or InvalidOperationException or NotSupportedException)
        { throw new WorkspaceException(400, ex.Message); }
    }

    public PostProcessingOverview MutateDerivedHistory(Func<ReopenedStaticProject, PostProcessingState, string?, PostProcessingState> op)
    {
        Touch();
        RequireEditablePostProcessing();
        try
        {
            var next = op(EffectiveResultProject(), _postProcessing, ActiveResultSetName());
            PersistPostProcessing(next);
            return GetPostProcessingOverview();
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidDataException or InvalidOperationException or NotSupportedException)
        { throw new WorkspaceException(400, ex.Message); }
    }

    public (PostProcessingOverview Overview, HistoryJournalReplayReport Report) ReplayHistoryJournal(HistoryCommandRecord[]? externalJournal = null)
    {
        Touch();
        RequireEditablePostProcessing();
        try
        {
            var (next, report) = ProjectAdvancedPostProcessing.ReplayHistoryJournal(
                EffectiveResultProject(), _postProcessing, externalJournal, ActiveResultSetName());
            PersistPostProcessing(next);
            return (GetPostProcessingOverview(), report);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidDataException or InvalidOperationException or NotSupportedException)
        { throw new WorkspaceException(400, ex.Message); }
    }

    public PostProcessingOverview ClearHistoryJournal()
    {
        Touch();
        RequireEditablePostProcessing();
        PersistPostProcessing(_postProcessing with { HistoryJournal = [] });
        return GetPostProcessingOverview();
    }

    public byte[] ExportFieldCsv(string fieldName, int stepId, int incrementId, string delimiter)
    {
        Touch();
        RequireEditablePostProcessing();
        try { return ProjectAdvancedPostProcessing.ExportFieldToCsv(EffectiveResultProject(), _postProcessing, fieldName, stepId, incrementId, delimiter); }
        catch (Exception ex) when (ex is ArgumentException or InvalidDataException)
        { throw new WorkspaceException(400, ex.Message); }
    }

    public ResolvedAnnotation[] ResolveAnnotations(int fieldIndex, double scale)
    {
        Touch();
        RequireEditablePostProcessing();
        var fields = Fields();
        if (fieldIndex < 0 || fieldIndex >= fields.Length)
            throw new WorkspaceException(400, "Select an existing result field.");
        try { return ProjectAdvancedPostProcessing.ResolveAnnotations(EffectiveResultProject(), _postProcessing, fields[fieldIndex], scale); }
        catch (Exception ex) when (ex is ArgumentException or InvalidDataException)
        { throw new WorkspaceException(400, ex.Message); }
    }

    public PostProcessingOverview UpsertAnnotation(ResultAnnotationDefinition def)
    {
        Touch();
        RequireEditablePostProcessing();
        var project = EffectiveResultProject();
        if (!project.Model.Mesh.Nodes.ContainsKey(def.NodeId))
            throw new WorkspaceException(400, $"Node {def.NodeId} does not exist in the mesh.");
        string id = string.IsNullOrWhiteSpace(def.Id) ? Guid.NewGuid().ToString("N")[..12] : def.Id.Trim();
        string name = string.IsNullOrWhiteSpace(def.Name) ? $"Node #{def.NodeId}" : def.Name.Trim();
        if (name.Length > 80) throw new WorkspaceException(400, "Annotation name must be at most 80 characters.");
        string text = (def.Text ?? "").Trim();
        if (text.Length > 240) throw new WorkspaceException(400, "Annotation text must be at most 240 characters.");
        var clean = new ResultAnnotationDefinition(id, name, def.NodeId, text, def.Visible, def.Offset);
        var list = _postProcessing.Annotations.ToList();
        int idx = list.FindIndex(a => string.Equals(a.Id, id, StringComparison.Ordinal));
        if (idx >= 0) list[idx] = clean; else list.Add(clean);
        PersistPostProcessing(_postProcessing with { Annotations = list.ToArray() });
        return GetPostProcessingOverview();
    }

    public PostProcessingOverview DeleteAnnotation(string id)
    {
        Touch();
        RequireEditablePostProcessing();
        var list = _postProcessing.Annotations.Where(a => !string.Equals(a.Id, id, StringComparison.Ordinal)).ToArray();
        PersistPostProcessing(_postProcessing with { Annotations = list });
        return GetPostProcessingOverview();
    }

    public PostProcessingOverview UpsertTransformation(ResultTransformationDefinition def)
    {
        Touch();
        RequireEditablePostProcessing();
        try
        {
            var valid = ProjectAdvancedPostProcessing.ValidateTransformation(def);
            var list = _postProcessing.Transformations.ToList();
            int idx = list.FindIndex(t => string.Equals(t.Name, valid.Name, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0) list[idx] = valid; else list.Add(valid);
            PersistPostProcessing(_postProcessing with { Transformations = list.ToArray() });
            return GetPostProcessingOverview();
        }
        catch (Exception ex) when (ex is ArgumentException)
        { throw new WorkspaceException(400, ex.Message); }
    }

    public PostProcessingOverview DeleteTransformation(string name)
    {
        Touch();
        RequireEditablePostProcessing();
        var list = _postProcessing.Transformations
            .Where(t => !string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase)).ToArray();
        PersistPostProcessing(_postProcessing with { Transformations = list });
        return GetPostProcessingOverview();
    }

    public PostProcessingOverview UpdateViewSettings(ResultViewSettings settings)
    {
        Touch();
        RequireEditablePostProcessing();
        try
        {
            var valid = ProjectAdvancedPostProcessing.ValidateViewSettings(settings);
            PersistPostProcessing(_postProcessing with { ViewSettings = valid });
            return GetPostProcessingOverview();
        }
        catch (Exception ex) when (ex is ArgumentException)
        { throw new WorkspaceException(400, ex.Message); }
    }

    public ExplodedViewResult ComputeExplodedView(ExplodedViewRequest req)
    {
        Touch();
        RequireProject();
        if (IsReadOnly) throw new WorkspaceException(400, "Exploded view computation requires an editable or standalone FRD project.");
        try { return ProjectAdvancedPostProcessing.ComputeExplodedView(ReadProject().Model.Mesh, req); }
        catch (Exception ex) when (ex is ArgumentException)
        { throw new WorkspaceException(400, ex.Message); }
    }

    public string ExportDownloadWithPostProcessing(string destination)
    {
        Touch();
        string path = RequireProject();
        if (IsReadOnly || _postProcessing.IsDefault)
            return path;
        var project = EffectiveResultProject() with { PostProcessing = _postProcessing };
        StaticProjectArchive.Save(destination, project);
        return destination;
    }

    private void RequireEditablePostProcessing()
    {
        RequireProject();
        if (IsReadOnly)
            throw new WorkspaceException(400, "Advanced post-processing definitions require an editable or standalone FRD project.");
    }

    public byte[] BuildCodeAsterHandoffZip()
    {
        Touch();
        try { return ProjectSolverAdapters.BuildCodeAsterHandoffZip(ReadProject(), ProjectName, Revision); }
        catch (Exception error) when (error is NotSupportedException or ArgumentException or InvalidDataException)
        { throw new WorkspaceException(400, error.Message); }
    }

    public object Describe(DurableSessionInfo? session = null)
    {
        Touch();
        var ownerInfo = session != null
            ? new { id = session.OwnerId, username = session.Username, isLocalPilot = session.IsLocalPilot }
            : null;
        if (ProjectPath == null)
        {
            return new
            {
                projectId = ProjectId,
                projectName = ProjectName,
                owner = ownerInfo,
                selectedKey = SelectedTreeKey,
                revision = Revision,
                hasProject = false,
                solvers = _hostStore.Jobs.Capabilities(),
                jobs = _hostStore.Jobs.List(OwnerId, ProjectId, JobsDirectory),
                artifacts = PublicArtifacts(),
                usage = UsageSummary(),
            };
        }
        long jobVersion = _hostStore.Jobs.StateVersion;
        if (_description != null && _descriptionJobVersion == jobVersion) return _description;
        if (ReadOnlySnapshot is { } viewer)
        {
            _descriptionJobVersion = jobVersion;
            return _description = new
            {
                projectId = ProjectId,
                projectName = ProjectName,
                owner = ownerInfo,
                selectedKey = SelectedTreeKey,
                revision = Revision,
                hasProject = true,
                readOnly = true,
                summary = viewer.Summary,
                fields = viewer.Fields,
                solvers = _hostStore.Jobs.Capabilities(),
                jobs = _hostStore.Jobs.List(OwnerId, ProjectId, JobsDirectory),
                canUndo = _commands.CanUndo,
                canRedo = _commands.CanRedo,
                currentCommandId = _commands.CurrentCommandId,
                artifacts = PublicArtifacts(),
                usage = UsageSummary(),
            };
        }
        var project = ReadProject();
        var model = project.Model;
        var materialIdentities = project.MaterialIdentities;
        var identities = materialIdentities.ToDictionary(item => item.Name, item => item.Id, StringComparer.OrdinalIgnoreCase);
        var sectionIdentities = project.SectionIdentities;
        var sectionIds = sectionIdentities.ToDictionary(item => item.Name, item => item.Id, StringComparer.OrdinalIgnoreCase);
        var sectionEditor = ProjectSections.Read(model);
        var nodeSetIdentities = project.NodeSetIdentities;
        var nodeSetIds = nodeSetIdentities.ToDictionary(item => item.Name, item => item.Id, StringComparer.OrdinalIgnoreCase);
        var nodeSetEditor = ProjectNodeSets.Read(model);
        var surfaceIdentities = project.SurfaceIdentities;
        var surfaceIds = surfaceIdentities.ToDictionary(item => item.Name, item => item.Id, StringComparer.OrdinalIgnoreCase);
        var elementSetIdentities = project.ElementSetIdentities;
        var elementSetIds = elementSetIdentities.ToDictionary(item => item.Name, item => item.Id, StringComparer.OrdinalIgnoreCase);
        var analysisNodes = _hostStore.Jobs.BuildTreeNodes(OwnerId, ProjectId, JobsDirectory);
        _descriptionJobVersion = jobVersion;
        return _description = new
        {
            projectId = ProjectId,
            projectName = ProjectName,
            owner = ownerInfo,
            selectedKey = SelectedTreeKey,
            revision = Revision,
            hasProject = true,
            summary = ProjectService.Inspect(project),
            geometry = ProjectGeometry.Inspect(project),
            tree = ProjectModelTree.Read(project, analysisNodes),
            materials = ProjectMaterials.List(model).Select(item => new
            {
                id = identities[item.Name], item.Name, item.YoungsModulus, item.PoissonsRatio, item.Density
            }).ToArray(),
            materialsFull = ProjectMaterialProperties.ListAll(model),
            modelProperties = ProjectMaterialProperties.ReadModelProperties(model),
            plasticity = ProjectMaterials.ListPlasticity(model),
            parameters = ProjectComposites.ReadOverview(model).Parameters,
            materialIdentities,
            sections = sectionEditor.Sections.Select(item => new
            {
                id = sectionIds[item.Name], section = item.Name, item.Region, item.RegionType, item.Material, item.Active
            }).ToArray(),
            sectionIdentities,
            sectionRegions = sectionEditor.Regions,
            sectionEditingError = sectionEditor.EditingError,
            nodeSetIdentities,
            nodeSets = nodeSetEditor.Sets.Select(item => new { id = nodeSetIds[item.Name], item.Name, item.Nodes, item.MembershipLocked, item.Dependents }).ToArray(),
            nodeSetEditingError = nodeSetEditor.EditingError,
            elementSetIdentities,
            elementSets = ProjectElementSets.Read(model).Sets.Select(item => new
            {
                id = elementSetIds[item.Name], item.Name, item.Elements, item.CreatedFromParts, item.MembershipLocked, item.Dependents
            }).ToArray(),
            surfaceIdentities,
            surfaces = ProjectSurfaces.Read(model).Surfaces.Select(item => new { id = surfaceIds[item.Name], item.Name, item.Type, item.Faces, item.Nodes, item.Area, item.Dependents }).ToArray(),
            parts = ProjectParts.List(model),
            coordinateSystems = ProjectCoordinateSystems.List(model),
            referencePoints = ProjectReferencePoints.List(model),
            constraints = ProjectConstraints.List(model),
            surfaceInteractions = ProjectContacts.ListInteractions(model),
            contactPairs = ProjectContacts.ListPairs(model),
            steps = ProjectSteps.List(model),
            analysisSteps = ProjectAnalysisDefinitions.ListSteps(model),
            stepEditingError = ProjectSteps.Read(model).EditingError,
            initialTemperatures = ProjectAnalysisDefinitions.ListInitialTemperatures(model),
            definedTemperatures = ProjectAnalysisDefinitions.ListDefinedTemperatures(model),
            temperatureBCs = ProjectAnalysisDefinitions.ListTemperatureBCs(model),
            thermalLoads = ProjectAnalysisDefinitions.ListThermalLoads(model),
            forces = ProjectLoads.List(model),
            pressures = ProjectPressures.List(model),
            pressureSurfaces = ProjectPressures.TargetSurfaces(model),
            gravityLoads = ProjectGravity.List(model),
            centrifugalLoads = ProjectCentrifugal.List(model),
            bodyLoadRegions = ProjectGravity.TargetRegions(model),
            supports = ProjectSupportEditing.List(model),
            amplitudes = ProjectAmplitudes.List(model),
            amplitudeTargets = ProjectAmplitudes.Targets(model),
            amplitudeEditingError = model.CalculixUserKeywords?.Count > 0 ? "Amplitude editing with positional user keywords requires remapping." : null,
            fieldOutputs = ProjectFieldOutputs.Read(model),
            historyOutputs = ProjectHistoryOutputs.Read(model),
            fields = Fields(),
            hasFrd = EffectiveResultProject().Frd != null || EffectiveResultProject().BinaryResults != null,
            hasDat = EffectiveResultProject().Dat is { Length: > 0 },
            resultSets = ListResultSets(),
            activeResultSetId = _manifest.ActiveResultSetId,
            postProcessing = GetPostProcessingOverview(),
            unitSystem = model.UnitSystem.UnitSystemType.ToString(),
            solvers = _hostStore.Jobs.Capabilities(),
            jobs = _hostStore.Jobs.List(OwnerId, ProjectId, JobsDirectory),
            lastHandoff = _manifest.LastHandoff,
            provenanceNote = ProjectHandoff.DefaultProvenanceNote,
            canUndo = _commands.CanUndo,
            canRedo = _commands.CanRedo,
            currentCommandId = _commands.CurrentCommandId,
            artifacts = PublicArtifacts(),
            usage = UsageSummary(),
        };
    }

    private object[] PublicArtifacts() => _artifacts.Select(item => (object)new
    {
        id = item.ArtifactId,
        kind = item.Kind,
        fileName = item.FileName,
        sha256 = item.Sha256,
        byteLength = item.ByteLength,
        revision = item.Revision,
        createdUtc = item.CreatedUtc,
    }).ToArray();

    private object UsageSummary() => new
    {
        ownerDiskBytes = _store.OwnerDiskUsageBytes(OwnerId),
        maxOwnerDiskBytes = _store.Options.MaxOwnerDiskBytes,
        historyLimit = _store.Options.HistoryLimit,
    };

    public object[] CommandHistory() => _commands.Commands;

    private TReceipt Apply<TReceipt>(Func<ProjectCommandSession, TReceipt> operation)
    {
        Touch();
        int before = Revision;
        var receipt = operation(_commands);
        if (Revision != before)
        {
            ClearActiveResultSetSelection();
            InvalidateScene();
        }
        return receipt;
    }

    public MaterialCommandReceipt Execute(MaterialElasticCommand command) => Apply(session => session.Execute(command));
    public MaterialRenameReceipt Rename(MaterialRenameCommand command) => Apply(session => session.Rename(command));
    public MaterialCreateReceipt Create(MaterialCreateCommand command) => Apply(session => session.Create(command));
    public MaterialRemoveReceipt Remove(MaterialRemoveCommand command) => Apply(session => session.Remove(command));
    public MaterialAssignReceipt Assign(MaterialAssignCommand command) => Apply(session => session.Assign(command));
    public SectionCreateReceipt CreateSection(SectionCreateCommand command) => Apply(session => session.CreateSection(command));
    public SectionRenameReceipt RenameSection(SectionRenameCommand command) => Apply(session => session.RenameSection(command));
    public SectionRemoveReceipt RemoveSection(SectionRemoveCommand command) => Apply(session => session.RemoveSection(command));
    public SectionActiveReceipt SetSectionActive(SectionActiveCommand command) => Apply(session => session.SetSectionActive(command));
    public NodeSetCreateReceipt CreateNodeSet(NodeSetCreateCommand command) => Apply(session => session.CreateNodeSet(command));
    public NodeSetUpdateReceipt UpdateNodeSet(NodeSetUpdateCommand command) => Apply(session => session.UpdateNodeSet(command));
    public NodeSetRemoveReceipt RemoveNodeSet(NodeSetRemoveCommand command) => Apply(session => session.RemoveNodeSet(command));
    public ElementSetCreateReceipt CreateElementSet(ElementSetCreateCommand command) => Apply(session => session.CreateElementSet(command));
    public ElementSetUpdateReceipt UpdateElementSet(ElementSetUpdateCommand command) => Apply(session => session.UpdateElementSet(command));
    public ElementSetRemoveReceipt RemoveElementSet(ElementSetRemoveCommand command) => Apply(session => session.RemoveElementSet(command));

    public Guid ElementSetId(string? name)
    {
        RequireProject();
        return _commands.ElementSets.SingleOrDefault(item => item.Name.Equals(name, StringComparison.OrdinalIgnoreCase))?.Id
            ?? throw new ArgumentException("Select an existing element set.");
    }

    public SurfaceCreateReceipt CreateSurface(SurfaceCreateCommand command) => Apply(session => session.CreateSurface(command));
    public SurfaceUpdateReceipt UpdateSurface(SurfaceUpdateCommand command) => Apply(session => session.UpdateSurface(command));
    public SurfaceRemoveReceipt RemoveSurface(SurfaceRemoveCommand command) => Apply(session => session.RemoveSurface(command));

    public Guid SurfaceId(string? name)
    {
        RequireProject();
        return _commands.Surfaces.SingleOrDefault(item => item.Name.Equals(name, StringComparison.OrdinalIgnoreCase))?.Id
            ?? throw new ArgumentException("Select an existing surface.");
    }

    public Guid NodeSetId(string? name)
    {
        RequireProject();
        return _commands.NodeSets.SingleOrDefault(item => item.Name.Equals(name, StringComparison.OrdinalIgnoreCase))?.Id
            ?? throw new ArgumentException("Select an existing node set.");
    }

    public Guid MaterialId(string? name)
    {
        RequireProject();
        return _commands.Materials.SingleOrDefault(item => item.Name.Equals(name, StringComparison.OrdinalIgnoreCase))?.Id
            ?? throw new ArgumentException("Select an existing material.");
    }

    public void Commit(string candidate, string? artifactKind = null, string? artifactSourcePath = null, string? artifactFileName = null)
    {
        Touch();
        _pendingReadOnly = null;
        _pendingArtifactSource = !string.IsNullOrWhiteSpace(artifactKind) && !string.IsNullOrWhiteSpace(artifactSourcePath)
            ? (artifactKind, artifactSourcePath, artifactFileName ?? "")
            : null;
        try
        {
            _commands.Commit(candidate);
            if (!string.Equals(artifactKind, DurableArtifactStore.KindResultFrd, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(artifactKind, DurableArtifactStore.KindResultDat, StringComparison.OrdinalIgnoreCase))
            {
                ClearActiveResultSetSelection();
            }
            InvalidateScene();
        }
        finally { _pendingArtifactSource = null; }
    }

    private void ClearActiveResultSetSelection()
    {
        if (_manifest.ActiveResultSetId == null) return;
        _manifest = _store.SaveResultSets(OwnerId, ProjectId, _manifest.ResultSets ?? [], null);
    }

    internal async Task<ResultSessionAccess?> CommitReadOnlyAsync(string candidate, string dotnet, string server,
                                                                 CancellationToken stop, string? sourceFileName = null)
    {
        Touch();
        var archive = AnalysisArchive.Describe(candidate);
        bool indexed = archive.Payloads.Contains("results.bin", StringComparer.Ordinal);
        if (!archive.Payloads.Contains("model.mesh", StringComparer.Ordinal) ||
            !indexed && archive.Payloads.Contains("results.frd", StringComparer.Ordinal))
            throw new WorkspaceException(400, "Large PMAs need a portable external mesh and either indexed binary results or no field results.");
        await _hostStore.EnsureRendererCapacityAsync(this, stop);
        var trial = await RendererHost.StartWorkspaceAsync(dotnet, server, ScratchDirectory, indexedResults: true, stop,
            ResultCacheDirectory());
        bool accepted = false;
        try
        {
            var geometry = await trial.PublishAsync(candidate, stop);
            var summary = trial.ModelSummary ?? throw new InvalidDataException("Missing prepared geometry.");
            ResultField[] fields = indexed ? trial.ListResultFields(candidate, stop) : [];
            stop.ThrowIfCancellationRequested();
            _pendingReadOnly = new DurableReadOnlyMetadata(summary, fields);
            _pendingArtifactSource = null;
            try { _commands.CommitValidatedSnapshot(candidate); }
            finally { _pendingReadOnly = null; }
            var previous = Renderer;
            Renderer = trial;
            accepted = true;
            InvalidateScene(clearResults: false);
            Scene = geometry;
            _sceneRequest = new(Revision);
            trial.StoreAcceptedResults(stop);
            if (previous != null) await RetireRenderer(previous);
            return trial.ResultAccess;
        }
        finally { if (!accepted) await RetireRenderer(trial); }
    }

    public void PushJournalSuppression() => Interlocked.Increment(ref _journalSuppressionDepth);
    public void PopJournalSuppression() => Interlocked.Decrement(ref _journalSuppressionDepth);
    public bool IsJournalSuppressed => Volatile.Read(ref _journalSuppressionDepth) > 0;

    public void RecordJournalIfAllowed(string actor, string kind, string summary, int revBefore, int revAfter, string pythonCode)
    {
        if (IsJournalSuppressed) return;
        Journal.Record(actor, kind, summary, revBefore, revAfter, pythonCode);
    }

    public void RecordEditToJournal(EditRequest edit, int revBefore, int revAfter, string actor = "ui")
    {
        if (IsJournalSuppressed || revAfter <= revBefore) return;
        string S(string? v) => DurableProjectJournalStore.PyStr(v);
        string N(double? v) => DurableProjectJournalStore.PyNum(v ?? 0);
        string py = edit.Action switch
        {
            "material-add" => $"pmx.model.materials.add({S(edit.Name)}, [pmx.create.elastic({N(edit.E)}, {N(edit.Nu)})])",
            "material-density-save" => $"pmx.model.materials.replace({S(edit.Name)}, properties=[pmx.create.elastic({N(edit.E)}, {N(edit.Nu)}){(edit.Density.HasValue ? $", pmx.create.density({N(edit.Density)})" : "")}])",
            "material-remove" => $"pmx.model.materials.remove([{S(edit.Name)}])",
            "boundary-add" when string.Equals(edit.BoundaryKind, "Fixed", StringComparison.OrdinalIgnoreCase) =>
                $"pmx.model.steps[{S(edit.Step)}].bcs.add_fixed({S(edit.Name)}, pmx.create.region('NodeSetName', {S(edit.Region)}))",
            "support-add" => $"pmx.model.steps[{S(edit.Step)}].bcs.add_fixed({S(edit.Name)}, pmx.create.region('NodeSetName', {S(edit.Region)}))",
            "force-add" => $"pmx.model.steps[{S(edit.Step)}].loads.add_concentrated_force({S(edit.Name)}, pmx.create.region('NodeSetName', {S(edit.Region)}), f1={N(edit.F1)}, f2={N(edit.F2)}, f3={N(edit.F3)})",
            "pressure-add" => $"pmx.model.steps[{S(edit.Step)}].loads.add_pressure({S(edit.Name)}, pmx.create.region('SurfaceName', {S(edit.Region)}), {N(edit.Magnitude)})",
            "gravity-add" => $"pmx.model.steps[{S(edit.Step)}].loads.add_gravity({S(edit.Name)}, pmx.create.region('ElementSetName', {S(edit.Region)}), f1={N(edit.A1)}, f2={N(edit.A2)}, f3={N(edit.A3)})",
            "step-add" => $"pmx.model.steps.add_static({S(edit.StepSettings?.Name ?? edit.Name)})",
            _ => $"# UI action '{edit.Action}' on '{edit.Name ?? edit.Step ?? "model"}'"
        };
        Journal.Record(actor, "edit", $"UI {edit.Action} ({edit.Name ?? edit.Step ?? "model"})", revBefore, revAfter, py);
    }

    public void MoveHistory(bool redo)
    {
        Touch();
        _commands.MoveHistory(redo);
        Journal.SyncUndoRedo(redo, Revision);
        ClearActiveResultSetSelection();
        InvalidateScene();
    }

    private void InvalidateScene(bool clearResults = true)
    {
        _readProject = null;
        _effectiveResultProject = null;
        _description = null;
        _fields = null;
        _sceneRequest = null;
        Scene = null;
        if (clearResults) Renderer?.ClearResultSession();
        foreach (Guid id in _readOnlySnapshots.Keys.Where(id => !_commands.RetainsSnapshotId(id)).ToArray())
            _readOnlySnapshots.Remove(id);
    }

    public async Task<RendererSceneSummary> PublishAsync(string dotnet, string server, SceneRequest request, CancellationToken stop)
    {
        Touch();
        string path = RequireProject();
        if (request.Revision != Revision) throw new WorkspaceException(409, "The project changed. Refresh before displaying results.");
        if (Scene != null && _sceneRequest == request) return Scene;
        ResultField? field = null;
        if (request.Field is int index)
        {
            var fields = Fields();
            if (index < 0 || index >= fields.Length) throw new WorkspaceException(400, "Select an existing result field.");
            field = fields[index];
        }
        if (!double.IsFinite(request.DeformationScale) || Math.Abs(request.DeformationScale) > 1_000_000 ||
            field == null && request.DeformationScale != 0)
            throw new WorkspaceException(400, "Choose a result field and a finite deformation scale within ±1000000.");
        if (Renderer is { } previous && previous.RequiresIndexedResults != IsReadOnly)
        {
            Renderer = null;
            await RetireRenderer(previous);
        }
        if (Renderer == null)
        {
            await _hostStore.EnsureRendererCapacityAsync(this, stop);
            Renderer = await RendererHost.StartWorkspaceAsync(dotnet, server, ScratchDirectory, IsReadOnly, stop,
                ResultCacheDirectory());
        }
        _sceneRequest = null;
        ReopenedStaticProject? resultOverride = !IsReadOnly && field != null &&
            (_manifest.ActiveResultSetId != null || !_postProcessing.IsDefault)
            ? EffectiveResultProject()
            : null;
        PostProcessingState? postOverride = !IsReadOnly && field != null && !_postProcessing.IsDefault
            ? _postProcessing
            : null;
        Scene = await Renderer.PublishAsync(path, stop, field, request.DeformationScale, reuseResultGeometry: true,
            postProcessing: postOverride, resultProjectOverride: resultOverride);
        _sceneRequest = request;
        return Scene;
    }

    public void Edit(EditRequest edit, string candidate)
    {
        Touch();
        string source = RequireProject();
        string Required(string? value) => !string.IsNullOrWhiteSpace(value) ? value : throw new ArgumentException("Complete all required fields.");
        double Number(double? value) => value ?? throw new ArgumentException("Enter the required numeric value.");
        try
        {
            switch (edit.Action)
            {
                case "material-density-save": ProjectMaterials.SaveElasticDensityCopy(source, candidate, Required(edit.Name), Number(edit.E), Number(edit.Nu), edit.Density); break;
                case "material-plastic-save":
                {
                    if (!Enum.TryParse<CaeModel.PlasticHardening>(edit.Hardening ?? "Isotropic", true, out var hardening))
                        throw new ArgumentException("Choose Isotropic, Kinematic or Combined hardening.");
                    ProjectMaterials.SavePlasticityCopy(source, candidate, Required(edit.Name), hardening, edit.PlasticPoints ?? throw new ArgumentException("Enter at least one plasticity row."));
                    break;
                }
                case "material-plastic-remove": ProjectMaterials.RemovePlasticityCopy(source, candidate, Required(edit.Name)); break;
                case "amplitude-add": ProjectAmplitudes.AddCopy(source, candidate, new(Required(edit.Name), Required(edit.TimeSpan), Number(edit.ShiftX), Number(edit.ShiftY), edit.Points ?? throw new ArgumentException("Enter tabular points."))); break;
                case "amplitude-save": ProjectAmplitudes.SaveCopy(source, candidate, Required(edit.Name), new(edit.NewName ?? Required(edit.Name), Required(edit.TimeSpan), Number(edit.ShiftX), Number(edit.ShiftY), edit.Points ?? throw new ArgumentException("Enter tabular points."))); break;
                case "amplitude-rename": ProjectAmplitudes.RenameCopy(source, candidate, Required(edit.Name), Required(edit.NewName)); break;
                case "amplitude-remove": ProjectAmplitudes.RemoveCopy(source, candidate, Required(edit.Name)); break;
                case "amplitude-assign": ProjectAmplitudes.AssignCopy(source, candidate, Required(edit.Step), Required(edit.Name), Required(edit.TargetKind), Required(edit.AmplitudeName)); break;
                case "boundary-add": ProjectSupportEditing.AddCopy(source, candidate, Required(edit.Step), new(Required(edit.Name), Required(edit.Region), Required(edit.BoundaryKind), edit.Dofs, edit.CoordinateSystem)); break;
                case "boundary-save": ProjectSupportEditing.SaveCopy(source, candidate, Required(edit.Step), Required(edit.Name), new(edit.NewName ?? Required(edit.Name), Required(edit.Region), Required(edit.BoundaryKind), edit.Dofs, edit.CoordinateSystem)); break;
                case "boundary-rename": ProjectSupportEditing.RenameCopy(source, candidate, Required(edit.Step), Required(edit.Name), Required(edit.NewName)); break;
                case "boundary-active": ProjectSupportEditing.SetActiveCopy(source, candidate, Required(edit.Step), Required(edit.Name), edit.Active ?? throw new ArgumentException("Choose active/inactive.")); break;
                case "boundary-remove": ProjectSupportEditing.RemoveCopy(source, candidate, Required(edit.Step), Required(edit.Name)); break;
                case "support-add": ProjectSupportEditing.AddCopy(source, candidate, Required(edit.Step), new(Required(edit.Name), Required(edit.Region), "Fixed")); break;
                case "force-add": ProjectLoads.AddCopy(source, candidate, Required(edit.Step), Required(edit.Name), Required(edit.Region), ForceLoadCreationKind.ConcentratedForce, Number(edit.F1), Number(edit.F2), Number(edit.F3)); break;
                case "rp-force-add": ProjectLoads.AddCopy(source, candidate, Required(edit.Step), Required(edit.Name), Required(edit.Region), ForceLoadCreationKind.ReferencePointForce, Number(edit.F1), Number(edit.F2), Number(edit.F3)); break;
                case "traction-add": ProjectLoads.AddCopy(source, candidate, Required(edit.Step), Required(edit.Name), Required(edit.Region), ForceLoadCreationKind.SurfaceTraction, Number(edit.F1), Number(edit.F2), Number(edit.F3)); break;
                case "force-save": ProjectLoads.SaveForceCopy(source, candidate, Required(edit.Step), Required(edit.Name), Number(edit.F1), Number(edit.F2), Number(edit.F3)); break;
                case "force-rename": ProjectLoads.RenameCopy(source, candidate, Required(edit.Step), Required(edit.Name), Required(edit.NewName)); break;
                case "force-active": ProjectLoads.SetActiveCopy(source, candidate, Required(edit.Step), Required(edit.Name), edit.Active ?? throw new ArgumentException("Choose active/inactive.")); break;
                case "force-remove": ProjectLoads.RemoveCopy(source, candidate, Required(edit.Step), Required(edit.Name)); break;
                case "pressure-add": ProjectPressures.AddCopy(source, candidate, Required(edit.Step), Required(edit.Name), Required(edit.Region), Number(edit.Magnitude)); break;
                case "pressure-save": ProjectPressures.SaveMagnitudeCopy(source, candidate, Required(edit.Step), Required(edit.Name), Number(edit.Magnitude)); break;
                case "pressure-active": ProjectPressures.SetActiveCopy(source, candidate, Required(edit.Step), Required(edit.Name), edit.Active ?? throw new ArgumentException("Choose active/inactive.")); break;
                case "pressure-remove": ProjectPressures.RemoveCopy(source, candidate, Required(edit.Step), Required(edit.Name)); break;
                case "gravity-add": ProjectGravity.AddCopy(source, candidate, Required(edit.Step), Required(edit.Name), Required(edit.Region), Number(edit.A1), Number(edit.A2), Number(edit.A3)); break;
                case "gravity-save": ProjectGravity.SaveCopy(source, candidate, Required(edit.Step), Required(edit.Name), Number(edit.A1), Number(edit.A2), Number(edit.A3)); break;
                case "gravity-active": ProjectGravity.SetActiveCopy(source, candidate, Required(edit.Step), Required(edit.Name), edit.Active ?? throw new ArgumentException("Choose active/inactive.")); break;
                case "gravity-remove": ProjectGravity.RemoveCopy(source, candidate, Required(edit.Step), Required(edit.Name)); break;
                case "centrifugal-add": ProjectCentrifugal.AddCopy(source, candidate, Required(edit.Step), Required(edit.Name), Required(edit.Region), Number(edit.X), Number(edit.Y), Number(edit.Z), Number(edit.N1), Number(edit.N2), Number(edit.N3), Number(edit.RotationalSpeed)); break;
                case "centrifugal-save": ProjectCentrifugal.SaveCopy(source, candidate, Required(edit.Step), Required(edit.Name), Number(edit.X), Number(edit.Y), Number(edit.Z), Number(edit.N1), Number(edit.N2), Number(edit.N3), Number(edit.RotationalSpeed)); break;
                case "centrifugal-active": ProjectCentrifugal.SetActiveCopy(source, candidate, Required(edit.Step), Required(edit.Name), edit.Active ?? throw new ArgumentException("Choose active/inactive.")); break;
                case "centrifugal-remove": ProjectCentrifugal.RemoveCopy(source, candidate, Required(edit.Step), Required(edit.Name)); break;
                case "rp-add": ProjectReferencePoints.AddCopy(source, candidate, new(Required(edit.Name), Number(edit.X), Number(edit.Y), Number(edit.Z))); break;
                case "rp-save": ProjectReferencePoints.SaveCopy(source, candidate, Required(edit.Name), new(edit.NewName ?? Required(edit.Name), Number(edit.X), Number(edit.Y), Number(edit.Z))); break;
                case "rp-rename": ProjectReferencePoints.RenameCopy(source, candidate, Required(edit.Name), Required(edit.NewName)); break;
                case "rp-remove": ProjectReferencePoints.RemoveCopy(source, candidate, Required(edit.Name)); break;
                case "constraint-tie-add": ProjectConstraints.AddTieCopy(source, candidate, new(Required(edit.Name), Required(edit.MasterSurface), Required(edit.SlaveSurface), edit.PositionTolerance, edit.Adjust ?? true)); break;
                case "constraint-tie-save": ProjectConstraints.SaveTieCopy(source, candidate, Required(edit.Name), new(edit.NewName ?? Required(edit.Name), Required(edit.MasterSurface), Required(edit.SlaveSurface), edit.PositionTolerance, edit.Adjust ?? true)); break;
                case "constraint-rigid-add": ProjectConstraints.AddRigidBodyCopy(source, candidate, new(Required(edit.Name), Required(edit.ReferencePoint), Required(edit.RegionType), Required(edit.Region))); break;
                case "constraint-rigid-save": ProjectConstraints.SaveRigidBodyCopy(source, candidate, Required(edit.Name), new(edit.NewName ?? Required(edit.Name), Required(edit.ReferencePoint), Required(edit.RegionType), Required(edit.Region))); break;
                case "constraint-spring-add": ProjectConstraints.AddSpringCopy(source, candidate, new(Required(edit.Name), Required(edit.Region), edit.StiffnessPerArea ?? false, Number(edit.K1), Number(edit.K2), Number(edit.K3))); break;
                case "constraint-spring-save": ProjectConstraints.SaveSpringCopy(source, candidate, Required(edit.Name), new(edit.NewName ?? Required(edit.Name), Required(edit.Region), edit.StiffnessPerArea ?? false, Number(edit.K1), Number(edit.K2), Number(edit.K3))); break;
                case "constraint-rename": ProjectConstraints.RenameCopy(source, candidate, Required(edit.Name), Required(edit.NewName)); break;
                case "constraint-active": ProjectConstraints.SetActiveCopy(source, candidate, Required(edit.Name), edit.Active ?? throw new ArgumentException("Choose active/inactive.")); break;
                case "constraint-remove": ProjectConstraints.RemoveCopy(source, candidate, Required(edit.Name)); break;
                case "interaction-add": ProjectContacts.AddInteractionCopy(source, candidate, new(Required(edit.Name), edit.BehaviorType ?? "Hard", edit.K ?? 1e12, edit.C0, edit.P0 ?? 1, edit.Sinf ?? 1, edit.Points, edit.FrictionCoefficient, edit.StickSlope)); break;
                case "interaction-save": ProjectContacts.SaveInteractionCopy(source, candidate, Required(edit.Name), new(edit.NewName ?? Required(edit.Name), edit.BehaviorType ?? "Hard", edit.K ?? 1e12, edit.C0, edit.P0 ?? 1, edit.Sinf ?? 1, edit.Points, edit.FrictionCoefficient, edit.StickSlope)); break;
                case "interaction-rename": ProjectContacts.RenameInteractionCopy(source, candidate, Required(edit.Name), Required(edit.NewName)); break;
                case "interaction-remove": ProjectContacts.RemoveInteractionCopy(source, candidate, Required(edit.Name)); break;
                case "contact-pair-add": ProjectContacts.AddPairCopy(source, candidate, new(Required(edit.Name), Required(edit.SurfaceInteraction), edit.Method ?? "SurfaceToSurface", edit.SmallSliding ?? false, edit.Adjust ?? false, edit.AdjustmentSize, Required(edit.MasterSurface), Required(edit.SlaveSurface))); break;
                case "contact-pair-save": ProjectContacts.SavePairCopy(source, candidate, Required(edit.Name), new(edit.NewName ?? Required(edit.Name), Required(edit.SurfaceInteraction), edit.Method ?? "SurfaceToSurface", edit.SmallSliding ?? false, edit.Adjust ?? false, edit.AdjustmentSize, Required(edit.MasterSurface), Required(edit.SlaveSurface))); break;
                case "contact-pair-rename": ProjectContacts.RenamePairCopy(source, candidate, Required(edit.Name), Required(edit.NewName)); break;
                case "contact-pair-active": ProjectContacts.SetPairActiveCopy(source, candidate, Required(edit.Name), edit.Active ?? throw new ArgumentException("Choose active/inactive.")); break;
                case "contact-pair-remove": ProjectContacts.RemovePairCopy(source, candidate, Required(edit.Name)); break;
                case "field-output-add": ProjectFieldOutputs.AddCopy(source, candidate, Required(edit.Step), edit.FieldOutputSettings ?? throw new ArgumentException("Enter field output settings.")); break;
                case "field-output-save": ProjectFieldOutputs.SaveCopy(source, candidate, Required(edit.Step), Required(edit.Name), edit.FieldOutputSettings ?? throw new ArgumentException("Enter field output settings.")); break;
                case "field-output-duplicate": ProjectFieldOutputs.DuplicateCopy(source, candidate, Required(edit.Step), Required(edit.Name), Required(edit.NewName)); break;
                case "field-output-active": ProjectFieldOutputs.SetActiveCopy(source, candidate, Required(edit.Step), Required(edit.Name), edit.Active ?? throw new ArgumentException("Choose active/inactive.")); break;
                case "field-output-propagate": ProjectFieldOutputs.PropagateCopy(source, candidate, Required(edit.Step), Required(edit.Name)); break;
                case "field-output-remove": ProjectFieldOutputs.RemoveCopy(source, candidate, Required(edit.Step), Required(edit.Name)); break;
                case "history-output-add": ProjectHistoryOutputs.AddCopy(source, candidate, Required(edit.Step), edit.HistoryOutputSettings ?? throw new ArgumentException("Enter history output settings.")); break;
                case "history-output-save": ProjectHistoryOutputs.SaveCopy(source, candidate, Required(edit.Step), Required(edit.Name), edit.HistoryOutputSettings ?? throw new ArgumentException("Enter history output settings.")); break;
                case "history-output-duplicate": ProjectHistoryOutputs.DuplicateCopy(source, candidate, Required(edit.Step), Required(edit.Name), Required(edit.NewName)); break;
                case "history-output-active": ProjectHistoryOutputs.SetActiveCopy(source, candidate, Required(edit.Step), Required(edit.Name), edit.Active ?? throw new ArgumentException("Choose active/inactive.")); break;
                case "history-output-propagate": ProjectHistoryOutputs.PropagateCopy(source, candidate, Required(edit.Step), Required(edit.Name)); break;
                case "history-output-remove": ProjectHistoryOutputs.RemoveCopy(source, candidate, Required(edit.Step), Required(edit.Name)); break;
                case "step-add": ProjectSteps.AddCopy(source, candidate, edit.StepSettings ?? new StaticStepSettings(Required(edit.Name)), edit.CopyPrevious ?? false); break;
                case "step-save": ProjectSteps.SaveCopy(source, candidate, Required(edit.Step), edit.StepSettings ?? throw new ArgumentException("Enter step settings.")); break;
                case "step-duplicate": ProjectSteps.DuplicateCopy(source, candidate, Required(edit.Step), Required(edit.NewName)); break;
                case "step-active": ProjectSteps.SetActiveCopy(source, candidate, Required(edit.Step), edit.Active ?? throw new ArgumentException("Choose active/inactive.")); break;
                case "step-remove": ProjectSteps.RemoveCopy(source, candidate, Required(edit.Step)); break;
                case "step-copy-conditions": ProjectSteps.CopyConditionsCopy(source, candidate, Required(edit.Step), Required(edit.TargetStep)); break;
                case "nodeset-duplicate": ProjectNodeSets.DuplicateCopy(source, candidate, Required(edit.Name), Required(edit.NewName)); break;
                case "elementset-duplicate": ProjectElementSets.DuplicateCopy(source, candidate, Required(edit.Name), Required(edit.NewName)); break;
                case "surface-duplicate": ProjectSurfaces.DuplicateCopy(source, candidate, Required(edit.Name), Required(edit.NewName)); break;
                case "part-active": ProjectParts.SetActiveCopy(source, candidate, Required(edit.Name), edit.Active ?? throw new ArgumentException("Choose active/inactive.")); break;
                case "part-rename": ProjectParts.RenameCopy(source, candidate, Required(edit.Name), Required(edit.NewName)); break;
                case "cs-add": ProjectCoordinateSystems.AddCopy(source, candidate, new(Required(edit.Name), edit.CsType ?? "Rectangular", Number(edit.X1), Number(edit.Y1), Number(edit.Z1), Number(edit.X2), Number(edit.Y2), Number(edit.Z2), Number(edit.X3), Number(edit.Y3), Number(edit.Z3))); break;
                case "cs-save": ProjectCoordinateSystems.SaveCopy(source, candidate, Required(edit.Name), new(edit.NewName ?? Required(edit.Name), edit.CsType ?? "Rectangular", Number(edit.X1), Number(edit.Y1), Number(edit.Z1), Number(edit.X2), Number(edit.Y2), Number(edit.Z2), Number(edit.X3), Number(edit.Y3), Number(edit.Z3))); break;
                case "cs-rename": ProjectCoordinateSystems.RenameCopy(source, candidate, Required(edit.Name), Required(edit.NewName)); break;
                case "cs-active": ProjectCoordinateSystems.SetActiveCopy(source, candidate, Required(edit.Name), edit.Active ?? throw new ArgumentException("Choose active/inactive.")); break;
                case "cs-remove": ProjectCoordinateSystems.RemoveCopy(source, candidate, Required(edit.Name)); break;
                case "mesh-transform": ProjectMeshMaintenance.TransformCopy(source, candidate, new(
                    Required(edit.Operation), edit.Parts ?? (string.IsNullOrWhiteSpace(edit.Name) ? [] : [edit.Name]),
                    edit.Copy ?? false,
                    edit.Dx ?? 0, edit.Dy ?? 0, edit.Dz ?? 0,
                    edit.X ?? 0, edit.Y ?? 0, edit.Z ?? 0,
                    edit.N1 ?? 0, edit.N2 ?? 0, edit.N3 ?? 1,
                    edit.AngleDeg ?? 0,
                    edit.ScaleX ?? 1, edit.ScaleY ?? 1, edit.ScaleZ ?? 1)); break;
                case "mesh-delete-elements": ProjectMeshMaintenance.DeleteElementsCopy(source, candidate, edit.Elements ?? throw new ArgumentException("Select at least one element to delete.")); break;
                case "mesh-inverted-set": ProjectMeshMaintenance.CreateInvertedElementSetCopy(source, candidate, Required(edit.Name)); break;
                case "material-properties-save": ProjectMaterialProperties.SavePropertiesCopy(source, candidate, Required(edit.Name), edit.MaterialProperties ?? throw new ArgumentException("Provide material property tables.")); break;
                case "model-properties-save": ProjectMaterialProperties.SaveModelPropertiesCopy(source, candidate, edit.AbsoluteZero, edit.StefanBoltzmann, edit.NewtonGravity); break;
                case "analysis-step-add": ProjectAnalysisDefinitions.AddStepCopy(source, candidate, edit.AnalysisStepSettings ?? throw new ArgumentException("Provide analysis step settings."), edit.CopyPrevious ?? false); break;
                case "analysis-step-save": ProjectAnalysisDefinitions.SaveStepCopy(source, candidate, Required(edit.Step), edit.AnalysisStepSettings ?? throw new ArgumentException("Provide analysis step settings.")); break;
                case "analysis-step-duplicate": ProjectAnalysisDefinitions.DuplicateStepCopy(source, candidate, Required(edit.Step), Required(edit.NewName)); break;
                case "analysis-step-active": ProjectAnalysisDefinitions.SetStepActiveCopy(source, candidate, Required(edit.Step), edit.Active ?? throw new ArgumentException("Choose active/inactive.")); break;
                case "analysis-step-remove": ProjectAnalysisDefinitions.RemoveStepCopy(source, candidate, Required(edit.Step)); break;
                case "initial-temp-add": ProjectAnalysisDefinitions.AddInitialTemperatureCopy(source, candidate, Required(edit.Name), Required(edit.Region), edit.RegionType ?? "NodeSetName", Number(edit.Temperature)); break;
                case "initial-temp-save": ProjectAnalysisDefinitions.SaveInitialTemperatureCopy(source, candidate, Required(edit.Name), edit.NewName ?? Required(edit.Name), Required(edit.Region), edit.RegionType ?? "NodeSetName", Number(edit.Temperature)); break;
                case "initial-temp-active": ProjectAnalysisDefinitions.SetInitialTemperatureActiveCopy(source, candidate, Required(edit.Name), edit.Active ?? throw new ArgumentException("Choose active/inactive.")); break;
                case "initial-temp-remove": ProjectAnalysisDefinitions.RemoveInitialTemperatureCopy(source, candidate, Required(edit.Name)); break;
                case "defined-temp-add": ProjectAnalysisDefinitions.AddDefinedTemperatureCopy(source, candidate, Required(edit.Step), Required(edit.Name), Required(edit.Region), edit.RegionType ?? "NodeSetName", Number(edit.Temperature), edit.AmplitudeName); break;
                case "defined-temp-save": ProjectAnalysisDefinitions.SaveDefinedTemperatureCopy(source, candidate, Required(edit.Step), Required(edit.Name), edit.NewName ?? Required(edit.Name), Required(edit.Region), edit.RegionType ?? "NodeSetName", Number(edit.Temperature), edit.AmplitudeName); break;
                case "defined-temp-active": ProjectAnalysisDefinitions.SetDefinedTemperatureActiveCopy(source, candidate, Required(edit.Step), Required(edit.Name), edit.Active ?? throw new ArgumentException("Choose active/inactive.")); break;
                case "defined-temp-remove": ProjectAnalysisDefinitions.RemoveDefinedTemperatureCopy(source, candidate, Required(edit.Step), Required(edit.Name)); break;
                case "temp-bc-add": ProjectAnalysisDefinitions.AddTemperatureBCCopy(source, candidate, Required(edit.Step), Required(edit.Name), Required(edit.Region), edit.RegionType ?? "NodeSetName", Number(edit.Temperature), edit.AmplitudeName); break;
                case "temp-bc-save": ProjectAnalysisDefinitions.SaveTemperatureBCCopy(source, candidate, Required(edit.Step), Required(edit.Name), edit.NewName ?? Required(edit.Name), Required(edit.Region), edit.RegionType ?? "NodeSetName", Number(edit.Temperature), edit.AmplitudeName); break;
                case "temp-bc-active": ProjectAnalysisDefinitions.SetTemperatureBCActiveCopy(source, candidate, Required(edit.Step), Required(edit.Name), edit.Active ?? throw new ArgumentException("Choose active/inactive.")); break;
                case "temp-bc-remove": ProjectAnalysisDefinitions.RemoveTemperatureBCCopy(source, candidate, Required(edit.Step), Required(edit.Name)); break;
                case "thermal-load-add": ProjectAnalysisDefinitions.AddThermalLoadCopy(source, candidate, Required(edit.Step), edit.ThermalLoadSettings ?? throw new ArgumentException("Provide thermal load settings.")); break;
                case "thermal-load-save": ProjectAnalysisDefinitions.SaveThermalLoadCopy(source, candidate, Required(edit.Step), Required(edit.Name), edit.ThermalLoadSettings ?? throw new ArgumentException("Provide thermal load settings.")); break;
                case "thermal-load-active": ProjectAnalysisDefinitions.SetThermalLoadActiveCopy(source, candidate, Required(edit.Step), Required(edit.Name), edit.Active ?? throw new ArgumentException("Choose active/inactive.")); break;
                case "thermal-load-remove": ProjectAnalysisDefinitions.RemoveThermalLoadCopy(source, candidate, Required(edit.Step), Required(edit.Name)); break;
                default: throw new ArgumentException("This editor is not available in the browser yet.");
            }
        }
        catch (Exception error) when (error is ArgumentException or NotSupportedException)
        {
            throw new WorkspaceException(400, error.Message);
        }
    }

    internal async Task RetireRendererAsync()
    {
        if (Renderer is { } current)
        {
            Renderer = null;
            Scene = null;
            _sceneRequest = null;
            await RetireRenderer(current);
        }
    }

    /// <summary>Stops runtime child processes and clears volatile caches without deleting durable project state.</summary>
    public async Task RetireAsync()
    {
        await RetireRendererAsync();
        _readProject = null;
        _description = null;
        _fields = null;
        _sceneRequest = null;
    }

    public async ValueTask DisposeAsync() => await RetireAsync();

    private StoredBlob StoreSnapshotBlob(string candidate)
    {
        long length = new FileInfo(candidate).Length;
        string sha = DurableArtifactStore.ComputeSha256(candidate);
        if (!_store.Artifacts.TryGetVerifiedPath(sha, out _, out _))
            _store.EnsureCanFitAdditionalBytes(OwnerId, length);
        return _store.Artifacts.StoreFile(candidate);
    }

    private DurableArtifactRecord? StorePendingArtifact(int committedRevision)
    {
        if (_pendingArtifactSource is not { } pending || !File.Exists(pending.SourcePath))
            return null;
        long length = new FileInfo(pending.SourcePath).Length;
        string sha = DurableArtifactStore.ComputeSha256(pending.SourcePath);
        if (!_store.Artifacts.TryGetVerifiedPath(sha, out _, out _))
            _store.EnsureCanFitAdditionalBytes(OwnerId, length);
        var blob = _store.Artifacts.StoreFile(pending.SourcePath);
        string fallback = pending.Kind == DurableArtifactStore.KindResultFrd ? "results.frd" : "source.dat";
        string safeName = DurableArtifactStore.SanitizeFileName(pending.FileName, fallback);
        return new DurableArtifactRecord(Guid.NewGuid(), pending.Kind, safeName, blob.Sha256, blob.ByteLength,
            committedRevision, DateTimeOffset.UtcNow);
    }

    private void PersistPublishedSession(DurableCommandSessionSnapshot nextSession)
    {
        var committedMap = _manifest.History.ToDictionary(item => item.SnapshotId);
        var nextReadOnly = new Dictionary<Guid, DurableReadOnlyMetadata>(_readOnlySnapshots);
        if (_pendingReadOnly != null && nextSession.Position >= 0 && nextSession.Position < nextSession.History.Length)
            nextReadOnly[nextSession.History[nextSession.Position].SnapshotId] = _pendingReadOnly;

        var historyEntries = nextSession.History.Select(item =>
        {
            if (committedMap.TryGetValue(item.SnapshotId, out var existing))
                return existing;
            nextReadOnly.TryGetValue(item.SnapshotId, out var ro);
            return new DurableRevisionEntry(item.SnapshotId, item.BlobSha256, item.ByteLength, item.CommandId,
                IsReadOnly: ro != null, ReadOnlyMetadata: ro, CommittedUtc: DateTimeOffset.UtcNow);
        }).ToArray();

        var nextArtifacts = new List<DurableArtifactRecord>(_artifacts);
        var artifact = StorePendingArtifact(nextSession.Revision);
        if (artifact != null)
            nextArtifacts.Add(artifact);

        var nextManifest = _manifest with
        {
            Revision = nextSession.Revision,
            Position = nextSession.Position,
            History = historyEntries,
            CompletedCommands = nextSession.CompletedCommands,
            Artifacts = nextArtifacts.ToArray(),
        };

        DurableProjectManifest committed;
        try
        {
            committed = _store.CommitManifest(OwnerId, nextManifest);
        }
        catch
        {
            // Clean up any staged snapshot/artifact blobs that were not committed to the manifest.
            _store.CollectGarbage(cleanStaging: false);
            throw;
        }
        _manifest = committed;
        _readOnlySnapshots.Clear();
        foreach (var entry in committed.History)
            if (entry.IsReadOnly && entry.ReadOnlyMetadata != null)
                _readOnlySnapshots[entry.SnapshotId] = entry.ReadOnlyMetadata;
        _artifacts.Clear();
        _artifacts.AddRange(committed.Artifacts);
    }

    public CompositeOverview CompositeOverview()
    {
        Touch();
        return ProjectComposites.ReadOverview(ReadProject().Model);
    }

    public OrientationGlyphTriad[] OrientationGlyphs(string? orientationName = null)
    {
        Touch();
        return ProjectComposites.ComputeOrientationGlyphs(ReadProject().Model, orientationName);
    }

    public CompositeLayersResult CompositeLayers()
    {
        Touch();
        var project = EffectiveResultProject();
        return ProjectAdvancedPostProcessing.ReadCompositeLayers(project, _postProcessing);
    }

    public T RunCompositeEdit<T>(Func<string, string, T> action)
    {
        Touch();
        string source = RequireProject();
        string candidate = NewPath();
        try
        {
            T result = action(source, candidate);
            Commit(candidate);
            return result;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or InvalidDataException or CaeGlobals.CaeException)
        {
            throw new WorkspaceException(400, ex.Message);
        }
        finally
        {
            if (File.Exists(candidate)) File.Delete(candidate);
        }
    }

    public void RunCompositeEdit(Action<string, string> action)
        => RunCompositeEdit<bool>((src, dst) => { action(src, dst); return true; });

    private string? ResultCacheDirectory()
        => (!IsLocalPilot || _store.Options.RequireAuthentication || _store.Options.IsolateResultCaches)
            ? _store.ProjectResultCacheDirectory(ProjectId)
            : null;

    private static async ValueTask RetireRenderer(RendererHost renderer)
    {
        try { await renderer.DisposeAsync(); }
        catch (Exception error) when (error is IOException or InvalidOperationException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { }
    }
}

public sealed record EditRequest(string Action, string? Name, string? Step = null, string? Region = null,
    int[]? Nodes = null, double? E = null, double? Nu = null, double? Density = null,
    string? Hardening = null, PlasticPoint[]? PlasticPoints = null,
    double? F1 = null, double? F2 = null, double? F3 = null,
    double? Magnitude = null, double? A1 = null, double? A2 = null, double? A3 = null,
    double? X = null, double? Y = null, double? Z = null,
    double? N1 = null, double? N2 = null, double? N3 = null, double? RotationalSpeed = null,
    string? MasterSurface = null, string? SlaveSurface = null, double? PositionTolerance = null, bool? Adjust = null,
    string? ReferencePoint = null, string? RegionType = null,
    bool? StiffnessPerArea = null, double? K1 = null, double? K2 = null, double? K3 = null,
    string? BehaviorType = null, double? K = null, double? C0 = null, double? P0 = null, double? Sinf = null,
    double? FrictionCoefficient = null, double? StickSlope = null,
    string? SurfaceInteraction = null, string? Method = null, bool? SmallSliding = null, double? AdjustmentSize = null,
    FieldOutputSettings? FieldOutputSettings = null, HistoryOutputSettings? HistoryOutputSettings = null,
    string? NewName = null, int[]? Elements = null, int[]? Faces = null, string? BoundaryKind = null, SupportDof[]? Dofs = null, string? TimeSpan = null, double? ShiftX = null, double? ShiftY = null,
    double[][]? Points = null, string? TargetKind = null, string? AmplitudeName = null,
    StaticStepSettings? StepSettings = null, bool? CopyPrevious = null, bool? Active = null, string? TargetStep = null,
    string? CoordinateSystem = null, string? CsType = null,
    double? X1 = null, double? Y1 = null, double? Z1 = null,
    double? X2 = null, double? Y2 = null, double? Z2 = null,
    double? X3 = null, double? Y3 = null, double? Z3 = null,
    string? Operation = null, string[]? Parts = null, bool? Copy = null,
    double? Dx = null, double? Dy = null, double? Dz = null, double? AngleDeg = null,
    double? ScaleX = null, double? ScaleY = null, double? ScaleZ = null,
    MaterialPropertyBundle? MaterialProperties = null,
    double? AbsoluteZero = null, double? StefanBoltzmann = null, double? NewtonGravity = null,
    AnalysisStepSettings? AnalysisStepSettings = null,
    double? Temperature = null,
    ThermalLoadSettings? ThermalLoadSettings = null);
public sealed record GeometryRemeshRequest(
    double MaxSize, double? MinSize = null, string? Algorithm = null,
    bool Optimize = false, bool SecondOrder = false,
    ProjectGmshSizeBox? SizeBox = null, ProjectGmshFaceSize? FaceSize = null,
    bool TransfiniteRecombine = false, int? TransfiniteDivisions = null, string? Mesher = null);

public sealed record GeometryTransformRequest(
    string Operation, int[]? VolumeTags = null, bool Copy = false,
    double Dx = 0, double Dy = 0, double Dz = 0,
    double OriginX = 0, double OriginY = 0, double OriginZ = 0,
    double AxisX = 0, double AxisY = 0, double AxisZ = 1,
    double AngleDeg = 0,
    double ScaleX = 1, double ScaleY = 1, double ScaleZ = 1,
    double? MaxSize = null, double? MinSize = null, string? Algorithm = null,
    bool? Optimize = null, bool? SecondOrder = null,
    bool TransfiniteRecombine = false, int? TransfiniteDivisions = null);

public sealed record GeometryEditRequest(
    string Operation, int[]? VolumeTags = null, int[]? ToolVolumeTags = null,
    double OriginX = 0, double OriginY = 0, double OriginZ = 0,
    double NormalX = 1, double NormalY = 0, double NormalZ = 0,
    double Tolerance = 1e-6, int? FaceTag = null,
    double Dx = 0, double Dy = 0, double Dz = 0,
    double AxisX = 0, double AxisY = 0, double AxisZ = 1,
    double AngleDeg = 90, int Layers = 4, bool Recombine = true,
    double? MaxSize = null, double? MinSize = null, string? Algorithm = null,
    bool? Optimize = null, bool? SecondOrder = null,
    bool TransfiniteRecombine = false, int? TransfiniteDivisions = null);

public sealed record SelectionIdsRequest(string Expression);
public sealed record SceneRequest(int Revision, int? Field = null, double DeformationScale = 0);
public sealed record AuthCredentialsRequest(string Username, string Password);
public sealed record ProjectCreateRequest(string? Name = null, bool Activate = true);
public sealed record ProjectRenameRequest(string Name);
public sealed record SelectionStateRequest(string? SelectedKey);
public sealed record ComplexSettingsRequest(string Type, double AngleDeg = 0);
public sealed record DerivedFieldReplaceRequest(string ExistingName, DerivedFieldDefinition Definition);
public sealed record DerivedRenameRequest(string OldName, string NewName);
public sealed record DerivedDuplicateRequest(string SourceName, string? CopyName = null);
public sealed record DerivedRemoveComponentsRequest(string FieldName, string[] Components);
public sealed record DerivedDeleteRequest(string Name);
public sealed record DerivedHistoryReplaceRequest(string ExistingName, DerivedHistoryDefinition Definition);
public sealed record HistoryJournalReplayRequest(HistoryCommandRecord[]? Journal = null);
public sealed record ResultSetRenameRequest(string Name);
public sealed record LaminaSaveRequest(string Name, double E1, double E2, double Nu12, double G12, double G13, double G23, double? Density = null);
public sealed record CompositeStrengthRequest(string MaterialName, double Xt, double Xc, double Yt, double Yc, double S12, double S23, double F12 = -0.5);
public sealed record CompositeStrengthDeleteRequest(string MaterialName);
public sealed record ParameterSaveRequest(string Name, string Value);
public sealed record ParameterDeleteRequest(string Name);
public sealed record ParameterRegenerateRequest(string Overrides);
public sealed record ShellElementTypeRequest(string[] Parts, string TopologyKind, string ElementType);
public sealed record ShellSectionAddRequest(string Name, string MaterialName, string RegionType, string RegionName, string Thickness, string? Offset = null, string? Angle = null);
public sealed record ShellSectionReplaceRequest(string ExistingName, string? NewName = null, string? MaterialName = null, string? RegionType = null, string? RegionName = null, string? Thickness = null, string? Offset = null, string? Angle = null);
public sealed record CompositeSectionAddRequest(string Name, string RegionType, string RegionName, CompositeLayerInput[] Layers, bool Symmetric = false, string? Offset = null);
public sealed record CompositeSectionReplaceRequest(string ExistingName, string? NewName = null, string? RegionType = null, string? RegionName = null, CompositeLayerInput[]? Layers = null, bool? Symmetric = null, string? Offset = null);
public sealed record CompositeSectionDeleteRequest(string Name);
public sealed record CompositeSectionActiveRequest(string Name, bool Active);
public sealed record OrientationAddRequest(string Name, string RegionType, string RegionName, string? CoordinateSystemName = null, string? ReferenceAxis = null, string? RotationAngleDeg = null, int? SymbolDensity = null);
public sealed record OrientationReplaceRequest(string ExistingName, string? RegionType = null, string? RegionName = null, string? CoordinateSystemName = null, string? ReferenceAxis = null, string? RotationAngleDeg = null, int? SymbolDensity = null);
public sealed record OrientationRenameRequest(string OldName, string NewName);
public sealed record OrientationDuplicateRequest(string SourceName, string? CopyName = null);
public sealed record OrientationActiveRequest(string Name, bool Active);
public sealed record OrientationDeleteRequest(string Name);
public sealed record DiscreteOrientationsXmlRequest(string XmlContent, string RegionType, string RegionName, string MaterialName, string? Prefix = null, bool Symmetric = false);
public sealed record PluginSaveRequest(WorkspacePluginDefinition Plugin, bool PinToActiveProject = false);
public sealed record PluginFromTemplateRequest(string TemplateId, string? CustomSlug = null, bool PinToActiveProject = false);
public sealed record PluginDuplicateRequest(string? NewSlug = null, string? NewName = null);
public sealed record PluginEnabledRequest(bool Enabled);
public sealed record PluginPinRequest(bool Pinned, Guid? ProjectId = null);
public sealed record PluginRunRequest(Dictionary<string, System.Text.Json.JsonElement>? Parameters = null, int? TimeoutSeconds = null);
public sealed record ApiTokenCreateRequest(string Name, string[]? Scopes = null, bool PinToActiveProject = false, int? ExpiresInDays = 90);
public sealed record CalculixLintRequest(string? InpText = null, bool UseActiveModel = true);
public sealed record CalculixDiagnoseRequest(string? LogText = null, string? StaText = null, string? CvgText = null);
public sealed record AgentThreadCreateRequest(string AgentTab = "api", string? Title = null, string? Goal = null);
public sealed record AgentThreadUpdateRequest(string? Title = null, string? Goal = null);
public sealed record AgentThreadPromotePluginRequest(string? Name = null, string? Slug = null, string? Description = null, bool PinToActiveProject = true);
public sealed record FatigueLoadPreviewRequest(FatigueSetup? Setup = null, int ComponentIndex = 0);
public sealed class WorkspaceException(int status, string message) : Exception(message) { public int Status { get; } = status; }
