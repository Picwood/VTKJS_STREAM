using System.Security.Cryptography;
using System.Text;
using Mustelem.Application;
using Mustelem.Persistence;

internal static class DurableWorkspaceStoreChecks
{
    public static void Run(Action<bool, string> check)
    {
        string root = Directory.CreateTempSubdirectory("durable-m02-checks-").FullName;
        try
        {
            var options = new DurableStorageOptions
            {
                StorageRoot = Path.Combine(root, "store"),
                RequireAuthentication = true,
                IsolateResultCaches = true,
                SessionLifetime = TimeSpan.FromMinutes(10),
                MaxActiveSessions = 3,
                MaxProjectsPerOwner = 2,
                HistoryLimit = 4,
                MaxOwnerDiskBytes = 10L * 1024 * 1024,
                MaxTotalDiskBytes = 20L * 1024 * 1024,
            };

            var store = new DurableProjectStore(options);

            // --- Owner registration, credential validation and token hashing ---
            bool badUser = false;
            try { store.Owners.Register("local-spoof", "Password123!"); }
            catch (DurableAuthException e) when (e.Status == 400) { badUser = true; }
            check(badUser, "reserved local- username prefix is rejected");

            bool shortPass = false;
            try { store.Owners.Register("alice", "short"); }
            catch (DurableAuthException e) when (e.Status == 400) { shortPass = true; }
            check(shortPass, "short password is rejected");

            var alice = store.Owners.Register("alice", "AlicePass#2026");
            var bob = store.Owners.Register("bob", "BobPass#2026");

            bool dupUser = false;
            try { store.Owners.Register("ALICE", "OtherPass#2026"); }
            catch (DurableAuthException e) when (e.Status == 409) { dupUser = true; }
            check(dupUser, "duplicate username is rejected case-insensitively");

            bool badLogin = false;
            try { store.Owners.Authenticate("alice", "WrongPass#2026"); }
            catch (DurableAuthException e) when (e.Status == 401) { badLogin = true; }
            check(badLogin, "wrong password is rejected");

            var aliceSession = store.Owners.Authenticate("alice", "AlicePass#2026");
            var bobSession = store.Owners.Authenticate("bob", "BobPass#2026");
            string sessionsFile = File.ReadAllText(Path.Combine(options.StorageRoot, "auth", "sessions.json"));
            check(!sessionsFile.Contains(aliceSession.Token, StringComparison.Ordinal) &&
                  !sessionsFile.Contains(bobSession.Token, StringComparison.Ordinal),
                "raw session tokens are never written to disk");

            // --- Two projects per owner, project quota, cross-owner denial ---
            var aliceP1 = store.CreateProject(alice.Id, "Cube study");
            var aliceP2 = store.CreateProject(alice.Id, "Shared baseline");
            bool overProjectQuota = false;
            try { store.CreateProject(alice.Id, "Third project"); }
            catch (DurableQuotaException e) when (e.Status == 409) { overProjectQuota = true; }
            check(overProjectQuota, "max projects per owner quota is enforced");

            var bobP1 = store.CreateProject(bob.Id, "Bob cube");
            check(store.ListProjects(alice.Id).Length == 2 && store.ListProjects(bob.Id).Length == 1,
                "project listing is strictly scoped to owner");
            check(store.FindOwnedProject(bob.Id, aliceP1.ProjectId) == null,
                "cross-owner project lookup returns null");
            bool crossRenameDenied = false;
            try { store.RenameProject(bob.Id, aliceP1.ProjectId, "Stolen"); }
            catch (DurableAuthException e) when (e.Status == 404) { crossRenameDenied = true; }
            check(crossRenameDenied, "cross-owner project rename is rejected with 404");

            // --- Sanitized artifact names (no desktop absolute paths) ---
            check(DurableArtifactStore.SanitizeFileName(@"C:\Users\alice\Desktop\secret\beam.inp", "x.inp") == "beam.inp",
                "Windows absolute desktop paths are stripped to basename");
            check(DurableArtifactStore.SanitizeFileName("/home/alice/private/results.frd", "x.frd") == "results.frd",
                "POSIX absolute desktop paths are stripped to basename");

            // --- Build real PMA + FRD snapshots and commit typed commands durably ---
            string fixtureFrd = Path.Combine(AppContext.BaseDirectory, "fixtures/archive-cube.frd");
            string stageDir = Path.Combine(root, "work");
            Directory.CreateDirectory(stageDir);
            string basePma = Path.Combine(stageDir, "base.pma");
            StaticProjectArchive.Save(basePma, new StaticModelWorkflow(1).Model, File.ReadAllBytes(fixtureFrd));
            byte[] basePmaBytes = File.ReadAllBytes(basePma);

            DurableProjectManifest CommitInto(DurableProjectStore targetStore, Guid ownerId, DurableProjectManifest manifest,
                out ProjectCommandSession session, out MaterialCommandReceipt firstReceipt, out MaterialRenameReceipt renameReceipt,
                string sourceFileName, string frdFileName)
            {
                var current = manifest;
                var artifacts = new List<DurableArtifactRecord>(current.Artifacts);
                DurableArtifactRecord? pendingArtifact = null;

                var local = new ProjectCommandSession(
                    targetStore.ProjectScratchDirectory(current.ProjectId),
                    targetStore.Options.HistoryLimit,
                    targetStore.Options.MaxCompletedCommands,
                    candidate => targetStore.Artifacts.StoreFile(candidate),
                    nextSession =>
                    {
                        var entries = nextSession.History.Select(item =>
                            new DurableRevisionEntry(item.SnapshotId, item.BlobSha256, item.ByteLength, item.CommandId,
                                IsReadOnly: false, ReadOnlyMetadata: null, DateTimeOffset.UtcNow)).ToArray();
                        var nextArtifacts = new List<DurableArtifactRecord>(artifacts);
                        if (pendingArtifact != null) nextArtifacts.Add(pendingArtifact);
                        current = targetStore.CommitManifest(ownerId, current with
                        {
                            Revision = nextSession.Revision,
                            Position = nextSession.Position,
                            History = entries,
                            CompletedCommands = nextSession.CompletedCommands,
                            Artifacts = nextArtifacts.ToArray(),
                        });
                        artifacts = [.. current.Artifacts];
                    });

                var sourceBlob = targetStore.Artifacts.StoreBytes(Encoding.UTF8.GetBytes("*NODE\n1,0,0,0\n"));
                pendingArtifact = new DurableArtifactRecord(Guid.NewGuid(), DurableArtifactStore.KindSourceImport,
                    DurableArtifactStore.SanitizeFileName(sourceFileName, "source.inp"), sourceBlob.Sha256, sourceBlob.ByteLength, 1, DateTimeOffset.UtcNow);
                string copy = Path.Combine(stageDir, Guid.NewGuid().ToString("N") + ".pma");
                File.Copy(basePma, copy);
                local.Commit(copy);
                pendingArtifact = null;

                firstReceipt = local.Execute(new MaterialElasticCommand(Guid.NewGuid(), local.Revision, "ELASTIC", YoungsModulus: 2500));
                renameReceipt = local.Rename(new MaterialRenameCommand(Guid.NewGuid(), local.Revision, firstReceipt.MaterialId, "DURABLE_STEEL"));

                // Reattach FRD as rev 4 + managed result artifact.
                var frdBlob = targetStore.Artifacts.StoreFile(fixtureFrd);
                pendingArtifact = new DurableArtifactRecord(Guid.NewGuid(), DurableArtifactStore.KindResultFrd,
                    DurableArtifactStore.SanitizeFileName(frdFileName, "results.frd"), frdBlob.Sha256, frdBlob.ByteLength, local.Revision + 1, DateTimeOffset.UtcNow);
                string withResults = Path.Combine(stageDir, Guid.NewGuid().ToString("N") + ".pma");
                ProjectExternalResults.AttachCopy(local.ProjectPath!, withResults, fixtureFrd);
                local.Commit(withResults);
                pendingArtifact = null;

                session = local;
                return current;
            }

            aliceP1 = CommitInto(store, alice.Id, aliceP1, out _, out var patchReceipt, out var renameReceipt,
                @"C:\Users\alice\models\cube.inp", "/home/alice/runs/cube.frd");
            aliceP1 = store.SaveSelectedTreeKey(alice.Id, aliceP1.ProjectId, "model/materials/DURABLE_STEEL");

            // Also commit identical base PMA into Alice's second project (tests shared content-addressed blob retention on delete).
            var sharedBlob = store.Artifacts.StoreFile(basePma);
            aliceP2 = store.CommitManifest(alice.Id, aliceP2 with
            {
                Revision = 1,
                Position = 0,
                History = [new DurableRevisionEntry(Guid.NewGuid(), sharedBlob.Sha256, sharedBlob.ByteLength, null, false, null, DateTimeOffset.UtcNow)],
                Artifacts = [new DurableArtifactRecord(Guid.NewGuid(), DurableArtifactStore.KindSourceImport, "shared.pma", sharedBlob.Sha256, sharedBlob.ByteLength, 1, DateTimeOffset.UtcNow)],
            });
            store.Owners.SetActiveProject(aliceSession.Token, aliceP1.ProjectId);

            // Verify cross-project result cache isolation.
            check(store.ProjectResultCacheDirectory(aliceP1.ProjectId) != store.ProjectResultCacheDirectory(aliceP2.ProjectId) &&
                  store.ProjectResultCacheDirectory(aliceP1.ProjectId) != store.ProjectResultCacheDirectory(bobP1.ProjectId),
                "each durable project has its own isolated result cache directory");

            // Verify cross-owner artifact access denial.
            var frdArtifact = aliceP1.Artifacts.Single(a => a.Kind == DurableArtifactStore.KindResultFrd);
            check(frdArtifact.FileName == "cube.frd", "artifact filename stores sanitized basename only");
            bool crossArtifactDenied = false;
            try { store.OpenOwnedArtifact(bob.Id, aliceP1.ProjectId, frdArtifact.ArtifactId); }
            catch (DurableAuthException e) when (e.Status == 404) { crossArtifactDenied = true; }
            check(crossArtifactDenied, "cross-owner artifact download is rejected with 404");

            // --- Simulate interrupted publication BEFORE atomic manifest rename (orphan .tmp + unreferenced blob) ---
            string orphanTmp = Path.Combine(store.ProjectDirectory(aliceP1.ProjectId), "manifest.json.crashed.tmp");
            File.WriteAllText(orphanTmp, "{ \"Version\": 1, \"corrupt\": true ");
            string orphanScratch = Path.Combine(store.ProjectScratchDirectory(aliceP1.ProjectId), "partial-upload.pma");
            File.WriteAllText(orphanScratch, "interrupted");
            var orphanBlob = store.Artifacts.StoreBytes(Encoding.UTF8.GetBytes("uncommitted-crash-blob-bytes"));
            check(File.Exists(orphanBlob.Path), "orphan blob staged before simulated crash");

            // --- Restart: load a fresh DurableProjectStore from the same root ---
            var restarted = new DurableProjectStore(options);
            check(!File.Exists(orphanTmp) && !File.Exists(orphanScratch) && !File.Exists(orphanBlob.Path),
                "startup recovery removes interrupted manifest temps, scratch files and uncommitted blobs");

            var restoredSession = restarted.Owners.ResolveSession(aliceSession.Token);
            check(restoredSession != null && restoredSession.OwnerId == alice.Id && restoredSession.ActiveProjectId == aliceP1.ProjectId,
                "restart restores authenticated session and active project pointer");

            var restoredP1 = restarted.RequireOwnedProject(alice.Id, aliceP1.ProjectId);
            check(restoredP1.Revision == 4 && restoredP1.Position == 3 &&
                  restoredP1.SelectedTreeKey == "model/materials/DURABLE_STEEL" &&
                  restoredP1.Artifacts.Length == 2 && restoredP1.CompletedCommands.Length == 2,
                "restart restores last committed revision, tree selection, artifacts and command receipts");

            // Verify restored blob semantics and idempotent command retry across restart.
            var restoredCmdSession = new ProjectCommandSession(
                restarted.ProjectScratchDirectory(restoredP1.ProjectId),
                options.HistoryLimit, options.MaxCompletedCommands,
                c => restarted.Artifacts.StoreFile(c), _ => { });
            restoredCmdSession.Restore(
                new DurableCommandSessionSnapshot(restoredP1.Revision, restoredP1.Position,
                    restoredP1.History.Select(h => new DurableSessionRevision(h.SnapshotId, h.BlobSha256, h.ByteLength, h.CommandId)).ToArray(),
                    restoredP1.CompletedCommands),
                sha => restarted.Artifacts.TryGetVerifiedPath(sha, out string p, out _) ? p : throw new InvalidDataException("Missing blob"));
            var reopenedModel = StaticProjectArchive.Open(restoredCmdSession.ProjectPath!);
            check(reopenedModel.Model.Materials.ContainsKey("DURABLE_STEEL") &&
                  ProjectMaterials.List(reopenedModel.Model).Single().YoungsModulus == 2500 &&
                  ProjectResults.List(reopenedModel).Length > 0,
                "restarted revision preserves exact model edits and attached FRD results");
            var retriedPatch = restoredCmdSession.Execute(patchReceipt.Command);
            var retriedRename = restoredCmdSession.Rename(renameReceipt.Command);
            check(retriedPatch == patchReceipt && retriedRename == renameReceipt && restoredCmdSession.Revision == 4,
                "idempotent command retries return exact original receipts across server restart");

            bool conflictRetry = false;
            try { restoredCmdSession.Execute(patchReceipt.Command with { YoungsModulus = 9999 }); }
            catch (ProjectCommandConflictException) { conflictRetry = true; }
            check(conflictRetry, "reusing an operation ID with a modified payload after restart fails with conflict");

            // --- GC safety: deleting aliceP2 must NOT delete shared blob still referenced by aliceP1's history ---
            string sharedBlobPath = restarted.Artifacts.BlobPath(sharedBlob.Sha256);
            restarted.DeleteProject(alice.Id, aliceP2.ProjectId);
            check(File.Exists(sharedBlobPath) && restarted.Artifacts.TryGetVerifiedPath(sharedBlob.Sha256, out _, out _),
                "garbage collection never deletes a blob still referenced by another project's history");
            check(restarted.OpenOwnedArtifact(alice.Id, aliceP1.ProjectId, frdArtifact.ArtifactId).Record.Sha256 == frdArtifact.Sha256,
                "referenced FRD artifact remains intact and verified after GC");

            // --- Quota enforcement & HistoryLimit = 1 retention guarantee ---
            var tightOptions = new DurableStorageOptions
            {
                StorageRoot = Path.Combine(root, "tight-store"),
                RequireAuthentication = true,
                SessionLifetime = TimeSpan.FromSeconds(1),
                MaxActiveSessions = 2,
                MaxProjectsPerOwner = 2,
                HistoryLimit = 1,
                MaxOwnerDiskBytes = Math.Max(4096, basePmaBytes.Length + 2048),
                MaxTotalDiskBytes = Math.Max(8192, basePmaBytes.Length * 4),
            };
            var tight = new DurableProjectStore(tightOptions);
            var u1 = tight.Owners.Register("quotauser", "QuotaPass#2026");
            var s1 = tight.Owners.Authenticate("quotauser", "QuotaPass#2026");
            var s2 = tight.Owners.Authenticate("quotauser", "QuotaPass#2026");
            bool poolFull = false;
            try { tight.Owners.Authenticate("quotauser", "QuotaPass#2026"); }
            catch (DurableAuthException e) when (e.Status == 503) { poolFull = true; }
            check(poolFull, "active session pool admission limit returns 503");

            // Revocation frees a session slot immediately and invalidates token.
            check(tight.Owners.RevokeSession(s2.Token) && tight.Owners.ResolveSession(s2.Token) == null,
                "logout/revocation invalidates session immediately");
            var s3 = tight.Owners.Authenticate("quotauser", "QuotaPass#2026");
            check(tight.Owners.ResolveSession(s3.Token) != null, "revoked slot is reusable immediately");

            // Wait for 1-second TTL expiration and verify expired sessions are rejected and reaped.
            Thread.Sleep(1150);
            check(tight.Owners.ResolveSession(s1.Token) == null && tight.Owners.ResolveSession(s3.Token) == null &&
                  tight.Owners.ActiveSessionCount() == 0,
                "expired sessions are rejected and reaped");

            // Local-pilot sessions recycle the oldest local-pilot slot instead of locking out localhost users.
            var lp1 = tight.Owners.CreateLocalPilotSession();
            Thread.Sleep(15);
            var lp2 = tight.Owners.CreateLocalPilotSession();
            Thread.Sleep(15);
            var lp3 = tight.Owners.CreateLocalPilotSession();
            check(tight.Owners.ResolveSession(lp1.Token) == null &&
                  tight.Owners.ResolveSession(lp2.Token) != null &&
                  tight.Owners.ResolveSession(lp3.Token) != null &&
                  tight.Owners.ActiveSessionCount() == 2,
                "local pilot mode recycles oldest local session when pool is full");

            // HistoryLimit = 1 retains active revision and never discards current project.
            var qp = tight.CreateProject(u1.Id, "Tight project");
            var b1 = tight.Artifacts.StoreFile(basePma);
            qp = tight.CommitManifest(u1.Id, qp with
            {
                Revision = 1, Position = 0,
                History = [new DurableRevisionEntry(Guid.NewGuid(), b1.Sha256, b1.ByteLength, null, false, null, DateTimeOffset.UtcNow)],
            });
            check(qp.History.Length == 1 && qp.Current != null && tight.Artifacts.TryGetVerifiedPath(b1.Sha256, out _, out _),
                "HistoryLimit=1 retains the active revision cleanly");

            // Exceeding MaxOwnerDiskBytes fails before commit and leaves current revision intact.
            var oversizedBlob = tight.Artifacts.StoreBytes(new byte[tightOptions.MaxOwnerDiskBytes + 1024]);
            bool quotaBlocked = false;
            try
            {
                tight.CommitManifest(u1.Id, qp with
                {
                    Revision = 2, Position = 0,
                    History = [new DurableRevisionEntry(Guid.NewGuid(), oversizedBlob.Sha256, oversizedBlob.ByteLength, null, false, null, DateTimeOffset.UtcNow)],
                });
            }
            catch (DurableQuotaException e) when (e.Status == 413) { quotaBlocked = true; }
            tight.CollectGarbage(cleanStaging: false);
            var afterQuota = tight.RequireOwnedProject(u1.Id, qp.ProjectId);
            check(quotaBlocked && afterQuota.Revision == 1 && afterQuota.Current!.BlobSha256 == b1.Sha256 &&
                  !File.Exists(oversizedBlob.Path),
                "per-owner disk quota rejects commit atomically, preserves active revision and GC reclaims rejected blob");

            // --- Corrupt blob integrity detection on startup ---
            string corruptBlobPath = tight.Artifacts.BlobPath(b1.Sha256);
            byte[] corrupted = File.ReadAllBytes(corruptBlobPath);
            corrupted[0] ^= 0xFF;
            File.WriteAllBytes(corruptBlobPath, corrupted);
            bool detectedCorruption = false;
            try { _ = new DurableProjectStore(tightOptions); }
            catch (InvalidDataException) { detectedCorruption = true; }
            check(detectedCorruption, "startup recovery detects a corrupted committed blob via SHA-256 verification");
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }
}
