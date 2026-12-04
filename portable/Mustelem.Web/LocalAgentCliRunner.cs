using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Mustelem.Application;
using Mustelem.Persistence;

namespace Mustelem.Web;

public sealed record LocalAgentCliDescriptor(
    string ProviderId,           // codex_cli | claude_code_cli | gemini_cli | antigravity_external | cursor_external
    string Name,
    string Mode,                 // local_cli | external_mcp_only
    string Status,               // available | missing_binary | disabled_by_policy | external_mcp_only
    bool CanRunInWorkspace,
    string? Version,
    string AuthSummary,
    string Description,
    string? InstallHint = null,
    string? ExternalConnectorId = null);

public sealed record LocalAgentStreamEvent(
    string Kind,                 // status | tool_call | tool_result | delta | done | error
    string? Message = null,
    string? ToolName = null,
    string? Status = null,
    JsonElement? Data = null,
    AiChatResponse? FinalResponse = null);

public sealed record LocalAgentRunRequest(
    string ProviderId,           // codex_cli | claude_code_cli | gemini_cli
    string Prompt,
    string? Model = null,
    bool AllowMutations = true,
    bool AllowSolver = true,
    AiChatMessage[]? History = null,
    Guid? ThreadId = null);

/// <summary>
/// Direction 2: Runs locally installed coding-agent CLIs (OpenAI Codex CLI, Claude Code CLI, Gemini CLI)
/// directly behind the Mustelem Web Workspace UI — just like VS Code's Codex / Claude Code sidebar extensions.
/// Automatically mints a short-lived, single-run, scoped PAT pinned to the active project, wires the CLI
/// exclusively to this server's /api/mcp endpoint, parses live JSONL/stream-json events, and revokes the PAT
/// immediately on process exit.
/// </summary>
public sealed class LocalAgentCliRunner
{
    public const int DefaultTimeoutSeconds = 120;
    public const int MaxTimeoutSeconds = 300;
    private static readonly JsonSerializerOptions JsonOptions = WorkspaceToolExecutor.JsonOptions;

    private const string MustelemCliInstructions = """
        You are running inside Online Mustelem Web Workspace connected via MCP server 'mustelem-online' / 'mustelem_online'.
        Use the Mustelem + CalculiX MCP tools to inspect the active model (workspace_get_summary), lint CalculiX decks (calculix_lint_deck),
        diagnose solver logs (calculix_diagnose_log), run solves, query FRD/composite ply results, and create/save/run reusable
        user workspace plugins (plugin_save, plugin_run). Always ground answers in real MCP tool results and keep replies concise.
        """;

    private readonly IConfiguration _config;
    private readonly bool _allowOnAuthServer;

    public LocalAgentCliRunner(IConfiguration config)
    {
        _config = config;
        _allowOnAuthServer = (config["MUSTELEM_WEB_ENABLE_LOCAL_AGENT_CLI"] ?? config["PREPOMAX_WEB_ENABLE_LOCAL_AGENT_CLI"]) is "1" or "true" or "True";
    }

    public bool IsEnabledForHost(WorkspaceStore store)
        => !store.Options.RequireAuthentication || _allowOnAuthServer;

    public LocalAgentCliDescriptor[] ProbeAgents(WorkspaceStore store)
    {
        bool allowed = IsEnabledForHost(store);
        return
        [
            ProbeOne("codex_cli", "OpenAI Codex", "codex", "WEB_CODEX_CLI", allowed,
                "Uses your local Codex / ChatGPT login (no separate API key needed).",
                "Runs `codex exec --json --sandbox read-only` wired live to Mustelem + CalculiX MCP.",
                "npm install -g @openai/codex"),
            ProbeOne("claude_code_cli", "Claude Code", "claude", "WEB_CLAUDE_CLI", allowed,
                "Uses your local Claude Pro/Max or Anthropic CLI login.",
                "Runs `claude -p --output-format stream-json --strict-mcp-config` locked to Mustelem + CalculiX MCP tools.",
                "npm install -g @anthropic-ai/claude-code"),
            ProbeOne("gemini_cli", "Gemini CLI", "gemini", "WEB_GEMINI_CLI", allowed,
                "Uses your local Google / Gemini CLI login.",
                "Runs `gemini -p --output-format json` wired to Mustelem + CalculiX MCP.",
                "npm install -g @google/gemini-cli"),
            new LocalAgentCliDescriptor(
                ProviderId: "antigravity_external",
                Name: "Antigravity",
                Mode: "external_mcp_only",
                Status: "external_mcp_only",
                CanRunInWorkspace: false,
                Version: null,
                AuthSummary: "Connects via native Antigravity Plugin + scoped PAT",
                Description: "Antigravity's agent runtime runs inside the Antigravity app/IDE. Download the native Antigravity Plugin bundle from the MCP Agents tab.",
                InstallHint: null,
                ExternalConnectorId: "antigravity"),
            new LocalAgentCliDescriptor(
                ProviderId: "cursor_external",
                Name: "Cursor",
                Mode: "external_mcp_only",
                Status: "external_mcp_only",
                CanRunInWorkspace: false,
                Version: null,
                AuthSummary: "Connects via Cursor/VS Code MCP bundle + scoped PAT",
                Description: "Cursor's agent runtime lives inside the Cursor desktop IDE. Download the VS Code / Cursor MCP bundle from the MCP Agents tab.",
                InstallHint: null,
                ExternalConnectorId: "vscode"),
        ];
    }

    public async Task<AiChatResponse> RunAsync(
        WorkspaceStore store,
        DurableSessionInfo session,
        string mcpEndpointUrl,
        LocalAgentRunRequest request,
        Func<LocalAgentStreamEvent, Task>? onEvent = null,
        CancellationToken ct = default)
    {
        if (!IsEnabledForHost(store))
            throw new WorkspaceException(403, "Local agent CLI execution is disabled on authenticated multi-tenant hosts unless MUSTELEM_WEB_ENABLE_LOCAL_AGENT_CLI=1 is configured.");
        if (string.IsNullOrWhiteSpace(request.Prompt))
            throw new ArgumentException("Enter a prompt for the local coding agent.");

        string provider = (request.ProviderId ?? "").Trim().ToLowerInvariant();
        string? binary = provider switch
        {
            "codex_cli" => ResolveBinary("codex", "WEB_CODEX_CLI"),
            "claude_code_cli" => ResolveBinary("claude", "WEB_CLAUDE_CLI"),
            "gemini_cli" => ResolveBinary("gemini", "WEB_GEMINI_CLI"),
            _ => throw new ArgumentException($"Unsupported local CLI agent '{provider}'. Use codex_cli, claude_code_cli, or gemini_cli.")
        };
        if (binary == null)
            throw new WorkspaceException(400, $"Local CLI binary for '{provider}' was not found on this host. Install it or use BYOK API / MCP Agents.");

        // Capture workspace & plugin baselines so we detect live mutations made by the CLI agent over /api/mcp
        Guid? activeProjectId = session.ActiveProjectId;
        int? revBefore = activeProjectId.HasValue
            ? store.Durable.FindOwnedProject(session.OwnerId, activeProjectId.Value)?.Revision
            : null;
        string pluginsHashBefore = ComputePluginsDigest(store.Plugins.List(session.OwnerId, activeProjectId));

        // Issue a short-lived, single-run ephemeral PAT pinned to the active project & scoped to requested permissions
        var scopes = new List<string> { "read" };
        if (request.AllowMutations) { scopes.Add("write"); scopes.Add("plugins"); }
        if (request.AllowSolver) scopes.Add("solve");

        var ephemeralTok = store.ApiTokens.Issue(
            session.OwnerId,
            $"Ephemeral {provider} run",
            scopes.ToArray(),
            activeProjectId,
            expiresInDays: 1);

        string runDir = Path.Combine(Path.GetTempPath(), "mustelem-cli-agent-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(runDir);
        var traces = new List<AiToolExecutionTrace>();
        var replyParts = new List<string>();
        string stderrText = "";

        try
        {
            if (onEvent != null)
                await onEvent(new("status", $"Launching {provider} wired to {mcpEndpointUrl} (scopes: {string.Join(", ", scopes)})…"));

            string fullPrompt = BuildFullPrompt(request.Prompt, request.History, includeSystemPrefix: provider != "claude_code_cli");
            var psi = BuildProcessStartInfo(provider, binary, runDir, mcpEndpointUrl, ephemeralTok.Token, fullPrompt, request.Model);

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            int timeoutSec = Math.Clamp(ParseInt((_config["MUSTELEM_WEB_LOCAL_AGENT_TIMEOUT_SECONDS"] ?? _config["PREPOMAX_WEB_LOCAL_AGENT_TIMEOUT_SECONDS"]), DefaultTimeoutSeconds), 15, MaxTimeoutSeconds);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(timeoutSec));

            using var proc = Process.Start(psi)
                ?? throw new WorkspaceException(500, $"Failed to start local agent CLI '{provider}'.");

            var stderrTask = proc.StandardError.ReadToEndAsync(timeoutCts.Token);

            try
            {
                string? line;
                var rawFallback = new StringBuilder();
                while ((line = await proc.StandardOutput.ReadLineAsync(timeoutCts.Token)) != null)
                {
                    string trimmed = line.Trim();
                    if (trimmed.Length == 0) continue;
                    rawFallback.AppendLine(trimmed);

                    if (provider == "claude_code_cli")
                        await ParseClaudeStreamLineAsync(trimmed, traces, replyParts, onEvent);
                    else if (provider == "codex_cli")
                        await ParseCodexJsonlLineAsync(trimmed, traces, replyParts, onEvent);
                }

                await proc.WaitForExitAsync(timeoutCts.Token);
                stderrText = (await stderrTask).Trim();

                if (provider == "gemini_cli")
                    await ParseGeminiOutputAsync(rawFallback.ToString(), traces, replyParts, onEvent);

                if (replyParts.Count == 0 && rawFallback.Length > 0)
                    replyParts.Add(rawFallback.ToString().Trim());

                if (proc.ExitCode != 0)
                {
                    string detail = !string.IsNullOrWhiteSpace(stderrText)
                        ? Truncate(stderrText, 800)
                        : Truncate(rawFallback.ToString().Trim(), 800);
                    throw new WorkspaceException(502, $"{provider} exited with code {proc.ExitCode}: {detail}");
                }
            }
            catch (OperationCanceledException)
            {
                try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch { }
                throw new WorkspaceException(504, $"{provider} timed out or was cancelled before finishing.");
            }

            int? revAfter = activeProjectId.HasValue
                ? store.Durable.FindOwnedProject(session.OwnerId, activeProjectId.Value)?.Revision
                : null;
            string pluginsHashAfter = ComputePluginsDigest(store.Plugins.List(session.OwnerId, activeProjectId));
            bool workspaceMutated = revBefore != revAfter;
            bool pluginsMutated = !string.Equals(pluginsHashBefore, pluginsHashAfter, StringComparison.Ordinal);

            string reply = string.Join("\n\n", replyParts.Where(p => !string.IsNullOrWhiteSpace(p))).Trim();
            if (string.IsNullOrWhiteSpace(reply))
                reply = $"Completed {provider} run ({traces.Count} tool event(s)).";

            var response = new AiChatResponse(
                Reply: reply,
                Provider: provider,
                Model: string.IsNullOrWhiteSpace(request.Model) ? provider : request.Model.Trim(),
                ToolTraces: traces.ToArray(),
                PendingApprovals: [],
                WorkspaceMutated: workspaceMutated,
                PluginsMutated: pluginsMutated);

            if (onEvent != null)
                await onEvent(new("done", "Agent turn completed.", FinalResponse: response));

            return response;
        }
        finally
        {
            // Always revoke the ephemeral single-run PAT and wipe temporary MCP config files
            try { store.ApiTokens.Revoke(session.OwnerId, ephemeralTok.Summary.TokenId); } catch { }
            try { if (Directory.Exists(runDir)) Directory.Delete(runDir, recursive: true); } catch { }
        }
    }

    private ProcessStartInfo BuildProcessStartInfo(
        string provider,
        string binaryPath,
        string runDir,
        string mcpEndpointUrl,
        string ephemeralToken,
        string prompt,
        string? model)
    {
        var psi = new ProcessStartInfo
        {
            FileName = binaryPath,
            WorkingDirectory = runDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        // Expose token ONLY via environment variable (never in CLI argv)
        psi.Environment["MUSTELEM_API_TOKEN"] = ephemeralToken;
        psi.Environment["PREPOMAX_API_TOKEN"] = ephemeralToken;
        psi.Environment["MUSTELEM_MCP_URL"] = mcpEndpointUrl;
        psi.Environment["PREPOMAX_MCP_URL"] = mcpEndpointUrl;

        if (provider == "claude_code_cli")
        {
            string mcpConfigPath = Path.Combine(runDir, "mcp-config.json");
            var mcpConfig = new
            {
                mcpServers = new Dictionary<string, object>
                {
                    ["mustelem-online"] = new
                    {
                        type = "http",
                        url = mcpEndpointUrl,
                        headers = new Dictionary<string, string>
                        {
                            ["Authorization"] = $"Bearer {ephemeralToken}"
                        }
                    }
                }
            };
            File.WriteAllText(mcpConfigPath, JsonSerializer.Serialize(mcpConfig, new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(mcpConfigPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);

            psi.ArgumentList.Add("-p");
            psi.ArgumentList.Add(prompt);
            psi.ArgumentList.Add("--mcp-config");
            psi.ArgumentList.Add(mcpConfigPath);
            psi.ArgumentList.Add("--strict-mcp-config");
            psi.ArgumentList.Add("--output-format");
            psi.ArgumentList.Add("stream-json");
            psi.ArgumentList.Add("--verbose");
            psi.ArgumentList.Add("--append-system-prompt");
            psi.ArgumentList.Add(MustelemCliInstructions);
            psi.ArgumentList.Add("--allowedTools");
            psi.ArgumentList.Add("mcp__mustelem-online__*");
            if (!string.IsNullOrWhiteSpace(model))
            {
                psi.ArgumentList.Add("--model");
                psi.ArgumentList.Add(model.Trim());
            }
        }
        else if (provider == "codex_cli")
        {
            psi.ArgumentList.Add("exec");
            psi.ArgumentList.Add("--json");
            psi.ArgumentList.Add("--skip-git-repo-check");
            psi.ArgumentList.Add("--sandbox");
            psi.ArgumentList.Add("read-only");
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add($"mcp_servers.mustelem_online.url=\"{mcpEndpointUrl}\"");
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add("mcp_servers.mustelem_online.bearer_token_env_var=\"MUSTELEM_API_TOKEN\"");
            if (!string.IsNullOrWhiteSpace(model))
            {
                psi.ArgumentList.Add("-m");
                psi.ArgumentList.Add(model.Trim());
            }
            psi.ArgumentList.Add(prompt);
        }
        else if (provider == "gemini_cli")
        {
            string gemDir = Path.Combine(runDir, ".gemini");
            Directory.CreateDirectory(gemDir);
            string settingsPath = Path.Combine(gemDir, "settings.json");
            var settings = new
            {
                mcpServers = new Dictionary<string, object>
                {
                    ["mustelem-online"] = new
                    {
                        httpUrl = mcpEndpointUrl,
                        headers = new Dictionary<string, string>
                        {
                            ["Authorization"] = $"Bearer {ephemeralToken}"
                        }
                    }
                }
            };
            File.WriteAllText(settingsPath, JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(settingsPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);

            psi.ArgumentList.Add("-p");
            psi.ArgumentList.Add(prompt);
            psi.ArgumentList.Add("--output-format");
            psi.ArgumentList.Add("json");
            if (!string.IsNullOrWhiteSpace(model))
            {
                psi.ArgumentList.Add("-m");
                psi.ArgumentList.Add(model.Trim());
            }
        }
        return psi;
    }

    private static async Task ParseClaudeStreamLineAsync(
        string line,
        List<AiToolExecutionTrace> traces,
        List<string> replyParts,
        Func<LocalAgentStreamEvent, Task>? onEvent)
    {
        if (!line.StartsWith('{')) return;
        try
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            string type = root.TryGetProperty("type", out var tEl) ? (tEl.GetString() ?? "") : "";

            if (type == "assistant" && root.TryGetProperty("message", out var msgEl) &&
                msgEl.TryGetProperty("content", out var blocks) && blocks.ValueKind == JsonValueKind.Array)
            {
                foreach (var block in blocks.EnumerateArray())
                {
                    string bType = block.TryGetProperty("type", out var bt) ? (bt.GetString() ?? "") : "";
                    if (bType == "text" && block.TryGetProperty("text", out var txt))
                    {
                        string text = txt.GetString() ?? "";
                        if (!string.IsNullOrWhiteSpace(text))
                        {
                            replyParts.Add(text);
                            if (onEvent != null) await onEvent(new("delta", text));
                        }
                    }
                    else if (bType == "tool_use")
                    {
                        string toolName = StripMcpPrefix(block.TryGetProperty("name", out var n) ? (n.GetString() ?? "tool") : "tool");
                        var input = block.TryGetProperty("input", out var inp) ? inp.Clone() : JsonDocument.Parse("{}").RootElement;
                        traces.Add(new(toolName, input, "executed"));
                        if (onEvent != null) await onEvent(new("tool_call", $"Calling {toolName}…", toolName, "executed", input));
                    }
                }
            }
            else if (type == "result" && root.TryGetProperty("result", out var resEl) && resEl.ValueKind == JsonValueKind.String)
            {
                string finalRes = resEl.GetString() ?? "";
                if (!string.IsNullOrWhiteSpace(finalRes) && replyParts.Count == 0)
                {
                    replyParts.Add(finalRes);
                    if (onEvent != null) await onEvent(new("delta", finalRes));
                }
            }
        }
        catch (JsonException) { }
    }

    private static async Task ParseCodexJsonlLineAsync(
        string line,
        List<AiToolExecutionTrace> traces,
        List<string> replyParts,
        Func<LocalAgentStreamEvent, Task>? onEvent)
    {
        if (!line.StartsWith('{')) return;
        try
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            string type = root.TryGetProperty("type", out var tEl) ? (tEl.GetString() ?? "") : "";

            if (type is "item.completed" or "item.started" && root.TryGetProperty("item", out var item))
            {
                string itemType = item.TryGetProperty("type", out var it) ? (it.GetString() ?? "") : "";
                if (itemType == "agent_message" && type == "item.completed")
                {
                    string? text = item.TryGetProperty("text", out var txt) ? txt.GetString() : null;
                    if (!string.IsNullOrWhiteSpace(text))
                    {
                        replyParts.Add(text);
                        if (onEvent != null) await onEvent(new("delta", text));
                    }
                }
                else if (itemType == "mcp_tool_call" && type == "item.completed")
                {
                    string toolName = StripMcpPrefix(item.TryGetProperty("tool", out var tl) ? (tl.GetString() ?? "mcp_tool") : "mcp_tool");
                    var args = item.TryGetProperty("arguments", out var a) ? a.Clone() : JsonDocument.Parse("{}").RootElement;
                    string status = item.TryGetProperty("status", out var s) && s.GetString() == "failed" ? "failed" : "executed";
                    JsonElement? res = item.TryGetProperty("result", out var r) ? r.Clone() : null;
                    string? err = item.TryGetProperty("error", out var e) ? e.ToString() : null;
                    traces.Add(new(toolName, args, status, res, err));
                    if (onEvent != null) await onEvent(new("tool_result", $"Tool {toolName} ({status})", toolName, status, res));
                }
            }
            else if (type == "message" && root.TryGetProperty("content", out var msgC) && msgC.ValueKind == JsonValueKind.String)
            {
                string text = msgC.GetString() ?? "";
                if (!string.IsNullOrWhiteSpace(text))
                {
                    replyParts.Add(text);
                    if (onEvent != null) await onEvent(new("delta", text));
                }
            }
        }
        catch (JsonException) { }
    }

    private static async Task ParseGeminiOutputAsync(
        string raw,
        List<AiToolExecutionTrace> traces,
        List<string> replyParts,
        Func<LocalAgentStreamEvent, Task>? onEvent)
    {
        string trimmed = raw.Trim();
        if (!trimmed.StartsWith('{')) return;
        try
        {
            using var doc = JsonDocument.Parse(trimmed);
            if (doc.RootElement.TryGetProperty("response", out var respEl) && respEl.ValueKind == JsonValueKind.String)
            {
                string text = respEl.GetString() ?? "";
                if (!string.IsNullOrWhiteSpace(text))
                {
                    replyParts.Add(text);
                    if (onEvent != null) await onEvent(new("delta", text));
                }
            }
            if (doc.RootElement.TryGetProperty("stats", out var stats) &&
                stats.TryGetProperty("tools", out var toolsEl) &&
                toolsEl.TryGetProperty("byName", out var byName) && byName.ValueKind == JsonValueKind.Object)
            {
                var empty = JsonDocument.Parse("{}").RootElement;
                foreach (var prop in byName.EnumerateObject())
                    traces.Add(new(StripMcpPrefix(prop.Name), empty, "executed"));
            }
        }
        catch (JsonException) { }
    }

    private LocalAgentCliDescriptor ProbeOne(
        string providerId,
        string name,
        string exeName,
        string envVar,
        bool allowedByPolicy,
        string authSummary,
        string description,
        string installHint)
    {
        string? bin = ResolveBinary(exeName, envVar);
        if (bin == null)
        {
            return new(providerId, name, "local_cli", "missing_binary", false, null, authSummary, description, installHint);
        }
        string? version = TryProbeVersion(bin);
        if (!allowedByPolicy)
        {
            return new(providerId, name, "local_cli", "disabled_by_policy", false, version, authSummary,
                description + " (Set MUSTELEM_WEB_ENABLE_LOCAL_AGENT_CLI=1 on self-hosted auth servers to enable.)", installHint);
        }
        return new(providerId, name, "local_cli", "available", true, version, authSummary, description, installHint);
    }

    private string? ResolveBinary(string exeName, string envSuffix)
    {
        string? configured = MustelemEnv.Lookup(k => _config[k], envSuffix);
        if (!string.IsNullOrWhiteSpace(configured))
        {
            string full = Path.GetFullPath(configured.Trim());
            return File.Exists(full) ? full : null;
        }

        var searchDirs = new List<string>();
        string? pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrWhiteSpace(pathEnv))
            searchDirs.AddRange(pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries));

        string? home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(home))
        {
            searchDirs.Add(Path.Combine(home, ".local", "bin"));
            searchDirs.Add(Path.Combine(home, ".npm-global", "bin"));
            searchDirs.Add(Path.Combine(home, ".claude", "local"));
            searchDirs.Add(Path.Combine(home, ".cargo", "bin"));
        }
        searchDirs.Add("/usr/local/bin");
        searchDirs.Add("/usr/bin");

        foreach (string dir in searchDirs.Distinct(StringComparer.Ordinal))
        {
            try
            {
                string candidate = Path.Combine(dir, exeName);
                if (File.Exists(candidate)) return candidate;
            }
            catch { }
        }
        return null;
    }

    private static string? TryProbeVersion(string binaryPath)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = binaryPath,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("--version");
            using var proc = Process.Start(psi);
            if (proc == null) return null;
            if (!proc.WaitForExit(2000))
            {
                try { proc.Kill(); } catch { }
                return null;
            }
            string outText = proc.StandardOutput.ReadToEnd().Trim();
            if (string.IsNullOrWhiteSpace(outText)) outText = proc.StandardError.ReadToEnd().Trim();
            string firstLine = outText.Split('\n')[0].Trim();
            return firstLine.Length > 48 ? firstLine[..48] : (firstLine.Length > 0 ? firstLine : null);
        }
        catch { return null; }
    }

    private static string BuildFullPrompt(string userPrompt, AiChatMessage[]? history, bool includeSystemPrefix)
    {
        var sb = new StringBuilder();
        if (includeSystemPrefix)
        {
            sb.AppendLine(MustelemCliInstructions);
            sb.AppendLine();
        }
        if (history is { Length: > 0 })
        {
            sb.AppendLine("Recent conversation context:");
            foreach (var h in history.TakeLast(6))
                sb.AppendLine($"[{h.Role}]: {h.Content}");
            sb.AppendLine();
        }
        sb.AppendLine("User request:");
        sb.Append(userPrompt.Trim());
        return sb.ToString();
    }

    private static string StripMcpPrefix(string name)
    {
        foreach (string prefix in new[] {
            "mcp__mustelem-online__", "mcp__mustelem_online__", "mustelem-online/", "mustelem_online/",
            "mcp__prepomax-online__", "mcp__prepomax_online__", "prepomax-online/", "prepomax_online/"
        })
            if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return name[prefix.Length..];
        return name;
    }

    private static string ComputePluginsDigest(WorkspacePluginRecord[] plugins)
        => string.Join('|', plugins.Select(p => $"{p.Slug}:{p.UpdatedUtc.ToUnixTimeMilliseconds()}"));

    private static int ParseInt(string? raw, int fallback)
        => int.TryParse(raw, System.Globalization.CultureInfo.InvariantCulture, out int v) ? v : fallback;

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max] + "…";
}
