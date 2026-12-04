using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Mustelem.Application;

public sealed record PluginStepExecutionLog(
    string StepId,
    string Label,
    string Tool,
    string Status,              // succeeded | failed | skipped
    long DurationMs,
    string? Error = null,
    JsonElement? Result = null);

public sealed record PluginRunResult(
    Guid RunId,
    string PluginSlug,
    string PluginName,
    string Runtime,
    string Status,              // succeeded | failed
    DateTimeOffset StartedUtc,
    long DurationMs,
    int? RevisionBefore,
    int? RevisionAfter,
    PluginStepExecutionLog[] Steps,
    string[] Logs,
    Dictionary<string, JsonElement> Outputs,
    string? Error = null);

/// <summary>
/// Unified tool execution callback shared across the MCP server, hybrid plugin engine, and BYOK AI harness.
/// </summary>
public interface IWorkspaceToolExecutor
{
    int? GetCurrentRevision();
    Task<JsonElement> ExecuteToolAsync(
        string toolName,
        JsonElement arguments,
        IReadOnlySet<string> allowedPermissions,
        CancellationToken cancellationToken);
}

/// <summary>
/// Executes user-created workspace plugins under two supported runtimes:
/// 1) declarative: JSON workflow recipes calling typed Mustelem/CalculiX tools with {{param}} interpolation.
/// 2) python_sandbox: restricted Python 3 subprocess with AST import guard, hard timeout, sanitized env,
///    and bidirectional JSON-RPC stdin/stdout `mustelem` SDK bridge (with `prepomax` alias; no network/shell/filesystem escapes).
/// </summary>
public static class PluginExecutionEngine
{
    public const int DefaultTimeoutSeconds = 30;
    public const int MaxTimeoutSeconds = 120;
    public const int MaxPythonBridgeCalls = 40;
    public const int MaxLogEntries = 200;

    private static readonly Regex TemplateTokenRegex = new(@"\{\{\s*([A-Za-z0-9_.-]+)\s*\}\}", RegexOptions.Compiled);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    // Permission required for every Mustelem + CalculiX harness tool
    public static string RequiredPermissionForTool(string toolName) => toolName switch
    {
        "workspace_list_projects" or "workspace_get_summary" or "workspace_get_model_tree" or
        "workspace_export_inp" or "calculix_lint_deck" or "calculix_explain_card" or
        "calculix_diagnose_log" or "plugin_list" => "read_model",

        "workspace_query_results" or "workspace_get_job_status" => "read_results",

        "workspace_run_calculix" or "workspace_open_job_results" => "run_solver",

        "workspace_select_project" or "workspace_set_material" or "workspace_save_composite_lamina" or
        "workspace_set_parameter" or "workspace_regenerate_parameters" or "workspace_add_boundary_or_load" or
        "workspace_create_derived_field" or "plugin_save" or "plugin_run" => "mutate_model",

        _ => "mutate_model"
    };

    public static async Task<PluginRunResult> RunAsync(
        WorkspacePluginRecord plugin,
        Dictionary<string, JsonElement>? rawParams,
        IWorkspaceToolExecutor executor,
        int timeoutSeconds = DefaultTimeoutSeconds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plugin);
        ArgumentNullException.ThrowIfNull(executor);
        if (!plugin.Enabled)
            throw new InvalidOperationException($"Plugin '{plugin.Slug}' is currently disabled. Enable it before running.");

        int boundedTimeout = Math.Clamp(timeoutSeconds, 5, MaxTimeoutSeconds);
        var allowedPerms = new HashSet<string>(plugin.Permissions ?? [], StringComparer.OrdinalIgnoreCase);
        var resolvedParams = ResolveParameters(plugin.Parameters, rawParams);

        var runId = Guid.NewGuid();
        var startedUtc = DateTimeOffset.UtcNow;
        var sw = Stopwatch.StartNew();
        int? revBefore = executor.GetCurrentRevision();

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(boundedTimeout));

        return plugin.Runtime == "python_sandbox"
            ? await RunPythonSandboxAsync(plugin, resolvedParams, allowedPerms, executor, runId, startedUtc, sw, revBefore, cts.Token)
            : await RunDeclarativeAsync(plugin, resolvedParams, allowedPerms, executor, runId, startedUtc, sw, revBefore, cts.Token);
    }

    private static Dictionary<string, JsonElement> ResolveParameters(
        PluginParameterSpec[] specs,
        Dictionary<string, JsonElement>? supplied)
    {
        var result = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        foreach (var spec in specs)
        {
            bool hasSupplied = supplied != null && supplied.TryGetValue(spec.Key, out var suppliedVal) &&
                suppliedVal.ValueKind is not JsonValueKind.Undefined and not JsonValueKind.Null;
            JsonElement chosen;
            if (hasSupplied)
            {
                chosen = CoerceParamValue(spec, supplied![spec.Key]);
            }
            else if (spec.DefaultValue != null)
            {
                chosen = CoerceParamString(spec, spec.DefaultValue);
            }
            else if (spec.Required)
            {
                throw new ArgumentException($"Missing required plugin parameter '{spec.Key}' ({spec.Label}).");
            }
            else
            {
                continue;
            }
            result[spec.Key] = chosen;
        }
        return result;
    }

    private static JsonElement CoerceParamValue(PluginParameterSpec spec, JsonElement value)
    {
        if (spec.Type == "number")
        {
            double num = value.ValueKind == JsonValueKind.Number
                ? value.GetDouble()
                : double.TryParse(value.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed)
                    ? parsed
                    : throw new ArgumentException($"Parameter '{spec.Key}' expects a finite number.");
            if (!double.IsFinite(num)) throw new ArgumentException($"Parameter '{spec.Key}' must be finite.");
            if (spec.Min.HasValue && num < spec.Min.Value)
                throw new ArgumentException($"Parameter '{spec.Key}' ({num}) is below minimum {spec.Min.Value}.");
            if (spec.Max.HasValue && num > spec.Max.Value)
                throw new ArgumentException($"Parameter '{spec.Key}' ({num}) exceeds maximum {spec.Max.Value}.");
            return JsonSerializer.SerializeToElement(num, JsonOptions);
        }
        if (spec.Type == "boolean")
        {
            bool b = value.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                _ => bool.TryParse(value.ToString(), out bool parsed) && parsed
            };
            return JsonSerializer.SerializeToElement(b, JsonOptions);
        }
        string str = value.ValueKind == JsonValueKind.String ? (value.GetString() ?? "") : value.ToString();
        if (spec.Required && string.IsNullOrWhiteSpace(str))
            throw new ArgumentException($"Parameter '{spec.Key}' cannot be blank.");
        if (spec.Type == "select" && spec.Options is { Length: > 0 } && !spec.Options.Contains(str, StringComparer.Ordinal))
            throw new ArgumentException($"Parameter '{spec.Key}' must be one of: {string.Join(", ", spec.Options)}.");
        return JsonSerializer.SerializeToElement(str, JsonOptions);
    }

    private static JsonElement CoerceParamString(PluginParameterSpec spec, string raw)
        => CoerceParamValue(spec, JsonSerializer.SerializeToElement(raw, JsonOptions));

    // =========================================================================
    // DECLARATIVE WORKFLOW RUNNER
    // =========================================================================

    private static async Task<PluginRunResult> RunDeclarativeAsync(
        WorkspacePluginRecord plugin,
        Dictionary<string, JsonElement> resolvedParams,
        HashSet<string> allowedPerms,
        IWorkspaceToolExecutor executor,
        Guid runId,
        DateTimeOffset startedUtc,
        Stopwatch totalSw,
        int? revBefore,
        CancellationToken ct)
    {
        var stepLogs = new List<PluginStepExecutionLog>();
        var logs = new List<string>();
        var outputs = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        var stepResults = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        string? runError = null;

        foreach (var step in plugin.WorkflowSteps)
        {
            ct.ThrowIfCancellationRequested();
            if (!string.IsNullOrWhiteSpace(step.When) && !EvaluateWhen(step.When, resolvedParams, stepResults))
            {
                stepLogs.Add(new(step.Id, step.Label, step.Tool, "skipped", 0));
                logs.Add($"[{step.Id}] Skipped (condition '{step.When}' was false).");
                continue;
            }

            string neededPerm = RequiredPermissionForTool(step.Tool);
            if (!allowedPerms.Contains(neededPerm))
            {
                string msg = $"Permission denied: step '{step.Id}' calls '{step.Tool}' which requires '{neededPerm}', but plugin only declares [{string.Join(", ", allowedPerms)}].";
                stepLogs.Add(new(step.Id, step.Label, step.Tool, "failed", 0, msg));
                logs.Add($"[{step.Id}] ERROR: {msg}");
                runError = msg;
                break;
            }

            var stepSw = Stopwatch.StartNew();
            try
            {
                var interpolated = InterpolateArguments(step.Arguments, resolvedParams, stepResults);
                var result = await executor.ExecuteToolAsync(step.Tool, interpolated, allowedPerms, ct);
                stepSw.Stop();
                stepResults[step.Id] = result;
                outputs[step.Id] = result;
                stepLogs.Add(new(step.Id, step.Label, step.Tool, "succeeded", stepSw.ElapsedMilliseconds, null, result));
                logs.Add($"[{step.Id}] {step.Label} ({step.Tool}) succeeded in {stepSw.ElapsedMilliseconds} ms.");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                stepSw.Stop();
                stepLogs.Add(new(step.Id, step.Label, step.Tool, "failed", stepSw.ElapsedMilliseconds, ex.Message));
                logs.Add($"[{step.Id}] FAILED: {ex.Message}");
                if (!step.ContinueOnError)
                {
                    runError = $"Step '{step.Id}' ({step.Tool}) failed: {ex.Message}";
                    break;
                }
            }
        }

        totalSw.Stop();
        return new PluginRunResult(
            RunId: runId,
            PluginSlug: plugin.Slug,
            PluginName: plugin.Name,
            Runtime: plugin.Runtime,
            Status: runError == null ? "succeeded" : "failed",
            StartedUtc: startedUtc,
            DurationMs: totalSw.ElapsedMilliseconds,
            RevisionBefore: revBefore,
            RevisionAfter: executor.GetCurrentRevision(),
            Steps: stepLogs.ToArray(),
            Logs: logs.Take(MaxLogEntries).ToArray(),
            Outputs: outputs,
            Error: runError);
    }

    private static bool EvaluateWhen(string expr, Dictionary<string, JsonElement> parameters, Dictionary<string, JsonElement> stepResults)
    {
        string trimmed = expr.Trim();
        bool negated = trimmed.StartsWith('!');
        string key = negated ? trimmed[1..].Trim() : trimmed;
        bool truthy = TryLookupToken(key, parameters, stepResults, out var val) && val.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number => Math.Abs(val.GetDouble()) > 0,
            JsonValueKind.String => !string.IsNullOrWhiteSpace(val.GetString()) &&
                !val.GetString()!.Equals("false", StringComparison.OrdinalIgnoreCase) &&
                !val.GetString()!.Equals("0", StringComparison.Ordinal),
            JsonValueKind.Null or JsonValueKind.Undefined => false,
            _ => true
        };
        return negated ? !truthy : truthy;
    }

    private static JsonElement InterpolateArguments(
        Dictionary<string, JsonElement>? rawArgs,
        Dictionary<string, JsonElement> parameters,
        Dictionary<string, JsonElement> stepResults)
    {
        var dict = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        if (rawArgs != null)
        {
            foreach (var (k, v) in rawArgs)
                dict[k] = InterpolateElement(v, parameters, stepResults);
        }
        return JsonSerializer.SerializeToElement(dict, JsonOptions);
    }

    private static JsonElement InterpolateElement(
        JsonElement el,
        Dictionary<string, JsonElement> parameters,
        Dictionary<string, JsonElement> stepResults)
    {
        if (el.ValueKind == JsonValueKind.String)
        {
            string raw = el.GetString() ?? "";
            var exact = TemplateTokenRegex.Match(raw);
            if (exact.Success && exact.Index == 0 && exact.Length == raw.Length)
            {
                if (TryLookupToken(exact.Groups[1].Value, parameters, stepResults, out var exactVal))
                    return exactVal;
            }
            string replaced = TemplateTokenRegex.Replace(raw, m =>
            {
                if (!TryLookupToken(m.Groups[1].Value, parameters, stepResults, out var v))
                    return m.Value;
                return v.ValueKind == JsonValueKind.String ? (v.GetString() ?? "") : v.ToString();
            });
            return JsonSerializer.SerializeToElement(replaced, JsonOptions);
        }
        if (el.ValueKind == JsonValueKind.Array)
        {
            var items = el.EnumerateArray().Select(item => InterpolateElement(item, parameters, stepResults)).ToArray();
            return JsonSerializer.SerializeToElement(items, JsonOptions);
        }
        if (el.ValueKind == JsonValueKind.Object)
        {
            var obj = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            foreach (var prop in el.EnumerateObject())
                obj[prop.Name] = InterpolateElement(prop.Value, parameters, stepResults);
            return JsonSerializer.SerializeToElement(obj, JsonOptions);
        }
        return el;
    }

    private static bool TryLookupToken(
        string path,
        Dictionary<string, JsonElement> parameters,
        Dictionary<string, JsonElement> stepResults,
        out JsonElement found)
    {
        found = default;
        if (parameters.TryGetValue(path, out found)) return true;
        if (path.StartsWith("params.", StringComparison.OrdinalIgnoreCase) &&
            parameters.TryGetValue(path["params.".Length..], out found))
            return true;
        if (path.StartsWith("steps.", StringComparison.OrdinalIgnoreCase))
        {
            var segments = path["steps.".Length..].Split('.');
            if (segments.Length >= 1 && stepResults.TryGetValue(segments[0], out var cur))
            {
                for (int i = 1; i < segments.Length; i++)
                {
                    if (cur.ValueKind == JsonValueKind.Object && cur.TryGetProperty(segments[i], out var next))
                        cur = next;
                    else
                        return false;
                }
                found = cur;
                return true;
            }
        }
        return false;
    }

    // =========================================================================
    // SANDBOXED PYTHON SDK RUNNER (AST IMPORT GUARD + STDIN/STDOUT JSON-RPC)
    // =========================================================================

    private static async Task<PluginRunResult> RunPythonSandboxAsync(
        WorkspacePluginRecord plugin,
        Dictionary<string, JsonElement> resolvedParams,
        HashSet<string> allowedPerms,
        IWorkspaceToolExecutor executor,
        Guid runId,
        DateTimeOffset startedUtc,
        Stopwatch totalSw,
        int? revBefore,
        CancellationToken ct)
    {
        string? pythonBin = FindPython3();
        if (pythonBin == null)
        {
            totalSw.Stop();
            return new PluginRunResult(runId, plugin.Slug, plugin.Name, plugin.Runtime, "failed",
                startedUtc, totalSw.ElapsedMilliseconds, revBefore, executor.GetCurrentRevision(),
                [], [], [], "python3 is not installed on this host.");
        }

        string workDir = Path.Combine(Path.GetTempPath(), "mustelem-plugin-" + runId.ToString("N"));
        Directory.CreateDirectory(workDir);
        string runnerPath = Path.Combine(workDir, "_harness.py");
        string scriptPath = Path.Combine(workDir, "plugin.py");
        string paramsPath = Path.Combine(workDir, "params.json");

        var stepLogs = new List<PluginStepExecutionLog>();
        var logs = new List<string>();
        var outputs = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        string? runError = null;
        int toolCallCount = 0;

        try
        {
            await File.WriteAllTextAsync(runnerPath, PythonSandboxHarnessSource, new UTF8Encoding(false), ct);
            await File.WriteAllTextAsync(scriptPath, plugin.PythonScript ?? "", new UTF8Encoding(false), ct);
            await File.WriteAllTextAsync(paramsPath, JsonSerializer.Serialize(resolvedParams, JsonOptions), new UTF8Encoding(false), ct);

            var psi = new ProcessStartInfo
            {
                FileName = pythonBin,
                WorkingDirectory = workDir,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("-I"); // isolated mode: ignores user site & PYTHON* env vars
            psi.ArgumentList.Add(runnerPath);
            psi.ArgumentList.Add(scriptPath);
            psi.ArgumentList.Add(paramsPath);
            psi.Environment.Clear();
            psi.Environment["PATH"] = "/usr/bin:/bin";
            psi.Environment["PYTHONDONTWRITEBYTECODE"] = "1";
            psi.Environment["PYTHONUNBUFFERED"] = "1";
            psi.Environment["LC_ALL"] = "C.UTF-8";

            using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start python3 sandbox.");
            var stderrTask = proc.StandardError.ReadToEndAsync(ct);

            string? line;
            while ((line = await proc.StandardOutput.ReadLineAsync(ct)) != null)
            {
                if (!line.StartsWith("@@PPM_RPC@@", StringComparison.Ordinal))
                {
                    if (logs.Count < MaxLogEntries) logs.Add(line);
                    continue;
                }

                string payload = line["@@PPM_RPC@@".Length..];
                using var doc = JsonDocument.Parse(payload);
                string kind = doc.RootElement.GetProperty("kind").GetString() ?? "";

                if (kind == "log")
                {
                    string msg = doc.RootElement.GetProperty("message").GetString() ?? "";
                    if (logs.Count < MaxLogEntries) logs.Add(msg);
                }
                else if (kind == "output")
                {
                    string key = doc.RootElement.GetProperty("key").GetString() ?? "";
                    if (!string.IsNullOrWhiteSpace(key))
                        outputs[key] = doc.RootElement.GetProperty("value").Clone();
                }
                else if (kind == "call_tool")
                {
                    string toolName = doc.RootElement.GetProperty("tool").GetString() ?? "";
                    var args = doc.RootElement.TryGetProperty("arguments", out var a)
                        ? a.Clone()
                        : JsonSerializer.SerializeToElement(new { }, JsonOptions);
                    toolCallCount++;
                    var callSw = Stopwatch.StartNew();
                    object responseObj;
                    if (toolCallCount > MaxPythonBridgeCalls)
                    {
                        string msg = $"Plugin exceeded maximum tool call budget ({MaxPythonBridgeCalls}).";
                        stepLogs.Add(new($"py_{toolCallCount}", toolName, toolName, "failed", 0, msg));
                        responseObj = new { ok = false, error = msg };
                    }
                    else
                    {
                        string neededPerm = RequiredPermissionForTool(toolName);
                        if (!allowedPerms.Contains(neededPerm))
                        {
                            string msg = $"Permission denied: tool '{toolName}' requires '{neededPerm}', but plugin only declares [{string.Join(", ", allowedPerms)}].";
                            stepLogs.Add(new($"py_{toolCallCount}", toolName, toolName, "failed", 0, msg));
                            responseObj = new { ok = false, error = msg };
                        }
                        else
                        {
                            try
                            {
                                var res = await executor.ExecuteToolAsync(toolName, args, allowedPerms, ct);
                                callSw.Stop();
                                stepLogs.Add(new($"py_{toolCallCount}", toolName, toolName, "succeeded", callSw.ElapsedMilliseconds, null, res));
                                responseObj = new { ok = true, result = res };
                            }
                            catch (Exception ex) when (ex is not OperationCanceledException)
                            {
                                callSw.Stop();
                                stepLogs.Add(new($"py_{toolCallCount}", toolName, toolName, "failed", callSw.ElapsedMilliseconds, ex.Message));
                                responseObj = new { ok = false, error = ex.Message };
                            }
                        }
                    }
                    await proc.StandardInput.WriteLineAsync(JsonSerializer.Serialize(responseObj, JsonOptions));
                    await proc.StandardInput.FlushAsync(ct);
                }
            }

            await proc.WaitForExitAsync(ct);
            string stderr = (await stderrTask).Trim();
            if (proc.ExitCode != 0)
            {
                runError = string.IsNullOrWhiteSpace(stderr)
                    ? $"Python sandbox exited with code {proc.ExitCode}."
                    : stderr.Length > 2000 ? stderr[..2000] : stderr;
            }
        }
        catch (OperationCanceledException)
        {
            runError = "Plugin execution timed out or was cancelled.";
        }
        finally
        {
            try { if (Directory.Exists(workDir)) Directory.Delete(workDir, recursive: true); } catch { }
        }

        totalSw.Stop();
        return new PluginRunResult(
            RunId: runId,
            PluginSlug: plugin.Slug,
            PluginName: plugin.Name,
            Runtime: plugin.Runtime,
            Status: runError == null ? "succeeded" : "failed",
            StartedUtc: startedUtc,
            DurationMs: totalSw.ElapsedMilliseconds,
            RevisionBefore: revBefore,
            RevisionAfter: executor.GetCurrentRevision(),
            Steps: stepLogs.ToArray(),
            Logs: logs.Take(MaxLogEntries).ToArray(),
            Outputs: outputs,
            Error: runError);
    }

    private static string? FindPython3()
    {
        foreach (string candidate in new[] { "/usr/bin/python3", "/usr/local/bin/python3" })
            if (File.Exists(candidate)) return candidate;
        return null;
    }

    private const string PythonSandboxHarnessSource = """
import ast
import json
import math
import re
import statistics
import sys

FORBIDDEN_MODULES = {
    "os", "sys", "subprocess", "socket", "ssl", "http", "urllib", "ftplib",
    "smtplib", "ctypes", "shutil", "pathlib", "importlib", "runpy", "pty",
    "fcntl", "resource", "signal", "multiprocessing", "threading", "webbrowser",
    "tempfile", "glob", "io", "builtins", "inspect", "gc", "pickle", "marshal",
}
FORBIDDEN_CALLS = {"open", "eval", "exec", "compile", "__import__", "input", "breakpoint"}

def validate_ast(source: str):
    tree = ast.parse(source, filename="plugin.py", mode="exec")
    for node in ast.walk(tree):
        if isinstance(node, ast.Import):
            for alias in node.names:
                root = alias.name.split(".")[0]
                if root in FORBIDDEN_MODULES:
                    raise PermissionError(f"Sandbox blocked import of forbidden module '{alias.name}'. Use the mustelem SDK bridge instead.")
        elif isinstance(node, ast.ImportFrom):
            root = (node.module or "").split(".")[0]
            if root in FORBIDDEN_MODULES:
                raise PermissionError(f"Sandbox blocked import from forbidden module '{node.module}'. Use the mustelem SDK bridge instead.")
        elif isinstance(node, ast.Call) and isinstance(node.func, ast.Name):
            if node.func.id in FORBIDDEN_CALLS:
                raise PermissionError(f"Sandbox blocked forbidden built-in '{node.func.id}()'.")
        elif isinstance(node, ast.Attribute) and node.attr.startswith("__") and node.attr.endswith("__"):
            if node.attr not in {"__len__", "__str__", "__repr__"}:
                raise PermissionError(f"Sandbox blocked dunder attribute access '{node.attr}'.")
    return tree

class MustelemBridge:
    def __init__(self, params):
        self.params = params

    def _emit(self, obj):
        sys.stdout.write("@@PPM_RPC@@" + json.dumps(obj) + "\n")
        sys.stdout.flush()

    def log(self, message):
        self._emit({"kind": "log", "message": str(message)})

    def set_output(self, key, value):
        self._emit({"kind": "output", "key": str(key), "value": value})

    def call_tool(self, tool, arguments=None):
        self._emit({"kind": "call_tool", "tool": str(tool), "arguments": arguments or {}})
        raw = sys.stdin.readline()
        if not raw:
            raise RuntimeError("Mustelem host closed RPC channel.")
        resp = json.loads(raw)
        if not resp.get("ok"):
            raise RuntimeError(resp.get("error", f"Tool '{tool}' failed."))
        return resp.get("result")

    def get_summary(self):
        return self.call_tool("workspace_get_summary", {})

    def export_inp(self):
        return self.call_tool("workspace_export_inp", {}).get("inpText", "")

    def lint_inp(self, inp_text=None):
        return self.call_tool("calculix_lint_deck", {"useActiveModel": inp_text is None, "inpText": inp_text})

ALLOWED_IMPORTS = {"math", "json", "re", "statistics", "itertools", "functools", "collections", "decimal"}

def safe_import(name, globals=None, locals=None, fromlist=(), level=0):
    root = name.split(".")[0]
    if root not in ALLOWED_IMPORTS:
        raise PermissionError(f"Sandbox only permits safe pure-Python stdlib imports ({', '.join(sorted(ALLOWED_IMPORTS))}), not '{name}'.")
    return __import__(name, globals, locals, fromlist, level)

SAFE_BUILTINS = {
    "abs": abs, "all": all, "any": any, "bool": bool, "dict": dict, "enumerate": enumerate,
    "filter": filter, "float": float, "frozenset": frozenset, "int": int, "isinstance": isinstance,
    "len": len, "list": list, "map": map, "max": max, "min": min, "pow": pow, "range": range,
    "reversed": reversed, "round": round, "set": set, "sorted": sorted, "str": str, "sum": sum,
    "tuple": tuple, "zip": zip, "Exception": Exception, "ValueError": ValueError, "RuntimeError": RuntimeError,
    "__import__": safe_import,
}

def main():
    script_path = sys.argv[1]
    params_path = sys.argv[2]
    with open(script_path, "r", encoding="utf-8") as f:
        source = f.read()
    with open(params_path, "r", encoding="utf-8") as f:
        params = json.load(f)

    tree = validate_ast(source)
    code = compile(tree, "plugin.py", "exec")
    bridge = MustelemBridge(params)
    env = {
        "__builtins__": SAFE_BUILTINS,
        "mustelem": bridge,
        "prepomax": bridge,
        "ctx": bridge,
        "math": math,
        "json": json,
        "re": re,
        "statistics": statistics,
        "print": lambda *args: bridge.log(" ".join(str(a) for a in args)),
    }
    exec(code, env, env)

if __name__ == "__main__":
    main()
""";
}
