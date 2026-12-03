# Prepomac browser implementation roadmap

Version 1 — 2026-11-06; updated 2026-11-16. This is the implementation order and acceptance contract
for the [Prepomac functional parity target](PREPOMAC_WEB_PARITY.md). The current
working tree at the repository root, including its custom additions, is the
reference. The [local web pilot](ONLINE_PRE_POST.md) is an existing subset, not
evidence that a parity milestone below is complete.

The [test catalogue](PREPOMAC_PARITY_TESTS.md) defines **53 acceptance
cases**. Its source of truth is [the machine-readable plan](parity/plan.json),
which maps **74 desktop API scripts / 77 declared runs**, **3 offline checks**
and **19 custom verification scripts** to cases, with additional portable and
renderer references. These counts are inventory results, not tests passed.
No reference application, solver or GPU suite was run to create this roadmap.

Execution update (2026-11-06): M00 now has an
[executable harness](PARITY_HARNESS.md) and
[recorded baseline/comparison evidence](evidence/M00-2026-11-06/REPORT.md).
Use the generated catalogue and evidence summary for current outcomes; the
initial planning counts above are not runtime pass claims.

## Delivery order

| Milestone | Deliverable | Prerequisites | Acceptance cases |
| --- | --- | --- | --- |
| M00 | Freeze the reference and build the comparison harness | None | M00-T01–T02 |
| M01 | Shared operations, command identity and lossless project contracts | M00 | M01-T01–T03 |
| M02 | Durable owned workspaces and managed artifacts | M01 | M02-T01–T03 |
| M03 | Model tree, viewport selection and navigation | M01 | M03-T01–T03 |
| M04 | Mesh import/append, region lifecycle and mesh maintenance | M03 | M04-T01–T04 |
| M05 | Complete static-solid authoring | M04 | M05-T01–T04 |
| M06 | External-solver handoff and core post-processing | M05; M02 for release | M06-T01–T04 |
| M07 | Geometry operations and supported meshers | M04 | M07-T01–T04 |
| M08 | Broader definitions, analysis types and solver adapters | M02, M05, M06 | M08-T01–T04 |
| M09 | Advanced fields, histories and presentation | M06 | M09-T01–T03 |
| M10 | Composite modeler and composite results | M08, M09; M07 for CAD mapping | M10-T01–T04 |
| M11 | SRSuntour, pressure springs and custom result tools | M04, M05, M06; M07 for sweep/chamfer qualification | M11-T01–T06 |
| M12 | Fatigue setup, packages and numerical behavior | M09 | M12-T01–T03 |
| M13 | Complete Python/API, journals and automation | Starts at M01; full cases require the domain milestones they exercise | M13-T01–T03 |
| M14 | Whole-project parity, performance and production qualification | M02, M07–M13 | M14-T01–T03 |

Numbers give a default implementation sequence; the dependency graph determines
what can proceed independently. For example, geometry and advanced result work
can proceed after their own prerequisites without waiting for one another.
M13's command/replay foundations start early; final API parity cannot pass while
the model/result/custom operations it exposes are still missing. Case-specific
dependencies in the registry also apply when completing a milestone.

```mermaid
flowchart TD
  M00["M00 Reference and harness"] --> M01["M01 Shared operations and projects"]
  M01 --> M02["M02 Durable ownership"]
  M01 --> M03["M03 Tree and selection"]
  M03 --> M04["M04 Mesh and regions"]
  M04 --> M05["M05 Static authoring"]
  M05 --> M06["M06 External solve and core results"]
  M02 --> R1["R1 Hosted pre/post release"]
  M06 --> R1
  M04 --> M07["M07 Geometry and meshing"]
  M05 --> M08["M08 Broader model and solvers"]
  M02 --> M08
  M06 --> M08
  M06 --> M09["M09 Advanced results"]
  M08 --> M10["M10 Composites"]
  M09 --> M10
  M04 --> M11["M11 Custom tools"]
  M05 --> M11
  M06 --> M11
  M09 --> M12["M12 Fatigue"]
  M01 --> M13["M13 API and journals throughout"]
  M07 --> M14["M14 Qualified Prepomac parity"]
  M10 --> M14
  M11 --> M14
  M12 --> M14
  M13 --> M14
  R1 --> M14
```

The graph is a readable summary; the registry is authoritative for all direct
and case-specific dependencies.

## Releases and boundaries

**R0 — existing local pilot:** bounded PMA/mesh import, limited authoring,
snapshot undo/redo, input download, FRD attachment and scalar/deformation display.
Retain its existing HTTP/Chromium tests as regressions. Temporary workspaces and
loopback hosting are not an online release.

**R1 — hosted static-solid pre/post:** complete M00–M06. Users can own durable
projects, import/append meshes, select and maintain regions, author the agreed
static-solid definitions, export solver input, solve externally, upload results,
inspect fields/raw histories, save, restart and resume. Constraint/contact and
remaining subtype coverage must be stated explicitly; no full-script pass may
be claimed from running just its supported subset.

**R2 — engineering breadth:** M07–M09 add geometry/meshing, broader material and
analysis definitions, advanced result operations and later controlled solver
execution. Native meshing needs a managed job boundary even though R1 solving
remains external. Preserve external handoff as a supported workflow.

**R3 — qualified Prepomac parity:** M10–M14 complete composites, custom tools,
fatigue, automation and whole-project qualification. Missing reference fixtures,
unavailable tools/hardware and known desktop failures remain visible gaps.
Do not label the whole application equivalent while required cases are open.

No calendar dates or duration estimates are assigned yet. M00 establishes the
actual source delta, reference failures and environment requirements needed to
estimate work. Move order only for a documented dependency or representative
project need, and update the registry and affected acceptance gates together.

## Milestone work packages

### M00 — Reference baseline and comparison harness

**Reference update 2026-11-09:** M00 is reopened for three new desktop verifiers
(virtual friction, automatic pressure weighting and native dialog resizing).
The completed November 6 capture/outcomes remain historical evidence. Current
sources/runtime have a new immutable capture; those three verifier runs remain pending.
The November 16 inventory also adds four assembly/bearing/preload validators and
reopens outcomes for changed custom-feature and fatigue validators. Their old
dated outcomes remain historical evidence; current reference qualification is pending.

1. Capture the current root working tree: revision, dirty/untracked file list,
   content hashes, build inputs, binaries, fixtures and tool versions. Include
   local composite/custom features; the Linux trial snapshot is not the oracle.
2. Collect tests through Prepomac's existing `Run_Tests.py` header parser. Keep
   all declared invocations, expected exits/reports and generated-result
   prerequisites. Capture a baseline run; classify existing failures separately.
3. Establish read-only semantic exporters for document/model/mesh/results and
   two drivers: Prepomac and web/application. Start with one property, one sparse
   selection and one fixed FRD field. Preserve original assertions and tolerances.
4. Check in redistributable small fixtures and manifests. Generate private/model
   copies only with consent; large user models supplement small deterministic
   fixtures rather than making the suite depend on a private path.

**Gate:** M00-T01–T02; deliberately corrupted comparison outputs must fail.
Source/test hashes alone do not complete the full production baseline.

### M01 — Shared operations, command identity and project contracts

**Execution:** the [first material-command slice](M01_MATERIAL_COMMANDS.md) is
implemented and [qualified against Prepomac](evidence/M01-material-2026-11-06/REPORT.md).
The [material identity/rename slice](evidence/M01-identity-2026-11-09/REPORT.md)
adds PMA identity persistence and records a desktop section-reference defect.
The [material lifecycle slice](evidence/M01-lifecycle-2026-11-09/REPORT.md) adds
typed creation, solid-section assignment and unused removal with exact bounded
reference comparisons.
The [section slice](M01_SECTION_COMMANDS.md) adds persistent section IDs (PMA v8) and typed
create/rename/activate/remove commands, [compared with Prepomac](evidence/M01-sections-2026-11-11/REPORT.md)
for create/rename/remove; activation is a reported web-only deviation.
The [node-set slice](M01_NODESET_COMMANDS.md) adds persistent node-set IDs (PMA v9),
typed create/update/unused-remove commands and preserved dependencies, with an
[explicit desktop rename-reference discrepancy](evidence/M01-nodesets-2026-11-16/REPORT.md).
The [element-set slice](M01_ELEMENTSET_COMMANDS.md) adds persistent element-set IDs
(PMA v10), typed membership/rename/unused removal, preserved surface/section
references, and [recorded source differences](evidence/M01-elementsets-2026-11-16/REPORT.md).
The [surface slice](M01_SURFACE_COMMANDS.md) adds persistent surface IDs (PMA v11),
shared face membership/rename/unused-remove commands and browser undo/redo.
[Eight checkpoints match Prepomac exactly](evidence/M01-surfaces-2026-11-17/REPORT.md),
including a dependent traction through rename and membership updates.
M01-T01/T03 remain in progress; M01-T02 and the remaining contracts below are open.

1. Map root Prepomac sources against the trial's selected source lists. Extract
   or link UI-independent domain operations incrementally; put UI/native tool
   concerns behind host interfaces. Preserve current desktop builds/tests.
2. Give mutation requests an operation ID, expected revision and typed command.
   Apply validation, reference changes and publication through a common operation
   path. Keep stable object identity independent of display names.
3. Define a versioned project representation that preserves each supported
   definition and its referenced artifacts. Implement atomic save/reopen,
   upgrade and explicit capability refusal before broader editors are enabled.
4. Qualify PMX interoperability/protection/older command layouts separately from
   PMA semantics. Put legacy conversion behind a bounded conversion boundary;
   importing a project must not execute arbitrary serialized/script content.
5. Establish command history and script-failure semantics now. Snapshot undo is
   a temporary storage mechanism, not a substitute for regeneration/journals.

**Gate:** M01-T01–T03. An unrelated edit must preserve advanced/custom content
or fail before publication. No silent dropping of unknown definitions.

### M02 — Durable ownership and managed artifacts

**Execution (2026-11-26):** M02 (`M02-T01`, `M02-T02`, `M02-T03`) is implemented and
[qualified](evidence/M02-durable-workspaces-2026-11-26/REPORT.md). See
[M02 durable workspaces](M02_DURABLE_WORKSPACES.md) for the storage layout, owner/session
authentication, multi-project API, managed artifacts, crash recovery, safe garbage
collection and configurable quotas. Public HTTPS termination remains a deployment gate
for R1 external access.

1. Replace temporary cookie-only storage with authenticated project ownership,
   durable revisions, artifact metadata and explicit retention/deletion rules.
2. Store geometry, distributions, material libraries, FRD/DAT and tool inputs by
   managed artifact identity/hash. Remove dependence on desktop absolute paths.
3. Make publication atomic and retries/reconnects explicit. Recover the last
   committed revision after restart/interruption, including result association.
4. Enforce ownership on every API/download/resource/job; preserve renderer
   isolation. Add admission, upload/expansion, process/memory/disk and cancellation
   boundaries before exposing native tool execution or online hosting.

**Gate:** M02-T01–T03: two owners, stale tabs, restart, interrupted publication,
cross-owner access, oversize/expanded inputs, capacity exhaustion and cleanup.
These online cases supplement Prepomac tests; they have no desktop equivalent.

### M03 — Tree, selection and navigation

**Execution (2026-11-26):** M03 (`M03-T01`, `M03-T02`, `M03-T03`) is implemented and verified across `.NET`, Vitest, HTTP, and Playwright WebGL2 suites ([M03/M04 guide](M03_M04_TREE_SELECTION_MESH.md), [evidence](evidence/M03-M04-tree-selection-mesh-2026-11-26/REPORT.md)): full Model Tree actions, part visibility eye toggles and active-state persistence (`GetActiveInputText`), inspectable read-only definitions, preserved expansion/selection across edits/reloads, **filled-face surface & element selection rendering** with polygon-offset depth layering and suppressed coplanar diagonals, all 7 camera views, Ortho/Persp toggle, Box Zoom, Standard/PrePoMax mouse-chord navigation with leak-free pointer capture cleanup, and viewport right-click context menu. Desktop-oracle differential runs remain open.

1. Preserve the required Model hierarchy and stable object keys. Connect real
   object actions, selected-object editors, visibility/activation and inspectable
   unsupported definitions. Add Geometry/Results contexts as their services land.
2. Connect browser picking/rectangles/angle selection to server-validated source
   IDs. Implement the same node/element/face/edge/part selection algebra and
   selection history as Prepomac; saved membership must not be sampled previews.
3. Preserve tree expansion/selection across updates and test actual browser
   pointer capture, release outside the viewport, supported navigation modes,
   camera/projection and context-menu behavior.

**Gate:** M03-T01–T03. Equal labels in different steps and large/sparse IDs must
not select the wrong object. Test IDs and camera behavior, not screenshots alone.

### M04 — Mesh integration, region lifecycle and maintenance

User priority (2026-11-17): robust CalculiX/Abaqus INP import with explicit skipping
of unsupported features. [Tolerant flat-deck mesh extraction](WEB_INP_IMPORT.md)
is implemented. A single untransformed part instance and larger bounded INP files are now
supported. Full analysis reconstruction, multiple/transformed instance remapping
and include bundles remain open. [Material/solid-section import](M04_INP_MATERIALS_SECTIONS.md)
now retains isotropic elastic/density tables, temperature flags and assignments,
with two formatting fixtures and exported definition blocks compared exactly with
Prepomac. The [first static-step import slice](M04_INP_STATIC_STEPS.md) now preserves supported
settings, initial/in-step displacement conditions and translational forces. Two
desktop fixtures and their mechanical exports match; an externally solved linear
cube has equal displacement fingerprints and the expected analytic maximum.
[Bounded multi-step static histories](M04_INP_STATIC_HISTORIES.md) now carry
supports/forces and apply supported OP resets. Qualification compares effective
conditions with desktop editing and solves every step externally; raw desktop
INP-reader inheritance differences are recorded explicitly. [Tabular amplitude import](M04_INP_AMPLITUDES.md) now retains curves, support/force
links, step-time endpoint holds and total-time continuation. Qualification compares
every emitted U1 frame in three-step source/desktop/browser external solves.
Distributed pressure import is deferred at the user’s request (2026-11-18);
it is outside the current priorities. General alias
remapping, other amplitude forms, broader conditions and durable hosted projects
remain open.
The milestone is not complete.

**Execution (2026-11-26):** M04 (`M04-T01`, `M04-T02`, `M04-T03`, `M04-T04`) browser/application workflows are now implemented and verified ([M03/M04 guide](M03_M04_TREE_SELECTION_MESH.md), [evidence](evidence/M03-M04-tree-selection-mesh-2026-11-26/REPORT.md)): atomic mesh append (`.inp`/`.msh`/`.mesh`) with explicit ID/name/backing-set collision remapping and zero implicit node welding, complete region duplication (node sets, element sets, surfaces), Cartesian & Cylindrical 3D local coordinate systems with `*Transform` export and support assignment, part transforms (`Translate`, `Rotate`, `Scale`, `Mirror` with in-place/copy modes and automatic solid-element orientation repair), corner-Jacobian inverted/degenerate mesh quality diagnostics, and command-backed element deletion with exact Undo/Redo and real CalculiX solves. Full desktop-oracle differential runs, multi-instance INP assemblies, and deferred pressure INP import remain open.

1. Extend import formats/element families by reference fixtures. Treat mesh-only
   and full analysis-deck import as different capabilities.
2. Add mesh to the existing model with explicit collision/remapping rules for
   nodes, elements, parts, sets, surfaces and all dependent references. Preserve
   source IDs when possible and never weld coincident nodes implicitly.
3. Complete node-set/element-set/surface create/replace/membership/rename/
   duplicate/remove through the tree and selection tools. Preserve backing-set
   ownership and face labels; update all typed references.
4. Add reference points, coordinate systems, mesh transforms/copies, quality
   diagnostics and command-backed removal of bad elements with undo/redo.

**Gate:** M04-T01–T04. Use deliberate ID/name collisions and referenced regions;
compare membership/connectivity before and after save/reopen and failed append.

### M05 — Complete static-solid authoring

**Execution (2026-11-26):** Complete static-solid authoring editors and backend services are wired into the 2-pane browser workspace ([M05/M06 guide](M05_M06_STATIC_POST_R1.md), [evidence](evidence/M05-M06-static-post-2026-11-26/REPORT.md)): material density & plasticity, concentrated/traction/reference-point forces, uniform pressures, gravity & centrifugal body loads, active/inactive support/load toggles, reference points, constraints (`Tie`, `RigidBody`, `SurfaceSpring`), contacts (`SurfaceInteraction`, `ContactPair`), and static field/history outputs with full CalculiX keyword export and atomic validation. Symbolic equation/parameter readback, positional user-keyword insertion, and full desktop-oracle differential runs remain open.

[Browser support editing](M05_SUPPORT_EDITING.md) now covers bounded real 3D
static node-set supports: six Free/prescribed component modes, translation Fixed
holds, region/name changes and removal, with preserved amplitude/active state.
Nine desktop domain/export checkpoints and an analytic external solve qualify
this slice. Browser tests cover tree editing and Undo/Redo. Local-coordinate,
equation and other region/type editors, full activation and the full gate remain
open. [Amplitude table editing and assignment](M05_AMPLITUDE_EDITING.md) now covers
relative tabular curves, preview, time bases/shifts, support/nodal-force links,
rename repair and guarded unused removal. Ten desktop command-oracle checkpoints
and twelve external-solver frames qualify the bounded slice; raw rename and
reset/patch export differences are retained. [Static step settings/lifecycle](M05_STEP_EDITING.md) now includes settings,
duplication, activation/removal and explicit support/load replacement in an
existing step. Eleven prepared desktop checkpoints and an analytic three-step
external solve qualify this bounded slice. Durable storage/restart recovery is
the next release priority; broader controls and complete gates remain open. Pressure import remains deferred.

1. Complete materials needed by static-solid fixtures, solid-section lifecycle,
   assignment precedence and coverage. Keep equations and table order intact.
2. Expose static step settings/lifecycle; all agreed static supports and
   mechanical loads; copy/propagation and active/inactive behavior. Keep force
   per node distinct from total surface force.
3. Add ordinary springs, ties, rigid bodies and contact interactions/pairs with
   reference-point/master/slave/region validation. Pressure-dependent springs
   wait for result-artifact handling in M11.
4. Expose static field/history requests, parameters and keyword insertion with
   supported remapping. Preserve imported definitions while editing unrelated
   ones. Record non-static branches for M08 rather than weakening their tests.

**Gate:** M05-T01–T04. Compare domain snapshots and normalized solver keywords;
browser tests author a section, support/load, constraint and contact on created
regions, then save/reopen and repeat the export comparison.

### M06 — External solve and core post-processing

**Execution (2026-11-26):** External-solver handoff and core post-processing are implemented and qualified through real `/usr/bin/ccx` analytic solves, HTTP/restart tests and Chromium Playwright workflows ([M05/M06 guide](M05_M06_STATIC_POST_R1.md), [evidence](evidence/M05-M06-static-post-2026-11-26/REPORT.md)): immutable handoff manifest & portable ZIP bundle (`analysis-r{rev}.inp`, `handoff-manifest.json`, `README.txt`) with durable `LastHandoff` SHA-256 provenance, FRD + companion DAT attachment with atomic invalid-upload refusal, standalone FRD opening, field extrema & scale-independent node probing (`x + scale * U`), and DAT raw history catalog, multi-series SVG X–Y chart, aligned table and CSV/semicolon/TSV export. Formal desktop-oracle differential comparisons against `Test_Analysis.py` / `Test_Result_History_Outputs.py` remain open.

1. Export an immutable revision/input/artifact manifest and a portable handoff.
   Retain input hashes, units and solver settings so returned artifacts can be
   associated with a claimed run without pretending FRD proves provenance.
2. Import FRD/DAT and support standalone result inspection. Match mesh, field/
   component/frame/time/unit catalogs, physical values and result replacement/
   invalidation semantics; preserve failed-import state.
3. Complete scalar/deformation/legend/query behavior and raw history catalog,
   aligned tables, plotting data and CSV export. Advanced histories stay in M09.
4. Exercise both the reference-authored and browser-authored deck through the
   same externally invoked solver and compare them with the source assertions.

**Gate:** M06-T01–T04 plus M02. The first hosted release must survive save,
restart and reopen. Keep the analytic cube fixture distinct from Prepomac's
`Test_Analysis.py` model; their loads/materials are not interchangeable.

### M07 — Geometry and meshing

1. Port geometry import/metadata/measurements, transforms and assembly exports.
2. Port source-defined split/fuse/group/periodic/offset/delete/defeature/repair
   operations and preserve topology/selection identity or explicitly invalidate
   selections when the topology changes.
3. Add mesher settings/lifecycle, source-supported solid/shell families and
   native meshing jobs. Include sweep/revolve, compound cells, transfinite faces,
   prisms and shared mapping behavior across the supported meshers.
4. Reproduce geometry-to-mesh-to-model/export/external-solve/results/reopen,
   including metadata and quality/negative-case behavior.

**Gate:** M07-T01–T04. Use exact topology only where the reference is deterministic;
otherwise retain its geometric/quality/boundary and numerical assertions. A
different mesher output cannot silently change existing region/selection meaning.

**Implementation update 2026-11-30 (`in_progress`):** Portable core (`ProjectGeometry.cs`,
extended `GmshMsh2Reader.cs` for `C3D8`/`C3D20`/`C3D15` + quad boundary faces,
`.stl` & structured transfinite support in `ProjectGmshImport.cs`, `Geometry` branch in
`ProjectModelTree.cs`), web host (`/api/workspace/import` CAD/STL +
`/api/workspace/geometry{,/remesh,/transform,/edit,/export}`), and browser floating cards
(`geometryMeshingEditor.ts`) are implemented and verified with Gmsh `4.14.0-git` /
OpenCASCADE `7.9.2` and real `/usr/bin/ccx` end-to-end (`docs/M07_GEOMETRY_MESHING.md`,
`docs/evidence/M07-geometry-meshing-2026-11-30/`). Unavailable tools (Netgen, MMG,
QuadWild) are explicitly reported and blocked (`blocked_unavailable`). Desktop-oracle
differential runs, 2D shell families, and specialized OCC offset/defeature/periodic-face
operations remain open before `M07` can move to `passed`.

### M08 — Broader definitions, analysis types and solver adapters

1. Complete remaining material/section types, temperature tables, amplitudes,
   distributions, initial conditions and defined fields; retain units/equations.
2. Cover the source-defined non-static steps, controls, remaining supports/loads,
   outputs and thermal workflows. Require a numerical fixture for each claimed
   family; creation/persistence alone does not prove analysis parity.
3. Match analysis/job settings and additional solver handoffs, including the
   documented Code_Aster subset. Capture new Code_Aster differential fixtures;
   the build image is not an existing numerical test.
4. After R1, implement controlled hosted job execution if delivering Prepomac's
   run/cancel/status/open-results functions: configured capabilities, owned job
   directories, limits, progress/logs, cancellation and restart recovery. Browser
   requests do not choose arbitrary server executables.

**Gate:** M08-T01–T04. Native execution is a later acceptance target; it does not
change R1's externally solved workflow. Composite Code_Aster results also need M10.

**Implementation update 2026-11-30 (`in_progress`):** Portable persistence
(`StaticModelMetadata.cs` schema v35/v36 backward-compatible with v1–v34 static projects),
application services (`ProjectMaterialProperties.cs`, `ProjectAnalysisDefinitions.cs`,
`ProjectSolverAdapters.cs`, extended `ProjectResults.cs` for `Frequency`/`Buckling` frames,
`Analyses` tree nodes in `ProjectModelTree.cs`), server-controlled hosted CalculiX execution
(`AnalysisJobManager.cs` backed by durable `<projectDir>/jobs/`, `/api/workspace/solvers`,
`/api/workspace/jobs/*`, `/api/workspace/download/code-aster`), and browser floating editors
(`analysisTypesEditor.ts`) are implemented and verified with real `/usr/bin/ccx` 2.21 solves
across six numerical fixtures (steady-state conduction, convective film `Bi=2`, thermal expansion,
coupled temp-disp, 4-mode cantilever frequency, linear buckling), multi-owner isolation, restart
durability, and Chromium WebGL2 workflows (`docs/M08_ANALYSIS_TYPES_SOLVERS.md`,
`docs/evidence/M08-analysis-solvers-2026-11-30/`). Code_Aster is honestly reported as
`blocked_unavailable` (unqualified linear-static `.comm` handoff preview only), and R1 external
handoff remains intact. Desktop-oracle differential runs, live Code_Aster qualification,
shell/membrane/mass sections, symbolic equation readback, custom step controls, and
dynamic/harmonic step families remain open before `M08` can move to `passed`.

### M09 — Advanced post-processing

1. Complete field equations, limits/envelopes, filters, complex components,
   coordinate transforms and output lifecycle/export on fixed immutable results.
2. Complete derived histories: field/equation/integration/merge/extract/XY/table,
   filters, alignment, units, dependencies and recorded command behavior.
3. Complete multiple-result lifecycle, probes/annotations/extrema, section/
   explode/transform views, animation, captures and context-loss/reconnect.

**Gate:** M09-T01–T03. Compare every numeric output and missing-value mask before
visual comparisons. Display normalization must never alter physical values.

**Implementation update 2026-12-01 (`in_progress`):** Core fixes (`FeResults.cs`
`Filter2` bug, `AllElements` limit + `NaN` missing masks, constant equations;
`MyNCalc.cs` headless initialization), versioned persistence
(`PostProcessingState.cs`, optional PMA v12 `postprocess.json` keeping plain
archives at v11, durable `ResultSets` + `postprocess.json` in
`DurableProjectStore.cs`), portable post-processing engine
(`ProjectAdvancedPostProcessing.cs` with derived Equation/Limit/Envelope/CS
Transform fields, `Filter1`/`Filter2`, complex harmonic modes, all 7 derived
history families, history command journal replay, Householder/Linear/Rodrigues
transformations, PrePoMax-bounded exploded view, and scale-independent
annotations), web host APIs (`/api/workspace/results/{postprocess,sets,complex,
derived-fields,field-export,derived-histories,history-journal,annotations,
transformations,view-settings,exploded-view}`), and browser VTK.js UI
(`vtkSceneView.ts`, `advancedPostEditor.ts`, `resultsHistory.ts`) are
implemented and verified across `.NET` (`4,704` checks under `en-US` & `it-IT`,
`4,632` CI-safe without external tools, `358` `CaeResults` checks), Vitest
(`149/149`), live HTTP + CalculiX (`25/25` checks including multi-owner
isolation and server restart durability), and Chromium WebGL2 Playwright
(`m09-advanced-post.spec.mts` + M05/M06/M08 regressions, including 1×/2× RGBA
PNG capture and `WEBGL_lose_context` recovery) (`docs/M09_ADVANCED_POST_PROCESSING.md`,
`docs/evidence/M09-advanced-post-2026-12-01/`). Desktop-oracle differential runs
against native PrePoMax Python test scripts, affine-fit histories, and
section-cut solid cap geometry remain open before `M09` can move to `passed`.

### M10 — Composite workflows

1. Port composite section/layer/symmetry/parameter and material orientation
   behavior, including flat/inclined/cylindrical fixtures and exported axes.
2. Match ply result sets, shell/material-axis transforms, failure criteria,
   reserve factors/modes and result tree grouping with source tolerances.
3. Inventory and qualify GUI-only modeler/mapping/rosette/drape/discrete-
   orientation commands using a read-only desktop extractor. Python test
   coverage cannot prove features that have no public API.
4. Qualify the Code_Aster true-layered-shell handoff against desktop Code_Aster
   first; comparisons to CalculiX's different formulation need their own
   physically justified reference bounds.

**Gate:** M10-T01–T04. Missing GUI-only/Code_Aster fixtures are explicit work,
not exclusions silently inferred from what the API suite happens to exercise.

**Implementation update 2026-12-02 (`in_progress`):** Core composite domain classes
(`ElasticLamina`, `CompositeStrength`, `ShellSection`, `CompositeShellSection`,
`CompositeLayer`, `MaterialOrientation`, `EquationParameter`, 2D shell `FeElement2D`
topologies, `DiscreteOrientationsXmlReader`, `ResultFieldOutputMaterialAxes`,
`ResultFieldOutputShellPlaneStress`, `ResultFieldOutputCompositeFailure`),
backward-compatible persistence (`StaticModelMetadata.cs` schema v37/v38 keeping
solid archives at v1–v36; `PostProcessingState.cs` `Criterion`), portable services
(`ProjectComposites.cs`, shell `S3`/`S6`/`S4`/`S4R`/`S8`/`S8R` import in
`InpMeshImport.cs`/`ProjectMeshImport.cs`, expanded shell FRD ply hydration and
composite derived fields in `ProjectResults.cs`/`ProjectAdvancedPostProcessing.cs`,
and layered-shell Code_Aster DKT/`ELAS_ORTH`/`DEFI_COMPOSITE` + Gmsh 2.2 handoff ZIP
in `ProjectSolverAdapters.cs`), web APIs (`/api/workspace/composites*`,
`/api/workspace/results/composite-layers`, `/api/workspace/download/code-aster`), and
browser VTK.js UI (`compositeEditor.ts`, `advancedPostEditor.ts`, screen-scaled 3D
fiber/transverse orientation glyphs, and per-ply **Solo** isolation) are implemented
and verified across `.NET` (`4,838` checks under `en-US` & `it_IT.UTF-8`, `4,728`
CI-safe without external tools, `358` `CaeResults` checks), Vitest (`154/154`), live
HTTP + CalculiX (`25/25` checks including multi-owner isolation and restart durability),
and Chromium WebGL2 Playwright (`m10-composites.spec.mts` + M08/M09 regressions)
(`docs/M10_COMPOSITES_ORIENTATIONS.md`, `docs/evidence/M10-composites-2026-12-02/`).
Desktop-oracle differential runs against upstream PrePoMax GUI/Python runners,
GUI-only HDF5/ANSYS ACP drape & CATIA CPD CAD rosette imports (`deferred_gui_only`),
and live Code_Aster `run_aster` execution/qualification (`blocked_unavailable` /
`unqualified_handoff_only`) remain open before `M10` can move to `passed`.

### M11 — User plugin platform, AI/MCP harness, and custom tools

**Strategic pivot & implementation update 2026-12-02 (`in_progress`):** Rather than
hardcoding customer-specific desktop tools (e.g., SRSuntour workflows) into the core
workspace, M11 prioritizes an extensible **User Plugin Platform & AI/MCP Automation
Harness** ([M11 guide](M11_PLUGIN_AI_MCP_PLATFORM.md),
[evidence](evidence/M11-plugins-mcp-2026-12-02/REPORT.md)):
- **Owner-scoped durable plugin library (`DurablePluginStore.cs`)**: create, edit,
  version, enable/disable, duplicate, pin to projects, and export/import portable
  `.pmplugin.zip` packages (with zip-slip guards and 4 one-click starter templates).
- **Hybrid plugin execution engine (`PluginExecutionEngine.cs`)**: supports both
  declarative multi-step workflow recipes (`{{param}}` / `{{steps.<id>}}` interpolation
  and least-privilege permission checks) and sandboxed Python SDK scripts
  (`python3 -I`, AST guard blocking `subprocess`/`socket`/`open()`, bidirectional
  `prepomax` JSON-RPC bridge), with auto-generated typed parameter UI forms.
- **Specialized Online PrePoMax + CalculiX MCP server (`WorkspaceMcpServer.cs`,
  `CalculixDomainHarness.cs`)**: Streamable HTTP JSON-RPC 2.0 endpoint at
  `POST /api/mcp` authenticated via SHA-256-hashed scoped Personal Access Tokens
  (`ppm_...`), exposing **21 specialized tools**, **4 resources**, and **3 prompts**
  for model inspection, `.inp` static linting, CalculiX card lookup, solver log
  diagnostics, hosted runs, result queries, and plugin authoring/execution.
- **VS Code-style agent sidebar (`04 Agents & Plugins`), durable threads & local CLI extensions (`LocalAgentCliRunner.cs`, `AiAssistantHarness.cs`, `AgentIntegrationBundles.cs`)**:
  agent-first top tabs (**Codex**, **Claude**, **AI API**) with durable threads (`/api/ai/threads`), live SSE streaming wired to `/api/mcp` via auto-revoked ephemeral PATs, inline **Accept changes / Reject** modification cards, 1-click **Save plugin** thread promotion (`/promote-plugin`) stamping origin thread & engineering goal onto reusable/shareable `.pmplugin.zip` packages, a clean second-class **Plugins** library for reusing and sharing, and a compact **MCP** tab with downloadable bundles for **Antigravity** (`mcp_config.json` + `plugin.json` + `rules/AGENTS.md` + `SKILL.md`), **Claude Code**, **OpenAI Codex CLI**, **VS Code / Cursor**, and Python stdio bridge.
- Verified across `.NET` (`4,918` checks `en-US` & `it_IT.UTF-8`, `4,808` CI-safe,
  `358` `CaeResults`), Vitest (`160/160`), live HTTP + MCP + Local Agent CLI + Durable Threads + Python sandbox + restart
  durability (`scripts/test-m11-plugins-mcp.py`, `37/37`), and Chromium WebGL2
  Playwright (`m11-plugins-ai.spec.mts` + M08/M09/M10 regressions, `4/4`).
- Legacy bespoke desktop tools below (`M11-T01`–`M11-T06`, including SRSuntour)
  remain explicitly tracked as deferred / lower-priority until requested.

1. Port cylinder lifecycle and SRSuntour extrusion/sweep/chamfer/contact update
   behavior, repeat safety and dependent assignment preservation. Include the
   four source linear/quadratic hex/wedge families and layer/axis variants.
2. Port pressure-dependent springs with managed source FRDs, projected pairing,
   source increment/side selection, four pressure laws and SPRING2 export.
3. Port per-element-set stress color limits and local extrema; preserve shared
   node/material behavior, physical values, plateau rules and saved modes.
4. Port standalone spring/result file tools and displayed-result FRD exports.
5. Port contact virtual friction, arbitrary vectors, sparse optimal pairing and
   automatic pressure weighting, including its later controlled two-pass job flow.
   These source features and three new verifiers entered the inventory after M00;
   the current-reference baseline extension is pending.
6. Port the newer assembly naming/sweep, tilted bearing-contact and steerer-preload
   workflows, including repeat/collision/failure handling and their original solver
   checks. The four validators added to the November 16 inventory remain unrun.

**Gate:** M11-T01–T06. Keep numerical, project/journal and GPU checks separate.
CAD-dependent sweep/chamfer branches need M07 even if simpler mesh-only branches
are ready earlier.

### M12 — Fatigue

**Status (2026-12-02):** Implemented and verified for Linux/Web (`in_progress` in `docs/parity/plan.json` pending live Windows/macOS desktop-oracle side-by-side comparison and physical CuPy/CUDA GPU + licensed MATLAB qualification). See `docs/M12_FATIGUE_ANALYSIS.md` and `docs/evidence/M12-fatigue-2026-12-02/`.

- **Portable Fatigue Domain & Exporter (`portable/PrePoMax.Application/ProjectFatigue.cs`, `portable/CaeResults/CaeResults.csproj`):**
  ported upstream `FatigueSetup`, unit-load relationships (Linear, Bilinear `positive`/`negative`, Nonlinear piecewise/preload, Variable/Brake), `FatigueSnCurveSetup` (Acklam `InverseNormalCdf` & `Ps`/`Std` shift), `FatigueLoadSignalTools` (CSV parser, turning points, race-track 5%/10%, reservoir counting, DEL, radix-2 FFT), owner-scoped `DurableFatigueSnCurveStore` (6 built-in presets + CRUD), strict mesh/STRESS validation, `node_sn_ids.bin` per-part S-N maps, and relocatable portable `.zip` packages (zero absolute host paths) bundling byte-identical `prepomax_fatigue_cuda_runner.py` + `fatlab/` shims.
- **Controlled Web Execution & Source-Stress Preservation (`portable/PrePoMax.Web/FatigueJobManager.cs`, `Workspace.cs`, `Program.cs`):**
  honest capability probing (`Python CPU` & `FATLAB (Octave)` qualified; `Python CUDA` honestly reported `fallback_cpu`/unqualified; `FATLAB (MATLAB)` unavailable/unqualified), bounded concurrent jobs with live `FATIGUE_PROGRESS` tracking, controlled cancellation, explicit `CUDA unavailable -> NumPy/CPU` fallback reporting, and preserved `SourceStressResultSetId` across repeated fatigue runs even while viewing `FATIGUE` contours.
- **Browser Fatigue Workbench (`prototypes/VtkJsStreaming/src/client/src/fatigueEditor.ts`, `workspace.html`, `workspace.ts`):**
  2-mode switcher (`Fields & Post` | `Fatigue`) inside `02 Results` with **Loads** (CSV upload, waveforms, reduction & inline SVG Time History + FFT preview), **Model** (preserved STRESS banner, ULC editor, per-part S-N overrides), **S-N Curve** (presets, copy-on-edit Save/Cancel, live effective `Δσ₁`/`Δσ₂` shift), and **Run & Export** (capability pills, live progress/cancel, `.zip` export, and 1-click **Open 3D contours** rendering `FATIGUE / DAMAGE` in WebGL2).
- Verified across upstream `verify-fatigue-backend.py` + `PREPOMAX_FATLAB_DIR` (`30/30`, including `FatlabEngineParity` & `OctaveFatlabDriverIntegration`), `.NET` (`5,006` `en-US` & `it_IT.UTF-8`, `4,896` CI-safe, `358` `CaeResults`), Vitest (`164/164`), live HTTP + Unicode relocated package + Python CPU + CUDA fallback + Octave + cancellation + restart durability (`scripts/test-m12-fatigue.py`, `44/44`), and Chromium WebGL2 Playwright (`m12-fatigue.spec.mts` + M08–M10 regressions + M11 `37/37`).

1. Add Loads/Model/SN Curve editing, source file/generated histories,
   repetitions, result-step associations and setup persistence/cancel behavior.
2. Export relocatable fatigue packages with complete managed artifacts. Match
   CPU result fields, independent load-case accumulation and critical-plane
   selection using the reference backend's existing tests.
3. Match controlled execution/handoff, progress/cancel/import and the documented
   CUDA-unavailable CPU fallback. Qualify real CUDA/MATLAB/FATLAB separately when
   the reference runner, runtime and hardware exist.

**Gate:** M12-T01–T03. Package export is not numerical execution evidence. Preserve
the existing unqualified status of backends that lack reference execution.

### M13 — Python, journals and automation

**Status (`in_progress` — hosted sandboxed Python `pmx` SDK, durable command journal & JSON-RPC 2.0/MCP automation verified across Linux/Web; desktop-oracle cross-host parity deferred to M14, see [`M13_PYTHON_API_JOURNALS_AUTOMATION.md`](M13_PYTHON_API_JOURNALS_AUTOMATION.md)):**
- **Portable Automation Domain & Durable Command Journal (`portable/PrePoMax.Application/ProjectAutomation.cs`, `portable/PrePoMax.Persistence/StaticModelMetadata.cs`):**
  implemented canonical unattended exit status codes (`0 Ok`, `1 InvalidArguments`, `2 RegenerationFailed`, `3 ScriptError`, `4 TimedOut`, `5 PromptRefused`, `7 Cancelled`), `PythonEnumVocabularyRegistry` (23 canonical enums, 50 documented `pmx.*` methods refusing `"Undefined"` & retired `"FATLAB Runtime"`), backward-compatible `ModelProperties.NumberOfCycles` persistence, and per-project durable `DurableProjectJournalStore` (`command-journal.json`) synced with Undo/Redo branches, `recordScript` suppression/local-scope isolation (`def _recorded_script_N():`), partial-failure vs no-op recording, and deterministic `# PrePoMax Web Python Journal` code generation.
- **Public Python `pmx` Client SDK (`portable/PrePoMax.Web/ExternalTools/PythonApi/prepomax_pmx_sdk.py`):**
  bundled downloadable SDK with `@strict_api` (`TypeError` + `difflib` suggestions, preserved `inspect.signature`, zero mutation on refusal), strict typed/finite numeric validation naming exact arguments/vector indices, clean `PythonAPIException` without `.NET` stack traces, `IntList.contains()`, managed `pmx.work_directory` confinement, AST sandbox guard blocking `subprocess`/`socket`/`ctypes`/etc., and dual transport (`StdioBridge` for hosted sandboxed runs + `HttpAutomationBridge` `connect(base_url, token)` for remote Bearer PAT automation).
- **Hosted JSON-RPC 2.0 Automation Engine & Unified MCP (`portable/PrePoMax.Web/AutomationExecutionManager.cs`, `Workspace.cs`, `WorkspaceMcpServer.cs`, `Program.cs`):**
  added `/api/automation/rpc` (`status`, `describe_api`, `exec`, `wait`, `cancel`, `journal`, `undo`, `redo`, `pmx_bridge`) with per-project `-32001 BUSY` locking, `-32602 INVALID_PARAMS`, `requestTimeoutSeconds` async handoff, `readOnly` preservation across concurrent `status` calls, strict `PromptRefused` (exit `5`) on unassigned sections, head+tail bounded output truncation, derived history output parity (`create_history_output_from_field`, `create_history_output_from_table`, case-insensitive `replace_from_table`), 4 new MCP tools (`automation_describe_api`, `journal_get`, `journal_export_python`, `python_exec` → 25 total MCP tools), multi-owner isolation, and full restart durability.
- **Browser Python & Journal Workbench (`prototypes/VtkJsStreaming/src/client/src/journalAutomationEditor.ts`, `pluginAiEditor.ts`, `workspace.css`):**
  added a crisp **`Python`** tab (`#m11-tab-journal`) inside `04 Agents & Plugins` with interactive `pmx` script console, starter presets, `Record script`/`Read-only`/`Strict prompts` toggles, downloadable `SDK (.py)`, exit-code pills & prompt-refusal banners, live Command Journal timeline (`Export .py`, `Replay`, `Regenerate`), and searchable canonical enum vocabulary browser.
- **Explicit Adapter Distinction:** Hosted PrePoMax Web executes user scripts via a sandboxed Python 3 subprocess bridge and HTTP JSON-RPC 2.0 adapter (`/api/automation/rpc`), not desktop named pipes or embedded CLR `pythonnet`; unchanged-script desktop-oracle runs are tracked separately for M14.
- Verified across `.NET` (`5,050` `en-US` & `it_IT.UTF-8`, `4,940` `PATH=/nonexistent`, `358` `CaeResults`), Vitest (`41/41` files, `167/167` tests), live M13 E2E (`scripts/test-m13-python-automation.py`, `34/34`, including byte-identical normalized CalculiX deck round-trip replay & restart durability), M11 (`37/37`) & M12 (`44/44`) regressions, and Chromium WebGL2 Playwright (`m13-python-journal.spec.mts` + `m08`/`m09`/`m10`/`m12` all passing with 3 inspected screenshots).

1. Start the shared command/API validation surface with M01; incrementally run
   each feature's reference cohort as its operations become available.
2. Preserve public names, option vocabulary, argument validation, return shapes,
   equations, replacement defaults and readback; add a hosted Python adapter
   with explicit artifact/work-directory/resource boundaries.
3. Match record-and-run, command suppression, partial failure, undo branches,
   regeneration and journal replay with equivalent model/input/results. Keep
   expected nonzero exits and strict-prompt refusal as successful test outcomes.
4. Adapt RPC/MCP transports while preserving capability/read-only/ownership/
   operation semantics. Full unchanged-script parity is distinct from temporary
   HTTP semantic adapters and must be reported separately.

**Gate:** M13-T01–T03 and each case's domain dependencies. An API cannot be fully
qualified before the advanced/custom operations it exposes are implemented.

### M14 — Integrated qualification

**Status (`in_progress` — Bounded Production Web Release QUALIFIED across integrated golden projects, Linux physical-GPU 3M/3.07M-node qualification, and machine-verifiable capability accounting; Full Desktop Prepomac Parity explicitly OPEN pending cross-host/deferred gaps, see [`M14_INTEGRATED_QUALIFICATION.md`](M14_INTEGRATED_QUALIFICATION.md)):**
- **`M14-T01` Integrated Golden-Project & Restore Qualification (`scripts/test-m14-integrated-qualification.py`, `35/35` passing):**
  executed four multi-subsystem golden lifecycles against authenticated `PrePoMax.Web`:
  (A) Solid 3D analytic cube via external Python `pmx` SDK + CalculiX 2.21 (`U1 = 0.001000000`, `rel_tol = 1e-5`, `abs_tol = 1e-10`) + journal replay & portable `.pma` backup/restore producing byte-identical normalized `.inp` decks;
  (B) Two-step fatigue matching closed-form Miner damage (`15e-6`) across Python CPU (`1.4998200072e-05`) and GNU Octave FATLAB (`1.4998201061e-05`, rel diff `6.59e-8`) with honest CUDA fallback & `SourceStressResultSetId` preservation;
  (C) Composite shell laminate (`composite_shells.inp`, 138 nodes / 32 S8R) with Code_Aster `.zip` handoff, CalculiX ply solve, 25-tool `/api/mcp` (`calculix_lint_deck`), and durable Python SDK plugin (`828` DOFs);
  (D) Real-world `120.28 MB` `MAG120-BENDING-BRAKE-V2.pma` (`3,069,296` nodes, `693,174` elements) + corrupt `.pma` protection (`HTTP 400`), multi-owner isolation (`HTTP 404`), and full service restart durability across all 6 golden projects, journals, fatigue jobs, plugins, and PATs.
- **`M14-T02` Browser, Physical-GPU, Responsive Layout & 3M-Node Qualification (`prototypes/VtkJsStreaming/tests/web-workspace/m14-qualification.spec.mts`, `tests/benchmark/playwright.linux-gpu.config.mts`):**
  verified `1920×1080`, `1440×960`, and `1024×768` responsive layout & dialog/control reachability (`verify-dialog-layout.py` browser adaptation: 0 px horizontal overflow, Escape modal dismissal, Tab keyboard navigation, all 4 top tabs & 6 agent tabs reachable), WebGL2 context-loss & `#webgl-recover-btn` restoration, live 3.07M-node / 1.03M-triangle `MAG120-BENDING-BRAKE-V2.pma` rendering on real Intel Raptor Lake-S GPU (`89.48 MB` JS heap, `27.11 MB` approx GPU memory), and 3 uncontended cold runs of the canonical 3M-node / 5.99M-triangle WP5 benchmark on Linux Intel RPL-S Mesa Vulkan (`59.88 FPS` steady orbit, `60.24 FPS` 3M-selection orbit, `2,711.7 ms` full load, `1.43%` 5-unload retention; honest headless-GPU tag and two non-hard-failure target misses `pickP95 = 106.6 ms` and `scalarActivation = 736.5 ms` recorded without weakening thresholds).
- **`M14-T03` Machine-Verifiable Capability Accounting & Source Freeze (`scripts/audit-m14-release-readiness.py`, `docs/evidence/M14-qualification-2026-12-03/release-manifest.json`):**
  reconciled all 15 milestones, 54 acceptance cases (`4 passed`, `43 in_progress`, `7 planned`), 121 reference source mappings (`13` drifted upstream files flagged), 77 declared desktop runs, and 6 SHA-256 frozen golden artifacts with zero hidden or misclassified cases.

1. Run representative whole projects across both hosts: author, save, reopen,
   export, external/native solve where claimed, inspect, export again and restore.
2. Qualify browser/platform/physical-GPU behavior, source-prescribed large-scene
   thresholds, cleanup, update/recovery and supported online network profiles.
3. Reconcile every baseline capability, declared reference run and qualification
   gap. Record evidence and supported scope for the release/source identities.

**Gate:** M14-T01–T03. Known desktop failures require diagnosis/decision; they
are not successful web tests. A release can state a bounded supported subset,
but full Prepomac parity requires closing all required gaps.

## Comparison rules and tolerances

| Output | Required comparison |
| --- | --- |
| IDs, types, memberships and references | Exact sets/sequences as appropriate, including case/namespace/ordering semantics. No sampling or lossy JSON summary as the only oracle. |
| Equations and tables | Preserve source expressions, units and table order; independently compare evaluated values where the reference does. |
| Model/persistence | Semantic identity across reopen; bytes need not match between PMA/PMX. Claimed PMX interoperability requires opening the exported PMX in Prepomac. |
| Solver input | Parse the actual keyword sequence and numeric parameters. Ignore only reviewed nonsemantic comments/timestamps and explicitly mapped artifact paths. Never sort away section precedence, step/output order or duplicate-keyword behavior. |
| Same immutable result artifact | Exact raw numeric values/missing-value masks after the same decoding; source-ID/component/frame alignment first. Derived algorithms retain their original source bounds. |
| Independently solved models | Same recorded solver/build/settings, original test tolerances and analytic checks. Do not use a global loose epsilon or relax a threshold after seeing a mismatch. |
| Different mesh/kernel versions | Keep original geometric/topological/quality/response invariants. Approved ID remapping must still preserve named-region and selection semantics; isomorphic counts alone are insufficient. |
| Visual output | Fixed model, camera, projection, units, range, palette, viewport, DPR and hardware. Prefer source pixel/geometry assertions to whole-image byte equality across renderers. Store images and numeric state together. |

Concrete source anchors include:

- Analytic cube: `U1=0.001`; `rel_tol=1e-5`, `abs_tol=1e-10` in
  `scripts/test-native-calculix.py`. This is an additional analytic check, not
  a replacement for the different `Test_Analysis.py` model.
- Pressure springs: weight comparisons `rel_tol=1e-8`, `abs_tol=1e-8` and the
  exported `K=200/600` displacement fixture `U3=0.5/1/6` in the source verifier.
- Composite laminate: source S11 bound `0.01*abs(expected)+0.05`; S22 bound
  `0.03*abs(expected)+0.05`; failure indices `<1e-4`; Tsai-Wu reserve factor
  `<1e-3*reserve`, retaining the separate principal/mode/NaN assertions.
- Fatigue: preserve each unittest's bounds, including fast/general
  `rtol=1e-9`, `atol=1e-10`; do not replace tighter per-case checks.
- Individual-color GPU fixture: source interior red/blue channel thresholds
  `>240` / `<10`, unassigned gray `abs(channel-153)<3`, plus physical scalar
  preservation and wireframe/camera buffer checks.
- Large renderer: retain the existing quantitative targets/hard failures in
  [the benchmark report](../prototypes/VtkJsStreaming/docs/benchmark-report.md)
  and [pending physical-GPU requirements](VTKJS_PENDING_WORK.md). Existing
  loopback thresholds are not silently applied to an unspecified hosted network.

## How each feature is implemented and accepted

For each small implementation slice, identify its case and the exact reference
assertions it reaches. Capture the Prepomac output first, then implement the
shared operation/persistence, HTTP contract and browser interaction. Add the
smallest browser tests that establish the task and meaningful failure behavior.
Run the affected reference/differential cohort and current portable/web
regressions. Record evidence before changing a case to passed.

When a source script covers several features, mark assertion-level coverage
explicitly. Its full declared run remains pending until all original assertions
run. A GUI driver, semantic HTTP adapter and unchanged Python script are distinct
drivers; changing the driver must not delete numerical/behavioral assertions.
Where the original test uses CLR/UI internals, extract its fixture and assertions
into a neutral check or use a read-only desktop snapshot exporter. Track the
unsupported transport-specific portion until a deliberate replacement exists.

An evidence bundle must contain case/run IDs; production/test/fixture/build
hashes; environment and commands; reference and web outcome; snapshots and diffs;
input/output artifact hashes; solver logs/results where relevant; screenshots/
camera state for visual cases; comparator/tolerance identity; and explicit
not-run/blocked reasons. Keep private data/keys/tokens out of committed artifacts.
The JSON registry records evidence paths and implementation paths per case.

## First implementation queue

1. **PR 1 — baseline manifest and oracle capture (M00-T01).** Use the existing
   collector, freeze the working-tree identity, run reference/offline cohorts and
   record environment/dependency failures. Do not modify the reference to make
   the baseline green.
2. **PR 2 — differential harness (M00-T02).** Implement model/selection/fixed-FRD
   snapshot readers and comparison reports; prove a wrong ID/value is detected.
3. **PR 3 — shared command and preservation seam (M01-T01/T03).** Route one real
   material edit through the common operation/command path; verify replacement,
   failure and unrelated-definition preservation.
4. **PR 4 — project compatibility contract (M01-T02).** Qualify small PMX/legacy/
   protected cases and explicit unsupported-content refusal; avoid a bulk source
   swap or an unverified general PMX claim.
5. **PR 5 — durable project/revision/artifact storage (M02-T01).** Recover saved
   work after restart and interrupted publication; then qualify ownership and
   quotas before external access.
6. **PR 6 onward — tree/picking, region lifecycle, append and static authoring**
   in M03 → M04 → M05 order, carrying the matching source cohort and persistence
   checks with each editor.

## Commands and ongoing tracking

From `PERSONAL/Linux_Port_trial/VTKJS_STREAM`:

```bash
python3 scripts/check-web-parity-plan.py
python3 scripts/check-web-parity-plan.py --check-source-hashes
python3 scripts/check-web-parity-plan.py --write-catalogue
```

These validate planning metadata, dependency closure and reference inventory;
they do not execute the application or prove parity. The catalogue is generated
from `docs/parity/plan.json`; edit the registry and regenerate it together.

Reference commands run from the repository root after a desktop build:

```bash
reference_offline_work="$(mktemp -d -t prepomac-reference-offline-XXXXXX)"
python3 APIs/Python/Test_Scripts/Run_Tests.py --exe macOS/PrePoMax/bin/Release/net10.0/PrePoMax.com --work "$reference_offline_work" --filter Audit_ test_runner_offline
reference_region_work="$(mktemp -d -t prepomac-reference-regions-XXXXXX)"
python3 APIs/Python/Test_Scripts/Run_Tests.py --exe macOS/PrePoMax/bin/Release/net10.0/PrePoMax.com --work "$reference_region_work" --filter Test_Model_Regions Test_Model_Region_Coverage Test_Selection
reference_full_work="$(mktemp -d -t prepomac-reference-full-XXXXXX)"
python3 APIs/Python/Test_Scripts/Run_Tests.py --exe macOS/PrePoMax/bin/Release/net10.0/PrePoMax.com --work "$reference_full_work"
```

Use the collector's actual headers, expected reports and solver/result
dependencies. Explicit fresh work directories retain passing run reports and
artifacts instead of the runner deleting its default temporary workspace.
Desktop verifiers may require a display/Xvfb, configured native
tools or specific hardware; record those preconditions and outcomes. Reference
commands shown here are real existing commands, but executing them is M00 work,
not a result already claimed by this planning change.

Existing pilot regressions from the trial directory remain:

```bash
python3 scripts/test-web-workspace.py
bash scripts/test-portable.sh
(cd prototypes/VtkJsStreaming/src/client && npm test && npm run test:web)
```

Build prerequisites and current-scope limits are in [ONLINE_PRE_POST.md](ONLINE_PRE_POST.md).
Future differential runners are work items in M00; no nonexistent parity-runner
command is presented as available.
