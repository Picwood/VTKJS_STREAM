# M05 Static-Solid Authoring & M06 External-Solver Post-Processing (R1)

Date: 2026-11-26

This document summarizes the M05 static-solid authoring and M06 external-solver handoff / core post-processing implementation for the PrePoMax browser workspace.

## M05 — Static-solid authoring

### Backend application services (`portable/PrePoMax.Application`)
- **Materials (`ProjectMaterials.cs`)**: Elastic + optional constant Density editing (`SaveElasticDensityCopy`), Plasticity (`Isotropic`, `Kinematic`, `Combined` hardening with tabular yield-stress / plastic-strain rows: `SavePlasticityCopy`, `RemovePlasticityCopy`, `ListPlasticity(FeModel)`).
- **Mechanical loads & supports (`ProjectLoads.cs`, `ProjectPressures.cs`, `ProjectGravity.cs`, `ProjectCentrifugal.cs`, `ProjectSupportEditing.cs`)**:
  - Distinct per-node concentrated force (`CLoad`), total-force surface traction (`STLoad`), reference-point force (`CLoad` on `ReferencePointName`), uniform element-surface pressure (`DLoad`), density-backed gravity (`GravityLoad`), and 3D centrifugal (`CentrifLoad`).
  - Rename, active/inactive toggling, and removal with atomic validation.
  - Active/inactive support toggling (`boundary-active`).
- **Reference points (`ProjectReferencePoints.cs`)**: Coordinate-defined 3D reference points (`AddCopy`, `SaveCopy`, `RenameCopy`, `RemoveCopy`) with reference repair across `RigidBody`, `CLoad`, `BoundaryCondition`, and `HistoryOutput`, plus guarded removal while referenced.
- **Constraints (`ProjectConstraints.cs`)**: `Tie` (distinct master/slave surfaces, optional position tolerance, adjust flag), `RigidBody` (reference point + node set or surface), and `SurfaceSpring` (surface, stiffness-per-area flag, `K1/K2/K3`), plus rename, active/inactive toggle, and removal.
- **Contacts (`ProjectContacts.cs`)**:
  - `SurfaceInteraction` (pressure–overclosure `Hard`/`Linear`/`Exponential`/`Tabular`/`Tied`, optional `Friction` coefficient & stick slope, preserving any existing thermal `GapConductance`), rename with `ContactPair` link repair, and guarded removal.
  - `ContactPair` (`SurfaceToSurface` / `NodeToSurface`, `SmallSliding`, `Adjust`, `AdjustmentSize`, master/slave surfaces), rename with `ContactHistoryOutput` link repair, active/inactive toggle, and guarded removal.
- **Static outputs (`ProjectFieldOutputs.cs`, `ProjectHistoryOutputs.cs`)**: Nodal/Element/Contact field outputs and Nodal/Element/Contact/Section history outputs with create, edit, duplicate, active/inactive toggle, propagate to subsequent static steps, and remove.
- **Model Explorer metadata (`ProjectModelTree.cs`)**: Advertises `creator` and `editor` keys for `reference-point`, `constraint`, `interaction`, `contact-pair`, `field-output`, `history-output`, and all load/material/section/region branches while preserving the required PrePoMax hierarchy.

### Browser workspace UI (`prototypes/VtkJsStreaming/src/client`)
- **2-pane PrePoMax-style workspace + contextual editing** (`workspace.html`, `workspace.css`, `workspace.ts`, `treeActions.ts`, `staticAuthoringEditor.ts`, `symbols.ts`):
  - Removed the permanent right sidebar and global 35-item action dropdown.
  - Added inline `+` create buttons, right-click / `⋯` contextual menus, double-click editing, bottom-left Selected Object Inspector card, and non-modal draggable floating editor cards illustrated with PrePoMax-inspired SVG symbols.

## M06 — External-solver handoff & core post-processing

### Backend services & HTTP API (`ProjectHandoff.cs`, `ProjectExternalResults.cs`, `ProjectResults.cs`, `ProjectHistoryResults.cs`, `Workspace.cs`, `Program.cs`)
- **Immutable handoff manifest & ZIP bundle**:
  - `GET /api/workspace/handoff/manifest` — returns revision, `InputFileName`, `InputSha256`, `InputBytes`, `UnitSystem`, mesh counts, active step summary, and explicit provenance note.
  - `GET /api/workspace/download/handoff` — streams `analysis-r{rev}-handoff.zip` containing `analysis-r{rev}.inp`, `handoff-manifest.json`, and `README.txt` with `X-Input-Sha256` header; persists `LastHandoff` durably on the project manifest (`DurableProjectStore.cs`).
- **FRD + DAT upload & standalone FRD opening**:
  - `POST /api/workspace/results` — validates FRD mesh compatibility and stores managed `result-frd` artifact.
  - `POST /api/workspace/results/dat` — validates DAT history records via `DatFileReader.Read` while preserving existing FRD fields and stores managed `result-dat` artifact; corrupt/empty DAT fails atomically (HTTP 400).
  - `POST /api/workspace/import` with `X-File-Extension: .frd` — opens standalone static FRD results (`ProjectExternalResults.OpenStandaloneFrdCopy`) directly into an inspectable 3D workspace preserving exact source node/element IDs.
- **Field summary & node probe**:
  - `GET /api/workspace/results/summary?field={i}` — returns exact `Minimum`/`Maximum` with node IDs, `Mean`, `Units`, `ValueCount`, and SHA-256 fingerprint.
  - `GET /api/workspace/results/probe?field={i}&nodeId={id}&scale={s}` — returns scale-independent physical scalar value, displacement vector `(U1, U2, U3)`, undeformed `(x, y, z)`, and deformed `(x + s*U1, y + s*U2, z + s*U3)` coordinates.
- **Raw DAT histories & delimited export**:
  - `GET /api/workspace/results/histories` — lists set/field/component/unit/sample catalog.
  - `GET /api/workspace/results/history?set=...&field=...&component=...` — returns sorted time-aligned table.
  - `GET /api/workspace/results/history/export?set=...&delimiter=comma|semicolon|tab` — downloads CSV/semicolon/TSV.

### Browser Results UI (`resultsHistory.ts`, `workspace.html`, `workspace.ts`)
- Export footer includes both `Export CalculiX input` and `Download handoff bundle (.zip)`.
- Results Explorer shows FRD + optional DAT upload controls, durable handoff SHA-256 & provenance status card, quick deformation scale presets (`0×`, `1×`, `10×`, `100×`), Field Extrema & Node Probe card, clickable DAT history catalog, and a non-modal floating **History Result** card with multi-series SVG X–Y plot, aligned numeric table, and CSV/TSV export.

## Remaining explicit parity boundaries
- Symbolic parameter/equation readback and positional user-keyword insertion/remapping (`M05-T04`) remain open for future work; numeric values and existing preservation guards remain enforced.
- Formal desktop Prepomac reference-oracle differential comparisons against `Test_Model_Constraints.py`, `Test_Model_Interactions.py`, `Test_Model_Outputs.py`, `Test_Analysis.py`, and `Test_Result_History_Outputs.py` remain tracked as open `in_progress` gates until executed against the desktop host.
