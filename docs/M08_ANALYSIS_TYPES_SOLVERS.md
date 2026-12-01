# M08 — Broader Definitions, Analysis Types, Solver Adapters & Controlled Hosted Execution

**Status:** `in_progress` (2026-11-30) — Core persistence (schema v35/v36 backward-compatible with v1–v34), portable application services, web host endpoints, controlled hosted CalculiX 2.21 execution, bounded Code_Aster linear-static handoff export, and browser floating editors are implemented and verified with real `/usr/bin/ccx` solves across five new analysis families. Desktop-oracle differential runs, live Code_Aster execution (unavailable on this host), shell/membrane/mass sections, symbolic equation readback, and dynamic/harmonic step families remain open before `M08` can move to `passed`.

## Implemented Scope

### M08-T01 — Thermal & Temperature-Dependent Materials, Physical Constants, Initial Conditions
- **Persistence (`StaticModelMetadata.cs`)**:
  - Preserves existing static-only models at schema v27–v34 with byte-identical JSON omission of M08 fields.
  - Emits schema **v35 (inline) / v36 (external-mesh archive)** strictly when M08 definitions exist, and refuses downgrades to `< v35`.
  - Round-trips `InitialTemperature` (`model.InitialConditions`), `DefinedTemperature` (`step.DefinedFields`), `ModelProperties` (`AbsoluteZero`, `StefanBoltzmann`, `NewtonGravity`), and all six material property tables (`Elastic`, `Density`, `Plastic`, `ThermalExpansion` + `ZeroTemperature`, `ThermalConductivity`, `SpecificHeat`) with temperature-dependent ordering.
- **Application (`ProjectMaterialProperties.cs`)**:
  - `ListAll`, `SavePropertiesCopy` (monotonic temperature & plasticity validation), `ReadModelProperties`, `SaveModelPropertiesCopy`.

### M08-T02 — Non-Static Analysis Steps, Thermal BCs & Thermal Loads
- **Analysis Steps (`ProjectAnalysisDefinitions.cs`)**:
  - Supports `StaticStep`, `FrequencyStep`, `BuckleStep`, `HeatTransferStep` (steady-state & transient with `Deltmx`), `UncoupledTempDispStep`, and `CoupledTempDispStep`.
  - Supports `InitialTemperature`, `DefinedTemperature` (by value), `TemperatureBC`, `CFlux`, `DFlux`, `BodyFlux`, `FilmHeatTransfer`, and `RadiationHeatTransfer`.
  - Enforces step-type compatibility strictly via `IsBoundaryConditionSupported`, `IsLoadTypeSupported`, and `IsDefinedFieldSupported` (e.g. refusing `TemperatureBC` / `FilmHeatTransfer` on `StaticStep`, `CLoad` / `DLoad` on `FrequencyStep`, and `FixedBC` / `DefinedTemperature` on `HeatTransferStep`).
- **Results Reading (`ProjectResults.cs`)**:
  - Extended `Fields(FeResults)` from `StepTypeEnum.Static` only to `Static | Frequency | Buckling`, unlocking 3D contour, eigenmode deformation, summary, and node-probe inspection across thermal, modal, and buckling solves.

### M08-T03 — Solver Capabilities & Bounded Code_Aster Handoff
- **Solver Adapter (`ProjectSolverAdapters.cs`)**:
  - `ProbeCapabilities` probes server-configured CalculiX (`ccx -v` -> `2.21`, `status: "available"`, `canExecuteHosted: true`) and Code_Aster (`run_aster`/`as_run` absent -> `status: "blocked_unavailable"`, `canExecuteHosted: false`).
  - `BuildCodeAsterHandoffZip` (`GET /api/workspace/download/code-aster`) generates an explicitly unqualified linear-elastic 3D solid handoff ZIP (`analysis.comm`, `model.inp`, `manifest.json`, `README.txt`) and refuses thermal, modal, nonlinear, or contact models outside the supported subset.
  - Preserves R1 external CalculiX handoff (`Export CalculiX input` and `Download handoff bundle (.zip)`) unchanged.

### M08-T04 — Controlled Hosted CalculiX Job Execution (Post-R1)
- **Hosted Job Runner (`AnalysisJobManager.cs`, `DurableProjectStore.ProjectJobsDirectory`)**:
  - Endpoints: `GET /api/workspace/solvers`, `GET /api/workspace/jobs`, `POST /api/workspace/jobs`, `GET /api/workspace/jobs/{jobId}`, `POST /api/workspace/jobs/{jobId}/cancel`, `POST /api/workspace/jobs/{jobId}/open-results`.
  - **Strict server-controlled solver resolution**: refuses client-supplied executable paths (`solverPath`) or unavailable solver IDs (`code_aster`, arbitrary paths) with HTTP 400; resolves `/usr/bin/ccx` strictly from server configuration.
  - **Isolation & bounds**: per-project durable `<projectDir>/jobs/` storage (survives server restarts, cleanly deleted with project deletion), cross-owner HTTP 404 isolation, bounded `OMP_NUM_THREADS` (1..4), bounded timeout (5..300s), concurrency semaphore, path-neutral diagnostic log tailing, and process-tree kill on cancel or host shutdown.
  - **No false publication**: failed, timed-out, cancelled, or zero-exit-missing-FRD runs cannot publish results or mutate the source revision. Only jobs whose `analysis.frd` passes strict mesh/field validation expose `open-results`.
- **Browser Workspace (`analysisTypesEditor.ts`, `treeActions.ts`, `symbols.ts`, `workspace.ts`)**:
  - Floating cards with PrePoMax vector symbols for Thermal & Temperature-Dependent Materials, Physical Constants, Analysis Step creation/editing, Initial/Defined Temperatures, Temperature BCs, Thermal Loads, and the **Hosted Analysis** runner (with `Run CalculiX analysis` button, solver availability badges, live log polling, cancel, `Open Results in 3D`, and `Analyses` tree branch population).

## Verification Summary
- `dotnet build PrePoMax.Core.slnx -c Release --no-restore -m:1`: 0 warnings, 0 errors.
- `MeshIO.Characterization` (`en-US` and `it-IT`, including `M08AnalysisTypesChecks.cs`): **4,512 checks PASS**, including real `/usr/bin/ccx` numerical fixtures:
  - Steady-state 1D heat conduction (`T(x=2) = 50.00 °C` exact)
  - Convective film heat transfer (`Bi = 2.0`, tip `T(x=4) = 46.667 °C` exact)
  - Thermal expansion (`StaticStep + InitialTemperature + DefinedTemperature + ThermalExpansion`, `U1 = α·ΔT·L = 0.0048` exact)
  - Coupled temperature-displacement (`NDTEMP` + `DISP`)
  - Cantilever Frequency modal analysis (4 ascending positive eigenmodes)
  - Compressed column linear buckling (`BuckleStep`, positive buckling factor)
- Client Vitest (`35/35` files, `134/134` tests) & `tsc -b && vite build`: PASS.
- `python3 scripts/test-m08-analysis-solvers.py`: **25/25 PASS** (two authenticated owners, cross-owner 404 isolation, arbitrary solver path refusal, live hosted thermal & modal solves, invalid-model failure without revision mutation, Code_Aster handoff ZIP & refusal, and full server restart durability).
- M01–M07 Python regression suites: all PASS.
- Playwright Chromium E2E (`npm run test:web`, including `m08-analysis-solvers.spec.mts`): **16 passed, 1 skipped (optional brake fixture), 0 failed**; 4 WebGL2 screenshots visually verified.

## Open Gaps Before `passed`
- Formal desktop-oracle differential runs against native PrePoMax Python test scripts (`Test_Model_Steps.py`, `Test_Model_BCs.py`, `Test_Model_Loads.py`, `Test_Analysis.py`, `Test_Job_Correctness.py`).
- Live Code_Aster execution and differential numerical qualification (blocked until a host with Code_Aster installed is available).
- Remaining model definitions: shell/membrane/mass sections, mapped/analytical distributions, symbolic equation readback, custom step controls, and modal-dynamic / steady-state-dynamic / transient-dynamic step families.
