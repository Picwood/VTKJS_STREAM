# M11 User Plugin Platform, MCP Harness & AI Integrations Evidence Report (2026-12-02)

## Summary
- **Milestones / Cases:** `M11` (`M11-T07` active platform track; legacy bespoke desktop cases `M11-T01`–`M11-T06` deferred by product priority)
- **Recorded Status:** `in_progress`
- **Host Environment:** `.NET 10` (`PrePoMax.Web`), `CalculiX (ccx)` `2.21`, `python3` sandboxed SDK bridge, Chromium headless WebGL2 (SwiftShader)

## Verification Results

| Suite | Result | Details |
|---|---|---|
| `dotnet build portable/PrePoMax.Web/PrePoMax.Web.csproj -c Release --no-restore -m:1` | **PASS** | 0 warnings, 0 errors |
| `MeshIO.Characterization` (`en-US`) | **PASS** | **4,918 checks** (+80 new checks in `M11PluginMcpChecks.cs`: durable plugin CRUD/templates/pinning/zip export-import/zip-slip refusal/multi-owner isolation/restart durability, **durable agent threads + thread-to-plugin promotion + exported goal/origin provenance**, SHA-256-only PAT issuance/scope/revocation, AES-256-GCM encrypted BYOK AI provider storage + key-free `codex_cli`/`claude_code_cli` providers + HTTPS enforcement, CalculiX deck linter + card reference + solver log diagnostics, declarative workflow runner + permission-escalation refusal, and sandboxed Python SDK RPC bridge + AST blocking of `subprocess`/`socket`/`open()`) |
| `MeshIO.Characterization` (`LC_ALL=it_IT.UTF-8 DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=0`) | **PASS** | **4,918 checks** (invariant-culture verified) |
| `MeshIO.Characterization` (`PATH=/nonexistent`) | **PASS** | **4,808 checks** (CI-safe without `ccx`/`gmsh`) |
| `CaeResults.Characterization` | **PASS** | **358 checks** (zero regressions) |
| Client Vitest (`npm test`) | **PASS** | **39/39 files, 160/160 tests** (+6 unit tests in `pluginAiEditor.test.ts` including SSE parser, local CLI defaults, relative thread age, and shareable plugin JSON stripping private IDs) |
| Client Production Build (`tsc -b && vite build`) | **PASS** | Clean TypeScript & Vite production bundle |
| `python3 scripts/test-m11-plugins-mcp.py` | **PASS** | **37/37 live HTTP + MCP + Local Agent CLI + Durable Threads + Plugin Sandbox checks**: active CalculiX deck lint (`138` nodes, `32` S8R shells, `~828` DOFs), starter Python SDK plugin install & live execution, AST `subprocess` block, `.pmplugin.zip` export, external Bearer PAT Streamable HTTP MCP (`/api/mcp`: `initialize`, `tools/list` = 21 tools, `resources/read`, `prompts/get`, `plugin_save`, `plugin_run`, read-only scope refusal, revoked PAT HTTP 401), all 5 coding-agent `.zip` bundles (exact Antigravity `mcp_config.json` + `rules/AGENTS.md` + `assets/logo.svg`), **live Codex CLI SSE streaming into a durable thread (`/api/ai/threads` + `/api/ai/local-agents/stream`), 1-click thread-to-plugin promotion (`/promote-plugin`) & execution, immediate ephemeral PAT auto-revocation (HTTP 401)**, **Claude Code CLI `--strict-mcp-config` + `stream-json`**, encrypted BYOK AI connection + accept-modifications thread persistence, Bob cross-owner 404 isolation on plugins & threads, and full server restart durability of plugins, PATs, encrypted AI connections, and durable threads |
| Playwright Chromium WebGL2 (`m11-plugins-ai.spec.mts` + `m08`/`m09`/`m10` regressions) | **PASS** | **4 passed, 0 failed (35.7s)**: full VS Code-style `04 Agents & Plugins` workflow — Codex tab live SSE thread + 1-click **Save plugin** promotion, AI API tab inline **Proposed modification (`Accept changes` / `Reject`)** + thread switcher drawer, **Plugins** tab reuse & share (`↳ From thread:` back-navigation, `Share (.zip)`, `Copy JSON`, live sandboxed Python SDK run), **MCP** tab active deck lint (`DECK VALID · 828 DOFs`), scoped PAT issuance, and Antigravity/Claude/Codex/Cursor connector bundles + M08/M09/M10 zero regressions |

## Visual Inspection Notes
Four live Chromium WebGL2 screenshots were captured and inspected:
1. `m11-01-codex-agent-thread.png`: VS Code-style `04 Agents & Plugins` sidebar open on `Codex` tab (green ready dot) with clean thread header (`+ New`, `Save plugin`), borderless Codex audit reply (`~828 DOFs`), collapsible `2 tools` trace, emerald **Resulting reusable plugin: Shell Laminate Pre-Flight QA** bar (`Run` / `Share`), and docked bottom composer (`Allow edits`, `codex-cli 0.42.0`, `Send`).
2. `m11-02-ai-api-accept-modifications.png`: `AI API` tab showing clean thread prose with inline code/bold formatting, collapsible `2 tools` strip, crisp amber **Proposed modification (1)** card (`plugin_save`, `Accept changes` / `Reject`), and docked bottom composer (`Ask before edits`).
3. `m11-03-plugins-reuse-and-share.png`: `Plugins 3` second-class library showing thread-derived plugins (`AI Generated CalculiX Audit`, `Shell Laminate Pre-Flight QA`) with clickable `↳ From thread:` origin badges, `Run`, `Share (.zip)`, `Copy JSON`, live Python SDK runner (`SUCCEEDED · 40 ms`), and collapsed starter templates / manual editor below.
4. `m11-04-mcp-ide-connectors-and-lint.png`: `MCP` tab showing `CalculiX Pre-Flight Check` (`DECK VALID · 138 nodes · 32 elems · ~828 DOFs`), Streamable HTTP MCP banner (`21 tools`), copy-once `ppm_...` PAT panel, and Antigravity (`mcp_config.json` + `plugin.json`) / Claude Code downloadable connector cards.

## Remaining Open Gaps
- Live end-to-end verification against remote commercial OpenAI / Anthropic / Gemini endpoints (verified offline via protocol adapters and opt-in local test harness).
- OS/container-level sandboxing (seccomp/cgroup) if deploying multi-tenant public internet untrusted Python plugins.
- Legacy bespoke desktop tools (`M11-T01`–`M11-T06`, e.g., SRSuntour) remain deferred by product priority.
