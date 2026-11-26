# Browser support editing

Implemented 2026-11-18 as a bounded M05-T02 slice. See the
[qualification report](evidence/M05-support-editing-2026-11-18/REPORT.md).
M05-T02 and M05 remain in progress; this does not complete static authoring parity.
Pressure import remains deferred.

## Use

Expand **Steps → your step → BCs** and select a fixed or displacement/rotation
support. The support opens in **Edit support**. You can change its name and node
set, and edit the six component modes of a displacement/rotation support.
Alternatively choose an action from the preprocessing Action menu:

- **Create fixed support**: all supported DOFs constrained to zero.
- **Create displacement / rotation support**: specify U1, U2, U3, UR1, UR2 and UR3.
- **Edit support**, **Rename support**, or **Remove support**: operate on one selected step/name.

| Mode | Meaning |
| --- | --- |
| Free | DOF is unconstrained; no numeric value is submitted |
| Prescribed | Finite value, including zero; translations use model length units and rotations radians |
| Fixed | Holds a translation at its current value; available for U1–U3, and may only coexist with Free components |

These modes preserve Prepomac's distinction between prescribed zero and a Fixed
hold. Rotations use Prescribed 0 to constrain them; Fixed mode is not available
for rotations. At least one component must be constrained. Ordinary solid mesh
nodes have no rotational DOFs; retaining a rotational component in the model does
not create one. The existing CalculiX node-set exporter writes translational
components for displacement/rotation supports. Reference-point/beam/shell
rotational workflows are outside this slice.

Existing supports keep their type, active state, amplitude link and other retained
metadata. Imported amplitude links are shown beside the editor, and remain
attached when values/region/name change. [Amplitude editing and assignment](M05_AMPLITUDE_EDITING.md) is now available
through the Action menu. To change a support's type, explicitly create the new type and remove
the old support. Edits affect the selected step; later materialized steps are
independent and are not silently updated.

Each edit creates a project revision, clears stale results and supports Undo/Redo.
Save/reopen retains the modes and links. Model edits keep the current mesh scene
and camera; Undo/Redo follows the existing scene restoration path. The selected
support follows a rename. Names must be valid and unique ignoring case within a
step. New/changed regions must be existing nonempty node sets.

## Scope and preservation

Numeric real 3D static supports on named node sets have full component editing in
this slice. Local-coordinate and equation-based supports show an explicit
read-only explanation rather than losing their definitions. Non-node-set regions,
2D/complex cases, other support types, distributions and full activation controls
remain outside this editor. Supported fixed/displacement supports can be renamed
or removed through their explicit actions; positional user keywords block these
edits because insertion paths need remapping. No archive format change was needed.

The application validates six explicit mode/value pairs for a displacement/
rotation edit. JSON uses modes with null values for Free/Fixed, never JSON NaN or
Infinity. Invalid modes, missing/nonfinite prescriptions, fixed rotations,
Fixed/prescribed mixtures, all-free supports, duplicate names and unknown regions
are refused before committing a revision. Component edits preserve region and
step references through the existing production model and archive writer.

The generic revision-checked edit route carries these operations. Full persistent
support IDs, typed command receipts/replay and broader M01/M05 gates remain open.

## Tests

The unchanged Prepomac runtime and public boundary commands execute nine matching
checkpoints: initial, edited/moved/renamed, added with rotational components,
renamed, removed, Fixed hold, fixed support, moved/renamed fixed support, and final
prescribed support. Raw support modes/values/links/active state/regions and
mechanical solver-definition blocks are compared exactly at each checkpoint.

The final desktop and browser exports are solved externally with CalculiX. The
linear cube combines a 0.0002 prescribed translation with a total force of 1 and
E=1000, nu=0. All-node U1 fingerprints match and the maximum is 0.0012. A later
support edit clears the attached results; Undo restores them. This does not
numerically qualify rotation, Fixed-hold history or general nonlinear support
behavior.

Portable tests cover independent steps, preserved amplitude/active state, six
components, archive resave and atomic invalid edits. HTTP qualification also
checks rejected revisions/bytes, PMA reupload, Undo/Redo and negative comparison
controls. Browser coverage edits through the tree, changes Free/Prescribed modes,
creates a Fixed hold, renames/removes/restores a support and verifies no scene
reload from edits. Creation does not rebuild component fields on name blur.

Reproduce from VTKJS_STREAM using fresh output directories:

```sh
python scripts/capture-prepomac-baseline.py --output artifacts/parity/my-support-reference
python scripts/run-support-editing-parity.py \
  --baseline artifacts/parity/my-support-reference/manifest.json \
  --output artifacts/parity/my-support-check
```

This needs dotnet, the built desktop runtime, xvfb-run and ccx. Browser tests use
two disposable loopback hosts to respect the pilot's eight-workspace admission
limit while keeping contexts isolated. Production admission limits are unchanged.
Download your current PMA before restarting the local workspace server for a new
build. Amplitude editing/assignment is implemented; [static step settings/lifecycle](M05_STEP_EDITING.md) is implemented as a bounded slice.
