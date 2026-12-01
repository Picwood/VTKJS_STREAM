# M03 & M04 Qualification Report — Model Tree, Selection, Navigation & Mesh Maintenance

Date: 2026-11-26  
Branch: `browser-pivot`

## Summary

Implemented and verified the browser-workspace scope for **M03** (`M03-T01`, `M03-T02`, `M03-T03`) and **M04** (`M04-T01`, `M04-T02`, `M04-T03`, `M04-T04`), including filled-face surface & element selection rendering with zero coplanar z-fighting.

## Executed Checks

| Suite | Command | Outcome | Notes |
| --- | --- | --- | --- |
| Portable `.NET` build (`PrePoMax.Core.slnx`) | `dotnet build PrePoMax.Core.slnx -c Release --no-restore -m:1` | **PASS** | 0 warnings, 0 errors |
| `MeshIO.Characterization` (`en-US` & `it_IT.UTF-8`) | `./tests/MeshIO.Characterization/bin/Release/net10.0/MeshIO.Characterization` | **PASS** | 4,374 checks passed in both locales (includes `M03M04Checks.cs`) |
| Client unit tests (Vitest) | `npm test` | **PASS** | 33 files, 126/126 tests (includes `selectionOverlay.test.ts`, `viewportNavigation.test.ts`, `meshToolsEditor.test.ts`) |
| Client production bundle | `npm run build` | **PASS** | `tsc -b && vite build` clean |
| M03/M04 HTTP + CalculiX acceptance | `python3 scripts/test-m03-m04-r1.py` | **PASS** | 16/16 checks including colliding append, local-CS `*Transform`, mirror/copy, quality inspect, delete + Undo/Redo, and real `/usr/bin/ccx` solve (`rc=0`) |
| Workspace HTTP regressions | `test-web-workspace.py`, `test-m02-durable-workspaces.py`, `test-m05-m06-r1.py` | **PASS** | Zero regressions across M01–M06 |
| Playwright Chromium WebGL2 E2E | `npm run test:web` | **PASS** | 14/14 active tests passed (1 optional staged-brake fixture test skipped), including `m03-m04.spec.mts` |
| Visual screenshot inspection | Playwright WebGL2 captures | **PASS** | Verified solid crimson filled-face rendering with crisp perimeter borders, zero internal quad diagonals, zero z-fighting, part visibility toggles, and Mesh Quality card |

## Honest Open Gaps

- Parity cases `M03-T01..T03` and `M04-T01..T04` remain `in_progress` in `docs/parity/plan.json` (not `passed`) because their `reference_mode` is `desktop` and side-by-side desktop PrePoMax differential runs have not yet been executed on a desktop-capable host.
- Multi-instance transformed INP assemblies, distributed pressure INP import (deferred), and shell/remeshing/split mesh tools (M07) remain outside this slice.
