import './workspace.css';
import { renderStepEditor, stepMutation, type StaticStepView } from './stepEditor';
import { renderAmplitudeEditor, parseAmplitudeRows, type AmplitudeSummary, type AmplitudeTarget } from './amplitudeEditor';
import { ChunkLoader } from './chunkLoader';
import { validateManifest } from './manifestValidator';
import { decodeResource, verifySha256 } from './resourceDecoder';
import { VtkSceneView, type CameraView } from './vtkSceneView';
import type { ResourceDescriptor, SceneManifest } from './protocol';
import { MeshSelection, selectionOperation, type SelectionOperation } from './meshSelection';

interface TreeNode {
  key: string; kind: string; name: string; step: string | null; details: string;
  editor: string | null; creator: string | null; regionKind: string | null; children: TreeNode[];
}
interface Material { id: string; name: string; youngsModulus: number; poissonsRatio: number }
interface Force { name: string; step: string; region: string; f1: number; f2: number; f3: number }
interface SupportDof { mode: 'Free' | 'Fixed' | 'Prescribed'; value: number | null }
interface Support { step: string; name: string; kind: string; region: string; amplitude: string; coordinateSystem: string; active: boolean; dofs: SupportDof[]; editingError: string | null }
interface ResultField { name: string; component: string; step: number; increment: number; time: number }
let stopAmplitudeEditor: (() => void) | null = null;
interface OwnerInfo { id: string; username: string; isLocalPilot: boolean }
interface ArtifactInfo { id: string; kind: string; fileName: string; sha256: string; byteLength: number; revision: number; createdUtc: string }
interface ProjectSummary { projectId: string; name: string; revision: number; hasProject: boolean; readOnly: boolean; createdUtc: string; updatedUtc: string; diskBytes: number; artifactCount: number; active: boolean }
interface UsageInfo { ownerDiskBytes: number; maxOwnerDiskBytes: number; historyLimit?: number }
interface State {
  projectId?: string; projectName?: string; owner?: OwnerInfo | null; selectedKey?: string | null;
  revision: number; hasProject: boolean; readOnly?: boolean; canUndo?: boolean; canRedo?: boolean;
  summary?: { name: string; nodes: number; elements: number; nodeSets: string[]; canSolve: boolean };
  surfaces?: { id: string; name: string; type: string; faces: number; dependents: string[] }[];
  tree?: TreeNode[]; materials?: Material[];
  sections?: { id: string; section: string; material: string; region: string; regionType: string; active: boolean }[];
  sectionRegions?: { name: string; regionType: string; elements: number }[];
  amplitudes?: AmplitudeSummary[]; amplitudeTargets?: AmplitudeTarget[]; amplitudeEditingError?: string | null;
  steps?: StaticStepView[]; stepEditingError?: string | null; supports?: Support[]; forces?: Force[]; fields?: ResultField[];
  materialIdentities?: { id: string; name: string }[];
  nodeSets?: { id: string; name: string; nodes: number; membershipLocked: boolean; dependents: string[] }[];
  elementSets?: { id: string; name: string; elements: number; createdFromParts: boolean; membershipLocked: boolean; dependents: string[] }[];
  artifacts?: ArtifactInfo[]; usage?: UsageInfo;
}

function element<T extends HTMLElement = HTMLElement>(id: string): T {
  const value = document.getElementById(id);
  if (!value) throw new Error(`Missing workspace element ${id}.`);
  return value as T;
}
const action = element<HTMLSelectElement>('edit-action');
const fieldSelect = element<HTMLSelectElement>('result-field');
const status = element<HTMLOutputElement>('web-status');
const viewport = element('web-viewport');
const progress = element<HTMLProgressElement>('web-progress');
let state: State = { revision: 0, hasProject: false };
let view: VtkSceneView | null = null;
let selectedKey: string | null = null;
let displayingField = false;
let busy = false;
let importing: XMLHttpRequest | null = null;
let loading: AbortController | null = null;
let treePreview: AbortController | null = null;
// Provisional selection of the open node-set, element-set or surface editor. It is applied to the model only by Apply.
let meshSelection = new MeshSelection();
let selectionKey = '';
let displayedSceneKey = '';
let displayedManifest: SceneManifest | null = null;
let initialSelectionExpression: string | null = null;
let selectionMode = 'node';
let selectionAngle = 30;
let selectionRectangle = false;
let selectionQueue: Promise<void> = Promise.resolve();
// Nodes of every face the server has resolved, to highlight a face selection.
const faceNodes = new Map<number, readonly number[]>();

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
function tab(results: boolean): void {
  element('prepare-panel').hidden = results;
  element('results-panel').hidden = !results;
  element('prepare-tab').classList.toggle('active', !results);
  element('results-tab').classList.toggle('active', results);
}
element('prepare-tab').onclick = () => tab(false);
element('results-tab').onclick = () => tab(true);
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
  loading?.abort(); loading = null;
  treePreview?.abort(); treePreview = null;
  displayedManifest = null;
  displayedSceneKey = '';
  displayingField = false;
  view?.delete(); view = null;
  viewport.innerHTML = emptyViewportHtml;
  bindEmptyOpen();
  element<HTMLButtonElement>('fit').disabled = true;
  element<HTMLSelectElement>('camera').disabled = true;
  element('scene-counts').textContent = '';
  element('field-summary').textContent = '';
}

function updateAccountBadge(): void {
  const button = element<HTMLButtonElement>('account-button');
  if (!authenticated || !state.owner) {
    button.textContent = 'Sign in';
    return;
  }
  button.textContent = state.owner.isLocalPilot ? 'Local session' : state.owner.username;
}

function openAuthDialog(message?: string): void {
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
    const meta = document.createElement('div');
    meta.className = 'project-item-meta';
    const title = document.createElement('strong');
    title.textContent = project.name + (project.active ? ' (active)' : '');
    const details = document.createElement('span');
    details.textContent = `Rev ${project.revision} · ${project.hasProject ? formatBytes(project.diskBytes) : 'Empty'} · ${project.artifactCount} artifacts`;
    meta.append(title, details);
    item.append(meta);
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
  for (const id of ['save-project', 'export-input', 'apply-edit', 'edit-action', 'result-file', 'result-field', 'deformation', 'show-field'])
    (element(id) as HTMLButtonElement | HTMLInputElement).disabled = !state.hasProject;
  if (state.readOnly) {
    for (const id of ['export-input', 'apply-edit', 'edit-action', 'result-file'])
      (element(id) as HTMLButtonElement | HTMLInputElement).disabled = true;
    if (!wasReadOnly) {
      tab(true);
      element<HTMLInputElement>('mesh-edges').checked = false;
    }
  }
  element<HTMLButtonElement>('prepare-tab').disabled = !!state.readOnly;
  element('attach-results').hidden = !!state.readOnly;
  element('read-only-results').hidden = !state.readOnly;
  element<HTMLButtonElement>('undo').disabled = !state.canUndo;
  element<HTMLButtonElement>('redo').disabled = !state.canRedo;
  const oldField = fieldSelect.value;
  fieldSelect.replaceChildren(new Option('Mesh geometry', ''));
  (state.fields ?? []).forEach((field, index) => fieldSelect.add(new Option(`${field.name} · ${field.component} · step ${field.step}, inc ${field.increment} · t=${field.time}`, String(index))));
  if (Array.from(fieldSelect.options).some(option => option.value === oldField)) fieldSelect.value = oldField;
  const expanded = new Set(Array.from(element('model-tree').querySelectorAll<HTMLDetailsElement>('details[open]')).map(node => node.dataset.key));
  const tree = element('model-tree');
  const initial = tree.querySelector('details') === null;
  tree.replaceChildren();
  if (state.readOnly) {
    const note = document.createElement('p');
    note.className = 'muted';
    note.textContent = 'Large project open for viewing. Choose a field in Results to inspect the surface.';
    tree.append(note);
    return;
  }
  function containsSelected(node: TreeNode): boolean {
    if (!selectedKey) return false;
    return node.key === selectedKey || node.children.some(containsSelected);
  }
  function append(nodes: TreeNode[], parent: HTMLElement): void {
    for (const node of nodes) {
      if (node.kind === 'collection' || node.children.length > 0 || node.kind === 'model') {
        const details = document.createElement('details');
        details.dataset.key = node.key;
        details.open = (initial ? ['model', 'model/mesh', 'model/materials', 'model/steps'].includes(node.key) : expanded.has(node.key))
          || (restoredSelection && containsSelected(node));
        const title = document.createElement('summary'); title.textContent = node.name;
        if (node.editor === 'step') title.onclick = () => { if (!busy) inspect(node, true, true); };
        title.addEventListener('click', () => { if (node.creator) inspect(node, true, true); });
        details.append(title); append(node.children, details); parent.append(details);
      } else {
        const button = document.createElement('button'); button.textContent = node.name;
        button.dataset.key = node.key;
        button.classList.toggle('selected', node.key === selectedKey);
        button.onclick = () => {
          if (busy) return;
          treePreview?.abort(); treePreview = null;
          inspect(node, true, true);
          // Region editors load complete membership themselves. A second preview
          // duplicates work and can overwrite their provisional selection.
          if (!node.regionKind || !view || selectionEditing()) return;
          const preview = new AbortController(); treePreview = preview;
          const revision = state.revision;
          void (async () => {
            try {
              const selection = await (await api('/api/workspace/selection?key=' + encodeURIComponent(node.key),
                { signal: preview.signal })).json() as { nodes: number[] };
              if (!preview.signal.aborted && selectedKey === node.key && state.revision === revision && !selectionEditing())
                view?.setSelection('node', selection.nodes, [], [], []);
            } catch (error) {
              if (!preview.signal.aborted && selectedKey === node.key && state.revision === revision) {
                const hint = document.createElement('p'); hint.className = 'hint';
                hint.textContent = 'Preview unavailable: ' + (error instanceof Error ? error.message : String(error));
                element('object-info').append(hint);
              }
            }
          })();
        };
        parent.append(button);
      }
    }
  }
  append(state.tree ?? [], tree);
  if (selectedKey) {
    const walk = (nodes: TreeNode[]): TreeNode[] => nodes.flatMap(node => [node, ...walk(node.children)]);
    const selected = walk(state.tree ?? []).find(node => node.key === selectedKey);
    if (selected) inspect(selected, false);
    else { selectedKey = null; element('object-info').textContent = 'Select an object in the model tree to inspect it.'; renderEditor(); }
  } else renderEditor();
}

function inspect(node: TreeNode, navigate = true, persist = false): void {
  const changed = selectedKey !== node.key;
  selectedKey = node.key;
  if (persist && changed) void persistSelectionKey(selectedKey);
  if (navigate) tab(false);
  element('model-tree').querySelectorAll('button').forEach(button => button.classList.toggle('selected', button.dataset.key ? button.dataset.key === node.key : button.textContent === node.name));
  const title = document.createElement('h2'); title.textContent = node.name;
  const details = document.createElement('p'); details.className = 'muted'; details.textContent = node.details || node.kind;
  element('object-info').replaceChildren(title, details);
  const target = node.editor === 'material' ? 'material-save' : node.kind === 'section' ? 'section-assign' : node.editor === 'force' ? 'force-save'
    : node.editor === 'step' ? 'step-save' : node.editor === 'amplitude' ? 'amplitude-save' : node.creator === 'amplitude' ? 'amplitude-add'
    : node.editor === 'boundary' ? 'boundary-save' : node.creator === 'boundary' ? 'boundary-add'
    : node.editor === 'node-set' ? 'nodeset-save' : node.creator === 'node-set' ? 'nodeset-add'
    : node.editor === 'element-set' ? 'elementset-save' : node.creator === 'element-set' ? 'elementset-add'
    : node.editor === 'surface' ? 'surface-save' : node.creator === 'surface' ? 'surface-add' : node.creator === 'material' ? 'material-add' : node.creator === 'step' ? 'step-add' : null;
  if (target) { action.value = target; renderEditor(node); }
  else {
    const note = document.createElement('p'); note.className = 'hint'; note.textContent = 'This object is inspectable. Its full editor is not available in this web pilot.';
    element('object-info').append(note);
    renderEditor();
  }
}

function renderEditor(selected?: TreeNode): void {
  stopAmplitudeEditor?.(); stopAmplitudeEditor = null;
  const parent = element('editor-fields'); parent.replaceChildren();
  element<HTMLButtonElement>('apply-edit').disabled = !state.hasProject;
  function input(name: string, label: string, value: string | number = '', type = 'text', container: HTMLElement = parent): HTMLInputElement {
    const wrapper = document.createElement('label'); wrapper.className = 'field'; wrapper.textContent = label;
    const control = document.createElement('input'); control.name = name; control.required = true; control.type = type; control.value = String(value);
    if (type === 'number') control.step = 'any'; else control.maxLength = 128;
    wrapper.append(control); container.append(wrapper); return control;
  }
  function select(name: string, label: string, options: string[], value?: string, container: HTMLElement = parent): HTMLSelectElement {
    const wrapper = document.createElement('label'); wrapper.className = 'field'; wrapper.textContent = label;
    const control = document.createElement('select'); control.name = name; control.required = true;
    options.forEach(option => control.add(new Option(option, option))); if (value) control.value = value;
    wrapper.append(control); container.append(wrapper); return control;
  }
  const kind = action.value;
  if (kind.startsWith('step-')) {
    renderStepEditor(parent, kind, state.steps ?? [], selected, state.stepEditingError, element<HTMLButtonElement>('apply-edit'));
  } else if (kind.startsWith('amplitude-')) {
    stopAmplitudeEditor = renderAmplitudeEditor(parent, kind, state, selected, api, () => state.revision, element<HTMLButtonElement>('apply-edit'));
  } else if (kind.startsWith('boundary-')) {
    const chosen = state.supports?.find(item => item.name === selected?.name && item.step === selected?.step) ?? state.supports?.[0];
    const steps = select('step', 'Analysis step', (state.steps ?? []).map(item => item.name), selected?.step ?? chosen?.step);
    const names = kind === 'boundary-add' ? input('name', 'Support name', 'Displacement-support') : select('name', 'Support', []);
    const panel = document.createElement('div'); parent.append(panel);
    const dofNames = ['U1', 'U2', 'U3', 'UR1', 'UR2', 'UR3'];
    const details = () => {
      panel.replaceChildren();
      const current = kind === 'boundary-add' ? undefined : state.supports?.find(item => item.step === steps.value && item.name === names.value);
      element<HTMLButtonElement>('apply-edit').disabled = !state.hasProject || (kind !== 'boundary-add' && !current) || (kind === 'boundary-save' && !!current?.editingError);
      if (kind === 'boundary-remove') {
        const hint = document.createElement('p'); hint.className = 'hint'; hint.textContent = 'Remove this support from this step. Undo restores it.'; panel.append(hint); return;
      }
      if (kind === 'boundary-rename') { input('newName', 'New support name', current?.name ?? '', 'text', panel); return; }
      if (current?.editingError) { const note = document.createElement('p'); note.className = 'hint'; note.textContent = current.editingError; panel.append(note); return; }
      if (kind === 'boundary-save') input('newName', 'Support name', current?.name ?? '', 'text', panel);
      select('region', 'Node set', (state.nodeSets ?? []).filter(set => set.nodes > 0).map(set => set.name), current?.region, panel);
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
    select('name', 'Unused material', unused.map(item => item.name), selected?.name);
    const hint = document.createElement('p'); hint.className = 'hint';
    hint.textContent = unused.length ? 'Remove this unused material. Undo restores it.' : 'All materials are assigned. Reassign their sections before removal.';
    parent.append(hint);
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
    select('name', 'Solid section', (state.sections ?? []).map(item => item.section), selected?.name);
    select('region', 'Material', (state.materials ?? []).map(item => item.name));
  } else if (kind === 'section-add') {
    input('name', 'Section name', 'New-section');
    select('material', 'Material', (state.materialIdentities ?? []).map(item => item.name));
    const regions = state.sectionRegions ?? [];
    const region = select('region', 'Part or element set', []);
    // Parts and element sets may share a name, so the option value carries the region type.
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
    const unused = (kind === 'nodeset-remove' ? state.nodeSets ?? [] : kind === 'surface-remove' ? state.surfaces ?? [] : state.elementSets ?? []).filter(set => set.dependents.length === 0);
    select('name', kind === 'nodeset-remove' ? 'Unused node set' : kind === 'surface-remove' ? 'Unused surface' : 'Unused element set', unused.map(set => set.name), selected?.name);
    const hint = document.createElement('p'); hint.className = 'hint';
    hint.textContent = unused.length ? 'Remove this unused region. Undo restores its identity and membership.' : 'All regions are referenced. Reassign their definitions before removal.';
    parent.append(hint);
  } else if (selectionTarget()) {
    const target = selectionTarget()!;
    const noun = target === 'nodes' ? 'Node set' : target === 'elements' ? 'Element set' : 'Surface';
    let key = `${target}:add:${state.revision}`;
    let existing: string | null = null;
    if (kind.endsWith('-add')) input('name', `${noun} name`, 'New-set');
    else {
      // Node-based surfaces are edited through their node set, so only element-face surfaces are offered.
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
  } else {
    const force = state.forces?.find(item => item.name === selected?.name && item.step === selected?.step) ?? state.forces?.[0];
    const step = select('step', 'Analysis step', (state.steps ?? []).map(item => item.name), selected?.step ?? force?.step);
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
      for (const key of ['f1', 'f2', 'f3'] as const) input(key, key.toUpperCase(), force?.[key] ?? 0, 'number');
      step.onchange = updateNames; names.onchange = updateForce; updateNames();
    } else {
      input('name', kind === 'support-add' ? 'Support name' : 'Force name', kind === 'support-add' ? 'Fixed-support' : 'Nodal-force');
      select('region', 'Node set', state.summary?.nodeSets ?? []);
      if (kind === 'force-add') {
        for (const key of ['f1', 'f2', 'f3']) input(key, `${key.toUpperCase()} (per node)`, 0, 'number');
      }
    }
  }
  if (!selectionEditing()) selectionKey = '';
  showSelection();
}
action.onchange = () => {
  const find = (nodes: TreeNode[]): TreeNode | undefined => {
    for (const node of nodes) { if (node.key === selectedKey) return node; const child = find(node.children); if (child) return child; }
    return undefined;
  };
  const selected = find(state.tree ?? []);
  const related = action.value === 'amplitude-assign' ? selected?.editor === 'boundary' || selected?.editor === 'force'
    : action.value.startsWith('amplitude-') ? selected?.editor === 'amplitude'
    : action.value.startsWith('step-') ? selected?.editor === 'step'
    : action.value.startsWith('boundary-') && selected?.editor === 'boundary';
  renderEditor(related ? selected : undefined);
};

/** What the open editor collects, or null when no selection editor is open. */
function selectionTarget(): 'nodes' | 'elements' | 'faces' | null {
  if (!state.hasProject) return null;
  if (action.value === 'nodeset-remove' || action.value === 'elementset-remove' || action.value === 'surface-remove') return null;
  return action.value.startsWith('nodeset-') ? 'nodes' : action.value.startsWith('elementset-') ? 'elements'
    : action.value.startsWith('surface-') ? 'faces' : null;
}
function selectionEditing(): boolean {
  return selectionTarget() !== null;
}
function selectionNoun(count: number): string {
  const target = selectionTarget();
  return (target === 'elements' ? 'element' : target === 'faces' ? 'face' : 'node') + (count === 1 ? '' : 's');
}
function selectionPath(route: string): string {
  return `/api/workspace/mesh-selection/${selectionTarget() ?? 'nodes'}/${route}`;
}
/** Draw the provisional selection in the viewport and report its size. */
function showSelection(): void {
  const editing = selectionEditing();
  const target = selectionTarget();
  if (target === 'faces') view?.setSelection('surface', [], [], meshSelection.ids.flatMap(id => faceNodes.has(id) ? [faceNodes.get(id)!] : []), []);
  else view?.setSelection(!editing ? 'none' : target === 'elements' ? 'element' : 'node', editing ? meshSelection.ids : [], [], [], []);
  viewport.classList.toggle('selecting', editing);
  const count = document.getElementById('selection-count');
  if (count) count.textContent = `${meshSelection.count.toLocaleString()} ${selectionNoun(meshSelection.count)} selected`;
  const undo = document.getElementById('selection-undo') as HTMLButtonElement | null;
  if (undo) undo.disabled = !meshSelection.canUndo;
}
/** Selection requests run in order without locking the page; a failure leaves the selection as it was. */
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
/** Start a fresh provisional selection whenever the edited set or the project revision changes. */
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
    // The full-mesh rectangle query resolves nodes, elements and parts; edges and faces need a picked point.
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
  // Picks are resolved against the stored mesh; a displaced display would select the wrong nodes.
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
// Capture phase: a rectangle drag must reach us before the camera interactor starts rotating.
viewport.addEventListener('pointerdown', event => {
  if (!selectionEditing() || event.button !== 0 || busy || !view) return;
  press = { pointerId: event.pointerId, x: event.clientX, y: event.clientY, rectangle: selectionRectangle, operation: selectionOperation(event) };
  if (!press.rectangle) return;
  try { viewport.setPointerCapture(event.pointerId); } catch { /* Synthetic test events have no active pointer. */ }
  rubberBand.hidden = false; drawRubberBand(event.clientX, event.clientY);
  event.preventDefault(); event.stopImmediatePropagation();
}, true);
viewport.addEventListener('pointermove', event => {
  if (!press?.rectangle || event.pointerId !== press.pointerId) return;
  drawRubberBand(event.clientX, event.clientY);
  event.preventDefault(); event.stopImmediatePropagation();
}, true);
viewport.addEventListener('pointerup', event => {
  if (!press || event.pointerId !== press.pointerId) return;
  const current = press; press = null;
  const moved = Math.hypot(event.clientX - current.x, event.clientY - current.y) >= 5;
  if (current.rectangle) {
    rubberBand.hidden = true;
    if (viewport.hasPointerCapture(event.pointerId)) viewport.releasePointerCapture(event.pointerId);
    event.preventDefault(); event.stopImmediatePropagation();
    if (moved) { selectionTask(() => rectangleSelection(current.x, current.y, event.clientX, event.clientY, current.operation)); return; }
  }
  // A press that moved without rectangle mode was a camera rotation, not a pick.
  if (!moved) selectionTask(() => pickSelection(event.clientX, event.clientY, current.operation));
}, true);
viewport.addEventListener('pointercancel', () => { press = null; rubberBand.hidden = true; }, true);

element<HTMLFormElement>('edit-form').onsubmit = event => {
  event.preventDefault();
  void run(async () => {
    status.textContent = 'Validating model edit…';
    const data = new FormData(element<HTMLFormElement>('edit-form'));
    const edit: Record<string, unknown> = { action: action.value };
    for (const [name, value] of data.entries()) {
      if (name === 'nodes') {
        const tokens = String(value).trim().split(/[\s,;]+/);
        if (tokens.some(token => !/^\d+$/.test(token))) throw new Error('Enter whole, positive node IDs separated by commas or spaces.');
        edit.nodes = tokens.map(Number);
      } else edit[name] = ['e', 'nu', 'f1', 'f2', 'f3'].includes(name) ? Number(value) : String(value);
    }
    if (String(edit.action).startsWith('step-')) {
      const mutation = stepMutation(element<HTMLFormElement>('edit-form'), String(edit.action), state.steps ?? []);
      for (const key of Object.keys(edit)) delete edit[key]; Object.assign(edit, mutation);
    }
    if (edit.action === 'amplitude-add' || edit.action === 'amplitude-save') {
      edit.points = parseAmplitudeRows(String(edit.amplitudeRows)); delete edit.amplitudeRows;
      edit.shiftX = Number(edit.shiftX); edit.shiftY = Number(edit.shiftY);
    }
    if (edit.action === 'boundary-add' || edit.action === 'boundary-save') {
      edit.dofs = edit.boundaryKind === 'Fixed' ? [] : Array.from({ length: 6 }, (_, index) => {
        const mode = String(edit['dofMode' + index]);
        const value = mode === 'Prescribed' ? Number(edit['dofValue' + index]) : null;
        if (mode === 'Prescribed' && !Number.isFinite(value)) throw new Error('Enter finite prescribed values.');
        return { mode, value };
      });
      for (const key of Object.keys(edit)) if (key.startsWith('dofMode') || key.startsWith('dofValue')) delete edit[key];
    }
    if (selectionTarget()) {
      if (meshSelection.count === 0) throw new Error(`Select at least one ${selectionNoun(1)} in the viewport or by ID first.`);
      edit[{ nodes: 'nodes', elements: 'elements', faces: 'faces' }[selectionTarget()!]] = meshSelection.ids;
      if (selectionTarget() === 'nodes') {
        const nodeIds = meshSelection.ids.join(',');
        if (edit.action === 'nodeset-add') await json('/api/workspace/commands/nodeset/create', {
          operationId: crypto.randomUUID(), expectedRevision: state.revision, name: edit.name, nodeIds,
        });
        else {
          const set = state.nodeSets?.find(item => item.name === edit.name);
          if (!set) throw new Error('Refresh and select an existing node set.');
          await json('/api/workspace/commands/nodeset/update', {
            operationId: crypto.randomUUID(), expectedRevision: state.revision, nodeSetId: set.id, newName: edit.newName, nodeIds,
          });
        }
      } else if (selectionTarget() === 'elements') {
        const elementIds = meshSelection.ids.join(',');
        if (edit.action === 'elementset-add') await json('/api/workspace/commands/elementset/create', {
          operationId: crypto.randomUUID(), expectedRevision: state.revision, name: edit.name, elementIds,
        });
        else {
          const set = state.elementSets?.find(item => item.name === edit.name);
          if (!set) throw new Error('Refresh and select an existing element set.');
          await json('/api/workspace/commands/elementset/update', {
            operationId: crypto.randomUUID(), expectedRevision: state.revision, elementSetId: set.id, newName: edit.newName,
            elementIds: elementIds === initialSelectionExpression ? undefined : elementIds,
          });
        }
      } else {
        const faceIds = meshSelection.ids.join(',');
        if (edit.action === 'surface-add') await json('/api/workspace/commands/surface/create', {
          operationId: crypto.randomUUID(), expectedRevision: state.revision, name: edit.name, faceIds,
        });
        else {
          const surface = state.surfaces?.find(item => item.name === edit.name);
          if (!surface) throw new Error('Refresh and select an existing surface.');
          await json('/api/workspace/commands/surface/update', {
            operationId: crypto.randomUUID(), expectedRevision: state.revision, surfaceId: surface.id, newName: edit.newName,
            faceIds: faceIds === initialSelectionExpression ? undefined : faceIds,
          });
        }
      }
      selectionKey = ''; selectedKey = null;
    } else if (edit.action === 'nodeset-remove') {
      const set = state.nodeSets?.find(item => item.name === edit.name);
      if (!set) throw new Error('Refresh and select an existing node set.');
      await json('/api/workspace/commands/nodeset/remove', { operationId: crypto.randomUUID(), expectedRevision: state.revision, nodeSetId: set.id });
      selectedKey = null;
    } else if (edit.action === 'elementset-remove') {
      const set = state.elementSets?.find(item => item.name === edit.name);
      if (!set) throw new Error('Refresh and select an existing element set.');
      await json('/api/workspace/commands/elementset/remove', { operationId: crypto.randomUUID(), expectedRevision: state.revision, elementSetId: set.id });
      selectedKey = null;
    } else if (edit.action === 'surface-remove') {
      const surface = state.surfaces?.find(item => item.name === edit.name);
      if (!surface) throw new Error('Refresh and select an existing surface.');
      await json('/api/workspace/commands/surface/remove', { operationId: crypto.randomUUID(), expectedRevision: state.revision, surfaceId: surface.id });
      selectedKey = null;
    } else if (edit.action === 'material-add') {
      await json('/api/workspace/commands/material/create', {
        operationId: crypto.randomUUID(), expectedRevision: state.revision,
        name: edit.name, youngsModulus: edit.e, poissonsRatio: edit.nu,
      });
    } else if (edit.action === 'material-save') {
      const material = state.materials?.find(item => item.name === edit.name);
      if (!material) throw new Error('Refresh and select an existing material.');
      await json('/api/workspace/commands/material', {
        operationId: crypto.randomUUID(), expectedRevision: state.revision,
        materialId: material.id, youngsModulus: edit.e, poissonsRatio: edit.nu,
      });
    } else if (edit.action === 'material-rename') {
      const material = state.materialIdentities?.find(item => item.name === edit.name);
      if (!material) throw new Error('Refresh and select an existing material.');
      await json('/api/workspace/commands/material/rename', {
        operationId: crypto.randomUUID(), expectedRevision: state.revision,
        materialId: material.id, newName: edit.newName,
      });
      selectedKey = null;
    } else if (edit.action === 'material-remove' || edit.action === 'section-assign') {
      const material = state.materialIdentities?.find(item => item.name === (edit.action === 'material-remove' ? edit.name : edit.region));
      if (!material) throw new Error('Refresh and select an existing material.');
      const command = { operationId: crypto.randomUUID(), expectedRevision: state.revision, materialId: material.id };
      if (edit.action === 'material-remove') {
        await json('/api/workspace/commands/material/remove', command);
        selectedKey = null;
      } else {
        const section = state.sections?.find(item => item.section === edit.name);
        if (!section) throw new Error('Refresh and select an existing section.');
        await json('/api/workspace/commands/material/assign', { ...command, sectionId: section.id });
      }
    } else if (typeof edit.action === 'string' && edit.action.startsWith('section-')) {
      const base = { operationId: crypto.randomUUID(), expectedRevision: state.revision };
      if (edit.action === 'section-add') {
        const material = state.materialIdentities?.find(item => item.name === edit.material);
        const [regionType, ...rest] = String(edit.region ?? '').split(':');
        if (!material || rest.length === 0) throw new Error('Select an existing material and region.');
        await json('/api/workspace/commands/section/create', { ...base, name: edit.name, materialId: material.id, regionType, region: rest.join(':') });
      } else {
        const section = state.sections?.find(item => item.section === edit.name);
        if (!section) throw new Error('Refresh and select an existing section.');
        if (edit.action === 'section-rename') await json('/api/workspace/commands/section/rename', { ...base, sectionId: section.id, newName: edit.newName });
        else if (edit.action === 'section-remove') await json('/api/workspace/commands/section/remove', { ...base, sectionId: section.id });
        else await json('/api/workspace/commands/section/active', { ...base, sectionId: section.id, active: edit.active === 'Active' });
        selectedKey = null;
      }
    } else await json('/api/workspace/edit', edit);
    if (String(edit.action).startsWith('step-')) {
      selectedKey = edit.action === 'step-remove' ? null : `model/steps/${encodeURIComponent(String(edit.action === 'step-copy-conditions' ? edit.targetStep : edit.action === 'step-duplicate' ? edit.newName : edit.action === 'step-add' || edit.action === 'step-save' ? edit.name : edit.step))}`;
      if (!selectedKey) element('object-info').textContent = 'Select an object in the model tree to inspect it.';
    }
    if (edit.action === 'amplitude-assign') {
      selectedKey = `model/steps/${encodeURIComponent(String(edit.step))}/${edit.targetKind === 'Support' ? 'bcs' : 'loads'}/${encodeURIComponent(String(edit.name))}`;
    } else if (String(edit.action).startsWith('amplitude-')) {
      selectedKey = edit.action === 'amplitude-remove' ? null : `model/amplitudes/${encodeURIComponent(String(edit.newName ?? edit.name))}`;
      if (!selectedKey) element('object-info').textContent = 'Select an object in the model tree to inspect it.';
    }
    if (String(edit.action).startsWith('boundary-')) {
      selectedKey = edit.action === 'boundary-remove' ? null : `model/steps/${encodeURIComponent(String(edit.step))}/bcs/${encodeURIComponent(String(edit.newName ?? edit.name))}`;
      if (!selectedKey) element('object-info').textContent = 'Select an object in the model tree to inspect it.';
    }
    // These edits never change the mesh, so the loaded 3D scene stays as it is: no reload, no camera reset.
    // Only a displayed result field is replaced, because the edit discarded the results it came from.
    const showedField = displayingField;
    fieldSelect.value = '';
    await refresh();
    if (showedField) await displayScene();
    status.textContent = `Saved model revision ${state.revision}. Previous results cleared.`;
  });
};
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
    selectedKey = null; fieldSelect.value = '';
    await refresh(); await displayScene(); status.textContent = warnings.length
      ? 'Supported model data imported. Review skipped features in the import report.'
      : state.readOnly ? 'Project opened for viewing. Choose a field in Results.' : 'Project opened. Select an object to inspect or edit it.';
  });
};
element('stop-upload').onclick = () => {
  status.textContent = 'Cancelling import…';
  importing?.abort();
};
function uploadProject(file: File): Promise<{ importWarnings?: string[] } | null> {
  const headers = new Headers({
    'Content-Type': 'application/octet-stream', 'X-File-Extension': file.name.slice(file.name.lastIndexOf('.')),
    'X-File-Name': encodeURIComponent(file.name),
    'X-Inp-History-Dialect': element<HTMLSelectElement>('import-dialect').value,
    'X-Youngs-Modulus': element<HTMLInputElement>('import-e').value, 'X-Poissons-Ratio': element<HTMLInputElement>('import-nu').value,
  });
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
for (const operation of ['undo', 'redo']) element(operation).onclick = () => void run(async () => {
  await api('/api/workspace/' + operation, { method: 'POST' });
  fieldSelect.value = ''; await refresh(); await displayScene(); status.textContent = `Restored project revision ${state.revision}.`;
});
element('refresh').onclick = () => void run(async () => { await refresh(); if (state.hasProject) await displayScene(); status.textContent = 'Workspace refreshed.'; });
element('show-field').onclick = () => void run(displayScene);
element('fit').onclick = () => view?.resetCamera();
element<HTMLSelectElement>('camera').onchange = event => view?.setCameraView((event.target as HTMLSelectElement).value as CameraView);
element<HTMLInputElement>('scalar-colors').onchange = event => {
  const visible = (event.target as HTMLInputElement).checked;
  view?.setContoursVisible(visible);
  const legend = viewport.querySelector<HTMLElement>('.scalar-legend');
  if (legend) legend.hidden = !visible || !displayingField;
};

element<HTMLInputElement>('mesh-edges').onchange = event => view?.setElementEdgesVisible((event.target as HTMLInputElement).checked);

async function download(kind: string): Promise<void> {
  const response = await api('/api/workspace/download/' + kind);
  const url = URL.createObjectURL(await response.blob());
  const link = document.createElement('a'); link.href = url; link.download = `analysis-r${state.revision}.${kind === 'project' ? 'pma' : 'inp'}`;
  document.body.append(link); link.click(); link.remove(); setTimeout(() => URL.revokeObjectURL(url), 60000);
  status.textContent = kind === 'project' ? 'Project downloaded. Reopen the PMA to continue later.' : 'Input downloaded. Run CalculiX externally, then upload its FRD under Results.';
}
element('save-project').onclick = () => void run(() => download('project'));
element('export-input').onclick = () => void run(() => download('input'));

async function displayScene(): Promise<void> {
  const sceneKey = JSON.stringify([state.revision, fieldSelect.value, element<HTMLInputElement>('deformation').value]);
  if (view && displayedManifest && displayedSceneKey === sceneKey) return;
  displayedSceneKey = '';
  loading?.abort(); loading = new AbortController();
  const signal = loading.signal;
  status.textContent = 'Preparing the 3D scene…';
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
    view = new VtkSceneView(viewport, reportError);
    const activeView = view;
    activeView.setParallelProjection(true); activeView.setWorldOrigin(manifest.worldOrigin); activeView.setField(manifest.field);
    activeView.setContoursVisible(element<HTMLInputElement>('scalar-colors').checked);
    activeView.setElementEdgesVisible(element<HTMLInputElement>('mesh-edges').checked);
    let first = true;
    progress.hidden = false;
    await loader.load(manifest, {
      onGeometry: geometry => { activeView.addGeometry(geometry); if (first) { activeView.resetCamera(); first = false; } },
      onAttributes: attributes => activeView.addAttributes(attributes),
      onProgress: value => { progress.max = value.totalResources; progress.value = value.completedResources; status.textContent = `Loading 3D resources ${value.completedResources}/${value.totalResources}…`; },
    }, signal);
    activeView.setCameraView(element<HTMLSelectElement>('camera').value as CameraView);
    showSelection();
  }
  view.setScalarLegend({ type: 'prepomax.scalar-legend.updated-v1', visible: displayingField && element<HTMLInputElement>('scalar-colors').checked,
    fieldName: manifest.field.name, componentName: manifest.field.component, unit: manifest.field.units,
    complexComponent: '', minMaxType: 'Automatic', numberFormat: 'G4', drawBackground: true, drawBorder: false,
    minimum: manifest.field.displayedRange[0], maximum: manifest.field.displayedRange[1],
    colors: [[.23, .30, .75], [.55, .69, .99], [.86, .86, .86], [.96, .6, .48], [.71, .02, .15]],
  });
  element<HTMLButtonElement>('fit').disabled = false; element<HTMLSelectElement>('camera').disabled = false;
  element('scene-counts').textContent = `${scene.points.toLocaleString()} points · ${scene.triangles.toLocaleString()} triangles`;
  element('field-summary').textContent = field !== null ? `Range ${manifest.field.displayedRange.map(value => value.toPrecision(5)).join(' to ')} ${manifest.field.units}` : 'Undeformed mesh geometry';
  status.textContent = field !== null ? 'Result field displayed.' : 'Mesh geometry displayed.';
  displayedManifest = manifest;
  displayedSceneKey = sceneKey;
}
window.addEventListener('beforeunload', () => { importing?.abort(); loading?.abort(); treePreview?.abort(); stopAmplitudeEditor?.(); view?.delete(); });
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
