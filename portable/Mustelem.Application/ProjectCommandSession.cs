using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Mustelem.Persistence;

namespace Mustelem.Application;

public interface IProjectCommand { Guid OperationId { get; } int ExpectedRevision { get; } }

// Null elastic values mean preserve. Names remain accepted for the original pilot API.
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record MaterialElasticCommand(Guid OperationId, int ExpectedRevision, string? MaterialName = null,
    double? YoungsModulus = null, double? PoissonsRatio = null, Guid? MaterialId = null) : IProjectCommand;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record MaterialRenameCommand(Guid OperationId, int ExpectedRevision, Guid MaterialId, string NewName) : IProjectCommand;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record MaterialCreateCommand(Guid OperationId, int ExpectedRevision, string Name, double YoungsModulus, double PoissonsRatio) : IProjectCommand;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record MaterialRemoveCommand(Guid OperationId, int ExpectedRevision, Guid MaterialId) : IProjectCommand;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record MaterialAssignCommand(Guid OperationId, int ExpectedRevision, string? SectionName, Guid MaterialId,
    Guid? SectionId = null) : IProjectCommand;

// Regions are still addressed by name; stable region identity is separate work.
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SectionCreateCommand(Guid OperationId, int ExpectedRevision, string Name, Guid MaterialId,
    [property: JsonConverter(typeof(JsonStringEnumConverter<CaeGlobals.RegionTypeEnum>))] CaeGlobals.RegionTypeEnum RegionType,
    string Region) : IProjectCommand;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SectionRenameCommand(Guid OperationId, int ExpectedRevision, Guid SectionId, string NewName) : IProjectCommand;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SectionRemoveCommand(Guid OperationId, int ExpectedRevision, Guid SectionId) : IProjectCommand;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SectionActiveCommand(Guid OperationId, int ExpectedRevision, Guid SectionId, bool Active) : IProjectCommand;

// Immutable expressions make identical HTTP retries compare by value, even for large selections.
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record NodeSetCreateCommand(Guid OperationId, int ExpectedRevision, string Name, string NodeIds) : IProjectCommand;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record NodeSetUpdateCommand(Guid OperationId, int ExpectedRevision, Guid NodeSetId, string? NewName = null, string? NodeIds = null) : IProjectCommand;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record NodeSetRemoveCommand(Guid OperationId, int ExpectedRevision, Guid NodeSetId) : IProjectCommand;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ElementSetCreateCommand(Guid OperationId, int ExpectedRevision, string Name, string ElementIds) : IProjectCommand;
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ElementSetUpdateCommand(Guid OperationId, int ExpectedRevision, Guid ElementSetId, string? NewName = null, string? ElementIds = null) : IProjectCommand;
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ElementSetRemoveCommand(Guid OperationId, int ExpectedRevision, Guid ElementSetId) : IProjectCommand;

public sealed record ElementSetCreateReceipt(string Kind, ElementSetCreateCommand Command,
    int SourceRevision, int CommittedRevision, string SourceSha256, string ResultSha256, Guid ElementSetId);
public sealed record ElementSetUpdateReceipt(string Kind, ElementSetUpdateCommand Command, string PreviousName,
    int SourceRevision, int CommittedRevision, string SourceSha256, string ResultSha256, Guid ElementSetId);
public sealed record ElementSetRemoveReceipt(string Kind, ElementSetRemoveCommand Command, string Name,
    int SourceRevision, int CommittedRevision, string SourceSha256, string ResultSha256, Guid ElementSetId);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SurfaceCreateCommand(Guid OperationId, int ExpectedRevision, string Name, string FaceIds) : IProjectCommand;
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SurfaceUpdateCommand(Guid OperationId, int ExpectedRevision, Guid SurfaceId, string? NewName = null, string? FaceIds = null) : IProjectCommand;
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SurfaceRemoveCommand(Guid OperationId, int ExpectedRevision, Guid SurfaceId) : IProjectCommand;

public sealed record SurfaceCreateReceipt(string Kind, SurfaceCreateCommand Command,
    int SourceRevision, int CommittedRevision, string SourceSha256, string ResultSha256, Guid SurfaceId);
public sealed record SurfaceUpdateReceipt(string Kind, SurfaceUpdateCommand Command, string PreviousName,
    int SourceRevision, int CommittedRevision, string SourceSha256, string ResultSha256, Guid SurfaceId);
public sealed record SurfaceRemoveReceipt(string Kind, SurfaceRemoveCommand Command, string Name,
    int SourceRevision, int CommittedRevision, string SourceSha256, string ResultSha256, Guid SurfaceId);

public sealed record NodeSetCreateReceipt(string Kind, NodeSetCreateCommand Command,
    int SourceRevision, int CommittedRevision, string SourceSha256, string ResultSha256, Guid NodeSetId);
public sealed record NodeSetUpdateReceipt(string Kind, NodeSetUpdateCommand Command, string PreviousName,
    int SourceRevision, int CommittedRevision, string SourceSha256, string ResultSha256, Guid NodeSetId);
public sealed record NodeSetRemoveReceipt(string Kind, NodeSetRemoveCommand Command, string Name,
    int SourceRevision, int CommittedRevision, string SourceSha256, string ResultSha256, Guid NodeSetId);

public sealed record MaterialCommandReceipt(string Kind, MaterialElasticCommand Command,
    int SourceRevision, int CommittedRevision, string SourceSha256, string ResultSha256, Guid MaterialId);

public sealed record MaterialRenameReceipt(string Kind, MaterialRenameCommand Command, string PreviousName,
    int SourceRevision, int CommittedRevision, string SourceSha256, string ResultSha256, Guid MaterialId);

public sealed record MaterialCreateReceipt(string Kind, MaterialCreateCommand Command,
    int SourceRevision, int CommittedRevision, string SourceSha256, string ResultSha256, Guid MaterialId);

public sealed record MaterialRemoveReceipt(string Kind, MaterialRemoveCommand Command, string MaterialName,
    int SourceRevision, int CommittedRevision, string SourceSha256, string ResultSha256, Guid MaterialId);

public sealed record MaterialAssignReceipt(string Kind, MaterialAssignCommand Command,
    int SourceRevision, int CommittedRevision, string SourceSha256, string ResultSha256, Guid MaterialId, Guid SectionId);

public sealed record SectionCreateReceipt(string Kind, SectionCreateCommand Command,
    int SourceRevision, int CommittedRevision, string SourceSha256, string ResultSha256, Guid SectionId, Guid MaterialId);

public sealed record SectionRenameReceipt(string Kind, SectionRenameCommand Command, string PreviousName,
    int SourceRevision, int CommittedRevision, string SourceSha256, string ResultSha256, Guid SectionId);

public sealed record SectionRemoveReceipt(string Kind, SectionRemoveCommand Command, string SectionName,
    int SourceRevision, int CommittedRevision, string SourceSha256, string ResultSha256, Guid SectionId);

public sealed record SectionActiveReceipt(string Kind, SectionActiveCommand Command,
    int SourceRevision, int CommittedRevision, string SourceSha256, string ResultSha256, Guid SectionId);

public sealed class ProjectCommandConflictException(string message) : Exception(message);

public sealed record DurableSessionRevision(Guid SnapshotId, string BlobSha256, long ByteLength, Guid? CommandId);

public sealed record DurableCommandSessionSnapshot(int Revision, int Position,
    DurableSessionRevision[] History, DurableCompletedCommand[] CompletedCommands);

/// <summary>Host-independent single-operation publication and bounded snapshot history.
/// The owning host must serialize access. Supports both ephemeral local sessions and durable manifest-backed sessions.</summary>
public sealed class ProjectCommandSession
{
    private static readonly JsonSerializerOptions CommandJsonOptions = new()
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private static readonly Dictionary<string, Type> CommandTypes = new(StringComparer.Ordinal)
    {
        [nameof(MaterialElasticCommand)] = typeof(MaterialElasticCommand),
        [nameof(MaterialRenameCommand)] = typeof(MaterialRenameCommand),
        [nameof(MaterialCreateCommand)] = typeof(MaterialCreateCommand),
        [nameof(MaterialRemoveCommand)] = typeof(MaterialRemoveCommand),
        [nameof(MaterialAssignCommand)] = typeof(MaterialAssignCommand),
        [nameof(SectionCreateCommand)] = typeof(SectionCreateCommand),
        [nameof(SectionRenameCommand)] = typeof(SectionRenameCommand),
        [nameof(SectionRemoveCommand)] = typeof(SectionRemoveCommand),
        [nameof(SectionActiveCommand)] = typeof(SectionActiveCommand),
        [nameof(NodeSetCreateCommand)] = typeof(NodeSetCreateCommand),
        [nameof(NodeSetUpdateCommand)] = typeof(NodeSetUpdateCommand),
        [nameof(NodeSetRemoveCommand)] = typeof(NodeSetRemoveCommand),
        [nameof(ElementSetCreateCommand)] = typeof(ElementSetCreateCommand),
        [nameof(ElementSetUpdateCommand)] = typeof(ElementSetUpdateCommand),
        [nameof(ElementSetRemoveCommand)] = typeof(ElementSetRemoveCommand),
        [nameof(SurfaceCreateCommand)] = typeof(SurfaceCreateCommand),
        [nameof(SurfaceUpdateCommand)] = typeof(SurfaceUpdateCommand),
        [nameof(SurfaceRemoveCommand)] = typeof(SurfaceRemoveCommand),
    };

    private static readonly Dictionary<string, Type> ReceiptTypes = new(StringComparer.Ordinal)
    {
        [nameof(MaterialCommandReceipt)] = typeof(MaterialCommandReceipt),
        [nameof(MaterialRenameReceipt)] = typeof(MaterialRenameReceipt),
        [nameof(MaterialCreateReceipt)] = typeof(MaterialCreateReceipt),
        [nameof(MaterialRemoveReceipt)] = typeof(MaterialRemoveReceipt),
        [nameof(MaterialAssignReceipt)] = typeof(MaterialAssignReceipt),
        [nameof(SectionCreateReceipt)] = typeof(SectionCreateReceipt),
        [nameof(SectionRenameReceipt)] = typeof(SectionRenameReceipt),
        [nameof(SectionRemoveReceipt)] = typeof(SectionRemoveReceipt),
        [nameof(SectionActiveReceipt)] = typeof(SectionActiveReceipt),
        [nameof(NodeSetCreateReceipt)] = typeof(NodeSetCreateReceipt),
        [nameof(NodeSetUpdateReceipt)] = typeof(NodeSetUpdateReceipt),
        [nameof(NodeSetRemoveReceipt)] = typeof(NodeSetRemoveReceipt),
        [nameof(ElementSetCreateReceipt)] = typeof(ElementSetCreateReceipt),
        [nameof(ElementSetUpdateReceipt)] = typeof(ElementSetUpdateReceipt),
        [nameof(ElementSetRemoveReceipt)] = typeof(ElementSetRemoveReceipt),
        [nameof(SurfaceCreateReceipt)] = typeof(SurfaceCreateReceipt),
        [nameof(SurfaceUpdateReceipt)] = typeof(SurfaceUpdateReceipt),
        [nameof(SurfaceRemoveReceipt)] = typeof(SurfaceRemoveReceipt),
    };

    private readonly string _directory;
    private readonly int _historyLimit;
    private readonly int _maxCompletedCommands;
    private readonly Func<string, StoredBlob>? _storeSnapshot;
    private readonly Action<DurableCommandSessionSnapshot>? _onPublished;
    private sealed record Snapshot(Guid SnapshotId, string Path, string Sha256, long ByteLength, Guid? CommandId);
    private readonly List<Snapshot> _history = [];
    private sealed record CompletedCommand(object Command, object Receipt);
    private readonly Dictionary<Guid, CompletedCommand> _completed = [];
    private readonly List<Guid> _completedOrder = [];
    private int _position = -1;

    public ProjectCommandSession(string directory)
        : this(directory, historyLimit: 21, maxCompletedCommands: 4096, storeSnapshot: null, onPublished: null) { }

    internal ProjectCommandSession(string directory, int historyLimit, int maxCompletedCommands,
        Func<string, StoredBlob>? storeSnapshot, Action<DurableCommandSessionSnapshot>? onPublished)
    {
        if (historyLimit < 1) throw new ArgumentOutOfRangeException(nameof(historyLimit), "History limit must be at least 1.");
        if (maxCompletedCommands < 1) throw new ArgumentOutOfRangeException(nameof(maxCompletedCommands));
        _directory = Path.GetFullPath(directory);
        _historyLimit = historyLimit;
        _maxCompletedCommands = maxCompletedCommands;
        _storeSnapshot = storeSnapshot;
        _onPublished = onPublished;
    }

    public string? ProjectPath => _position < 0 ? null : _history[_position].Path;
    public Guid? CurrentSnapshotId => _position < 0 ? null : _history[_position].SnapshotId;
    public string? CurrentBlobSha256 => _position < 0 ? null : _history[_position].Sha256;
    public int Revision { get; private set; }
    public bool CanUndo => _position > 0;
    public bool CanRedo => _position < _history.Count - 1;
    public Guid? CurrentCommandId => _position < 0 ? null : _history[_position].CommandId;
    public object[] Commands => _completedOrder.Select(id => _completed[id].Receipt).ToArray();

    internal void Restore(DurableCommandSessionSnapshot state, Func<string, string> resolveBlobPath)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(resolveBlobPath);
        if (state.Position < -1 || state.Position >= state.History.Length)
            throw new InvalidDataException("Invalid durable session history position.");
        var restoredHistory = new List<Snapshot>(state.History.Length);
        foreach (var entry in state.History)
            restoredHistory.Add(new Snapshot(entry.SnapshotId, resolveBlobPath(entry.BlobSha256), entry.BlobSha256, entry.ByteLength, entry.CommandId));
        var restoredCompleted = new Dictionary<Guid, CompletedCommand>(state.CompletedCommands.Length);
        var restoredOrder = new List<Guid>(state.CompletedCommands.Length);
        foreach (var item in state.CompletedCommands)
        {
            if (!CommandTypes.TryGetValue(item.CommandType, out var cmdType) ||
                !ReceiptTypes.TryGetValue(item.ReceiptType, out var receiptType))
                throw new InvalidDataException($"Unsupported durable command record '{item.CommandType}'.");
            object command = JsonSerializer.Deserialize(item.CommandJson, cmdType, CommandJsonOptions)
                ?? throw new InvalidDataException($"Corrupt durable command payload for {item.OperationId}.");
            object receipt = JsonSerializer.Deserialize(item.ReceiptJson, receiptType, CommandJsonOptions)
                ?? throw new InvalidDataException($"Corrupt durable receipt payload for {item.OperationId}.");
            restoredCompleted[item.OperationId] = new CompletedCommand(command, receipt);
            restoredOrder.Add(item.OperationId);
        }
        _history.Clear();
        _history.AddRange(restoredHistory);
        _completed.Clear();
        foreach (var pair in restoredCompleted) _completed[pair.Key] = pair.Value;
        _completedOrder.Clear();
        _completedOrder.AddRange(restoredOrder);
        _position = state.Position;
        Revision = state.Revision;
    }

    internal DurableCommandSessionSnapshot ExportState()
        => BuildSnapshot(_history, _position, Revision, _completedOrder, _completed);

    public MaterialCommandReceipt Execute(MaterialElasticCommand command)
        => Execute(command, (source, candidate) =>
        {
            var identity = Resolve(source, command.MaterialId, command.MaterialName);
            ProjectMaterials.PatchElasticCopy(source, candidate, identity.Name, command.YoungsModulus, command.PoissonsRatio);
            return identity;
        }, (identity, revision, sourceHash, resultHash) => new MaterialCommandReceipt("material.elastic.patch/1", command,
            revision, checked(revision + 1), sourceHash, resultHash, identity.Id));

    public MaterialRenameReceipt Rename(MaterialRenameCommand command)
        => Execute(command, (source, candidate) =>
        {
            var identity = Resolve(source, command.MaterialId, null);
            ProjectMaterials.RenameCopy(source, candidate, identity.Name, command.NewName);
            return identity;
        }, (identity, revision, sourceHash, resultHash) => new MaterialRenameReceipt("material.rename/1", command, identity.Name,
            revision, checked(revision + 1), sourceHash, resultHash, identity.Id));

    public MaterialCreateReceipt Create(MaterialCreateCommand command)
        => Execute(command, (source, candidate) =>
        {
            ProjectMaterials.AddElasticCopy(source, candidate, command.Name, command.YoungsModulus, command.PoissonsRatio);
            return StaticProjectArchive.Open(candidate).MaterialIdentities.Single(item => item.Name == command.Name);
        }, (identity, revision, sourceHash, resultHash) => new MaterialCreateReceipt("material.elastic.create/1", command,
            revision, checked(revision + 1), sourceHash, resultHash, identity.Id));

    public MaterialRemoveReceipt Remove(MaterialRemoveCommand command)
        => Execute(command, (source, candidate) =>
        {
            var identity = Resolve(source, command.MaterialId, null);
            ProjectMaterials.RemoveUnusedCopy(source, candidate, identity.Name);
            return identity;
        }, (identity, revision, sourceHash, resultHash) => new MaterialRemoveReceipt("material.remove-unused/1", command, identity.Name,
            revision, checked(revision + 1), sourceHash, resultHash, identity.Id));

    public MaterialAssignReceipt Assign(MaterialAssignCommand command)
        => Execute(command, (source, candidate) =>
        {
            var identity = Resolve(source, command.MaterialId, null);
            var section = ResolveSection(source, command.SectionId, command.SectionName);
            ProjectMaterials.AssignSolidSectionCopy(source, candidate, section.Name, identity.Name);
            return (identity, section);
        }, (state, revision, sourceHash, resultHash) => new MaterialAssignReceipt("material.assign-solid-section/1", command,
            revision, checked(revision + 1), sourceHash, resultHash, state.identity.Id, state.section.Id));

    public SectionCreateReceipt CreateSection(SectionCreateCommand command)
        => Execute(command, (source, candidate) =>
        {
            var material = Resolve(source, command.MaterialId, null);
            ProjectSections.AddCopy(source, candidate, new SolidSectionSettings(command.Name, material.Name, command.RegionType, command.Region));
            return (material, section: StaticProjectArchive.Open(candidate).SectionIdentities.Single(item => item.Name == command.Name));
        }, (state, revision, sourceHash, resultHash) => new SectionCreateReceipt("section.solid.create/1", command,
            revision, checked(revision + 1), sourceHash, resultHash, state.section.Id, state.material.Id));

    public SectionRenameReceipt RenameSection(SectionRenameCommand command)
        => Execute(command, (source, candidate) =>
        {
            var section = ResolveSection(source, command.SectionId, null);
            ProjectSections.RenameCopy(source, candidate, section.Name, command.NewName);
            return section;
        }, (section, revision, sourceHash, resultHash) => new SectionRenameReceipt("section.rename/1", command, section.Name,
            revision, checked(revision + 1), sourceHash, resultHash, section.Id));

    public SectionRemoveReceipt RemoveSection(SectionRemoveCommand command)
        => Execute(command, (source, candidate) =>
        {
            var section = ResolveSection(source, command.SectionId, null);
            ProjectSections.RemoveCopy(source, candidate, section.Name);
            return section;
        }, (section, revision, sourceHash, resultHash) => new SectionRemoveReceipt("section.remove/1", command, section.Name,
            revision, checked(revision + 1), sourceHash, resultHash, section.Id));

    public SectionActiveReceipt SetSectionActive(SectionActiveCommand command)
        => Execute(command, (source, candidate) =>
        {
            var section = ResolveSection(source, command.SectionId, null);
            // A no-op would publish an identical revision and discard results for nothing.
            if (StaticProjectArchive.Open(source).Model.Sections[section.Name].Active == command.Active)
                throw new ArgumentException("The section already has this activation state.");
            ProjectSections.SetActiveCopy(source, candidate, section.Name, command.Active);
            return section;
        }, (section, revision, sourceHash, resultHash) => new SectionActiveReceipt("section.set-active/1", command,
            revision, checked(revision + 1), sourceHash, resultHash, section.Id));

    public NodeSetCreateReceipt CreateNodeSet(NodeSetCreateCommand command)
        => Execute(command, (source, candidate) =>
        {
            ProjectNodeSets.AddCopy(source, candidate, new NodeSetSettings(command.Name, SelectedNodes: Membership(command.NodeIds)));
            return StaticProjectArchive.Open(candidate).NodeSetIdentities.Single(item => item.Name == command.Name);
        }, (set, revision, sourceHash, resultHash) => new NodeSetCreateReceipt("nodeset.create/1", command,
            revision, checked(revision + 1), sourceHash, resultHash, set.Id));

    public NodeSetUpdateReceipt UpdateNodeSet(NodeSetUpdateCommand command)
        => Execute(command, (source, candidate) =>
        {
            if (command.NewName == null && command.NodeIds == null) throw new ArgumentException("Supply a node-set name or membership.");
            var set = ResolveNodeSet(source, command.NodeSetId);
            ProjectNodeSets.SaveCopy(source, candidate, set.Name, new NodeSetSettings(command.NewName ?? set.Name,
                SelectedNodes: command.NodeIds == null ? null : Membership(command.NodeIds)));
            return set;
        }, (set, revision, sourceHash, resultHash) => new NodeSetUpdateReceipt("nodeset.update/1", command, set.Name,
            revision, checked(revision + 1), sourceHash, resultHash, set.Id));

    public NodeSetRemoveReceipt RemoveNodeSet(NodeSetRemoveCommand command)
        => Execute(command, (source, candidate) =>
        {
            var set = ResolveNodeSet(source, command.NodeSetId);
            ProjectNodeSets.RemoveCopy(source, candidate, set.Name);
            return set;
        }, (set, revision, sourceHash, resultHash) => new NodeSetRemoveReceipt("nodeset.remove-unused/1", command, set.Name,
            revision, checked(revision + 1), sourceHash, resultHash, set.Id));

    private static int[] Membership(string expression)
        => MeshIdSelection.Parse(expression ?? throw new ArgumentException("Supply node IDs."), "node", 1_200_000);

    public ElementSetCreateReceipt CreateElementSet(ElementSetCreateCommand command)
        => Execute(command, (source, candidate) =>
        {
            ProjectElementSets.AddCopy(source, candidate, new ElementSetSettings(command.Name, SelectedElements: ElementMembership(command.ElementIds)));
            return StaticProjectArchive.Open(candidate).ElementSetIdentities.Single(item => item.Name == command.Name);
        }, (set, revision, sourceHash, resultHash) => new ElementSetCreateReceipt("elementset.create/1", command,
            revision, checked(revision + 1), sourceHash, resultHash, set.Id));

    public ElementSetUpdateReceipt UpdateElementSet(ElementSetUpdateCommand command)
        => Execute(command, (source, candidate) =>
        {
            if (command.NewName == null && command.ElementIds == null) throw new ArgumentException("Supply a set name or membership.");
            var set = ResolveElementSet(source, command.ElementSetId);
            ProjectElementSets.SaveCopy(source, candidate, set.Name, new ElementSetSettings(command.NewName ?? set.Name,
                SelectedElements: command.ElementIds == null ? null : ElementMembership(command.ElementIds)));
            return set;
        }, (set, revision, sourceHash, resultHash) => new ElementSetUpdateReceipt("elementset.update/1", command, set.Name,
            revision, checked(revision + 1), sourceHash, resultHash, set.Id));

    public ElementSetRemoveReceipt RemoveElementSet(ElementSetRemoveCommand command)
        => Execute(command, (source, candidate) =>
        {
            var set = ResolveElementSet(source, command.ElementSetId);
            ProjectElementSets.RemoveCopy(source, candidate, set.Name);
            return set;
        }, (set, revision, sourceHash, resultHash) => new ElementSetRemoveReceipt("elementset.remove-unused/1", command, set.Name,
            revision, checked(revision + 1), sourceHash, resultHash, set.Id));

    private static int[] ElementMembership(string expression)
        => MeshIdSelection.Parse(expression ?? throw new ArgumentException("Supply element IDs."), "element", 1_200_000);

    public SurfaceCreateReceipt CreateSurface(SurfaceCreateCommand command)
        => Execute(command, (source, candidate) =>
        {
            ProjectSurfaces.AddCopy(source, candidate, command.Name, SurfaceMembership(source, command.FaceIds));
            return StaticProjectArchive.Open(candidate).SurfaceIdentities.Single(item => item.Name == command.Name);
        }, (set, revision, sourceHash, resultHash) => new SurfaceCreateReceipt("surface.create/1", command,
            revision, checked(revision + 1), sourceHash, resultHash, set.Id));

    public SurfaceUpdateReceipt UpdateSurface(SurfaceUpdateCommand command)
        => Execute(command, (source, candidate) =>
        {
            if (command.NewName == null && command.FaceIds == null) throw new ArgumentException("Supply a surface name or face membership.");
            var set = ResolveSurface(source, command.SurfaceId);
            ProjectSurfaces.SaveCopy(source, candidate, set.Name, new SurfaceSettings(command.NewName ?? set.Name,
                command.FaceIds == null ? null : SurfaceMembership(source, command.FaceIds)));
            return set;
        }, (set, revision, sourceHash, resultHash) => new SurfaceUpdateReceipt("surface.update/1", command, set.Name,
            revision, checked(revision + 1), sourceHash, resultHash, set.Id));

    public SurfaceRemoveReceipt RemoveSurface(SurfaceRemoveCommand command)
        => Execute(command, (source, candidate) =>
        {
            var set = ResolveSurface(source, command.SurfaceId);
            ProjectSurfaces.RemoveCopy(source, candidate, set.Name);
            return set;
        }, (set, revision, sourceHash, resultHash) => new SurfaceRemoveReceipt("surface.remove-unused/1", command, set.Name,
            revision, checked(revision + 1), sourceHash, resultHash, set.Id));

    // Face IDs use the mesh selection encoding: element ID * 10 + local VTK face index.
    // The expression is immutable so retries compare by value rather than array identity.
    private static ProjectElementFace[] SurfaceMembership(string source, string expression)
    {
        var selected = MeshIdSelection.Parse(expression ?? throw new ArgumentException("Supply face IDs."), "face", 1_200_000)
            .Select(id => new ProjectElementFace(id / 10, CaeMesh.FeElement.FaceNameFromVtkCellId(id % 10).ToString())).ToArray();
        // Validate face labels before asking an element for geometry; invalid indices are user errors.
        return ProjectSurfaces.Normalize(StaticProjectArchive.Open(source).Model.Mesh, selected)
            .Select(face => new ProjectElementFace(face.ElementId, face.Face.ToString())).ToArray();
    }

    private TReceipt Execute<TCommand, TState, TReceipt>(TCommand command,
        Func<string, string, TState> apply,
        Func<TState, int, string, string, TReceipt> createReceipt) where TCommand : IProjectCommand
    {
        ArgumentNullException.ThrowIfNull(command);
        if (command.OperationId == Guid.Empty || command.ExpectedRevision < 0)
            throw new ArgumentException("Supply an operation ID and source revision.");
        // Check receipts before the revision: retrying the identical request never edits twice,
        // even after undo, another command or eviction of its old snapshot.
        if (_completed.TryGetValue(command.OperationId, out var completed))
        {
            if (!completed.Command.Equals(command))
                throw new ProjectCommandConflictException("This operation ID already identifies a different command.");
            return (TReceipt)completed.Receipt;
        }
        if (command.ExpectedRevision != Revision)
            throw new ProjectCommandConflictException("The project changed. Refresh before editing.");
        string source = ProjectPath ?? throw new ProjectCommandConflictException("Open or import a project first.");
        if (_completed.Count >= _maxCompletedCommands)
            throw new ProjectCommandConflictException("This session has reached its command limit. Download or create a new project.");
        string candidate = Path.Combine(_directory, Guid.NewGuid().ToString("N") + ".pma");
        try
        {
            string sourceHash = Hash(source);
            var identity = apply(source, candidate);
            var receipt = createReceipt(identity, Revision, sourceHash, Hash(candidate));
            Commit(candidate, command.OperationId, new CompletedCommand(command, receipt!));
            return receipt;
        }
        finally { if (candidate != ProjectPath && File.Exists(candidate)) File.Delete(candidate); }
    }

    public ProjectMaterialIdentity[] Materials => ProjectPath == null ? [] : StaticProjectArchive.Open(ProjectPath).MaterialIdentities;

    public ProjectSectionIdentity[] Sections => ProjectPath == null ? [] : StaticProjectArchive.Open(ProjectPath).SectionIdentities;

    public ProjectNodeSetIdentity[] NodeSets => ProjectPath == null ? [] : StaticProjectArchive.Open(ProjectPath).NodeSetIdentities;

    public ProjectElementSetIdentity[] ElementSets => ProjectPath == null ? [] : StaticProjectArchive.Open(ProjectPath).ElementSetIdentities;

    private static ProjectElementSetIdentity ResolveElementSet(string source, Guid id)
    {
        if (id == Guid.Empty) throw new ArgumentException("Select an element-set ID.");
        var project = StaticProjectArchive.Open(source);
        var set = project.ElementSetIdentities.SingleOrDefault(item => item.Id == id)
            ?? throw new ProjectCommandConflictException("This element set no longer exists in the current project.");
        if (project.Model.Mesh.ElementSets[set.Name].Internal) throw new NotSupportedException("Select a user element set.");
        return set;
    }

    public ProjectSurfaceIdentity[] Surfaces => ProjectPath == null ? [] : StaticProjectArchive.Open(ProjectPath).SurfaceIdentities;

    private static ProjectSurfaceIdentity ResolveSurface(string source, Guid id)
    {
        if (id == Guid.Empty) throw new ArgumentException("Select a surface ID.");
        var project = StaticProjectArchive.Open(source);
        var set = project.SurfaceIdentities.SingleOrDefault(item => item.Id == id)
            ?? throw new ProjectCommandConflictException("This surface no longer exists in the current project.");
        if (project.Model.Mesh.Surfaces[set.Name].Internal) throw new NotSupportedException("Select a user surface.");
        return set;
    }

    private static ProjectNodeSetIdentity ResolveNodeSet(string source, Guid id)
    {
        if (id == Guid.Empty) throw new ArgumentException("Select a node-set ID.");
        var project = StaticProjectArchive.Open(source);
        var set = project.NodeSetIdentities.SingleOrDefault(item => item.Id == id)
            ?? throw new ProjectCommandConflictException("This node set no longer exists in the current project.");
        if (project.Model.Mesh.NodeSets[set.Name].Internal) throw new NotSupportedException("Select a user node set.");
        return set;
    }

    private static ProjectSectionIdentity ResolveSection(string source, Guid? id, string? name)
    {
        if (id == Guid.Empty || id == null && string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Select a section ID or name.");
        var identities = StaticProjectArchive.Open(source).SectionIdentities;
        if (id != null)
        {
            var identity = identities.SingleOrDefault(item => item.Id == id)
                ?? throw new ProjectCommandConflictException("This section no longer exists in the current project.");
            if (name != null && !identity.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                throw new ProjectCommandConflictException("The section name no longer matches its ID. Refresh before editing.");
            return identity;
        }
        return identities.SingleOrDefault(item => item.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            ?? throw new NotSupportedException("Choose an existing solid section.");
    }

    private static ProjectMaterialIdentity Resolve(string source, Guid? id, string? name)
    {
        if (id == Guid.Empty || id == null && string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Select a material ID or name.");
        var identities = StaticProjectArchive.Open(source).MaterialIdentities;
        if (id != null)
        {
            var identity = identities.SingleOrDefault(item => item.Id == id)
                ?? throw new ProjectCommandConflictException("This material no longer exists in the current project.");
            if (name != null && !identity.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                throw new ProjectCommandConflictException("The material name no longer matches its ID. Refresh before editing.");
            return identity;
        }
        return identities.SingleOrDefault(item => item.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            ?? throw new NotSupportedException("Select an existing material.");
    }

    /// <summary>Publish an import or an edit not yet migrated to a typed command.</summary>
    public void Commit(string candidate) => Commit(candidate, null, null);

    private void Commit(string candidate, Guid? commandId, CompletedCommand? completedCommand)
    {
        candidate = NewSnapshotPath(candidate);
        ProjectService.Inspect(candidate);
        ProjectResults.List(candidate);
        PublishSnapshot(candidate, commandId, completedCommand);
    }

    // The web viewer calls this after the candidate has passed read-only validation and publication.
    internal void CommitValidatedSnapshot(string candidate) => PublishSnapshot(NewSnapshotPath(candidate), null, null);

    private string NewSnapshotPath(string candidate)
    {
        candidate = Path.GetFullPath(candidate);
        if (_history.Any(item => Path.GetFullPath(item.Path) == candidate))
            throw new ArgumentException("Publish a new snapshot, not an existing history file.");
        return candidate;
    }

    private void PublishSnapshot(string candidate, Guid? commandId, CompletedCommand? completedCommand)
    {
        int nextRevision = checked(Revision + 1);
        Snapshot snapshot;
        if (_storeSnapshot != null)
        {
            var stored = _storeSnapshot(candidate);
            snapshot = new Snapshot(Guid.NewGuid(), stored.Path, stored.Sha256, stored.ByteLength, commandId);
        }
        else
        {
            var info = new FileInfo(candidate);
            snapshot = new Snapshot(Guid.NewGuid(), candidate, "", info.Exists ? info.Length : 0, commandId);
        }

        var nextHistory = new List<Snapshot>(_history.Take(_position + 1)) { snapshot };
        var discarded = _history.Skip(_position + 1).Select(item => item.Path).ToList();
        while (nextHistory.Count > _historyLimit)
        {
            discarded.Add(nextHistory[0].Path);
            nextHistory.RemoveAt(0);
        }
        int nextPosition = nextHistory.Count - 1;
        var nextCompleted = new Dictionary<Guid, CompletedCommand>(_completed);
        var nextOrder = new List<Guid>(_completedOrder);
        if (commandId is { } opId && completedCommand != null)
        {
            nextCompleted[opId] = completedCommand;
            nextOrder.Add(opId);
        }

        // Persist durably BEFORE mutating in-memory state so a rejected quota or write error is atomic.
        _onPublished?.Invoke(BuildSnapshot(nextHistory, nextPosition, nextRevision, nextOrder, nextCompleted));

        _history.Clear();
        _history.AddRange(nextHistory);
        _position = nextPosition;
        Revision = nextRevision;
        if (commandId is { } committedOpId && completedCommand != null)
        {
            _completed[committedOpId] = completedCommand;
            _completedOrder.Add(committedOpId);
        }

        // In ephemeral mode, delete unreferenced scratch snapshots inline. In durable content-addressed
        // mode, safe garbage collection removes blobs only when unreferenced across all projects.
        if (_storeSnapshot == null)
        {
            foreach (string path in discarded)
                try { File.Delete(path); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
        }
    }

    internal bool RetainsSnapshot(string path) => _history.Any(item => item.Path == path);
    internal bool RetainsSnapshotId(Guid snapshotId) => _history.Any(item => item.SnapshotId == snapshotId);

    public void MoveHistory(bool redo)
    {
        int next = _position + (redo ? 1 : -1);
        if (next < 0 || next >= _history.Count)
            throw new ProjectCommandConflictException("No further project history.");
        int nextRevision = checked(Revision + 1);
        _onPublished?.Invoke(BuildSnapshot(_history, next, nextRevision, _completedOrder, _completed));
        _position = next;
        Revision = nextRevision;
    }

    private static DurableCommandSessionSnapshot BuildSnapshot(List<Snapshot> history, int position, int revision,
        List<Guid> completedOrder, Dictionary<Guid, CompletedCommand> completed)
    {
        var entries = history.Select(item => new DurableSessionRevision(item.SnapshotId, item.Sha256, item.ByteLength, item.CommandId)).ToArray();
        var commands = completedOrder.Select(id =>
        {
            var item = completed[id];
            return new DurableCompletedCommand(id,
                item.Command.GetType().Name, JsonSerializer.Serialize(item.Command, item.Command.GetType(), CommandJsonOptions),
                item.Receipt.GetType().Name, JsonSerializer.Serialize(item.Receipt, item.Receipt.GetType(), CommandJsonOptions));
        }).ToArray();
        return new DurableCommandSessionSnapshot(revision, position, entries, commands);
    }

    private static string Hash(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }
}
