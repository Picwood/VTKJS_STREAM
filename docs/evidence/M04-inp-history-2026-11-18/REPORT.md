# Bounded static-history import — 2026-11-18

Result: supported history slice passes the desktop **editing** and external
CalculiX oracles for both explicit source dialects. M04-T01 and M04 remain in
progress. [Machine summary](summary.json); [behavior and reproduction](../../M04_INP_STATIC_HISTORIES.md).

| Check | Result |
| --- | --- |
| Portable characterization | 3,644 checks passed, including en-US/it-IT execution |
| Browser | 7 workflows passed; new history case selects Abaqus, verifies upload header, four step memberships, tree labels and rendered mesh |
| HTTP | Full workspace regression passed, including history state and atomic rejection of unknown dialect/invalid OP |
| Client/server/probe build | Passed; .NET builds have zero warnings/errors |
| Desktop editing comparison | Both explicit dialect imports match effective node/DOF supports, summed forces and retained step controls |
| Solver comparison | Original source, desktop editor export and browser export match all-node U1 fingerprints at the end of all four steps, in both dialect runs |
| Analytic maxima | 0.001, 0.001, 0.003, 0; absolute tolerance 1e-7 |
| Negative controls | 12 detected across two dialect runs |
| Immutable reference capture | No source/runtime drift before/after qualification; settingsSaved=false for all three desktop invocations |

Artifacts from the VTKJS_STREAM root:

- `artifacts/parity/reference-inp-history-2026-11-18/manifest.json`
- `artifacts/parity/inp-history-2026-11-18-qualified-final/summary.json`
- `desktop-editor/`: public command invocation, desktop report, raw/effective model and unmodified solver export.
- Each `calculix/` and `abaqus/`: raw desktop import/report/diffs, browser snapshot/export, effective comparison, three external-solver runs with FRD uploads and per-step U1 fingerprints, solver comparison.
- `inputs.json`: hashes of implementation, runner, fixtures and reference capture.
- [Validation input hashes](validation-inputs.json), [domain log](domain.log), [browser log](browser.log), [HTTP log](http.log), [client build](client-build.log).

## What is compared

The source decks contain Load, Hold (no conditions), Increase (replace inherited
force then add a same-step contribution), and Release (empty CLOAD,OP=NEW).
They deliberately share common syntax; their explicit dialect headers differ.
Portable checks separately exercise mixed Abaqus resets, CalculiX first-card
resets, numeric-node reuse, zero forces, partial support replacement, independent
step copies, archive persistence, ambiguous aliases, unsupported-step barriers,
mesh changes, nonlinear flags and malformed definitions.

Desktop editing starts from the immutable first-step fixture. Public commands
copy supports/loads to subsequent steps, change the force to the effective sum and
remove it for release. Time controls, flags and solver are explicit. Effective
snapshots expand regions to node/DOF values and sum force contributions; object
names/grouping do not define equivalence. Every physical condition remains in the
comparison. All source/export files are retained and solved unmodified.

The raw desktop INP reader does **not** reconstruct the same inherited state.
Both raw comparisons contain four differences, retained under
`desktop-raw-differences.json` with `passed=false`. These known mismatches are
not folded into a raw-import parity pass. The supported behavior is checked
against desktop editing and actual CalculiX propagation instead.

Negative controls cover lost inherited support, accumulated replacement, dropped
same-step addition, ignored reset, unknown dialect and malformed OP. Invalid
imports retain both revision and exact project bytes. PMA reupload preserves the
four-step history. Numeric regions have characterization coverage rather than
this named-region desktop/solver fixture.

An earlier local qualification attempt stopped when desktop-created steps picked
Pardiso from settings and the installed ccx lacked that library. The final adapter
selects Default explicitly; the final artifact directory above is authoritative.
The source/reference solver decks themselves are not rewritten to pass.

## Limits and next work

Only final U1 fields of this linear solid cube are externally compared. There is
no Abaqus solver run, general nonlinear-history equivalence, full INP-reader
parity or complete milestone claim. Unsupported conditions remain reported;
unsupported/incomplete histories prevent later dependent steps from importing.
Amplitudes, distributed pressure histories, general alias remapping, contact
histories, broader procedures and transformed/multiple instances remain open.
