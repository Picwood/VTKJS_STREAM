import type { HostDirectionalGlyph } from './protocol';

export interface LaminaMaterialView {
  name: string;
  active: boolean;
  e1: number;
  e2: number;
  nu12: number;
  g12: number;
  g13: number;
  g23: number;
  nu23: number;
  density: number | null;
}

export interface CompositeStrengthView {
  materialName: string;
  xt: number;
  xc: number;
  yt: number;
  yc: number;
  s12: number;
  s23: number;
  f12: number;
}

export interface ParameterView {
  name: string;
  equation: string;
  value: number;
  isEquation: boolean;
}

export interface CompositeLayerView {
  materialName: string;
  thicknessEquation: string;
  thickness: number;
  angleEquation: string;
  angleDeg: number;
}

export interface ShellSectionView {
  name: string;
  active: boolean;
  materialName: string;
  regionType: string;
  regionName: string;
  thicknessEquation: string;
  thickness: number;
  offsetEquation: string;
  offset: number;
  angleEquation: string;
  angleDeg: number;
  elementCount: number;
  valid: boolean;
  error: string | null;
}

export interface CompositeSectionView {
  name: string;
  active: boolean;
  materialName: string;
  regionType: string;
  regionName: string;
  symmetric: boolean;
  offsetEquation: string;
  offset: number;
  totalThickness: number;
  solverLayerCount: number;
  layers: CompositeLayerView[];
  elementCount: number;
  valid: boolean;
  error: string | null;
}

export interface MaterialOrientationView {
  name: string;
  active: boolean;
  regionType: string;
  regionName: string;
  coordinateSystemName: string;
  referenceAxis: string;
  rotationAngleEquation: string;
  rotationAngleDeg: number;
  symbolDensity: number;
  elementCount: number;
  valid: boolean;
  error: string | null;
}

export interface ShellPartElementTypeView {
  partName: string;
  active: boolean;
  elementCount: number;
  surfaceArea: number;
  linearTriaType: string;
  parabolicTriaType: string;
  linearQuadType: string;
  parabolicQuadType: string;
  mass: number | null;
  massWarnings: string[];
}

export interface OrientationGlyphTriadView {
  elementId: number;
  orientationName: string;
  origin: [number, number, number];
  axis1: [number, number, number];
  axis2: [number, number, number];
  normal: [number, number, number];
  characteristicLength: number;
}

export interface GuiOnlyCompositeCommandView {
  commandId: string;
  label: string;
  status: string;
  notes: string;
}

export interface CompositeOverviewView {
  hasShellMesh: boolean;
  laminaMaterials: LaminaMaterialView[];
  compositeStrengths: CompositeStrengthView[];
  parameters: ParameterView[];
  shellSections: ShellSectionView[];
  compositeSections: CompositeSectionView[];
  materialOrientations: MaterialOrientationView[];
  shellParts: ShellPartElementTypeView[];
  availableMaterials: string[];
  availableCoordinateSystems: string[];
  shellRegions: { name: string; regionType: string; elements: number }[];
  guiOnlyCommands: GuiOnlyCompositeCommandView[];
}

export interface DiscreteZoneView {
  stackingPointId: number;
  elementSetName: string;
  sectionName: string;
  orientationName: string;
  coordinateSystemName: string;
  elementCount: number;
  layerCount: number;
  totalThickness: number;
  referenceDirection: number[];
}

export interface DiscreteOrientationImportReportView {
  unitsLength: string;
  unitsAngle: string;
  globalRosette: number[];
  totalShellElementsMapped: number;
  zones: DiscreteZoneView[];
  warnings: string[];
}

export interface ParsedCompositeLayerInput {
  materialName: string;
  thickness: string;
  angle: string;
}

export interface CompositeWorkspaceHost {
  api: (path: string, init?: RequestInit) => Promise<Response>;
  run: (fn: () => Promise<void>) => Promise<void>;
  refresh: () => Promise<void>;
  displayScene: () => Promise<void>;
  setStatus: (message: string) => void;
  applyDirectionalGlyphs: (glyphs: readonly HostDirectionalGlyph[]) => void;
  hasActiveProject: () => boolean;
  isReadOnly: () => boolean;
}

export interface CompositeWorkspaceController {
  refresh: () => Promise<void>;
  syncGlyphs: () => void;
  getDiagnostics: () => {
    hasShellMesh: boolean;
    laminaCount: number;
    strengthCount: number;
    compositeSectionCount: number;
    orientationCount: number;
    parameterCount: number;
    glyphsVisible: boolean;
    triadCount: number;
  };
}

/** Parses one layup ply per line: "thickness, material, angle" (supports '=Param' equations). */
export function parseCompositeLayersText(text: string): ParsedCompositeLayerInput[] {
  const rows: ParsedCompositeLayerInput[] = [];
  for (const rawLine of text.replace(/\r\n/g, '\n').split('\n')) {
    const line = rawLine.trim();
    if (!line || line.startsWith('#')) continue;
    const parts = line.split(',').map(p => p.trim());
    if (parts.length !== 3 || !parts[0] || !parts[1] || !parts[2]) {
      throw new Error(`Invalid ply row "${line}". Expected "thickness, material, angle" (e.g. "0.5, Ply, 0").`);
    }
    rows.push({ thickness: parts[0], materialName: parts[1], angle: parts[2] });
  }
  if (rows.length === 0) {
    throw new Error('Enter at least one ply row: "thickness, material, angle".');
  }
  return rows;
}

export function formatCompositeLayupSummary(layers: readonly { angleDeg: number }[], symmetric: boolean): string {
  const angles = layers.map(l => `${Number.isInteger(l.angleDeg) ? l.angleDeg : l.angleDeg.toFixed(1)}°`);
  return `[${angles.join(' / ')}]${symmetric ? 's' : ''}`;
}

/** Converts backend shell orientation triads into VTK.js oriented-arrow directional glyph batches. */
export function buildOrientationGlyphsForVtk(
  triads: readonly OrientationGlyphTriadView[],
  showFiber = true,
  showTransverse = true,
): HostDirectionalGlyph[] {
  if (!triads.length || (!showFiber && !showTransverse)) return [];
  const valid = triads.filter(t =>
    t.origin.length === 3 && t.axis1.length === 3 && t.axis2.length === 3
    && t.origin.every(Number.isFinite) && t.axis1.every(Number.isFinite) && t.axis2.every(Number.isFinite));
  if (!valid.length) return [];

  // vtkSceneView scales directional glyphs in screen-space pixels (worldPerPixel * symbolSize * relativeSize).
  const fiberSizePx = 24;
  const transverseSizePx = 17;

  const glyphs: HostDirectionalGlyph[] = [];
  if (showFiber) {
    glyphs.push({
      name: 'm10-fiber-axis-1',
      kind: 'oriented-arrow',
      points: valid.map(t => [t.origin[0], t.origin[1], t.origin[2]] as const),
      directions: valid.map(t => [t.axis1[0], t.axis1[1], t.axis1[2]] as const),
      rgba: [0.06, 0.78, 0.44, 0.96],
      symbolSize: fiberSizePx,
      invert: false,
      relativeSize: 1.25,
    });
  }
  if (showTransverse) {
    glyphs.push({
      name: 'm10-transverse-axis-2',
      kind: 'oriented-arrow',
      points: valid.map(t => [t.origin[0], t.origin[1], t.origin[2]] as const),
      directions: valid.map(t => [t.axis2[0], t.axis2[1], t.axis2[2]] as const),
      rgba: [0.95, 0.60, 0.10, 0.90],
      symbolSize: transverseSizePx,
      invert: false,
      relativeSize: 1.25,
    });
  }
  return glyphs;
}

export function buildSampleDiscreteOrientationsXml(): string {
  return [
    '<DiscreteOrientations>',
    '  <GlobalRosette X="1" Y="0" Z="0" />',
    '  <Units Length="mm" Angle="deg" />',
    '  <StackingPoint Id="1">',
    '    <Position X="25" Y="25" Z="0" />',
    '    <Stacking MaterialRefDirX="1" MaterialRefDirY="0" MaterialRefDirZ="0">',
    '      <Layer Angle="0" Thickness="0.5" />',
    '      <Layer Angle="90" Thickness="0.5" />',
    '    </Stacking>',
    '  </StackingPoint>',
    '  <StackingPoint Id="2">',
    '    <Position X="75" Y="25" Z="0" />',
    '    <Stacking MaterialRefDirX="0.70710678" MaterialRefDirY="0.70710678" MaterialRefDirZ="0">',
    '      <Layer Angle="0" Thickness="0.5" />',
    '      <Layer Angle="45" Thickness="0.5" />',
    '    </Stacking>',
    '  </StackingPoint>',
    '</DiscreteOrientations>',
  ].join('\n');
}

function el<K extends keyof HTMLElementTagNameMap>(tag: K, className?: string, text?: string): HTMLElementTagNameMap[K] {
  const node = document.createElement(tag);
  if (className) node.className = className;
  if (text !== undefined) node.textContent = text;
  return node;
}

function mkField(labelText: string, control: HTMLElement): HTMLLabelElement {
  const lbl = el('label', 'field');
  lbl.append(document.createTextNode(labelText), control);
  return lbl;
}

function mkCard(id: string, title: string, open = false): { details: HTMLDetailsElement; body: HTMLDivElement } {
  const details = el('details', 'm09-card m10-card');
  details.id = id;
  details.open = open;
  const summary = el('summary', 'm09-card-summary', title);
  const body = el('div', 'm09-card-body');
  details.append(summary, body);
  return { details, body };
}

export function createCompositeWorkspaceController(
  container: HTMLElement,
  host: CompositeWorkspaceHost,
): CompositeWorkspaceController {
  let overview: CompositeOverviewView | null = null;
  let triads: OrientationGlyphTriadView[] = [];
  let showGlyphs = true;
  let lastDiscreteReport: DiscreteOrientationImportReportView | null = null;

  const rootCard = el('details', 'm09-card m10-root-card');
  rootCard.id = 'm10-composites-panel';
  const rootSummary = el('summary', 'm09-card-summary m10-root-summary');
  const rootTitle = el('span', undefined, 'Composites & material orientations');
  const rootBadge = el('span', 'm10-badge', 'M10');
  rootBadge.id = 'm10-shell-badge';
  rootSummary.append(rootTitle, rootBadge);

  const rootBody = el('div', 'm09-card-body m10-root-body');

  // Glyph visibility bar
  const glyphBar = el('div', 'm10-glyph-bar');
  const glyphChk = el('input');
  glyphChk.type = 'checkbox';
  glyphChk.id = 'm10-toggle-glyphs';
  glyphChk.checked = true;
  const glyphLabel = el('label', 'm10-check-inline');
  glyphLabel.append(glyphChk, document.createTextNode('3D fiber axes (1=green, 2=amber)'));
  const glyphCountSpan = el('span', 'muted m10-glyph-count', '0 triads');
  glyphCountSpan.id = 'm10-glyph-count';
  glyphBar.append(glyphLabel, glyphCountSpan);

  const syncGlyphs = () => {
    showGlyphs = glyphChk.checked;
    if (!showGlyphs || triads.length === 0) {
      host.applyDirectionalGlyphs([]);
    } else {
      host.applyDirectionalGlyphs(buildOrientationGlyphsForVtk(triads, true, true));
    }
    glyphCountSpan.textContent = `${triads.length} triad${triads.length === 1 ? '' : 's'}`;
  };
  glyphChk.onchange = syncGlyphs;

  // --- Card 1: Orthotropic Lamina & Composite Strength ---
  const laminaCard = mkCard('m10-lamina-card', 'Orthotropic lamina & strength', true);
  const laminaList = el('div', 'm09-list'); laminaList.id = 'm10-lamina-list';
  const laminaForm = el('form', 'm09-subform'); laminaForm.id = 'm10-lamina-form';
  const lamName = el('input'); lamName.id = 'm10-lam-name'; lamName.value = 'Ply'; lamName.required = true;
  const lamE1 = el('input'); lamE1.id = 'm10-lam-e1'; lamE1.type = 'number'; lamE1.step = 'any'; lamE1.value = '140000';
  const lamE2 = el('input'); lamE2.id = 'm10-lam-e2'; lamE2.type = 'number'; lamE2.step = 'any'; lamE2.value = '10000';
  const lamNu12 = el('input'); lamNu12.id = 'm10-lam-nu12'; lamNu12.type = 'number'; lamNu12.step = 'any'; lamNu12.value = '0.3';
  const lamG12 = el('input'); lamG12.id = 'm10-lam-g12'; lamG12.type = 'number'; lamG12.step = 'any'; lamG12.value = '5000';
  const lamG13 = el('input'); lamG13.id = 'm10-lam-g13'; lamG13.type = 'number'; lamG13.step = 'any'; lamG13.value = '5000';
  const lamG23 = el('input'); lamG23.id = 'm10-lam-g23'; lamG23.type = 'number'; lamG23.step = 'any'; lamG23.value = '3333.333333';
  const lamRho = el('input'); lamRho.id = 'm10-lam-rho'; lamRho.type = 'text'; lamRho.inputMode = 'decimal'; lamRho.placeholder = 'Optional (e.g. 1.6e-9)';
  const lamBtn = el('button', 'm09-btn primary', 'Save lamina material'); lamBtn.type = 'submit'; lamBtn.id = 'm10-lam-submit';

  const lamGrid1 = el('div', 'numeric-pair'); lamGrid1.append(mkField('E1', lamE1), mkField('E2', lamE2));
  const lamGrid2 = el('div', 'numeric-pair'); lamGrid2.append(mkField('ν12', lamNu12), mkField('G12', lamG12));
  const lamGrid3 = el('div', 'numeric-pair'); lamGrid3.append(mkField('G13', lamG13), mkField('G23', lamG23));
  laminaForm.append(mkField('Material name', lamName), lamGrid1, lamGrid2, lamGrid3, mkField('Density (optional)', lamRho), lamBtn);
  laminaForm.onsubmit = (e) => {
    e.preventDefault();
    void host.run(async () => {
      const rhoRaw = lamRho.value.trim();
      let density: number | null = null;
      if (rhoRaw) {
        const parsedRho = Number(rhoRaw);
        if (!Number.isFinite(parsedRho) || parsedRho <= 0)
          throw new Error('Density must be a finite positive number (e.g. 1.6e-9).');
        density = parsedRho;
      }
      await postJson('/api/workspace/composites/lamina', {
        name: lamName.value.trim(),
        e1: Number(lamE1.value),
        e2: Number(lamE2.value),
        nu12: Number(lamNu12.value),
        g12: Number(lamG12.value),
        g13: Number(lamG13.value),
        g23: Number(lamG23.value),
        density,
      });
      host.setStatus(`Saved orthotropic lamina material "${lamName.value.trim()}".`);
    });
  };

  const strengthList = el('div', 'm09-list'); strengthList.id = 'm10-strength-list';
  const strengthForm = el('form', 'm09-subform'); strengthForm.id = 'm10-strength-form';
  const strMat = el('select'); strMat.id = 'm10-str-mat';
  const strXt = el('input'); strXt.id = 'm10-str-xt'; strXt.type = 'number'; strXt.step = 'any'; strXt.value = '1500';
  const strXc = el('input'); strXc.id = 'm10-str-xc'; strXc.type = 'number'; strXc.step = 'any'; strXc.value = '1200';
  const strYt = el('input'); strYt.id = 'm10-str-yt'; strYt.type = 'number'; strYt.step = 'any'; strYt.value = '50';
  const strYc = el('input'); strYc.id = 'm10-str-yc'; strYc.type = 'number'; strYc.step = 'any'; strYc.value = '250';
  const strS12 = el('input'); strS12.id = 'm10-str-s12'; strS12.type = 'number'; strS12.step = 'any'; strS12.value = '70';
  const strS23 = el('input'); strS23.id = 'm10-str-s23'; strS23.type = 'number'; strS23.step = 'any'; strS23.value = '40';
  const strF12 = el('input'); strF12.id = 'm10-str-f12'; strF12.type = 'number'; strF12.step = 'any'; strF12.value = '-0.5';
  const strBtn = el('button', 'm09-btn primary', 'Save composite strength'); strBtn.type = 'submit'; strBtn.id = 'm10-str-submit';

  const sGrid1 = el('div', 'numeric-pair'); sGrid1.append(mkField('Xt (1-tens)', strXt), mkField('Xc (1-comp)', strXc));
  const sGrid2 = el('div', 'numeric-pair'); sGrid2.append(mkField('Yt (2-tens)', strYt), mkField('Yc (2-comp)', strYc));
  const sGrid3 = el('div', 'numeric-pair'); sGrid3.append(mkField('S12', strS12), mkField('S23', strS23));
  strengthForm.append(
    el('div', 'm09-mini-label', 'Composite failure strength allowables'),
    mkField('Material', strMat), sGrid1, sGrid2, sGrid3, mkField('Tsai-Wu F12 (-1..1)', strF12), strBtn,
  );
  strengthForm.onsubmit = (e) => {
    e.preventDefault();
    void host.run(async () => {
      await postJson('/api/workspace/composites/strength', {
        materialName: strMat.value,
        xt: Number(strXt.value),
        xc: Number(strXc.value),
        yt: Number(strYt.value),
        yc: Number(strYc.value),
        s12: Number(strS12.value),
        s23: Number(strS23.value),
        f12: Number(strF12.value),
      });
      host.setStatus(`Saved composite strength allowables on "${strMat.value}".`);
    });
  };
  laminaCard.body.append(laminaList, laminaForm, strengthList, strengthForm);

  // --- Card 2: Shell Parts, Element Types & Composite Layup Sections ---
  const layupCard = mkCard('m10-layup-card', 'Composite layup & shell sections', true);
  const partsList = el('div', 'm09-list'); partsList.id = 'm10-shell-parts-list';
  const sectionsList = el('div', 'm09-list'); sectionsList.id = 'm10-sections-list';
  const compForm = el('form', 'm09-subform'); compForm.id = 'm10-composite-form';
  const compName = el('input'); compName.id = 'm10-comp-name'; compName.value = 'Laminate_Plate'; compName.required = true;
  const compRegion = el('select'); compRegion.id = 'm10-comp-region';
  const compSym = el('input'); compSym.id = 'm10-comp-sym'; compSym.type = 'checkbox'; compSym.checked = true;
  const compOffset = el('input'); compOffset.id = 'm10-comp-offset'; compOffset.value = '0';
  const compLayers = el('textarea'); compLayers.id = 'm10-comp-layers'; compLayers.rows = 3;
  compLayers.value = '0.5, Ply, 0\n0.5, Ply, 90';
  const compBtn = el('button', 'm09-btn primary', 'Add composite shell section'); compBtn.type = 'submit'; compBtn.id = 'm10-comp-submit';

  const symLbl = el('label', 'm10-check-inline');
  symLbl.append(compSym, document.createTextNode('Symmetric layup (mirror plies)'));
  compForm.append(
    mkField('Section name', compName),
    mkField('Shell region', compRegion),
    symLbl,
    mkField('Offset (or =Param)', compOffset),
    mkField('Plies (thickness, material, angleDeg — supports =Param)', compLayers),
    compBtn,
  );
  compForm.onsubmit = (e) => {
    e.preventDefault();
    void host.run(async () => {
      const [regionType, ...rest] = compRegion.value.split(':');
      const layers = parseCompositeLayersText(compLayers.value);
      await postJson('/api/workspace/composites/composite-section/add', {
        name: compName.value.trim(),
        regionType,
        regionName: rest.join(':'),
        layers,
        symmetric: compSym.checked,
        offset: compOffset.value.trim() || '0',
      });
      host.setStatus(`Added composite shell section "${compName.value.trim()}".`);
    });
  };
  layupCard.body.append(
    el('div', 'm09-mini-label', 'Shell parts & sandwich mass'),
    partsList,
    el('div', 'm09-mini-label', 'Shell & composite sections'),
    sectionsList,
    compForm,
  );

  // --- Card 3: Material Orientations ---
  const orientCard = mkCard('m10-orient-card', 'Material orientations', false);
  const orientList = el('div', 'm09-list'); orientList.id = 'm10-orient-list';
  const orientForm = el('form', 'm09-subform'); orientForm.id = 'm10-orient-form';
  const oriName = el('input'); oriName.id = 'm10-ori-name'; oriName.value = 'Orient_1'; oriName.required = true;
  const oriRegion = el('select'); oriRegion.id = 'm10-ori-region';
  const oriCs = el('select'); oriCs.id = 'm10-ori-cs';
  const oriAxis = el('select'); oriAxis.id = 'm10-ori-axis';
  for (const a of ['X', 'Y', 'Z']) { const o = el('option', undefined, a); o.value = a; oriAxis.append(o); }
  const oriAngle = el('input'); oriAngle.id = 'm10-ori-angle'; oriAngle.value = '0';
  const oriDensity = el('input'); oriDensity.id = 'm10-ori-density'; oriDensity.type = 'number'; oriDensity.min = '0'; oriDensity.max = '100'; oriDensity.value = '50';
  const oriBtn = el('button', 'm09-btn primary', 'Add material orientation'); oriBtn.type = 'submit'; oriBtn.id = 'm10-ori-submit';
  const oriRow = el('div', 'numeric-pair'); oriRow.append(mkField('Reference axis', oriAxis), mkField('Rotation (° or =Eq)', oriAngle));
  orientForm.append(mkField('Name', oriName), mkField('Shell region', oriRegion), mkField('Coordinate system', oriCs), oriRow, mkField('Symbol density (%)', oriDensity), oriBtn);
  orientForm.onsubmit = (e) => {
    e.preventDefault();
    void host.run(async () => {
      const [regionType, ...rest] = oriRegion.value.split(':');
      await postJson('/api/workspace/composites/orientation/add', {
        name: oriName.value.trim(),
        regionType,
        regionName: rest.join(':'),
        coordinateSystemName: oriCs.value,
        referenceAxis: oriAxis.value,
        rotationAngleDeg: oriAngle.value.trim() || '0',
        symbolDensity: Number(oriDensity.value),
      });
      host.setStatus(`Added material orientation "${oriName.value.trim()}".`);
    });
  };
  orientCard.body.append(orientList, orientForm);

  // --- Card 4: Parameters & Batch Regeneration ---
  const paramsCard = mkCard('m10-params-card', 'Parameters & regeneration', false);
  const paramsList = el('div', 'm09-list'); paramsList.id = 'm10-params-list';
  const paramForm = el('form', 'm09-subform'); paramForm.id = 'm10-param-form';
  const pName = el('input'); pName.id = 'm10-param-name'; pName.placeholder = 'PlyAngle'; pName.required = true;
  const pVal = el('input'); pVal.id = 'm10-param-value'; pVal.placeholder = '30 or =15*2'; pVal.required = true;
  const pBtn = el('button', 'm09-btn primary', 'Add parameter'); pBtn.type = 'submit'; pBtn.id = 'm10-param-submit';
  const pRow = el('div', 'numeric-pair'); pRow.append(mkField('Name', pName), mkField('Value / =Equation', pVal));
  paramForm.append(pRow, pBtn);
  paramForm.onsubmit = (e) => {
    e.preventDefault();
    void host.run(async () => {
      await postJson('/api/workspace/composites/parameter/add', { name: pName.value.trim(), value: pVal.value.trim() });
      pName.value = ''; pVal.value = '';
      host.setStatus('Added model parameter.');
    });
  };

  const regenForm = el('form', 'm09-subform'); regenForm.id = 'm10-regen-form';
  const regenIn = el('textarea'); regenIn.id = 'm10-regen-input'; regenIn.rows = 2;
  regenIn.placeholder = 'T=0.3; A=-45  (or paste .pmp semicolon lines)';
  const regenBtn = el('button', 'm09-btn', 'Regenerate parameters'); regenBtn.type = 'submit'; regenBtn.id = 'm10-regen-submit';
  regenForm.append(el('div', 'm09-mini-label', 'Batch parameter regeneration (.pmp or key=value)'), regenIn, regenBtn);
  regenForm.onsubmit = (e) => {
    e.preventDefault();
    void host.run(async () => {
      const res = await postJson('/api/workspace/composites/parameters/regenerate', { overrides: regenIn.value }) as { extra?: { updatedCount?: number } };
      host.setStatus(`Regenerated ${res.extra?.updatedCount ?? 0} parameter(s) and updated composite layups.`);
    });
  };
  paramsCard.body.append(paramsList, paramForm, regenForm);

  // --- Card 5: Discrete Orientations XML & Code_Aster Handoff (M10-T03 / M10-T04) ---
  const discreteCard = mkCard('m10-discrete-card', 'Discrete orientations XML & Code_Aster', false);
  const discreteForm = el('form', 'm09-subform'); discreteForm.id = 'm10-discrete-form';
  const discRegion = el('select'); discRegion.id = 'm10-disc-region';
  const discMat = el('select'); discMat.id = 'm10-disc-mat';
  const discPrefix = el('input'); discPrefix.id = 'm10-disc-prefix'; discPrefix.value = 'DiscreteZone';
  const discXml = el('textarea'); discXml.id = 'm10-disc-xml'; discXml.rows = 4; discXml.placeholder = '<DiscreteOrientations>...</DiscreteOrientations>';
  const discSampleBtn = el('button', 'm09-btn', 'Load sample XML'); discSampleBtn.type = 'button'; discSampleBtn.id = 'm10-disc-sample';
  discSampleBtn.onclick = () => { discXml.value = buildSampleDiscreteOrientationsXml(); };
  const discSubmitBtn = el('button', 'm09-btn primary', 'Map discrete XML zones'); discSubmitBtn.type = 'submit'; discSubmitBtn.id = 'm10-disc-submit';
  const discRow = el('div', 'm09-inline-row'); discRow.append(discSampleBtn, discSubmitBtn);
  const discReportBox = el('div', 'hint'); discReportBox.id = 'm10-disc-report';
  discreteForm.append(
    mkField('Target shell region', discRegion),
    mkField('Ply material', discMat),
    mkField('Zone prefix', discPrefix),
    mkField('DiscreteOrientations XML', discXml),
    discRow,
    discReportBox,
  );
  discreteForm.onsubmit = (e) => {
    e.preventDefault();
    void host.run(async () => {
      const [regionType, ...rest] = discRegion.value.split(':');
      const res = await postJson('/api/workspace/composites/discrete-orientations-xml', {
        xmlContent: discXml.value,
        regionType,
        regionName: rest.join(':'),
        materialName: discMat.value,
        prefix: discPrefix.value.trim() || 'DiscreteZone',
        symmetric: false,
      }) as { extra?: { report?: DiscreteOrientationImportReportView } };
      lastDiscreteReport = res.extra?.report ?? null;
      renderDiscreteReport();
      host.setStatus(`Mapped ${lastDiscreteReport?.zones.length ?? 0} discrete layup zone(s) across ${lastDiscreteReport?.totalShellElementsMapped ?? 0} shell element(s).`);
    });
  };

  const asterBtn = el('button', 'm09-btn', 'Download Code_Aster composite handoff (.zip)');
  asterBtn.type = 'button';
  asterBtn.id = 'm10-code-aster-btn';
  asterBtn.onclick = () => void host.run(async () => {
    const resp = await host.api('/api/workspace/download/code-aster');
    const url = URL.createObjectURL(await resp.blob());
    const a = document.createElement('a');
    a.href = url;
    a.download = 'code-aster-composite-handoff.zip';
    document.body.append(a); a.click(); a.remove();
    setTimeout(() => URL.revokeObjectURL(url), 60000);
    host.setStatus('Downloaded Code_Aster DKT / DEFI_COMPOSITE handoff bundle (unqualified_handoff_only; run_aster unavailable on host).');
  });

  const guiInventoryBox = el('div', 'm09-list'); guiInventoryBox.id = 'm10-gui-inventory';
  discreteCard.body.append(
    discreteForm,
    el('div', 'm09-mini-label', 'Code_Aster composite handoff (M10-T04)'),
    asterBtn,
    el('div', 'm09-mini-label', 'GUI-only composite command parity (M10-T03)'),
    guiInventoryBox,
  );

  rootBody.append(glyphBar, laminaCard.details, layupCard.details, orientCard.details, paramsCard.details, discreteCard.details);
  rootCard.append(rootSummary, rootBody);
  container.replaceChildren(rootCard);

  async function postJson(path: string, body: unknown): Promise<unknown> {
    const resp = await host.api(path, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(body),
    });
    const data = await resp.json() as { composites?: CompositeOverviewView; glyphs?: OrientationGlyphTriadView[]; extra?: unknown };
    if (data.composites) overview = data.composites;
    if (data.glyphs) triads = data.glyphs;
    await host.refresh();
    await host.displayScene();
    render();
    syncGlyphs();
    return data;
  }

  function renderDiscreteReport(): void {
    if (!lastDiscreteReport) { discReportBox.textContent = ''; return; }
    const zones = lastDiscreteReport.zones.map(z => `SP#${z.stackingPointId}: ${z.elementCount} elems, ${z.layerCount} plies, t=${z.totalThickness.toPrecision(4)}`).join(' · ');
    discReportBox.textContent = `Mapped ${lastDiscreteReport.totalShellElementsMapped} shell elems (${lastDiscreteReport.unitsLength}/${lastDiscreteReport.unitsAngle}): ${zones}`;
  }

  function fillRegionSelect(sel: HTMLSelectElement, regions: readonly { name: string; regionType: string; elements: number }[]): void {
    const prev = sel.value;
    sel.replaceChildren();
    for (const r of regions) {
      const opt = el('option', undefined, `${r.name} (${r.regionType === 'PartName' ? 'Part' : 'ElSet'}, ${r.elements})`);
      opt.value = `${r.regionType}:${r.name}`;
      sel.append(opt);
    }
    if (prev && Array.from(sel.options).some(o => o.value === prev)) sel.value = prev;
  }

  function fillSimpleSelect(sel: HTMLSelectElement, items: readonly string[]): void {
    const prev = sel.value;
    sel.replaceChildren();
    for (const item of items) {
      const opt = el('option', undefined, item);
      opt.value = item;
      sel.append(opt);
    }
    if (prev && items.includes(prev)) sel.value = prev;
  }

  function render(): void {
    if (!overview || !host.hasActiveProject() || host.isReadOnly()) {
      container.hidden = true;
      return;
    }
    container.hidden = false;
    rootBadge.textContent = overview.hasShellMesh
      ? `${overview.shellParts.length} shell · ${overview.compositeSections.length} layup`
      : 'Solid';
    if (overview.hasShellMesh && !rootCard.dataset.userToggled) {
      rootCard.open = true;
    }

    fillSimpleSelect(strMat, overview.availableMaterials);
    fillSimpleSelect(discMat, overview.availableMaterials);
    fillSimpleSelect(oriCs, overview.availableCoordinateSystems);
    fillRegionSelect(compRegion, overview.shellRegions);
    fillRegionSelect(oriRegion, overview.shellRegions);
    fillRegionSelect(discRegion, overview.shellRegions);

    // Lamina list
    laminaList.replaceChildren();
    for (const lam of overview.laminaMaterials) {
      const row = el('div', 'm09-item');
      const info = el('div', 'm09-item-info');
      info.append(
        el('strong', undefined, lam.name),
        el('span', 'muted', `E1=${lam.e1}, E2=${lam.e2}, ν12=${lam.nu12}, ν23=${lam.nu23.toFixed(3)}, G12=${lam.g12}${lam.density ? `, ρ=${lam.density}` : ''}`),
      );
      row.append(info);
      laminaList.append(row);
    }

    // Strength list
    strengthList.replaceChildren();
    for (const s of overview.compositeStrengths) {
      const row = el('div', 'm09-item');
      const info = el('div', 'm09-item-info');
      info.append(
        el('strong', undefined, `${s.materialName} · Strength`),
        el('span', 'muted', `Xt=${s.xt}, Xc=${s.xc}, Yt=${s.yt}, Yc=${s.yc}, S12=${s.s12}, F12=${s.f12}`),
      );
      const del = el('button', 'm09-chip-btn danger', '×');
      del.type = 'button';
      del.onclick = () => void host.run(async () => {
        await postJson('/api/workspace/composites/strength/delete', { materialName: s.materialName });
        host.setStatus(`Removed composite strength from "${s.materialName}".`);
      });
      row.append(info, del);
      strengthList.append(row);
    }

    // Shell parts + element type + mass
    partsList.replaceChildren();
    for (const p of overview.shellParts) {
      const row = el('div', 'm09-item');
      const info = el('div', 'm09-item-info');
      const etype = [p.parabolicQuadType, p.linearQuadType, p.parabolicTriaType, p.linearTriaType].filter(t => t && t !== 'None').join('/');
      const massText = p.mass !== null ? `mass=${p.mass.toPrecision(5)}` : (p.massWarnings[0] ?? 'no mass');
      info.append(
        el('strong', undefined, `${p.partName} (${etype || 'Shell'})`),
        el('span', p.massWarnings.length > 0 ? 'm09-err' : 'muted', `${p.elementCount} el · A=${p.surfaceArea.toPrecision(5)} · ${massText}`),
      );
      const acts = el('div', 'm09-item-actions');
      if (p.parabolicQuadType !== 'None') {
        const nextType = p.parabolicQuadType === 'S8R' ? 'S8' : 'S8R';
        const btn = el('button', 'm09-chip-btn', `→ ${nextType}`);
        btn.type = 'button';
        btn.onclick = () => void host.run(async () => {
          await postJson('/api/workspace/composites/element-type', {
            parts: [p.partName],
            topologyKind: 'parabolic_quad',
            elementType: nextType,
          });
          host.setStatus(`Set ${p.partName} parabolic quad formulation to ${nextType}.`);
        });
        acts.append(btn);
      }
      row.append(info, acts);
      partsList.append(row);
    }

    // Sections list (Composite + Shell)
    sectionsList.replaceChildren();
    for (const c of overview.compositeSections) {
      const row = el('div', 'm09-item');
      const info = el('div', 'm09-item-info');
      const layupStr = formatCompositeLayupSummary(c.layers, c.symmetric);
      info.append(
        el('strong', undefined, `${c.name} ${layupStr}`),
        el('span', c.valid ? 'muted' : 'm09-err', c.valid
          ? `${c.regionName} · ${c.solverLayerCount} plies · t=${c.totalThickness.toPrecision(4)}`
          : (c.error ?? 'Invalid')),
      );
      const del = el('button', 'm09-chip-btn danger', '×');
      del.type = 'button';
      del.onclick = () => void host.run(async () => {
        await postJson('/api/workspace/composites/section/delete', { name: c.name });
        host.setStatus(`Deleted section "${c.name}".`);
      });
      row.append(info, del);
      sectionsList.append(row);
    }
    for (const sh of overview.shellSections) {
      const row = el('div', 'm09-item');
      const info = el('div', 'm09-item-info');
      info.append(
        el('strong', undefined, `${sh.name} (Shell)`),
        el('span', sh.valid ? 'muted' : 'm09-err', sh.valid
          ? `${sh.materialName} · ${sh.regionName} · t=${sh.thickness.toPrecision(4)}`
          : (sh.error ?? 'Invalid')),
      );
      const del = el('button', 'm09-chip-btn danger', '×');
      del.type = 'button';
      del.onclick = () => void host.run(async () => {
        await postJson('/api/workspace/composites/section/delete', { name: sh.name });
        host.setStatus(`Deleted shell section "${sh.name}".`);
      });
      row.append(info, del);
      sectionsList.append(row);
    }

    // Material orientations list
    orientList.replaceChildren();
    for (const o of overview.materialOrientations) {
      const row = el('div', 'm09-item');
      const info = el('div', 'm09-item-info');
      info.append(
        el('strong', undefined, `${o.name}${o.active ? '' : ' (inactive)'}`),
        el('span', o.valid ? 'muted' : 'm09-err', `${o.regionName} · ${o.coordinateSystemName} ${o.referenceAxis} ${o.rotationAngleDeg}° · ${o.symbolDensity}%`),
      );
      const acts = el('div', 'm09-item-actions');
      const toggle = el('button', 'm09-chip-btn', o.active ? 'Off' : 'On');
      toggle.type = 'button';
      toggle.onclick = () => void host.run(async () => {
        await postJson('/api/workspace/composites/orientation/active', { name: o.name, active: !o.active });
      });
      const del = el('button', 'm09-chip-btn danger', '×');
      del.type = 'button';
      del.onclick = () => void host.run(async () => {
        await postJson('/api/workspace/composites/orientation/delete', { name: o.name });
        host.setStatus(`Deleted material orientation "${o.name}".`);
      });
      acts.append(toggle, del);
      row.append(info, acts);
      orientList.append(row);
    }

    // Parameters list
    paramsList.replaceChildren();
    for (const p of overview.parameters) {
      const row = el('div', 'm09-item');
      const info = el('div', 'm09-item-info');
      info.append(
        el('strong', undefined, p.name),
        el('span', 'muted', p.isEquation ? `${p.equation} (= ${p.value})` : String(p.value)),
      );
      const del = el('button', 'm09-chip-btn danger', '×');
      del.type = 'button';
      del.onclick = () => void host.run(async () => {
        await postJson('/api/workspace/composites/parameter/delete', { name: p.name });
      });
      row.append(info, del);
      paramsList.append(row);
    }

    // GUI-only inventory
    guiInventoryBox.replaceChildren();
    for (const cmd of overview.guiOnlyCommands) {
      const row = el('div', 'm09-item');
      const info = el('div', 'm09-item-info');
      const title = el('strong', undefined, cmd.label);
      title.style.whiteSpace = 'normal';
      const statusPill = el('span', 'm10-badge', cmd.status);
      statusPill.style.alignSelf = 'flex-start';
      info.append(
        title,
        statusPill,
        el('span', 'muted', cmd.notes),
      );
      row.append(info);
      guiInventoryBox.append(row);
    }
    renderDiscreteReport();
  }

  rootCard.addEventListener('toggle', () => { rootCard.dataset.userToggled = '1'; });

  const refresh = async () => {
    if (!host.hasActiveProject() || host.isReadOnly()) {
      overview = null;
      triads = [];
      container.hidden = true;
      host.applyDirectionalGlyphs([]);
      return;
    }
    try {
      const resp = await host.api('/api/workspace/composites');
      const data = await resp.json() as { composites: CompositeOverviewView; glyphs: OrientationGlyphTriadView[] };
      overview = data.composites;
      triads = data.glyphs ?? [];
      render();
      syncGlyphs();
    } catch {
      overview = null;
      triads = [];
      container.hidden = true;
    }
  };

  return {
    refresh,
    syncGlyphs,
    getDiagnostics: () => ({
      hasShellMesh: Boolean(overview?.hasShellMesh),
      laminaCount: overview?.laminaMaterials.length ?? 0,
      strengthCount: overview?.compositeStrengths.length ?? 0,
      compositeSectionCount: overview?.compositeSections.length ?? 0,
      orientationCount: overview?.materialOrientations.length ?? 0,
      parameterCount: overview?.parameters.length ?? 0,
      glyphsVisible: showGlyphs && triads.length > 0,
      triadCount: triads.length,
    }),
  };
}
