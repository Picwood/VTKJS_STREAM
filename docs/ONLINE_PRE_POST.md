# Browser pre- and post-processing pivot

Decision: 2026-11-06. The project owner selected **browser model editing →
CalculiX input export → external solver → result upload → browser post-processing**
as the first online product workflow. Server-side solving is outside this first
release. This supersedes native GTK feature parity as the primary delivery
target; existing engineering workflows, model-tree requirements and validation
evidence still apply.

Ultimate scope clarification (2026-11-06): the target is **functional parity
with the current Prepomac checkout**, including its composites, scripting,
advanced results and custom tools. The externally solved browser workflow is
the first release, not the final feature ceiling. See the
[Prepomac parity inventory, source boundaries and acceptance criteria](PREPOMAC_WEB_PARITY.md).
The [detailed implementation roadmap](PREPOMAC_IMPLEMENTATION_ROADMAP.md) and
[test catalogue](PREPOMAC_PARITY_TESTS.md) now define the milestone order,
dependencies and source-matched acceptance gates.

M01 has started with [shared material commands](M01_MATERIAL_COMMANDS.md):
partial elastic edits, operation receipts, revision checks and retry-safe
publication through the existing snapshot history. Materials now have persistent
IDs and browser rename, including section-reference updates. Creation, solid-section
assignment and unused removal also use typed commands and receipts. Persistent section and node-set IDs/commands are also available; node-set edits
retain typed references and support viewport membership selection. See the
[node-set command contract](M01_NODESET_COMMANDS.md). Element sets now have the
same persistent command lifecycle; see the [element-set contract](M01_ELEMENTSET_COMMANDS.md).
Surfaces now also have persistent IDs, typed face membership/rename/unused-remove
commands and undo/redo; see the [surface contract](M01_SURFACE_COMMANDS.md).
The milestone remains open.

## Run the first slice

From `PERSONAL/Linux_Port_trial/VTKJS_STREAM`:

```bash
bash scripts/start-web-workspace.sh --build
```

Open **http://localhost:5180**. Subsequent launches can omit `--build` when the
sources have not changed. `PREPOMAX_WEB_PORT` selects another local port;
`PREPOMAX_DOTNET` selects the .NET executable. `PREPOMAX_WEB_WORK_ROOT` selects
the workspace storage directory. It defaults to
`$XDG_CACHE_HOME/prepomax/web-work` or `~/.cache/prepomax/web-work`.
Build prerequisites are .NET 10
and the Node/npm versions used by the existing VTK.js client. The launcher
allows the existing .NET 8 renderer to use the installed newer Linux runtime.
Neither GTK nor ActiViz is required by this web host.

This is a **local, loopback durable workspace host**, not yet a public HTTPS internet deployment. It listens
only on loopback and validates the Host header. Owners can either use the default
durable local session or register/sign in with password-backed accounts to manage
multiple isolated projects. Owners, hashed sessions, atomic project manifests,
command receipts, tree selection and content-addressed artifacts persist across
server restarts under `PREPOMAX_WEB_WORK_ROOT`. Graceful shutdown retires child
renderer processes and transient scratch files without deleting committed work.
Configurable quotas bound sessions, projects per owner, active renderers, upload/expanded
sizes, retention history and per-owner disk usage. See [M02 durable workspaces](M02_DURABLE_WORKSPACES.md).
Public HTTPS termination and external identity providers remain online deployment gates.

## Implemented browser workflow

1. Open a supported portable PMA, or import a flat CalculiX/Abaqus INP deck (supported mesh/material/solid-section import), ASCII Medit MESH or
   ASCII Gmsh MSH 2.2. For a mesh, supply the initial elastic modulus and Poisson
   ratio in a consistent unit system. The production importer creates solid
   sections and a static step. Unsupported INP features are skipped with an import report. Supported elastic/density
   tables and solid-section assignments are retained. Supported [static histories](M04_INP_STATIC_HISTORIES.md), displacement supports
   and translational nodal forces also import, with inheritance and bounded OP
   resets under explicit CalculiX/Abaqus rules. [Relative tabular amplitudes](M04_INP_AMPLITUDES.md)
   retain curves, condition links and time-base propagation. Unsupported/incomplete history
   blocks stop later dependent steps and remain reported.
   Declared unsupported sections stay unassigned. Mesh-only sources use the entered
   defaults. A single untransformed Abaqus instance is supported; more complex assemblies
   and arbitrary PMX import remain unsupported. See [INP import behavior](WEB_INP_IMPORT.md).
2. Navigate the production model hierarchy. Select a region object to request
   server-resolved node highlighting within existing preview limits. The tree
   preserves the [reference hierarchy](LINUX_MODEL_TREE_TARGET.md). Inspectable
   objects without web editors are identified as such.
3. Create/edit/rename constant elastic materials, assign materials to existing
   solid sections, remove unused materials, create/rename/activate/remove solid
   sections ([section commands](M01_SECTION_COMMANDS.md)), create and edit node sets, element sets
   and element-face surfaces by [selecting on the mesh](WEB_MESH_SELECTION.md), create explicit-ID node sets, [create/edit/rename/remove fixed and
   displacement/rotation supports](M05_SUPPORT_EDITING.md), create/edit
   nodal forces and [edit static steps](M05_STEP_EDITING.md), including duplication,
   activation and explicit condition copying. Force creation uses **force per node**.
   Existing supported surface-traction force components can also be edited.
   Domain validation comes from the existing portable services. Local-coordinate/equation and non-node-set boundary editors, contacts,
   constraints, mesh append and the remaining native editors are not yet exposed
   in the web UI. Support amplitude links remain preserved. [Tabular amplitude editing and
   assignment](M05_AMPLITUDE_EDITING.md) is available through the tree and Action
   menu, with a live preview and guarded unused removal. Static step settings,
   duplication/activation/removal and explicit condition copying are also available.
   Durable storage and restart recovery remain the next release priority.
4. Use Undo/Redo or download the current PMA. Each accepted edit changes the
   workspace revision and discards that revision's stale result payloads. Undo
   can restore a result-bearing snapshot. Concurrent stale-tab mutations fail
   with HTTP 409 and require Refresh rather than silently overwriting work.
5. Export the current CalculiX input and run the solver externally. The downloaded
   filename identifies the workspace revision. Export does not certify that
   the model is physically well posed or complete.
6. Upload the FRD for that revision under Results. Attachment checks node IDs,
   coordinates, element types and connectivity against the editable model before
   accepting a new snapshot. Incompatible/malformed uploads preserve the current
   project. Old DAT and binary result payloads are discarded on FRD replacement.
   **FRD mesh compatibility does not establish solver-input provenance**: the
   user must supply results from the current material/load/setup revision.
7. Select a static real nodal field/component/frame and displacement scale. The
   VTK.js viewport displays progressive geometry, scalar colors, the legend,
   camera views, contours and deformed geometry. The pilot does not yet expose
   DAT histories, animation, complex results or the entire renderer interaction
   surface.

The local pilot accepts PMA uploads up to 1 GiB with up to 1.5 GiB of expanded
payloads. Its PMA intake also checks a 2 GiB budget for the upload plus retained
workspace archive history. Projects above 64 MiB on disk or 128 MiB expanded
open for read-only geometry and result viewing. Large PMAs need a portable
external mesh and either indexed binary results or no field results. They
support project download and Undo. Editing, input export and attaching FRD
belong to editable revisions. INP and FRD uploads allow up to 64 MiB. Other
mesh imports have a 32 MiB limit and their own element and count bounds.

The import shows upload progress and offers cancellation during validation.
The host streams to private workspace files and accepts a revision after
validating the archive, preparing geometry and indexing its binary results.
The [brake browser qualification](large-model/BASELINE.md#large-pma-web-intake)
covers the large archive path.

Accepted read-only PMAs with eligible binary results can reuse the local
prepared index on a fresh workspace upload. This cache survives host shutdown
and checks the complete uploaded archive against the saved digest. The
[web reopen benchmark](large-model/BASELINE.md#prepared-results-in-the-web-workspace)
separates result preparation from the rest of the import.

Read-only workspace data and unchanged scenes now reuse the current revision;
see [large-mesh measurements and cache behavior](WEB_WORKSPACE_PERFORMANCE.md).

## Application boundaries

```mermaid
flowchart LR
  B[Browser workspace and VTK.js] --> W[PrePoMax.Web gateway]
  W --> A[PrePoMax.Application]
  A --> C[Production mesh, model, results and PMA services]
  W --> R[Private renderer process per workspace]
  B -->|Download INP| S[External solver]
  S -->|Upload FRD| B
```

| Component | Implementation / responsibility |
| --- | --- |
| Browser application | `prototypes/VtkJsStreaming/src/client/workspace.html` and `src/workspace.ts`; separate Vite entry beside the existing embedded renderer |
| Web gateway | `portable/PrePoMax.Web`; cookie ownership, revision checks, bounded upload staging, history, streaming downloads and allowlisted renderer reads |
| Domain/application layer | Existing `portable/PrePoMax.Application` operations; `ProjectExternalResults.AttachCopy` adds validated external FRD attachment |
| Rendering | Existing production renderer and `RendererHost`; one process and result session per workspace, read-only manifest/resource gateway |
| Project representation | Existing PMA/production FeModel; no separate browser-side engineering model |

The renderer has singleton scene state **within each process**. One shared
renderer process for all web users would overwrite scenes. The pilot deliberately
owns one private process per active rendering workspace. Renderer host/session
credentials never reach the browser. The gateway exposes only current-workspace
manifest and resource reads; it does not proxy host-control APIs, session creation
or arbitrary renderer commands. Browser mutations require a custom header and
same-origin requests. Requests are serialized within a workspace, including
streamed resource reads, while different workspaces have independent locks.

PMA snapshots currently use a private temporary directory per workspace. Reads
and edits continue to reopen/validate archives; this is an intentionally bounded
first slice, not a claim of efficient large-project multi-user operation. Result
catalog inspection still uses `ProjectResults.List`; the renderer uses the
existing retained/indexed session for publication. Avoid inferring cross-request
cache efficiency or a memory quota from those APIs.

## Next delivery gates

| Milestones | Deliverable | Acceptance |
| --- | --- | --- |
| M00–M01 | Reference baseline, shared commands and project preservation | Matched fixtures/assertions; lossless edits/reopen and explicit unsupported-content refusal |
| M02 | Hosted ownership, persistence and resource isolation | Durable owned projects/artifacts, atomic restart recovery, access controls, quotas and cleanup |
| M03–M05 | Priority browser authoring workflow | Tree/selection, mesh append and full region lifecycle, static sections/supports/loads/constraints/contacts and outputs |
| M06 + M02 | First hosted external-solver release | Input/handoff comparison, external solve, validated FRD/DAT and core fields/histories, save/restart/reopen; HTTPS and owned renderer gateway |
| M07–M09 | Engineering breadth | Geometry/meshers, broader definitions/analyses/solver adapters and advanced results/histories |
| M10–M13 | Prepomac advanced/custom workflows | Composites, SRSuntour, pressure springs, individual colors, fatigue and complete Python/journal/automation semantics |
| M14 | Qualified Prepomac parity | Full source-matched workflow accounting, numerical/file/visual evidence, supported browser/GPU/performance and production recovery qualification |

Use the [roadmap](PREPOMAC_IMPLEMENTATION_ROADMAP.md) for work packages and
case-specific prerequisites. The table summarizes gates; it does not mark
existing portable/GTK or pilot behavior as completed web parity.

Native packaging and desktop-only polish no longer lead the product roadmap.
Keep GTK/CLI as reference clients and preserve existing physical-GPU and visual
acceptance gates. No server-side solver execution, arbitrary script execution,
collaborative editing, billing or public deployment is introduced by this slice.

## Validation

```bash
# Build before HTTP/browser checks:
bash scripts/start-web-workspace.sh --build
# Stop the interactive server when done; these checks own their own server:
python3 scripts/test-web-workspace.py
(cd prototypes/VtkJsStreaming/src/client && npm test && npm run test:web)
(cd portable && dotnet run --project tests/MeshIO.Characterization -c Release)
```

The HTTP acceptance uses the real web host and two independent production
renderer processes. It covers cookie ownership, same-origin mutation checks,
mesh import, tree/edits/export, failed-edit preservation, revision conflicts,
undo/redo, compatible/incompatible FRD, resource hashes, result invalidation
and workspace isolation. Browser acceptance exercises actual upload forms,
material editing, solver-input download, FRD selection/deformation, camera/scalar-color
controls and narrow-screen overflow. Headless Chromium uses software WebGL and
does not qualify physical GPU performance.

Validation completed on 2026-11-06: the web host builds, the client TypeScript/
production build passes, all 98 existing client unit tests pass, all 2,892
mesh/project characterization checks pass, the HTTP acceptance passes, and
the Chromium browser workflow passes. The browser check also verifies no
uncaught page errors and no horizontal overflow at a 390-pixel viewport.
The 2026-11-11 section slice repeated these checks; its counts are in
[M01 section commands](M01_SECTION_COMMANDS.md#verification).
