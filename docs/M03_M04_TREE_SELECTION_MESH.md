# M03 & M04 — Model Tree, Filled-Face Selection, Navigation & Mesh Maintenance

Date: 2026-11-26

## 1. Filled-Face Surface & Element Selection Rendering

Interactive surface/element picking and Model Tree selection previously rendered wireframe-only triangle lines (showing internal quad diagonals) or node dots. Both paths now render **solid filled faces** with clean perimeter/crease framing and zero coplanar z-fighting:

- **Overlay geometry builder** (`prototypes/VtkJsStreaming/src/client/src/selectionOverlay.ts` — `buildFilledFaceOverlay`):
  - Compacts unique vertices referenced by selected triangles and emits filled triangle polygons (`polys`).
  - Extracts clean boundary/crease/element-boundary edges (`borderLines`) while omitting coplanar interior tessellation diagonals (e.g., a selected quad face renders as a filled quad with 4 outer edges, never a split diagonal).
- **Depth layering** (`prototypes/VtkJsStreaming/src/client/src/vtkSceneView.ts`):
  - Base mesh faces: polygon offset `(0, 0)`.
  - Selected surface / element filled faces (`opacity = 0.76`, PrePoMax crimson `[0.92, 0.21, 0.22]`, shaded ambient/diffuse): polygon offset `(-1, -2)`.
  - Mesh element edges overlay: line offset `(-1, -4)` so element seams stay crisp over filled selections.
  - Selected surface outer perimeter & sharp creases: line offset `(-2, -6)`.
- **High-capacity tree highlighting** (`portable/PrePoMax.Application/ProjectModelTree.cs` — `ProjectModelTree.Highlight`):
  - Resolves up to 100,000 faces (`kind: "surface"`, `faceNodes`), elements (`kind: "element"`, `elements`), or nodes (`kind: "node"`, `nodes`) for immediate filled rendering on tree selection, reporting explicit truncation notices without altering stored regions.

## 2. M03 — Model Tree, Viewport Interaction & Navigation

- **Model Tree identity, visibility & activation** (`ProjectModelTree.cs`, `ProjectParts.cs`, `workspace.ts`, `treeActions.ts`):
  - Preserves the full PrePoMax branch order (`Model` / `Analyses`) with inline `+` creators, context menus, and inspector cards.
  - Mesh Parts expose inline viewport visibility eye buttons (`.tree-eye-btn`) that hide/show parts in WebGL without mutating saved sets/surfaces, plus command-backed Rename (updating dependent sections/loads) and Activate/Deactivate (requiring at least one active part; inactive parts are excluded from solver export via `CalculixFileWriter.GetActiveInputText`).
  - Unsupported definitions (e.g., cylinders, distributions, initial conditions, defined fields) remain inspectable with explicit read-only diagnostics.
  - Expanded tree branches (`sessionStorage` scoped by `projectId`) and selected tree keys (persisted server-side across edits, undo/redo, and full reloads) survive updates cleanly.
- **Viewport camera, projection, box zoom & navigation** (`vtkSceneView.ts`, `viewportNavigation.ts`, `workspace.html`, `workspace.ts`):
  - All 7 camera presets (`Isometric`, `Front`, `Back`, `Left`, `Right`, `Top`, `Bottom`) and `Fit model`.
  - `Ortho` / `Persp` projection toggle (`setParallelProjection`).
  - Rubber-band `Box zoom` working in both Orthographic and Perspective modes.
  - Selectable `Standard` (VTK trackball) and `PrePoMax` (CATIA chord: Middle pan, Middle+Left/Right rotate, side-release drag-zoom, wheel zoom) navigation modes with leak-free pointer capture cleanup across `pointerup`, `pointercancel`, `lostpointercapture`, and `window.blur`.
  - Clean right-click **Viewport Context Menu** (Fit, Isometric, Toggle Projection, Hide picked part, Show all parts, Clear selection) suppressed cleanly after navigation chords/drags.

## 3. M04 — Mesh Append, Region Lifecycle, Coordinate Systems & Maintenance

- **Mesh append (`POST /api/workspace/mesh/append`, `ProjectMeshAppend.cs`)**:
  - Appends `.inp`, `.msh` (Gmsh 2.2), or `.mesh` (Medit) into an existing project.
  - Explicitly offsets incoming node, element, and part IDs; never welds coincident nodes implicitly.
  - Explicitly renames colliding parts, node sets, element sets, and surfaces, remapping internal surface backing element-set and node-set references cleanly and returning a structured `MeshAppendReport`.
  - Fails atomically on invalid input without altering the existing project or revision.
- **Region lifecycle & Coordinate Systems (`ProjectNodeSetEditing.cs`, `ProjectElementSets.cs`, `ProjectSurfaceEditing.cs`, `ProjectCoordinateSystems.cs`, `ProjectSupportEditing.cs`)**:
  - Completes `Duplicate` alongside create/edit/rename/remove for Node Sets, Element Sets, and Surfaces.
  - Adds Cartesian (`Rectangular`) and `Cylindrical` 3D local coordinate systems under `Features -> Coordinate Systems` with dependent reference repair on rename, removal guards while referenced, direct selection in the Support editor, PMA persistence, and CalculiX `*Transform` export.
- **Mesh transforms, quality diagnostics & command-backed element deletion (`ProjectMeshMaintenance.cs`, `GET /api/workspace/mesh/quality`, `meshToolsEditor.ts`)**:
  - Part transforms (`Translate`, `Rotate`, `Scale`, `Mirror`) with in-place or `Copy` modes; source parts stay untouched when copying, and mirrored / negative-scale solid elements are re-oriented via `FeElement.Mirror()` to maintain positive Jacobians.
  - Quality diagnostics compute per-part and global min/max solid volume, minimum corner scaled Jacobian (`< 1e-6` flags inverted/degenerate solid elements, matching PrePoMax's `InvertedElements` corner determinant rule), and maximum edge aspect ratio; supports highlighting bad elements in filled red and saving them as a diagnostic element set.
  - Command-backed element deletion removes selected/bad elements and orphaned nodes, shrinks or drops unreferenced empty parts/sets/surfaces, refuses deletions that would empty referenced definitions or leave a 0-element model, and supports exact Undo/Redo restoration.

## 4. Verification & Remaining Scope

- Verified end-to-end across `.NET` characterization (`M03M04Checks.cs`, 4,374 checks in `en-US` and `it_IT.UTF-8`), Vitest client unit suites (`33 files, 126 tests`), live HTTP + real CalculiX (`/usr/bin/ccx`) acceptance (`scripts/test-m03-m04-r1.py` plus M01–M06 regressions), and Playwright Chromium WebGL2 E2E (`14/14` tests including `m03-m04.spec.mts` with visual screenshot inspection).
- Desktop-oracle differential runs against native PrePoMax remain open (`status: "in_progress"` in `docs/parity/plan.json`) until executed on a desktop-capable host.
