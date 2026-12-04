import type { HostAnnotation, HostScalarLegendMessage } from './protocol';
import type { FieldSummaryResponse, HistoryResultCatalog, HistorySeriesSummary, NodeProbeResponse } from './resultsHistory';
import { formatMetric } from './resultsHistory';

export interface FieldFilterDef {
  type: 'None' | 'Median' | 'Average' | 'Smooth';
  source: 'AllNodes' | 'SurfaceNodes';
  numberOfLayers: number;
  numberOfIterations: number;
}

export interface DerivedFieldDef {
  name: string;
  kind: 'equation' | 'limit' | 'envelope' | 'coordinate_system_transform' | 'material_axes' | 'shell_plane_stress' | 'composite_failure';
  fieldName?: string | null;
  componentName?: string | null;
  equation?: string | null;
  unit?: string | null;
  basedOn?: 'AllElements' | 'Parts' | 'ElementSets' | null;
  itemLimits?: Record<string, number> | null;
  coordinateSystemName?: string | null;
  criterion?: 'MaxStress' | 'TsaiHill' | 'TsaiWu' | 'Hashin' | null;
  filter1?: FieldFilterDef | null;
  filter2?: FieldFilterDef | null;
  removedComponents?: string[] | null;
}

export interface CompositeLayerPartView {
  partName: string;
  sectionName: string;
  layerNumber: number;
  materialName: string;
  angleDeg: number;
  thickness: number;
  elementCount: number;
  elementSetName: string;
}

export interface CompositeLayerGroupView {
  groupName: string;
  modelPartName: string;
  layers: CompositeLayerPartView[];
}

export interface CompositeLayersView {
  hasShellResults: boolean;
  warning: string | null;
  groups: CompositeLayerGroupView[];
  layerElementSets: string[];
}

export interface DerivedFieldStatusView {
  name: string;
  kind: string;
  valid: boolean;
  error: string | null;
  components: string[];
  definition: DerivedFieldDef;
}

export interface HistoryFilterDef {
  type: 'None' | 'Minimum' | 'Maximum' | 'Sum' | 'Average';
  option?: string | null;
}

export interface HistorySourceRefView {
  set: string;
  field: string;
  component: string;
}

export interface DerivedHistoryDef {
  name: string;
  kind: 'from_field' | 'from_equation' | 'from_integration' | 'from_merged_histories' | 'from_extracted_entry' | 'xy' | 'from_table';
  fieldName?: string | null;
  componentNames?: string[] | null;
  regionType?: string | null;
  regionName?: string | null;
  selectionIds?: number[] | null;
  stepId?: number | null;
  incrementId?: number | null;
  outputNodeCoordinates?: string | null;
  complexResultType?: string | null;
  complexAngleDeg?: number | null;
  harmonic?: boolean;
  equation?: string | null;
  unit?: string | null;
  integralType?: string | null;
  integralResult?: string | null;
  deformationVariableName?: string | null;
  crossSection?: string | null;
  thickness?: number | null;
  sources?: HistorySourceRefView[] | null;
  source?: HistorySourceRefView | null;
  entryName?: string | null;
  xSource?: HistorySourceRefView | null;
  ySource?: HistorySourceRefView | null;
  dataPoints?: number[][] | null;
  yColumnNames?: string[] | null;
  xAxisUnit?: string | null;
  yAxisUnit?: string | null;
  filter1?: HistoryFilterDef | null;
  filter2?: HistoryFilterDef | null;
}

export interface DerivedHistoryStatusView {
  name: string;
  kind: string;
  valid: boolean;
  error: string | null;
  xAxisLabel: string;
  xAxisUnit: string;
  yAxisUnit: string;
  sampleCount: number;
  definition: DerivedHistoryDef;
}

export interface HistoryCommandRecordView {
  commandId: string;
  operation: string;
  targetName: string;
  newName: string | null;
  definition: DerivedHistoryDef | null;
  resultSetName: string | null;
  recordedUtc: string;
}

export interface ResultAnnotationDef {
  id: string;
  name: string;
  nodeId: number;
  text: string;
  visible: boolean;
  offset?: number[] | null;
}

export interface ResolvedAnnotationView {
  id: string;
  name: string;
  kind: string;
  nodeId: number;
  text: string;
  value: number;
  units: string;
  x: number;
  y: number;
  z: number;
  deformedX: number;
  deformedY: number;
  deformedZ: number;
  visible: boolean;
  offset?: number[] | null;
}

export interface ResultTransformationDef {
  name: string;
  kind: 'Symmetry' | 'LinearPattern' | 'CircularPattern';
  visible: boolean;
  point?: number[] | null;
  normal?: number[] | null;
  startPoint?: number[] | null;
  endPoint?: number[] | null;
  axisPoint1?: number[] | null;
  axisPoint2?: number[] | null;
  angleDeg?: number | null;
  numberOfItems?: number | null;
}

export interface TransformationMatrixView {
  name: string;
  kind: string;
  visible: boolean;
  matrices: number[][];
}

export interface SectionPlaneSettingsView {
  enabled: boolean;
  point: number[];
  normal: number[];
}

export interface ResultViewSettingsView {
  plotMode: 'ColorContours' | 'Deformed' | 'Undeformed';
  colorMap: 'CoolToWarm' | 'Rainbow' | 'Viridis' | 'Plasma' | 'Grayscale';
  legendAuto: boolean;
  legendMin: number | null;
  legendMax: number | null;
  legendSteps: number;
  showUndeformedOverlay: boolean;
  showMinMaxAnnotations: boolean;
  transformationsVisible: boolean;
  sectionPlane: SectionPlaneSettingsView | null;
}

export interface ComplexStatusView {
  hasComplex: boolean;
  activeType: string;
  angleDeg: number;
  availableTypes: string[];
}

export interface PostProcessingOverviewView {
  complex: ComplexStatusView;
  derivedFields: DerivedFieldStatusView[];
  derivedHistories: DerivedHistoryStatusView[];
  historyJournal: HistoryCommandRecordView[];
  annotations: ResultAnnotationDef[];
  transformations: TransformationMatrixView[];
  viewSettings: ResultViewSettingsView;
}

export interface ResultSetView {
  id: string;
  name: string;
  frdFileName: string;
  frdBytes: number;
  frdSha256: string;
  datFileName: string | null;
  datBytes: number;
  hasDat: boolean;
  source: string;
  revision: number;
  createdUtc: string;
  hasComplex: boolean;
  active: boolean;
}

export interface ResultFieldRef {
  name: string;
  component: string;
  step: number;
  increment: number;
  time: number;
}

export interface ExplodedViewResponse {
  active: boolean;
  method: string;
  scaleFactor: number;
  magnification: number;
  axes: string;
  offsets: Array<{ partName: string; dx: number; dy: number; dz: number }>;
}

export type AnimationMode = 'frames' | 'scale' | 'complex';

export interface AnimationStep {
  label: string;
  fieldIndex: number;
  scale: number;
  complexAngleDeg?: number;
}

export interface AnimationDiagnostics {
  playing: boolean;
  mode: AnimationMode;
  currentStep: number;
  totalSteps: number;
  fps: number;
  bounce: boolean;
  currentLabel: string;
}

// ============================================================================
// Pure testable helpers
// ============================================================================

const COLOR_MAP_STOPS: Record<string, Array<[number, [number, number, number]]>> = {
  CoolToWarm: [
    [0.0, [0.23, 0.30, 0.75]],
    [0.5, [0.95, 0.95, 0.95]],
    [1.0, [0.71, 0.02, 0.15]],
  ],
  Rainbow: [
    [0.0, [0, 0, 1]],
    [0.25, [0, 1, 1]],
    [0.5, [0, 1, 0]],
    [0.75, [1, 1, 0]],
    [1.0, [1, 0, 0]],
  ],
  Viridis: [
    [0.0, [0.267, 0.005, 0.329]],
    [0.25, [0.229, 0.322, 0.546]],
    [0.5, [0.128, 0.567, 0.551]],
    [0.75, [0.369, 0.789, 0.383]],
    [1.0, [0.993, 0.906, 0.144]],
  ],
  Plasma: [
    [0.0, [0.050, 0.030, 0.528]],
    [0.25, [0.494, 0.012, 0.658]],
    [0.5, [0.798, 0.280, 0.470]],
    [0.75, [0.973, 0.580, 0.254]],
    [1.0, [0.940, 0.975, 0.131]],
  ],
  Grayscale: [
    [0.0, [0.12, 0.12, 0.14]],
    [0.5, [0.55, 0.55, 0.57]],
    [1.0, [0.96, 0.96, 0.97]],
  ],
};

export function buildColorMapPalette(colorMapName: string, steps = 12): [number, number, number][] {
  const stops = COLOR_MAP_STOPS[colorMapName] ?? COLOR_MAP_STOPS['CoolToWarm']!;
  const n = Math.max(2, Math.min(64, Math.round(steps)));
  const out: [number, number, number][] = [];
  for (let i = 0; i < n; i++) {
    const t = n === 1 ? 0 : i / (n - 1);
    let left = stops[0]!;
    let right = stops[stops.length - 1]!;
    for (let s = 0; s < stops.length - 1; s++) {
      if (t >= stops[s]![0] && t <= stops[s + 1]![0]) {
        left = stops[s]!;
        right = stops[s + 1]!;
        break;
      }
    }
    const span = right[0] - left[0];
    const u = span > 1e-12 ? (t - left[0]) / span : 0;
    out.push([
      left[1][0] + u * (right[1][0] - left[1][0]),
      left[1][1] + u * (right[1][1] - left[1][1]),
      left[1][2] + u * (right[1][2] - left[1][2]),
    ]);
  }
  return out;
}

export function buildScalarLegendState(
  summary: FieldSummaryResponse,
  settings: ResultViewSettingsView,
  complexStatus?: ComplexStatusView | null,
): HostScalarLegendMessage {
  const minVal = !settings.legendAuto && settings.legendMin !== null ? settings.legendMin : summary.minimum;
  const maxVal = !settings.legendAuto && settings.legendMax !== null ? settings.legendMax : summary.maximum;
  const safeMin = Number.isFinite(minVal) ? minVal : 0;
  const safeMax = Number.isFinite(maxVal) && maxVal > safeMin ? maxVal : safeMin + 1;
  return {
    type: 'mustelem.scalar-legend.updated-v1',
    visible: settings.plotMode === 'ColorContours',
    fieldName: summary.field.name,
    componentName: summary.field.component,
    unit: summary.units || '/',
    minMaxType: settings.legendAuto ? 'Auto' : 'Custom range',
    numberFormat: 'G4',
    minimum: safeMin,
    maximum: safeMax,
    colors: buildColorMapPalette(settings.colorMap, settings.legendSteps || 12),
    drawBackground: true,
    drawBorder: true,
    complexComponent: complexStatus?.hasComplex
      ? (complexStatus.activeType === 'RealAtAngle' ? `Real @ ${complexStatus.angleDeg.toFixed(0)}°` : complexStatus.activeType)
      : '',
  };
}

export function parseTableRows(raw: string): number[][] {
  const lines = raw.split(/\r?\n/).map(l => l.trim()).filter(Boolean);
  if (lines.length === 0) throw new Error('Enter at least one X, Y data row.');
  const rows: number[][] = [];
  let expectedCols = -1;
  for (let i = 0; i < lines.length; i++) {
    const parts = lines[i]!.split(/[,\t;\s]+/).map(s => s.trim()).filter(Boolean);
    const nums = parts.map(Number);
    if (nums.length < 2 || nums.some(n => !Number.isFinite(n))) {
      throw new Error(`Row ${i + 1} must contain finite X and Y numeric values.`);
    }
    if (expectedCols < 0) expectedCols = nums.length;
    else if (nums.length !== expectedCols) {
      throw new Error(`Row ${i + 1} has ${nums.length} columns; expected ${expectedCols}.`);
    }
    rows.push(nums);
  }
  return rows;
}

export function parseLimitMap(raw: string, basedOn: string): Record<string, number> {
  const trimmed = raw.trim();
  if (!trimmed) throw new Error('Enter at least one positive limit value.');
  if (basedOn === 'AllElements') {
    const single = Number(trimmed);
    if (Number.isFinite(single) && single > 0) return { 'All elements': single };
  }
  const map: Record<string, number> = {};
  for (const line of trimmed.split(/\r?\n/).map(l => l.trim()).filter(Boolean)) {
    const sep = line.includes('=') ? '=' : line.includes(':') ? ':' : null;
    if (!sep) throw new Error(`Limit row "${line}" must use "Name = Value" format.`);
    const idx = line.indexOf(sep);
    const key = line.slice(0, idx).trim();
    const val = Number(line.slice(idx + 1).trim());
    if (!key || !Number.isFinite(val) || val <= 0) {
      throw new Error(`Limit for "${key || '?'}" must be a positive finite number.`);
    }
    map[key] = val;
  }
  if (Object.keys(map).length === 0) throw new Error('Enter at least one limit entry.');
  return map;
}

export function computeSectionPlaneFromSlider(
  bounds: readonly [number, number, number, number, number, number],
  axis: 'X' | 'Y' | 'Z',
  fraction: number,
  invert: boolean,
): { point: [number, number, number]; normal: [number, number, number] } {
  const f = Math.max(0.01, Math.min(0.99, fraction));
  const cx = 0.5 * (bounds[0] + bounds[1]);
  const cy = 0.5 * (bounds[2] + bounds[3]);
  const cz = 0.5 * (bounds[4] + bounds[5]);
  const sign = invert ? -1 : 1;
  if (axis === 'X') return { point: [bounds[0] + f * (bounds[1] - bounds[0]), cy, cz], normal: [sign, 0, 0] };
  if (axis === 'Y') return { point: [cx, bounds[2] + f * (bounds[3] - bounds[2]), cz], normal: [0, sign, 0] };
  return { point: [cx, cy, bounds[4] + f * (bounds[5] - bounds[4])], normal: [0, 0, sign] };
}

export function buildAnimationSchedule(
  fields: readonly ResultFieldRef[],
  selectedFieldIndex: number,
  mode: AnimationMode,
  baseScale: number,
  stepCount = 8,
): AnimationStep[] {
  if (selectedFieldIndex < 0 || selectedFieldIndex >= fields.length) return [];
  const active = fields[selectedFieldIndex]!;
  if (mode === 'frames') {
    const matches = fields
      .map((f, index) => ({ f, index }))
      .filter(({ f }) => f.name === active.name && f.component === active.component)
      .sort((a, b) => a.f.step - b.f.step || a.f.increment - b.f.increment);
    return matches.map(({ f, index }) => ({
      label: `Step ${f.step}.${f.increment} (t=${formatMetric(f.time)})`,
      fieldIndex: index,
      scale: baseScale,
    }));
  }
  if (mode === 'complex') {
    const n = Math.max(4, Math.min(36, Math.round(stepCount)));
    return Array.from({ length: n }, (_, i) => {
      const angle = Math.round((360 * i) / n);
      return {
        label: `Phase ${angle}°`,
        fieldIndex: selectedFieldIndex,
        scale: baseScale,
        complexAngleDeg: angle,
      };
    });
  }
  // Scale sweep (0 -> baseScale, or harmonic sine if baseScale != 0)
  const target = baseScale === 0 ? 1 : baseScale;
  const n = Math.max(4, Math.min(24, Math.round(stepCount)));
  return Array.from({ length: n }, (_, i) => {
    const frac = i / (n - 1);
    const s = target * frac;
    return {
      label: `Scale ${formatMetric(s)}×`,
      fieldIndex: selectedFieldIndex,
      scale: s,
    };
  });
}

export function toHostAnnotations(items: readonly ResolvedAnnotationView[]): HostAnnotation[] {
  return items.map((item) => ({
    name: item.id,
    text: item.text,
    anchorPoint: [item.deformedX, item.deformedY, item.deformedZ],
    offset: [item.offset?.[0] ?? 16, item.offset?.[1] ?? -18],
    visible: item.visible,
    drawBackground: true,
    drawBorder: true,
  }));
}

export function validateCaptureOptions(transparent: boolean, magnification: number): { transparent: boolean; magnification: number } {
  if (!Number.isInteger(magnification) || magnification < 1 || magnification > 4) {
    throw new Error('PNG capture magnification must be an integer between 1 and 4.');
  }
  return { transparent: Boolean(transparent), magnification };
}

// ============================================================================
// Interactive Controller wired into Results Explorer
// ============================================================================

export interface AdvancedPostHost {
  api(path: string, init?: RequestInit): Promise<Response>;
  run(action: () => Promise<void>): Promise<void>;
  refresh(): Promise<void>;
  displayScene(override?: { fieldIndex?: number; scale?: number; silent?: boolean }): Promise<void>;
  openHistorySeries(series: HistorySeriesSummary): Promise<void>;
  setStatus(message: string): void;
  getState(): {
    hasProject: boolean;
    readOnly: boolean;
    revision: number;
    fields: ResultFieldRef[];
    resultSets: ResultSetView[];
    postProcessing: PostProcessingOverviewView | null;
    coordinateSystems: Array<{ name: string }>;
    nodeSets: Array<{ name: string }>;
    elementSets: Array<{ name: string }>;
    surfaces: Array<{ name: string }>;
    parts: Array<{ name: string }>;
  };
  getSelectedFieldIndex(): number | null;
  setSelectedFieldIndex(index: number): void;
  getDeformationScale(): number;
  setDeformationScale(scale: number): void;
  getLastSummary(): FieldSummaryResponse | null;
  getLastProbe(): NodeProbeResponse | null;
  getHistoryCatalog(): HistoryResultCatalog | null;
  refreshHistories(): Promise<void>;
  getSceneBounds(): [number, number, number, number, number, number] | null;
  applyViewPresentation(settings: ResultViewSettingsView, summary: FieldSummaryResponse | null, complex: ComplexStatusView | null): void;
  applySectionPlane(point: [number, number, number] | null, normal: [number, number, number] | null): void;
  applyExplodedOffsets(offsets: ReadonlyMap<string, [number, number, number]>, animate: boolean): Promise<void>;
  clearExplodedOffsets(): void;
  applyTransformations(matrices: number[][], visible: boolean): void;
  applyAnnotations(annotations: HostAnnotation[]): void;
  setPartVisibility?(partName: string, visible: boolean): void;
  capturePng(transparent: boolean, magnification: number): Promise<{ blob: Blob; width: number; height: number; transparent: boolean }>;
}

export interface AdvancedPostController {
  sync(): void;
  syncSceneOverlays(): Promise<void>;
  stopAnimation(): void;
  getAnimationDiagnostics(): AnimationDiagnostics;
  getCompositeLayers(): CompositeLayersView | null;
  setLastProbedNode(nodeId: number): void;
}

function el<K extends keyof HTMLElementTagNameMap>(tag: K, className?: string, text?: string): HTMLElementTagNameMap[K] {
  const node = document.createElement(tag);
  if (className) node.className = className;
  if (text !== undefined) node.textContent = text;
  return node;
}

export function createAdvancedPostController(root: HTMLElement, host: AdvancedPostHost): AdvancedPostController {
  let animTimer: number | null = null;
  let animPlaying = false;
  let animMode: AnimationMode = 'frames';
  let animFps = 4;
  let animBounce = true;
  let animStepIndex = 0;
  let animDirection = 1;
  let animSteps: AnimationStep[] = [];
  let animBusy = false;
  let lastProbedNodeId: number | null = null;
  let lastSectionAxis: 'X' | 'Y' | 'Z' = 'X';
  let lastSectionFraction = 0.5;
  let lastSectionInvert = false;
  let lastSectionActive = false;

  const stopAnimation = () => {
    animPlaying = false;
    if (animTimer !== null) {
      window.clearInterval(animTimer);
      animTimer = null;
    }
    const playBtn = root.querySelector<HTMLButtonElement>('#m09-anim-play');
    if (playBtn) playBtn.textContent = 'Play';
  };

  const applyAnimationStep = async (index: number) => {
    if (!animSteps.length) return;
    animStepIndex = ((index % animSteps.length) + animSteps.length) % animSteps.length;
    const step = animSteps[animStepIndex]!;
    const labelEl = root.querySelector<HTMLElement>('#m09-anim-status');
    if (labelEl) labelEl.textContent = `${animStepIndex + 1} / ${animSteps.length} · ${step.label}`;
    if (step.complexAngleDeg !== undefined) {
      await host.api('/api/workspace/results/complex', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ type: 'RealAtAngle', angleDeg: step.complexAngleDeg }),
      });
    }
    host.setSelectedFieldIndex(step.fieldIndex);
    host.setDeformationScale(step.scale);
    await host.displayScene({ fieldIndex: step.fieldIndex, scale: step.scale, silent: true });
    await syncSceneOverlays();
  };

  const syncSceneOverlays = async () => {
    const st = host.getState();
    const post = st.postProcessing;
    if (!post || !st.hasProject || st.readOnly) return;

    // 1. Transformations
    const activeMatrices = post.transformations
      .filter(t => t.visible)
      .flatMap(t => t.matrices);
    host.applyTransformations(activeMatrices, post.viewSettings.transformationsVisible);

    // 2. Section plane
    if (post.viewSettings.sectionPlane?.enabled && post.viewSettings.sectionPlane.point.length === 3 && post.viewSettings.sectionPlane.normal.length === 3) {
      lastSectionActive = true;
      host.applySectionPlane(
        [post.viewSettings.sectionPlane.point[0]!, post.viewSettings.sectionPlane.point[1]!, post.viewSettings.sectionPlane.point[2]!],
        [post.viewSettings.sectionPlane.normal[0]!, post.viewSettings.sectionPlane.normal[1]!, post.viewSettings.sectionPlane.normal[2]!],
      );
    } else if (!lastSectionActive) {
      host.applySectionPlane(null, null);
    }

    // 3. View mode, color map, legend & undeformed overlay
    const summary = host.getLastSummary();
    host.applyViewPresentation(post.viewSettings, summary, post.complex);

    // 4. Annotations (Min/Max + persistent user node callouts)
    const fieldIdx = host.getSelectedFieldIndex();
    if (fieldIdx !== null && (post.viewSettings.showMinMaxAnnotations || post.annotations.some(a => a.visible))) {
      try {
        const params = new URLSearchParams({ field: String(fieldIdx), scale: String(host.getDeformationScale()) });
        const resp = await host.api('/api/workspace/results/annotations?' + params.toString());
        const data = await resp.json() as { annotations: ResolvedAnnotationView[] };
        host.applyAnnotations(toHostAnnotations(data.annotations));
      } catch {
        host.applyAnnotations([]);
      }
    } else {
      host.applyAnnotations([]);
    }
  };

  // Build static collapsible cards inside root
  const buildCard = (id: string, title: string, open = false): { details: HTMLDetailsElement; body: HTMLDivElement } => {
    const details = el('details', 'm09-card');
    details.id = id;
    details.open = open;
    const summary = el('summary', 'm09-card-summary', title);
    const body = el('div', 'm09-card-body');
    details.append(summary, body);
    return { details, body };
  };

  // --- Card 1: Result Sets ---
  const resultSetsCard = buildCard('m09-result-sets-card', 'Result sets & complex mode', true);
  const resultSetsList = el('div', 'm09-list');
  resultSetsList.id = 'm09-result-sets-list';
  const addSetLabel = el('label', 'm09-file-btn');
  addSetLabel.textContent = '+ Add result set (.frd)';
  const addSetInput = el('input');
  addSetInput.id = 'm09-add-result-set-file';
  addSetInput.type = 'file';
  addSetInput.accept = '.frd';
  addSetLabel.append(addSetInput);
  addSetInput.onchange = () => {
    const file = addSetInput.files?.[0];
    if (!file) return;
    void host.run(async () => {
      try {
        host.setStatus(`Uploading result set ${file.name}…`);
        await host.api('/api/workspace/results/sets', {
          method: 'POST',
          headers: {
            'Content-Type': 'application/octet-stream',
            'X-File-Name': encodeURIComponent(file.name),
            'X-Result-Set-Name': encodeURIComponent(file.name.replace(/\.frd$/i, '')),
          },
          body: file,
        });
        await host.refresh();
        host.setSelectedFieldIndex(0);
        await host.displayScene({ fieldIndex: 0 });
        host.setStatus(`Result set "${file.name}" added and activated.`);
      } finally { addSetInput.value = ''; }
    });
  };

  const complexBox = el('div', 'm09-subbox');
  complexBox.id = 'm09-complex-bar';
  complexBox.hidden = true;
  const complexTitle = el('div', 'm09-subtitle', 'Complex result component');
  const complexSelect = el('select');
  complexSelect.id = 'm09-complex-type';
  for (const t of ['Real', 'Imaginary', 'Magnitude', 'Phase', 'RealAtAngle', 'Max', 'Min']) {
    const opt = el('option', undefined, t);
    opt.value = t;
    complexSelect.append(opt);
  }
  const complexAngleRow = el('div', 'm09-inline-row');
  const complexAngleInput = el('input');
  complexAngleInput.id = 'm09-complex-angle';
  complexAngleInput.type = 'number';
  complexAngleInput.min = '0';
  complexAngleInput.max = '360';
  complexAngleInput.step = '5';
  complexAngleInput.value = '0';
  const complexApplyBtn = el('button', 'm09-btn', 'Apply');
  complexApplyBtn.id = 'm09-complex-apply';
  complexApplyBtn.type = 'button';
  complexApplyBtn.onclick = () => void host.run(async () => {
    await host.api('/api/workspace/results/complex', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ type: complexSelect.value, angleDeg: Number(complexAngleInput.value) || 0 }),
    });
    await host.refresh();
    await host.displayScene();
    host.setStatus(`Complex component set to ${complexSelect.value}.`);
  });
  complexAngleRow.append(el('span', 'm09-mini-label', 'Angle (°)'), complexAngleInput, complexApplyBtn);
  complexBox.append(complexTitle, complexSelect, complexAngleRow);
  resultSetsCard.body.append(resultSetsList, addSetLabel, complexBox);

  // --- Card 2: Plot Style, Legend & PNG Capture ---
  const presCard = buildCard('m09-presentation-card', 'Plot style, legend & capture', false);
  const plotModeSel = el('select');
  plotModeSel.id = 'm09-plot-mode';
  for (const m of ['ColorContours', 'Deformed', 'Undeformed']) {
    const o = el('option', undefined, m); o.value = m; plotModeSel.append(o);
  }
  const colorMapSel = el('select');
  colorMapSel.id = 'm09-color-map';
  for (const cm of ['CoolToWarm', 'Rainbow', 'Viridis', 'Plasma', 'Grayscale']) {
    const o = el('option', undefined, cm); o.value = cm; colorMapSel.append(o);
  }
  const legendAutoChk = el('input');
  legendAutoChk.id = 'm09-legend-auto';
  legendAutoChk.type = 'checkbox';
  legendAutoChk.checked = true;
  const legendMinIn = el('input');
  legendMinIn.id = 'm09-legend-min';
  legendMinIn.type = 'number';
  legendMinIn.step = 'any';
  legendMinIn.placeholder = 'Min';
  const legendMaxIn = el('input');
  legendMaxIn.id = 'm09-legend-max';
  legendMaxIn.type = 'number';
  legendMaxIn.step = 'any';
  legendMaxIn.placeholder = 'Max';
  const undeformedChk = el('input');
  undeformedChk.id = 'm09-undeformed-overlay';
  undeformedChk.type = 'checkbox';
  const minMaxChk = el('input');
  minMaxChk.id = 'm09-show-minmax';
  minMaxChk.type = 'checkbox';

  const applyViewSettings = async () => {
    const current = host.getState().postProcessing?.viewSettings;
    const auto = legendAutoChk.checked;
    const payload: ResultViewSettingsView = {
      plotMode: plotModeSel.value as ResultViewSettingsView['plotMode'],
      colorMap: colorMapSel.value as ResultViewSettingsView['colorMap'],
      legendAuto: auto,
      legendMin: auto ? null : Number(legendMinIn.value),
      legendMax: auto ? null : Number(legendMaxIn.value),
      legendSteps: current?.legendSteps ?? 12,
      showUndeformedOverlay: undeformedChk.checked,
      showMinMaxAnnotations: minMaxChk.checked,
      transformationsVisible: current?.transformationsVisible ?? true,
      sectionPlane: current?.sectionPlane ?? null,
    };
    await host.api('/api/workspace/results/view-settings', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(payload),
    });
    await host.refresh();
    if (payload.plotMode === 'Undeformed' && host.getDeformationScale() !== 0) {
      host.setDeformationScale(0);
      await host.displayScene({ scale: 0 });
    } else {
      await syncSceneOverlays();
    }
    host.setStatus(`Updated display: ${payload.plotMode} · ${payload.colorMap}.`);
  };

  const applyViewBtn = el('button', 'm09-btn primary', 'Apply view settings');
  applyViewBtn.id = 'm09-apply-view-btn';
  applyViewBtn.type = 'button';
  applyViewBtn.onclick = () => void host.run(applyViewSettings);

  const exportFieldBtn = el('button', 'm09-btn', 'Export active field CSV');
  exportFieldBtn.id = 'm09-export-field-csv';
  exportFieldBtn.type = 'button';
  exportFieldBtn.onclick = () => void host.run(async () => {
    const idx = host.getSelectedFieldIndex();
    const fields = host.getState().fields;
    if (idx === null || !fields[idx]) throw new Error('Display a result field first.');
    const f = fields[idx]!;
    const params = new URLSearchParams({ field: f.name, step: String(f.step), increment: String(f.increment), delimiter: 'comma' });
    const resp = await host.api('/api/workspace/results/field-export?' + params.toString());
    const url = URL.createObjectURL(await resp.blob());
    const a = document.createElement('a');
    a.href = url;
    a.download = `${f.name}-s${f.step}-i${f.increment}.csv`;
    document.body.append(a); a.click(); a.remove();
    setTimeout(() => URL.revokeObjectURL(url), 60000);
    host.setStatus(`Exported field ${f.name} CSV.`);
  });

  const pngRow = el('div', 'm09-inline-row');
  const pngTransChk = el('input');
  pngTransChk.id = 'm09-png-transparent';
  pngTransChk.type = 'checkbox';
  const pngMagSel = el('select');
  pngMagSel.id = 'm09-png-mag';
  for (const mag of [1, 2, 3, 4]) {
    const o = el('option', undefined, `${mag}×`); o.value = String(mag); pngMagSel.append(o);
  }
  const pngBtn = el('button', 'm09-btn', 'Save PNG');
  pngBtn.id = 'm09-capture-png-btn';
  pngBtn.type = 'button';
  pngBtn.onclick = () => void host.run(async () => {
    const opts = validateCaptureOptions(pngTransChk.checked, Number(pngMagSel.value));
    const cap = await host.capturePng(opts.transparent, opts.magnification);
    const url = URL.createObjectURL(cap.blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = `viewport-${cap.width}x${cap.height}${cap.transparent ? '-alpha' : ''}.png`;
    document.body.append(a); a.click(); a.remove();
    setTimeout(() => URL.revokeObjectURL(url), 60000);
    host.setStatus(`Captured viewport PNG (${cap.width}×${cap.height}${cap.transparent ? ', transparent' : ''}).`);
  });
  const pngTransLabel = el('label', 'm09-check');
  pngTransLabel.append(pngTransChk, document.createTextNode('Alpha'));
  pngRow.append(pngTransLabel, pngMagSel, pngBtn);

  const mkField = (labelText: string, control: HTMLElement) => {
    const l = el('label', 'field');
    l.append(document.createTextNode(labelText), control);
    return l;
  };
  const mkCheck = (chk: HTMLInputElement, labelText: string) => {
    const l = el('label', 'm09-check');
    l.append(chk, document.createTextNode(labelText));
    return l;
  };
  const legendRangeRow = el('div', 'm09-inline-row');
  legendRangeRow.append(legendMinIn, legendMaxIn);
  presCard.body.append(
    mkField('Plot mode', plotModeSel),
    mkField('Color map', colorMapSel),
    mkCheck(legendAutoChk, 'Auto legend range (display-only)'),
    legendRangeRow,
    mkCheck(undeformedChk, 'Undeformed wireframe ghost'),
    mkCheck(minMaxChk, 'Show Min / Max 3D callouts'),
    applyViewBtn,
    exportFieldBtn,
    el('div', 'm09-subtitle', 'Viewport capture'),
    pngRow,
  );

  // --- Card 3: Section Cut, Exploded View & Result Transformations ---
  const geomCard = buildCard('m09-geometry-views-card', 'Section cut, explode & transforms', false);
  const secAxisSel = el('select');
  secAxisSel.id = 'm09-section-axis';
  for (const ax of ['X', 'Y', 'Z']) { const o = el('option', undefined, ax); o.value = ax; secAxisSel.append(o); }
  const secSlider = el('input');
  secSlider.id = 'm09-section-pos';
  secSlider.type = 'range';
  secSlider.min = '5';
  secSlider.max = '95';
  secSlider.value = '50';
  const secInvertChk = el('input');
  secInvertChk.id = 'm09-section-invert';
  secInvertChk.type = 'checkbox';
  const secApplyBtn = el('button', 'm09-btn primary', 'Apply cut');
  secApplyBtn.id = 'm09-section-apply';
  secApplyBtn.type = 'button';
  const secClearBtn = el('button', 'm09-btn', 'Clear');
  secClearBtn.id = 'm09-section-clear';
  secClearBtn.type = 'button';

  const applySectionNow = async (persist: boolean) => {
    const bounds = host.getSceneBounds();
    if (!bounds) throw new Error('Display a scene before cutting.');
    lastSectionAxis = secAxisSel.value as 'X' | 'Y' | 'Z';
    lastSectionFraction = Number(secSlider.value) / 100;
    lastSectionInvert = secInvertChk.checked;
    lastSectionActive = true;
    const plane = computeSectionPlaneFromSlider(bounds, lastSectionAxis, lastSectionFraction, lastSectionInvert);
    host.applySectionPlane(plane.point, plane.normal);
    if (persist) {
      const cur = host.getState().postProcessing?.viewSettings;
      if (cur) {
        await host.api('/api/workspace/results/view-settings', {
          method: 'POST',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({ ...cur, sectionPlane: { enabled: true, point: plane.point, normal: plane.normal } }),
        });
      }
      host.setStatus(`Section cut active along ${lastSectionAxis} at ${secSlider.value}%.`);
    }
  };
  secApplyBtn.onclick = () => void host.run(() => applySectionNow(true));
  secSlider.oninput = () => { if (lastSectionActive) void applySectionNow(false); };
  secClearBtn.onclick = () => void host.run(async () => {
    lastSectionActive = false;
    host.applySectionPlane(null, null);
    const cur = host.getState().postProcessing?.viewSettings;
    if (cur) {
      await host.api('/api/workspace/results/view-settings', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ ...cur, sectionPlane: null }),
      });
    }
    host.setStatus('Section cut cleared.');
  });
  const secRow = el('div', 'm09-inline-row');
  secRow.append(secAxisSel, mkCheck(secInvertChk, 'Flip'), secApplyBtn, secClearBtn);

  // Exploded view controls
  const expMethodSel = el('select');
  expMethodSel.id = 'm09-explode-method';
  for (const m of ['AssemblyCenter', 'Disassembly', 'CenterPoint']) { const o = el('option', undefined, m); o.value = m; expMethodSel.append(o); }
  const expScaleIn = el('input');
  expScaleIn.id = 'm09-explode-scale';
  expScaleIn.type = 'number'; expScaleIn.min = '0'; expScaleIn.max = '1'; expScaleIn.step = '0.1'; expScaleIn.value = '1';
  const expMagIn = el('input');
  expMagIn.id = 'm09-explode-mag';
  expMagIn.type = 'number'; expMagIn.min = '1'; expMagIn.max = '25'; expMagIn.step = '0.5'; expMagIn.value = '2.5';
  const expAxesSel = el('select');
  expAxesSel.id = 'm09-explode-axes';
  for (const ax of ['XYZ', 'X', 'Y', 'Z', 'XY', 'XZ', 'YZ']) { const o = el('option', undefined, ax); o.value = ax; expAxesSel.append(o); }
  const expCenterIn = el('input');
  expCenterIn.id = 'm09-explode-center';
  expCenterIn.placeholder = '0, 0, 0';
  expCenterIn.hidden = true;
  expMethodSel.onchange = () => { expCenterIn.hidden = expMethodSel.value !== 'CenterPoint'; };
  const expApplyBtn = el('button', 'm09-btn primary', 'Explode');
  expApplyBtn.id = 'm09-explode-apply';
  expApplyBtn.type = 'button';
  const expResetBtn = el('button', 'm09-btn', 'Reset');
  expResetBtn.id = 'm09-explode-reset';
  expResetBtn.type = 'button';
  expApplyBtn.onclick = () => void host.run(async () => {
    const body: Record<string, unknown> = {
      method: expMethodSel.value,
      scaleFactor: Number(expScaleIn.value),
      magnification: Number(expMagIn.value),
      axes: expAxesSel.value,
    };
    if (expMethodSel.value === 'CenterPoint') {
      body.center = (expCenterIn.value || '0,0,0').split(',').map(s => Number(s.trim()));
    }
    const resp = await host.api('/api/workspace/results/exploded-view', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(body),
    });
    const result = await resp.json() as ExplodedViewResponse;
    const map = new Map<string, [number, number, number]>();
    for (const o of result.offsets) map.set(o.partName, [o.dx, o.dy, o.dz]);
    await host.applyExplodedOffsets(map, false);
    host.setStatus(`Exploded view applied (${result.method}, ${result.offsets.length} part${result.offsets.length === 1 ? '' : 's'}).`);
  });
  expResetBtn.onclick = () => {
    host.clearExplodedOffsets();
    host.setStatus('Exploded view reset.');
  };
  const expRow1 = el('div', 'm09-inline-row');
  expRow1.append(expMethodSel, expAxesSel);
  const expRow2 = el('div', 'm09-inline-row');
  expRow2.append(el('span', 'm09-mini-label', 'Scale'), expScaleIn, el('span', 'm09-mini-label', 'Mag'), expMagIn);
  const expRow3 = el('div', 'm09-inline-row');
  expRow3.append(expApplyBtn, expResetBtn);

  // Result Transformations (Symmetry / LinearPattern / CircularPattern)
  const tfList = el('div', 'm09-list');
  tfList.id = 'm09-transforms-list';
  const tfNameIn = el('input');
  tfNameIn.id = 'm09-tf-name';
  tfNameIn.placeholder = 'Symmetry-X';
  const tfKindSel = el('select');
  tfKindSel.id = 'm09-tf-kind';
  for (const k of ['Symmetry', 'LinearPattern', 'CircularPattern']) { const o = el('option', undefined, k); o.value = k; tfKindSel.append(o); }
  const tfP1In = el('input');
  tfP1In.id = 'm09-tf-p1';
  tfP1In.value = '0, 0, 0';
  const tfP2In = el('input');
  tfP2In.id = 'm09-tf-p2';
  tfP2In.value = '1, 0, 0';
  const tfCountIn = el('input');
  tfCountIn.id = 'm09-tf-count';
  tfCountIn.type = 'number'; tfCountIn.min = '2'; tfCountIn.max = '64'; tfCountIn.value = '3';
  const tfAngleIn = el('input');
  tfAngleIn.id = 'm09-tf-angle';
  tfAngleIn.type = 'number'; tfAngleIn.value = '90';
  const tfAddBtn = el('button', 'm09-btn primary', 'Add transform');
  tfAddBtn.id = 'm09-tf-add';
  tfAddBtn.type = 'button';
  tfAddBtn.onclick = () => void host.run(async () => {
    const p1 = tfP1In.value.split(',').map(s => Number(s.trim()));
    const p2 = tfP2In.value.split(',').map(s => Number(s.trim()));
    const kind = tfKindSel.value as ResultTransformationDef['kind'];
    const name = tfNameIn.value.trim() || `${kind}-1`;
    const payload: ResultTransformationDef = kind === 'Symmetry'
      ? { name, kind, visible: true, point: p1, normal: p2 }
      : kind === 'LinearPattern'
        ? { name, kind, visible: true, startPoint: p1, endPoint: p2, numberOfItems: Number(tfCountIn.value) || 2 }
        : { name, kind, visible: true, axisPoint1: p1, axisPoint2: p2, angleDeg: Number(tfAngleIn.value) || 90, numberOfItems: Number(tfCountIn.value) || 3 };
    await host.api('/api/workspace/results/transformations', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(payload),
    });
    tfNameIn.value = '';
    await host.refresh();
    await syncSceneOverlays();
    host.setStatus(`Added ${kind} transformation "${name}".`);
  });
  const tfRow1 = el('div', 'm09-inline-row');
  tfRow1.append(tfNameIn, tfKindSel);
  const tfRow2 = el('div', 'm09-inline-row');
  tfRow2.append(el('span', 'm09-mini-label', 'P1'), tfP1In, el('span', 'm09-mini-label', 'N/P2'), tfP2In);
  const tfRow3 = el('div', 'm09-inline-row');
  tfRow3.append(el('span', 'm09-mini-label', 'N'), tfCountIn, el('span', 'm09-mini-label', 'Deg'), tfAngleIn, tfAddBtn);

  geomCard.body.append(
    el('div', 'm09-subtitle', 'Section cut plane'),
    secRow, secSlider,
    el('div', 'm09-subtitle', 'Exploded view'),
    expRow1, expCenterIn, expRow2, expRow3,
    el('div', 'm09-subtitle', 'Result transformations (Symmetry / Pattern)'),
    tfList, tfRow1, tfRow2, tfRow3,
  );

  // --- Card 4: Animation Player ---
  const animCard = buildCard('m09-animation-card', 'Animation player', false);
  const animModeSel = el('select');
  animModeSel.id = 'm09-anim-mode';
  for (const [val, label] of [['frames', 'Increment frames'], ['scale', 'Scale sweep'], ['complex', 'Complex phase (0–360°)']] as const) {
    const o = el('option', undefined, label); o.value = val; animModeSel.append(o);
  }
  const animFpsSel = el('select');
  animFpsSel.id = 'm09-anim-fps';
  for (const fps of [2, 4, 8]) {
    const o = el('option', undefined, `${fps} fps`); o.value = String(fps); if (fps === 4) o.selected = true; animFpsSel.append(o);
  }
  const animBounceChk = el('input');
  animBounceChk.id = 'm09-anim-bounce';
  animBounceChk.type = 'checkbox';
  animBounceChk.checked = true;
  const animPrevBtn = el('button', 'm09-btn', '◀');
  animPrevBtn.id = 'm09-anim-prev'; animPrevBtn.type = 'button';
  const animPlayBtn = el('button', 'm09-btn primary', 'Play');
  animPlayBtn.id = 'm09-anim-play'; animPlayBtn.type = 'button';
  const animNextBtn = el('button', 'm09-btn', '▶');
  animNextBtn.id = 'm09-anim-next'; animNextBtn.type = 'button';
  const animStatus = el('div', 'hint', 'Ready to animate active field.');
  animStatus.id = 'm09-anim-status';

  const rebuildSchedule = () => {
    animMode = animModeSel.value as AnimationMode;
    animFps = Number(animFpsSel.value) || 4;
    animBounce = animBounceChk.checked;
    const idx = host.getSelectedFieldIndex() ?? 0;
    animSteps = buildAnimationSchedule(host.getState().fields, idx, animMode, host.getDeformationScale(), 8);
    if (animStepIndex >= animSteps.length) animStepIndex = 0;
  };
  animPrevBtn.onclick = () => void host.run(async () => {
    stopAnimation(); rebuildSchedule();
    await applyAnimationStep(animStepIndex - 1);
  });
  animNextBtn.onclick = () => void host.run(async () => {
    stopAnimation(); rebuildSchedule();
    await applyAnimationStep(animStepIndex + 1);
  });
  animPlayBtn.onclick = () => {
    if (animPlaying) { stopAnimation(); return; }
    rebuildSchedule();
    if (animSteps.length === 0) return;
    animPlaying = true;
    animDirection = 1;
    animPlayBtn.textContent = 'Pause';
    animTimer = window.setInterval(() => {
      if (animBusy || !animPlaying) return;
      animBusy = true;
      let next = animStepIndex + animDirection;
      if (next >= animSteps.length) {
        if (animBounce && animSteps.length > 1) { animDirection = -1; next = animSteps.length - 2; }
        else next = 0;
      } else if (next < 0) {
        animDirection = 1; next = animSteps.length > 1 ? 1 : 0;
      }
      void applyAnimationStep(next).finally(() => { animBusy = false; });
    }, Math.round(1000 / Math.max(1, animFps)));
  };
  const animCtrlRow = el('div', 'm09-inline-row');
  animCtrlRow.append(animPrevBtn, animPlayBtn, animNextBtn, animFpsSel);
  animCard.body.append(mkField('Mode', animModeSel), mkCheck(animBounceChk, 'Bounce (ping-pong)'), animCtrlRow, animStatus);

  // --- Card 5: Derived Field Outputs (M09-T01) ---
  const dfCard = buildCard('m09-derived-fields-card', 'Derived field outputs', false);
  const dfList = el('div', 'm09-list');
  dfList.id = 'm09-derived-fields-list';
  const dfForm = el('form', 'm09-subform');
  dfForm.id = 'm09-df-form';
  const dfNameIn = el('input'); dfNameIn.id = 'm09-df-name'; dfNameIn.placeholder = 'NormStress'; dfNameIn.required = true;
  const dfKindSel = el('select'); dfKindSel.id = 'm09-df-kind';
  for (const [v, t] of [
    ['equation', 'Equation'],
    ['limit', 'Limit (Ratio / SF)'],
    ['envelope', 'Envelope (Max/Min/Avg)'],
    ['coordinate_system_transform', 'CS Transform'],
    ['material_axes', 'Ply Stresses (Material Axes)'],
    ['shell_plane_stress', 'Shell Plane Stress & Angle'],
    ['composite_failure', 'Composite Failure (MaxStress / Tsai-Hill / Tsai-Wu / Hashin)'],
  ] as const) {
    const o = el('option', undefined, t); o.value = v; dfKindSel.append(o);
  }
  const dfSourceFieldIn = el('input'); dfSourceFieldIn.id = 'm09-df-field'; dfSourceFieldIn.value = 'STRESS';
  const dfSourceCompIn = el('input'); dfSourceCompIn.id = 'm09-df-comp'; dfSourceCompIn.value = 'MISES';
  const dfEquationIn = el('input'); dfEquationIn.id = 'm09-df-equation'; dfEquationIn.value = '=STRESS.MISES / 235.0';
  const dfUnitIn = el('input'); dfUnitIn.id = 'm09-df-unit'; dfUnitIn.value = '/';
  const dfBasedOnSel = el('select'); dfBasedOnSel.id = 'm09-df-based-on';
  for (const b of ['AllElements', 'Parts', 'ElementSets']) { const o = el('option', undefined, b); o.value = b; dfBasedOnSel.append(o); }
  const dfLimitsIn = el('textarea'); dfLimitsIn.id = 'm09-df-limits'; dfLimitsIn.rows = 2; dfLimitsIn.value = 'All elements = 235';
  const dfCsSel = el('select'); dfCsSel.id = 'm09-df-cs';
  const dfCriterionSel = el('select'); dfCriterionSel.id = 'm09-df-criterion';
  for (const c of ['MaxStress', 'TsaiHill', 'TsaiWu', 'Hashin'] as const) {
    const o = el('option', undefined, c); o.value = c; dfCriterionSel.append(o);
  }
  dfCriterionSel.value = 'TsaiWu';
  const dfFilterSel = el('select'); dfFilterSel.id = 'm09-df-filter1';
  for (const f of ['None', 'Median', 'Average', 'Smooth']) { const o = el('option', undefined, f); o.value = f; dfFilterSel.append(o); }
  const dfFilterSrcSel = el('select'); dfFilterSrcSel.id = 'm09-df-filter1-src';
  for (const s of ['AllNodes', 'SurfaceNodes']) { const o = el('option', undefined, s); o.value = s; dfFilterSrcSel.append(o); }

  const dfEqWrap = el('div'); dfEqWrap.append(mkField('Equation', dfEquationIn), mkField('Unit', dfUnitIn));
  const dfSrcWrap = el('div'); dfSrcWrap.append(mkField('Source field', dfSourceFieldIn), mkField('Source component', dfSourceCompIn));
  const dfLimitWrap = el('div'); dfLimitWrap.append(mkField('Based on', dfBasedOnSel), mkField('Limits (Name = Value)', dfLimitsIn));
  const dfCsWrap = el('div'); dfCsWrap.append(mkField('Local coordinate system', dfCsSel));
  const dfCritWrap = el('div'); dfCritWrap.append(mkField('Failure criterion', dfCriterionSel));
  const syncDfVisibility = () => {
    const k = dfKindSel.value;
    dfEqWrap.hidden = k !== 'equation';
    dfSrcWrap.hidden = k === 'equation';
    dfSourceCompIn.parentElement!.hidden = k === 'coordinate_system_transform' || k === 'material_axes' || k === 'shell_plane_stress' || k === 'composite_failure';
    dfLimitWrap.hidden = k !== 'limit';
    dfCsWrap.hidden = k !== 'coordinate_system_transform';
    dfCritWrap.hidden = k !== 'composite_failure';
  };
  dfKindSel.onchange = syncDfVisibility;
  syncDfVisibility();

  const dfFilterRow = el('div', 'm09-inline-row');
  dfFilterRow.append(dfFilterSel, dfFilterSrcSel);
  const dfAddBtn = el('button', 'm09-btn primary', 'Create derived field');
  dfAddBtn.id = 'm09-df-submit'; dfAddBtn.type = 'submit';
  dfForm.append(
    mkField('Name', dfNameIn),
    mkField('Kind', dfKindSel),
    dfEqWrap, dfSrcWrap, dfLimitWrap, dfCsWrap, dfCritWrap,
    el('div', 'm09-mini-label', 'Spatial filter (optional)'),
    dfFilterRow,
    dfAddBtn,
  );
  dfForm.onsubmit = (e) => {
    e.preventDefault();
    void host.run(async () => {
      const kind = dfKindSel.value as DerivedFieldDef['kind'];
      const filter1: FieldFilterDef | null = dfFilterSel.value === 'None' ? null : {
        type: dfFilterSel.value as FieldFilterDef['type'],
        source: dfFilterSrcSel.value as FieldFilterDef['source'],
        numberOfLayers: 1,
        numberOfIterations: 1,
      };
      const payload: DerivedFieldDef = {
        name: dfNameIn.value.trim(),
        kind,
        filter1,
      };
      if (kind === 'equation') {
        payload.equation = dfEquationIn.value.trim();
        payload.unit = dfUnitIn.value.trim() || '/';
      } else if (kind === 'limit') {
        payload.fieldName = dfSourceFieldIn.value.trim();
        payload.componentName = dfSourceCompIn.value.trim();
        payload.basedOn = dfBasedOnSel.value as 'AllElements' | 'Parts' | 'ElementSets';
        payload.itemLimits = parseLimitMap(dfLimitsIn.value, dfBasedOnSel.value);
      } else if (kind === 'envelope') {
        payload.fieldName = dfSourceFieldIn.value.trim();
        payload.componentName = dfSourceCompIn.value.trim();
      } else if (kind === 'coordinate_system_transform') {
        payload.fieldName = dfSourceFieldIn.value.trim();
        payload.coordinateSystemName = dfCsSel.value;
      } else if (kind === 'material_axes' || kind === 'shell_plane_stress') {
        payload.fieldName = dfSourceFieldIn.value.trim();
      } else if (kind === 'composite_failure') {
        payload.fieldName = dfSourceFieldIn.value.trim();
        payload.criterion = dfCriterionSel.value as 'MaxStress' | 'TsaiHill' | 'TsaiWu' | 'Hashin';
      }
      await host.api('/api/workspace/results/derived-fields/add', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify(payload),
      });
      const createdName = payload.name;
      dfNameIn.value = '';
      await host.refresh();
      const idx = host.getState().fields.findIndex(f => f.name.toLowerCase() === createdName.toLowerCase());
      if (idx >= 0) {
        host.setSelectedFieldIndex(idx);
        await host.displayScene({ fieldIndex: idx });
      }
      host.setStatus(`Created derived field "${createdName}".`);
    });
  };
  dfCard.body.append(dfList, dfForm);

  // --- Card 6: Derived History Outputs & Journal (M09-T02) ---
  const dhCard = buildCard('m09-derived-histories-card', 'Derived histories & journal', false);
  const dhList = el('div', 'm09-list');
  dhList.id = 'm09-derived-histories-list';
  const dhForm = el('form', 'm09-subform');
  dhForm.id = 'm09-dh-form';
  const dhNameIn = el('input'); dhNameIn.id = 'm09-dh-name'; dhNameIn.placeholder = 'TipDispHistory'; dhNameIn.required = true;
  const dhKindSel = el('select'); dhKindSel.id = 'm09-dh-kind';
  for (const [v, t] of [
    ['from_field', 'From field (node set / surface / IDs)'],
    ['from_equation', 'From equation'],
    ['from_integration', 'From integration (Volume / Surface / Line)'],
    ['from_merged_histories', 'Merge histories'],
    ['from_extracted_entry', 'Extract entry'],
    ['xy', 'XY cross-plot'],
    ['from_table', 'User table (X, Y1, ...)'],
  ] as const) {
    const o = el('option', undefined, t); o.value = v; dhKindSel.append(o);
  }
  const dhFieldIn = el('input'); dhFieldIn.id = 'm09-dh-field'; dhFieldIn.value = 'DISP';
  const dhCompIn = el('input'); dhCompIn.id = 'm09-dh-comp'; dhCompIn.value = 'U1';
  const dhRegTypeSel = el('select'); dhRegTypeSel.id = 'm09-dh-reg-type';
  for (const rt of ['NodeSetName', 'SurfaceName', 'ElementSetName', 'PartName', 'Selection']) {
    const o = el('option', undefined, rt); o.value = rt; dhRegTypeSel.append(o);
  }
  const dhRegNameIn = el('input'); dhRegNameIn.id = 'm09-dh-reg-name'; dhRegNameIn.placeholder = 'Region name or IDs (1,2,3)';
  const dhEqIn = el('input'); dhEqIn.id = 'm09-dh-equation'; dhEqIn.placeholder = '=Set.Field.Comp * 2';
  const dhUnitIn = el('input'); dhUnitIn.id = 'm09-dh-unit'; dhUnitIn.value = '/';
  const dhIntTypeSel = el('select'); dhIntTypeSel.id = 'm09-dh-int-type';
  for (const it of ['Volume', 'Surface', 'Line']) { const o = el('option', undefined, it); o.value = it; dhIntTypeSel.append(o); }
  const dhIntResSel = el('select'); dhIntResSel.id = 'm09-dh-int-result';
  for (const ir of ['Geometry', 'Field', 'FieldByGeometry']) { const o = el('option', undefined, ir); o.value = ir; dhIntResSel.append(o); }
  const dhSrc1In = el('input'); dhSrc1In.id = 'm09-dh-src1'; dhSrc1In.placeholder = 'Set.Field.Component';
  const dhSrc2In = el('input'); dhSrc2In.id = 'm09-dh-src2'; dhSrc2In.placeholder = 'Set2.Field2.Component2';
  const dhEntryIn = el('input'); dhEntryIn.id = 'm09-dh-entry'; dhEntryIn.placeholder = 'Entry name (e.g. 1)';
  const dhTableIn = el('textarea'); dhTableIn.id = 'm09-dh-table'; dhTableIn.rows = 3; dhTableIn.value = '0, 0\n1, 10\n2, 20';
  const dhXUnitIn = el('input'); dhXUnitIn.id = 'm09-dh-xunit'; dhXUnitIn.value = 'mm';
  const dhYUnitIn = el('input'); dhYUnitIn.id = 'm09-dh-yunit'; dhYUnitIn.value = 'N';
  const dhFilterSel = el('select'); dhFilterSel.id = 'm09-dh-filter1';
  for (const ft of ['None', 'Minimum', 'Maximum', 'Sum', 'Average']) { const o = el('option', undefined, ft); o.value = ft; dhFilterSel.append(o); }
  const dhFilterOptSel = el('select'); dhFilterOptSel.id = 'm09-dh-filter1-opt';
  for (const fo of ['Column', 'Row', 'Rows', 'Columns']) { const o = el('option', undefined, fo); o.value = fo; dhFilterOptSel.append(o); }

  const dhFieldWrap = el('div'); dhFieldWrap.append(mkField('Field', dhFieldIn), mkField('Component(s)', dhCompIn));
  const dhRegWrap = el('div'); dhRegWrap.append(mkField('Region type', dhRegTypeSel), mkField('Region / IDs', dhRegNameIn));
  const dhEqWrap = el('div'); dhEqWrap.append(mkField('Equation', dhEqIn), mkField('Unit', dhUnitIn));
  const dhIntWrap = el('div'); dhIntWrap.append(mkField('Integral type', dhIntTypeSel), mkField('Integral result', dhIntResSel));
  const dhSrcWrap = el('div'); dhSrcWrap.append(mkField('Source 1 / X (Set.Field.Comp)', dhSrc1In), mkField('Source 2 / Y (Set.Field.Comp)', dhSrc2In));
  const dhEntryWrap = el('div'); dhEntryWrap.append(mkField('Entry name to extract', dhEntryIn));
  const dhTableWrap = el('div'); dhTableWrap.append(mkField('Table rows (X, Y1[, Y2])', dhTableIn), mkField('X unit', dhXUnitIn), mkField('Y unit', dhYUnitIn));

  const syncDhVisibility = () => {
    const k = dhKindSel.value;
    dhFieldWrap.hidden = !(k === 'from_field' || (k === 'from_integration' && dhIntResSel.value !== 'Geometry'));
    dhRegWrap.hidden = !(k === 'from_field' || k === 'from_integration');
    dhEqWrap.hidden = k !== 'from_equation';
    dhIntWrap.hidden = k !== 'from_integration';
    dhSrcWrap.hidden = !(k === 'from_merged_histories' || k === 'from_extracted_entry' || k === 'xy');
    dhSrc2In.parentElement!.hidden = k === 'from_extracted_entry';
    dhEntryWrap.hidden = k !== 'from_extracted_entry';
    dhTableWrap.hidden = k !== 'from_table';
  };
  dhKindSel.onchange = syncDhVisibility;
  dhIntResSel.onchange = syncDhVisibility;
  syncDhVisibility();

  const parseSourceTriple = (raw: string): HistorySourceRefView => {
    const parts = raw.trim().split('.');
    if (parts.length < 3) throw new Error(`Source "${raw}" must be formatted as Set.Field.Component.`);
    return { set: parts[0]!, field: parts[1]!, component: parts.slice(2).join('.') };
  };

  const dhFilterRow = el('div', 'm09-inline-row');
  dhFilterRow.append(dhFilterSel, dhFilterOptSel);
  const dhSubmitBtn = el('button', 'm09-btn primary', 'Create derived history');
  dhSubmitBtn.id = 'm09-dh-submit'; dhSubmitBtn.type = 'submit';
  dhForm.append(
    mkField('Name', dhNameIn),
    mkField('Kind', dhKindSel),
    dhIntWrap, dhFieldWrap, dhRegWrap, dhEqWrap, dhSrcWrap, dhEntryWrap, dhTableWrap,
    el('div', 'm09-mini-label', 'History filter (optional)'),
    dhFilterRow,
    dhSubmitBtn,
  );
  dhForm.onsubmit = (e) => {
    e.preventDefault();
    void host.run(async () => {
      const kind = dhKindSel.value as DerivedHistoryDef['kind'];
      const filter1: HistoryFilterDef | null = dhFilterSel.value === 'None' ? null : {
        type: dhFilterSel.value as HistoryFilterDef['type'],
        option: dhFilterOptSel.value,
      };
      const payload: DerivedHistoryDef = { name: dhNameIn.value.trim(), kind, filter1 };
      if (kind === 'from_field') {
        payload.fieldName = dhFieldIn.value.trim();
        payload.componentNames = dhCompIn.value.split(',').map(s => s.trim()).filter(Boolean);
        payload.regionType = dhRegTypeSel.value;
        if (dhRegTypeSel.value === 'Selection') {
          payload.selectionIds = dhRegNameIn.value.split(/[,\s]+/).map(s => Number(s.trim())).filter(n => Number.isInteger(n) && n > 0);
        } else {
          payload.regionName = dhRegNameIn.value.trim();
        }
      } else if (kind === 'from_equation') {
        payload.equation = dhEqIn.value.trim();
        payload.unit = dhUnitIn.value.trim() || '/';
      } else if (kind === 'from_integration') {
        payload.integralType = dhIntTypeSel.value;
        payload.integralResult = dhIntResSel.value;
        payload.regionType = dhRegTypeSel.value;
        if (dhRegTypeSel.value === 'Selection') {
          payload.selectionIds = dhRegNameIn.value.split(/[,\s]+/).map(s => Number(s.trim())).filter(n => Number.isInteger(n) && n > 0);
        } else {
          payload.regionName = dhRegNameIn.value.trim();
        }
        if (dhIntResSel.value !== 'Geometry') {
          payload.fieldName = dhFieldIn.value.trim();
          payload.componentNames = dhCompIn.value.split(',').map(s => s.trim()).filter(Boolean);
        }
      } else if (kind === 'from_merged_histories') {
        payload.sources = [parseSourceTriple(dhSrc1In.value), parseSourceTriple(dhSrc2In.value)];
      } else if (kind === 'from_extracted_entry') {
        payload.source = parseSourceTriple(dhSrc1In.value);
        payload.entryName = dhEntryIn.value.trim();
      } else if (kind === 'xy') {
        payload.xSource = parseSourceTriple(dhSrc1In.value);
        payload.ySource = parseSourceTriple(dhSrc2In.value);
      } else if (kind === 'from_table') {
        payload.dataPoints = parseTableRows(dhTableIn.value);
        payload.xAxisUnit = dhXUnitIn.value.trim() || '/';
        payload.yAxisUnit = dhYUnitIn.value.trim() || '/';
      }
      await host.api('/api/workspace/results/derived-histories/add', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify(payload),
      });
      const created = payload.name;
      dhNameIn.value = '';
      await host.refresh();
      await host.refreshHistories();
      host.setStatus(`Created derived history "${created}".`);
    });
  };

  const journalBar = el('div', 'm09-inline-row');
  const journalCount = el('span', 'hint', '0 recorded commands');
  journalCount.id = 'm09-journal-count';
  const replayBtn = el('button', 'm09-btn', 'Replay journal');
  replayBtn.id = 'm09-journal-replay'; replayBtn.type = 'button';
  replayBtn.onclick = () => void host.run(async () => {
    const resp = await host.api('/api/workspace/results/history-journal/replay', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({}),
    });
    const data = await resp.json() as { report: { replayedCount: number; activeDerivedHistoryCount: number } };
    await host.refresh();
    await host.refreshHistories();
    host.setStatus(`Replayed ${data.report.replayedCount} history command(s); ${data.report.activeDerivedHistoryCount} active.`);
  });
  const clearJournalBtn = el('button', 'm09-btn', 'Clear');
  clearJournalBtn.id = 'm09-journal-clear'; clearJournalBtn.type = 'button';
  clearJournalBtn.onclick = () => void host.run(async () => {
    await host.api('/api/workspace/results/history-journal/clear', { method: 'POST' });
    await host.refresh();
    host.setStatus('History command journal cleared.');
  });
  journalBar.append(journalCount, replayBtn, clearJournalBtn);
  dhCard.body.append(dhList, dhForm, el('div', 'm09-subtitle', 'History command journal'), journalBar);

  // --- Card 7: Persistent 3D Annotations (M09-T03) ---
  const annCard = buildCard('m09-annotations-card', '3D probe annotations', false);
  const annList = el('div', 'm09-list');
  annList.id = 'm09-annotations-list';
  const annNodeIn = el('input'); annNodeIn.id = 'm09-ann-node'; annNodeIn.type = 'number'; annNodeIn.min = '1'; annNodeIn.placeholder = 'Node ID';
  const annLabelIn = el('input'); annLabelIn.id = 'm09-ann-text'; annLabelIn.placeholder = 'Callout label (e.g. Tip node)';
  const annAddBtn = el('button', 'm09-btn primary', 'Pin 3D callout');
  annAddBtn.id = 'm09-ann-add'; annAddBtn.type = 'button';
  annAddBtn.onclick = () => void host.run(async () => {
    const nodeId = Number(annNodeIn.value || lastProbedNodeId || host.getLastProbe()?.nodeId || host.getLastSummary()?.maximumNodeId || 0);
    if (!Number.isInteger(nodeId) || nodeId <= 0) throw new Error('Enter a valid node ID to annotate.');
    const text = annLabelIn.value.trim();
    await host.api('/api/workspace/results/annotations', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ id: '', name: text || `Node #${nodeId}`, nodeId, text, visible: true }),
    });
    annLabelIn.value = '';
    await host.refresh();
    await syncSceneOverlays();
    host.setStatus(`Pinned 3D callout on node #${nodeId}.`);
  });
  const annRow = el('div', 'm09-inline-row');
  annRow.append(annNodeIn, annLabelIn);
  annCard.body.append(annList, annRow, annAddBtn);

  // --- Card 8: Composite Ply Layers (M10-T02) ---
  let lastCompositeLayers: CompositeLayersView | null = null;
  let lastCompositeLayersKey = '';
  const plyCard = buildCard('m10-ply-layers-card', 'Composite ply layers', true);
  plyCard.details.hidden = true;
  const plyList = el('div', 'm09-list');
  plyList.id = 'm10-ply-layers-list';
  const plyShowAllBtn = el('button', 'm09-btn', 'Show all plies');
  plyShowAllBtn.type = 'button';
  plyShowAllBtn.id = 'm10-ply-show-all';
  plyShowAllBtn.onclick = () => {
    if (!lastCompositeLayers) return;
    for (const grp of lastCompositeLayers.groups) {
      for (const layer of grp.layers) {
        host.setPartVisibility?.(layer.partName, true);
      }
    }
    plyList.querySelectorAll<HTMLInputElement>('input[type="checkbox"]').forEach(c => { c.checked = true; });
    host.setStatus('Showing all composite ply layers.');
  };
  plyCard.body.append(plyList, plyShowAllBtn);

  const renderPlyLayers = () => {
    plyList.replaceChildren();
    if (!lastCompositeLayers || lastCompositeLayers.groups.length === 0) {
      plyCard.details.hidden = true;
      return;
    }
    plyCard.details.hidden = false;
    for (const grp of lastCompositeLayers.groups) {
      plyList.append(el('div', 'm09-mini-label', `${grp.groupName} (${grp.layers.length} plies)`));
      for (const layer of grp.layers) {
        const row = el('div', 'm09-item');
        const info = el('div', 'm09-item-info');
        const chk = el('input');
        chk.type = 'checkbox';
        chk.checked = true;
        chk.dataset.plyPart = layer.partName;
        chk.onchange = () => { host.setPartVisibility?.(layer.partName, chk.checked); };
        const lbl = el('label', 'm10-check-inline');
        lbl.append(chk, el('strong', undefined, `L${layer.layerNumber} · ${layer.angleDeg}°`));
        info.append(lbl, el('span', 'muted', `${layer.materialName} · t=${layer.thickness.toPrecision(4)} · ${layer.partName}`));
        const soloBtn = el('button', 'm09-chip-btn primary', 'Solo');
        soloBtn.type = 'button';
        soloBtn.dataset.plySolo = layer.partName;
        soloBtn.onclick = () => {
          for (const other of grp.layers) {
            const vis = other.partName === layer.partName;
            host.setPartVisibility?.(other.partName, vis);
            const box = plyList.querySelector<HTMLInputElement>(`input[data-ply-part="${CSS.escape(other.partName)}"]`);
            if (box) box.checked = vis;
          }
          host.setStatus(`Isolated composite ply ${layer.partName} (${layer.angleDeg}°, ${layer.materialName}).`);
        };
        row.append(info, soloBtn);
        plyList.append(row);
      }
    }
  };

  root.replaceChildren(resultSetsCard.details, plyCard.details, presCard.details, geomCard.details, animCard.details, dfCard.details, dhCard.details, annCard.details);

  const sync = () => {
    const st = host.getState();
    const visible = st.hasProject && !st.readOnly;
    root.hidden = !visible;
    if (!visible) { stopAnimation(); return; }

    // 1. Result sets
    resultSetsList.replaceChildren();
    if (st.resultSets.length === 0) {
      resultSetsList.append(el('p', 'muted', 'Upload an FRD or run CalculiX to register result sets.'));
    } else {
      for (const rs of st.resultSets) {
        const row = el('div', `m09-item${rs.active ? ' active' : ''}`);
        const info = el('div', 'm09-item-info');
        info.append(el('strong', undefined, rs.name), el('span', 'muted', `${rs.source}${rs.hasComplex ? ' · complex' : ''}${rs.hasDat ? ' · DAT' : ''}`));
        const acts = el('div', 'm09-item-actions');
        if (!rs.active) {
          const useBtn = el('button', 'm09-chip-btn primary', 'Activate');
          useBtn.type = 'button';
          useBtn.dataset.resultSetActivate = rs.id;
          useBtn.onclick = () => void host.run(async () => {
            await host.api(`/api/workspace/results/sets/${rs.id}/activate`, { method: 'POST' });
            await host.refresh();
            host.setSelectedFieldIndex(0);
            await host.displayScene({ fieldIndex: 0 });
            host.setStatus(`Switched active result set to "${rs.name}".`);
          });
          acts.append(useBtn);
        } else {
          acts.append(el('span', 'm09-badge', 'Active'));
        }
        const delBtn = el('button', 'm09-chip-btn danger', '×');
        delBtn.type = 'button';
        delBtn.title = `Delete result set ${rs.name}`;
        delBtn.onclick = () => void host.run(async () => {
          await host.api(`/api/workspace/results/sets/${rs.id}`, { method: 'DELETE' });
          await host.refresh();
          await host.displayScene();
          host.setStatus(`Deleted result set "${rs.name}".`);
        });
        acts.append(delBtn);
        row.append(info, acts);
        resultSetsList.append(row);
      }
    }

    const post = st.postProcessing;
    if (!post) return;

    // 2. Complex controls
    complexBox.hidden = !post.complex.hasComplex;
    if (post.complex.hasComplex) {
      complexSelect.value = post.complex.activeType;
      complexAngleInput.value = String(post.complex.angleDeg);
    }

    // 3. Presentation controls
    plotModeSel.value = post.viewSettings.plotMode;
    colorMapSel.value = post.viewSettings.colorMap;
    legendAutoChk.checked = post.viewSettings.legendAuto;
    if (post.viewSettings.legendMin !== null) legendMinIn.value = String(post.viewSettings.legendMin);
    if (post.viewSettings.legendMax !== null) legendMaxIn.value = String(post.viewSettings.legendMax);
    undeformedChk.checked = post.viewSettings.showUndeformedOverlay;
    minMaxChk.checked = post.viewSettings.showMinMaxAnnotations;

    // 4. CS options for derived field transform
    const prevCs = dfCsSel.value;
    dfCsSel.replaceChildren();
    if (st.coordinateSystems.length === 0) {
      const o = el('option', undefined, 'No local CS defined'); o.value = ''; dfCsSel.append(o);
    } else {
      for (const cs of st.coordinateSystems) {
        const o = el('option', undefined, cs.name); o.value = cs.name; dfCsSel.append(o);
      }
      if (prevCs && st.coordinateSystems.some(c => c.name === prevCs)) dfCsSel.value = prevCs;
    }

    // 5. Transformations list
    tfList.replaceChildren();
    for (const tf of post.transformations) {
      const row = el('div', 'm09-item');
      const info = el('div', 'm09-item-info');
      info.append(el('strong', undefined, tf.name), el('span', 'muted', `${tf.kind} · ${tf.matrices.length} cop${tf.matrices.length === 1 ? 'y' : 'ies'}`));
      const delBtn = el('button', 'm09-chip-btn danger', '×');
      delBtn.type = 'button';
      delBtn.onclick = () => void host.run(async () => {
        await host.api(`/api/workspace/results/transformations/${encodeURIComponent(tf.name)}`, { method: 'DELETE' });
        await host.refresh();
        await syncSceneOverlays();
      });
      row.append(info, delBtn);
      tfList.append(row);
    }

    // 6. Derived fields list
    dfList.replaceChildren();
    for (const df of post.derivedFields) {
      const row = el('div', 'm09-item');
      const info = el('div', 'm09-item-info');
      info.append(
        el('strong', undefined, df.name),
        el('span', df.valid ? 'muted' : 'm09-err', df.valid ? `${df.kind} · ${df.components.join(', ')}` : (df.error ?? 'Invalid')),
      );
      const acts = el('div', 'm09-item-actions');
      const dupBtn = el('button', 'm09-chip-btn', 'Dup');
      dupBtn.type = 'button';
      dupBtn.onclick = () => void host.run(async () => {
        await host.api('/api/workspace/results/derived-fields/duplicate', {
          method: 'POST', headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({ sourceName: df.name }),
        });
        await host.refresh();
      });
      const delBtn = el('button', 'm09-chip-btn danger', '×');
      delBtn.type = 'button';
      delBtn.onclick = () => void host.run(async () => {
        await host.api('/api/workspace/results/derived-fields/delete', {
          method: 'POST', headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({ name: df.name }),
        });
        await host.refresh();
        await host.displayScene();
      });
      acts.append(dupBtn, delBtn);
      row.append(info, acts);
      dfList.append(row);
    }

    // 7. Derived histories list & journal
    dhList.replaceChildren();
    for (const dh of post.derivedHistories) {
      const row = el('div', 'm09-item');
      const info = el('div', 'm09-item-info');
      info.append(
        el('strong', undefined, dh.name),
        el('span', dh.valid ? 'muted' : 'm09-err', dh.valid ? `${dh.kind} · ${dh.sampleCount} pts (${dh.yAxisUnit})` : (dh.error ?? 'Invalid')),
      );
      const acts = el('div', 'm09-item-actions');
      const plotBtn = el('button', 'm09-chip-btn primary', 'Plot');
      plotBtn.type = 'button';
      plotBtn.onclick = () => void host.run(async () => {
        const cat = host.getHistoryCatalog();
        const match = cat?.series.find(s => s.set.toLowerCase() === dh.name.toLowerCase());
        if (match) await host.openHistorySeries(match);
        else {
          await host.refreshHistories();
          const refreshed = host.getHistoryCatalog()?.series.find(s => s.set.toLowerCase() === dh.name.toLowerCase());
          if (refreshed) await host.openHistorySeries(refreshed);
        }
      });
      const delBtn = el('button', 'm09-chip-btn danger', '×');
      delBtn.type = 'button';
      delBtn.onclick = () => void host.run(async () => {
        await host.api('/api/workspace/results/derived-histories/delete', {
          method: 'POST', headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({ name: dh.name }),
        });
        await host.refresh();
        await host.refreshHistories();
      });
      acts.append(plotBtn, delBtn);
      row.append(info, acts);
      dhList.append(row);
    }
    journalCount.textContent = `${post.historyJournal.length} recorded command${post.historyJournal.length === 1 ? '' : 's'}`;

    // 8. Annotations list
    annList.replaceChildren();
    for (const ann of post.annotations) {
      const row = el('div', 'm09-item');
      const info = el('div', 'm09-item-info');
      info.append(el('strong', undefined, ann.name), el('span', 'muted', `Node #${ann.nodeId}`));
      const delBtn = el('button', 'm09-chip-btn danger', '×');
      delBtn.type = 'button';
      delBtn.onclick = () => void host.run(async () => {
        await host.api(`/api/workspace/results/annotations/${encodeURIComponent(ann.id)}`, { method: 'DELETE' });
        await host.refresh();
        await syncSceneOverlays();
      });
      row.append(info, delBtn);
      annList.append(row);
    }
    if (lastProbedNodeId && !annNodeIn.value) annNodeIn.value = String(lastProbedNodeId);

    // 9. Composite ply layers refresh (only when project has results & revision/result-set changed)
    const layersKey = `${st.revision}:${st.resultSets.find(r => r.active)?.id ?? ''}:${st.fields.length}`;
    if (st.fields.length === 0) {
      lastCompositeLayers = null;
      lastCompositeLayersKey = '';
      renderPlyLayers();
    } else if (layersKey !== lastCompositeLayersKey) {
      lastCompositeLayersKey = layersKey;
      void host.api('/api/workspace/results/composite-layers')
        .then(r => r.json() as Promise<CompositeLayersView>)
        .then(data => { lastCompositeLayers = data; renderPlyLayers(); })
        .catch(() => { lastCompositeLayers = null; renderPlyLayers(); });
    }
  };

  return {
    sync,
    syncSceneOverlays,
    stopAnimation,
    getCompositeLayers: () => lastCompositeLayers,
    setLastProbedNode(nodeId: number) {
      lastProbedNodeId = nodeId;
      annNodeIn.value = String(nodeId);
    },
    getAnimationDiagnostics(): AnimationDiagnostics {
      return {
        playing: animPlaying,
        mode: animMode,
        currentStep: animStepIndex,
        totalSteps: animSteps.length,
        fps: animFps,
        bounce: animBounce,
        currentLabel: animSteps[animStepIndex]?.label ?? '',
      };
    },
  };
}
