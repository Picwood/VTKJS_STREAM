# Surface identity and commands — 2026-11-17

Surfaces now have persistent IDs and shared create/update/unused-remove commands.
The browser uses those commands for selected faces and supports unused removal,
undo and redo. Rename retains the ID and dependent definitions. M01-T01/T03 remain
in progress. See the [contract and limits](../../M01_SURFACE_COMMANDS.md).

| Check | Outcome |
| --- | --- |
| Eight desktop/web checkpoints, including dependent traction rename and face edits | Exact match |
| Five invalid/colliding names and unknown face | Both refuse without mutation |
| Wrong faces, dangling traction, wrong recreated faces, zero area | All four detected |
| Portable characterization across en-US and it-IT | 3,494 passed |
| Client unit suite | 107 passed |
| Real HTTP ownership, commands, compatibility, results and isolated renderers | Passed |
| Browser workflows including actual face picks, rename/removal and undo/redo | Four passed |
| .NET web and client production builds | Passed |

The [raw comparison](comparison.json), [definition comparison](definition-comparison.json)
and [reference-integrity comparison](reference-policy.json) pass with zero
differences. No deviations, tolerances or ignored fields are accepted. The
unchanged desktop public APIs preserve this surface's traction reference through
rename and membership changes.

The domain suite also covers multi-step pressure/traction, contacts, an inactive
tie, PMA v10 migration, persistent identities, immutable retry payloads, stale IDs,
name reuse, failure atomicity, omitted memberships, backing-region retention,
namespace collisions (including a new surface reserving its own backing name) and malformed-map refusal in both archive readers. HTTP
checks retain surface IDs through external FRD attachment. Browser checks verify
that name-only changes omit unchanged faces.

## Retained evidence

- [Reference](reference.json), [web](web.json), [receipts](receipts.json), [negative controls](negative-controls.json) and [run summary](run-summary.json).
- [Domain](domain.log), [HTTP](http.log), [browser](browser.log), [client unit](client-unit.log) and [web build](web-build.log) logs.
- [Capture, implementation, test and evidence hashes](summary.json).

Reference capture: `artifacts/parity/reference-surfaces-2026-11-17/manifest.json`.
Qualified run: `artifacts/parity/surface-commands-2026-11-17-qualified-final/`.
Source and runtime hashes are checked before and after execution. The desktop
runtime is captured as installed; full source scripts and pending M00 extensions
were not rerun. Previous evidence and the first successful adapter run remain in
local artifacts. Browser checks use software WebGL.

## Limits

This differential covers explicit solid-element surfaces on the controlled
`two-cubes.inp` fixture. The traction precondition uses the desktop public API and
existing portable domain service; browser traction creation is not qualified.
Contact/tie/pressure references have portable tests, not desktop differential
coverage here. Old backing sets remain because ownership is not persisted.

PMA v11 output requires rebuilt portable consumers; versions 1–10 remain readable.
Other entity identities, broader surface types, selection recipes, activation,
PMX and persistent journals remain open. This is a bounded implementation slice,
not full milestone or complete source-script parity.
