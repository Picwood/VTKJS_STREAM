export interface FatigueUnitLoadCaseView {
  loadName: string;
  loadType: string;
  stressFileKind: string;
  loadValue: number;
  variableValue: number;
  variableComponent: string;
  frdFileName: string;
  resultStep: number;
}

export interface FatigueLoadCaseView {
  name: string;
  repetitions: number;
  resultStep: number;
}

export interface FatigueLoadComponentView {
  name: string;
  unit: string;
  scale: number;
  offset: number;
  plot: boolean;
}

export interface FatigueGeneratedLoadView {
  name: string;
  unit: string;
  waveform: string;
  mean: number;
  amplitude: number;
  frequency: number;
  phase: number;
  cycles: number;
  samplesPerSecond: number;
  repetitions: number;
  resultStep: number;
}

export interface FatigueSnCurveView {
  name: string;
  comments: string;
  ds1: number;
  n1: number;
  n2: number;
  m1: number;
  m2: number;
  gf: number;
  allowableDamage: number;
  minS: number;
  maxS: number;
  meanMode: string;
  m: number;
  re: number;
  rm: number;
  observeYieldLines: boolean;
  extrapolateInCompression: boolean;
  dal: number;
  ps: number;
  std: number;
  calculationBackend: string;
  fatigueStress: string;
  cycleCounter: string;
  multiaxialCriterion: string;
  normalSearchPlanes: number;
  inclinedSearchPlanes: number;
  multiaxialK1: number;
  multiaxialK2: number;
}

export interface FatigueSetupView {
  model: {
    analysisName: string;
    inpFileName: string;
    frdFileName: string;
    resultStep: number;
    materials: string;
    edgeDetectionAngle: number;
    keepMaterialInterfaces: boolean;
    requireMatchingAnalysisAndResultNames: boolean;
    visiblePartNames: string[];
    unitLoadCases: FatigueUnitLoadCaseView[];
    partSnCurves: Record<string, string>;
  };
  loads: {
    format: string;
    loadsFileName: string;
    reduction: string;
    delM: number;
    delCycles: number;
    loadCases: FatigueLoadCaseView[];
    components: FatigueLoadComponentView[];
    generatedLoads: FatigueGeneratedLoadView[];
  };
  snCurve: FatigueSnCurveView;
  snCurves: FatigueSnCurveView[];
  sourceStressResultSetId?: string | null;
}

export interface FatigueBackendDescriptorView {
  id: string;
  name: string;
  available: boolean;
  qualified: boolean;
  status: 'available' | 'fallback_cpu' | 'unavailable';
  fallbackBackend?: string | null;
  version?: string | null;
  note: string;
}

export interface FatigueCapabilitiesView {
  pythonPath?: string | null;
  runnerAvailable: boolean;
  numpyVersion?: string | null;
  cupyAvailable: boolean;
  cudaDeviceAvailable: boolean;
  octaveAvailable: boolean;
  matlabAvailable: boolean;
  fatlabDirAvailable: boolean;
  backends: FatigueBackendDescriptorView[];
}

export interface FatigueUploadedLoadView {
  fileName: string;
  bytes: number;
  repetitions: number;
  componentNames: string[];
  units: string[];
  sampleCount: number;
  uploadedUtc: string;
}

export interface FatigueJobView {
  jobId: string;
  name: string;
  requestedBackend: string;
  effectiveBackend?: string | null;
  cudaFallbackUsed: boolean;
  sourceRevision: number;
  sourceStressResultSetId?: string | null;
  sourceStressResultSetName?: string | null;
  status: 'Queued' | 'Running' | 'Succeeded' | 'Failed' | 'Cancelled';
  progressPercent: number;
  progressMessage: string;
  createdUtc: string;
  startedUtc?: string | null;
  finishedUtc?: string | null;
  elapsedSeconds: number;
  exitCode?: number | null;
  canOpenResults: boolean;
  hasPackage: boolean;
  nodeCount: number;
  loadCaseCount: number;
  maxDamage?: number | null;
  maxUtilization?: number | null;
  minLife?: number | null;
  maxDseq?: number | null;
  outputResultSetId?: string | null;
  openedRevision?: number | null;
  error?: string | null;
  logTail: string;
}

export interface FatigueLoadPreviewView {
  componentName: string;
  originalSamples: number;
  reducedSamples: number;
  repetitions: number;
  minValue: number;
  maxValue: number;
  time: number[];
  values: number[];
  reducedTime: number[];
  reducedValues: number[];
  fftFrequencies: number[];
  fftAmplitudes: number[];
}

export interface FatigueOverviewView {
  capabilities: FatigueCapabilitiesView;
  setup: FatigueSetupView;
  hasStressResults: boolean;
  sourceStressResultSet?: { id: string; name: string } | null;
  availableSteps: number[];
  visibleParts: string[];
  snCurveDatabase: FatigueSnCurveView[];
  uploadedLoads: FatigueUploadedLoadView[];
  jobs: FatigueJobView[];
  vocabularies: {
    backends: string[];
    stressModes: string[];
    cycleCounters: string[];
    meanStressModes: string[];
    multiaxialCriteria: string[];
    reductionModes: string[];
  };
}

export interface FatigueWorkspaceHost {
  api: (path: string, init?: RequestInit) => Promise<Response>;
  run: (task: () => Promise<void>) => Promise<void>;
  refreshWorkspace: () => Promise<void>;
  onOpenedFatigueResults: (jobName: string) => Promise<void>;
  setStatus: (msg: string) => void;
  hasActiveProject: () => boolean;
}

export interface FatigueWorkspaceController {
  refresh: () => Promise<void>;
  dispose: () => void;
  getDiagnostics: () => {
    activeSubTab: string;
    hasStressResults: boolean;
    dirty: boolean;
    snPresetCount: number;
    jobCount: number;
    lastJobStatus: string | null;
    lastJobMaxDamage: number | null;
    lastJobEffectiveBackend: string | null;
    lastJobCudaFallback: boolean;
  };
}

/** Acklam inverse standard normal CDF (matching C# FatigueSnCurveSetup & Python runner). */
export function inverseNormalCdf(p: number): number {
  if (!(p > 0 && p < 1)) throw new RangeError('Probability p must be in (0, 1).');
  const a1 = -39.69683028665376, a2 = 220.9460984245205, a3 = -275.9285104469687;
  const a4 = 138.357751867269, a5 = -30.66479806614716, a6 = 2.506628277459239;
  const b1 = -54.47609879822406, b2 = 161.5858368580409, b3 = -155.6989798598866;
  const b4 = 66.80131188771972, b5 = -13.28068155288572;
  const c1 = -0.007784894002430293, c2 = -0.3223964580411365, c3 = -2.400758277161838;
  const c4 = -2.549732539343734, c5 = 4.374664141464968, c6 = 2.938163982698783;
  const d1 = 0.007784695709041462, d2 = 0.3224671290700398, d3 = 2.445134137142996;
  const d4 = 3.754408661907416;
  const pLow = 0.02425;
  const pHigh = 1 - pLow;
  if (p < pLow) {
    const q = Math.sqrt(-2 * Math.log(p));
    return (((((c1 * q + c2) * q + c3) * q + c4) * q + c5) * q + c6) /
      ((((d1 * q + d2) * q + d3) * q + d4) * q + 1);
  }
  if (p <= pHigh) {
    const q = p - 0.5;
    const r = q * q;
    return (((((a1 * r + a2) * r + a3) * r + a4) * r + a5) * r + a6) * q /
      (((((b1 * r + b2) * r + b3) * r + b4) * r + b5) * r + 1);
  }
  const q = Math.sqrt(-2 * Math.log(1 - p));
  return -(((((c1 * q + c2) * q + c3) * q + c4) * q + c5) * q + c6) /
    ((((d1 * q + d2) * q + d3) * q + d4) * q + 1);
}

/** Computes statistical survival-probability shift factor and effective ds1 / ds2 for an S-N curve. */
export function computeEffectiveSnValues(sn: Pick<FatigueSnCurveView, 'ds1' | 'n1' | 'n2' | 'm1' | 'gf' | 'ps' | 'std'>): {
  shiftFactor: number;
  effectiveDs1: number;
  effectiveDs2: number;
} {
  let shiftFactor = 1.0;
  if (sn.std > 0 && sn.ps > 0 && sn.ps < 100 && sn.m1 > 0 && Math.abs(sn.ps - 97.7) > 1e-9) {
    const dz = inverseNormalCdf(sn.ps / 100) - inverseNormalCdf(97.7 / 100);
    shiftFactor = Math.pow(10, -dz * sn.std / sn.m1);
  }
  const effectiveDs1 = sn.ds1 * shiftFactor;
  const effectiveDs2 = effectiveDs1 / Math.max(sn.gf, 1e-12) * Math.pow(Math.max(sn.n1, 1e-12) / Math.max(sn.n2, 1e-12), 1 / Math.max(sn.m1, 1e-12));
  return { shiftFactor, effectiveDs1, effectiveDs2 };
}

/** Formats fatigue damage / life numbers cleanly for summary cards. */
export function formatFatigueMetric(value: number | null | undefined, kind: 'damage' | 'life' | 'stress' | 'ur'): string {
  if (value === null || value === undefined || !Number.isFinite(value)) {
    return kind === 'life' ? '∞' : '—';
  }
  if (kind === 'life') {
    if (value >= 1e15) return '∞';
    return value >= 1e5 ? value.toExponential(3) : value.toFixed(1);
  }
  if (kind === 'damage') {
    return value === 0 ? '0' : (value < 1e-2 || value >= 1e3 ? value.toExponential(3) : value.toFixed(4));
  }
  return value.toPrecision(4);
}

/** Builds a clean inline SVG polyline path string for load preview / FFT charts. */
export function buildSvgPolylinePoints(xs: readonly number[], ys: readonly number[], width: number, height: number, pad = 6): string {
  if (xs.length < 2 || ys.length < 2) return '';
  const n = Math.min(xs.length, ys.length);
  let minX = xs[0]!, maxX = xs[0]!, minY = ys[0]!, maxY = ys[0]!;
  for (let i = 1; i < n; i++) {
    const xv = xs[i]!, yv = ys[i]!;
    if (xv < minX) minX = xv;
    if (xv > maxX) maxX = xv;
    if (yv < minY) minY = yv;
    if (yv > maxY) maxY = yv;
  }
  const dx = maxX - minX || 1;
  const dy = maxY - minY || 1;
  const iw = Math.max(1, width - 2 * pad);
  const ih = Math.max(1, height - 2 * pad);
  const pts: string[] = [];
  for (let i = 0; i < n; i++) {
    const px = pad + ((xs[i]! - minX) / dx) * iw;
    const py = pad + (1 - (ys[i]! - minY) / dy) * ih;
    pts.push(`${px.toFixed(1)},${py.toFixed(1)}`);
  }
  return pts.join(' ');
}

function el<K extends keyof HTMLElementTagNameMap>(tag: K, className?: string, text?: string): HTMLElementTagNameMap[K] {
  const node = document.createElement(tag);
  if (className) node.className = className;
  if (text !== undefined) node.textContent = text;
  return node;
}

function mkField(label: string, control: HTMLElement): HTMLLabelElement {
  const l = el('label', 'field');
  l.append(document.createTextNode(label), control);
  return l;
}

function cloneSetup(s: FatigueSetupView): FatigueSetupView {
  return JSON.parse(JSON.stringify(s)) as FatigueSetupView;
}

export function createFatigueWorkspaceController(
  container: HTMLElement,
  host: FatigueWorkspaceHost,
): FatigueWorkspaceController {
  type SubTab = 'loads' | 'model' | 'sn' | 'run';
  let activeSubTab: SubTab = 'loads';
  let overview: FatigueOverviewView | null = null;
  let savedSetup: FatigueSetupView | null = null;
  let draft: FatigueSetupView | null = null;
  let dirty = false;
  let lastPreview: FatigueLoadPreviewView | null = null;
  let pollTimer: number | null = null;

  const root = el('div', 'm12-root');

  // Sub-tabs matching upstream PrePoMax Fatigue editor
  const subNav = el('div', 'm11-agent-tabs m12-subnav');
  const tabButtons: Record<SubTab, HTMLButtonElement> = {
    loads: el('button', 'm11-tab active', 'Loads'),
    model: el('button', 'm11-tab', 'Model'),
    sn: el('button', 'm11-tab', 'S-N Curve'),
    run: el('button', 'm11-tab', 'Run & Export'),
  };
  tabButtons.loads.id = 'm12-tab-loads';
  tabButtons.model.id = 'm12-tab-model';
  tabButtons.sn.id = 'm12-tab-sn';
  tabButtons.run.id = 'm12-tab-run';
  for (const [k, btn] of Object.entries(tabButtons) as [SubTab, HTMLButtonElement][]) {
    btn.type = 'button';
    btn.onclick = () => selectTab(k);
  }
  subNav.append(tabButtons.loads, tabButtons.model, tabButtons.sn, tabButtons.run);

  // Copy-on-Edit / Save / Discard Bar
  const dirtyBar = el('div', 'm12-dirty-bar'); dirtyBar.id = 'm12-dirty-bar'; dirtyBar.hidden = true;
  const dirtyLabel = el('span', undefined, 'Unsaved fatigue edits');
  const saveDraftBtn = el('button', 'm09-chip-btn primary', 'Save setup'); saveDraftBtn.type = 'button'; saveDraftBtn.id = 'm12-save-setup';
  const cancelDraftBtn = el('button', 'm09-chip-btn', 'Cancel'); cancelDraftBtn.type = 'button'; cancelDraftBtn.id = 'm12-cancel-setup';
  dirtyBar.append(dirtyLabel, saveDraftBtn, cancelDraftBtn);

  const body = el('div', 'm12-body');
  const paneLoads = el('div', 'm12-pane'); paneLoads.id = 'm12-pane-loads';
  const paneModel = el('div', 'm12-pane'); paneModel.id = 'm12-pane-model'; paneModel.hidden = true;
  const paneSn = el('div', 'm12-pane'); paneSn.id = 'm12-pane-sn'; paneSn.hidden = true;
  const paneRun = el('div', 'm12-pane'); paneRun.id = 'm12-pane-run'; paneRun.hidden = true;
  body.append(paneLoads, paneModel, paneSn, paneRun);

  root.append(subNav, dirtyBar, body);
  container.replaceChildren(root);

  function selectTab(tab: SubTab): void {
    activeSubTab = tab;
    paneLoads.hidden = tab !== 'loads';
    paneModel.hidden = tab !== 'model';
    paneSn.hidden = tab !== 'sn';
    paneRun.hidden = tab !== 'run';
    for (const [k, btn] of Object.entries(tabButtons)) btn.classList.toggle('active', k === tab);
  }

  function markDirty(): void {
    dirty = true;
    dirtyBar.hidden = false;
  }

  saveDraftBtn.onclick = () => {
    if (!draft) return;
    const toSave = cloneSetup(draft);
    void host.run(async () => {
      const resp = await host.api('/api/workspace/fatigue/setup', {
        method: 'PUT',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify(toSave),
      });
      const data = await resp.json() as { setup: FatigueSetupView; overview: FatigueOverviewView };
      overview = data.overview;
      savedSetup = cloneSetup(data.setup);
      draft = cloneSetup(data.setup);
      dirty = false;
      dirtyBar.hidden = true;
      renderAll();
      host.setStatus('Saved fatigue setup to project.');
    });
  };

  cancelDraftBtn.onclick = () => {
    if (!savedSetup) return;
    draft = cloneSetup(savedSetup);
    dirty = false;
    dirtyBar.hidden = true;
    renderAll();
    host.setStatus('Discarded unsaved fatigue edits.');
  };

  function renderAll(): void {
    if (!overview || !draft) {
      paneLoads.replaceChildren(el('p', 'muted', 'Open a project with CalculiX stress results to configure fatigue analysis.'));
      paneModel.replaceChildren();
      paneSn.replaceChildren();
      paneRun.replaceChildren();
      return;
    }
    renderLoadsPane();
    renderModelPane();
    renderSnPane();
    renderRunPane();
  }

  // =========================================================================
  // TAB 1: LOADS (UPLOAD CSV, GENERATED WAVEFORMS, REDUCTION & FFT PREVIEW)
  // =========================================================================
  function renderLoadsPane(): void {
    paneLoads.replaceChildren();
    if (!overview || !draft) return;
    const d = draft;
    const ov = overview;

    // Upload CSV Card
    const uploadCard = el('div', 'm11-card');
    const uHead = el('div', 'm11-card-head');
    uHead.append(el('strong', undefined, 'Load History Source'));
    const upLbl = el('label', 'm09-chip-btn primary m11-import-label', '+ Upload CSV');
    const upInp = el('input'); upInp.type = 'file'; upInp.accept = '.csv,.txt,.dat'; upInp.id = 'm12-load-upload'; upInp.style.display = 'none';
    upLbl.append(upInp);
    uHead.append(upLbl);
    uploadCard.append(uHead);

    upInp.onchange = () => {
      const file = upInp.files?.[0];
      if (!file) return;
      void host.run(async () => {
        const resp = await host.api('/api/workspace/fatigue/loads/upload', {
          method: 'POST',
          headers: { 'Content-Type': 'application/octet-stream', 'X-File-Name': encodeURIComponent(file.name) },
          body: await file.arrayBuffer(),
        });
        const data = await resp.json() as { uploaded: FatigueUploadedLoadView; uploadedLoads: FatigueUploadedLoadView[] };
        ov.uploadedLoads = data.uploadedLoads;
        d.loads.loadsFileName = data.uploaded.fileName;
        d.loads.generatedLoads = [];
        d.loads.components = data.uploaded.componentNames.map((n, i) => ({
          name: n, unit: data.uploaded.units[i] ?? '', scale: 1, offset: 0, plot: true,
        }));
        if (d.loads.loadCases.length === 0) {
          d.loads.loadCases = [{ name: 'Uploaded History', repetitions: data.uploaded.repetitions, resultStep: ov.availableSteps[0] ?? 1 }];
        } else {
          d.loads.loadCases[0]!.repetitions = data.uploaded.repetitions;
        }
        if (d.model.unitLoadCases.length === 0 && d.loads.components[0]) {
          d.model.unitLoadCases = [{
            loadName: d.loads.components[0].name, loadType: 'Linear', stressFileKind: 'standard',
            loadValue: 1, variableValue: 0, variableComponent: '', frdFileName: '', resultStep: ov.availableSteps[0] ?? 1,
          }];
        }
        markDirty();
        renderAll();
        host.setStatus(`Uploaded load file "${data.uploaded.fileName}" (${data.uploaded.sampleCount} samples, ${data.uploaded.componentNames.join(', ')}).`);
      });
    };

    if (ov.uploadedLoads.length > 0) {
      const fileSel = el('select'); fileSel.id = 'm12-uploaded-load-select';
      fileSel.append(new Option('Use generated waveform(s) below', ''));
      for (const ul of ov.uploadedLoads) {
        fileSel.append(new Option(`${ul.fileName} (${ul.sampleCount} pts · ${ul.componentNames.join(', ')})`, ul.fileName));
      }
      fileSel.value = d.loads.loadsFileName || '';
      fileSel.onchange = () => {
        d.loads.loadsFileName = fileSel.value;
        markDirty();
        renderLoadsPane();
      };
      uploadCard.append(mkField('Active CSV file', fileSel));
    }

    // Reduction mode
    const redSel = el('select'); redSel.id = 'm12-load-reduction';
    for (const r of ov.vocabularies.reductionModes) redSel.append(new Option(r, r));
    redSel.value = d.loads.reduction;
    redSel.onchange = () => { d.loads.reduction = redSel.value; markDirty(); renderLoadsPane(); };
    uploadCard.append(mkField('Load reduction', redSel));

    if (d.loads.reduction.toLowerCase().includes('del')) {
      const delRow = el('div', 'numeric-pair');
      const mInp = el('input'); mInp.type = 'number'; mInp.step = 'any'; mInp.value = String(d.loads.delM);
      mInp.onchange = () => { d.loads.delM = Number(mInp.value) || 4; markDirty(); };
      const cInp = el('input'); cInp.type = 'number'; cInp.step = 'any'; cInp.value = String(d.loads.delCycles);
      cInp.onchange = () => { d.loads.delCycles = Number(cInp.value) || 1; markDirty(); };
      delRow.append(mkField('DEL slope m', mInp), mkField('DEL cycles N_eq', cInp));
      uploadCard.append(delRow);
    }
    paneLoads.append(uploadCard);

    // Generated Waveforms Card
    const genCard = el('div', 'm11-card');
    const gHead = el('div', 'm11-card-head');
    gHead.append(el('strong', undefined, `Generated Loads (${d.loads.generatedLoads.length})`));
    const addGenBtn = el('button', 'm09-chip-btn', '+ Add waveform'); addGenBtn.type = 'button'; addGenBtn.id = 'm12-add-gen';
    addGenBtn.onclick = () => {
      const nextStep = ov.availableSteps[Math.min(d.loads.generatedLoads.length, Math.max(0, ov.availableSteps.length - 1))] ?? 1;
      const compName = d.loads.generatedLoads.length === 0 ? 'Fx' : `F${d.loads.generatedLoads.length + 1}`;
      d.loads.loadsFileName = '';
      d.loads.generatedLoads.push({
        name: compName, unit: 'kN', waveform: 'Sinusoidal', mean: 0, amplitude: 1,
        frequency: 1, phase: 0, cycles: 5, samplesPerSecond: 200, repetitions: 1000, resultStep: nextStep,
      });
      d.loads.loadCases.push({ name: `Load case ${d.loads.loadCases.length + 1}`, repetitions: 1000, resultStep: nextStep });
      if (!d.loads.components.some(c => c.name.toLowerCase() === compName.toLowerCase())) {
        d.loads.components.push({ name: compName, unit: 'kN', scale: 1, offset: 0, plot: true });
      }
      markDirty();
      renderAll();
    };
    gHead.append(addGenBtn);
    genCard.append(gHead);

    d.loads.generatedLoads.forEach((gen, idx) => {
      const box = el('div', 'm12-subrow');
      const top = el('div', 'm11-card-head');
      top.append(el('strong', undefined, `Case ${idx + 1} · ${gen.name}`));
      if (d.loads.generatedLoads.length > 1) {
        const rm = el('button', 'm09-chip-btn danger', '×'); rm.type = 'button';
        rm.onclick = () => {
          d.loads.generatedLoads.splice(idx, 1);
          if (idx < d.loads.loadCases.length) d.loads.loadCases.splice(idx, 1);
          markDirty();
          renderAll();
        };
        top.append(rm);
      }
      box.append(top);

      const wfSel = el('select');
      for (const wf of ['Sinusoidal', 'Triangular', 'Square']) wfSel.append(new Option(wf, wf));
      wfSel.value = gen.waveform;
      wfSel.onchange = () => { gen.waveform = wfSel.value; markDirty(); };

      const ampInp = el('input'); ampInp.type = 'number'; ampInp.step = 'any'; ampInp.value = String(gen.amplitude);
      ampInp.id = `m12-gen-amp-${idx}`;
      ampInp.onchange = () => { gen.amplitude = Number(ampInp.value) || 0; markDirty(); };

      const meanInp = el('input'); meanInp.type = 'number'; meanInp.step = 'any'; meanInp.value = String(gen.mean);
      meanInp.onchange = () => { gen.mean = Number(meanInp.value) || 0; markDirty(); };

      const repInp = el('input'); repInp.type = 'number'; repInp.step = 'any'; repInp.value = String(gen.repetitions);
      repInp.id = `m12-gen-reps-${idx}`;
      repInp.onchange = () => {
        const v = Number(repInp.value) || 1;
        gen.repetitions = v;
        if (d.loads.loadCases[idx]) d.loads.loadCases[idx]!.repetitions = v;
        markDirty();
      };

      const stepSel = el('select');
      const steps = ov.availableSteps.length > 0 ? ov.availableSteps : [1];
      for (const s of steps) stepSel.append(new Option(`Step ${s}`, String(s)));
      stepSel.value = String(gen.resultStep);
      stepSel.onchange = () => {
        const s = Number(stepSel.value) || 1;
        gen.resultStep = s;
        if (d.loads.loadCases[idx]) d.loads.loadCases[idx]!.resultStep = s;
        markDirty();
      };

      const r1 = el('div', 'numeric-pair'); r1.append(mkField('Waveform', wfSel), mkField('Result step', stepSel));
      const r2 = el('div', 'numeric-pair'); r2.append(mkField('Amplitude', ampInp), mkField('Mean', meanInp));
      box.append(r1, r2, mkField('Repetitions', repInp));
      genCard.append(box);
    });
    paneLoads.append(genCard);

    // Signal + FFT Preview Card
    const prevCard = el('div', 'm11-card');
    const pHead = el('div', 'm11-card-head');
    pHead.append(el('strong', undefined, 'Time History & FFT Preview'));
    const prevBtn = el('button', 'm09-chip-btn primary', 'Preview'); prevBtn.type = 'button'; prevBtn.id = 'm12-preview-btn';
    prevBtn.onclick = () => void host.run(async () => {
      const resp = await host.api('/api/workspace/fatigue/loads/preview', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ setup: d, componentIndex: 0 }),
      });
      lastPreview = await resp.json() as FatigueLoadPreviewView;
      renderLoadsPane();
      host.setStatus(`Previewed ${lastPreview.componentName}: ${lastPreview.originalSamples} → ${lastPreview.reducedSamples} samples.`);
    });
    pHead.append(prevBtn);
    prevCard.append(pHead);

    if (lastPreview) {
      prevCard.append(
        el('div', 'm11-meta-line', `${lastPreview.componentName}: ${lastPreview.originalSamples} → ${lastPreview.reducedSamples} pts · range [${lastPreview.minValue.toPrecision(3)}, ${lastPreview.maxValue.toPrecision(3)}]`),
        renderPreviewSvg('Time History', lastPreview.time, lastPreview.values, lastPreview.reducedTime, lastPreview.reducedValues),
      );
      if (lastPreview.fftFrequencies.length >= 2) {
        prevCard.append(renderPreviewSvg('FFT Spectrum', lastPreview.fftFrequencies, lastPreview.fftAmplitudes));
      }
    } else {
      prevCard.append(el('div', 'muted', 'Click Preview to inspect load reduction and FFT frequency content.'));
    }
    paneLoads.append(prevCard);
  }

  function renderPreviewSvg(
    title: string,
    xs: number[],
    ys: number[],
    overlayXs?: number[],
    overlayYs?: number[],
  ): HTMLElement {
    const wrap = el('div', 'm12-chart-box');
    wrap.append(el('div', 'm09-mini-label', title));
    const svgNs = 'http://www.w3.org/2000/svg';
    const svg = document.createElementNS(svgNs, 'svg');
    svg.setAttribute('viewBox', '0 0 320 76');
    svg.setAttribute('class', 'm12-svg');
    const bg = document.createElementNS(svgNs, 'rect');
    bg.setAttribute('width', '320'); bg.setAttribute('height', '76'); bg.setAttribute('fill', '#f8fafd'); bg.setAttribute('rx', '4');
    svg.append(bg);

    const pts = buildSvgPolylinePoints(xs, ys, 320, 76);
    if (pts) {
      const poly = document.createElementNS(svgNs, 'polyline');
      poly.setAttribute('fill', 'none');
      poly.setAttribute('stroke', overlayXs ? '#94a3b8' : '#2455d4');
      poly.setAttribute('stroke-width', overlayXs ? '1.3' : '1.6');
      poly.setAttribute('points', pts);
      svg.append(poly);
    }
    if (overlayXs && overlayYs && overlayXs.length >= 2) {
      const rPts = buildSvgPolylinePoints(overlayXs, overlayYs, 320, 76);
      if (rPts) {
        const poly2 = document.createElementNS(svgNs, 'polyline');
        poly2.setAttribute('fill', 'none');
        poly2.setAttribute('stroke', '#2455d4');
        poly2.setAttribute('stroke-width', '1.8');
        poly2.setAttribute('points', rPts);
        svg.append(poly2);
      }
    }
    wrap.append(svg);
    return wrap;
  }

  // =========================================================================
  // TAB 2: MODEL (SOURCE STRESS PRESERVATION, UNIT LOADS, PER-PART S-N)
  // =========================================================================
  function renderModelPane(): void {
    paneModel.replaceChildren();
    if (!overview || !draft) return;
    const ov = overview;
    const d = draft;

    const srcCard = el('div', 'm11-card');
    srcCard.append(
      el('strong', undefined, 'Associated Stress Source'),
      ov.hasStressResults
        ? el('div', 'm11-meta-line', `STRESS source: ${ov.sourceStressResultSet?.name ?? 'Active stress FRD'} · Steps: [${ov.availableSteps.join(', ')}]`)
        : el('div', 'm09-err', 'No STRESS result set found. Run CalculiX or upload a STRESS .frd before fatigue.'),
      el('div', 'muted', 'Source stress association is preserved across repeated fatigue runs even when viewing FATIGUE contours.'),
    );
    paneModel.append(srcCard);

    // Unit Load Cases
    const ulcCard = el('div', 'm11-card');
    const uHead = el('div', 'm11-card-head');
    uHead.append(el('strong', undefined, `Unit Load Cases (${d.model.unitLoadCases.length})`));
    const addUlcBtn = el('button', 'm09-chip-btn', '+ Add ULC'); addUlcBtn.type = 'button'; addUlcBtn.id = 'm12-add-ulc';
    addUlcBtn.onclick = () => {
      d.model.unitLoadCases.push({
        loadName: d.loads.components[0]?.name ?? 'Fx',
        loadType: 'Linear',
        stressFileKind: 'standard',
        loadValue: 1,
        variableValue: 0,
        variableComponent: '',
        frdFileName: '',
        resultStep: ov.availableSteps[0] ?? 1,
      });
      markDirty();
      renderModelPane();
    };
    uHead.append(addUlcBtn);
    ulcCard.append(uHead);

    d.model.unitLoadCases.forEach((ulc, idx) => {
      const box = el('div', 'm12-subrow');
      const top = el('div', 'm11-card-head');
      top.append(el('strong', undefined, `${ulc.loadName} · ${ulc.stressFileKind}`));
      if (d.model.unitLoadCases.length > 1) {
        const rm = el('button', 'm09-chip-btn danger', '×'); rm.type = 'button';
        rm.onclick = () => { d.model.unitLoadCases.splice(idx, 1); markDirty(); renderModelPane(); };
        top.append(rm);
      }
      box.append(top);

      const kindSel = el('select');
      for (const [k, label] of [['standard', 'Linear'], ['positive', 'Bilinear Positive'], ['negative', 'Bilinear Negative'], ['nonlinear', 'Nonlinear Point'], ['variable', 'Variable / Brake']] as const) {
        kindSel.append(new Option(label, k));
      }
      kindSel.value = ulc.stressFileKind;
      kindSel.onchange = () => {
        ulc.stressFileKind = kindSel.value;
        if (ulc.stressFileKind === 'negative' && ulc.loadValue > 0) ulc.loadValue = -ulc.loadValue;
        markDirty();
        renderModelPane();
      };

      const stepSel = el('select');
      for (const s of (ov.availableSteps.length > 0 ? ov.availableSteps : [1])) stepSel.append(new Option(`Step ${s}`, String(s)));
      stepSel.value = String(ulc.resultStep);
      stepSel.onchange = () => { ulc.resultStep = Number(stepSel.value) || 1; markDirty(); };

      const valInp = el('input'); valInp.type = 'number'; valInp.step = 'any'; valInp.value = String(ulc.loadValue);
      valInp.onchange = () => { ulc.loadValue = Number(valInp.value); markDirty(); };

      const nameInp = el('input'); nameInp.value = ulc.loadName;
      nameInp.onchange = () => { ulc.loadName = nameInp.value.trim() || 'Fx'; markDirty(); };

      const r1 = el('div', 'numeric-pair'); r1.append(mkField('Load name', nameInp), mkField('Kind', kindSel));
      const r2 = el('div', 'numeric-pair'); r2.append(mkField('Ref load value', valInp), mkField('Result step', stepSel));
      box.append(r1, r2);
      ulcCard.append(box);
    });
    paneModel.append(ulcCard);

    // Per-Part S-N Curves
    if (ov.visibleParts.length > 0) {
      const partCard = el('div', 'm11-card');
      partCard.append(el('strong', undefined, 'Per-Part S-N Curve Overrides'));
      for (const part of ov.visibleParts) {
        const sel = el('select');
        sel.append(new Option(`Default (${d.snCurve.name})`, ''));
        for (const c of ov.snCurveDatabase) sel.append(new Option(c.name, c.name));
        sel.value = d.model.partSnCurves[part] ?? '';
        sel.onchange = () => {
          if (sel.value) d.model.partSnCurves[part] = sel.value;
          else delete d.model.partSnCurves[part];
          markDirty();
        };
        partCard.append(mkField(part, sel));
      }
      paneModel.append(partCard);
    }
  }

  // =========================================================================
  // TAB 3: S-N CURVE (DATABASE PRESETS, PS/STD SHIFT, STRESS/COUNTER/MEAN)
  // =========================================================================
  function renderSnPane(): void {
    paneSn.replaceChildren();
    if (!overview || !draft) return;
    const ov = overview;
    const sn = draft.snCurve;

    const presetCard = el('div', 'm11-card');
    presetCard.append(el('strong', undefined, 'S-N Curve Library'));
    const presetRow = el('div', 'm09-inline-row');
    const presetSel = el('select'); presetSel.id = 'm12-sn-preset';
    for (const c of ov.snCurveDatabase) presetSel.append(new Option(c.name, c.name));
    if (ov.snCurveDatabase.some(c => c.name === sn.name)) presetSel.value = sn.name;
    const loadPresetBtn = el('button', 'm09-chip-btn primary', 'Apply'); loadPresetBtn.type = 'button'; loadPresetBtn.id = 'm12-sn-apply-preset';
    loadPresetBtn.onclick = () => {
      const found = ov.snCurveDatabase.find(c => c.name === presetSel.value);
      if (!found) return;
      Object.assign(sn, {
        name: found.name, comments: found.comments, ds1: found.ds1, n1: found.n1, n2: found.n2,
        m1: found.m1, m2: found.m2, gf: found.gf, allowableDamage: found.allowableDamage,
        dal: found.allowableDamage, minS: found.minS, maxS: found.maxS, meanMode: found.meanMode,
        m: found.m, re: found.re, rm: found.rm, observeYieldLines: found.observeYieldLines,
        extrapolateInCompression: found.extrapolateInCompression, ps: found.ps, std: found.std,
      });
      markDirty();
      renderSnPane();
      host.setStatus(`Applied S-N preset "${found.name}".`);
    };
    const savePresetBtn = el('button', 'm09-chip-btn', 'Save preset'); savePresetBtn.type = 'button'; savePresetBtn.id = 'm12-sn-save-preset';
    savePresetBtn.onclick = () => void host.run(async () => {
      const resp = await host.api('/api/fatigue/sn-curves', {
        method: 'POST', headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify(sn),
      });
      const data = await resp.json() as { curves: FatigueSnCurveView[] };
      ov.snCurveDatabase = data.curves;
      renderSnPane();
      host.setStatus(`Saved S-N curve preset "${sn.name}" to your account library.`);
    });
    presetRow.append(presetSel, loadPresetBtn, savePresetBtn);
    presetCard.append(presetRow);

    const eff = computeEffectiveSnValues(sn);
    const effLine = el('div', 'm11-meta-line', `Effective Δσ₁ = ${eff.effectiveDs1.toPrecision(4)} · Δσ₂ = ${eff.effectiveDs2.toPrecision(4)} (Ps=${sn.ps}%, shift=${eff.shiftFactor.toFixed(3)}×)`);
    effLine.id = 'm12-sn-effective';
    presetCard.append(effLine);
    paneSn.append(presetCard);

    // Numeric S-N parameters
    const paramCard = el('div', 'm11-card');
    const numInput = (id: string, val: number, onSet: (v: number) => void) => {
      const inp = el('input'); inp.id = id; inp.type = 'number'; inp.step = 'any'; inp.value = String(val);
      inp.onchange = () => {
        const n = Number(inp.value);
        if (Number.isFinite(n)) { onSet(n); markDirty(); renderSnPane(); }
      };
      return inp;
    };
    const nameInp = el('input'); nameInp.id = 'm12-sn-name'; nameInp.value = sn.name;
    nameInp.onchange = () => { sn.name = nameInp.value.trim() || 'Default'; markDirty(); };

    const r1 = el('div', 'numeric-pair'); r1.append(mkField('Δσ₁ (MPa)', numInput('m12-sn-ds1', sn.ds1, v => { sn.ds1 = v; })), mkField('Safety factor γ_f', numInput('m12-sn-gf', sn.gf, v => { sn.gf = v; })));
    const r2 = el('div', 'numeric-pair'); r2.append(mkField('N₁ (cycles)', numInput('m12-sn-n1', sn.n1, v => { sn.n1 = v; })), mkField('N₂ (knee)', numInput('m12-sn-n2', sn.n2, v => { sn.n2 = v; })));
    const r3 = el('div', 'numeric-pair'); r3.append(mkField('Slope m₁', numInput('m12-sn-m1', sn.m1, v => { sn.m1 = v; })), mkField('Slope m₂', numInput('m12-sn-m2', sn.m2, v => { sn.m2 = v; })));
    const r4 = el('div', 'numeric-pair'); r4.append(mkField('Allowable D', numInput('m12-sn-dal', sn.allowableDamage, v => { sn.allowableDamage = v; sn.dal = v; })), mkField('Survival Ps (%)', numInput('m12-sn-ps', sn.ps, v => { sn.ps = v; })));

    const stressSel = el('select'); stressSel.id = 'm12-sn-stress';
    for (const s of ov.vocabularies.stressModes) stressSel.append(new Option(s, s));
    stressSel.value = sn.fatigueStress;
    stressSel.onchange = () => { sn.fatigueStress = stressSel.value; markDirty(); renderSnPane(); };

    const counterSel = el('select'); counterSel.id = 'm12-sn-counter';
    for (const c of ov.vocabularies.cycleCounters) counterSel.append(new Option(c, c));
    counterSel.value = sn.cycleCounter;
    counterSel.onchange = () => { sn.cycleCounter = counterSel.value; markDirty(); };

    const meanSel = el('select'); meanSel.id = 'm12-sn-mean';
    for (const m of ov.vocabularies.meanStressModes) meanSel.append(new Option(m, m));
    meanSel.value = sn.meanMode;
    meanSel.onchange = () => { sn.meanMode = meanSel.value; markDirty(); };

    const r5 = el('div', 'numeric-pair'); r5.append(mkField('Fatigue stress', stressSel), mkField('Cycle counter', counterSel));
    paramCard.append(mkField('Curve name', nameInp), r1, r2, r3, r4, r5, mkField('Mean stress model', meanSel));

    if (sn.fatigueStress === 'Critical plane') {
      const critSel = el('select'); critSel.id = 'm12-sn-crit';
      for (const mc of ov.vocabularies.multiaxialCriteria) critSel.append(new Option(mc, mc));
      critSel.value = sn.multiaxialCriterion;
      critSel.onchange = () => { sn.multiaxialCriterion = critSel.value; markDirty(); };
      const planesInp = numInput('m12-sn-planes', sn.normalSearchPlanes, v => { sn.normalSearchPlanes = Math.max(4, Math.round(v)); });
      const r6 = el('div', 'numeric-pair'); r6.append(mkField('Multiaxial criterion', critSel), mkField('Search planes', planesInp));
      paramCard.append(r6);
    }
    paneSn.append(paramCard);
  }

  // =========================================================================
  // TAB 4: RUN & EXPORT (BACKENDS, CUDA FALLBACK, PROGRESS/CANCEL, 3D CONTOURS)
  // =========================================================================
  function renderRunPane(): void {
    paneRun.replaceChildren();
    if (!overview || !draft) return;
    const ov = overview;
    const d = draft;

    // Backends Capability Box
    const capCard = el('div', 'm11-card');
    capCard.append(el('strong', undefined, 'Fatigue Compute Backends'));
    for (const b of ov.capabilities.backends) {
      const row = el('div', 'solver-cap-row');
      const head = el('div', 'solver-cap-head');
      const pillCls = b.status === 'available' ? 'm11-pill green' : b.status === 'fallback_cpu' ? 'm11-pill warn' : 'm11-pill err';
      const pillTxt = b.status === 'available' ? (b.qualified ? 'Qualified' : 'Unqualified') : b.status === 'fallback_cpu' ? 'CPU Fallback' : 'Unavailable';
      head.append(el('strong', undefined, b.name), el('span', pillCls, pillTxt));
      row.append(head, el('div', 'solver-cap-note', b.note));
      capCard.append(row);
    }
    paneRun.append(capCard);

    // Launch & Export Card
    const runCard = el('div', 'm11-card');
    const backendSel = el('select'); backendSel.id = 'm12-backend-select';
    for (const b of ov.vocabularies.backends) backendSel.append(new Option(b, b));
    backendSel.value = d.snCurve.calculationBackend;
    backendSel.onchange = () => { d.snCurve.calculationBackend = backendSel.value; markDirty(); };

    const jobNameInp = el('input'); jobNameInp.id = 'm12-job-name'; jobNameInp.placeholder = 'e.g. Bracket_Fatigue_Check';

    const btnRow = el('div', 'm11-actions-row');
    const runBtn = el('button', 'm09-btn primary', 'Run fatigue'); runBtn.type = 'button'; runBtn.id = 'm12-run-btn';
    runBtn.disabled = !ov.hasStressResults;
    runBtn.onclick = () => void host.run(async () => {
      // Save draft first if dirty so server state stays consistent
      if (dirty) {
        const sResp = await host.api('/api/workspace/fatigue/setup', {
          method: 'PUT', headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify(d),
        });
        const sData = await sResp.json() as { setup: FatigueSetupView; overview: FatigueOverviewView };
        overview = sData.overview;
        savedSetup = cloneSetup(sData.setup);
        draft = cloneSetup(sData.setup);
        dirty = false;
        dirtyBar.hidden = true;
      }
      const resp = await host.api('/api/workspace/fatigue/jobs', {
        method: 'POST', headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          name: jobNameInp.value.trim() || null,
          backend: backendSel.value,
          setupOverride: draft,
        }),
      });
      const data = await resp.json() as { job: FatigueJobView };
      if (overview) overview.jobs = [data.job, ...overview.jobs.filter(j => j.jobId !== data.job.jobId)];
      renderRunPane();
      ensurePolling();
      host.setStatus(`Started fatigue job "${data.job.name}" (${data.job.requestedBackend}).`);
    });

    const expBtn = el('button', 'm09-btn', 'Export package (.zip)'); expBtn.type = 'button'; expBtn.id = 'm12-export-pkg-btn';
    expBtn.disabled = !ov.hasStressResults;
    expBtn.onclick = () => void host.run(async () => {
      const resp = await host.api('/api/workspace/fatigue/package', {
        method: 'POST', headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify(d),
      });
      const url = URL.createObjectURL(await resp.blob());
      const a = document.createElement('a'); a.href = url; a.download = 'prepomax-fatigue-package.zip';
      document.body.append(a); a.click(); a.remove();
      setTimeout(() => URL.revokeObjectURL(url), 60000);
      host.setStatus('Downloaded relocatable PrePoMax fatigue package (.zip).');
    });

    btnRow.append(runBtn, expBtn);
    runCard.append(mkField('Compute backend', backendSel), mkField('Job name (optional)', jobNameInp), btnRow);
    paneRun.append(runCard);

    // Jobs History Card
    const jobsCard = el('div', 'm11-card'); jobsCard.id = 'm12-jobs-card';
    jobsCard.append(el('strong', undefined, `Fatigue Jobs (${ov.jobs.length})`));
    if (ov.jobs.length === 0) {
      jobsCard.append(el('div', 'muted', 'No fatigue jobs run yet. Configure loads & S-N curve, then click Run fatigue.'));
    }
    for (const job of ov.jobs) {
      const box = el('div', 'm12-job-box');
      box.dataset.fatigueJobId = job.jobId;
      const top = el('div', 'm11-card-head');
      const stCls = job.status === 'Succeeded' ? 'm11-pill green' : job.status === 'Failed' || job.status === 'Cancelled' ? 'm11-pill err' : 'm11-pill blue';
      top.append(el('strong', undefined, job.name), el('span', stCls, job.status));
      box.append(top);

      if (job.status === 'Queued' || job.status === 'Running') {
        const barWrap = el('div', 'm12-progress-row');
        const prog = el('progress'); prog.max = 100; prog.value = job.progressPercent;
        const cancelBtn = el('button', 'm09-chip-btn danger', 'Cancel'); cancelBtn.type = 'button';
        cancelBtn.onclick = () => void host.run(async () => {
          await host.api(`/api/workspace/fatigue/jobs/${job.jobId}/cancel`, { method: 'POST' });
          await refreshJobsOnly();
        });
        barWrap.append(prog, el('span', 'muted', `${Math.round(job.progressPercent)}%`), cancelBtn);
        box.append(barWrap, el('div', 'muted', job.progressMessage));
      }

      if (job.cudaFallbackUsed) {
        box.append(el('div', 'm11-warn-line', `CUDA unavailable — executed on ${job.effectiveBackend ?? 'NumPy/CPU'} fallback.`));
      }

      if (job.status === 'Succeeded') {
        const stats = el('div', 'probe-stats');
        const addStat = (k: string, v: string) => {
          const s = el('div', 'probe-stat');
          s.append(el('span', undefined, k), el('strong', undefined, v));
          stats.append(s);
        };
        addStat('Max Damage', formatFatigueMetric(job.maxDamage, 'damage'));
        addStat('Max Utilization', formatFatigueMetric(job.maxUtilization, 'ur'));
        addStat('Min Life (cycles)', formatFatigueMetric(job.minLife, 'life'));
        addStat('Backend', job.effectiveBackend ?? job.requestedBackend);
        box.append(stats);

        const acts = el('div', 'm11-actions-row');
        const openBtn = el('button', 'm09-chip-btn primary', 'Open 3D contours'); openBtn.type = 'button';
        openBtn.dataset.openFatigueJob = job.jobId;
        openBtn.onclick = () => void host.run(async () => {
          await host.api(`/api/workspace/fatigue/jobs/${job.jobId}/open-results`, { method: 'POST' });
          await host.refreshWorkspace();
          await host.onOpenedFatigueResults(job.name);
        });
        const dlBtn = el('button', 'm09-chip-btn', 'Package (.zip)'); dlBtn.type = 'button';
        dlBtn.onclick = () => void host.run(async () => {
          const resp = await host.api(`/api/workspace/fatigue/jobs/${job.jobId}/package`);
          const url = URL.createObjectURL(await resp.blob());
          const a = document.createElement('a'); a.href = url; a.download = `fatigue-${job.jobId.slice(0, 8)}.zip`;
          document.body.append(a); a.click(); a.remove();
          setTimeout(() => URL.revokeObjectURL(url), 60000);
        });
        acts.append(openBtn, dlBtn);
        box.append(acts);
      }

      if (job.error) box.append(el('div', 'm09-err', job.error));
      if (job.logTail) {
        const det = el('details', 'm11-json-details');
        det.append(el('summary', undefined, 'Execution log'), el('pre', 'm11-code', job.logTail));
        box.append(det);
      }
      jobsCard.append(box);
    }
    paneRun.append(jobsCard);
  }

  function ensurePolling(): void {
    const hasActive = overview?.jobs.some(j => j.status === 'Queued' || j.status === 'Running') ?? false;
    if (!hasActive) {
      if (pollTimer !== null) { window.clearInterval(pollTimer); pollTimer = null; }
      return;
    }
    if (pollTimer !== null) return;
    pollTimer = window.setInterval(() => { void refreshJobsOnly(); }, 600);
  }

  async function refreshJobsOnly(): Promise<void> {
    if (!overview || !host.hasActiveProject()) return;
    try {
      const resp = await host.api('/api/workspace/fatigue/jobs');
      const data = await resp.json() as { capabilities: FatigueCapabilitiesView; jobs: FatigueJobView[] };
      overview.capabilities = data.capabilities;
      overview.jobs = data.jobs;
      renderRunPane();
      ensurePolling();
    } catch {
      if (pollTimer !== null) { window.clearInterval(pollTimer); pollTimer = null; }
    }
  }

  async function refresh(): Promise<void> {
    if (!host.hasActiveProject()) {
      overview = null;
      savedSetup = null;
      draft = null;
      dirty = false;
      dirtyBar.hidden = true;
      renderAll();
      return;
    }
    try {
      const resp = await host.api('/api/workspace/fatigue');
      const data = await resp.json() as FatigueOverviewView;
      overview = data;
      savedSetup = cloneSetup(data.setup);
      if (!dirty || !draft) {
        draft = cloneSetup(data.setup);
        dirty = false;
        dirtyBar.hidden = true;
      }
      renderAll();
      ensurePolling();
    } catch {
      // Unauthenticated or project not open yet
    }
  }

  function dispose(): void {
    if (pollTimer !== null) { window.clearInterval(pollTimer); pollTimer = null; }
  }

  return {
    refresh,
    dispose,
    getDiagnostics: () => {
      const latest = overview?.jobs[0] ?? null;
      return {
        activeSubTab,
        hasStressResults: Boolean(overview?.hasStressResults),
        dirty,
        snPresetCount: overview?.snCurveDatabase.length ?? 0,
        jobCount: overview?.jobs.length ?? 0,
        lastJobStatus: latest?.status ?? null,
        lastJobMaxDamage: latest?.maxDamage ?? null,
        lastJobEffectiveBackend: latest?.effectiveBackend ?? null,
        lastJobCudaFallback: Boolean(latest?.cudaFallbackUsed),
      };
    },
  };
}
