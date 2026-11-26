# INP static histories

Implemented 2026-11-18 as another bounded M04-T01 slice. This extends the
[first-step importer](M04_INP_STATIC_STEPS.md). M04 and complete INP parity remain
open. Qualification and raw desktop differences are retained in the
[evidence report](evidence/M04-inp-history-2026-11-18/REPORT.md).

## Import contract

Choose **CalculiX** or **Abaqus** under **INP history rules** in Open / import.
CalculiX is the default. The HTTP upload accepts `X-Inp-History-Dialect: Calculix`
or `Abaqus`; an unknown value rejects the import without changing the project.
The setting controls source history interpretation; export remains CalculiX.

Supported sequential STATIC steps retain their own names, increments and periods.
Supports and translational concentrated forces are materialized into independent
step objects, so later edits do not modify earlier steps. PMA save/reopen and
production export retain those effective conditions.

| Input | Imported behavior |
| --- | --- |
| No BOUNDARY/CLOAD in a later step | Prior conditions carry forward |
| BOUNDARY, OP=MOD (or omitted OP) | Redefined DOFs replace previous values for that region; other DOFs carry |
| CLOAD, OP=MOD (or omitted OP) | First redefinition of a region/DOF replaces inherited contributions; further contributions in the same step add |
| OP=NEW on the first card of a type | Clears that type before adding new rows; an empty card clears it entirely |
| Later OP=NEW cards, CalculiX | Do not reset again; the first card determines reset behavior |
| OP modes, Abaqus | All cards of one type must consistently declare NEW or MOD; mixed modes skip the step |
| Numeric node region | One owned node set is reused across steps |
| NLGEOM omitted | Carries the prior flag; explicit deactivation after YES is skipped because the exporter cannot represent it faithfully |

Changing a named region through a different overlapping alias is deliberately
bounded. Inherited force aliases sharing a node/DOF, or overlapping boundary
aliases with conflicting values, skip the affected step. Same canonical region
names and repeated numeric node IDs are supported. Case-insensitive region-name
resolution remains available. General physical-node remapping across aliases is
pending; CalculiX and Abaqus do not have identical alias-history rules.

The later [tabular-amplitude slice](M04_INP_AMPLITUDES.md) adds model-level curves,
condition links and the distinct step-time/total-time propagation rules.

## Unsupported histories

Unsupported procedures, coordinate transformations, mesh changes/restarts inside
a step, ambiguous aliases and inconsistent Abaqus resets skip the affected step.
Later dependent steps are also skipped and reported. A supported step containing
unsupported condition blocks retains its supported subset and a visible report;
its incomplete state cannot seed later steps. No default static step substitutes
for a declared unsupported history. Review the report before solving.

Non-tabular/history-level amplitudes, distributed pressures, moments, other procedures, contact history,
general assemblies and original output requests remain outside this slice.
Minimal U/S FRD output is generated. Step-level mesh cards cannot alter the global
mesh. Bounds: 1,000 steps, 1,000 blocks per step, 10,000 condition rows/materialized
conditions per step and 100,000 materialized conditions across the history. Input,
include and mesh limits remain as documented in [INP import](WEB_INP_IMPORT.md).

## Qualification policy

The unchanged desktop INP reader currently creates each step from its explicit
cards without reconstructing omitted inherited conditions or OP resets. Its raw
four-step import is saved and recorded as a **known mismatch**, not a pass.

The independent editing oracle opens the first-step deck in Prepomac, creates
Hold/Increase/Release through public `pmx.model.steps.add_static` with
`copy_bcs_and_loads=True`, replaces the force through the public load command and
removes it in Release. Controls, flags and the default solver are explicit to
avoid dependence on user settings. Effective node/DOF constraints and summed
forces are compared, ignoring generated grouping/names while retaining every
physical node and component. Raw snapshots and exports remain available.

The original source deck, desktop editing export and browser export are each
solved externally with CalculiX. All-node U1 fingerprints for the final frame of
**every step** must match, with analytic maxima 0.001, 0.001, 0.003 and 0. Negative
controls exercise lost inheritance, accumulated replacement, dropped same-step
addition, ignored reset, invalid dialect and invalid OP. This is not Abaqus solver
qualification or complete INP parity.

Reproduce from the VTKJS_STREAM root, using a fresh output directory:

```sh
python scripts/capture-prepomac-baseline.py --output artifacts/parity/my-history-reference
python scripts/run-inp-history-parity.py \
  --baseline artifacts/parity/my-history-reference/manifest.json \
  --output artifacts/parity/my-history-check
```

This needs the built desktop runtime, xvfb-run, dotnet and ccx. The runner starts
its own loopback workspace and closes it, without stopping the user's server.

Semantics were checked against the author’s [CalculiX manual](https://www.dhondt.de/ccx_2.21.pdf)
and the Abaqus [CLOAD](https://docs.software.vt.edu/abaqusv2026/English/SIMACAEKEYRefMap/simakey-r-cload.htm),
[BOUNDARY](https://docs.software.vt.edu/abaqusv2026/English/SIMACAEKEYRefMap/simakey-r-boundary.htm)
and [load propagation](https://docs.software.vt.edu/abaqusv2026/English/SIMACAEPRCRefMap/simaprc-c-loading.htm)
documentation. They supplement the desktop editing and external-solver oracles.
