import type { ActionTreeNode } from './treeActions';

export interface PlasticPoint { yieldStress: number; plasticStrain: number }
export interface MaterialPlasticityView { name: string; hardening: string | null; points: PlasticPoint[] }
export interface PressureLoadView { step: string; name: string; region: string; magnitude: number; active: boolean }
export interface GravityLoadView { step: string; name: string; region: string; kind: string; a1: number; a2: number; a3: number; active: boolean }
export interface CentrifugalLoadView { step: string; name: string; region: string; kind: string; x: number; y: number; z: number; n1: number; n2: number; n3: number; rotationalSpeed: number; active: boolean }
export interface ReferencePointView { name: string; x: number; y: number; z: number; active: boolean; dependents: string[] }
export interface ConstraintView {
  name: string; kind: string; active: boolean;
  masterRegion: string | null; slaveRegion: string | null; positionTolerance: number | null; adjust: boolean;
  referencePoint: string | null; region: string | null; regionType: string | null;
  stiffnessPerArea: boolean; k1: number | null; k2: number | null; k3: number | null;
}
export interface SurfaceInteractionView {
  name: string; active: boolean; behaviorType: string; k: number; c0: number; p0: number; sinf: number;
  pressureOverclosure: number[][]; frictionCoefficient: number | null; stickSlope: number | null; dependents: string[];
}
export interface ContactPairView {
  name: string; active: boolean; surfaceInteraction: string; method: string; smallSliding: boolean;
  adjust: boolean; adjustmentSize: number | null; masterSurface: string; slaveSurface: string; dependents: string[];
}
export interface FieldOutputSummaryView {
  step: string; name: string; active: boolean; kind: string; variables: string[];
  lastIterations: boolean; contactElements: boolean; global: boolean; elementOutput: string;
}
export interface FieldOutputEditorDataView {
  steps: string[]; outputs: FieldOutputSummaryView[]; variableChoices: Record<string, string[]>; editingError: string | null;
}
export interface HistoryOutputRegionView { name: string; regionType: string; entities: number }
export interface HistoryOutputSummaryView {
  step: string; name: string; active: boolean; kind: string; variables: string[];
  regionType: string; region: string; totals: string; global: boolean;
}
export interface HistoryOutputEditorDataView {
  steps: string[]; outputs: HistoryOutputSummaryView[]; regions: HistoryOutputRegionView[];
  variableChoices: Record<string, string[]>; editingError: string | null;
}

export interface StaticAuthoringState {
  hasProject: boolean;
  materials?: { id: string; name: string; youngsModulus: number; poissonsRatio: number; density?: number | null }[];
  plasticity?: MaterialPlasticityView[];
  nodeSets?: { id: string; name: string; nodes: number }[];
  surfaces?: { id: string; name: string; type: string; faces: number }[];
  steps?: { name: string }[];
  analysisSteps?: { name: string; supportsMechanicalBCs: boolean; supportsMechanicalLoads: boolean }[];
  supports?: { step: string; name: string; active: boolean }[];
  forces?: { step: string; name: string; kind: string; region: string; f1: number; f2: number; f3: number; active?: boolean }[];
  pressures?: PressureLoadView[];
  pressureSurfaces?: string[];
  gravityLoads?: GravityLoadView[];
  centrifugalLoads?: CentrifugalLoadView[];
  bodyLoadRegions?: string[];
  referencePoints?: ReferencePointView[];
  constraints?: ConstraintView[];
  surfaceInteractions?: SurfaceInteractionView[];
  contactPairs?: ContactPairView[];
  fieldOutputs?: FieldOutputEditorDataView;
  historyOutputs?: HistoryOutputEditorDataView;
}

const HANDLED_PREFIXES = [
  'material-density-', 'material-plastic-', 'boundary-active',
  'traction-', 'rp-force-', 'force-rename', 'force-active', 'force-remove',
  'pressure-', 'gravity-', 'centrifugal-',
  'rp-', 'constraint-', 'interaction-', 'contact-pair-',
  'field-output-', 'history-output-',
];

export function isStaticAuthoringAction(action: string): boolean {
  return HANDLED_PREFIXES.some(prefix => action === prefix || action.startsWith(prefix));
}

export function parseTwoColumnRows(text: string, label: string): number[][] {
  const lines = text.trim().split(/\r?\n/).filter(line => line.trim().length);
  if (!lines.length || lines.length > 1000) throw new Error(`Enter 1–1000 ${label} rows.`);
  return lines.map(line => {
    const cells = line.trim().split(/[,\t ]+/);
    if (cells.length !== 2) throw new Error(`Each ${label} row needs two finite numbers.`);
    const nums = cells.map(cell => Number(cell.replace(/[dD]/g, 'e')));
    if (nums.some(v => !Number.isFinite(v))) throw new Error(`All ${label} values must be finite.`);
    return nums;
  });
}

function addHint(root: HTMLElement, text: string): HTMLParagraphElement {
  const p = document.createElement('p');
  p.className = 'hint';
  p.textContent = text;
  root.append(p);
  return p;
}

function addInput(root: HTMLElement, name: string, label: string, value: string | number = '', type = 'text', required = true, placeholder = ''): HTMLInputElement {
  const wrap = document.createElement('label');
  wrap.className = 'field';
  wrap.textContent = label;
  const ctrl = document.createElement('input');
  ctrl.name = name;
  ctrl.type = type;
  ctrl.required = required;
  ctrl.value = String(value);
  if (placeholder) ctrl.placeholder = placeholder;
  if (type === 'number') ctrl.step = 'any';
  else ctrl.maxLength = 128;
  wrap.append(ctrl);
  root.append(wrap);
  return ctrl;
}

function addSelect(root: HTMLElement, name: string, label: string, options: Array<string | [string, string]>, value?: string): HTMLSelectElement {
  const wrap = document.createElement('label');
  wrap.className = 'field';
  wrap.textContent = label;
  const ctrl = document.createElement('select');
  ctrl.name = name;
  ctrl.required = true;
  for (const item of options) {
    if (Array.isArray(item)) ctrl.add(new Option(item[1], item[0]));
    else ctrl.add(new Option(item, item));
  }
  if (value !== undefined && Array.from(ctrl.options).some(o => o.value === value)) ctrl.value = value;
  wrap.append(ctrl);
  root.append(wrap);
  return ctrl;
}

function addCheckbox(root: HTMLElement, name: string, label: string, checked: boolean): HTMLInputElement {
  const wrap = document.createElement('label');
  wrap.className = 'selection-check';
  const ctrl = document.createElement('input');
  ctrl.name = name;
  ctrl.type = 'checkbox';
  ctrl.checked = checked;
  wrap.append(ctrl, ' ' + label);
  root.append(wrap);
  return ctrl;
}

function addVariableGrid(root: HTMLElement, choices: string[], selected: string[]): HTMLDivElement {
  const fieldset = document.createElement('div');
  fieldset.className = 'var-grid-box';
  const title = document.createElement('div');
  title.className = 'var-grid-title';
  title.textContent = 'Output variables';
  const grid = document.createElement('div');
  grid.className = 'var-grid';
  const activeSet = new Set(selected);
  for (const choice of choices) {
    const label = document.createElement('label');
    label.className = 'var-chip';
    const box = document.createElement('input');
    box.type = 'checkbox';
    box.name = 'variables';
    box.value = choice;
    box.checked = activeSet.has(choice);
    const span = document.createElement('span');
    span.textContent = choice;
    label.append(box, span);
    grid.append(label);
  }
  fieldset.append(title, grid);
  root.append(fieldset);
  return fieldset;
}

export function renderStaticAuthoringEditor(
  parent: HTMLElement,
  kind: string,
  state: StaticAuthoringState,
  selected: ActionTreeNode | undefined,
  applyButton: HTMLButtonElement,
): void {
  const steps = (kind.startsWith('boundary-')
    ? (state.analysisSteps?.filter(s => s.supportsMechanicalBCs) ?? state.steps ?? [])
    : (state.analysisSteps?.filter(s => s.supportsMechanicalLoads) ?? state.steps ?? [])
  ).map(s => s.name);
  const surfaceNames = (state.surfaces ?? []).map(s => s.name);
  const elementSurfaces = state.pressureSurfaces ?? (state.surfaces ?? []).filter(s => s.type === 'Element').map(s => s.name);
  const nodeSets = (state.nodeSets ?? []).filter(n => n.nodes > 0).map(n => n.name);
  const bodyRegions = state.bodyLoadRegions ?? [];
  const rpNames = (state.referencePoints ?? []).map(r => r.name);

  if (kind === 'material-density-save') {
    const mats = state.materials ?? [];
    const chosen = mats.find(m => m.name === selected?.name) ?? mats[0];
    const nameSel = addSelect(parent, 'name', 'Material', mats.map(m => m.name), chosen?.name);
    const eInput = addInput(parent, 'e', 'Elastic modulus', chosen?.youngsModulus ?? 210000, 'number');
    const nuInput = addInput(parent, 'nu', 'Poisson ratio', chosen?.poissonsRatio ?? 0.3, 'number');
    const rhoInput = addInput(parent, 'density', 'Density (leave empty to remove)', chosen?.density ?? '', 'number', false, 'e.g. 7.85e-9');
    nameSel.onchange = () => {
      const m = mats.find(item => item.name === nameSel.value);
      if (m) {
        eInput.value = String(m.youngsModulus);
        nuInput.value = String(m.poissonsRatio);
        rhoInput.value = m.density != null ? String(m.density) : '';
      }
    };
    addHint(parent, 'Density enables gravity and centrifugal body loads on solid sections using this material.');
    applyButton.disabled = !state.hasProject || mats.length === 0;
    return;
  }

  if (kind === 'material-plastic-save' || kind === 'material-plastic-remove') {
    const items = state.plasticity ?? [];
    const chosen = items.find(m => m.name === selected?.name) ?? items[0];
    const nameSel = addSelect(parent, 'name', 'Material', items.map(m => m.name), chosen?.name);
    if (kind === 'material-plastic-remove') {
      const note = addHint(parent, '');
      const sync = () => {
        const cur = items.find(m => m.name === nameSel.value);
        const hasPlastic = !!cur?.hardening && cur.points.length > 0;
        note.textContent = hasPlastic ? 'Remove plasticity from this material. Undo restores it.' : 'This material has no plasticity property.';
        applyButton.disabled = !state.hasProject || !hasPlastic;
      };
      nameSel.onchange = sync;
      sync();
      return;
    }
    const hardeningSel = addSelect(parent, 'hardening', 'Hardening rule', ['Isotropic', 'Kinematic', 'Combined'], chosen?.hardening ?? 'Isotropic');
    const wrap = document.createElement('label');
    wrap.className = 'field';
    wrap.textContent = 'Yield stress, plastic strain (one pair per row; first strain = 0)';
    const rows = document.createElement('textarea');
    rows.name = 'plasticRows';
    rows.rows = 5;
    rows.required = true;
    wrap.append(rows);
    parent.append(wrap);
    const sync = () => {
      const cur = items.find(m => m.name === nameSel.value);
      hardeningSel.value = cur?.hardening ?? 'Isotropic';
      rows.value = cur && cur.points.length
        ? cur.points.map(p => `${p.yieldStress}, ${p.plasticStrain}`).join('\n')
        : '250, 0\n350, 0.05';
    };
    nameSel.onchange = sync;
    sync();
    addHint(parent, 'Plastic strain must start at 0 and increase strictly. Leave elastic modulus & Poisson ratio unchanged.');
    applyButton.disabled = !state.hasProject || items.length === 0;
    return;
  }

  if (kind === 'boundary-active') {
    const supports = state.supports ?? [];
    const chosen = supports.find(s => s.name === selected?.name && s.step === selected?.step) ?? supports[0];
    const stepSel = addSelect(parent, 'step', 'Analysis step', steps, selected?.step ?? chosen?.step);
    const nameSel = addSelect(parent, 'name', 'Support', []);
    const activeSel = addSelect(parent, 'active', 'State', ['Active', 'Inactive']);
    const syncNames = () => {
      const list = supports.filter(s => s.step === stepSel.value);
      nameSel.replaceChildren(...list.map(s => new Option(s.name, s.name)));
      if (chosen && chosen.step === stepSel.value) nameSel.value = chosen.name;
      const cur = list.find(s => s.name === nameSel.value);
      activeSel.value = cur?.active === false ? 'Active' : 'Inactive';
      applyButton.disabled = !state.hasProject || !cur;
    };
    stepSel.onchange = syncNames;
    nameSel.onchange = () => {
      const cur = supports.find(s => s.step === stepSel.value && s.name === nameSel.value);
      activeSel.value = cur?.active === false ? 'Active' : 'Inactive';
    };
    syncNames();
    return;
  }

  if (kind === 'traction-add' || kind === 'rp-force-add') {
    const isTraction = kind === 'traction-add';
    addSelect(parent, 'step', 'Analysis step', steps, selected?.step ?? steps[0]);
    addInput(parent, 'name', isTraction ? 'Traction name' : 'Force name', isTraction ? 'Surface-traction-1' : 'RP-force-1');
    const targets = isTraction ? elementSurfaces : rpNames;
    addSelect(parent, 'region', isTraction ? 'Element surface' : 'Reference point', targets);
    const pair = document.createElement('div');
    pair.className = 'numeric-pair';
    parent.append(pair);
    addInput(parent, 'f1', isTraction ? 'F1 (total surface force)' : 'F1', 0, 'number');
    addInput(parent, 'f2', isTraction ? 'F2 (total surface force)' : 'F2', 0, 'number');
    addInput(parent, 'f3', isTraction ? 'F3 (total surface force)' : 'F3', 0, 'number');
    addHint(parent, isTraction
      ? (targets.length ? 'Surface traction distributes total force across the selected element surface.' : 'Create an element surface first.')
      : (targets.length ? 'Applies a concentrated force at the selected reference point.' : 'Create a reference point under Features first.'));
    applyButton.disabled = !state.hasProject || !steps.length || !targets.length;
    return;
  }

  if (kind === 'force-rename' || kind === 'force-active' || kind === 'force-remove') {
    const forces = state.forces ?? [];
    const chosen = forces.find(f => f.name === selected?.name && f.step === selected?.step) ?? forces[0];
    const stepSel = addSelect(parent, 'step', 'Analysis step', steps, selected?.step ?? chosen?.step);
    const nameSel = addSelect(parent, 'name', 'Force / traction', []);
    let newNameInput: HTMLInputElement | null = null;
    let activeSel: HTMLSelectElement | null = null;
    if (kind === 'force-rename') newNameInput = addInput(parent, 'newName', 'New load name', chosen?.name ?? '');
    if (kind === 'force-active') activeSel = addSelect(parent, 'active', 'State', ['Active', 'Inactive']);
    if (kind === 'force-remove') addHint(parent, 'Remove this force load from this step. Undo restores it.');
    const sync = () => {
      const list = forces.filter(f => f.step === stepSel.value);
      nameSel.replaceChildren(...list.map(f => new Option(f.name, f.name)));
      if (chosen && chosen.step === stepSel.value) nameSel.value = chosen.name;
      const cur = list.find(f => f.name === nameSel.value);
      if (newNameInput && cur) newNameInput.value = cur.name;
      if (activeSel && cur) activeSel.value = cur.active === false ? 'Active' : 'Inactive';
      applyButton.disabled = !state.hasProject || !cur;
    };
    stepSel.onchange = sync;
    nameSel.onchange = () => {
      const cur = forces.find(f => f.step === stepSel.value && f.name === nameSel.value);
      if (newNameInput && cur) newNameInput.value = cur.name;
      if (activeSel && cur) activeSel.value = cur.active === false ? 'Active' : 'Inactive';
    };
    sync();
    return;
  }

  if (kind.startsWith('pressure-')) {
    const pressures = state.pressures ?? [];
    const chosen = pressures.find(p => p.name === selected?.name && p.step === selected?.step) ?? pressures[0];
    const stepSel = addSelect(parent, 'step', 'Analysis step', steps, selected?.step ?? chosen?.step);
    if (kind === 'pressure-add') {
      addInput(parent, 'name', 'Pressure name', 'Pressure-1');
      addSelect(parent, 'region', 'Element surface', elementSurfaces);
      addInput(parent, 'magnitude', 'Pressure magnitude', 1, 'number');
      addHint(parent, elementSurfaces.length ? 'Positive pressure acts inward along element surface normals.' : 'Create an element surface first.');
      applyButton.disabled = !state.hasProject || !steps.length || !elementSurfaces.length;
      return;
    }
    const nameSel = addSelect(parent, 'name', 'Pressure load', []);
    const magInput = kind === 'pressure-save' ? addInput(parent, 'magnitude', 'Pressure magnitude', chosen?.magnitude ?? 1, 'number') : null;
    const activeSel = kind === 'pressure-active' ? addSelect(parent, 'active', 'State', ['Active', 'Inactive']) : null;
    if (kind === 'pressure-remove') addHint(parent, 'Remove this pressure load from this step. Undo restores it.');
    const sync = () => {
      const list = pressures.filter(p => p.step === stepSel.value);
      nameSel.replaceChildren(...list.map(p => new Option(p.name, p.name)));
      if (chosen && chosen.step === stepSel.value) nameSel.value = chosen.name;
      const cur = list.find(p => p.name === nameSel.value);
      if (magInput && cur) magInput.value = String(cur.magnitude);
      if (activeSel && cur) activeSel.value = cur.active ? 'Inactive' : 'Active';
      applyButton.disabled = !state.hasProject || !cur;
    };
    stepSel.onchange = sync;
    nameSel.onchange = () => {
      const cur = pressures.find(p => p.step === stepSel.value && p.name === nameSel.value);
      if (magInput && cur) magInput.value = String(cur.magnitude);
      if (activeSel && cur) activeSel.value = cur.active ? 'Inactive' : 'Active';
    };
    sync();
    return;
  }

  if (kind.startsWith('gravity-')) {
    const listAll = state.gravityLoads ?? [];
    const chosen = listAll.find(g => g.name === selected?.name && g.step === selected?.step) ?? listAll[0];
    const stepSel = addSelect(parent, 'step', 'Analysis step', steps, selected?.step ?? chosen?.step);
    if (kind === 'gravity-add') {
      addInput(parent, 'name', 'Gravity load name', 'Gravity-1');
      addSelect(parent, 'region', 'Density-backed solid region', bodyRegions);
      addInput(parent, 'a1', 'Acceleration A1', 0, 'number');
      addInput(parent, 'a2', 'Acceleration A2', -9.81, 'number');
      addInput(parent, 'a3', 'Acceleration A3', 0, 'number');
      addHint(parent, bodyRegions.length ? 'Applied to solid sections whose material defines a positive density.' : 'Assign a positive density to a section material first (Material → Density).');
      applyButton.disabled = !state.hasProject || !steps.length || !bodyRegions.length;
      return;
    }
    const nameSel = addSelect(parent, 'name', 'Gravity load', []);
    const a1 = kind === 'gravity-save' ? addInput(parent, 'a1', 'Acceleration A1', chosen?.a1 ?? 0, 'number') : null;
    const a2 = kind === 'gravity-save' ? addInput(parent, 'a2', 'Acceleration A2', chosen?.a2 ?? -9.81, 'number') : null;
    const a3 = kind === 'gravity-save' ? addInput(parent, 'a3', 'Acceleration A3', chosen?.a3 ?? 0, 'number') : null;
    const activeSel = kind === 'gravity-active' ? addSelect(parent, 'active', 'State', ['Active', 'Inactive']) : null;
    if (kind === 'gravity-remove') addHint(parent, 'Remove this gravity load from this step. Undo restores it.');
    const sync = () => {
      const list = listAll.filter(g => g.step === stepSel.value);
      nameSel.replaceChildren(...list.map(g => new Option(g.name, g.name)));
      if (chosen && chosen.step === stepSel.value) nameSel.value = chosen.name;
      const cur = list.find(g => g.name === nameSel.value);
      if (cur && a1 && a2 && a3) { a1.value = String(cur.a1); a2.value = String(cur.a2); a3.value = String(cur.a3); }
      if (cur && activeSel) activeSel.value = cur.active ? 'Inactive' : 'Active';
      applyButton.disabled = !state.hasProject || !cur;
    };
    stepSel.onchange = sync;
    nameSel.onchange = () => {
      const cur = listAll.find(g => g.step === stepSel.value && g.name === nameSel.value);
      if (cur && a1 && a2 && a3) { a1.value = String(cur.a1); a2.value = String(cur.a2); a3.value = String(cur.a3); }
      if (cur && activeSel) activeSel.value = cur.active ? 'Inactive' : 'Active';
    };
    sync();
    return;
  }

  if (kind.startsWith('centrifugal-')) {
    const listAll = state.centrifugalLoads ?? [];
    const chosen = listAll.find(c => c.name === selected?.name && c.step === selected?.step) ?? listAll[0];
    const stepSel = addSelect(parent, 'step', 'Analysis step', steps, selected?.step ?? chosen?.step);
    if (kind === 'centrifugal-add') {
      addInput(parent, 'name', 'Centrifugal load name', 'Centrifugal-1');
      addSelect(parent, 'region', 'Density-backed solid region', bodyRegions);
      addInput(parent, 'x', 'Axis point X', 0, 'number');
      addInput(parent, 'y', 'Axis point Y', 0, 'number');
      addInput(parent, 'z', 'Axis point Z', 0, 'number');
      addInput(parent, 'n1', 'Axis direction N1', 0, 'number');
      addInput(parent, 'n2', 'Axis direction N2', 0, 'number');
      addInput(parent, 'n3', 'Axis direction N3', 1, 'number');
      addInput(parent, 'rotationalSpeed', 'Rotational speed (rad/s)', 10, 'number');
      addHint(parent, bodyRegions.length ? 'Requires positive density on the solid section material.' : 'Assign a positive density to a section material first (Material → Density).');
      applyButton.disabled = !state.hasProject || !steps.length || !bodyRegions.length;
      return;
    }
    const nameSel = addSelect(parent, 'name', 'Centrifugal load', []);
    const fields = kind === 'centrifugal-save' ? {
      x: addInput(parent, 'x', 'Axis point X', chosen?.x ?? 0, 'number'),
      y: addInput(parent, 'y', 'Axis point Y', chosen?.y ?? 0, 'number'),
      z: addInput(parent, 'z', 'Axis point Z', chosen?.z ?? 0, 'number'),
      n1: addInput(parent, 'n1', 'Axis direction N1', chosen?.n1 ?? 0, 'number'),
      n2: addInput(parent, 'n2', 'Axis direction N2', chosen?.n2 ?? 0, 'number'),
      n3: addInput(parent, 'n3', 'Axis direction N3', chosen?.n3 ?? 1, 'number'),
      rotationalSpeed: addInput(parent, 'rotationalSpeed', 'Rotational speed (rad/s)', chosen?.rotationalSpeed ?? 10, 'number'),
    } : null;
    const activeSel = kind === 'centrifugal-active' ? addSelect(parent, 'active', 'State', ['Active', 'Inactive']) : null;
    if (kind === 'centrifugal-remove') addHint(parent, 'Remove this centrifugal load from this step. Undo restores it.');
    const sync = () => {
      const list = listAll.filter(c => c.step === stepSel.value);
      nameSel.replaceChildren(...list.map(c => new Option(c.name, c.name)));
      if (chosen && chosen.step === stepSel.value) nameSel.value = chosen.name;
      const cur = list.find(c => c.name === nameSel.value);
      if (cur && fields) {
        fields.x.value = String(cur.x); fields.y.value = String(cur.y); fields.z.value = String(cur.z);
        fields.n1.value = String(cur.n1); fields.n2.value = String(cur.n2); fields.n3.value = String(cur.n3);
        fields.rotationalSpeed.value = String(cur.rotationalSpeed);
      }
      if (cur && activeSel) activeSel.value = cur.active ? 'Inactive' : 'Active';
      applyButton.disabled = !state.hasProject || !cur;
    };
    stepSel.onchange = sync;
    nameSel.onchange = () => {
      const cur = listAll.find(c => c.step === stepSel.value && c.name === nameSel.value);
      if (cur && fields) {
        fields.x.value = String(cur.x); fields.y.value = String(cur.y); fields.z.value = String(cur.z);
        fields.n1.value = String(cur.n1); fields.n2.value = String(cur.n2); fields.n3.value = String(cur.n3);
        fields.rotationalSpeed.value = String(cur.rotationalSpeed);
      }
      if (cur && activeSel) activeSel.value = cur.active ? 'Inactive' : 'Active';
    };
    sync();
    return;
  }

  if (kind.startsWith('rp-')) {
    const rps = state.referencePoints ?? [];
    const chosen = rps.find(r => r.name === selected?.name) ?? rps[0];
    if (kind === 'rp-add') {
      addInput(parent, 'name', 'Reference point name', 'RP-1');
      addInput(parent, 'x', 'X coordinate', 0, 'number');
      addInput(parent, 'y', 'Y coordinate', 0, 'number');
      addInput(parent, 'z', 'Z coordinate', 0, 'number');
      addHint(parent, 'Reference points can drive rigid-body constraints and point loads.');
      return;
    }
    const nameSel = addSelect(parent, 'name', 'Reference point', rps.map(r => r.name), chosen?.name);
    if (kind === 'rp-remove') {
      const note = addHint(parent, '');
      const sync = () => {
        const cur = rps.find(r => r.name === nameSel.value);
        const blocked = !!cur && cur.dependents.length > 0;
        note.textContent = !cur ? 'No reference points exist.' : blocked
          ? `Referenced by: ${cur.dependents.join('; ')}. Reassign those definitions before removal.`
          : 'Remove this unused reference point. Undo restores it.';
        applyButton.disabled = !state.hasProject || !cur || blocked;
      };
      nameSel.onchange = sync;
      sync();
      return;
    }
    if (kind === 'rp-rename') {
      const newName = addInput(parent, 'newName', 'New name', chosen?.name ?? '');
      nameSel.onchange = () => { newName.value = nameSel.value; };
      applyButton.disabled = !state.hasProject || rps.length === 0;
      return;
    }
    const newName = addInput(parent, 'newName', 'Reference point name', chosen?.name ?? '');
    const x = addInput(parent, 'x', 'X coordinate', chosen?.x ?? 0, 'number');
    const y = addInput(parent, 'y', 'Y coordinate', chosen?.y ?? 0, 'number');
    const z = addInput(parent, 'z', 'Z coordinate', chosen?.z ?? 0, 'number');
    nameSel.onchange = () => {
      const cur = rps.find(r => r.name === nameSel.value);
      if (cur) { newName.value = cur.name; x.value = String(cur.x); y.value = String(cur.y); z.value = String(cur.z); }
    };
    applyButton.disabled = !state.hasProject || rps.length === 0;
    return;
  }

  if (kind.startsWith('constraint-')) {
    const constraints = state.constraints ?? [];
    const chosen = constraints.find(c => c.name === selected?.name) ?? constraints[0];
    if (kind === 'constraint-rename' || kind === 'constraint-active' || kind === 'constraint-remove') {
      const nameSel = addSelect(parent, 'name', 'Constraint', constraints.map(c => c.name), chosen?.name);
      if (kind === 'constraint-rename') {
        const newName = addInput(parent, 'newName', 'New constraint name', chosen?.name ?? '');
        nameSel.onchange = () => { newName.value = nameSel.value; };
      } else if (kind === 'constraint-active') {
        const activeSel = addSelect(parent, 'active', 'State', ['Active', 'Inactive']);
        const sync = () => {
          const cur = constraints.find(c => c.name === nameSel.value);
          activeSel.value = cur?.active ? 'Inactive' : 'Active';
        };
        nameSel.onchange = sync; sync();
      } else {
        addHint(parent, 'Remove this constraint. Undo restores it.');
      }
      applyButton.disabled = !state.hasProject || constraints.length === 0;
      return;
    }
    if (kind === 'constraint-tie-add' || kind === 'constraint-tie-save') {
      const ties = constraints.filter(c => c.kind === 'Tie');
      const curTie = ties.find(c => c.name === selected?.name) ?? ties[0];
      const nameSel = kind === 'constraint-tie-save' ? addSelect(parent, 'name', 'Tie constraint', ties.map(t => t.name), curTie?.name) : null;
      const newName = addInput(parent, kind === 'constraint-tie-save' ? 'newName' : 'name', 'Constraint name', kind === 'constraint-tie-save' ? (curTie?.name ?? '') : 'Tie-1');
      const masterSel = addSelect(parent, 'masterSurface', 'Master surface', surfaceNames, curTie?.masterRegion ?? surfaceNames[0]);
      const slaveSel = addSelect(parent, 'slaveSurface', 'Slave surface', surfaceNames, curTie?.slaveRegion ?? surfaceNames[1] ?? surfaceNames[0]);
      const tolInput = addInput(parent, 'positionTolerance', 'Position tolerance (blank = auto)', curTie?.positionTolerance ?? '', 'number', false, 'Auto');
      const adjustChk = addCheckbox(parent, 'adjust', 'Adjust slave nodes onto master surface', curTie?.adjust ?? true);
      if (nameSel) {
        nameSel.onchange = () => {
          const t = ties.find(item => item.name === nameSel.value);
          if (t) {
            newName.value = t.name;
            if (t.masterRegion) masterSel.value = t.masterRegion;
            if (t.slaveRegion) slaveSel.value = t.slaveRegion;
            tolInput.value = t.positionTolerance != null ? String(t.positionTolerance) : '';
            adjustChk.checked = t.adjust;
          }
        };
      }
      addHint(parent, surfaceNames.length >= 2 ? 'Master and slave surfaces must be distinct.' : 'Create at least two surfaces to define a tie constraint.');
      applyButton.disabled = !state.hasProject || surfaceNames.length < 2 || (kind === 'constraint-tie-save' && ties.length === 0);
      return;
    }
    if (kind === 'constraint-rigid-add' || kind === 'constraint-rigid-save') {
      const bodies = constraints.filter(c => c.kind === 'RigidBody');
      const curBody = bodies.find(c => c.name === selected?.name) ?? bodies[0];
      const nameSel = kind === 'constraint-rigid-save' ? addSelect(parent, 'name', 'Rigid body', bodies.map(b => b.name), curBody?.name) : null;
      const newName = addInput(parent, kind === 'constraint-rigid-save' ? 'newName' : 'name', 'Constraint name', kind === 'constraint-rigid-save' ? (curBody?.name ?? '') : 'RigidBody-1');
      const rpSel = addSelect(parent, 'referencePoint', 'Reference point', rpNames, curBody?.referencePoint ?? rpNames[0]);
      const regTypeSel = addSelect(parent, 'regionType', 'Region type', [['NodeSetName', 'Node set'], ['SurfaceName', 'Surface']], curBody?.regionType ?? 'NodeSetName');
      const regSel = addSelect(parent, 'region', 'Region', []);
      const syncRegions = (preferred?: string | null) => {
        const opts = regTypeSel.value === 'SurfaceName' ? surfaceNames : nodeSets;
        regSel.replaceChildren(...opts.map(o => new Option(o, o)));
        if (preferred && opts.includes(preferred)) regSel.value = preferred;
        applyButton.disabled = !state.hasProject || !rpNames.length || !opts.length || (kind === 'constraint-rigid-save' && bodies.length === 0);
      };
      regTypeSel.onchange = () => syncRegions();
      if (nameSel) {
        nameSel.onchange = () => {
          const b = bodies.find(item => item.name === nameSel.value);
          if (b) {
            newName.value = b.name;
            if (b.referencePoint) rpSel.value = b.referencePoint;
            if (b.regionType) regTypeSel.value = b.regionType;
            syncRegions(b.region);
          }
        };
      }
      syncRegions(curBody?.region);
      addHint(parent, rpNames.length ? 'Couples the target region rigidly to the selected reference point.' : 'Create a reference point under Features first.');
      return;
    }
    if (kind === 'constraint-spring-add' || kind === 'constraint-spring-save') {
      const springs = constraints.filter(c => c.kind === 'SurfaceSpring');
      const curSpring = springs.find(c => c.name === selected?.name) ?? springs[0];
      const nameSel = kind === 'constraint-spring-save' ? addSelect(parent, 'name', 'Surface spring', springs.map(s => s.name), curSpring?.name) : null;
      const newName = addInput(parent, kind === 'constraint-spring-save' ? 'newName' : 'name', 'Constraint name', kind === 'constraint-spring-save' ? (curSpring?.name ?? '') : 'Spring-1');
      const surfSel = addSelect(parent, 'region', 'Surface', surfaceNames, curSpring?.region ?? surfaceNames[0]);
      const perAreaChk = addCheckbox(parent, 'stiffnessPerArea', 'Stiffness per unit area', curSpring?.stiffnessPerArea ?? false);
      const k1 = addInput(parent, 'k1', 'Stiffness K1', curSpring?.k1 ?? 100, 'number');
      const k2 = addInput(parent, 'k2', 'Stiffness K2', curSpring?.k2 ?? 100, 'number');
      const k3 = addInput(parent, 'k3', 'Stiffness K3', curSpring?.k3 ?? 100, 'number');
      if (nameSel) {
        nameSel.onchange = () => {
          const s = springs.find(item => item.name === nameSel.value);
          if (s) {
            newName.value = s.name;
            if (s.region) surfSel.value = s.region;
            perAreaChk.checked = s.stiffnessPerArea;
            k1.value = String(s.k1 ?? 0); k2.value = String(s.k2 ?? 0); k3.value = String(s.k3 ?? 0);
          }
        };
      }
      applyButton.disabled = !state.hasProject || !surfaceNames.length || (kind === 'constraint-spring-save' && springs.length === 0);
      return;
    }
  }

  if (kind.startsWith('interaction-')) {
    const items = state.surfaceInteractions ?? [];
    const chosen = items.find(i => i.name === selected?.name) ?? items[0];
    if (kind === 'interaction-rename' || kind === 'interaction-remove') {
      const nameSel = addSelect(parent, 'name', 'Surface interaction', items.map(i => i.name), chosen?.name);
      if (kind === 'interaction-rename') {
        const newName = addInput(parent, 'newName', 'New interaction name', chosen?.name ?? '');
        nameSel.onchange = () => { newName.value = nameSel.value; };
        applyButton.disabled = !state.hasProject || items.length === 0;
      } else {
        const note = addHint(parent, '');
        const sync = () => {
          const cur = items.find(i => i.name === nameSel.value);
          const blocked = !!cur && cur.dependents.length > 0;
          note.textContent = !cur ? 'No surface interactions exist.' : blocked
            ? `Used by: ${cur.dependents.join('; ')}. Reassign those contact pairs before removal.`
            : 'Remove this unused surface interaction. Undo restores it.';
          applyButton.disabled = !state.hasProject || !cur || blocked;
        };
        nameSel.onchange = sync; sync();
      }
      return;
    }
    const nameSel = kind === 'interaction-save' ? addSelect(parent, 'name', 'Surface interaction', items.map(i => i.name), chosen?.name) : null;
    const newName = addInput(parent, kind === 'interaction-save' ? 'newName' : 'name', 'Interaction name', kind === 'interaction-save' ? (chosen?.name ?? '') : 'Contact-law-1');
    const behaviorSel = addSelect(parent, 'behaviorType', 'Pressure–overclosure', ['Hard', 'Linear', 'Exponential', 'Tabular', 'Tied'], chosen?.behaviorType ?? 'Hard');
    const kInput = addInput(parent, 'k', 'Contact stiffness K', chosen?.k ?? 1e12, 'number');
    const frictionInput = addInput(parent, 'frictionCoefficient', 'Friction coefficient μ (blank = frictionless)', chosen?.frictionCoefficient ?? '', 'number', false, 'e.g. 0.2');
    const stickInput = addInput(parent, 'stickSlope', 'Stick slope (optional)', chosen?.stickSlope ?? '', 'number', false, 'Default');
    const syncVisibility = () => {
      kInput.parentElement!.hidden = behaviorSel.value === 'Hard' || behaviorSel.value === 'Tabular';
      kInput.required = !kInput.parentElement!.hidden;
    };
    behaviorSel.onchange = syncVisibility;
    syncVisibility();
    if (nameSel) {
      nameSel.onchange = () => {
        const cur = items.find(i => i.name === nameSel.value);
        if (cur) {
          newName.value = cur.name;
          behaviorSel.value = cur.behaviorType;
          kInput.value = String(cur.k);
          frictionInput.value = cur.frictionCoefficient != null ? String(cur.frictionCoefficient) : '';
          stickInput.value = cur.stickSlope != null ? String(cur.stickSlope) : '';
          syncVisibility();
        }
      };
    }
    applyButton.disabled = !state.hasProject || (kind === 'interaction-save' && items.length === 0);
    return;
  }

  if (kind.startsWith('contact-pair-')) {
    const pairs = state.contactPairs ?? [];
    const interactions = (state.surfaceInteractions ?? []).map(i => i.name);
    const chosen = pairs.find(p => p.name === selected?.name) ?? pairs[0];
    if (kind === 'contact-pair-rename' || kind === 'contact-pair-active' || kind === 'contact-pair-remove') {
      const nameSel = addSelect(parent, 'name', 'Contact pair', pairs.map(p => p.name), chosen?.name);
      if (kind === 'contact-pair-rename') {
        const newName = addInput(parent, 'newName', 'New contact pair name', chosen?.name ?? '');
        nameSel.onchange = () => { newName.value = nameSel.value; };
        applyButton.disabled = !state.hasProject || pairs.length === 0;
      } else if (kind === 'contact-pair-active') {
        const activeSel = addSelect(parent, 'active', 'State', ['Active', 'Inactive']);
        const sync = () => {
          const cur = pairs.find(p => p.name === nameSel.value);
          activeSel.value = cur?.active ? 'Inactive' : 'Active';
        };
        nameSel.onchange = sync; sync();
        applyButton.disabled = !state.hasProject || pairs.length === 0;
      } else {
        const note = addHint(parent, '');
        const sync = () => {
          const cur = pairs.find(p => p.name === nameSel.value);
          const blocked = !!cur && cur.dependents.length > 0;
          note.textContent = !cur ? 'No contact pairs exist.' : blocked
            ? `Referenced by: ${cur.dependents.join('; ')}. Remove or reassign those history outputs first.`
            : 'Remove this contact pair. Undo restores it.';
          applyButton.disabled = !state.hasProject || !cur || blocked;
        };
        nameSel.onchange = sync; sync();
      }
      return;
    }
    const nameSel = kind === 'contact-pair-save' ? addSelect(parent, 'name', 'Contact pair', pairs.map(p => p.name), chosen?.name) : null;
    const newName = addInput(parent, kind === 'contact-pair-save' ? 'newName' : 'name', 'Contact pair name', kind === 'contact-pair-save' ? (chosen?.name ?? '') : 'Contact-pair-1');
    const intSel = addSelect(parent, 'surfaceInteraction', 'Surface interaction', interactions, chosen?.surfaceInteraction ?? interactions[0]);
    const methodSel = addSelect(parent, 'method', 'Discretization method', [['SurfaceToSurface', 'Surface-to-surface'], ['NodeToSurface', 'Node-to-surface']], chosen?.method ?? 'SurfaceToSurface');
    const masterSel = addSelect(parent, 'masterSurface', 'Master surface', surfaceNames, chosen?.masterSurface ?? surfaceNames[0]);
    const slaveSel = addSelect(parent, 'slaveSurface', 'Slave surface', surfaceNames, chosen?.slaveSurface ?? surfaceNames[1] ?? surfaceNames[0]);
    const smallSlidingChk = addCheckbox(parent, 'smallSliding', 'Small sliding', chosen?.smallSliding ?? false);
    const adjustChk = addCheckbox(parent, 'adjust', 'Adjust initial overclosure', chosen?.adjust ?? false);
    const adjSize = addInput(parent, 'adjustmentSize', 'Adjustment size (optional)', chosen?.adjustmentSize ?? '', 'number', false, 'Auto');
    if (nameSel) {
      nameSel.onchange = () => {
        const cur = pairs.find(p => p.name === nameSel.value);
        if (cur) {
          newName.value = cur.name; intSel.value = cur.surfaceInteraction; methodSel.value = cur.method;
          masterSel.value = cur.masterSurface; slaveSel.value = cur.slaveSurface;
          smallSlidingChk.checked = cur.smallSliding; adjustChk.checked = cur.adjust;
          adjSize.value = cur.adjustmentSize != null ? String(cur.adjustmentSize) : '';
        }
      };
    }
    addHint(parent, interactions.length && surfaceNames.length ? 'Defines a contact pair referencing an existing surface interaction.' : 'Create a surface interaction and surfaces first.');
    applyButton.disabled = !state.hasProject || !interactions.length || !surfaceNames.length || (kind === 'contact-pair-save' && pairs.length === 0);
    return;
  }

  if (kind.startsWith('field-output-')) {
    const data = state.fieldOutputs;
    if (!data || data.editingError) {
      addHint(parent, data?.editingError ?? 'Field output data unavailable.');
      applyButton.disabled = true;
      return;
    }
    const chosen = data.outputs.find(o => o.name === selected?.name && o.step === selected?.step) ?? data.outputs[0];
    const stepSel = addSelect(parent, 'step', 'Analysis step', data.steps, selected?.step ?? chosen?.step);
    if (kind === 'field-output-add') {
      addInput(parent, 'name', 'Field output name', 'Field-output-1');
      const kindSel = addSelect(parent, 'outputKind', 'Output type', ['Nodal', 'Element', 'Contact'], 'Nodal');
      const varContainer = document.createElement('div'); parent.append(varContainer);
      const elemOut = addSelect(parent, 'elementOutput', 'Element output mode', ['Default', 'TwoD', 'ThreeD'], 'Default');
      addCheckbox(parent, 'global', 'Global coordinate system', true);
      addCheckbox(parent, 'lastIterations', 'Write last iterations', false);
      addCheckbox(parent, 'contactElements', 'Write contact elements', false);
      const syncVars = () => {
        varContainer.replaceChildren();
        const choices = data.variableChoices[kindSel.value] ?? [];
        const defaults = kindSel.value === 'Nodal' ? ['U', 'RF'] : kindSel.value === 'Element' ? ['S', 'E'] : ['CDIS', 'CSTR'];
        addVariableGrid(varContainer, choices, defaults.filter(d => choices.includes(d)));
        elemOut.parentElement!.hidden = kindSel.value !== 'Element';
      };
      kindSel.onchange = syncVars; syncVars();
      applyButton.disabled = !state.hasProject || !data.steps.length;
      return;
    }
    const nameSel = addSelect(parent, 'name', 'Field output', []);
    const panel = document.createElement('div'); parent.append(panel);
    const syncBody = () => {
      panel.replaceChildren();
      const cur = data.outputs.find(o => o.step === stepSel.value && o.name === nameSel.value);
      applyButton.disabled = !state.hasProject || !cur;
      if (!cur) { addHint(panel, 'No field outputs in this step.'); return; }
      if (kind === 'field-output-remove') { addHint(panel, 'Remove this field output request. Undo restores it.'); return; }
      if (kind === 'field-output-propagate') { addHint(panel, 'Copy this field output request to all following static steps.'); return; }
      if (kind === 'field-output-duplicate') { addInput(panel, 'newName', 'Duplicate name', cur.name + '-copy'); return; }
      if (kind === 'field-output-active') { addSelect(panel, 'active', 'State', ['Active', 'Inactive'], cur.active ? 'Inactive' : 'Active'); return; }
      addInput(panel, 'newName', 'Field output name', cur.name);
      const kindInput = document.createElement('input'); kindInput.type = 'hidden'; kindInput.name = 'outputKind'; kindInput.value = cur.kind; panel.append(kindInput);
      addVariableGrid(panel, data.variableChoices[cur.kind] ?? cur.variables, cur.variables);
      if (cur.kind === 'Element') addSelect(panel, 'elementOutput', 'Element output mode', ['Default', 'TwoD', 'ThreeD'], cur.elementOutput);
      addCheckbox(panel, 'global', 'Global coordinate system', cur.global);
      addCheckbox(panel, 'lastIterations', 'Write last iterations', cur.lastIterations);
      addCheckbox(panel, 'contactElements', 'Write contact elements', cur.contactElements);
    };
    const syncNames = () => {
      const list = data.outputs.filter(o => o.step === stepSel.value);
      nameSel.replaceChildren(...list.map(o => new Option(o.name, o.name)));
      if (chosen && chosen.step === stepSel.value) nameSel.value = chosen.name;
      syncBody();
    };
    stepSel.onchange = syncNames; nameSel.onchange = syncBody; syncNames();
    return;
  }

  if (kind.startsWith('history-output-')) {
    const data = state.historyOutputs;
    if (!data || data.editingError) {
      addHint(parent, data?.editingError ?? 'History output data unavailable.');
      applyButton.disabled = true;
      return;
    }
    const chosen = data.outputs.find(o => o.name === selected?.name && o.step === selected?.step) ?? data.outputs[0];
    const stepSel = addSelect(parent, 'step', 'Analysis step', data.steps, selected?.step ?? chosen?.step);
    const regionsForKind = (k: string) => data.regions.filter(r => {
      if (k === 'Nodal') return r.regionType === 'NodeSetName' || r.regionType === 'SurfaceName' || r.regionType === 'ReferencePointName';
      if (k === 'Element') return r.regionType === 'ElementSetName';
      if (k === 'Contact') return r.regionType === 'ContactPair';
      return r.regionType === 'SurfaceName';
    });

    if (kind === 'history-output-add') {
      addInput(parent, 'name', 'History output name', 'History-output-1');
      const kindSel = addSelect(parent, 'outputKind', 'Output type', ['Nodal', 'Element', 'Contact', 'Section'], 'Nodal');
      const regionSel = addSelect(parent, 'regionTarget', 'Region', []);
      const varContainer = document.createElement('div'); parent.append(varContainer);
      const totalsSel = addSelect(parent, 'totals', 'Totals', ['No', 'Yes', 'Only'], 'No');
      const globalChk = addCheckbox(parent, 'global', 'Global coordinate system', true);
      const syncKind = () => {
        const compatible = regionsForKind(kindSel.value);
        regionSel.replaceChildren(...compatible.map(r => new Option(`${r.name} (${r.regionType.replace('Name', '')})`, `${r.regionType}:${r.name}`)));
        varContainer.replaceChildren();
        const choices = data.variableChoices[kindSel.value] ?? [];
        const def = choices[0] ? [choices[0]] : [];
        addVariableGrid(varContainer, choices, def);
        const isSection = kindSel.value === 'Section';
        totalsSel.parentElement!.hidden = isSection;
        globalChk.parentElement!.hidden = isSection;
        applyButton.disabled = !state.hasProject || !data.steps.length || compatible.length === 0;
      };
      kindSel.onchange = syncKind; syncKind();
      return;
    }
    const nameSel = addSelect(parent, 'name', 'History output', []);
    const panel = document.createElement('div'); parent.append(panel);
    const syncBody = () => {
      panel.replaceChildren();
      const cur = data.outputs.find(o => o.step === stepSel.value && o.name === nameSel.value);
      applyButton.disabled = !state.hasProject || !cur;
      if (!cur) { addHint(panel, 'No history outputs in this step.'); return; }
      if (kind === 'history-output-remove') { addHint(panel, 'Remove this history output request. Undo restores it.'); return; }
      if (kind === 'history-output-propagate') { addHint(panel, 'Copy this history output request to all following static steps.'); return; }
      if (kind === 'history-output-duplicate') { addInput(panel, 'newName', 'Duplicate name', cur.name + '-copy'); return; }
      if (kind === 'history-output-active') { addSelect(panel, 'active', 'State', ['Active', 'Inactive'], cur.active ? 'Inactive' : 'Active'); return; }
      addInput(panel, 'newName', 'History output name', cur.name);
      const kindInput = document.createElement('input'); kindInput.type = 'hidden'; kindInput.name = 'outputKind'; kindInput.value = cur.kind; panel.append(kindInput);
      const compatible = regionsForKind(cur.kind);
      addSelect(panel, 'regionTarget', 'Region', compatible.map(r => [`${r.regionType}:${r.name}`, `${r.name} (${r.regionType.replace('Name', '')})`] as [string, string]), `${cur.regionType}:${cur.region}`);
      addVariableGrid(panel, data.variableChoices[cur.kind] ?? cur.variables, cur.variables);
      if (cur.kind !== 'Section') {
        addSelect(panel, 'totals', 'Totals', ['No', 'Yes', 'Only'], cur.totals);
        addCheckbox(panel, 'global', 'Global coordinate system', cur.global);
      }
    };
    const syncNames = () => {
      const list = data.outputs.filter(o => o.step === stepSel.value);
      nameSel.replaceChildren(...list.map(o => new Option(o.name, o.name)));
      if (chosen && chosen.step === stepSel.value) nameSel.value = chosen.name;
      syncBody();
    };
    stepSel.onchange = syncNames; nameSel.onchange = syncBody; syncNames();
  }
}

export function staticAuthoringPayload(form: HTMLFormElement, action: string): { payload: Record<string, unknown>; nextSelectedKey: string | null } {
  const data = new FormData(form);
  const str = (key: string) => String(data.get(key) ?? '').trim();
  const num = (key: string) => {
    const val = Number(data.get(key));
    if (!Number.isFinite(val)) throw new Error(`Enter a finite numeric value for ${key}.`);
    return val;
  };
  const optNum = (key: string): number | null => {
    const raw = String(data.get(key) ?? '').trim();
    if (!raw) return null;
    const val = Number(raw);
    if (!Number.isFinite(val)) throw new Error(`Enter a finite numeric value for ${key}.`);
    return val;
  };
  const bool = (key: string) => data.get(key) !== null;
  const enc = (value: string) => encodeURIComponent(value);

  if (action === 'material-density-save') {
    const name = str('name');
    return {
      payload: { action, name, e: num('e'), nu: num('nu'), density: optNum('density') },
      nextSelectedKey: `model/materials/${enc(name)}`,
    };
  }
  if (action === 'material-plastic-save') {
    const name = str('name');
    const rows = parseTwoColumnRows(String(data.get('plasticRows') ?? ''), 'plasticity');
    return {
      payload: {
        action, name, hardening: str('hardening'),
        plasticPoints: rows.map(([yieldStress, plasticStrain]) => ({ yieldStress, plasticStrain })),
      },
      nextSelectedKey: `model/materials/${enc(name)}`,
    };
  }
  if (action === 'material-plastic-remove') {
    const name = str('name');
    return { payload: { action, name }, nextSelectedKey: `model/materials/${enc(name)}` };
  }
  if (action === 'boundary-active') {
    const step = str('step'), name = str('name');
    return { payload: { action, step, name, active: str('active') === 'Active' }, nextSelectedKey: `model/steps/${enc(step)}/bcs/${enc(name)}` };
  }
  if (action === 'traction-add' || action === 'rp-force-add') {
    const step = str('step'), name = str('name');
    return {
      payload: { action, step, name, region: str('region'), f1: num('f1'), f2: num('f2'), f3: num('f3') },
      nextSelectedKey: `model/steps/${enc(step)}/loads/${enc(name)}`,
    };
  }
  if (action === 'force-rename' || action === 'force-active' || action === 'force-remove') {
    const step = str('step'), name = str('name');
    const payload: Record<string, unknown> = { action, step, name };
    if (action === 'force-rename') payload.newName = str('newName');
    if (action === 'force-active') payload.active = str('active') === 'Active';
    return {
      payload,
      nextSelectedKey: action === 'force-remove' ? null : `model/steps/${enc(step)}/loads/${enc(action === 'force-rename' ? str('newName') : name)}`,
    };
  }
  if (action.startsWith('pressure-')) {
    const step = str('step'), name = str('name');
    const payload: Record<string, unknown> = { action, step, name };
    if (action === 'pressure-add') { payload.region = str('region'); payload.magnitude = num('magnitude'); }
    if (action === 'pressure-save') payload.magnitude = num('magnitude');
    if (action === 'pressure-active') payload.active = str('active') === 'Active';
    return { payload, nextSelectedKey: action === 'pressure-remove' ? null : `model/steps/${enc(step)}/loads/${enc(name)}` };
  }
  if (action.startsWith('gravity-')) {
    const step = str('step'), name = str('name');
    const payload: Record<string, unknown> = { action, step, name };
    if (action === 'gravity-add') { payload.region = str('region'); payload.a1 = num('a1'); payload.a2 = num('a2'); payload.a3 = num('a3'); }
    if (action === 'gravity-save') { payload.a1 = num('a1'); payload.a2 = num('a2'); payload.a3 = num('a3'); }
    if (action === 'gravity-active') payload.active = str('active') === 'Active';
    return { payload, nextSelectedKey: action === 'gravity-remove' ? null : `model/steps/${enc(step)}/loads/${enc(name)}` };
  }
  if (action.startsWith('centrifugal-')) {
    const step = str('step'), name = str('name');
    const payload: Record<string, unknown> = { action, step, name };
    if (action === 'centrifugal-add' || action === 'centrifugal-save') {
      if (action === 'centrifugal-add') payload.region = str('region');
      Object.assign(payload, { x: num('x'), y: num('y'), z: num('z'), n1: num('n1'), n2: num('n2'), n3: num('n3'), rotationalSpeed: num('rotationalSpeed') });
    }
    if (action === 'centrifugal-active') payload.active = str('active') === 'Active';
    return { payload, nextSelectedKey: action === 'centrifugal-remove' ? null : `model/steps/${enc(step)}/loads/${enc(name)}` };
  }
  if (action.startsWith('rp-')) {
    const name = str('name');
    const payload: Record<string, unknown> = { action, name };
    if (action === 'rp-add' || action === 'rp-save') {
      if (action === 'rp-save') payload.newName = str('newName');
      Object.assign(payload, { x: num('x'), y: num('y'), z: num('z') });
    }
    if (action === 'rp-rename') payload.newName = str('newName');
    const targetName = (action === 'rp-save' || action === 'rp-rename') ? str('newName') : name;
    return { payload, nextSelectedKey: action === 'rp-remove' ? null : `model/features/reference-points/${enc(targetName)}` };
  }
  if (action.startsWith('constraint-')) {
    const name = str('name');
    const payload: Record<string, unknown> = { action, name };
    let targetName = name;
    if (action === 'constraint-tie-add' || action === 'constraint-tie-save') {
      if (action === 'constraint-tie-save') { payload.newName = str('newName'); targetName = str('newName'); }
      Object.assign(payload, { masterSurface: str('masterSurface'), slaveSurface: str('slaveSurface'), positionTolerance: optNum('positionTolerance'), adjust: bool('adjust') });
    } else if (action === 'constraint-rigid-add' || action === 'constraint-rigid-save') {
      if (action === 'constraint-rigid-save') { payload.newName = str('newName'); targetName = str('newName'); }
      Object.assign(payload, { referencePoint: str('referencePoint'), regionType: str('regionType'), region: str('region') });
    } else if (action === 'constraint-spring-add' || action === 'constraint-spring-save') {
      if (action === 'constraint-spring-save') { payload.newName = str('newName'); targetName = str('newName'); }
      Object.assign(payload, { region: str('region'), stiffnessPerArea: bool('stiffnessPerArea'), k1: num('k1'), k2: num('k2'), k3: num('k3') });
    } else if (action === 'constraint-rename') {
      payload.newName = str('newName'); targetName = str('newName');
    } else if (action === 'constraint-active') {
      payload.active = str('active') === 'Active';
    }
    return { payload, nextSelectedKey: action === 'constraint-remove' ? null : `model/constraints/${enc(targetName)}` };
  }
  if (action.startsWith('interaction-')) {
    const name = str('name');
    const payload: Record<string, unknown> = { action, name };
    let targetName = name;
    if (action === 'interaction-add' || action === 'interaction-save') {
      if (action === 'interaction-save') { payload.newName = str('newName'); targetName = str('newName'); }
      Object.assign(payload, {
        behaviorType: str('behaviorType'),
        k: optNum('k') ?? 1e12,
        frictionCoefficient: optNum('frictionCoefficient'),
        stickSlope: optNum('stickSlope'),
      });
    } else if (action === 'interaction-rename') {
      payload.newName = str('newName'); targetName = str('newName');
    }
    return { payload, nextSelectedKey: action === 'interaction-remove' ? null : `model/contacts/interactions/${enc(targetName)}` };
  }
  if (action.startsWith('contact-pair-')) {
    const name = str('name');
    const payload: Record<string, unknown> = { action, name };
    let targetName = name;
    if (action === 'contact-pair-add' || action === 'contact-pair-save') {
      if (action === 'contact-pair-save') { payload.newName = str('newName'); targetName = str('newName'); }
      Object.assign(payload, {
        surfaceInteraction: str('surfaceInteraction'),
        method: str('method'),
        masterSurface: str('masterSurface'),
        slaveSurface: str('slaveSurface'),
        smallSliding: bool('smallSliding'),
        adjust: bool('adjust'),
        adjustmentSize: optNum('adjustmentSize'),
      });
    } else if (action === 'contact-pair-rename') {
      payload.newName = str('newName'); targetName = str('newName');
    } else if (action === 'contact-pair-active') {
      payload.active = str('active') === 'Active';
    }
    return { payload, nextSelectedKey: action === 'contact-pair-remove' ? null : `model/contacts/pairs/${enc(targetName)}` };
  }
  if (action.startsWith('field-output-')) {
    const step = str('step'), name = str('name');
    if (action === 'field-output-add' || action === 'field-output-save') {
      const variables = data.getAll('variables').map(v => String(v));
      if (!variables.length) throw new Error('Select at least one field output variable.');
      const targetName = action === 'field-output-save' ? str('newName') : name;
      const kind = str('outputKind');
      return {
        payload: {
          action, step, name,
          fieldOutputSettings: {
            name: targetName,
            kind,
            variables,
            global: bool('global'),
            lastIterations: bool('lastIterations'),
            contactElements: bool('contactElements'),
            elementOutput: kind === 'Element' ? (str('elementOutput') || 'Default') : 'Default',
          },
        },
        nextSelectedKey: `model/steps/${enc(step)}/field-outputs/${enc(targetName)}`,
      };
    }
    const payload: Record<string, unknown> = { action, step, name };
    if (action === 'field-output-duplicate') payload.newName = str('newName');
    if (action === 'field-output-active') payload.active = str('active') === 'Active';
    return {
      payload,
      nextSelectedKey: action === 'field-output-remove' ? null
        : `model/steps/${enc(step)}/field-outputs/${enc(action === 'field-output-duplicate' ? str('newName') : name)}`,
    };
  }
  if (action.startsWith('history-output-')) {
    const step = str('step'), name = str('name');
    if (action === 'history-output-add' || action === 'history-output-save') {
      const variables = data.getAll('variables').map(v => String(v));
      if (!variables.length) throw new Error('Select at least one history output variable.');
      const [regionType, ...regionParts] = str('regionTarget').split(':');
      const region = regionParts.join(':');
      const targetName = action === 'history-output-save' ? str('newName') : name;
      const kind = str('outputKind');
      return {
        payload: {
          action, step, name,
          historyOutputSettings: {
            name: targetName,
            kind,
            variables,
            regionType,
            region,
            totals: kind === 'Section' ? 'No' : (str('totals') || 'No'),
            global: kind === 'Section' ? true : bool('global'),
          },
        },
        nextSelectedKey: `model/steps/${enc(step)}/history-outputs/${enc(targetName)}`,
      };
    }
    const payload: Record<string, unknown> = { action, step, name };
    if (action === 'history-output-duplicate') payload.newName = str('newName');
    if (action === 'history-output-active') payload.active = str('active') === 'Active';
    return {
      payload,
      nextSelectedKey: action === 'history-output-remove' ? null
        : `model/steps/${enc(step)}/history-outputs/${enc(action === 'history-output-duplicate' ? str('newName') : name)}`,
    };
  }
  throw new Error(`Unsupported authoring action: ${action}`);
}
