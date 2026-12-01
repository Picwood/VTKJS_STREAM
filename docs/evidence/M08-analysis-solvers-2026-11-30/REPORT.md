# M08 Broader Definitions, Analysis Types & Controlled Hosted Solver Evidence Report (2026-11-30)

## Summary
- **Milestones / Cases:** `M08` (`M08-T01`, `M08-T02`, `M08-T03`, `M08-T04`)
- **Recorded Status:** `in_progress`
- **Host Solver Inventory:**
  - `CalculiX (ccx)`: `2.21` (`/usr/bin/ccx`) — **available** (hosted execution + external handoff)
  - `Code_Aster`: `run_aster` / `as_run` absent — **`blocked_unavailable`** (bounded linear-static `.comm` handoff preview only; unqualified without live execution)

## Verification Results

| Suite | Result | Details |
|---|---|---|
| `dotnet build PrePoMax.Core.slnx -c Release --no-restore -m:1` | **PASS** | 0 warnings, 0 errors |
| `MeshIO.Characterization` (`en-US` & `it-IT`) | **PASS** | **4,512 checks** including `M08AnalysisTypesChecks.cs` with 6 live `/usr/bin/ccx` solves (steady-state conduction `T(2)=50.00`, convective film `Bi=2` tip `46.667`, thermal expansion `U1=0.0048`, coupled temp-disp, 4-mode cantilever frequency, linear buckling), v35/v36 schema + v27 backward compatibility, step/condition incompatibility refusals, and Code_Aster handoff checks |
| Client Vitest (`npm test`) | **PASS** | **35/35 files, 134/134 tests** including `analysisTypesEditor.test.ts` and updated `treeActions.test.ts` |
| Client Production Build (`tsc -b && vite build`) | **PASS** | Clean TypeScript & Vite production bundle |
| `python3 scripts/test-m08-analysis-solvers.py` | **PASS** | **25/25 checks**: two isolated authenticated owners, cross-owner 404 job isolation, arbitrary solver path / unavailable `code_aster` / out-of-bounds thread & timeout HTTP 400 refusals, live hosted thermal (`46.667 °C`) & 4-mode Frequency (`62,575.5..333,648.3 Hz`) solves, failed solve refusal without revision mutation, Code_Aster handoff ZIP & thermal refusal, R1 external handoff intact, and full server restart durability of succeeded & failed job records |
| M01–M07 Python Regressions (`test-web-workspace.py`, `test-m02`, `test-m03-m04`, `test-m05-m06`, `test-m07`) | **PASS** | All existing suites pass with zero regressions |
| Playwright Chromium E2E (`npm run test:web`) | **PASS** | **16 passed, 1 skipped (optional brake fixture), 0 failed**, including `m08-analysis-solvers.spec.mts` (live thermal + clamped cantilever modal solves in Chromium WebGL2) |

## Visual Inspection Notes
Four live Chromium WebGL2 screenshots were captured and inspected:
1. Thermal & temperature-dependent material editor card with PrePoMax thermal symbol badge and monospace table fields.
2. Hosted Analysis runner card showing `CalculiX (ccx) Available · 2.21` and `Code_Aster Unavailable (blocked)`, `Run CalculiX Solve`, `Code_Aster handoff (.zip)`, and preserved R1 external handoff controls.
3. 3D `NDTEMP` steady-state convective temperature contour (`+46.67 °C` to `+100 °C`).
4. 3D clamped cantilever Frequency bending eigenmode (`t = 62575.465 Hz`, `Range 0.0000 to 11208 m`, visible upward cantilever deformation at scale `0.0001`).

## Remaining Open Gaps
- Desktop-oracle differential comparisons against native PrePoMax Python test scripts (`Test_Model_Steps.py`, `Test_Model_BCs.py`, `Test_Model_Loads.py`, `Test_Analysis.py`, `Test_Job_Correctness.py`).
- Live Code_Aster installation and differential numerical qualification against CalculiX.
- Shell/membrane/mass sections, symbolic equation readback, custom step controls, mapped distributions, and dynamic/harmonic step families.
