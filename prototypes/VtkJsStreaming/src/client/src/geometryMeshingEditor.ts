import type { ActionTreeNode } from './treeActions';

export interface MesherToolStatusView {
  id: string;
  name: string;
  available: boolean;
  status: string;
  version: string | null;
  kernelVersion: string | null;
  reason: string | null;
  capabilities: string[];
}

export interface MesherCapabilitiesView {
  meshers: MesherToolStatusView[];
}

export interface ElementTypeCountView {
  type: string;
  calculixType: string;
  count: number;
}

export interface PartMeasurementView {
  name: string;
  partId: number;
  elements: number;
  nodes: number;
  volume: number;
  surfaceArea: number;
  centerOfMass: number[];
  bounds: number[];
  elementTypes: ElementTypeCountView[];
}

export interface CadVolumeView {
  tag: number;
  bounds: number[];
  dimensions: number[];
  surfaceTags: number[];
  physicalNames: string[];
}

export interface CadFaceView {
  tag: number;
  meshSurfaceName: string | null;
  bounds: number[];
  dimensions: number[];
  curveTags: number[];
  physicalNames: string[];
  meshFaceCount: number;
  area: number;
}

export interface GmshSizeBoxView {
  meshSize: number;
  xMin: number; yMin: number; zMin: number;
  xMax: number; yMax: number; zMax: number;
}

export interface GmshFaceSizeView {
  faceTag: number;
  meshSize: number;
  transitionDistance: number;
}

export interface GmshSetupSummaryView {
  maximumElementSize: number;
  minimumElementSize: number | null;
  algorithm: string;
  optimize: boolean;
  secondOrder: boolean;
  sizeBox?: GmshSizeBoxView | null;
  faceSize?: GmshFaceSizeView | null;
}

export interface GeometryInspectionView {
  hasGeometry: boolean;
  fileName: string | null;
  format: string | null;
  bytes: number;
  sha256: string | null;
  supportsCadEditing: boolean;
  supportsFaceSizing: boolean;
  bounds: number[] | null;
  dimensions: number[] | null;
  totalVolume: number;
  totalSurfaceArea: number;
  centerOfMass: number[] | null;
  topology: { points: number; curves: number; surfaces: number; volumes: number; physicalGroups: number } | null;
  volumes: CadVolumeView[];
  faces: CadFaceView[];
  physicalGroups: { dimension: number; tag: number; name: string }[];
  meshingSetup: GmshSetupSummaryView | null;
  partMeasurements: PartMeasurementView[];
  elementTypes: ElementTypeCountView[];
  capabilities: MesherCapabilitiesView;
}

export interface CadOperationReportView {
  operation: string;
  outputFormat: string;
  beforeVolumes: number;
  afterVolumes: number;
  beforeSurfaces: number;
  afterSurfaces: number;
  beforeCurves: number;
  afterCurves: number;
  beforePoints: number;
  afterPoints: number;
  faceSizingInvalidated: boolean;
  warnings: string[];
  nodes: number;
  elements: number;
  elementTypes: ElementTypeCountView[];
}

export interface GeometryStateView {
  hasProject: boolean;
  geometry?: GeometryInspectionView | null;
}

export interface GeometryHooks {
  readonly fetchGeometry: () => Promise<GeometryInspectionView>;
  readonly downloadCad: (format: string, volumeTag?: number, stlSize?: number) => void;
  readonly openAction: (action: string) => void;
}

export const GEOMETRY_IMPORT_EXTENSIONS = new Set([
  '.step', '.stp', '.iges', '.igs', '.brep', '.geo', '.stl',
]);

export function isGeometryFileName(fileName: string): boolean {
  const dot = fileName.lastIndexOf('.');
  if (dot < 0) return false;
  return GEOMETRY_IMPORT_EXTENSIONS.has(fileName.slice(dot).toLowerCase());
}

const GEOMETRY_ACTIONS = new Set([
  'geometry-info',
  'geometry-remesh',
  'geometry-transform',
  'geometry-edit',
  'geometry-export',
]);

export function isGeometryMeshingAction(action: string): boolean {
  return GEOMETRY_ACTIONS.has(action);
}

function addInput(parent: HTMLElement, name: string, label: string, value: string | number = '', type = 'text', required = true): HTMLInputElement {
  const wrapper = document.createElement('label');
  wrapper.className = 'field';
  wrapper.textContent = label;
  const control = document.createElement('input');
  control.name = name;
  control.type = type;
  control.required = required;
  control.value = String(value);
  if (type === 'number') control.step = 'any';
  else control.maxLength = 128;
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

function addCheckbox(parent: HTMLElement, name: string, label: string, checked = false): HTMLInputElement {
  const wrapper = document.createElement('label');
  wrapper.className = 'selection-check';
  const cb = document.createElement('input');
  cb.type = 'checkbox';
  cb.name = name;
  cb.checked = checked;
  wrapper.append(cb, ' ' + label);
  parent.append(wrapper);
  return cb;
}

function addHint(parent: HTMLElement, text: string): HTMLParagraphElement {
  const p = document.createElement('p');
  p.className = 'hint';
  p.textContent = text;
  parent.append(p);
  return p;
}

function addTripleRow(parent: HTMLElement, heading: string, fields: Array<[string, string, number]>): HTMLDivElement {
  const box = document.createElement('div');
  box.className = 'var-grid-box';
  const title = document.createElement('div');
  title.className = 'var-grid-title';
  title.textContent = heading;
  const grid = document.createElement('div');
  grid.className = 'numeric-triple';
  for (const [name, label, value] of fields) addInput(grid, name, label, value, 'number');
  box.append(title, grid);
  parent.append(box);
  return box;
}

function parseSelectedTag(selected: ActionTreeNode | undefined, prefix: string): number | undefined {
  if (!selected?.key.startsWith(prefix)) return undefined;
  const parsed = Number(selected.key.slice(prefix.length));
  return Number.isInteger(parsed) && parsed > 0 ? parsed : undefined;
}

function formatNum(value: number | null | undefined): string {
  if (value === null || value === undefined || !Number.isFinite(value)) return '—';
  if (Math.abs(value) >= 1e5 || (Math.abs(value) > 0 && Math.abs(value) < 1e-3)) return value.toExponential(3);
  return Number(value.toPrecision(5)).toString();
}

function renderGeometryInfoBody(parent: HTMLElement, info: GeometryInspectionView, hooks: GeometryHooks): void {
  parent.replaceChildren();
  const stats = document.createElement('div');
  stats.className = 'probe-stats';
  const dims = info.dimensions ? info.dimensions.map(v => formatNum(v)).join(' × ') : '—';
  const com = info.centerOfMass ? `(${info.centerOfMass.map(v => formatNum(v)).join(', ')})` : '—';
  const elemSummary = info.elementTypes.length > 0
    ? info.elementTypes.map(t => `${t.calculixType}: ${t.count}`).join(', ')
    : '—';
  const pairs: Array<[string, string]> = [
    ['Source CAD', info.hasGeometry ? `${info.fileName} (${info.format})` : 'None (mesh-only project)'],
    ['Dimensions (ΔX×ΔY×ΔZ)', dims],
    ['Solid volume', formatNum(info.totalVolume)],
    ['Surface area', formatNum(info.totalSurfaceArea)],
    ['Center of mass', com],
    ['Element families', elemSummary],
  ];
  if (info.topology) {
    pairs.push([
      'CAD topology',
      `${info.topology.volumes} vol · ${info.topology.surfaces} faces · ${info.topology.curves} edges · ${info.topology.points} pts`,
    ]);
  }
  if (info.sha256) {
    pairs.push(['Source SHA-256', info.sha256.slice(0, 16) + '…']);
  }
  for (const [label, value] of pairs) {
    const card = document.createElement('div');
    card.className = 'probe-stat';
    const s = document.createElement('span'); s.textContent = label;
    const st = document.createElement('strong'); st.textContent = value;
    card.append(s, st);
    stats.append(card);
  }
  parent.append(stats);

  if (info.hasGeometry) {
    const quick = document.createElement('div');
    quick.className = 'selection-buttons cad-export-row';
    const remeshBtn = document.createElement('button');
    remeshBtn.type = 'button'; remeshBtn.className = 'primary'; remeshBtn.textContent = 'Remesh…';
    remeshBtn.onclick = () => hooks.openAction('geometry-remesh');
    quick.append(remeshBtn);
    if (info.supportsCadEditing) {
      const splitBtn = document.createElement('button');
      splitBtn.type = 'button'; splitBtn.textContent = 'Split / Edit…';
      splitBtn.onclick = () => hooks.openAction('geometry-edit');
      const stepBtn = document.createElement('button');
      stepBtn.type = 'button'; stepBtn.textContent = 'Export STEP';
      stepBtn.onclick = () => hooks.downloadCad('step');
      const brepBtn = document.createElement('button');
      brepBtn.type = 'button'; brepBtn.textContent = 'Export BREP';
      brepBtn.onclick = () => hooks.downloadCad('brep');
      quick.append(splitBtn, stepBtn, brepBtn);
    }
    const stlBtn = document.createElement('button');
    stlBtn.type = 'button'; stlBtn.textContent = 'Export STL';
    stlBtn.onclick = () => hooks.downloadCad('stl');
    quick.append(stlBtn);
    parent.append(quick);
  }

  // Installed mesher capabilities (honest reporting: available vs blocked_unavailable)
  const capBox = document.createElement('div');
  capBox.className = 'var-grid-box';
  const capTitle = document.createElement('div');
  capTitle.className = 'var-grid-title';
  capTitle.textContent = 'Native mesher & CAD kernel status';
  capBox.append(capTitle);
  for (const tool of info.capabilities.meshers) {
    const row = document.createElement('div');
    row.className = 'mesher-cap-row';
    const nameEl = document.createElement('strong');
    nameEl.textContent = tool.name + (tool.version ? ` ${tool.version}` : '') + (tool.kernelVersion ? ` (OCC ${tool.kernelVersion})` : '');
    const badge = document.createElement('span');
    badge.className = tool.available ? 'cap-badge cap-available' : 'cap-badge cap-blocked';
    badge.textContent = tool.available ? 'Available' : 'Unavailable (blocked)';
    row.append(nameEl, badge);
    if (tool.reason) {
      const reason = document.createElement('div');
      reason.className = 'muted cap-reason';
      reason.textContent = tool.reason;
      row.append(reason);
    }
    capBox.append(row);
  }
  parent.append(capBox);
}

export function renderGeometryMeshingEditor(
  parent: HTMLElement,
  action: string,
  state: GeometryStateView,
  selected: ActionTreeNode | undefined,
  applyButton: HTMLButtonElement,
  hooks: GeometryHooks,
): void {
  const info = state.geometry;
  applyButton.hidden = false;
  applyButton.disabled = !state.hasProject;

  if (action === 'geometry-info') {
    applyButton.hidden = true;
    const body = document.createElement('div');
    parent.append(body);
    if (info) {
      renderGeometryInfoBody(body, info, hooks);
    } else {
      body.textContent = 'Loading geometry metadata and mesher capabilities…';
      void hooks.fetchGeometry()
        .then(fresh => renderGeometryInfoBody(body, fresh, hooks))
        .catch(err => { body.textContent = 'Failed to inspect geometry: ' + (err instanceof Error ? err.message : String(err)); });
    }
    return;
  }

  if (action === 'geometry-export') {
    applyButton.hidden = true;
    if (!info?.hasGeometry) {
      addHint(parent, 'Import a STEP, IGES, BREP, GEO or STL file first to export CAD geometry.');
      return;
    }
    const formatOptions: Array<[string, string]> = info.supportsCadEditing
      ? [['step', 'STEP assembly (.step)'], ['brep', 'OpenCASCADE B-Rep (.brep)'], ['iges', 'IGES (.iges)'], ['stl', 'Tessellated surface (.stl)'], ['source', `Original retained source (${info.fileName})`]]
      : [['stl', 'Surface mesh (.stl)'], ['source', `Original retained source (${info.fileName})`]];
    const fmtSel = addSelect(parent, 'exportFormat', 'Export format', formatOptions, info.supportsCadEditing ? 'step' : 'source');
    const selectedVol = parseSelectedTag(selected, 'model/geometry/volumes/');
    const volOptions: Array<[string, string]> = [
      ['', `Entire assembly (${info.volumes.length || 1} volume${info.volumes.length === 1 ? '' : 's'})`],
      ...info.volumes.map(v => [String(v.tag), `Volume ${v.tag} (${v.dimensions.map(d => formatNum(d)).join(' × ')})`] as [string, string]),
    ];
    const volSel = addSelect(parent, 'volumeTag', 'Scope', volOptions, selectedVol ? String(selectedVol) : '');
    const stlInput = addInput(parent, 'stlSize', 'STL max edge size (optional)', info.meshingSetup?.maximumElementSize ?? '', 'number', false);
    const syncExport = () => {
      volSel.parentElement!.hidden = !info.supportsCadEditing || fmtSel.value === 'source';
      stlInput.parentElement!.hidden = fmtSel.value !== 'stl' || !info.supportsCadEditing;
    };
    fmtSel.onchange = syncExport;
    syncExport();
    const dlBtn = document.createElement('button');
    dlBtn.type = 'button';
    dlBtn.id = 'cad-export-download';
    dlBtn.className = 'primary';
    dlBtn.textContent = 'Download CAD file';
    dlBtn.style.width = '100%';
    dlBtn.onclick = () => {
      const vol = volSel.value ? Number(volSel.value) : undefined;
      const stl = stlInput.value.trim() ? Number(stlInput.value) : undefined;
      hooks.downloadCad(fmtSel.value, vol, stl);
    };
    parent.append(dlBtn);
    addHint(parent, 'Exports joined assemblies or an individual solid volume from the retained OpenCASCADE B-Rep.');
    return;
  }

  if (action === 'geometry-remesh') {
    if (!info?.hasGeometry) {
      addHint(parent, 'This project has no retained CAD/STL geometry. Import a STEP, IGES, BREP, GEO or STL file to configure and run Gmsh.');
      applyButton.disabled = true;
      return;
    }
    const setup = info.meshingSetup;
    const defaultMax = setup?.maximumElementSize ?? (info.dimensions ? Number((Math.hypot(...info.dimensions) / 10).toPrecision(2)) : 5);
    const mesherOptions: Array<[string, string]> = (info.capabilities.meshers ?? []).map(m => [
      m.id,
      m.available ? `${m.name}${m.version ? ` (${m.version})` : ''}` : `${m.name} — unavailable (blocked)`,
    ]);
    if (mesherOptions.length === 0) mesherOptions.push(['gmsh', 'Gmsh (OpenCASCADE)']);
    addSelect(parent, 'mesher', 'Mesher backend', mesherOptions, 'gmsh');

    const pair = document.createElement('div');
    pair.className = 'numeric-pair';
    addInput(pair, 'maxSize', 'Max element size', defaultMax, 'number', true);
    addInput(pair, 'minSize', 'Min element size (opt.)', setup?.minimumElementSize ?? '', 'number', false);
    parent.append(pair);

    const algoPair = document.createElement('div');
    algoPair.className = 'numeric-pair';
    addSelect(algoPair, 'algorithm', '3D Algorithm', [
      ['Automatic', 'Automatic'],
      ['Delaunay', 'Delaunay'],
      ['Frontal', 'Frontal'],
      ['Hxt', 'HXT (Fast Delaunay)'],
    ], setup?.algorithm ?? 'Automatic');
    addSelect(algoPair, 'order', 'Element order', [
      ['1', '1st order (Linear C3D4 / C3D8)'],
      ['2', '2nd order (Quadratic C3D10 / C3D20)'],
    ], setup?.secondOrder ? '2' : '1');
    parent.append(algoPair);

    addCheckbox(parent, 'optimize', 'Optimize 3D solid mesh quality (Netgen/Gmsh smoothing)', setup?.optimize ?? false);

    // Structured / Transfinite hex controls
    const structuredCb = addCheckbox(parent, 'transfiniteRecombine', 'Structured transfinite hexahedral mesh (6-faced blocks)', false);
    const divsInput = addInput(parent, 'transfiniteDivisions', 'Transfinite edge divisions (2–50)', 4, 'number', false);
    divsInput.min = '2'; divsInput.max = '50'; divsInput.step = '1';
    const syncStructured = () => {
      divsInput.parentElement!.hidden = !structuredCb.checked;
    };
    structuredCb.onchange = syncStructured;
    syncStructured();

    // Optional local box refinement (BoxMeshSize)
    const boxCb = addCheckbox(parent, 'useSizeBox', 'Local refinement box (BoxMeshSize)', !!setup?.sizeBox);
    const boxPanel = document.createElement('div');
    parent.append(boxPanel);
    const b = info.bounds ?? [0, 0, 0, 10, 10, 10];
    const sb = setup?.sizeBox ?? {
      meshSize: Number((defaultMax * 0.5).toPrecision(3)),
      xMin: b[0]!, yMin: b[1]!, zMin: b[2]!,
      xMax: (b[0]! + b[3]!) * 0.5, yMax: b[4]!, zMax: b[5]!,
    };
    addInput(boxPanel, 'boxSize', 'Box target size', sb.meshSize, 'number', false);
    addTripleRow(boxPanel, 'Box minimum corner', [['boxXMin', 'Xmin', sb.xMin], ['boxYMin', 'Ymin', sb.yMin], ['boxZMin', 'Zmin', sb.zMin]]);
    addTripleRow(boxPanel, 'Box maximum corner', [['boxXMax', 'Xmax', sb.xMax], ['boxYMax', 'Ymax', sb.yMax], ['boxZMax', 'Zmax', sb.zMax]]);
    const syncBox = () => { boxPanel.hidden = !boxCb.checked; };
    boxCb.onchange = syncBox;
    syncBox();

    // Optional CAD face refinement (CadFaceMeshSize)
    const clickedFaceTag = parseSelectedTag(selected, 'model/geometry/faces/');
    const canFaceSize = info.supportsFaceSizing && info.faces.length > 0;
    const faceCb = addCheckbox(parent, 'useFaceSize', 'Local CAD face refinement (CadFaceMeshSize)', !!setup?.faceSize || clickedFaceTag !== undefined);
    faceCb.disabled = !canFaceSize;
    const facePanel = document.createElement('div');
    parent.append(facePanel);
    if (canFaceSize) {
      const chosenTag = clickedFaceTag ?? setup?.faceSize?.faceTag ?? info.faces[0]!.tag;
      addSelect(facePanel, 'faceTag', 'Target CAD face', info.faces.map(f => [
        String(f.tag),
        `${f.meshSurfaceName ?? `Face ${f.tag}`} (tag ${f.tag} · area ${formatNum(f.area)})`,
      ]), String(chosenTag));
      const fPair = document.createElement('div');
      fPair.className = 'numeric-pair';
      addInput(fPair, 'faceMeshSize', 'Face size', setup?.faceSize?.meshSize ?? Number((defaultMax * 0.4).toPrecision(3)), 'number', false);
      addInput(fPair, 'faceTransition', 'Transition distance', setup?.faceSize?.transitionDistance ?? Number((defaultMax * 2).toPrecision(3)), 'number', false);
      facePanel.append(fPair);
    } else {
      addHint(facePanel, 'CAD face sizing requires retained STEP, IGES or BREP topology.');
    }
    const syncFace = () => { facePanel.hidden = !faceCb.checked || !canFaceSize; };
    faceCb.onchange = syncFace;
    syncFace();

    addHint(parent, 'Runs Gmsh in a bounded managed job. Cancellation or invalid settings leave the current project unchanged.');
    return;
  }

  if (action === 'geometry-transform') {
    if (!info?.supportsCadEditing) {
      addHint(parent, 'CAD transforms require retained STEP, IGES or BREP geometry.');
      applyButton.disabled = true;
      return;
    }
    const opSel = addSelect(parent, 'operation', 'CAD transform', [
      ['Translate', 'Translate (Move / Copy)'],
      ['Rotate', 'Rotate around axis'],
      ['Scale', 'Scale (Dilate)'],
      ['Mirror', 'Mirror across plane (Symmetry)'],
    ], 'Translate');

    const selectedVol = parseSelectedTag(selected, 'model/geometry/volumes/');
    if (info.volumes.length > 0) {
      const box = document.createElement('div');
      box.className = 'var-grid-box';
      const title = document.createElement('div');
      title.className = 'var-grid-title';
      title.textContent = 'Target CAD volumes';
      const grid = document.createElement('div');
      grid.className = 'var-grid';
      for (const vol of info.volumes) {
        const chip = document.createElement('label');
        chip.className = 'var-chip';
        const cb = document.createElement('input');
        cb.type = 'checkbox'; cb.name = 'cadVolumeTag'; cb.value = String(vol.tag);
        cb.checked = selectedVol !== undefined ? vol.tag === selectedVol : true;
        chip.append(cb, `Volume ${vol.tag}`);
        grid.append(chip);
      }
      box.append(title, grid);
      parent.append(box);
    }

    addCheckbox(parent, 'copy', 'Copy CAD solid(s) (keep original volume)', false);
    const params = document.createElement('div');
    parent.append(params);
    const renderParams = () => {
      params.replaceChildren();
      const op = opSel.value;
      if (op === 'Translate') {
        const defaultShift = info.dimensions ? Number((info.dimensions[0]! * 1.2).toPrecision(3)) : 10;
        addTripleRow(params, 'Translation vector', [['dx', 'dX', defaultShift], ['dy', 'dY', 0], ['dz', 'dZ', 0]]);
      } else if (op === 'Rotate') {
        addTripleRow(params, 'Axis origin', [['originX', 'X', 0], ['originY', 'Y', 0], ['originZ', 'Z', 0]]);
        addTripleRow(params, 'Axis direction', [['axisX', 'nX', 0], ['axisY', 'nY', 0], ['axisZ', 'nZ', 1]]);
        addInput(params, 'angleDeg', 'Rotation angle (degrees)', 90, 'number');
      } else if (op === 'Scale') {
        addTripleRow(params, 'Scale center', [['originX', 'X', 0], ['originY', 'Y', 0], ['originZ', 'Z', 0]]);
        addTripleRow(params, 'Scale factors', [['scaleX', 'sX', 1.5], ['scaleY', 'sY', 1.5], ['scaleZ', 'sZ', 1.5]]);
      } else {
        addTripleRow(params, 'Mirror plane point', [['originX', 'X', 0], ['originY', 'Y', 0], ['originZ', 'Z', 0]]);
        addTripleRow(params, 'Mirror plane normal', [['axisX', 'nX', 1], ['axisY', 'nY', 0], ['axisZ', 'nZ', 0]]);
      }
    };
    opSel.onchange = renderParams;
    renderParams();
    addHint(parent, 'Transforms the OpenCASCADE B-Rep, captures updated topology, clears stale face sizing, and remeshes cleanly.');
    return;
  }

  if (action === 'geometry-edit') {
    if (!info?.supportsCadEditing) {
      addHint(parent, 'CAD splitting, booleans, repair and face extrusions require retained STEP, IGES or BREP geometry.');
      applyButton.disabled = true;
      return;
    }
    const clickedFaceTag = parseSelectedTag(selected, 'model/geometry/faces/');
    const defaultOp = clickedFaceTag !== undefined ? 'SweepFace' : 'SplitByPlane';
    const opSel = addSelect(parent, 'operation', 'OpenCASCADE operation', [
      ['SplitByPlane', 'Split solid by plane (conformal cells)'],
      ['BooleanFuse', 'Boolean Fuse / Union volumes'],
      ['BooleanFragment', 'Boolean Fragment / Imprint shared faces'],
      ['BooleanCut', 'Boolean Cut / Subtract tool volume'],
      ['RepairHeal', 'CAD Repair / Heal & Coherence'],
      ['DeleteVolume', 'Delete CAD volume'],
      ['SweepFace', 'Sweep / Extrude CAD face (structured)'],
      ['RevolveFace', 'Revolve CAD face around axis (structured)'],
    ], defaultOp);

    const params = document.createElement('div');
    parent.append(params);
    const b = info.bounds ?? [0, 0, 0, 10, 10, 10];
    const mid = [(b[0]! + b[3]!) * 0.5, (b[1]! + b[4]!) * 0.5, (b[2]! + b[5]!) * 0.5];

    const renderParams = () => {
      params.replaceChildren();
      const op = opSel.value;
      if (op === 'SplitByPlane') {
        const presetRow = document.createElement('div');
        presetRow.className = 'selection-buttons';
        for (const [label, nx, ny, nz] of [['Mid X plane', 1, 0, 0], ['Mid Y plane', 0, 1, 0], ['Mid Z plane', 0, 0, 1]] as const) {
          const btn = document.createElement('button');
          btn.type = 'button';
          btn.textContent = label;
          btn.onclick = () => {
            (params.querySelector('[name=originX]') as HTMLInputElement).value = String(mid[0]);
            (params.querySelector('[name=originY]') as HTMLInputElement).value = String(mid[1]);
            (params.querySelector('[name=originZ]') as HTMLInputElement).value = String(mid[2]);
            (params.querySelector('[name=normalX]') as HTMLInputElement).value = String(nx);
            (params.querySelector('[name=normalY]') as HTMLInputElement).value = String(ny);
            (params.querySelector('[name=normalZ]') as HTMLInputElement).value = String(nz);
          };
          presetRow.append(btn);
        }
        params.append(presetRow);
        addTripleRow(params, 'Plane origin', [['originX', 'X', mid[0]!], ['originY', 'Y', mid[1]!], ['originZ', 'Z', mid[2]!]]);
        addTripleRow(params, 'Plane normal', [['normalX', 'nX', 1], ['normalY', 'nY', 0], ['normalZ', 'nZ', 0]]);
        addHint(params, 'Fragments target volume(s) across the plane with a shared conformal interface for multi-part meshing.');
      } else if (op === 'BooleanFuse' || op === 'BooleanFragment') {
        if (info.volumes.length < 2) {
          addHint(params, `${op} requires at least 2 CAD volumes (currently ${info.volumes.length}). Copy or split a solid first.`);
        } else {
          addHint(params, `Operates on all ${info.volumes.length} CAD volumes (${info.volumes.map(v => 'Vol ' + v.tag).join(', ')}).`);
        }
      } else if (op === 'BooleanCut') {
        const opts = info.volumes.map(v => [String(v.tag), `Volume ${v.tag}`] as [string, string]);
        addSelect(params, 'targetVolume', 'Target volume (keep)', opts, opts[0]?.[0]);
        addSelect(params, 'toolVolume', 'Tool volume (subtract)', opts, opts[1]?.[0] ?? opts[0]?.[0]);
      } else if (op === 'RepairHeal') {
        addInput(params, 'tolerance', 'OpenCASCADE healing tolerance', 1e-6, 'number');
        addHint(params, 'Applies OpenCASCADE AutoFix, degenerate/small-edge repair, face sewing and Coherence. Reports entity count deltas and warnings honestly.');
      } else if (op === 'DeleteVolume') {
        const opts = info.volumes.map(v => [String(v.tag), `Volume ${v.tag}`] as [string, string]);
        addSelect(params, 'deleteVolume', 'CAD volume to remove', opts, opts[opts.length - 1]?.[0]);
        addHint(params, 'Removes the selected CAD volume while retaining at least one solid volume.');
      } else if (op === 'SweepFace' || op === 'RevolveFace') {
        const faceOpts = info.faces.map(f => [
          String(f.tag),
          `${f.meshSurfaceName ?? `Face ${f.tag}`} (tag ${f.tag})`,
        ] as [string, string]);
        addSelect(params, 'faceTag', 'Source CAD face', faceOpts, clickedFaceTag ? String(clickedFaceTag) : faceOpts[0]?.[0]);
        if (op === 'SweepFace') {
          addTripleRow(params, 'Sweep vector', [['dx', 'dX', 0], ['dy', 'dY', 0], ['dz', 'dZ', 10]]);
        } else {
          addTripleRow(params, 'Revolve axis origin', [['originX', 'X', 0], ['originY', 'Y', 0], ['originZ', 'Z', 0]]);
          addTripleRow(params, 'Revolve axis direction', [['axisX', 'nX', 0], ['axisY', 'nY', 1], ['axisZ', 'nZ', 0]]);
          addInput(params, 'angleDeg', 'Revolve angle (degrees, < 360)', 90, 'number');
        }
        addInput(params, 'layers', 'Structured layers (1–50)', 4, 'number');
        addCheckbox(params, 'recombine', 'Recombine into structured hexahedra / wedges (C3D20 / C3D15)', true);
      }
    };
    opSel.onchange = renderParams;
    renderParams();
  }
}

export interface GeometryRequestPlan {
  endpoint: string;
  body: Record<string, unknown>;
  nextSelectedKey: string | null;
}

export function geometryMeshingRequest(form: HTMLFormElement, action: string): GeometryRequestPlan {
  const data = new FormData(form);
  const str = (key: string) => String(data.get(key) ?? '').trim();
  const num = (key: string) => Number(data.get(key));
  const optNum = (key: string) => {
    const raw = str(key);
    return raw.length > 0 ? Number(raw) : null;
  };
  const checked = (key: string) => (form.querySelector(`input[name=${key}]`) as HTMLInputElement | null)?.checked ?? false;

  if (action === 'geometry-remesh') {
    const maxSize = num('maxSize');
    if (!Number.isFinite(maxSize) || maxSize <= 0) throw new Error('Enter a positive maximum element size.');
    const minSize = optNum('minSize');
    const body: Record<string, unknown> = {
      mesher: str('mesher') || 'gmsh',
      maxSize,
      minSize,
      algorithm: str('algorithm') || 'Automatic',
      secondOrder: str('order') === '2',
      optimize: checked('optimize'),
      transfiniteRecombine: checked('transfiniteRecombine'),
      transfiniteDivisions: checked('transfiniteRecombine') ? (optNum('transfiniteDivisions') ?? 4) : null,
    };
    if (checked('useSizeBox')) {
      body.sizeBox = {
        meshSize: num('boxSize'),
        xMin: num('boxXMin'), yMin: num('boxYMin'), zMin: num('boxZMin'),
        xMax: num('boxXMax'), yMax: num('boxYMax'), zMax: num('boxZMax'),
      };
    }
    if (checked('useFaceSize')) {
      body.faceSize = {
        faceTag: num('faceTag'),
        meshSize: num('faceMeshSize'),
        transitionDistance: num('faceTransition'),
      };
    }
    return { endpoint: '/api/workspace/geometry/remesh', body, nextSelectedKey: 'model/geometry' };
  }

  if (action === 'geometry-transform') {
    const operation = str('operation');
    const volumeTags = Array.from(form.querySelectorAll<HTMLInputElement>('input[name=cadVolumeTag]:checked'))
      .map(el => Number(el.value));
    const body: Record<string, unknown> = {
      operation,
      volumeTags: volumeTags.length > 0 ? volumeTags : null,
      copy: checked('copy'),
    };
    if (operation === 'Translate') {
      body.dx = num('dx'); body.dy = num('dy'); body.dz = num('dz');
    } else if (operation === 'Rotate') {
      body.originX = num('originX'); body.originY = num('originY'); body.originZ = num('originZ');
      body.axisX = num('axisX'); body.axisY = num('axisY'); body.axisZ = num('axisZ');
      body.angleDeg = num('angleDeg');
    } else if (operation === 'Scale') {
      body.originX = num('originX'); body.originY = num('originY'); body.originZ = num('originZ');
      body.scaleX = num('scaleX'); body.scaleY = num('scaleY'); body.scaleZ = num('scaleZ');
    } else {
      body.originX = num('originX'); body.originY = num('originY'); body.originZ = num('originZ');
      body.axisX = num('axisX'); body.axisY = num('axisY'); body.axisZ = num('axisZ');
    }
    return { endpoint: '/api/workspace/geometry/transform', body, nextSelectedKey: 'model/geometry' };
  }

  if (action === 'geometry-edit') {
    const operation = str('operation');
    const body: Record<string, unknown> = { operation };
    if (operation === 'SplitByPlane') {
      body.originX = num('originX'); body.originY = num('originY'); body.originZ = num('originZ');
      body.normalX = num('normalX'); body.normalY = num('normalY'); body.normalZ = num('normalZ');
    } else if (operation === 'BooleanCut') {
      body.volumeTags = [num('targetVolume')];
      body.toolVolumeTags = [num('toolVolume')];
    } else if (operation === 'RepairHeal') {
      body.tolerance = num('tolerance');
    } else if (operation === 'DeleteVolume') {
      body.volumeTags = [num('deleteVolume')];
    } else if (operation === 'SweepFace') {
      body.faceTag = num('faceTag');
      body.dx = num('dx'); body.dy = num('dy'); body.dz = num('dz');
      body.layers = num('layers');
      body.recombine = checked('recombine');
    } else if (operation === 'RevolveFace') {
      body.faceTag = num('faceTag');
      body.originX = num('originX'); body.originY = num('originY'); body.originZ = num('originZ');
      body.axisX = num('axisX'); body.axisY = num('axisY'); body.axisZ = num('axisZ');
      body.angleDeg = num('angleDeg');
      body.layers = num('layers');
      body.recombine = checked('recombine');
    }
    return { endpoint: '/api/workspace/geometry/edit', body, nextSelectedKey: 'model/geometry' };
  }

  throw new Error(`Unsupported geometry action: ${action}.`);
}
