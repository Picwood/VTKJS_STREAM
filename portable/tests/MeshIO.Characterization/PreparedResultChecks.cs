using System.IO.Compression;
using PrePoMax.Application;

internal static class PreparedResultChecks
{
    internal static void Run(Action<bool, string> check, string project)
    {
        if (!OperatingSystem.IsLinux()) return;
        var root = Directory.CreateTempSubdirectory("prepared-result-checks-");
        string? previous = Environment.GetEnvironmentVariable("XDG_CACHE_HOME");
        try
        {
            Environment.SetEnvironmentVariable("XDG_CACHE_HOME", root.FullName);
            string directory = Path.Combine(root.FullName, "prepomax", "viewer-results");
            string cache = Path.Combine(directory, "results.bin");
            string pending = Path.Combine(directory, "results.pending");
            string Scene(string name) => Path.Combine(root.FullName, name + ".bin");
            using var initial = new ProjectResultSession(prepareResults: true);
            var catalog = initial.List(project);
            var field = catalog.First(item => item.Component == "MISES");
            var fingerprint = initial.Fingerprint(project, field);
            ProjectScene.Export(project, Scene("expected"), field, -100, resultSession: initial);
            check(File.Exists(cache) && !File.Exists(pending) &&
                  initial.LastAccess is { UsedPreparedResults: false, Indexed: true, ProjectedNodeCount: > 0 },
                  "first indexed result session prepares a bounded local cache");
            initial.Clear();

            string[] ScratchIndexes() => Directory.GetDirectories(Path.GetTempPath(), "prepomax-result-index-*").Order().ToArray();
            var before = ScratchIndexes();
            using var reopened = new ProjectResultSession(null, false, prepareResults: true,
                resultWorker: Environment.GetEnvironmentVariable("PREPOMAX_TEST_RESULT_WORKER"));
            check(reopened.List(project).SequenceEqual(catalog) && before.SequenceEqual(ScratchIndexes()) &&
                  reopened.LastAccess is { UsedPreparedResults: true, CacheHit: false, SnapshotMilliseconds: 0 },
                  "new result session restores the catalog without an extracted temporary payload");
            ProjectScene.Export(project, Scene("restored"), field, -100, resultSession: reopened);
            check(File.ReadAllBytes(Scene("restored")).SequenceEqual(File.ReadAllBytes(Scene("expected"))) &&
                  reopened.LastAccess is { UsedPreparedResults: true, ProjectedNodeCount: > 0, DecodedFieldRecords: 2, RustWorker: null },
                  "prepared topology, mapping and payload reproduce exact deformed scene bytes");
            var restored = reopened.Fingerprint(project, field);
            check(restored.Sha256 == fingerprint.Sha256 && restored.Units == fingerprint.Units &&
                  restored.ValueCount == fingerprint.ValueCount && reopened.LastAccess is { ProjectedNodeCount: 0 },
                  "prepared payload preserves full result values and units");

            // Changing valid archive bytes must invalidate the prepared entry.
            string changed = Path.Combine(root.FullName, "changed.pma");
            File.Copy(project, changed);
            using (var zip = ZipFile.Open(changed, ZipArchiveMode.Update)) zip.Comment = "revised archive";
            byte[] originalCache = File.ReadAllBytes(cache);
            using (var writer = new FileStream(Path.Combine(directory, "writer.lock"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            using (var busy = new ProjectResultSession(prepareResults: true))
            {
                check(busy.List(changed).SequenceEqual(catalog) && busy.LastAccess is { UsedPreparedResults: false } &&
                      originalCache.SequenceEqual(File.ReadAllBytes(cache)),
                      "a concurrent cache writer leaves the current entry intact while validation proceeds");
            }
            File.WriteAllText(pending, "interrupted cache write");
            using (var revised = new ProjectResultSession(prepareResults: true))
            {
                check(revised.List(changed).SequenceEqual(catalog) && revised.LastAccess is { UsedPreparedResults: false } &&
                      !File.Exists(pending) && !originalCache.SequenceEqual(File.ReadAllBytes(cache)),
                      "changed archive content rebuilds the cache and replaces interrupted staging");
            }
            check(reopened.Fingerprint(project, field).Sha256 == fingerprint.Sha256,
                  "an open reader stays bound to its verified payload after cache replacement");
            reopened.Clear();
            using (var file = new FileStream(cache, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                file.Position = file.Length - 1;
                int value = file.ReadByte();
                file.Position--;
                file.WriteByte((byte)(value ^ 1));
            }
            using var rebuilt = new ProjectResultSession(prepareResults: true);
            check(rebuilt.List(changed).SequenceEqual(catalog) && rebuilt.LastAccess is { UsedPreparedResults: false },
                  "cache checksum corruption falls back to validation and preparation");
            using var next = new ProjectResultSession(prepareResults: true);
            check(next.List(changed).SequenceEqual(catalog) && next.LastAccess is { UsedPreparedResults: true },
                  "the rebuilt cache is usable by a fresh session");
            using var metadataOnly = new ProjectResultSession(next.LastAccess!.IndexMetadataBytes, prepareResults: true);
            check(metadataOnly.List(changed).SequenceEqual(catalog) &&
                  metadataOnly.LastAccess is { UsedPreparedResults: false, IndexTopologyBytes: 0 },
                  "prepared reopen honors a smaller retention budget");

            string webCache = Path.Combine(root.FullName, "prepomax", "web-results", "results.bin");
            using (var web = new ProjectResultSession(root.FullName, true, workspaceResultCache: "web-results"))
            {
                check(web.List(project).SequenceEqual(catalog) && web.LastAccess is { UsedPreparedResults: false } &&
                      !File.Exists(webCache), "web preparation stays private until the revision is accepted");
                using var aborted = new CancellationTokenSource();
                aborted.Cancel();
                web.StoreAcceptedResults(aborted.Token);
                check(!File.Exists(webCache), "cancelled cache publication leaves the existing entry alone");
                web.StoreAcceptedResults(default);
                check(File.Exists(webCache), "accepted web results persist independently of the workspace");
            }
            using var freshWeb = new ProjectResultSession(root.FullName, true, workspaceResultCache: "web-results");
            check(freshWeb.List(project).SequenceEqual(catalog) && freshWeb.LastAccess is { UsedPreparedResults: true },
                  "a different web result session restores the accepted prepared archive");
            byte[] acceptedCache = File.ReadAllBytes(webCache);
            using (var unaccepted = new ProjectResultSession(root.FullName, true, workspaceResultCache: "web-results"))
                check(unaccepted.List(changed).SequenceEqual(catalog) && unaccepted.LastAccess is { UsedPreparedResults: false } &&
                      acceptedCache.SequenceEqual(File.ReadAllBytes(webCache)),
                      "a verified but unaccepted candidate cannot replace the web cache");
        }
        finally
        {
            Environment.SetEnvironmentVariable("XDG_CACHE_HOME", previous);
            root.Delete(recursive: true);
        }
    }
}
