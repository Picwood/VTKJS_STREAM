# M09 — Advanced Post-Processing

**Status:** `in_progress` (2026-12-01)
**Covers:** `M09-T01` (Derived fields, complex results, filters & coordinate transforms), `M09-T02` (All 7 derived history families, filters, CSV export & command journal replay), `M09-T03` (Multiple result sets, presentation/legend/color maps, section/exploded/transformed views, 3D annotations, animation player, PNG capture & WebGL context recovery).

## Architecture Overview

### 1. CaeResults & Portable Core Fixes
- **`CaeResults/FeResults.cs`**:
  - Fixed `Filter2` copy-paste defect where `Filter1` was applied twice instead of `Filter2`.
  - Added `LimitPlotBasedOnEnum.AllElements` support in `ResultFieldOutputLimit` with canonical `float.NaN` missing-value masks where no limit applies (`limits[i] == 0`).
  - Fixed `PrepareFieldsFromResultFieldOutput` for `ResultFieldOutputLimit` (dimensionless `"/"` unit instead of null-deref) and constant equations (`=42`), and updated `CheckResultFieldOutputEquation` / `ComputeFieldFromResultFieldOutputEquation` for valid 0-parameter equations.
- **`CaeGlobals/NCalc/MyNCalc.cs`**:
  - Initialized `MyNCalc.ExistingParameters` non-null by default for headless/portable execution; `ProjectAdvancedPostProcessing` serializes NCalc equation evaluation behind `NCalcGate` for web concurrency safety.

### 2. Versioned Persistence (`PrePoMax.Persistence` & `DurableProjectStore`)
- **`PostProcessingState.cs`**: Versioned JSON schema (`version = 1`) holding `ComplexViewSettings`, `DerivedFieldDefinition[]`, `DerivedHistoryDefinition[]`, `HistoryCommandRecord[]`, `ResultAnnotationDefinition[]`, `ResultTransformationDefinition[]`, `SectionPlaneSettings`, and `ResultViewSettings`.
- **PMA Archive Compatibility (`AnalysisArchive.cs` / `StaticProjectArchive.cs`)**:
  - Writes manifest **v12** with an embedded `postprocess.json` entry **only** when `PostProcessing is { IsDefault: false }`.
  - Default/plain projects continue to write **v11**, preserving 100% backward compatibility with v1–v11 archives.
- **Durable Workspace Storage (`DurableProjectStore.cs`)**:
  - Stores named result sets (`ResultSets` + `ActiveResultSetId`) in `project.json` referencing content-addressed FRD/DAT blobs (accounted in GC live-hash tracking, owner quota accounting, and startup integrity verification).
  - Atomically persists `<projectDir>/postprocess.json` across restarts.

### 3. Portable Application Services (`PrePoMax.Application`)
- **`ProjectAdvancedPostProcessing.cs`**:
  - **Hydration**: Attaches model `CoordinateSystems`, `NodeSets`, `ElementSets`, and `Surfaces` onto `FeResults.Mesh`, prepares steady-state dynamics complex results, and evaluates derived fields in topological order while keeping source FRD bytes immutable.
  - **Derived Fields (`M09-T01`)**: `equation` (NCalc + constant expressions), `limit` (`AllElements` / `Parts` / `ElementSets` with `RATIO` & `SAFETY_FACTOR` and `NaN` missing masks), `envelope` (`MAX` / `MIN` / `AVERAGE`), and `coordinate_system_transform` (Vector & Tensor preserving von Mises / trace invariants), plus `Filter1`/`Filter2` (`Median` / `Average` / `Smooth` on `AllNodes` / `SurfaceNodes`), lifecycle guards (refuse kind-change replace, case-insensitive rename collision + dependent rewrite, duplicate, remove derived components only, dependency-guarded delete), and CSV/TSV export preserving `NaN`.
  - **Complex Harmonic Results (`M09-T01`)**: Supports `Real`, `Imaginary`, `Magnitude`, `Phase`, `RealAtAngle` (`0–360°`), `Max`, `AngleAtMax`, `Min`, and `AngleAtMin`, hiding internal helper fields (`DISPR`, `DISPI`, `DISPMAG`, `DISPPHA`, etc.) from public catalogs.
  - **Derived Histories & Journal (`M09-T02`)**: All 7 PrePoMax families — `from_field` (with optional undeformed/deformed coordinates and complex phase sweep), `from_equation`, `from_integration` (`Volume` / `Surface` / `Line` × `Geometry` / `Field` / `FieldByGeometry`), `from_merged_histories` (linear time-axis interpolation + unit compatibility checks), `from_extracted_entry`, `xy` (custom X-axis label & unit preservation, refusing multi-entry X sources), and `from_table` — plus `Filter1`/`Filter2` (`Minimum` / `Maximum` / `Sum` / `Average` on `Row` / `Column` / `Rows` / `Columns`), CSV/TSV export, and atomic `ReplayHistoryJournal`.
  - **Views, Transforms & Annotations (`M09-T03`)**: Exact 4×4 Householder reflection (`Symmetry`), `LinearPattern`, and Rodrigues `CircularPattern` matrices; `ComputeExplodedView` (`AssemblyCenter` / `CenterPoint` / `Disassembly` with PrePoMax bounds & refusal checks); scale-independent `ResolveAnnotations` (Auto Min/Max + custom node callouts); and `ValidateViewSettings`.
- **`ProjectResults.cs` / `ProjectHistoryResults.cs` / `ProjectScene.cs`**: Wired `PostProcessingState?` and `SteadyStateDynamics` frames across listing, summarizing (with `MissingCount`, canonical `NaN` SHA-256 hashing, and finite sample selection), probing, history reading/export, and 3D scene streaming.

### 4. Web Host API (`PrePoMax.Web`)
All endpoints enforce session ownership, CSRF header checks, and revision/isolation invariants:
- `GET /api/workspace/results/postprocess`
- `GET|POST /api/workspace/results/sets`, `POST /api/workspace/results/sets/{id}/activate`, `POST /api/workspace/results/sets/{id}/rename`, `DELETE /api/workspace/results/sets/{id}`
- `POST /api/workspace/results/complex`
- `POST /api/workspace/results/derived-fields/{add,replace,rename,duplicate,remove-components,delete}`, `GET /api/workspace/results/field-export`
- `POST /api/workspace/results/derived-histories/{add,replace,rename,duplicate,delete}`
- `GET /api/workspace/results/history-journal`, `POST /api/workspace/results/history-journal/{replay,clear}`
- `GET|POST /api/workspace/results/annotations`, `DELETE /api/workspace/results/annotations/{id}`
- `POST /api/workspace/results/transformations`, `DELETE /api/workspace/results/transformations/{name}`
- `POST /api/workspace/results/view-settings`
- `POST /api/workspace/results/exploded-view`

Switching active result sets updates the post-processing view without mutating model revision or selection IDs; model edits and Undo/Redo clear stale active result selection as in M01–M08.

### 5. Browser VTK.js Renderer & UI (`prototypes/VtkJsStreaming/src/client`)
- **`vtkSceneView.ts`**: 5 color maps (`CoolToWarm`, `Rainbow`, `Viridis`, `Plasma`, `Grayscale`), display-only custom scalar range (never altering physical values), translucent undeformed wireframe ghost overlay, `capturePng({ transparent, magnification })` (1×–4× integer magnification + transparent alpha capture restoring background cleanly), and `webglcontextlost` / `webglcontextrestored` lifecycle recovery.
- **`advancedPostEditor.ts`**: 7 collapsible cards mounted in `#results-panel` (`#m09-result-sets-card`, `#m09-presentation-card`, `#m09-geometry-views-card`, `#m09-animation-card`, `#m09-derived-fields-card`, `#m09-derived-histories-card`, `#m09-annotations-card`), keeping all existing M06 DOM IDs intact.
- **`resultsHistory.ts`**: Custom `xAxisLabel` / `xAxisUnit` chart rendering for XY cross-plots and harmonic sweeps.
- **`workspace.html` / `workspace.css` / `workspace.ts`**: `#m09-advanced-post-root`, `#webgl-recovery-banner`, multi-result `sceneKey` tracking, dark-slate high-contrast `.annotation-callout` pills, and test diagnostics hooks.

## Verification Summary
- **`MeshIO.Characterization`**: **4,704 checks PASS** (`en-US` and `it_IT.UTF-8` comma-decimal locale), **4,632 checks PASS** under `PATH=/nonexistent` (CI-safe).
- **`CaeResults.Characterization`**: **358 checks PASS**.
- **Client Vitest (`npm test`)**: **37/37 files, 149/149 tests PASS** (`advancedPostEditor.test.ts` included).
- **Live HTTP + CalculiX (`scripts/test-m09-advanced-post.py`)**: **25/25 checks PASS** (2 real `/usr/bin/ccx` load cases with exact 3.000× ratio, cross-owner 404 isolation, complex harmonic FRD, derived fields + NaN CSV, all 7 derived history families + journal replay onto another load case, exploded view + refusal, scale-independent annotations under legend clamp, PMA v12 download, and full server restart durability).
- **Playwright Chromium WebGL2 (`m09-advanced-post.spec.mts`, `m05-m06.spec.mts`, `m08-analysis-solvers.spec.mts`)**: **PASS** (including 1× opaque & 2× RGBA PNG capture, live section cut + Symmetry transform + exploded view + Viridis custom range + 3D callouts, XY chart SVG, and live `WEBGL_lose_context` recovery).

## Remaining Open Items (Before `passed`)
- Desktop-oracle differential runs comparing web outputs directly against native PrePoMax Python test scripts (`Test_Result_Field_Outputs.py`, `Test_Result_History_Outputs.py`, `Test_Record_And_Run_History_Output.py`, `Test_Api_View_Results.py`, `Test_Api_View_Exploded.py`).
- Affine-fit history variant and section-cut solid interior cap mesh generation.
