# Persistent element-set commands

Implemented 2026-11-16 as a bounded M01-T01/T03 slice. See the
[evidence](evidence/M01-elementsets-2026-11-16/REPORT.md). Full M01 and M04 region
parity remain open.

Element-set creation, membership edits, rename and unused removal now use the
shared command, revision and receipt path. Persistent IDs survive PMA reopen,
other edits and result attachment. The existing viewport/ID selection editor
submits typed commands; **Remove unused element set** lists sets without typed
dependents. Compatibility `elementset-add`/`elementset-save` also issue receipts.

## Requests

Routes are under `/api/workspace/commands/elementset`. Bodies include
`operationId`, `expectedRevision` and:

| Endpoint | Fields | Receipt kind |
| --- | --- | --- |
| `/create` | `name`, `elementIds` | `elementset.create/1` |
| `/update` | `elementSetId`, optional `newName`, optional `elementIds` | `elementset.update/1` |
| `/remove` | `elementSetId` | `elementset.remove-unused/1` |

All existing cookie, origin/custom-header and revision-header guards apply.
`If-Match` must equal the command's expected revision. Membership is an immutable
positive ID/range expression such as `"1,3:9:2"`, bounded to 1,200,000 characters
and 100,000 expanded IDs. The server validates IDs, sorts and deduplicates them.
Identical retries compare by value and return the original receipt, including
after undo, deletion, branching or recreation. A deleted ID cannot address a
new set that reuses its display name. Unknown request fields are rejected.

At least one update field is required. Omitted fields retain their values.
Rename preserves identity and updates supported typed references, including
section regions and element-surface backing references. Membership changes on
surface-backed sets are refused; removal requires no typed dependents. Opaque
custom solver keywords block region editing. Names follow the source syntax and
the 128-character editor limit, and share the mesh namespace with parts, node
sets, surfaces and reference points, ignoring case.

When membership is omitted, part-backed sets retain their part-ID binding. An
explicit element-membership request stores numeric element IDs instead. The
browser omits unchanged membership during rename, preserving a part-backed
binding; callers of the compatibility route still explicitly supply elements.
Creation by persistent part IDs and preservation of selection recipes are
outside this typed API slice.

Rejected operations preserve current project bytes, revision, IDs and receipts.
Successful edits invalidate old results; undo can restore a result-bearing
snapshot. Receipts remain session-local and share the existing command limit.

## Persistence

New editable output uses PMA **archive v10**. It adds checksummed
`elementset-identities.json` with identity schema v1, covering stored element sets
exactly once with unique nonempty IDs and canonical names. The map is capped at
10,000 entries and 2 MiB, and requires the material, section and node-set maps.
Malformed, duplicate, missing and dangling entries are rejected by project and
streaming scene readers.

Versions 1–9 remain readable. Missing element-set IDs derive deterministically
from model metadata, mesh and an element-set-specific salt, then persist on the
next edit. Other IDs survive migration. All ordinary edits, opened-project
resaves, external results and local solver-result paths carry the four maps.
Older portable binaries that accept only through v9 cannot open new output and
need rebuilding. Their complete GTK/CLI workflows were not rerun here.

## Reference behavior

Nine element-set definition checkpoints match the captured desktop: explicit
creation, membership edit, section attachment, rename, second membership edit,
spare creation/removal/recreation and rename of a set selected from whole parts.
The desktop collection API resolves that whole-part selection to explicit
element IDs; it does not create a `CreatedFromParts` binding. The controlled
browser fixture uses the same representation. Actual part-backed binding
preservation is tested separately in the portable service, including sparse
part IDs; full desktop part-binding parity is not claimed.

The current desktop collection rename leaves the section using its old set
name. The web updates the section and keeps its membership resolvable. The
runner retains a raw failing comparison, a separate definition comparison, and
an explicit reference-integrity check. Only the enumerated old-region/missing-
element differences are permitted. Negative controls compare against the valid
reference-integrity expectation, so existing desktop differences cannot produce
a false positive.

```bash
python3 scripts/run-elementset-command-parity.py \
  --baseline artifacts/parity/REFERENCE/manifest.json \
  --output artifacts/parity/NEW-elementset-run
```

Surface locks/reference updates have portable-domain coverage; the bounded
desktop differential uses a section reference. Full original scripts, surface
identities, richer definitions/equations, PMX protection, durable commands and
journals remain separate gates. This slice does not claim full exact parity.
