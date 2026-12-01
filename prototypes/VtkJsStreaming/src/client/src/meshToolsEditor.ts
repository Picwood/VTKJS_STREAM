import type { ActionTreeNode } from './treeActions';

export interface PartView {
  name: string;
  partId: number;
  elements: number;
  nodes: number;
  active: boolean;
  elementTypes: string;
  bounds: number[];
}

export interface CoordinateSystemView {
  name: string;
  type: string;
  active: boolean;
  x1: number; y1: number; z1: number;
  x2: number; y2: number; z2: number;
  x3: number; y3: number; z3: number;
  dependents: string[];
}

export interface PartQualityView {
  name: string;
  totalElements: number;
  invertedCount: number;
  minVolume: number;
  maxVolume: number;
  minScaledJacobian: number;
  maxAspectRatio: number;
}

export interface MeshQualityReportView {
  totalElements: number;
  solidElements: number;
  invertedCount: number;
  invertedElementIds: number[];
  minVolume: number;
  maxVolume: number;
  minScaledJacobian: number;
  maxAspectRatio: number;
  parts: PartQualityView[];
}

export interface MeshAppendReportView {
  addedNodes: number;
  addedElements: number;
  nodeIdOffset: number;
  elementIdOffset: number;
  addedParts: string[];
  renamedParts: Record<string, string>;
  renamedNodeSets: Record<string, string>;
  renamedElementSets: Record<string, string>;
  renamedSurfaces: Record<string, string>;
  warnings: string[];
}

export interface MeshToolsStateView {
  hasProject: boolean;
  parts?: PartView[];
  coordinateSystems?: CoordinateSystemView[];
  nodeSets?: { name: string; nodes: number }[];
  elementSets?: { name: string; elements: number }[];
  surfaces?: { name: string; faces: number }[];
}

export interface MeshToolsHooks {
  readonly fetchQuality: () => Promise<MeshQualityReportView>;
  readonly highlightElements: (elementIds: number[]) => void;
  readonly saveInvertedSet: (setName: string) => Promise<void>;
  readonly deleteInvertedElements: (elementIds: number[]) => Promise<void>;
  readonly appendMeshFile: (file: File, dialect: string) => Promise<MeshAppendReportView>;
}

const MESH_TOOLS_ACTIONS = new Set([
  'nodeset-duplicate', 'elementset-duplicate', 'surface-duplicate',
  'part-rename', 'part-active',
  'cs-add', 'cs-save', 'cs-rename', 'cs-active', 'cs-remove',
  'mesh-transform', 'mesh-quality', 'mesh-delete-elements', 'mesh-append',
]);

export function isMeshToolsAction(action: string): boolean {
  return MESH_TOOLS_ACTIONS.has(action);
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

export function renderMeshToolsEditor(
  parent: HTMLElement,
  action: string,
  state: MeshToolsStateView,
  selected: ActionTreeNode | undefined,
  applyButton: HTMLButtonElement,
  hooks: MeshToolsHooks,
): void {
  applyButton.hidden = false;
  applyButton.disabled = !state.hasProject;

  if (action === 'nodeset-duplicate' || action === 'elementset-duplicate' || action === 'surface-duplicate') {
    const noun = action === 'nodeset-duplicate' ? 'Node set' : action === 'elementset-duplicate' ? 'Element set' : 'Surface';
    const names = action === 'nodeset-duplicate'
      ? (state.nodeSets ?? []).map(s => s.name)
      : action === 'elementset-duplicate'
        ? (state.elementSets ?? []).map(s => s.name)
        : (state.surfaces ?? []).map(s => s.name);
    const chosen = selected?.name && names.includes(selected.name) ? selected.name : names[0];
    const src = addSelect(parent, 'name', noun, names.map(n => [n, n]), chosen);
    const next = addInput(parent, 'newName', `New ${noun.toLowerCase()} name`, `${chosen ?? 'Region'}_Copy`);
    src.onchange = () => { next.value = `${src.value}_Copy`; };
    addHint(parent, `Creates an independent copy of the ${noun.toLowerCase()} with its own backing membership.`);
    applyButton.disabled = names.length === 0;
    return;
  }

  if (action === 'part-rename') {
    const parts = state.parts ?? [];
    const chosen = selected?.name && parts.some(p => p.name === selected.name) ? selected.name : parts[0]?.name;
    const src = addSelect(parent, 'name', 'Mesh part', parts.map(p => [p.name, `${p.name} (${p.elements} elem)`]), chosen);
    const next = addInput(parent, 'newName', 'New part name', chosen ? `${chosen}_Renamed` : 'Part_1');
    src.onchange = () => { next.value = `${src.value}_Renamed`; };
    addHint(parent, 'Dependent solid sections and body loads targeting this part are updated automatically.');
    applyButton.disabled = parts.length === 0;
    return;
  }

  if (action === 'part-active') {
    const parts = state.parts ?? [];
    const chosen = selected?.name && parts.some(p => p.name === selected.name) ? selected.name : parts[0]?.name;
    const src = addSelect(parent, 'name', 'Mesh part', parts.map(p => [p.name, `${p.name} (${p.active ? 'Active' : 'Inactive'})`]), chosen);
    const activeSel = addSelect(parent, 'active', 'State', [['Active', 'Active'], ['Inactive', 'Inactive']]);
    const sync = () => {
      const current = parts.find(p => p.name === src.value);
      activeSel.value = current?.active ? 'Inactive' : 'Active';
    };
    src.onchange = sync;
    sync();
    addHint(parent, 'Inactive parts remain in the model tree and can be reactivated at any time.');
    applyButton.disabled = parts.length === 0;
    return;
  }

  if (action === 'cs-add' || action === 'cs-save') {
    const systems = state.coordinateSystems ?? [];
    const chosen = action === 'cs-save'
      ? (systems.find(c => c.name === selected?.name) ?? systems[0])
      : undefined;
    if (action === 'cs-add') {
      addInput(parent, 'name', 'Coordinate system name', `CS_${systems.length + 1}`);
    } else {
      const sel = addSelect(parent, 'name', 'Coordinate system', systems.map(c => [c.name, `${c.name} (${c.type})`]), chosen?.name);
      const newName = addInput(parent, 'newName', 'Name', chosen?.name ?? '');
      sel.onchange = () => {
        const cur = systems.find(c => c.name === sel.value);
        if (!cur) return;
        newName.value = cur.name;
        (parent.querySelector('[name=csType]') as HTMLSelectElement).value = cur.type;
        for (const [k, v] of [['x1', cur.x1], ['y1', cur.y1], ['z1', cur.z1], ['x2', cur.x2], ['y2', cur.y2], ['z2', cur.z2], ['x3', cur.x3], ['y3', cur.y3], ['z3', cur.z3]] as const) {
          (parent.querySelector(`[name=${k}]`) as HTMLInputElement).value = String(v);
        }
      };
      applyButton.disabled = systems.length === 0;
    }
    addSelect(parent, 'csType', 'Type', [['Rectangular', 'Cartesian (Rectangular)'], ['Cylindrical', 'Cylindrical']], chosen?.type ?? 'Rectangular');
    addTripleRow(parent, 'Origin (Point 1)', [['x1', 'X1', chosen?.x1 ?? 0], ['y1', 'Y1', chosen?.y1 ?? 0], ['z1', 'Z1', chosen?.z1 ?? 0]]);
    addTripleRow(parent, 'Point on X / R axis (Point 2)', [['x2', 'X2', chosen?.x2 ?? 1], ['y2', 'Y2', chosen?.y2 ?? 0], ['z2', 'Z2', chosen?.z2 ?? 0]]);
    addTripleRow(parent, 'Point in XY / Z-axis plane (Point 3)', [['x3', 'X3', chosen?.x3 ?? 0], ['y3', 'Y3', chosen?.y3 ?? 1], ['z3', 'Z3', chosen?.z3 ?? 0]]);
    addHint(parent, 'Local coordinate systems persist in PMA and export as *TRANSFORM when referenced by supports or loads.');
    return;
  }

  if (action === 'cs-rename') {
    const systems = state.coordinateSystems ?? [];
    const chosen = selected?.name && systems.some(c => c.name === selected.name) ? selected.name : systems[0]?.name;
    addSelect(parent, 'name', 'Coordinate system', systems.map(c => [c.name, c.name]), chosen);
    addInput(parent, 'newName', 'New name', `${chosen ?? 'CS'}_Renamed`);
    applyButton.disabled = systems.length === 0;
    return;
  }

  if (action === 'cs-active') {
    const systems = state.coordinateSystems ?? [];
    const chosen = selected?.name && systems.some(c => c.name === selected.name) ? selected.name : systems[0]?.name;
    const sel = addSelect(parent, 'name', 'Coordinate system', systems.map(c => [c.name, c.name]), chosen);
    const activeSel = addSelect(parent, 'active', 'State', [['Active', 'Active'], ['Inactive', 'Inactive']]);
    const sync = () => {
      const cur = systems.find(c => c.name === sel.value);
      activeSel.value = cur?.active ? 'Inactive' : 'Active';
    };
    sel.onchange = sync;
    sync();
    applyButton.disabled = systems.length === 0;
    return;
  }

  if (action === 'cs-remove') {
    const systems = state.coordinateSystems ?? [];
    const unused = systems.filter(c => c.dependents.length === 0);
    const current = selected ? systems.find(c => c.name === selected.name) : undefined;
    if (current && current.dependents.length > 0) {
      addHint(parent, `${current.name} is referenced by: ${current.dependents.join(', ')}. Reassign those definitions before removal.`);
      applyButton.disabled = true;
      return;
    }
    addSelect(parent, 'name', 'Unused coordinate system', unused.map(c => [c.name, c.name]), current?.name);
    addHint(parent, unused.length ? 'Remove this unused coordinate system. Undo restores it.' : 'No unused coordinate systems available to remove.');
    applyButton.disabled = unused.length === 0;
    return;
  }

  if (action === 'mesh-transform') {
    const parts = state.parts ?? [];
    const opSel = addSelect(parent, 'operation', 'Transform operation', [
      ['Translate', 'Translate (Move / Copy)'],
      ['Rotate', 'Rotate around axis'],
      ['Scale', 'Scale about origin'],
      ['Mirror', 'Mirror across plane'],
    ], 'Translate');

    const partBox = document.createElement('div');
    partBox.className = 'var-grid-box';
    const partTitle = document.createElement('div');
    partTitle.className = 'var-grid-title';
    partTitle.textContent = 'Target mesh parts';
    const partGrid = document.createElement('div');
    partGrid.className = 'var-grid';
    for (const part of parts) {
      const chip = document.createElement('label');
      chip.className = 'var-chip';
      const cb = document.createElement('input');
      cb.type = 'checkbox';
      cb.name = 'transformPart';
      cb.value = part.name;
      cb.checked = selected?.kind === 'part' ? part.name === selected.name : parts.length === 1 || part.name === parts[0]?.name;
      chip.append(cb, part.name);
      partGrid.append(chip);
    }
    partBox.append(partTitle, partGrid);
    parent.append(partBox);

    const copyLabel = document.createElement('label');
    copyLabel.className = 'selection-check';
    const copyCheck = document.createElement('input');
    copyCheck.type = 'checkbox';
    copyCheck.name = 'copy';
    copyLabel.append(copyCheck, ' Copy part(s) instead of transforming in place');
    parent.append(copyLabel);

    const paramsHost = document.createElement('div');
    parent.append(paramsHost);
    const renderParams = () => {
      paramsHost.replaceChildren();
      const op = opSel.value;
      if (op === 'Translate') {
        addTripleRow(paramsHost, 'Translation vector', [['dx', 'dX', 10], ['dy', 'dY', 0], ['dz', 'dZ', 0]]);
      } else if (op === 'Rotate') {
        addTripleRow(paramsHost, 'Axis origin', [['x', 'X', 0], ['y', 'Y', 0], ['z', 'Z', 0]]);
        addTripleRow(paramsHost, 'Axis direction', [['n1', 'nX', 0], ['n2', 'nY', 0], ['n3', 'nZ', 1]]);
        addInput(paramsHost, 'angleDeg', 'Rotation angle (degrees)', 90, 'number');
      } else if (op === 'Scale') {
        addTripleRow(paramsHost, 'Scale center', [['x', 'X', 0], ['y', 'Y', 0], ['z', 'Z', 0]]);
        addTripleRow(paramsHost, 'Scale factors', [['scaleX', 'sX', 2], ['scaleY', 'sY', 2], ['scaleZ', 'sZ', 2]]);
      } else {
        addTripleRow(paramsHost, 'Mirror plane point', [['x', 'X', 0], ['y', 'Y', 0], ['z', 'Z', 0]]);
        addTripleRow(paramsHost, 'Mirror plane normal', [['n1', 'nX', 1], ['n2', 'nY', 0], ['n3', 'nZ', 0]]);
        addHint(paramsHost, 'Mirrored solid elements have their connectivity re-oriented automatically to preserve positive volume.');
      }
    };
    opSel.onchange = renderParams;
    renderParams();
    applyButton.disabled = parts.length === 0;
    return;
  }

  if (action === 'mesh-delete-elements') {
    const modeSel = addSelect(parent, 'deleteSource', 'Delete elements by', [
      ['ids', 'Element IDs / ranges'],
      ['set', 'Existing element set'],
    ], 'ids');
    const idsInput = addInput(parent, 'elementIds', 'Element IDs or START:END ranges', '', 'text', false);
    idsInput.placeholder = 'e.g. 1, 4, 10:15';
    const sets = state.elementSets ?? [];
    const setSel = addSelect(parent, 'elementSet', 'Element set', sets.map(s => [s.name, `${s.name} (${s.elements} elem)`]));
    const sync = () => {
      const bySet = modeSel.value === 'set';
      idsInput.parentElement!.hidden = bySet;
      idsInput.required = !bySet;
      setSel.parentElement!.hidden = !bySet;
      setSel.required = bySet;
      applyButton.disabled = !state.hasProject || (bySet && sets.length === 0);
    };
    modeSel.onchange = sync;
    sync();
    addHint(parent, 'Updates parts, element sets, node sets, and surfaces while removing orphaned nodes. Undo restores the exact mesh.');
    return;
  }

  if (action === 'mesh-quality') {
    applyButton.hidden = true;
    const body = document.createElement('div');
    body.className = 'mesh-quality-body';
    body.textContent = 'Analyzing solid element volumes, aspect ratios, and Jacobian orientation…';
    parent.append(body);
    void hooks.fetchQuality().then(report => {
      body.replaceChildren();
      const stats = document.createElement('div');
      stats.className = 'probe-stats';
      const pairs: [string, string, boolean?][] = [
        ['Solid elements', report.solidElements.toLocaleString()],
        ['Inverted / bad', report.invertedCount.toLocaleString(), report.invertedCount > 0],
        ['Min / Max volume', `${report.minVolume.toPrecision(4)} / ${report.maxVolume.toPrecision(4)}`],
        ['Min scaled Jacobian', report.minScaledJacobian.toPrecision(4), report.minScaledJacobian <= 0],
        ['Max aspect ratio', Number.isFinite(report.maxAspectRatio) ? report.maxAspectRatio.toPrecision(4) : '∞'],
        ['Mesh parts', String(report.parts.length)],
      ];
      for (const [label, value, warn] of pairs) {
        const card = document.createElement('div');
        card.className = 'probe-stat' + (warn ? ' stat-warn' : '');
        const s = document.createElement('span'); s.textContent = label;
        const st = document.createElement('strong'); st.textContent = value;
        card.append(s, st);
        stats.append(card);
      }
      body.append(stats);

      if (report.parts.length > 0) {
        const list = document.createElement('div');
        list.className = 'quality-parts-list';
        for (const p of report.parts) {
          const row = document.createElement('div');
          row.className = 'quality-part-row';
          row.textContent = `${p.name}: ${p.totalElements} elem · ${p.invertedCount} inverted · min J=${p.minScaledJacobian.toPrecision(3)}`;
          list.append(row);
        }
        body.append(list);
      }

      if (report.invertedCount > 0) {
        const idNote = addHint(body, `Inverted / degenerate IDs: ${report.invertedElementIds.slice(0, 20).join(', ')}${report.invertedElementIds.length > 20 ? '…' : ''}`);
        idNote.className = 'hint quality-bad-note';

        const actions = document.createElement('div');
        actions.className = 'selection-buttons';
        const hlBtn = document.createElement('button');
        hlBtn.type = 'button';
        hlBtn.id = 'quality-highlight-bad';
        hlBtn.textContent = `Highlight ${report.invertedCount} bad`;
        hlBtn.onclick = () => hooks.highlightElements(report.invertedElementIds);

        const setInput = addInput(body, 'diagnosticSetName', 'Diagnostic element set name', 'Inverted-elements', 'text', false);
        const saveSetBtn = document.createElement('button');
        saveSetBtn.type = 'button';
        saveSetBtn.id = 'quality-save-set';
        saveSetBtn.textContent = 'Create diagnostic set';
        saveSetBtn.onclick = () => {
          const setName = setInput.value.trim() || 'Inverted-elements';
          void hooks.saveInvertedSet(setName);
        };

        const delBtn = document.createElement('button');
        delBtn.type = 'button';
        delBtn.id = 'quality-delete-bad';
        delBtn.className = 'danger';
        delBtn.textContent = 'Delete bad elements';
        delBtn.onclick = () => void hooks.deleteInvertedElements(report.invertedElementIds);

        actions.append(hlBtn, saveSetBtn, delBtn);
        body.append(actions);
      } else {
        addHint(body, 'All solid elements have positive corner scaled Jacobians and valid orientation.');
      }
    }).catch(error => {
      body.textContent = 'Quality check failed: ' + (error instanceof Error ? error.message : String(error));
    });
    return;
  }

  if (action === 'mesh-append') {
    applyButton.hidden = true;
    const fileLabel = document.createElement('label');
    fileLabel.className = 'field';
    fileLabel.textContent = 'Mesh file to append (.inp, .msh, .mesh)';
    const fileInput = document.createElement('input');
    fileInput.type = 'file';
    fileInput.id = 'append-mesh-file';
    fileInput.accept = '.inp,.msh,.mesh';
    fileLabel.append(fileInput);
    parent.append(fileLabel);

    const dialectSel = addSelect(parent, 'appendDialect', 'INP rules', [['Calculix', 'CalculiX'], ['Abaqus', 'Abaqus']], 'Calculix');
    const summaryBox = document.createElement('div');
    summaryBox.id = 'append-report-box';
    summaryBox.className = 'hint';
    parent.append(summaryBox);

    const runBtn = document.createElement('button');
    runBtn.type = 'button';
    runBtn.id = 'append-mesh-submit';
    runBtn.className = 'primary';
    runBtn.textContent = 'Append into current model';
    runBtn.style.width = '100%';
    runBtn.onclick = () => {
      const file = fileInput.files?.[0];
      if (!file) { summaryBox.textContent = 'Choose an INP, MSH or MESH file first.'; return; }
      runBtn.disabled = true;
      summaryBox.textContent = `Appending ${file.name}…`;
      void hooks.appendMeshFile(file, dialectSel.value).then(report => {
        const renames = [
          ...Object.entries(report.renamedParts).map(([a, b]) => `Part ${a} → ${b}`),
          ...Object.entries(report.renamedNodeSets).map(([a, b]) => `NSet ${a} → ${b}`),
          ...Object.entries(report.renamedElementSets).map(([a, b]) => `ElSet ${a} → ${b}`),
          ...Object.entries(report.renamedSurfaces).map(([a, b]) => `Surface ${a} → ${b}`),
        ];
        summaryBox.textContent = `Appended ${report.addedNodes} nodes (+${report.nodeIdOffset}) and ${report.addedElements} elements (+${report.elementIdOffset}).`
          + (renames.length ? ` Remapped: ${renames.join('; ')}.` : ' No name collisions.');
      }).catch(error => {
        summaryBox.textContent = error instanceof Error ? error.message : String(error);
      }).finally(() => { runBtn.disabled = false; });
    };
    parent.append(runBtn);
    addHint(parent, 'Explicitly remaps colliding node/element IDs and part/set/surface names without welding coincident nodes. Existing definitions remain intact.');
  }
}

export function meshToolsPayload(form: HTMLFormElement, action: string): { payload: Record<string, unknown>; nextSelectedKey: string | null } {
  const data = new FormData(form);
  const str = (key: string) => String(data.get(key) ?? '').trim();
  const num = (key: string) => Number(data.get(key));

  switch (action) {
    case 'nodeset-duplicate': {
      const newName = str('newName');
      return { payload: { action, name: str('name'), newName }, nextSelectedKey: `model/mesh/node-sets/${encodeURIComponent(newName)}` };
    }
    case 'elementset-duplicate': {
      const newName = str('newName');
      return { payload: { action, name: str('name'), newName }, nextSelectedKey: `model/mesh/element-sets/${encodeURIComponent(newName)}` };
    }
    case 'surface-duplicate': {
      const newName = str('newName');
      return { payload: { action, name: str('name'), newName }, nextSelectedKey: `model/mesh/surfaces/${encodeURIComponent(newName)}` };
    }
    case 'part-rename': {
      const newName = str('newName');
      return { payload: { action, name: str('name'), newName }, nextSelectedKey: `model/mesh/parts/${encodeURIComponent(newName)}` };
    }
    case 'part-active': {
      const name = str('name');
      return { payload: { action, name, active: str('active') === 'Active' }, nextSelectedKey: `model/mesh/parts/${encodeURIComponent(name)}` };
    }
    case 'cs-add': {
      const name = str('name');
      return {
        payload: {
          action, name, csType: str('csType'),
          x1: num('x1'), y1: num('y1'), z1: num('z1'),
          x2: num('x2'), y2: num('y2'), z2: num('z2'),
          x3: num('x3'), y3: num('y3'), z3: num('z3'),
        },
        nextSelectedKey: `model/features/coordinate-systems/${encodeURIComponent(name)}`,
      };
    }
    case 'cs-save': {
      const newName = str('newName') || str('name');
      return {
        payload: {
          action, name: str('name'), newName, csType: str('csType'),
          x1: num('x1'), y1: num('y1'), z1: num('z1'),
          x2: num('x2'), y2: num('y2'), z2: num('z2'),
          x3: num('x3'), y3: num('y3'), z3: num('z3'),
        },
        nextSelectedKey: `model/features/coordinate-systems/${encodeURIComponent(newName)}`,
      };
    }
    case 'cs-rename': {
      const newName = str('newName');
      return { payload: { action, name: str('name'), newName }, nextSelectedKey: `model/features/coordinate-systems/${encodeURIComponent(newName)}` };
    }
    case 'cs-active': {
      const name = str('name');
      return { payload: { action, name, active: str('active') === 'Active' }, nextSelectedKey: `model/features/coordinate-systems/${encodeURIComponent(name)}` };
    }
    case 'cs-remove':
      return { payload: { action, name: str('name') }, nextSelectedKey: null };
    case 'mesh-transform': {
      const parts = Array.from(form.querySelectorAll<HTMLInputElement>('input[name=transformPart]:checked')).map(el => el.value);
      if (parts.length === 0) throw new Error('Select at least one mesh part to transform.');
      const operation = str('operation');
      const copy = (form.querySelector('input[name=copy]') as HTMLInputElement | null)?.checked ?? false;
      const payload: Record<string, unknown> = { action, operation, parts, copy };
      if (operation === 'Translate') {
        payload.dx = num('dx'); payload.dy = num('dy'); payload.dz = num('dz');
      } else if (operation === 'Rotate') {
        payload.x = num('x'); payload.y = num('y'); payload.z = num('z');
        payload.n1 = num('n1'); payload.n2 = num('n2'); payload.n3 = num('n3');
        payload.angleDeg = num('angleDeg');
      } else if (operation === 'Scale') {
        payload.x = num('x'); payload.y = num('y'); payload.z = num('z');
        payload.scaleX = num('scaleX'); payload.scaleY = num('scaleY'); payload.scaleZ = num('scaleZ');
      } else {
        payload.x = num('x'); payload.y = num('y'); payload.z = num('z');
        payload.n1 = num('n1'); payload.n2 = num('n2'); payload.n3 = num('n3');
      }
      return { payload, nextSelectedKey: `model/mesh/parts/${encodeURIComponent(parts[0]!)}` };
    }
    default:
      throw new Error(`Unsupported mesh tool action: ${action}.`);
  }
}

export function parseElementIdExpression(expression: string): number[] {
  const result = new Set<number>();
  const tokens = expression.trim().split(/[\s,;]+/).filter(Boolean);
  if (tokens.length === 0) throw new Error('Enter at least one element ID or range (e.g. 1, 5, 10:20).');
  for (const token of tokens) {
    const range = token.split(':');
    if (range.length === 1) {
      if (!/^\d+$/.test(token)) throw new Error(`Invalid element ID: ${token}`);
      const id = Number(token);
      if (id <= 0) throw new Error('Element IDs must be positive integers.');
      result.add(id);
    } else if (range.length === 2 || range.length === 3) {
      if (range.some(part => !/^\d+$/.test(part))) throw new Error(`Invalid element range: ${token}`);
      const start = Number(range[0]), end = Number(range[1]), step = range.length === 3 ? Number(range[2]) : 1;
      if (start <= 0 || end < start || step <= 0) throw new Error(`Invalid element range: ${token}`);
      for (let id = start; id <= end; id += step) {
        result.add(id);
        if (result.size > 100_000) throw new Error('At most 100,000 elements can be deleted at once.');
      }
    } else {
      throw new Error(`Invalid element range: ${token}`);
    }
  }
  return [...result].sort((a, b) => a - b);
}
