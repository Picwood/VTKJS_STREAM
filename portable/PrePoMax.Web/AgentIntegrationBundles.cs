using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace PrePoMax.Web;

public sealed record AgentConnectorCard(
    string ClientId,
    string Name,
    string Tagline,
    string Transport,
    string SetupCommandOrSnippet,
    string ConfigFileName,
    string BundleDownloadPath,
    string[] IncludedFiles,
    string[] Highlights);

/// <summary>
/// Generates dedicated VS Code-style coding-agent integration descriptors and downloadable
/// plugin/skill bundles pre-wired for Online PrePoMax + CalculiX MCP:
/// Antigravity, Claude Code, OpenAI Codex CLI, VS Code / Cursor, and standalone Python stdio bridge.
/// </summary>
public static class AgentIntegrationBundles
{
    public static AgentConnectorCard[] GetConnectors(string originBaseUrl)
    {
        string mcpUrl = originBaseUrl.TrimEnd('/') + "/api/mcp";
        return
        [
            new(
                ClientId: "antigravity",
                Name: "Antigravity Plugin",
                Tagline: "Native Antigravity plugin (plugin.json + mcp_config.json + rules/AGENTS.md + SKILL.md + SVG logo)",
                Transport: "Streamable HTTP MCP",
                SetupCommandOrSnippet: JsonSerializer.Serialize(new
                {
                    mcpServers = new Dictionary<string, object>
                    {
                        ["prepomax-online"] = new
                        {
                            serverUrl = mcpUrl,
                            headers = new Dictionary<string, string>
                            {
                                ["Authorization"] = "Bearer ${PREPOMAX_API_TOKEN}"
                            }
                        }
                    }
                }, new JsonSerializerOptions { WriteIndented = true }),
                ConfigFileName: "mcp_config.json + plugin.json",
                BundleDownloadPath: "/api/integrations/bundles/antigravity",
                IncludedFiles: ["plugin.json", "mcp_config.json", "rules/AGENTS.md", "skills/prepomax-calculix/SKILL.md", "assets/logo.svg", "README.md"],
                Highlights: ["Exact Antigravity plugin layout (~/.gemini/config/plugins/)", "21 specialized PrePoMax + CalculiX MCP tools", "Always-on CalculiX rules + 3 starter prompts"]),

            new(
                ClientId: "claude-code",
                Name: "Claude Code",
                Tagline: "One-line `claude mcp add` + CLAUDE.md + /prepomax-audit slash command bundle",
                Transport: "Streamable HTTP MCP",
                SetupCommandOrSnippet: $"claude mcp add --transport http prepomax-online {mcpUrl} --header \"Authorization: Bearer $PREPOMAX_API_TOKEN\"",
                ConfigFileName: ".mcp.json + CLAUDE.md",
                BundleDownloadPath: "/api/integrations/bundles/claude-code",
                IncludedFiles: [".mcp.json", "CLAUDE.md", ".claude/commands/prepomax-audit.md", "README.md"],
                Highlights: ["Instant CLI registration via `claude mcp add`", "Project-level `.mcp.json` & custom `/prepomax-audit` command", "Full CalculiX lint, solve & user plugin creation"]),

            new(
                ClientId: "codex",
                Name: "OpenAI Codex CLI",
                Tagline: "Codex `config.toml` MCP server entry + AGENTS.md + PrePoMax/CalculiX skill",
                Transport: "Streamable HTTP MCP",
                SetupCommandOrSnippet: $"[mcp_servers.prepomax_online]\nurl = \"{mcpUrl}\"\nbearer_token_env_var = \"PREPOMAX_API_TOKEN\"\n",
                ConfigFileName: "config.toml + AGENTS.md",
                BundleDownloadPath: "/api/integrations/bundles/codex",
                IncludedFiles: ["config.toml", "AGENTS.md", "skills/prepomax-calculix/SKILL.md", "README.md"],
                Highlights: ["Native Codex `bearer_token_env_var` config", "AGENTS.md tailored to Online PrePoMax & CalculiX S8R/S6/step rules", "Save generated workflows directly as workspace plugins"]),

            new(
                ClientId: "vscode",
                Name: "VS Code / Cursor",
                Tagline: "Workspace `.vscode/mcp.json` + Copilot/Cursor engineering instructions",
                Transport: "Streamable HTTP MCP",
                SetupCommandOrSnippet: JsonSerializer.Serialize(new
                {
                    servers = new Dictionary<string, object>
                    {
                        ["prepomax-online"] = new
                        {
                            type = "http",
                            url = mcpUrl,
                            headers = new Dictionary<string, string>
                            {
                                ["Authorization"] = "Bearer ${input:prepomax_token}"
                            }
                        }
                    }
                }, new JsonSerializerOptions { WriteIndented = true }),
                ConfigFileName: ".vscode/mcp.json",
                BundleDownloadPath: "/api/integrations/bundles/vscode",
                IncludedFiles: [".vscode/mcp.json", ".github/copilot-instructions.md", "README.md"],
                Highlights: ["Prompted secret input `${input:prepomax_token}`", "Works in VS Code MCP & Cursor MCP", "Direct access to live CalculiX solves & saved user plugins"]),

            new(
                ClientId: "stdio-bridge",
                Name: "Python Stdio MCP Bridge",
                Tagline: "Zero-dependency Python 3 stdio-to-HTTP MCP proxy for legacy stdio-only MCP clients",
                Transport: "stdio → Streamable HTTP",
                SetupCommandOrSnippet: $"PREPOMAX_MCP_URL={mcpUrl} PREPOMAX_API_TOKEN=$PREPOMAX_API_TOKEN python3 prepomax-mcp-bridge.py",
                ConfigFileName: "prepomax-mcp-bridge.py",
                BundleDownloadPath: "/api/integrations/bundles/stdio-bridge",
                IncludedFiles: ["prepomax-mcp-bridge.py", "README.md"],
                Highlights: ["Pure Python standard library (urllib + json)", "Bridges any stdio MCP client to Online PrePoMax", "Preserves scoped Bearer token authentication"]),
        ];
    }

    public static (byte[] ZipBytes, string FileName) BuildBundleZip(string clientId, string originBaseUrl)
    {
        string cleanId = (clientId ?? "").Trim().ToLowerInvariant();
        string mcpUrl = originBaseUrl.TrimEnd('/') + "/api/mcp";
        string skillMd = BuildPrePoMaxCalculixSkillMarkdown(mcpUrl);

        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            switch (cleanId)
            {
                case "antigravity":
                    Write(zip, "plugin.json", JsonSerializer.Serialize(new
                    {
                        name = "prepomax-online-calculix",
                        displayName = "PrePoMax Online & CalculiX",
                        version = "1.0.0",
                        description = "Automate Online PrePoMax workspaces, lint and debug CalculiX FEA decks, query composite ply results, and build reusable workspace plugins.",
                        logo = "assets/logo.svg",
                        suggestedPrompts = new[]
                        {
                            "Audit my active PrePoMax CalculiX deck for errors, warnings, and DOF count",
                            "Create and save a reusable workspace plugin to sweep material modulus and check peak stress",
                            "Diagnose my latest CalculiX solver run and suggest convergence fixes"
                        }
                    }, new JsonSerializerOptions { WriteIndented = true }));
                    Write(zip, "mcp_config.json", JsonSerializer.Serialize(new
                    {
                        mcpServers = new Dictionary<string, object>
                        {
                            ["prepomax-online"] = new
                            {
                                serverUrl = mcpUrl,
                                headers = new Dictionary<string, string> { ["Authorization"] = "Bearer ${PREPOMAX_API_TOKEN}" }
                            }
                        }
                    }, new JsonSerializerOptions { WriteIndented = true }));
                    Write(zip, "rules/AGENTS.md",
                        "# Online PrePoMax & CalculiX Guardrails\n\n" +
                        "- Always inspect the active model via `workspace_get_summary` before mutating materials, parameters, or BCs.\n" +
                        "- Always run `calculix_lint_deck(useActiveModel=true)` before invoking `workspace_run_calculix`.\n" +
                        "- Enforce CalculiX shell rules: `*SHELL SECTION, COMPOSITE` requires `S8R` or `S6` elements; `*FREQUENCY`/`*GRAV`/`*CENTRIF` require `*DENSITY`.\n" +
                        "- Save repeatable engineering workflows as durable user plugins via `plugin_save` and verify them via `plugin_run`.\n");
                    Write(zip, "skills/prepomax-calculix/SKILL.md", skillMd);
                    Write(zip, "assets/logo.svg",
                        "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 128 128\" width=\"128\" height=\"128\">" +
                        "<rect x=\"12\" y=\"12\" width=\"104\" height=\"104\" rx=\"22\" fill=\"#2455d4\"/>" +
                        "<polygon points=\"64,26 98,46 98,82 64,102 30,82 30,46\" fill=\"none\" stroke=\"#ffffff\" stroke-width=\"6\" stroke-linejoin=\"round\"/>" +
                        "<polyline points=\"30,46 64,64 98,46\" fill=\"none\" stroke=\"#93c5fd\" stroke-width=\"5\"/>" +
                        "<line x1=\"64\" y1=\"64\" x2=\"64\" y2=\"102\" stroke=\"#93c5fd\" stroke-width=\"5\"/>" +
                        "</svg>\n");
                    Write(zip, "README.md", $"# PrePoMax Online — Antigravity Plugin\n\n1. Generate a scoped API token in **04 Plugins & AI → MCP Agents**.\n2. Export `PREPOMAX_API_TOKEN=ppm_...` in your shell environment.\n3. Extract this bundle to `~/.gemini/config/plugins/prepomax-online-calculix/`.\n4. Enable it from Antigravity Customizations (live reload, no restart required).\n5. MCP endpoint: `{mcpUrl}`\n");
                    break;

                case "claude-code":
                    Write(zip, ".mcp.json", JsonSerializer.Serialize(new
                    {
                        mcpServers = new Dictionary<string, object>
                        {
                            ["prepomax-online"] = new
                            {
                                type = "http",
                                url = mcpUrl,
                                headers = new Dictionary<string, string> { ["Authorization"] = "Bearer ${PREPOMAX_API_TOKEN}" }
                            }
                        }
                    }, new JsonSerializerOptions { WriteIndented = true }));
                    Write(zip, "CLAUDE.md", skillMd);
                    Write(zip, ".claude/commands/prepomax-audit.md", "Inspect the active Online PrePoMax model using `workspace_get_summary` and `calculix_lint_deck(useActiveModel=true)`. Report every CalculiX error/warning, DOF estimate, and suggested fixes.");
                    Write(zip, "README.md", $"# PrePoMax Online — Claude Code Bundle\n\nQuick CLI install:\n```bash\nexport PREPOMAX_API_TOKEN=ppm_...\nclaude mcp add --transport http prepomax-online {mcpUrl} --header \"Authorization: Bearer $PREPOMAX_API_TOKEN\"\n```\nOr extract `.mcp.json`, `CLAUDE.md`, and `.claude/commands/` into your engineering project directory.\n");
                    break;

                case "codex":
                    Write(zip, "config.toml", $"# Add to ~/.codex/config.toml\n[mcp_servers.prepomax_online]\nurl = \"{mcpUrl}\"\nbearer_token_env_var = \"PREPOMAX_API_TOKEN\"\n");
                    Write(zip, "AGENTS.md", skillMd);
                    Write(zip, "skills/prepomax-calculix/SKILL.md", skillMd);
                    Write(zip, "README.md", $"# PrePoMax Online — OpenAI Codex CLI Bundle\n\n1. Export `PREPOMAX_API_TOKEN=ppm_...`.\n2. Append `config.toml` to `~/.codex/config.toml`.\n3. Copy `AGENTS.md` and `skills/prepomax-calculix/SKILL.md` into your workspace.\n");
                    break;

                case "vscode":
                    Write(zip, ".vscode/mcp.json", JsonSerializer.Serialize(new
                    {
                        inputs = new object[]
                        {
                            new { type = "promptString", id = "prepomax_token", description = "PrePoMax Online API Token (ppm_...)", password = true }
                        },
                        servers = new Dictionary<string, object>
                        {
                            ["prepomax-online"] = new
                            {
                                type = "http",
                                url = mcpUrl,
                                headers = new Dictionary<string, string> { ["Authorization"] = "Bearer ${input:prepomax_token}" }
                            }
                        }
                    }, new JsonSerializerOptions { WriteIndented = true }));
                    Write(zip, ".github/copilot-instructions.md", skillMd);
                    Write(zip, "README.md", $"# PrePoMax Online — VS Code / Cursor Bundle\n\nExtract `.vscode/mcp.json` and `.github/copilot-instructions.md` into your project root. Reload VS Code/Cursor and enter your `ppm_...` API token when prompted.\n");
                    break;

                case "stdio-bridge":
                    Write(zip, "prepomax-mcp-bridge.py", BuildStdioBridgePython(mcpUrl));
                    Write(zip, "README.md", $"# PrePoMax Online — Python Stdio MCP Bridge\n\nRun with any stdio MCP host:\n```bash\nPREPOMAX_MCP_URL={mcpUrl} PREPOMAX_API_TOKEN=ppm_... python3 prepomax-mcp-bridge.py\n```\n");
                    break;

                default:
                    throw new ArgumentException($"Unknown agent bundle '{clientId}'. Supported: antigravity, claude-code, codex, vscode, stdio-bridge.");
            }
        }
        return (ms.ToArray(), $"prepomax-{cleanId}-plugin.zip");
    }

    private static void Write(ZipArchive zip, string path, string text)
    {
        var entry = zip.CreateEntry(path, CompressionLevel.Optimal);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        writer.Write(text);
    }

    private static string BuildPrePoMaxCalculixSkillMarkdown(string mcpUrl) => $"""
        ---
        name: prepomax-calculix
        description: Automate Online PrePoMax FEA workspaces, lint/debug CalculiX decks, run hosted solves, query FRD/composite ply results, and build/save reusable user workspace plugins via MCP.
        ---

        # Online PrePoMax & CalculiX Agent Harness

        Connected MCP Endpoint: `{mcpUrl}`

        ## Core Engineering Rules
        1. **Inspect before mutating**: Call `workspace_get_summary` before modifying materials, parameters, loads, or boundary conditions.
        2. **Pre-flight CalculiX linting**: Always run `calculix_lint_deck(useActiveModel=true)` before calling `workspace_run_calculix` so missing materials, missing `*DENSITY` in `*FREQUENCY`/`*GRAV`, unclosed `*STEP`, or composite non-`S8R`/`S6` errors are caught immediately.
        3. **Composite shells**: CalculiX `*SHELL SECTION, COMPOSITE` requires `S8R` or `S6` elements. Use `workspace_save_composite_lamina`, `workspace_regenerate_parameters`, and `workspace_create_derived_field` (`material_axes`, `shell_plane_stress`, `composite_failure`) for ply-level post-processing.
        4. **Diagnose failures cleanly**: After a solver failure or cutback, call `calculix_diagnose_log` and `calculix_explain_card` to explain the physical cause (zero pivot, non-positive Jacobian, density units, contact stability).
        5. **Promote repeatable work into Workspace Plugins**: Whenever a user asks for an automated workflow or experimental check, author it as a durable plugin via `plugin_save` (either `declarative` workflowSteps or `python_sandbox` using the `prepomax` SDK bridge) and verify it with `plugin_run`.
        """;

    private static string BuildStdioBridgePython(string defaultUrl) => $$"""
        #!/usr/bin/env python3
        \"\"\"Zero-dependency stdio-to-Streamable-HTTP MCP bridge for Online PrePoMax.\"\"\"
        import json
        import os
        import sys
        import urllib.error
        import urllib.request

        MCP_URL = os.environ.get("PREPOMAX_MCP_URL", "{{defaultUrl}}")
        TOKEN = os.environ.get("PREPOMAX_API_TOKEN", "")

        def forward(payload: str):
            headers = {"Content-Type": "application/json", "Accept": "application/json"}
            if TOKEN:
                headers["Authorization"] = f"Bearer {TOKEN}"
            req = urllib.request.Request(MCP_URL, data=payload.encode("utf-8"), headers=headers, method="POST")
            try:
                with urllib.request.urlopen(req, timeout=180) as resp:
                    body = resp.read().decode("utf-8").strip()
                    if body:
                        sys.stdout.write(body + "\n")
                        sys.stdout.flush()
            except urllib.error.HTTPError as err:
                err_body = err.read().decode("utf-8", errors="replace")
                sys.stderr.write(f"MCP HTTP {err.code}: {err_body}\n")
                sys.stderr.flush()

        for line in sys.stdin:
            line = line.strip()
            if line:
                forward(line)
        """;
}
