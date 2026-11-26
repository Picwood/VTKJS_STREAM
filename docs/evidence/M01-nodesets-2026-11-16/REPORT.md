# Node-set identity and commands — 2026-11-16

Node-set create/update/rename/unused removal now use shared commands, persistent
IDs and revision-aware publication. The existing viewport workflow submits those
commands and keeps its selection/history behavior. M01-T01/T03 remain in progress.

## Validation

| Check | Outcome |
| --- | --- |
| Node-set definitions at eight desktop/web checkpoints | Exact match |
| Invalid names and unknown-node membership | Both refuse without mutation |
| Raw complete reference comparison after rename | Explicit support/force reference differences retained |
| Web support/force references after rename and membership edit | Correct and resolvable |
| Wrong membership, dangling support, dangling force and wrong recreated membership | All four detected |
| Portable domain characterization | 3,328 passed across two cultures |
| Existing client tests | 107 passed |
| Real HTTP ownership, commands, compatibility routes, selection and isolated renderers | Passed |
| Browser workflows including actual viewport selection, rename, removal and undo/redo | Four passed |
| .NET web/renderer and TypeScript/client builds | Passed |

The shared-service checks cover identity migration from archive v8, preservation
of material/section IDs, value-identical retries, ID/range validation, namespace
collisions, full-document rename changes, dependent BC/history/surface references,
derived membership locks, long selection requests, deletion/recreation, branching,
result invalidation and malformed identity-map refusal in both readers.

The [raw comparison](comparison.json) retains `passed: false`: the current
desktop collection rename does not update the existing support and concentrated
force. It leaves `NS_CASE`, which no longer resolves, whereas the web targets
`NS_RENAMED`. The differences persist through the following membership/spare-set
operations and are recorded individually. These are intentional web integrity
repairs, **not full exact parity**. The
[definition comparison](definition-comparison.json) and
[reference-integrity policy](reference-policy.json) pass, with no unexpected
differences. The root application and original scripts were not modified.

## Evidence

- [Reference](reference.json), [web](web.json), [run summary](run-summary.json) and [receipts](receipts.json).
- [Negative controls](negative-controls.json), [domain](domain.log), [HTTP](http.log), [browser](browser.log) and [client-unit](client-unit.log) results.
- [Capture, implementation and evidence hashes](summary.json).

Reference capture:
`artifacts/parity/reference-nodeset-2026-11-16/manifest.json`.
Qualified run:
`artifacts/parity/nodeset-commands-2026-11-16-qualified/`.
The runner checks captured source/runtime hashes before and after. The desktop
runtime was captured as installed; the complete desktop suite and pending M00
extensions were not rerun. Functional browser checks use software WebGL.

The installed SDK had changed since previous runs; the first characterization
attempt lacked the .NET 8 targeting pack. Normal restore resolved it before the
qualified checks. Earlier domain attempts and the first raw differential run
remain in local artifacts; the final comparisons and passing logs are copied here.

New PMAs use archive v9; v1–8 remain readable. Other consumers require a current
portable build. Selection recipes/activation beyond the current PMA representation,
other entity kinds, PMX, equations and journals remain unqualified. Region edits
with opaque solver keywords and removal of referenced sets are refused.

Current reference inventory also includes four new assembly/bearing/preload
verifiers and changes to existing reference sources since the previous capture.
These are recorded as pending reference work, preserving prior dated outcomes;
this slice does not qualify those unrelated features.
