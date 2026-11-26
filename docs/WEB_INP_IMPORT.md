# Tolerant CalculiX / Abaqus INP import

The web import now retains supported global solid meshes, isotropic material
properties and solid-section assignments from flat analysis
decks, rather than rejecting the file at the first unsupported keyword. Unsupported
keyword blocks are skipped up to the next keyword. The import response includes
`importWarnings`; the browser shows an expanded report of skipped feature groups.
`ProjectMeshImport.ImportWithReport` provides the same behavior to other hosts.

Supported mesh syntax includes comments, case-insensitive keywords/options,
Fortran D exponents, continued keyword headers and element connectivity, quoted
option values, repeated and referenced sets, GENERATE, UNSORTED, implicit node and
element sets, and element surfaces (TYPE defaults to ELEMENT). Supported elements
remain C3D4, C3D8/R, C3D10, C3D15 and C3D20/R.

Unsupported element blocks are skipped. Explicitly skipped element IDs are removed
from named sets; empty element sets are omitted. Surfaces depending on completely
skipped elements are skipped and reported. Unknown references unrelated to skipped
elements still fail. Unsupported options on a supported keyword cause that whole
block to be skipped, since ignoring coordinate or instance options could reinterpret
its data. Nodes under unsupported SYSTEM coordinates are skipped.

Malformed supported data, invalid connectivity, unknown nodes, zero/nonfinite volumes,
invalid/cyclic includes and invalid set dependencies remain errors. Inverted elements retain their original
connectivity and produce a mesh-quality warning. A file with
no supported global solid elements is rejected. Import failure retains the current
workspace and creates no accepted project revision.

## Current boundary

This includes [supported material/solid-section import](M04_INP_MATERIALS_SECTIONS.md),
not full analysis reconstruction or complete Prepomac INP parity. Elastic/density
tables and temperature flags are retained. Unsupported property types/options are
reported and skipped. Declared unsupported/unresolved sections remain unassigned;
no fallback silently replaces them. Sources without any solid-section declarations
receive the explicit mesh-import material/section defaults.

Supported [static histories](M04_INP_STATIC_HISTORIES.md) now import, including
initial supports, inherited conditions, force replacement/addition and bounded
OP=NEW/MOD resets. Choose the source history dialect in the import dialog.
Unsupported or incomplete histories form a barrier to later dependent steps.
[Relative tabular amplitudes](M04_INP_AMPLITUDES.md) and their in-step support/force
links are retained, including step-time endpoint holds and total-time continuation.
Other amplitude forms, procedures/load types, contacts and original output
requests remain skipped/reported. A default static step is generated
only when no STEP was declared. Unsupported declared procedures/settings do not
receive a substitute step. Minimal displacement/stress FRD outputs are generated
for supported imported steps. Review missing setup before exporting solver input.
Reports currently retain the first 1,000 notices.
A single named Abaqus part with exactly one untransformed matching instance is
flattened while preserving coordinates, node IDs and connectivity. Other
PART/ASSEMBLY/INSTANCE scopes remain skipped as complete scopes. Multiple or
transformed instances still require local-ID remapping and placement support. Shell/beam elements
are likewise outside the portable volume-model import contract.

Relative includes work for local import when all files exist. A browser upload
currently provides one file; include bundles/upload mapping remain future work.
INP input and combined includes are bounded to 64 MiB and global meshes to
1,000,000 nodes/elements; interactive selection limits remain unchanged. Other
mesh formats retain their 32 MiB limit. Include/count/depth limits remain. Reports
are bounded to 1,000 feature notices and shown for the latest import;
they are not stored inside the downloaded PMA.

## Verification

Portable checks cover full flat decks with unsupported data, mixed solid/shell
blocks, dependent sets/surfaces, continued headers, quoted names, scoped/global
IDs, malformed supported connectivity, and explicitly reported skipped material-property
and node-surface blocks. Existing corruption and include tests remain enabled.
HTTP checks assert the import report; a browser workflow loads the complete cube
analysis fixture and verifies its rendered mesh and visible skipped-feature report.
The bounded material/section desktop differential is recorded in the
[analysis import evidence](evidence/M04-inp-analysis-2026-11-17/REPORT.md). No full
INP or complete Abaqus assembly claim is made.
