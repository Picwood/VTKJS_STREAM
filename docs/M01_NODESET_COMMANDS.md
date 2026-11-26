# Persistent node-set commands

Implemented 2026-11-16 as a bounded M01-T01/T03 slice. See the
[evidence](evidence/M01-nodesets-2026-11-16/REPORT.md). Full M01 and the broader
M04 region gates remain open.

Node sets now have persistent IDs alongside materials and sections. Create,
membership edits, rename and unused removal use the shared command publication,
revision and receipt path. The existing viewport/ID selection UI remains the
membership editor; the new **Remove unused node set** action offers sets without
typed dependents. Legacy `nodeset-add` and `nodeset-save` requests also produce
typed receipts.

## API contract

All endpoints are under `/api/workspace/commands/nodeset`. They require the
workspace cookie, existing origin/custom-header guards, and an `If-Match` header
equal to the request's `expectedRevision`. Every body has `operationId` and
`expectedRevision` plus:

| Endpoint | Fields | Receipt kind |
| --- | --- | --- |
| `/create` | `name`, `nodeIds` | `nodeset.create/1` |
| `/update` | `nodeSetId`, optional `newName`, optional `nodeIds` | `nodeset.update/1` |
| `/remove` | `nodeSetId` | `nodeset.remove-unused/1` |

For example, membership can be `"nodeIds": "1,3,5:9:2"`. It is an immutable
string of positive integer IDs and ascending `START:END[:STEP]` ranges, making
retries compare by value. The server checks all IDs against the current mesh,
sorts and deduplicates the result. Typed expressions allow at most 1,200,000
characters and 100,000 expanded IDs, including duplicate input entries. This
accommodates the selection UI's existing 100,000-ID budget; the shorter desktop
text editor keeps its previous 60,000-character limit.

Omitted update fields preserve their stored values; at least one is required.
Rename preserves the ID and updates represented typed references, including
loads, supports, histories and surface source/node-set references. Membership
changes are refused when the set supplies an element surface. Internal sets are
not editable. Node-set names use the region editor's 128-character limit and
the source name syntax, and share the mesh name space with parts, element sets,
surfaces and reference points. Case-insensitive collisions are refused.

Removal requires no typed dependent references. Raw custom solver keywords
block region edits because their references cannot be tracked safely. Refusal
leaves project bytes, revision, receipts and IDs unchanged. Successful edits
invalidate stale results; undo can restore them. As with other shared commands,
identical retries return the original receipt without replay after undo,
branching, deletion or recreation. Recreating a name receives a new ID, and a
stale deleted ID cannot target its replacement.

Workspace readback includes `nodeSetIdentities` and `nodeSets` with IDs, counts,
membership locks and typed dependents. Receipt hashes identify the source and
resulting PMAs. Receipts remain session-local and share the existing 4,096-command
budget across material, section and node-set commands.

## Persistence

Node-set identity was introduced in PMA **archive v9**. Current output uses
[v10 with element-set identities](M01_ELEMENTSET_COMMANDS.md#persistence), retaining
the node-set format with checksummed
`nodeset-identities.json` and identity schema v1. The map covers stored node sets
exactly once with unique nonempty IDs and canonical names, and is bounded to
10,000 entries and 2 MiB. Malformed, unknown-version, duplicate and dangling
bindings are refused by project and streaming scene readers.

PMA versions 1–8 remain readable. Missing node-set IDs derive deterministically
from metadata, mesh and a node-set-specific salt; the next edit stores them.
Material/section IDs survive this upgrade. All ordinary edit, result-attachment,
solver-result and opened-project resave paths retain all three identity maps.
Older portable builds that accept only versions through 8 reject new v9 output.
GTK/CLI consumers need rebuilding; their full UI workflows were not rerun here.

## Reference comparison and remaining work

Eight node-set definition states match the captured Prepomac runtime exactly:
create, membership edit, attach support/force, rename, second membership edit,
create spare, remove spare and recreate spare. Invalid names and unknown nodes
are refused in both applications. The source adapter uses unchanged public APIs.

**Known source difference:** Prepomac's collection rename leaves the existing
support and force using `NS_CASE` after the set becomes `NS_RENAMED`. Their node
lookup then returns no set. The web preserves those typed relationships. The
runner retains the raw failing comparison, a separate exact definition comparison,
and an explicit reference-integrity check. It permits only the enumerated
old-name/missing-node differences at these checkpoints. Negative controls compare
against the reference-integrity expectation, so the existing source discrepancy
cannot make a deliberately corrupted candidate appear detected automatically.

To repeat against a captured reference:

```bash
python3 scripts/run-nodeset-command-parity.py \
  --baseline artifacts/parity/REFERENCE/manifest.json \
  --output artifacts/parity/NEW-nodeset-run
```

Full source-script coverage, activation/selection-recipe preservation beyond the
current PMA schema, other region identities, richer boundary/load editors,
equations, durable command history, PMX protection/interoperability and journals
remain separate gates. This slice does not claim complete exact rename parity.
