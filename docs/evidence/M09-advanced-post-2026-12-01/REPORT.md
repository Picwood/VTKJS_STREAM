# M09 Advanced Post-Processing Evidence Report (2026-12-01)

## Summary
- **Milestones / Cases:** `M09` (`M09-T01`, `M09-T02`, `M09-T03`)
- **Recorded Status:** `in_progress`
- **Host Solver Inventory:** `CalculiX (ccx)` `2.21` (`/usr/bin/ccx`), Chromium headless WebGL2 (SwiftShader)

## Verification Results

| Suite | Result | Details |
|---|---|---|
| `dotnet build PrePoMax.Web.csproj -c Release --no-restore -m:1` | **PASS** | 0 warnings, 0 errors |
| `MeshIO.Characterization` (`en-US` & `it_IT.UTF-8`) | **PASS** | **4,704 checks** including `M09AdvancedPostChecks.cs` (derived equation/constant/limit/envelope/CS-transform fields, `Filter1` & `Filter2`, NaN missing masks, complex `Real`/`Imaginary`/`Magnitude`/`Phase`/`RealAtAngle`, all 7 derived history families + mismatched-time interpolation + journal replay, transformations, exploded view bounds/refusals, scale-independent annotations, PMA v12/v11 backward-compatible round-trip, and source FRD immutability) |
| `MeshIO.Characterization` (`PATH=/nonexistent`) | **PASS** | **4,632 checks** (CI-safe on GitHub Actions without `ccx`/`gmsh`) |
| `CaeResults.Characterization` | **PASS** | **358 checks** (zero regressions from `FeResults` & `MyNCalc` fixes) |
| Client Vitest (`npm test`) | **PASS** | **37/37 files, 149/149 tests** including `advancedPostEditor.test.ts` |
| Client Production Build (`tsc -b && vite build`) | **PASS** | Clean TypeScript & Vite production bundle |
| `python3 scripts/test-m09-advanced-post.py` | **PASS** | **25/25 live HTTP + CalculiX checks**: two hosted CalculiX load cases (`LoadCase_100N`, `LoadCase_300N`, exact `2.999997×` ratio), multi-result switching preserving model revision, multi-owner HTTP 404 isolation, derived `NormMises` & `StressLocal` von Mises invariant (`1129.6502`), partial-limit `NaN` mask (`missingCount=12`) & CSV export, complex FRD (`Re=12`, `Mag=20`, `Real@90°=-16`), all 7 derived histories (volume=`4.0`, surface=`1.0`, XY `ForceVsDisp`), 10-step journal replay onto `LoadCase_100N`, exploded view + HTTP 400 refusal, display-only legend clamp leaving physical probes & annotations unchanged, PMA v12 download, and full server restart durability |
| Playwright Chromium WebGL2 (`m09-advanced-post.spec.mts`, `m05-m06.spec.mts`, `m08-analysis-solvers.spec.mts`) | **PASS** | **3 passed, 0 failed**: full M09 browser workflow (multi-result sets, complex harmonic FRD, derived fields & histories, XY chart SVG, journal replay, Viridis custom legend, undeformed ghost, section cut, Symmetry transform, exploded view, animation player, 3D callouts, 1× opaque & 2× RGBA PNG capture, and live `WEBGL_lose_context` recovery) + M05/M06/M08 regression passes |

## Visual Inspection Notes
Four live Chromium WebGL2 screenshots were captured and inspected (and verified again after polishing callout contrast and sidebar wrapping):
1. `01-viridis-deformed-annotations.png`: Deformed bar (`25×`) with `Viridis` custom-range legend (`+0.001` to `+0.005`) and 3 razor-sharp dark-slate 3D callout pills (`Max: 0.022318 m (#17)`, `Tip Max 0.022318 m (#20)`, `Min: 0 m (#1)`).
2. `02-xy-history-chart.png`: Derived `NormMises` (`+3.598` to `+5.118`) contour behind the `ForceVsDisp · XY · VALUE (N)` history drawer showing custom `TipU1.U1 [m]` X-axis label and table (`300 N`).
3. `03-section-symmetry-explode.png`: Live X-axis section cut slicing the bar, `SymY` mirror copy, `CenterPoint` exploded offset separating the bar from its translucent undeformed wireframe ghost, and neatly wrapped sidebar controls.
4. `04-after-webgl-restore.png`: Clean WebGL2 viewport restoration (`3D viewport restored cleanly.`) preserving active contours, animation state (`2 / 8 · Scale 3.57143×`), section cut, symmetry transform, and 3D callouts after `WEBGL_lose_context`.

## Remaining Open Gaps
- Desktop-oracle differential comparisons against native PrePoMax Python test scripts (`Test_Result_Field_Outputs.py`, `Test_Result_History_Outputs.py`, `Test_Record_And_Run_History_Output.py`, `Test_Api_View_Results.py`, `Test_Api_View_Exploded.py`).
- Affine-fit derived history variant and solid interior cap generation on clipped section planes.
