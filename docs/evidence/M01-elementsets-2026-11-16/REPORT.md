# Element-set identity and commands — 2026-11-16

Element sets now have persistent IDs and shared create/update/unused-remove
commands. Rename preserves IDs and typed references; the existing selection UI
uses those commands and supports removal/undo/redo. M01-T01/T03 remain in progress.

See the [contract and limits](../../M01_ELEMENTSET_COMMANDS.md).

| Check | Outcome |
| --- | --- |
| Element-set definitions at nine desktop/web checkpoints | Exact match |
| Five invalid/colliding names and unknown element | Both refuse without mutation |
| Raw full comparison after rename | Explicit section-reference differences retained |
| Web section-reference integrity | Passed |
| Wrong membership, dangling section, wrong recreated membership and binding kind | All four detected |
| Portable characterization | 3,420 passed across two cultures |
| Client unit suite | 107 passed |
| Real HTTP commands, compatibility, ownership, selection and isolated renderers | Passed |
| Browser workflows, including element-set rename/removal and undo/redo | Four passed |
| .NET web and client production builds | Passed |

The [raw comparison](comparison.json) deliberately retains `passed: false`.
Prepomac's element-set collection rename leaves `COMPARE` using `ES_CASE`, which
no longer resolves. The web points it to `ES_RENAMED`, retaining its valid
membership through later operations. The [definition comparison](definition-comparison.json)
and [reference-integrity policy](reference-policy.json) pass with no unexpected
differences. This is **not full exact rename parity**. The reference application
and original source tests were not changed.

The portable tests cover v9 migration, all four identity maps, mesh-namespace
collisions, immutable retries, section/surface reference preservation, surface
membership locks, sparse part-backed sets, long selections, stale IDs,
deletion/recreation, branching and malformed identity refusal in both readers.
HTTP checks include external-result identity retention and legacy editor routes.
Browser checks verify that rename omits unchanged membership, preserving bindings.

## Retained evidence

- [Reference](reference.json), [web](web.json), [receipts](receipts.json), [negative controls](negative-controls.json) and [run summary](run-summary.json).
- [Domain](domain.log), [HTTP](http.log), [browser](browser.log), [client unit](client-unit.log) and [web build](web-build.log) logs.
- [Capture, implementation and evidence hashes](summary.json).

Reference capture:
`artifacts/parity/reference-elementset-2026-11-16/manifest.json`.
Qualified run:
`artifacts/parity/elementset-commands-2026-11-16-qualified-final/`.
Captured root source/runtime hashes are checked before and after execution. The
desktop runtime is captured as installed; the full suite and pending M00
extensions were not rerun. Earlier captures/outcomes remain historical evidence.
The first adapter attempt used the wrong selection target for whole-part picks;
it was corrected to target elements with part items, without changing the oracle.
Prior attempts remain in local artifacts. Browser checks use software WebGL.

## Limits

Typed creation uses explicit elements. A whole-part pick in the desktop collection
API also resolves to explicit elements; true part-backed preservation is a
separate portable test and not full desktop qualification. The differential
section reference does not qualify every surface/reference workflow. Internal
sets and opaque-keyword region edits are refused; referenced removal and
surface-backed membership changes remain guarded.

New PMAs use v10; v1–9 remain readable. Other portable consumers need rebuilding.
Full scripts, other entity identities, selection recipes/activation beyond the
existing metadata representation, PMX, equations and journals remain open.
