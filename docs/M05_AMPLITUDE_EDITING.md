# Browser amplitude editing and assignment

Implemented 2026-11-18 as bounded M05-T02/M08-T01 slices. See the
[qualification report](evidence/M05-amplitude-editing-2026-11-18/REPORT.md).
The full milestones remain open. Pressure import remains deferred.

## Use

Expand **Amplitudes** in the model tree and select a curve to edit it. The Action
menu also offers **Create tabular amplitude**, **Edit amplitude**, **Rename
amplitude**, **Remove unused amplitude** and **Assign amplitude**.

The editor accepts one time/value pair per row, with comma, whitespace or tab
separators. Paste two numeric columns directly into the row editor. Invariant
numbers and Fortran D exponents are accepted. A live curve preview applies the
time/value shifts; invalid rows or non-increasing times disable Apply. Choose
**Step time** or **Total time** explicitly. Values are relative multipliers.

**Assign amplitude** selects the static step, displacement support or nodal force,
and curve. **Default** detaches a curve and restores the solver's default
variation. Assignments change only that condition in that step. Editing a shared
curve changes every condition still linked to it. Step-time holds materialized
by INP import remain independent values unless explicitly reassigned; editing a
curve does not reconstruct their history again.

Renaming preserves and updates links across the model. The unused-removal action
shows dependents and refuses deletion while any condition references the curve.
Detach/reassign conditions first. Imported curve active state is preserved;
assignment offers active curves and Default. Full activation controls remain open.

Changes create revisions, clear stale results and support Undo/Redo. PMA
save/reopen retains tables, shifts, time bases and links. Curve edits/assignments
keep the loaded mesh scene and camera. Switching between related amplitude
actions keeps the selected curve. Detail requests are cancelled on editor changes
and cannot overwrite a different editor.

## Scope and limits

- Relative piecewise-linear tabular curves; StepTime/TotalTime; finite SHIFTX/SHIFTY.
- 1–4000 points per edited curve, 1000 curves and 100000 total points.
- Finite pairs, nonnegative strictly increasing times; shifted times must remain
  finite/increasing and shifted values finite. No silent sorting or clamping.
- Valid unique names up to 80 characters; Default is reserved. Existing names
  resolve case-insensitively and links retain the canonical name.
- New assignments cover real 3D static named-node-set displacement/rotation
  supports without Fixed holds, and nodal CLoad forces. Other load/support families,
  2D/complex workflows and broader analyses remain outside the assignment editor.
- Non-tabular curve forms, arbitrary scaling/smoothing/normalization and full
  curve activation remain outside this slice. Positional user keywords block
  mutations because insertion paths/references require remapping.

Renames repair supported boundary, load and defined-field amplitude references,
including additional thermal coefficient/emissivity link slots when present in
the model. New thermal assignment/analysis is not qualified by this feature.
Existing archive/model support remains authoritative; no schema change was needed.

Workspace summaries contain point counts and dependents, not full curve arrays.
Opening an editor reads its table through the owned, revision-tagged
`GET /api/workspace/amplitude?name=...` endpoint using the cached project model.
Curves above the editor limit remain preserved with an explicit explanation.
The detail API returns copies of point arrays.

## Qualification and reference differences

Ten desktop public-command checkpoints compare table data, shifts, time bases,
step controls, condition values and links exactly. Exported amplitude definitions
also match exactly. Effective mechanical export state is compared after applying
bounded named-region BOUNDARY/CLOAD resets and patches. Raw block differences are
retained: generated support names can cause a full reset where the desktop writes
an equivalent patch. The original decks are solved unmodified; exports are not
rewritten for the comparison.

The unchanged desktop rename command leaves condition links pointing at the old
curve name. The raw rename snapshot and its six differences are saved as a known
mismatch. The editing oracle then explicitly reassigns those six conditions using
public commands. Our rename performs that repair atomically. Unused deletion is
compared; refusal of used deletion is an explicit preservation guard.

Both final exports are solved externally with CalculiX. All-node U1 fingerprints,
steps, increments, times and statistics match for every one of twelve emitted
frames across three nonlinear-static steps. This does not establish general
nonlinear, thermal, Abaqus-solver or complete amplitude/API parity.

The browser workflow creates/previews/edits a curve, assigns support and force,
renames and checks repaired links, guards used removal, removes/restores an unused
curve, validates rows and changes editor during a delayed table request. Domain
and HTTP checks cover persistence, independent assignments, atomic failure,
result invalidation/restoration, reference integrity and ownership.

Reproduce from VTKJS_STREAM with fresh output directories:

```sh
python scripts/capture-prepomac-baseline.py --output artifacts/parity/my-amplitude-editor-reference
python scripts/run-amplitude-editing-parity.py \
  --baseline artifacts/parity/my-amplitude-editor-reference/manifest.json \
  --output artifacts/parity/my-amplitude-editor-check
```

This needs dotnet, the built desktop runtime, xvfb-run and ccx. The test runner
owns its disposable loopback host. Download your current PMA before restarting
the local workspace server to use a new build. [Static step editing](M05_STEP_EDITING.md) now provides settings, duplication,
activation/removal and explicit copying of conditions. Durable project
storage/restart recovery is the next release priority.
