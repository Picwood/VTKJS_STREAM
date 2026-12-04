using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Mustelem.Application;

namespace Mustelem.Web;

public sealed record AiChatMessage(
    string Role,        // user | assistant
    string Content);

public sealed record AiToolExecutionTrace(
    string ToolName,
    JsonElement Arguments,
    string Status,      // executed | pending_approval | failed
    JsonElement? Result = null,
    string? Error = null);

public sealed record AiPendingToolCall(
    string CallId,
    string ToolName,
    string Description,
    JsonElement Arguments);

public sealed record AiChatRequest(
    Guid? ConnectionId,
    string Prompt,
    AiChatMessage[]? History = null,
    bool? RequireApprovalForMutations = null,
    Guid? ThreadId = null);

public sealed record AiApproveToolsRequest(
    Guid? ConnectionId,
    AiPendingToolCall[] ApprovedCalls,
    Guid? ThreadId = null);

public sealed record AiChatResponse(
    string Reply,
    string Provider,
    string Model,
    AiToolExecutionTrace[] ToolTraces,
    AiPendingToolCall[] PendingApprovals,
    bool WorkspaceMutated,
    bool PluginsMutated,
    AgentThreadRecord? Thread = null);

public sealed record AiConnectionTestResult(
    bool Ok,
    string Provider,
    string Model,
    string Message,
    long LatencyMs);

/// <summary>
/// Specialized Online Mustelem + CalculiX BYOK AI Assistant Harness.
/// Supports OpenAI / Codex, Anthropic Claude, Google Gemini, OpenAI-compatible local/enterprise endpoints,
/// and an opt-in offline test driver (PREPOMAX_WEB_ENABLE_TEST_AI_PROVIDER=1).
/// Shares the exact same 21-tool MCP catalog as external coding agents and supports human-in-the-loop
/// approval for mutating workspace/plugin calls.
/// </summary>
public sealed class AiAssistantHarness
{
    public const int MaxToolRounds = 6;

    private const string SystemPrompt = """
        You are the Online Mustelem & CalculiX Engineering AI Harness.
        You have direct access to specialized tools for inspecting models, exporting and linting CalculiX .inp decks,
        editing materials/parameters/loads/BCs, running hosted CalculiX analyses, querying FRD & composite ply results,
        and creating/saving/running reusable User Workspace Plugins (declarative workflows or sandboxed Python SDK scripts).

        Always:
        1. Inspect the workspace or lint the CalculiX deck before proposing fixes.
        2. Use exact engineering units and CalculiX rules (e.g. S8R/S6 for composite shells, *DENSITY for *FREQUENCY/*GRAV).
        3. When asked to automate a workflow or build an experimental feature, author a clean reusable plugin via `plugin_save`
           with typed parameters and least-privilege permissions so the user can re-run it anytime from their workspace.
        4. Keep responses concise, structured, and grounded in actual tool outputs.
        """;

    private static readonly HttpClient SharedHttp = new() { Timeout = TimeSpan.FromSeconds(60) };
    private static readonly JsonSerializerOptions JsonOptions = WorkspaceToolExecutor.JsonOptions;

    private sealed record ModelTurn(string? AssistantText, List<(string Id, string Name, JsonElement Args)> ToolCalls);

    public async Task<AiConnectionTestResult> TestConnectionAsync(ResolvedAiProviderConnection conn, CancellationToken ct)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            if (conn.Provider == "mock_test")
            {
                sw.Stop();
                return new(true, conn.Provider, conn.Model, "Offline test AI harness ready (deterministic tool-calling mode).", sw.ElapsedMilliseconds);
            }

            if (conn.Provider is "openai" or "openai_compatible")
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, conn.BaseUrl.TrimEnd('/') + "/models");
                if (!string.IsNullOrWhiteSpace(conn.ApiKey))
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", conn.ApiKey);
                using var resp = await SharedHttp.SendAsync(req, ct);
                sw.Stop();
                return resp.IsSuccessStatusCode
                    ? new(true, conn.Provider, conn.Model, $"Connected to {conn.BaseUrl} (HTTP {(int)resp.StatusCode}).", sw.ElapsedMilliseconds)
                    : new(false, conn.Provider, conn.Model, $"Provider returned HTTP {(int)resp.StatusCode}: {await ReadShortBodyAsync(resp, ct)}", sw.ElapsedMilliseconds);
            }
            if (conn.Provider == "anthropic")
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, conn.BaseUrl.TrimEnd('/') + "/models");
                if (!string.IsNullOrWhiteSpace(conn.ApiKey)) req.Headers.Add("x-api-key", conn.ApiKey);
                req.Headers.Add("anthropic-version", "2023-06-01");
                using var resp = await SharedHttp.SendAsync(req, ct);
                sw.Stop();
                return resp.IsSuccessStatusCode
                    ? new(true, conn.Provider, conn.Model, $"Connected to Anthropic API (HTTP {(int)resp.StatusCode}).", sw.ElapsedMilliseconds)
                    : new(false, conn.Provider, conn.Model, $"Anthropic returned HTTP {(int)resp.StatusCode}: {await ReadShortBodyAsync(resp, ct)}", sw.ElapsedMilliseconds);
            }
            if (conn.Provider == "gemini")
            {
                string url = $"{conn.BaseUrl.TrimEnd('/')}/models/{Uri.EscapeDataString(conn.Model)}?key={Uri.EscapeDataString(conn.ApiKey ?? "")}";
                using var resp = await SharedHttp.GetAsync(url, ct);
                sw.Stop();
                return resp.IsSuccessStatusCode
                    ? new(true, conn.Provider, conn.Model, $"Connected to Gemini API for model '{conn.Model}'.", sw.ElapsedMilliseconds)
                    : new(false, conn.Provider, conn.Model, $"Gemini returned HTTP {(int)resp.StatusCode}: {await ReadShortBodyAsync(resp, ct)}", sw.ElapsedMilliseconds);
            }
            sw.Stop();
            return new(false, conn.Provider, conn.Model, $"Unsupported provider '{conn.Provider}'.", sw.ElapsedMilliseconds);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            sw.Stop();
            return new(false, conn.Provider, conn.Model, $"Connection failed: {ex.Message}", sw.ElapsedMilliseconds);
        }
    }

    public async Task<AiChatResponse> ChatAsync(
        ResolvedAiProviderConnection conn,
        AiChatRequest request,
        WorkspaceToolExecutor executor,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Prompt))
            throw new ArgumentException("Enter a prompt for the AI assistant.");

        bool requireApproval = request.RequireApprovalForMutations ?? conn.RequireApprovalForMutations;
        var traces = new List<AiToolExecutionTrace>();
        var pending = new List<AiPendingToolCall>();
        bool workspaceMutated = false;
        bool pluginsMutated = false;

        if (conn.Provider == "mock_test")
        {
            return await RunMockDeterministicAgentAsync(conn, request.Prompt, requireApproval, executor, traces, pending, ct);
        }

        // Conversation state carried across tool-calling rounds
        var transcript = new List<object>();
        if (request.History != null)
        {
            foreach (var h in request.History.TakeLast(12))
                if (!string.IsNullOrWhiteSpace(h.Content) && h.Role is "user" or "assistant")
                    transcript.Add(new { role = h.Role, content = h.Content });
        }
        transcript.Add(new { role = "user", content = request.Prompt.Trim() });

        string finalReply = "";
        for (int round = 0; round < MaxToolRounds; round++)
        {
            ModelTurn turn = conn.Provider switch
            {
                "openai" or "openai_compatible" => await CallOpenAiAsync(conn, transcript, ct),
                "anthropic" => await CallAnthropicAsync(conn, transcript, ct),
                "gemini" => await CallGeminiAsync(conn, transcript, ct),
                _ => throw new ArgumentException($"Unsupported AI provider '{conn.Provider}'.")
            };

            if (turn.ToolCalls.Count == 0)
            {
                finalReply = turn.AssistantText ?? "Completed.";
                break;
            }

            // Execute read-only tools immediately; queue mutating tools for approval if requireApproval is enabled
            var toolOutputSummary = new StringBuilder();
            foreach (var (callId, toolName, toolArgs) in turn.ToolCalls)
            {
                var spec = WorkspaceToolExecutor.Tools.FirstOrDefault(t => t.Name.Equals(toolName, StringComparison.OrdinalIgnoreCase));
                if (spec == null)
                {
                    traces.Add(new(toolName, toolArgs, "failed", null, $"Unknown tool '{toolName}'."));
                    toolOutputSummary.AppendLine($"Tool {toolName} failed: unknown tool.");
                    continue;
                }
                if (requireApproval && spec.MutatesState)
                {
                    pending.Add(new(callId, spec.Name, spec.Description, toolArgs));
                    traces.Add(new(spec.Name, toolArgs, "pending_approval"));
                    continue;
                }
                try
                {
                    var res = await executor.ExecuteToolAsync(spec.Name, toolArgs, WorkspaceToolExecutor.FullOwnerPermissions, ct);
                    traces.Add(new(spec.Name, toolArgs, "executed", res));
                    if (spec.MutatesState)
                    {
                        if (spec.Name.StartsWith("plugin_", StringComparison.Ordinal)) pluginsMutated = true;
                        else workspaceMutated = true;
                    }
                    string compact = JsonSerializer.Serialize(res, JsonOptions);
                    if (compact.Length > 8000) compact = compact[..8000] + "...";
                    toolOutputSummary.AppendLine($"Tool {spec.Name} result: {compact}");
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    traces.Add(new(spec.Name, toolArgs, "failed", null, ex.Message));
                    toolOutputSummary.AppendLine($"Tool {spec.Name} failed: {ex.Message}");
                }
            }

            if (pending.Count > 0)
            {
                finalReply = !string.IsNullOrWhiteSpace(turn.AssistantText)
                    ? turn.AssistantText!
                    : $"Prepared {pending.Count} mutating action(s) for your approval before applying changes to the workspace.";
                break;
            }

            transcript.Add(new { role = "assistant", content = turn.AssistantText ?? $"Executed {turn.ToolCalls.Count} Mustelem/CalculiX tool call(s)." });
            transcript.Add(new { role = "user", content = "Tool execution results:\n" + toolOutputSummary + "\nNow summarize the engineering findings or continue with the next step." });
        }

        if (string.IsNullOrWhiteSpace(finalReply))
            finalReply = "Completed tool execution. Review the structured tool traces below.";

        return new(finalReply, conn.Provider, conn.Model, traces.ToArray(), pending.ToArray(), workspaceMutated, pluginsMutated);
    }

    public async Task<AiChatResponse> ExecuteApprovedCallsAsync(
        ResolvedAiProviderConnection conn,
        AiApproveToolsRequest request,
        WorkspaceToolExecutor executor,
        CancellationToken ct)
    {
        if (request.ApprovedCalls == null || request.ApprovedCalls.Length == 0)
            throw new ArgumentException("No approved tool calls supplied.");

        var traces = new List<AiToolExecutionTrace>();
        bool workspaceMutated = false;
        bool pluginsMutated = false;
        var summary = new StringBuilder();

        foreach (var call in request.ApprovedCalls.Take(10))
        {
            var spec = WorkspaceToolExecutor.Tools.FirstOrDefault(t => t.Name.Equals(call.ToolName, StringComparison.OrdinalIgnoreCase));
            if (spec == null)
            {
                traces.Add(new(call.ToolName, call.Arguments, "failed", null, $"Unknown tool '{call.ToolName}'."));
                continue;
            }
            try
            {
                var res = await executor.ExecuteToolAsync(spec.Name, call.Arguments, WorkspaceToolExecutor.FullOwnerPermissions, ct);
                traces.Add(new(spec.Name, call.Arguments, "executed", res));
                if (spec.Name.StartsWith("plugin_", StringComparison.Ordinal)) pluginsMutated = true;
                if (spec.MutatesState && !spec.Name.Equals("plugin_save", StringComparison.Ordinal)) workspaceMutated = true;
                summary.AppendLine($"- `{spec.Name}` succeeded.");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                traces.Add(new(spec.Name, call.Arguments, "failed", null, ex.Message));
                summary.AppendLine($"- `{spec.Name}` failed: {ex.Message}");
            }
        }

        return new(
            Reply: $"Executed {traces.Count} approved action(s):\n{summary}".Trim(),
            Provider: conn.Provider,
            Model: conn.Model,
            ToolTraces: traces.ToArray(),
            PendingApprovals: [],
            WorkspaceMutated: workspaceMutated,
            PluginsMutated: pluginsMutated);
    }

    /// <summary>
    /// Deterministic local agent used ONLY when PREPOMAX_WEB_ENABLE_TEST_AI_PROVIDER=1 for CI/Playwright testing
    /// of the full tool-calling, approval-gate, CalculiX-linting, and workspace-plugin-authoring flow.
    /// </summary>
    private static async Task<AiChatResponse> RunMockDeterministicAgentAsync(
        ResolvedAiProviderConnection conn,
        string prompt,
        bool requireApproval,
        WorkspaceToolExecutor executor,
        List<AiToolExecutionTrace> traces,
        List<AiPendingToolCall> pending,
        CancellationToken ct)
    {
        string lower = prompt.ToLowerInvariant();
        var emptyArgs = JsonDocument.Parse("{}").RootElement;
        bool workspaceMutated = false;
        bool pluginsMutated = false;

        // Always inspect workspace summary first (read-only)
        JsonElement summaryEl;
        try
        {
            summaryEl = await executor.ExecuteToolAsync("workspace_get_summary", emptyArgs, WorkspaceToolExecutor.FullOwnerPermissions, ct);
            traces.Add(new("workspace_get_summary", emptyArgs, "executed", summaryEl));
        }
        catch (Exception ex)
        {
            traces.Add(new("workspace_get_summary", emptyArgs, "failed", null, ex.Message));
            summaryEl = emptyArgs;
        }

        if (lower.Contains("plugin") || lower.Contains("create") || lower.Contains("sweep") || lower.Contains("automate"))
        {
            var pluginPayload = JsonSerializer.SerializeToElement(new
            {
                slug = "ai-generated-deck-check",
                name = "AI Generated CalculiX Audit",
                version = "1.0.0",
                description = "Created by the Mustelem AI Harness to audit active CalculiX decks and summarize mesh/material readiness.",
                author = "AI Assistant",
                category = "calculix",
                runtime = "declarative",
                permissions = new[] { "read_model" },
                parameters = new[]
                {
                    new { key = "note", label = "Audit label", type = "string", defaultValue = "Pre-solve check", required = false }
                },
                workflowSteps = new object[]
                {
                    new { id = "inspect", label = "Read workspace summary", tool = "workspace_get_summary", arguments = new { } },
                    new { id = "lint", label = "Lint CalculiX deck", tool = "calculix_lint_deck", arguments = new { useActiveModel = true } },
                },
                tags = new[] { "ai-generated", "calculix" },
                pinToActiveProject = true,
            }, JsonOptions);

            if (requireApproval)
            {
                pending.Add(new("call_plugin_save_1", "plugin_save", "Save the newly generated 'AI Generated CalculiX Audit' plugin to your durable workspace library.", pluginPayload));
                traces.Add(new("plugin_save", pluginPayload, "pending_approval"));
                return new(
                    "I drafted a reusable declarative plugin **AI Generated CalculiX Audit** (`ai-generated-deck-check`). Click **Accept changes** below to save it to your workspace plugin library.",
                    conn.Provider, conn.Model, traces.ToArray(), pending.ToArray(), workspaceMutated, pluginsMutated);
            }

            var savedRes = await executor.ExecuteToolAsync("plugin_save", pluginPayload, WorkspaceToolExecutor.FullOwnerPermissions, ct);
            traces.Add(new("plugin_save", pluginPayload, "executed", savedRes));
            pluginsMutated = true;
            return new(
                "Saved reusable plugin **AI Generated CalculiX Audit** (`ai-generated-deck-check`) to your workspace plugin library.",
                conn.Provider, conn.Model, traces.ToArray(), [], workspaceMutated, pluginsMutated);
        }

        // Default: audit active CalculiX deck
        var lintArgs = JsonSerializer.SerializeToElement(new { useActiveModel = true }, JsonOptions);
        try
        {
            var lintRes = await executor.ExecuteToolAsync("calculix_lint_deck", lintArgs, WorkspaceToolExecutor.FullOwnerPermissions, ct);
            traces.Add(new("calculix_lint_deck", lintArgs, "executed", lintRes));
            bool valid = lintRes.TryGetProperty("valid", out var v) && v.GetBoolean();
            int errs = lintRes.TryGetProperty("errors", out var e) ? e.GetArrayLength() : 0;
            int warns = lintRes.TryGetProperty("warnings", out var w) ? w.GetArrayLength() : 0;
            int dofs = lintRes.TryGetProperty("estimatedDofs", out var d) ? d.GetInt32() : 0;
            return new(
                $"CalculiX pre-flight audit complete: valid={valid}, {errs} error(s), {warns} warning(s), ~{dofs:N0} estimated DOFs.",
                conn.Provider, conn.Model, traces.ToArray(), [], workspaceMutated, pluginsMutated);
        }
        catch (Exception ex)
        {
            traces.Add(new("calculix_lint_deck", lintArgs, "failed", null, ex.Message));
            return new(
                $"Workspace inspected, but no solvable CalculiX model is currently loaded ({ex.Message}). Import a mesh or project first.",
                conn.Provider, conn.Model, traces.ToArray(), [], workspaceMutated, pluginsMutated);
        }
    }

    private static async Task<ModelTurn> CallOpenAiAsync(ResolvedAiProviderConnection conn, List<object> transcript, CancellationToken ct)
    {
        var messages = new List<object> { new { role = "system", content = SystemPrompt } };
        messages.AddRange(transcript);
        var tools = WorkspaceToolExecutor.Tools.Select(t => new
        {
            type = "function",
            function = new { name = t.Name, description = t.Description, parameters = t.InputSchema }
        }).ToArray();

        using var req = new HttpRequestMessage(HttpMethod.Post, conn.BaseUrl.TrimEnd('/') + "/chat/completions");
        if (!string.IsNullOrWhiteSpace(conn.ApiKey))
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", conn.ApiKey);
        req.Content = new StringContent(JsonSerializer.Serialize(new { model = conn.Model, messages, tools }, JsonOptions), Encoding.UTF8, "application/json");

        using var resp = await SharedHttp.SendAsync(req, ct);
        string body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
            throw new WorkspaceException(502, $"AI provider error (HTTP {(int)resp.StatusCode}): {TrimBody(body)}");

        using var doc = JsonDocument.Parse(body);
        var msg = doc.RootElement.GetProperty("choices")[0].GetProperty("message");
        string? text = msg.TryGetProperty("content", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null;
        var calls = new List<(string, string, JsonElement)>();
        if (msg.TryGetProperty("tool_calls", out var tcEl) && tcEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var tc in tcEl.EnumerateArray())
            {
                string id = tc.TryGetProperty("id", out var idE) ? (idE.GetString() ?? Guid.NewGuid().ToString("N")) : Guid.NewGuid().ToString("N");
                var fn = tc.GetProperty("function");
                string fnName = fn.GetProperty("name").GetString() ?? "";
                string argsRaw = fn.TryGetProperty("arguments", out var aE) && aE.ValueKind == JsonValueKind.String ? (aE.GetString() ?? "{}") : "{}";
                var argsEl = JsonDocument.Parse(string.IsNullOrWhiteSpace(argsRaw) ? "{}" : argsRaw).RootElement.Clone();
                calls.Add((id, fnName, argsEl));
            }
        }
        return new(text, calls);
    }

    private static async Task<ModelTurn> CallAnthropicAsync(ResolvedAiProviderConnection conn, List<object> transcript, CancellationToken ct)
    {
        var tools = WorkspaceToolExecutor.Tools.Select(t => new
        {
            name = t.Name,
            description = t.Description,
            input_schema = t.InputSchema
        }).ToArray();

        using var req = new HttpRequestMessage(HttpMethod.Post, conn.BaseUrl.TrimEnd('/') + "/messages");
        if (!string.IsNullOrWhiteSpace(conn.ApiKey)) req.Headers.Add("x-api-key", conn.ApiKey);
        req.Headers.Add("anthropic-version", "2023-06-01");
        req.Content = new StringContent(JsonSerializer.Serialize(new
        {
            model = conn.Model,
            max_tokens = 2048,
            system = SystemPrompt,
            messages = transcript,
            tools
        }, JsonOptions), Encoding.UTF8, "application/json");

        using var resp = await SharedHttp.SendAsync(req, ct);
        string body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
            throw new WorkspaceException(502, $"Anthropic error (HTTP {(int)resp.StatusCode}): {TrimBody(body)}");

        using var doc = JsonDocument.Parse(body);
        var sb = new StringBuilder();
        var calls = new List<(string, string, JsonElement)>();
        foreach (var block in doc.RootElement.GetProperty("content").EnumerateArray())
        {
            string type = block.GetProperty("type").GetString() ?? "";
            if (type == "text") sb.AppendLine(block.GetProperty("text").GetString());
            else if (type == "tool_use")
            {
                string id = block.TryGetProperty("id", out var iE) ? (iE.GetString() ?? Guid.NewGuid().ToString("N")) : Guid.NewGuid().ToString("N");
                string name = block.GetProperty("name").GetString() ?? "";
                var input = block.TryGetProperty("input", out var inE) ? inE.Clone() : JsonDocument.Parse("{}").RootElement;
                calls.Add((id, name, input));
            }
        }
        return new(sb.Length > 0 ? sb.ToString().Trim() : null, calls);
    }

    private static async Task<ModelTurn> CallGeminiAsync(ResolvedAiProviderConnection conn, List<object> transcript, CancellationToken ct)
    {
        var contents = transcript.Select(m =>
        {
            var el = JsonSerializer.SerializeToElement(m, JsonOptions);
            string role = el.GetProperty("role").GetString() == "assistant" ? "model" : "user";
            return new { role, parts = new[] { new { text = el.GetProperty("content").GetString() ?? "" } } };
        }).ToArray();

        var fnDecls = WorkspaceToolExecutor.Tools.Select(t => new
        {
            name = t.Name,
            description = t.Description,
            parameters = t.InputSchema
        }).ToArray();

        string url = $"{conn.BaseUrl.TrimEnd('/')}/models/{Uri.EscapeDataString(conn.Model)}:generateContent?key={Uri.EscapeDataString(conn.ApiKey ?? "")}";
        using var req = new HttpRequestMessage(HttpMethod.Post, url);
        req.Content = new StringContent(JsonSerializer.Serialize(new
        {
            systemInstruction = new { parts = new[] { new { text = SystemPrompt } } },
            contents,
            tools = new[] { new { functionDeclarations = fnDecls } }
        }, JsonOptions), Encoding.UTF8, "application/json");

        using var resp = await SharedHttp.SendAsync(req, ct);
        string body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
            throw new WorkspaceException(502, $"Gemini error (HTTP {(int)resp.StatusCode}): {TrimBody(body)}");

        using var doc = JsonDocument.Parse(body);
        var parts = doc.RootElement.GetProperty("candidates")[0].GetProperty("content").GetProperty("parts");
        var sb = new StringBuilder();
        var calls = new List<(string, string, JsonElement)>();
        foreach (var part in parts.EnumerateArray())
        {
            if (part.TryGetProperty("text", out var tE)) sb.AppendLine(tE.GetString());
            if (part.TryGetProperty("functionCall", out var fcE))
            {
                string name = fcE.GetProperty("name").GetString() ?? "";
                var args = fcE.TryGetProperty("args", out var aE) ? aE.Clone() : JsonDocument.Parse("{}").RootElement;
                calls.Add((Guid.NewGuid().ToString("N"), name, args));
            }
        }
        return new(sb.Length > 0 ? sb.ToString().Trim() : null, calls);
    }

    private static async Task<string> ReadShortBodyAsync(HttpResponseMessage resp, CancellationToken ct)
        => TrimBody(await resp.Content.ReadAsStringAsync(ct));

    private static string TrimBody(string text)
        => string.IsNullOrWhiteSpace(text) ? "" : (text.Length > 300 ? text[..300] : text);
}
