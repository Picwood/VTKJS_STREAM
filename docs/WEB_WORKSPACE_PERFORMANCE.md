# Workspace reads and scene reuse

A large imported mesh exposed repeated full archive reads in `Workspace.Describe`.
Identity maps, editor summaries, the tree and fields each independently reopened
and validated the project. Every refresh repeated those reads, and tree highlighting
opened the project again. The browser also destroyed and downloaded the scene on
an unchanged Refresh action.

The host now validates and retains one read snapshot per workspace revision.
Read-only application queries accept the already opened model/project. The complete
workspace DTO and field catalogue are cached for that revision. Tree highlighting
and mesh selection reuse the same validated mesh. Every accepted import/edit/result
attachment and undo/redo clears these caches through the existing invalidation path.
Rejected requests and identical command retries retain the current revision's cache.
All requests remain behind the workspace gate; caches are private to their owner.

Identical scene requests reuse the current published scene. Changing the revision,
result field or deformation scale publishes the required scene. Browser Refresh
retains a fully loaded view when its revision/field/scale are unchanged, preserving
the camera instead of repeating geometry transfer and VTK initialization. Failed
or incomplete loads are not cached as complete scenes.

Local measurements on the user's 316,930-node/210,192-element mesh:

| API workspace description | Before | After |
| --- | ---: | ---: |
| First read after opening | 32.214 s | 1.910 s |
| Repeated unchanged read | 46.518 s | 0.002 s |

These are individual local wall-clock measurements, with other validation work
running; they are not general latency guarantees or camera/FPS measurements. Both
runs used the same PMA and verified identical consecutive description payloads.
Archive import/publication, mutations, initial renderer preparation and initial
selection topology construction still perform their necessary work. This does not
claim those paths or GPU navigation now take 2 ms.

Regression coverage includes existing edits/imports/undo/redo/result invalidation,
owner-isolated rendering, repeated scene identity, browser Refresh without another
scene publication, and result catalogue precedence with binary plus FRD payloads.

## Selecting objects and opening editors

Tree inspection now opens the editor immediately. Its optional region preview runs
in the background without making the whole page inert. Selecting another object
aborts the previous preview; stale responses cannot overwrite the current object's
selection or error display. A preview limit is shown as a local hint, leaving the
editor usable. Region editors load their own complete membership rather than also
requesting a duplicate tree preview. Read-only membership initialization can run
while a refreshed editor is being restored after a model operation; obsolete queued
loads are discarded.

A browser regression deliberately holds a tree-preview response, opens another
editor while it remains pending, releases the stale response, then opens a node
set from the tree and checks its four-node membership. Six browser workflows and
the HTTP suite cover this change. No new camera/FPS claim is made.
