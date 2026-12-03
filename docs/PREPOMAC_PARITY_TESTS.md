# Prepomac parity acceptance catalogue

Generated from [parity/plan.json](parity/plan.json), updated 2026-11-26. Edit the registry and regenerate with `python3 scripts/check-web-parity-plan.py --write-catalogue` from the trial root.

**54 acceptance cases** (43 in_progress, 4 passed, 7 planned) map 74 desktop scripts (77 declared runs), 3 offline checks and 19 custom verifiers. These are mappings, not passing test results. The registry separately tracks desktop run outcomes and web-case evidence.

Implementation order, release gates, comparison rules, numerical thresholds and evidence requirements are in the [roadmap](PREPOMAC_IMPLEMENTATION_ROADMAP.md). Cases with `web_only` reference mode cover online behavior absent from desktop Prepomac. `mixed` cases retain desktop semantics and add an explicitly adapted hosted/native boundary.

## Common execution contract

Use identical immutable fixture copies, units and recorded toolchains. Run the reference operation and web/application operation, then exercise the actual browser task. Compare every listed output with its declared policy, save/reopen, and check rejection/cancellation behavior. Retain both outputs and a machine-readable diff. Where no original oracle/fixture exists, create and review one before claiming a pass. Do not delete assertions to fit a different host.

## M00 — Reference baseline and comparison harness

Milestone prerequisites: none. Status: **in_progress**.

### M00-T01 — Freeze and inventory the current reference working tree

Status: **in_progress**. Policy: `exact-domain`. Reference mode: `desktop`.

References: [Run_Tests.py](../../../../APIs/Python/Test_Scripts/Run_Tests.py), [Audit_API_Coverage.py](../../../../APIs/Python/Test_Scripts/Audit_API_Coverage.py), [Audit_API_Documentation.py](../../../../APIs/Python/Test_Scripts/Audit_API_Documentation.py), [test_runner_offline.py](../../../../APIs/Python/Test_Scripts/test_runner_offline.py).

Fixtures: Current root working tree, including untracked custom sources; all collected script headers.

1. Record Git HEAD, dirty/untracked state and SHA-256 of relevant source/test/fixture/build inputs; record SDK, tools, browser and hardware.
2. Inventory every declared run, expected exit/report condition and generated-fixture dependency; never count a script name as one run when its header declares several.
3. A missing, newly added or changed reference test is surfaced for review rather than silently omitted.

The original 2026-11-06 baseline was completed and its immutable evidence is retained. The current reference inventory added virtual-friction and dialog-layout verifiers; M00 is reopened for that extension. Current sources/runtime are captured for the material slice, but three new reference verifiers remain not_run. November 16 inventory adds four assembly verifiers and current revisions of custom/fatigue validators; these pending reference checks do not invalidate the preserved historical evidence but keep the current gate open.

Implementation: [capture-prepomac-baseline.py](../scripts/capture-prepomac-baseline.py), [run-prepomac-custom-baseline.py](../scripts/run-prepomac-custom-baseline.py), [record-parity-evidence.py](../scripts/record-parity-evidence.py).

Evidence: [summary.json](evidence/M00-2026-11-06/summary.json), [reference-outcomes.json](evidence/M00-2026-11-06/reference-outcomes.json), [REPORT.md](evidence/M01-identity-2026-11-09/REPORT.md), [summary.json](evidence/M01-identity-2026-11-09/summary.json).

### M00-T02 — Establish the dual-adapter comparison protocol

Status: **passed**. Policy: `exact-domain`. Reference mode: `desktop`.

References: [Test_Model_Document.py](../../../../APIs/Python/Test_Scripts/Test_Model_Document.py), [Test_Selection_Correctness.py](../../../../APIs/Python/Test_Scripts/Test_Selection_Correctness.py), [Test_Result_Field_Outputs.py](../../../../APIs/Python/Test_Scripts/Test_Result_Field_Outputs.py), [Test_Model_Materials_Sections.py](../../../../APIs/Python/Test_Scripts/Test_Model_Materials_Sections.py).

Fixtures: One document/property case, one sparse-ID selection case and one fixed FRD field case.

1. Reference and web adapters emit the same versioned semantic snapshots keyed by source IDs and explicit units.
2. Deliberately change one selected ID, one material value and one result value; each comparator must fail and identify the differing path.
3. Separate passed, failed, not-run, blocked and explicitly excluded outcomes; no blanket skip-to-pass.

Implementation: [run-web-parity.py](../scripts/run-web-parity.py), [compare.py](../tests/parity/compare.py), [reference_snapshot.py](../tests/parity/reference_snapshot.py), [ProjectParitySnapshot.cs](../portable/PrePoMax.Application/ProjectParitySnapshot.cs), [ParityEndpoints.cs](../portable/PrePoMax.Web/ParityEndpoints.cs), [Program.cs](../portable/tests/Parity.Probe/Program.cs).

Evidence: [harness-summary.json](evidence/M00-2026-11-06/harness-summary.json), [model-comparison.json](evidence/M00-2026-11-06/model-comparison.json), [field-comparison.json](evidence/M00-2026-11-06/field-comparison.json), [harness-wrong-property.json](evidence/M00-2026-11-06/harness-wrong-property.json), [harness-wrong-material-value.json](evidence/M00-2026-11-06/harness-wrong-material-value.json), [harness-wrong-source-id.json](evidence/M00-2026-11-06/harness-wrong-source-id.json), [harness-wrong-field-value.json](evidence/M00-2026-11-06/harness-wrong-field-value.json).

## M01 — Shared operations, commands and lossless project contracts

Milestone prerequisites: M00. Status: **in_progress**.

### M01-T01 — Shared model operations and replacement semantics

Status: **in_progress**. Policy: `exact-domain`. Reference mode: `desktop`.

References: [Test_Api_Session_Rules.py](../../../../APIs/Python/Test_Scripts/Test_Api_Session_Rules.py), [Test_Model_Definition_Coverage.py](../../../../APIs/Python/Test_Scripts/Test_Model_Definition_Coverage.py), [Test_Model_Materials_Sections.py](../../../../APIs/Python/Test_Scripts/Test_Model_Materials_Sections.py), [Test_Model_Node_Sets.py](../../../../APIs/Python/Test_Scripts/Test_Model_Node_Sets.py), [Test_Model_Readback_Equations.py](../../../../APIs/Python/Test_Scripts/Test_Model_Readback_Equations.py), [Test_Model_Regions.py](../../../../APIs/Python/Test_Scripts/Test_Model_Regions.py).

Fixtures: Prepared static model plus one unsupported/custom definition.

1. A replace keeps every unspecified property and expression as Prepomac does.
2. The shared gateway validates a complete operation before publication; rejected operations preserve current model, revision and references.
3. An unrelated edit preserves unsupported fields or is refused before changing the project; no silent narrowing of the model schema.

Material patch/rename plus typed constant-elastic creation, solid-section assignment and unused removal/recreation qualified. Material IDs persist; source rename-section discrepancy remains explicit. Other entity IDs, broader definitions/equations, PMX and journal/script gates remain open. Node-set IDs/create/update/unused-remove and reference integrity qualified on 2026-11-16. Raw desktop support/force rename differences are retained separately; full gate remains open. Element-set identities/typed create-update-unused-remove qualified on Nov 16. Nine definition checkpoints match; section-reference differences remain explicit. True part-backed preservation has portable coverage; full source-script and broader gates remain open. Surface IDs and typed create/update/unused-remove qualified on Nov 17: eight bounded checkpoints, including dependent traction rename/membership, match exactly. PMA v11 and HTTP/browser coverage pass. Full gate remains open.

Implementation: [ProjectCommandSession.cs](../portable/PrePoMax.Application/ProjectCommandSession.cs), [ProjectMaterials.cs](../portable/PrePoMax.Application/ProjectMaterials.cs), [Workspace.cs](../portable/PrePoMax.Web/Workspace.cs), [Program.cs](../portable/PrePoMax.Web/Program.cs), [ProjectCommandChecks.cs](../portable/tests/MeshIO.Characterization/ProjectCommandChecks.cs), [run-material-command-parity.py](../scripts/run-material-command-parity.py), [M01_MATERIAL_COMMANDS.md](M01_MATERIAL_COMMANDS.md), [ProjectMaterialIdentities.cs](../portable/PrePoMax.Persistence/ProjectMaterialIdentities.cs), [StaticProjectArchive.cs](../portable/PrePoMax.Persistence/StaticProjectArchive.cs), [AnalysisArchive.cs](../portable/PrePoMax.Persistence/AnalysisArchive.cs), [ProjectMaterialIdentityChecks.cs](../portable/tests/MeshIO.Characterization/ProjectMaterialIdentityChecks.cs), [run-material-identity-parity.py](../scripts/run-material-identity-parity.py), [ProjectMaterialLifecycleChecks.cs](../portable/tests/MeshIO.Characterization/ProjectMaterialLifecycleChecks.cs), [run-material-lifecycle-parity.py](../scripts/run-material-lifecycle-parity.py), [reference_material_lifecycle.py](../tests/parity/reference_material_lifecycle.py), [ProjectNodeSetIdentities.cs](../portable/PrePoMax.Persistence/ProjectNodeSetIdentities.cs), [ProjectNodeSetEditing.cs](../portable/PrePoMax.Application/ProjectNodeSetEditing.cs), [ProjectNodeSetCommandChecks.cs](../portable/tests/MeshIO.Characterization/ProjectNodeSetCommandChecks.cs), [run-nodeset-command-parity.py](../scripts/run-nodeset-command-parity.py), [reference_nodeset_commands.py](../tests/parity/reference_nodeset_commands.py), [M01_NODESET_COMMANDS.md](M01_NODESET_COMMANDS.md), [ProjectElementSetIdentities.cs](../portable/PrePoMax.Persistence/ProjectElementSetIdentities.cs), [ProjectElementSets.cs](../portable/PrePoMax.Application/ProjectElementSets.cs), [ProjectElementSetCommandChecks.cs](../portable/tests/MeshIO.Characterization/ProjectElementSetCommandChecks.cs), [run-elementset-command-parity.py](../scripts/run-elementset-command-parity.py), [reference_elementset_commands.py](../tests/parity/reference_elementset_commands.py), [M01_ELEMENTSET_COMMANDS.md](M01_ELEMENTSET_COMMANDS.md), [ProjectSurfaceIdentities.cs](../portable/PrePoMax.Persistence/ProjectSurfaceIdentities.cs), [ProjectSurfaceEditing.cs](../portable/PrePoMax.Application/ProjectSurfaceEditing.cs), [ProjectSurfaces.cs](../portable/PrePoMax.Application/ProjectSurfaces.cs), [ProjectSurfaceCommandChecks.cs](../portable/tests/MeshIO.Characterization/ProjectSurfaceCommandChecks.cs), [run-surface-command-parity.py](../scripts/run-surface-command-parity.py), [reference_surface_commands.py](../tests/parity/reference_surface_commands.py), [M01_SURFACE_COMMANDS.md](M01_SURFACE_COMMANDS.md).

Evidence: [REPORT.md](evidence/M01-material-2026-11-06/REPORT.md), [summary.json](evidence/M01-material-2026-11-06/summary.json), [REPORT.md](evidence/M01-identity-2026-11-09/REPORT.md), [summary.json](evidence/M01-identity-2026-11-09/summary.json), [REPORT.md](evidence/M01-lifecycle-2026-11-09/REPORT.md), [summary.json](evidence/M01-lifecycle-2026-11-09/summary.json), [REPORT.md](evidence/M01-nodesets-2026-11-16/REPORT.md), [summary.json](evidence/M01-nodesets-2026-11-16/summary.json), [REPORT.md](evidence/M01-elementsets-2026-11-16/REPORT.md), [summary.json](evidence/M01-elementsets-2026-11-16/summary.json), [REPORT.md](evidence/M01-surfaces-2026-11-17/REPORT.md), [summary.json](evidence/M01-surfaces-2026-11-17/summary.json).

### M01-T02 — PMX/PMA compatibility, protection and atomic reopen

Status: **planned**. Policy: `exact-domain`. Reference mode: `desktop`.

References: [verify-pmx-compatibility.py](../../../../macOS/verify-pmx-compatibility.py), [verify-custom-features.py](../../../../macOS/verify-custom-features.py), [StaticProjectChecks.cs](../portable/tests/MeshIO.Characterization/StaticProjectChecks.cs).

Fixtures: Current PMX, older Windows command fixture, truncated/protected files, custom definitions and embedded results.

1. Preserve model IDs, connectivity, typed definitions, history, cylinders, fatigue and results where present.
2. Verify cross-open against Prepomac for each claimed PMX direction; PMA semantic equality alone is not PMX interoperability.
3. Wrong key, modified protection wrapper, partial stream and unsupported command/layout leave the open project intact.
4. Keep keys out of URLs, logs, saved state and journals.

Evidence: none recorded.

### M01-T03 — Command identity, transactions and replay foundation

Status: **in_progress**. Policy: `exact-domain`. Reference mode: `desktop`.

References: [Test_Model_Node_Sets.py](../../../../APIs/Python/Test_Scripts/Test_Model_Node_Sets.py), [Test_Model_Regions.py](../../../../APIs/Python/Test_Scripts/Test_Model_Regions.py), [Test_Record_And_Run_History_Output.py](../../../../APIs/Python/Test_Scripts/Test_Record_And_Run_History_Output.py), [Test_Rpc_Live_Session.py](../../../../APIs/Python/Test_Scripts/Test_Rpc_Live_Session.py).

Fixtures: Create/replace/rename/remove commands, undo branches and a deliberately failing multi-operation transaction.

1. A UI/API mutation records one domain command with source revision and stable object identity.
2. Undo/redo restores object state, references and result validity; discarded redo does not reappear.
3. Define Prepomac partial-script-failure semantics separately from atomic single-operation rejection; do not silently roll back or replay a different history.
4. Snapshot history is not treated as journal/regeneration parity.

Material patch/rename plus typed constant-elastic creation, solid-section assignment and unused removal/recreation qualified. Material IDs persist; source rename-section discrepancy remains explicit. Other entity IDs, broader definitions/equations, PMX and journal/script gates remain open. Node-set IDs/create/update/unused-remove and reference integrity qualified on 2026-11-16. Raw desktop support/force rename differences are retained separately; full gate remains open. Element-set identities/typed create-update-unused-remove qualified on Nov 16. Nine definition checkpoints match; section-reference differences remain explicit. True part-backed preservation has portable coverage; full source-script and broader gates remain open. Surface IDs and typed create/update/unused-remove qualified on Nov 17: eight bounded checkpoints, including dependent traction rename/membership, match exactly. PMA v11 and HTTP/browser coverage pass. Full gate remains open.

Implementation: [ProjectCommandSession.cs](../portable/PrePoMax.Application/ProjectCommandSession.cs), [ProjectMaterials.cs](../portable/PrePoMax.Application/ProjectMaterials.cs), [Workspace.cs](../portable/PrePoMax.Web/Workspace.cs), [Program.cs](../portable/PrePoMax.Web/Program.cs), [ProjectCommandChecks.cs](../portable/tests/MeshIO.Characterization/ProjectCommandChecks.cs), [run-material-command-parity.py](../scripts/run-material-command-parity.py), [M01_MATERIAL_COMMANDS.md](M01_MATERIAL_COMMANDS.md), [ProjectMaterialIdentities.cs](../portable/PrePoMax.Persistence/ProjectMaterialIdentities.cs), [StaticProjectArchive.cs](../portable/PrePoMax.Persistence/StaticProjectArchive.cs), [AnalysisArchive.cs](../portable/PrePoMax.Persistence/AnalysisArchive.cs), [ProjectMaterialIdentityChecks.cs](../portable/tests/MeshIO.Characterization/ProjectMaterialIdentityChecks.cs), [run-material-identity-parity.py](../scripts/run-material-identity-parity.py), [ProjectMaterialLifecycleChecks.cs](../portable/tests/MeshIO.Characterization/ProjectMaterialLifecycleChecks.cs), [run-material-lifecycle-parity.py](../scripts/run-material-lifecycle-parity.py), [reference_material_lifecycle.py](../tests/parity/reference_material_lifecycle.py), [ProjectNodeSetIdentities.cs](../portable/PrePoMax.Persistence/ProjectNodeSetIdentities.cs), [ProjectNodeSetEditing.cs](../portable/PrePoMax.Application/ProjectNodeSetEditing.cs), [ProjectNodeSetCommandChecks.cs](../portable/tests/MeshIO.Characterization/ProjectNodeSetCommandChecks.cs), [run-nodeset-command-parity.py](../scripts/run-nodeset-command-parity.py), [reference_nodeset_commands.py](../tests/parity/reference_nodeset_commands.py), [M01_NODESET_COMMANDS.md](M01_NODESET_COMMANDS.md), [ProjectElementSetIdentities.cs](../portable/PrePoMax.Persistence/ProjectElementSetIdentities.cs), [ProjectElementSets.cs](../portable/PrePoMax.Application/ProjectElementSets.cs), [ProjectElementSetCommandChecks.cs](../portable/tests/MeshIO.Characterization/ProjectElementSetCommandChecks.cs), [run-elementset-command-parity.py](../scripts/run-elementset-command-parity.py), [reference_elementset_commands.py](../tests/parity/reference_elementset_commands.py), [M01_ELEMENTSET_COMMANDS.md](M01_ELEMENTSET_COMMANDS.md), [ProjectSurfaceIdentities.cs](../portable/PrePoMax.Persistence/ProjectSurfaceIdentities.cs), [ProjectSurfaceEditing.cs](../portable/PrePoMax.Application/ProjectSurfaceEditing.cs), [ProjectSurfaces.cs](../portable/PrePoMax.Application/ProjectSurfaces.cs), [ProjectSurfaceCommandChecks.cs](../portable/tests/MeshIO.Characterization/ProjectSurfaceCommandChecks.cs), [run-surface-command-parity.py](../scripts/run-surface-command-parity.py), [reference_surface_commands.py](../tests/parity/reference_surface_commands.py), [M01_SURFACE_COMMANDS.md](M01_SURFACE_COMMANDS.md).

Evidence: [REPORT.md](evidence/M01-material-2026-11-06/REPORT.md), [summary.json](evidence/M01-material-2026-11-06/summary.json), [REPORT.md](evidence/M01-identity-2026-11-09/REPORT.md), [summary.json](evidence/M01-identity-2026-11-09/summary.json), [REPORT.md](evidence/M01-lifecycle-2026-11-09/REPORT.md), [summary.json](evidence/M01-lifecycle-2026-11-09/summary.json), [REPORT.md](evidence/M01-nodesets-2026-11-16/REPORT.md), [summary.json](evidence/M01-nodesets-2026-11-16/summary.json), [REPORT.md](evidence/M01-elementsets-2026-11-16/REPORT.md), [summary.json](evidence/M01-elementsets-2026-11-16/summary.json), [REPORT.md](evidence/M01-surfaces-2026-11-17/REPORT.md), [summary.json](evidence/M01-surfaces-2026-11-17/summary.json).

## M02 — Durable owned workspaces and artifact lifecycle

Milestone prerequisites: M01. Status: **in_progress**.

### M02-T01 — Durable revisions, restart and artifact recovery

Status: **passed**. Policy: `exact-domain`. Reference mode: `web_only`.

References: [test-web-workspace.py](../scripts/test-web-workspace.py), [ProjectServiceChecks.cs](../portable/tests/MeshIO.Characterization/ProjectServiceChecks.cs).

Fixtures: Two saved projects with revisions and referenced source/result files; interrupted publication.

1. Restart and reconnect restore the last committed revision, tree selection and valid artifact references.
2. Crash before/after atomic revision publication exposes either the old complete revision or the new complete revision, never a mixture.
3. Download/reopen produces the same semantic model and result association; garbage collection never deletes a referenced revision/artifact.

Durable multi-user service behavior has no direct desktop-equivalent test; desktop project preservation remains the semantic reference. Qualified 2026-11-26 across SIGTERM restart, SIGKILL crash, interrupted manifest/staging recovery, cross-restart idempotent retries, persisted tree selection, managed artifacts and safe GC.

Implementation: [DurableStorageOptions.cs](../portable/PrePoMax.Application/DurableStorageOptions.cs), [DurableArtifactStore.cs](../portable/PrePoMax.Application/DurableArtifactStore.cs), [DurableOwnerStore.cs](../portable/PrePoMax.Application/DurableOwnerStore.cs), [DurableProjectStore.cs](../portable/PrePoMax.Application/DurableProjectStore.cs), [ProjectCommandSession.cs](../portable/PrePoMax.Application/ProjectCommandSession.cs), [ProjectResultSession.cs](../portable/PrePoMax.Application/ProjectResultSession.cs), [ProjectScene.cs](../portable/PrePoMax.Application/ProjectScene.cs), [RendererHost.cs](../portable/PrePoMax.Application/RendererHost.cs), [WorkspaceStore.cs](../portable/PrePoMax.Web/WorkspaceStore.cs), [Workspace.cs](../portable/PrePoMax.Web/Workspace.cs), [Program.cs](../portable/PrePoMax.Web/Program.cs), [workspace.html](../prototypes/VtkJsStreaming/src/client/workspace.html), [workspace.css](../prototypes/VtkJsStreaming/src/client/src/workspace.css), [workspace.ts](../prototypes/VtkJsStreaming/src/client/src/workspace.ts), [start-web-workspace.sh](../scripts/start-web-workspace.sh), [DurableWorkspaceStoreChecks.cs](../portable/tests/MeshIO.Characterization/DurableWorkspaceStoreChecks.cs), [test-m02-durable-workspaces.py](../scripts/test-m02-durable-workspaces.py), [m02-durable.spec.mts](../prototypes/VtkJsStreaming/tests/web-workspace/m02-durable.spec.mts), [M02_DURABLE_WORKSPACES.md](M02_DURABLE_WORKSPACES.md).

Evidence: [REPORT.md](evidence/M02-durable-workspaces-2026-11-26/REPORT.md), [summary.json](evidence/M02-durable-workspaces-2026-11-26/summary.json).

### M02-T02 — Ownership and every artifact/resource access boundary

Status: **passed**. Policy: `exact-domain`. Reference mode: `web_only`.

References: [test-web-workspace.py](../scripts/test-web-workspace.py).

Fixtures: Two authenticated owners, two projects per owner, anonymous and expired sessions.

1. Cross-owner enumeration/read/write/download/history/scene/resource/job/diagnostic requests fail without revealing protected project content.
2. Stale revisions, CSRF, wrong-origin requests and expired credentials are rejected without mutation.
3. Renderer host credentials and private filesystem paths are absent from browser payloads, URLs and error bodies.

This is an online release requirement, not a claim that desktop Prepomac has multi-user ownership. Qualified 2026-11-26 across two authenticated PBKDF2-backed owners, two projects each, anonymous/revoked/TTL-expired sessions, cross-owner 401/404 denial, CSRF/Origin/Host/If-Match guards and zero path/secret leakage.

Implementation: [DurableStorageOptions.cs](../portable/PrePoMax.Application/DurableStorageOptions.cs), [DurableArtifactStore.cs](../portable/PrePoMax.Application/DurableArtifactStore.cs), [DurableOwnerStore.cs](../portable/PrePoMax.Application/DurableOwnerStore.cs), [DurableProjectStore.cs](../portable/PrePoMax.Application/DurableProjectStore.cs), [ProjectCommandSession.cs](../portable/PrePoMax.Application/ProjectCommandSession.cs), [ProjectResultSession.cs](../portable/PrePoMax.Application/ProjectResultSession.cs), [ProjectScene.cs](../portable/PrePoMax.Application/ProjectScene.cs), [RendererHost.cs](../portable/PrePoMax.Application/RendererHost.cs), [WorkspaceStore.cs](../portable/PrePoMax.Web/WorkspaceStore.cs), [Workspace.cs](../portable/PrePoMax.Web/Workspace.cs), [Program.cs](../portable/PrePoMax.Web/Program.cs), [workspace.html](../prototypes/VtkJsStreaming/src/client/workspace.html), [workspace.css](../prototypes/VtkJsStreaming/src/client/src/workspace.css), [workspace.ts](../prototypes/VtkJsStreaming/src/client/src/workspace.ts), [start-web-workspace.sh](../scripts/start-web-workspace.sh), [DurableWorkspaceStoreChecks.cs](../portable/tests/MeshIO.Characterization/DurableWorkspaceStoreChecks.cs), [test-m02-durable-workspaces.py](../scripts/test-m02-durable-workspaces.py), [m02-durable.spec.mts](../prototypes/VtkJsStreaming/tests/web-workspace/m02-durable.spec.mts), [M02_DURABLE_WORKSPACES.md](M02_DURABLE_WORKSPACES.md).

Evidence: [REPORT.md](evidence/M02-durable-workspaces-2026-11-26/REPORT.md), [summary.json](evidence/M02-durable-workspaces-2026-11-26/summary.json).

### M02-T03 — Admission, cancellation and cleanup

Status: **passed**. Policy: `exact-domain`. Reference mode: `web_only`.

References: [test-web-workspace.py](../scripts/test-web-workspace.py), [ProjectServiceChecks.cs](../portable/tests/MeshIO.Characterization/ProjectServiceChecks.cs).

Fixtures: Oversize/expanded uploads, abandoned sessions, full workspace pool, cancelled parser/mesh/renderer tasks.

1. Configured compressed/expanded/model/process/disk quotas are enforced before committing a revision; retention limits cannot discard the current project.
2. Cancellation/timeout reports its actual outcome, terminates owned work and preserves the last committed project.
3. Reconnect and retry are idempotent or use explicit new operation IDs; leaked processes/files and cross-project result caches are detected.

Use small deterministic resource-limit fixtures; large-model qualification is a separate case. Qualified 2026-11-26 across configured upload/expanded/owner-disk/project/session-pool/renderer/retention quotas, mid-stream cancelled upload cleanup, per-project isolated result caches and zero leaked renderer processes.

Implementation: [DurableStorageOptions.cs](../portable/PrePoMax.Application/DurableStorageOptions.cs), [DurableArtifactStore.cs](../portable/PrePoMax.Application/DurableArtifactStore.cs), [DurableOwnerStore.cs](../portable/PrePoMax.Application/DurableOwnerStore.cs), [DurableProjectStore.cs](../portable/PrePoMax.Application/DurableProjectStore.cs), [ProjectCommandSession.cs](../portable/PrePoMax.Application/ProjectCommandSession.cs), [ProjectResultSession.cs](../portable/PrePoMax.Application/ProjectResultSession.cs), [ProjectScene.cs](../portable/PrePoMax.Application/ProjectScene.cs), [RendererHost.cs](../portable/PrePoMax.Application/RendererHost.cs), [WorkspaceStore.cs](../portable/PrePoMax.Web/WorkspaceStore.cs), [Workspace.cs](../portable/PrePoMax.Web/Workspace.cs), [Program.cs](../portable/PrePoMax.Web/Program.cs), [workspace.html](../prototypes/VtkJsStreaming/src/client/workspace.html), [workspace.css](../prototypes/VtkJsStreaming/src/client/src/workspace.css), [workspace.ts](../prototypes/VtkJsStreaming/src/client/src/workspace.ts), [start-web-workspace.sh](../scripts/start-web-workspace.sh), [DurableWorkspaceStoreChecks.cs](../portable/tests/MeshIO.Characterization/DurableWorkspaceStoreChecks.cs), [test-m02-durable-workspaces.py](../scripts/test-m02-durable-workspaces.py), [m02-durable.spec.mts](../prototypes/VtkJsStreaming/tests/web-workspace/m02-durable.spec.mts), [M02_DURABLE_WORKSPACES.md](M02_DURABLE_WORKSPACES.md).

Evidence: [REPORT.md](evidence/M02-durable-workspaces-2026-11-26/REPORT.md), [summary.json](evidence/M02-durable-workspaces-2026-11-26/summary.json).

## M03 — Model tree, viewport selection and interaction

Milestone prerequisites: M01. Status: **in_progress**.

### M03-T01 — Model-tree identity and object actions

Status: **in_progress**. Policy: `exact-domain`. Reference mode: `desktop`.

References: [Test_Model_Keyword_Tree_Coverage.py](../../../../APIs/Python/Test_Scripts/Test_Model_Keyword_Tree_Coverage.py), [Test_Model_Parts.py](../../../../APIs/Python/Test_Scripts/Test_Model_Parts.py), [ProjectModelTreeChecks.cs](../portable/tests/MeshIO.Characterization/ProjectModelTreeChecks.cs).

Fixtures: Populated Model tree with empty collections, identical names in different steps and references.

1. Match required branch labels/order/parentage and stable object identity across refresh and rename.
2. Create/edit/duplicate/rename/remove/activate/show/hide actions attach to the correct object/collection; unavailable actions are explicit.
3. Selection and expansion survive edits, refresh, undo and reopen without selecting the wrong step-local object.

2026-11-26: Full Model Tree identity, part visibility eye toggles, part rename/active persistence (GetActiveInputText), inspectable read-only definitions, and persisted expansion/selection across edits/reloads verified in MeshIO.Characterization, HTTP and Playwright E2E (plus earlier 316930-node performance measurements). Desktop-oracle differential run remains open.

Implementation: [WEB_WORKSPACE_PERFORMANCE.md](WEB_WORKSPACE_PERFORMANCE.md), [M03_M04_TREE_SELECTION_MESH.md](M03_M04_TREE_SELECTION_MESH.md), [ProjectModelTree.cs](../portable/PrePoMax.Application/ProjectModelTree.cs), [ProjectParts.cs](../portable/PrePoMax.Application/ProjectParts.cs), [treeActions.ts](../prototypes/VtkJsStreaming/src/client/src/treeActions.ts), [workspace.ts](../prototypes/VtkJsStreaming/src/client/src/workspace.ts), [M03M04Checks.cs](../portable/tests/MeshIO.Characterization/M03M04Checks.cs), [test-m03-m04-r1.py](../scripts/test-m03-m04-r1.py), [m03-m04.spec.mts](../prototypes/VtkJsStreaming/tests/web-workspace/m03-m04.spec.mts).

Evidence: [summary.json](evidence/M03-workspace-performance-2026-11-17/summary.json), [summary.json](evidence/M03-editor-responsiveness-2026-11-17/summary.json), [REPORT.md](evidence/M03-M04-tree-selection-mesh-2026-11-26/REPORT.md), [summary.json](evidence/M03-M04-tree-selection-mesh-2026-11-26/summary.json).

### M03-T02 — Source-ID picking and selection algebra

Status: **in_progress**. Policy: `exact-domain`. Reference mode: `desktop`.

References: [Test_Selection_Correctness.py](../../../../APIs/Python/Test_Scripts/Test_Selection_Correctness.py), [Test_Selection_Pick.py](../../../../APIs/Python/Test_Scripts/Test_Selection_Pick.py), [Test_Api_Topology.py](../../../../APIs/Python/Test_Scripts/Test_Api_Topology.py).

Fixtures: Sparse/large source IDs, coincident faces, hidden parts, transformed/large-origin model and a known cube.

1. Node/element/edge/face/part/angle and rectangle selection resolves the same authoritative ID membership as Prepomac.
2. Add/subtract/intersect/invert/all/clear/undo and selection precision follow the reference semantics; hiding a part does not rewrite an already stored selection.
3. Reject stale topology or client-supplied invalid memberships; preview limits never silently truncate saved region membership.

2026-11-26: Server-validated node/element/edge/face/angle/part/rectangle selection, filled-face surface & element overlays with polygon offset & clean perimeter lines, high-capacity ProjectModelTree.Highlight with honest truncation reporting, and part-hide independence verified in Vitest, MeshIO.Characterization, HTTP and Playwright WebGL2 E2E. Desktop-oracle differential run remains open.

Implementation: [M03_M04_TREE_SELECTION_MESH.md](M03_M04_TREE_SELECTION_MESH.md), [ProjectModelTree.cs](../portable/PrePoMax.Application/ProjectModelTree.cs), [ProjectMeshNodeSelection.cs](../portable/PrePoMax.Application/ProjectMeshNodeSelection.cs), [ProjectMeshNodeFrustum.cs](../portable/PrePoMax.Application/ProjectMeshNodeFrustum.cs), [selectionOverlay.ts](../prototypes/VtkJsStreaming/src/client/src/selectionOverlay.ts), [selectionOverlay.test.ts](../prototypes/VtkJsStreaming/src/client/src/selectionOverlay.test.ts), [vtkSceneView.ts](../prototypes/VtkJsStreaming/src/client/src/vtkSceneView.ts), [workspace.ts](../prototypes/VtkJsStreaming/src/client/src/workspace.ts), [m03-m04.spec.mts](../prototypes/VtkJsStreaming/tests/web-workspace/m03-m04.spec.mts).

Evidence: [REPORT.md](evidence/M03-M04-tree-selection-mesh-2026-11-26/REPORT.md), [summary.json](evidence/M03-M04-tree-selection-mesh-2026-11-26/summary.json).

### M03-T03 — Navigation and graphics interaction

Status: **in_progress**. Policy: `geometry-visual`. Reference mode: `desktop`.

References: [verify-navigation.py](../../../../macOS/verify-navigation.py).

Fixtures: Known camera poses; pointer release outside viewport; repeated/mixed mouse chords and view reset.

1. Match the supported Prepomac navigation modes and release/capture behavior using actual browser pointer events.
2. Camera orientation, projection, recenter/fit and selection coexist; page scrolling or context menus do not leave a stuck drag.
3. Use geometric/camera assertions plus screenshots; report any browser/platform input adaptation explicitly.

2026-11-26: All 7 camera presets, Ortho/Persp projection toggle, Box Zoom, Standard/PrePoMax mouse-chord navigation controller, leak-free pointer-capture release outside viewport, and clean right-click viewport context menu verified in Vitest (viewportNavigation.test.ts) and Playwright Chromium E2E (m03-m04.spec.mts). Desktop-oracle differential run remains open.

Implementation: [M03_M04_TREE_SELECTION_MESH.md](M03_M04_TREE_SELECTION_MESH.md), [viewportNavigation.ts](../prototypes/VtkJsStreaming/src/client/src/viewportNavigation.ts), [viewportNavigation.test.ts](../prototypes/VtkJsStreaming/src/client/src/viewportNavigation.test.ts), [vtkSceneView.ts](../prototypes/VtkJsStreaming/src/client/src/vtkSceneView.ts), [workspace.html](../prototypes/VtkJsStreaming/src/client/workspace.html), [workspace.ts](../prototypes/VtkJsStreaming/src/client/src/workspace.ts), [m03-m04.spec.mts](../prototypes/VtkJsStreaming/tests/web-workspace/m03-m04.spec.mts).

Evidence: [REPORT.md](evidence/M03-M04-tree-selection-mesh-2026-11-26/REPORT.md), [summary.json](evidence/M03-M04-tree-selection-mesh-2026-11-26/summary.json).

## M04 — Mesh import/append, regions and mesh maintenance

Milestone prerequisites: M03. Status: **in_progress**.

### M04-T01 — Mesh import and append with reference remapping

Status: **in_progress**. Policy: `exact-domain`. Reference mode: `desktop`.

References: [Test_Model_Document.py](../../../../APIs/Python/Test_Scripts/Test_Model_Document.py), [Test_Model_Parts.py](../../../../APIs/Python/Test_Scripts/Test_Model_Parts.py), [Test_Model_Mesh_Tools.py](../../../../APIs/Python/Test_Scripts/Test_Model_Mesh_Tools.py), [Test_Model_Export_Sources.py](../../../../APIs/Python/Test_Scripts/Test_Model_Export_Sources.py), [ProjectMeshImportChecks.cs](../portable/tests/MeshIO.Characterization/ProjectMeshImportChecks.cs), [InpFileReader.cs](../../../../CaeModel/FileInOut/Input/InpModel/InpFileReader.cs).

Fixtures: Mesh fixtures with sparse IDs, same-name parts/sets, duplicate node/element IDs and linear/quadratic element types.

1. Import the same supported source definitions; full deck import must not be mislabeled as mesh-only import.
2. Append preserves existing model definitions and remaps every affected ID/name/reference explicitly; coincident nodes are not silently welded.
3. Failed append leaves the original project and original export unchanged; save/reopen preserves combined connectivity and assignments.

Tolerant flat-deck mesh extraction, a single untransformed instance, isotropic elastic/density tables and solid-section assignments are implemented with explicit skip reports. First static-step/settings/support/CLOAD definitions and their exports were qualified against two desktop formatting fixtures; the linear cube matches externally solved displacement fingerprints. Bounded multi-step inheritance, replacement/addition and explicit CalculiX/Abaqus OP rules now match the desktop public editing API and source/editor/browser external CalculiX results across all four steps. Raw desktop INP-reader inheritance/reset differences are retained as known mismatches; this is not raw importer equivalence or Abaqus solver qualification. Relative tabular model-level amplitudes and support/CLOAD links now import with step-time endpoint holds and total-time continuation; tables/links/controls match the desktop editing oracle, and all 12 emitted U1 frames per three-step case match source/editor/browser external CalculiX solves. General alias remapping, other amplitude forms, pressure import, broader definitions/assemblies, append and the full gate remain open. User priority update (2026-11-18): defer pressure import for now; keep it outside current implementation priorities.

Implementation: [WEB_INP_IMPORT.md](WEB_INP_IMPORT.md), [InpAnalysisImport.cs](../portable/PrePoMax.Application/InpAnalysisImport.cs), [InpAnalysisImportChecks.cs](../portable/tests/MeshIO.Characterization/InpAnalysisImportChecks.cs), [run-inp-analysis-parity.py](../scripts/run-inp-analysis-parity.py), [reference_inp_analysis.py](../tests/parity/reference_inp_analysis.py), [material-sections-calculix.inp](../tests/parity/fixtures/material-sections-calculix.inp), [material-sections-abaqus.inp](../tests/parity/fixtures/material-sections-abaqus.inp), [M04_INP_MATERIALS_SECTIONS.md](M04_INP_MATERIALS_SECTIONS.md), [InpStaticImport.cs](../portable/PrePoMax.Application/InpStaticImport.cs), [InpStaticImportChecks.cs](../portable/tests/MeshIO.Characterization/InpStaticImportChecks.cs), [run-inp-static-parity.py](../scripts/run-inp-static-parity.py), [reference_inp_static.py](../tests/parity/reference_inp_static.py), [static-step-calculix.inp](../tests/parity/fixtures/static-step-calculix.inp), [static-step-abaqus.inp](../tests/parity/fixtures/static-step-abaqus.inp), [M04_INP_STATIC_STEPS.md](M04_INP_STATIC_STEPS.md), [M04_INP_STATIC_HISTORIES.md](M04_INP_STATIC_HISTORIES.md), [InpHistoryImportChecks.cs](../portable/tests/MeshIO.Characterization/InpHistoryImportChecks.cs), [run-inp-history-parity.py](../scripts/run-inp-history-parity.py), [reference_inp_history.py](../tests/parity/reference_inp_history.py), [static-history-first.inp](../tests/parity/fixtures/static-history-first.inp), [static-history-calculix.inp](../tests/parity/fixtures/static-history-calculix.inp), [static-history-abaqus.inp](../tests/parity/fixtures/static-history-abaqus.inp), [M04_INP_AMPLITUDES.md](M04_INP_AMPLITUDES.md), [InpAmplitudeImport.cs](../portable/PrePoMax.Application/InpAmplitudeImport.cs), [InpAmplitudeImportChecks.cs](../portable/tests/MeshIO.Characterization/InpAmplitudeImportChecks.cs), [run-inp-amplitude-parity.py](../scripts/run-inp-amplitude-parity.py), [reference_inp_amplitudes.py](../tests/parity/reference_inp_amplitudes.py), [amplitude-step.inp](../tests/parity/fixtures/amplitude-step.inp), [amplitude-step-first.inp](../tests/parity/fixtures/amplitude-step-first.inp), [amplitude-total.inp](../tests/parity/fixtures/amplitude-total.inp), [amplitude-total-first.inp](../tests/parity/fixtures/amplitude-total-first.inp), [ProjectMeshAppend.cs](../portable/PrePoMax.Application/ProjectMeshAppend.cs), [M03M04Checks.cs](../portable/tests/MeshIO.Characterization/M03M04Checks.cs), [test-m03-m04-r1.py](../scripts/test-m03-m04-r1.py), [m03-m04.spec.mts](../prototypes/VtkJsStreaming/tests/web-workspace/m03-m04.spec.mts), [M03_M04_TREE_SELECTION_MESH.md](M03_M04_TREE_SELECTION_MESH.md).

Evidence: [REPORT.md](evidence/M04-inp-2026-11-17/REPORT.md), [summary.json](evidence/M04-inp-2026-11-17/summary.json), [REPORT.md](evidence/M04-crown-import-2026-11-17/REPORT.md), [summary.json](evidence/M04-crown-import-2026-11-17/summary.json), [REPORT.md](evidence/M04-inp-analysis-2026-11-17/REPORT.md), [summary.json](evidence/M04-inp-analysis-2026-11-17/summary.json), [REPORT.md](evidence/M04-inp-static-2026-11-18/REPORT.md), [summary.json](evidence/M04-inp-static-2026-11-18/summary.json), [REPORT.md](evidence/M04-inp-history-2026-11-18/REPORT.md), [summary.json](evidence/M04-inp-history-2026-11-18/summary.json), [REPORT.md](evidence/M04-inp-amplitudes-2026-11-18/REPORT.md), [summary.json](evidence/M04-inp-amplitudes-2026-11-18/summary.json), [REPORT.md](evidence/M03-M04-tree-selection-mesh-2026-11-26/REPORT.md), [summary.json](evidence/M03-M04-tree-selection-mesh-2026-11-26/summary.json).

### M04-T02 — Node/element set lifecycle

Status: **in_progress**. Policy: `exact-domain`. Reference mode: `desktop`.

References: [Test_Model_Node_Sets.py](../../../../APIs/Python/Test_Scripts/Test_Model_Node_Sets.py), [Test_Model_Regions.py](../../../../APIs/Python/Test_Scripts/Test_Model_Regions.py), [Test_Model_Region_Coverage.py](../../../../APIs/Python/Test_Scripts/Test_Model_Region_Coverage.py).

Fixtures: Overlapping sets, part-derived sets, picked/ID/range selections and dependent sections/loads.

1. Match exact membership and create/replace/rename/duplicate/remove outcomes including namespace collisions.
2. Renames update typed references; duplicates are independent; removal handles dependents as the reference does.
3. Unrelated edits, undo/redo, save/reopen and exported region references remain equivalent.

2026-11-26: Complete node-set and element-set create/edit/rename/duplicate/remove lifecycle wired through Model Tree context menus, floating editors, typed commands, and HTTP/Playwright verification. Full desktop-oracle differential run remains open.

Implementation: [M03_M04_TREE_SELECTION_MESH.md](M03_M04_TREE_SELECTION_MESH.md), [ProjectNodeSetEditing.cs](../portable/PrePoMax.Application/ProjectNodeSetEditing.cs), [ProjectElementSets.cs](../portable/PrePoMax.Application/ProjectElementSets.cs), [meshToolsEditor.ts](../prototypes/VtkJsStreaming/src/client/src/meshToolsEditor.ts), [M03M04Checks.cs](../portable/tests/MeshIO.Characterization/M03M04Checks.cs), [test-m03-m04-r1.py](../scripts/test-m03-m04-r1.py).

Evidence: [REPORT.md](evidence/M03-M04-tree-selection-mesh-2026-11-26/REPORT.md), [summary.json](evidence/M03-M04-tree-selection-mesh-2026-11-26/summary.json).

### M04-T03 — Surfaces, reference points and coordinate systems

Status: **in_progress**. Policy: `exact-domain`. Reference mode: `desktop`.

References: [Test_Model_Regions.py](../../../../APIs/Python/Test_Scripts/Test_Model_Regions.py), [Test_Model_Region_Coverage.py](../../../../APIs/Python/Test_Scripts/Test_Model_Region_Coverage.py), [Test_Api_Topology.py](../../../../APIs/Python/Test_Scripts/Test_Api_Topology.py).

Fixtures: Element/node surfaces, internal backing regions, coordinates and reference-point-dependent definitions.

1. Preserve element-face labels, normals, area and node membership; distinguish node and element surfaces and validate compatible consumers.
2. Create/edit/rename/duplicate/remove maintains backing-set ownership, local axes and dependent definitions.
3. Picking plus serialization/export matches the reference; invalid or stale source faces cannot create partial regions.

2026-11-26: Surface create/edit/rename/duplicate/remove, filled-face rendering, Reference Points, and Cartesian/Cylindrical Coordinate Systems (with BC assignment, rename reference repair, removal guard, PMA persistence, and CalculiX *Transform export + solve) verified across .NET, HTTP and Playwright E2E. Desktop-oracle differential run remains open.

Implementation: [M03_M04_TREE_SELECTION_MESH.md](M03_M04_TREE_SELECTION_MESH.md), [ProjectSurfaceEditing.cs](../portable/PrePoMax.Application/ProjectSurfaceEditing.cs), [ProjectReferencePoints.cs](../portable/PrePoMax.Application/ProjectReferencePoints.cs), [ProjectCoordinateSystems.cs](../portable/PrePoMax.Application/ProjectCoordinateSystems.cs), [ProjectSupportEditing.cs](../portable/PrePoMax.Application/ProjectSupportEditing.cs), [meshToolsEditor.ts](../prototypes/VtkJsStreaming/src/client/src/meshToolsEditor.ts), [M03M04Checks.cs](../portable/tests/MeshIO.Characterization/M03M04Checks.cs), [test-m03-m04-r1.py](../scripts/test-m03-m04-r1.py), [m03-m04.spec.mts](../prototypes/VtkJsStreaming/tests/web-workspace/m03-m04.spec.mts).

Evidence: [REPORT.md](evidence/M03-M04-tree-selection-mesh-2026-11-26/REPORT.md), [summary.json](evidence/M03-M04-tree-selection-mesh-2026-11-26/summary.json).

### M04-T04 — Mesh transforms, quality and command-backed recovery

Status: **in_progress**. Policy: `exact-domain`. Reference mode: `desktop`.

References: [Test_Model_Mesh_Tools.py](../../../../APIs/Python/Test_Scripts/Test_Model_Mesh_Tools.py), [Test_Model_Inverted_Elements.py](../../../../APIs/Python/Test_Scripts/Test_Model_Inverted_Elements.py), [Test_Custom_Feature_API.py](../../../../APIs/Python/Test_Scripts/Test_Custom_Feature_API.py), [verify-custom-features.py](../../../../macOS/verify-custom-features.py).

Fixtures: Inverted/degenerate elements; diagnostic sets; transformed copied parts and shared regions.

1. Identify the same bad elements and retain diagnostic identity.
2. Element deletion updates parts, sets, surfaces and dependent validity; undo/redo restores/reapplies exactly.
3. Transforms/copies retain intended connectivity and region relationships; source parts remain unchanged when copy is requested.

2026-11-26: Part transforms (Translate/Rotate/Scale/Mirror with in-place & copy modes and automatic mirrored element re-orientation), corner-Jacobian inverted/degenerate quality diagnostics, diagnostic element-set creation, filled-red bad-element highlighting, and command-backed element deletion with exact Undo/Redo + real CalculiX solve verified in .NET, HTTP and Playwright E2E. Desktop-oracle differential run remains open.

Implementation: [M03_M04_TREE_SELECTION_MESH.md](M03_M04_TREE_SELECTION_MESH.md), [ProjectMeshMaintenance.cs](../portable/PrePoMax.Application/ProjectMeshMaintenance.cs), [meshToolsEditor.ts](../prototypes/VtkJsStreaming/src/client/src/meshToolsEditor.ts), [M03M04Checks.cs](../portable/tests/MeshIO.Characterization/M03M04Checks.cs), [test-m03-m04-r1.py](../scripts/test-m03-m04-r1.py), [m03-m04.spec.mts](../prototypes/VtkJsStreaming/tests/web-workspace/m03-m04.spec.mts).

Evidence: [REPORT.md](evidence/M03-M04-tree-selection-mesh-2026-11-26/REPORT.md), [summary.json](evidence/M03-M04-tree-selection-mesh-2026-11-26/summary.json).

## M05 — Complete static-solid model authoring

Milestone prerequisites: M04. Status: **in_progress**.

### M05-T01 — Static materials, solid sections and assignment precedence

Status: **in_progress**. Policy: `exact-domain`. Reference mode: `desktop`.

References: [Test_Model_Materials_Sections.py](../../../../APIs/Python/Test_Scripts/Test_Model_Materials_Sections.py), [Test_Model_Definition_Coverage.py](../../../../APIs/Python/Test_Scripts/Test_Model_Definition_Coverage.py), [Test_Model_Readback_Equations.py](../../../../APIs/Python/Test_Scripts/Test_Model_Readback_Equations.py).

Fixtures: Elastic/density/plastic models, material references, overlapping solid section regions and orphan elements.

1. Match material values/expressions, table ordering and solid-section properties.
2. Exercise create/replace/rename/duplicate/remove/activation and reference/coverage behavior; preserve unspecified values.
3. Compare equivalent active section coverage and CalculiX material/section keyword blocks; errors do not mutate the model.

2026-11-26: Browser elastic/density/plasticity authoring, solid sections and CalculiX export verified in .NET characterization, HTTP/CalculiX and Playwright suites. Symbolic equation readback and desktop-oracle runs remain open.

Implementation: [ProjectReferencePoints.cs](../portable/PrePoMax.Application/ProjectReferencePoints.cs), [ProjectConstraints.cs](../portable/PrePoMax.Application/ProjectConstraints.cs), [ProjectContacts.cs](../portable/PrePoMax.Application/ProjectContacts.cs), [ProjectMaterials.cs](../portable/PrePoMax.Application/ProjectMaterials.cs), [ProjectLoads.cs](../portable/PrePoMax.Application/ProjectLoads.cs), [ProjectPressures.cs](../portable/PrePoMax.Application/ProjectPressures.cs), [ProjectGravity.cs](../portable/PrePoMax.Application/ProjectGravity.cs), [ProjectCentrifugal.cs](../portable/PrePoMax.Application/ProjectCentrifugal.cs), [ProjectFieldOutputs.cs](../portable/PrePoMax.Application/ProjectFieldOutputs.cs), [ProjectHistoryOutputs.cs](../portable/PrePoMax.Application/ProjectHistoryOutputs.cs), [ProjectModelTree.cs](../portable/PrePoMax.Application/ProjectModelTree.cs), [Workspace.cs](../portable/PrePoMax.Web/Workspace.cs), [treeActions.ts](../prototypes/VtkJsStreaming/src/client/src/treeActions.ts), [staticAuthoringEditor.ts](../prototypes/VtkJsStreaming/src/client/src/staticAuthoringEditor.ts), [symbols.ts](../prototypes/VtkJsStreaming/src/client/src/symbols.ts), [M05StaticAuthoringChecks.cs](../portable/tests/MeshIO.Characterization/M05StaticAuthoringChecks.cs), [test-m05-m06-r1.py](../scripts/test-m05-m06-r1.py), [m05-m06.spec.mts](../prototypes/VtkJsStreaming/tests/web-workspace/m05-m06.spec.mts), [M05_M06_STATIC_POST_R1.md](M05_M06_STATIC_POST_R1.md).

Evidence: [REPORT.md](evidence/M05-M06-static-post-2026-11-26/REPORT.md), [summary.json](evidence/M05-M06-static-post-2026-11-26/summary.json).

### M05-T02 — Static steps, mechanical supports/loads and propagation

Status: **in_progress**. Policy: `exact-domain`. Reference mode: `desktop`.

References: [Test_Model_Steps.py](../../../../APIs/Python/Test_Scripts/Test_Model_Steps.py), [Test_Model_BCs.py](../../../../APIs/Python/Test_Scripts/Test_Model_BCs.py), [Test_Model_Loads.py](../../../../APIs/Python/Test_Scripts/Test_Model_Loads.py), [Test_Model_Readback_Equations.py](../../../../APIs/Python/Test_Scripts/Test_Model_Readback_Equations.py).

Fixtures: Static subset of the reference scripts; fixed/translational supports, forces/traction/pressure/gravity/centrifugal and two steps.

1. Match static controls, equation readback, step order, copied/propagated definitions and independent later edits.
2. Verify per-node force versus total surface force, signs, axes, frames and units; export the same physical loading.
3. Exercise invalid type/region/value and removal/activation cases; do not count non-static script branches as covered here.

Bounded 3D static named-node-set support editing qualified Nov 18: fixed/displacement support creation, six Free/prescribed components, translation Fixed holds, region/name changes and removal preserve amplitude/active state. Nine unchanged-desktop public-command domain/mechanical-export checkpoints match; final prescribed-displacement cube externally solves with equal all-node U1 fingerprints and analytic maximum .0012. HTTP atomic rejection, PMA reupload, result invalidation/restoration and browser lifecycle pass. Numeric rotations are retained in the domain; ordinary solid-node CalculiX exports have translational DOFs. Local-coordinate/equation/other-region editors, full activation, typed support identity/replay, broader load/step behavior and the full gate remain open. Pressure import is deferred by user preference. Relative tabular amplitude authoring/preview and static displacement-support/nodal-force assignment qualified Nov 18. Ten desktop command-oracle snapshots, exact exported curves and materialized mechanical states match; twelve all-node U1 frames match in external CalculiX. Raw desktop rename needs explicit public-command reference repair; raw reset/patch export differences are retained separately. Used removal is guarded; PMA/Undo/Redo, lazy revision-tagged detail reads, result invalidation and browser workflows pass. Broader curve/assignment/analysis families, full activation, typed IDs/replay and full gates remain open. Nov 19 static step editor slice: controls/solver/frequency, copied or empty creation, independent duplication, activation/removal and explicit replacement of target supports/loads qualified through eleven prepared desktop domain/materialized-export checkpoints and three external-solver final U1 frames (.001/.002/.002). Initial desktop output defaults are explicitly aligned; raw import and reset/patch differences retained. Step metadata restore ordering now preserves reference-permitted increments. Invalid nonlinear flag sequences are refused with actionable messages; full controls/reordering, typed IDs/replay and full gate remain open.

Implementation: [M05_SUPPORT_EDITING.md](M05_SUPPORT_EDITING.md), [ProjectSupportEditing.cs](../portable/PrePoMax.Application/ProjectSupportEditing.cs), [ProjectModelTree.cs](../portable/PrePoMax.Application/ProjectModelTree.cs), [Workspace.cs](../portable/PrePoMax.Web/Workspace.cs), [ProjectSupportEditingChecks.cs](../portable/tests/MeshIO.Characterization/ProjectSupportEditingChecks.cs), [Program.cs](../portable/tests/Parity.Probe/Program.cs), [workspace.ts](../prototypes/VtkJsStreaming/src/client/src/workspace.ts), [workspace.html](../prototypes/VtkJsStreaming/src/client/workspace.html), [workflow.spec.mts](../prototypes/VtkJsStreaming/tests/web-workspace/workflow.spec.mts), [playwright.config.mts](../prototypes/VtkJsStreaming/tests/web-workspace/playwright.config.mts), [run-support-editing-parity.py](../scripts/run-support-editing-parity.py), [reference_support_editing.py](../tests/parity/reference_support_editing.py), [support-edit.inp](../tests/parity/fixtures/support-edit.inp), [M05_AMPLITUDE_EDITING.md](M05_AMPLITUDE_EDITING.md), [ProjectAmplitudes.cs](../portable/PrePoMax.Application/ProjectAmplitudes.cs), [Program.cs](../portable/PrePoMax.Web/Program.cs), [ProjectAmplitudeEditingChecks.cs](../portable/tests/MeshIO.Characterization/ProjectAmplitudeEditingChecks.cs), [amplitudeEditor.ts](../prototypes/VtkJsStreaming/src/client/src/amplitudeEditor.ts), [run-amplitude-editing-parity.py](../scripts/run-amplitude-editing-parity.py), [reference_amplitude_editing.py](../tests/parity/reference_amplitude_editing.py), [amplitude-edit.inp](../tests/parity/fixtures/amplitude-edit.inp), [M05_STEP_EDITING.md](M05_STEP_EDITING.md), [ProjectSteps.cs](../portable/PrePoMax.Application/ProjectSteps.cs), [StaticModelMetadata.cs](../portable/PrePoMax.Persistence/StaticModelMetadata.cs), [StepBrowserLifecycleChecks.cs](../portable/tests/MeshIO.Characterization/StepBrowserLifecycleChecks.cs), [ProjectStepChecks.cs](../portable/tests/MeshIO.Characterization/ProjectStepChecks.cs), [stepEditor.ts](../prototypes/VtkJsStreaming/src/client/src/stepEditor.ts), [run-step-editing-parity.py](../scripts/run-step-editing-parity.py), [reference_step_editing.py](../tests/parity/reference_step_editing.py), [ProjectReferencePoints.cs](../portable/PrePoMax.Application/ProjectReferencePoints.cs), [ProjectConstraints.cs](../portable/PrePoMax.Application/ProjectConstraints.cs), [ProjectContacts.cs](../portable/PrePoMax.Application/ProjectContacts.cs), [ProjectMaterials.cs](../portable/PrePoMax.Application/ProjectMaterials.cs), [ProjectLoads.cs](../portable/PrePoMax.Application/ProjectLoads.cs), [ProjectPressures.cs](../portable/PrePoMax.Application/ProjectPressures.cs), [ProjectGravity.cs](../portable/PrePoMax.Application/ProjectGravity.cs), [ProjectCentrifugal.cs](../portable/PrePoMax.Application/ProjectCentrifugal.cs), [ProjectFieldOutputs.cs](../portable/PrePoMax.Application/ProjectFieldOutputs.cs), [ProjectHistoryOutputs.cs](../portable/PrePoMax.Application/ProjectHistoryOutputs.cs), [treeActions.ts](../prototypes/VtkJsStreaming/src/client/src/treeActions.ts), [staticAuthoringEditor.ts](../prototypes/VtkJsStreaming/src/client/src/staticAuthoringEditor.ts), [symbols.ts](../prototypes/VtkJsStreaming/src/client/src/symbols.ts), [M05StaticAuthoringChecks.cs](../portable/tests/MeshIO.Characterization/M05StaticAuthoringChecks.cs), [test-m05-m06-r1.py](../scripts/test-m05-m06-r1.py), [m05-m06.spec.mts](../prototypes/VtkJsStreaming/tests/web-workspace/m05-m06.spec.mts), [M05_M06_STATIC_POST_R1.md](M05_M06_STATIC_POST_R1.md).

Evidence: [REPORT.md](evidence/M05-support-editing-2026-11-18/REPORT.md), [summary.json](evidence/M05-support-editing-2026-11-18/summary.json), [REPORT.md](evidence/M05-amplitude-editing-2026-11-18/REPORT.md), [summary.json](evidence/M05-amplitude-editing-2026-11-18/summary.json), [REPORT.md](evidence/M05-step-editing-2026-11-19/REPORT.md), [summary.json](evidence/M05-step-editing-2026-11-19/summary.json), [REPORT.md](evidence/M05-M06-static-post-2026-11-26/REPORT.md), [summary.json](evidence/M05-M06-static-post-2026-11-26/summary.json).

### M05-T03 — Reference-dependent constraints and contact authoring

Status: **in_progress**. Policy: `exact-domain`. Reference mode: `desktop`.

References: [Test_Model_Constraints.py](../../../../APIs/Python/Test_Scripts/Test_Model_Constraints.py), [Test_Model_Interactions.py](../../../../APIs/Python/Test_Scripts/Test_Model_Interactions.py).

Fixtures: Ties, rigid bodies, reference points, ordinary springs, master/slave surfaces and contact interactions.

1. Create/edit/duplicate/rename/remove supported static constraints/contact types using the same compatible region/reference-point forms.
2. Master/slave identity, tolerance, adjustment, orientation, interaction options and dependent history references survive reopen/export.
3. Invalid/overlapping/missing references are refused with no partial commands; pressure-dependent springs remain M11.

2026-11-26: Reference points, Tie, RigidBody, SurfaceSpring, SurfaceInteraction and ContactPair authoring, rename repair and removal guards verified in .NET characterization, HTTP/CalculiX and Playwright suites. Desktop-oracle runs remain open.

Implementation: [ProjectReferencePoints.cs](../portable/PrePoMax.Application/ProjectReferencePoints.cs), [ProjectConstraints.cs](../portable/PrePoMax.Application/ProjectConstraints.cs), [ProjectContacts.cs](../portable/PrePoMax.Application/ProjectContacts.cs), [ProjectMaterials.cs](../portable/PrePoMax.Application/ProjectMaterials.cs), [ProjectLoads.cs](../portable/PrePoMax.Application/ProjectLoads.cs), [ProjectPressures.cs](../portable/PrePoMax.Application/ProjectPressures.cs), [ProjectGravity.cs](../portable/PrePoMax.Application/ProjectGravity.cs), [ProjectCentrifugal.cs](../portable/PrePoMax.Application/ProjectCentrifugal.cs), [ProjectFieldOutputs.cs](../portable/PrePoMax.Application/ProjectFieldOutputs.cs), [ProjectHistoryOutputs.cs](../portable/PrePoMax.Application/ProjectHistoryOutputs.cs), [ProjectModelTree.cs](../portable/PrePoMax.Application/ProjectModelTree.cs), [Workspace.cs](../portable/PrePoMax.Web/Workspace.cs), [treeActions.ts](../prototypes/VtkJsStreaming/src/client/src/treeActions.ts), [staticAuthoringEditor.ts](../prototypes/VtkJsStreaming/src/client/src/staticAuthoringEditor.ts), [symbols.ts](../prototypes/VtkJsStreaming/src/client/src/symbols.ts), [M05StaticAuthoringChecks.cs](../portable/tests/MeshIO.Characterization/M05StaticAuthoringChecks.cs), [test-m05-m06-r1.py](../scripts/test-m05-m06-r1.py), [m05-m06.spec.mts](../prototypes/VtkJsStreaming/tests/web-workspace/m05-m06.spec.mts), [M05_M06_STATIC_POST_R1.md](M05_M06_STATIC_POST_R1.md).

Evidence: [REPORT.md](evidence/M05-M06-static-post-2026-11-26/REPORT.md), [summary.json](evidence/M05-M06-static-post-2026-11-26/summary.json).

### M05-T04 — Outputs, parameters, keywords and equations

Status: **in_progress**. Policy: `exact-domain`. Reference mode: `desktop`.

References: [Test_Model_Outputs.py](../../../../APIs/Python/Test_Scripts/Test_Model_Outputs.py), [Test_Model_Document.py](../../../../APIs/Python/Test_Scripts/Test_Model_Document.py), [Test_Model_Readback_Equations.py](../../../../APIs/Python/Test_Scripts/Test_Model_Readback_Equations.py), [Test_Model_Keyword_Tree_Coverage.py](../../../../APIs/Python/Test_Scripts/Test_Model_Keyword_Tree_Coverage.py).

Fixtures: Nodal/element/contact fields; history output regions; parameters and positional user keywords.

1. Match static output variables/flags, region scoping and propagation order.
2. Preserve original expressions instead of substituting evaluated values on edit/reopen.
3. Retain keyword insertion order and references; unsupported remapping is explicitly refused, never silently dropped.

2026-11-26: Static nodal/element/contact field outputs and nodal/element/contact/section history outputs (create/edit/duplicate/active/propagate/remove) wired and verified end-to-end. Parameter/equation expressions, positional user-keyword insertion and desktop-oracle runs remain open.

Implementation: [ProjectReferencePoints.cs](../portable/PrePoMax.Application/ProjectReferencePoints.cs), [ProjectConstraints.cs](../portable/PrePoMax.Application/ProjectConstraints.cs), [ProjectContacts.cs](../portable/PrePoMax.Application/ProjectContacts.cs), [ProjectMaterials.cs](../portable/PrePoMax.Application/ProjectMaterials.cs), [ProjectLoads.cs](../portable/PrePoMax.Application/ProjectLoads.cs), [ProjectPressures.cs](../portable/PrePoMax.Application/ProjectPressures.cs), [ProjectGravity.cs](../portable/PrePoMax.Application/ProjectGravity.cs), [ProjectCentrifugal.cs](../portable/PrePoMax.Application/ProjectCentrifugal.cs), [ProjectFieldOutputs.cs](../portable/PrePoMax.Application/ProjectFieldOutputs.cs), [ProjectHistoryOutputs.cs](../portable/PrePoMax.Application/ProjectHistoryOutputs.cs), [ProjectModelTree.cs](../portable/PrePoMax.Application/ProjectModelTree.cs), [Workspace.cs](../portable/PrePoMax.Web/Workspace.cs), [treeActions.ts](../prototypes/VtkJsStreaming/src/client/src/treeActions.ts), [staticAuthoringEditor.ts](../prototypes/VtkJsStreaming/src/client/src/staticAuthoringEditor.ts), [symbols.ts](../prototypes/VtkJsStreaming/src/client/src/symbols.ts), [M05StaticAuthoringChecks.cs](../portable/tests/MeshIO.Characterization/M05StaticAuthoringChecks.cs), [test-m05-m06-r1.py](../scripts/test-m05-m06-r1.py), [m05-m06.spec.mts](../prototypes/VtkJsStreaming/tests/web-workspace/m05-m06.spec.mts), [M05_M06_STATIC_POST_R1.md](M05_M06_STATIC_POST_R1.md).

Evidence: [REPORT.md](evidence/M05-M06-static-post-2026-11-26/REPORT.md), [summary.json](evidence/M05-M06-static-post-2026-11-26/summary.json).

## M06 — External-solver handoff and core post-processing

Milestone prerequisites: M05. Status: **in_progress**.

### M06-T01 — Export handoff and external analytic solve

Status: **in_progress**. Policy: `native-numerical`. Reference mode: `desktop`.

References: [Test_Analysis.py](../../../../APIs/Python/Test_Scripts/Test_Analysis.py), [Test_Job_Correctness.py](../../../../APIs/Python/Test_Scripts/Test_Job_Correctness.py), [test-native-calculix.py](../scripts/test-native-calculix.py).

Fixtures: Same authored desktop/web cube plus analytic cube E=1000, nu=0 and total x force=1.

1. Compare normalized solver input while preserving physical keyword order and values.
2. Run both inputs externally with the same recorded solver/build/settings; retain inputs, stdout/stderr, FRD/DAT and exit conditions.
3. For the analytic cube U1=0.001 on the loaded face; preserve source tolerance rel=1e-5, abs=1e-10 and near-zero transverse components.
4. Compare the Test_Analysis model against its own reference outputs; do not substitute the different analytic-cube setup.

2026-11-26: Immutable handoff manifest & portable ZIP bundle verified with real external /usr/bin/ccx analytic cube solve (U1=0.001, transverse < 1e-10) via HTTP and .NET suites. Desktop Test_Analysis.py oracle comparison remains open.

Implementation: [ProjectHandoff.cs](../portable/PrePoMax.Application/ProjectHandoff.cs), [ProjectExternalResults.cs](../portable/PrePoMax.Application/ProjectExternalResults.cs), [ProjectResults.cs](../portable/PrePoMax.Application/ProjectResults.cs), [ProjectHistoryResults.cs](../portable/PrePoMax.Application/ProjectHistoryResults.cs), [DurableProjectStore.cs](../portable/PrePoMax.Application/DurableProjectStore.cs), [Workspace.cs](../portable/PrePoMax.Web/Workspace.cs), [Program.cs](../portable/PrePoMax.Web/Program.cs), [workspace.html](../prototypes/VtkJsStreaming/src/client/workspace.html), [workspace.css](../prototypes/VtkJsStreaming/src/client/src/workspace.css), [workspace.ts](../prototypes/VtkJsStreaming/src/client/src/workspace.ts), [resultsHistory.ts](../prototypes/VtkJsStreaming/src/client/src/resultsHistory.ts), [M06PostProcessingChecks.cs](../portable/tests/MeshIO.Characterization/M06PostProcessingChecks.cs), [test-m05-m06-r1.py](../scripts/test-m05-m06-r1.py), [m05-m06.spec.mts](../prototypes/VtkJsStreaming/tests/web-workspace/m05-m06.spec.mts), [M05_M06_STATIC_POST_R1.md](M05_M06_STATIC_POST_R1.md).

Evidence: [REPORT.md](evidence/M05-M06-static-post-2026-11-26/REPORT.md), [summary.json](evidence/M05-M06-static-post-2026-11-26/summary.json).

### M06-T02 — FRD/DAT import, revision association and standalone result opening

Status: **in_progress**. Policy: `exact-domain`. Reference mode: `desktop`.

References: [Test_Result_Coverage.py](../../../../APIs/Python/Test_Scripts/Test_Result_Coverage.py), [Test_Analysis.py](../../../../APIs/Python/Test_Scripts/Test_Analysis.py), [Test_Model_Export_Sources.py](../../../../APIs/Python/Test_Scripts/Test_Model_Export_Sources.py), [test-web-workspace.py](../scripts/test-web-workspace.py).

Fixtures: Matching/mismatching FRD; DAT from a known run; changed-load same-mesh project; standalone result and embedded PMX results.

1. Match supported result names, fields/components, frames, times, units, IDs and standalone-result behavior.
2. Reject mismatching topology/units where known; keep claimed export-revision association separate from mesh compatibility.
3. A raw FRD with identical mesh does not prove material/load provenance: show that limitation unless the external handoff receipt is verified.
4. Result replacement and unrelated edits follow explicit invalidation rules; failed import preserves current model/result state.

2026-11-26: FRD + companion DAT upload, durable LastHandoff SHA-256 provenance display, atomic corrupt-DAT rejection and standalone FRD opening verified in .NET, HTTP and Playwright suites. Desktop oracle comparison remains open.

Implementation: [ProjectHandoff.cs](../portable/PrePoMax.Application/ProjectHandoff.cs), [ProjectExternalResults.cs](../portable/PrePoMax.Application/ProjectExternalResults.cs), [ProjectResults.cs](../portable/PrePoMax.Application/ProjectResults.cs), [ProjectHistoryResults.cs](../portable/PrePoMax.Application/ProjectHistoryResults.cs), [DurableProjectStore.cs](../portable/PrePoMax.Application/DurableProjectStore.cs), [Workspace.cs](../portable/PrePoMax.Web/Workspace.cs), [Program.cs](../portable/PrePoMax.Web/Program.cs), [workspace.html](../prototypes/VtkJsStreaming/src/client/workspace.html), [workspace.css](../prototypes/VtkJsStreaming/src/client/src/workspace.css), [workspace.ts](../prototypes/VtkJsStreaming/src/client/src/workspace.ts), [resultsHistory.ts](../prototypes/VtkJsStreaming/src/client/src/resultsHistory.ts), [M06PostProcessingChecks.cs](../portable/tests/MeshIO.Characterization/M06PostProcessingChecks.cs), [test-m05-m06-r1.py](../scripts/test-m05-m06-r1.py), [m05-m06.spec.mts](../prototypes/VtkJsStreaming/tests/web-workspace/m05-m06.spec.mts), [M05_M06_STATIC_POST_R1.md](M05_M06_STATIC_POST_R1.md).

Evidence: [REPORT.md](evidence/M05-M06-static-post-2026-11-26/REPORT.md), [summary.json](evidence/M05-M06-static-post-2026-11-26/summary.json).

### M06-T03 — Field values, deformation and rendering baseline

Status: **in_progress**. Policy: `field-numerical-visual`. Reference mode: `desktop`.

References: [Test_Api_View_Results.py](../../../../APIs/Python/Test_Scripts/Test_Api_View_Results.py), [Test_Result_Coverage.py](../../../../APIs/Python/Test_Scripts/Test_Result_Coverage.py), [ProjectResultChecks.cs](../portable/tests/MeshIO.Characterization/ProjectResultChecks.cs).

Fixtures: Fixed immutable cube/two-step FRD, undeformed and positive/negative/zero displacement scales.

1. Compare all field values by node/element and component IDs, units, frame identity, extrema and missing-value mask.
2. Same artifact decoding uses exact equality; analytic/derived expectations retain their source-specific tolerances.
3. Verify deformed coordinates x+scale*U, scalar values independent of scale, zero-scale restoration and visible scalar legend/range.

2026-11-26: Field extrema summary and scale-independent node probe (exact x + scale*U at 0x/10x/-5x/100x) verified in .NET, HTTP/ccx and Playwright suites. Desktop oracle comparison remains open.

Implementation: [ProjectHandoff.cs](../portable/PrePoMax.Application/ProjectHandoff.cs), [ProjectExternalResults.cs](../portable/PrePoMax.Application/ProjectExternalResults.cs), [ProjectResults.cs](../portable/PrePoMax.Application/ProjectResults.cs), [ProjectHistoryResults.cs](../portable/PrePoMax.Application/ProjectHistoryResults.cs), [DurableProjectStore.cs](../portable/PrePoMax.Application/DurableProjectStore.cs), [Workspace.cs](../portable/PrePoMax.Web/Workspace.cs), [Program.cs](../portable/PrePoMax.Web/Program.cs), [workspace.html](../prototypes/VtkJsStreaming/src/client/workspace.html), [workspace.css](../prototypes/VtkJsStreaming/src/client/src/workspace.css), [workspace.ts](../prototypes/VtkJsStreaming/src/client/src/workspace.ts), [resultsHistory.ts](../prototypes/VtkJsStreaming/src/client/src/resultsHistory.ts), [M06PostProcessingChecks.cs](../portable/tests/MeshIO.Characterization/M06PostProcessingChecks.cs), [test-m05-m06-r1.py](../scripts/test-m05-m06-r1.py), [m05-m06.spec.mts](../prototypes/VtkJsStreaming/tests/web-workspace/m05-m06.spec.mts), [M05_M06_STATIC_POST_R1.md](M05_M06_STATIC_POST_R1.md).

Evidence: [REPORT.md](evidence/M05-M06-static-post-2026-11-26/REPORT.md), [summary.json](evidence/M05-M06-static-post-2026-11-26/summary.json).

### M06-T04 — Raw histories, plots and first hosted release workflow

Status: **in_progress**. Policy: `field-numerical-visual`. Reference mode: `desktop`.

References: [Test_Result_History_Outputs.py](../../../../APIs/Python/Test_Scripts/Test_Result_History_Outputs.py), [ProjectHistoryResultChecks.cs](../portable/tests/MeshIO.Characterization/ProjectHistoryResultChecks.cs), [test-web-workspace.py](../scripts/test-web-workspace.py).

Fixtures: Raw nodal/contact histories and aligned columns; a full authored/imported mesh model and external solve.

Additional completion prerequisites: M02.

1. Match the raw-history subset: set/field/component names, timestamps, values, units, alignment, plotting data and delimited export.
2. Complete login/open/import/select/author/export/external solve/upload/inspect/save/restart/reopen without desktop-only steps.
3. Derived history expressions/transforms are tracked under M09; pass M02 ownership/recovery before calling this an online release.

2026-11-26: DAT raw history catalog, multi-series SVG X-Y chart, aligned table, CSV/semicolon/TSV export and full authenticated R1 login->author->handoff->ccx->upload->inspect->restart workflow verified. Desktop oracle comparison remains open.

Implementation: [ProjectHandoff.cs](../portable/PrePoMax.Application/ProjectHandoff.cs), [ProjectExternalResults.cs](../portable/PrePoMax.Application/ProjectExternalResults.cs), [ProjectResults.cs](../portable/PrePoMax.Application/ProjectResults.cs), [ProjectHistoryResults.cs](../portable/PrePoMax.Application/ProjectHistoryResults.cs), [DurableProjectStore.cs](../portable/PrePoMax.Application/DurableProjectStore.cs), [Workspace.cs](../portable/PrePoMax.Web/Workspace.cs), [Program.cs](../portable/PrePoMax.Web/Program.cs), [workspace.html](../prototypes/VtkJsStreaming/src/client/workspace.html), [workspace.css](../prototypes/VtkJsStreaming/src/client/src/workspace.css), [workspace.ts](../prototypes/VtkJsStreaming/src/client/src/workspace.ts), [resultsHistory.ts](../prototypes/VtkJsStreaming/src/client/src/resultsHistory.ts), [M06PostProcessingChecks.cs](../portable/tests/MeshIO.Characterization/M06PostProcessingChecks.cs), [test-m05-m06-r1.py](../scripts/test-m05-m06-r1.py), [m05-m06.spec.mts](../prototypes/VtkJsStreaming/tests/web-workspace/m05-m06.spec.mts), [M05_M06_STATIC_POST_R1.md](M05_M06_STATIC_POST_R1.md).

Evidence: [REPORT.md](evidence/M05-M06-static-post-2026-11-26/REPORT.md), [summary.json](evidence/M05-M06-static-post-2026-11-26/summary.json).

## M07 — Geometry and meshing parity

Milestone prerequisites: M04. Status: **in_progress**.

### M07-T01 — Geometry import, metadata, transforms and assembly exports

Status: **in_progress**. Policy: `geometry-visual`. Reference mode: `desktop`.

References: [Test_Model_Geometry_Metadata.py](../../../../APIs/Python/Test_Scripts/Test_Model_Geometry_Metadata.py), [Test_Model_Geometry_Transform.py](../../../../APIs/Python/Test_Scripts/Test_Model_Geometry_Transform.py), [Test_Model_Export_Geometry_Assembly.py](../../../../APIs/Python/Test_Scripts/Test_Model_Export_Geometry_Assembly.py), [Test_Model_Export_Sources.py](../../../../APIs/Python/Test_Scripts/Test_Model_Export_Sources.py).

Fixtures: Actual CAD/STL fixtures declared in reference headers; multi-part assemblies and units.

1. Match part identity, dimensions/topology/measurements and supplemental metadata across supported import/export formats.
2. Move/rotate/mirror/scale preserves expected IDs/names and copied/moved source semantics.
3. Check joined/per-part assembly exports by semantic geometry, not raw file byte order.

Portable STEP/IGES/BREP/GEO/STL import, topology/measurements inspection, Geometry tree + filled-face CAD highlight, OpenCASCADE Translate/Rotate/Scale/Mirror (move & copy), and assembly/per-volume STEP/BREP/IGES/STL exports are implemented and verified with Gmsh 4.14.0-git / OCC 7.9.2. Remains in_progress pending desktop-oracle differential runs and supplemental analytic CAD metadata (surface radius/axis/inertia).

Implementation: [ProjectGeometry.cs](../portable/PrePoMax.Application/ProjectGeometry.cs), [ProjectGmshImport.cs](../portable/PrePoMax.Application/ProjectGmshImport.cs), [ProjectModelTree.cs](../portable/PrePoMax.Application/ProjectModelTree.cs), [Program.cs](../portable/PrePoMax.Web/Program.cs), [Workspace.cs](../portable/PrePoMax.Web/Workspace.cs), [geometryMeshingEditor.ts](../prototypes/VtkJsStreaming/src/client/src/geometryMeshingEditor.ts), [M07GeometryMeshingChecks.cs](../portable/tests/MeshIO.Characterization/M07GeometryMeshingChecks.cs), [test-m07-geometry-meshing.py](../scripts/test-m07-geometry-meshing.py), [m07-geometry-meshing.spec.mts](../prototypes/VtkJsStreaming/tests/web-workspace/m07-geometry-meshing.spec.mts), [M07_GEOMETRY_MESHING.md](M07_GEOMETRY_MESHING.md).

Evidence: [REPORT.md](evidence/M07-geometry-meshing-2026-11-30/REPORT.md), [summary.json](evidence/M07-geometry-meshing-2026-11-30/summary.json).

### M07-T02 — Geometry editing, splitting and repair

Status: **in_progress**. Policy: `geometry-visual`. Reference mode: `desktop`.

References: [Test_Model_Split_Geometry.py](../../../../APIs/Python/Test_Scripts/Test_Model_Split_Geometry.py), [Test_Model_Split_Periodic_Faces.py](../../../../APIs/Python/Test_Scripts/Test_Model_Split_Periodic_Faces.py), [Test_Model_Split_Cells_Compound.py](../../../../APIs/Python/Test_Scripts/Test_Model_Split_Cells_Compound.py), [Test_Model_Split_Cells_Fuse.py](../../../../APIs/Python/Test_Scripts/Test_Model_Split_Cells_Fuse.py), [Test_Model_Split_Cells_Group.py](../../../../APIs/Python/Test_Scripts/Test_Model_Split_Cells_Group.py), [Test_Model_Group_Cells_Plain_Compound.py](../../../../APIs/Python/Test_Scripts/Test_Model_Group_Cells_Plain_Compound.py), [Test_Model_Offset_Face.py](../../../../APIs/Python/Test_Scripts/Test_Model_Offset_Face.py), [Test_Model_Delete_Cad_Faces.py](../../../../APIs/Python/Test_Scripts/Test_Model_Delete_Cad_Faces.py), [Test_Model_Defeature.py](../../../../APIs/Python/Test_Scripts/Test_Model_Defeature.py), [Test_Model_Fuse_Faces_Repair.py](../../../../APIs/Python/Test_Scripts/Test_Model_Fuse_Faces_Repair.py).

Fixtures: Exact BREP split/periodic/compound/hole/offset fixtures declared in the scripts.

1. Match geometry operations, selected topology, result part/solid/shell classifications, measurements and metadata.
2. Preserve semantic selection binding or fail stale topology; do not assert CAD repair succeeded when the reference only reports a warning.
3. Cancel/failure preserves source geometry; changed native kernel versions require explicit baseline review.

OpenCASCADE SplitByPlane (conformal multi-volume fragments), BooleanFuse, BooleanFragment, BooleanCut, RepairHeal (honest warning/delta reporting), DeleteVolume, explicit stale CadFaceMeshSize invalidation, and atomic failure/cancellation rollback are implemented and verified. Remains in_progress pending desktop-oracle differential runs plus OCC face-offset, defeature, face-delete, periodic-face split, and plain-compound cell grouping.

Implementation: [ProjectGeometry.cs](../portable/PrePoMax.Application/ProjectGeometry.cs), [Program.cs](../portable/PrePoMax.Web/Program.cs), [geometryMeshingEditor.ts](../prototypes/VtkJsStreaming/src/client/src/geometryMeshingEditor.ts), [M07GeometryMeshingChecks.cs](../portable/tests/MeshIO.Characterization/M07GeometryMeshingChecks.cs), [test-m07-geometry-meshing.py](../scripts/test-m07-geometry-meshing.py), [m07-geometry-meshing.spec.mts](../prototypes/VtkJsStreaming/tests/web-workspace/m07-geometry-meshing.spec.mts), [M07_GEOMETRY_MESHING.md](M07_GEOMETRY_MESHING.md).

Evidence: [REPORT.md](evidence/M07-geometry-meshing-2026-11-30/REPORT.md), [summary.json](evidence/M07-geometry-meshing-2026-11-30/summary.json).

### M07-T03 — Mesher settings, shells and native job lifecycle

Status: **in_progress**. Policy: `meshing-semantic`. Reference mode: `desktop`.

References: [Test_Model_Meshing.py](../../../../APIs/Python/Test_Scripts/Test_Model_Meshing.py), [Test_Model_Meshing_Coverage.py](../../../../APIs/Python/Test_Scripts/Test_Model_Meshing_Coverage.py), [Test_Model_Meshing_Validity.py](../../../../APIs/Python/Test_Scripts/Test_Model_Meshing_Validity.py), [Test_Model_Meshing_Mmg.py](../../../../APIs/Python/Test_Scripts/Test_Model_Meshing_Mmg.py), [Test_Model_Meshing_Shell_Types.py](../../../../APIs/Python/Test_Scripts/Test_Model_Meshing_Shell_Types.py).

Fixtures: Reference geometry/STL fixtures and each supported mesher with recorded versions.

1. Match create/replace validation and retained mesh settings; preserve unspecified region/options and selected element families.
2. Compare documented topology/quality/coverage invariants, boundary mapping and exported engineering response; use exact connectivity only when deterministic.
3. Cancel/timeout/failure cleans owned native processes and preserves previous mesh; unavailable tools are blocked, not passed.

Persistent Gmsh setup (global min/max, Delaunay/Frontal/HXT, 1st/2nd order, Optimize, BoxMeshSize, source-bound CadFaceMeshSize), managed NativeJob timeout/cancellation cleanup, and explicit blocked_unavailable reporting/refusal for absent Netgen, MMG, and QuadWild are implemented and verified. Remains in_progress pending MMG/Netgen host availability, 2D shell element family support, and desktop-oracle differential runs.

Implementation: [ProjectGeometry.cs](../portable/PrePoMax.Application/ProjectGeometry.cs), [ProjectGmshImport.cs](../portable/PrePoMax.Application/ProjectGmshImport.cs), [Program.cs](../portable/PrePoMax.Web/Program.cs), [geometryMeshingEditor.ts](../prototypes/VtkJsStreaming/src/client/src/geometryMeshingEditor.ts), [M07GeometryMeshingChecks.cs](../portable/tests/MeshIO.Characterization/M07GeometryMeshingChecks.cs), [test-m07-geometry-meshing.py](../scripts/test-m07-geometry-meshing.py), [m07-geometry-meshing.spec.mts](../prototypes/VtkJsStreaming/tests/web-workspace/m07-geometry-meshing.spec.mts), [M07_GEOMETRY_MESHING.md](M07_GEOMETRY_MESHING.md).

Evidence: [REPORT.md](evidence/M07-geometry-meshing-2026-11-30/REPORT.md), [summary.json](evidence/M07-geometry-meshing-2026-11-30/summary.json).

### M07-T04 — Sweep, revolve, transfinite and mixed-cell mapping

Status: **in_progress**. Policy: `meshing-semantic`. Reference mode: `desktop`.

References: [Test_Model_Meshing_Revolve.py](../../../../APIs/Python/Test_Scripts/Test_Model_Meshing_Revolve.py), [Test_Model_Meshing_Split_Cells.py](../../../../APIs/Python/Test_Scripts/Test_Model_Meshing_Split_Cells.py), [Test_Model_Meshing_Sweep_Compound.py](../../../../APIs/Python/Test_Scripts/Test_Model_Meshing_Sweep_Compound.py), [Test_Model_Meshing_Sweep_Transfinite.py](../../../../APIs/Python/Test_Scripts/Test_Model_Meshing_Sweep_Transfinite.py), [Test_Model_Meshing_Three_Block_Mapping.py](../../../../APIs/Python/Test_Scripts/Test_Model_Meshing_Three_Block_Mapping.py), [Test_Model_Meshing_Transfinite_Frame.py](../../../../APIs/Python/Test_Scripts/Test_Model_Meshing_Transfinite_Frame.py), [Test_Model_Meshing_Transfinite_Prism.py](../../../../APIs/Python/Test_Scripts/Test_Model_Meshing_Transfinite_Prism.py), [Test_Model_Meshing_Netgen_Transfinite.py](../../../../APIs/Python/Test_Scripts/Test_Model_Meshing_Netgen_Transfinite.py), [Test_Model_Meshing_QuadWild_Transfinite.py](../../../../APIs/Python/Test_Scripts/Test_Model_Meshing_QuadWild_Transfinite.py), [Test_Workflow_Geometry_To_Result.py](../../../../APIs/Python/Test_Scripts/Test_Workflow_Geometry_To_Result.py).

Fixtures: Sweep/revolve/prism/frame/compound BREP fixtures; reference cube.stl workflow.

1. Retain the exact test invariants for shared boundaries, structured sides/divisions, cell groups, element types and no orphan/inverted elements.
2. Compare per-mesher expected semantic outputs and numerical response; do not demand identical numbering across different mesher builds.
3. Complete geometry-to-model/export/external solve/results/save/reopen and preserve geometry metadata.

Extended MSH2 solid reader (C3D8/C3D20/C3D15 + quad/tri boundary mapping), structured transfinite hex meshing (verified on 4-block sweep_grid4.brep C3D20 and curved revolve_ring.brep C3D8), SweepFace/RevolveFace conformal mixed C3D10+C3D15 extrusion, and full cube.stl -> Gmsh -> CAD-face authoring -> real CalculiX /usr/bin/ccx solve -> FRD upload -> durable restart workflow are implemented and verified. Remains in_progress pending Netgen/QuadWild availability, compound sweep cell-group mapping, and desktop-oracle differential runs.

Implementation: [GmshMsh2Reader.cs](../portable/PrePoMax.Application/GmshMsh2Reader.cs), [ProjectGeometry.cs](../portable/PrePoMax.Application/ProjectGeometry.cs), [ProjectGmshImport.cs](../portable/PrePoMax.Application/ProjectGmshImport.cs), [Program.cs](../portable/PrePoMax.Web/Program.cs), [geometryMeshingEditor.ts](../prototypes/VtkJsStreaming/src/client/src/geometryMeshingEditor.ts), [M07GeometryMeshingChecks.cs](../portable/tests/MeshIO.Characterization/M07GeometryMeshingChecks.cs), [test-m07-geometry-meshing.py](../scripts/test-m07-geometry-meshing.py), [m07-geometry-meshing.spec.mts](../prototypes/VtkJsStreaming/tests/web-workspace/m07-geometry-meshing.spec.mts), [M07_GEOMETRY_MESHING.md](M07_GEOMETRY_MESHING.md).

Evidence: [REPORT.md](evidence/M07-geometry-meshing-2026-11-30/REPORT.md), [summary.json](evidence/M07-geometry-meshing-2026-11-30/summary.json).

## M08 — Broader definitions, analysis types and solver settings

Milestone prerequisites: M05, M06, M02. Status: **in_progress**.

### M08-T01 — Remaining material/section types and model definitions

Status: **in_progress**. Policy: `exact-domain`. Reference mode: `desktop`.

References: [Test_Model_Materials_Sections.py](../../../../APIs/Python/Test_Scripts/Test_Model_Materials_Sections.py), [Test_Model_Fields.py](../../../../APIs/Python/Test_Scripts/Test_Model_Fields.py), [Test_Model_Definition_Coverage.py](../../../../APIs/Python/Test_Scripts/Test_Model_Definition_Coverage.py), [Test_Model_Readback_Equations.py](../../../../APIs/Python/Test_Scripts/Test_Model_Readback_Equations.py).

Fixtures: All non-composite source branches: temperature tables, shells/membranes/masses, fields, amplitudes/distributions and initial conditions.

1. Complete each source-supported subtype/property rather than treating the static-solid subset as full script parity.
2. Preserve units, table order, equations, coordinate systems and reference-dependent semantics.
3. Compare model snapshots and keyword output before/after replace/rename/reopen; run reference numerical fixtures where defined.

Relative tabular amplitude authoring/preview and static displacement-support/nodal-force assignment qualified Nov 18. Extended Nov 30 with temperature-dependent elastic/density/plastic/thermal-expansion/thermal-conductivity/specific-heat material property tables, ModelProperties physical constants (AbsoluteZero, StefanBoltzmann, NewtonGravity), InitialTemperature initial conditions, and DefinedTemperature step fields persisted in backward-compatible schema v35/v36 with full browser editors and live CalculiX thermal-expansion numerical verification. Shell/membrane/mass sections, mapped distributions, symbolic equation readback and full desktop-oracle runs remain open.

Implementation: [M05_AMPLITUDE_EDITING.md](M05_AMPLITUDE_EDITING.md), [M08_ANALYSIS_TYPES_SOLVERS.md](M08_ANALYSIS_TYPES_SOLVERS.md), [StaticModelMetadata.cs](../portable/PrePoMax.Persistence/StaticModelMetadata.cs), [ProjectAmplitudes.cs](../portable/PrePoMax.Application/ProjectAmplitudes.cs), [ProjectMaterialProperties.cs](../portable/PrePoMax.Application/ProjectMaterialProperties.cs), [ProjectAnalysisDefinitions.cs](../portable/PrePoMax.Application/ProjectAnalysisDefinitions.cs), [Workspace.cs](../portable/PrePoMax.Web/Workspace.cs), [Program.cs](../portable/PrePoMax.Web/Program.cs), [ProjectAmplitudeEditingChecks.cs](../portable/tests/MeshIO.Characterization/ProjectAmplitudeEditingChecks.cs), [M08AnalysisTypesChecks.cs](../portable/tests/MeshIO.Characterization/M08AnalysisTypesChecks.cs), [amplitudeEditor.ts](../prototypes/VtkJsStreaming/src/client/src/amplitudeEditor.ts), [analysisTypesEditor.ts](../prototypes/VtkJsStreaming/src/client/src/analysisTypesEditor.ts), [workspace.ts](../prototypes/VtkJsStreaming/src/client/src/workspace.ts), [workspace.html](../prototypes/VtkJsStreaming/src/client/workspace.html), [workflow.spec.mts](../prototypes/VtkJsStreaming/tests/web-workspace/workflow.spec.mts), [m08-analysis-solvers.spec.mts](../prototypes/VtkJsStreaming/tests/web-workspace/m08-analysis-solvers.spec.mts), [playwright.config.mts](../prototypes/VtkJsStreaming/tests/web-workspace/playwright.config.mts), [run-amplitude-editing-parity.py](../scripts/run-amplitude-editing-parity.py), [test-m08-analysis-solvers.py](../scripts/test-m08-analysis-solvers.py), [reference_amplitude_editing.py](../tests/parity/reference_amplitude_editing.py), [amplitude-edit.inp](../tests/parity/fixtures/amplitude-edit.inp).

Evidence: [REPORT.md](evidence/M05-amplitude-editing-2026-11-18/REPORT.md), [summary.json](evidence/M05-amplitude-editing-2026-11-18/summary.json), [REPORT.md](evidence/M08-analysis-solvers-2026-11-30/REPORT.md), [summary.json](evidence/M08-analysis-solvers-2026-11-30/summary.json).

### M08-T02 — Non-static steps, thermal and remaining loads/supports

Status: **in_progress**. Policy: `native-numerical`. Reference mode: `desktop`.

References: [Test_Model_Steps.py](../../../../APIs/Python/Test_Scripts/Test_Model_Steps.py), [Test_Model_BCs.py](../../../../APIs/Python/Test_Scripts/Test_Model_BCs.py), [Test_Model_Loads.py](../../../../APIs/Python/Test_Scripts/Test_Model_Loads.py), [Test_Model_Outputs.py](../../../../APIs/Python/Test_Scripts/Test_Model_Outputs.py), [Test_Journal_Mesh_Setup.py](../../../../APIs/Python/Test_Scripts/Test_Journal_Mesh_Setup.py).

Fixtures: Each source-defined step/control/load/support/defined-field branch and thermal examples.

1. Cover the step and definition types enumerated by the current scripts, including incompatible-type refusals and propagation.
2. Match physical/mechanical/thermal units and expressions, activation/order and request compatibility.
3. Require a numerical fixture for each claimed analysis family before marking family parity; missing reference fixtures are tracked gaps.

Implemented and numerically verified with real CalculiX 2.21 solves on 2026-11-30: HeatTransferStep (steady-state conduction T(2)=50.00 and convective film Bi=2 tip T(4)=46.667), thermal-expansion StaticStep + InitialTemperature + DefinedTemperature (U1=0.0048), CoupledTempDispStep (NDTEMP+DISP), UncoupledTempDispStep, FrequencyStep (4 ascending cantilever eigenmodes in ProjectResults & 3D WebGL2), BuckleStep (positive buckling factor), TemperatureBC, CFlux, DFlux, BodyFlux, FilmHeatTransfer, RadiationHeatTransfer, and step-compatibility refusals. Desktop-oracle differential runs, custom step controls, and modal-dynamic/steady-state-dynamic/transient-dynamic step families remain open.

Implementation: [M08_ANALYSIS_TYPES_SOLVERS.md](M08_ANALYSIS_TYPES_SOLVERS.md), [StaticModelMetadata.cs](../portable/PrePoMax.Persistence/StaticModelMetadata.cs), [ProjectAnalysisDefinitions.cs](../portable/PrePoMax.Application/ProjectAnalysisDefinitions.cs), [ProjectResults.cs](../portable/PrePoMax.Application/ProjectResults.cs), [ProjectModelTree.cs](../portable/PrePoMax.Application/ProjectModelTree.cs), [M08AnalysisTypesChecks.cs](../portable/tests/MeshIO.Characterization/M08AnalysisTypesChecks.cs), [analysisTypesEditor.ts](../prototypes/VtkJsStreaming/src/client/src/analysisTypesEditor.ts), [m08-analysis-solvers.spec.mts](../prototypes/VtkJsStreaming/tests/web-workspace/m08-analysis-solvers.spec.mts), [test-m08-analysis-solvers.py](../scripts/test-m08-analysis-solvers.py).

Evidence: [REPORT.md](evidence/M08-analysis-solvers-2026-11-30/REPORT.md), [summary.json](evidence/M08-analysis-solvers-2026-11-30/summary.json).

### M08-T03 — Analysis settings and additional solver handoffs

Status: **in_progress**. Policy: `native-numerical`. Reference mode: `desktop`.

References: [Test_Job_Correctness.py](../../../../APIs/Python/Test_Scripts/Test_Job_Correctness.py), [Test_Analysis.py](../../../../APIs/Python/Test_Scripts/Test_Analysis.py), [verify-calculix.py](../../../../macOS/verify-calculix.py), [verify-calculix.sh](../../../../macOS/verify-calculix.sh), [Dockerfile](../../../../macOS/Native/CodeAster/Dockerfile), [build.sh](../../../../macOS/Native/CodeAster/build.sh).

Fixtures: Recorded CalculiX variants and source-supported Code_Aster solid/plain-shell cases; composite extension in M10..

1. Match job settings, replacement/inherit rules, solver selection and external input/result handoff without adding server solving to R1.
2. For any later execution adapter, verify start/status/cancel/timeout/log/artifact behavior independently.
3. Code_Aster numerical comparison needs explicit fixtures; the Dockerfile is source evidence, not an existing parity test.
4. An unavailable solver/backend remains unqualified; preserve the documented supported subset.

Implemented solver capability probing (/api/workspace/solvers reporting CalculiX 2.21 available and Code_Aster blocked_unavailable), bounded Code_Aster linear-static 3D solid .comm handoff export (/api/workspace/download/code-aster, explicitly flagged unqualified_handoff_only and refusing out-of-subset thermal/modal/nonlinear models), and preserved R1 external CalculiX .inp/.zip handoff intact. Code_Aster remains blocked_unavailable on this host and requires a live differential fixture before claiming parity.

Implementation: [M08_ANALYSIS_TYPES_SOLVERS.md](M08_ANALYSIS_TYPES_SOLVERS.md), [ProjectSolverAdapters.cs](../portable/PrePoMax.Application/ProjectSolverAdapters.cs), [Program.cs](../portable/PrePoMax.Web/Program.cs), [M08AnalysisTypesChecks.cs](../portable/tests/MeshIO.Characterization/M08AnalysisTypesChecks.cs), [analysisTypesEditor.ts](../prototypes/VtkJsStreaming/src/client/src/analysisTypesEditor.ts), [test-m08-analysis-solvers.py](../scripts/test-m08-analysis-solvers.py).

Evidence: [REPORT.md](evidence/M08-analysis-solvers-2026-11-30/REPORT.md), [summary.json](evidence/M08-analysis-solvers-2026-11-30/summary.json).

### M08-T04 — Later controlled solver-job execution

Status: **in_progress**. Policy: `native-numerical`. Reference mode: `mixed`.

References: [Test_Job_Correctness.py](../../../../APIs/Python/Test_Scripts/Test_Job_Correctness.py), [Test_Analysis.py](../../../../APIs/Python/Test_Scripts/Test_Analysis.py), [verify-calculix.sh](../../../../macOS/verify-calculix.sh).

Fixtures: Two owners and isolated job directories; successful, failed, timed-out and cancelled native solves.

Additional completion prerequisites: M02.

1. Preserve Prepomac job settings, start/wait/status/progress/output/open-results and cancellation semantics through an owned service operation.
2. No browser-provided arbitrary executable/path is run; configured solver capabilities, inputs and resource limits govern execution.
3. A failed/zero-exit-missing-output/cancelled job cannot publish valid results or mutate the source revision; retain diagnostic/artifact associations.
4. External solving remains the R1 path; hosted solving is accepted separately after ownership, quotas and durable job recovery.

Implemented server-controlled hosted CalculiX 2.21 execution (AnalysisJobManager.cs, durable <projectDir>/jobs/ persistence, /api/workspace/jobs/* start/status/cancel/open-results, Analyses tree nodes, and browser runner UI). Verified with two isolated owners (HTTP 404 cross-owner boundary), HTTP 400 refusal of client-supplied solverPath / code_aster / out-of-bounds threads & timeout, path-neutral live diagnostic log tailing, strict FRD verification blocking failed/missing-FRD publication without mutating source revision, full server restart durability, and Chromium WebGL2 thermal & modal solve-to-3D workflows. Desktop-oracle differential runs remain open.

Implementation: [M08_ANALYSIS_TYPES_SOLVERS.md](M08_ANALYSIS_TYPES_SOLVERS.md), [DurableProjectStore.cs](../portable/PrePoMax.Application/DurableProjectStore.cs), [ProjectModelTree.cs](../portable/PrePoMax.Application/ProjectModelTree.cs), [AnalysisJobManager.cs](../portable/PrePoMax.Web/AnalysisJobManager.cs), [Workspace.cs](../portable/PrePoMax.Web/Workspace.cs), [WorkspaceStore.cs](../portable/PrePoMax.Web/WorkspaceStore.cs), [Program.cs](../portable/PrePoMax.Web/Program.cs), [analysisTypesEditor.ts](../prototypes/VtkJsStreaming/src/client/src/analysisTypesEditor.ts), [m08-analysis-solvers.spec.mts](../prototypes/VtkJsStreaming/tests/web-workspace/m08-analysis-solvers.spec.mts), [test-m08-analysis-solvers.py](../scripts/test-m08-analysis-solvers.py).

Evidence: [REPORT.md](evidence/M08-analysis-solvers-2026-11-30/REPORT.md), [summary.json](evidence/M08-analysis-solvers-2026-11-30/summary.json).

## M09 — Advanced results, histories and presentation

Milestone prerequisites: M06. Status: **in_progress**.

### M09-T01 — Derived fields, complex results, filters and transforms

Status: **in_progress**. Policy: `field-numerical-visual`. Reference mode: `desktop`.

References: [Test_Result_Field_Outputs.py](../../../../APIs/Python/Test_Scripts/Test_Result_Field_Outputs.py), [Test_Result_Regions_Coverage.py](../../../../APIs/Python/Test_Scripts/Test_Result_Regions_Coverage.py), [Test_Result_Coverage.py](../../../../APIs/Python/Test_Scripts/Test_Result_Coverage.py).

Fixtures: Fixed real/complex result artifacts; equations, limits, envelopes, filters and coordinate transforms.

1. Match formula/filter options, outputs, valid/invalid states, all values and units; retain missing/NaN masks.
2. Compare transforms against identical local axes/reference points and preserve physical tensor/vector meaning.
3. Verify clone/rename/delete/export/persistence and source result immutability.

Implemented derived field outputs (Equation including constant expressions, Limit with AllElements/Parts/ElementSets & NaN missing-value masks, Envelope MAX/MIN/AVERAGE, Vector & Tensor Coordinate System Transforms preserving von Mises/trace invariants), Filter1 & Filter2 (fixed FeResults Filter2 bug), complex harmonic modes (Real/Imaginary/Magnitude/Phase/RealAtAngle/Max/Min hiding internal helpers), full CRUD lifecycle guards, CSV export preserving NaN, byte-for-byte FRD immutability, and PMA v12 / durable postprocess.json persistence. Verified across MeshIO.Characterization (4,704 checks en-US & it-IT, 4,632 CI-safe), live HTTP + CalculiX (test-m09-advanced-post.py), and Chromium WebGL2 (m09-advanced-post.spec.mts). Desktop-oracle differential runs remain open.

Implementation: [M09_ADVANCED_POST_PROCESSING.md](M09_ADVANCED_POST_PROCESSING.md), [MyNCalc.cs](../CaeGlobals/NCalc/MyNCalc.cs), [ResultFieldOutputLimit.cs](../CaeResults/FieldOutput/ResultFieldOutputLimit.cs), [FeResults.cs](../CaeResults/FeResults.cs), [PostProcessingState.cs](../portable/PrePoMax.Persistence/PostProcessingState.cs), [AnalysisArchive.cs](../portable/PrePoMax.Persistence/AnalysisArchive.cs), [StaticProjectArchive.cs](../portable/PrePoMax.Persistence/StaticProjectArchive.cs), [ProjectAdvancedPostProcessing.cs](../portable/PrePoMax.Application/ProjectAdvancedPostProcessing.cs), [ProjectResults.cs](../portable/PrePoMax.Application/ProjectResults.cs), [Workspace.cs](../portable/PrePoMax.Web/Workspace.cs), [Program.cs](../portable/PrePoMax.Web/Program.cs), [M09AdvancedPostChecks.cs](../portable/tests/MeshIO.Characterization/M09AdvancedPostChecks.cs), [advancedPostEditor.ts](../prototypes/VtkJsStreaming/src/client/src/advancedPostEditor.ts), [m09-advanced-post.spec.mts](../prototypes/VtkJsStreaming/tests/web-workspace/m09-advanced-post.spec.mts), [test-m09-advanced-post.py](../scripts/test-m09-advanced-post.py).

Evidence: [REPORT.md](evidence/M09-advanced-post-2026-12-01/REPORT.md), [summary.json](evidence/M09-advanced-post-2026-12-01/summary.json).

### M09-T02 — Derived histories and history command recording

Status: **in_progress**. Policy: `field-numerical-visual`. Reference mode: `desktop`.

References: [Test_Result_History_Outputs.py](../../../../APIs/Python/Test_Scripts/Test_Result_History_Outputs.py), [Test_Record_And_Run_History_Output.py](../../../../APIs/Python/Test_Scripts/Test_Record_And_Run_History_Output.py).

Fixtures: From-field/equation/integration/merged/extracted/XY/table histories with filters and mismatched time axes.

1. Match each source algorithm, time alignment, integration location, units, ordering and CSV output.
2. Generated plot data and derived-history dependencies survive edit/reopen; graph display does not replace numeric assertions.
3. Recorded history operations replay with the same input/result associations.

Implemented all 7 PrePoMax derived history families (from_field, from_equation, from_integration Volume/Surface/Line x Geometry/Field/FieldByGeometry, from_merged_histories with linear interpolation on mismatched time axes, from_extracted_entry, xy with custom X-axis label/unit & multi-entry refusal, from_table), Filter1/Filter2 (Minimum/Maximum/Sum/Average on Row/Column/Rows/Columns), CSV/TSV export, custom X-axis SVG chart rendering, and history command journal recording + atomic replay across result sets & restarts. Verified in MeshIO.Characterization, live HTTP + CalculiX, and Chromium WebGL2. Desktop-oracle differential runs and affine-fit history variant remain open.

Implementation: [M09_ADVANCED_POST_PROCESSING.md](M09_ADVANCED_POST_PROCESSING.md), [PostProcessingState.cs](../portable/PrePoMax.Persistence/PostProcessingState.cs), [ProjectAdvancedPostProcessing.cs](../portable/PrePoMax.Application/ProjectAdvancedPostProcessing.cs), [ProjectHistoryResults.cs](../portable/PrePoMax.Application/ProjectHistoryResults.cs), [Workspace.cs](../portable/PrePoMax.Web/Workspace.cs), [Program.cs](../portable/PrePoMax.Web/Program.cs), [M09AdvancedPostChecks.cs](../portable/tests/MeshIO.Characterization/M09AdvancedPostChecks.cs), [resultsHistory.ts](../prototypes/VtkJsStreaming/src/client/src/resultsHistory.ts), [advancedPostEditor.ts](../prototypes/VtkJsStreaming/src/client/src/advancedPostEditor.ts), [m09-advanced-post.spec.mts](../prototypes/VtkJsStreaming/tests/web-workspace/m09-advanced-post.spec.mts), [test-m09-advanced-post.py](../scripts/test-m09-advanced-post.py).

Evidence: [REPORT.md](evidence/M09-advanced-post-2026-12-01/REPORT.md), [summary.json](evidence/M09-advanced-post-2026-12-01/summary.json).

### M09-T03 — Result lifecycle, view modes, annotations and animation

Status: **in_progress**. Policy: `geometry-visual`. Reference mode: `desktop`.

References: [Test_Api_View_Results.py](../../../../APIs/Python/Test_Scripts/Test_Api_View_Results.py), [Test_Api_View_Exploded.py](../../../../APIs/Python/Test_Scripts/Test_Api_View_Exploded.py), [Test_Result_Coverage.py](../../../../APIs/Python/Test_Scripts/Test_Result_Coverage.py), [Test_Api_Topology.py](../../../../APIs/Python/Test_Scripts/Test_Api_Topology.py).

Fixtures: Multiple results/frames, exploded/section views, known queries and annotations.

1. Switch result/current frame/view without corrupting model context or selection IDs; compare supported presentation settings.
2. Probes/extrema/annotations report physical values and units at the correct source IDs, independently of visual scale.
3. Verify animation frame sequence/timing state, clipping/explode/transforms, capture and reconnect/context-loss recovery.

Implemented durable multi-result sets (add/activate/rename/delete without mutating model revision or selection IDs, cross-owner 404 isolation, restart survival), 3 view modes & 5 color maps (CoolToWarm/Rainbow/Viridis/Plasma/Grayscale), display-only custom legend clamping preserving physical probe/annotation values, undeformed wireframe ghost overlay, interactive section cut plane, PrePoMax-bounded exploded view with refusal validation, exact 4x4 Symmetry/LinearPattern/CircularPattern result transformations, persistent 3D annotations + Auto Min/Max callouts, frame/scale/complex-phase animation player, 1x-4x opaque & transparent RGBA PNG capture, and live WebGL context-loss recovery banner & viewport rebuild. Verified in MeshIO.Characterization, Vitest (149/149), live HTTP + CalculiX (25/25), and Chromium WebGL2 Playwright. Desktop-oracle differential runs and section-cut solid interior cap generation remain open.

Implementation: [M09_ADVANCED_POST_PROCESSING.md](M09_ADVANCED_POST_PROCESSING.md), [PostProcessingState.cs](../portable/PrePoMax.Persistence/PostProcessingState.cs), [DurableProjectStore.cs](../portable/PrePoMax.Application/DurableProjectStore.cs), [ProjectAdvancedPostProcessing.cs](../portable/PrePoMax.Application/ProjectAdvancedPostProcessing.cs), [ProjectScene.cs](../portable/PrePoMax.Application/ProjectScene.cs), [RendererHost.cs](../portable/PrePoMax.Application/RendererHost.cs), [Workspace.cs](../portable/PrePoMax.Web/Workspace.cs), [Program.cs](../portable/PrePoMax.Web/Program.cs), [vtkSceneView.ts](../prototypes/VtkJsStreaming/src/client/src/vtkSceneView.ts), [advancedPostEditor.ts](../prototypes/VtkJsStreaming/src/client/src/advancedPostEditor.ts), [advancedPostEditor.test.ts](../prototypes/VtkJsStreaming/src/client/src/advancedPostEditor.test.ts), [workspace.ts](../prototypes/VtkJsStreaming/src/client/src/workspace.ts), [workspace.css](../prototypes/VtkJsStreaming/src/client/src/workspace.css), [workspace.html](../prototypes/VtkJsStreaming/src/client/workspace.html), [m09-advanced-post.spec.mts](../prototypes/VtkJsStreaming/tests/web-workspace/m09-advanced-post.spec.mts), [test-m09-advanced-post.py](../scripts/test-m09-advanced-post.py).

Evidence: [REPORT.md](evidence/M09-advanced-post-2026-12-01/REPORT.md), [summary.json](evidence/M09-advanced-post-2026-12-01/summary.json).

## M10 — Composites and material orientation workflows

Milestone prerequisites: M08, M09. Status: **in_progress**.

### M10-T01 — Composite sections, parameters and orientations

Status: **in_progress**. Policy: `exact-domain`. Reference mode: `desktop`.

References: [Test_Model_Composite_Sections.py](../../../../APIs/Python/Test_Scripts/Test_Model_Composite_Sections.py), [Test_Model_Composite_Parameters.py](../../../../APIs/Python/Test_Scripts/Test_Model_Composite_Parameters.py), [Test_Model_Material_Orientations.py](../../../../APIs/Python/Test_Scripts/Test_Model_Material_Orientations.py).

Fixtures: composite_shells.inp: flat/inclined/cylindrical parts, symmetric and parameter-driven laminates.

1. Match layer material/thickness/angle/order/symmetry, orientation axes and parameter regeneration.
2. Compare exported ply/orientation keywords and element grouping against the reference; preserve definitions across unrelated edits and reopen.
3. Unsupported values and invalid orientation/region combinations fail before recording.

Implemented orthotropic ElasticLamina (nu23 & Cholesky stability checks), CompositeStrength (F12 in (-1,1)), 2D shell S3/S6/S4/S4R/S8/S8R import & formulation switching, ShellSection & CompositeShellSection ([thickness, material, angle] with =Param equations, Symmetric mirroring, Offset, S8R/S6 enforcement, exact sandwich mass & missing-density warnings), MaterialOrientation lifecycle (overlap precedence, active/inactive, screen-scaled 3D fiber/transverse glyphs), model Parameters + invariant-culture .pmp/inline batch regeneration, and backward-compatible schema v37/v38 persistence. Verified across MeshIO.Characterization (4,838 checks en-US & it_IT.UTF-8, 4,728 CI-safe), live HTTP + CalculiX (test-m10-composites.py), and Chromium WebGL2 (m10-composites.spec.mts). Desktop-oracle differential runs remain open.

Implementation: [M10_COMPOSITES_ORIENTATIONS.md](M10_COMPOSITES_ORIENTATIONS.md), [ElasticLamina.cs](../CaeModel/Materials/ElasticLamina.cs), [CompositeStrength.cs](../CaeModel/Materials/CompositeStrength.cs), [ShellSection.cs](../CaeModel/Sections/ShellSection.cs), [CompositeShellSection.cs](../CaeModel/Sections/CompositeShellSection.cs), [CompositeLayer.cs](../CaeModel/Sections/CompositeLayer.cs), [MaterialOrientation.cs](../CaeModel/Orientations/MaterialOrientation.cs), [StaticModelMetadata.cs](../portable/PrePoMax.Persistence/StaticModelMetadata.cs), [InpMeshImport.cs](../portable/PrePoMax.Application/InpMeshImport.cs), [ProjectComposites.cs](../portable/PrePoMax.Application/ProjectComposites.cs), [ProjectModelTree.cs](../portable/PrePoMax.Application/ProjectModelTree.cs), [Workspace.cs](../portable/PrePoMax.Web/Workspace.cs), [Program.cs](../portable/PrePoMax.Web/Program.cs), [M10CompositeChecks.cs](../portable/tests/MeshIO.Characterization/M10CompositeChecks.cs), [compositeEditor.ts](../prototypes/VtkJsStreaming/src/client/src/compositeEditor.ts), [m10-composites.spec.mts](../prototypes/VtkJsStreaming/tests/web-workspace/m10-composites.spec.mts), [test-m10-composites.py](../scripts/test-m10-composites.py).

Evidence: [REPORT.md](evidence/M10-composites-2026-12-02/REPORT.md), [summary.json](evidence/M10-composites-2026-12-02/summary.json).

### M10-T02 — Ply stresses, shell transforms and failure criteria

Status: **in_progress**. Policy: `composite-source-tolerances`. Reference mode: `desktop`.

References: [Test_Result_Composite.py](../../../../APIs/Python/Test_Scripts/Test_Result_Composite.py).

Fixtures: The exact [0/90]s laminate and strength constants from Test_Result_Composite.py.

1. Keep layer-specific result sets, component units and material-axis values.
2. Reuse source stress bounds: S11 error <=1% of expected+0.05 and S22 error <=3%+0.05; keep the source principal-stress checks.
3. Reuse source MaxStress/TsaiWu/Hashin formulas and index tolerance 1e-4, TsaiWu reserve-factor relative bound 1e-3; preserve mode, NaN and missing-direction cases.
4. Compare identical saved result artifacts first, then independently solved matched inputs.

Implemented expanded CalculiX shell/composite FRD ply mapping (Section_LAYER-1..N element sets and Part_Layer-1..N result parts), ResultFieldOutputMaterialAxes (PLY S11/S22/S12/etc.), ResultFieldOutputShellPlaneStress (PLANE S1/S2/TAU_MAX/ANGLE in degrees preserving 0/90/NaN), ResultFieldOutputCompositeFailure (MaxStress, TsaiHill, TsaiWu, Hashin -> FAILURE_INDEX, RESERVE_FACTOR, MODE, NaN on shells lacking CompositeStrength), durable PostProcessingState.Criterion persistence, CSV per-component units, and browser Composite Ply Layers Solo isolation. Verified against real CalculiX 2.21 [0/90]s laminate fixture matching Test_Result_Composite.py tolerances across MeshIO.Characterization, live HTTP (test-m10-composites.py), and Chromium WebGL2 (m10-composites.spec.mts). Automated desktop-oracle differential comparison remains open.

Implementation: [M10_COMPOSITES_ORIENTATIONS.md](M10_COMPOSITES_ORIENTATIONS.md), [ResultFieldOutputMaterialAxes.cs](../CaeResults/FieldOutput/ResultFieldOutputMaterialAxes.cs), [ResultFieldOutputShellPlaneStress.cs](../CaeResults/FieldOutput/ResultFieldOutputShellPlaneStress.cs), [ResultFieldOutputCompositeFailure.cs](../CaeResults/FieldOutput/ResultFieldOutputCompositeFailure.cs), [PostProcessingState.cs](../portable/PrePoMax.Persistence/PostProcessingState.cs), [ProjectResults.cs](../portable/PrePoMax.Application/ProjectResults.cs), [ProjectAdvancedPostProcessing.cs](../portable/PrePoMax.Application/ProjectAdvancedPostProcessing.cs), [Workspace.cs](../portable/PrePoMax.Web/Workspace.cs), [Program.cs](../portable/PrePoMax.Web/Program.cs), [M10CompositeChecks.cs](../portable/tests/MeshIO.Characterization/M10CompositeChecks.cs), [advancedPostEditor.ts](../prototypes/VtkJsStreaming/src/client/src/advancedPostEditor.ts), [m10-composites.spec.mts](../prototypes/VtkJsStreaming/tests/web-workspace/m10-composites.spec.mts), [test-m10-composites.py](../scripts/test-m10-composites.py).

Evidence: [REPORT.md](evidence/M10-composites-2026-12-02/REPORT.md), [summary.json](evidence/M10-composites-2026-12-02/summary.json).

### M10-T03 — GUI-only composite mapping/modeler operations

Status: **in_progress**. Policy: `geometry-visual`. Reference mode: `desktop`.

References: [CaeModel.csproj](../../../../macOS/CaeModel/CaeModel.csproj), [CompositeLayup.cs](../../../../CaeModel/Composite/CompositeLayup.cs), [DiscreteOrientationsXmlReader.cs](../../../../CaeModel/Composite/DiscreteOrientationsXmlReader.cs), [Audit_API_Coverage.py](../../../../APIs/Python/Test_Scripts/Audit_API_Coverage.py).

Fixtures: Minimal layer/mapping/rosette/drape/discrete-orientation fixtures created during baseline capture.

Additional completion prerequisites: M07.

1. Enumerate actual GUI-only commands omitted/refused by the Python surface and capture reference snapshots through a read-only desktop extractor.
2. Match the implemented CAD/mesh orientation/mapping operations and persisted layer/material assignments.
3. Do not count Python API coverage as coverage of the whole composite modeler; missing fixtures/extractors remain open.

Ported DiscreteOrientationsXmlReader with XXE refusal, nearest-stacking-point zoning + GlobalRosette/MaterialRefDir mapping onto shell elements, interactive browser layup builder, and an explicit web/API GUI-only command parity inventory (ProjectComposites.GuiOnlyInventory) surfaced in the UI. HDF5/ANSYS ACP drape import, CATIA CPD CAD rosette projection, and a read-only desktop extractor for differential qualification remain deferred_gui_only / open.

Implementation: [M10_COMPOSITES_ORIENTATIONS.md](M10_COMPOSITES_ORIENTATIONS.md), [DiscreteOrientationsXmlReader.cs](../CaeModel/Composite/DiscreteOrientationsXmlReader.cs), [ProjectComposites.cs](../portable/PrePoMax.Application/ProjectComposites.cs), [Program.cs](../portable/PrePoMax.Web/Program.cs), [M10CompositeChecks.cs](../portable/tests/MeshIO.Characterization/M10CompositeChecks.cs), [compositeEditor.ts](../prototypes/VtkJsStreaming/src/client/src/compositeEditor.ts), [m10-composites.spec.mts](../prototypes/VtkJsStreaming/tests/web-workspace/m10-composites.spec.mts), [test-m10-composites.py](../scripts/test-m10-composites.py).

Evidence: [REPORT.md](evidence/M10-composites-2026-12-02/REPORT.md), [summary.json](evidence/M10-composites-2026-12-02/summary.json).

### M10-T04 — Composite Code_Aster handoff and numerical comparison

Status: **in_progress**. Policy: `native-numerical`. Reference mode: `mixed`.

References: [Dockerfile](../../../../macOS/Native/CodeAster/Dockerfile), [build.sh](../../../../macOS/Native/CodeAster/build.sh), [Test_Result_Composite.py](../../../../APIs/Python/Test_Scripts/Test_Result_Composite.py).

Fixtures: Source-supported true layered-shell model and qualified Code_Aster environment; matching CalculiX ply model for a physically comparable case.

1. Compare supported layered-shell definitions, material axes, solver handoff and FRD displacement/stress/failure-index/reserve-factor/critical-ply fields with desktop Code_Aster output.
2. Use same-backend same-input comparison first; define an analytic/laminate expected value and its tolerance before comparing different element formulations.
3. Create the missing Code_Aster oracle fixture; a Docker image build or a successful FRD conversion is not numerical evidence.

Implemented layered-shell Code_Aster handoff ZIP export (ProjectSolverAdapters.cs -> /api/workspace/download/code-aster) emitting analysis.comm (MODELISATION='DKT', ELAS_ORTH, DEFI_COMPOSITE, AFFE_CARA_ELEM COQUE/VECTEUR/COQUE_NCOU, MECA_STATIQUE), Gmsh MSH 2.2 mesh.msh with shell orientation and BC node groups, model.inp, and manifest.json honestly reporting blocked_unavailable / unqualified_handoff_only. Live run_aster execution and numerical qualification against desktop Code_Aster and CalculiX remain open.

Implementation: [M10_COMPOSITES_ORIENTATIONS.md](M10_COMPOSITES_ORIENTATIONS.md), [ProjectSolverAdapters.cs](../portable/PrePoMax.Application/ProjectSolverAdapters.cs), [Workspace.cs](../portable/PrePoMax.Web/Workspace.cs), [Program.cs](../portable/PrePoMax.Web/Program.cs), [M10CompositeChecks.cs](../portable/tests/MeshIO.Characterization/M10CompositeChecks.cs), [compositeEditor.ts](../prototypes/VtkJsStreaming/src/client/src/compositeEditor.ts), [test-m10-composites.py](../scripts/test-m10-composites.py).

Evidence: [REPORT.md](evidence/M10-composites-2026-12-02/REPORT.md), [summary.json](evidence/M10-composites-2026-12-02/summary.json).

## M11 — User plugin platform, AI/MCP harness, and custom mechanical/result tools

Milestone prerequisites: M04, M05, M06. Status: **in_progress**.

### M11-T01 — Cylinder lifecycle and SRSuntour mesh generation

Status: **planned**. Policy: `native-numerical`. Reference mode: `desktop`.

References: [verify-cylinders.py](../../../../macOS/verify-cylinders.py), [verify-srsuntour.py](../../../../macOS/verify-srsuntour.py), [verify-chamfer-model.py](../../../../macOS/verify-chamfer-model.py), [Test_Custom_Feature_API.py](../../../../APIs/Python/Test_Scripts/Test_Custom_Feature_API.py).

Fixtures: Generated linear/quadratic hex/wedge meshes, rotated/reversed axes, radial layers and a separately consented real-model copy.

Additional completion prerequisites: M07.

1. Match cylinder JSON/properties and lifecycle; extrusion/sweep/chamfer topology, dimensions, part IDs and source-bound mappings.
2. Repeat/update preserves customized ties/contacts/sections, creates no duplicate mappings/orphans and leaves unrelated cylinders unchanged.
3. Retain source geometry tolerances and native solve checks; sweep/CAD branches also require M07.

Real private models are supplemental fixtures; no checked-in private file or workstation-specific solver path is required for the small deterministic suite.

Evidence: none recorded.

### M11-T02 — Pressure-dependent springs

Status: **planned**. Policy: `native-numerical`. Reference mode: `desktop`.

References: [verify-pressure-springs.py](../../../../macOS/verify-pressure-springs.py).

Fixtures: Source CPRESS cases including first-step/last-increment, master/slave side, zero/negative/large pressures and dense/sparse pairing.

1. Match projected node pairing and the four pressure laws; generated SPRING2 degrees/connectivity and sum of stiffnesses match.
2. Retain source stiffness weight tolerance rel=1e-8, abs=1e-8; the native fixture gives U3=0.5 and 1/6 for K=200 and 600.
3. Missing source FRD/invalid edit/export preserves permanent sets/model; referenced artifact, PMX, undo and journal survive relocation.

Evidence: none recorded.

### M11-T03 — Individual stress colors and local extrema

Status: **planned**. Policy: `field-numerical-visual`. Reference mode: `desktop`.

References: [verify-individual-colors.py](../../../../macOS/verify-individual-colors.py), [verify-custom-features.py](../../../../macOS/verify-custom-features.py).

Fixtures: Shared-node/shared-part multi-material stress result, per-component ranges, plateaus and hidden parts.

1. Match individual range assignment/conflict rejection, unassigned gray and 0–100% legend while physical values remain unchanged.
2. Persist modes/ranges across components/increments/reopen; verify actual pixels on a recorded physical GPU before visual qualification.
3. Local extrema match connected-threshold regions, lowest-ID plateau tie-break, tolerance, count limit and visible-part filtering.

Evidence: none recorded.

### M11-T04 — Standalone spring/result transformations and FRD export

Status: **planned**. Policy: `field-numerical-visual`. Reference mode: `desktop`.

References: [verify-file-tools.py](../../../../macOS/verify-file-tools.py), [verify-result-springs.py](../../../../macOS/verify-result-springs.py).

Fixtures: Temporary INP spring fixtures and FRD continuation/missing-component/multiple-step cases from the verification sources.

1. Match generated spring pairing/stiffness and result transformations; preserve unrelated keywords/records and units.
2. Validate missing/truncated/incompatible inputs and export source/step/component options without corrupting originals.
3. Exported FRD reopens in both hosts with matching physical values, connectivity and frame names.

Evidence: none recorded.

### M11-T05 — Contact virtual friction and automatic pressure weighting

Status: **planned**. Policy: `native-numerical`. Reference mode: `desktop`.

References: [verify-virtual-friction.py](../../../../macOS/verify-virtual-friction.py), [verify-automatic-virtual-friction.py](../../../../macOS/verify-automatic-virtual-friction.py), [VirtualFrictionSettings.cs](../../../../CaeModel/Contact/VirtualFrictionSettings.cs), [VirtualFrictionExportContext.cs](../../../../CaeModel/Contact/VirtualFrictionExportContext.cs), [VirtualFrictionPairing.cs](../../../../CaeModel/Contact/VirtualFrictionPairing.cs), [CalculixFileWriter.VirtualFriction.cs](../../../../CaeModel/FileInOut/Output/Calculix/CalculixFileWriter.VirtualFriction.cs), [CaeModel.csproj](../../../../macOS/CaeModel/CaeModel.csproj).

Fixtures: Temporary contact/mesh fixtures generated by verify-virtual-friction.py; explicitly supplied interference PMX and qualified solver for the automatic two-pass case.

1. Preserve all virtual-friction settings across save/reopen and rename/reference operations or explicitly refuse unsupported content before publication.
2. Match the deterministic pairing, stiffness conventions, direction handling and solver results checked by the original scripts.
3. Automatic pressure weighting and asynchronous two-pass execution match the original validator; no private PMX is read implicitly.

Added to the current inventory on 2026-11-09 after these reference features appeared since M00. The dated M00 baseline and current material-identity slice do not qualify them.

Evidence: none recorded.

### M11-T06 — Assembly naming, sweeps, bearing contacts and steerer preload

Status: **planned**. Policy: `native-numerical`. Reference mode: `desktop`.

References: [verify-assembly-names.py](../../../../macOS/verify-assembly-names.py), [verify-assembly-sweeps.py](../../../../macOS/verify-assembly-sweeps.py), [verify-bearing-contacts.py](../../../../macOS/verify-bearing-contacts.py), [verify-steerer-preload.py](../../../../macOS/verify-steerer-preload.py).

Fixtures: Disposable generated profiles/bearings with repeated imports and tilted-axis placement; an explicitly selected preload model and qualified native tools where required.

Additional completion prerequisites: M07, M08.

1. Generated geometry/mesh placement and names match the original validators, including paired spacing and tilted axes.
2. Bearing-contact creation preserves references, repeat behavior and collision/failure handling.
3. Steerer-preload inputs, history/PMX state, pairing and CalculiX response match the reference; no private model is opened implicitly.

Current reference inventory extension 2026-11-16. These four validators were not executed or qualified by the node-set slice.

Evidence: none recorded.

### M11-T07 — User plugin platform, PrePoMax + CalculiX MCP harness, and AI provider integrations

Status: **in_progress**. Policy: `exact-domain`. Reference mode: `web_only`.

References: [test-m11-plugins-mcp.py](../scripts/test-m11-plugins-mcp.py).

Fixtures: composite_shells.inp, starter declarative/Python SDK plugins, scoped PAT MCP client calls, and coding-agent integration bundles.

1. Durable plugins, scoped SHA-256 PATs, and AES-256-GCM encrypted BYOK AI connections survive restarts and enforce strict multi-owner isolation.
2. Sandboxed Python plugins execute via the prepomax SDK bridge while blocking forbidden imports/calls (subprocess, socket, open) and undeclared tool permissions.
3. Streamable HTTP MCP server exposes 21 specialized Online PrePoMax + CalculiX tools with scope enforcement and immediate revocation.

Strategic M11 platform track enabling user-created automated workflows and experimental plugins instead of hardcoding bespoke tools like SRSuntour (M11-T01..T06 remain deferred). Verified across MeshIO.Characterization (4,900 checks en-US & it_IT.UTF-8, 4,790 CI-safe), Vitest (158/158), live HTTP+MCP+Sandbox (test-m11-plugins-mcp.py, 30/30), and Chromium WebGL2 (m11-plugins-ai.spec.mts + M08/M09/M10 regressions). Live remote cloud API runs against commercial keys and container-level multi-tenant Python sandboxing remain open.

Implementation: [M11_PLUGIN_AI_MCP_PLATFORM.md](M11_PLUGIN_AI_MCP_PLATFORM.md), [DurablePluginStore.cs](../portable/PrePoMax.Application/DurablePluginStore.cs), [CalculixDomainHarness.cs](../portable/PrePoMax.Application/CalculixDomainHarness.cs), [PluginExecutionEngine.cs](../portable/PrePoMax.Application/PluginExecutionEngine.cs), [WorkspaceMcpServer.cs](../portable/PrePoMax.Web/WorkspaceMcpServer.cs), [AgentIntegrationBundles.cs](../portable/PrePoMax.Web/AgentIntegrationBundles.cs), [AiAssistantHarness.cs](../portable/PrePoMax.Web/AiAssistantHarness.cs), [LocalAgentCliRunner.cs](../portable/PrePoMax.Web/LocalAgentCliRunner.cs), [WorkspaceStore.cs](../portable/PrePoMax.Web/WorkspaceStore.cs), [Program.cs](../portable/PrePoMax.Web/Program.cs), [M11PluginMcpChecks.cs](../portable/tests/MeshIO.Characterization/M11PluginMcpChecks.cs), [pluginAiEditor.ts](../prototypes/VtkJsStreaming/src/client/src/pluginAiEditor.ts), [pluginAiEditor.test.ts](../prototypes/VtkJsStreaming/src/client/src/pluginAiEditor.test.ts), [m11-plugins-ai.spec.mts](../prototypes/VtkJsStreaming/tests/web-workspace/m11-plugins-ai.spec.mts), [test-m11-plugins-mcp.py](../scripts/test-m11-plugins-mcp.py).

Evidence: [REPORT.md](evidence/M11-plugins-mcp-2026-12-02/REPORT.md), [summary.json](evidence/M11-plugins-mcp-2026-12-02/summary.json).

## M12 — Fatigue workspace and calculation handoff

Milestone prerequisites: M09. Status: **in_progress**.

### M12-T01 — Fatigue setup, load histories and portable package

Status: **in_progress**. Policy: `exact-domain`. Reference mode: `desktop`.

References: [Test_Custom_Feature_API.py](../../../../APIs/Python/Test_Scripts/Test_Custom_Feature_API.py), [verify-custom-features.py](../../../../macOS/verify-custom-features.py).

Fixtures: Source load-file formats and generated histories, result-step associations, SN settings and moved package.

1. Match copy-on-edit/cancel behavior, load generation/import/repetitions and persisted setup.
2. Reject wrong-mesh/missing-stress inputs; keep original stress-result association across repeated fatigue runs.
3. Package handoff JSON/manifest/INP/FRDs/loads/runner survives relocation and includes all required managed artifacts.

Implemented and verified in Linux/Web (copy-on-edit/cancel, CSV & generated load histories, reductions & FFT, 6 S-N presets + owner CRUD, per-part node_sn_ids.bin, wrong-mesh & missing-STRESS refusal, preserved STRESS source across repeated runs, and relocatable Unicode package export & execution). Retained as in_progress pending live side-by-side desktop-oracle comparison run.

Implementation: [CaeResults.csproj](../portable/CaeResults/CaeResults.csproj), [ProjectFatigue.cs](../portable/PrePoMax.Application/ProjectFatigue.cs), [FatigueJobManager.cs](../portable/PrePoMax.Web/FatigueJobManager.cs), [Workspace.cs](../portable/PrePoMax.Web/Workspace.cs), [WorkspaceStore.cs](../portable/PrePoMax.Web/WorkspaceStore.cs), [Program.cs](../portable/PrePoMax.Web/Program.cs), [fatigueEditor.ts](../prototypes/VtkJsStreaming/src/client/src/fatigueEditor.ts), [workspace.ts](../prototypes/VtkJsStreaming/src/client/src/workspace.ts), [workspace.html](../prototypes/VtkJsStreaming/src/client/workspace.html), [M12FatigueChecks.cs](../portable/tests/MeshIO.Characterization/M12FatigueChecks.cs), [fatigueEditor.test.ts](../prototypes/VtkJsStreaming/src/client/src/fatigueEditor.test.ts), [test-m12-fatigue.py](../scripts/test-m12-fatigue.py), [m12-fatigue.spec.mts](../prototypes/VtkJsStreaming/tests/web-workspace/m12-fatigue.spec.mts).

Evidence: [M12_FATIGUE_ANALYSIS.md](M12_FATIGUE_ANALYSIS.md), [REPORT.md](evidence/M12-fatigue-2026-12-02/REPORT.md), [summary.json](evidence/M12-fatigue-2026-12-02/summary.json).

### M12-T02 — Fatigue numerical CPU behavior

Status: **in_progress**. Policy: `fatigue-source-tolerances`. Reference mode: `desktop`.

References: [verify-fatigue-backend.py](../../../../macOS/verify-fatigue-backend.py).

Fixtures: Exact NumPy fatigue fixtures: independent load cases, fast/general path, critical planes, batch-size and input refusals.

1. Reuse all source unittest expectations, including accumulated damage 15e-6, cycle count 15 and life 1e6 in the repeated-case fixture.
2. Keep fast/general comparison rtol=1e-9, atol=1e-10 and source per-test tighter/default bounds; compare every result field, not damage alone.
3. Match physical-plane damage accumulation before choosing the governing plane and validate scaling/batch independence.

Bundled prepomax_fatigue_cuda_runner.py and fatlab/ shims verified byte-identical to upstream; all 30/30 upstream verify-fatigue-backend.py tests (24 FatigueBackendChecks + 5 FatlabEngineParity + 1 OctaveFatlabDriverIntegration) plus live hosted two-step Python CPU and FATLAB (Octave) checks pass at exact upstream tolerances (rtol=1e-9, atol=1e-10). Retained as in_progress pending live desktop-oracle side-by-side comparison archive.

Implementation: [prepomax_fatigue_cuda_runner.py](../portable/PrePoMax.Web/ExternalTools/Fatigue/prepomax_fatigue_cuda_runner.py), [run_prepomax_fatlab.m](../portable/PrePoMax.Web/ExternalTools/Fatigue/fatlab/run_prepomax_fatlab.m), [ProjectFatigue.cs](../portable/PrePoMax.Application/ProjectFatigue.cs), [test-m12-fatigue.py](../scripts/test-m12-fatigue.py).

Evidence: [M12_FATIGUE_ANALYSIS.md](M12_FATIGUE_ANALYSIS.md), [REPORT.md](evidence/M12-fatigue-2026-12-02/REPORT.md), [summary.json](evidence/M12-fatigue-2026-12-02/summary.json).

### M12-T03 — Fatigue execution handoff and conditional backends

Status: **in_progress**. Policy: `native-numerical`. Reference mode: `desktop`.

References: [verify-custom-features.py](../../../../macOS/verify-custom-features.py), [verify-fatigue-backend.py](../../../../macOS/verify-fatigue-backend.py).

Fixtures: Portable CPU package, CUDA-unavailable environment, controlled cancellation and separately available CUDA/MATLAB/Runtime backends.

1. CPU completion/progress/cancel/result import matches reference semantics; CUDA absence reports the same CPU fallback explicitly.
2. For a backend without reference numerical qualification, retain unqualified status until both desktop and web-handoff numerical fixtures run on the required environment.
3. Never equate an installed launcher or successful package export with CUDA/MATLAB/FATLAB numerical parity.

Controlled hosted Python CPU and FATLAB (GNU Octave) execution, FATIGUE_PROGRESS tracking, cancellation, FATIGUE FRD 3D WebGL2 import, and explicit CUDA-unavailable -> NumPy/CPU fallback reporting are verified. Python CUDA and FATLAB (MATLAB) retain explicit unqualified status until run on real CuPy/CUDA GPU and licensed MATLAB reference environments.

Implementation: [FatigueJobManager.cs](../portable/PrePoMax.Web/FatigueJobManager.cs), [Program.cs](../portable/PrePoMax.Web/Program.cs), [fatigueEditor.ts](../prototypes/VtkJsStreaming/src/client/src/fatigueEditor.ts), [test-m12-fatigue.py](../scripts/test-m12-fatigue.py), [m12-fatigue.spec.mts](../prototypes/VtkJsStreaming/tests/web-workspace/m12-fatigue.spec.mts).

Evidence: [M12_FATIGUE_ANALYSIS.md](M12_FATIGUE_ANALYSIS.md), [REPORT.md](evidence/M12-fatigue-2026-12-02/REPORT.md), [summary.json](evidence/M12-fatigue-2026-12-02/summary.json).

## M13 — Python/API, journal and automation parity

Milestone prerequisites: M01. Status: **in_progress**.

### M13-T01 — Public Python/API validation and readback

Status: **in_progress**. Policy: `exact-domain`. Reference mode: `desktop`.

References: [Test_Api_Enum_Vocabulary.py](../../../../APIs/Python/Test_Scripts/Test_Api_Enum_Vocabulary.py), [Test_Api_Keyword_Arguments.py](../../../../APIs/Python/Test_Scripts/Test_Api_Keyword_Arguments.py), [Test_Api_Session_Rules.py](../../../../APIs/Python/Test_Scripts/Test_Api_Session_Rules.py), [Audit_API_Documentation.py](../../../../APIs/Python/Test_Scripts/Audit_API_Documentation.py), [Audit_API_Coverage.py](../../../../APIs/Python/Test_Scripts/Audit_API_Coverage.py).

Fixtures: Every API signature/enum case in the sources; invalid names/types/numbers/options and replacement defaults.

Additional completion prerequisites: M08, M09, M10, M11, M12.

1. Match vocabulary, expressions, return-shape/unit conventions and refusal behavior; preserve unspecified properties.
2. Unknown keywords/types/invalid numeric values cannot mutate or record commands.
3. Run the source API unchanged when the hosted Python adapter is available; any temporary semantic HTTP adapter is explicitly recorded rather than called unchanged-script parity.

Implemented hosted Python pmx SDK semantic adapter (prepomax_pmx_sdk.py over StdioBridge and /api/automation/rpc) with 23 canonical enum vocabularies, 50 documented methods, strict @strict_api keyword/type/finite validation (difflib suggestions, preserved inspect.signature, zero mutation on refusal, clean PythonAPIException without .NET stack traces), IntList.contains() validation, ModelProperties.NumberOfCycles persistence, and managed work_directory confinement. Explicitly recorded as hosted semantic adapter rather than in-process CLR pythonnet unchanged-script parity; retained as in_progress pending M14 cross-host desktop-oracle runs.

Implementation: [ProjectAutomation.cs](../portable/PrePoMax.Application/ProjectAutomation.cs), [StaticModelMetadata.cs](../portable/PrePoMax.Persistence/StaticModelMetadata.cs), [prepomax_pmx_sdk.py](../portable/PrePoMax.Web/ExternalTools/PythonApi/prepomax_pmx_sdk.py), [AutomationExecutionManager.cs](../portable/PrePoMax.Web/AutomationExecutionManager.cs), [journalAutomationEditor.ts](../prototypes/VtkJsStreaming/src/client/src/journalAutomationEditor.ts).

Evidence: [M13_PYTHON_API_JOURNALS_AUTOMATION.md](M13_PYTHON_API_JOURNALS_AUTOMATION.md), [REPORT.md](evidence/M13-python-automation-2026-12-03/REPORT.md), [summary.json](evidence/M13-python-automation-2026-12-03/summary.json).

### M13-T02 — Recorded scripts, command journals and regeneration

Status: **in_progress**. Policy: `exact-domain`. Reference mode: `desktop`.

References: [Test_Rpc_Live_Session.py](../../../../APIs/Python/Test_Scripts/Test_Rpc_Live_Session.py), [Test_Journal_Mesh_Setup.py](../../../../APIs/Python/Test_Scripts/Test_Journal_Mesh_Setup.py), [Test_Record_And_Run_History_Output.py](../../../../APIs/Python/Test_Scripts/Test_Record_And_Run_History_Output.py), [Test_Batch_Run.py](../../../../APIs/Python/Test_Scripts/Test_Batch_Run.py), [Test_Prompt_Refused.py](../../../../APIs/Python/Test_Scripts/Test_Prompt_Refused.py).

Fixtures: Successful and partial-failure scripts, import/generated-output dependencies, undo branches, meshing and derived histories.

Additional completion prerequisites: M07, M09.

1. Match command suppression/record-and-run, current-history selection and independent replay; compare resulting model/export and result definitions.
2. Preserve each declared expected exit/report condition, including batch errors 3/4/7 and strict-prompt refusal 5.
3. Replay paths use managed artifact/work directories; existing unrelated files are not overwritten, and recorded scripts keep their documented scope/import rules.

Implemented durable per-project DurableProjectJournalStore synced with Workspace Undo/Redo branches, recordScript inner-command suppression & local-function isolation (def _recorded_script_N():), partial-failure vs no-op recording, byte-identical normalized CalculiX .inp journal replay onto fresh projects, regeneration with pmx.is_rerun=True, derived history outputs & case-insensitive replace_from_table parity, and exact unattended exit codes (0 Ok, 3 ScriptError, 4 TimedOut, 5 PromptRefused with Warning/OKCancel/refused=True, 7 Cancelled). Verified via 5,050 .NET checks, 34/34 live M13 HTTP E2E checks, and Chromium WebGL2 Playwright; retained as in_progress pending M14 cross-host desktop-oracle runs.

Implementation: [ProjectAutomation.cs](../portable/PrePoMax.Application/ProjectAutomation.cs), [AutomationExecutionManager.cs](../portable/PrePoMax.Web/AutomationExecutionManager.cs), [Workspace.cs](../portable/PrePoMax.Web/Workspace.cs), [Program.cs](../portable/PrePoMax.Web/Program.cs), [journalAutomationEditor.ts](../prototypes/VtkJsStreaming/src/client/src/journalAutomationEditor.ts), [M13AutomationJournalChecks.cs](../portable/tests/MeshIO.Characterization/M13AutomationJournalChecks.cs), [test-m13-python-automation.py](../scripts/test-m13-python-automation.py), [m13-python-journal.spec.mts](../prototypes/VtkJsStreaming/tests/web-workspace/m13-python-journal.spec.mts).

Evidence: [M13_PYTHON_API_JOURNALS_AUTOMATION.md](M13_PYTHON_API_JOURNALS_AUTOMATION.md), [REPORT.md](evidence/M13-python-automation-2026-12-03/REPORT.md), [summary.json](evidence/M13-python-automation-2026-12-03/summary.json).

### M13-T03 — Automation transports and hosted execution permissions

Status: **in_progress**. Policy: `exact-domain`. Reference mode: `mixed`.

References: [Test_Rpc_Server.py](../../../../APIs/Python/Test_Scripts/Test_Rpc_Server.py), [Test_Rpc_Live_Session.py](../../../../APIs/Python/Test_Scripts/Test_Rpc_Live_Session.py), [Test_Mcp_Http.py](../../../../APIs/Python/Test_Scripts/Test_Mcp_Http.py), [Test_Mcp_Workflow.py](../../../../APIs/Python/Test_Scripts/Test_Mcp_Workflow.py).

Fixtures: Source RPC/MCP client workflows and read-only/refused/expired access, plus two hosted project owners.

Additional completion prerequisites: M06, M02.

1. Keep operation capability/read-only/discard/conflict semantics even when desktop pipes are replaced by hosted transport.
2. Agent/UI operations use the same domain commands and journal identity; audit endpoint/protocol error and handshake behavior.
3. Python/native execution runs only inside the defined owned artifact/resource boundary; an arbitrary project upload cannot execute server code.
4. Mark native job branches planned until an explicit later execution adapter is available; the R1 external-solver handoff remains valid.

Transport-specific desktop named pipes are replaced by hosted HTTP JSON-RPC 2.0 (/api/automation/rpc) and Streamable HTTP MCP (/api/mcp, 25 tools including automation_describe_api, journal_get, journal_export_python, python_exec) with Bearer PAT and session cookie auth. Preserves exclusive -32001 BUSY locking, -32602 INVALID_PARAMS, requestTimeoutSeconds async handoff/wait/cancel, readOnly lock across concurrent status calls, head+tail bounded stdout truncation, AST sandbox security blocking subprocess/network escapes, zero auto-execution on upload, unified UI/Python/MCP journal identity, multi-owner isolation, and full restart durability. Retained as in_progress pending M14 integrated cross-host qualification.

Implementation: [AutomationExecutionManager.cs](../portable/PrePoMax.Web/AutomationExecutionManager.cs), [WorkspaceMcpServer.cs](../portable/PrePoMax.Web/WorkspaceMcpServer.cs), [WorkspaceStore.cs](../portable/PrePoMax.Web/WorkspaceStore.cs), [Program.cs](../portable/PrePoMax.Web/Program.cs), [prepomax_pmx_sdk.py](../portable/PrePoMax.Web/ExternalTools/PythonApi/prepomax_pmx_sdk.py), [pluginAiEditor.ts](../prototypes/VtkJsStreaming/src/client/src/pluginAiEditor.ts), [test-m13-python-automation.py](../scripts/test-m13-python-automation.py).

Evidence: [M13_PYTHON_API_JOURNALS_AUTOMATION.md](M13_PYTHON_API_JOURNALS_AUTOMATION.md), [REPORT.md](evidence/M13-python-automation-2026-12-03/REPORT.md), [summary.json](evidence/M13-python-automation-2026-12-03/summary.json).

## M14 — Integrated Prepomac parity and production qualification

Milestone prerequisites: M02, M07, M08, M09, M10, M11, M12, M13. Status: **in_progress**.

### M14-T01 — Whole-project cross-host regression and restore

Status: **in_progress**. Policy: `native-numerical`. Reference mode: `desktop`.

References: [Test_Workflow_Geometry_To_Result.py](../../../../APIs/Python/Test_Scripts/Test_Workflow_Geometry_To_Result.py), [Test_Analysis.py](../../../../APIs/Python/Test_Scripts/Test_Analysis.py), [verify-pmx-compatibility.py](../../../../macOS/verify-pmx-compatibility.py), [verify-custom-features.py](../../../../macOS/verify-custom-features.py).

Fixtures: Versioned golden projects spanning solids, shells, composites, contact/springs, custom tools and fatigue; a representative consented user model.

1. Run full matched desktop/web author-save-reopen-export-external-solve-post-process cycles; compare model snapshots, artifacts, normalized input and numerical outputs.
2. Restore backups/revisions across service upgrade/restart and recheck old/project-protection fixtures.
3. No milestone is complete merely because isolated unit tests passed; close its cross-host and browser evidence.

Verified 35/35 integrated whole-project Linux/Web golden-project lifecycles in scripts/test-m14-integrated-qualification.py (analytic cube U1=0.001 + Python journal & .pma backup/restore byte-identical CalculiX decks, two-step Python CPU vs GNU Octave FATLAB fatigue matching 15e-6, composite shell laminate + Code_Aster handoff + 25-tool MCP + durable Python plugin, 3.07M-node MAG120-BENDING-BRAKE-V2.pma, corrupt .pma protection, multi-owner isolation, and full server restart durability). Retained as in_progress pending live side-by-side Windows/macOS desktop-oracle diffs and M01-T02/M11-T01..T06 scope closure.

Implementation: [test-m14-integrated-qualification.py](../scripts/test-m14-integrated-qualification.py).

Evidence: [M14_INTEGRATED_QUALIFICATION.md](M14_INTEGRATED_QUALIFICATION.md), [REPORT.md](evidence/M14-qualification-2026-12-03/REPORT.md), [m14-t01-integrated.json](evidence/M14-qualification-2026-12-03/m14-t01-integrated.json), [summary.json](evidence/M14-qualification-2026-12-03/summary.json).

### M14-T02 — Browser/GPU/large-model qualification

Status: **in_progress**. Policy: `hardware-qualified`. Reference mode: `desktop`.

References: [VTKJS_PENDING_WORK.md](VTKJS_PENDING_WORK.md), [VTKJS_STREAMING_RENDERER_SPEC.md](../VTKJS_STREAMING_RENDERER_SPEC.md), [benchmark-report.md](../prototypes/VtkJsStreaming/docs/benchmark-report.md), [verify-navigation.py](../../../../macOS/verify-navigation.py), [verify-individual-colors.py](../../../../macOS/verify-individual-colors.py), [verify-dialog-layout.py](../../../../macOS/verify-dialog-layout.py).

Fixtures: Existing 3M renderer benchmark, representative full workflow projects, physical-GPU/browser/platform matrix and software WebGL functional run.

1. Retain existing renderer thresholds, protocol limits and three-cold-run physical-GPU requirements; report viewport/DPR, hardware, toolchain and raw samples.
2. Measure browser, server and native-process memory separately, plus load/pick/update times and cleanup; do not add unlike metrics or infer GPU performance from software rendering.
3. Keyboard/focus/pointer/touch/narrow-screen and context-loss/reconnect checks preserve supported task completion; qualify each promised browser/platform explicitly.

Verified browser responsive layout & dialog/control reachability (verify-dialog-layout.py browser adaptation) across 1920x1080, 1440x960, and 1024x768 (0 px overflow, Escape modal close, Tab keyboard focus), WebGL2 context loss & #webgl-recover-btn restoration, live 3.07M-node / 1.03M-triangle MAG120-BENDING-BRAKE-V2.pma rendering on physical Intel RPL-S GPU (89.48 MB browser JS heap, 27.11 MB approx GPU memory), and 3 uncontended cold runs of the canonical 3M-node / 5.99M-triangle WP5 benchmark on Linux Intel RPL-S Mesa Vulkan (medians: 2711.7 ms load, 59.88 FPS orbit, 60.24 FPS 3M-selection orbit, 1.43% 5-unload retention; pickP95 106.6 ms and scalarActivation 736.5 ms honestly flagged as target misses below hard fail). Retained as in_progress because headless Mesa Vulkan runs are tagged non-qualifying for headed interactive X11/Wayland Chrome sign-off (PEND-001) and multi-browser/OS matrix remains open.

Implementation: [m14-qualification.spec.mts](../prototypes/VtkJsStreaming/tests/web-workspace/m14-qualification.spec.mts), [playwright.config.mts](../prototypes/VtkJsStreaming/tests/web-workspace/playwright.config.mts), [playwright.linux-gpu.config.mts](../prototypes/VtkJsStreaming/tests/benchmark/playwright.linux-gpu.config.mts).

Evidence: [M14_INTEGRATED_QUALIFICATION.md](M14_INTEGRATED_QUALIFICATION.md), [REPORT.md](evidence/M14-qualification-2026-12-03/REPORT.md), [m14-t02-browser-gpu.json](evidence/M14-qualification-2026-12-03/m14-t02-browser-gpu.json), [wp5-linux-rpl-s-run1.json](evidence/M14-qualification-2026-12-03/wp5-linux-rpl-s-run1.json), [wp5-linux-rpl-s-run2.json](evidence/M14-qualification-2026-12-03/wp5-linux-rpl-s-run2.json), [wp5-linux-rpl-s-run3.json](evidence/M14-qualification-2026-12-03/wp5-linux-rpl-s-run3.json), [summary.json](evidence/M14-qualification-2026-12-03/summary.json).

### M14-T03 — Final capability accounting and release decision

Status: **in_progress**. Policy: `exact-domain`. Reference mode: `desktop`.

References: [PREPOMAC_WEB_PARITY.md](PREPOMAC_WEB_PARITY.md), [Run_Tests.py](../../../../APIs/Python/Test_Scripts/Run_Tests.py).

Fixtures: Complete source/test/feature inventory, all evidence manifests, known reference failures and remaining hardware/backend gaps.

1. Every baseline capability/declared test run maps to an implemented tested workflow or an explicit unresolved gap.
2. No required planned, failed, blocked or unqualified case is counted as passed or hidden by aggregate test counts.
3. Freeze release/source/fixture identities and supported scope; changes to Prepomac or tests trigger targeted requalification.

Executed scripts/audit-m14-release-readiness.py reconciling all 15 milestones, 54 acceptance cases (4 passed, 43 in_progress, 7 planned: M01-T02 & M11-T01..T06), 121 reference source mappings (13 drifted upstream files explicitly inventoried), 77 declared desktop runs, and 6 SHA-256 frozen golden artifacts into release-manifest.json. Qualifies the bounded supported Production Web Release while honestly keeping Full Desktop Prepomac Parity in_progress until all unresolved/deferred gaps close.

Implementation: [audit-m14-release-readiness.py](../scripts/audit-m14-release-readiness.py).

Evidence: [M14_INTEGRATED_QUALIFICATION.md](M14_INTEGRATED_QUALIFICATION.md), [REPORT.md](evidence/M14-qualification-2026-12-03/REPORT.md), [release-manifest.json](evidence/M14-qualification-2026-12-03/release-manifest.json), [summary.json](evidence/M14-qualification-2026-12-03/summary.json).

## Declared Prepomac desktop runs

Collected using the existing runner's header parser. Keep each invocation's expected exit and report checks from the registry; successful handling of an expected error is not a failing test. Generated `PyTest_Job.frd` cases depend on `Test_Analysis.py`. No run below was executed as part of writing this roadmap.

| Declared run | Source fixture | Expected exit | Reference outcome | Matched web coverage |
| --- | --- | ---: | --- | --- |
| [Test_Analysis.py](../../../../APIs/Python/Test_Scripts/Test_Analysis.py) | [cube.inp](../../../../APIs/Python/Test_Scripts/Models/cube.inp) | 0 | passed | uncovered |
| [Test_Api_Enum_Vocabulary.py](../../../../APIs/Python/Test_Scripts/Test_Api_Enum_Vocabulary.py) | No initial model | 0 | failed | uncovered |
| [Test_Api_Keyword_Arguments.py](../../../../APIs/Python/Test_Scripts/Test_Api_Keyword_Arguments.py) | [cube.inp](../../../../APIs/Python/Test_Scripts/Models/cube.inp) | 0 | passed | uncovered |
| [Test_Api_Session_Rules.py](../../../../APIs/Python/Test_Scripts/Test_Api_Session_Rules.py) | [cube.inp](../../../../APIs/Python/Test_Scripts/Models/cube.inp) | 0 | passed | uncovered |
| [Test_Api_Topology.py](../../../../APIs/Python/Test_Scripts/Test_Api_Topology.py) | [cube.inp](../../../../APIs/Python/Test_Scripts/Models/cube.inp) | 0 | passed | uncovered |
| [Test_Api_View_Exploded.py](../../../../APIs/Python/Test_Scripts/Test_Api_View_Exploded.py) | [cube.stl](../../../../APIs/Python/Test_Scripts/Models/cube.stl) | 0 | passed | uncovered |
| [Test_Batch_Run.py [1]](../../../../APIs/Python/Test_Scripts/Test_Batch_Run.py) | No initial model | 0 | failed | uncovered |
| [Test_Batch_Run.py [2]](../../../../APIs/Python/Test_Scripts/Test_Batch_Run.py) | No initial model | 3 | passed | uncovered |
| [Test_Batch_Run.py [3]](../../../../APIs/Python/Test_Scripts/Test_Batch_Run.py) | No initial model | 4 | passed | uncovered |
| [Test_Batch_Run.py [4]](../../../../APIs/Python/Test_Scripts/Test_Batch_Run.py) | No initial model | 7 | passed | uncovered |
| [Test_Custom_Feature_API.py](../../../../APIs/Python/Test_Scripts/Test_Custom_Feature_API.py) | [cube.inp](../../../../APIs/Python/Test_Scripts/Models/cube.inp) | 0 | passed | uncovered |
| [Test_Job_Correctness.py](../../../../APIs/Python/Test_Scripts/Test_Job_Correctness.py) | [cube.inp](../../../../APIs/Python/Test_Scripts/Models/cube.inp) | 0 | failed | uncovered |
| [Test_Journal_Mesh_Setup.py](../../../../APIs/Python/Test_Scripts/Test_Journal_Mesh_Setup.py) | No initial model | 0 | passed | uncovered |
| [Test_Mcp_Http.py](../../../../APIs/Python/Test_Scripts/Test_Mcp_Http.py) | No initial model | 0 | failed | uncovered |
| [Test_Mcp_Workflow.py](../../../../APIs/Python/Test_Scripts/Test_Mcp_Workflow.py) | No initial model | 0 | failed | uncovered |
| [Test_Model_BCs.py](../../../../APIs/Python/Test_Scripts/Test_Model_BCs.py) | [cube.inp](../../../../APIs/Python/Test_Scripts/Models/cube.inp) | 0 | passed | uncovered |
| [Test_Model_Composite_Parameters.py](../../../../APIs/Python/Test_Scripts/Test_Model_Composite_Parameters.py) | No initial model | 0 | passed | uncovered |
| [Test_Model_Composite_Sections.py](../../../../APIs/Python/Test_Scripts/Test_Model_Composite_Sections.py) | [composite_shells.inp](../../../../APIs/Python/Test_Scripts/Models/composite_shells.inp) | 0 | passed | uncovered |
| [Test_Model_Constraints.py](../../../../APIs/Python/Test_Scripts/Test_Model_Constraints.py) | [cube.inp](../../../../APIs/Python/Test_Scripts/Models/cube.inp) | 0 | passed | uncovered |
| [Test_Model_Defeature.py](../../../../APIs/Python/Test_Scripts/Test_Model_Defeature.py) | [blind_holes.brep](../../../../APIs/Python/Test_Scripts/Models/blind_holes.brep) | 0 | passed | uncovered |
| [Test_Model_Definition_Coverage.py](../../../../APIs/Python/Test_Scripts/Test_Model_Definition_Coverage.py) | [cube.inp](../../../../APIs/Python/Test_Scripts/Models/cube.inp) | 0 | passed | uncovered |
| [Test_Model_Delete_Cad_Faces.py](../../../../APIs/Python/Test_Scripts/Test_Model_Delete_Cad_Faces.py) | [blind_holes.brep](../../../../APIs/Python/Test_Scripts/Models/blind_holes.brep) | 0 | passed | uncovered |
| [Test_Model_Document.py](../../../../APIs/Python/Test_Scripts/Test_Model_Document.py) | [cube.inp](../../../../APIs/Python/Test_Scripts/Models/cube.inp) | 0 | passed | uncovered |
| [Test_Model_Export_Geometry_Assembly.py](../../../../APIs/Python/Test_Scripts/Test_Model_Export_Geometry_Assembly.py) | [box_and_cylinder.brep](../../../../APIs/Python/Test_Scripts/Models/box_and_cylinder.brep) | 0 | passed | uncovered |
| [Test_Model_Export_Sources.py](../../../../APIs/Python/Test_Scripts/Test_Model_Export_Sources.py) | [cube.stl](../../../../APIs/Python/Test_Scripts/Models/cube.stl) | 0 | passed | uncovered |
| [Test_Model_Fields.py](../../../../APIs/Python/Test_Scripts/Test_Model_Fields.py) | [cube.inp](../../../../APIs/Python/Test_Scripts/Models/cube.inp) | 0 | passed | uncovered |
| [Test_Model_Fuse_Faces_Repair.py](../../../../APIs/Python/Test_Scripts/Test_Model_Fuse_Faces_Repair.py) | [blind_holes.brep](../../../../APIs/Python/Test_Scripts/Models/blind_holes.brep) | 0 | passed | uncovered |
| [Test_Model_Geometry_Metadata.py](../../../../APIs/Python/Test_Scripts/Test_Model_Geometry_Metadata.py) | [L_bracket_r.step](../../../../APIs/Python/Test_Scripts/Models/L_bracket_r.step) | 0 | passed | uncovered |
| [Test_Model_Geometry_Transform.py](../../../../APIs/Python/Test_Scripts/Test_Model_Geometry_Transform.py) | [box_and_cylinder.brep](../../../../APIs/Python/Test_Scripts/Models/box_and_cylinder.brep) | 0 | passed | uncovered |
| [Test_Model_Group_Cells_Plain_Compound.py](../../../../APIs/Python/Test_Scripts/Test_Model_Group_Cells_Plain_Compound.py) | [sweep_side2.brep](../../../../APIs/Python/Test_Scripts/Models/sweep_side2.brep) | 0 | passed | uncovered |
| [Test_Model_Interactions.py](../../../../APIs/Python/Test_Scripts/Test_Model_Interactions.py) | [cube.inp](../../../../APIs/Python/Test_Scripts/Models/cube.inp) | 0 | passed | uncovered |
| [Test_Model_Inverted_Elements.py](../../../../APIs/Python/Test_Scripts/Test_Model_Inverted_Elements.py) | [cube.inp](../../../../APIs/Python/Test_Scripts/Models/cube.inp) | 0 | passed | uncovered |
| [Test_Model_Keyword_Tree_Coverage.py](../../../../APIs/Python/Test_Scripts/Test_Model_Keyword_Tree_Coverage.py) | [cube.inp](../../../../APIs/Python/Test_Scripts/Models/cube.inp) | 0 | passed | uncovered |
| [Test_Model_Loads.py](../../../../APIs/Python/Test_Scripts/Test_Model_Loads.py) | [cube.inp](../../../../APIs/Python/Test_Scripts/Models/cube.inp) | 0 | passed | uncovered |
| [Test_Model_Material_Orientations.py](../../../../APIs/Python/Test_Scripts/Test_Model_Material_Orientations.py) | [composite_shells.inp](../../../../APIs/Python/Test_Scripts/Models/composite_shells.inp) | 0 | passed | uncovered |
| [Test_Model_Materials_Sections.py](../../../../APIs/Python/Test_Scripts/Test_Model_Materials_Sections.py) | [cube.inp](../../../../APIs/Python/Test_Scripts/Models/cube.inp) | 0 | passed | uncovered |
| [Test_Model_Mesh_Tools.py](../../../../APIs/Python/Test_Scripts/Test_Model_Mesh_Tools.py) | [cube.inp](../../../../APIs/Python/Test_Scripts/Models/cube.inp) | 0 | passed | uncovered |
| [Test_Model_Meshing.py](../../../../APIs/Python/Test_Scripts/Test_Model_Meshing.py) | [cube.stl](../../../../APIs/Python/Test_Scripts/Models/cube.stl) | 0 | failed | uncovered |
| [Test_Model_Meshing_Coverage.py](../../../../APIs/Python/Test_Scripts/Test_Model_Meshing_Coverage.py) | [box_and_cylinder.brep](../../../../APIs/Python/Test_Scripts/Models/box_and_cylinder.brep) | 0 | passed | uncovered |
| [Test_Model_Meshing_Mmg.py](../../../../APIs/Python/Test_Scripts/Test_Model_Meshing_Mmg.py) | [open_shell.stl](../../../../APIs/Python/Test_Scripts/Models/open_shell.stl) | 0 | passed | uncovered |
| [Test_Model_Meshing_Netgen_Transfinite.py](../../../../APIs/Python/Test_Scripts/Test_Model_Meshing_Netgen_Transfinite.py) | [box_and_cylinder.brep](../../../../APIs/Python/Test_Scripts/Models/box_and_cylinder.brep) | 0 | failed | uncovered |
| [Test_Model_Meshing_QuadWild_Transfinite.py](../../../../APIs/Python/Test_Scripts/Test_Model_Meshing_QuadWild_Transfinite.py) | [box_and_cylinder.brep](../../../../APIs/Python/Test_Scripts/Models/box_and_cylinder.brep) | 0 | passed | uncovered |
| [Test_Model_Meshing_Revolve.py](../../../../APIs/Python/Test_Scripts/Test_Model_Meshing_Revolve.py) | [box_and_cylinder.brep](../../../../APIs/Python/Test_Scripts/Models/box_and_cylinder.brep) | 0 | failed | uncovered |
| [Test_Model_Meshing_Shell_Types.py](../../../../APIs/Python/Test_Scripts/Test_Model_Meshing_Shell_Types.py) | [box_and_cylinder.brep](../../../../APIs/Python/Test_Scripts/Models/box_and_cylinder.brep) | 0 | failed | uncovered |
| [Test_Model_Meshing_Split_Cells.py](../../../../APIs/Python/Test_Scripts/Test_Model_Meshing_Split_Cells.py) | [sweep_side2.brep](../../../../APIs/Python/Test_Scripts/Models/sweep_side2.brep) | 0 | failed | uncovered |
| [Test_Model_Meshing_Sweep_Compound.py](../../../../APIs/Python/Test_Scripts/Test_Model_Meshing_Sweep_Compound.py) | [cube.stl](../../../../APIs/Python/Test_Scripts/Models/cube.stl) | 0 | failed | uncovered |
| [Test_Model_Meshing_Sweep_Transfinite.py](../../../../APIs/Python/Test_Scripts/Test_Model_Meshing_Sweep_Transfinite.py) | [box_and_cylinder.brep](../../../../APIs/Python/Test_Scripts/Models/box_and_cylinder.brep) | 0 | failed | uncovered |
| [Test_Model_Meshing_Three_Block_Mapping.py](../../../../APIs/Python/Test_Scripts/Test_Model_Meshing_Three_Block_Mapping.py) | No initial model | 0 | passed | uncovered |
| [Test_Model_Meshing_Transfinite_Frame.py](../../../../APIs/Python/Test_Scripts/Test_Model_Meshing_Transfinite_Frame.py) | [transfinite_frame.brep](../../../../APIs/Python/Test_Scripts/Models/transfinite_frame.brep) | 0 | failed | uncovered |
| [Test_Model_Meshing_Transfinite_Prism.py](../../../../APIs/Python/Test_Scripts/Test_Model_Meshing_Transfinite_Prism.py) | [box_and_cylinder.brep](../../../../APIs/Python/Test_Scripts/Models/box_and_cylinder.brep) | 0 | failed | uncovered |
| [Test_Model_Meshing_Validity.py](../../../../APIs/Python/Test_Scripts/Test_Model_Meshing_Validity.py) | [open_shell.stl](../../../../APIs/Python/Test_Scripts/Models/open_shell.stl) | 0 | passed | uncovered |
| [Test_Model_Node_Sets.py](../../../../APIs/Python/Test_Scripts/Test_Model_Node_Sets.py) | [cube.inp](../../../../APIs/Python/Test_Scripts/Models/cube.inp) | 0 | passed | uncovered |
| [Test_Model_Offset_Face.py](../../../../APIs/Python/Test_Scripts/Test_Model_Offset_Face.py) | [blind_holes.brep](../../../../APIs/Python/Test_Scripts/Models/blind_holes.brep) | 0 | failed | uncovered |
| [Test_Model_Outputs.py](../../../../APIs/Python/Test_Scripts/Test_Model_Outputs.py) | [cube.inp](../../../../APIs/Python/Test_Scripts/Models/cube.inp) | 0 | passed | uncovered |
| [Test_Model_Parts.py](../../../../APIs/Python/Test_Scripts/Test_Model_Parts.py) | [cube.inp](../../../../APIs/Python/Test_Scripts/Models/cube.inp) | 0 | passed | uncovered |
| [Test_Model_Readback_Equations.py](../../../../APIs/Python/Test_Scripts/Test_Model_Readback_Equations.py) | [cube.inp](../../../../APIs/Python/Test_Scripts/Models/cube.inp) | 0 | passed | uncovered |
| [Test_Model_Region_Coverage.py](../../../../APIs/Python/Test_Scripts/Test_Model_Region_Coverage.py) | [cube.inp](../../../../APIs/Python/Test_Scripts/Models/cube.inp) | 0 | passed | uncovered |
| [Test_Model_Regions.py](../../../../APIs/Python/Test_Scripts/Test_Model_Regions.py) | [cube.inp](../../../../APIs/Python/Test_Scripts/Models/cube.inp) | 0 | passed | uncovered |
| [Test_Model_Split_Cells_Compound.py](../../../../APIs/Python/Test_Scripts/Test_Model_Split_Cells_Compound.py) | [box_and_cylinder.brep](../../../../APIs/Python/Test_Scripts/Models/box_and_cylinder.brep) | 0 | passed | uncovered |
| [Test_Model_Split_Cells_Fuse.py](../../../../APIs/Python/Test_Scripts/Test_Model_Split_Cells_Fuse.py) | [sweep_side2.brep](../../../../APIs/Python/Test_Scripts/Models/sweep_side2.brep) | 0 | failed | uncovered |
| [Test_Model_Split_Cells_Group.py](../../../../APIs/Python/Test_Scripts/Test_Model_Split_Cells_Group.py) | [sweep_side2.brep](../../../../APIs/Python/Test_Scripts/Models/sweep_side2.brep) | 0 | passed | uncovered |
| [Test_Model_Split_Geometry.py](../../../../APIs/Python/Test_Scripts/Test_Model_Split_Geometry.py) | [blind_holes.brep](../../../../APIs/Python/Test_Scripts/Models/blind_holes.brep) | 0 | passed | uncovered |
| [Test_Model_Split_Periodic_Faces.py](../../../../APIs/Python/Test_Scripts/Test_Model_Split_Periodic_Faces.py) | [blind_holes.brep](../../../../APIs/Python/Test_Scripts/Models/blind_holes.brep) | 0 | passed | uncovered |
| [Test_Model_Steps.py](../../../../APIs/Python/Test_Scripts/Test_Model_Steps.py) | [cube.inp](../../../../APIs/Python/Test_Scripts/Models/cube.inp) | 0 | passed | uncovered |
| [Test_Prompt_Refused.py](../../../../APIs/Python/Test_Scripts/Test_Prompt_Refused.py) | [cube.inp](../../../../APIs/Python/Test_Scripts/Models/cube.inp) | 5 | passed | uncovered |
| [Test_Result_Composite.py](../../../../APIs/Python/Test_Scripts/Test_Result_Composite.py) | [composite_shells.inp](../../../../APIs/Python/Test_Scripts/Models/composite_shells.inp) | 0 | passed | uncovered |
| [Test_Rpc_Live_Session.py](../../../../APIs/Python/Test_Scripts/Test_Rpc_Live_Session.py) | No initial model | 0 | failed | uncovered |
| [Test_Rpc_Server.py](../../../../APIs/Python/Test_Scripts/Test_Rpc_Server.py) | No initial model | 0 | failed | uncovered |
| [Test_Selection_Correctness.py](../../../../APIs/Python/Test_Scripts/Test_Selection_Correctness.py) | [cube.inp](../../../../APIs/Python/Test_Scripts/Models/cube.inp) | 0 | passed | uncovered |
| [Test_Selection_Pick.py](../../../../APIs/Python/Test_Scripts/Test_Selection_Pick.py) | [cube.inp](../../../../APIs/Python/Test_Scripts/Models/cube.inp) | 0 | passed | uncovered |
| [Test_Workflow_Geometry_To_Result.py](../../../../APIs/Python/Test_Scripts/Test_Workflow_Geometry_To_Result.py) | [cube.stl](../../../../APIs/Python/Test_Scripts/Models/cube.stl) | 0 | failed | uncovered |
| [Test_Api_View_Results.py](../../../../APIs/Python/Test_Scripts/Test_Api_View_Results.py) | Generated by Test_Analysis.py | 0 | failed | uncovered |
| [Test_Record_And_Run_History_Output.py](../../../../APIs/Python/Test_Scripts/Test_Record_And_Run_History_Output.py) | Generated by Test_Analysis.py | 0 | passed | uncovered |
| [Test_Result_Coverage.py](../../../../APIs/Python/Test_Scripts/Test_Result_Coverage.py) | Generated by Test_Analysis.py | 0 | passed | uncovered |
| [Test_Result_Field_Outputs.py](../../../../APIs/Python/Test_Scripts/Test_Result_Field_Outputs.py) | Generated by Test_Analysis.py | 0 | passed | uncovered |
| [Test_Result_History_Outputs.py](../../../../APIs/Python/Test_Scripts/Test_Result_History_Outputs.py) | Generated by Test_Analysis.py | 0 | passed | uncovered |
| [Test_Result_Regions_Coverage.py](../../../../APIs/Python/Test_Scripts/Test_Result_Regions_Coverage.py) | Generated by Test_Analysis.py | 0 | passed | uncovered |

## Offline and custom reference checks

Reference execution is tracked separately from matched web-case evidence. An offline numerical check and its application/GPU integration path are distinct qualifications.

| Check | Kind | Outcome | Invocation notes |
| --- | --- | --- | --- |
| [Audit_API_Coverage.py](../../../../APIs/Python/Test_Scripts/Audit_API_Coverage.py) | offline | failed | Use Run_Tests.py --filter Audit_API_Coverage; preserve its expected outcome. |
| [Audit_API_Documentation.py](../../../../APIs/Python/Test_Scripts/Audit_API_Documentation.py) | offline | passed | Use Run_Tests.py --filter Audit_API_Documentation; preserve its expected outcome. |
| [test_runner_offline.py](../../../../APIs/Python/Test_Scripts/test_runner_offline.py) | offline | passed | Use Run_Tests.py --filter test_runner_offline; preserve its expected outcome. |
| [verify-calculix.py](../../../../macOS/verify-calculix.py) | custom | passed | This is an embedded-Prepomac child script. Invoke through bash macOS/verify-calculix.sh <configured-ccx> Release, not standalone Python. |
| [verify-chamfer-model.py](../../../../macOS/verify-chamfer-model.py) | custom | blocked | Use the source-defined generated checks and a consented copy for the real-model regression; never overwrite the source PMX. |
| [verify-custom-features.py](../../../../macOS/verify-custom-features.py) | custom | not_run | Use the invocation and environment setup in this verifier; preserve numerical and application assertions. Current source changed by Nov 16; earlier outcome is historical and a new reference run is pending. |
| [verify-cylinders.py](../../../../macOS/verify-cylinders.py) | custom | passed | Use the invocation and environment setup in this verifier; preserve numerical and application assertions. |
| [verify-fatigue-backend.py](../../../../macOS/verify-fatigue-backend.py) | custom | not_run | Use the invocation and environment setup in this verifier; preserve numerical and application assertions. Current source changed by Nov 16; earlier outcome is historical and a new reference run is pending. Reviewed Nov 18 extension remains pending: FATLAB/Octave comparisons or steerer-direction regressions, respectively. The static INP slice did not execute these verifiers. |
| [verify-file-tools.py](../../../../macOS/verify-file-tools.py) | custom | passed | Run the offline unittest part and the --integration application path; one does not establish the other. |
| [verify-individual-colors.py](../../../../macOS/verify-individual-colors.py) | custom | passed | Run application checks plus the --gpu path on recorded supported physical hardware; software WebGL is only functional evidence. |
| [verify-navigation.py](../../../../macOS/verify-navigation.py) | custom | passed | Use the invocation and environment setup in this verifier; preserve numerical and application assertions. |
| [verify-pmx-compatibility.py](../../../../macOS/verify-pmx-compatibility.py) | custom | failed | Use the invocation and environment setup in this verifier; preserve numerical and application assertions. |
| [verify-pressure-springs.py](../../../../macOS/verify-pressure-springs.py) | custom | passed | Use the invocation and environment setup in this verifier; preserve numerical and application assertions. |
| [verify-result-springs.py](../../../../macOS/verify-result-springs.py) | custom | passed | Use the invocation and environment setup in this verifier; preserve numerical and application assertions. |
| [verify-srsuntour.py](../../../../macOS/verify-srsuntour.py) | custom | passed | Use the invocation and environment setup in this verifier; preserve numerical and application assertions. |
| [verify-virtual-friction.py](../../../../macOS/verify-virtual-friction.py) | custom | not_run | Pending baseline extension: run the original validator with a qualified ccx in a disposable directory; this material slice did not execute it. Nov 19 pairing-diagnostic/context-menu extensions were reviewed/captured; this step slice does not execute them. |
| [verify-automatic-virtual-friction.py](../../../../macOS/verify-automatic-virtual-friction.py) | custom | not_run | Pending baseline extension: requires an explicitly supplied interference PMX fixture and qualified solver. No default/private PMX was accessed for this slice. |
| [verify-dialog-layout.py](../../../../macOS/verify-dialog-layout.py) | custom | not_run | Pending baseline extension: run the original resize validator; adapt control reachability and resize intent for browser qualification. |
| [verify-assembly-names.py](../../../../macOS/verify-assembly-names.py) | custom | not_run | Pending current-reference baseline extension. Use the original validator in a disposable workspace with its declared native tools; provide any required PMX explicitly. Not executed by this node-set slice. |
| [verify-assembly-sweeps.py](../../../../macOS/verify-assembly-sweeps.py) | custom | not_run | Pending current-reference baseline extension. Use the original validator in a disposable workspace with its declared native tools; provide any required PMX explicitly. Not executed by this node-set slice. |
| [verify-bearing-contacts.py](../../../../macOS/verify-bearing-contacts.py) | custom | not_run | Pending current-reference baseline extension. Use the original validator in a disposable workspace with its declared native tools; provide any required PMX explicitly. Not executed by this node-set slice. |
| [verify-steerer-preload.py](../../../../macOS/verify-steerer-preload.py) | custom | not_run | Pending current-reference baseline extension. Use the original validator in a disposable workspace with its declared native tools; provide any required PMX explicitly. Not executed by this node-set slice. Reviewed Nov 18 extension remains pending: FATLAB/Octave comparisons or steerer-direction regressions, respectively. The static INP slice did not execute these verifiers. |

The JSON registry also records every declared switch/report condition and source SHA-256. A source hash identifies a reference input, not a production build, numerical qualification or pass.
