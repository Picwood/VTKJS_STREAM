# M07 Geometry Operations & Supported Meshers — Verification Report (2026-11-30)

## Status
- **Milestones**: `M07` (`M07-T01`, `M07-T02`, `M07-T03`, `M07-T04`) -> **`in_progress`**
- **Reason not marked `passed`**: Desktop-oracle differential runs against native PrePoMax have not yet been executed on a desktop-capable host; Netgen, MMG, and QuadWild are unavailable in this environment (explicitly blocked, never fake-passed); and 2D shell element families / specialized OCC defeature/offset/periodic-face operations remain to be added.

## Runtime Tooling Recorded
- **Gmsh**: `4.14.0-git` (`/usr/bin/gmsh`)
- **OpenCASCADE**: `7.9.2`
- **CalculiX**: `/usr/bin/ccx`
- **Unavailable / Blocked Tools**: `Netgen` (`blocked_unavailable`), `MMG` (`blocked_unavailable`), `QuadWild` (`blocked_unavailable`)

## Verification Runs

| Suite | Scope | Result |
| --- | --- | --- |
| `dotnet build PrePoMax.Core.slnx -c Release --no-restore -m:1` | Portable core + `PrePoMax.Web` | **PASS** (0 warnings, 0 errors) |
| `MeshIO.Characterization` (`en-US` & `it-IT`) | Full core + `M07GeometryMeshingChecks.cs` (C3D8/C3D20/C3D15 MSH2, STEP/BREP/STL import, transforms, split, fuse, heal, delete, export, transfinite hex, `SweepFace` mixed C3D10+C3D15, capability blocking, cancellation) | **PASS** (4,444 checks) |
| Client Vitest (`npm test`) | All 34 unit test suites incl. `geometryMeshingEditor.test.ts` | **PASS** (34/34 files, 129/129 tests) |
| Client Production Build (`npm run build`) | `tsc -b && vite build` | **PASS** |
| `python3 scripts/test-m07-geometry-meshing.py` | Full HTTP + real `/usr/bin/ccx` M07-T01..T04 E2E (STEP/BREP/STL, capability blocking, HXT 2nd-order + box + CAD face refinement, SplitByPlane, BooleanFuse, Translate Copy, STEP/per-volume BREP/STL exports, 4-block `sweep_grid4.brep` C3D20, open STL refusal, `cube.stl` → CCX solve → FRD upload → restart durability) | **PASS** (22/22 checks, real `ccx` solved FRD 558,053 B, `max DISP = 6.7200e-04`) |
| Python M01–M06 Regressions | `test-web-workspace.py`, `test-m02-durable-workspaces.py`, `test-m03-m04-r1.py`, `test-m05-m06-r1.py` | **PASS** (all suites clean) |
| Playwright Chromium E2E (`npm run test:web`) | All web workspace browser specs incl. `m07-geometry-meshing.spec.mts` | **PASS** (15 passed, 1 optional staged-brake fixture skipped, 0 failed) |

## Visual Verification (Chromium WebGL2 Screenshots)
Captured and inspected in conversation scratch (`m07-shots/`):
1. `01-step-cad-face-highlight.png` — `L_bracket_r.step` imported via Gmsh with `Geometry` tree branch and filled-face CAD face highlight (`CAD_FACE_1`).
2. `02-geometry-metadata-capabilities.png` — Floating **Geometry & Capabilities** card showing exact volume/area/centroid/topology/SHA-256, export buttons, green `Available` badge for `Gmsh 4.14.0-git (OCC 7.9.2)`, and red `Unavailable (blocked)` badges for Netgen, MMG, and QuadWild.
3. `03-remeshed-cad-face-refinement.png` — HXT 2nd-order `C3D10` remesh visibly refined along `CAD_FACE_1` (`1,161 nodes · 513 elements`).
4. `04-cad-split-two-volumes.png` — Conformal `SplitByPlane` dividing the bracket into `2 volumes / 14 faces` with explicit stale face-sizing invalidation notice.
5. `05-structured-hex-c3d20.png` — Conformal 4-block structured `C3D20` hexahedral grid (`32 elements`, `4 volumes`, `20 faces`) on `sweep_grid4.brep`.
