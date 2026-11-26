# INP tabular amplitudes

Implemented 2026-11-18 as a bounded extension to
[static-history import](M04_INP_STATIC_HISTORIES.md). See the
[qualification report](evidence/M04-inp-amplitudes-2026-11-18/REPORT.md).
Complete INP parity and the M04 gate remain open.

Open / import now retains supported model-level relative tabular amplitudes and
in-step BOUNDARY/CLOAD references. Choose CalculiX or Abaqus source rules in the
existing import dialog. Curves appear under Amplitudes in the model tree and
survive PMA save/reopen and CalculiX export. The later [browser amplitude editor](M05_AMPLITUDE_EDITING.md) can now create,
modify and assign these curves.

| Definition | Supported behavior |
| --- | --- |
| AMPLITUDE before the first STEP | Required NAME; default relative tabular data |
| Time | Omitted or STEP TIME; TOTAL TIME |
| SHIFTX / SHIFTY | Finite time/value shifts, retained in export |
| Abaqus DEFINITION / VALUE | TABULAR and RELATIVE, whether explicit or omitted |
| Data | 1–4 time/value pairs per row; multiple rows, trailing commas, invariant numbers and Fortran D exponents |
| BOUNDARY / CLOAD | AMPLITUDE reference resolves case-insensitively to the stored curve name |
| Step-time inheritance | Omitted condition holds its actual previous endpoint; the copied reference value is multiplied by the endpoint factor and its amplitude becomes Default |
| Total-time inheritance | Original reference value and curve link remain active into later steps |
| Explicit later redefinition | New reference magnitude and optional amplitude replace the inherited condition under the existing OP rules |

Endpoint evaluation is piecewise linear, applies both shifts, and holds the
nearest endpoint outside the tabulated range. Copies remain independent from
prior steps. Free boundary DOFs stay free. The existing metadata format already
supports tabular amplitudes and links; no archive version change was needed.

## Explicit limits

Supported curves require a valid unique name up to 80 characters, at least one
point, finite values, and nonnegative, strictly increasing unshifted times.
Shifted times must remain finite and strictly increasing. Default is reserved.
Malformed supported data, invalid time spans, duplicate names (including a
supported/unsupported duplicate), nonfinite values and nonfinite propagated
magnitudes reject the import atomically. Existing workspace bytes/revision remain
unchanged after rejection.

Bounds: 1,000 amplitude declarations, 1,000 rows per block, up to four pairs per
row and 100,000 total supported points. Existing mesh/history/upload bounds remain.

Unsupported curve forms or modifiers, including smooth-step, periodic,
absolute-valued, smoothed, normalized, scaled and user-defined amplitudes, are
reported. Their linked conditions are skipped as whole cards, including resets;
they are never turned into ordinary loads. Other supported conditions may remain
in that incomplete step, and dependent later steps are skipped.

Amplitude definitions inside a step skip that step and dependent histories.
Definitions between steps also stop subsequent histories, so an ignored
redefinition cannot silently reuse an older curve. Amplitude-bearing initial
model-level boundary conditions are skipped/reported. General overlapping
aliases remain bounded; overlapping same-node/DOF force contributions with
different curves, or conflicting support trajectories, skip the affected step.

## Qualification

Two three-step solid-cube cases cover shifted step-time and total-time curves,
with both nonzero prescribed displacement and nodal-force links. The unchanged
Prepomac runtime loads the first step; public editing commands create Hold and
Reload, set the held endpoint explicitly for the step-time case, and reapply the
curve for Reload. Model snapshots compare tables, shifts, time bases, every
condition link/reference magnitude, and step controls exactly. Raw snapshots,
invocations and exports are retained. This uses the desktop editing oracle;
previous raw INP-reader history differences remain documented.

The source deck, desktop export and browser export are solved externally with
CalculiX. Each case must have three steps and at least twelve emitted frames.
All-node U1 fingerprints, times, steps, increments and statistics must match for
**every emitted frame**, including intermediate increments. This qualifies these
bounded curves; it is not general nonlinear or Abaqus solver qualification.

Portable checks cover guards, interpolation, shifts, endpoint continuation,
numeric/locale handling, redefinitions and persistence. HTTP checks cover links
in production export and revision/byte-preserving rejection. The browser test
expands Amplitudes, verifies the curve and downloads the linked solver input.

Reproduce from VTKJS_STREAM, using fresh output directories:

```sh
python scripts/capture-prepomac-baseline.py --output artifacts/parity/my-amplitude-reference
python scripts/run-inp-amplitude-parity.py \
  --baseline artifacts/parity/my-amplitude-reference/manifest.json \
  --output artifacts/parity/my-amplitude-check
```

The runner needs dotnet, the built desktop runtime, xvfb-run and ccx. It uses its
own disposable loopback workspace. To try the feature manually, import
`tests/parity/fixtures/amplitude-step.inp` with CalculiX rules, or
`tests/parity/fixtures/amplitude-total.inp` with Abaqus rules. Download your current
PMA before restarting the local workspace server to load a new build.

Semantics were checked against the author's
[CalculiX manual](https://www.dhondt.de/ccx_2.21.pdf) and Abaqus
[AMPLITUDE](https://docs.software.vt.edu/abaqusv2026/English/SIMACAEKEYRefMap/simakey-r-amplitude.htm)
and [load propagation](https://docs.software.vt.edu/abaqusv2026/English/SIMACAEPRCRefMap/simaprc-c-loading.htm)
documentation. Distributed pressure import is deferred at the user’s request
(2026-11-18); it is outside the current priorities.
