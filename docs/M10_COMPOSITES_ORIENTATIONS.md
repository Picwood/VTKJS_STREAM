# M10 — Composites and Material Orientation Workflows

**Status:** `in_progress` (2026-12-02)
**Parity cases:** `M10-T01`, `M10-T02`, `M10-T03`, `M10-T04`

## Overview

M10 brings PrePoMax's orthotropic composite laminate, material orientation, expanded ply result post-processing, discrete-orientations XML zoning, and layered-shell Code_Aster handoff capabilities into the portable .NET core, web host API, and browser VTK.js workspace without breaking any M01–M09 solid workflows or legacy PMA archives.

## Architecture & Implemented Scope

### 1. Core Domain Port (`CaeMesh`, `CaeModel`, `CaeResults`)
- **2D shell mesh elements & topology (`CaeMesh`)**: Ported `FeElement2D`, `LinearTriangleElement` (`S3`), `ParabolicTriangleElement` (`S6`), `LinearQuadrilateralElement` (`S4`/`S4R`), `ParabolicQuadrilateralElement` (`S8`/`S8R`), shell element type enums, and face area / normal / Jacobian computation.
- **Orthotropic lamina, composite strength & layup sections (`CaeModel`)**:
  - `ElasticLamina`: 2D orthotropic lamina constants (`E1, E2, nu12, G12, G13, G23`), derived transverse Poisson's ratio `nu23 = E2 / (2 * G23) - 1`, and Cholesky positive-definiteness compliance checks.
  - `CompositeStrength`: `Xt, Xc, Yt, Yc, S12, S23, F12 ∈ (-1, 1)` allowables validated via `CheckEquations()`.
  - `ShellSection` & `CompositeShellSection`: ordered `[thickness, material, angle]` `CompositeLayer` stack supporting `=Param` equations, `Symmetric` mirroring, shell `Offset`, CalculiX `S8R`/`S6` composite shell element enforcement (`GetCompositeShellElementTypeError`), and CalculiX `*SHELL SECTION, COMPOSITE` + `*ORIENTATION` + `*DISTRIBUTION` deck export via `CalculixFileWriter`.
  - `MaterialOrientation`: coordinate system (`Global` or local CS), reference axis (`X`/`Y`/`Z`), equation-driven rotation angle, `SymbolDensity` (`0..100%`), last-active-wins overlap precedence, active/inactive toggles, and full CalculiX export.
  - `EquationParameter` & `FeModel.Parameters`: model-level parameters with `NCalc` evaluation serialized under `StaticModelMetadata.EquationLock` for thread-safe concurrent web requests.
  - `DiscreteOrientationsXmlReader`: parses `<DiscreteOrientations>` XML (`<GlobalRosette>`, `<Units>`, `<StackingPoint>/<Position>/<Stacking>/<Layer>`).
- **Composite result fields & ply layer grouping (`CaeResults`)**:
  - `ResultFieldOutputMaterialAxes` (`PLY`: transforms stress/strain tensors into local ply `1-2-3` material axes).
  - `ResultFieldOutputShellPlaneStress` (`PLANE`: in-plane shell principal stresses `S1`, `S2`, `TAU_MAX`, and exact principal direction `ANGLE` in `"°"`, preserving `0°`, `90°`, and `NaN` on degenerate/solid elements).
  - `ResultFieldOutputCompositeFailure` (`MaxStress`, `TsaiHill`, `TsaiWu`, `Hashin` -> `FAILURE_INDEX`, `RESERVE_FACTOR`, `MODE`, returning `NaN` on elements lacking `CompositeStrength` or local ply directions).

### 2. Backward-Compatible Persistence (`PrePoMax.Persistence`)
- `StaticModelMetadata.cs`: added schema **v37** (inline) and **v38** (external binary `PMAMESH1` with tags 7–10 for 2D shell elements). Legacy solid projects remain on **v1–v36** byte-for-byte; v37/v38 is triggered only when M10 features (`Parameters`, `MaterialOrientations`, `FeElement2D`, `ElasticLamina`, `CompositeStrength`, `ShellSection`, `CompositeShellSection`) are present.
- `PostProcessingState.cs`: extended `DerivedFieldDefinition` with optional `Criterion` (`MaxStress`, `TsaiHill`, `TsaiWu`, `Hashin`) for durable persistence across server restarts and PMA v12 exports.

### 3. Portable Application Services (`PrePoMax.Application`)
- **`InpMeshImport.cs` & `ProjectMeshImport.cs`**: supports `S3`, `S6`, `S4`, `S4R`, `S8`, `S8R` shell imports, disconnected shell flood-fill into distinct `MeshPart`s, automatic default `ShellSection` creation, and standalone FRD 2D shell inspection (`ProjectExternalResults.cs`).
- **`ProjectResults.cs`**: permits CalculiX expanded 3D shell/composite FRD result meshes when the model mesh contains `FeElement2D`, while keeping strict 1-to-1 validation for solid models.
- **`ProjectSections.cs` & `ProjectMaterials.cs`**: composite/shell-aware coverage (`Coverage.CanSolve`), `S8R`/`S6` checks, and rename/delete guards across composite layer material references.
- **`ProjectComposites.cs`**:
  - Orthotropic `ElasticLamina` & `CompositeStrength` CRUD.
  - `Parameters` CRUD and invariant-culture batch regeneration (`.pmp` multiline format and inline `"T=0.3; A=-45"` overrides).
  - Shell part formulation switching (`S8R` ↔ `S8`, `S6` ↔ `S3`, etc.) and exact multi-material sandwich mass computation with explicit missing-density warnings.
  - `ShellSection` & `CompositeShellSection` CRUD, active toggle, and validation.
  - `MaterialOrientation` lifecycle (add/replace/rename/duplicate/active/delete) and 3D orientation triad computation (`ComputeOrientationGlyphs`) honoring overlap precedence and `SymbolDensity`.
  - `ImportDiscreteOrientationsXmlCopy`: XXE-safe (`<!DOCTYPE`/`<!ENTITY` refused) `<DiscreteOrientations>` XML nearest-stacking-point zoning + `GlobalRosette`/`MaterialRefDir` material orientation mapping.
  - Explicit `GuiOnlyInventory` classifying desktop composite commands into `implemented_web` vs `deferred_gui_only`.
- **`ProjectAdvancedPostProcessing.cs`**:
  - `AttachShellResultData` & `ReadCompositeLayers`: hydrates CalculiX expanded shell/composite FRD element sets (`Section_LAYER-1..N`) and groups ply result parts (`Part_Layer-1..N`) with ply thickness, angle, and material metadata.
  - Evaluates `material_axes`, `shell_plane_stress`, and `composite_failure` derived fields with source `Test_Result_Composite.py` refusals and per-component unit headers in CSV export (`"°"` for `ANGLE`).
- **`ProjectSolverAdapters.cs` (`M10-T04`)**:
  - Generates a layered-shell Code_Aster handoff ZIP (`analysis.comm`, Gmsh MSH 2.2 `mesh.msh`, `model.inp`, `manifest.json`) emitting `MODELISATION='DKT'`, `ELAS_ORTH`, `DEFI_COMPOSITE`, `AFFE_CARA_ELEM(COQUE=..., VECTEUR=..., COQUE_NCOU=...)`, `MECA_STATIQUE`, and shell/BC mesh groups, while honestly reporting `blocked_unavailable` / `unqualified_handoff_only` when `run_aster` is not installed.

### 4. Web Host API & Browser Workspace (`PrePoMax.Web`, `VtkJsStreaming`)
- **HTTP Endpoints (`Program.cs`, `Workspace.cs`)**:
  - `GET /api/workspace/composites`
  - `GET /api/workspace/composites/orientation-glyphs`
  - `GET /api/workspace/results/composite-layers`
  - `POST /api/workspace/composites/{lamina,strength,strength/delete,parameter/add,parameter/replace,parameter/delete,parameters/regenerate,element-type,shell-section/add,shell-section/replace,composite-section/add,composite-section/replace,section/active,section/delete,orientation/add,orientation/replace,orientation/rename,orientation/duplicate,orientation/active,orientation/delete,discrete-orientations-xml}`
  - `GET /api/workspace/download/code-aster` (upgraded for composite shells while keeping solid linear-static handoff intact).
- **Browser UI (`compositeEditor.ts`, `advancedPostEditor.ts`, `workspace.ts`, `workspace.css`)**:
  - Prepare sidebar **Composites & material orientations** collapsible module with orthotropic lamina & strength forms, interactive layup builder (`=Param` equations, Symmetric mirroring, live sandwich mass & `S8R`/`S8` switcher), material orientation editor, 3D screen-scaled fiber/transverse orientation arrow glyphs (green 1-axis, amber 2-axis), parameter regeneration, `<DiscreteOrientations>` XML importer, Code_Aster composite handoff download, and GUI-only parity inventory.
  - Results sidebar **Composite ply layers** card with per-ply visibility toggles, **Solo** ply isolation, and **Show all plies**, plus `material_axes`, `shell_plane_stress`, and `composite_failure` (`MaxStress`/`TsaiHill`/`TsaiWu`/`Hashin`) in the Derived Field Outputs editor.

## Verification Summary
See [docs/evidence/M10-composites-2026-12-02/REPORT.md](evidence/M10-composites-2026-12-02/REPORT.md) and [summary.json](evidence/M10-composites-2026-12-02/summary.json).

## Honest Remaining Open Gaps (Why Status Is `in_progress`)
1. **Desktop-oracle differential runs** comparing identical saved artifacts and independently solved inputs directly against upstream PrePoMax GUI / `Test_Result_Composite.py` / `Test_Material_Orientation.py` runners are not yet automated on this Linux host.
2. **GUI-only HDF5 / ANSYS ACP drape import and CATIA CPD CAD rosette projection** remain `deferred_gui_only` pending a read-only desktop extractor and CAD-surface drape fixture.
3. **Code_Aster layered-shell execution (`M10-T04`)** remains `blocked_unavailable` / `unqualified_handoff_only` until `run_aster` is installed and numerically qualified against both desktop Code_Aster and analytic / CalculiX laminate bounds.
