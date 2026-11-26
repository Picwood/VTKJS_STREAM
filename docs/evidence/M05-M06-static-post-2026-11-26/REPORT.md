# M05 & M06 Qualification Evidence (2026-11-26)

## Scope
Qualified the browser workspace implementation for:
- **M05**: Material density & plasticity, mechanical loads (concentrated force, surface traction total force, reference-point force, uniform pressure, gravity, centrifugal), support/load active toggles, reference points, constraints (`Tie`, `RigidBody`, `SurfaceSpring`), contacts (`SurfaceInteraction`, `ContactPair`), static field outputs, and static history outputs, plus PrePoMax-inspired 2-pane floating-card UI.
- **M06**: External-solver handoff manifest & portable ZIP bundle (`analysis-r{rev}.inp` + `handoff-manifest.json` + `README.txt`), real external `/usr/bin/ccx` analytic cube solve (`E=1000, nu=0, F_x=1` → `U1=0.001`, transverse `0` within `rel=1e-5, abs=1e-10`), FRD + companion DAT attachment, atomic corrupt-DAT rejection, standalone FRD opening, scale-independent field summary & node probe (`x + scale * U`), DAT history catalog/SVG plot/aligned table/CSV+TSV export, and cross-restart durable recovery (with M02 auth).

## Verification Results

| Suite | Command | Outcome |
| --- | --- | --- |
| Portable .NET MeshIO & M05/M06 characterization (`en-US` & `it-IT`) | `./portable/tests/MeshIO.Characterization/bin/Release/net10.0/MeshIO.Characterization` | **PASS** — 4,308 checks |
| Portable .NET CaeResults characterization | `./portable/tests/CaeResults.Characterization/bin/Release/net10.0/CaeResults.Characterization` | **PASS** — 358 checks |
| Portable .NET CaeJob characterization | `./portable/tests/CaeJob.Characterization/bin/Release/net10.0/CaeJob.Characterization` | **PASS** — 29 checks |
| Client unit tests (`vitest`) | `npm test` (`prototypes/VtkJsStreaming/src/client`) | **PASS** — 31 files / 116 tests |
| Client TypeScript & Vite production build | `npm run build` | **PASS** — 0 errors |
| M05 + M06 + Real `/usr/bin/ccx` R1 HTTP suite | `python3 scripts/test-m05-m06-r1.py` | **PASS** — analytic `U1=0.001`, full M05 export, standalone FRD, restart recovery |
| Web workspace regression suite | `python3 scripts/test-web-workspace.py` | **PASS** |
| M02 durable workspaces regression suite | `python3 scripts/test-m02-durable-workspaces.py` | **PASS** |
| Playwright browser workflows | `npm run test:web` | **PASS** — 13/13 active workflows passed (1 large brake PMA test skipped) |

## Explicit Open Gaps
- Desktop Prepomac Python API reference-oracle runs for `M05-T01`, `M05-T03`, `M05-T04`, and `M06-T01`–`T04` were not run on this Linux-only environment; cases remain `in_progress` in `docs/parity/plan.json` until desktop oracle comparisons and equation/keyword authoring (`M05-T04`) are completed.
