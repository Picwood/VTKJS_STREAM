using System.Diagnostics;
using System.Security.Cryptography;
using CaeResults;

namespace PrePoMax.Application;

public sealed record ResultWorkerAccess(bool Used, long RequestBytes, long ResponseBytes, double Milliseconds);

public sealed record ResultSessionAccess(bool CacheHit, bool Retained, long LoadAllocatedBytes,
    double IdentityMilliseconds, double SnapshotMilliseconds, ResultLoadTimings Load)
{
    public bool Indexed { get; init; }
    public int IndexedFieldRecords { get; init; }
    public long IndexMetadataBytes { get; init; }
    public long IndexTopologyBytes { get; init; }
    public bool ReusedTopology { get; init; }
    public int DecodedFieldRecords { get; init; }
    public double SelectedDecodeMilliseconds { get; init; }
    public long SelectedAllocatedBytes { get; init; }
    public int ProjectedNodeCount { get; init; }
    public bool UsedPreparedResults { get; init; }
    public double PreparedWriteMilliseconds { get; init; }
    public ResultWorkerAccess? RustWorker { get; init; }
}

/// <summary>
/// Serial-use, single-entry result session. Eligible binary results retain a disk payload, metadata
/// index and, when it fits, a surface and node lookup. Other formats retain a decoded collection
/// within a load-allocation budget. Every retained access verifies source content. The admission
/// budget is not a process RSS or peak allocation limit.
/// </summary>
public sealed class ProjectResultSession : IDisposable
{
    public const long DefaultRetentionBudgetBytes = 512L * 1024 * 1024;
    public const long MaximumArchiveBytes = 2L * 1024 * 1024 * 1024;
    private sealed record Entry(string Hash, FeResults? Results, ResultField[] Fields, long AllocatedBytes,
                                BinaryResultIndex? Index = null) : IDisposable
    {
        public void Dispose() => Index?.Dispose();
    }
    private readonly long _retentionBudget;
    private readonly bool _useBinaryIndex;
    private readonly bool _prepareResults;
    private readonly string? _workspaceResultCache;
    private readonly bool _requireIndex;
    private readonly string? _scratchRoot;
    private readonly string? _resultWorker;
    private Entry? _entry;
    private bool _disposed;
    public ResultSessionAccess? LastAccess { get; private set; }
    public int RetainedEntries => _entry == null ? 0 : 1;
    public long LoadCount { get; private set; }
    public long HitCount { get; private set; }
    internal string? RetainedSourceHash => _entry?.Hash;

    public ProjectResultSession(long retentionBudgetBytes = DefaultRetentionBudgetBytes, bool useBinaryIndex = true,
                                bool prepareResults = false)
        : this(null, false, retentionBudgetBytes, useBinaryIndex, prepareResults) { }

    internal ProjectResultSession(string? scratchRoot, bool requireIndex, long retentionBudgetBytes = DefaultRetentionBudgetBytes,
                                  bool useBinaryIndex = true, bool prepareResults = false, string? resultWorker = null,
                                  string? workspaceResultCache = null)
    {
        if (retentionBudgetBytes < 0) throw new ArgumentOutOfRangeException(nameof(retentionBudgetBytes));
        _retentionBudget = retentionBudgetBytes;
        _useBinaryIndex = useBinaryIndex;
        _prepareResults = prepareResults;
        _workspaceResultCache = workspaceResultCache;
        _requireIndex = requireIndex;
        _scratchRoot = scratchRoot;
        _resultWorker = Path.IsPathFullyQualified(resultWorker ?? "") ? resultWorker : null;
    }

    public ResultField[] List(string path, CancellationToken cancellationToken = default)
        => Use(path, cancellationToken, entry => (ResultField[])entry.Fields.Clone());

    public ResultFingerprint Fingerprint(string path, ResultField selected, CancellationToken cancellationToken = default)
        => ProjectResults.Fingerprint(Values(path, selected, false, cancellationToken), selected);

    internal ResultValues Values(string path, ResultField selected, bool displacement, CancellationToken cancellationToken,
                                 bool surfaceOnly = false)
        => Use(path, cancellationToken, entry =>
        {
            var watch = Stopwatch.StartNew();
            long before = GC.GetTotalAllocatedBytes(precise: true);
            int decoded = 0;
            int projectedNodes = 0;
            var values = entry.Index is { } index
                ? index.Values(selected, displacement, surfaceOnly, cancellationToken, out decoded, out projectedNodes, _resultWorker)
                : ProjectResults.Values(entry.Results ?? throw new InvalidDataException("Project contains no results."), selected, displacement);
            cancellationToken.ThrowIfCancellationRequested();
            LastAccess = LastAccess! with
            {
                DecodedFieldRecords = decoded,
                ReusedTopology = entry.Index is { TopologyBytes: > 0 },
                SelectedDecodeMilliseconds = watch.Elapsed.TotalMilliseconds,
                SelectedAllocatedBytes = GC.GetTotalAllocatedBytes(precise: true) - before,
                ProjectedNodeCount = projectedNodes,
                RustWorker = entry.Index?.LastWorkerAccess
            };
            return values;
        });

    // A web import calls this after accepting the revision. An undo or a
    // failed candidate can release its active index without publishing a cache.
    internal void StoreAcceptedResults(CancellationToken stop)
    {
        if (stop.IsCancellationRequested || _workspaceResultCache == null ||
            _entry is not { Index: { IsPrepared: false } index } entry || LastAccess is not { } access)
            return;
        string? cache = OpenResultCacheDirectory(_workspaceResultCache);
        if (cache == null) return;
        var watch = Stopwatch.StartNew();
        try { index.TryStorePrepared(cache, entry.Hash, stop); }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        LastAccess = access with { PreparedWriteMilliseconds = watch.Elapsed.TotalMilliseconds };
    }

    private static string? OpenResultCacheDirectory(string cacheSpec)
    {
        if (!Path.IsPathFullyQualified(cacheSpec)) return ViewerCache.OpenDirectory(cacheSpec);
        try
        {
            DurableArtifactStore.EnsurePrivateDirectory(cacheSpec);
            var info = new DirectoryInfo(cacheSpec);
            return info.LinkTarget == null ? cacheSpec : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }

    private T Use<T>(string path, CancellationToken stop, Func<Entry, T> action)
    {
        var entry = Get(path, stop);
        try { return action(entry); }
        finally { if (!ReferenceEquals(entry, _entry)) entry.Dispose(); }
    }

    private Entry Get(string path, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        LastAccess = null;
        cancellationToken.ThrowIfCancellationRequested();
        // Keep the same file handle through hashing and snapshot creation. Replacement of the path
        // cannot redirect the second pass; in-place changes between passes fail the hash comparison.
        using var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (source.Length > MaximumArchiveBytes) throw new InvalidDataException("Result session archive exceeds 2 GiB.");
        if (_retentionBudget == 0 || (!_useBinaryIndex && source.Length > _retentionBudget))
        {
            // Do not add hashing/copying overhead to large archives we will not retain.
            Evict();
            var uncached = Decode(path, "", cancellationToken, out var loadTimings);
            LoadCount++;
            LastAccess = new(false, false, uncached.AllocatedBytes, 0, 0, loadTimings);
            return uncached;
        }
        var watch = Stopwatch.StartNew();
        string identity = CopyAndHash(source, null, cancellationToken);
        double identityMilliseconds = watch.Elapsed.TotalMilliseconds;
        if (_entry is { } cached && cached.Hash == identity)
        {
            HitCount++;
            LastAccess = Access(cached, true, true, identityMilliseconds, 0, new(0, 0));
            return cached;
        }

        // Drop the previous decoded collection before loading another; failed loads never cache.
        Evict();
        string? cacheName = _workspaceResultCache ?? (_prepareResults ? "viewer-results" : null);
        string? cache = _useBinaryIndex && cacheName != null ? OpenResultCacheDirectory(cacheName) : null;
        if (cache != null)
        {
            watch.Restart();
            long before = GC.GetTotalAllocatedBytes(precise: true);
            if (BinaryResultIndex.TryOpenPrepared(cache, identity, _retentionBudget, cancellationToken) is { } prepared)
            {
                var restored = new Entry(identity, null, prepared.Fields, GC.GetTotalAllocatedBytes(precise: true) - before, prepared);
                _entry = restored;
                LoadCount++;
                LastAccess = Access(restored, false, true, identityMilliseconds, 0, new(0, watch.Elapsed.TotalMilliseconds));
                return restored;
            }
        }
        string directory = ProjectScratch.Create(_scratchRoot, "prepomax-result-session-");
        try
        {
            string snapshot = Path.Combine(directory, "snapshot.pma");
            watch.Restart();
            source.Position = 0;
            using (var destination = new FileStream(snapshot, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                if (CopyAndHash(source, destination, cancellationToken) != identity)
                    throw new IOException("Project changed while creating the result snapshot.");
            double snapshotMilliseconds = watch.Elapsed.TotalMilliseconds;
            var entry = LoadEntry(snapshot, identity, cancellationToken, out var timings);
            try
            {
                bool retain = entry.Index is { } index ? index.MetadataBytes + index.TopologyBytes <= _retentionBudget
                    : source.Length <= _retentionBudget && entry.AllocatedBytes <= _retentionBudget;
                double writeMilliseconds = 0;
                if (retain && _prepareResults && cache != null && entry.Index is { } indexed)
                {
                    // The validated volume payload is now owned by the index.
                    File.Delete(snapshot);
                    watch.Restart();
                    indexed.TryStorePrepared(cache, identity, cancellationToken);
                    writeMilliseconds = watch.Elapsed.TotalMilliseconds;
                }
                if (retain) _entry = entry;
                LoadCount++;
                LastAccess = Access(entry, false, retain, identityMilliseconds, snapshotMilliseconds, timings)
                    with { PreparedWriteMilliseconds = writeMilliseconds };
                return entry;
            }
            catch { entry.Dispose(); throw; }
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    private static ResultSessionAccess Access(Entry entry, bool hit, bool retained, double identity, double snapshot, ResultLoadTimings timings)
        => new(hit, retained, entry.AllocatedBytes, identity, snapshot, timings)
        {
            Indexed = entry.Index != null,
            IndexedFieldRecords = entry.Index?.RecordCount ?? 0,
            IndexMetadataBytes = entry.Index?.MetadataBytes ?? 0,
            IndexTopologyBytes = entry.Index?.TopologyBytes ?? 0,
            UsedPreparedResults = entry.Index?.IsPrepared == true
        };

    private Entry LoadEntry(string path, string identity, CancellationToken stop, out ResultLoadTimings timings)
    {
        long before = GC.GetTotalAllocatedBytes(precise: true);
        ResultLoadTimings attempt = new(0, 0);
        if (_useBinaryIndex && BinaryResultIndex.TryOpen(path, _retentionBudget, stop, out attempt, _scratchRoot) is { } index)
        {
            if (_requireIndex && index.TopologyBytes == 0)
            {
                index.Dispose();
                throw new NotSupportedException("The result topology exceeds the indexed viewer budget.");
            }
            timings = attempt;
            return new(identity, null, index.Fields, Math.Max(0, GC.GetTotalAllocatedBytes(precise: true) - before), index);
        }
        if (_requireIndex) throw new NotSupportedException("The result payload is unavailable to the indexed reader.");
        var eager = Decode(path, identity, stop, out var loaded);
        timings = new(attempt.ArchiveMilliseconds + loaded.ArchiveMilliseconds, attempt.DecodeMilliseconds + loaded.DecodeMilliseconds);
        return eager with { AllocatedBytes = Math.Max(0, GC.GetTotalAllocatedBytes(precise: true) - before) };
    }

    private static Entry Decode(string path, string identity, CancellationToken cancellationToken, out ResultLoadTimings timings)
    {
        long before = GC.GetTotalAllocatedBytes(precise: true);
        var results = ProjectResults.Load(path, cancellationToken, out timings);
        var fields = results == null ? [] : ProjectResults.Fields(results);
        // Process-wide allocation delta deliberately overestimates admission if other work runs.
        long allocated = Math.Max(0, GC.GetTotalAllocatedBytes(precise: true) - before);
        cancellationToken.ThrowIfCancellationRequested();
        return new(identity, results, fields, allocated);
    }

    internal static string CopyAndHash(Stream source, Stream? destination, CancellationToken cancellationToken)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = new byte[128 * 1024];
        long total = 0;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int read = source.Read(buffer, 0, buffer.Length);
            if (read == 0) break;
            total += read;
            if (total > MaximumArchiveBytes) throw new InvalidDataException("Result session archive exceeds 2 GiB.");
            hash.AppendData(buffer, 0, read);
            destination?.Write(buffer, 0, read);
        }
        cancellationToken.ThrowIfCancellationRequested();
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    public void Clear()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Evict();
        LastAccess = null;
    }

    public void Dispose()
    {
        Evict();
        LastAccess = null;
        _disposed = true;
    }

    private void Evict()
    {
        var previous = _entry;
        _entry = null;
        previous?.Dispose();
    }
}
