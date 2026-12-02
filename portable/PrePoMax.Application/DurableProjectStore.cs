using System.Text.Json;
using System.Text.Json.Serialization;
using PrePoMax.Persistence;

namespace PrePoMax.Application;

public sealed record DurableArtifactRecord(Guid ArtifactId, string Kind, string FileName, string Sha256,
    long ByteLength, int Revision, DateTimeOffset CreatedUtc);

public sealed record DurableReadOnlyMetadata(SceneModelSummary Summary, ResultField[] Fields);

public sealed record DurableRevisionEntry(Guid SnapshotId, string BlobSha256, long ByteLength, Guid? CommandId,
    bool IsReadOnly, DurableReadOnlyMetadata? ReadOnlyMetadata, DateTimeOffset CommittedUtc);

public sealed record DurableCompletedCommand(Guid OperationId, string CommandType, string CommandJson,
    string ReceiptType, string ReceiptJson);

public sealed record DurableHandoffRecord(int Revision, string InputFileName, string InputSha256,
    long InputBytes, string UnitSystem, DateTimeOffset ExportedUtc);

public sealed record DurableResultSetRecord(Guid ResultSetId, string Name, string FrdSha256, long FrdByteLength,
    string FrdFileName, string? DatSha256, long DatByteLength, string? DatFileName, string Source,
    int Revision, DateTimeOffset CreatedUtc, bool HasComplex = false);

public sealed record DurableProjectManifest(int Version, Guid ProjectId, Guid OwnerId, string Name,
    DateTimeOffset CreatedUtc, DateTimeOffset UpdatedUtc, int Revision, int Position,
    string? SelectedTreeKey, DurableRevisionEntry[] History, DurableCompletedCommand[] CompletedCommands,
    DurableArtifactRecord[] Artifacts, DurableHandoffRecord? LastHandoff = null,
    DurableResultSetRecord[]? ResultSets = null, Guid? ActiveResultSetId = null)
{
    [JsonIgnore]
    public DurableRevisionEntry? Current => Position >= 0 && Position < History.Length ? History[Position] : null;
    [JsonIgnore]
    public bool HasProject => Current != null;
    [JsonIgnore]
    public bool IsReadOnly => Current?.IsReadOnly == true;
}

public sealed record DurableProjectSummary(Guid ProjectId, string Name, int Revision, bool HasProject,
    bool ReadOnly, DateTimeOffset CreatedUtc, DateTimeOffset UpdatedUtc, long DiskBytes, int ArtifactCount, bool Active);

public sealed class DurableQuotaException(int status, string message) : Exception(message)
{
    public int Status { get; } = status;
}

/// <summary>
/// Durable multi-owner project repository with content-addressed revisions, atomic manifest
/// publication, startup recovery of interrupted writes, quota accounting and safe garbage collection.
/// </summary>
public sealed class DurableProjectStore
{
    private const int SchemaVersion = 1;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public DurableStorageOptions Options { get; }
    public DurableArtifactStore Artifacts { get; }
    public DurableOwnerStore Owners { get; }

    private readonly string _projectsRoot;
    private readonly object _sync = new();
    private readonly Dictionary<Guid, DurableProjectManifest> _manifests = [];

    public DurableProjectStore(DurableStorageOptions options)
    {
        Options = (options ?? throw new ArgumentNullException(nameof(options))).Validate();
        DurableArtifactStore.EnsurePrivateDirectory(Options.StorageRoot);
        Artifacts = new DurableArtifactStore(Options.StorageRoot);
        Owners = new DurableOwnerStore(Options);
        _projectsRoot = Path.Combine(Options.StorageRoot, "projects");
        DurableArtifactStore.EnsurePrivateDirectory(_projectsRoot);
        RecoverOnStartup();
    }

    public string ProjectDirectory(Guid projectId) => Path.Combine(_projectsRoot, projectId.ToString("N"));
    public string ProjectScratchDirectory(Guid projectId)
    {
        string scratch = Path.Combine(ProjectDirectory(projectId), "scratch");
        DurableArtifactStore.EnsurePrivateDirectory(scratch);
        return scratch;
    }

    public string ProjectResultCacheDirectory(Guid projectId)
    {
        string cache = Path.Combine(ProjectDirectory(projectId), "result-cache");
        DurableArtifactStore.EnsurePrivateDirectory(cache);
        return cache;
    }

    public string ProjectJobsDirectory(Guid projectId)
    {
        string jobs = Path.Combine(ProjectDirectory(projectId), "jobs");
        DurableArtifactStore.EnsurePrivateDirectory(jobs);
        return jobs;
    }

    public DurableProjectManifest CreateProject(Guid ownerId, string? name = null)
    {
        string cleanName = NormalizeProjectName(name);
        lock (_sync)
        {
            if (Owners.FindOwner(ownerId) == null)
                throw new DurableAuthException(401, "Account not found.");
            int count = _manifests.Values.Count(m => m.OwnerId == ownerId);
            if (count >= Options.MaxProjectsPerOwner)
                throw new DurableQuotaException(409, $"You have reached the limit of {Options.MaxProjectsPerOwner} projects per account. Delete an older project first.");
            var now = DateTimeOffset.UtcNow;
            var manifest = new DurableProjectManifest(SchemaVersion, Guid.NewGuid(), ownerId, cleanName,
                now, now, Revision: 0, Position: -1, SelectedTreeKey: null, History: [], CompletedCommands: [], Artifacts: []);
            string projectDir = ProjectDirectory(manifest.ProjectId);
            DurableArtifactStore.EnsurePrivateDirectory(projectDir);
            DurableArtifactStore.EnsurePrivateDirectory(Path.Combine(projectDir, "scratch"));
            PersistManifestLocked(manifest);
            _manifests[manifest.ProjectId] = manifest;
            return manifest;
        }
    }

    public DurableProjectSummary[] ListProjects(Guid ownerId, Guid? activeProjectId = null)
    {
        lock (_sync)
        {
            return _manifests.Values
                .Where(m => m.OwnerId == ownerId)
                .OrderByDescending(m => m.UpdatedUtc)
                .ThenBy(m => m.CreatedUtc)
                .Select(m => new DurableProjectSummary(
                    m.ProjectId, m.Name, m.Revision, m.HasProject, m.IsReadOnly,
                    m.CreatedUtc, m.UpdatedUtc, EstimateProjectDiskBytes(m), m.Artifacts.Length,
                    activeProjectId == m.ProjectId))
                .ToArray();
        }
    }

    public DurableProjectManifest? FindOwnedProject(Guid ownerId, Guid projectId)
    {
        lock (_sync)
            return _manifests.TryGetValue(projectId, out var manifest) && manifest.OwnerId == ownerId ? manifest : null;
    }

    public DurableProjectManifest RequireOwnedProject(Guid ownerId, Guid projectId)
        => FindOwnedProject(ownerId, projectId) ?? throw new DurableAuthException(404, "Project not found.");

    public DurableProjectManifest RenameProject(Guid ownerId, Guid projectId, string name)
    {
        string cleanName = NormalizeProjectName(name);
        lock (_sync)
        {
            var manifest = RequireOwnedProjectLocked(ownerId, projectId);
            var updated = manifest with { Name = cleanName, UpdatedUtc = DateTimeOffset.UtcNow };
            PersistManifestLocked(updated);
            _manifests[projectId] = updated;
            return updated;
        }
    }

    public DurableProjectManifest SaveSelectedTreeKey(Guid ownerId, Guid projectId, string? selectedTreeKey)
    {
        string? normalized = string.IsNullOrWhiteSpace(selectedTreeKey) ? null : selectedTreeKey.Trim();
        if (normalized is { Length: > 256 })
            throw new ArgumentException("Tree selection key is too long.");
        lock (_sync)
        {
            var manifest = RequireOwnedProjectLocked(ownerId, projectId);
            if (manifest.SelectedTreeKey == normalized) return manifest;
            var updated = manifest with { SelectedTreeKey = normalized, UpdatedUtc = DateTimeOffset.UtcNow };
            PersistManifestLocked(updated);
            _manifests[projectId] = updated;
            return updated;
        }
    }

    public DurableProjectManifest SaveLastHandoff(Guid ownerId, Guid projectId, DurableHandoffRecord handoff)
    {
        ArgumentNullException.ThrowIfNull(handoff);
        lock (_sync)
        {
            var current = RequireOwnedProjectLocked(ownerId, projectId);
            var updated = current with { LastHandoff = handoff, UpdatedUtc = DateTimeOffset.UtcNow };
            PersistManifestLocked(updated);
            _manifests[projectId] = updated;
            return updated;
        }
    }

    public DurableProjectManifest SaveResultSets(Guid ownerId, Guid projectId, DurableResultSetRecord[] resultSets, Guid? activeResultSetId)
    {
        ArgumentNullException.ThrowIfNull(resultSets);
        foreach (var rs in resultSets)
        {
            if (!Artifacts.TryGetVerifiedPath(rs.FrdSha256, out _, out _))
                throw new InvalidDataException($"Result set '{rs.Name}' FRD blob is missing or corrupt.");
            if (rs.DatSha256 != null && !Artifacts.TryGetVerifiedPath(rs.DatSha256, out _, out _))
                throw new InvalidDataException($"Result set '{rs.Name}' DAT blob is missing or corrupt.");
        }
        lock (_sync)
        {
            var current = RequireOwnedProjectLocked(ownerId, projectId);
            var updated = current with
            {
                ResultSets = resultSets,
                ActiveResultSetId = activeResultSetId,
                UpdatedUtc = DateTimeOffset.UtcNow
            };
            CheckDiskQuotasLocked(ownerId, updated);
            PersistManifestLocked(updated);
            _manifests[projectId] = updated;
            Artifacts.CollectGarbage(CollectLiveHashesLocked(), cleanStaging: false);
            return updated;
        }
    }

    public PostProcessingState LoadPostProcessingState(Guid ownerId, Guid projectId)
    {
        lock (_sync)
        {
            RequireOwnedProjectLocked(ownerId, projectId);
            string path = Path.Combine(ProjectDirectory(projectId), "postprocess.json");
            if (!File.Exists(path)) return PostProcessingState.Empty;
            try { return PostProcessingState.Deserialize(File.ReadAllBytes(path)); }
            catch (Exception error) when (error is IOException or InvalidDataException)
            { return PostProcessingState.Empty; }
        }
    }

    public void SavePostProcessingState(Guid ownerId, Guid projectId, PostProcessingState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        byte[] bytes = PostProcessingState.Serialize(state);
        lock (_sync)
        {
            RequireOwnedProjectLocked(ownerId, projectId);
            string dir = ProjectDirectory(projectId);
            DurableArtifactStore.EnsurePrivateDirectory(dir);
            string path = Path.Combine(dir, "postprocess.json");
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    stream.Write(bytes);
                    stream.Flush(flushToDisk: true);
                }
                File.Move(temp, path, overwrite: true);
            }
            finally { DurableArtifactStore.TryDelete(temp); }
        }
    }

    public DurableGarbageReport DeleteProject(Guid ownerId, Guid projectId)
    {
        string projectDir;
        lock (_sync)
        {
            RequireOwnedProjectLocked(ownerId, projectId);
            _manifests.Remove(projectId);
            projectDir = ProjectDirectory(projectId);
        }
        if (Directory.Exists(projectDir))
        {
            try { Directory.Delete(projectDir, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return CollectGarbage(cleanStaging: false);
    }

    public DurableArtifactRecord[] ListArtifacts(Guid ownerId, Guid projectId)
    {
        lock (_sync) return RequireOwnedProjectLocked(ownerId, projectId).Artifacts.ToArray();
    }

    public (DurableArtifactRecord Record, string VerifiedBlobPath) OpenOwnedArtifact(Guid ownerId, Guid projectId, Guid artifactId)
    {
        DurableArtifactRecord record;
        lock (_sync)
        {
            var manifest = RequireOwnedProjectLocked(ownerId, projectId);
            record = manifest.Artifacts.FirstOrDefault(item => item.ArtifactId == artifactId)
                ?? throw new DurableAuthException(404, "Artifact not found.");
        }
        if (!Artifacts.TryGetVerifiedPath(record.Sha256, out string blobPath, out _))
            throw new InvalidDataException("Stored artifact blob failed integrity verification.");
        return (record, blobPath);
    }

    /// <summary>
    /// Atomically publishes an updated manifest for an owned project after checking per-owner and global disk quotas.
    /// </summary>
    public DurableProjectManifest CommitManifest(Guid ownerId, DurableProjectManifest next,
        bool runGarbageCollection = true)
    {
        ArgumentNullException.ThrowIfNull(next);
        if (next.OwnerId != ownerId) throw new DurableAuthException(404, "Project not found.");
        if (next.Position < -1 || next.Position >= next.History.Length)
            throw new InvalidDataException("Project history position is out of range.");
        if (next.History.Length > Options.HistoryLimit)
            throw new InvalidDataException("Project history exceeds configured retention limit.");
        // Verify every referenced blob exists and matches its hash before publishing.
        foreach (var entry in next.History)
            if (!Artifacts.TryGetVerifiedPath(entry.BlobSha256, out _, out _))
                throw new InvalidDataException("Candidate revision blob is missing or corrupt.");
        foreach (var artifact in next.Artifacts)
            if (!Artifacts.TryGetVerifiedPath(artifact.Sha256, out _, out _))
                throw new InvalidDataException("Referenced project artifact is missing or corrupt.");
        if (next.ResultSets != null)
        {
            foreach (var rs in next.ResultSets)
            {
                if (!Artifacts.TryGetVerifiedPath(rs.FrdSha256, out _, out _))
                    throw new InvalidDataException("Referenced result set FRD blob is missing or corrupt.");
                if (rs.DatSha256 != null && !Artifacts.TryGetVerifiedPath(rs.DatSha256, out _, out _))
                    throw new InvalidDataException("Referenced result set DAT blob is missing or corrupt.");
            }
        }

        lock (_sync)
        {
            RequireOwnedProjectLocked(ownerId, next.ProjectId);
            CheckDiskQuotasLocked(ownerId, next);
            var stamped = next with { Version = SchemaVersion, UpdatedUtc = DateTimeOffset.UtcNow };
            PersistManifestLocked(stamped);
            _manifests[stamped.ProjectId] = stamped;
            if (runGarbageCollection)
                Artifacts.CollectGarbage(CollectLiveHashesLocked(), cleanStaging: false);
            return stamped;
        }
    }

    /// <summary>Checks whether adding <paramref name="additionalBytes"/> would fit within owner and global disk quotas.</summary>
    public void EnsureCanFitAdditionalBytes(Guid ownerId, long additionalBytes)
    {
        if (additionalBytes <= 0) return;
        lock (_sync)
        {
            long ownerBytes = EstimateOwnerDiskBytesLocked(ownerId);
            if (ownerBytes + additionalBytes > Options.MaxOwnerDiskBytes)
                throw new DurableQuotaException(413, $"This operation exceeds your account storage quota ({FormatBytes(Options.MaxOwnerDiskBytes)}). Delete unused projects or reduce archive size.");
            long totalBytes = EstimateTotalDiskBytesLocked();
            if (totalBytes + additionalBytes > Options.MaxTotalDiskBytes)
                throw new DurableQuotaException(507, "The server storage quota has been reached.");
        }
    }

    public long RemainingOwnerUploadBudget(Guid ownerId, long hardMax)
    {
        lock (_sync)
        {
            long ownerBytes = EstimateOwnerDiskBytesLocked(ownerId);
            long totalBytes = EstimateTotalDiskBytesLocked();
            long remaining = Math.Min(Options.MaxOwnerDiskBytes - ownerBytes, Options.MaxTotalDiskBytes - totalBytes);
            return Math.Clamp(remaining, 0, hardMax);
        }
    }

    public long OwnerDiskUsageBytes(Guid ownerId)
    {
        lock (_sync) return EstimateOwnerDiskBytesLocked(ownerId);
    }

    public DurableGarbageReport CollectGarbage(bool cleanStaging = true)
    {
        lock (_sync) return Artifacts.CollectGarbage(CollectLiveHashesLocked(), cleanStaging);
    }

    public void CleanProjectScratch(Guid projectId)
    {
        string scratch = Path.Combine(ProjectDirectory(projectId), "scratch");
        if (!Directory.Exists(scratch)) return;
        foreach (string file in Directory.EnumerateFiles(scratch)) DurableArtifactStore.TryDelete(file);
        foreach (string dir in Directory.EnumerateDirectories(scratch))
        {
            try { Directory.Delete(dir, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private void RecoverOnStartup()
    {
        if (!Directory.Exists(_projectsRoot)) return;
        foreach (string projectDir in Directory.EnumerateDirectories(_projectsRoot))
        {
            // Clean any interrupted atomic-write temp files and stale scratch files.
            foreach (string tmp in Directory.EnumerateFiles(projectDir, "*.tmp"))
                DurableArtifactStore.TryDelete(tmp);
            string scratch = Path.Combine(projectDir, "scratch");
            if (Directory.Exists(scratch))
            {
                foreach (string file in Directory.EnumerateFiles(scratch)) DurableArtifactStore.TryDelete(file);
                foreach (string sub in Directory.EnumerateDirectories(scratch))
                {
                    try { Directory.Delete(sub, recursive: true); }
                    catch (IOException) { }
                }
            }
            string manifestPath = Path.Combine(projectDir, "manifest.json");
            if (!File.Exists(manifestPath)) continue;
            var manifest = JsonSerializer.Deserialize<DurableProjectManifest>(File.ReadAllText(manifestPath), JsonOptions);
            if (manifest == null || manifest.Version != SchemaVersion) continue;
            if (manifest.Position < -1 || manifest.Position >= manifest.History.Length)
                throw new InvalidDataException($"Corrupt project manifest {manifest.ProjectId}: invalid history position.");
            // Verify every live blob referenced by the committed manifest.
            foreach (var entry in manifest.History)
                if (!Artifacts.TryGetVerifiedPath(entry.BlobSha256, out _, out _))
                    throw new InvalidDataException($"Committed snapshot blob missing or corrupt for project {manifest.ProjectId}.");
            foreach (var artifact in manifest.Artifacts)
                if (!Artifacts.TryGetVerifiedPath(artifact.Sha256, out _, out _))
                    throw new InvalidDataException($"Committed artifact blob missing or corrupt for project {manifest.ProjectId}.");
            if (manifest.ResultSets != null)
            {
                foreach (var rs in manifest.ResultSets)
                {
                    if (!Artifacts.TryGetVerifiedPath(rs.FrdSha256, out _, out _))
                        throw new InvalidDataException($"Committed result set FRD blob missing or corrupt for project {manifest.ProjectId}.");
                    if (rs.DatSha256 != null && !Artifacts.TryGetVerifiedPath(rs.DatSha256, out _, out _))
                        throw new InvalidDataException($"Committed result set DAT blob missing or corrupt for project {manifest.ProjectId}.");
                }
            }
            _manifests[manifest.ProjectId] = manifest;
        }
        // Safe startup GC removes any blobs/staging left behind by crashed publications before manifest rename.
        lock (_sync) Artifacts.CollectGarbage(CollectLiveHashesLocked(), cleanStaging: true);
    }

    private DurableProjectManifest RequireOwnedProjectLocked(Guid ownerId, Guid projectId)
        => _manifests.TryGetValue(projectId, out var manifest) && manifest.OwnerId == ownerId
            ? manifest
            : throw new DurableAuthException(404, "Project not found.");

    private void PersistManifestLocked(DurableProjectManifest manifest)
    {
        string path = Path.Combine(ProjectDirectory(manifest.ProjectId), "manifest.json");
        DurableArtifactStore.WriteJsonAtomically(path, manifest, JsonOptions);
    }

    private HashSet<string> CollectLiveHashesLocked()
    {
        var live = new HashSet<string>(StringComparer.Ordinal);
        foreach (var manifest in _manifests.Values)
        {
            foreach (var entry in manifest.History) live.Add(entry.BlobSha256.ToLowerInvariant());
            foreach (var artifact in manifest.Artifacts) live.Add(artifact.Sha256.ToLowerInvariant());
            if (manifest.ResultSets != null)
            {
                foreach (var rs in manifest.ResultSets)
                {
                    live.Add(rs.FrdSha256.ToLowerInvariant());
                    if (rs.DatSha256 != null) live.Add(rs.DatSha256.ToLowerInvariant());
                }
            }
        }
        return live;
    }

    private void CheckDiskQuotasLocked(Guid ownerId, DurableProjectManifest replacement)
    {
        long ownerBytes = EstimateOwnerDiskBytesLocked(ownerId, replacement);
        if (ownerBytes > Options.MaxOwnerDiskBytes)
            throw new DurableQuotaException(413, $"This revision exceeds your account storage quota ({FormatBytes(Options.MaxOwnerDiskBytes)}).");
        long totalBytes = EstimateTotalDiskBytesLocked(replacement);
        if (totalBytes > Options.MaxTotalDiskBytes)
            throw new DurableQuotaException(507, "The server storage quota has been reached.");
    }

    private long EstimateOwnerDiskBytesLocked(Guid ownerId, DurableProjectManifest? replacement = null)
    {
        var uniqueBlobs = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var manifest in _manifests.Values.Where(m => m.OwnerId == ownerId))
        {
            var effective = replacement != null && manifest.ProjectId == replacement.ProjectId ? replacement : manifest;
            CollectManifestBlobs(effective, uniqueBlobs);
        }
        if (replacement != null && !_manifests.ContainsKey(replacement.ProjectId))
            CollectManifestBlobs(replacement, uniqueBlobs);
        return uniqueBlobs.Values.Sum();
    }

    private long EstimateTotalDiskBytesLocked(DurableProjectManifest? replacement = null)
    {
        var uniqueBlobs = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var manifest in _manifests.Values)
        {
            var effective = replacement != null && manifest.ProjectId == replacement.ProjectId ? replacement : manifest;
            CollectManifestBlobs(effective, uniqueBlobs);
        }
        if (replacement != null && !_manifests.ContainsKey(replacement.ProjectId))
            CollectManifestBlobs(replacement, uniqueBlobs);
        return uniqueBlobs.Values.Sum();
    }

    private static long EstimateProjectDiskBytes(DurableProjectManifest manifest)
    {
        var uniqueBlobs = new Dictionary<string, long>(StringComparer.Ordinal);
        CollectManifestBlobs(manifest, uniqueBlobs);
        return uniqueBlobs.Values.Sum();
    }

    private static void CollectManifestBlobs(DurableProjectManifest manifest, Dictionary<string, long> blobs)
    {
        foreach (var entry in manifest.History) blobs[entry.BlobSha256.ToLowerInvariant()] = entry.ByteLength;
        foreach (var artifact in manifest.Artifacts) blobs[artifact.Sha256.ToLowerInvariant()] = artifact.ByteLength;
        if (manifest.ResultSets != null)
        {
            foreach (var rs in manifest.ResultSets)
            {
                blobs[rs.FrdSha256.ToLowerInvariant()] = rs.FrdByteLength;
                if (rs.DatSha256 != null) blobs[rs.DatSha256.ToLowerInvariant()] = rs.DatByteLength;
            }
        }
    }

    private static string NormalizeProjectName(string? name)
    {
        string trimmed = string.IsNullOrWhiteSpace(name) ? "Untitled project" : name.Trim();
        if (trimmed.Length > 80) throw new ArgumentException("Project name must be at most 80 characters.");
        foreach (char c in trimmed)
            if (char.IsControl(c)) throw new ArgumentException("Project name cannot contain control characters.");
        return trimmed;
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes >= 1024L * 1024 * 1024) return $"{bytes / (1024d * 1024 * 1024):0.##} GiB";
        if (bytes >= 1024L * 1024) return $"{bytes / (1024d * 1024):0.##} MiB";
        if (bytes >= 1024L) return $"{bytes / 1024d:0.##} KiB";
        return $"{bytes} B";
    }
}
