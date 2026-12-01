# M07 — Geometry Operations & Supported Meshers

This document describes the portable-core, web-host, and 2-pane browser implementation of **M07 (`M07-T01` through `M07-T04`)** on `browser-pivot`.

## Scope Implemented

### 1. Geometry Import, Metadata, Measurements, Transforms & Exports (`M07-T01`)
- **CAD & STL Import (`POST /api/workspace/import`, `ProjectGmshImport`)**:
  - Accepts `.step`, `.stp`, `.iges`, `.igs`, `.brep`, `.geo`, and watertight `.stl` files alongside `.pma`, `.inp`, `.mesh`, `.msh`, and `.frd`.
  - Automatically estimates a default maximum element size (`EstimateDefaultElementSizeAsync`, ~bounding-box diagonal / 10) when `"auto"` or blank is supplied, while honoring explicit global `X-Mesh-Max-Size`, `X-Mesh-Min-Size`, `X-Mesh-Algorithm`, `X-Mesh-Order`, `X-Mesh-Optimize`, and `X-Mesh-Structured` / `X-Mesh-Divisions`.
  - Watertight `.stl` files are classified (`ClassifySurfaces` + `CreateGeometry` + `Surface Loop` + `Volume`) into closed solid meshes; non-watertight shells (e.g., `open_shell.stl`) are explicitly rejected without publishing a corrupt revision.
- **Metadata & Measurements (`GET /api/workspace/geometry`, `ProjectGeometry.Inspect`)**:
  - Reports retained source filename, format, byte length, SHA-256, OpenCASCADE topology counts (volumes, faces, curves, vertices, physical groups), overall & per-entity bounding boxes and dimensions, solid volume, exterior surface area, center of mass, per-part element-family breakdown (`C3D4`, `C3D8`, `C3D10`, `C3D15`, `C3D20`), and CAD-face to `CAD_FACE_*` / physical mesh surface mapping.
- **Geometry Model Tree & Filled-Face CAD Selection (`ProjectModelTree.Read(ReopenedStaticProject)`)**:
  - Prepends a `Geometry` branch (`Source`, `CAD Volumes`, `CAD Faces`, `Mesh Setup`) ahead of `Mesh` whenever a project retains CAD/STL geometry, while leaving `ProjectModelTree.Read(FeModel)` unchanged for mesh-only projects.
  - Clicking any `CAD Face` under `Geometry → CAD Faces` resolves its backing mesh surface and renders a crisp filled-face viewport highlight.
- **CAD Transforms (`POST /api/workspace/geometry/transform`, `ProjectGeometry.TransformAsync`)**:
  - OpenCASCADE `Translate`, `Rotate`, `Scale` (`Dilate`), and `Mirror` (`Symmetry`) on all or selected CAD volume tags, with both in-place Move and `Duplicata` Copy semantics.
- **Assembly & Per-Part CAD Exports (`GET /api/workspace/geometry/export`, `ProjectGeometry.ExportCadAsync`)**:
  - Exports joined assemblies or isolated individual CAD volumes (`?volumeTag=N`) as `.step`, `.brep`, `.iges`, tessellated `.stl`, or exact original retained source bytes.

### 2. Geometry Editing, Splitting & Repair (`M07-T02`)
- **OpenCASCADE CAD Editing (`POST /api/workspace/geometry/edit`, `ProjectGeometry.EditAsync`)**:
  - `SplitByPlane`: arbitrary plane (`Origin` + `Normal`, plus X/Y/Z midplane presets in the UI) using `BooleanFragments` to split solid volumes into conformal multi-volume cells sharing an imprinted interface.
  - `BooleanFuse` (`BooleanUnion`), `BooleanFragment` (`BooleanFragments`), and `BooleanCut` (`BooleanDifference`).
  - `RepairHeal`: runs OpenCASCADE `OCCAutoFix`, small-edge/face fixing, face sewing, tolerance control, and `Coherence`, reporting entity deltas and OCC warnings honestly.
  - `DeleteVolume`: removes selected CAD volume tag(s) while refusing to delete the sole remaining volume.
- **Explicit Topology Binding & Atomic Rollback**:
  - Every CAD transform or topology edit stores the updated `.brep` + newly SHA-256-bound `ProjectCadTopology`, explicitly invalidates any stale `CadFaceMeshSize` (`faceSizingInvalidated: true` + notice), and leaves the previous committed revision untouched on failure or cancellation.

### 3. Mesher Settings, Native Job Lifecycle & Honest Tool Blocking (`M07-T03`)
- **Persistent Gmsh Mesher Setup (`POST /api/workspace/geometry/remesh`, `ProjectGeometry.RemeshAsync`)**:
  - Persists global `MeshingParameters` (`MaxH`, `MinH`, 1st/2nd order), `TetrahedralGmsh` (`Automatic`/`Delaunay`/`Frontal`/`Hxt`, `Optimize`), local `BoxMeshSize`, and source/topology-bound `CadFaceMeshSize` inside versioned `.pma` archives.
  - Managed `NativeJob` execution links HTTP `RequestAborted` and workspace `OperationTimeout` so cancellation or timeout terminates the child `gmsh` process and deletes staged files cleanly.
- **Explicit Blocking of Unavailable Meshers**:
  - `ProjectGeometry.ProbeCapabilities` probes the host at runtime: on this Linux host it reports **Gmsh 4.14.0-git (OpenCASCADE 7.9.2)** as `available`, while absent **Netgen**, **MMG (`mmg3d_O3` / `mmgs_O3`)**, and **QuadWild** are explicitly reported as `blocked_unavailable`.
  - Requesting an unavailable mesher via `mesher: "netgen" | "mmg" | "quadwild"` is refused (`NotSupportedException` / HTTP 400) rather than silently falling back to Gmsh.

### 4. Structured, Sweep, Revolve, Mixed-Cell Mapping & Geometry-to-Result Workflow (`M07-T04`)
- **Extended MSH 2.2 Solid & Surface Reader (`GmshMsh2Reader.cs`)**:
  - Added full CalculiX node-ordering conversion, positive-volume & straight-midpoint validation, and multi-face surface reconstruction for:
    - `C3D8` (`LinearHexaElement`, MSH type 5) + linear quads (type 3)
    - `C3D20` (`ParabolicHexaElement`, MSH type 17) + 8-node serendipity quads (type 16)
    - `C3D15` (`ParabolicWedgeElement`, MSH type 18) + 6-node triangles (type 9) & 8-node quads (type 16)
  - Passes `-setnumber Mesh.SecondOrderIncomplete 1` to Gmsh so 2nd-order structured/extruded hexes and wedges emit CalculiX-compatible serendipity 20-node hexes and 15-node wedges.
- **Transfinite Structured Hex & Face Sweep/Revolve**:
  - Transfinite recombined hexahedral meshing (`TransfiniteRecombine`, `TransfiniteDivisions`) meshes compatible multi-block assemblies (e.g., `sweep_grid4.brep`, `revolve_ring.brep`) into conformal `C3D8`/`C3D20` hexahedra with zero inverted elements.
  - `SweepFace` and `RevolveFace` extrude selected CAD faces with `Layers{n}; Recombine;`, generating conformal structured `C3D15` parabolic wedges / `C3D20` hexahedra attached cleanly to the source solid.
- **Complete Geometry-to-Result Chain**:
  - Verified end-to-end: CAD/STL upload → Gmsh volume meshing → CAD-face BC & pressure authoring → CalculiX `.inp` export → real `/usr/bin/ccx` solve → FRD/DAT upload → displacement summary inspection → server restart preserving retained CAD SHA-256, topology, Gmsh setup, and results.

## Explicit Open Gaps (Why M07 Remains `in_progress`)
1. **Desktop-oracle differential runs**: Headless Linux verification confirms portable core, HTTP/CalculiX, and Chromium WebGL2 behavior, but differential comparison against native desktop PrePoMax has not yet run on a desktop-capable host.
2. **Unavailable external meshers**: Netgen, MMG, and QuadWild are not installed in this environment and are explicitly blocked (`blocked_unavailable`) rather than falsely passed.
3. **2D shell element persistence & advanced OCC features**: Portable `StaticModelMetadata` currently targets 3D solid elements (`C3D4`, `C3D8`, `C3D10`, `C3D15`, `C3D20`); 2D shell families (`S3`/`S4`/`S6`/`S8`), OCC face offset/defeature/periodic-face splitting, and desktop-style plain-compound cell grouping remain open for follow-up parity work.
