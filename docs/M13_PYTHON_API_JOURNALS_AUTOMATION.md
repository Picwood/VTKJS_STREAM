# M13 — Python/API, Command Journals & Hosted Automation Parity

## Overview

Milestone **M13** delivers the hosted web counterpart of PrePoMax's public Python `pmx` scripting API, durable per-project command journal with Undo/Redo branch synchronization and deterministic replay/regeneration, and JSON-RPC 2.0 + MCP automation transport inside PrePoMax Web.

> **Honest Parity & Transport Notice (`M13-T01` / `M13-T03`):**
> PrePoMax Web executes user Python scripts via a **hosted sandboxed Python 3 subprocess bridge** (`StdioBridge`) and exposes remote automation over **HTTPS/HTTP JSON-RPC 2.0 (`/api/automation/rpc`)** plus **Streamable HTTP MCP (`/api/mcp`)** using `prepomax_pmx_sdk.py`. It does **not** run desktop Windows/macOS named pipes or in-process `pythonnet` CLR bindings inside the browser or web server process. Accordingly, `M13`, `M13-T01`, `M13-T02`, and `M13-T03` remain recorded as `in_progress` in `docs/parity/plan.json` as a hosted semantic adapter pending cross-host desktop-oracle comparison in M14.

---

## Architecture

### 1. Portable Automation Contracts & Durable Command Journal (`portable/PrePoMax.Application/ProjectAutomation.cs`)
- **Unattended Exit Status Codes (`AutomationExitCodes`):**
  - `0` (`Ok`) — script completed cleanly (non-fatal stderr output does not convert exit `0` into an error).
  - `1` (`InvalidArguments`) — malformed invocation arguments.
  - `2` (`RegenerationFailed`) — model regeneration error.
  - `3` (`ScriptError`) — Python exception, validation failure, or sandbox `SecurityError`.
  - `4` (`TimedOut`) — run exceeded configured timeout (`"Script execution exceeded the time limit of <N> s."`).
  - `5` (`PromptRefused`) — strict unattended prompt refusal (e.g. missing section assignments when invoking `job.run()`, recording caption `"Warning"`, buttons `"OKCancel"`, `refused = true`).
  - `7` (`Cancelled`) — cooperative cancellation retaining prior committed mutations and immediately freeing the project session.
- **Canonical Enum & API Vocabulary (`PythonEnumVocabularyRegistry`):**
  - 23 canonical enum vocabularies (`model_space`, `unit_system`, `model_type`, `view`, `target`, `source`, `region_type`, `hardening`, `incrementation`, `time_span`, `section_type`, `fatigue_backend`, etc.) and 50 documented `pmx.*` methods.
  - Strictly rejects `"Undefined"` and retired aliases such as `"FATLAB Runtime"`.
- **Durable Command Journal (`DurableProjectJournalStore`):**
  - Persisted atomically per project under `<projectJobsDir>/command-journal.json`.
  - Records unified entries across UI edits (`POST /api/workspace/edit`), Python scripts (`actor = "python"`), and MCP tool invocations (`actor = "mcp"`).
  - Synchronized with `Workspace.MoveHistory` Undo/Redo: undone commands remain inspectable (`undoneCount`) but are excluded from active count and generated Python scripts; any new mutation automatically prunes the undone tail.
  - **Recorded Scripts (`recordScript = true`):** inner individual commands are suppressed via `Workspace.PushJournalSuppression` / `PopJournalSuppression`; on completion (or partial failure after ≥1 mutation), the script is wrapped in an isolated local function (`def _recorded_script_N():`) so local variables never leak into subsequent journal statements. Partial-failure scripts are wrapped in `try: ... except (Exception, SystemExit): pass`; scripts that fail before making any mutation record nothing.

### 2. Public Python `pmx` Client SDK (`portable/PrePoMax.Web/ExternalTools/PythonApi/prepomax_pmx_sdk.py`)
- Bundled directly into `PrePoMax.Web` output and downloadable via `GET /api/automation/sdk/prepomax_pmx_sdk.py`.
- **Strict API Validation (`@strict_api`):**
  - Enforces exact Python `TypeError` for unknown or duplicate positional+keyword arguments with `difflib` `"Did you mean '...'?"` suggestions while preserving `inspect.signature` on bound methods.
  - Strict typed & finite checks reject `None`, fractional floats for integer counts (`1.5`), non-booleans, and `NaN`/`±Inf` — naming the exact parameter or vector index (e.g. `'translate_vector[1]'`), raising clean `PythonAPIException` without leaking `.NET` stack traces, and mutating nothing on refusal.
  - Accepts whole floats (`3.0`) for integer properties (`number_of_cycles`) and equation strings where supported; `IntList.contains()` matches whole floats and refuses `None` naming `'item'`.
- **Domain Coverage:**
  - `pmx.create.*` (`elastic`, `density`, `plastic`, `region`, `selection_by_ids`, etc.)
  - `pmx.model.*` (`properties`, `parameters`, `materials`, `sections`, `node_sets`, `element_sets`, `surfaces`, `amplitudes`, `parts`, `nodes`, `elements`, `steps`, `bcs`, `loads`)
  - `pmx.jobs.*` (`add`, `run` with strict prompt refusal check)
  - `pmx.results.*` (`current`, `open`, `history_outputs` including derived field extraction, derived table creation, and case-insensitive `replace_from_table` + uppercase lookup)
  - `pmx.fatigue.*` (`get_setup`, `set_setup`, `export_package`, `run`)
  - `pmx.view.*` and session helpers (`pmx.is_rerun`, `pmx.work_directory`, `pmx.export_to_calculix`, `pmx.export_to_abaqus`, `pmx.export_to_3mf`, `pmx.save_copy`, `pmx.open`, `pmx.import_file`).
- **Dual Transport:**
  - `StdioBridge` (line-delimited compact JSON-RPC over stdin/stdout inside hosted sandboxed subprocesses with AST import guard blocking `subprocess`, `socket`, `ctypes`, `urllib`, `http`, `ftplib`, `smtplib`, `multiprocessing`, `os.system`, etc., and strict path confinement to `pmx.work_directory`).
  - `HttpAutomationBridge` (`prepomax_pmx_sdk.connect(base_url, token=pat)`) for external Python automation over Bearer PAT authentication.

### 3. Hosted JSON-RPC 2.0 Automation Engine & MCP Integration
- **Endpoints (`portable/PrePoMax.Web/Program.cs`, `AutomationExecutionManager.cs`):**
  - `POST /api/automation/rpc` — JSON-RPC 2.0 dispatcher (`status`, `describe_api`, `exec`, `wait`, `cancel`, `journal`, `undo`, `redo`, `pmx_bridge`) accepting both browser cookies and Bearer PATs.
  - `GET /api/automation/vocabulary`, `GET /api/automation/sdk/prepomax_pmx_sdk.py`.
  - `GET /api/workspace/automation/runs`, `GET /api/workspace/automation/runs/{runId}`, `POST /api/workspace/automation/run`, `POST /api/workspace/automation/runs/{runId}/cancel`.
  - `GET /api/workspace/journal`, `GET /api/workspace/journal/script`, `POST /api/workspace/journal/replay`, `POST /api/workspace/journal/regenerate`.
- **Concurrency & Safety Semantics:**
  - Per-project exclusive automation lock returns JSON-RPC `-32001 BUSY` on overlapping `exec` calls.
  - Automation routes bypass outer HTTP middleware's `workspace.Gate` so `status` and `cancel` remain responsive during long scripts/solves; individual discrete model mutations acquire `workspace.Gate` briefly and release it immediately.
  - `requestTimeoutSeconds` hands off long runs cleanly (`running: true` + `runId`) for polling via `wait` or stopping via `cancel`.
  - `readOnly` sessions and read-only Bearer PATs refuse all mutations even while concurrent `status` probes run.
  - Stdout/stderr are bounded with head+tail truncation (`outputTruncated: true`).
  - Project uploads (`.inp`, `.pma`, etc.) never auto-execute embedded scripts.
  - **Unified MCP Tools (`WorkspaceMcpServer.cs`):** adds `automation_describe_api`, `journal_get`, `journal_export_python`, and `python_exec` (25 total MCP tools) sharing the same durable journal and execution boundaries.
  - **Persistence (`StaticModelMetadata.cs`):** backward-compatible optional `NumberOfCycles` field on `Document` (omitted when `1`, preserving byte-identical legacy metadata).

### 4. Browser Python Console & Journal UI (`prototypes/VtkJsStreaming/src/client/src/journalAutomationEditor.ts`)
- Integrated cleanly as the **`Python`** tab (`#m11-tab-journal`) inside **`04 Agents & Plugins`**, keeping the 4-tab top bar unchanged (`01 Prepare` · `02 Results` · `03 Optimize` · `04 Agents & Plugins`).
- Provides:
  - **Python Automation Console (`pmx`)**: starter script presets (`Material & Step`, `Export Deck`, `Strict Prompt Check`), `Record script` / `Read-only` / `Strict prompts` toggles, Run / Cancel controls, `SDK (.py)` download button, color-coded exit-status pill (`0 · Ok`, `3 · ScriptError`, `4 · TimedOut`, `5 · PromptRefused`, `7 · Cancelled`), prompt-refusal alert box, and monospace stdout/stderr output.
  - **Command Journal & Replay**: active/undone count badges, actor tags (`ui`, `python`, `mcp`), `Export .py`, `Replay`, `Regenerate`, and collapsible generated Python journal preview.
  - **Public `pmx` API & Enum Vocabulary**: live searchable enum/method inspector reflecting `/api/automation/vocabulary`.
