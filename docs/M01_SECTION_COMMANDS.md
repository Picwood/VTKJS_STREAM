# M01: section identity and typed section commands

Updated 2026-11-11. This slice extends the shared command path of
[M01 material commands](M01_MATERIAL_COMMANDS.md) to solid sections. M01-T01 and
M01-T03 remain **in progress**; this does not complete the milestone.

Sections now have persistent IDs that are independent of their display names.
Creation, rename, activation and removal are typed commands with receipts, and
material assignment can address its section by ID. The same
`ProjectCommandSession` owns revision checks, receipts and snapshot undo/redo;
the request guards, retry rules and receipt hashes are those documented for
materials and are not repeated here.

## Routes

All routes are `POST` under `/api/workspace/commands/section`, require the
workspace cookie, the same-origin custom header and an `If-Match` header equal
to `expectedRevision`. Every request carries `operationId` and
`expectedRevision`. Unknown JSON fields are rejected.

| Route suffix | Additional request fields | Receipt kind |
| --- | --- | --- |
| `/create` | `name`, `materialId`, `regionType`, `region` | `section.solid.create/1` |
| `/rename` | `sectionId`, `newName` | `section.rename/1` |
| `/active` | `sectionId`, `active` | `section.set-active/1` |
| `/remove` | `sectionId` | `section.remove/1` |

Receipts contain the complete typed request, source and committed revisions,
SHA-256 hashes of both PMA files and `sectionId`. Create also reports
`materialId`; rename reports `previousName`; remove reports `sectionName`.

`POST /api/workspace/commands/material/assign` now accepts `sectionId`. The
older `sectionName` remains accepted. If both are supplied they must resolve to
the same current section, otherwise the request is HTTP 409. Its
`material.assign-solid-section/1` receipt gained a `sectionId` field; the kind
is unchanged because the addition is backward compatible for readers.

## Behavior

- **Create** adds one 3D solid section. `regionType` is `PartName` or
  `ElementSetName`; the region must exist, be nonempty and contain only 3D solid
  elements. The material is resolved from its ID. Names follow Prepomac's rule
  (letters, digits, `-`, `_`, parentheses; not digits only), have no surrounding
  spaces, are at most 128 characters and are unique ignoring case. Regions are still addressed by name: parts and element sets have no
  stable IDs yet.
- **Rename** changes only the section name and keeps the ID. Case-only rename
  is allowed; a no-op, a malformed name or a collision is rejected. Nothing in
  the model references a section by name, so no reference repair is needed.
- **Activation** toggles one section. A request for the state the section
  already has is rejected, so it cannot publish an identical revision and
  discard results.
- **Remove** deletes the section and leaves its material and region. Covered
  elements can become unassigned; `ProjectSections.Read` coverage reports this
  and remains the authority for solvability.

Every accepted command discards stale results. Undo restores the previous
snapshot including IDs; a retried operation ID returns its original receipt
without editing again, even after undo or recreation of the same name. A
deleted ID is rejected even if another section has since reused its name.

Section commands are refused before publication for projects that contain
custom CalculiX keywords. That is the existing `ProjectSections` rule: keyword
placement is positional and cannot yet be preserved across a section edit.

## Persistence

Section identity was introduced with archive version **8**. Current saves use
[v10 with region identities](M01_ELEMENTSET_COMMANDS.md#persistence), retaining this format.
The section format adds a checksummed
`section-identities.json` payload (identity-schema version 1, at most 10,000
entries and 2 MiB) beside `material-identities.json`. The map must cover every
section in the model exactly once, including section types that have no browser
editor. Unknown fields or versions, duplicate or empty IDs, missing entries and
dangling names are rejected by both the project and the scene reader. Section
identities cannot be stored without material identities.

Version 1–7 archives remain readable. Their section IDs derive
deterministically from the stored metadata, mesh and section name, with a seed
distinct from the material derivation, and are persisted by the next edit.
Portable binaries built before this change accept versions through 7 and
cannot open version 8 output.

Result attachment, the local solver path, the other editors and
`StaticProjectArchive.Save(path, openedProject)` preserve section IDs. The
name-addressed `ProjectSections.SaveCopy` used by the GTK and CLI hosts also
keeps the ID when it renames. Low-level `Save(path, model)` allocates new IDs
unless a map is supplied.

## Browser

Workspace readback adds `sectionIdentities`, `sectionRegions`,
`sectionEditingError` and, on each `sections` row, `id`, `regionType` and
`active`. The Action list offers **Create solid section**, **Rename section**,
**Activate / deactivate section** and **Remove section**. Section material
assignment now submits the section ID.

## Verification

```bash
bash scripts/test-portable.sh
bash scripts/start-web-workspace.sh --build   # stop it before the next checks
python3 scripts/test-web-workspace.py
(cd prototypes/VtkJsStreaming/src/client && npm test && npm run test:web)
```

Completed on 2026-11-11 on Linux: 6,245 portable checks pass, of which 3,230
are mesh/project characterization checks including the new
`ProjectSectionCommandChecks`; the HTTP acceptance passes with the section
lifecycle; 98 client unit tests and 3 Chromium workflows pass.

The characterization checks compare the **whole** persisted metadata document
around each command and allow only the addressed section to change. They also
cover v7 and legacy migration, ID preservation through unrelated edits,
rejected-request atomicity, retries after undo, branch and recreation, the
custom-keyword refusal and invalid identity payloads.

## Prepomac comparison

`scripts/run-section-lifecycle-parity.py` compares create, rename, case-only
rename, removal and recreation with the desktop application: six checkpoints
match exactly and twelve refused names agree. See the
[evidence report](evidence/M01-sections-2026-11-11/REPORT.md). The comparison
led to one change: section names now follow Prepomac's `NamedClass.CheckName`
rule instead of the earlier, looser 1–128 character rule.

## Not done

- **Section activation is not Prepomac behavior.** The desktop refuses it, so
  `section.set-active/1` is a web-only command pending a product decision.
- The Prepomac comparison covers one part and one element. Element-set regions,
  overlap and multi-part meshes are not compared.
- Changing an existing section's region, duplicating a section and section
  types other than 3D solid have no typed command.
- Parts, element sets, node sets, surfaces, steps, loads and boundary
  conditions still have no stable identity.
- The GTK viewer scripts were not rerun against archive version 8.
