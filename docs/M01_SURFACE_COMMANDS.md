# Persistent surface commands

Implemented 2026-11-17 as a bounded M01-T01/T03 slice. See the
[evidence](evidence/M01-surfaces-2026-11-17/REPORT.md). Full M01 and M04 remain open.

Surface creation, membership edits, rename and unused removal use shared commands,
revisions, receipts and snapshot history. Persistent IDs survive PMA reopen,
unrelated edits and external-result attachment. The browser's face selection
editor submits these commands; **Remove unused surface** offers surfaces without
typed dependents. Compatibility `surface-add`/`surface-save` also issue receipts.

## Requests

Routes are under `/api/workspace/commands/surface`. Include `operationId`,
`expectedRevision` and:

| Endpoint | Fields | Receipt kind |
| --- | --- | --- |
| `/create` | `name`, `faceIds` | `surface.create/1` |
| `/update` | `surfaceId`, optional `newName`, optional `faceIds` | `surface.update/1` |
| `/remove` | `surfaceId` | `surface.remove-unused/1` |

Membership uses Prepomac's explicit `element_faces` encoding:
`10 * element ID + zero-based local face index`. For example, `"10,11"` selects S1
and S2 of element 1. These mesh selections are revision-relative; persistent
surface IDs are separate. The immutable expression supports positive ranges and
strides, at most 1,200,000 characters and 100,000 expanded IDs. The domain validates
solid elements and face labels, sorts/deduplicates membership, and computes
backing node/element sets and area.

At least one update field is required. Omitted fields retain their values. The
browser omits unchanged membership during rename, preserving backing regions.
Names use the source syntax, a 128-character limit and the mesh namespace,
ignoring case. Internal surfaces and opaque custom-keyword region edits are
refused. Node surfaces can be renamed/removed through the typed API; creation
and browser membership editing currently cover element surfaces only.

Rename preserves the ID and updates typed references, including traction,
pressure, contact and ties. Removal requires no typed dependents. Rebuilding or
removing a surface retains its old backing regions, since ownership and sharing
are not persisted. Automatic cleanup is future work.

Rejected requests preserve project bytes, revisions, identities and receipts.
Identical retries return the original receipt after undo, deletion or recreation;
changed payloads using the same operation ID conflict. Deleted IDs cannot target
a new surface with a reused name. Unknown fields are refused. Existing cookie,
origin and header checks apply; `If-Match` must equal the command's expected
revision. Accepted mutations invalidate stale results; undo restores the previous
snapshot and IDs. Receipts remain bounded and session-local.

## Persistence

Current editable output uses PMA **archive v11**, adding checksummed
`surface-identities.json`, identity schema v1. It covers every stored surface
exactly once with unique nonempty GUIDs and canonical names. It is bounded to
10,000 entries and 2 MiB, and requires all four preceding identity maps. Editable
and streaming readers reject malformed or mismatched maps.

Versions 1–10 remain readable. Missing IDs derive deterministically from metadata,
mesh, a surface-specific salt and the stored name, and persist on the next save.
Edits, opened-project resaves, external FRD attachment and local solver-result
saves carry all five maps. Older binaries accepting only v10 need rebuilding;
complete GTK/CLI workflows were not rerun for this slice.

## Reference qualification and limits

Eight desktop/web checkpoints match exactly: create, membership edit, traction
attachment, rename, second membership edit, spare creation, removal and recreation.
Names, type, sorted face IDs, area, load values and load-region resolution are
compared without tolerances or ignored fields. Five bad/colliding names and an
unknown face are refused without mutation by both implementations. Wrong faces,
a dangling traction, wrong recreated faces and zero area are all detected by the
comparator. No reference deviations are accepted in this slice.

The dependent traction is created through Prepomac's public API and the existing
portable domain service as a fixture precondition. This does not qualify browser
traction creation. Contacts, inactive ties and multi-step pressure/traction
references have portable coverage, not a desktop differential in this slice.
The browser exercises face picking, creation, name-only update, unused removal,
undo and redo. Node-surface creation, shell/edge surfaces, selection recipes,
activation, PMX, persistent journals, other entity IDs and complete original
source scripts remain open.
