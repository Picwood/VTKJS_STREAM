using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PrePoMax.Application;

public sealed record StoredBlob(string Sha256, long ByteLength, string Path);

public sealed record DurableGarbageReport(int RemovedBlobs, long ReclaimedBytes, int RemovedStagingFiles, int RetainedBlobs);

/// <summary>
/// Content-addressed immutable blob store backed by private filesystem directories.
/// Writes stage to temporary files, fsync, and move atomically. Reads can verify SHA-256 integrity.
/// </summary>
public sealed class DurableArtifactStore
{
    public const string KindSnapshot = "pma-snapshot";
    public const string KindSourceImport = "source-import";
    public const string KindResultFrd = "result-frd";
    public const string KindResultDat = "result-dat";
    public const string KindGeometry = "geometry";
    public const string KindMaterialLibrary = "material-library";
    public const string KindDistribution = "distribution";
    public const string KindToolInput = "tool-input";

    private readonly string _blobsRoot;
    private readonly string _stagingRoot;

    public DurableArtifactStore(string root)
    {
        string full = Path.GetFullPath(root);
        _blobsRoot = Path.Combine(full, "blobs");
        _stagingRoot = Path.Combine(full, "staging");
        EnsurePrivateDirectory(full);
        EnsurePrivateDirectory(_blobsRoot);
        EnsurePrivateDirectory(_stagingRoot);
    }

    public StoredBlob StoreFile(string sourcePath, CancellationToken stop = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        using var input = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, FileOptions.SequentialScan);
        return StoreStream(input, stop);
    }

    public StoredBlob StoreBytes(ReadOnlySpan<byte> bytes)
    {
        string sha = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        string destination = BlobPath(sha);
        if (TryReuseExisting(destination, sha, bytes.Length, out var existing))
            return existing;
        string staged = Path.Combine(_stagingRoot, $"blob-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var output = CreatePrivateFile(staged))
            {
                output.Write(bytes);
                output.Flush(flushToDisk: true);
            }
            return PromoteStaged(staged, destination, sha, bytes.Length);
        }
        finally { TryDelete(staged); }
    }

    public StoredBlob StoreStream(Stream input, CancellationToken stop = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        string staged = Path.Combine(_stagingRoot, $"blob-{Guid.NewGuid():N}.tmp");
        try
        {
            long length = 0;
            string sha;
            using (var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            using (var output = CreatePrivateFile(staged))
            {
                byte[] buffer = new byte[64 * 1024];
                int read;
                while ((read = input.Read(buffer, 0, buffer.Length)) != 0)
                {
                    stop.ThrowIfCancellationRequested();
                    hasher.AppendData(buffer, 0, read);
                    output.Write(buffer, 0, read);
                    length += read;
                }
                output.Flush(flushToDisk: true);
                sha = Convert.ToHexString(hasher.GetHashAndReset()).ToLowerInvariant();
            }
            string destination = BlobPath(sha);
            if (TryReuseExisting(destination, sha, length, out var existing))
                return existing;
            return PromoteStaged(staged, destination, sha, length);
        }
        finally { TryDelete(staged); }
    }

    public string BlobPath(string sha256)
    {
        string normalized = NormalizeSha256(sha256);
        return Path.Combine(_blobsRoot, normalized[..2], normalized + ".blob");
    }

    public bool TryGetVerifiedPath(string sha256, out string path, out long byteLength)
    {
        path = "";
        byteLength = 0;
        string normalized;
        try { normalized = NormalizeSha256(sha256); }
        catch (ArgumentException) { return false; }
        string candidate = Path.Combine(_blobsRoot, normalized[..2], normalized + ".blob");
        if (!File.Exists(candidate)) return false;
        var info = new FileInfo(candidate);
        if (info.LinkTarget != null) return false;
        string actual = ComputeSha256(candidate);
        if (!actual.Equals(normalized, StringComparison.Ordinal)) return false;
        path = candidate;
        byteLength = info.Length;
        return true;
    }

    public long TotalBlobBytes()
    {
        long total = 0;
        if (!Directory.Exists(_blobsRoot)) return 0;
        foreach (string file in Directory.EnumerateFiles(_blobsRoot, "*.blob", SearchOption.AllDirectories))
        {
            try { total += new FileInfo(file).Length; }
            catch (IOException) { }
        }
        return total;
    }

    /// <summary>
    /// Removes only unreferenced blobs and orphaned staging files. Never removes any SHA-256 in liveHashes.
    /// </summary>
    public DurableGarbageReport CollectGarbage(IReadOnlySet<string> liveHashes, bool cleanStaging = true)
    {
        int removedBlobs = 0;
        long reclaimedBytes = 0;
        int retainedBlobs = 0;
        int removedStaging = 0;

        if (Directory.Exists(_blobsRoot))
        {
            foreach (string file in Directory.EnumerateFiles(_blobsRoot, "*", SearchOption.AllDirectories))
            {
                string name = Path.GetFileName(file);
                if (!name.EndsWith(".blob", StringComparison.Ordinal))
                {
                    TryDelete(file);
                    removedStaging++;
                    continue;
                }
                string hash = name[..^5].ToLowerInvariant();
                if (liveHashes.Contains(hash))
                {
                    retainedBlobs++;
                    continue;
                }
                try
                {
                    long size = new FileInfo(file).Length;
                    File.Delete(file);
                    removedBlobs++;
                    reclaimedBytes += size;
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        if (cleanStaging && Directory.Exists(_stagingRoot))
        {
            foreach (string file in Directory.EnumerateFiles(_stagingRoot))
            {
                if (TryDelete(file)) removedStaging++;
            }
        }

        return new DurableGarbageReport(removedBlobs, reclaimedBytes, removedStaging, retainedBlobs);
    }

    /// <summary>Sanitizes an artifact filename to a safe basename with zero desktop directory paths.</summary>
    public static string SanitizeFileName(string? fileName, string fallback)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return fallback;
        // Strip both Unix and Windows path separators so desktop absolute paths are never retained.
        int slash = fileName.LastIndexOfAny(['/', '\\']);
        string name = slash >= 0 ? fileName[(slash + 1)..] : fileName;
        name = name.Trim();
        if (name.Length == 0 || name is "." or "..") return fallback;
        var clean = new StringBuilder(Math.Min(name.Length, 128));
        foreach (char c in name)
        {
            if (clean.Length >= 128) break;
            if (char.IsControl(c) || c is ':' or '<' or '>' or '"' or '|' or '?' or '*') clean.Append('_');
            else clean.Append(c);
        }
        string result = clean.ToString().Trim('.');
        return result.Length == 0 ? fallback : result;
    }

    public static string NormalizeSha256(string sha256)
    {
        if (string.IsNullOrWhiteSpace(sha256) || sha256.Length != 64)
            throw new ArgumentException("SHA-256 digest must be 64 hexadecimal characters.");
        foreach (char c in sha256)
            if (!Uri.IsHexDigit(c)) throw new ArgumentException("SHA-256 digest must be hexadecimal.");
        return sha256.ToLowerInvariant();
    }

    public static string ComputeSha256(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, FileOptions.SequentialScan);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    internal static void WriteJsonAtomically<T>(string path, T value, JsonSerializerOptions options)
    {
        string directory = Path.GetDirectoryName(path) ?? throw new ArgumentException("Invalid path.", nameof(path));
        EnsurePrivateDirectory(directory);
        string staged = Path.Combine(directory, Path.GetFileName(path) + $".{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = CreatePrivateFile(staged))
            {
                JsonSerializer.Serialize(stream, value, options);
                stream.Flush(flushToDisk: true);
            }
            File.Move(staged, path, overwrite: true);
        }
        finally { TryDelete(staged); }
    }

    internal static void EnsurePrivateDirectory(string path)
    {
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(path);
        else Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    internal static FileStream CreatePrivateFile(string path)
    {
        if (OperatingSystem.IsWindows())
            return new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 64 * 1024);
        return new FileStream(path, new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.None,
            BufferSize = 64 * 1024,
            UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite,
        });
    }

    internal static bool TryDelete(string path)
    {
        try
        {
            if (!File.Exists(path)) return false;
            File.Delete(path);
            return true;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    private bool TryReuseExisting(string destination, string sha, long expectedLength, out StoredBlob blob)
    {
        blob = default!;
        if (!File.Exists(destination)) return false;
        var info = new FileInfo(destination);
        if (info.LinkTarget != null || info.Length != expectedLength) return false;
        if (!ComputeSha256(destination).Equals(sha, StringComparison.Ordinal)) return false;
        blob = new StoredBlob(sha, info.Length, destination);
        return true;
    }

    private StoredBlob PromoteStaged(string staged, string destination, string sha, long length)
    {
        EnsurePrivateDirectory(Path.GetDirectoryName(destination)!);
        try
        {
            File.Move(staged, destination, overwrite: false);
        }
        catch (IOException) when (File.Exists(destination))
        {
            // Another writer committed the identical content concurrently; verify before reusing.
            if (!TryReuseExisting(destination, sha, length, out var concurrent))
                File.Move(staged, destination, overwrite: true);
            else
                return concurrent;
        }
        return new StoredBlob(sha, length, destination);
    }
}
