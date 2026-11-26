using PrePoMax.Persistence;
using PrePoMax.Application;

namespace PrePoMax.Web;

public sealed class Workspace : IAsyncDisposable
{
    public readonly SemaphoreSlim Gate = new(1, 1);
    public string DirectoryPath { get; }
    public DateTimeOffset Expires { get; } = DateTimeOffset.UtcNow.AddHours(8);
    private readonly ProjectCommandSession _commands;
    private sealed record ReadOnlyProject(SceneModelSummary Summary, ResultField[] Fields);
    private readonly Dictionary<string, ReadOnlyProject> _readOnlyProjects = new(StringComparer.Ordinal);
    private ReadOnlyProject? ReadOnlySnapshot => ProjectPath is { } path && _readOnlyProjects.TryGetValue(path, out var value) ? value : null;
    public bool IsReadOnly => ReadOnlySnapshot != null;
    public string? ProjectPath => _commands.ProjectPath;
    public int Revision => _commands.Revision;
    public RendererHost? Renderer { get; private set; }
    public RendererSceneSummary? Scene { get; private set; }
    // Reuses the validated mesh and topology across picks within one project snapshot.
    private ReopenedStaticProject? _readProject;
    private object? _description;
    private ResultField[]? _fields;
    private SceneRequest? _sceneRequest;
    private ReopenedStaticProject ReadProject() => _readProject ??= StaticProjectArchive.Open(RequireProject());
    private ResultField[] Fields() => ReadOnlySnapshot?.Fields ?? (_fields ??= ProjectResults.List(ReadProject()));
    public ModelTreeSelection SelectObject(string key)
    {
        try { return ProjectModelTree.Select(ReadProject().Model, key); }
        catch (Exception error) when (error is ArgumentException or NotSupportedException)
        { throw new WorkspaceException(400, error.Message); }
    }
    public Workspace(string workRoot)
    {
        DirectoryPath = ProjectScratch.Create(workRoot, "prepomax-web-");
        _commands = new ProjectCommandSession(DirectoryPath);
    }

    /// <summary>Resolve a viewport selection to node IDs on the current snapshot. Read-only.</summary>
    public T Select<T>(Func<CaeMesh.FeMesh, T> resolve)
    {
        var mesh = ReadProject().Model.Mesh;
        // These services report path-free, user-actionable reasons; surface them instead of the generic rejection.
        try { return resolve(mesh); }
        catch (Exception error) when (error is ArgumentException or NotSupportedException) { throw new WorkspaceException(400, error.Message); }
    }

    public string RequireProject() => ProjectPath ?? throw new WorkspaceException(409, "Open or import a project first.");
    public string NewPath(string extension = ".pma") => Path.Combine(DirectoryPath, Guid.NewGuid().ToString("N") + extension);

    internal long ArchiveUploadLimit()
    {
        const long uploadLimit = 1024L * 1024 * 1024;
        const long historyLimit = 2L * 1024 * 1024 * 1024;
        long retained = Directory.EnumerateFiles(DirectoryPath, "*.pma").Sum(path => new FileInfo(path).Length);
        return Math.Clamp(historyLimit - retained, 0, uploadLimit);
    }

    public object AmplitudeDetail(string name) => new { revision = Revision, curve = ProjectAmplitudes.Detail(ReadProject().Model, name) };

    public object Describe()
    {
        if (ProjectPath == null) return new { revision = Revision, hasProject = false };
        if (_description != null) return _description;
        if (ReadOnlySnapshot is { } viewer)
            return _description = new
            {
                revision = Revision, hasProject = true, readOnly = true, summary = viewer.Summary, fields = viewer.Fields,
                canUndo = _commands.CanUndo, canRedo = _commands.CanRedo, currentCommandId = _commands.CurrentCommandId
            };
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
        return _description = new
        {
            revision = Revision, hasProject = true,
            summary = ProjectService.Inspect(project),
            tree = ProjectModelTree.Read(model),
            materials = ProjectMaterials.List(model).Select(item => new {
                id = identities[item.Name], item.Name, item.YoungsModulus, item.PoissonsRatio, item.Density
            }).ToArray(),
            materialIdentities,
            sections = sectionEditor.Sections.Select(item => new {
                id = sectionIds[item.Name], section = item.Name, item.Region, item.RegionType, item.Material, item.Active
            }).ToArray(),
            sectionIdentities,
            sectionRegions = sectionEditor.Regions,
            sectionEditingError = sectionEditor.EditingError,
            nodeSetIdentities,
            nodeSets = nodeSetEditor.Sets.Select(item => new { id = nodeSetIds[item.Name], item.Name, item.Nodes, item.MembershipLocked, item.Dependents }).ToArray(),
            nodeSetEditingError = nodeSetEditor.EditingError,
            elementSetIdentities,
            elementSets = ProjectElementSets.Read(model).Sets.Select(item => new {
                id = elementSetIds[item.Name], item.Name, item.Elements, item.CreatedFromParts, item.MembershipLocked, item.Dependents
            }).ToArray(),
            surfaceIdentities,
            surfaces = ProjectSurfaces.Read(model).Surfaces.Select(item => new { id = surfaceIds[item.Name], item.Name, item.Type, item.Faces, item.Nodes, item.Area, item.Dependents }).ToArray(),
            steps = ProjectSteps.List(model),
            stepEditingError = ProjectSteps.Read(model).EditingError,
            forces = ProjectLoads.List(model),
            supports = ProjectSupportEditing.List(model),
            amplitudes = ProjectAmplitudes.List(model),
            amplitudeTargets = ProjectAmplitudes.Targets(model),
            amplitudeEditingError = model.CalculixUserKeywords?.Count > 0 ? "Amplitude editing with positional user keywords requires remapping." : null,
            fields = Fields(),
            canUndo = _commands.CanUndo, canRedo = _commands.CanRedo,
            currentCommandId = _commands.CurrentCommandId,
        };
    }

    public object[] CommandHistory() => _commands.Commands;

    private TReceipt Apply<TReceipt>(Func<ProjectCommandSession, TReceipt> operation)
    {
        int before = Revision;
        var receipt = operation(_commands);
        if (Revision != before) InvalidateScene();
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

    public void Commit(string candidate)
    {
        _commands.Commit(candidate);
        InvalidateScene();
    }

    internal async Task<ResultSessionAccess?> CommitReadOnlyAsync(string candidate, string dotnet, string server,
                                                                 CancellationToken stop)
    {
        var archive = AnalysisArchive.Describe(candidate);
        bool indexed = archive.Payloads.Contains("results.bin", StringComparer.Ordinal);
        if (!archive.Payloads.Contains("model.mesh", StringComparer.Ordinal) ||
            !indexed && archive.Payloads.Contains("results.frd", StringComparer.Ordinal))
            throw new WorkspaceException(400, "Large PMAs need a portable external mesh and either indexed binary results or no field results.");
        var trial = await RendererHost.StartWorkspaceAsync(dotnet, server, DirectoryPath, indexedResults: true, stop);
        bool accepted = false;
        try
        {
            var geometry = await trial.PublishAsync(candidate, stop);
            var summary = trial.ModelSummary ?? throw new InvalidDataException("Missing prepared geometry.");
            ResultField[] fields = indexed ? trial.ListResultFields(candidate, stop) : [];
            stop.ThrowIfCancellationRequested();
            if (Expires <= DateTimeOffset.UtcNow) throw new WorkspaceException(401, "The workspace has expired.");
            _commands.CommitValidatedSnapshot(candidate);
            _readOnlyProjects[candidate] = new(summary, fields);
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

    public void MoveHistory(bool redo)
    {
        _commands.MoveHistory(redo);
        InvalidateScene();
    }

    private void InvalidateScene(bool clearResults = true)
    {
        _readProject = null; _description = null; _fields = null; _sceneRequest = null;
        Scene = null;
        if (clearResults) Renderer?.ClearResultSession();
        foreach (string path in _readOnlyProjects.Keys.Where(path => !_commands.RetainsSnapshot(path)).ToArray())
            _readOnlyProjects.Remove(path);
    }

    public async Task<RendererSceneSummary> PublishAsync(string dotnet, string server, SceneRequest request, CancellationToken stop)
    {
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
        Renderer ??= await RendererHost.StartWorkspaceAsync(dotnet, server, DirectoryPath, IsReadOnly, stop);
        _sceneRequest = null;
        Scene = await Renderer.PublishAsync(path, stop, field, request.DeformationScale, reuseResultGeometry: true);
        _sceneRequest = request;
        return Scene;
    }

    public void Edit(EditRequest edit, string candidate)
    {
        string source = RequireProject();
        string Required(string? value) => !string.IsNullOrWhiteSpace(value) ? value : throw new ArgumentException("Complete all required fields.");
        double Number(double? value) => value ?? throw new ArgumentException("Enter the required numeric value.");
        try
        {
        switch (edit.Action)
        {
            case "amplitude-add": ProjectAmplitudes.AddCopy(source, candidate, new(Required(edit.Name), Required(edit.TimeSpan), Number(edit.ShiftX), Number(edit.ShiftY), edit.Points ?? throw new ArgumentException("Enter tabular points."))); break;
            case "amplitude-save": ProjectAmplitudes.SaveCopy(source, candidate, Required(edit.Name), new(edit.NewName ?? Required(edit.Name), Required(edit.TimeSpan), Number(edit.ShiftX), Number(edit.ShiftY), edit.Points ?? throw new ArgumentException("Enter tabular points."))); break;
            case "amplitude-rename": ProjectAmplitudes.RenameCopy(source, candidate, Required(edit.Name), Required(edit.NewName)); break;
            case "amplitude-remove": ProjectAmplitudes.RemoveCopy(source, candidate, Required(edit.Name)); break;
            case "amplitude-assign": ProjectAmplitudes.AssignCopy(source, candidate, Required(edit.Step), Required(edit.Name), Required(edit.TargetKind), Required(edit.AmplitudeName)); break;
            case "boundary-add": ProjectSupportEditing.AddCopy(source, candidate, Required(edit.Step), new(Required(edit.Name), Required(edit.Region), Required(edit.BoundaryKind), edit.Dofs)); break;
            case "boundary-save": ProjectSupportEditing.SaveCopy(source, candidate, Required(edit.Step), Required(edit.Name), new(edit.NewName ?? Required(edit.Name), Required(edit.Region), Required(edit.BoundaryKind), edit.Dofs)); break;
            case "boundary-rename": ProjectSupportEditing.RenameCopy(source, candidate, Required(edit.Step), Required(edit.Name), Required(edit.NewName)); break;
            case "boundary-remove": ProjectSupportEditing.RemoveCopy(source, candidate, Required(edit.Step), Required(edit.Name)); break;
            case "support-add": ProjectSupportEditing.AddCopy(source, candidate, Required(edit.Step), new(Required(edit.Name), Required(edit.Region), "Fixed")); break;
            case "force-add": ProjectLoads.AddCopy(source, candidate, Required(edit.Step), Required(edit.Name), Required(edit.Region), Number(edit.F1), Number(edit.F2), Number(edit.F3)); break;
            case "force-save": ProjectLoads.SaveForceCopy(source, candidate, Required(edit.Step), Required(edit.Name), Number(edit.F1), Number(edit.F2), Number(edit.F3)); break;
            case "step-add": ProjectSteps.AddCopy(source, candidate, edit.StepSettings ?? new StaticStepSettings(Required(edit.Name)), edit.CopyPrevious ?? false); break;
            case "step-save": ProjectSteps.SaveCopy(source, candidate, Required(edit.Step), edit.StepSettings ?? throw new ArgumentException("Enter step settings.")); break;
            case "step-duplicate": ProjectSteps.DuplicateCopy(source, candidate, Required(edit.Step), Required(edit.NewName)); break;
            case "step-active": ProjectSteps.SetActiveCopy(source, candidate, Required(edit.Step), edit.Active ?? throw new ArgumentException("Choose active/inactive.")); break;
            case "step-remove": ProjectSteps.RemoveCopy(source, candidate, Required(edit.Step)); break;
            case "step-copy-conditions": ProjectSteps.CopyConditionsCopy(source, candidate, Required(edit.Step), Required(edit.TargetStep)); break;
            default: throw new ArgumentException("This editor is not available in the browser yet.");
        }
        }
        catch (Exception error) when (edit.Action.StartsWith("step-", StringComparison.Ordinal) && (error is ArgumentException or NotSupportedException))
        {
            throw new WorkspaceException(400, error.Message);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Renderer != null) await RetireRenderer(Renderer);
        if (Directory.Exists(DirectoryPath)) Directory.Delete(DirectoryPath, recursive: true);
    }

    private static async ValueTask RetireRenderer(RendererHost renderer)
    {
        try { await renderer.DisposeAsync(); }
        catch (Exception error) when (error is IOException or InvalidOperationException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { }
    }
}

public sealed record EditRequest(string Action, string? Name, string? Step = null, string? Region = null,
    int[]? Nodes = null, double? E = null, double? Nu = null, double? F1 = null, double? F2 = null, double? F3 = null,
    string? NewName = null, int[]? Elements = null, int[]? Faces = null, string? BoundaryKind = null, SupportDof[]? Dofs = null, string? TimeSpan = null, double? ShiftX = null, double? ShiftY = null,
    double[][]? Points = null, string? TargetKind = null, string? AmplitudeName = null,
    StaticStepSettings? StepSettings = null, bool? CopyPrevious = null, bool? Active = null, string? TargetStep = null);
public sealed record SelectionIdsRequest(string Expression);
public sealed record SceneRequest(int Revision, int? Field = null, double DeformationScale = 0);
public sealed class WorkspaceException(int status, string message) : Exception(message) { public int Status { get; } = status; }
