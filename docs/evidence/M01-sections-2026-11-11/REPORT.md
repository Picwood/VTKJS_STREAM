# Section lifecycle commands — 2026-11-11

Solid-section creation, rename, removal and recreation through the shared typed
command path were compared with the desktop Prepomac application. M01-T01/T03
remain **in progress**. See the [API contract](../../M01_SECTION_COMMANDS.md).

## Results

| Check | Outcome |
| --- | --- |
| Initial, created, renamed, case-only renamed, removed and recreated section states against Prepomac | All six match exactly |
| Six creation names and six rename targets that Prepomac refuses (spaces, `#`, digits only, padding, case-insensitive and exact collisions) | The web refuses all twelve without mutation |
| Creation with an unknown material | Both applications refuse |
| Corrupted material, covered elements, rename, removed target, accepted bad name and activation state | All six detected |
| Section activation | **Deviation**: Prepomac refuses it; the web accepts it |
| Portable suite | 6,245 checks passed |
| Real HTTP acceptance, 98 client unit tests, three Chromium workflows | Passed |

The reference adapter uses the unchanged public `sections.add_solid`,
`sections.rename` and `sections.remove` APIs on the cube fixture. Each
checkpoint compares section order, name, material, activation state, section
type and the **element IDs the section covers**. Region names are not compared:
Prepomac stores a selection-derived region, the web a part name.

## What the comparison changed

The first run showed the web accepting section names Prepomac refuses.
`ProjectSections` now applies Prepomac's `NamedClass.CheckName` rule (letters,
digits, `-`, `_`, parentheses; not digits only; `Missing` reserved). This also
tightens the name-addressed section editor used by the GTK and CLI hosts.

## Deviations and limits

- **Activation.** `sections.deactivate` raises "Activating and deactivating a
  section is not supported." in Prepomac. The web `section.set-active/1`
  command has no desktop counterpart. The runner records the raw failing
  comparison in `comparison.json` and does not count it as parity.
- **No-op rename.** Prepomac silently ignores a rename to the identical name;
  the web rejects it. Not part of the compared checkpoints.
- The fixture has one part and one element. Element-set regions, overlapping
  coverage, multi-part meshes, other section types, region change and
  duplication were not compared.
- Persistent section IDs have no desktop equivalent and are qualified by the
  characterization and HTTP checks only.

## Repeat

```bash
python3 scripts/capture-prepomac-baseline.py --output artifacts/parity/NEW-reference
python3 scripts/run-section-lifecycle-parity.py \
  --baseline artifacts/parity/NEW-reference/manifest.json \
  --output artifacts/parity/NEW-section-lifecycle
```

Build the browser and renderer first and stop any interactive host. Source or
runtime drift aborts the runner. Outputs must be new directories.
