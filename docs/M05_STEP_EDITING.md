# Browser static step editor

Implemented 2026-11-19 as a bounded M05-T02 slice. See the
[qualification report](evidence/M05-step-editing-2026-11-19/REPORT.md).
M05/static authoring parity remains open. Pressure import stays deferred.

## Use

Select a step title under **Steps** to open its settings. The Action menu provides:

| Action | Behavior |
| --- | --- |
| Create static step | Append a step; explicitly choose whether to copy the last step's supports/loads; new default output requests |
| Edit static step | Name, NLGEOM, Default/Automatic/Direct increments, solver backend and output frequency |
| Duplicate static step | Append an independent full copy, including controls, active state, supports, loads and output requests |
| Activate / deactivate step | Retain the step in the project; inactive steps are omitted from solver input |
| Replace step supports / loads from another step | Replace both target collections with independent source copies; target settings, active state and output requests remain |
| Remove static step | Remove this step and its child definitions; named mesh regions remain |

Step edits create revisions, invalidate stale results and support Undo/Redo.
PMA save/reopen retains the settings, order, links and collections. Ordinary model
edits retain the loaded mesh/camera; Undo/Redo uses the existing scene-restoration
path. Names remain selected after editing/renaming; duplicate/copy actions select
the resulting target. The last step can be removed and a new sequence created.

Condition copies retain amplitude links and region names. Copies own their
condition objects independently; the named mesh regions/materials/amplitudes are
shared global definitions. Editing a copied force does not change the source
force. Editing a shared amplitude still affects all linked conditions.

## Controls and preservation

Default uses solver-managed increments. Automatic exposes period, initial,
minimum, maximum and increment count. Direct exposes period, initial and count.
Unused values are hidden/disabled and their stored values retained, subject to
the original model setters when changing a period. Solver backends are exported
as selected; the external CalculiX build must provide the chosen backend.
Output frequency supports Default or a custom nonnegative integer. Existing
RunAnalysis/No Analysis flags and unrelated output requests remain preserved.
Full custom step controls and RunAnalysis editing remain open.

Settings require valid names unique ignoring case, finite positive times, and
1–1000000 increments. Used initial/minimum increments cannot exceed the period.
The editor follows Prepomac's stored-value behavior: an initial increment may
exceed the maximum, and minimum/initial/maximum are not silently sorted. Numerical
solver suitability remains model-dependent. Output frequency is bounded to
0–1000000, or the existing Default sentinel. Unknown solvers/types are refused.

NLGEOM cannot be switched off after an earlier active nonlinear step because the
current exporter cannot faithfully represent that transition. Later active
steps must also be marked nonlinear. Configure such a sequence from its last
step backward. The check also covers creation, duplication and activation, so
those actions cannot introduce a misleading flag sequence. Validation failures
leave the project unchanged and return an actionable message in the browser.

Static metadata restoration now applies period before increments and initial
increment last. This prevents setter interactions from clipping valid stored
values on reopen/duplication, including an initial increment above the maximum.
The archive schema did not change.

Positional user keywords block step changes because their insertion paths need
remapping. Defined fields/custom controls/non-static families remain limited by
the existing archive contract. Copying into an existing step intentionally
replaces supports and loads; it does not merge collections or copy output
requests. Reordering, broad analysis/job settings, typed step IDs/receipts/replay
and complete step parity remain open.

## Qualification

Eleven public-command Prepomac checkpoints compare settings, names/order,
activation, independent/copy behavior, support/load amplitude links, output
request variables and materialized mechanical exports. They cover initial,
edited, copied creation, independent force edit, duplication, deactivation,
reactivation, existing-target condition replacement, empty creation, removal and
Direct mode.

The raw desktop import is retained. Before the comparison starts, public output
commands explicitly align its defaults to the web import's minimal U/S requests
and absence of DAT history requests. This is a prepared authoring fixture, not
raw import/output-request parity. Raw solver block diffs are retained; equivalent
complete resets versus patches are compared through the bounded named-region
mechanical-state normalizer. Exports are solved unmodified.

Final desktop/browser exports are solved externally with CalculiX. All-node U1
fingerprints at the final frame of every step match, with analytic maxima
0.001, 0.002 and 0.002. This checks three linear-static steps including Direct
mode; it does not numerically qualify NLGEOM or general analysis behavior.
Portable tests cover the nonlinear-sequence guard, increment ordering/restore,
copy independence and target output/settings preservation. The browser workflow
also checks mode-specific fields, tree navigation, Undo/Redo, copy counts, empty
creation, removal and actionable NLGEOM rejection.

Reproduce from VTKJS_STREAM with fresh output directories:

```sh
python scripts/capture-prepomac-baseline.py --output artifacts/parity/my-step-reference
python scripts/run-step-editing-parity.py \
  --baseline artifacts/parity/my-step-reference/manifest.json \
  --output artifacts/parity/my-step-check
```

The runner needs dotnet, the built desktop runtime, xvfb-run and ccx, and owns its
loopback host. Download your PMA before restarting the local workspace server for
a new build. The next release priority is durable project storage/restart recovery.
