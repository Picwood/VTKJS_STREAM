using PrePoMax.Application;

internal static class ResultWorkerChecks
{
    internal static void Run(Action<bool, string> check, string project)
    {
        string? executable = Environment.GetEnvironmentVariable("PREPOMAX_TEST_RESULT_WORKER");
        if (!OperatingSystem.IsLinux() || string.IsNullOrEmpty(executable)) return;
        var root = Directory.CreateTempSubdirectory("result-worker-check-");
        try
        {
            using var baseline = new ProjectResultSession(root.FullName, false);
            var field = baseline.List(project).First(item => item is { Name: "STRESS", Component: "MISES" });
            using var worker = new ProjectResultSession(root.FullName, false, resultWorker: executable);
            string expected = Path.Combine(root.FullName, "expected.bin"), actual = Path.Combine(root.FullName, "actual.bin");
            foreach (double scale in new[] { 0d, 100d, -100d })
            {
                File.Delete(expected);
                File.Delete(actual);
                ProjectScene.Export(project, expected, field, scale, resultSession: baseline);
                ProjectScene.Export(project, actual, field, scale, resultSession: worker);
                check(worker.LastAccess?.RustWorker is { Used: true, RequestBytes: > 0, ResponseBytes: > 0 } &&
                      File.ReadAllBytes(expected).SequenceEqual(File.ReadAllBytes(actual)),
                      "Rust worker transfers exact scene values at the requested deformation scale");
            }
            var raw = field with { Component = "S11" };
            File.Delete(actual);
            ProjectScene.Export(project, actual, raw, resultSession: worker);
            check(worker.LastAccess?.RustWorker == null, "Other components use the regular indexed reader");
            check(worker.Fingerprint(project, field).Sha256 == baseline.Fingerprint(project, field).Sha256 &&
                  worker.LastAccess?.RustWorker == null, "Full-model fingerprints use the regular indexed reader");

            string bad = Install("bad-worker", "printf invalid > \"$4\"");
            foreach (string failed in new[] { bad, Path.Combine(root.FullName, "missing") })
            {
                File.Delete(actual);
                using var fallback = new ProjectResultSession(root.FullName, false, resultWorker: failed);
                ProjectScene.Export(project, actual, field, -100, resultSession: fallback);
                check(fallback.LastAccess?.RustWorker is { Used: false } &&
                      File.ReadAllBytes(expected).SequenceEqual(File.ReadAllBytes(actual)),
                      "Invalid or unavailable worker results fall back before scene export");
            }

            string started = Path.Combine(root.FullName, "started");
            string slow = Install("slow-worker", $"printf ready > '{started.Replace("'", "'\\''", StringComparison.Ordinal)}'\nexec sleep 60");
            using var cancellable = new ProjectResultSession(root.FullName, false, resultWorker: slow);
            cancellable.List(project);
            File.Delete(actual);
            using var stop = new CancellationTokenSource();
            var scene = Task.Run(() =>
            {
                try { ProjectScene.Export(project, actual, field, resultSession: cancellable, cancellationToken: stop.Token); }
                catch (OperationCanceledException) { return true; }
                return false;
            });
            bool launched = SpinWait.SpinUntil(() => File.Exists(started), TimeSpan.FromSeconds(5));
            stop.Cancel();
            bool cancelled = scene.GetAwaiter().GetResult();
            check(launched && cancelled && !File.Exists(actual) &&
                  !Directory.EnumerateDirectories(root.FullName, "worker-*", SearchOption.AllDirectories).Any(),
                  "Cancelling a running worker kills it and removes the transfer files");
        }
        finally { root.Delete(recursive: true); }

        string Install(string name, string code)
        {
            string path = Path.Combine(root.FullName, name);
            File.WriteAllText(path, "#!/bin/sh\n" + code + "\n");
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserExecute);
            return path;
        }
    }
}
