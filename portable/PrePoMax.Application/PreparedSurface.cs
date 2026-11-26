using System.Security.Cryptography;

namespace PrePoMax.Application;

// One private, atomically replaceable surface per local viewer cache. The
// envelope binds exact scene bytes to the source archive and exporter build.
internal sealed class PreparedSurface(FileStream stream, string cacheFile, byte[] sourceHash, bool fromCache)
{
    private const int HashBytes = 32;
    private static readonly byte[] Format =
    [
        .. "PMXSUR1\0"u8,
        .. typeof(ProjectScene).Module.ModuleVersionId.ToByteArray(),
        .. typeof(PrePoMax.Persistence.StaticProjectArchive).Module.ModuleVersionId.ToByteArray(),
        .. typeof(CaeModel.FeModel).Module.ModuleVersionId.ToByteArray(),
        .. typeof(CaeMesh.FeMesh).Module.ModuleVersionId.ToByteArray()
    ];
    private static int HeaderBytes => Format.Length + 2 * HashBytes;
    internal FileStream Stream { get; } = stream;
    internal bool FromCache { get; } = fromCache;

    internal static async Task<PreparedSurface?> OpenAsync(string project, string scene, CancellationToken stop)
    {
        string? directory = ViewerCache.OpenDirectory("viewer-surface");
        if (directory == null) return null;
        string cache = Path.Combine(directory, "surface.bin");

        using var archive = File.OpenRead(project);
        if (archive.Length > ProjectResultSession.MaximumArchiveBytes) return null;
        string identity = ProjectResultSession.CopyAndHash(archive, null, stop);
        byte[] hash = Convert.FromHexString(identity);
        var hit = await OpenCachedAsync(cache, hash, stop);
        if (hit != null) return new(hit, cache, hash, true);

        // Export a verified snapshot. Concurrent replacement of the original
        // path cannot associate new geometry with an older content identity.
        string snapshot = Path.Combine(Path.GetDirectoryName(scene)!, "surface-source.pma");
        try
        {
            archive.Position = 0;
            string copiedHash;
            try
            {
                using var destination = new FileStream(snapshot, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                copiedHash = ProjectResultSession.CopyAndHash(archive, destination, stop);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
            if (copiedHash != identity) throw new IOException("Project changed while preparing its surface.");
            ProjectScene.Export(snapshot, scene, cancellationToken: stop);
        }
        finally { if (File.Exists(snapshot)) File.Delete(snapshot); }
        return new(File.OpenRead(scene), cache, hash, false);
    }

    internal async Task StoreAsync(CancellationToken stop)
    {
        if (FromCache || stop.IsCancellationRequested) return;
        string temporary = cacheFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            try
            {
                Stream.Position = 0;
                byte[] digest = await SHA256.HashDataAsync(Stream, stop);
                Stream.Position = 0;
                await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    await output.WriteAsync(Format, stop);
                    await output.WriteAsync(sourceHash, stop);
                    await output.WriteAsync(digest, stop);
                    await Stream.CopyToAsync(output, stop);
                }
                stop.ThrowIfCancellationRequested();
                File.Move(temporary, cacheFile, overwrite: true);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            // Publication already succeeded. A later open can prepare again.
        }
    }

    private static async Task<FileStream?> OpenCachedAsync(string path, byte[] sourceHash, CancellationToken stop)
    {
        FileStream? input = null;
        bool keep = false;
        try
        {
            if (new FileInfo(path).LinkTarget != null) return null;
            input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            long bytes = input.Length - HeaderBytes;
            if (bytes is <= 0 or > ProjectScene.MaximumUploadBytes) return null;
            byte[] header = new byte[HeaderBytes];
            await input.ReadExactlyAsync(header, stop);
            if (!header.AsSpan(0, Format.Length).SequenceEqual(Format) ||
                !header.AsSpan(Format.Length, HashBytes).SequenceEqual(sourceHash)) return null;
            byte[] digest = await SHA256.HashDataAsync(input, stop);
            if (!header.AsSpan(Format.Length + HashBytes).SequenceEqual(digest)) return null;
            input.Position = HeaderBytes;
            keep = true;
            return input;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
        finally { if (!keep) input?.Dispose(); }
    }
}
