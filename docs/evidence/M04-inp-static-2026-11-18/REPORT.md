# First static-step INP import — 2026-11-18

The first supported static step, initial/in-step displacement supports and
translational concentrated forces now import into the portable project and survive
PMA save/reopen. Unsupported step/procedure settings receive no fabricated default
analysis. Additional steps, amplitudes and histories remain reported as skipped.
See the [contract and boundaries](../../M04_INP_STATIC_STEPS.md).

| Check | Outcome |
| --- | --- |
| CalculiX and Abaqus-style step/settings/support/force fixtures | Exact match with Prepomac |
| Exported STEP/STATIC/BOUNDARY/CLOAD/END STEP subsets | Exact match in both fixtures |
| Time-period, free-DOF, force and exported-force corruptions | All eight detected |
| Invalid import through real HTTP | Rejected; project bytes and revision unchanged |
| PMA reopen | Imported material/section/node-set identities retained |
| Both linear cube exports solved externally with CalculiX | U1 fingerprints match exactly |
| Analytic maximum displacement | 0.001, absolute tolerance 1e-7 |
| Portable checks across en-US/it-IT | 3,598 passed |
| Real HTTP regression and six browser workflows | Passed |
| Web and client production builds | Passed |

The desktop differential compares names, nonlinear/perturbation flags, maximum
increments, incrementation mode, time controls, all constrained/free displacement
components, physical region node IDs and per-node force components. Every option
and row token in the selected mechanical export blocks is compared exactly. No
raw differences are accepted or numerically tolerated within that scope. Output
request blocks and unrelated model definitions are outside this comparison.

The same installed CalculiX executable solves both linear exported decks. Each
FRD attaches through the normal HTTP results path and is read by the production
result reader. The complete all-node U1 fingerprint hashes and catalogued values
match, as well as the analytic maximum. The nonlinear formatting fixture is not
part of this numerical solve comparison. General solver or nonlinear parity is
not claimed.

Portable tests additionally cover model-level initial ENCASTRE, numeric-node
regions, source/default step names, larger valid increments, unsupported procedures,
amplitudes/moments/transforms, missing regions, additional histories, malformed
records and structural STEP errors. Initial support handling and larger increments
are local extensions outside the desktop differential. Browser import of the
original complete cube deck verifies two initial supports and its in-step force.
Original output requests are reported as skipped; minimal displacement/stress FRD
outputs are generated for supported imported steps.

## Reproducibility

Reference capture: `artifacts/parity/reference-inp-static-2026-11-18/manifest.json`.
Qualified run: `artifacts/parity/inp-static-2026-11-18-qualified-final/`.
Source/runtime hashes are checked before and after the run. The reference adapter
reads the existing Prepomac model and exports through public `export_to_calculix`.
Root production code and original tests were not modified. Earlier successful runs
remain historical local artifacts.

Each fixture subdirectory retains reference/web snapshots, exported mechanical
blocks, raw comparisons, import reports, atomic-refusal controls and reference
invocation/report/logs. The linear fixture also retains solver logs and the
[solver comparison](static-step-calculix/solver-comparison.json).
See [negative controls](negative-controls.json), [run summary](run-summary.json),
[domain](domain.log), [HTTP](http.log), [browser](browser.log) and [hashes](summary.json).
Native input/FRD/PMA fixtures remain under the qualified artifact directory.

The current capture also contains independently extended FATLAB/Octave and steerer
preload validators. Their changes were reviewed against the Nov 17 capture and
recorded in the source registry; their reference status remains not_run. This
static-import work does not qualify those extensions or close M00/M04/M05. Multiple
steps/inheritance, broader loads, durable ownership, reporting and complete
original-script parity remain open. Browser checks use software WebGL.
