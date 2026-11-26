# Browser amplitude authoring — 2026-11-18

Result: bounded relative tabular amplitude authoring and support/nodal-force
assignment pass the desktop command-oracle and external CalculiX comparisons.
M05-T02/M08-T01 and their milestones remain in progress.
[Behavior/use/reproduction](../../M05_AMPLITUDE_EDITING.md), [machine summary](summary.json).

| Check | Result |
| --- | --- |
| Domain | 3,806 checks passed across en-US/it-IT; 42 added amplitude-editor checks |
| Browser | All 10 workflows passed; authoring cases use their own disposable host within the eight-workspace cap |
| HTTP regression | Full existing suite passed |
| Amplitude HTTP qualification | Creation/edit/rename/assignment/removal, detail reads, atomic rejection, PMA reopen, Undo/Redo and stale-result recovery passed |
| Builds | Client, web and probe passed; .NET builds have zero warnings/errors |
| Desktop command oracle | Ten matching domain, exported-curve and materialized mechanical-state checkpoints |
| External solver | All-node U1 fingerprints match at all 12 emitted frames across three nonlinear-static steps |
| Negative controls | Seven detected: four rejected HTTP operations and three altered model controls |
| Reference | Source/runtime hashes unchanged before/after; settingsSaved=false |
| Candidate | Qualification implementation hashes match current files |

## Compared lifecycle

The immutable cube fixture explicitly defines supports/forces in each of three
steps, avoiding the previously documented raw-reader inheritance gap. A shifted
Pulse amplitude is initially linked to both displacement support and nodal force.
The unchanged desktop runtime/public commands and real web edit route perform:

1. Read the initial curves/conditions.
2. Create Browser-ramp with a shifted step-time table.
3. Assign it to Load's displacement support.
4. Assign it to Load's nodal force.
5. Assign both conditions in the remaining steps.
6. Edit the shared table, shifts and TotalTime basis.
7. Rename it and retain all six condition links.
8. Detach the first support to Default.
9. Reattach it.
10. Remove the now-unused original Pulse curve.

Tables, shifts, time bases, step controls, condition reference values and links
match exactly at every checkpoint. Exported AMPLITUDE definitions match exactly.
The mechanical export comparison materializes the fixture's named-region numeric
BOUNDARY/CLOAD resets, patches and inherited state. Raw mechanical block diffs are
retained separately; generated support names can cause complete resets where the
desktop writes equivalent patches. Neither input is rewritten before solving.
This normalization is bounded to these supported named-region numeric exports;
it is not a general INP equivalence parser or arbitrary amplitude-history proof.

The raw desktop amplitude rename leaves six links pointing at the old name. Its
raw snapshot and six differences are retained as a **known mismatch**, not a raw
rename parity pass. The desktop oracle explicitly repairs the six links through
public boundary/load replace commands. Our rename repairs them in one revision.
Unused removal matches the desktop; used-removal refusal is an explicit
preservation guard against dangling references.

Both final exports run unmodified in external CalculiX. Each emits four frames
per step, twelve total. All-node U1 hashes, times, steps, increments, statistics
and samples match. There is no analytic maximum claim for this nonlinear case,
no Abaqus solver run and no general nonlinear/thermal qualification.

## Guards and browser behavior

The HTTP runner rejects used removal, duplicate times, a reserved name and an
unknown curve without changing project bytes/revision. Anonymous curve-detail
access is rejected. PMA reupload preserves all compared definitions. Rename
Undo/Redo restores exact project bytes. Editing the curve clears attached results;
Undo restores them. Altered ordinate, time basis and support-link controls are
detected by the comparator.

Portable checks cover canonical name resolution, independent assignments, curve
read-copy isolation, reference repair, case-only rename, inactive-state
preservation, guarded removal, resave and malformed definitions. Assignment
cannot reinterpret a surface traction as a nodal force.

The browser workflow creates/previews/edits a curve, assigns support and nodal
force, checks renamed links/dependents, blocks used removal, removes/restores an
unused curve, validates time rows, and changes editor during a delayed detail
read. Stale detail data does not overwrite the new editor. Summary DTOs retain
point counts; tables load only when opened. Model edits do not reload the mesh.
A regression also checks that switching related amplitude actions keeps the
selected curve rather than silently selecting the first curve.

## Evidence

Paths from VTKJS_STREAM:

- `artifacts/parity/reference-amplitude-editing-2026-11-18/manifest.json`
- `artifacts/parity/amplitude-editing-2026-11-18-qualified/summary.json`
- `inputs.json`: implementation/client/runner/fixture and capture hashes.
- `desktop/`: invocation/report/public-command log, ten snapshots and exports, plus raw rename snapshot without exporting its dangling links.
- Each stage folder: web PMA/snapshot/export, effective comparison, raw mechanical export differences and logs.
- `renamed/raw-desktop-rename-differences.json`: six unrepaired-link differences.
- `solver-desktop/`, `solver-web/`, `solver-comparison.json`: exact exported inputs, external logs, FRDs, attached projects and all-frame fingerprints.
- `negative-controls.json`, `reopened.json`, `result-invalidation.json`.
- [Validation source hashes](validation-inputs.json), [domain](domain.log), [browser](browser.log), [HTTP](http.log), [client build](client-build.log).

## Remaining scope

Other curve forms/modifiers, full activation, other assignment/analysis families,
thermal workflows, typed amplitude IDs/receipts/replay and full milestones remain
open. Positional user keywords block mutations. Pressure import remains deferred.
Static step settings/lifecycle are the next authoring slice.
