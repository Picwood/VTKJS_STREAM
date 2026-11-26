# Large-model viewport and editing

## Viewport

The local read-only Chromium viewer prepares the exact exterior surface on its
first open. It reuses the latest prepared surface when the archive and exporter
build match. It verifies the saved scene, including the original node and element
IDs, before publishing through the existing VTK.js protocol. The editable
companion and solver handoff validate the archived deck against the model.
Use the [prepared surface benchmark](BASELINE.md#prepared-exterior-surface)
to compare first paint and orbit independently.

For larger viewports, test an overview followed by full-resolution chunks loaded
and evicted by visibility and a browser memory budget. Preserve original node
and element IDs and bounds for exact selection and probing when using a
simplified display. Keep the full volume mesh available for section views and
internal inspection.

Reuse topology and geometry resources across scalar changes. Stream scalar values
and matching displacement for the displayed frame to the needed chunks. Prioritize
the latest field, frame and camera request. Cancel superseded work and reject stale
responses at the view and workspace revision boundaries.

The web workspace and read-only Chromium viewer reuse the current result scene
for scalar-only changes. Reuse requires the same verified archive. At scale
zero, results can move between frames. With deformation, reuse requires the
same displacement frame and scale. A new displacement frame or scale uses a
complete scene publish. The renderer commits field labels and scalar resources
together and keeps one previous scalar generation available for in-flight reads.
The [warm brake benchmark](BASELINE.md#scalar-only-field-changes) records request
latency and transfer size.

For eligible binary results, both full scene publishes and scalar-only updates
evaluate the selected field on the exact exterior nodes. A deformed scene also
keeps only those nodes' matching displacement values. The full archive remains
available for full-model analysis. See the
[surface result benchmark](BASELINE.md#surface-only-result-values).

| Test | Pass condition |
| --- | --- |
| Open and orbit | Open real MAG120 geometry, then the large results fixture. Record first usable paint, transfer, browser memory and physical-GPU orbit on each |
| Stress and deformation | Change frames and components and verify numerical probes, legends and deformed positions against the reference. Observe warm field latency and geometry transfer |
| Exact picking | Pick known nodes, elements and faces in coarse and refined views. Test clipped sections and partially visible parts against authoritative membership |
| Resource lifecycle | Cycle projects and fields, orbit through disjoint regions, cancel slow loads and verify that old chunks are released and stale responses never replace the current view |

The [synthetic renderer report](../../prototypes/VtkJsStreaming/docs/benchmark-report.md)
provides a protocol and rendering reference. Large-model qualification uses the
real workflow and records the host and browser stages separately.

## Editing and export

Retain immutable mesh and result artifacts while edits to materials, loads,
steps and region definitions publish a new definition revision. Use the existing
project command contracts and preserve persistent IDs and link updates. Undo and
redo may reuse shared artifacts with revision-specific references. Mesh-changing
operations produce a new mesh revision and build its topology and viewport data.

Keep authoritative set memberships on the server. Return counts and bounded
geometry for previews, and fetch IDs in bounded batches for inspection. Keep
result association tied to the relevant project revision so results from an older
setup cannot be presented as current after an edit.

| Test | Pass condition |
| --- | --- |
| Small definition edit | Change a material, load and set on a qualified project. Measure time and disk writes. Reuse the same mesh artifact and preserve references after undo, redo and restart |
| Large selection | Verify exact authoritative membership for a large part or set and bounded preview size. Round-trip solver labels through save/reopen |
| Deck export | Stream the export from the committed revision. Compare the regenerated CalculiX deck with the reference after normalizing known nondeterministic metadata |
| Failure and recovery | Simulate stale edits, cancelled exports and interrupted writes. Recover the last committed revision and keep its model and results usable |
