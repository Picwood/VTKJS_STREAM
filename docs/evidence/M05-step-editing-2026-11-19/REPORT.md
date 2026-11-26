# Browser static step lifecycle — 2026-11-19

Result: bounded static step settings/lifecycle pass the prepared desktop
public-command and external CalculiX comparisons. M05-T02/M05 remain in progress.
[Behavior/use/reproduction](../../M05_STEP_EDITING.md), [machine summary](summary.json).

| Check | Result |
| --- | --- |
| Domain | 3,840 checks passed across en-US/it-IT, including 34 new lifecycle checks |
| Browser | All 11 workflows passed; step title editing, copied/empty creation, duplication, independent force edit, activation, condition replacement, removal, Direct mode and actionable rejection |
| HTTP regression | Full existing workspace suite passed |
| Step HTTP qualification | Lifecycle, atomic invalid edits, stale revisions, PMA reupload, Undo/Redo and stale-result recovery passed |
| Builds | Client/web/probe passed; .NET builds have zero warnings/errors |
| Prepared desktop oracle | Eleven exact domain/materialized-mechanical-state checkpoints |
| External solver | All-node final U1 fingerprints match for all three steps; analytic maxima .001/.002/.002, tolerance 1e-7 |
| Negative controls | Ten detected: five rejected edits, one stale request, four altered model controls |
| Reference | Source/runtime hashes unchanged before/after; settingsSaved=false |
| Candidate | Qualification implementation hashes match current files |

## Lifecycle and comparison

Checkpoints: initial Pull; edit/rename Base; add Next copying prior conditions;
edit only Next's force; duplicate Base; deactivate/reactivate duplicate; replace
duplicate supports/loads from Next; create Empty without copies; remove Empty;
and configure the duplicate in Direct mode. Controls, name/order, active flags,
Direct synchronization, solver/frequency, BC/load data and amplitude links,
field-request masks and history counts match exactly.

The raw desktop import snapshot/export is retained. Public commands then align
its output defaults to the web import's minimal U/S requests and absence of DAT
history requests, before the initial checkpoint. This prepares the same authoring
fixture rather than claiming raw importer/output-request equivalence. New steps
get constructor defaults; duplication preserves the selected step's requests;
existing-target condition copying preserves that target's requests/settings.

Mechanical exports materialize the bounded named-region numeric BOUNDARY/CLOAD
resets and patches using the existing explicit comparison policy. Raw block
differences remain alongside each checkpoint. Complete resets versus equivalent
patches are not reported as raw textual equivalence. Both final decks are solved
unmodified in external CalculiX. The comparison checks the final all-node U1 field
of every step, not every intermediate increment or all stress/other components.
It is a linear-static qualification including Direct mode, not nonlinear parity.

Step settings restoration now orders period before dependent increments and
initial last. This prevents persistence/duplication from silently clipping a
reference-permitted initial increment above the maximum. Portable tests cover
that behavior, period values above constructor defaults, nonlinear sequence guards,
copy independence, retained amplitude links and target controls/output requests,
invalid names/solvers/frequencies and explicit resave. Existing step checks were
updated to test the reference's period limits instead of rejecting permitted
minimum/initial/maximum ordering.

The HTTP runner retains exact bytes/revision on duplicate names, invalid period,
same-step copying, invalid nonlinear sequence and unknown solver rejection; stale
revision rejection also preserves them. Inactive export omits that step. Undo/Redo
restores exact project bytes. Reupload preserves definitions. A later activation
edit clears attached results and Undo restores them.

The browser workflow uses step-title navigation, dynamic mode fields, explicit
copy counts and independent force values. It verifies mesh scenes do not reload
for ordinary step edits, and NLGEOM rejection exposes an actionable message with
no accepted revision change. Two owned test hosts respect the existing pilot
workspace admission limit.

## Evidence

Paths from VTKJS_STREAM:

- `artifacts/parity/reference-step-editing-2026-11-19/manifest.json`
- `artifacts/parity/step-editing-2026-11-19-qualified-final/summary.json`
- `inputs.json`: implementation/client/runner/fixture and capture hashes.
- `desktop/`: immutable invocation/report, raw import, prepared initial model and eleven public-command snapshots/exports.
- Stage folders: web PMA/snapshot/export, exact comparison, raw mechanical block differences and logs.
- `solver-desktop/`, `solver-web/`, `solver-comparison.json`: original exports, external logs, FRDs, attached projects and per-step final fingerprints.
- `negative-controls.json`, `result-invalidation.json`, `reopened.json`.
- [Validation input hashes](validation-inputs.json), [domain](domain.log), [browser](browser.log), [HTTP](http.log), [client build](client-build.log).

## Limits and independent reference drift

Full custom controls, defined fields/non-static families, RunAnalysis editing,
reordering, typed IDs/receipts/replay and complete milestones remain open.
Positional user keywords block mutations. NLGEOM deactivation after an active
nonlinear step is explicitly refused because the current exporter cannot faithfully
represent it. Pressure import stays deferred. Durable project storage/restart
recovery is the next release priority.

Three mapped reference sources independently changed since the Nov 18 inventory:
virtual-friction pairing/export share a surface-node helper, and the verifier adds
pairing-diagnostic and contact-menu checks. Their complete diffs were reviewed
against the Nov 18 capture and hashes recorded in the planning adjustments. The
Nov 19 immutable capture includes them; virtual-friction validation remains
not_run and is not qualified by this step work. Historical evidence is retained.
