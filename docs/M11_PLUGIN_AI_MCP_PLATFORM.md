# M11 — User Plugin Platform, PrePoMax + CalculiX MCP Harness & AI Provider Integrations

**Status:** `in_progress` (2026-12-02)
**Parity cases:** `M11-T07` (platform core implemented & verified); legacy bespoke desktop tools (`M11-T01`–`M11-T06`, e.g. SRSuntour custom features) explicitly deferred in favor of user-creatable workspace plugins.

## Strategic Direction

Rather than hardcoding customer-specific experimental tools directly into the web workspace, M11 turns PrePoMax Web into an **extensible plugin and AI-automation platform**:
- Engineers can create, edit, version, pin, export/import (`.pmplugin.zip`), and run reusable **User Workspace Plugins** stored durably per owner account.
- External coding agents (**Antigravity**, **Claude Code**, **OpenAI Codex CLI**, **VS Code / Cursor**, or any stdio MCP client) connect directly to the user's live workspace via a built-in **Streamable HTTP MCP server (`POST /api/mcp`)** authenticated by scoped Personal Access Tokens (`ppm_...`), with downloadable plugin/skill bundles pre-configured for Online PrePoMax and CalculiX.
- Engineers can also connect their own AI API keys (**OpenAI / Codex**, **Anthropic Claude**, **Google Gemini**, or **OpenAI-compatible local/enterprise endpoints** such as Ollama/vLLM/LiteLLM) inside the **`04 Plugins & AI`** tab to audit CalculiX decks, troubleshoot convergence logs, and author/save new plugins with human-in-the-loop approval for mutating actions.

## Architecture & Implemented Scope

### 1. Durable Owner Plugin Library, Agent Threads, Scoped PATs & Encrypted AI Connections (`PrePoMax.Application`)
- **[DurablePluginStore.cs](../../portable/PrePoMax.Application/DurablePluginStore.cs)**:
  - **Owner-scoped durable plugin library** (`<StorageRoot>/plugins/<ownerId>/plugins.json`), reusable across all of an owner's projects with per-project pinning (`PinnedProjectIds`), thread provenance (`SourceThreadId`, `SourceThreadTitle`, `GoalSummary`), multi-owner isolation, enable/disable, duplicate, and zip-slip-guarded `.pmplugin.zip` export/import (`manifest.json` + optional `plugin.py` + `README.md` carrying engineering goal & origin thread).
  - **`DurableAgentThreadStore`**: owner-scoped durable conversation threads (`<StorageRoot>/threads/<ownerId>/threads.json`) grouped by agent tab (`codex`, `claude`, `api`, `gemini`), auto-titled from the first prompt with explicit `Goal`, persisted user/assistant turns + tool execution traces, automatic linking of AI-saved plugins (`GeneratedPluginSlugs`), and 1-click **`BuildPluginFromThread`** promotion into a runnable, shareable `WorkspacePluginDefinition`.
  - **Typed parameter schema (`PluginParameterSpec`)** supporting `string`, `number` (with min/max/unit), `boolean`, `select`, `region`, `material`, and `multiline` — driving auto-generated browser runner forms and runtime coercion.
  - **Explicit least-privilege permissions** (`read_model`, `mutate_model`, `run_solver`, `read_results`).
  - **4 one-click starter templates**: `calculix-preflight-audit`, `parametric-material-solve`, `python-deck-inspector`, and `composite-angle-regeneration`.
  - **`DurableApiTokenStore`**: issues `ppm_...` Personal Access Tokens (`read`, `write`, `solve`, `plugins` scopes + optional project pin & expiry); stores **only SHA-256 hashes** on disk (`auth/api-tokens.json`), returning raw secrets once at issuance.
  - **`DurableAiProviderStore`**: persists BYOK AI connections (`openai`, `anthropic`, `gemini`, `openai_compatible`), encrypting API keys at rest with **AES-256-GCM** using a private `0600` seal key (`auth/.provider-seal.key`), enforcing HTTPS for non-localhost endpoints, and exposing only masked previews over HTTP.

### 2. Specialized CalculiX Domain Harness & Hybrid Plugin Runtime (`PrePoMax.Application`)
- **[CalculixDomainHarness.cs](../../portable/PrePoMax.Application/CalculixDomainHarness.cs)**:
  - **`LintDeck`**: static analyzer for CalculiX `.inp` decks catching missing `*MATERIAL` / `*ELSET`, negative $E$ / invalid $\nu \ge 0.5$, `*SHELL SECTION, COMPOSITE` on non-`S8R`/`S6` elements, missing `*DENSITY` in `*FREQUENCY` / `*GRAV` / `*CENTRIF`, unclosed `*STEP`, missing static `*BOUNDARY`, missing FRD output cards, and Abaqus-only keywords, while reporting node/element counts and estimated DOFs.
  - **`ExplainCard` / `ListReferenceCards`**: curated 18-card CalculiX keyword reference with syntax, common pitfalls, and Online PrePoMax tool equivalents.
  - **`DiagnoseSolverLog`**: analyzes CalculiX stdout, `.sta`, and `.cvg` logs for non-positive Jacobians, zero pivots / rigid-body modes, cutbacks, composite formulation rejections, and missing density errors with actionable remediation steps.
- **[PluginExecutionEngine.cs](../../portable/PrePoMax.Application/PluginExecutionEngine.cs)**:
  - **Declarative Workflow Runtime (`declarative`)**: executes ordered tool pipelines with `{{param}}` and `{{steps.<id>.<field>}}` interpolation, conditional `when`, `continueOnError`, and strict permission checks.
  - **Sandboxed Python SDK Runtime (`python_sandbox`)**: runs isolated `python3 -I` subprocesses with empty sanitized environment, hard wall-clock timeout, AST static pre-flight guard blocking forbidden modules/built-ins (`subprocess`, `socket`, `os`, `ctypes`, `urllib`, `http`, `open()`, `eval()`, `exec()`), and a bidirectional stdin/stdout JSON-RPC `prepomax` SDK bridge (`prepomax.params`, `prepomax.call_tool(...)`, `prepomax.get_summary()`, `prepomax.export_inp()`, `prepomax.lint_inp()`, `prepomax.log(...)`, `prepomax.set_output(...)`).

### 3. Streamable HTTP MCP Server, Local Agent CLI Extensions, Coding-Agent Bundles & BYOK AI Harness (`PrePoMax.Web`)
- **[WorkspaceMcpServer.cs](../../portable/PrePoMax.Web/WorkspaceMcpServer.cs)**:
  - JSON-RPC 2.0 Streamable HTTP MCP endpoint at **`POST /api/mcp`** (`protocolVersion: 2025-03-26`, `serverInfo: prepomax-online-calculix-mcp`) accepting `Authorization: Bearer ppm_...` PATs or owner session cookies.
  - Exposes **21 specialized Online PrePoMax + CalculiX tools** (`workspace_*`, `calculix_*`, `plugin_*`), **4 MCP resources** (`prepomax://workspace/{summary,model.inp,plugins}`, `prepomax://calculix/reference`), and **3 guided prompts** (`audit-calculix-model`, `create-automation-plugin`, `debug-calculix-convergence`).
- **[LocalAgentCliRunner.cs](../../portable/PrePoMax.Web/LocalAgentCliRunner.cs)** (**VS Code-style Embedded Provider Extensions**):
  - Auto-detects locally installed **OpenAI Codex CLI** (`codex`), **Claude Code CLI** (`claude`), and **Gemini CLI** (`gemini`) via server env overrides, `PATH`, and user bin directories (`~/.local/bin`, `~/.npm-global/bin`, `~/.claude/local`, `~/.cargo/bin`) and reports honest `external_mcp_only` status for **Antigravity** and **Cursor** (`GET /api/ai/local-agents`).
  - Mints a **single-run ephemeral scoped PAT** (pinned to the active project, passed via `PREPOMAX_API_TOKEN` env var — never argv — and revoked immediately in `finally`), wires `codex exec --json --sandbox read-only` or `claude -p --mcp-config ... --strict-mcp-config --output-format stream-json --allowedTools mcp__prepomax-online__*` straight to `/api/mcp`, streams live Server-Sent Events (`POST /api/ai/local-agents/stream`), and auto-refreshes the 3D scene and plugin library when the agent mutates them.
  - Enabled automatically in local pilot mode or opt-in on authenticated hosts via `PREPOMAX_WEB_ENABLE_LOCAL_AGENT_CLI=1`.
- **[AgentIntegrationBundles.cs](../../portable/PrePoMax.Web/AgentIntegrationBundles.cs)**:
  - Generates VS Code-style connector cards and downloadable `.zip` plugin/skill bundles for **Antigravity** (`plugin.json` + `mcp_config.json` + `rules/AGENTS.md` + `skills/prepomax-calculix/SKILL.md` + `assets/logo.svg`), **Claude Code** (`.mcp.json` + `CLAUDE.md` + `.claude/commands/prepomax-audit.md`), **OpenAI Codex CLI** (`config.toml` + `AGENTS.md` + `SKILL.md`), **VS Code / Cursor** (`.vscode/mcp.json` + `.github/copilot-instructions.md`), and a zero-dependency **Python Stdio MCP Bridge** (`prepomax-mcp-bridge.py`).
- **[AiAssistantHarness.cs](../../portable/PrePoMax.Web/AiAssistantHarness.cs)**:
  - Multi-provider BYOK tool-calling harness (`openai`, `anthropic`, `gemini`, `openai_compatible`) bound to all 21 MCP tools, with connection health testing and an optional **human-in-the-loop mutation approval gate** (`POST /api/ai/chat` → `POST /api/ai/chat/approve`).

### 4. Browser Workspace UI (`04 Agents & Plugins`)
- **[pluginAiEditor.ts](../../prototypes/VtkJsStreaming/src/client/src/pluginAiEditor.ts)**, [workspace.html](../../prototypes/VtkJsStreaming/src/client/workspace.html), [workspace.css](../../prototypes/VtkJsStreaming/src/client/src/workspace.css), [workspace.ts](../../prototypes/VtkJsStreaming/src/client/src/workspace.ts):
  - Clean VS Code-style full-height agent sidebar (`04 Agents & Plugins`) keeping the live 3D VTK.js viewport pinned on the right.
  - **Agent-first top tabs**: **`Codex`**, **`Claude`**, **`AI API`** come first (with green readiness dots, durable thread switcher + `+ New`, clean scrollable conversation feed, collapsible tool-call disclosures, inline **Proposed modification** cards with **`Accept changes` / `Reject`**, a pinned bottom prompt composer, and 1-click **`Save plugin`** thread promotion).
  - **Plugins second (Reuse & Share)**: dedicated **`Plugins`** tab listing thread-derived and workspace plugins with clickable **`↳ From thread:`** origin badges, engineering goals, 1-click **`Run`** parameter drawer, **`Share (.zip)`**, **`Copy JSON`**, **`+ Import .zip`**, and collapsed disclosures for starter templates and the manual editor.
  - **Compact `MCP` tab**: CalculiX pre-flight deck linter + keyword reference, scoped PAT manager, and downloadable Antigravity/Claude Code/Codex/VS Code/Cursor/stdio bundles.

## Verification Summary
See [docs/evidence/M11-plugins-mcp-2026-12-02/REPORT.md](evidence/M11-plugins-mcp-2026-12-02/REPORT.md) and [summary.json](evidence/M11-plugins-mcp-2026-12-02/summary.json).

## Honest Open Gaps
- Live external cloud API qualification against paid OpenAI / Anthropic / Gemini endpoints (tested locally via protocol serialization, connection-test routing, and opt-in offline test harness).
- Optional container/seccomp-level OS isolation for multi-tenant public internet deployments running untrusted third-party Python plugins (current AST + isolated subprocess + sanitized env sandbox is designed for trusted-owner / local-pilot / internal-team deployments).
- Legacy desktop bespoke tools (`M11-T01`–`M11-T06`, e.g., SRSuntour cylinder/sweep/chamfer, pressure-dependent springs, virtual friction) remain `planned` / deferred by product priority.
