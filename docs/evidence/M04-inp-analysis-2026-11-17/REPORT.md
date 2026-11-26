# INP material and solid-section parity — 2026-11-17

Import now retains isotropic elastic/density tables, property order, temperature
flags and solid-section assignments. Unsupported properties/options are reported;
skipped declared assignments remain unassigned instead of receiving fallback
sections. Mesh-only fallback materials use distinct names without overwriting
imported materials. See the [contract](../../M04_INP_MATERIALS_SECTIONS.md).

| Check | Outcome |
| --- | --- |
| CalculiX-format imported mesh, two materials and two sections | Exact match with Prepomac |
| Abaqus-style case and option ordering | Exact match with Prepomac |
| Exported MATERIAL/ELASTIC/DENSITY/SOLID SECTION blocks | Exact match in both fixtures |
| Wrong density, lost temperature flag, wrong assignment, wrong exported modulus | All eight controls detected |
| Portable characterization across en-US/it-IT | 3,548 passed |
| Real HTTP regression | Passed |
| Browser workflows including full-deck material/section retention | Six passed |
| Web/client production builds | Passed |

Each comparison covers source node IDs/coordinates, element IDs/type/
connectivity, material names/tables/property order/temperature flags and section
names/region types/assignments/thickness/resolved element IDs. The two exported
definition subsets retain every option and numeric data token, comparing exact
finite values and order. There are no whitelisted differences or numeric tolerances
inside this scope. Comments and unrelated model/step blocks are outside the bounded
export comparison; complete exported-deck or solver parity is not claimed.

Portable tests additionally cover forward and case-insensitive references, Fortran
exponents, missing/unsupported material dependencies, skipped section options,
source/default name collision, skip notices for other properties, malformed-table
atomicity, identity persistence and ignored unsupported scopes. TYPE=ISOTROPIC is a
portable extension test; the reference fixtures use default isotropic elasticity.
The browser confirms the complete cube deck imports E=1000/nu=0 and its SOLID
assignment instead of using the dialog's E=210000/nu=0.3 fallback.

## Evidence and reproducibility

Reference capture: `artifacts/parity/reference-inp-analysis-2026-11-17/manifest.json`.
Qualified run: `artifacts/parity/inp-analysis-2026-11-17-attempt3/`.
The capture freezes current root sources and installed runtime binaries; hashes
are verified before and after execution. Original root sources/tests are unchanged.
The adapter reads the loaded model and invokes the existing public
`pmx.export_to_calculix` API. The first two attempts failed on adapter enum namespace
imports, before comparison. They remain in local artifacts; no failed run was
counted as a pass. Correcting the adapter required no oracle changes.

Each fixture directory retains reference/web DTOs, exported definition blocks,
raw comparison, import report and the reference invocation/report/log. The parent
retains [negative controls](negative-controls.json), [run summary](run-summary.json),
[build and regression hashes](summary.json), [domain](domain.log), [HTTP](http.log)
and [browser](browser.log) logs. Browser tests use software WebGL.

The full original desktop suite and pending M00 extensions were not rerun. PMX,
analysis steps, boundary/load import, other materials, multiple/transformed
instances, include bundles and mesh append remain open. M04-T01 stays in progress.
