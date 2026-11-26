# Browser support lifecycle — 2026-11-18

Result: the bounded support editor passes the unchanged desktop public-command
and external CalculiX comparisons. M05-T02 and M05 remain in progress.
[Behavior/use/reproduction](../../M05_SUPPORT_EDITING.md), [machine summary](summary.json).

| Check | Result |
| --- | --- |
| Domain | 3,764 checks passed across en-US/it-IT, including 44 support checks |
| Browser | 9 workflows passed; support lifecycle runs on a separate disposable host to respect the eight-workspace pilot limit |
| HTTP regression | Full existing workspace regression passed |
| Support HTTP qualification | Lifecycle, atomic invalid edits, Undo/Redo, PMA reupload and stale-result invalidation/restoration passed |
| Builds | Client, web host and probe pass; .NET builds have zero warnings/errors |
| Desktop | Nine support domain/mechanical-export checkpoints match exactly |
| External solver | Desktop/browser final exports yield equal all-node U1 fingerprints; expected maximum .0012, tolerance 1e-7 |
| Negative controls | Seven detected: four rejected HTTP operations and three altered snapshot controls |
| Reference | No source/runtime drift before/after; settingsSaved=false in desktop report |
| Candidate | Qualification implementation hashes still match current files |

## Matched lifecycle

The input cube has two displacement supports, one force and a model-level Ramp
amplitude attached to the first support. Public Prepomac boundary commands and
production web edit requests execute nine checkpoints:

1. Initial imported supports.
2. Rename the first support, move it to RIGHT and prescribe .0002.
3. Add Probe with prescribed translations, Free DOFs and a rotational component.
4. Rename Probe.
5. Remove Probe.
6. Create a Fixed U2 hold with other components Free.
7. Remove the hold and add a fixed support.
8. Rename/move that fixed support.
9. Remove it and move the prescribed support back to LEFT.

Raw support kind, name, step, region, all six modes/values, amplitude,
coordinates and active state match. Mechanical definition blocks in the actual
production exports match at every stage. The final prescribed support and force
produce the analytic displacement maximum .0012 in external CalculiX, with exact
all-node U1 fingerprints across desktop and browser exports.

The rotational component has domain/readback coverage. Ordinary solid node-set
CalculiX displacement/rotation exports write translational components; this test
does not numerically qualify rotation. Fixed holds have matching domain/export
coverage, not a numerical history qualification.

The HTTP runner additionally proves rename Undo/Redo, exact project-byte/revision
preservation after four rejected edits, PMA save/reupload, and result invalidation
on a later support change with restoration on Undo. Portable checks prove
independent later steps, preserved inactive state/amplitude links, six-component
resave, case-only rename and invalid support state rejection.

The browser test starts through a BC tree click, edits prescribed/free modes,
retains the imported amplitude, moves/renames/removes/restores a support and
creates a translation Fixed hold. It verifies support edits do not reload the
mesh. Undo/Redo retains the existing explicit scene-restoration behavior. An early
browser run exposed a name-blur form rebuild that could move the Apply button
during a click; creation no longer rebuilds on name blur and the regression passes.
The expanded suite uses two owned test hosts instead of changing the production
admission cap or sharing browser workspaces.

## Evidence

Paths from VTKJS_STREAM:

- `artifacts/parity/reference-support-editing-2026-11-18/manifest.json`
- `artifacts/parity/support-editing-2026-11-18-qualified/summary.json`
- `inputs.json`: runner, fixture, client, implementation and reference-capture hashes.
- `desktop/`: invocation, report, public-command log, nine raw snapshots and exports.
- Per-stage folders: web PMA, raw snapshot/export, exact comparison and logs.
- `solver-desktop/`, `solver-web/`, `solver-comparison.json`: original exports, external process logs, FRDs, attached projects and all-node fingerprints.
- `result-invalidation.json`, `negative-controls.json`, `reopened.json`.
- [Validation source hashes](validation-inputs.json), [domain](domain.log), [browser](browser.log), [HTTP](http.log), [client build](client-build.log).

## Remaining scope

Full activation, support IDs/typed command replay, local-coordinate/equation and
other-region/type editing, amplitude assignment and broader step/load parity
remain open. Imported amplitude and inactive-state preservation do not establish
those authoring features. Positional user keywords block support edits rather
than silently shifting insertion paths. This is a bounded feature qualification,
not complete Prepomac support/static-authoring parity. Pressure import stays deferred.
