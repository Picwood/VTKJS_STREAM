import type { ActionTreeNode } from './treeActions';

export interface ThermalExpansionView {
  zeroTemperature: number;
  rows: number[][];
}

export interface MaterialFullView {
  name: string;
  active: boolean;
  temperatureDependent: boolean;
  elastic: number[][];
  density: number[][];
  thermalConductivity: number[][];
  specificHeat: number[][];
  thermalExpansion: ThermalExpansionView | null;
  plasticHardening: string | null;
  plastic: number[][];
}

export interface ModelPropertiesView {
  absoluteZero: number | null;
  stefanBoltzmann: number | null;
  newtonGravity: number | null;
  unitSystem: string;
}

export interface AnalysisStepView {
  name: string;
  kind: string;
  definitionType: string;
  active: boolean;
  runAnalysis: boolean;
  nlgeom: boolean;
  perturbation: boolean;
  solverType: string;
  outputFrequency: number;
  incrementationType: string | null;
  timePeriod: number | null;
  initialTimeIncrement: number | null;
  minTimeIncrement: number | null;
  maxTimeIncrement: number | null;
  maxIncrements: number | null;
  numOfFrequencies: number | null;
  lowerFrequency: number | null;
  upperFrequency: number | null;
  storage: boolean | null;
  numOfBucklingFactors: number | null;
  accuracy: number | null;
  steadyState: boolean | null;
  deltmx: number | null;
  boundaries: number;
  loads: number;
  definedFields: number;
  fieldOutputs: number;
  historyOutputs: number;
  supportsMechanicalBCs: boolean;
  supportsThermalBCs: boolean;
  supportsMechanicalLoads: boolean;
  supportsThermalLoads: boolean;
  supportsDefinedTemperature: boolean;
}

export interface InitialTemperatureView {
  name: string;
  region: string;
  regionType: string;
  temperature: number;
  active: boolean;
}

export interface DefinedTemperatureView {
  step: string;
  name: string;
  region: string;
  regionType: string;
  temperature: number;
  amplitude: string;
  active: boolean;
}

export interface TemperatureBCView {
  step: string;
  name: string;
  region: string;
  regionType: string;
  temperature: number;
  amplitude: string;
  active: boolean;
}

export interface ThermalLoadView {
  step: string;
  name: string;
  kind: string;
  region: string;
  regionType: string;
  active: boolean;
  magnitude: number | null;
  addFlux: boolean | null;
  sinkTemperature: number | null;
  filmCoefficient: number | null;
  emissivity: number | null;
  cavityRadiation: boolean | null;
  cavityName: string | null;
  amplitude: string;
  secondaryAmplitude: string | null;
}

export interface SolverCapabilityView {
  id: string;
  name: string;
  available: boolean;
  status: string;
  version: string | null;
  canExecuteHosted: boolean;
  canExportHandoff: boolean;
  supportedSteps: string[];
  notes: string;
}

export interface SolverCapabilitiesView {
  solvers: SolverCapabilityView[];
  maxThreads: number;
  defaultTimeoutSeconds: number;
  maxTimeoutSeconds: number;
  maxConcurrentJobs: number;
}

export interface AnalysisJobView {
  jobId: string;
  name: string;
  solverId: string;
  solverVersion: string | null;
  sourceRevision: number;
  inputSha256: string;
  stepKinds: string[];
  threads: number;
  timeoutSeconds: number;
  status: string;
  createdUtc: string;
  startedUtc: string | null;
  finishedUtc: string | null;
  elapsedSeconds: number;
  exitCode: number | null;
  canOpenResults: boolean;
  hasFrd: boolean;
  hasDat: boolean;
  frdBytes: number;
  datBytes: number;
  resultFieldCount: number;
  openedRevision: number | null;
  error: string | null;
  logTail: string;
  progressFraction?: number | null;
  convergenceSummary?: string | null;
}

export interface AnalysisTypesStateView {
  hasProject: boolean;
  revision: number;
  readOnly?: boolean;
  materialsFull?: MaterialFullView[];
  modelProperties?: ModelPropertiesView | null;
  analysisSteps?: AnalysisStepView[];
  initialTemperatures?: InitialTemperatureView[];
  definedTemperatures?: DefinedTemperatureView[];
  temperatureBCs?: TemperatureBCView[];
  thermalLoads?: ThermalLoadView[];
  nodeSets?: { name: string; nodes: number }[];
  elementSets?: { name: string; elements: number }[];
  surfaces?: { name: string; type: string; faces: number; nodes: number }[];
  parts?: { name: string; elements: number }[];
  amplitudes?: { name: string }[];
  solvers?: SolverCapabilitiesView | null;
  jobs?: AnalysisJobView[];
}

export interface AnalysisRunnerHooks {
  readonly startJob: (request: { solverId: string; name?: string | undefined; threads: number; timeoutSeconds: number }) => Promise<AnalysisJobView>;
  readonly fetchJobs: () => Promise<{ solvers: SolverCapabilitiesView; jobs: AnalysisJobView[] }>;
  readonly fetchJob: (jobId: string) => Promise<AnalysisJobView>;
  readonly cancelJob: (jobId: string) => Promise<AnalysisJobView>;
  readonly openJobResults: (jobId: string) => Promise<void>;
  readonly downloadCodeAster: () => Promise<void>;
  readonly preflightLint?: () => Promise<{ valid: boolean; errors: { code: string; message: string }[]; warnings: { code: string; message: string }[]; estimatedDofs: number }>;
  readonly registerCleanup: (fn: () => void) => void;
}

const M08_ACTIONS = new Set([
  'material-properties-save',
  'model-properties-save',
  'analysis-step-add',
  'analysis-step-save',
  'analysis-step-duplicate',
  'analysis-step-active',
  'analysis-step-remove',
  'initial-temp-add',
  'initial-temp-save',
  'initial-temp-active',
  'initial-temp-remove',
  'defined-temp-add',
  'defined-temp-save',
  'defined-temp-active',
  'defined-temp-remove',
  'temp-bc-add',
  'temp-bc-save',
  'temp-bc-active',
  'temp-bc-remove',
  'thermal-load-add',
  'thermal-load-save',
  'thermal-load-active',
  'thermal-load-remove',
  'analysis-job-run',
  'analysis-job-inspect',
]);

export function isAnalysisTypesAction(action: string): boolean {
  return M08_ACTIONS.has(action);
}

export function formatNumberTable(rows: number[][] | undefined | null, includeLastColumn = true): string {
  if (!rows || rows.length === 0) return '';
  return rows
    .map(row => (includeLastColumn ? row : row.slice(0, Math.max(1, row.length - 1))).join(', '))
    .join('\n');
}

export function parseNumberTable(text: string, minCols: number, maxCols: number, label: string): number[][] {
  const lines = text
    .split(/\r?\n/)
    .map(line => line.trim())
    .filter(line => line.length > 0 && !line.startsWith('#'));
  const rows: number[][] = [];
  for (let i = 0; i < lines.length; i++) {
    const tokens = lines[i]!.split(/[,\s;]+/).filter(Boolean);
    if (tokens.length < minCols || tokens.length > maxCols) {
      throw new Error(`${label} row ${i + 1}: expected ${minCols === maxCols ? minCols : `${minCols}–${maxCols}`} numeric values.`);
    }
    const nums = tokens.map(Number);
    if (nums.some(n => !Number.isFinite(n))) {
      throw new Error(`${label} row ${i + 1}: all entries must be finite numbers.`);
    }
    rows.push(nums);
  }
  return rows;
}

export function parseOptionalNumber(raw: FormDataEntryValue | null): number | null {
  const text = String(raw ?? '').trim();
  if (!text) return null;
  const value = Number(text);
  if (!Number.isFinite(value)) throw new Error(`Invalid numeric value "${text}".`);
  return value;
}

export function buildMaterialPropertiesEdit(form: FormData): Record<string, unknown> {
  const name = String(form.get('name') ?? '').trim();
  if (!name) throw new Error('Select an existing material.');
  const temperatureDependent = form.get('temperatureDependent') === 'on';
  const elastic = parseNumberTable(String(form.get('elasticTable') ?? ''), 2, 3, 'Elastic');
  if (elastic.length === 0) throw new Error('Provide at least one elastic row [E, nu] or [E, nu, T].');
  const density = parseNumberTable(String(form.get('densityTable') ?? ''), 1, 2, 'Density');
  const thermalConductivity = parseNumberTable(String(form.get('conductivityTable') ?? ''), 1, 2, 'Thermal conductivity');
  const specificHeat = parseNumberTable(String(form.get('specificHeatTable') ?? ''), 1, 2, 'Specific heat');
  const expansionRows = parseNumberTable(String(form.get('expansionTable') ?? ''), 1, 2, 'Thermal expansion');
  const zeroTemp = parseOptionalNumber(form.get('zeroTemperature')) ?? 0;
  const plasticRows = parseNumberTable(String(form.get('plasticTable') ?? ''), 2, 3, 'Plasticity');
  const plasticHardening = String(form.get('plasticHardening') ?? 'Isotropic');
  return {
    action: 'material-properties-save',
    name,
    materialProperties: {
      temperatureDependent,
      elastic,
      density: density.length > 0 ? density : null,
      thermalConductivity: thermalConductivity.length > 0 ? thermalConductivity : null,
      specificHeat: specificHeat.length > 0 ? specificHeat : null,
      thermalExpansion: expansionRows.length > 0 ? { zeroTemperature: zeroTemp, rows: expansionRows } : null,
      plasticHardening: plasticRows.length > 0 ? plasticHardening : null,
      plastic: plasticRows.length > 0 ? plasticRows : null,
    },
  };
}

export function buildAnalysisTypesEdit(action: string, form: FormData): Record<string, unknown> {
  if (action === 'material-properties-save') return buildMaterialPropertiesEdit(form);
  if (action === 'model-properties-save') {
    return {
      action,
      name: 'ModelProperties',
      absoluteZero: parseOptionalNumber(form.get('absoluteZero')),
      stefanBoltzmann: parseOptionalNumber(form.get('stefanBoltzmann')),
      newtonGravity: parseOptionalNumber(form.get('newtonGravity')),
    };
  }
  if (action === 'analysis-step-add' || action === 'analysis-step-save') {
    const kind = String(form.get('stepKind') ?? 'HeatTransfer');
    const name = String(form.get('name') ?? '').trim();
    const solverType = String(form.get('solverType') ?? 'Default');
    const outputFrequencyRaw = parseOptionalNumber(form.get('outputFrequency'));
    return {
      action,
      step: String(form.get('step') ?? name),
      name,
      copyPrevious: form.get('copyPrevious') === 'on',
      analysisStepSettings: {
        name,
        kind,
        nlgeom: form.get('nlgeom') === 'on',
        perturbation: form.get('perturbation') === 'on',
        incrementationType: String(form.get('incrementationType') ?? 'Default'),
        timePeriod: parseOptionalNumber(form.get('timePeriod')) ?? 1,
        initialTimeIncrement: parseOptionalNumber(form.get('initialTimeIncrement')) ?? 1,
        minTimeIncrement: parseOptionalNumber(form.get('minTimeIncrement')) ?? 1e-5,
        maxTimeIncrement: parseOptionalNumber(form.get('maxTimeIncrement')) ?? 1e30,
        maxIncrements: Math.round(parseOptionalNumber(form.get('maxIncrements')) ?? 100),
        solverType,
        outputFrequency: outputFrequencyRaw === null ? null : Math.round(outputFrequencyRaw),
        numOfFrequencies: Math.round(parseOptionalNumber(form.get('numOfFrequencies')) ?? 10),
        lowerFrequency: parseOptionalNumber(form.get('lowerFrequency')),
        upperFrequency: parseOptionalNumber(form.get('upperFrequency')),
        storage: form.get('storage') === 'on',
        numOfBucklingFactors: Math.round(parseOptionalNumber(form.get('numOfBucklingFactors')) ?? 1),
        accuracy: parseOptionalNumber(form.get('accuracy')) ?? 0.0001,
        steadyState: form.get('steadyState') === 'on',
        deltmx: parseOptionalNumber(form.get('deltmx')),
      },
    };
  }
  if (action === 'analysis-step-duplicate') {
    return { action, step: String(form.get('step') ?? ''), newName: String(form.get('newName') ?? '').trim() };
  }
  if (action === 'analysis-step-active') {
    return { action, step: String(form.get('step') ?? ''), active: form.get('active') === 'true' };
  }
  if (action === 'analysis-step-remove') {
    return { action, step: String(form.get('step') ?? '') };
  }
  if (action === 'initial-temp-add' || action === 'initial-temp-save') {
    const [regionType, ...rest] = String(form.get('regionSpec') ?? '').split(':');
    return {
      action,
      name: String(form.get('name') ?? '').trim(),
      newName: form.get('newName') ? String(form.get('newName')).trim() : undefined,
      regionType: regionType || 'NodeSetName',
      region: rest.join(':'),
      temperature: parseOptionalNumber(form.get('temperature')),
    };
  }
  if (action === 'initial-temp-active') {
    return { action, name: String(form.get('name') ?? ''), active: form.get('active') === 'true' };
  }
  if (action === 'initial-temp-remove') {
    return { action, name: String(form.get('name') ?? '') };
  }
  if (action === 'defined-temp-add' || action === 'defined-temp-save' || action === 'temp-bc-add' || action === 'temp-bc-save') {
    const [regionType, ...rest] = String(form.get('regionSpec') ?? '').split(':');
    return {
      action,
      step: String(form.get('step') ?? ''),
      name: String(form.get('name') ?? '').trim(),
      newName: form.get('newName') ? String(form.get('newName')).trim() : undefined,
      regionType: regionType || 'NodeSetName',
      region: rest.join(':'),
      temperature: parseOptionalNumber(form.get('temperature')),
      amplitudeName: String(form.get('amplitudeName') ?? 'Default'),
    };
  }
  if (action === 'defined-temp-active' || action === 'temp-bc-active' || action === 'thermal-load-active') {
    return { action, step: String(form.get('step') ?? ''), name: String(form.get('name') ?? ''), active: form.get('active') === 'true' };
  }
  if (action === 'defined-temp-remove' || action === 'temp-bc-remove' || action === 'thermal-load-remove') {
    return { action, step: String(form.get('step') ?? ''), name: String(form.get('name') ?? '') };
  }
  if (action === 'thermal-load-add' || action === 'thermal-load-save') {
    const kind = String(form.get('loadKind') ?? 'FilmHeatTransfer');
    const [regionType, ...rest] = String(form.get('regionSpec') ?? '').split(':');
    return {
      action,
      step: String(form.get('step') ?? ''),
      name: String(form.get('name') ?? '').trim(),
      thermalLoadSettings: {
        name: String(form.get('newName') ?? form.get('name') ?? '').trim(),
        kind,
        regionType: regionType || 'SurfaceName',
        region: rest.join(':'),
        magnitude: parseOptionalNumber(form.get('magnitude')) ?? 0,
        addFlux: form.get('addFlux') === 'on',
        sinkTemperature: parseOptionalNumber(form.get('sinkTemperature')) ?? 20,
        filmCoefficient: parseOptionalNumber(form.get('filmCoefficient')) ?? 10,
        emissivity: parseOptionalNumber(form.get('emissivity')) ?? 0.8,
        cavityRadiation: form.get('cavityRadiation') === 'on',
        cavityName: String(form.get('cavityName') ?? '').trim() || null,
        amplitude: String(form.get('amplitude') ?? 'Default'),
        secondaryAmplitude: String(form.get('secondaryAmplitude') ?? 'Default'),
      },
    };
  }
  throw new Error(`Unsupported M08 action: ${action}`);
}

function addInput(parent: HTMLElement, name: string, label: string, value: string | number = '', type = 'text', required = true): HTMLInputElement {
  const wrapper = document.createElement('label');
  wrapper.className = 'field';
  wrapper.textContent = label;
  const control = document.createElement('input');
  control.name = name;
  control.type = type;
  control.required = required;
  control.value = value === null || value === undefined ? '' : String(value);
  if (type === 'number') control.step = 'any';
  else control.maxLength = 128;
  wrapper.append(control);
  parent.append(wrapper);
  return control;
}

function addTextarea(parent: HTMLElement, name: string, label: string, value: string, placeholder = '', rows = 3): HTMLTextAreaElement {
  const wrapper = document.createElement('label');
  wrapper.className = 'field';
  wrapper.textContent = label;
  const control = document.createElement('textarea');
  control.name = name;
  control.rows = rows;
  control.value = value;
  control.placeholder = placeholder;
  control.className = 'table-textarea';
  wrapper.append(control);
  parent.append(wrapper);
  return control;
}

function addSelect(parent: HTMLElement, name: string, label: string, options: Array<[string, string]>, value?: string): HTMLSelectElement {
  const wrapper = document.createElement('label');
  wrapper.className = 'field';
  wrapper.textContent = label;
  const control = document.createElement('select');
  control.name = name;
  control.required = true;
  for (const [val, text] of options) control.add(new Option(text, val));
  if (value !== undefined && options.some(([val]) => val === value)) control.value = value;
  wrapper.append(control);
  parent.append(wrapper);
  return control;
}

function addCheck(parent: HTMLElement, name: string, label: string, checked: boolean): HTMLInputElement {
  const wrapper = document.createElement('label');
  wrapper.className = 'selection-check';
  const control = document.createElement('input');
  control.type = 'checkbox';
  control.name = name;
  control.checked = checked;
  wrapper.append(control, document.createTextNode(' ' + label));
  parent.append(wrapper);
  return control;
}

function nodeRegionOptions(state: AnalysisTypesStateView): Array<[string, string]> {
  const opts: Array<[string, string]> = [];
  for (const ns of state.nodeSets ?? []) {
    if (ns.nodes > 0) opts.push([`NodeSetName:${ns.name}`, `Node set: ${ns.name} (${ns.nodes})`]);
  }
  for (const surf of state.surfaces ?? []) {
    if (surf.type === 'Node' && surf.nodes > 0) opts.push([`SurfaceName:${surf.name}`, `Nodal surface: ${surf.name} (${surf.nodes})`]);
  }
  return opts;
}

function elementSurfaceOptions(state: AnalysisTypesStateView): Array<[string, string]> {
  return (state.surfaces ?? [])
    .filter(s => s.type === 'Element' && s.faces > 0)
    .map(s => [`SurfaceName:${s.name}`, `Surface: ${s.name} (${s.faces} faces)`]);
}

function solidRegionOptions(state: AnalysisTypesStateView): Array<[string, string]> {
  const opts: Array<[string, string]> = [];
  for (const es of state.elementSets ?? []) {
    if (es.elements > 0) opts.push([`ElementSetName:${es.name}`, `Element set: ${es.name} (${es.elements})`]);
  }
  for (const p of state.parts ?? []) {
    if (p.elements > 0) opts.push([`PartName:${p.name}`, `Part: ${p.name} (${p.elements})`]);
  }
  return opts;
}

function amplitudeOptions(state: AnalysisTypesStateView): Array<[string, string]> {
  const opts: Array<[string, string]> = [['Default', 'Default (ramp/step)']];
  for (const amp of state.amplitudes ?? []) opts.push([amp.name, amp.name]);
  return opts;
}

export function renderAnalysisTypesEditor(
  parent: HTMLElement,
  action: string,
  state: AnalysisTypesStateView,
  selected: ActionTreeNode | undefined,
  applyButton: HTMLButtonElement,
  hooks: AnalysisRunnerHooks,
): void {
  if (action === 'analysis-job-run' || action === 'analysis-job-inspect') {
    applyButton.hidden = true;
    renderSolverRunnerCard(parent, action, state, selected, hooks);
    return;
  }

  applyButton.hidden = false;
  applyButton.disabled = !state.hasProject || Boolean(state.readOnly);

  if (action === 'material-properties-save') {
    const mats = state.materialsFull ?? [];
    if (mats.length === 0) {
      parent.innerHTML = '<p class="hint">Create an elastic material first.</p>';
      applyButton.disabled = true;
      return;
    }
    const preferred = selected?.kind === 'material' ? selected.name : mats[0]!.name;
    const matSelect = addSelect(parent, 'name', 'Material', mats.map(m => [m.name, m.name]), preferred);
    const fieldsHost = document.createElement('div');
    parent.append(fieldsHost);
    const renderMatFields = () => {
      const mat = mats.find(m => m.name === matSelect.value) ?? mats[0]!;
      fieldsHost.replaceChildren();
      const tdepCheck = addCheck(fieldsHost, 'temperatureDependent', 'Temperature-dependent property tables (include T column)', mat.temperatureDependent);
      const help = document.createElement('p');
      help.className = 'hint';
      help.textContent = 'Enter one row per line, comma-separated. Leave optional thermal/plasticity boxes blank to omit.';
      fieldsHost.append(help);
      addTextarea(fieldsHost, 'elasticTable', 'Elastic: E, nu[, T]', formatNumberTable(mat.elastic, mat.temperatureDependent), '210000, 0.3, 20', 2);
      addTextarea(fieldsHost, 'densityTable', 'Density (optional): rho[, T]', formatNumberTable(mat.density, mat.temperatureDependent), '7.85e-9, 20', 2);
      addTextarea(fieldsHost, 'conductivityTable', 'Thermal conductivity (optional): k[, T]', formatNumberTable(mat.thermalConductivity, mat.temperatureDependent), '50, 20', 2);
      addTextarea(fieldsHost, 'specificHeatTable', 'Specific heat (optional): cp[, T]', formatNumberTable(mat.specificHeat, mat.temperatureDependent), '460e6, 20', 2);
      addInput(fieldsHost, 'zeroTemperature', 'Thermal expansion zero temperature (T₀)', mat.thermalExpansion?.zeroTemperature ?? 0, 'number', false);
      addTextarea(fieldsHost, 'expansionTable', 'Thermal expansion (optional): alpha[, T]', formatNumberTable(mat.thermalExpansion?.rows, mat.temperatureDependent), '1.2e-5, 20', 2);
      addSelect(fieldsHost, 'plasticHardening', 'Plastic hardening (if rows provided)', [
        ['Isotropic', 'Isotropic'], ['Kinematic', 'Kinematic'], ['Combined', 'Combined'],
      ], mat.plasticHardening ?? 'Isotropic');
      addTextarea(fieldsHost, 'plasticTable', 'Plasticity (optional): yield_stress, plastic_strain[, T]', formatNumberTable(mat.plastic, mat.temperatureDependent), '250, 0, 20\n320, 0.05, 20', 2);
      tdepCheck.onchange = () => { /* user controls T columns in table text */ };
    };
    matSelect.onchange = renderMatFields;
    renderMatFields();
    return;
  }

  if (action === 'model-properties-save') {
    const props = state.modelProperties;
    const note = document.createElement('p');
    note.className = 'hint';
    note.textContent = `Unit system: ${props?.unitSystem ?? 'MM_TON_S_C'}. Required for radiation heat transfer (*PHYSICAL CONSTANTS). Leave blank to unset.`;
    parent.append(note);
    addInput(parent, 'absoluteZero', 'Absolute zero (e.g. -273.15 for °C)', props?.absoluteZero ?? '', 'number', false);
    addInput(parent, 'stefanBoltzmann', 'Stefan-Boltzmann constant (e.g. 5.670374e-8 W/(m²·K⁴))', props?.stefanBoltzmann ?? '', 'number', false);
    addInput(parent, 'newtonGravity', 'Newton gravity constant (optional)', props?.newtonGravity ?? '', 'number', false);
    return;
  }

  if (action === 'analysis-step-add' || action === 'analysis-step-save') {
    const allSteps = state.analysisSteps ?? [];
    const editing = action === 'analysis-step-save';
    const current = editing ? allSteps.find(s => s.name === (selected?.step ?? selected?.name)) ?? allSteps[0] : undefined;
    if (editing && !current) {
      parent.innerHTML = '<p class="hint">Select an existing analysis step.</p>';
      applyButton.disabled = true;
      return;
    }
    if (editing && current) {
      const hiddenStep = document.createElement('input');
      hiddenStep.type = 'hidden';
      hiddenStep.name = 'step';
      hiddenStep.value = current.name;
      parent.append(hiddenStep);
    }
    const kindOptions: Array<[string, string]> = [
      ['HeatTransfer', 'Heat Transfer (Thermal)'],
      ['Frequency', 'Frequency (Modal Eigenvalues)'],
      ['Buckle', 'Buckle (Linear Buckling)'],
      ['UncoupledTempDisp', 'Uncoupled Temp-Displacement'],
      ['CoupledTempDisp', 'Coupled Temp-Displacement'],
      ['Static', 'Static (Mechanical)'],
    ];
    const kindSelect = addSelect(parent, 'stepKind', 'Analysis step type', kindOptions, current?.kind ?? 'HeatTransfer');
    if (editing) {
      kindSelect.disabled = true;
      const hiddenKind = document.createElement('input');
      hiddenKind.type = 'hidden';
      hiddenKind.name = 'stepKind';
      hiddenKind.value = current!.kind;
      parent.append(hiddenKind);
    }
    const defaultName = current?.name ?? `Step-${allSteps.length + 1}`;
    addInput(parent, 'name', 'Step name', defaultName);
    const dynamicHost = document.createElement('div');
    parent.append(dynamicHost);
    const renderStepFields = () => {
      const kind = editing ? current!.kind : kindSelect.value;
      dynamicHost.replaceChildren();
      if (kind === 'Frequency') {
        addInput(dynamicHost, 'numOfFrequencies', 'Number of eigenmodes (1–500)', current?.numOfFrequencies ?? 6, 'number');
        const pair = document.createElement('div');
        pair.className = 'numeric-pair';
        dynamicHost.append(pair);
        addInput(pair, 'lowerFrequency', 'Lower freq (Hz, optional)', current?.lowerFrequency ?? '', 'number', false);
        addInput(pair, 'upperFrequency', 'Upper freq (Hz, optional)', current?.upperFrequency ?? '', 'number', false);
        addCheck(dynamicHost, 'perturbation', 'Linear perturbation (use preload from prior step)', current?.perturbation ?? false);
        addCheck(dynamicHost, 'storage', 'Write eigenvalues/stiffness storage (.eig)', current?.storage ?? false);
      } else if (kind === 'Buckle') {
        addInput(dynamicHost, 'numOfBucklingFactors', 'Number of buckling modes (1–100)', current?.numOfBucklingFactors ?? 2, 'number');
        addInput(dynamicHost, 'accuracy', 'Eigenvalue convergence accuracy', current?.accuracy ?? 0.0001, 'number');
        addCheck(dynamicHost, 'perturbation', 'Linear perturbation', current?.perturbation ?? false);
      } else {
        if (kind === 'HeatTransfer' || kind === 'UncoupledTempDisp' || kind === 'CoupledTempDisp') {
          addCheck(dynamicHost, 'steadyState', 'Steady-state analysis (uncheck for transient)', current?.steadyState ?? true);
          addInput(dynamicHost, 'deltmx', 'Max ΔT per increment DELTMX (optional)', current?.deltmx ?? '', 'number', false);
        }
        if (kind !== 'HeatTransfer') {
          addCheck(dynamicHost, 'nlgeom', 'Geometric nonlinearity (NLGEOM)', current?.nlgeom ?? false);
        }
        addSelect(dynamicHost, 'incrementationType', 'Incrementation', [
          ['Default', 'Default'], ['Automatic', 'Automatic'], ['Direct', 'Direct'],
        ], current?.incrementationType ?? 'Default');
        const pair1 = document.createElement('div');
        pair1.className = 'numeric-pair';
        dynamicHost.append(pair1);
        addInput(pair1, 'timePeriod', 'Time period', current?.timePeriod ?? 1, 'number');
        addInput(pair1, 'initialTimeIncrement', 'Initial increment', current?.initialTimeIncrement ?? 1, 'number');
        const pair2 = document.createElement('div');
        pair2.className = 'numeric-pair';
        dynamicHost.append(pair2);
        addInput(pair2, 'minTimeIncrement', 'Min increment', current?.minTimeIncrement ?? 1e-5, 'number');
        addInput(pair2, 'maxTimeIncrement', 'Max increment', current?.maxTimeIncrement ?? 1e30, 'number');
        addInput(dynamicHost, 'maxIncrements', 'Max increments', current?.maxIncrements ?? 100, 'number');
      }
      addSelect(dynamicHost, 'solverType', 'CalculiX matrix solver', [
        ['Default', 'Default'], ['PaStiX', 'PaStiX'], ['Pardiso', 'Pardiso'], ['Spooles', 'Spooles'], ['IterativeScaling', 'Iterative scaling'], ['IterativeCholesky', 'Iterative Cholesky'],
      ], current?.solverType ?? 'Default');
      if (!editing && allSteps.length > 0) {
        addCheck(dynamicHost, 'copyPrevious', 'Copy compatible BCs/loads from previous step', false);
      }
    };
    kindSelect.onchange = renderStepFields;
    renderStepFields();
    return;
  }

  if (action === 'analysis-step-duplicate' || action === 'analysis-step-active' || action === 'analysis-step-remove') {
    const steps = state.analysisSteps ?? [];
    const target = selected?.step ?? selected?.name ?? steps[0]?.name;
    const stepSel = addSelect(parent, 'step', 'Analysis step', steps.map(s => [s.name, `${s.name} (${s.kind})`]), target);
    if (action === 'analysis-step-duplicate') addInput(parent, 'newName', 'Duplicate step name', `${stepSel.value}_copy`);
    if (action === 'analysis-step-active') {
      const cur = steps.find(s => s.name === stepSel.value);
      addSelect(parent, 'active', 'State', [['true', 'Active'], ['false', 'Inactive']], String(!(cur?.active ?? true)));
    }
    return;
  }

  if (action === 'initial-temp-add' || action === 'initial-temp-save') {
    const regions = nodeRegionOptions(state);
    if (regions.length === 0) {
      parent.innerHTML = '<p class="hint">Create a nonempty node set first.</p>';
      applyButton.disabled = true;
      return;
    }
    const existing = action === 'initial-temp-save'
      ? (state.initialTemperatures ?? []).find(x => x.name === selected?.name) ?? state.initialTemperatures?.[0]
      : undefined;
    if (action === 'initial-temp-save' && existing) {
      const hidden = document.createElement('input');
      hidden.type = 'hidden'; hidden.name = 'name'; hidden.value = existing.name;
      parent.append(hidden);
      addInput(parent, 'newName', 'Name', existing.name);
    } else {
      addInput(parent, 'name', 'Name', `Initial_Temp-${(state.initialTemperatures?.length ?? 0) + 1}`);
    }
    addSelect(parent, 'regionSpec', 'Region (Node Set or Nodal Surface)', regions, existing ? `${existing.regionType}:${existing.region}` : regions[0]![0]);
    addInput(parent, 'temperature', 'Initial temperature', existing?.temperature ?? 20, 'number');
    return;
  }

  if (action === 'initial-temp-active' || action === 'initial-temp-remove') {
    const list = state.initialTemperatures ?? [];
    if (list.length === 0) { applyButton.disabled = true; return; }
    const sel = addSelect(parent, 'name', 'Initial temperature', list.map(x => [x.name, `${x.name} (T=${x.temperature})`]), selected?.name ?? list[0]!.name);
    if (action === 'initial-temp-active') {
      const cur = list.find(x => x.name === sel.value);
      addSelect(parent, 'active', 'State', [['true', 'Active'], ['false', 'Inactive']], String(!(cur?.active ?? true)));
    }
    return;
  }

  if (action === 'defined-temp-add' || action === 'defined-temp-save' || action === 'temp-bc-add' || action === 'temp-bc-save') {
    const isDefined = action.startsWith('defined-temp-');
    const isSave = action.endsWith('-save');
    const allSteps = (state.analysisSteps ?? []).filter(s => isDefined ? s.supportsDefinedTemperature : s.supportsThermalBCs);
    if (allSteps.length === 0) {
      parent.innerHTML = `<p class="hint">${isDefined ? 'Add a Static step to define prescribed step temperatures.' : 'Add a Heat Transfer or Coupled/Uncoupled Temp-Disp step for Temperature BCs.'}</p>`;
      applyButton.disabled = true;
      return;
    }
    const regions = nodeRegionOptions(state);
    if (regions.length === 0) {
      parent.innerHTML = '<p class="hint">Create a nonempty node set first.</p>';
      applyButton.disabled = true;
      return;
    }
    const list = isDefined ? (state.definedTemperatures ?? []) : (state.temperatureBCs ?? []);
    const existing = isSave ? list.find(x => x.name === selected?.name && (!selected?.step || x.step === selected.step)) ?? list[0] : undefined;
    addSelect(parent, 'step', 'Analysis step', allSteps.map(s => [s.name, `${s.name} (${s.kind})`]), existing?.step ?? selected?.step ?? allSteps[0]!.name);
    if (isSave && existing) {
      const hidden = document.createElement('input');
      hidden.type = 'hidden'; hidden.name = 'name'; hidden.value = existing.name;
      parent.append(hidden);
      addInput(parent, 'newName', 'Name', existing.name);
    } else {
      addInput(parent, 'name', 'Name', `${isDefined ? 'Defined_Temp' : 'Temp_BC'}-${list.length + 1}`);
    }
    addSelect(parent, 'regionSpec', 'Region (Node Set or Nodal Surface)', regions, existing ? `${existing.regionType}:${existing.region}` : regions[0]![0]);
    addInput(parent, 'temperature', 'Prescribed temperature', existing?.temperature ?? 100, 'number');
    addSelect(parent, 'amplitudeName', 'Amplitude', amplitudeOptions(state), existing?.amplitude ?? 'Default');
    return;
  }

  if (action === 'defined-temp-active' || action === 'defined-temp-remove' || action === 'temp-bc-active' || action === 'temp-bc-remove') {
    const isDefined = action.startsWith('defined-temp-');
    const list = isDefined ? (state.definedTemperatures ?? []) : (state.temperatureBCs ?? []);
    if (list.length === 0) { applyButton.disabled = true; return; }
    const item = list.find(x => x.name === selected?.name && (!selected?.step || x.step === selected.step)) ?? list[0]!;
    addSelect(parent, 'step', 'Step', [...new Set(list.map(x => x.step))].map(s => [s, s]), item.step);
    addSelect(parent, 'name', isDefined ? 'Defined temperature' : 'Temperature BC', list.map(x => [x.name, `${x.step} · ${x.name}`]), item.name);
    if (action.endsWith('-active')) {
      addSelect(parent, 'active', 'State', [['true', 'Active'], ['false', 'Inactive']], String(!item.active));
    }
    return;
  }

  if (action === 'thermal-load-add' || action === 'thermal-load-save') {
    const thermalSteps = (state.analysisSteps ?? []).filter(s => s.supportsThermalLoads);
    if (thermalSteps.length === 0) {
      parent.innerHTML = '<p class="hint">Add a Heat Transfer or Coupled/Uncoupled Temp-Disp step before creating thermal loads.</p>';
      applyButton.disabled = true;
      return;
    }
    const list = state.thermalLoads ?? [];
    const editing = action === 'thermal-load-save';
    const existing = editing ? list.find(x => x.name === selected?.name && (!selected?.step || x.step === selected.step)) ?? list[0] : undefined;
    addSelect(parent, 'step', 'Analysis step', thermalSteps.map(s => [s.name, `${s.name} (${s.kind})`]), existing?.step ?? selected?.step ?? thermalSteps[0]!.name);
    const kindOptions: Array<[string, string]> = [
      ['FilmHeatTransfer', 'Convective Film (*FILM)'],
      ['RadiationHeatTransfer', 'Radiation (*RADIATE)'],
      ['DFlux', 'Surface Heat Flux (*DFLUX S)'],
      ['CFlux', 'Concentrated Heat Flux (*CFLUX)'],
      ['BodyFlux', 'Body Heat Generation (*DFLUX BF)'],
    ];
    const kindSel = addSelect(parent, 'loadKind', 'Thermal load type', kindOptions, existing?.kind ?? 'FilmHeatTransfer');
    if (editing && existing) {
      kindSel.disabled = true;
      const hiddenKind = document.createElement('input');
      hiddenKind.type = 'hidden'; hiddenKind.name = 'loadKind'; hiddenKind.value = existing.kind;
      parent.append(hiddenKind);
      const hiddenName = document.createElement('input');
      hiddenName.type = 'hidden'; hiddenName.name = 'name'; hiddenName.value = existing.name;
      parent.append(hiddenName);
      addInput(parent, 'newName', 'Load name', existing.name);
    } else {
      addInput(parent, 'name', 'Load name', `ThermalLoad-${list.length + 1}`);
    }
    const dynamicHost = document.createElement('div');
    parent.append(dynamicHost);
    const renderFields = () => {
      const kind = editing && existing ? existing.kind : kindSel.value;
      dynamicHost.replaceChildren();
      const regions = kind === 'CFlux'
        ? nodeRegionOptions(state).filter(([val]) => val.startsWith('NodeSetName:'))
        : kind === 'BodyFlux'
          ? solidRegionOptions(state)
          : elementSurfaceOptions(state);
      if (regions.length === 0) {
        dynamicHost.innerHTML = `<p class="hint">No valid ${kind === 'CFlux' ? 'node set' : kind === 'BodyFlux' ? 'element set or part' : 'element surface'} is available for ${kind}.</p>`;
        applyButton.disabled = true;
        return;
      }
      applyButton.disabled = false;
      addSelect(dynamicHost, 'regionSpec', 'Target region', regions, existing ? `${existing.regionType}:${existing.region}` : regions[0]![0]);
      if (kind === 'FilmHeatTransfer') {
        addInput(dynamicHost, 'sinkTemperature', 'Ambient sink temperature', existing?.sinkTemperature ?? 20, 'number');
        addInput(dynamicHost, 'filmCoefficient', 'Film heat transfer coefficient (h ≥ 0)', existing?.filmCoefficient ?? 10, 'number');
        addSelect(dynamicHost, 'amplitude', 'Sink temperature amplitude', amplitudeOptions(state), existing?.amplitude ?? 'Default');
        addSelect(dynamicHost, 'secondaryAmplitude', 'Film coefficient amplitude', amplitudeOptions(state), existing?.secondaryAmplitude ?? 'Default');
      } else if (kind === 'RadiationHeatTransfer') {
        addInput(dynamicHost, 'sinkTemperature', 'Ambient sink temperature', existing?.sinkTemperature ?? 20, 'number');
        addInput(dynamicHost, 'emissivity', 'Emissivity (0–1)', existing?.emissivity ?? 0.85, 'number');
        addCheck(dynamicHost, 'cavityRadiation', 'Cavity radiation', existing?.cavityRadiation ?? false);
        addInput(dynamicHost, 'cavityName', 'Cavity ID (1–3 alphanumeric chars, if cavity)', existing?.cavityName ?? '', 'text', false);
        addSelect(dynamicHost, 'amplitude', 'Sink temperature amplitude', amplitudeOptions(state), existing?.amplitude ?? 'Default');
        addSelect(dynamicHost, 'secondaryAmplitude', 'Emissivity amplitude', amplitudeOptions(state), existing?.secondaryAmplitude ?? 'Default');
      } else {
        addInput(dynamicHost, 'magnitude', kind === 'CFlux' ? 'Heat power per node' : kind === 'DFlux' ? 'Heat flux per area' : 'Heat power per volume', existing?.magnitude ?? 10, 'number');
        if (kind === 'CFlux') addCheck(dynamicHost, 'addFlux', 'Add to existing nodal fluxes', existing?.addFlux ?? false);
        addSelect(dynamicHost, 'amplitude', 'Amplitude', amplitudeOptions(state), existing?.amplitude ?? 'Default');
      }
    };
    kindSel.onchange = renderFields;
    renderFields();
    return;
  }

  if (action === 'thermal-load-active' || action === 'thermal-load-remove') {
    const list = state.thermalLoads ?? [];
    if (list.length === 0) { applyButton.disabled = true; return; }
    const item = list.find(x => x.name === selected?.name && (!selected?.step || x.step === selected.step)) ?? list[0]!;
    addSelect(parent, 'step', 'Step', [...new Set(list.map(x => x.step))].map(s => [s, s]), item.step);
    addSelect(parent, 'name', 'Thermal load', list.map(x => [x.name, `${x.step} · ${x.name} (${x.kind})`]), item.name);
    if (action === 'thermal-load-active') {
      addSelect(parent, 'active', 'State', [['true', 'Active'], ['false', 'Inactive']], String(!item.active));
    }
  }
}

function renderSolverRunnerCard(
  parent: HTMLElement,
  action: string,
  state: AnalysisTypesStateView,
  selected: ActionTreeNode | undefined,
  hooks: AnalysisRunnerHooks,
): void {
  const solversInfo = state.solvers;
  let jobs = [...(state.jobs ?? [])];
  let selectedJobId: string | null = null;
  if (action === 'analysis-job-inspect' && selected?.key.startsWith('analyses/')) {
    const rawId = selected.key.slice('analyses/'.length);
    const matched = jobs.find(j => j.jobId.replace(/-/g, '') === rawId || j.jobId === rawId);
    selectedJobId = matched?.jobId ?? jobs[0]?.jobId ?? null;
  } else {
    selectedJobId = jobs[0]?.jobId ?? null;
  }

  // 1. Solver capabilities matrix
  const capBox = document.createElement('div');
  capBox.className = 'solver-cap-box';
  const capTitle = document.createElement('div');
  capTitle.className = 'var-grid-title';
  capTitle.textContent = 'Configured Server Solvers';
  capBox.append(capTitle);
  for (const s of solversInfo?.solvers ?? []) {
    const row = document.createElement('div');
    row.className = 'solver-cap-row';
    const badgeClass = s.canExecuteHosted ? 'cap-pill cap-ok' : 'cap-pill cap-blocked';
    const badgeText = s.canExecuteHosted
      ? `Available · ${s.version ?? 'installed'}`
      : s.status === 'blocked_unavailable' ? 'Unavailable (blocked)' : s.status;
    row.innerHTML = `<div class="solver-cap-head"><strong>${escapeHtml(s.name)}</strong><span class="${badgeClass}">${escapeHtml(badgeText)}</span></div><div class="solver-cap-note">${escapeHtml(s.notes)}</div>`;
    capBox.append(row);
  }
  parent.append(capBox);

  // 2. Launch hosted CalculiX solve box
  const launchBox = document.createElement('div');
  launchBox.className = 'solver-launch-box';
  const launchTitle = document.createElement('div');
  launchTitle.className = 'var-grid-title';
  launchTitle.textContent = 'Run Controlled Hosted Analysis';
  launchBox.append(launchTitle);

  const nameInput = addInput(launchBox, 'jobName', 'Analysis job name', `Run-r${state.revision}`, 'text', false);
  const solverSel = addSelect(launchBox, 'solverId', 'Solver backend',
    (solversInfo?.solvers ?? []).map(s => [
      s.id,
      s.canExecuteHosted ? `${s.name} (${s.version ?? 'ready'})` : `${s.name} — Unavailable (blocked)`,
    ]),
    'calculix');
  const pair = document.createElement('div');
  pair.className = 'numeric-pair';
  launchBox.append(pair);
  const threadsInput = addInput(pair, 'threads', `CPU threads (1–${solversInfo?.maxThreads ?? 4})`, Math.min(2, solversInfo?.maxThreads ?? 4), 'number', true);
  threadsInput.min = '1';
  threadsInput.max = String(solversInfo?.maxThreads ?? 4);
  threadsInput.step = '1';
  const timeoutInput = addInput(pair, 'timeoutSeconds', `Timeout s (5–${solversInfo?.maxTimeoutSeconds ?? 300})`, solversInfo?.defaultTimeoutSeconds ?? 120, 'number', true);
  timeoutInput.min = '5';
  timeoutInput.max = String(solversInfo?.maxTimeoutSeconds ?? 300);
  timeoutInput.step = '1';

  const btnRow = document.createElement('div');
  btnRow.className = 'solver-btn-row';
  const runBtn = document.createElement('button');
  runBtn.type = 'button';
  runBtn.id = 'start-hosted-solve';
  runBtn.className = 'primary';
  runBtn.textContent = 'Run CalculiX Solve';
  runBtn.disabled = !state.hasProject || Boolean(state.readOnly);
  const lintBtn = document.createElement('button');
  lintBtn.type = 'button';
  lintBtn.id = 'preflight-lint-btn';
  lintBtn.textContent = 'Pre-flight check';
  lintBtn.disabled = !state.hasProject || Boolean(state.readOnly) || !hooks.preflightLint;
  const asterBtn = document.createElement('button');
  asterBtn.type = 'button';
  asterBtn.id = 'download-code-aster-handoff';
  asterBtn.textContent = 'Code_Aster handoff (.zip)';
  asterBtn.disabled = !state.hasProject || Boolean(state.readOnly);
  btnRow.append(runBtn, lintBtn, asterBtn);
  launchBox.append(btnRow);

  const launchMsg = document.createElement('div');
  launchMsg.className = 'hint';
  launchBox.append(launchMsg);
  if (hooks.preflightLint) {
    lintBtn.onclick = async () => {
      lintBtn.disabled = true;
      launchMsg.textContent = 'Checking active CalculiX deck…';
      try {
        const rep = await hooks.preflightLint!();
        const firstErr = rep.errors[0]?.message ? ` (${rep.errors[0].message})` : '';
        launchMsg.textContent = rep.valid
          ? `Pre-flight OK (~${rep.estimatedDofs.toLocaleString()} DOFs, ${rep.warnings.length} warning(s)).`
          : `Pre-flight found ${rep.errors.length} error(s)${firstErr}.`;
      } catch (err) {
        launchMsg.textContent = err instanceof Error ? err.message : String(err);
      } finally {
        lintBtn.disabled = !state.hasProject || Boolean(state.readOnly);
      }
    };
  }
  parent.append(launchBox);

  // 3. Jobs list & active job detail / logs
  const jobsHost = document.createElement('div');
  jobsHost.className = 'solver-jobs-host';
  parent.append(jobsHost);

  let timer: number | null = null;
  let disposed = false;

  const stopPolling = () => {
    if (timer !== null) {
      window.clearInterval(timer);
      timer = null;
    }
  };
  hooks.registerCleanup(() => {
    disposed = true;
    stopPolling();
  });

  const renderJobs = () => {
    jobsHost.replaceChildren();
    const header = document.createElement('div');
    header.className = 'var-grid-title';
    header.textContent = `Project Analysis Jobs (${jobs.length})`;
    jobsHost.append(header);
    if (jobs.length === 0) {
      const empty = document.createElement('p');
      empty.className = 'hint';
      empty.textContent = 'No solver jobs run for this project yet. External handoff (.inp / .zip) remains available below.';
      jobsHost.append(empty);
      return;
    }

    const listEl = document.createElement('div');
    listEl.className = 'solver-job-list';
    for (const job of jobs) {
      const row = document.createElement('button');
      row.type = 'button';
      row.className = 'solver-job-item' + (job.jobId === selectedJobId ? ' active' : '');
      const statusTone = job.status === 'Succeeded' ? 'ok' : job.status === 'Running' || job.status === 'Queued' ? 'run' : 'err';
      row.innerHTML = `<span class="job-name">${escapeHtml(job.name)}</span><span class="job-meta">r${job.sourceRevision} · ${job.elapsedSeconds.toFixed(1)}s</span><span class="job-pill job-pill-${statusTone}">${escapeHtml(job.status)}</span>`;
      row.onclick = () => {
        selectedJobId = job.jobId;
        renderJobs();
      };
      listEl.append(row);
    }
    jobsHost.append(listEl);

    const activeJob = jobs.find(j => j.jobId === selectedJobId) ?? jobs[0];
    if (!activeJob) return;

    const detail = document.createElement('div');
    detail.className = 'solver-job-detail';
    const meta = document.createElement('div');
    meta.className = 'solver-job-meta';
    const progText = activeJob.convergenceSummary
      ? ` · ${activeJob.convergenceSummary}${typeof activeJob.progressFraction === 'number' ? ` (${Math.round(activeJob.progressFraction * 100)}%)` : ''}`
      : '';
    meta.textContent = `${activeJob.solverId} ${activeJob.solverVersion ?? ''} · Steps: ${activeJob.stepKinds.join(', ')} · Threads: ${activeJob.threads} · Elapsed: ${activeJob.elapsedSeconds.toFixed(2)}s` +
      progText +
      (activeJob.canOpenResults ? ` · ${activeJob.resultFieldCount} field components` : '');
    detail.append(meta);

    if (activeJob.error) {
      const errBox = document.createElement('div');
      errBox.className = 'solver-job-error';
      errBox.textContent = activeJob.error;
      detail.append(errBox);
    }

    const actionBar = document.createElement('div');
    actionBar.className = 'solver-btn-row';
    if (activeJob.status === 'Queued' || activeJob.status === 'Running') {
      const cancelBtn = document.createElement('button');
      cancelBtn.type = 'button';
      cancelBtn.id = 'cancel-hosted-solve';
      cancelBtn.className = 'danger';
      cancelBtn.textContent = 'Cancel Solve';
      cancelBtn.onclick = async () => {
        cancelBtn.disabled = true;
        try {
          const updated = await hooks.cancelJob(activeJob.jobId);
          jobs = jobs.map(j => j.jobId === updated.jobId ? updated : j);
          renderJobs();
        } catch (err) {
          launchMsg.textContent = err instanceof Error ? err.message : String(err);
        }
      };
      actionBar.append(cancelBtn);
    }
    if (activeJob.status === 'Succeeded' && activeJob.canOpenResults) {
      const openBtn = document.createElement('button');
      openBtn.type = 'button';
      openBtn.id = 'open-job-results';
      openBtn.className = 'primary';
      openBtn.textContent = activeJob.openedRevision ? `Re-open Results in 3D (r${activeJob.openedRevision})` : 'Open Results in 3D';
      openBtn.onclick = async () => {
        openBtn.disabled = true;
        launchMsg.textContent = 'Attaching verified FRD results and rendering 3D scene…';
        try {
          await hooks.openJobResults(activeJob.jobId);
        } catch (err) {
          launchMsg.textContent = err instanceof Error ? err.message : String(err);
          openBtn.disabled = false;
        }
      };
      actionBar.append(openBtn);
    }
    if (actionBar.childElementCount > 0) detail.append(actionBar);

    const logEl = document.createElement('pre');
    logEl.className = 'solver-log';
    logEl.textContent = activeJob.logTail || '(No solver output yet)';
    detail.append(logEl);
    jobsHost.append(detail);
  };

  const ensurePolling = () => {
    const anyActive = jobs.some(j => j.status === 'Queued' || j.status === 'Running');
    if (!anyActive) {
      stopPolling();
      return;
    }
    if (timer !== null) return;
    timer = window.setInterval(async () => {
      if (disposed) { stopPolling(); return; }
      try {
        const refreshed = await hooks.fetchJobs();
        if (disposed) return;
        jobs = refreshed.jobs;
        renderJobs();
        if (!jobs.some(j => j.status === 'Queued' || j.status === 'Running')) stopPolling();
      } catch {
        stopPolling();
      }
    }, 700);
  };

  runBtn.onclick = async () => {
    launchMsg.textContent = '';
    const threads = Math.round(Number(threadsInput.value));
    const timeoutSeconds = Math.round(Number(timeoutInput.value));
    runBtn.disabled = true;
    try {
      const started = await hooks.startJob({
        solverId: solverSel.value,
        name: nameInput.value.trim() || undefined,
        threads,
        timeoutSeconds,
      });
      jobs = [started, ...jobs.filter(j => j.jobId !== started.jobId)];
      selectedJobId = started.jobId;
      launchMsg.textContent = `Started ${started.name} (${started.status}). Polling solver output…`;
      renderJobs();
      ensurePolling();
    } catch (err) {
      launchMsg.textContent = err instanceof Error ? err.message : String(err);
    } finally {
      runBtn.disabled = !state.hasProject || Boolean(state.readOnly);
    }
  };

  asterBtn.onclick = async () => {
    launchMsg.textContent = '';
    try {
      await hooks.downloadCodeAster();
      launchMsg.textContent = 'Downloaded bounded Code_Aster linear-static handoff bundle (.zip). Execution requires a host with Code_Aster installed.';
    } catch (err) {
      launchMsg.textContent = err instanceof Error ? err.message : String(err);
    }
  };

  renderJobs();
  ensurePolling();
}

function escapeHtml(raw: string): string {
  return raw
    .replaceAll('&', '&amp;')
    .replaceAll('<', '&lt;')
    .replaceAll('>', '&gt;')
    .replaceAll('"', '&quot;');
}
