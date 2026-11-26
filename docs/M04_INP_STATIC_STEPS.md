# INP static-step, support and force import

The later [static-history slice](M04_INP_STATIC_HISTORIES.md) extends this original
first-step qualification with inheritance and bounded OP resets. Historical
evidence below describes the initial slice.

Implemented 2026-11-18 as a bounded M04-T01 slice. See the
[evidence](evidence/M04-inp-static-2026-11-18/REPORT.md). Full history/analysis-deck
parity and the complete first hosted release remain open.

The first declared analysis step now imports when it has one supported STATIC
procedure. Its supports and translational concentrated forces remain associated
with that step, persist in PMA, and drive production CalculiX export. No load-1
step replaces a declared step that was skipped.

| Definition | Current support |
| --- | --- |
| STEP | NAME, INC and NLGEOM (flag or YES/NO); unnamed step becomes Step-1 |
| STATIC | Default settings or one row: initial increment, period, minimum, maximum; omitted fields retain defaults |
| BOUNDARY | Named node set or numeric node; DOF ranges 1–6, zero/nonzero prescribed values, ENCASTRE |
| CLOAD | Named node set or numeric node; translational DOFs 1–3, force per node |
| Initial BOUNDARY | Model-level supports before the first step are applied to that step |
| Numeric-node regions | Bounded generated node sets preserve explicit node IDs and references |

Canonical node-set names resolve case-insensitively. Numeric coordinates/conditions
accept invariant notation and Fortran D exponents. Supported malformed data, invalid
integers/ranges, nonfinite numbers and unclosed/nested STEP blocks reject atomically.
The first step is bounded to 1,000 keyword blocks and 10,000 condition rows; individual
analysis blocks retain the 1,000-row limit. Input/entity/include limits are unchanged.

## Explicit boundaries

Additional declared steps are skipped with an inheritance warning. OP histories,
amplitudes, moments, symmetry shorthands other than ENCASTRE, solver/direct/stabilize
settings, perturbation and other procedures are not imported. Unsupported BOUNDARY
or CLOAD options skip the whole affected block, retaining the physical modifier in
the report rather than treating its values as an unmodified load.

A TRANSFORM coordinate definition causes the step to be skipped, since the current
importer cannot reconstruct its local-coordinate conditions. Unsupported procedures
and step settings likewise receive no fabricated static replacement. Missing node
regions are skipped/reported without adding dangling references. Sources with no
STEP declarations retain the existing mesh-import default step.

Original output requests remain skipped/reported. Imported supported steps receive
minimal displacement/stress FRD outputs for external-solver inspection. The importer
does not certify physical completeness after unsupported features have been skipped.
Model-level support handling and increments above the constructor's default period
have portable coverage; those extensions are outside the desktop fixture comparison.

## Qualification

The unchanged Prepomac application and web importer read two public cube fixtures
with CalculiX and Abaqus-style formatting. Their step names/flags/increments,
constrained/free components, region node IDs, concentrated-force components and
exported STEP/STATIC/BOUNDARY/CLOAD/END STEP blocks match exactly. Four corruptions
per fixture (time period, free DOF, force and exported force) are all detected.
Unsupported/invalid inputs have separate portable and HTTP tests.

The linear fixture is exported through both applications and solved externally with
the same CalculiX executable. Returned FRDs attach successfully; complete U1
fingerprints match, including all-node hashes and the expected 0.001 maximum
(analytic absolute tolerance 1e-7). Both source exports remain available in local
artifacts. Nonlinear response and general solver equivalence are not qualified by
this one linear cube check. No solver is exposed in the browser by this change.

PMA save/reopen preserves condition definitions and region identities. Browser tests
load the complete original cube deck, including its initial supports and in-step
force, and verify both setup counts and imported values. Durable hosting, reports,
additional load types and multiple-step histories remain separate priorities.
