import { formatMetric } from './resultsHistory';

export interface InpStepSummaryView {
  index: number;
  kind: string;
  nlgeom: boolean;
  solver: string | null;
}

export interface InpOptimizationSummaryView {
  sourceFileName: string;
  byteLength: number;
  sha256: string;
  stepCount: number;
  steps: InpStepSummaryView[];
  isSupportedSingleStep: boolean;
  unsupportedReason: string | null;
  hasNlgeom: boolean;
  hasContact: boolean;
  hasFriction: boolean;
  hasPlasticity: boolean;
  hasBeams: boolean;
  hasTies: boolean;
  nodeCount: number;
  solidElementCount: number;
  beamElementCount: number;
  otherElementCount: number;
  nodeSetNames: string[];
  elementSetNames: string[];
  surfaceNames: string[];
  protectedBeamNodeIds: number[];
  protectedContactNodeIds: number[];
  protectedTieNodeIds: number[];
  protectedBoundaryNodeIds: number[];
  allProtectedNodeIds: number[];
}

export interface OptimizationCriterionSpec {
  kind:
    | 'von_mises_ip'
    | 'von_mises_nodal'
    | 'displacement_mag'
    | 'displacement_x'
    | 'displacement_y'
    | 'displacement_z'
    | 'strain_energy'
    | 'stiffness_gain_pct'
    | 'volume_delta';
  targetValue: number;
  scopeKind: 'morph_surface' | 'elset' | 'nset' | 'all';
  scopeName: string | null;
}

export interface VertexMorphPayload {
  surfaceName: string | null;
  faceIds: number[] | null;
  transitionWidth: number;
  bufferLayers: number;
  smoothNormals: boolean;
  protectBoundaries: boolean;
  minThickness?: number;
  maxThickness: number;
  minScaledJacobian: number;
}

export interface MorphRegionPayload {
  label: string;
  surfaceName: string | null;
  faceIds: number[] | null;
  minThickness: number;
  maxThickness: number;
  linkGroup?: string | null;
}

export interface MultiSurfaceMorphPayload {
  regions: MorphRegionPayload[];
  coupled: boolean;
  transitionWidth: number;
  bufferLayers: number;
  smoothNormals: boolean;
  protectBoundaries: boolean;
  minScaledJacobian: number;
}

export interface OptimizationPreviewNodeDelta {
  nodeId: number;
  x: number;
  y: number;
  z: number;
  dx: number;
  dy: number;
  dz: number;
}

export interface OptimizationPreviewModeSummary {
  label: string;
  morphFaceCount: number;
  activeSurfaceNodeCount: number;
  pinnedBoundaryNodeCount: number;
  surfaceArea: number;
  volumeRatePerUnitThickness: number;
  safeMinThickness: number;
  safeMaxThickness: number;
  requestedMinThickness: number;
  requestedMaxThickness: number;
  surfaceDeltas: OptimizationPreviewNodeDelta[];
}

export interface OptimizationPreviewView {
  morphFaceCount: number;
  morphFaceIds: number[];
  morphFaceNodes: number[][];
  activeSurfaceNodeCount: number;
  activeSurfaceNodeIds: number[];
  pinnedBoundaryNodeCount: number;
  pinnedBoundaryNodeIds: number[];
  protectedNodeCount: number;
  protectedNodeIds: number[];
  totalMorphedNodeCount: number;
  surfaceArea: number;
  baselineTouchedVolume: number;
  volumeRatePerUnitThickness: number;
  baselineMinScaledJacobian: number;
  safeMaxThickness: number;
  requestedMaxThickness: number;
  previewDeltaT: number;
  estimatedAddedVolumeAtPreview: number;
  previewSurfaceDeltas: OptimizationPreviewNodeDelta[];
  safeMinThickness?: number;
  requestedMinThickness?: number;
  coupled?: boolean;
  modes?: OptimizationPreviewModeSummary[];
}

export function buildMorphDeltaMap(
  deltas: readonly OptimizationPreviewNodeDelta[] | undefined,
): Map<number, readonly [number, number, number]> {
  const map = new Map<number, readonly [number, number, number]>();
  if (!deltas) return map;
  for (const d of deltas) {
    if (Number.isFinite(d.dx) && Number.isFinite(d.dy) && Number.isFinite(d.dz)) {
      map.set(d.nodeId, [d.dx, d.dy, d.dz]);
    }
  }
  return map;
}

export function formatDeltaTVec(
  vec: readonly number[] | null | undefined,
  fallbackScalar = 0,
): string {
  if (!vec || vec.length <= 1) {
    return formatMetric(vec?.[0] ?? fallbackScalar);
  }
  return `[${vec.map(v => formatMetric(v)).join(', ')}]`;
}

export interface MorphEvalMetricsView {
  ok: boolean;
  deltaT: number;
  deltaTVec?: number[] | null;
  maxVmIp: number;
  maxVmIpElem: number;
  maxVmNodal: number;
  maxVmNodalNode: number;
  maxUMag: number;
  maxUNode: number;
  maxUx: number;
  maxUy: number;
  maxUz: number;
  strainEnergy: number;
  morphVolume: number;
  volumeDelta: number;
  minXsj: number;
  wallSeconds: number;
  newtonIters: number;
  increments: number;
  solves: number;
  factorizations: number;
  symReuses: number;
  fgmresHits: number;
  fgmresIters: number;
  frdFileName: string | null;
  errorCode: string | null;
  errorMessage: string | null;
}

export interface OptimizationVerificationView {
  deltaT: number;
  deltaTVec?: number[] | null;
  solver: string;
  continuationMaxVmIp: number;
  freshMaxVmIp: number;
  vmIpDiffPct: number;
  continuationMaxVmNodal: number;
  freshMaxVmNodal: number;
  vmNodalDiffPct: number;
  continuationMaxUMag: number;
  freshMaxUMag: number;
  uMagDiffPct: number;
  continuationStrainEnergy: number;
  freshStrainEnergy: number;
  strainEnergyDiffPct: number;
  continuationWallSeconds: number;
  freshWallSeconds: number;
  continuationIncrements: number;
  freshIncrements: number;
  continuationFactorizations: number;
  freshFactorizations: number;
}

export interface OptimizationJobView {
  jobId: string;
  name: string;
  sourceFileName: string;
  inputSha256: string;
  solver: 'pardiso' | 'pastix';
  reuseFactor: boolean;
  symmetricFriction: boolean;
  hasNlgeom: boolean;
  hasContact: boolean;
  hasFriction: boolean;
  hasBeams: boolean;
  threads: number;
  timeoutSeconds: number;
  requestedMaxThickness: number;
  safeMaxThickness: number;
  requestedMinThickness?: number;
  safeMinThickness?: number;
  coupled?: boolean;
  modeLabels?: string[] | null;
  optimalDeltaTVec?: number[] | null;
  safeMinThicknesses?: number[] | null;
  safeMaxThicknesses?: number[] | null;
  surfaceArea: number;
  morphFaceCount: number;
  morphedNodeCount: number;
  criteria: OptimizationCriterionSpec[];
  status: string;
  createdUtc: string;
  startedUtc: string | null;
  finishedUtc: string | null;
  elapsedSeconds: number;
  feasible: boolean;
  alreadySatisfiedAtBaseline: boolean;
  optimalDeltaT: number;
  bestIterationIndex: number;
  statusReason: string | null;
  history: MorphEvalMetricsView[];
  verificationStatus: string | null;
  verificationError: string | null;
  verification: OptimizationVerificationView | null;
  openedRevision: number | null;
  openedIteration: number | null;
  error: string | null;
  logTail: string;
}

export interface OptimizationInspectView {
  hasInp: boolean;
  sourceFileName: string | null;
  summary: InpOptimizationSummaryView | null;
  optimSolverAvailable: boolean;
  optimSolverError: string | null;
  supportedSolvers: string[];
  maxThreads: number;
  defaultTimeoutSeconds: number;
  maxTimeoutSeconds: number;
  jobs: OptimizationJobView[];
}

export interface OptimizeValidationResult {
  ok: boolean;
  error?: string;
}

export interface VerificationDeltaRow {
  label: string;
  continuation: string;
  fresh: string;
  delta: string;
}

const CHART_COLORS = ['#2455d4', '#d9483b', '#1f8a68', '#6e4ad6', '#d97706'];

export function criterionLabel(kind: OptimizationCriterionSpec['kind']): string {
  switch (kind) {
    case 'von_mises_ip': return 'σ_vM (IP)';
    case 'von_mises_nodal': return 'σ_vM (Nodal)';
    case 'displacement_mag': return '|u| max';
    case 'displacement_x': return '|Ux| max';
    case 'displacement_y': return '|Uy| max';
    case 'displacement_z': return '|Uz| max';
    case 'strain_energy': return 'Strain energy';
    case 'stiffness_gain_pct': return 'Stiffness gain';
    case 'volume_delta': return 'ΔV cap';
  }
}

export function criterionRatio(
  criterion: OptimizationCriterionSpec,
  baseline: MorphEvalMetricsView,
  point: MorphEvalMetricsView,
): number {
  let value = 0;
  let target = criterion.targetValue;
  switch (criterion.kind) {
    case 'von_mises_ip': value = point.maxVmIp; break;
    case 'von_mises_nodal': value = point.maxVmNodal; break;
    case 'displacement_mag': value = point.maxUMag; break;
    case 'displacement_x': value = point.maxUx; break;
    case 'displacement_y': value = point.maxUy; break;
    case 'displacement_z': value = point.maxUz; break;
    case 'strain_energy': value = point.strainEnergy; break;
    case 'stiffness_gain_pct':
      value = point.strainEnergy;
      target = baseline.strainEnergy / (1 + Math.max(0, criterion.targetValue) / 100);
      break;
    case 'volume_delta': value = point.volumeDelta; break;
  }
  const denom = Math.max(Math.abs(target), 1e-12);
  return value / denom;
}

export function validateOptimizationRequest(
  morph: VertexMorphPayload,
  criteria: OptimizationCriterionSpec[],
  solver: string,
): OptimizeValidationResult {
  return validateMultiMorphOptimizationRequest(
    {
      regions: [
        {
          label: morph.surfaceName?.trim() || 'Surface 1',
          surfaceName: morph.surfaceName,
          faceIds: morph.faceIds,
          minThickness: morph.minThickness ?? 0,
          maxThickness: morph.maxThickness,
        },
      ],
      coupled: false,
      transitionWidth: morph.transitionWidth,
      bufferLayers: morph.bufferLayers,
      smoothNormals: morph.smoothNormals,
      protectBoundaries: morph.protectBoundaries,
      minScaledJacobian: morph.minScaledJacobian,
    },
    criteria,
    solver,
  );
}

export function validateMultiMorphOptimizationRequest(
  multi: MultiSurfaceMorphPayload,
  criteria: OptimizationCriterionSpec[],
  solver: string,
): OptimizeValidationResult {
  if (!multi.regions || multi.regions.length === 0) {
    return { ok: false, error: 'Add at least one morph surface first.' };
  }
  if (multi.regions.length > 16) {
    return { ok: false, error: 'At most 16 morph surfaces are supported.' };
  }
  for (let i = 0; i < multi.regions.length; i += 1) {
    const r = multi.regions[i]!;
    const name = r.label?.trim() || `Surface ${i + 1}`;
    const hasSurface = !!r.surfaceName && r.surfaceName.trim().length > 0;
    const hasFaces = !!r.faceIds && r.faceIds.length > 0;
    if (!hasSurface && !hasFaces) {
      return { ok: false, error: `${name}: select an existing *SURFACE or pick faces on the 3D mesh first.` };
    }
    if (!Number.isFinite(r.minThickness) || r.minThickness > 0) {
      return { ok: false, error: `${name}: minimum thickness change Δt_min must be ≤ 0 (negative for thinning).` };
    }
    if (!Number.isFinite(r.maxThickness) || r.maxThickness < 0) {
      return { ok: false, error: `${name}: maximum thickness change Δt_max must be ≥ 0.` };
    }
    if (r.maxThickness - r.minThickness <= 1e-12) {
      return { ok: false, error: `${name}: thickness range [Δt_min, Δt_max] must be non-zero.` };
    }
  }
  if (!Number.isFinite(multi.transitionWidth) || multi.transitionWidth < 0) {
    return { ok: false, error: 'Transition width r must be zero or positive.' };
  }
  if (!Number.isInteger(multi.bufferLayers) || multi.bufferLayers < 1 || multi.bufferLayers > 20) {
    return { ok: false, error: 'Buffer layers k must be an integer between 1 and 20.' };
  }
  if (solver !== 'pardiso' && solver !== 'pastix') {
    return { ok: false, error: 'Choose either PARDISO or PaStiX solver.' };
  }
  if (criteria.length === 0) {
    return { ok: false, error: 'Enable at least one optimization criterion.' };
  }

  let stressScope: string | null = null;
  let dispScope: string | null = null;
  let enerScope: string | null = null;

  for (const c of criteria) {
    if (!Number.isFinite(c.targetValue) || c.targetValue <= 0) {
      return { ok: false, error: `${criterionLabel(c.kind)} target value must be positive.` };
    }
    if ((c.scopeKind === 'elset' || c.scopeKind === 'nset') && (!c.scopeName || !c.scopeName.trim())) {
      return { ok: false, error: `Choose a set name for ${criterionLabel(c.kind)} scope.` };
    }
    const scopeKey = `${c.scopeKind}:${(c.scopeName ?? '').toLowerCase()}`;
    if (c.kind === 'von_mises_ip' || c.kind === 'von_mises_nodal') {
      if (stressScope !== null && stressScope !== scopeKey) {
        return { ok: false, error: 'All active von Mises stress criteria must share the same scope.' };
      }
      stressScope = scopeKey;
    } else if (
      c.kind === 'displacement_mag' ||
      c.kind === 'displacement_x' ||
      c.kind === 'displacement_y' ||
      c.kind === 'displacement_z'
    ) {
      if (dispScope !== null && dispScope !== scopeKey) {
        return { ok: false, error: 'All active displacement criteria must share the same scope.' };
      }
      dispScope = scopeKey;
    } else if (c.kind === 'strain_energy' || c.kind === 'stiffness_gain_pct') {
      if (enerScope !== null && enerScope !== scopeKey) {
        return { ok: false, error: 'All active strain energy / stiffness criteria must share the same scope.' };
      }
      enerScope = scopeKey;
    }
  }
  return { ok: true };
}

export function formatVerificationDeltaRows(v: OptimizationVerificationView): VerificationDeltaRow[] {
  return [
    {
      label: 'σ_vM (IP)',
      continuation: formatMetric(v.continuationMaxVmIp),
      fresh: formatMetric(v.freshMaxVmIp),
      delta: `${v.vmIpDiffPct.toFixed(3)}%`,
    },
    {
      label: 'σ_vM (Nodal)',
      continuation: formatMetric(v.continuationMaxVmNodal),
      fresh: formatMetric(v.freshMaxVmNodal),
      delta: `${v.vmNodalDiffPct.toFixed(3)}%`,
    },
    {
      label: 'Max |u|',
      continuation: formatMetric(v.continuationMaxUMag),
      fresh: formatMetric(v.freshMaxUMag),
      delta: `${v.uMagDiffPct.toFixed(3)}%`,
    },
    {
      label: 'Strain energy',
      continuation: formatMetric(v.continuationStrainEnergy),
      fresh: formatMetric(v.freshStrainEnergy),
      delta: `${v.strainEnergyDiffPct.toFixed(3)}%`,
    },
    {
      label: 'Incs / Facts',
      continuation: `${v.continuationIncrements} / ${v.continuationFactorizations}`,
      fresh: `${v.freshIncrements} / ${v.freshFactorizations}`,
      delta: `${v.continuationWallSeconds.toFixed(2)}s vs ${v.freshWallSeconds.toFixed(2)}s`,
    },
  ];
}

export interface ConvergenceSvgSeries {
  label: string;
  color: string;
  points: Array<{ iter: number; deltaT: number; ratio: number }>;
}

export function buildConvergenceChartModel(
  history: MorphEvalMetricsView[],
  criteria: OptimizationCriterionSpec[],
): { series: ConvergenceSvgSeries[]; maxRatio: number; maxDeltaT: number } {
  const valid = history
    .map((entry, idx) => ({ entry, idx }))
    .filter(item => item.entry.ok);
  const baseline = valid[0]?.entry;
  if (!baseline || criteria.length === 0) {
    return { series: [], maxRatio: 1.2, maxDeltaT: 1 };
  }

  let maxRatio = 1.15;
  let maxDeltaT = 0;
  const series: ConvergenceSvgSeries[] = criteria.map((c, ci) => {
    const pts = valid.map(({ entry, idx }) => {
      const r = criterionRatio(c, baseline, entry);
      if (Number.isFinite(r) && r > maxRatio) maxRatio = r;
      const vec = entry.deltaTVec && entry.deltaTVec.length > 0 ? entry.deltaTVec : [entry.deltaT];
      for (const v of vec) {
        if (Math.abs(v) > maxDeltaT) maxDeltaT = Math.abs(v);
      }
      return { iter: idx, deltaT: entry.deltaT, ratio: r };
    });
    return {
      label: criterionLabel(c.kind),
      color: CHART_COLORS[ci % CHART_COLORS.length]!,
      points: pts,
    };
  });
  return { series, maxRatio: maxRatio * 1.08, maxDeltaT: Math.max(maxDeltaT, 1e-6) };
}

export function renderOptimizationConvergenceSvg(
  container: HTMLElement,
  history: MorphEvalMetricsView[],
  criteria: OptimizationCriterionSpec[],
): void {
  container.replaceChildren();
  const model = buildConvergenceChartModel(history, criteria);
  if (model.series.length === 0) {
    const p = document.createElement('p');
    p.className = 'muted';
    p.textContent = 'Convergence chart will appear once baseline evaluation finishes.';
    container.append(p);
    return;
  }

  const ns = 'http://www.w3.org/2000/svg';
  const width = 330;
  const height = 148;
  const padL = 38;
  const padR = 12;
  const padT = 12;
  const padB = 26;
  const plotW = width - padL - padR;
  const plotH = height - padT - padB;
  const maxIter = Math.max(1, history.length - 1);
  const sx = (iter: number) => padL + (iter / maxIter) * plotW;
  const sy = (ratio: number) => padT + plotH - (Math.min(ratio, model.maxRatio) / model.maxRatio) * plotH;

  const svg = document.createElementNS(ns, 'svg');
  svg.setAttribute('viewBox', `0 0 ${width} ${height}`);
  svg.setAttribute('class', 'opt-chart-svg');
  svg.setAttribute('role', 'img');
  svg.setAttribute('aria-label', 'Optimization criterion convergence chart');

  const add = (tag: string, attrs: Record<string, string | number>, text?: string) => {
    const el = document.createElementNS(ns, tag);
    for (const [k, v] of Object.entries(attrs)) el.setAttribute(k, String(v));
    if (text !== undefined) el.textContent = text;
    svg.append(el);
    return el;
  };

  // Plot frame + shaded feasible region (ratio <= 1.0)
  add('rect', { x: padL, y: padT, width: plotW, height: plotH, fill: '#fafcff', stroke: '#dbe3ee', 'stroke-width': 1 });
  const yTarget = sy(1.0);
  add('rect', { x: padL, y: yTarget, width: plotW, height: Math.max(0, padT + plotH - yTarget), fill: '#eaf8f2' });
  add('line', {
    x1: padL, y1: yTarget, x2: padL + plotW, y2: yTarget,
    stroke: '#1f8a68', 'stroke-width': 1.2, 'stroke-dasharray': '4 3',
  });

  // Y labels
  add('text', { x: padL - 4, y: padT + 8, 'text-anchor': 'end', fill: '#5b6f86', 'font-size': 8.5 }, `${(model.maxRatio * 100).toFixed(0)}%`);
  add('text', { x: padL - 4, y: yTarget + 3, 'text-anchor': 'end', fill: '#156e52', 'font-size': 8.5, 'font-weight': 700 }, '100%');
  add('text', { x: padL - 4, y: padT + plotH, 'text-anchor': 'end', fill: '#5b6f86', 'font-size': 8.5 }, '0%');
  add('text', { x: padL, y: height - 7, 'text-anchor': 'start', fill: '#5b6f86', 'font-size': 8.5 }, 'Iter 0');
  add('text', { x: padL + plotW / 2, y: height - 7, 'text-anchor': 'middle', fill: '#7a8ca2', 'font-size': 8.5 }, 'Value / target (≤100% feasible)');
  add('text', { x: padL + plotW, y: height - 7, 'text-anchor': 'end', fill: '#5b6f86', 'font-size': 8.5 }, `Iter ${maxIter}`);

  for (const s of model.series) {
    if (s.points.length > 1) {
      add('polyline', {
        points: s.points.map(p => `${sx(p.iter).toFixed(1)},${sy(p.ratio).toFixed(1)}`).join(' '),
        fill: 'none', stroke: s.color, 'stroke-width': 1.8, 'stroke-linejoin': 'round', 'stroke-linecap': 'round',
      });
    }
    for (const p of s.points) {
      add('circle', { cx: sx(p.iter).toFixed(1), cy: sy(p.ratio).toFixed(1), r: 2.6, fill: s.color });
    }
  }
  container.append(svg);

  const legend = document.createElement('div');
  legend.className = 'history-legend';
  for (const s of model.series) {
    const chip = document.createElement('span');
    chip.className = 'history-legend-item';
    const dot = document.createElement('i');
    dot.style.background = s.color;
    const text = document.createElement('span');
    text.textContent = s.label;
    chip.append(dot, text);
    legend.append(chip);
  }
  container.append(legend);
}

export interface OptimizeControllerCallbacks {
  api: (path: string, init?: RequestInit) => Promise<Response>;
  json: (path: string, value: object) => Promise<unknown>;
  setMutationHeaders: (headers: Headers) => void;
  onUploadedInp: (revision: number) => Promise<void>;
  onHighlightSurface: (faceNodes: number[][]) => void;
  onHighlightNodes: (nodeIds: number[]) => void;
  onClearHighlight: () => void;
  onApplyMorphPreview: (deltasByNodeId: ReadonlyMap<number, readonly [number, number, number]>, deltaT: number) => void;
  onApplyMultiMorphPreview?: (
    modes: ReadonlyArray<{ deltasByNodeId: ReadonlyMap<number, readonly [number, number, number]>; deltaT: number }>,
  ) => void;
  onClearMorphPreview: () => void;
  onSetPickingActive: (active: boolean, mode: 'face' | 'face-angle', angle: number) => void;
  onOpenedIterationFrd: (
    revision: number,
    iteration: number,
    jobName: string,
    deltaT: number,
    deltaTVec?: number[],
  ) => Promise<void>;
  onPromotedToModel?: (revision: number, jobName: string, iteration: number) => Promise<void>;
  onStatus: (message: string) => void;
  onError: (message: string) => void;
}

export interface OptimizeWorkspaceController {
  refresh: () => Promise<void>;
  onPickedFaces: (ids: number[], nodesById: Map<number, readonly number[]>, op: 'replace' | 'add' | 'subtract' | 'intersect' | 'invert') => void;
  isPicking: () => boolean;
  stopPicking: () => void;
  clearPreviewDeformation: () => void;
  dispose: () => void;
}

interface CriterionDraft {
  enabled: boolean;
  kind: OptimizationCriterionSpec['kind'];
  target: string;
  scopeKind: OptimizationCriterionSpec['scopeKind'];
  scopeName: string;
}

interface RegionDraft {
  id: number;
  label: string;
  source: 'named' | 'pick';
  surfaceName: string;
  pickedFaceIds: number[];
  pickedFaceHistory: number[][];
  minThickness: string;
  maxThickness: string;
}

interface PreviewModeEntry {
  label: string;
  deltasMap: Map<number, readonly [number, number, number]>;
  sliderMin: number;
  sliderMax: number;
  safeMin: number;
  safeMax: number;
  reqMin: number;
  reqMax: number;
  volRate: number;
}

export function createOptimizeWorkspaceController(
  root: HTMLElement,
  cb: OptimizeControllerCallbacks,
): OptimizeWorkspaceController {
  let inspect: OptimizationInspectView | null = null;
  let preview: OptimizationPreviewView | null = null;
  let previewModes: PreviewModeEntry[] = [];
  let livePreviewDeltaTVec: number[] = [];
  let selectedJobId: string | null = null;
  let pollTimer: number | null = null;
  let highlightMode: 'surface' | 'pinned' | 'protected' | 'none' = 'none';

  // Morph form state (supports 1..16 surfaces, independent or coupled, two-way [min <= 0, max >= 0])
  let nextRegionId = 2;
  let regions: RegionDraft[] = [
    {
      id: 1,
      label: 'Surface 1',
      source: 'named',
      surfaceName: '',
      pickedFaceIds: [],
      pickedFaceHistory: [],
      minThickness: '0',
      maxThickness: '2.0',
    },
  ];
  let activePickRegionId = 1;
  let coupled = false;
  const pickedFaceNodes = new Map<number, readonly number[]>();
  let pickingActive = false;
  let pickMode: 'face' | 'face-angle' = 'face-angle';
  let pickAngle = 30;
  let transitionWidth = '0';
  let bufferLayers = '4';
  let smoothNormals = true;
  let protectBoundaries = true;

  // Solver state
  let solver: 'pardiso' | 'pastix' = 'pardiso';
  let reuseFactor = true;
  let symmetricFriction = true;
  let threads = '2';
  let maxEvaluations = '10';
  let timeoutSeconds = '300';

  // Criteria drafts (all 4 criteria supported, user toggles & sets scope)
  const criteriaDrafts: CriterionDraft[] = [
    { enabled: true, kind: 'von_mises_ip', target: '100', scopeKind: 'morph_surface', scopeName: '' },
    { enabled: false, kind: 'von_mises_nodal', target: '100', scopeKind: 'morph_surface', scopeName: '' },
    { enabled: false, kind: 'displacement_mag', target: '1.0', scopeKind: 'all', scopeName: '' },
    { enabled: false, kind: 'stiffness_gain_pct', target: '15', scopeKind: 'all', scopeName: '' },
    { enabled: false, kind: 'volume_delta', target: '1000', scopeKind: 'morph_surface', scopeName: '' },
  ];

  function getActivePickRegion(): RegionDraft {
    return regions.find(r => r.id === activePickRegionId) ?? regions[0]!;
  }

  function stopPolling(): void {
    if (pollTimer !== null) {
      window.clearTimeout(pollTimer);
      pollTimer = null;
    }
  }

  function schedulePollIfNeeded(): void {
    stopPolling();
    const job = currentJob();
    if (!job) return;
    const needsPoll = job.status === 'Queued' || job.status === 'Running' || job.verificationStatus === 'Running';
    if (!needsPoll) return;
    pollTimer = window.setTimeout(() => {
      void pollJob(job.jobId);
    }, 900);
  }

  async function pollJob(jobId: string): Promise<void> {
    try {
      const res = await (await cb.api(`/api/workspace/optimize/jobs/${encodeURIComponent(jobId)}`)).json() as { job: OptimizationJobView };
      if (inspect) {
        const idx = inspect.jobs.findIndex(j => j.jobId === jobId);
        if (idx >= 0) inspect.jobs[idx] = res.job;
        else inspect.jobs.unshift(res.job);
      }
      render();
      schedulePollIfNeeded();
    } catch {
      stopPolling();
    }
  }

  function currentJob(): OptimizationJobView | null {
    if (!inspect || inspect.jobs.length === 0) return null;
    if (selectedJobId) {
      const match = inspect.jobs.find(j => j.jobId === selectedJobId);
      if (match) return match;
    }
    return inspect.jobs[0] ?? null;
  }

  function buildMultiMorphPayload(): MultiSurfaceMorphPayload {
    const sharedMin = Number(regions[0]?.minThickness ?? 0);
    const sharedMax = Number(regions[0]?.maxThickness ?? 0);
    const isCoupled = coupled && regions.length >= 2;
    return {
      regions: regions.map((r, idx) => ({
        label: r.label.trim() || (r.source === 'named' && r.surfaceName ? r.surfaceName : `Surface ${idx + 1}`),
        surfaceName: r.source === 'named' ? (r.surfaceName || null) : null,
        faceIds: r.source === 'pick' ? r.pickedFaceIds.slice() : null,
        minThickness: isCoupled ? sharedMin : Number(r.minThickness),
        maxThickness: isCoupled ? sharedMax : Number(r.maxThickness),
      })),
      coupled: isCoupled,
      transitionWidth: Number(transitionWidth),
      bufferLayers: Number(bufferLayers),
      smoothNormals,
      protectBoundaries,
      minScaledJacobian: 0.1,
    };
  }

  function buildCriteriaPayload(): OptimizationCriterionSpec[] {
    return criteriaDrafts
      .filter(d => d.enabled)
      .map(d => ({
        kind: d.kind,
        targetValue: Number(d.target),
        scopeKind: d.kind === 'volume_delta' ? 'morph_surface' : d.scopeKind,
        scopeName: (d.scopeKind === 'elset' || d.scopeKind === 'nset') ? (d.scopeName || null) : null,
      }));
  }

  function applyPreviewHighlight(mode: 'surface' | 'pinned' | 'protected' | 'none'): void {
    highlightMode = mode;
    if (!preview || mode === 'none') {
      cb.onClearHighlight();
      return;
    }
    if (mode === 'surface') cb.onHighlightSurface(preview.morphFaceNodes);
    else if (mode === 'pinned') cb.onHighlightNodes(preview.pinnedBoundaryNodeIds);
    else if (mode === 'protected') cb.onHighlightNodes(preview.protectedNodeIds);
  }

  function applyPickedFaceHighlight(region?: RegionDraft): void {
    const target = region ?? getActivePickRegion();
    const polys: number[][] = [];
    for (const id of target.pickedFaceIds) {
      const nodes = pickedFaceNodes.get(id);
      if (nodes) polys.push([...nodes]);
    }
    cb.onHighlightSurface(polys);
  }

  function clearLiveMorphPreview(): void {
    livePreviewDeltaTVec = previewModes.map(() => 0);
    cb.onClearMorphPreview();
  }

  function applyLiveMorphPreview(): void {
    const anyActive = previewModes.some(
      (m, idx) => Math.abs(livePreviewDeltaTVec[idx] ?? 0) > 1e-12 && m.deltasMap.size > 0,
    );
    if (!anyActive) {
      cb.onClearMorphPreview();
      return;
    }
    if (cb.onApplyMultiMorphPreview) {
      cb.onApplyMultiMorphPreview(
        previewModes.map((m, idx) => ({
          deltasByNodeId: m.deltasMap,
          deltaT: livePreviewDeltaTVec[idx] ?? 0,
        })),
      );
    } else if (previewModes[0]) {
      cb.onApplyMorphPreview(previewModes[0].deltasMap, livePreviewDeltaTVec[0] ?? 0);
    }
  }

  function setPicking(active: boolean, regionId?: number): void {
    if (regionId !== undefined) activePickRegionId = regionId;
    pickingActive = active;
    if (active) clearLiveMorphPreview();
    cb.onSetPickingActive(active, pickMode, pickAngle);
    if (active) applyPickedFaceHighlight(getActivePickRegion());
  }

  async function uploadInpFile(file: File): Promise<void> {
    try {
      cb.onStatus(`Uploading ${file.name} for optimization…`);
      const headers = new Headers();
      cb.setMutationHeaders(headers);
      headers.set('X-File-Name', encodeURIComponent(file.name));
      const resp = await fetch('/api/workspace/optimize/upload-inp', {
        method: 'POST',
        headers,
        body: file,
        credentials: 'same-origin',
      });
      if (!resp.ok) {
        const err = await resp.json().catch(() => null) as { message?: string } | null;
        throw new Error(err?.message ?? `Upload failed (${resp.status}).`);
      }
      const data = await resp.json() as { revision: number; inspection: OptimizationInspectView; importWarnings: string[] };
      inspect = data.inspection;
      preview = null;
      previewModes = [];
      clearLiveMorphPreview();
      regions = [
        {
          id: 1,
          label: 'Surface 1',
          source: 'named',
          surfaceName: '',
          pickedFaceIds: [],
          pickedFaceHistory: [],
          minThickness: '0',
          maxThickness: '2.0',
        },
      ];
      nextRegionId = 2;
      activePickRegionId = 1;
      coupled = false;
      pickedFaceNodes.clear();
      setPicking(false);
      syncDefaultsFromInspect();
      await cb.onUploadedInp(data.revision);
      render();
      cb.onStatus(`Loaded ${file.name} (${data.inspection.summary?.solidElementCount.toLocaleString() ?? 0} solid elements).`);
    } catch (err) {
      cb.onError(err instanceof Error ? err.message : String(err));
    }
  }

  async function runPreview(): Promise<void> {
    const multiMorph = buildMultiMorphPayload();
    for (let i = 0; i < multiMorph.regions.length; i += 1) {
      const r = multiMorph.regions[i]!;
      if (!r.surfaceName && (!r.faceIds || r.faceIds.length === 0)) {
        cb.onError(`${r.label}: select an existing *SURFACE or pick faces on the 3D mesh before previewing.`);
        return;
      }
    }
    try {
      cb.onStatus('Computing vertex-morphing field and two-way Jacobian bounds…');
      const result = await cb.json('/api/workspace/optimize/preview', { multiMorph }) as OptimizationPreviewView;
      preview = result;
      if (result.modes && result.modes.length > 0) {
        previewModes = result.modes.map(m => ({
          label: m.label,
          deltasMap: buildMorphDeltaMap(m.surfaceDeltas),
          sliderMin: Math.max(m.requestedMinThickness, m.safeMinThickness),
          sliderMax: Math.min(m.requestedMaxThickness, m.safeMaxThickness),
          safeMin: m.safeMinThickness,
          safeMax: m.safeMaxThickness,
          reqMin: m.requestedMinThickness,
          reqMax: m.requestedMaxThickness,
          volRate: m.volumeRatePerUnitThickness,
        }));
      } else {
        const sMin = result.safeMinThickness ?? 0;
        const rMin = result.requestedMinThickness ?? 0;
        previewModes = [
          {
            label: regions[0]?.label || 'Surface 1',
            deltasMap: buildMorphDeltaMap(result.previewSurfaceDeltas),
            sliderMin: Math.max(rMin, sMin),
            sliderMax: Math.min(result.requestedMaxThickness, result.safeMaxThickness),
            safeMin: sMin,
            safeMax: result.safeMaxThickness,
            reqMin: rMin,
            reqMax: result.requestedMaxThickness,
            volRate: result.volumeRatePerUnitThickness,
          },
        ];
      }
      clearLiveMorphPreview();
      setPicking(false);
      applyPreviewHighlight('surface');
      render();
      const rangeMsg = previewModes.length === 1
        ? `Δt_safe ∈ [${formatMetric(previewModes[0]!.safeMin)}, ${formatMetric(previewModes[0]!.safeMax)}]`
        : `${previewModes.length} modes ready`;
      cb.onStatus(`Morph preview ready: ${result.morphFaceCount} faces, ${rangeMsg}. Drag the 3D preview slider to inspect thickening or thinning.`);
    } catch (err) {
      cb.onError(err instanceof Error ? err.message : String(err));
    }
  }

  async function startOptimization(): Promise<void> {
    const multiMorph = buildMultiMorphPayload();
    const criteria = buildCriteriaPayload();
    const check = validateMultiMorphOptimizationRequest(multiMorph, criteria, solver);
    if (!check.ok) {
      cb.onError(check.error ?? 'Invalid optimization settings.');
      return;
    }
    try {
      setPicking(false);
      const modeDesc = multiMorph.regions.length > 1
        ? (multiMorph.coupled ? 'coupled multi-surface' : `${multiMorph.regions.length}-surface SLP`)
        : 'vertex-morphing';
      cb.onStatus(`Starting ${solver.toUpperCase()} ${modeDesc} optimization…`);
      const res = await cb.json('/api/workspace/optimize/jobs', {
        multiMorph,
        criteria,
        solver,
        reuseFactor,
        symmetricFriction,
        threads: Number(threads),
        maxEvaluations: Number(maxEvaluations),
        timeoutSeconds: Number(timeoutSeconds),
      }) as { job: OptimizationJobView };
      selectedJobId = res.job.jobId;
      if (inspect) inspect.jobs.unshift(res.job);
      render();
      schedulePollIfNeeded();
    } catch (err) {
      cb.onError(err instanceof Error ? err.message : String(err));
    }
  }

  async function cancelJob(jobId: string): Promise<void> {
    try {
      const res = await cb.json(`/api/workspace/optimize/jobs/${encodeURIComponent(jobId)}/cancel`, {}) as { job: OptimizationJobView };
      if (inspect) {
        const idx = inspect.jobs.findIndex(j => j.jobId === jobId);
        if (idx >= 0) inspect.jobs[idx] = res.job;
      }
      render();
      cb.onStatus('Optimization job cancelled.');
    } catch (err) {
      cb.onError(err instanceof Error ? err.message : String(err));
    }
  }

  async function verifyJob(jobId: string): Promise<void> {
    try {
      cb.onStatus('Starting fresh full-history verification solve…');
      const res = await cb.json(`/api/workspace/optimize/jobs/${encodeURIComponent(jobId)}/verify`, {}) as { job: OptimizationJobView };
      if (inspect) {
        const idx = inspect.jobs.findIndex(j => j.jobId === jobId);
        if (idx >= 0) inspect.jobs[idx] = res.job;
      }
      render();
      schedulePollIfNeeded();
    } catch (err) {
      cb.onError(err instanceof Error ? err.message : String(err));
    }
  }

  async function openIteration(job: OptimizationJobView, iteration: number): Promise<void> {
    try {
      cb.onStatus(`Loading iteration ${iteration} morphed 3D results…`);
      const res = await cb.json(
        `/api/workspace/optimize/jobs/${encodeURIComponent(job.jobId)}/open-iteration/${iteration}`,
        {},
      ) as { revision: number; job: OptimizationJobView; iteration: number };
      if (inspect) {
        const idx = inspect.jobs.findIndex(j => j.jobId === job.jobId);
        if (idx >= 0) inspect.jobs[idx] = res.job;
      }
      const entry = res.job.history[iteration];
      clearLiveMorphPreview();
      await cb.onOpenedIterationFrd(
        res.revision,
        iteration,
        res.job.name,
        entry?.deltaT ?? 0,
        entry?.deltaTVec ?? undefined,
      );
      render();
    } catch (err) {
      cb.onError(err instanceof Error ? err.message : String(err));
    }
  }

  async function bindActiveModel(): Promise<void> {
    try {
      cb.onStatus('Binding active 1. Model deck to optimizer…');
      const res = await cb.json('/api/workspace/optimize/bind-active', {}) as {
        revision: number;
        inspection: OptimizationInspectView;
      };
      inspect = res.inspection;
      syncDefaultsFromInspect();
      preview = null;
      previewModes = [];
      clearLiveMorphPreview();
      render();
      await cb.onUploadedInp(res.revision);
      cb.onStatus(`Active model deck bound (revision ${res.revision}).`);
    } catch (err) {
      cb.onError(err instanceof Error ? err.message : String(err));
    }
  }

  async function promoteToModel(job: OptimizationJobView): Promise<void> {
    try {
      cb.onStatus(`Promoting optimal iteration #${job.bestIterationIndex} to 1. Model…`);
      const res = await cb.json(
        `/api/workspace/optimize/jobs/${encodeURIComponent(job.jobId)}/promote-to-model`,
        { iteration: job.bestIterationIndex },
      ) as { revision: number; iteration: number; job: OptimizationJobView };
      if (inspect) {
        const idx = inspect.jobs.findIndex(j => j.jobId === job.jobId);
        if (idx >= 0) inspect.jobs[idx] = res.job;
      }
      clearLiveMorphPreview();
      render();
      if (cb.onPromotedToModel) await cb.onPromotedToModel(res.revision, res.job.name, res.iteration);
      cb.onStatus(`Applied optimal morphed mesh (iter ${res.iteration}) as Model revision ${res.revision}. All BCs, materials & steps preserved.`);
    } catch (err) {
      cb.onError(err instanceof Error ? err.message : String(err));
    }
  }

  async function exportInp(job: OptimizationJobView, iteration?: number): Promise<void> {
    try {
      const qs = iteration !== undefined ? `?iteration=${iteration}` : '';
      const resp = await cb.api(`/api/workspace/optimize/jobs/${encodeURIComponent(job.jobId)}/export-inp${qs}`);
      const blob = await resp.blob();
      const cd = resp.headers.get('Content-Disposition') ?? '';
      const match = /filename="?([^"]+)"?/i.exec(cd);
      const fileName = match?.[1] ?? `${job.name}.inp`;
      const url = URL.createObjectURL(blob);
      const a = document.createElement('a');
      a.href = url;
      a.download = fileName;
      a.click();
      URL.revokeObjectURL(url);
      cb.onStatus(`Exported patched CalculiX deck ${fileName}.`);
    } catch (err) {
      cb.onError(err instanceof Error ? err.message : String(err));
    }
  }

  function syncDefaultsFromInspect(): void {
    if (!inspect) return;
    threads = String(Math.min(Math.max(1, Number(threads) || 2), inspect.maxThreads));
    timeoutSeconds = String(Math.min(Math.max(10, Number(timeoutSeconds) || inspect.defaultTimeoutSeconds), inspect.maxTimeoutSeconds));
    const surfs = inspect.summary?.surfaceNames ?? [];
    for (let i = 0; i < regions.length; i += 1) {
      const r = regions[i]!;
      if (surfs.length > 0) {
        if (!surfs.includes(r.surfaceName)) {
          r.surfaceName = surfs[i % surfs.length] ?? surfs[0] ?? '';
          if (r.label.startsWith('Surface ') && r.surfaceName) r.label = r.surfaceName;
        }
        if (r.pickedFaceIds.length === 0) r.source = 'named';
      } else if (inspect.hasInp) {
        r.source = 'pick';
      }
    }
  }

  function makeBadge(text: string, tone: 'default' | 'ok' | 'warn' | 'err' | 'info' = 'default'): HTMLSpanElement {
    const span = document.createElement('span');
    span.className = 'opt-badge' + (tone === 'default' ? '' : ` opt-badge-${tone}`);
    span.textContent = text;
    return span;
  }

  function render(): void {
    root.replaceChildren();
    const stack = document.createElement('div');
    stack.className = 'opt-stack';

    // ── Card 1: Source INP Deck ─────────────────────────────────────────────
    const srcCard = document.createElement('div');
    srcCard.className = 'opt-card';
    const srcHead = document.createElement('div');
    srcHead.className = 'opt-card-head';
    const srcTitle = document.createElement('h3');
    srcTitle.className = 'opt-card-title';
    srcTitle.textContent = '1. Source CalculiX .inp';
    srcHead.append(srcTitle);
    if (inspect) {
      srcHead.append(makeBadge(inspect.optimSolverAvailable ? 'Solver ready' : 'Solver missing', inspect.optimSolverAvailable ? 'ok' : 'err'));
    }
    srcCard.append(srcHead);

    const uploadLabel = document.createElement('label');
    uploadLabel.className = 'upload-result';
    const uploadTitle = document.createElement('span');
    uploadTitle.className = 'upload-result-title';
    uploadTitle.textContent = inspect?.hasInp ? `Replace .inp (${inspect.sourceFileName})` : 'Upload CalculiX .inp deck';
    const uploadInput = document.createElement('input');
    uploadInput.type = 'file';
    uploadInput.accept = '.inp';
    uploadInput.id = 'optimize-inp-upload';
    uploadInput.onchange = () => {
      const f = uploadInput.files?.[0];
      if (f) void uploadInpFile(f);
      uploadInput.value = '';
    };
    uploadLabel.append(uploadTitle, uploadInput);
    srcCard.append(uploadLabel);

    const bindActiveBtn = document.createElement('button');
    bindActiveBtn.type = 'button';
    bindActiveBtn.id = 'optimize-bind-active-btn';
    bindActiveBtn.textContent = 'Use active 1. Model as optimization deck';
    bindActiveBtn.onclick = () => void bindActiveModel();
    srcCard.append(bindActiveBtn);

    if (inspect && !inspect.optimSolverAvailable && inspect.optimSolverError) {
      const errBox = document.createElement('div');
      errBox.className = 'opt-notice opt-notice-err';
      errBox.textContent = inspect.optimSolverError;
      srcCard.append(errBox);
    }

    const summary = inspect?.summary ?? null;
    if (summary) {
      const badges = document.createElement('div');
      badges.className = 'opt-badges';
      badges.append(
        makeBadge(`${summary.nodeCount.toLocaleString()} nodes`, 'info'),
        makeBadge(`${summary.solidElementCount.toLocaleString()} 3D solids`, 'info'),
      );
      if (summary.isSupportedSingleStep) badges.append(makeBadge('Single-step *STATIC', 'ok'));
      else badges.append(makeBadge('Unsupported deck', 'err'));
      if (summary.hasNlgeom) badges.append(makeBadge('NLGEOM', 'info'));
      if (summary.hasContact) badges.append(makeBadge('Contact', 'info'));
      if (summary.hasFriction) badges.append(makeBadge('Friction', 'warn'));
      if (summary.hasBeams) badges.append(makeBadge(`${summary.beamElementCount} beams (pinned)`, 'warn'));
      if (summary.hasTies) badges.append(makeBadge('Ties (pinned)', 'warn'));
      srcCard.append(badges);

      const prot = document.createElement('p');
      prot.className = 'muted';
      prot.style.margin = '0';
      prot.textContent = `Auto-protected: ${summary.protectedBeamNodeIds.length} beam · ${summary.protectedContactNodeIds.length} contact · ${summary.protectedTieNodeIds.length} tie · ${summary.protectedBoundaryNodeIds.length} BC nodes.`;
      srcCard.append(prot);

      if (!summary.isSupportedSingleStep && summary.unsupportedReason) {
        const notice = document.createElement('div');
        notice.className = 'opt-notice opt-notice-err';
        notice.textContent = summary.unsupportedReason;
        srcCard.append(notice);
      }
    } else {
      const hint = document.createElement('p');
      hint.className = 'muted';
      hint.style.margin = '0';
      hint.textContent = 'Upload a single-step CalculiX .inp file (linear static or nonlinear with NLGEOM/contact/beams). All non-*NODE cards are preserved verbatim.';
      srcCard.append(hint);
    }
    stack.append(srcCard);

    if (!summary) {
      root.append(stack);
      return;
    }

    // ── Card 2: Morph Surface(s) & Operator ─────────────────────────────────
    const surfCard = document.createElement('div');
    surfCard.className = 'opt-card';
    const surfHead = document.createElement('div');
    surfHead.className = 'opt-card-head';
    const surfTitle = document.createElement('h3');
    surfTitle.className = 'opt-card-title';
    surfTitle.textContent = regions.length > 1 ? `2. Morph Surfaces (${regions.length})` : '2. Morph Surface & Operator';
    const addSurfBtn = document.createElement('button');
    addSurfBtn.type = 'button';
    addSurfBtn.id = 'optimize-add-surface-btn';
    addSurfBtn.textContent = '+ Add surface';
    addSurfBtn.style.padding = '3px 7px';
    addSurfBtn.style.fontSize = '9.5px';
    addSurfBtn.disabled = regions.length >= 16;
    addSurfBtn.onclick = () => {
      const used = new Set(regions.map(r => r.surfaceName));
      const nextSurf = summary.surfaceNames.find(n => !used.has(n)) ?? summary.surfaceNames[0] ?? '';
      const id = nextRegionId++;
      const idx = regions.length + 1;
      regions.push({
        id,
        label: nextSurf || `Surface ${idx}`,
        source: summary.surfaceNames.length > 0 ? 'named' : 'pick',
        surfaceName: nextSurf,
        pickedFaceIds: [],
        pickedFaceHistory: [],
        minThickness: regions[0]?.minThickness ?? '0',
        maxThickness: regions[0]?.maxThickness ?? '2.0',
      });
      if (!coupled && maxEvaluations === '10') maxEvaluations = '24';
      preview = null;
      previewModes = [];
      clearLiveMorphPreview();
      render();
    };
    surfHead.append(surfTitle, addSurfBtn);
    surfCard.append(surfHead);

    const mkNumField = (label: string, val: string, min: string | null, max: string | null, step: string, id: string, onChange: (v: string) => void) => {
      const l = document.createElement('label');
      l.className = 'field';
      l.textContent = label;
      const inp = document.createElement('input');
      inp.id = id;
      inp.type = 'number';
      if (min !== null) inp.min = min;
      if (max !== null) inp.max = max;
      inp.step = step;
      inp.value = val;
      inp.oninput = () => onChange(inp.value);
      l.append(inp);
      return l;
    };

    if (regions.length >= 2) {
      const cSeg = document.createElement('div');
      cSeg.className = 'opt-seg';
      cSeg.id = 'optimize-coupling-seg';
      const btnIndep = document.createElement('button');
      btnIndep.type = 'button';
      btnIndep.dataset.coupling = 'independent';
      btnIndep.textContent = 'Independent (Δt₁, Δt₂, …)';
      btnIndep.className = !coupled ? 'active' : '';
      btnIndep.onclick = () => {
        coupled = false;
        if (maxEvaluations === '10') maxEvaluations = '24';
        preview = null;
        previewModes = [];
        clearLiveMorphPreview();
        render();
      };
      const btnCoup = document.createElement('button');
      btnCoup.type = 'button';
      btnCoup.dataset.coupling = 'coupled';
      btnCoup.textContent = 'Coupled (shared Δt)';
      btnCoup.className = coupled ? 'active' : '';
      btnCoup.onclick = () => {
        coupled = true;
        preview = null;
        previewModes = [];
        clearLiveMorphPreview();
        render();
      };
      cSeg.append(btnIndep, btnCoup);
      surfCard.append(cSeg);
    }

    const regionList = document.createElement('div');
    regionList.className = regions.length > 1 ? 'opt-region-list' : 'opt-stack';

    regions.forEach((region, rIdx) => {
      const box = document.createElement('div');
      box.className = regions.length > 1 ? 'opt-region-item' : 'opt-stack';
      box.dataset.regionIndex = String(rIdx);

      if (regions.length > 1) {
        const rHead = document.createElement('div');
        rHead.className = 'opt-region-head';
        const lblInp = document.createElement('input');
        lblInp.type = 'text';
        lblInp.value = region.label;
        lblInp.placeholder = `Surface ${rIdx + 1}`;
        lblInp.oninput = () => { region.label = lblInp.value; };
        const rmBtn = document.createElement('button');
        rmBtn.type = 'button';
        rmBtn.className = 'opt-region-remove';
        rmBtn.textContent = 'Remove';
        rmBtn.onclick = () => {
          if (pickingActive && activePickRegionId === region.id) setPicking(false);
          regions = regions.filter(item => item.id !== region.id);
          if (activePickRegionId === region.id && regions[0]) activePickRegionId = regions[0].id;
          if (regions.length <= 1) coupled = false;
          preview = null;
          previewModes = [];
          clearLiveMorphPreview();
          render();
        };
        rHead.append(lblInp, rmBtn);
        box.append(rHead);
      }

      const seg = document.createElement('div');
      seg.className = 'opt-seg';
      const btnNamed = document.createElement('button');
      btnNamed.type = 'button';
      btnNamed.textContent = `*SURFACE (${summary.surfaceNames.length})`;
      btnNamed.className = region.source === 'named' ? 'active' : '';
      btnNamed.onclick = () => {
        region.source = 'named';
        if (pickingActive && activePickRegionId === region.id) setPicking(false);
        render();
      };
      const btnPick = document.createElement('button');
      btnPick.type = 'button';
      btnPick.textContent = `Pick on mesh (${region.pickedFaceIds.length})`;
      btnPick.className = region.source === 'pick' ? 'active' : '';
      btnPick.onclick = () => {
        region.source = 'pick';
        activePickRegionId = region.id;
        render();
      };
      seg.append(btnNamed, btnPick);
      box.append(seg);

      if (region.source === 'named') {
        const selField = document.createElement('label');
        selField.className = 'field';
        selField.style.margin = '2px 0';
        selField.textContent = 'Element surface (*SURFACE)';
        const sel = document.createElement('select');
        sel.id = rIdx === 0 ? 'optimize-surface-select' : `optimize-surface-select-${rIdx}`;
        if (summary.surfaceNames.length === 0) {
          sel.add(new Option('No element *SURFACE in INP — use Pick on mesh', ''));
        } else {
          for (const name of summary.surfaceNames) sel.add(new Option(name, name));
          sel.value = region.surfaceName;
        }
        sel.onchange = () => {
          const prevSurf = region.surfaceName;
          region.surfaceName = sel.value;
          if (region.label === prevSurf || region.label.startsWith('Surface ')) {
            region.label = sel.value || `Surface ${rIdx + 1}`;
          }
          preview = null;
          previewModes = [];
        };
        selField.append(sel);
        box.append(selField);
      } else {
        const isPickingThis = pickingActive && activePickRegionId === region.id;
        const pickBar = document.createElement('div');
        pickBar.className = 'opt-row';
        const armBtn = document.createElement('button');
        armBtn.type = 'button';
        armBtn.id = rIdx === 0 ? 'optimize-pick-toggle' : `optimize-pick-toggle-${rIdx}`;
        armBtn.textContent = isPickingThis ? 'Stop picking' : 'Pick faces in 3D';
        if (isPickingThis) armBtn.classList.add('opt-btn-active');
        armBtn.onclick = () => {
          setPicking(!isPickingThis, region.id);
          render();
        };
        const undoBtn = document.createElement('button');
        undoBtn.type = 'button';
        undoBtn.textContent = 'Undo';
        undoBtn.disabled = region.pickedFaceHistory.length === 0;
        undoBtn.onclick = () => {
          const prev = region.pickedFaceHistory.pop();
          if (prev) {
            region.pickedFaceIds = prev;
            preview = null;
            previewModes = [];
            applyPickedFaceHighlight(region);
            render();
          }
        };
        const clrBtn = document.createElement('button');
        clrBtn.type = 'button';
        clrBtn.textContent = 'Clear';
        clrBtn.disabled = region.pickedFaceIds.length === 0;
        clrBtn.onclick = () => {
          region.pickedFaceHistory.push(region.pickedFaceIds.slice());
          region.pickedFaceIds = [];
          preview = null;
          previewModes = [];
          cb.onClearHighlight();
          render();
        };
        pickBar.append(armBtn, undoBtn, clrBtn);
        box.append(pickBar);

        if (isPickingThis || regions.length === 1) {
          const pickOpts = document.createElement('div');
          pickOpts.className = 'opt-grid-2';
          const modeLbl = document.createElement('label');
          modeLbl.className = 'field';
          modeLbl.textContent = 'Pick mode';
          const modeSel = document.createElement('select');
          modeSel.add(new Option('Face by angle', 'face-angle'));
          modeSel.add(new Option('Single face', 'face'));
          modeSel.value = pickMode;
          modeSel.onchange = () => {
            pickMode = modeSel.value === 'face' ? 'face' : 'face-angle';
            if (pickingActive) cb.onSetPickingActive(true, pickMode, pickAngle);
          };
          modeLbl.append(modeSel);

          const angLbl = document.createElement('label');
          angLbl.className = 'field';
          angLbl.textContent = 'Angle (°)';
          const angInp = document.createElement('input');
          angInp.type = 'number';
          angInp.min = '0';
          angInp.max = '90';
          angInp.step = 'any';
          angInp.value = String(pickAngle);
          angInp.onchange = () => {
            const v = Number(angInp.value);
            if (Number.isFinite(v) && v >= 0 && v <= 90) pickAngle = v;
            if (pickingActive) cb.onSetPickingActive(true, pickMode, pickAngle);
          };
          angLbl.append(angInp);
          pickOpts.append(modeLbl, angLbl);
          box.append(pickOpts);
        }

        const pickHint = document.createElement('p');
        pickHint.className = 'muted';
        pickHint.style.margin = '0';
        pickHint.textContent = isPickingThis
          ? `Picking armed (${region.pickedFaceIds.length} faces). Click mesh to select, Shift+click adds, Ctrl+click removes.`
          : `${region.pickedFaceIds.length} exterior solid face(s) selected.`;
        box.append(pickHint);
      }

      if (!coupled || regions.length === 1) {
        const boundsGrid = document.createElement('div');
        boundsGrid.className = 'opt-grid-2';
        boundsGrid.append(
          mkNumField(
            'Min Δt (thin ≤ 0)',
            region.minThickness,
            null,
            '0',
            'any',
            rIdx === 0 ? 'optimize-min-dt' : `optimize-min-dt-${rIdx}`,
            v => { region.minThickness = v; },
          ),
          mkNumField(
            'Max Δt (thicken ≥ 0)',
            region.maxThickness,
            '0',
            null,
            'any',
            rIdx === 0 ? 'optimize-max-dt' : `optimize-max-dt-${rIdx}`,
            v => { region.maxThickness = v; },
          ),
        );
        box.append(boundsGrid);
      }

      regionList.append(box);
    });
    surfCard.append(regionList);

    if (coupled && regions.length >= 2) {
      const sharedGrid = document.createElement('div');
      sharedGrid.className = 'opt-grid-2';
      sharedGrid.append(
        mkNumField('Shared Min Δt (≤ 0)', regions[0]!.minThickness, null, '0', 'any', 'optimize-min-dt', v => { regions[0]!.minThickness = v; }),
        mkNumField('Shared Max Δt (≥ 0)', regions[0]!.maxThickness, '0', null, 'any', 'optimize-max-dt', v => { regions[0]!.maxThickness = v; }),
      );
      surfCard.append(sharedGrid);
    }

    const opGrid = document.createElement('div');
    opGrid.className = 'opt-grid-2';
    opGrid.append(
      mkNumField('Transition r', transitionWidth, '0', null, 'any', 'optimize-transition', v => { transitionWidth = v; }),
      mkNumField('Buffer layers k', bufferLayers, '1', '20', '1', 'optimize-buffer-layers', v => { bufferLayers = v; }),
    );
    surfCard.append(opGrid);

    const chkRow = document.createElement('div');
    chkRow.className = 'opt-row';
    const mkCheck = (text: string, checked: boolean, onChange: (c: boolean) => void) => {
      const l = document.createElement('label');
      l.className = 'selection-check';
      l.style.margin = '0';
      const c = document.createElement('input');
      c.type = 'checkbox';
      c.checked = checked;
      c.onchange = () => onChange(c.checked);
      l.append(c, text);
      return l;
    };
    chkRow.append(
      mkCheck(' Smooth normals', smoothNormals, c => { smoothNormals = c; }),
      mkCheck(' Protect *BOUNDARY', protectBoundaries, c => { protectBoundaries = c; }),
    );
    surfCard.append(chkRow);

    const previewBtn = document.createElement('button');
    previewBtn.type = 'button';
    previewBtn.id = 'optimize-preview-btn';
    previewBtn.textContent = 'Preview Morph & Jacobian Bound';
    previewBtn.onclick = () => void runPreview();
    surfCard.append(previewBtn);

    if (preview) {
      const stats = document.createElement('div');
      stats.className = 'opt-stat-grid';
      const addStat = (k: string, v: string, warn = false) => {
        const box = document.createElement('div');
        box.className = 'opt-stat' + (warn ? ' stat-warn' : '');
        const sp = document.createElement('span');
        sp.textContent = k;
        const st = document.createElement('strong');
        st.textContent = v;
        box.append(sp, st);
        stats.append(box);
      };
      addStat('Surface area', formatMetric(preview.surfaceArea));
      addStat('Active / Pinned ∂Γ', `${preview.activeSurfaceNodeCount} / ${preview.pinnedBoundaryNodeCount}`);
      addStat('dV / dΔt', formatMetric(preview.volumeRatePerUnitThickness));
      if (previewModes.length <= 1) {
        const sMin = previewModes[0]?.safeMin ?? (preview.safeMinThickness ?? 0);
        const sMax = previewModes[0]?.safeMax ?? preview.safeMaxThickness;
        const rMin = previewModes[0]?.reqMin ?? (preview.requestedMinThickness ?? 0);
        const rMax = previewModes[0]?.reqMax ?? preview.requestedMaxThickness;
        const clamped = sMax < rMax * 0.999 || (rMin < 0 && sMin > rMin * 0.999);
        addStat(
          sMin < -1e-9 ? 'Safe [Δt_min, max]' : 'Safe Δt_max',
          sMin < -1e-9 ? `[${formatMetric(sMin)}, ${formatMetric(sMax)}]` : formatMetric(sMax),
          clamped,
        );
      } else {
        addStat('Active modes', `${previewModes.length} (${preview.coupled ? 'coupled' : 'independent'})`);
      }
      surfCard.append(stats);

      const hlRow = document.createElement('div');
      hlRow.className = 'opt-row';
      const mkHlBtn = (label: string, mode: 'surface' | 'pinned' | 'protected' | 'none') => {
        const b = document.createElement('button');
        b.type = 'button';
        b.textContent = label;
        if (highlightMode === mode && mode !== 'none') b.classList.add('opt-btn-active');
        b.onclick = () => { applyPreviewHighlight(mode); render(); };
        return b;
      };
      hlRow.append(
        mkHlBtn(`Faces (${preview.morphFaceCount})`, 'surface'),
        mkHlBtn(`Pinned ∂Γ (${preview.pinnedBoundaryNodeCount})`, 'pinned'),
        mkHlBtn(`Protected (${preview.protectedNodeCount})`, 'protected'),
        mkHlBtn('Clear', 'none'),
      );
      surfCard.append(hlRow);

      // Live 3D mesh morph preview sliders (two-way thinning/thickening & multi-mode superposition)
      const activePreviewModes = previewModes.filter(
        m => m.deltasMap.size > 0 && m.sliderMax - m.sliderMin > 1e-12,
      );
      if (activePreviewModes.length > 0) {
        const sliderBox = document.createElement('div');
        sliderBox.className = 'opt-slider-box';

        const totalDvLabel = document.createElement('span');
        totalDvLabel.id = 'optimize-preview-dv-label';
        const computeTotalDv = () =>
          previewModes.reduce((acc, m, i) => acc + (livePreviewDeltaTVec[i] ?? 0) * m.volRate, 0);

        const modeReadouts: Array<() => void> = [];
        const updateAllReadouts = () => {
          totalDvLabel.textContent = `ΔV ≈ ${formatMetric(computeTotalDv())}`;
          for (const fn of modeReadouts) fn();
        };

        previewModes.forEach((m, mIdx) => {
          if (m.deltasMap.size === 0 || m.sliderMax - m.sliderMin <= 1e-12) return;
          const row = document.createElement('div');
          row.className = 'opt-slider-mode';

          const sliderHead = document.createElement('div');
          sliderHead.className = 'opt-slider-head';
          const dtLabel = document.createElement('strong');
          if (mIdx === 0) dtLabel.id = 'optimize-preview-dt-label';
          const updateThis = () => {
            const dt = livePreviewDeltaTVec[mIdx] ?? 0;
            dtLabel.textContent = previewModes.length > 1
              ? `${m.label}: Δt = ${formatMetric(dt)}`
              : `3D Preview Δt = ${formatMetric(dt)}`;
          };
          modeReadouts.push(updateThis);
          sliderHead.append(dtLabel);
          if (mIdx === 0) sliderHead.append(totalDvLabel);

          const slider = document.createElement('input');
          slider.id = mIdx === 0 ? 'optimize-preview-slider' : `optimize-preview-slider-${mIdx}`;
          slider.type = 'range';
          slider.min = String(m.sliderMin);
          slider.max = String(m.sliderMax);
          slider.step = String((m.sliderMax - m.sliderMin) / 100);
          slider.value = String(Math.min(Math.max(livePreviewDeltaTVec[mIdx] ?? 0, m.sliderMin), m.sliderMax));
          slider.setAttribute('aria-label', `Live 3D morph thickness preview for ${m.label}`);
          slider.oninput = () => {
            livePreviewDeltaTVec[mIdx] = Number(slider.value);
            applyLiveMorphPreview();
            updateAllReadouts();
          };

          const presets = document.createElement('div');
          presets.className = 'opt-row';
          const mkValPreset = (label: string, val: number, attrKey: string, attrVal: string) => {
            const b = document.createElement('button');
            b.type = 'button';
            b.textContent = label;
            b.setAttribute(attrKey, attrVal);
            b.onclick = () => {
              livePreviewDeltaTVec[mIdx] = val;
              slider.value = String(val);
              applyLiveMorphPreview();
              updateAllReadouts();
            };
            return b;
          };
          if (m.sliderMin < -1e-9) {
            presets.append(mkValPreset(`Thin (${formatMetric(m.sliderMin)})`, m.sliderMin, 'data-preview-preset', 'min'));
          }
          presets.append(mkValPreset('0 (Baseline)', 0, 'data-preview-fraction', '0'));
          if (m.sliderMax > 1e-9) {
            presets.append(
              mkValPreset('50%', m.sliderMax * 0.5, 'data-preview-fraction', '0.5'),
              mkValPreset(`Max (${formatMetric(m.sliderMax)})`, m.sliderMax, 'data-preview-fraction', '1'),
            );
          }
          row.append(sliderHead, slider, presets);
          sliderBox.append(row);
        });

        updateAllReadouts();
        surfCard.append(sliderBox);
      }
    }
    stack.append(surfCard);

    // ── Card 3: Criteria & Per-Criterion Scopes ─────────────────────────────
    const critCard = document.createElement('div');
    critCard.className = 'opt-card';
    const critTitle = document.createElement('h3');
    critTitle.className = 'opt-card-title';
    critTitle.textContent = '3. Criteria & Region Scopes';
    critCard.append(critTitle);

    const critList = document.createElement('div');
    critList.className = 'opt-crit-list';

    criteriaDrafts.forEach((draft, idx) => {
      const row = document.createElement('div');
      row.className = 'opt-crit-row' + (draft.enabled ? ' enabled' : '');

      const top = document.createElement('label');
      top.className = 'opt-crit-top';
      const cbEl = document.createElement('input');
      cbEl.type = 'checkbox';
      cbEl.checked = draft.enabled;
      cbEl.onchange = () => { draft.enabled = cbEl.checked; render(); };

      const nameSpan = document.createElement('span');
      if (idx === 0) nameSpan.textContent = 'Max von Mises (Gauss IP)';
      else if (idx === 1) nameSpan.textContent = 'Max von Mises (Nodal)';
      else if (idx === 2) nameSpan.textContent = 'Max displacement';
      else if (idx === 3) nameSpan.textContent = 'Strain energy / Stiffness';
      else nameSpan.textContent = 'Max added volume (ΔV)';
      top.append(cbEl, nameSpan);
      row.append(top);

      if (draft.enabled) {
        const inputs = document.createElement('div');
        inputs.className = 'opt-crit-inputs';

        if (idx === 2) {
          const compSel = document.createElement('select');
          compSel.add(new Option('|u| magnitude', 'displacement_mag'));
          compSel.add(new Option('|Ux|', 'displacement_x'));
          compSel.add(new Option('|Uy|', 'displacement_y'));
          compSel.add(new Option('|Uz|', 'displacement_z'));
          compSel.value = draft.kind;
          compSel.onchange = () => { draft.kind = compSel.value as OptimizationCriterionSpec['kind']; };
          inputs.append(compSel);
        } else if (idx === 3) {
          const enerSel = document.createElement('select');
          enerSel.add(new Option('Stiffness gain (%)', 'stiffness_gain_pct'));
          enerSel.add(new Option('Strain energy ≤', 'strain_energy'));
          enerSel.value = draft.kind;
          enerSel.onchange = () => { draft.kind = enerSel.value as OptimizationCriterionSpec['kind']; };
          inputs.append(enerSel);
        }

        const targetInp = document.createElement('input');
        targetInp.type = 'number';
        targetInp.step = 'any';
        targetInp.min = '0';
        targetInp.placeholder = draft.kind === 'stiffness_gain_pct' ? 'Target % gain' : 'Target max';
        targetInp.value = draft.target;
        targetInp.oninput = () => { draft.target = targetInp.value; };
        inputs.append(targetInp);

        if (draft.kind !== 'volume_delta') {
          const scopeSel = document.createElement('select');
          scopeSel.add(new Option('Morph surface', 'morph_surface'));
          scopeSel.add(new Option('Whole model', 'all'));
          if (summary.elementSetNames.length > 0) scopeSel.add(new Option('*ELSET', 'elset'));
          if (summary.nodeSetNames.length > 0) scopeSel.add(new Option('*NSET', 'nset'));
          scopeSel.value = draft.scopeKind;
          scopeSel.onchange = () => {
            draft.scopeKind = scopeSel.value as OptimizationCriterionSpec['scopeKind'];
            if (draft.scopeKind === 'elset' && !draft.scopeName) draft.scopeName = summary.elementSetNames[0] ?? '';
            if (draft.scopeKind === 'nset' && !draft.scopeName) draft.scopeName = summary.nodeSetNames[0] ?? '';
            render();
          };
          inputs.append(scopeSel);

          if (draft.scopeKind === 'elset' || draft.scopeKind === 'nset') {
            const setSel = document.createElement('select');
            const names = draft.scopeKind === 'elset' ? summary.elementSetNames : summary.nodeSetNames;
            for (const n of names) setSel.add(new Option(n, n));
            if (!names.includes(draft.scopeName)) draft.scopeName = names[0] ?? '';
            setSel.value = draft.scopeName;
            setSel.onchange = () => { draft.scopeName = setSel.value; };
            inputs.append(setSel);
          }
        }
        row.append(inputs);
      }
      critList.append(row);
    });
    critCard.append(critList);
    stack.append(critCard);

    // ── Card 4: Solver & Run Controls ───────────────────────────────────────
    const runCard = document.createElement('div');
    runCard.className = 'opt-card';
    const runTitle = document.createElement('h3');
    runTitle.className = 'opt-card-title';
    runTitle.textContent = '4. Solver & Continuation';
    runCard.append(runTitle);

    const solverSeg = document.createElement('div');
    solverSeg.className = 'opt-seg';
    const mkSolverBtn = (id: 'pardiso' | 'pastix', label: string) => {
      const b = document.createElement('button');
      b.type = 'button';
      b.textContent = label;
      b.className = solver === id ? 'active' : '';
      b.onclick = () => { solver = id; render(); };
      return b;
    };
    solverSeg.append(mkSolverBtn('pardiso', 'MKL PARDISO'), mkSolverBtn('pastix', 'PaStiX'));
    runCard.append(solverSeg);

    runCard.append(
      mkCheck(' Reuse cached LU via FGMRES (uncheck = Low-RAM)', reuseFactor, c => { reuseFactor = c; }),
      mkCheck(' Symmetric contact friction (CCX_SYMMETRIC_FRICTION=1)', symmetricFriction, c => { symmetricFriction = c; }),
    );

    const runGrid = document.createElement('div');
    runGrid.className = 'opt-grid-2';
    runGrid.append(
      mkNumField(`Threads (1–${inspect?.maxThreads ?? 4})`, threads, '1', String(inspect?.maxThreads ?? 4), '1', 'optimize-threads', v => { threads = v; }),
      mkNumField('Max evals (1–60)', maxEvaluations, '1', '60', '1', 'optimize-max-evals', v => { maxEvaluations = v; }),
    );
    runCard.append(runGrid);

    const activeJob = currentJob();
    const isRunning = activeJob?.status === 'Queued' || activeJob?.status === 'Running';
    const runBtns = document.createElement('div');
    runBtns.className = 'solver-btn-row';
    const startBtn = document.createElement('button');
    startBtn.type = 'button';
    startBtn.id = 'optimize-start-btn';
    startBtn.className = 'primary';
    startBtn.textContent = isRunning ? 'Optimization running…' : 'Start Optimization';
    startBtn.disabled = !summary.isSupportedSingleStep || !inspect?.optimSolverAvailable || isRunning;
    startBtn.onclick = () => void startOptimization();
    runBtns.append(startBtn);

    if (isRunning && activeJob) {
      const stopBtn = document.createElement('button');
      stopBtn.type = 'button';
      stopBtn.className = 'danger';
      stopBtn.textContent = 'Cancel';
      stopBtn.onclick = () => void cancelJob(activeJob.jobId);
      runBtns.append(stopBtn);
    }
    runCard.append(runBtns);
    stack.append(runCard);

    // ── Card 5: Results, Convergence & Actions ──────────────────────────────
    if (inspect && inspect.jobs.length > 0 && activeJob) {
      const resCard = document.createElement('div');
      resCard.className = 'opt-card';
      const resHead = document.createElement('div');
      resHead.className = 'opt-card-head';
      const resTitle = document.createElement('h3');
      resTitle.className = 'opt-card-title';
      resTitle.textContent = '5. Convergence & Results';
      const pillTone = activeJob.status === 'Succeeded' ? 'ok' : activeJob.status === 'Running' || activeJob.status === 'Queued' ? 'info' : 'err';
      resHead.append(resTitle, makeBadge(`${activeJob.status} · ${activeJob.solver.toUpperCase()}`, pillTone));
      resCard.append(resHead);

      if (inspect.jobs.length > 1) {
        const jobSel = document.createElement('select');
        for (const j of inspect.jobs) {
          const dtStr = formatDeltaTVec(j.optimalDeltaTVec, j.optimalDeltaT);
          jobSel.add(new Option(`${j.name} (${j.status}, Δt=${dtStr})`, j.jobId));
        }
        jobSel.value = activeJob.jobId;
        jobSel.onchange = () => { selectedJobId = jobSel.value; render(); schedulePollIfNeeded(); };
        resCard.append(jobSel);
      }

      if (activeJob.modeLabels && activeJob.modeLabels.length > 1) {
        const modeBadges = document.createElement('div');
        modeBadges.className = 'opt-badges';
        modeBadges.append(makeBadge(activeJob.coupled ? 'Coupled' : `${activeJob.modeLabels.length}-surface SLP`, 'info'));
        activeJob.modeLabels.forEach((lbl, idx) => {
          const val = activeJob.optimalDeltaTVec?.[idx];
          const valStr = activeJob.status === 'Succeeded' && val !== undefined ? `: ${formatMetric(val)}` : '';
          modeBadges.append(makeBadge(`${lbl}${valStr}`));
        });
        resCard.append(modeBadges);
      }

      if (activeJob.error) {
        const errBox = document.createElement('div');
        errBox.className = 'opt-notice opt-notice-err';
        errBox.textContent = activeJob.error;
        resCard.append(errBox);
      } else if (activeJob.statusReason) {
        const reasonBox = document.createElement('div');
        reasonBox.className = 'opt-notice ' + (activeJob.feasible ? 'opt-notice-ok' : '');
        reasonBox.textContent = activeJob.statusReason;
        resCard.append(reasonBox);
      }

      if (activeJob.hasFriction && activeJob.status === 'Succeeded') {
        const fricBox = document.createElement('div');
        fricBox.className = 'opt-notice';
        fricBox.textContent = 'Frictional contact detected: continuation solves from baseline equilibrium. Click "Verify Full History" to confirm exact load-path agreement at optimal Δt.';
        resCard.append(fricBox);
      }

      // Convergence SVG chart
      const chartWrap = document.createElement('div');
      chartWrap.className = 'opt-chart-wrap';
      renderOptimizationConvergenceSvg(chartWrap, activeJob.history, activeJob.criteria);
      resCard.append(chartWrap);

      // Iteration table
      if (activeJob.history.length > 0) {
        const tblWrap = document.createElement('div');
        tblWrap.className = 'opt-table-wrap';
        const table = document.createElement('table');
        table.className = 'opt-table';
        const thead = document.createElement('thead');
        const htr = document.createElement('tr');
        for (const col of ['#', 'Δt', 'σ_vM', '|u|', 'ΔV', 'Inc/F/G', '3D']) {
          const th = document.createElement('th');
          th.textContent = col;
          htr.append(th);
        }
        thead.append(htr);
        const tbody = document.createElement('tbody');
        activeJob.history.forEach((ev, idx) => {
          const tr = document.createElement('tr');
          if (!ev.ok) tr.className = 'opt-fail-row';
          else if (activeJob.status === 'Succeeded' && idx === activeJob.bestIterationIndex) tr.className = 'opt-best-row';

          const td = (text: string) => {
            const c = document.createElement('td');
            c.textContent = text;
            return c;
          };
          tr.append(
            td(String(idx)),
            td(formatDeltaTVec(ev.deltaTVec, ev.deltaT)),
            td(ev.ok ? formatMetric(ev.maxVmIp) : (ev.errorCode ?? 'fail')),
            td(ev.ok ? formatMetric(ev.maxUMag) : '—'),
            td(ev.ok ? formatMetric(ev.volumeDelta) : '—'),
            td(ev.ok ? `${ev.increments}/${ev.factorizations}/${ev.fgmresHits}` : '—'),
          );
          const actionTd = document.createElement('td');
          if (ev.ok && (idx === 0 || !!ev.frdFileName)) {
            const viewBtn = document.createElement('button');
            viewBtn.type = 'button';
            viewBtn.textContent = activeJob.openedIteration === idx ? 'Shown' : 'View';
            viewBtn.onclick = () => void openIteration(activeJob, idx);
            actionTd.append(viewBtn);
          } else if (ev.ok) {
            const tag = document.createElement('span');
            tag.className = 'muted';
            tag.textContent = 'probe';
            tag.title = 'Finite-difference sensitivity probe (FRD skipped to save disk)';
            actionTd.append(tag);
          } else {
            actionTd.textContent = '—';
          }
          tr.append(actionTd);
          tbody.append(tr);
        });
        table.append(thead, tbody);
        tblWrap.append(table);
        resCard.append(tblWrap);
      }

      // Verify & Export buttons
      if (activeJob.status === 'Succeeded' && activeJob.history.length > 0) {
        const actRow = document.createElement('div');
        actRow.className = 'solver-btn-row';
        const verifyBtn = document.createElement('button');
        verifyBtn.type = 'button';
        verifyBtn.id = 'optimize-verify-btn';
        verifyBtn.disabled = activeJob.verificationStatus === 'Running';
        verifyBtn.textContent = activeJob.verificationStatus === 'Running' ? 'Verifying…' : 'Verify Full History';
        verifyBtn.onclick = () => void verifyJob(activeJob.jobId);

        const expBtn = document.createElement('button');
        expBtn.type = 'button';
        expBtn.id = 'optimize-export-btn';
        expBtn.className = 'primary';
        expBtn.textContent = 'Export Optimized .inp';
        expBtn.onclick = () => void exportInp(activeJob);

        const promoteBtn = document.createElement('button');
        promoteBtn.type = 'button';
        promoteBtn.id = 'optimize-promote-btn';
        promoteBtn.className = 'primary';
        promoteBtn.textContent = 'Apply Optimal Mesh to Model';
        promoteBtn.onclick = () => void promoteToModel(activeJob);

        actRow.append(verifyBtn, expBtn, promoteBtn);
        resCard.append(actRow);
      }

      // Verification delta table
      if (activeJob.verificationError) {
        const vErr = document.createElement('div');
        vErr.className = 'opt-notice opt-notice-err';
        vErr.textContent = `Verification failed: ${activeJob.verificationError}`;
        resCard.append(vErr);
      } else if (activeJob.verification) {
        const vBox = document.createElement('div');
        vBox.className = 'opt-verify-box';
        const vHead = document.createElement('strong');
        vHead.style.fontSize = '10px';
        vHead.style.color = '#156e52';
        vHead.textContent = `Full-History Verification at Δt = ${formatDeltaTVec(activeJob.verification.deltaTVec, activeJob.verification.deltaT)}`;
        const vTbl = document.createElement('table');
        vTbl.className = 'opt-table';
        const vBody = document.createElement('tbody');
        for (const r of formatVerificationDeltaRows(activeJob.verification)) {
          const tr = document.createElement('tr');
          for (const val of [r.label, r.continuation, r.fresh, r.delta]) {
            const c = document.createElement('td');
            c.textContent = val;
            tr.append(c);
          }
          vBody.append(tr);
        }
        vTbl.append(vBody);
        vBox.append(vHead, vTbl);
        resCard.append(vBox);
      }

      // Solver log
      if (activeJob.logTail) {
        const logDet = document.createElement('details');
        logDet.className = 'opt-log-details';
        const logSum = document.createElement('summary');
        logSum.textContent = `Solver log (${activeJob.elapsedSeconds.toFixed(1)}s)`;
        const pre = document.createElement('pre');
        pre.className = 'solver-log';
        pre.textContent = activeJob.logTail;
        logDet.append(logSum, pre);
        resCard.append(logDet);
      }

      stack.append(resCard);
    }

    root.append(stack);
  }

  return {
    async refresh(): Promise<void> {
      try {
        inspect = await (await cb.api('/api/workspace/optimize/inspect')).json() as OptimizationInspectView;
        syncDefaultsFromInspect();
        render();
        schedulePollIfNeeded();
      } catch (err) {
        cb.onError(err instanceof Error ? err.message : String(err));
      }
    },
    onPickedFaces(ids, nodesById, op): void {
      const region = getActivePickRegion();
      region.pickedFaceHistory.push(region.pickedFaceIds.slice());
      for (const [k, v] of nodesById.entries()) pickedFaceNodes.set(k, v);
      const cur = new Set(region.pickedFaceIds);
      if (op === 'replace') {
        region.pickedFaceIds = [...new Set(ids)];
      } else if (op === 'add') {
        for (const id of ids) cur.add(id);
        region.pickedFaceIds = [...cur];
      } else if (op === 'subtract') {
        for (const id of ids) cur.delete(id);
        region.pickedFaceIds = [...cur];
      } else if (op === 'invert') {
        for (const id of ids) {
          if (cur.has(id)) cur.delete(id);
          else cur.add(id);
        }
        region.pickedFaceIds = [...cur];
      } else {
        const incoming = new Set(ids);
        region.pickedFaceIds = region.pickedFaceIds.filter(id => incoming.has(id));
      }
      preview = null;
      previewModes = [];
      applyPickedFaceHighlight(region);
      render();
    },
    isPicking(): boolean {
      return pickingActive;
    },
    stopPicking(): void {
      if (pickingActive) {
        setPicking(false);
        render();
      }
    },
    clearPreviewDeformation(): void {
      if (livePreviewDeltaTVec.some(v => Math.abs(v) > 1e-12)) {
        clearLiveMorphPreview();
        render();
      }
    },
    dispose(): void {
      stopPolling();
      pickingActive = false;
      clearLiveMorphPreview();
    },
  };
}
