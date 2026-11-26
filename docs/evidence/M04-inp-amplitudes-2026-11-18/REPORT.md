# Relative tabular INP amplitudes — 2026-11-18

Result: the bounded amplitude slice passes the desktop editing and external
CalculiX comparisons. M04-T01/M04 remain in progress.
[Behavior and reproduction](../../M04_INP_AMPLITUDES.md), [machine summary](summary.json).

| Check | Result |
| --- | --- |
| Domain | 3,720 characterization checks passed, including en-US/it-IT execution |
| Browser | 8 workflows passed; new case selects Abaqus, imports a total-time history, expands Amplitudes and verifies linked solver input |
| HTTP | Full regression passed, including amplitude export and atomic malformed-curve rejection |
| Client/server/probe builds | Passed; .NET builds have zero warnings/errors |
| Desktop editing | Exact tables, shifts, time bases, step controls, supports, forces and amplitude/reference links match for both cases |
| External solver | Source, desktop export and browser export match all-node U1 fingerprints for every emitted frame in each case |
| Frames | 12 per case, four in each of three steps; two cases, six external solves |
| Negative controls | 12 detected |
| Reference capture | Source/runtime hashes unchanged before/after; settingsSaved=false in both desktop reports |
| PMA | Download/reupload preserves all compared amplitude and history definitions |

## Cases and oracle

The CalculiX step-time case uses a piecewise-linear curve with nonzero SHIFTX
and SHIFTY. Both a prescribed displacement and concentrated force use that curve.
Hold has no condition cards: inherited actual endpoint values are held, without
replaying the curve. Reload explicitly reuses it with an increased force.

The Abaqus case explicitly uses DEFINITION=TABULAR, VALUE=RELATIVE and
TIME=TOTAL TIME. Its inherited conditions continue to follow the total-time curve
through Hold; Reload retains that time base with its new reference values.

The unchanged desktop opens each first-step fixture. Public step commands copy
the conditions to Hold and Reload. For the step-time Hold, public replace commands
set the expected held values and Default amplitude. Reload explicitly reapplies
Pulse. Time controls, flags and solver choice are explicit. Tables, links and
reference magnitudes are compared directly; names/grouping are not normalized
away in these fixtures. This is an editing oracle, not a claim that the raw
desktop reader reconstructs all omitted histories.

The complete original source, desktop export and browser export are solved
unmodified by external CalculiX. Nonlinear-static controls produce intermediate
frames, allowing curve shapes and cross-step holds to be checked throughout the
history. Every emitted frame's step, increment, time, all-node U1 hash, samples
and statistics match. The source solver emits the existing unsupported STEP NAME
warnings; complete logs are retained. No curve data or solver decks are rewritten
to pass. No Abaqus solver was run.

Negative controls detect wrong time base, changed ordinate, missing force link,
missing support link, wrong held magnitude and nonfinite curve rejection in each
case. Rejected HTTP imports retain exact project bytes and revision. Portable
checks cover missing/unsupported curves, skipped-card reset semantics, shifts,
interpolation/endpoint continuation, numeric/locale handling, persistence,
ambiguous trajectories and initial/history-level amplitude barriers. Later
redefinitions cannot silently reuse an earlier curve.

## Evidence

From the VTKJS_STREAM root:

- `artifacts/parity/reference-inp-amplitudes-2026-11-18/manifest.json`
- `artifacts/parity/inp-amplitudes-2026-11-18-qualified/summary.json`
- `inputs.json`: implementation, runner, fixture, client and capture hashes.
- `step/` and `total/`: desktop invocations/reports/models/exports, browser model/export, reopened model, exact comparison, source/desktop/browser solver inputs/logs/FRDs, uploaded projects, all-frame fingerprints and solver comparisons.
- `negative-controls.json`: individual outcomes.
- [Validation source hashes](validation-inputs.json), [domain](domain.log), [browser](browser.log), [HTTP](http.log), [client build](client-build.log).

## Limits

Only relative tabular model-level curves and supported static BOUNDARY/CLOAD
references are qualified. Other curve forms/modifiers, initial amplitude-bearing
supports and history-level definitions are explicitly skipped/reported with
dependency barriers. General overlapping aliases remain bounded. Full curve
editing in the browser is pending. This is not general nonlinear behavior,
Abaqus solver qualification, complete analysis-deck import or milestone completion.
Distributed pressure import with verified surface mapping remains next.
