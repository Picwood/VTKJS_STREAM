# M10 Composites & Material Orientations Evidence Report (2026-12-02)

## Summary
- **Milestones / Cases:** `M10` (`M10-T01`, `M10-T02`, `M10-T03`, `M10-T04`)
- **Recorded Status:** `in_progress`
- **Host Solver Inventory:** `CalculiX (ccx)` `2.21` (`/usr/bin/ccx`), `Code_Aster (run_aster)` `blocked_unavailable` (unqualified DKT / `DEFI_COMPOSITE` handoff bundle only), Chromium headless WebGL2 (SwiftShader)

## Verification Results

| Suite | Result | Details |
|---|---|---|
| `dotnet build portable/PrePoMax.Web/PrePoMax.Web.csproj -c Release --no-restore -m:1` | **PASS** | 0 warnings, 0 errors |
| `MeshIO.Characterization` (`en-US`) | **PASS** | **4,838 checks** (+134 new checks in `M10CompositeChecks.cs`: `ElasticLamina` `nu23` & Cholesky stability refusals, `CompositeStrength` `F12 ∈ (-1,1)` checks, `S8`/`S8R` enforcement, parametric `[0/90]s` layup + `.pmp` & inline batch regeneration, exact multi-material sandwich mass & missing-density warnings, `MaterialOrientation` overlap precedence / deactivation / 3D triads, v37/v38 backward-compatible PMA persistence, live CalculiX `[0/90]s` solve matching `Test_Result_Composite.py` tolerances, `PLY`/`PLANE`/`MaxStress`/`TsaiHill`/`TsaiWu`/`Hashin` + `NaN` masks + `"°"` units, `<DiscreteOrientations>` XML 2-zone mapping + XXE refusal, and Code_Aster DKT/`DEFI_COMPOSITE` handoff ZIP) |
| `MeshIO.Characterization` (`LC_ALL=it_IT.UTF-8 DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=0`) | **PASS** | **4,838 checks** (verified invariant-culture parameter parsing, equation evaluation, and FRD/deck formatting under comma-decimal locale) |
| `MeshIO.Characterization` (`PATH=/nonexistent`) | **PASS** | **4,728 checks** (CI-safe without `ccx`/`gmsh`) |
| `CaeResults.Characterization` | **PASS** | **358 checks** (zero regressions) |
| Client Vitest (`npm test`) | **PASS** | **38/38 files, 154/154 tests** (+5 unit tests in `compositeEditor.test.ts`) |
| Client Production Build (`tsc -b && vite build`) | **PASS** | Clean TypeScript & Vite production bundle |
| `python3 scripts/test-m10-composites.py` | **PASS** | **25/25 live HTTP + CalculiX checks**: shell `S8R` import (3 parts, 138 nodes, 32 elements), `ElasticLamina` + `CompositeStrength` CRUD, `S8` HTTP 400 refusal / `S8R` acceptance, parametric `[0.5/0°, 0.5/90°]s` layup & exact plate mass (`1.6e-5`), hosted CalculiX 2.21 solve (`0.17s`), 4 expanded ply layers (`Shell_part-1_Layer-1..4`), `PLY.S11` max `140.60` (`S22` `1.45`–`10.45`), `PLANE.ANGLE` `90.00°`, `TW.FAILURE_INDEX` max `0.1713` + `241` `NaN`s on non-strength shells, `MS.MODE ∈ [1,3]`, VTK.js scene publish (`574 pts, 1,128 tris`), `<DiscreteOrientations>` XML 2-zone mapping, Code_Aster layered-shell ZIP (`MODELISATION='DKT'`, `ELAS_ORTH`, `DEFI_COMPOSITE`, `AFFE_CARA_ELEM`, Gmsh 2.2 `mesh.msh`, honest `blocked_unavailable` manifest), multi-owner isolation, and full server restart durability |
| Playwright Chromium WebGL2 (`m10-composites.spec.mts`, `m08-analysis-solvers.spec.mts`, `m09-advanced-post.spec.mts`) | **PASS** | **3 passed, 0 failed**: full M10 browser workflow (shell `S8R` import, 3D fiber orientation glyphs, lamina & strength forms, `[0° / 90°]s` composite layup with `mass=0.000016000`, hosted CalculiX solve, 4 expanded ply layers, `PLY · S11` contour, `TW · FAILURE_INDEX` with `NaN` mask, `Layer-2` **Solo** ply isolation verified in VTK.js part visibility, and `<DiscreteOrientations>` XML 2-zone mapping + GUI-only inventory) + zero M08/M09 regressions |

## Visual Inspection Notes
Four live Chromium WebGL2 screenshots were captured and inspected (and verified again after fixing Prepare sidebar scroll containment, screen-space fiber glyph sizing, Prepare-tab stale-result clearing, and GUI-only badge wrapping):
1. `m10-01-shell-mesh-and-fiber-glyphs.png`: 3 shell meshes (`PLATE`, `INCLINED`, `CYLINDER`) with crisp screen-scaled green (1-axis) and amber (2-axis) orientation triads aligned along global X/Y on all 8 `PLATE` elements and the Prepare sidebar cleanly scrollable inside `100dvh`.
2. `m10-02-ply-stress-s11.png`: Hosted CalculiX expanded composite result displaying `PLY · S11` (`-2.42975 Pa` to `140.604 Pa`, mean `41.2015 Pa`, `597` expanded nodes, `1,128` rendered triangles) with uniform red 0° ply stress on the plate.
3. `m10-03-tsai-wu-ply-layer2-solo.png`: `TW: FAILURE INDEX` (`+0.02417` to `+0.1713`) with **Composite ply layers** isolating `L2 · 90°` (`Shell_part-1_Layer-2`) via **Solo** while non-strength cylinder and inclined plate display neutral `NaN` shading.
4. `m10-04-discrete-xml-zones.png`: Prepare mesh restored after `<DiscreteOrientations>` XML import (`Mapped 8 shell elems (mm/deg): SP#1: 4 elems, 2 plies, t=1.000 · SP#2: 4 elems, 2 plies, t=1.000`), clearly showing 4 right-half `PLATE` triads at `0°` and 4 left-half `PLATE` triads rotated `45°`, alongside the wrapped `implemented_web` / `deferred_gui_only` parity inventory.

## Remaining Open Gaps
- Automated desktop-oracle differential runs against native PrePoMax GUI / `Test_Result_Composite.py` / `Test_Material_Orientation.py`.
- GUI-only HDF5 / ANSYS ACP drape import and CATIA CPD CAD rosette projection (`deferred_gui_only`).
- Live Code_Aster `run_aster` composite shell execution and numerical qualification (`blocked_unavailable` / `unqualified_handoff_only`).
