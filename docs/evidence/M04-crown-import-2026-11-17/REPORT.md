# Abaqus single-instance and larger INP import repair

The user-supplied CROWNHORRIBLE2.inp exceeded the old 32 MiB/100,000-entity limits,
used one named part with one untransformed instance, and contained an inverted
element. The importer now supports that single-instance layout, accepts bounded
INP input up to 64 MiB/1,000,000 nodes and elements, and retains inverted connectivity
with a quality notice. Zero/nonfinite volume and invalid connectivity remain errors.
Known INP validation failures now expose a specific path-neutral reason in the API.

The exact private file was read without modification. Web upload/import, archive
readback and renderer publication passed: 316,930 nodes, 210,192 C3D10 elements,
one actor, 74,162 boundary points and 148,344 triangles. Import took 21.68 seconds
on this machine, excluding subsequent readback and rendering. The report skips
PREPRINT and flags retained inverted element 39184. No geometry or project file
is included in this evidence directory.

Regression validation: 3,510 portable checks across two cultures, full real HTTP
workflow, five browser workflows and web/client production builds passed. Small
fixtures test unchanged single-instance coordinates/IDs, refusal to flatten
multiple/transformed instances, and unchanged inverted connectivity with a report.

The single-instance wrapper is validated in full before flattening. Other assemblies
remain unsupported. This is not general Abaqus assembly or full analysis-deck parity.
See [the current import contract](../../WEB_INP_IMPORT.md).
