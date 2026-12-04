import './workspace.css';
import { renderStepEditor, stepMutation, type StaticStepView } from './stepEditor';
import { renderAmplitudeEditor, parseAmplitudeRows, type AmplitudeSummary, type AmplitudeTarget } from './amplitudeEditor';
import { ChunkLoader } from './chunkLoader';
import { validateManifest } from './manifestValidator';
import { decodeResource, verifySha256 } from './resourceDecoder';
import { VtkSceneView, type CameraView } from './vtkSceneView';
import type { HostDirectionalGlyph, ResourceDescriptor, SceneManifest } from './protocol';
import { toHostSetupGlyphs, type BackendModelGlyph } from './modelSetupGlyphs';
import { MeshSelection, selectionOperation, type SelectionOperation } from './meshSelection';
import { ViewportNavigationController, type NavigationMode } from './viewportNavigation';
import {
  isMeshToolsAction, meshToolsPayload, parseElementIdExpression, renderMeshToolsEditor,
  type CoordinateSystemView, type MeshAppendReportView, type MeshQualityReportView, type PartView,
} from './meshToolsEditor';
import {
  geometryMeshingRequest, isGeometryFileName, isGeometryMeshingAction, renderGeometryMeshingEditor,
  type CadOperationReportView, type GeometryInspectionView,
} from './geometryMeshingEditor';
import { actionTitle, collectionActions, customToolActions, itemActions, primaryItemAction, type ActionTreeNode, type ContextualAction } from './treeActions';
import { focusResultsCard, renderResultsTree } from './resultsTree';
import { actionCategory, actionMenuSymbol, actionSymbol, createSymbolElement, nodeCategory, nodeSymbol, setSymbolBadge, type SymbolId } from './symbols';
import {
  isStaticAuthoringAction, renderStaticAuthoringEditor, staticAuthoringPayload,
  type MaterialPlasticityView, type PressureLoadView, type GravityLoadView, type CentrifugalLoadView,
  type ReferencePointView, type ConstraintView, type SurfaceInteractionView, type ContactPairView,
  type FieldOutputEditorDataView, type HistoryOutputEditorDataView,
} from './staticAuthoringEditor';
import {
  formatMetric, renderHistoryChart, renderHistoryTable,
  type FieldSummaryResponse, type HistoryResultCatalog, type HistoryResultTable,
  type HistorySeriesSummary, type NodeProbeResponse,
} from './resultsHistory';
import {
  buildAnalysisTypesEdit, isAnalysisTypesAction, renderAnalysisTypesEditor,
  type AnalysisJobView, type AnalysisStepView, type DefinedTemperatureView,
  type InitialTemperatureView, type MaterialFullView, type ModelPropertiesView,
  type SolverCapabilitiesView, type TemperatureBCView, type ThermalLoadView,
} from './analysisTypesEditor';
import { createOptimizeWorkspaceController, type OptimizeWorkspaceController } from './optimizeEditor';
import {
  buildScalarLegendState, createAdvancedPostController,
  type AdvancedPostController, type PostProcessingOverviewView, type ResultSetView,
} from './advancedPostEditor';
import {
  createCompositeWorkspaceController, type CompositeWorkspaceController,
} from './compositeEditor';
import {
  createPluginAiWorkspaceController, type PluginAiWorkspaceController,
} from './pluginAiEditor';
import {
  createFatigueWorkspaceController, type FatigueWorkspaceController,
} from './fatigueEditor';

type TreeNode = ActionTreeNode;
interface Material { id: string; name: string; youngsModulus: number; poissonsRatio: number; density?: number | null }
interface Force { name: string; step: string; kind: string; region: string; f1: number; f2: number; f3: number; active?: boolean }
interface SupportDof { mode: 'Free' | 'Fixed' | 'Prescribed'; value: number | null }
interface Support { step: string; name: string; kind: string; region: string; amplitude: string; coordinateSystem: string; active: boolean; dofs: SupportDof[]; editingError: string | null }
interface ResultField { name: string; component: string; step: number; increment: number; time: number }
interface OwnerInfo { id: string; username: string; isLocalPilot: boolean }
interface ArtifactInfo { id: string; kind: string; fileName: string; sha256: string; byteLength: number; revision: number; createdUtc: string }
interface ProjectSummary { projectId: string; name: string; revision: number; hasProject: boolean; readOnly: boolean; createdUtc: string; updatedUtc: string; diskBytes: number; artifactCount: number; active: boolean }
interface UsageInfo { ownerDiskBytes: number; maxOwnerDiskBytes: number; historyLimit?: number }
interface HandoffRecord { revision: number; inputFileName: string; inputSha256: string; inputBytes: number; unitSystem: string; exportedUtc: string }
interface State {
  projectId?: string; projectName?: string; owner?: OwnerInfo | null; selectedKey?: string | null;
  revision: number; hasProject: boolean; readOnly?: boolean; canUndo?: boolean; canRedo?: boolean;
  summary?: { name: string; nodes: number; elements: number; nodeSets: string[]; canSolve: boolean };
  geometry?: GeometryInspectionView | null;
  surfaces?: { id: string; name: string; type: string; faces: number; nodes: number; dependents: string[] }[];
  parts?: PartView[];
  coordinateSystems?: CoordinateSystemView[];
  tree?: TreeNode[]; materials?: Material[]; materialsFull?: MaterialFullView[];
  modelProperties?: ModelPropertiesView | null; plasticity?: MaterialPlasticityView[];
  sections?: { id: string; section: string; material: string; region: string; regionType: string; active: boolean }[];
  sectionRegions?: { name: string; regionType: string; elements: number }[];
  amplitudes?: AmplitudeSummary[]; amplitudeTargets?: AmplitudeTarget[]; amplitudeEditingError?: string | null;
  steps?: StaticStepView[]; analysisSteps?: AnalysisStepView[]; stepEditingError?: string | null;
  initialTemperatures?: InitialTemperatureView[]; definedTemperatures?: DefinedTemperatureView[];
  temperatureBCs?: TemperatureBCView[]; thermalLoads?: ThermalLoadView[];
  supports?: Support[]; forces?: Force[];
  pressures?: PressureLoadView[]; pressureSurfaces?: string[];
  gravityLoads?: GravityLoadView[]; centrifugalLoads?: CentrifugalLoadView[]; bodyLoadRegions?: string[];
  referencePoints?: ReferencePointView[]; constraints?: ConstraintView[];
  surfaceInteractions?: SurfaceInteractionView[]; contactPairs?: ContactPairView[];
  fieldOutputs?: FieldOutputEditorDataView; historyOutputs?: HistoryOutputEditorDataView;
  fields?: ResultField[]; hasFrd?: boolean; hasDat?: boolean;
  resultSets?: ResultSetView[]; activeResultSetId?: string | null;
  postProcessing?: PostProcessingOverviewView | null;
  unitSystem?: string; solvers?: SolverCapabilitiesView | null; jobs?: AnalysisJobView[];
  parameters?: { name: string; equation: string; value: number }[];
  lastHandoff?: HandoffRecord | null; provenanceNote?: string;
  materialIdentities?: { id: string; name: string }[];
  nodeSets?: { id: string; name: string; nodes: number; membershipLocked: boolean; dependents: string[] }[];
  elementSets?: { id: string; name: string; elements: number; createdFromParts: boolean; membershipLocked: boolean; dependents: string[] }[];
  artifacts?: ArtifactInfo[]; usage?: UsageInfo;
}

let stopAmplitudeEditor: (() => void) | null = null;
let stopAnalysisRunner: (() => void) | null = null;

function element<T extends HTMLElement = HTMLElement>(id: string): T {
  const value = document.getElementById(id);
  if (!value) throw new Error(`Missing workspace element ${id}.`);
  return value as T;
}

const fieldSelect = element<HTMLSelectElement>('result-field');
const status = element<HTMLOutputElement>('web-status');
const viewport = element('web-viewport');
const progress = element<HTMLProgressElement>('web-progress');
const editorDrawer = element('editor-drawer');
const editorHeader = element('editor-header');
const editorSymbol = element('editor-symbol');
const editorCategory = element('editor-category');
const editorTitle = element('editor-title');
const editorTabs = element('editor-tabs');
const contextMenu = element('tree-context-menu');
const historyDrawer = element('history-drawer');
let activeHistorySeries: HistorySeriesSummary | null = null;
let lastFieldSummary: FieldSummaryResponse | null = null;
let lastNodeProbe: NodeProbeResponse | null = null;
let lastHistoryCatalog: HistoryResultCatalog | null = null;
let advancedPost: AdvancedPostController | null = null;
let compositeController: CompositeWorkspaceController | null = null;

function hydrateStaticSymbols(root: ParentNode = document): void {
  root.querySelectorAll<HTMLElement>('[data-static-symbol]').forEach(slot => {
    const id = slot.dataset.staticSymbol as SymbolId;
    if (slot.classList.contains('symbol-badge')) setSymbolBadge(slot, id);
    else slot.replaceChildren(createSymbolElement(id, 'ppm-symbol'));
  });
}

function renderInspectorCard(symbol: SymbolId, category: string, heading: string, description: string, noteText?: string): void {
  const head = document.createElement('div');
  head.className = 'inspector-head';
  const badge = document.createElement('span');
  badge.className = 'symbol-badge symbol-badge-sm';
  badge.setAttribute('aria-hidden', 'true');
  setSymbolBadge(badge, symbol);
  const meta = document.createElement('div');
  meta.className = 'inspector-meta';
  const cat = document.createElement('span');
  cat.className = 'inspector-category';
  cat.textContent = category;
  const title = document.createElement('h2');
  title.textContent = heading;
  const details = document.createElement('p');
  details.className = 'muted';
  details.textContent = description;
  meta.append(cat, title, details);
  head.append(badge, meta);
  const nodes: HTMLElement[] = [head];
  if (noteText) {
    const note = document.createElement('p');
    note.className = 'hint';
    note.textContent = noteText;
    nodes.push(note);
  }
  element('object-info').replaceChildren(...nodes);
}

hydrateStaticSymbols();
renderInspectorCard('model', 'Workspace', 'Model properties', 'Select an object in the tree to inspect it, or use + / right-click to create.');

let state: State = { revision: 0, hasProject: false };
let view: VtkSceneView | null = null;
let selectedKey: string | null = null;
let activeAction: string | null = null;
let displayingField = false;
let busy = false;
let importing: XMLHttpRequest | null = null;
let loading: AbortController | null = null;
let treePreview: AbortController | null = null;

// Provisional selection of the open node-set, element-set or surface editor. Applied to the model only by Apply.
let meshSelection = new MeshSelection();
let selectionKey = '';
let displayedSceneKey = '';
let displayedManifest: SceneManifest | null = null;
let initialSelectionExpression: string | null = null;
let selectionMode = 'node';
let selectionAngle = 30;
let selectionRectangle = false;
let selectionQueue: Promise<void> = Promise.resolve();
const faceNodes = new Map<number, readonly number[]>();
const hiddenParts = new Set<string>();
let parallelProjection = true;
let boxZoomActive = false;
let boxZoomPress: { pointerId: number; x: number; y: number } | null = null;
const navController = new ViewportNavigationController({
  pan: (dx, dy) => view?.panByPixels(dx, dy),
  rotate: (dx, dy) => view?.rotateByPixels(dx, dy),
  zoom: (factor) => view?.zoomByFactor(factor),
  contextMenu: (x, y) => { void showViewportContextMenu(x, y); },
});

function treeExpansionStorageKey(): string {
  return `mustelem.tree.expanded.${state.projectId ?? 'local'}`;
}
function loadStoredExpandedKeys(): Set<string> | null {
  try {
    const raw = window.sessionStorage.getItem(treeExpansionStorageKey());
    if (!raw) return null;
    const parsed = JSON.parse(raw);
    return Array.isArray(parsed) ? new Set(parsed.filter((v): v is string => typeof v === 'string')) : null;
  } catch { return null; }
}
function saveStoredExpandedKeys(): void {
  try {
    const keys = Array.from(element('model-tree').querySelectorAll<HTMLDetailsElement>('details[open]'))
      .map(node => node.dataset.key)
      .filter((key): key is string => !!key);
    window.sessionStorage.setItem(treeExpansionStorageKey(), JSON.stringify(keys));
  } catch { /* sessionStorage optional */ }
}
function syncProjectionButton(): void {
  const btn = element<HTMLButtonElement>('projection-toggle');
  btn.textContent = parallelProjection ? 'Ortho' : 'Persp';
  btn.setAttribute('aria-pressed', String(parallelProjection));
  btn.classList.toggle('active', parallelProjection);
}
function syncBoxZoomButton(): void {
  const btn = element<HTMLButtonElement>('box-zoom-toggle');
  btn.setAttribute('aria-pressed', String(boxZoomActive));
  btn.classList.toggle('active', boxZoomActive);
  viewport.classList.toggle('box-zooming', boxZoomActive);
}
function togglePartVisibility(partName: string): void {
  const nextVisible = hiddenParts.has(partName);
  if (nextVisible) hiddenParts.delete(partName);
  else hiddenParts.add(partName);
  view?.setPartVisibility(partName, nextVisible);
  syncPartVisibilityRows();
  status.textContent = nextVisible ? `Shown part "${partName}".` : `Hidden part "${partName}". Saved sets and surfaces are unchanged.`;
}
function syncPartVisibilityRows(): void {
  element('model-tree').querySelectorAll<HTMLElement>('.tree-item-row[data-part-name]').forEach(row => {
    const partName = row.dataset.partName!;
    const hidden = hiddenParts.has(partName);
    row.classList.toggle('part-hidden', hidden);
    const eye = row.querySelector<HTMLButtonElement>('.tree-eye-btn');
    if (eye) {
      eye.title = hidden ? `Show part ${partName}` : `Hide part ${partName}`;
      eye.setAttribute('aria-label', hidden ? `Show part ${partName}` : `Hide part ${partName}`);
      eye.setAttribute('aria-pressed', String(!hidden));
      eye.replaceChildren(createSymbolElement(hidden ? 'visibility-off' : 'visibility-on', 'ppm-symbol'));
    }
  });
}

async function api(path: string, init: RequestInit = {}): Promise<Response> {
  const headers = new Headers(init.headers);
  if (init.method && init.method !== 'GET') setMutationHeaders(headers);
  const response = await fetch(path, { ...init, headers, credentials: 'same-origin' });
  if (!response.ok) {
    const error = await response.json().catch(() => null) as { message?: string } | null;
    throw new Error(error?.message ?? `Request failed (${response.status}).`);
  }
  return response;
}
function setMutationHeaders(headers: Headers): void {
  headers.set('X-Workspace-Request', '1');
  headers.set('If-Match', String(state.revision));
}
async function json(path: string, value: object, signal?: AbortSignal): Promise<unknown> {
  return (await api(path, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(value), signal: signal ?? null })).json();
}
function reportError(message: string): void {
  element('web-error').textContent = message;
  element('web-error').hidden = false;
}
async function run(task: () => Promise<void>): Promise<void> {
  if (busy) return;
  busy = true;
  document.body.setAttribute('aria-busy', 'true');
  document.querySelectorAll<HTMLElement>('.web-header,.project-bar,.web-workspace,dialog').forEach(node => { node.inert = true; });
  element('web-error').hidden = true;
  try { await task(); }
  catch (error) { reportError(error instanceof Error ? error.message : String(error)); status.textContent = 'Operation stopped. Your last accepted project revision is available.'; }
  finally {
    busy = false;
    progress.hidden = true;
    document.body.setAttribute('aria-busy', 'false');
    document.querySelectorAll<HTMLElement>('.web-header,.project-bar,.web-workspace,dialog').forEach(node => { node.inert = false; });
  }
}

let activeTabMode: 'prepare' | 'results' | 'optimize' = 'prepare';
let copilotOpen = false;
let resultsSubMode: 'fields' | 'fatigue' = 'fields';
let treeFilterQuery = '';
const selectedKeys = new Set<string>();
let lastClickedTreeKey: string | null = null;
let optimizePickingMode: { mode: 'face' | 'face-angle'; angle: number } | null = null;
let optimizeController: OptimizeWorkspaceController | null = null;
let pluginAiController: PluginAiWorkspaceController | null = null;
let fatigueController: FatigueWorkspaceController | null = null;

function syncCopilotDock(): void {
  element('plugins-panel').hidden = !copilotOpen;
  const toggleBtn = element('plugins-tab');
  toggleBtn.classList.toggle('active', copilotOpen);
  toggleBtn.setAttribute('aria-pressed', String(copilotOpen));
  const ws = document.querySelector('.web-workspace');
  ws?.classList.toggle('copilot-open', copilotOpen);
  ws?.classList.toggle('plugins-active', copilotOpen);
  if (copilotOpen && authenticated) void pluginAiController?.refresh();
}

function toggleCopilotDock(force?: boolean): void {
  copilotOpen = force !== undefined ? force : !copilotOpen;
  syncCopilotDock();
}

function syncResultsSubMode(): void {
  element('results-fields-view').hidden = resultsSubMode !== 'fields';
  element('m12-fatigue-root').hidden = resultsSubMode !== 'fatigue';
  element('results-mode-fields').classList.toggle('active', resultsSubMode === 'fields');
  element('results-mode-fatigue').classList.toggle('active', resultsSubMode === 'fatigue');
  document.querySelector('.web-workspace')?.classList.toggle(
    'results-fatigue-active',
    activeTabMode === 'results' && resultsSubMode === 'fatigue',
  );
  const resPanel = element('results-panel');
  resPanel.scrollTop = 0;
  resPanel.parentElement?.scrollTo({ top: 0 });
  if (activeTabMode === 'results' && resultsSubMode === 'fatigue' && authenticated) {
    void fatigueController?.refresh();
  }
}

function setTab(mode: 'prepare' | 'results' | 'optimize' | 'plugins'): void {
  if (mode === 'plugins') {
    toggleCopilotDock();
    return;
  }
  if (mode !== 'prepare') closeEditor();
  if (mode !== 'results') {
    closeHistoryDrawer();
    advancedPost?.stopAnimation();
  }
  if (mode !== 'optimize') {
    optimizeController?.stopPicking();
    optimizeController?.clearPreviewDeformation();
  }
  activeTabMode = mode;
  element('prepare-panel').hidden = mode !== 'prepare';
  element('results-panel').hidden = mode !== 'results';
  element('optimize-panel').hidden = mode !== 'optimize';
  element('prepare-tab').classList.toggle('active', mode === 'prepare');
  element('results-tab').classList.toggle('active', mode === 'results');
  element('optimize-tab').classList.toggle('active', mode === 'optimize');
  document.querySelector('.web-workspace')?.classList.toggle('optimize-active', mode === 'optimize');
  syncResultsSubMode();
  if (mode === 'results') syncResultsExplorerTree();
  if (mode === 'optimize' && authenticated) void optimizeController?.refresh();
}
function tab(results: boolean): void {
  setTab(results ? 'results' : 'prepare');
}
element('prepare-tab').onclick = () => setTab('prepare');
element('results-tab').onclick = () => setTab('results');
element('optimize-tab').onclick = () => setTab('optimize');
element('plugins-tab').onclick = () => toggleCopilotDock();
document.getElementById('copilot-close')?.addEventListener('click', () => toggleCopilotDock(false));
element('unit-system-badge').onclick = () => openEditor('unit-system-save');
element('results-mode-fields').onclick = () => { resultsSubMode = 'fields'; syncResultsSubMode(); };
element('results-mode-fatigue').onclick = () => { resultsSubMode = 'fatigue'; syncResultsSubMode(); };

const importDialog = element<HTMLDialogElement>('import-dialog');
const authDialog = element<HTMLDialogElement>('auth-dialog');
const projectsDialog = element<HTMLDialogElement>('projects-dialog');
const emptyViewportHtml = viewport.innerHTML;
let authenticated = false;

element('open-project').onclick = element('empty-open').onclick = () => importDialog.showModal();
element('cancel-import').onclick = () => importDialog.close();

function bindEmptyOpen(): void {
  const emptyOpen = document.getElementById('empty-open');
  if (emptyOpen) emptyOpen.onclick = () => importDialog.showModal();
}

function formatBytes(bytes: number): string {
  if (bytes >= 1024 * 1024 * 1024) return `${(bytes / (1024 * 1024 * 1024)).toFixed(2)} GiB`;
  if (bytes >= 1024 * 1024) return `${(bytes / (1024 * 1024)).toFixed(1)} MiB`;
  if (bytes >= 1024) return `${(bytes / 1024).toFixed(1)} KiB`;
  return `${bytes} B`;
}

function resetViewportToEmpty(): void {
  closeEditor();
  optimizeController?.stopPicking();
  optimizePickingMode = null;
  loading?.abort(); loading = null;
  treePreview?.abort(); treePreview = null;
  displayedManifest = null;
  displayedSceneKey = '';
  displayingField = false;
  hiddenParts.clear();
  boxZoomActive = false;
  boxZoomPress = null;
  navController.reset();
  syncBoxZoomButton();
  view?.delete(); view = null;
  viewport.innerHTML = emptyViewportHtml;
  bindEmptyOpen();
  element<HTMLButtonElement>('fit').disabled = true;
  element<HTMLSelectElement>('camera').disabled = true;
  element<HTMLButtonElement>('projection-toggle').disabled = true;
  element<HTMLButtonElement>('box-zoom-toggle').disabled = true;
  const secBtn = document.getElementById('section-cut-toggle') as HTMLButtonElement | null;
  if (secBtn) {
    secBtn.disabled = true;
    secBtn.classList.remove('active');
    secBtn.setAttribute('aria-pressed', 'false');
  }
  const secBar = document.getElementById('section-cut-bar');
  if (secBar) secBar.hidden = true;
  modelSectionCutActive = false;
  element('scene-counts').textContent = '';
  element('field-summary').textContent = '';
}

function updateAccountBadge(): void {
  const button = element<HTMLButtonElement>('account-button');
  if (!authenticated || !state.owner) { button.textContent = 'Sign in'; return; }
  button.textContent = state.owner.isLocalPilot ? 'Local session' : state.owner.username;
}

function openAuthDialog(message?: string): void {
  closeContextMenu();
  const err = element('auth-error');
  err.hidden = !message;
  err.textContent = message ?? '';
  const isNamed = authenticated && !!state.owner && !state.owner.isLocalPilot;
  element('auth-status-text').textContent = isNamed
    ? `Signed in as ${state.owner!.username}. Sign out or switch to another account below.`
    : 'Sign in or create an account to own durable projects isolated from other users.';
  element<HTMLButtonElement>('auth-logout').hidden = !authenticated;
  authDialog.showModal();
}

async function persistSelectionKey(key: string | null): Promise<void> {
  if (!authenticated || !state.projectId) return;
  try {
    await api('/api/workspace/selection-state', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ selectedKey: key }),
    });
  } catch { /* non-fatal UI state sync */ }
}

async function openProjectsDialog(): Promise<void> {
  closeContextMenu();
  if (!authenticated) { openAuthDialog('Sign in to manage projects.'); return; }
  const data = await (await api('/api/projects')).json() as {
    activeProjectId?: string; projects: ProjectSummary[]; usage: UsageInfo;
  };
  element('projects-usage').textContent = `Account storage: ${formatBytes(data.usage.ownerDiskBytes)} / ${formatBytes(data.usage.maxOwnerDiskBytes)}`;
  const list = element('project-list');
  list.replaceChildren();
  for (const project of data.projects) {
    const item = document.createElement('li');
    item.className = 'project-item' + (project.active ? ' active' : '');
    const badge = document.createElement('span');
    badge.className = 'symbol-badge symbol-badge-sm';
    badge.setAttribute('aria-hidden', 'true');
    setSymbolBadge(badge, 'project');
    const meta = document.createElement('div');
    meta.className = 'project-item-meta';
    const title = document.createElement('strong');
    title.textContent = project.name + (project.active ? ' (active)' : '');
    const details = document.createElement('span');
    details.textContent = `Rev ${project.revision} · ${project.hasProject ? formatBytes(project.diskBytes) : 'Empty'} · ${project.artifactCount} artifacts`;
    meta.append(title, details);
    item.append(badge, meta);
    if (!project.active) {
      const openBtn = document.createElement('button');
      openBtn.type = 'button';
      openBtn.textContent = 'Open';
      openBtn.onclick = () => void run(async () => {
        await api(`/api/projects/${encodeURIComponent(project.projectId)}/select`, { method: 'POST' });
        projectsDialog.close();
        selectedKey = null;
        fieldSelect.value = '';
        resetViewportToEmpty();
        await refresh();
        if (state.hasProject) await displayScene();
        if (activeTabMode === 'optimize') void optimizeController?.refresh();
        status.textContent = `Switched to project "${project.name}".`;
      });
      item.append(openBtn);
    }
    const renameBtn = document.createElement('button');
    renameBtn.type = 'button';
    renameBtn.textContent = 'Rename';
    renameBtn.onclick = () => {
      const next = window.prompt('Rename project', project.name);
      if (!next || next.trim() === project.name) return;
      void run(async () => {
        await api(`/api/projects/${encodeURIComponent(project.projectId)}/rename`, {
          method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ name: next.trim() }),
        });
        await refresh();
        await openProjectsDialog();
      });
    };
    item.append(renameBtn);
    const delBtn = document.createElement('button');
    delBtn.type = 'button';
    delBtn.textContent = 'Delete';
    delBtn.onclick = () => void run(async () => {
      await api(`/api/projects/${encodeURIComponent(project.projectId)}`, { method: 'DELETE' });
      if (project.active) {
        selectedKey = null;
        fieldSelect.value = '';
        resetViewportToEmpty();
      }
      await refresh();
      if (project.active && state.hasProject) await displayScene();
      await openProjectsDialog();
    });
    item.append(delBtn);
    list.append(item);
  }
  const artifactList = element('artifact-list');
  artifactList.replaceChildren();
  const artifacts = state.artifacts ?? [];
  if (!artifacts.length) {
    const none = document.createElement('li');
    none.className = 'muted';
    none.textContent = 'No managed source or result artifacts yet.';
    artifactList.append(none);
  } else if (state.projectId) {
    for (const artifact of artifacts) {
      const row = document.createElement('li');
      row.className = 'artifact-item';
      const label = document.createElement('span');
      label.textContent = `${artifact.fileName} (${artifact.kind}, rev ${artifact.revision}, ${formatBytes(artifact.byteLength)})`;
      const link = document.createElement('a');
      link.href = `/api/projects/${encodeURIComponent(state.projectId)}/artifacts/${encodeURIComponent(artifact.id)}`;
      link.textContent = 'Download';
      link.download = artifact.fileName;
      row.append(label, link);
      artifactList.append(row);
    }
  }
  if (!projectsDialog.open) projectsDialog.showModal();
}

element('account-button').onclick = () => openAuthDialog();
element('auth-cancel').onclick = () => authDialog.close();
element('projects-button').onclick = () => void run(openProjectsDialog);
element('projects-close').onclick = () => projectsDialog.close();

async function authenticate(endpoint: '/api/auth/login' | '/api/auth/register'): Promise<void> {
  const username = element<HTMLInputElement>('auth-username').value.trim();
  const password = element<HTMLInputElement>('auth-password').value;
  const err = element('auth-error');
  err.hidden = true;
  try {
    await api(endpoint, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ username, password }),
    });
    authenticated = true;
    authDialog.close();
    element<HTMLInputElement>('auth-password').value = '';
    selectedKey = null;
    fieldSelect.value = '';
    resetViewportToEmpty();
    await refresh();
    if (state.hasProject) await displayScene();
    else status.textContent = `Signed in as ${state.owner?.username ?? username}. Open a project or import a volume mesh.`;
  } catch (error) {
    err.textContent = error instanceof Error ? error.message : String(error);
    err.hidden = false;
  }
}

element<HTMLFormElement>('auth-form').onsubmit = event => { event.preventDefault(); void authenticate('/api/auth/login'); };
element('auth-register').onclick = () => void authenticate('/api/auth/register');
element('auth-logout').onclick = () => {
  authDialog.close();
  void run(async () => {
    await api('/api/auth/logout', { method: 'POST' });
    authenticated = false;
    selectedKey = null;
    fieldSelect.value = '';
    state = { revision: 0, hasProject: false };
    resetViewportToEmpty();
    element('model-tree').innerHTML = '<p class="muted">Sign in to inspect your projects.</p>';
    renderInspectorCard('model', 'Account', 'Model properties', 'Sign in to inspect or edit a project.');
    element('object-actions').replaceChildren();
    element('project-name').textContent = 'Signed out';
    element('project-summary').textContent = 'Sign in or create an account to continue.';
    element('revision').textContent = 'No project';
    updateAccountBadge();
    status.textContent = 'Signed out.';
    openAuthDialog();
  });
};

element<HTMLFormElement>('project-create-form').onsubmit = event => {
  event.preventDefault();
  const input = element<HTMLInputElement>('new-project-name');
  const name = input.value.trim();
  void run(async () => {
    await api('/api/projects', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ name: name || 'Untitled project', activate: true }),
    });
    input.value = '';
    projectsDialog.close();
    selectedKey = null;
    fieldSelect.value = '';
    resetViewportToEmpty();
    await refresh();
    status.textContent = `Created project "${state.projectName ?? 'Untitled project'}".`;
  });
};

// --- Context menu ---
function closeContextMenu(): void {
  contextMenu.hidden = true;
  contextMenu.replaceChildren();
}

function showContextMenu(x: number, y: number, title: string, actions: ContextualAction[], target: TreeNode): void {
  if (!actions.length || state.readOnly || !state.hasProject) return;
  contextMenu.replaceChildren();
  const heading = document.createElement('div');
  heading.className = 'context-menu-title';
  const headingIcon = document.createElement('span');
  headingIcon.className = 'tree-icon';
  headingIcon.setAttribute('aria-hidden', 'true');
  headingIcon.append(createSymbolElement(nodeSymbol(target), 'ppm-symbol'));
  const headingText = document.createElement('span');
  headingText.textContent = title;
  heading.append(headingIcon, headingText);
  contextMenu.append(heading);
  const allActions: ContextualAction[] = [...actions];
  const savedTools = customToolActions(pluginAiController?.getPlugins() ?? []);
  if (savedTools.length > 0 && target.kind !== 'model') {
    allActions.push(...savedTools);
  }
  for (const item of allActions) {
    const button = document.createElement('button');
    button.type = 'button';
    button.setAttribute('role', 'menuitem');
    const icon = document.createElement('span');
    icon.className = 'tree-icon';
    icon.setAttribute('aria-hidden', 'true');
    icon.append(createSymbolElement(actionMenuSymbol(item.action), 'ppm-symbol'));
    const label = document.createElement('span');
    label.textContent = item.label;
    button.append(icon, label);
    if (item.danger) button.className = 'danger';
    button.onclick = () => {
      closeContextMenu();
      if (item.action.startsWith('custom-tool:')) {
        const slug = item.action.slice('custom-tool:'.length);
        toggleCopilotDock(true);
        pluginAiController?.openPluginForRun(slug);
        return;
      }
      openEditor(item.action, target);
    };
    contextMenu.append(button);
  }
  contextMenu.hidden = false;
  const rect = contextMenu.getBoundingClientRect();
  const left = Math.max(8, Math.min(x, window.innerWidth - rect.width - 8));
  const top = Math.max(8, Math.min(y, window.innerHeight - rect.height - 8));
  contextMenu.style.left = `${left}px`;
  contextMenu.style.top = `${top}px`;
}

async function showViewportContextMenu(clientX: number, clientY: number): Promise<void> {
  if (!view || !state.hasProject) return;
  closeContextMenu();
  let pickedPartName: string | null = null;
  try {
    const hit = await view.pick(clientX, clientY);
    if (hit) pickedPartName = view.getActorNameById(hit.actorId);
  } catch { /* non-fatal pick probe */ }

  const entries: Array<{ label: string; symbol: SymbolId; run: () => void }> = [
    { label: 'Fit model', symbol: 'projection', run: () => view?.resetCamera() },
    {
      label: 'Isometric view',
      symbol: 'model',
      run: () => { element<HTMLSelectElement>('camera').value = 'isometric'; view?.setCameraView('isometric'); },
    },
    {
      label: parallelProjection ? 'Switch to Perspective' : 'Switch to Orthographic',
      symbol: 'projection',
      run: () => {
        parallelProjection = !parallelProjection;
        view?.setParallelProjection(parallelProjection);
        syncProjectionButton();
      },
    },
  ];
  if (pickedPartName) {
    const partTarget = pickedPartName;
    entries.push(
      {
        label: `Isolate “${partTarget}”`,
        symbol: 'visibility-on',
        run: () => handleViewportPartIsolationAction('part-isolate', {
          key: `part/${partTarget}`, kind: 'part', name: partTarget, step: null,
          details: '', editor: 'part', creator: null, regionKind: null, children: [],
        }),
      },
      {
        label: `Ghost other parts (20%)`,
        symbol: 'projection',
        run: () => handleViewportPartIsolationAction('part-ghost-others', {
          key: `part/${partTarget}`, kind: 'part', name: partTarget, step: null,
          details: '', editor: 'part', creator: null, regionKind: null, children: [],
        }),
      },
      {
        label: `Hide part “${partTarget}”`,
        symbol: 'visibility-off',
        run: () => togglePartVisibility(partTarget),
      },
    );
  }
  if (hiddenParts.size > 0 || pickedPartName) {
    entries.push({
      label: hiddenParts.size > 0 ? `Show all parts (${hiddenParts.size} hidden)` : 'Show all parts solid',
      symbol: 'visibility-on',
      run: () => handleViewportPartIsolationAction('part-show-all', {
        key: 'all', kind: 'part', name: 'all', step: null,
        details: '', editor: 'part', creator: null, regionKind: null, children: [],
      }),
    });
  }
  entries.push({
    label: 'Clear viewport selection',
    symbol: 'remove',
    run: () => {
      if (selectionEditing()) { meshSelection.apply([], 'replace'); showSelection(); }
      else view?.setSelection('none', [], [], [], []);
    },
  });

  contextMenu.replaceChildren();
  const heading = document.createElement('div');
  heading.className = 'context-menu-title';
  const headingIcon = document.createElement('span');
  headingIcon.className = 'tree-icon';
  headingIcon.setAttribute('aria-hidden', 'true');
  headingIcon.append(createSymbolElement('projection', 'ppm-symbol'));
  const headingText = document.createElement('span');
  headingText.textContent = pickedPartName ? `Viewport · ${pickedPartName}` : 'Viewport';
  heading.append(headingIcon, headingText);
  contextMenu.append(heading);
  for (const entry of entries) {
    const button = document.createElement('button');
    button.type = 'button';
    button.setAttribute('role', 'menuitem');
    const icon = document.createElement('span');
    icon.className = 'tree-icon';
    icon.setAttribute('aria-hidden', 'true');
    icon.append(createSymbolElement(entry.symbol, 'ppm-symbol'));
    const label = document.createElement('span');
    label.textContent = entry.label;
    button.append(icon, label);
    button.onclick = () => { closeContextMenu(); entry.run(); };
    contextMenu.append(button);
  }
  contextMenu.hidden = false;
  const rect = contextMenu.getBoundingClientRect();
  const left = Math.max(8, Math.min(clientX, window.innerWidth - rect.width - 8));
  const top = Math.max(8, Math.min(clientY, window.innerHeight - rect.height - 8));
  contextMenu.style.left = `${left}px`;
  contextMenu.style.top = `${top}px`;
}

window.addEventListener('pointerdown', event => {
  if (!contextMenu.hidden && !contextMenu.contains(event.target as Node)) closeContextMenu();
});
function closeHistoryDrawer(): void {
  historyDrawer.hidden = true;
  activeHistorySeries = null;
}
element('history-close').onclick = () => closeHistoryDrawer();

window.addEventListener('keydown', event => {
  if (event.key !== 'Escape') return;
  if (!contextMenu.hidden) { closeContextMenu(); return; }
  if (!historyDrawer.hidden) { closeHistoryDrawer(); return; }
  if (!editorDrawer.hidden && !importDialog.open && !authDialog.open && !projectsDialog.open) closeEditor();
});

// --- Non-modal draggable floating editor drawer ---
let drawerDrag: { pointerId: number; offsetX: number; offsetY: number } | null = null;
editorHeader.addEventListener('pointerdown', event => {
  if (event.button !== 0 || (event.target as HTMLElement).closest('button')) return;
  if (window.matchMedia('(max-width: 800px)').matches) return;
  const panelRect = editorDrawer.parentElement!.getBoundingClientRect();
  const drawerRect = editorDrawer.getBoundingClientRect();
  drawerDrag = { pointerId: event.pointerId, offsetX: event.clientX - drawerRect.left, offsetY: event.clientY - drawerRect.top };
  editorDrawer.style.left = `${drawerRect.left - panelRect.left}px`;
  editorDrawer.style.top = `${drawerRect.top - panelRect.top}px`;
  editorDrawer.style.right = 'auto';
  try { editorHeader.setPointerCapture(event.pointerId); } catch { /* synthetic */ }
});
editorHeader.addEventListener('pointermove', event => {
  if (!drawerDrag || event.pointerId !== drawerDrag.pointerId) return;
  const panelRect = editorDrawer.parentElement!.getBoundingClientRect();
  const drawerRect = editorDrawer.getBoundingClientRect();
  const minTop = 44;
  const maxLeft = Math.max(8, panelRect.width - drawerRect.width - 8);
  const maxTop = Math.max(minTop, panelRect.height - Math.min(drawerRect.height, 140) - 8);
  const left = Math.max(8, Math.min(event.clientX - panelRect.left - drawerDrag.offsetX, maxLeft));
  const top = Math.max(minTop, Math.min(event.clientY - panelRect.top - drawerDrag.offsetY, maxTop));
  editorDrawer.style.left = `${left}px`;
  editorDrawer.style.top = `${top}px`;
});
editorHeader.addEventListener('pointerup', event => {
  if (!drawerDrag || event.pointerId !== drawerDrag.pointerId) return;
  if (editorHeader.hasPointerCapture(event.pointerId)) editorHeader.releasePointerCapture(event.pointerId);
  drawerDrag = null;
});
editorHeader.addEventListener('pointercancel', () => { drawerDrag = null; });

function resetDrawerPosition(): void {
  editorDrawer.style.left = '';
  editorDrawer.style.top = '';
  editorDrawer.style.right = '';
}

function closeEditor(): void {
  stopAmplitudeEditor?.();
  stopAmplitudeEditor = null;
  stopAnalysisRunner?.();
  stopAnalysisRunner = null;
  activeAction = null;
  selectionKey = '';
  editorDrawer.hidden = true;
  editorDrawer.removeAttribute('data-action');
  editorTabs.hidden = true;
  editorTabs.replaceChildren();
  element('editor-fields').replaceChildren();
  showSelection();
}
element('editor-close').onclick = () => closeEditor();
element('cancel-edit').onclick = () => closeEditor();

function handleViewportPartIsolationAction(actionKind: string, target?: TreeNode): boolean {
  if (!view || !target) return false;
  const allParts = (state.parts ?? []).map(p => p.name);
  if (actionKind === 'part-isolate' || actionKind === 'part-hide-others') {
    hiddenParts.clear();
    for (const p of allParts) {
      if (p !== target.name) hiddenParts.add(p);
      view.setPartVisibility(p, p === target.name);
    }
    syncPartVisibilityRows();
    status.textContent = `Isolated part "${target.name}".`;
    return true;
  }
  if (actionKind === 'part-ghost-others') {
    hiddenParts.clear();
    for (const p of allParts) {
      view.setPartVisibility(p, true);
      view.setPartOpacity(p, p === target.name ? 1 : 0.2);
    }
    syncPartVisibilityRows();
    status.textContent = `Focused "${target.name}" with remaining parts ghosted at 20%.`;
    return true;
  }
  if (actionKind === 'part-show-all') {
    hiddenParts.clear();
    view.setAllPartsVisibility(true);
    view.resetAllPartOpacities();
    syncPartVisibilityRows();
    status.textContent = 'All mesh parts restored solid.';
    return true;
  }
  return false;
}

function openEditor(actionKind: string, target?: TreeNode): void {
  if (!state.hasProject || state.readOnly) return;
  if (handleViewportPartIsolationAction(actionKind, target)) return;
  closeContextMenu();
  const wasClosed = editorDrawer.hidden;
  tab(false);
  activeAction = actionKind;
  editorDrawer.dataset.action = actionKind;
  setSymbolBadge(editorSymbol, actionSymbol(actionKind));
  editorCategory.textContent = actionCategory(actionKind);
  editorTitle.textContent = actionTitle(actionKind, target?.kind === 'collection' ? null : target?.name);
  renderEditorTabs(actionKind, target);
  if (wasClosed) resetDrawerPosition();
  editorDrawer.hidden = false;
  renderEditor(actionKind, target);
}

function renderEditorTabs(currentAction: string, target?: TreeNode): void {
  editorTabs.replaceChildren();
  if (currentAction === 'step-add' || currentAction === 'analysis-step-add') {
    editorTabs.hidden = false;
    const stepCreateTabs: Array<[string, string]> = [
      ['step-add', 'Static step'],
      ['analysis-step-add', 'Thermal / Modal / Buckle'],
    ];
    for (const [act, lbl] of stepCreateTabs) {
      const btn = document.createElement('button');
      btn.type = 'button';
      btn.textContent = lbl;
      btn.classList.toggle('active', act === currentAction);
      btn.onclick = () => openEditor(act, target);
      editorTabs.append(btn);
    }
    return;
  }
  const actions = target && target.kind !== 'collection' && target.kind !== 'model' ? itemActions(target) : [];
  if (actions.length <= 1 || currentAction.endsWith('-add')) {
    editorTabs.hidden = true;
    return;
  }
  editorTabs.hidden = false;
  for (const item of actions) {
    const btn = document.createElement('button');
    btn.type = 'button';
    btn.textContent = item.shortLabel ?? item.label;
    btn.classList.toggle('active', item.action === currentAction);
    if (item.danger) btn.classList.add('danger');
    btn.onclick = () => openEditor(item.action, target);
    editorTabs.append(btn);
  }
}

function findTreeNode(key: string | null, nodes: TreeNode[] = state.tree ?? []): TreeNode | undefined {
  if (!key) return undefined;
  for (const node of nodes) {
    if (node.key === key) return node;
    const child = findTreeNode(key, node.children);
    if (child) return child;
  }
  return undefined;
}

function requestRegionPreview(node: TreeNode): void {
  treePreview?.abort();
  treePreview = null;
  if (!node.regionKind || !view || selectionEditing()) return;
  const preview = new AbortController();
  treePreview = preview;
  const revision = state.revision;
  void (async () => {
    try {
      const selection = await (await api('/api/workspace/selection?key=' + encodeURIComponent(node.key),
        { signal: preview.signal })).json() as {
          kind?: string;
          nodes: number[];
          elements?: number[];
          faceNodes?: number[][];
          truncated?: boolean;
          notice?: string | null;
        };
      if (preview.signal.aborted || selectedKey !== node.key || state.revision !== revision || selectionEditing()) return;
      if (selection.kind === 'surface' && selection.faceNodes && selection.faceNodes.length > 0) {
        view?.setSelection('surface', [], [], selection.faceNodes, []);
      } else if (selection.kind === 'element' && selection.elements && selection.elements.length > 0) {
        view?.setSelection('element', selection.elements, [], [], []);
      } else {
        view?.setSelection('node', selection.nodes, [], [], []);
      }
      if (selection.truncated && selection.notice) {
        const hint = document.createElement('p');
        hint.className = 'hint';
        hint.textContent = selection.notice;
        element('object-info').append(hint);
      }
    } catch (error) {
      if (!preview.signal.aborted && selectedKey === node.key && state.revision === revision) {
        const hint = document.createElement('p');
        hint.className = 'hint';
        hint.textContent = 'Preview unavailable: ' + (error instanceof Error ? error.message : String(error));
        element('object-info').append(hint);
      }
    }
  })();
}

function updateTreeSelectionHighlight(): void {
  element('model-tree').querySelectorAll<HTMLElement>('.tree-item-row').forEach(row => {
    const match = row.dataset.key === selectedKey || (row.dataset.key !== undefined && selectedKeys.has(row.dataset.key));
    row.classList.toggle('selected', match);
    row.querySelector('.tree-item-btn')?.classList.toggle('selected', match);
  });
  element('model-tree').querySelectorAll<HTMLElement>('summary[data-key]').forEach(summary => {
    const match = summary.dataset.key === selectedKey || (summary.dataset.key !== undefined && selectedKeys.has(summary.dataset.key));
    summary.classList.toggle('selected', match);
  });
}

function inspect(node: TreeNode, persist = false): void {
  const changed = selectedKey !== node.key;
  selectedKey = node.key;
  if (selectedKeys.size === 0 || !selectedKeys.has(node.key)) {
    selectedKeys.clear();
    selectedKeys.add(node.key);
  }
  if (persist && changed) void persistSelectionKey(selectedKey);
  updateTreeSelectionHighlight();

  const actions = itemActions(node);
  const noteText = node.warningText
    ? node.warningText
    : (!actions.length && node.kind !== 'collection' && node.kind !== 'model'
      ? 'Inspectable object. Dedicated editing is not yet available in this workspace.'
      : undefined);
  renderInspectorCard(
    nodeSymbol(node),
    nodeCategory(node),
    selectedKeys.size > 1 ? `${node.name} (+${selectedKeys.size - 1} selected)` : node.name,
    (node.active === false ? 'Inactive · ' : '') + (node.details || node.kind),
    noteText,
  );

  const actionsContainer = element('object-actions');
  actionsContainer.replaceChildren();
  if (selectedKeys.size > 1) {
    const multiNodes = Array.from(selectedKeys)
      .map(k => findTreeNode(k))
      .filter((n): n is TreeNode => !!n);
    const partNodes = multiNodes.filter(n => n.kind === 'part');
    if (partNodes.length > 0 && partNodes.length === multiNodes.length && view) {
      const hideBtn = document.createElement('button');
      hideBtn.type = 'button';
      hideBtn.textContent = `Hide ${partNodes.length} parts`;
      hideBtn.onclick = () => {
        for (const p of partNodes) {
          hiddenParts.add(p.name);
          view?.setPartVisibility(p.name, false);
        }
        syncPartVisibilityRows();
      };
      const showBtn = document.createElement('button');
      showBtn.type = 'button';
      showBtn.textContent = `Show ${partNodes.length} parts`;
      showBtn.onclick = () => {
        for (const p of partNodes) {
          hiddenParts.delete(p.name);
          view?.setPartVisibility(p.name, true);
        }
        syncPartVisibilityRows();
      };
      actionsContainer.append(hideBtn, showBtn);
    }
  }
  if (actions.length) {
    for (const item of actions) {
      const btn = document.createElement('button');
      btn.type = 'button';
      btn.textContent = item.shortLabel ?? item.label;
      btn.dataset.action = item.action;
      if (item.primary) btn.className = 'primary';
      else if (item.danger) btn.className = 'danger';
      btn.disabled = !state.hasProject || !!state.readOnly;
      btn.onclick = () => openEditor(item.action, node);
      actionsContainer.append(btn);
    }
  }
}

function syncResultsExplorerTree(): void {
  const root = document.getElementById('results-tree-root');
  if (!root) return;
  const idx = fieldSelect.value === '' ? null : Number(fieldSelect.value);
  renderResultsTree(root, {
    hasProject: state.hasProject,
    readOnly: Boolean(state.readOnly),
    hasFrd: Boolean(state.hasFrd),
    fields: state.fields ?? [],
    selectedFieldIndex: Number.isFinite(idx) ? idx : null,
    resultSets: state.resultSets ?? [],
    postProcessing: state.postProcessing ?? null,
    histories: lastHistoryCatalog?.series ?? [],
  }, {
    onSelectField: (fieldIndex) => {
      fieldSelect.value = String(fieldIndex);
      void run(() => displayScene({ fieldIndex }));
    },
    onActivateResultSet: (resultSetId) => {
      void run(async () => {
        await api(`/api/workspace/results/sets/${encodeURIComponent(resultSetId)}/activate`, { method: 'POST' });
        await refresh();
        if ((state.fields?.length ?? 0) > 0) fieldSelect.value = '0';
        await displayScene((state.fields?.length ?? 0) > 0 ? { fieldIndex: 0 } : undefined);
      });
    },
    onFocusCard: (cardId) => {
      resultsSubMode = 'fields';
      syncResultsSubMode();
      focusResultsCard(element('m09-advanced-post-root'), cardId);
    },
    onOpenHistory: (series) => {
      void run(() => openHistorySeries(series));
    },
    onOpenFatigue: () => {
      resultsSubMode = 'fatigue';
      syncResultsSubMode();
    },
  });
}

async function refresh(): Promise<void> {
  const wasReadOnly = state.readOnly;
  state = await (await api('/api/workspace')).json() as State;
  authenticated = true;
  updateAccountBadge();
  const restoredSelection = !selectedKey && !!state.selectedKey;
  if (restoredSelection) selectedKey = state.selectedKey!;
  const summary = state.summary;
  element('project-name').textContent = summary?.name ?? state.projectName ?? 'Untitled workspace';
  element('project-summary').textContent = summary ? `${summary.nodes.toLocaleString()} nodes · ${summary.elements.toLocaleString()} elements` : 'Open a project or import a volume mesh to begin.';
  element('revision').textContent = state.hasProject ? `Revision ${state.revision}${state.readOnly ? ' · Read-only' : ''}` : 'No project';
  for (const id of ['save-project', 'run-analysis-btn', 'export-input', 'export-handoff', 'apply-edit', 'result-file', 'result-dat-file', 'result-field', 'deformation', 'show-field'])
    (element(id) as HTMLButtonElement | HTMLInputElement).disabled = !state.hasProject;
  document.querySelectorAll<HTMLButtonElement>('.scale-preset-btn').forEach(btn => { btn.disabled = !state.hasProject; });
  if (state.readOnly) {
    closeEditor();
    closeHistoryDrawer();
    for (const id of ['run-analysis-btn', 'export-input', 'export-handoff', 'apply-edit', 'result-file', 'result-dat-file'])
      (element(id) as HTMLButtonElement | HTMLInputElement).disabled = true;
    if (!wasReadOnly) {
      tab(true);
      element<HTMLInputElement>('mesh-edges').checked = false;
    }
  }
  renderProvenanceAndHistories();
  void compositeController?.refresh();
  element<HTMLButtonElement>('prepare-tab').disabled = !!state.readOnly;
  element('attach-results').hidden = !!state.readOnly;
  element('read-only-results').hidden = !state.readOnly;
  element<HTMLButtonElement>('undo').disabled = !state.canUndo;
  element<HTMLButtonElement>('redo').disabled = !state.canRedo;
  const unitBadge = element<HTMLButtonElement>('unit-system-badge');
  unitBadge.textContent = state.unitSystem ?? 'mm-kg-s-C';
  unitBadge.disabled = !state.hasProject || !!state.readOnly;

  const oldField = fieldSelect.value;
  fieldSelect.replaceChildren(new Option('Mesh geometry', ''));
  (state.fields ?? []).forEach((field, index) => fieldSelect.add(new Option(`${field.name} · ${field.component} · step ${field.step}, inc ${field.increment} · t=${field.time}`, String(index))));
  if (Array.from(fieldSelect.options).some(option => option.value === oldField)) fieldSelect.value = oldField;

  renderModelTree(restoredSelection);
}

function renderModelTree(restoredSelection = false): void {
  const tree = element('model-tree');
  const existingOpen = Array.from(tree.querySelectorAll<HTMLDetailsElement>('details[open]'))
    .map(node => node.dataset.key)
    .filter((key): key is string => !!key);
  const initial = tree.querySelector('details') === null;
  const storedExpanded = initial ? loadStoredExpandedKeys() : null;
  const expanded = new Set(initial && storedExpanded ? [...storedExpanded] : existingOpen);
  tree.replaceChildren();
  if (!state.hasProject) {
    const empty = document.createElement('p');
    empty.className = 'muted';
    empty.textContent = 'Your model hierarchy will appear here.';
    tree.append(empty);
    renderInspectorCard('model', 'Workspace', 'Model properties', 'Open a project or import a mesh to explore and edit the model tree.');
    element('object-actions').replaceChildren();
    return;
  }
  if (state.readOnly) {
    const note = document.createElement('p');
    note.className = 'muted';
    note.textContent = 'Large project open for viewing. Choose a field in Results to inspect the surface.';
    tree.append(note);
    element('object-actions').replaceChildren();
    return;
  }

  const filterNeedle = treeFilterQuery.trim().toLowerCase();
  function matchesFilter(node: TreeNode): boolean {
    if (!filterNeedle) return true;
    return node.name.toLowerCase().includes(filterNeedle)
      || node.details.toLowerCase().includes(filterNeedle)
      || node.children.some(matchesFilter);
  }

  function containsSelected(node: TreeNode): boolean {
    if (!selectedKey) return false;
    return node.key === selectedKey || selectedKeys.has(node.key) || node.children.some(containsSelected);
  }

  function append(nodes: TreeNode[], parent: HTMLElement): void {
    for (const node of nodes) {
      if (filterNeedle && !matchesFilter(node)) continue;
      const isBranch = node.kind === 'collection' || node.children.length > 0 || node.kind === 'model';
      if (isBranch) {
        const details = document.createElement('details');
        details.dataset.key = node.key;
        details.open = !!filterNeedle || (initial && !storedExpanded
          ? ['model', 'model/mesh', 'model/materials', 'model/steps'].includes(node.key)
          : expanded.has(node.key))
          || ((restoredSelection || !!selectedKey) && containsSelected(node));
        details.addEventListener('toggle', () => saveStoredExpandedKeys());
        const title = document.createElement('summary');
        title.dataset.key = node.key;
        if (node.active === false) title.classList.add('inactive');
        title.classList.toggle('selected', node.key === selectedKey);
        const icon = document.createElement('span');
        icon.className = 'tree-icon';
        icon.setAttribute('aria-hidden', 'true');
        icon.append(createSymbolElement(nodeSymbol(node), 'ppm-symbol'));
        const label = document.createElement('span');
        label.className = 'tree-label';
        label.textContent = node.name;
        title.append(icon, label);
        if (node.hasWarning) {
          const warn = document.createElement('span');
          warn.className = 'tree-warn-badge';
          warn.textContent = '!';
          warn.title = node.warningText ?? 'Review item warning';
          title.append(warn);
        }
        if (node.kind === 'collection' && node.children.length > 0) {
          const count = document.createElement('span');
          count.className = 'tree-count';
          count.textContent = String(node.children.length);
          title.append(count);
        }
        const creates = collectionActions(node);
        if (creates.length > 0) {
          const addBtn = document.createElement('button');
          addBtn.type = 'button';
          addBtn.className = 'tree-action-btn tree-add-btn';
          addBtn.textContent = '+';
          addBtn.title = creates.length === 1 ? creates[0]!.label : `Add to ${node.name}`;
          addBtn.setAttribute('aria-label', creates.length === 1 ? creates[0]!.label : `Add to ${node.name}`);
          addBtn.onclick = event => {
            event.preventDefault();
            event.stopPropagation();
            if (busy) return;
            if (creates.length === 1 || node.creator === 'step') openEditor(creates[0]!.action, node);
            else {
              const rect = addBtn.getBoundingClientRect();
              showContextMenu(rect.right + 4, rect.top, node.name, creates, node);
            }
          };
          title.append(addBtn);
        }
        const isStepNode = node.editor === 'step' || node.editor === 'analysis-step';
        const branchActions = isStepNode ? itemActions(node) : creates;
        if (isStepNode) {
          const moreBtn = document.createElement('button');
          moreBtn.type = 'button';
          moreBtn.className = 'tree-action-btn tree-more-btn';
          moreBtn.textContent = '⋯';
          moreBtn.title = `Actions for ${node.name}`;
          moreBtn.setAttribute('aria-label', `Actions for ${node.name}`);
          moreBtn.onclick = event => {
            event.preventDefault();
            event.stopPropagation();
            if (busy) return;
            inspect(node, true);
            const rect = moreBtn.getBoundingClientRect();
            showContextMenu(rect.right + 4, rect.top, node.name, branchActions, node);
          };
          title.append(moreBtn);
          title.onclick = () => { if (!busy) inspect(node, true); };
          title.ondblclick = event => {
            event.preventDefault();
            if (!busy) { inspect(node, true); openEditor(node.editor === 'analysis-step' ? 'analysis-step-save' : 'step-save', node); }
          };
        } else if (creates.length > 0) {
          title.onclick = () => { if (!busy) inspect(node, false); };
        }
        if (branchActions.length > 0) {
          title.oncontextmenu = event => {
            event.preventDefault();
            if (busy) return;
            if (isStepNode) inspect(node, true);
            showContextMenu(event.clientX, event.clientY, node.name, branchActions, node);
          };
        }
        details.append(title);
        append(node.children, details);
        parent.append(details);
      } else {
        const row = document.createElement('div');
        row.className = 'tree-item-row';
        row.dataset.key = node.key;
        row.classList.toggle('selected', node.key === selectedKey);
        const button = document.createElement('button');
        button.type = 'button';
        button.className = 'tree-item-btn';
        if (node.active === false) button.classList.add('inactive');
        const icon = document.createElement('span');
        icon.className = 'tree-icon';
        icon.setAttribute('aria-hidden', 'true');
        icon.append(createSymbolElement(nodeSymbol(node), 'ppm-symbol'));
        const label = document.createElement('span');
        label.className = 'tree-item-label';
        label.textContent = node.name;
        button.append(icon, label);
        if (node.hasWarning) {
          const warn = document.createElement('span');
          warn.className = 'tree-warn-badge';
          warn.textContent = '!';
          warn.title = node.warningText ?? 'Review item warning';
          button.append(warn);
        }
        button.dataset.key = node.key;
        button.classList.toggle('selected', node.key === selectedKey || selectedKeys.has(node.key));
        button.onclick = event => {
          if (busy) return;
          if (event.ctrlKey || event.metaKey) {
            if (selectedKeys.has(node.key) && selectedKeys.size > 1) selectedKeys.delete(node.key);
            else selectedKeys.add(node.key);
          } else if (event.shiftKey && lastClickedTreeKey) {
            const visibleKeys = Array.from(tree.querySelectorAll<HTMLElement>('.tree-item-row[data-key]'))
              .map(r => r.dataset.key!)
              .filter(Boolean);
            const a = visibleKeys.indexOf(lastClickedTreeKey);
            const b = visibleKeys.indexOf(node.key);
            if (a >= 0 && b >= 0) {
              const [lo, hi] = a <= b ? [a, b] : [b, a];
              selectedKeys.clear();
              for (let i = lo; i <= hi; i++) selectedKeys.add(visibleKeys[i]!);
            }
          } else {
            selectedKeys.clear();
            selectedKeys.add(node.key);
          }
          lastClickedTreeKey = node.key;
          inspect(node, true);
          requestRegionPreview(node);
        };
        const actions = itemActions(node);
        const primary = primaryItemAction(node);
        if (primary) {
          button.ondblclick = () => {
            if (busy) return;
            inspect(node, true);
            openEditor(primary.action, node);
          };
        }
        row.append(button);
        if (node.kind === 'part') {
          row.dataset.partName = node.name;
          const hidden = hiddenParts.has(node.name);
          row.classList.toggle('part-hidden', hidden);
          const eyeBtn = document.createElement('button');
          eyeBtn.type = 'button';
          eyeBtn.className = 'tree-action-btn tree-eye-btn';
          eyeBtn.title = hidden ? `Show part ${node.name}` : `Hide part ${node.name}`;
          eyeBtn.setAttribute('aria-label', hidden ? `Show part ${node.name}` : `Hide part ${node.name}`);
          eyeBtn.setAttribute('aria-pressed', String(!hidden));
          eyeBtn.append(createSymbolElement(hidden ? 'visibility-off' : 'visibility-on', 'ppm-symbol'));
          eyeBtn.onclick = event => {
            event.stopPropagation();
            if (busy) return;
            togglePartVisibility(node.name);
          };
          row.append(eyeBtn);
        }
        if (actions.length > 0) {
          const moreBtn = document.createElement('button');
          moreBtn.type = 'button';
          moreBtn.className = 'tree-action-btn tree-more-btn';
          moreBtn.textContent = '⋯';
          moreBtn.title = `Actions for ${node.name}`;
          moreBtn.setAttribute('aria-label', `Actions for ${node.name}`);
          moreBtn.onclick = event => {
            event.stopPropagation();
            if (busy) return;
            inspect(node, true);
            const rect = moreBtn.getBoundingClientRect();
            showContextMenu(rect.right + 4, rect.top, node.name, actions, node);
          };
          row.append(moreBtn);
          row.oncontextmenu = event => {
            event.preventDefault();
            if (busy) return;
            inspect(node, true);
            showContextMenu(event.clientX, event.clientY, node.name, actions, node);
          };
        }
        parent.append(row);
      }
    }
  }
  append(state.tree ?? [], tree);

  if (selectedKey) {
    const selected = findTreeNode(selectedKey);
    if (selected) inspect(selected, false);
    else {
      selectedKey = null;
      renderInspectorCard('model', 'Workspace', 'Model properties', 'Select an object in the tree to inspect it, or use + / right-click to create.');
      element('object-actions').replaceChildren();
    }
  } else {
    renderInspectorCard('model', 'Workspace', 'Model properties', 'Select an object in the tree to inspect it, or use + / right-click to create.');
    element('object-actions').replaceChildren();
  }
}

function renderEditor(kind: string, selected?: TreeNode): void {
  stopAmplitudeEditor?.();
  stopAmplitudeEditor = null;
  stopAnalysisRunner?.();
  stopAnalysisRunner = null;
  const parent = element('editor-fields');
  parent.replaceChildren();
  const applyButton = element<HTMLButtonElement>('apply-edit');
  applyButton.hidden = false;
  applyButton.disabled = !state.hasProject;

  function input(name: string, label: string, value: string | number = '', type = 'text', container: HTMLElement = parent): HTMLInputElement {
    const wrapper = document.createElement('label'); wrapper.className = 'field'; wrapper.textContent = label;
    const control = document.createElement('input'); control.name = name; control.required = true; control.type = type; control.value = String(value);
    if (type === 'number') control.step = 'any'; else control.maxLength = 128;
    wrapper.append(control); container.append(wrapper); return control;
  }
  function select(name: string, label: string, options: string[], value?: string, container: HTMLElement = parent): HTMLSelectElement {
    const wrapper = document.createElement('label'); wrapper.className = 'field'; wrapper.textContent = label;
    const control = document.createElement('select'); control.name = name; control.required = true;
    options.forEach(option => control.add(new Option(option, option))); if (value && options.includes(value)) control.value = value;
    wrapper.append(control); container.append(wrapper); return control;
  }

  if (isAnalysisTypesAction(kind)) {
    renderAnalysisTypesEditor(parent, kind, state, selected, applyButton, {
      startJob: async (req) => {
        const reply = await json('/api/workspace/jobs', req) as { job: AnalysisJobView };
        await refresh();
        return reply.job;
      },
      fetchJobs: async () => {
        const reply = await (await api('/api/workspace/jobs')).json() as { solvers: SolverCapabilitiesView; jobs: AnalysisJobView[] };
        state.jobs = reply.jobs;
        state.solvers = reply.solvers;
        return reply;
      },
      fetchJob: async (jobId) => {
        const reply = await (await api(`/api/workspace/jobs/${encodeURIComponent(jobId)}`)).json() as { job: AnalysisJobView };
        return reply.job;
      },
      cancelJob: async (jobId) => {
        const reply = await json(`/api/workspace/jobs/${encodeURIComponent(jobId)}/cancel`, {}) as { job: AnalysisJobView };
        await refresh();
        return reply.job;
      },
      openJobResults: async (jobId) => {
        await run(async () => {
          await json(`/api/workspace/jobs/${encodeURIComponent(jobId)}/open-results`, {});
          closeEditor();
          await refresh();
          tab(true);
          if ((state.fields?.length ?? 0) > 0) fieldSelect.value = '0';
          await displayScene();
          status.textContent = 'Solver results attached and displayed in 3D.';
        });
      },
      downloadCodeAster: async () => {
        const response = await api('/api/workspace/download/code-aster');
        const url = URL.createObjectURL(await response.blob());
        const link = document.createElement('a');
        link.href = url;
        link.download = `analysis-r${state.revision}-code-aster.zip`;
        document.body.append(link);
        link.click();
        link.remove();
        setTimeout(() => URL.revokeObjectURL(url), 60000);
      },
      preflightLint: async () => {
        const res = await (await api('/api/workspace/jobs/preflight')).json() as {
          report: { valid: boolean; errors: { code: string; message: string }[]; warnings: { code: string; message: string }[]; estimatedDofs: number };
        };
        return res.report;
      },
      registerCleanup: (fn) => { stopAnalysisRunner = fn; },
    });
  } else if (isGeometryMeshingAction(kind)) {
    renderGeometryMeshingEditor(parent, kind, state, selected, applyButton, {
      fetchGeometry: async () => (await api('/api/workspace/geometry')).json() as Promise<GeometryInspectionView>,
      downloadCad: (format, volumeTag, stlSize) => {
        const params = new URLSearchParams({ format });
        if (volumeTag !== undefined && Number.isFinite(volumeTag)) params.set('volumeTag', String(volumeTag));
        if (stlSize !== undefined && Number.isFinite(stlSize) && stlSize > 0) params.set('stlSize', String(stlSize));
        window.location.href = '/api/workspace/geometry/export?' + params.toString();
      },
      openAction: (nextAction) => openEditor(nextAction, selected),
    });
  } else if (isMeshToolsAction(kind)) {
    renderMeshToolsEditor(parent, kind, state, selected, applyButton, {
      fetchQuality: async () => (await api('/api/workspace/mesh/quality')).json() as Promise<MeshQualityReportView>,
      highlightElements: (elementIds) => {
        if (!view) return;
        view.setSelection('element', elementIds, [], [], []);
        status.textContent = `Highlighted ${elementIds.length.toLocaleString()} inverted / degenerate element(s).`;
      },
      saveInvertedSet: async (setName) => {
        await run(async () => {
          await json('/api/workspace/edit', { action: 'mesh-inverted-set', name: setName });
          selectedKey = `model/mesh/element-sets/${encodeURIComponent(setName)}`;
          closeEditor();
          await refresh();
          status.textContent = `Created diagnostic element set "${setName}".`;
        });
      },
      deleteInvertedElements: async (elementIds) => {
        await run(async () => {
          await json('/api/workspace/edit', { action: 'mesh-delete-elements', elements: elementIds });
          selectedKey = 'model/mesh';
          closeEditor();
          fieldSelect.value = '';
          await refresh();
          await displayScene();
          status.textContent = `Deleted ${elementIds.length.toLocaleString()} bad element(s). Undo restores the exact mesh.`;
        });
      },
      appendMeshFile: async (file, dialect) => {
        const ext = file.name.slice(file.name.lastIndexOf('.')).toLowerCase();
        const response = await api('/api/workspace/mesh/append', {
          method: 'POST',
          headers: {
            'Content-Type': 'application/octet-stream',
            'X-File-Extension': ext,
            'X-File-Name': encodeURIComponent(file.name),
            'X-Inp-History-Dialect': dialect,
          },
          body: file,
        });
        const data = await response.json() as { revision: number; report: MeshAppendReportView };
        fieldSelect.value = '';
        await refresh();
        await displayScene();
        status.textContent = `Appended ${data.report.addedElements.toLocaleString()} elements into revision ${state.revision}.`;
        return data.report;
      },
    });
  } else if (isStaticAuthoringAction(kind)) {
    renderStaticAuthoringEditor(parent, kind, state, selected, applyButton);
  } else if (kind.startsWith('step-')) {
    renderStepEditor(parent, kind, state.steps ?? [], selected, state.stepEditingError, applyButton);
  } else if (kind.startsWith('amplitude-')) {
    stopAmplitudeEditor = renderAmplitudeEditor(parent, kind, state, selected, api, () => state.revision, applyButton);
  } else if (kind.startsWith('boundary-')) {
    const chosen = state.supports?.find(item => item.name === selected?.name && item.step === selected?.step) ?? state.supports?.[0];
    const bcStepNames = (state.analysisSteps?.filter(item => item.supportsMechanicalBCs) ?? state.steps ?? []).map(item => item.name);
    const steps = select('step', 'Analysis step', bcStepNames, selected?.step ?? chosen?.step);
    const names = kind === 'boundary-add' ? input('name', 'Support name', 'Displacement-support') : select('name', 'Support', []);
    const panel = document.createElement('div'); parent.append(panel);
    const dofNames = ['U1', 'U2', 'U3', 'UR1', 'UR2', 'UR3'];
    const details = () => {
      panel.replaceChildren();
      const current = kind === 'boundary-add' ? undefined : state.supports?.find(item => item.step === steps.value && item.name === names.value);
      applyButton.disabled = !state.hasProject || (kind !== 'boundary-add' && !current) || (kind === 'boundary-save' && !!current?.editingError);
      if (kind === 'boundary-remove') {
        const hint = document.createElement('p'); hint.className = 'hint'; hint.textContent = 'Remove this support from this step. Undo restores it.'; panel.append(hint); return;
      }
      if (kind === 'boundary-rename') { input('newName', 'New support name', current?.name ?? '', 'text', panel); return; }
      if (current?.editingError) { const note = document.createElement('p'); note.className = 'hint'; note.textContent = current.editingError; panel.append(note); return; }
      if (kind === 'boundary-save') input('newName', 'Support name', current?.name ?? '', 'text', panel);
      select('region', 'Node set', (state.nodeSets ?? []).filter(set => set.nodes > 0).map(set => set.name), current?.region, panel);
      const csNames = ['Global', ...(state.coordinateSystems ?? []).map(cs => cs.name)];
      select('coordinateSystem', 'Coordinate system', csNames, current?.coordinateSystem ?? 'Global', panel);
      const type = select('boundaryKind', 'Support type', [current?.kind ?? 'DisplacementRotation'], current?.kind, panel);
      type.options[0]!.text = current?.kind === 'Fixed' ? 'Fixed support (all DOFs at zero)' : 'Displacement / rotation';
      if (current?.kind !== 'Fixed') dofNames.forEach((name, index) => {
        const dof = current?.dofs[index] ?? { mode: index === 0 ? 'Prescribed' : 'Free', value: 0 };
        const mode = select('dofMode' + index, name + ' mode', index < 3 ? ['Free', 'Fixed', 'Prescribed'] : ['Free', 'Prescribed'], dof.mode, panel);
        const value = input('dofValue' + index, name + (index < 3 ? ' value (model length units)' : ' value (rad)'), dof.value ?? 0, 'number', panel);
        const changed = () => { value.disabled = mode.value !== 'Prescribed'; value.required = !value.disabled; value.parentElement!.hidden = value.disabled; };
        mode.onchange = changed; changed();
      });
      const hint = document.createElement('p'); hint.className = 'hint';
      hint.textContent = `Free leaves a DOF unconstrained; prescribe 0 to constrain it to zero. Fixed holds a translation at its current value and can only be combined with Free. Amplitude: ${current?.amplitude ?? 'Default'}. Coordinates: ${current?.coordinateSystem ?? 'Global'}. Editing applies only to this step. Rotations require rotational DOFs; ordinary solid mesh nodes do not use them.`;
      panel.append(hint);
    };
    const updateNames = () => {
      if (names instanceof HTMLSelectElement) {
        names.replaceChildren(...(state.supports ?? []).filter(item => item.step === steps.value).map(item => new Option(item.name, item.name)));
        if (chosen?.step === steps.value) names.value = chosen.name;
      }
      details();
    };
    steps.onchange = updateNames;
    if (names instanceof HTMLSelectElement) names.onchange = details;
    updateNames();
  } else if (kind === 'material-remove') {
    const assigned = new Set((state.sections ?? []).map(item => item.material.toLowerCase()));
    const unused = (state.materialIdentities ?? []).filter(item => !assigned.has(item.name.toLowerCase()));
    const targetInUse = selected?.editor === 'material' && assigned.has(selected.name.toLowerCase());
    if (targetInUse) {
      const hint = document.createElement('p'); hint.className = 'hint';
      hint.textContent = `${selected!.name} is assigned to a section. Reassign its sections before removal.`;
      parent.append(hint);
      applyButton.disabled = true;
    } else {
      select('name', 'Unused material', unused.map(item => item.name), selected?.name);
      const hint = document.createElement('p'); hint.className = 'hint';
      hint.textContent = unused.length ? 'Remove this unused material. Undo restores it.' : 'All materials are assigned. Reassign their sections before removal.';
      parent.append(hint);
      applyButton.disabled = unused.length === 0;
    }
  } else if (kind === 'material-rename') {
    const materials = state.materialIdentities ?? [];
    select('name', 'Material', materials.map(item => item.name), selected?.name);
    input('newName', 'New material name', 'Renamed-material');
  } else if (kind === 'material-add' || kind === 'material-save') {
    const material = state.materials?.find(item => item.name === selected?.name) ?? state.materials?.[0];
    if (kind === 'material-save') {
      const control = select('name', 'Material', (state.materials ?? []).map(item => item.name), material?.name);
      control.onchange = () => {
        const item = state.materials?.find(value => value.name === control.value);
        if (item) { (parent.querySelector('[name=e]') as HTMLInputElement).value = String(item.youngsModulus); (parent.querySelector('[name=nu]') as HTMLInputElement).value = String(item.poissonsRatio); }
      };
    } else input('name', 'Material name', 'New-material');
    input('e', 'Elastic modulus', kind === 'material-save' ? material?.youngsModulus ?? 210000 : 210000, 'number');
    input('nu', 'Poisson ratio', kind === 'material-save' ? material?.poissonsRatio ?? .3 : .3, 'number');
  } else if (kind === 'section-assign') {
    const chosenSection = state.sections?.find(item => item.section === selected?.name) ?? state.sections?.[0];
    const secSelect = select('name', 'Solid section', (state.sections ?? []).map(item => item.section), chosenSection?.section);
    const matSelect = select('region', 'Material', (state.materials ?? []).map(item => item.name), chosenSection?.material);
    secSelect.onchange = () => {
      const cur = state.sections?.find(item => item.section === secSelect.value);
      if (cur) matSelect.value = cur.material;
    };
  } else if (kind === 'section-add') {
    input('name', 'Section name', 'New-section');
    select('material', 'Material', (state.materialIdentities ?? []).map(item => item.name));
    const regions = state.sectionRegions ?? [];
    const region = select('region', 'Part or element set', []);
    regions.forEach(item => region.add(new Option(`${item.name} · ${item.regionType === 'PartName' ? 'part' : 'element set'} · ${item.elements} elements`, `${item.regionType}:${item.name}`)));
  } else if (kind === 'section-rename') {
    select('name', 'Solid section', (state.sections ?? []).map(item => item.section), selected?.name);
    input('newName', 'New section name', 'Renamed-section');
  } else if (kind === 'section-remove') {
    select('name', 'Solid section', (state.sections ?? []).map(item => item.section), selected?.name);
    const hint = document.createElement('p'); hint.className = 'hint';
    hint.textContent = 'Removing a section leaves its material and region in place. Elements it covered may become unassigned. Undo restores it.';
    parent.append(hint);
  } else if (kind === 'section-active') {
    const sections = state.sections ?? [];
    const control = select('name', 'Solid section', sections.map(item => item.section), selected?.name);
    const stateControl = select('active', 'State', ['Active', 'Inactive']);
    const update = () => { stateControl.value = sections.find(item => item.section === control.value)?.active ? 'Inactive' : 'Active'; };
    control.onchange = update; update();
  } else if (kind === 'nodeset-remove' || kind === 'elementset-remove' || kind === 'surface-remove') {
    const list = kind === 'nodeset-remove' ? state.nodeSets ?? [] : kind === 'surface-remove' ? state.surfaces ?? [] : state.elementSets ?? [];
    const unused = list.filter(set => set.dependents.length === 0);
    const selectedItem = selected ? list.find(set => set.name === selected.name) : undefined;
    if (selectedItem && selectedItem.dependents.length > 0) {
      const hint = document.createElement('p'); hint.className = 'hint';
      hint.textContent = `${selectedItem.name} is referenced by: ${selectedItem.dependents.join(', ')}. Reassign those definitions before removal.`;
      parent.append(hint);
      applyButton.disabled = true;
    } else {
      select('name', kind === 'nodeset-remove' ? 'Unused node set' : kind === 'surface-remove' ? 'Unused surface' : 'Unused element set', unused.map(set => set.name), selected?.name);
      const hint = document.createElement('p'); hint.className = 'hint';
      hint.textContent = unused.length ? 'Remove this unused region. Undo restores its identity and membership.' : 'All regions are referenced. Reassign their definitions before removal.';
      parent.append(hint);
      applyButton.disabled = unused.length === 0;
    }
  } else if (selectionTarget()) {
    const target = selectionTarget()!;
    const noun = target === 'nodes' ? 'Node set' : target === 'elements' ? 'Element set' : 'Surface';
    let key = `${target}:add:${state.revision}`;
    let existing: string | null = null;
    if (kind.endsWith('-add')) input('name', `${noun} name`, 'New-set');
    else {
      const sets = target === 'nodes' ? state.summary?.nodeSets ?? [] : target === 'elements' ? (state.elementSets ?? []).map(item => item.name)
        : (state.surfaces ?? []).filter(item => item.type === 'Element').map(item => item.name);
      const control = select('name', noun, sets, selected?.name && sets.includes(selected.name) ? selected.name : undefined);
      const rename = input('newName', 'Name', control.value);
      control.onchange = () => { rename.value = control.value; renderSelectionKey(`${target}:save:${control.value}:${state.revision}`, control.value); };
      key = `${target}:save:${control.value}:${state.revision}`;
      existing = control.value || null;
    }
    renderSelectionControls(parent);
    renderSelectionKey(key, existing);
  } else if (kind === 'unit-system-save') {
    select('unitSystem', 'Unit system', ['MM_TON_S_C', 'M_KG_S_C', 'M_TON_S_C', 'IN_LB_S_F', 'UNIT_LESS'], state.unitSystem ?? 'MM_TON_S_C');
    const note = document.createElement('p');
    note.className = 'hint';
    note.textContent = 'Switching units updates the solver deck unit system and material library conversions cleanly on the next revision.';
    parent.append(note);
  } else if (kind === 'material-library-add') {
    const templateSel = select('templateId', 'Engineering material preset', ['steel-s235', 'steel-304', 'alu-6061-t6', 'alu-7075-t6', 'ti-6al-4v', 'copper-c110'], 'steel-s235');
    input('name', 'Material name (optional override)', 'Steel_S235', 'text').required = false;
    const plasticLbl = document.createElement('label'); plasticLbl.className = 'selection-check';
    const plasticChk = document.createElement('input'); plasticChk.type = 'checkbox'; plasticChk.name = 'includePlastic'; plasticChk.checked = true;
    plasticLbl.append(plasticChk, ' Include isotropic plasticity curve');
    const thermalLbl = document.createElement('label'); thermalLbl.className = 'selection-check';
    const thermalChk = document.createElement('input'); thermalChk.type = 'checkbox'; thermalChk.name = 'includeThermal'; thermalChk.checked = true;
    thermalLbl.append(thermalChk, ' Include thermal conductivity, Cp & CTE');
    const preview = document.createElement('div'); preview.className = 'hint'; preview.textContent = 'Loading unit-aware library…';
    parent.append(plasticLbl, thermalLbl, preview);
    void (async () => {
      try {
        const res = await (await api('/api/workspace/materials/library')).json() as {
          templates: { templateId: string; name: string; category: string; unitSystem: string; e: number; nu: number; density: number; notes: string }[];
        };
        const nameInput = parent.querySelector<HTMLInputElement>('input[name="name"]');
        const prev = templateSel.value;
        templateSel.replaceChildren();
        for (const t of res.templates) {
          templateSel.add(new Option(`${t.name} (${t.category})`, t.templateId));
        }
        if (res.templates.some(t => t.templateId === prev)) templateSel.value = prev;
        const syncPreview = () => {
          const item = res.templates.find(t => t.templateId === templateSel.value);
          if (!item) return;
          if (nameInput && (!nameInput.value || res.templates.some(t => t.name === nameInput.value))) nameInput.value = item.name;
          preview.textContent = `[${item.unitSystem}] E=${item.e.toPrecision(4)}, ν=${item.nu}, ρ=${item.density.toExponential(3)} — ${item.notes}`;
        };
        templateSel.onchange = syncPreview;
        syncPreview();
      } catch (err) {
        preview.textContent = err instanceof Error ? err.message : String(err);
      }
    })();
  } else if (kind === 'keywords-edit') {
    const info = document.createElement('p');
    info.className = 'hint';
    info.textContent = 'Inspect, toggle, edit or clear custom CalculiX deck cards. Clearing all cards restores full GUI authoring across the tree.';
    const listWrap = document.createElement('div'); listWrap.className = 'var-grid-box';
    const clearBtn = document.createElement('button'); clearBtn.type = 'button'; clearBtn.className = 'danger';
    clearBtn.textContent = 'Clear all custom keywords (Unlock GUI)';
    const addCardBtn = document.createElement('button'); addCardBtn.type = 'button';
    addCardBtn.textContent = '+ Add keyword card';
    const hiddenJson = document.createElement('input'); hiddenJson.type = 'hidden'; hiddenJson.name = 'keywordsJson'; hiddenJson.value = '[]';
    const btnStrip = document.createElement('div'); btnStrip.className = 'selection-buttons';
    btnStrip.append(addCardBtn, clearBtn);
    parent.append(info, listWrap, btnStrip, hiddenJson);

    let entries: { path: number[]; data: string; active: boolean }[] = [];
    const syncRows = () => {
      hiddenJson.value = JSON.stringify(entries);
      listWrap.replaceChildren();
      if (entries.length === 0) {
        const p = document.createElement('p'); p.className = 'muted'; p.textContent = 'No custom CalculiX keywords in model.';
        listWrap.append(p);
        return;
      }
      entries.forEach((entry, idx) => {
        const box = document.createElement('div'); box.className = 'm12-subrow';
        const top = document.createElement('div'); top.className = 'm09-inline-row';
        const chkLbl = document.createElement('label'); chkLbl.className = 'm09-check';
        const chk = document.createElement('input'); chk.type = 'checkbox'; chk.checked = entry.active;
        chk.onchange = () => { entry.active = chk.checked; hiddenJson.value = JSON.stringify(entries); };
        chkLbl.append(chk, `Card #${idx + 1} · Path [${entry.path.join(', ')}]`);
        const del = document.createElement('button'); del.type = 'button'; del.className = 'm09-chip-btn danger'; del.textContent = '×';
        del.onclick = () => { entries.splice(idx, 1); syncRows(); };
        top.append(chkLbl, del);
        const ta = document.createElement('textarea'); ta.rows = 3; ta.value = entry.data;
        ta.oninput = () => { entry.data = ta.value; hiddenJson.value = JSON.stringify(entries); };
        box.append(top, ta);
        listWrap.append(box);
      });
    };
    addCardBtn.onclick = () => {
      entries.push({ path: [entries.length], data: '*EL PRINT\nS', active: true });
      syncRows();
    };
    clearBtn.onclick = () => { entries = []; syncRows(); };
    void (async () => {
      try {
        const res = await (await api('/api/workspace/keywords')).json() as { entries: { path: number[]; data: string; active: boolean }[] };
        entries = (res.entries ?? []).map(e => ({ path: [...e.path], data: e.data, active: e.active }));
        syncRows();
      } catch {
        syncRows();
      }
    })();
  } else if (kind === 'contact-auto-detect') {
    input('tolerance', 'Clearance / gap tolerance (model units)', '0.25', 'number');
    input('angleDeg', 'Max face normal angle (deg)', '35', 'number');
    input('frictionCoefficient', 'Optional Coulomb friction (blank = frictionless)', '', 'text').required = false;
    const grpLbl = document.createElement('label'); grpLbl.className = 'selection-check';
    const grpChk = document.createElement('input'); grpChk.type = 'checkbox'; grpChk.name = 'groupByParts'; grpChk.checked = true;
    grpLbl.append(grpChk, ' Group detected surfaces by part pair');
    const previewBtn = document.createElement('button'); previewBtn.type = 'button'; previewBtn.textContent = 'Scan assembly pairs';
    const previewOut = document.createElement('div'); previewOut.className = 'hint';
    previewBtn.onclick = () => void run(async () => {
      const fd = new FormData(element<HTMLFormElement>('edit-form'));
      const res = await json('/api/workspace/contacts/auto-detect', {
        expectedRevision: state.revision,
        tolerance: Number(fd.get('tolerance') ?? 0.25),
        angleDeg: Number(fd.get('angleDeg') ?? 35),
        groupByParts: fd.get('groupByParts') === 'on',
        createInModel: false,
      }) as { report: { pairs: { name: string; masterPart: string; slavePart: string; masterFaceCount: number; slaveFaceCount: number }[] } };
      const pairs = res.report.pairs ?? [];
      previewOut.textContent = pairs.length === 0
        ? 'No matching contact pairs found within tolerance.'
        : `Found ${pairs.length} pair(s): ` + pairs.map(p => `${p.masterPart} ↔ ${p.slavePart} (${p.masterFaceCount}/${p.slaveFaceCount} faces)`).join('; ');
    });
    parent.append(grpLbl, previewBtn, previewOut);
  } else {
    const force = state.forces?.find(item => item.name === selected?.name && item.step === selected?.step) ?? state.forces?.[0];
    const stepNames = (state.analysisSteps?.filter(item => kind === 'support-add' ? item.supportsMechanicalBCs : item.supportsMechanicalLoads) ?? state.steps ?? []).map(item => item.name);
    const step = select('step', 'Analysis step', stepNames, selected?.step ?? force?.step);
    if (kind === 'force-save') {
      const names = select('name', 'Force', []);
      const updateForce = () => {
        const value = state.forces?.find(item => item.name === names.value && item.step === step.value);
        if (value) for (const key of ['f1', 'f2', 'f3'] as const) (parent.querySelector(`[name=${key}]`) as HTMLInputElement).value = String(value[key]);
      };
      const updateNames = () => {
        names.replaceChildren(...(state.forces ?? []).filter(item => item.step === step.value).map(item => new Option(item.name, item.name)));
        if (force?.step === step.value) names.value = force.name;
        updateForce();
      };
      for (const key of ['f1', 'f2', 'f3'] as const) input(key, `${key.toUpperCase()} (or =Param)`, force?.[key] ?? 0, 'text');
      step.onchange = updateNames; names.onchange = updateForce; updateNames();
    } else {
      input('name', kind === 'support-add' ? 'Support name' : 'Force name', kind === 'support-add' ? 'Fixed-support' : 'Nodal-force');
      select('region', 'Node set', state.summary?.nodeSets ?? []);
      if (kind === 'force-add') {
        for (const key of ['f1', 'f2', 'f3']) input(key, `${key.toUpperCase()} (per node, or =Param)`, 0, 'text');
      }
    }
  }
  if (!selectionEditing()) selectionKey = '';
  showSelection();
}

/** What the open editor collects, or null when no selection editor is open. */
function selectionTarget(): 'nodes' | 'elements' | 'faces' | null {
  if (!state.hasProject || !activeAction) return null;
  if (activeAction === 'nodeset-remove' || activeAction === 'elementset-remove' || activeAction === 'surface-remove' ||
      activeAction === 'nodeset-duplicate' || activeAction === 'elementset-duplicate' || activeAction === 'surface-duplicate') return null;
  return activeAction.startsWith('nodeset-') ? 'nodes' : activeAction.startsWith('elementset-') ? 'elements'
    : activeAction.startsWith('surface-') ? 'faces' : null;
}
function selectionEditing(): boolean { return selectionTarget() !== null; }
function selectionNoun(count: number): string {
  const target = selectionTarget();
  return (target === 'elements' ? 'element' : target === 'faces' ? 'face' : 'node') + (count === 1 ? '' : 's');
}
function selectionPath(route: string): string {
  return `/api/workspace/mesh-selection/${selectionTarget() ?? 'nodes'}/${route}`;
}
function showSelection(): void {
  const editing = selectionEditing();
  const target = selectionTarget();
  if (editing) {
    if (target === 'faces') view?.setSelection('surface', [], [], meshSelection.ids.flatMap(id => faceNodes.has(id) ? [faceNodes.get(id)!] : []), []);
    else view?.setSelection(target === 'elements' ? 'element' : 'node', meshSelection.ids, [], [], []);
  } else if (!optimizePickingMode) {
    view?.setSelection('none', [], [], [], []);
  }
  viewport.classList.toggle('selecting', editing || optimizePickingMode !== null);
  const count = document.getElementById('selection-count');
  if (count) count.textContent = `${meshSelection.count.toLocaleString()} ${selectionNoun(meshSelection.count)} selected`;
  const undo = document.getElementById('selection-undo') as HTMLButtonElement | null;
  if (undo) undo.disabled = !meshSelection.canUndo;
}
function selectionTask(task: () => Promise<void>, readOnly = false): void {
  selectionQueue = selectionQueue.then(async () => {
    if (busy && !readOnly) return;
    element('web-error').hidden = true;
    try { await task(); }
    catch (error) { reportError(error instanceof Error ? error.message : String(error)); }
    showSelection();
  });
}
async function selectedIds(route: string, body?: object): Promise<number[]> {
  const path = selectionPath(route);
  const reply = (body ? await json(path, body) : await (await api(path)).json()) as { ids: number[]; faceNodes?: number[][] };
  reply.faceNodes?.forEach((nodes, index) => faceNodes.set(reply.ids[index]!, nodes));
  return reply.ids;
}
function renderSelectionKey(key: string, existingSet: string | null): void {
  if (key === selectionKey) return;
  selectionKey = key;
  initialSelectionExpression = null;
  meshSelection = new MeshSelection();
  faceNodes.clear();
  if (existingSet) selectionTask(async () => {
    if (selectionKey !== key) return;
    try {
      const ids = await selectedIds('set?name=' + encodeURIComponent(existingSet));
      if (selectionKey === key) {
        meshSelection = new MeshSelection(ids);
        initialSelectionExpression = meshSelection.ids.join(',');
      }
    } catch (error) { if (selectionKey === key) throw error; }
  }, true);
}
function renderSelectionControls(parent: HTMLElement): void {
  const box = document.createElement('div'); box.className = 'selection-box';
  const modes: [string, string][] = [['node', 'Node'], ['element', 'Element'], ['edge', 'Edge'], ['face', 'Face'],
    ['edge-angle', 'Edge angle'], ['face-angle', 'Face angle'], ['part', 'Part']];
  const modeLabel = document.createElement('label'); modeLabel.className = 'field'; modeLabel.textContent = 'Select in viewport by';
  const mode = document.createElement('select'); mode.id = 'selection-mode';
  modes.forEach(([value, text]) => mode.add(new Option(text, value))); mode.value = selectionMode;
  modeLabel.append(mode);
  const angleLabel = document.createElement('label'); angleLabel.className = 'field'; angleLabel.textContent = 'Angle limit (degrees)';
  const angle = document.createElement('input'); angle.id = 'selection-angle'; angle.type = 'number'; angle.min = '0'; angle.max = '180'; angle.step = 'any';
  angle.value = String(selectionAngle); angleLabel.append(angle);
  const rectangleLabel = document.createElement('label'); rectangleLabel.className = 'selection-check';
  const rectangle = document.createElement('input'); rectangle.id = 'selection-by-rectangle'; rectangle.type = 'checkbox';
  rectangleLabel.append(rectangle, ' Rectangle selection (drag in the viewport)');
  const update = () => {
    selectionMode = mode.value;
    angleLabel.hidden = !selectionMode.endsWith('-angle');
    rectangle.disabled = !['node', 'element', 'part'].includes(selectionMode);
    if (rectangle.disabled) selectionRectangle = false;
    rectangle.checked = selectionRectangle;
  };
  mode.onchange = update;
  angle.onchange = () => { const value = Number(angle.value); if (Number.isFinite(value) && value >= 0 && value <= 180) selectionAngle = value; else angle.value = String(selectionAngle); };
  rectangle.onchange = () => { selectionRectangle = rectangle.checked; };
  const count = document.createElement('p'); count.id = 'selection-count'; count.className = 'selection-count';
  const buttons = document.createElement('div'); buttons.className = 'selection-buttons';
  const button = (id: string, text: string, onClick: () => void) => {
    const control = document.createElement('button'); control.type = 'button'; control.id = id; control.textContent = text; control.onclick = onClick;
    buttons.append(control); return control;
  };
  button('selection-undo', 'Undo selection', () => { meshSelection.undo(); showSelection(); });
  button('selection-clear', 'Clear', () => { meshSelection.apply([], 'replace'); showSelection(); });
  button('selection-all', 'All', () => selectionTask(async () => { meshSelection.apply(await selectedIds('universe'), 'replace'); }));
  button('selection-invert', 'Invert', () => selectionTask(async () => { meshSelection.apply(await selectedIds('universe'), 'invert'); }));
  const idsLabel = document.createElement('label'); idsLabel.className = 'field'; idsLabel.hidden = selectionTarget() === 'faces';
  idsLabel.textContent = `${selectionTarget() === 'elements' ? 'Element' : 'Node'} IDs or START:END[:STEP] ranges`;
  const ids = document.createElement('input'); ids.id = 'selection-ids'; ids.type = 'text'; ids.maxLength = 60000; ids.placeholder = '1, 5, 20:40'; idsLabel.append(ids);
  const idButtons = document.createElement('div'); idButtons.className = 'selection-buttons'; idButtons.hidden = selectionTarget() === 'faces';
  for (const [id, text, operation] of [['selection-ids-replace', 'Replace', 'replace'], ['selection-ids-add', 'Add', 'add'], ['selection-ids-remove', 'Remove', 'subtract']] as [string, string, SelectionOperation][]) {
    const control = document.createElement('button'); control.type = 'button'; control.id = id; control.textContent = text;
    control.onclick = () => selectionTask(async () => {
      if (!ids.value.trim()) throw new Error('Enter IDs or ranges first.');
      meshSelection.apply(await selectedIds('ids', { expression: ids.value }), operation);
    });
    idButtons.append(control);
  }
  const hint = document.createElement('p'); hint.className = 'hint';
  hint.textContent = 'Click the mesh to select. Shift adds, Ctrl removes, Shift+Ctrl keeps the overlap. Nothing changes in the model until you apply.';
  box.append(modeLabel, angleLabel, rectangleLabel, count, buttons, idsLabel, idButtons, hint);
  parent.append(box);
  update();
}

async function pickSelection(clientX: number, clientY: number, operation: SelectionOperation): Promise<void> {
  if (!view) return;
  requireUndeformed();
  const candidate = await view.pick(clientX, clientY);
  const triangle = candidate ? view.getTriangleSourceNodeIds(candidate.chunkId, candidate.primitiveIndex) : null;
  if (!candidate || !triangle) { status.textContent = 'No mesh under the pointer.'; return; }
  if (optimizePickingMode && !selectionEditing()) {
    const reply = await json('/api/workspace/mesh-selection/faces/pick', {
      mode: optimizePickingMode.mode,
      elementId: candidate.sourceElementId,
      triangleNodes: triangle,
      point: candidate.worldPosition,
      angle: optimizePickingMode.angle,
    }) as { ids: number[]; faceNodes?: number[][] };
    const map = new Map<number, readonly number[]>();
    reply.faceNodes?.forEach((nodes, idx) => { const id = reply.ids[idx]; if (id !== undefined) map.set(id, nodes); });
    optimizeController?.onPickedFaces(reply.ids, map, operation);
    status.textContent = `Optimize morph surface updated (${reply.ids.length.toLocaleString()} face(s) picked).`;
    return;
  }
  const ids = await selectedIds('pick', {
    mode: selectionMode, elementId: candidate.sourceElementId, triangleNodes: triangle, point: candidate.worldPosition, angle: selectionAngle });
  meshSelection.apply(ids, operation);
  status.textContent = `Selection ${operation === 'replace' ? 'set to' : 'updated with'} ${ids.length.toLocaleString()} ${selectionNoun(ids.length)}.`;
}
async function rectangleSelection(startX: number, startY: number, endX: number, endY: number, operation: SelectionOperation): Promise<void> {
  if (!view) return;
  requireUndeformed();
  const frustum = view.createFrustum(startX, startY, endX, endY, true);
  const ids = await selectedIds('rectangle', {
    mode: selectionMode, corners: frustum.corners,
    sectionPoint: frustum.sectionPlane?.point ?? null, sectionNormal: frustum.sectionPlane?.normal ?? null });
  meshSelection.apply(ids, operation);
  status.textContent = `Rectangle resolved ${ids.length.toLocaleString()} ${selectionNoun(ids.length)} in the full mesh.`;
}
function requireUndeformed(): void {
  if (displayingField && Number(element<HTMLInputElement>('deformation').value) !== 0)
    throw new Error('Display the mesh geometry, or set the displacement scale to 0, before selecting on the mesh.');
}

const rubberBand = document.createElement('div'); rubberBand.id = 'mesh-rectangle'; rubberBand.hidden = true; document.body.append(rubberBand);
let press: { pointerId: number; x: number; y: number; rectangle: boolean; operation: SelectionOperation } | null = null;
function drawRubberBand(x: number, y: number): void {
  if (!press) return;
  rubberBand.style.left = `${Math.min(press.x, x)}px`; rubberBand.style.top = `${Math.min(press.y, y)}px`;
  rubberBand.style.width = `${Math.abs(x - press.x)}px`; rubberBand.style.height = `${Math.abs(y - press.y)}px`;
}
function drawBoxBand(startX: number, startY: number, x: number, y: number): void {
  rubberBand.style.left = `${Math.min(startX, x)}px`; rubberBand.style.top = `${Math.min(startY, y)}px`;
  rubberBand.style.width = `${Math.abs(x - startX)}px`; rubberBand.style.height = `${Math.abs(y - startY)}px`;
}
function releaseViewportPointerState(): void {
  press = null;
  boxZoomPress = null;
  rubberBand.hidden = true;
  navController.reset();
}
viewport.addEventListener('contextmenu', event => {
  if (view && state.hasProject) event.preventDefault();
});
viewport.addEventListener('pointerdown', event => {
  if (busy || !view) return;
  closeContextMenu();
  if (boxZoomActive && event.button === 0) {
    boxZoomPress = { pointerId: event.pointerId, x: event.clientX, y: event.clientY };
    try { viewport.setPointerCapture(event.pointerId); } catch { /* synthetic */ }
    rubberBand.hidden = false; drawBoxBand(event.clientX, event.clientY, event.clientX, event.clientY);
    event.preventDefault(); event.stopImmediatePropagation();
    return;
  }
  if (navController.onPointerDown(event)) {
    try { viewport.setPointerCapture(event.pointerId); } catch { /* synthetic */ }
    event.preventDefault(); event.stopImmediatePropagation();
    return;
  }
  if (!selectionEditing() && !optimizePickingMode) return;
  if (event.button !== 0) return;
  press = { pointerId: event.pointerId, x: event.clientX, y: event.clientY, rectangle: selectionEditing() && selectionRectangle, operation: selectionOperation(event) };
  if (!press.rectangle) return;
  try { viewport.setPointerCapture(event.pointerId); } catch { /* synthetic */ }
  rubberBand.hidden = false; drawRubberBand(event.clientX, event.clientY);
  event.preventDefault(); event.stopImmediatePropagation();
}, true);
viewport.addEventListener('pointermove', event => {
  if (boxZoomPress && event.pointerId === boxZoomPress.pointerId) {
    drawBoxBand(boxZoomPress.x, boxZoomPress.y, event.clientX, event.clientY);
    event.preventDefault(); event.stopImmediatePropagation();
    return;
  }
  if (navController.onPointerMove(event)) {
    event.preventDefault(); event.stopImmediatePropagation();
    return;
  }
  if (!press?.rectangle || event.pointerId !== press.pointerId) return;
  drawRubberBand(event.clientX, event.clientY);
  event.preventDefault(); event.stopImmediatePropagation();
}, true);
viewport.addEventListener('pointerup', event => {
  if (boxZoomPress && event.pointerId === boxZoomPress.pointerId) {
    const start = boxZoomPress; boxZoomPress = null;
    rubberBand.hidden = true;
    if (viewport.hasPointerCapture(event.pointerId)) viewport.releasePointerCapture(event.pointerId);
    event.preventDefault(); event.stopImmediatePropagation();
    if (Math.hypot(event.clientX - start.x, event.clientY - start.y) >= 5) {
      view?.boxZoom(start.x, start.y, event.clientX, event.clientY);
    }
    boxZoomActive = false;
    syncBoxZoomButton();
    return;
  }
  if (navController.onPointerUp(event)) {
    if (navController.activePointerId === null && viewport.hasPointerCapture(event.pointerId))
      viewport.releasePointerCapture(event.pointerId);
    event.preventDefault(); event.stopImmediatePropagation();
    return;
  }
  if (!press || event.pointerId !== press.pointerId) return;
  const current = press; press = null;
  const moved = Math.hypot(event.clientX - current.x, event.clientY - current.y) >= 5;
  if (current.rectangle) {
    rubberBand.hidden = true;
    if (viewport.hasPointerCapture(event.pointerId)) viewport.releasePointerCapture(event.pointerId);
    event.preventDefault(); event.stopImmediatePropagation();
    if (moved) { selectionTask(() => rectangleSelection(current.x, current.y, event.clientX, event.clientY, current.operation)); return; }
  }
  if (!moved) selectionTask(() => pickSelection(event.clientX, event.clientY, current.operation));
}, true);
viewport.addEventListener('wheel', event => {
  if (!view || busy) return;
  if (navController.onWheel(event.deltaY)) {
    event.preventDefault(); event.stopImmediatePropagation();
  }
}, { capture: true, passive: false });
viewport.addEventListener('pointercancel', releaseViewportPointerState, true);
viewport.addEventListener('lostpointercapture', releaseViewportPointerState, true);
window.addEventListener('blur', releaseViewportPointerState);

function resolveEquationNumber(raw: string, parameters: readonly { name: string; value: number }[] = []): number {
  const trimmed = raw.trim();
  if (!trimmed.startsWith('=')) return Number(trimmed);
  let expr = trimmed.slice(1).trim();
  const sorted = [...parameters].sort((a, b) => b.name.length - a.name.length);
  for (const p of sorted) {
    const escaped = p.name.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
    expr = expr.replace(new RegExp(`\\b${escaped}\\b`, 'g'), String(p.value));
  }
  if (!/^[\d+\-*/().\sEe]+$/.test(expr)) {
    throw new Error(`Unresolved parameter expression "${trimmed}".`);
  }
  // Safe recursive-descent arithmetic evaluator (no eval/Function).
  let pos = 0;
  const skip = () => { while (pos < expr.length && /\s/.test(expr[pos]!)) pos++; };
  const parseExpr = (): number => {
    let val = parseTerm();
    skip();
    while (pos < expr.length && (expr[pos] === '+' || expr[pos] === '-')) {
      const op = expr[pos++];
      const rhs = parseTerm();
      val = op === '+' ? val + rhs : val - rhs;
      skip();
    }
    return val;
  };
  const parseTerm = (): number => {
    let val = parseFactor();
    skip();
    while (pos < expr.length && (expr[pos] === '*' || expr[pos] === '/')) {
      const op = expr[pos++];
      const rhs = parseFactor();
      val = op === '*' ? val * rhs : val / rhs;
      skip();
    }
    return val;
  };
  const parseFactor = (): number => {
    skip();
    if (expr[pos] === '-') { pos++; return -parseFactor(); }
    if (expr[pos] === '+') { pos++; return parseFactor(); }
    if (expr[pos] === '(') {
      pos++;
      const v = parseExpr();
      skip();
      if (expr[pos] !== ')') throw new Error(`Missing ')' in "${trimmed}".`);
      pos++;
      return v;
    }
    const m = /^\d+(?:\.\d+)?(?:[Ee][+-]?\d+)?/.exec(expr.slice(pos));
    if (!m) throw new Error(`Invalid expression "${trimmed}".`);
    pos += m[0].length;
    return Number(m[0]);
  };
  const out = parseExpr();
  skip();
  if (pos !== expr.length || !Number.isFinite(out)) throw new Error(`Invalid expression "${trimmed}".`);
  return out;
}

element<HTMLFormElement>('edit-form').onsubmit = event => {
  event.preventDefault();
  if (!activeAction) return;
  const currentAction = activeAction;
  void run(async () => {
    status.textContent = 'Validating model edit…';
    const data = new FormData(element<HTMLFormElement>('edit-form'));
    const edit: Record<string, unknown> = { action: currentAction };

    for (const [name, value] of data.entries()) {
      if (name === 'nodes') {
        const tokens = String(value).trim().split(/[\s,;]+/);
        if (tokens.some(token => !/^\d+$/.test(token))) throw new Error('Enter whole, positive node IDs separated by commas or spaces.');
        edit.nodes = tokens.map(Number);
      } else edit[name] = ['e', 'nu', 'f1', 'f2', 'f3'].includes(name) ? resolveEquationNumber(String(value), state.parameters) : String(value);
    }
    if (currentAction.startsWith('step-')) {
      const mutation = stepMutation(element<HTMLFormElement>('edit-form'), currentAction, state.steps ?? []);
      for (const key of Object.keys(edit)) delete edit[key]; Object.assign(edit, mutation);
    }
    if (currentAction === 'amplitude-add' || currentAction === 'amplitude-save') {
      edit.points = parseAmplitudeRows(String(edit.amplitudeRows)); delete edit.amplitudeRows;
      edit.shiftX = Number(edit.shiftX); edit.shiftY = Number(edit.shiftY);
    }
    if (currentAction === 'boundary-add' || currentAction === 'boundary-save') {
      edit.dofs = edit.boundaryKind === 'Fixed' ? [] : Array.from({ length: 6 }, (_, index) => {
        const mode = String(edit['dofMode' + index]);
        const value = mode === 'Prescribed' ? Number(edit['dofValue' + index]) : null;
        if (mode === 'Prescribed' && !Number.isFinite(value)) throw new Error('Enter finite prescribed values.');
        return { mode, value };
      });
      for (const key of Object.keys(edit)) if (key.startsWith('dofMode') || key.startsWith('dofValue')) delete edit[key];
    }
    let geometryChanged = false;
    let customStatusMessage: string | null = null;
    if (currentAction === 'unit-system-save') {
      const res = await json('/api/workspace/unit-system', { expectedRevision: state.revision, unitSystem: String(edit.unitSystem) }) as { unitSystem: string };
      customStatusMessage = `Switched project unit system to ${res.unitSystem}.`;
    } else if (currentAction === 'material-library-add') {
      const fd = new FormData(element<HTMLFormElement>('edit-form'));
      await json('/api/workspace/materials/library', {
        expectedRevision: state.revision,
        templateId: String(fd.get('templateId') ?? ''),
        name: String(fd.get('name') ?? '').trim() || null,
        includePlastic: fd.get('includePlastic') === 'on',
        includeThermal: fd.get('includeThermal') === 'on',
      });
      selectedKey = 'model/materials';
      customStatusMessage = 'Added unit-scaled engineering material from library.';
    } else if (currentAction === 'keywords-edit') {
      const parsedEntries = JSON.parse(String(edit.keywordsJson ?? '[]')) as { path: number[]; data: string; active: boolean }[];
      await json('/api/workspace/keywords', { expectedRevision: state.revision, entries: parsedEntries });
      selectedKey = 'model/keywords';
      customStatusMessage = parsedEntries.length === 0
        ? 'Cleared custom CalculiX keywords. Standard GUI model editing unlocked.'
        : `Saved ${parsedEntries.length} custom CalculiX keyword card(s).`;
    } else if (currentAction === 'contact-auto-detect') {
      const fd = new FormData(element<HTMLFormElement>('edit-form'));
      const fricRaw = String(fd.get('frictionCoefficient') ?? '').trim();
      const res = await json('/api/workspace/contacts/auto-detect', {
        expectedRevision: state.revision,
        tolerance: Number(fd.get('tolerance') ?? 0.25),
        angleDeg: Number(fd.get('angleDeg') ?? 35),
        groupByParts: fd.get('groupByParts') === 'on',
        frictionCoefficient: fricRaw ? Number(fricRaw) : null,
        createInModel: true,
      }) as { report: { createdCount: number } };
      selectedKey = 'model/contacts/pairs';
      customStatusMessage = `Auto-created ${res.report.createdCount} contact pair(s) and surfaces.`;
    } else if (isGeometryMeshingAction(currentAction)) {
      const plan = geometryMeshingRequest(element<HTMLFormElement>('edit-form'), currentAction);
      status.textContent = currentAction === 'geometry-remesh'
        ? 'Running Gmsh mesher…'
        : 'Running OpenCASCADE geometry operation and meshing…';
      progress.removeAttribute('value');
      progress.hidden = false;
      const reply = await json(plan.endpoint, plan.body) as { revision: number; report?: CadOperationReportView };
      selectedKey = plan.nextSelectedKey;
      geometryChanged = true;
      if (reply.report) {
        const rep = reply.report;
        const families = rep.elementTypes.map(t => `${t.count} ${t.calculixType}`).join(', ');
        const warn = rep.warnings.length > 0 ? ` Note: ${rep.warnings[0]}` : '';
        customStatusMessage = `${rep.operation} complete: ${rep.afterVolumes} vol, ${rep.afterSurfaces} faces, ${rep.elements} elements (${families}).${warn}`;
      }
    } else if (isMeshToolsAction(currentAction)) {
      if (currentAction === 'mesh-delete-elements') {
        const form = element<HTMLFormElement>('edit-form');
        const fd = new FormData(form);
        let elementsToDelete: number[];
        if (String(fd.get('deleteSource')) === 'set') {
          const setName = String(fd.get('elementSet') ?? '');
          const reply = await (await api('/api/workspace/mesh-selection/elements/set?name=' + encodeURIComponent(setName))).json() as { ids: number[] };
          elementsToDelete = reply.ids;
        } else {
          elementsToDelete = parseElementIdExpression(String(fd.get('elementIds') ?? ''));
        }
        await json('/api/workspace/edit', { action: 'mesh-delete-elements', elements: elementsToDelete });
        selectedKey = 'model/mesh';
        geometryChanged = true;
      } else {
        const { payload, nextSelectedKey } = meshToolsPayload(element<HTMLFormElement>('edit-form'), currentAction);
        await json('/api/workspace/edit', payload);
        selectedKey = nextSelectedKey;
        if (currentAction === 'mesh-transform' || currentAction === 'part-rename') geometryChanged = true;
      }
    } else if (isAnalysisTypesAction(currentAction)) {
      const payload = buildAnalysisTypesEdit(currentAction, new FormData(element<HTMLFormElement>('edit-form')));
      await json('/api/workspace/edit', payload);
      if (currentAction === 'analysis-step-add' || currentAction === 'analysis-step-save') {
        const settings = payload.analysisStepSettings as { name?: string } | undefined;
        if (settings?.name) selectedKey = `model/steps/${encodeURIComponent(settings.name)}`;
      } else if (currentAction === 'analysis-step-duplicate' && payload.newName) {
        selectedKey = `model/steps/${encodeURIComponent(String(payload.newName))}`;
      } else if (currentAction === 'analysis-step-remove') {
        selectedKey = 'model/steps';
      } else if (currentAction === 'material-properties-save' && payload.name) {
        selectedKey = `model/materials/${encodeURIComponent(String(payload.name))}`;
      } else if (currentAction === 'initial-temp-add' || currentAction === 'initial-temp-save') {
        selectedKey = `model/initial-conditions/${encodeURIComponent(String(payload.newName ?? payload.name))}`;
      } else if (currentAction === 'temp-bc-add' || currentAction === 'temp-bc-save') {
        selectedKey = `model/steps/${encodeURIComponent(String(payload.step))}/bcs/${encodeURIComponent(String(payload.newName ?? payload.name))}`;
      } else if (currentAction === 'defined-temp-add' || currentAction === 'defined-temp-save') {
        selectedKey = `model/steps/${encodeURIComponent(String(payload.step))}/defined-fields/${encodeURIComponent(String(payload.newName ?? payload.name))}`;
      } else if (currentAction === 'thermal-load-add' || currentAction === 'thermal-load-save') {
        const tl = payload.thermalLoadSettings as { name?: string } | undefined;
        if (tl?.name) selectedKey = `model/steps/${encodeURIComponent(String(payload.step))}/loads/${encodeURIComponent(tl.name)}`;
      }
    } else if (isStaticAuthoringAction(currentAction)) {
      const { payload, nextSelectedKey } = staticAuthoringPayload(element<HTMLFormElement>('edit-form'), currentAction);
      await json('/api/workspace/edit', payload);
      selectedKey = nextSelectedKey;
    } else if (selectionTarget()) {
      if (meshSelection.count === 0) throw new Error(`Select at least one ${selectionNoun(1)} in the viewport or by ID first.`);
      edit[{ nodes: 'nodes', elements: 'elements', faces: 'faces' }[selectionTarget()!]] = meshSelection.ids;
      if (selectionTarget() === 'nodes') {
        const nodeIds = meshSelection.ids.join(',');
        if (currentAction === 'nodeset-add') {
          await json('/api/workspace/commands/nodeset/create', { operationId: crypto.randomUUID(), expectedRevision: state.revision, name: edit.name, nodeIds });
          selectedKey = `model/mesh/node-sets/${encodeURIComponent(String(edit.name))}`;
        } else {
          const set = state.nodeSets?.find(item => item.name === edit.name);
          if (!set) throw new Error('Refresh and select an existing node set.');
          await json('/api/workspace/commands/nodeset/update', { operationId: crypto.randomUUID(), expectedRevision: state.revision, nodeSetId: set.id, newName: edit.newName, nodeIds });
          selectedKey = `model/mesh/node-sets/${encodeURIComponent(String(edit.newName ?? edit.name))}`;
        }
      } else if (selectionTarget() === 'elements') {
        const elementIds = meshSelection.ids.join(',');
        if (currentAction === 'elementset-add') {
          await json('/api/workspace/commands/elementset/create', { operationId: crypto.randomUUID(), expectedRevision: state.revision, name: edit.name, elementIds });
          selectedKey = `model/mesh/element-sets/${encodeURIComponent(String(edit.name))}`;
        } else {
          const set = state.elementSets?.find(item => item.name === edit.name);
          if (!set) throw new Error('Refresh and select an existing element set.');
          await json('/api/workspace/commands/elementset/update', {
            operationId: crypto.randomUUID(), expectedRevision: state.revision, elementSetId: set.id, newName: edit.newName,
            elementIds: elementIds === initialSelectionExpression ? undefined : elementIds,
          });
          selectedKey = `model/mesh/element-sets/${encodeURIComponent(String(edit.newName ?? edit.name))}`;
        }
      } else {
        const faceIds = meshSelection.ids.join(',');
        if (currentAction === 'surface-add') {
          await json('/api/workspace/commands/surface/create', { operationId: crypto.randomUUID(), expectedRevision: state.revision, name: edit.name, faceIds });
          selectedKey = `model/mesh/surfaces/${encodeURIComponent(String(edit.name))}`;
        } else {
          const surface = state.surfaces?.find(item => item.name === edit.name);
          if (!surface) throw new Error('Refresh and select an existing surface.');
          await json('/api/workspace/commands/surface/update', {
            operationId: crypto.randomUUID(), expectedRevision: state.revision, surfaceId: surface.id, newName: edit.newName,
            faceIds: faceIds === initialSelectionExpression ? undefined : faceIds,
          });
          selectedKey = `model/mesh/surfaces/${encodeURIComponent(String(edit.newName ?? edit.name))}`;
        }
      }
      selectionKey = '';
    } else if (currentAction === 'nodeset-remove') {
      const set = state.nodeSets?.find(item => item.name === edit.name);
      if (!set) throw new Error('Refresh and select an existing node set.');
      await json('/api/workspace/commands/nodeset/remove', { operationId: crypto.randomUUID(), expectedRevision: state.revision, nodeSetId: set.id });
      selectedKey = null;
    } else if (currentAction === 'elementset-remove') {
      const set = state.elementSets?.find(item => item.name === edit.name);
      if (!set) throw new Error('Refresh and select an existing element set.');
      await json('/api/workspace/commands/elementset/remove', { operationId: crypto.randomUUID(), expectedRevision: state.revision, elementSetId: set.id });
      selectedKey = null;
    } else if (currentAction === 'surface-remove') {
      const surface = state.surfaces?.find(item => item.name === edit.name);
      if (!surface) throw new Error('Refresh and select an existing surface.');
      await json('/api/workspace/commands/surface/remove', { operationId: crypto.randomUUID(), expectedRevision: state.revision, surfaceId: surface.id });
      selectedKey = null;
    } else if (currentAction === 'material-save') {
      const material = state.materials?.find(item => item.name === edit.name);
      await json('/api/workspace/commands/material', {
        operationId: crypto.randomUUID(), expectedRevision: state.revision, materialId: material?.id,
        materialName: edit.name, youngsModulus: edit.e, poissonsRatio: edit.nu,
      });
      selectedKey = `model/materials/${encodeURIComponent(String(edit.name))}`;
    } else if (currentAction === 'material-rename') {
      const material = state.materialIdentities?.find(item => item.name === edit.name);
      if (!material) throw new Error('Refresh and select an existing material.');
      await json('/api/workspace/commands/material/rename', {
        operationId: crypto.randomUUID(), expectedRevision: state.revision, materialId: material.id, newName: edit.newName,
      });
      selectedKey = `model/materials/${encodeURIComponent(String(edit.newName))}`;
    } else if (currentAction === 'material-add') {
      await json('/api/workspace/commands/material/create', {
        operationId: crypto.randomUUID(), expectedRevision: state.revision,
        name: edit.name, youngsModulus: edit.e, poissonsRatio: edit.nu,
      });
      selectedKey = `model/materials/${encodeURIComponent(String(edit.name))}`;
    } else if (currentAction === 'material-remove') {
      const material = state.materialIdentities?.find(item => item.name === edit.name);
      if (!material) throw new Error('Refresh and select an existing unused material.');
      await json('/api/workspace/commands/material/remove', {
        operationId: crypto.randomUUID(), expectedRevision: state.revision, materialId: material.id,
      });
      selectedKey = null;
    } else if (currentAction === 'section-assign') {
      const material = state.materialIdentities?.find(item => item.name === edit.region);
      if (!material) throw new Error('Refresh and select an existing material.');
      const section = state.sections?.find(item => item.section === edit.name);
      await json('/api/workspace/commands/material/assign', {
        operationId: crypto.randomUUID(), expectedRevision: state.revision, sectionId: section?.id,
        sectionName: edit.name, materialId: material.id,
      });
      selectedKey = `model/sections/${encodeURIComponent(String(edit.name))}`;
    } else if (currentAction === 'section-add') {
      const material = state.materialIdentities?.find(item => item.name === edit.material);
      if (!material) throw new Error('Refresh and select an existing material.');
      const [regionType, ...regionParts] = String(edit.region ?? '').split(':');
      await json('/api/workspace/commands/section/create', {
        operationId: crypto.randomUUID(), expectedRevision: state.revision,
        name: edit.name, materialId: material.id, regionType, region: regionParts.join(':'),
      });
      selectedKey = `model/sections/${encodeURIComponent(String(edit.name))}`;
    } else if (currentAction === 'section-rename') {
      const section = state.sections?.find(item => item.section === edit.name);
      if (!section) throw new Error('Refresh and select an existing solid section.');
      await json('/api/workspace/commands/section/rename', {
        operationId: crypto.randomUUID(), expectedRevision: state.revision, sectionId: section.id, newName: edit.newName,
      });
      selectedKey = `model/sections/${encodeURIComponent(String(edit.newName))}`;
    } else if (currentAction === 'section-active') {
      const section = state.sections?.find(item => item.section === edit.name);
      if (!section) throw new Error('Refresh and select an existing solid section.');
      await json('/api/workspace/commands/section/active', {
        operationId: crypto.randomUUID(), expectedRevision: state.revision, sectionId: section.id, active: edit.active === 'Active',
      });
      selectedKey = `model/sections/${encodeURIComponent(String(edit.name))}`;
    } else if (currentAction === 'section-remove') {
      const section = state.sections?.find(item => item.section === edit.name);
      if (!section) throw new Error('Refresh and select an existing solid section.');
      await json('/api/workspace/commands/section/remove', {
        operationId: crypto.randomUUID(), expectedRevision: state.revision, sectionId: section.id,
      });
      selectedKey = null;
    } else {
      await json('/api/workspace/edit', edit);
    }

    if (!isStaticAuthoringAction(currentAction) && !isMeshToolsAction(currentAction) && !isGeometryMeshingAction(currentAction)) {
      if (currentAction.startsWith('step-')) {
        selectedKey = currentAction === 'step-remove' ? null : `model/steps/${encodeURIComponent(String(currentAction === 'step-copy-conditions' ? edit.targetStep : currentAction === 'step-duplicate' ? edit.newName : currentAction === 'step-add' || currentAction === 'step-save' ? edit.name : edit.step))}`;
      } else if (currentAction === 'amplitude-assign') {
        selectedKey = `model/steps/${encodeURIComponent(String(edit.step))}/${edit.targetKind === 'Support' ? 'bcs' : 'loads'}/${encodeURIComponent(String(edit.name))}`;
      } else if (currentAction.startsWith('amplitude-')) {
        selectedKey = currentAction === 'amplitude-remove' ? null : `model/amplitudes/${encodeURIComponent(String(edit.newName ?? edit.name))}`;
      } else if (currentAction.startsWith('boundary-') || currentAction === 'support-add') {
        selectedKey = currentAction === 'boundary-remove' ? null : `model/steps/${encodeURIComponent(String(edit.step))}/bcs/${encodeURIComponent(String(edit.newName ?? edit.name))}`;
      } else if (currentAction.startsWith('force-')) {
        selectedKey = `model/steps/${encodeURIComponent(String(edit.step))}/loads/${encodeURIComponent(String(edit.name))}`;
      }
    }

    closeEditor();
    await persistSelectionKey(selectedKey);
    const showedField = displayingField;
    fieldSelect.value = '';
    await refresh();
    if (showedField || geometryChanged) await displayScene();
    status.textContent = customStatusMessage ?? `Saved model revision ${state.revision}. Previous results cleared.`;
  });
};

const importFileInput = element<HTMLInputElement>('import-file');
const importCadOptions = element('import-cad-options');
const importStructuredCheck = element<HTMLInputElement>('import-mesh-structured');
const importDivsWrap = element('import-mesh-divs-wrap');
const syncImportCadOptions = () => {
  const file = importFileInput.files?.[0];
  importCadOptions.hidden = !file || !isGeometryFileName(file.name);
  importDivsWrap.hidden = !importStructuredCheck.checked;
};
importFileInput.addEventListener('change', syncImportCadOptions);
importStructuredCheck.addEventListener('change', syncImportCadOptions);

element<HTMLFormElement>('import-form').onsubmit = event => {
  event.preventDefault();
  const file = element<HTMLInputElement>('import-file').files?.[0]; if (!file) return;
  importDialog.close();
  void run(async () => {
    const before = state.revision;
    const imported = await uploadProject(file);
    if (!imported) {
      await refresh();
      if (state.revision !== before) {
        fieldSelect.value = '';
        if (state.hasProject) await displayScene();
        status.textContent = 'Workspace refreshed.';
      } else status.textContent = 'Import cancelled.';
      return;
    }
    const warnings = imported.importWarnings ?? [];
    const report = element<HTMLDetailsElement>('import-report');
    const list = element('import-warnings'); list.replaceChildren();
    for (const message of warnings) { const item = document.createElement('li'); item.textContent = message; list.append(item); }
    report.hidden = warnings.length === 0; report.open = warnings.length > 0;
    closeEditor();
    selectedKey = null; fieldSelect.value = '';
    await refresh();
    if (imported.standaloneResults && state.fields?.length) {
      tab(true);
      fieldSelect.value = '0';
    }
    await displayScene(); status.textContent = warnings.length
      ? 'Supported model data imported. Review skipped features in the import report.'
      : imported.geometryImport ? `CAD geometry imported and meshed with Gmsh (${state.summary?.elements?.toLocaleString() ?? 0} solid elements).`
      : imported.standaloneResults ? 'Standalone FRD results opened. Explore fields, deformation and probes.'
      : state.readOnly ? 'Project opened for viewing. Choose a field in Results.' : 'Project opened. Select an object to inspect or edit it.';
  });
};
element('stop-upload').onclick = () => {
  status.textContent = 'Cancelling import…';
  importing?.abort();
};
function uploadProject(file: File): Promise<{ importWarnings?: string[]; standaloneResults?: boolean; geometryImport?: boolean } | null> {
  const ext = file.name.slice(file.name.lastIndexOf('.')).toLowerCase();
  const headers = new Headers({
    'Content-Type': 'application/octet-stream', 'X-File-Extension': ext,
    'X-File-Name': encodeURIComponent(file.name),
    'X-Inp-History-Dialect': element<HTMLSelectElement>('import-dialect').value,
    'X-Youngs-Modulus': element<HTMLInputElement>('import-e').value, 'X-Poissons-Ratio': element<HTMLInputElement>('import-nu').value,
  });
  if (isGeometryFileName(file.name)) {
    const maxVal = element<HTMLInputElement>('import-mesh-max').value.trim();
    const minVal = element<HTMLInputElement>('import-mesh-min').value.trim();
    headers.set('X-Mesh-Max-Size', maxVal || 'auto');
    if (minVal) headers.set('X-Mesh-Min-Size', minVal);
    headers.set('X-Mesh-Algorithm', element<HTMLSelectElement>('import-mesh-algo').value);
    headers.set('X-Mesh-Order', element<HTMLSelectElement>('import-mesh-order').value);
    headers.set('X-Mesh-Optimize', String(element<HTMLInputElement>('import-mesh-optimize').checked));
    const structured = element<HTMLInputElement>('import-mesh-structured').checked;
    headers.set('X-Mesh-Structured', String(structured));
    if (structured) headers.set('X-Mesh-Divisions', element<HTMLInputElement>('import-mesh-divs').value || '4');
  }
  setMutationHeaders(headers);
  const stop = element<HTMLButtonElement>('stop-upload');
  const request = new XMLHttpRequest();
  importing = request;
  status.textContent = `Uploading ${file.name}…`;
  progress.max = Math.max(file.size, 1);
  progress.value = 0;
  progress.hidden = stop.hidden = false;
  return new Promise<{ importWarnings?: string[] } | null>((resolve, reject) => {
    request.upload.onprogress = event => { progress.value = event.loaded; };
    request.upload.onload = () => {
      progress.removeAttribute('value');
      status.textContent = 'Validating project and preparing the view…';
    };
    request.onload = () => {
      if (request.status >= 200 && request.status < 300) resolve(request.response);
      else reject(new Error(request.response?.message ?? `Import failed (${request.status}).`));
    };
    request.onerror = () => reject(new Error('The connection closed while importing the project.'));
    request.onabort = () => resolve(null);
    request.open('POST', '/api/workspace/import');
    request.responseType = 'json';
    headers.forEach((value, name) => request.setRequestHeader(name, value));
    request.send(file);
  }).finally(() => { stop.hidden = true; progress.hidden = true; importing = null; });
}

element<HTMLInputElement>('result-file').onchange = () => {
  const control = element<HTMLInputElement>('result-file'); const file = control.files?.[0]; if (!file) return;
  void run(async () => {
    try {
      status.textContent = 'Uploading results and checking the result mesh…';
      await api('/api/workspace/results', { method: 'POST', headers: { 'Content-Type': 'application/octet-stream', 'X-File-Name': encodeURIComponent(file.name) }, body: file });
      await refresh(); fieldSelect.value = state.fields?.length ? '0' : '';
      await displayScene(); status.textContent = 'External results attached. Select a field and frame to explore.';
    } finally { control.value = ''; }
  });
};
element<HTMLInputElement>('result-dat-file').onchange = () => {
  const control = element<HTMLInputElement>('result-dat-file'); const file = control.files?.[0]; if (!file) return;
  void run(async () => {
    try {
      status.textContent = 'Uploading DAT history results…';
      await api('/api/workspace/results/dat', { method: 'POST', headers: { 'Content-Type': 'application/octet-stream', 'X-File-Name': encodeURIComponent(file.name) }, body: file });
      await refresh();
      status.textContent = 'DAT history results attached. Select a series under History results to plot or export.';
    } finally { control.value = ''; }
  });
};

document.querySelectorAll<HTMLButtonElement>('.scale-preset-btn').forEach(btn => {
  btn.onclick = () => {
    element<HTMLInputElement>('deformation').value = btn.dataset.scale ?? '0';
    if (fieldSelect.value !== '') void run(displayScene);
  };
});

function renderProvenanceAndHistories(): void {
  const box = element('result-provenance');
  if (!state.hasProject || state.readOnly) {
    box.hidden = true;
    element('history-catalog-box').hidden = true;
    return;
  }
  box.hidden = false;
  box.replaceChildren();
  const statusLine = document.createElement('div');
  const tags = [
    state.unitSystem ? `Units: ${state.unitSystem}` : null,
    state.hasFrd ? 'FRD attached' : 'No FRD',
    state.hasDat ? 'DAT attached' : null,
  ].filter(Boolean).join(' · ');
  statusLine.textContent = tags;
  box.append(statusLine);
  if (state.lastHandoff) {
    const handoffLine = document.createElement('div');
    const shortSha = state.lastHandoff.inputSha256.slice(0, 12);
    handoffLine.textContent = `Last handoff: rev ${state.lastHandoff.revision} (${state.lastHandoff.inputFileName}) · SHA-256 `;
    const code = document.createElement('code');
    code.textContent = shortSha + '…';
    code.title = state.lastHandoff.inputSha256;
    handoffLine.append(code);
    box.append(handoffLine);
  }
  if (state.provenanceNote) {
    const note = document.createElement('div');
    note.className = 'muted';
    note.textContent = state.provenanceNote;
    box.append(note);
  }

  const histBox = element('history-catalog-box');
  const list = element('history-series-list');
  const hasAnyHistories = Boolean(state.hasDat) || ((state.postProcessing?.derivedHistories?.length ?? 0) > 0);
  if (!hasAnyHistories) {
    histBox.hidden = true;
    list.replaceChildren();
    lastHistoryCatalog = null;
    closeHistoryDrawer();
    advancedPost?.sync();
    syncResultsExplorerTree();
    return;
  }
  advancedPost?.sync();
  syncResultsExplorerTree();
  void refreshHistoryCatalog();
}

async function refreshHistoryCatalog(): Promise<void> {
  const histBox = element('history-catalog-box');
  const list = element('history-series-list');
  const rev = state.revision;
  try {
    const catalog = await (await api('/api/workspace/results/histories')).json() as HistoryResultCatalog;
    if (state.revision !== rev) return;
    lastHistoryCatalog = catalog;
    list.replaceChildren();
    if (!catalog.series.length) { histBox.hidden = true; syncResultsExplorerTree(); return; }
    histBox.hidden = false;
    for (const series of catalog.series) {
      const btn = document.createElement('button');
      btn.type = 'button';
      btn.className = 'history-series-btn';
      const strong = document.createElement('strong');
      strong.textContent = `${series.set} · ${series.field} · ${series.component}${series.isDerived ? ' [derived]' : ''}`;
      const meta = document.createElement('span');
      meta.textContent = `${series.entries.length} ${series.entries.length === 1 ? 'entry' : 'entries'} · ${series.samples} samples${series.unit ? ` · ${series.unit}` : ''}`;
      btn.append(strong, meta);
      btn.onclick = () => void run(() => openHistorySeries(series));
      list.append(btn);
    }
    syncResultsExplorerTree();
  } catch { histBox.hidden = true; syncResultsExplorerTree(); }
}

async function openHistorySeries(series: HistorySeriesSummary): Promise<void> {
  status.textContent = `Loading history series ${series.set} · ${series.component}…`;
  const params = new URLSearchParams({ set: series.set, field: series.field, component: series.component });
  const table = await (await api('/api/workspace/results/history?' + params.toString())).json() as HistoryResultTable;
  activeHistorySeries = series;
  element('history-title').textContent = `${series.set} · ${series.field} · ${series.component}${series.unit ? ` (${series.unit})` : ''}`;
  renderHistoryChart(element('history-chart'), table, series.unit);
  renderHistoryTable(element('history-table-wrap'), table);
  historyDrawer.hidden = false;
  status.textContent = `Loaded ${table.rows.length} time steps for ${series.set} · ${series.component}.`;
}

element('history-export-btn').onclick = () => {
  if (!activeHistorySeries) return;
  const target = activeHistorySeries;
  const delimiter = element<HTMLSelectElement>('history-delimiter').value;
  void run(async () => {
    const params = new URLSearchParams({ set: target.set, delimiter });
    const response = await api('/api/workspace/results/history/export?' + params.toString());
    const url = URL.createObjectURL(await response.blob());
    const link = document.createElement('a');
    link.href = url;
    link.download = `history-${target.set}-r${state.revision}.${delimiter === 'tab' ? 'tsv' : 'csv'}`;
    document.body.append(link); link.click(); link.remove();
    setTimeout(() => URL.revokeObjectURL(url), 60000);
    status.textContent = `Exported history table for ${target.set}.`;
  });
};

async function refreshFieldSummary(fieldIndex: number): Promise<void> {
  const card = element('field-probe-card');
  const stats = element('field-stats');
  const probeOut = element('probe-result');
  probeOut.replaceChildren();
  if (state.readOnly) { card.hidden = true; return; }
  const rev = state.revision;
  try {
    const summary = await (await api(`/api/workspace/results/summary?field=${fieldIndex}`)).json() as FieldSummaryResponse;
    if (state.revision !== rev || fieldSelect.value !== String(fieldIndex)) return;
    lastFieldSummary = summary;
    stats.replaceChildren();
    const pairs: [string, string][] = [
      ['Minimum', `${formatMetric(summary.minimum)} ${summary.units} (#${summary.minimumNodeId})`],
      ['Maximum', `${formatMetric(summary.maximum)} ${summary.units} (#${summary.maximumNodeId})`],
      ['Mean', `${formatMetric(summary.mean)} ${summary.units}`],
      ['Nodes', summary.missingCount ? `${summary.valueCount.toLocaleString()} (${summary.missingCount} NaN)` : summary.valueCount.toLocaleString()],
    ];
    for (const [label, value] of pairs) {
      const box = document.createElement('div');
      box.className = 'probe-stat';
      const span = document.createElement('span'); span.textContent = label;
      const strong = document.createElement('strong'); strong.textContent = value;
      box.append(span, strong);
      stats.append(box);
    }
    const probeInput = element<HTMLInputElement>('probe-node-id');
    if (!probeInput.value) probeInput.value = String(summary.maximumNodeId);
    card.hidden = false;
    void advancedPost?.syncSceneOverlays();
  } catch { lastFieldSummary = null; card.hidden = true; }
}

element<HTMLFormElement>('probe-form').onsubmit = event => {
  event.preventDefault();
  if (fieldSelect.value === '') return;
  const fieldIndex = Number(fieldSelect.value);
  const nodeId = Number(element<HTMLInputElement>('probe-node-id').value);
  const scale = Number(element<HTMLInputElement>('deformation').value) || 0;
  void run(async () => {
    const params = new URLSearchParams({ field: String(fieldIndex), nodeId: String(nodeId), scale: String(scale) });
    const probe = await (await api('/api/workspace/results/probe?' + params.toString())).json() as NodeProbeResponse;
    lastNodeProbe = probe;
    advancedPost?.setLastProbedNode(probe.nodeId);
    const out = element('probe-result');
    out.replaceChildren();
    const line1 = document.createElement('div');
    line1.textContent = `Node ${probe.nodeId}: ${formatMetric(probe.value)} ${probe.units}`;
    const line2 = document.createElement('div');
    line2.textContent = `Coords (${formatMetric(probe.x)}, ${formatMetric(probe.y)}, ${formatMetric(probe.z)}) → Deformed (${formatMetric(probe.deformedX)}, ${formatMetric(probe.deformedY)}, ${formatMetric(probe.deformedZ)}) at ${probe.scale}×`;
    out.append(line1, line2);
    if (probe.u1 !== null && probe.u2 !== null && probe.u3 !== null) {
      const line3 = document.createElement('div');
      line3.textContent = `Displacement U = (${formatMetric(probe.u1)}, ${formatMetric(probe.u2)}, ${formatMetric(probe.u3)})`;
      out.append(line3);
    }
    status.textContent = `Probed node ${probe.nodeId}.`;
  });
};

for (const operation of ['undo', 'redo']) element(operation).onclick = () => void run(async () => {
  closeEditor();
  await api('/api/workspace/' + operation, { method: 'POST' });
  fieldSelect.value = ''; await refresh(); await displayScene(); status.textContent = `Restored project revision ${state.revision}.`;
});
element('refresh').onclick = () => void run(async () => { await refresh(); if (state.hasProject) await displayScene(); status.textContent = 'Workspace refreshed.'; });
element('show-field').onclick = () => void run(displayScene);
element('fit').onclick = () => view?.resetCamera();
element<HTMLSelectElement>('camera').onchange = event => view?.setCameraView((event.target as HTMLSelectElement).value as CameraView);
element<HTMLButtonElement>('projection-toggle').onclick = () => {
  parallelProjection = !parallelProjection;
  view?.setParallelProjection(parallelProjection);
  syncProjectionButton();
};
element<HTMLButtonElement>('box-zoom-toggle').onclick = () => {
  boxZoomActive = !boxZoomActive;
  syncBoxZoomButton();
  if (boxZoomActive) status.textContent = 'Drag a rectangle in the viewport to box-zoom.';
};
element<HTMLSelectElement>('nav-mode').onchange = event => {
  const mode = (event.target as HTMLSelectElement).value as NavigationMode;
  navController.mode = mode;
  status.textContent = (mode === 'mustelem' || mode === 'prepomax')
    ? 'Mustelem navigation: Middle drag pans, Middle+Left/Right rotates, release side button to zoom.'
    : 'Standard trackball navigation enabled.';
};
element<HTMLInputElement>('scalar-colors').onchange = event => {
  const visible = (event.target as HTMLInputElement).checked;
  view?.setContoursVisible(visible);
  const legend = viewport.querySelector<HTMLElement>('.scalar-legend');
  if (legend) legend.hidden = !visible || !displayingField;
};
element<HTMLInputElement>('mesh-edges').onchange = event => view?.setElementEdgesVisible((event.target as HTMLInputElement).checked);

async function download(kind: string): Promise<void> {
  const response = await api('/api/workspace/download/' + kind);
  const sha = response.headers.get('X-Input-Sha256');
  const url = URL.createObjectURL(await response.blob());
  const link = document.createElement('a'); link.href = url;
  link.download = kind === 'project'
    ? `analysis-r${state.revision}.pma`
    : kind === 'handoff'
      ? `analysis-r${state.revision}-handoff.zip`
      : `analysis-r${state.revision}.inp`;
  document.body.append(link); link.click(); link.remove(); setTimeout(() => URL.revokeObjectURL(url), 60000);
  if (kind === 'input' || kind === 'handoff') await refresh();
  status.textContent = kind === 'project'
    ? 'Project downloaded. Reopen the PMA to continue later.'
    : kind === 'handoff'
      ? `Handoff bundle downloaded${sha ? ` (SHA-256 ${sha.slice(0, 12)}…)` : ''}. Solve externally with CalculiX, then upload FRD/DAT under Results.`
      : `Input downloaded${sha ? ` (SHA-256 ${sha.slice(0, 12)}…)` : ''}. Run CalculiX externally, then upload its FRD/DAT under Results.`;
}
element('save-project').onclick = () => void run(() => download('project'));
element('run-analysis-btn').onclick = () => openEditor('analysis-job-run', findTreeNode('analyses'));
element('export-input').onclick = () => void run(() => download('input'));
element('export-handoff').onclick = () => void run(() => download('handoff'));

async function displayScene(override?: { fieldIndex?: number; scale?: number; silent?: boolean }): Promise<void> {
  if (override?.fieldIndex !== undefined) fieldSelect.value = String(override.fieldIndex);
  if (override?.scale !== undefined) element<HTMLInputElement>('deformation').value = String(override.scale);
  const postKey = state.postProcessing
    ? `${state.postProcessing.complex.activeType}:${state.postProcessing.complex.angleDeg}:${state.postProcessing.derivedFields.map(d => `${d.name}:${d.components.join(',')}`).join('|')}`
    : '';
  const sceneKey = JSON.stringify([state.revision, state.activeResultSetId ?? '', postKey, fieldSelect.value, element<HTMLInputElement>('deformation').value]);
  if (view && displayedManifest && displayedSceneKey === sceneKey) {
    await advancedPost?.syncSceneOverlays();
    return;
  }
  displayedSceneKey = '';
  loading?.abort(); loading = new AbortController();
  const signal = loading.signal;
  if (!override?.silent) status.textContent = 'Preparing the 3D scene…';
  const field = fieldSelect.value === '' ? null : Number(fieldSelect.value);
  const deformationScale = field === null ? 0 : Number(element<HTMLInputElement>('deformation').value);
  const scene = await json('/api/workspace/scene', { revision: state.revision, field, deformationScale }, signal) as {
    sceneId: string; sceneRevision: number; points: number; triangles: number;
  };
  const manifest = validateManifest(await (await api(`/api/v1/scenes/${scene.sceneId}/manifest`, { signal })).json());
  if (scene.sceneRevision && manifest.sceneRevision !== scene.sceneRevision)
    throw new Error('The displayed scene changed in another request. Refresh to try again.');
  const loader = new ChunkLoader({ getResource: async (descriptor: ResourceDescriptor, stop?: AbortSignal) => {
    const url = new URL(descriptor.uri, window.location.origin);
    if (url.origin !== window.location.origin || !url.pathname.startsWith(`/api/v1/scenes/${scene.sceneId}/resources/`) || url.search || url.hash)
      throw new Error('The renderer returned an invalid resource address.');
    const bytes = await (await api(url.pathname, { signal: stop ?? null })).arrayBuffer();
    await verifySha256(descriptor, bytes); return decodeResource(descriptor, bytes);
  } });
  const scalars = view && displayedManifest ? await loader.loadScalarChanges(displayedManifest, manifest, signal) : null;
  signal.throwIfAborted();
  displayingField = field !== null;
  if (scalars && view) {
    view.setField(manifest.field);
    for (const scalar of scalars) view.updateScalars(scalar.chunkId, scalar.values);
    view.render();
  } else {
    displayedManifest = null;
    view?.delete(); viewport.replaceChildren();
    element('webgl-recovery-banner').hidden = true;
    view = new VtkSceneView(
      viewport,
      (message) => {
        element('webgl-recovery-banner').hidden = false;
        reportError(message);
      },
      null,
      null,
      () => {
        element('webgl-recovery-banner').hidden = true;
        displayedSceneKey = '';
        void displayScene({ silent: true }).then(() => { status.textContent = 'WebGL context restored and 3D scene recovered.'; });
      },
    );
    const activeView = view;
    activeView.setParallelProjection(parallelProjection); activeView.setWorldOrigin(manifest.worldOrigin); activeView.setField(manifest.field);
    activeView.setGraphicsInteraction({
      type: 'mustelem.graphics-interaction.updated-v1',
      pointSmoothing: true,
      lineSmoothing: true,
      primaryHighlightRgb: [0.92, 0.21, 0.22],
      secondaryHighlightRgb: [0.93, 0.51, 0.93],
      mouseHighlightRgb: [1, 0.65, 0],
    });
    activeView.setContoursVisible(element<HTMLInputElement>('scalar-colors').checked);
    activeView.setElementEdgesVisible(element<HTMLInputElement>('mesh-edges').checked);
    let first = true;
    if (!override?.silent) progress.hidden = false;
    await loader.load(manifest, {
      onGeometry: geometry => { activeView.addGeometry(geometry); if (first) { activeView.resetCamera(); first = false; } },
      onAttributes: attributes => activeView.addAttributes(attributes),
      onProgress: value => { progress.max = value.totalResources; progress.value = value.completedResources; if (!override?.silent) status.textContent = `Loading 3D resources ${value.completedResources}/${value.totalResources}…`; },
    }, signal);
    for (const partName of hiddenParts) activeView.setPartVisibility(partName, false);
    activeView.setCameraView(element<HTMLSelectElement>('camera').value as CameraView);
    if (deformationScale === 0) activeView.captureUndeformedSnapshot();
    showSelection();
  }
  const viewSettings = state.postProcessing?.viewSettings;
  if (viewSettings && displayingField) {
    view.setColorMap(viewSettings.colorMap);
    view.setCustomScalarRange(!viewSettings.legendAuto && viewSettings.legendMin !== null && viewSettings.legendMax !== null
      ? [viewSettings.legendMin, viewSettings.legendMax] : null);
    view.setContoursVisible(viewSettings.plotMode === 'ColorContours' && element<HTMLInputElement>('scalar-colors').checked);
    view.setUndeformedOverlay(viewSettings.showUndeformedOverlay);
  }
  view.setScalarLegend({ type: 'mustelem.scalar-legend.updated-v1', visible: displayingField && element<HTMLInputElement>('scalar-colors').checked && (viewSettings?.plotMode ?? 'ColorContours') === 'ColorContours',
    fieldName: manifest.field.name, componentName: manifest.field.component, unit: manifest.field.units,
    complexComponent: state.postProcessing?.complex?.hasComplex ? state.postProcessing.complex.activeType : '',
    minMaxType: viewSettings && !viewSettings.legendAuto ? 'Custom range' : 'Automatic', numberFormat: 'G4', drawBackground: true, drawBorder: false,
    minimum: viewSettings && !viewSettings.legendAuto && viewSettings.legendMin !== null ? viewSettings.legendMin : manifest.field.displayedRange[0],
    maximum: viewSettings && !viewSettings.legendAuto && viewSettings.legendMax !== null ? viewSettings.legendMax : manifest.field.displayedRange[1],
    colors: [[.23, .30, .75], [.55, .69, .99], [.86, .86, .86], [.96, .6, .48], [.71, .02, .15]],
  });
  element<HTMLButtonElement>('fit').disabled = false; element<HTMLSelectElement>('camera').disabled = false;
  element<HTMLButtonElement>('projection-toggle').disabled = false; element<HTMLButtonElement>('box-zoom-toggle').disabled = false;
  const secToggleBtn = document.getElementById('section-cut-toggle') as HTMLButtonElement | null;
  if (secToggleBtn) secToggleBtn.disabled = false;
  syncProjectionButton();
  syncBoxZoomButton();
  syncPartVisibilityRows();
  element('scene-counts').textContent = `${scene.points.toLocaleString()} points · ${scene.triangles.toLocaleString()} triangles`;
  element('field-summary').textContent = field !== null ? `Range ${manifest.field.displayedRange.map(value => value.toPrecision(5)).join(' to ')} ${manifest.field.units}` : 'Undeformed mesh geometry';
  if (field !== null) {
    view.setDirectionalGlyphs([]);
    await refreshFieldSummary(field);
  }
  else {
    lastFieldSummary = null;
    element('field-probe-card').hidden = true;
    await advancedPost?.syncSceneOverlays();
    compositeController?.syncGlyphs();
    await syncModelSetupGlyphs();
  }
  if (!override?.silent) status.textContent = field !== null ? 'Result field displayed.' : 'Mesh geometry displayed.';
  displayedManifest = manifest;
  displayedSceneKey = sceneKey;
  syncResultsExplorerTree();
}

let modelSectionCutActive = false;
let latestCompositeGlyphs: HostDirectionalGlyph[] = [];
let latestModelSetupGlyphs: HostDirectionalGlyph[] = [];

function applyMergedModelGlyphs(): void {
  if (!view || displayingField) return;
  const showSetup = (document.getElementById('setup-glyphs-toggle') as HTMLInputElement | null)?.checked ?? true;
  const combined = [
    ...(showSetup ? latestModelSetupGlyphs : []),
    ...latestCompositeGlyphs,
  ];
  view.setDirectionalGlyphs(combined);
}

async function syncModelSetupGlyphs(): Promise<void> {
  if (!state.hasProject || state.readOnly || !view || displayingField) return;
  const rev = state.revision;
  try {
    const resp = await api('/api/workspace/model/glyphs');
    const data = await resp.json() as { glyphs?: BackendModelGlyph[] };
    if (state.revision !== rev || displayingField || !view) return;
    latestModelSetupGlyphs = toHostSetupGlyphs(data.glyphs ?? []);
    applyMergedModelGlyphs();
  } catch {
    // Non-fatal overlay fetch
  }
}

function applyModelSectionPlaneFromControls(): void {
  if (!view) return;
  const bounds = view.getSceneBounds();
  if (!bounds) return;
  const axis = (document.getElementById('model-section-axis') as HTMLSelectElement | null)?.value ?? 'X';
  const frac = Number((document.getElementById('model-section-pos') as HTMLInputElement | null)?.value ?? '50') / 100;
  const invert = (document.getElementById('model-section-invert') as HTMLInputElement | null)?.checked ?? false;
  const cx = (bounds[0] + bounds[1]) * 0.5;
  const cy = (bounds[2] + bounds[3]) * 0.5;
  const cz = (bounds[4] + bounds[5]) * 0.5;
  const point: [number, number, number] = [cx, cy, cz];
  const sign = invert ? -1 : 1;
  let normal: [number, number, number] = [sign, 0, 0];
  if (axis === 'X') point[0] = bounds[0] + (bounds[1] - bounds[0]) * frac;
  else if (axis === 'Y') {
    point[1] = bounds[2] + (bounds[3] - bounds[2]) * frac;
    normal = [0, sign, 0];
  } else {
    point[2] = bounds[4] + (bounds[5] - bounds[4]) * frac;
    normal = [0, 0, sign];
  }
  view.setSectionView(point, normal);
}

document.getElementById('setup-glyphs-toggle')?.addEventListener('change', () => {
  applyMergedModelGlyphs();
});
document.getElementById('section-cut-toggle')?.addEventListener('click', () => {
  const btn = document.getElementById('section-cut-toggle') as HTMLButtonElement | null;
  const bar = document.getElementById('section-cut-bar');
  if (!btn || !bar || !view) return;
  modelSectionCutActive = !modelSectionCutActive;
  btn.classList.toggle('active', modelSectionCutActive);
  btn.setAttribute('aria-pressed', String(modelSectionCutActive));
  bar.hidden = !modelSectionCutActive;
  if (modelSectionCutActive) {
    applyModelSectionPlaneFromControls();
    status.textContent = '3D section cut active.';
  } else {
    view.removeSectionView();
    status.textContent = '3D section cut cleared.';
  }
});
document.getElementById('model-section-axis')?.addEventListener('change', () => {
  if (modelSectionCutActive) applyModelSectionPlaneFromControls();
});
document.getElementById('model-section-pos')?.addEventListener('input', () => {
  if (modelSectionCutActive) applyModelSectionPlaneFromControls();
});
document.getElementById('model-section-invert')?.addEventListener('change', () => {
  if (modelSectionCutActive) applyModelSectionPlaneFromControls();
});
document.getElementById('model-section-reset')?.addEventListener('click', () => {
  modelSectionCutActive = false;
  const btn = document.getElementById('section-cut-toggle') as HTMLButtonElement | null;
  const bar = document.getElementById('section-cut-bar');
  if (btn) {
    btn.classList.remove('active');
    btn.setAttribute('aria-pressed', 'false');
  }
  if (bar) bar.hidden = true;
  view?.removeSectionView();
  status.textContent = '3D section cut cleared.';
});

const treeFilterInput = document.getElementById('tree-filter-input') as HTMLInputElement | null;
if (treeFilterInput) {
  treeFilterInput.oninput = () => {
    treeFilterQuery = treeFilterInput.value;
    renderModelTree(false);
  };
}
document.getElementById('tree-expand-toggle')?.addEventListener('click', () => {
  const branches = Array.from(element('model-tree').querySelectorAll<HTMLDetailsElement>('details'));
  const anyClosed = branches.some(d => !d.open);
  branches.forEach(d => { d.open = anyClosed; });
  saveStoredExpandedKeys();
});

element('webgl-recover-btn').onclick = () => void run(async () => {
  element('web-error').hidden = true;
  view?.delete();
  view = null;
  viewport.replaceChildren();
  displayedSceneKey = '';
  displayedManifest = null;
  await displayScene();
  await advancedPost?.syncSceneOverlays();
  element('webgl-recovery-banner').hidden = true;
  status.textContent = '3D viewport restored cleanly.';
});

advancedPost = createAdvancedPostController(element('m09-advanced-post-root'), {
  api,
  run,
  refresh,
  displayScene,
  openHistorySeries,
  setStatus: (msg) => { status.textContent = msg; },
  getState: () => ({
    hasProject: state.hasProject,
    readOnly: Boolean(state.readOnly),
    revision: state.revision,
    fields: state.fields ?? [],
    resultSets: state.resultSets ?? [],
    postProcessing: state.postProcessing ?? null,
    coordinateSystems: state.coordinateSystems ?? [],
    nodeSets: state.nodeSets ?? [],
    elementSets: state.elementSets ?? [],
    surfaces: state.surfaces ?? [],
    parts: state.parts ?? [],
  }),
  getSelectedFieldIndex: () => fieldSelect.value === '' ? null : Number(fieldSelect.value),
  setSelectedFieldIndex: (index) => { fieldSelect.value = String(index); },
  getDeformationScale: () => Number(element<HTMLInputElement>('deformation').value) || 0,
  setDeformationScale: (scale) => { element<HTMLInputElement>('deformation').value = String(scale); },
  getLastSummary: () => lastFieldSummary,
  getLastProbe: () => lastNodeProbe,
  getHistoryCatalog: () => lastHistoryCatalog,
  refreshHistories: refreshHistoryCatalog,
  getSceneBounds: () => view?.getSceneBounds() ?? null,
  applyViewPresentation: (settings, summary, complex) => {
    if (!view) return;
    view.setColorMap(settings.colorMap);
    view.setCustomScalarRange(!settings.legendAuto && settings.legendMin !== null && settings.legendMax !== null
      ? [settings.legendMin, settings.legendMax] : null);
    const contoursOn = settings.plotMode === 'ColorContours' && element<HTMLInputElement>('scalar-colors').checked;
    view.setContoursVisible(contoursOn);
    view.setUndeformedOverlay(settings.showUndeformedOverlay);
    if (displayingField && summary) {
      const legend = buildScalarLegendState(summary, settings, complex);
      view.setScalarLegend({ ...legend, visible: contoursOn });
    }
  },
  applySectionPlane: (point, normal) => {
    if (!view) return;
    if (point && normal) view.setSectionView(point, normal);
    else view.removeSectionView();
  },
  applyExplodedOffsets: async (offsets, animate) => {
    if (!view) return;
    await view.setExplodedViewPreview(offsets, animate, animate ? 250 : 0);
  },
  clearExplodedOffsets: () => {
    view?.cancelExplodedViewPreview();
    view?.render();
  },
  applyTransformations: (matrices, visible) => {
    view?.setTransformations(matrices, visible);
  },
  applyAnnotations: (annotations) => {
    view?.setAnnotations(annotations);
  },
  setPartVisibility: (partName, visible) => {
    if (visible) hiddenParts.delete(partName);
    else hiddenParts.add(partName);
    view?.setPartVisibility(partName, visible);
    syncPartVisibilityRows();
  },
  capturePng: async (transparent, magnification) => {
    if (!view) throw new Error('Open a project before capturing the viewport.');
    return await view.capturePng({ transparent, magnification });
  },
});

compositeController = createCompositeWorkspaceController(element('m10-composites-root'), {
  api,
  run,
  refresh,
  displayScene: async () => {
    if (displayingField && !(state.fields && state.fields.length > 0)) {
      fieldSelect.value = '';
      await displayScene({ silent: true });
    }
  },
  setStatus: (msg) => { status.textContent = msg; },
  applyDirectionalGlyphs: (glyphs) => {
    latestCompositeGlyphs = [...glyphs];
    if (!displayingField) applyMergedModelGlyphs();
  },
  hasActiveProject: () => state.hasProject,
  isReadOnly: () => Boolean(state.readOnly),
});

pluginAiController = createPluginAiWorkspaceController(element('plugins-root'), {
  api,
  run,
  refreshWorkspace: refresh,
  displayScene: async () => { await displayScene({ silent: true }); },
  setStatus: (msg) => { status.textContent = msg; },
  getActiveProjectId: () => state.projectId ?? null,
});

fatigueController = createFatigueWorkspaceController(element('m12-fatigue-root'), {
  api,
  run,
  refreshWorkspace: refresh,
  onOpenedFatigueResults: async (jobName) => {
    const fields = state.fields ?? [];
    const dmgIdx = fields.findIndex(f => f.name.toUpperCase() === 'FATIGUE' && f.component.toUpperCase() === 'DAMAGE');
    const anyFatigue = fields.findIndex(f => f.name.toUpperCase() === 'FATIGUE');
    const chosen = dmgIdx >= 0 ? dmgIdx : anyFatigue >= 0 ? anyFatigue : (fields.length > 0 ? 0 : -1);
    fieldSelect.value = chosen >= 0 ? String(chosen) : '';
    element<HTMLInputElement>('deformation').value = '0';
    resultsSubMode = 'fields';
    syncResultsSubMode();
    await displayScene();
    status.textContent = `Displaying 3D fatigue results from "${jobName}". Original stress source preserved for re-runs.`;
  },
  setStatus: (msg) => { status.textContent = msg; },
  hasActiveProject: () => state.hasProject,
});

(window as unknown as { __workspaceDiagnostics?: () => unknown; __captureViewportPng?: (transparent: boolean, mag: number) => Promise<{ width: number; height: number; transparent: boolean; headerHex: string }> }).__workspaceDiagnostics = () => ({
  renderer: view?.getDiagnostics() ?? null,
  partVisibility: view?.getPartVisibility() ?? {},
  navMode: navController.mode,
  navAction: navController.action,
  boxZoomActive,
  parallelProjection,
  hiddenParts: [...hiddenParts],
  sectionView: view?.getSectionViewState() ?? null,
  explodedOffsets: view?.getExplodedOffsets() ?? {},
  transformations: view?.getTransformationDiagnostics() ?? null,
  colorMap: view?.getColorMapName() ?? '',
  animation: advancedPost?.getAnimationDiagnostics() ?? null,
  composites: compositeController?.getDiagnostics() ?? null,
  compositeLayers: advancedPost?.getCompositeLayers() ?? null,
  pluginsAi: pluginAiController?.getDiagnostics() ?? null,
  fatigue: fatigueController?.getDiagnostics() ?? null,
  contextLost: view?.isContextLost() ?? false,
});
(window as unknown as { __captureViewportPng?: (transparent: boolean, mag: number) => Promise<{ width: number; height: number; transparent: boolean; headerHex: string }> }).__captureViewportPng = async (transparent: boolean, mag: number) => {
  if (!view) throw new Error('No active view.');
  const cap = await view.capturePng({ transparent, magnification: mag });
  const buf = new Uint8Array(await cap.blob.slice(0, 26).arrayBuffer());
  const headerHex = Array.from(buf).map(b => b.toString(16).padStart(2, '0')).join('');
  return { width: cap.width, height: cap.height, transparent: cap.transparent, headerHex };
};

optimizeController = createOptimizeWorkspaceController(element('optimize-root'), {
  api,
  json,
  setMutationHeaders,
  onUploadedInp: async () => {
    fieldSelect.value = '';
    await refresh();
    if (state.hasProject) await displayScene();
  },
  onHighlightSurface: nodes => {
    view?.setSelection('surface', [], [], nodes, []);
  },
  onHighlightNodes: nodeIds => {
    view?.setSelection('node', nodeIds, [], [], []);
  },
  onClearHighlight: () => {
    view?.setSelection('none', [], [], [], []);
  },
  onApplyMorphPreview: (deltasByNodeId, deltaT) => {
    view?.setMorphPreview(deltasByNodeId, deltaT);
  },
  onApplyMultiMorphPreview: modes => {
    view?.setMultiMorphPreview(modes);
  },
  onClearMorphPreview: () => {
    view?.clearMorphPreview();
  },
  onSetPickingActive: (active, mode, angle) => {
    optimizePickingMode = active ? { mode, angle } : null;
    viewport.classList.toggle('selecting', active || selectionEditing());
    if (!active && !selectionEditing()) view?.setSelection('none', [], [], [], []);
  },
  onOpenedIterationFrd: async (_revision, iteration, jobName, deltaT, deltaTVec) => {
    await refresh();
    const fields = state.fields ?? [];
    const vmIdx = fields.findIndex(f => f.name.toUpperCase() === 'STRESS' && f.component.toUpperCase().includes('MISES'));
    const dispIdx = fields.findIndex(f => f.name.toUpperCase() === 'DISP');
    const chosen = vmIdx >= 0 ? vmIdx : dispIdx >= 0 ? dispIdx : (fields.length > 0 ? 0 : -1);
    fieldSelect.value = chosen >= 0 ? String(chosen) : '';
    element<HTMLInputElement>('deformation').value = '0';
    await displayScene();
    const dtLabel = deltaTVec && deltaTVec.length > 1
      ? `[${deltaTVec.map(v => v.toPrecision(4)).join(', ')}]`
      : deltaT.toPrecision(4);
    status.textContent = `Displaying ${jobName} iteration ${iteration} (Δt = ${dtLabel}) on morphed 3D mesh.`;
  },
  onPromotedToModel: async (revision, jobName, iteration) => {
    await refresh();
    fieldSelect.value = '';
    setTab('prepare');
    await displayScene();
    status.textContent = `Promoted "${jobName}" iteration ${iteration} optimal mesh as Model revision ${revision}. Ready to solve or run fatigue.`;
  },
  onStatus: msg => { status.textContent = msg; },
  onError: msg => { reportError(msg); },
});

window.addEventListener('beforeunload', () => { importing?.abort(); loading?.abort(); treePreview?.abort(); stopAmplitudeEditor?.(); optimizeController?.dispose(); fatigueController?.dispose(); view?.delete(); });
void run(async () => {
  const boot = await fetch('/api/workspace', { method: 'POST', headers: { 'X-Workspace-Request': '1', 'If-Match': '0' }, credentials: 'same-origin' });
  if (boot.status === 401) {
    authenticated = false;
    updateAccountBadge();
    status.textContent = 'Sign in or create an account to open your durable workspace.';
    openAuthDialog();
    return;
  }
  if (!boot.ok) {
    const err = await boot.json().catch(() => null) as { message?: string } | null;
    throw new Error(err?.message ?? `Workspace startup failed (${boot.status}).`);
  }
  await refresh();
  if (state.hasProject) await displayScene();
  else status.textContent = 'Workspace ready. Open a project or import a volume mesh.';
});
