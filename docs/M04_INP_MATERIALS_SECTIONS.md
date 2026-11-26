# INP material and solid-section import

Implemented 2026-11-17 as a bounded M04-T01 slice. See the
[evidence](evidence/M04-inp-analysis-2026-11-17/REPORT.md). Full INP reconstruction,
mesh append and milestone parity remain open.

INP import now retains named materials with isotropic elasticity, optional density
and supported solid-section assignments. It preserves property order, every numeric
table row and the material temperature-dependence flag. Materials may follow their
section declarations; material/element-set references resolve after parsing,
case-insensitively, to their canonical stored names. Section names follow Prepomac's
`Section-N` allocation. Input files remain unchanged.

## Supported definitions

| Keyword | Supported input |
| --- | --- |
| MATERIAL | NAME; up to 1,000 unique material names |
| ELASTIC | Isotropic E, nu and optional temperature; default TYPE or ISO/ISOTROPIC |
| DENSITY | Positive density and optional temperature |
| SOLID SECTION | ELSET, MATERIAL, optional thickness row; empty Abaqus comma row defaults to 1 |

Tables retain up to 1,000 rows per property. Numeric input is culture-independent
and accepts Fortran D exponents. E/density must be positive and finite, and nu must
be between -1 and 0.5. Missing numeric temperature is stored as zero, as in Prepomac;
an explicit temperature column sets TemperatureDependent. Duplicate names/properties,
malformed supported rows, repeated options and missing required fields fail before
publication. The source reader's positive/default thickness behavior is retained.

Supported definitions inside the existing single untransformed instance layout
are retained. Other skipped assembly/part scopes are not parsed for analysis data.
The global INP size/entity/include bounds remain unchanged.

## Unsupported features and defaults

Unsupported property types/options are skipped with the import report. The portable
material schema requires supported elasticity, so a material without it is skipped.
A declared solid section with unsupported options, missing material or unavailable
region is skipped; its coverage stays unassigned. **No default section replaces a
skipped declared assignment.** This lets coverage checks expose the missing setup.

When the source declares no solid sections, the mesh-import fallback still creates
sections using the entered E/nu. Its fallback material gets a distinct name if an
imported material already owns ELASTIC; imported values are never overwritten.
If material declarations exist, the report explicitly identifies generated defaults.
Materials/sections are stored through the normal PMA v11 model and identity maps.

Steps, supports, loads, contacts, other property families and output requests remain
skipped/reported. The existing default static step is generated. Import is not a
well-posedness or physical-equivalence certification when features were skipped.

## Qualification

Two redistributable fixtures exercise CalculiX formatting and Abaqus-style keyword
case/option order, two materials, ordered elastic/density properties, constant and
temperature-dependent tables, and two element-set solid sections. Both match the
unchanged Prepomac runtime exactly for mesh IDs/connectivity/coordinates, material
names/tables/flags/order and section names/assignments/thickness. All tokens in the
exported MATERIAL, ELASTIC, DENSITY and SOLID SECTION blocks also match, with no
ignored fields or numerical tolerances inside this bounded comparison.

PMA download/reopen retains imported identities. Four deliberately corrupted outputs
per fixture (density, temperature flag, assignment and exported modulus) are detected.
The source application and original root tests are unchanged. TYPE=ISOTROPIC is
additionally covered by portable tests; the root reader's explicit branch recognizes
ISO, and the differential fixtures use default isotropic elasticity. Complete
source-script parity and the unsupported-property behavior are not qualified by
these two successful fixtures.
