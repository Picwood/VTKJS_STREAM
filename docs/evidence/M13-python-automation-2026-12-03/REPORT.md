# M13 Verification Report — Python/API, Journals & Hosted Automation (2026-12-03)

## Summary

- **Milestones / Cases:** `M13` (`M13-T01`, `M13-T02`, `M13-T03`)
- **Recorded Plan Status:** `in_progress`
- **Reason Retained as `in_progress`:** All Linux/Web M13-T01, M13-T02, and M13-T03 hosted sandboxed Python `pmx` API validation, durable command journal, Undo/Redo branch sync, CalculiX deck round-trip replay, regeneration (`pmx.is_rerun`), derived history output parity, exact unattended exit codes (`0`/`3`/`4`/`5`/`7`), JSON-RPC 2.0 (`/api/automation/rpc`) async handoff/cancel/read-only/truncation, AST sandbox security, Bearer PAT remote SDK, 25-tool MCP integration, multi-owner isolation, server restart durability, and Chromium WebGL2 UI checks pass. Retained as `in_progress` because PrePoMax Web uses a hosted sandboxed Python subprocess and HTTP JSON-RPC adapter (`prepomax_pmx_sdk.py`) rather than desktop Windows/macOS named pipes or in-process `pythonnet` CLR bindings; cross-host desktop-oracle runs are scheduled for M14.

---

## Executed Verification Suites

| Suite | Command / Target | Result |
| --- | --- | --- |
| .NET Release Build (`PrePoMax.Web`) | `dotnet build portable/PrePoMax.Web/PrePoMax.Web.csproj -c Release --no-restore -m:1` | **PASS** (0 warnings, 0 errors) |
| .NET Release Build (`MeshIO.Characterization`) | `dotnet build portable/tests/MeshIO.Characterization/MeshIO.Characterization.csproj -c Release --no-restore -m:1` | **PASS** (0 warnings, 0 errors) |
| .NET Characterization (`en-US`) | `MeshIO.Characterization` (incl. `M13AutomationJournalChecks`) | **PASS** (`5,050` checks) |
| .NET Characterization (`it_IT.UTF-8`) | `LC_ALL=it_IT.UTF-8 MeshIO.Characterization` | **PASS** (`5,050` checks) |
| .NET Characterization (no external tools) | `PATH=/nonexistent MeshIO.Characterization` | **PASS** (`4,940` checks) |
| .NET Result History Characterization | `CaeResults.Characterization` | **PASS** (`358` checks) |
| Client Unit Tests (Vitest) | `npm test` (incl. `journalAutomationEditor.test.ts`) | **PASS** (`41/41` files, `167/167` tests) |
| Client Production Build | `npm run build` (`tsc -b && vite build`) | **PASS** (`417` modules, `0` TS errors) |
| M13 Live End-to-End Suite | `python3 scripts/test-m13-python-automation.py` | **PASS** (`34/34` checks) |
| M11 Live HTTP + MCP + AI Regression | `python3 scripts/test-m11-plugins-mcp.py` | **PASS** (`37/37` checks) |
| M12 Live HTTP + Octave Fatigue Regression | `python3 scripts/test-m12-fatigue.py` | **PASS** (`44/44` checks) |
| Playwright Chromium WebGL2 (M13 + M08–M10, M12) | `playwright test ... m13-python-journal.spec.mts m12-fatigue.spec.mts m10-composites.spec.mts m09-advanced-post.spec.mts m08-analysis-solvers.spec.mts` | **PASS** (`5/5` specs, 0 failures) |
| Parity Plan Integrity Gate | `python3 scripts/check-web-parity-plan.py` | **PASS** (exit 0) |

---

## Key Verified M13 Capabilities

1. **M13-T01 Public Python `pmx` API & Validation:**
   - 23 canonical enum vocabularies & 50 documented `pmx.*` methods served via `/api/automation/vocabulary` and matched by `prepomax_pmx_sdk.py`.
   - Unknown keyword arguments raise Python `TypeError` with `difflib` suggestions; duplicate positional+keyword arguments raise `TypeError`; `inspect.signature` preserved; zero mutation on refusal.
   - Strict typed & finite checks reject `None`, fractional floats (`1.5`), non-booleans, and `NaN`/`±Inf` naming exact arguments/indices (e.g. `translate_vector[1]`), raising clean `PythonAPIException` with zero `.NET` stack traces.
   - `IntList.contains()` accepts whole floats and refuses `None` naming `'item'`; `number_of_cycles = 3.0` persists through `.pma` save/reopen via `StaticModelMetadata`.
   - Path confinement keeps relative exports inside `pmx.work_directory`, refuses parent traversal and missing subfolders naming the full target path, and refuses `new_model`/`open` inside recorded scripts.
2. **M13-T02 Recorded Scripts, Durable Command Journals & Unattended Exit Codes:**
   - Unified durable journal records UI, Python, and MCP commands; Undo hides undone entries from active count and exported Python; new edits prune the undone branch.
   - `recordScript = true` suppresses inner commands into one isolated `def _recorded_script_N():` entry; no-op failing scripts record nothing; partial-failure scripts record prior mutations.
   - Exporting Alice's Python journal and replaying it onto a fresh project B produced a **byte-identical normalized CalculiX `.inp` deck**.
   - Regeneration executes with `pmx.is_rerun == True`.
   - Derived history outputs (`Test_Record_And_Run_History_Output.py` parity): solved cube via `pmx.jobs.add(...).run()`, extracted nodal `DISP/ALL` field history, created `x2` derived table, verified case-insensitive `replace_from_table` & uppercase `PYTEST_DISP_X2` lookup returning canonical `['Case_check']`.
   - Verified exact exit codes: `0 Ok` (even with stderr output), `3 ScriptError`, `4 TimedOut`, `5 PromptRefused` (unassigned section warning recording `Warning` / `OKCancel` / `refused=True`), and `7 Cancelled`.
3. **M13-T03 Hosted JSON-RPC 2.0, Sandbox Security, PAT SDK, MCP & Isolation:**
   - Long `exec` outlasting `requestTimeoutSeconds` returns `running: true` + `runId`; concurrent `status` reports `busy: true` without blocking; overlapping `exec` returns `-32001 BUSY`; `cancel` returns exit `7`.
   - Wrong RPC parameter types return `-32602 INVALID_PARAMS` naming the argument; concurrent `status` never lifts `readOnly = true`; stdout flood truncates cleanly preserving head & tail markers.
   - AST sandbox blocks `import subprocess` with `SecurityError`; project upload never executes server code.
   - External Python script using `prepomax_pmx_sdk.connect(base_url, token=pat)` mutates & reads back live workspace with write PAT and is refused with read-only PAT.
   - MCP server exposes 25 tools including `automation_describe_api`, `journal_get`, `journal_export_python`, and `python_exec`.
   - Multi-owner isolation blocks Bob from Alice's journal/runs (HTTP 404); full server restart preserves durable journal (10 active entries) and automation runs (9 reports).

---

## Visual Inspection (Chromium WebGL2, 1440×960)

Inspected all three screenshots captured during `m13-python-journal.spec.mts`:
- `m13-01-python-console-ok.png` — All 6 tabs inside `04 Agents & Plugins` (`Codex`, `Claude`, `AI API`, `Plugins`, `MCP`, `Python`) render on a single crisp row; `0 · Ok` badge, dark monospace output, `1 active` journal entry, and live 3D WebGL2 cube viewport align cleanly.
- `m13-02-strict-prompt-refused.png` — `5 · PromptRefused` amber pill, `[Warning · OKCancel · REFUSED]` alert banner, and `2 active` journal entry (`pmx.model.sections.remove(['Section-1'])`) render with clear hierarchy.
- `m13-03-journal-script-and-vocab.png` — Expanded `# PrePoMax Web Python Journal` (`def _recorded_script_1():`) and live-filtered `unit_system (UnitSystemType)` canonical enum values render cleanly without clipping.
