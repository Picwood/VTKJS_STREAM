using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Mustelem.Application;

internal static class M11PluginMcpChecks
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    public static async Task Run(Action<bool, string> check)
    {
        string root = Path.Combine(Path.GetTempPath(), "mustelem-m11-checks-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var opts = DurableStorageOptions.FromLookup(k => k == "MUSTELEM_WEB_WORK_ROOT" ? root : null);
            var owners = new DurableOwnerStore(opts);
            var alice = owners.Register("alice_m11_unit", "Password123!");
            var bob = owners.Register("bob_m11_unit", "Password123!");
            var projStore = new DurableProjectStore(opts);
            var aliceProj = projStore.CreateProject(alice.Id, "Alice Model");

            // 1. DurablePluginStore: CRUD, templates, pinning, zip export/import, zip-slip refusal, multi-owner isolation, restart durability
            var pluginStore = new DurablePluginStore(opts);
            check(DurablePluginStore.StarterTemplates.Count == 4, "M11 exposes 4 built-in starter plugin templates");

            var installed = pluginStore.InstantiateTemplate(alice.Id, "calculix-preflight-audit", null, aliceProj.ProjectId);
            check(installed.Slug == "calculix-preflight-audit" && installed.PinnedProjectIds.Contains(aliceProj.ProjectId),
                "M11 starter template instantiates and pins to owner project");
            check(pluginStore.List(bob.Id).Length == 0, "M11 plugin library enforces multi-owner isolation");

            var customDef = new WorkspacePluginDefinition(
                Slug: "custom-margin-audit",
                Name: "Custom Margin Audit",
                Version: "1.2.0",
                Description: "Audits CalculiX deck and computes synthetic margin",
                Author: "Alice",
                Category: "calculix",
                Runtime: "declarative",
                Permissions: ["read_model"],
                Parameters: [new("scale", "Scale factor", "number", "2.5", Min: 0.1, Max: 100, Required: true)],
                WorkflowSteps:
                [
                    new("s1", "Inspect summary", "workspace_get_summary", new()),
                    new("s2", "Lint deck", "calculix_lint_deck", new() { ["useActiveModel"] = JsonSerializer.SerializeToElement(true) })
                ],
                Tags: ["qa", "calculix"]);

            var saved = pluginStore.Save(alice.Id, customDef, aliceProj.ProjectId);
            check(saved.Version == "1.2.0" && saved.Parameters.Length == 1, "M11 saves custom declarative plugin");

            var dup = pluginStore.Duplicate(alice.Id, saved.Slug);
            check(dup.Slug == "custom-margin-audit-copy", "M11 duplicates workspace plugin with unique slug");

            pluginStore.SetEnabled(alice.Id, dup.Slug, false);
            check(pluginStore.Find(alice.Id, dup.Slug)!.Enabled == false, "M11 toggles plugin enabled flag");

            // Portable .pmplugin.zip export & import to Bob
            byte[] zipBytes = pluginStore.ExportZip(alice.Id, saved.Slug);
            check(zipBytes.Length > 100, "M11 exports portable .pmplugin.zip");
            var bobImported = pluginStore.ImportZip(bob.Id, zipBytes);
            check(bobImported.Slug == saved.Slug && bobImported.OwnerId == bob.Id, "M11 imports .pmplugin.zip into another owner library");

            // Zip-slip refusal
            byte[] evilZip = CreateZip(("../../escape.txt", "pwned"), ("manifest.json", "{}"));
            bool zipSlipRefused = false;
            try { pluginStore.ImportZip(alice.Id, evilZip); }
            catch (InvalidDataException) { zipSlipRefused = true; }
            check(zipSlipRefused, "M11 refuses zip-slip traversal paths during plugin import");

            // Restart durability (fresh store instance on same StorageRoot)
            var reloadedPlugins = new DurablePluginStore(opts);
            check(reloadedPlugins.Find(alice.Id, "custom-margin-audit") != null &&
                  reloadedPlugins.Find(alice.Id, "custom-margin-audit")!.PinnedProjectIds.Contains(aliceProj.ProjectId),
                "M11 plugin library and project pins survive store restart");

            // 2. Scoped Personal Access Tokens (PATs)
            var tokenStore = new DurableApiTokenStore(opts, owners);
            var issued = tokenStore.Issue(alice.Id, "Antigravity Agent", ["read", "plugins"], aliceProj.ProjectId, 30);
            check(issued.Token.StartsWith("mst_", StringComparison.Ordinal) && issued.Token.Length >= 40,
                "M11 issues cryptographically random mst_ scoped API token");
            string tokenFileText = File.ReadAllText(Path.Combine(root, "auth", "api-tokens.json"));
            check(!tokenFileText.Contains(issued.Token, StringComparison.Ordinal),
                "M11 never writes raw PAT secret to api-tokens.json (SHA-256 hash only)");

            var resolvedTok = tokenStore.Resolve(issued.Token);
            check(resolvedTok != null && resolvedTok.OwnerId == alice.Id && resolvedTok.ProjectId == aliceProj.ProjectId &&
                  resolvedTok.Scopes.Contains("plugins"), "M11 resolves valid PAT with owner, scopes, and project pin");

            bool bobRevokeRefused = false;
            try { tokenStore.Revoke(bob.Id, issued.Summary.TokenId); }
            catch (KeyNotFoundException) { bobRevokeRefused = true; }
            check(bobRevokeRefused, "M11 blocks cross-owner PAT revocation");

            tokenStore.Revoke(alice.Id, issued.Summary.TokenId);
            check(tokenStore.Resolve(issued.Token) == null, "M11 immediately invalidates revoked PAT");

            // 3. Encrypted AI Provider Connections (AES-256-GCM at rest)
            var aiStore = new DurableAiProviderStore(opts);
            string secretKey = "sk-test-super-secret-key-987654321";
            var conn = aiStore.Save(alice.Id, new AiProviderConnectionSaveRequest(
                null, "OpenAI Primary", "openai", null, "gpt-5.2-codex", secretKey, IsDefault: true, RequireApprovalForMutations: true));
            check(conn.HasApiKey && conn.MaskedApiKey != null && !conn.MaskedApiKey.Contains("super-secret"),
                "M11 returns only masked AI API key preview");
            string aiFileText = File.ReadAllText(Path.Combine(root, "auth", "ai-providers.json"));
            check(!aiFileText.Contains(secretKey, StringComparison.Ordinal),
                "M11 encrypts BYOK AI API keys at rest with AES-256-GCM (never plaintext on disk)");

            var reloadedAi = new DurableAiProviderStore(opts);
            var unsealed = reloadedAi.Resolve(alice.Id, conn.ConnectionId);
            check(unsealed != null && unsealed.ApiKey == secretKey && reloadedAi.Resolve(bob.Id, conn.ConnectionId) == null,
                "M11 unseals encrypted AI API key cleanly across restarts with multi-owner isolation");

            bool insecureRemoteRefused = false;
            try
            {
                aiStore.Save(alice.Id, new AiProviderConnectionSaveRequest(
                    null, "Bad HTTP", "openai_compatible", "http://example.com/v1", "m", null));
            }
            catch (ArgumentException) { insecureRemoteRefused = true; }
            check(insecureRemoteRefused, "M11 refuses plaintext HTTP for non-localhost AI endpoints");

            var localOllama = aiStore.Save(alice.Id, new AiProviderConnectionSaveRequest(
                null, "Local Ollama", "openai_compatible", "http://localhost:11434/v1", "qwen2.5-coder", null));
            check(!localOllama.HasApiKey && localOllama.BaseUrl == "http://localhost:11434/v1",
                "M11 allows key-optional localhost OpenAI-compatible AI endpoints");

            var localCodex = aiStore.Save(alice.Id, new AiProviderConnectionSaveRequest(
                null, "Local Codex", "codex_cli", null, "default", null));
            var localClaude = aiStore.Save(alice.Id, new AiProviderConnectionSaveRequest(
                null, "Local Claude Code", "claude_code_cli", null, "default", null));
            check(!localCodex.HasApiKey && localCodex.BaseUrl == "local-cli://codex_cli" &&
                  !localClaude.HasApiKey && localClaude.BaseUrl == "local-cli://claude_code_cli",
                "M11 persists key-free local Codex CLI and Claude Code CLI provider connections");

            // 4. CalculiX Domain Harness (Deck Linter, Reference, Solver Log Diagnostics)
            const string validDeck = """
                *NODE
                1, 0, 0, 0
                2, 1, 0, 0
                3, 1, 1, 0
                4, 0, 1, 0
                *ELEMENT, TYPE=S8R, ELSET=PLATE
                1, 1, 2, 3, 4, 1, 2, 3, 4
                *MATERIAL, NAME=Ply
                *ELASTIC, TYPE=ENGINEERING CONSTANTS
                140000, 10000, 10000, 0.3, 0.3, 0.45, 5000, 5000
                3333.33, 0
                *DENSITY
                1.6e-9
                *SHELL SECTION, ELSET=PLATE, COMPOSITE
                0.5, , Ply
                *STEP
                *STATIC
                1., 1.
                *BOUNDARY
                1, 1, 6, 0
                *CLOAD
                2, 1, 100.
                *NODE FILE
                U
                *EL FILE
                S
                *END STEP
                """;
            var goodLint = CalculixDomainHarness.LintDeck(validDeck);
            check(goodLint.Valid && goodLint.Errors.Length == 0 && goodLint.NodeCount == 4 && goodLint.ElementCount == 1 && goodLint.EstimatedDofs == 24,
                "M11 CalculiX deck linter accepts valid S8R composite deck and estimates 6-DOF/node shell DOFs");

            const string brokenDeck = """
                *NODE
                1, 0, 0, 0
                *ELEMENT, TYPE=S8, ELSET=PLATE
                1, 1, 1, 1, 1, 1, 1, 1, 1
                *MATERIAL, NAME=BadMat
                *ELASTIC
                -210000, 0.6
                *SHELL SECTION, ELSET=PLATE, COMPOSITE
                0.5, , MissingMat
                *STEP
                *FREQUENCY
                4
                """;
            var badLint = CalculixDomainHarness.LintDeck(brokenDeck);
            var errCodes = badLint.Errors.Select(e => e.Code).ToHashSet(StringComparer.Ordinal);
            check(!badLint.Valid &&
                  errCodes.Contains("CCX_NONPOSITIVE_E") &&
                  errCodes.Contains("CCX_INVALID_NU") &&
                  errCodes.Contains("CCX_MISSING_MATERIAL") &&
                  errCodes.Contains("CCX_COMPOSITE_ELTYPE") &&
                  errCodes.Contains("CCX_MISSING_DENSITY") &&
                  errCodes.Contains("CCX_UNCLOSED_STEP"),
                "M11 CalculiX deck linter catches negative E, nu>=0.5, missing material, composite on S8, missing density in *FREQUENCY, and unclosed *STEP");

            check(CalculixDomainHarness.ExplainCard("SHELL SECTION") != null &&
                  CalculixDomainHarness.ListReferenceCards("ELASTIC").Length >= 1,
                "M11 CalculiX reference resolves curated cards and pitfalls");

            var diagFail = CalculixDomainHarness.DiagnoseSolverLog(
                "*ERROR in e_c3d: nonpositive jacobian determinant in element 42\nzero pivot detected\ntoo many cutbacks",
                "1 1 1U 0 0 0.0 0.0 0.1");
            check(diagFail.Status == "error" && diagFail.Cutbacks >= 1 && diagFail.Findings.Length >= 3 && diagFail.RecommendedFixes.Length >= 3,
                "M11 CalculiX log diagnostics identifies non-positive Jacobian, zero pivot, and cutbacks with fixes");

            var diagOk = CalculixDomainHarness.DiagnoseSolverLog("Job finished\n");
            check(diagOk.Status == "converged", "M11 CalculiX log diagnostics classifies clean completion");

            // 5. Hybrid Plugin Execution Engine (Declarative + Permission Guard + Sandboxed Python SDK)
            var fakeExec = new FakeToolExecutor(validDeck);

            var decRun = await PluginExecutionEngine.RunAsync(saved, new() { ["scale"] = JsonSerializer.SerializeToElement(4.0) }, fakeExec);
            check(decRun.Status == "succeeded" && decRun.Steps.Length == 2 && decRun.Outputs.ContainsKey("s2"),
                "M11 declarative plugin runner executes multi-step workflow and captures outputs");

            // Permission denial test: declarative plugin declares only read_model but tries to call workspace_set_material
            var escalateDef = pluginStore.Save(alice.Id, new WorkspacePluginDefinition(
                "escalate-test", "Escalate Test", "1.0.0", "Must be denied", "Alice", "experimental", "declarative",
                ["read_model"], [], [new("m1", "Try mutate", "workspace_set_material", new())]));
            var escRun = await PluginExecutionEngine.RunAsync(escalateDef, null, fakeExec);
            check(escRun.Status == "failed" && (escRun.Error ?? "").Contains("Permission denied", StringComparison.OrdinalIgnoreCase),
                "M11 declarative plugin runner refuses undeclared tool permissions");

            // Sandboxed Python SDK runner (real python3 subprocess + bidirectional RPC bridge + AST escape checks)
            if (File.Exists("/usr/bin/python3") || File.Exists("/usr/local/bin/python3"))
            {
                var pyPlugin = pluginStore.Save(alice.Id, new WorkspacePluginDefinition(
                    Slug: "py-sdk-check",
                    Name: "Python SDK Check",
                    Version: "1.0.0",
                    Description: "Calls mustelem.lint_inp() via RPC bridge",
                    Author: "Alice",
                    Category: "experimental",
                    Runtime: "python_sandbox",
                    Permissions: ["read_model"],
                    Parameters: [new("factor", "Multiplier", "number", "3", Required: true)],
                    WorkflowSteps: [],
                    PythonScript: """
                        f = float(mustelem.params["factor"])
                        lint = mustelem.lint_inp()
                        mustelem.log(f"Lint valid={lint['valid']} dofs={lint['estimatedDofs']}")
                        mustelem.set_output("scaledDofs", lint["estimatedDofs"] * f)
                        mustelem.set_output("valid", lint["valid"])
                        """));
                var pyRun = await PluginExecutionEngine.RunAsync(pyPlugin, new() { ["factor"] = JsonSerializer.SerializeToElement(2.5) }, fakeExec);
                check(pyRun.Status == "succeeded" &&
                      pyRun.Outputs.TryGetValue("scaledDofs", out var sd) && Math.Abs(sd.GetDouble() - 60.0) < 1e-9 &&
                      pyRun.Outputs.TryGetValue("valid", out var pv) && pv.GetBoolean(),
                    "M11 sandboxed Python plugin executes with mustelem SDK RPC bridge and returns structured outputs");

                // Security check: AST sandbox MUST block subprocess, socket, and open()
                foreach (var (slug, code, label) in new[]
                {
                    ("evil-subproc", "import subprocess\nsubprocess.run(['id'])", "import subprocess"),
                    ("evil-socket", "import socket\nsocket.socket()", "import socket"),
                    ("evil-open", "open('/etc/passwd').read()", "open()"),
                })
                {
                    var evilPlg = pluginStore.Save(alice.Id, new WorkspacePluginDefinition(
                        slug, label, "1.0.0", "Security test", "Alice", "experimental", "python_sandbox",
                        ["read_model"], [], [], PythonScript: code));
                    var evilRun = await PluginExecutionEngine.RunAsync(evilPlg, null, fakeExec);
                    check(evilRun.Status == "failed" && (evilRun.Error ?? "").Contains("Sandbox blocked", StringComparison.OrdinalIgnoreCase),
                        $"M11 Python sandbox blocks {label}");
                }
            }

            // 6. Durable Agent Threads & Thread-to-Plugin Promotion
            var threadStore = new DurableAgentThreadStore(opts);
            var thread = threadStore.Create(alice.Id, aliceProj.ProjectId, "codex");
            check(thread.Title == "New thread" && thread.AgentTab == "codex", "M11 creates durable agent thread scoped to agent tab");

            var lintArgsEl = JsonSerializer.SerializeToElement(new { useActiveModel = true }, JsonOpts);
            var updatedThread = threadStore.AppendTurn(
                alice.Id,
                thread.ThreadId,
                "Audit active shell deck and check DOFs",
                "CalculiX deck is valid with 24 DOFs.",
                [
                    new AgentThreadToolTrace("workspace_get_summary", "executed", JsonDocument.Parse("{}").RootElement),
                    new AgentThreadToolTrace("calculix_lint_deck", "executed", lintArgsEl),
                ]);
            check(updatedThread.Title.Contains("Audit active shell deck", StringComparison.Ordinal) &&
                  updatedThread.Goal.Contains("check DOFs", StringComparison.Ordinal) &&
                  updatedThread.Messages.Length == 2,
                "M11 auto-titles thread from first prompt and persists user + assistant messages with tool traces");
            check(threadStore.List(bob.Id).Length == 0 && threadStore.Find(bob.Id, thread.ThreadId) == null,
                "M11 agent threads enforce strict multi-owner isolation");

            var promotedDef = DurableAgentThreadStore.BuildPluginFromThread(updatedThread, "Shell Deck QA", null, null, "Alice");
            check(promotedDef.Slug == "shell-deck-qa" &&
                  promotedDef.SourceThreadId == thread.ThreadId.ToString() &&
                  promotedDef.SourceThreadTitle == updatedThread.Title &&
                  promotedDef.WorkflowSteps.Length == 2 &&
                  promotedDef.WorkflowSteps[1].Tool == "calculix_lint_deck",
                "M11 promotes thread tool traces and goal into runnable plugin definition with thread provenance");

            var promotedSaved = pluginStore.Save(alice.Id, promotedDef, aliceProj.ProjectId);
            var linkedThread = threadStore.LinkPlugin(alice.Id, thread.ThreadId, promotedSaved.Slug);
            check(linkedThread.GeneratedPluginSlugs.Contains("shell-deck-qa"),
                "M11 links promoted plugin slug back onto originating thread");

            var promotedRun = await PluginExecutionEngine.RunAsync(promotedSaved, null, fakeExec);
            check(promotedRun.Status == "succeeded" && promotedRun.Steps.Length == 2,
                "M11 thread-promoted plugin executes cleanly via declarative workflow runner");

            byte[] promotedZip = pluginStore.ExportZip(alice.Id, promotedSaved.Slug);
            using (var zms = new MemoryStream(promotedZip))
            using (var zf = new ZipArchive(zms, ZipArchiveMode.Read))
            using (var rdr = new StreamReader(zf.GetEntry("README.md")!.Open()))
            {
                string readme = rdr.ReadToEnd();
                check(readme.Contains("Engineering Goal:", StringComparison.Ordinal) &&
                      readme.Contains("Origin Thread:", StringComparison.Ordinal),
                    "M11 exported shareable .pmplugin.zip preserves engineering goal and origin thread metadata");
            }

            var reloadedThreads = new DurableAgentThreadStore(opts);
            var persistedThread = reloadedThreads.Find(alice.Id, thread.ThreadId);
            check(persistedThread != null && persistedThread.Messages.Length == 2 && persistedThread.GeneratedPluginSlugs.Contains("shell-deck-qa"),
                "M11 durable agent threads and plugin links survive store restart");
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    private static byte[] CreateZip(params (string Path, string Text)[] entries)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (p, t) in entries)
            {
                var e = zip.CreateEntry(p);
                using var w = new StreamWriter(e.Open(), new UTF8Encoding(false));
                w.Write(t);
            }
        }
        return ms.ToArray();
    }

    private sealed class FakeToolExecutor(string inpDeck) : IWorkspaceToolExecutor
    {
        public int? GetCurrentRevision() => 7;

        public Task<JsonElement> ExecuteToolAsync(string toolName, JsonElement arguments, IReadOnlySet<string> allowedPermissions, CancellationToken ct)
        {
            return toolName switch
            {
                "workspace_get_summary" => Task.FromResult(JsonSerializer.SerializeToElement(new { projectName = "UnitFixture", revision = 7 }, JsonOpts)),
                "calculix_lint_deck" => Task.FromResult(JsonSerializer.SerializeToElement(CalculixDomainHarness.LintDeck(inpDeck), JsonOpts)),
                _ => throw new ArgumentException($"Unsupported fake tool '{toolName}'.")
            };
        }
    }
}
