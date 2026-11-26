# Browser mesh selection

Implemented 2026-11-11. The browser workspace selects mesh nodes, elements or
exterior element faces in the 3D viewport and applies them to node sets, element
sets and element-face surfaces. It reuses the native selection services
built for the GTK host ([node-set mesh selection](LINUX_NODE_SET_MESH_SELECTION.md));
no selection algorithm runs in JavaScript.

## Workflow

Choose **Create/Edit node set**, **Create/Edit element set** or **Create/Edit
surface** in the Action list, or click a set or surface in the model tree. The selection panel stays active while that editor
is open. Editing starts from the set's stored membership and can rename it.

| Mode | Node set | Element set | Surface |
| --- | --- | --- | --- |
| Node | Closest node of the picked face, including midside nodes | Elements that contain that node | Exterior faces touching that node |
| Element | All nodes of the picked element | The picked element | Exterior faces of the picked element |
| Edge / Edge angle | The mesh edge, or its growth under the angle limit | Elements that hold an edge of it | Exterior faces along it |
| Face / Face angle | The mesh face, or its growth under the angle limit | Elements that own a whole face of it | The exterior faces covering it |
| Part | All nodes of the picked part | All elements of the picked part | All exterior faces of the part |

The angle limit is 0–180°, default 30°. The element and face rules are those of
the desktop controller's `GetElementIdsAtPoint` and
`GetVisualizationFaceIdsAtPoint`. A face is identified as Prepomac does:
`elementId × 10 + face index`. Faces are selected in the viewport only; there
is no ID entry for surfaces. A rectangle selects, for element
sets, the elements touching it (Node), wholly inside it (Element) or the
intersected parts (Part). For surfaces it follows
`GetVisualizationFaceIdsFromFrustum`: exterior faces of those elements with a
whole face inside, or every exterior face of an intersected part.

A plain click replaces the selection; **Shift** adds, **Ctrl** (or Cmd) removes
and **Shift+Ctrl** keeps the overlap. A drag without **Rectangle selection**
rotates the camera as before. With Rectangle selection on (Node, Element and
Part modes) a drag queries the **whole mesh**, interior nodes included, and the
camera does not move. **Undo selection** steps back through up to 32 changes;
**Clear**, **All** and **Invert** act on visible active parts. IDs and
`START:END[:STEP]` ranges can replace, add to or remove from the selection.

The selection is provisional. Nothing changes in the project until **Apply to
model**, which creates one revision. It is discarded when the project revision
changes or another editor is chosen.

## Contract

All routes need the workspace cookie. POST routes also need the same-origin
header and an `If-Match` equal to the current revision, so a stale tab cannot
select on an old mesh. They read the current snapshot and change nothing.

`{target}` is `nodes`, `elements` or `faces`. Every reply is `{ ids }`; face
replies add `faceNodes`, the nodes of each face in the same order, for the
highlight. `faces/ids` is refused.

| Route under `/api/workspace/mesh-selection/{target}` | Request |
| --- | --- |
| `POST /pick` | `mode`, `elementId`, `triangleNodes[3]`, `point[3]`, `angle` |
| `POST /rectangle` | `mode`, `corners[8][3]`, optional `sectionPoint`, `sectionNormal` |
| `POST /ids` | `expression` |
| `GET /universe` | — |
| `GET /set?name=` | — (membership of an existing node or element set) |

The browser sends the rendered triangle's three source node IDs and the hit
point; the server validates that triangle against a real exterior mesh face
before resolving topology. Rejections return HTTP 400 with the service's own
path-free reason, not the workspace's generic rejection text.

`POST /api/workspace/edit` gained `nodeset-save` (`name`, optional `newName`,
`nodes`), which calls the existing `ProjectNodeSets.SaveCopy` and keeps its
guards: references follow a rename and a set that supplies an element surface
cannot change membership. `nodeset-add` is unchanged. `elementset-add` and
`elementset-save` (`name`, optional `newName`, `elements`) do the same through
`ProjectElementSets`; workspace readback lists `elementSets`. `surface-add` and
`surface-save` (`faces`) call `ProjectSurfaces.AddCopy`/`SaveCopy`, so a renamed
surface keeps its references (pressure loads); readback lists `surfaces` with
their type and face count. Node-based surfaces are not offered for face editing.
Surface membership written from a selection is bounded at 100,000 faces; the
earlier 100-face bound remains for the GTK listing and previews.

## Mesh edges and scene reuse

**Mesh edges** in the view toolbar (on by default) draws element edges over the
surface. They are derived in the browser from the loaded triangles
(`meshEdges.ts`): an edge shared by two triangles of the same element with
nearly equal normals is a tessellation line and is hidden. This is a heuristic,
not streamed mesh topology; a second-order face curved by more than 30° would
show its tessellation lines.

**Apply to model** no longer reloads the 3D scene. The pilot's edits never
change the mesh, so the loaded geometry, camera and edges stay. Only a
displayed result field is replaced, because the edit discards its results.
Open/import, Undo/Redo and Refresh still reload.

## Structure

- `portable/PrePoMax.Web`: routes, and one cached `ProjectMeshSelectionSession`
  per workspace so repeated picks reuse the validated mesh and topology.
- `src/client/src/meshSelection.ts`: selection combination and history. It is
  not node-specific, so element and face targets can reuse it.
- `src/client/src/workspace.ts`: panel, pointer handling and highlight.
- `VtkSceneView.getTriangleSourceNodeIds`: maps a picked triangle to mesh nodes.

## Limits

- **Solid faces only.** Shell front/back faces, which the desktop distinguishes
  by view direction, are not selectable; the pilot imports solid meshes only.
- **Sliver triangles.** On second-order meshes the renderer emits thin
  triangles along curved element edges (2–5% of triangles by count, negligible
  area). A click that lands on one is rejected with "does not identify an
  exterior mesh face"; click again beside it.
- Selection is refused while a displaced result is shown; display the mesh
  geometry or set the displacement scale to 0.
- At most 100,000 nodes. The highlight draws exterior nodes; interior nodes
  from a rectangle are counted and saved but not drawn.
- Node-set, element-set and surface create/edit still use the untyped edit route: no stable region IDs
  or receipts yet.
- **Not compared with Prepomac.** The services port the original controller's
  algorithms and have characterization checks, but no differential run against
  the desktop application's selection has been made.
- Geometry/CAD selection, selection-history persistence and physical-GPU
  qualification are open, as for the GTK host.

## Verification

Completed 2026-11-11 on Linux: HTTP acceptance covers every mode, rectangle,
IDs, rejections, revision binding and create/edit on a unit cube; a Chromium
test uses real clicks, modifier keys and a rectangle drag in the viewport;
107 client unit tests pass. On a 13,536-node C3D15/C3D20R model every pick
mode resolved in about 100 ms or less and full-mesh rectangles in under 50 ms
on the development workstation. On that model a face pick on each cylindrical
surface returned exactly the elements owning that surface, and a sweep of all
18,048 rendered triangles was accepted except the 576 slivers described above.
A Face angle pick on the outer cylinder selected its 960 faces in under one
second, highlighted only those faces, and saved a surface that the CalculiX
input writes as `*Surface, Name=outer, Type=Element` over `__surface_1_S2`.

Surface actions now use [persistent surface commands](M01_SURFACE_COMMANDS.md),
including rename with omitted unchanged membership, unused removal and undo/redo.
