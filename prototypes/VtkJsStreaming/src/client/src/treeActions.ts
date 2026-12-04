export interface ActionTreeNode {
  key: string;
  kind: string;
  name: string;
  step: string | null;
  definitionType?: string;
  active?: boolean | null;
  hasWarning?: boolean;
  warningText?: string | null;
  details: string;
  editor: string | null;
  creator: string | null;
  regionKind: string | null;
  children: ActionTreeNode[];
}

export interface CustomToolSummary {
  pluginId: string;
  slug: string;
  name: string;
  description: string;
  category: string;
  enabled: boolean;
}

export interface ContextualAction {
  action: string;
  label: string;
  shortLabel?: string;
  primary?: boolean;
  danger?: boolean;
}

export const ACTION_TITLES: Record<string, string> = {
  'material-add': 'Create elastic material',
  'material-save': 'Edit elastic material',
  'material-density-save': 'Edit elastic & density',
  'material-plastic-save': 'Edit plasticity curve',
  'material-plastic-remove': 'Remove plasticity',
  'material-rename': 'Rename material',
  'material-remove': 'Remove unused material',
  'section-add': 'Create solid section',
  'section-assign': 'Assign section material',
  'section-rename': 'Rename section',
  'section-active': 'Activate / deactivate section',
  'section-remove': 'Remove section',
  'nodeset-add': 'Create node set',
  'nodeset-save': 'Edit node set',
  'nodeset-duplicate': 'Duplicate node set',
  'nodeset-remove': 'Remove unused node set',
  'elementset-add': 'Create element set',
  'elementset-save': 'Edit element set',
  'elementset-duplicate': 'Duplicate element set',
  'elementset-remove': 'Remove unused element set',
  'surface-add': 'Create surface',
  'surface-save': 'Edit surface',
  'surface-duplicate': 'Duplicate surface',
  'surface-remove': 'Remove unused surface',
  'part-rename': 'Rename part',
  'part-active': 'Activate / deactivate part',
  'cs-add': 'Create coordinate system',
  'cs-save': 'Edit coordinate system',
  'cs-rename': 'Rename coordinate system',
  'cs-active': 'Activate / deactivate coordinate system',
  'cs-remove': 'Remove coordinate system',
  'mesh-append': 'Append mesh into model',
  'mesh-transform': 'Transform / copy mesh parts',
  'mesh-quality': 'Mesh quality & inverted elements',
  'mesh-delete-elements': 'Delete elements',
  'geometry-info': 'Geometry metadata & measurements',
  'geometry-remesh': 'Mesh setup & remesh (Gmsh)',
  'geometry-transform': 'Transform / copy CAD geometry',
  'geometry-edit': 'Split, boolean, repair & extrude CAD',
  'geometry-export': 'Export CAD geometry',
  'rp-add': 'Create reference point',
  'rp-save': 'Edit reference point',
  'rp-rename': 'Rename reference point',
  'rp-remove': 'Remove reference point',
  'constraint-tie-add': 'Create tie constraint',
  'constraint-tie-save': 'Edit tie constraint',
  'constraint-rigid-add': 'Create rigid body',
  'constraint-rigid-save': 'Edit rigid body',
  'constraint-spring-add': 'Create surface spring',
  'constraint-spring-save': 'Edit surface spring',
  'constraint-rename': 'Rename constraint',
  'constraint-active': 'Activate / deactivate constraint',
  'constraint-remove': 'Remove constraint',
  'interaction-add': 'Create surface interaction',
  'interaction-save': 'Edit surface interaction',
  'interaction-rename': 'Rename surface interaction',
  'interaction-remove': 'Remove surface interaction',
  'contact-pair-add': 'Create contact pair',
  'contact-pair-save': 'Edit contact pair',
  'contact-pair-rename': 'Rename contact pair',
  'contact-pair-active': 'Activate / deactivate contact pair',
  'contact-pair-remove': 'Remove contact pair',
  'amplitude-add': 'Create tabular amplitude',
  'amplitude-save': 'Edit amplitude',
  'amplitude-rename': 'Rename amplitude',
  'amplitude-remove': 'Remove unused amplitude',
  'amplitude-assign': 'Assign amplitude',
  'support-add': 'Create fixed support',
  'boundary-add': 'Create displacement / rotation support',
  'boundary-save': 'Edit support',
  'boundary-rename': 'Rename support',
  'boundary-active': 'Activate / deactivate support',
  'boundary-remove': 'Remove support',
  'force-add': 'Create nodal force',
  'traction-add': 'Create surface traction (total force)',
  'rp-force-add': 'Create reference-point force',
  'force-save': 'Edit force',
  'force-rename': 'Rename force',
  'force-active': 'Activate / deactivate force',
  'force-remove': 'Remove force',
  'pressure-add': 'Create uniform pressure',
  'pressure-save': 'Edit pressure',
  'pressure-active': 'Activate / deactivate pressure',
  'pressure-remove': 'Remove pressure',
  'gravity-add': 'Create gravity load',
  'gravity-save': 'Edit gravity load',
  'gravity-active': 'Activate / deactivate gravity',
  'gravity-remove': 'Remove gravity load',
  'centrifugal-add': 'Create centrifugal load',
  'centrifugal-save': 'Edit centrifugal load',
  'centrifugal-active': 'Activate / deactivate centrifugal',
  'centrifugal-remove': 'Remove centrifugal load',
  'field-output-add': 'Create field output',
  'field-output-save': 'Edit field output',
  'field-output-duplicate': 'Duplicate field output',
  'field-output-active': 'Activate / deactivate field output',
  'field-output-propagate': 'Propagate field output',
  'field-output-remove': 'Remove field output',
  'history-output-add': 'Create history output',
  'history-output-save': 'Edit history output',
  'history-output-duplicate': 'Duplicate history output',
  'history-output-active': 'Activate / deactivate history output',
  'history-output-propagate': 'Propagate history output',
  'history-output-remove': 'Remove history output',
  'step-add': 'Create static step',
  'step-save': 'Edit static step',
  'step-duplicate': 'Duplicate static step',
  'step-active': 'Activate / deactivate step',
  'step-copy-conditions': 'Replace step supports / loads',
  'step-remove': 'Remove static step',
  'material-properties-save': 'Thermal & temperature-dependent properties',
  'model-properties-save': 'Physical constants (Absolute zero / Stefan-Boltzmann)',
  'analysis-step-add': 'Create analysis step (Thermal / Frequency / Buckle)',
  'analysis-step-save': 'Edit analysis step',
  'analysis-step-duplicate': 'Duplicate analysis step',
  'analysis-step-active': 'Activate / deactivate analysis step',
  'analysis-step-remove': 'Remove analysis step',
  'initial-temp-add': 'Create initial temperature',
  'initial-temp-save': 'Edit initial temperature',
  'initial-temp-active': 'Activate / deactivate initial temperature',
  'initial-temp-remove': 'Remove initial temperature',
  'defined-temp-add': 'Create defined temperature',
  'defined-temp-save': 'Edit defined temperature',
  'defined-temp-active': 'Activate / deactivate defined temperature',
  'defined-temp-remove': 'Remove defined temperature',
  'temp-bc-add': 'Create temperature boundary condition',
  'temp-bc-save': 'Edit temperature boundary condition',
  'temp-bc-active': 'Activate / deactivate temperature BC',
  'temp-bc-remove': 'Remove temperature BC',
  'thermal-load-add': 'Create thermal load (Film / Radiation / Flux)',
  'thermal-load-save': 'Edit thermal load',
  'thermal-load-active': 'Activate / deactivate thermal load',
  'thermal-load-remove': 'Remove thermal load',
  'analysis-job-run': 'Run controlled CalculiX analysis & solver status',
  'analysis-job-inspect': 'Inspect analysis job & logs',
  'material-library-add': 'Add material from engineering library',
  'unit-system-save': 'Change workspace unit system',
  'keywords-edit': 'Edit CalculiX user keywords',
  'contact-auto-detect': 'Auto-detect contact pairs from mesh clearances',
  'part-isolate': 'Isolate part in viewport',
  'part-hide-others': 'Hide all other parts',
  'part-ghost-others': 'Ghost other parts (20% opacity)',
  'part-show-all': 'Show all parts solid',
};

export function actionTitle(action: string, targetName?: string | null): string {
  const base = ACTION_TITLES[action] ?? action;
  if (!targetName || action.endsWith('-add')) return base;
  return `${base} · ${targetName}`;
}

/** Actions offered when creating under a collection node (inline "+" button or right-click menu). */
export function collectionActions(node: ActionTreeNode): ContextualAction[] {
  if (node.kind === 'model') {
    return [
      { action: 'model-properties-save', label: 'Physical constants (Absolute zero / Stefan-Boltzmann)…', shortLabel: 'Physical constants', primary: true },
      { action: 'unit-system-save', label: 'Change workspace unit system…', shortLabel: 'Units' },
      { action: 'keywords-edit', label: 'Edit CalculiX user keywords…', shortLabel: 'Keywords' },
      { action: 'analysis-job-run', label: 'Run hosted CalculiX analysis…', shortLabel: 'Run analysis' },
    ];
  }
  switch (node.creator) {
    case 'geometry':
      return [
        { action: 'geometry-remesh', label: 'Mesh setup & remesh (Gmsh)…', shortLabel: 'Remesh', primary: true },
        { action: 'geometry-info', label: 'Geometry metadata & mesher status', shortLabel: 'Metadata' },
        { action: 'geometry-transform', label: 'Transform / copy CAD…', shortLabel: 'Transform CAD' },
        { action: 'geometry-edit', label: 'Split, boolean, repair & extrude CAD…', shortLabel: 'Split / Edit CAD' },
        { action: 'geometry-export', label: 'Export CAD (.step / .brep / .stl)…', shortLabel: 'Export CAD' },
      ];
    case 'mesh-setup':
      return [
        { action: 'geometry-remesh', label: 'Edit mesh setup & remesh…', shortLabel: 'Remesh', primary: true },
        { action: 'geometry-info', label: 'Mesher & kernel status', shortLabel: 'Status' },
      ];
    case 'mesh':
      return [
        { action: 'mesh-append', label: 'Append mesh (.inp / .msh / .mesh)…', shortLabel: 'Append mesh', primary: true },
        { action: 'mesh-transform', label: 'Transform / copy parts…', shortLabel: 'Transform' },
        { action: 'mesh-quality', label: 'Inspect mesh quality & inverted elements', shortLabel: 'Quality' },
        { action: 'geometry-info', label: 'Measurements & mesher capabilities', shortLabel: 'Capabilities' },
        { action: 'mesh-delete-elements', label: 'Delete elements…', shortLabel: 'Delete elements', danger: true },
      ];
    case 'part':
      return [
        { action: 'mesh-append', label: 'Append mesh (.inp / .msh / .mesh)…', shortLabel: 'Append mesh', primary: true },
        { action: 'mesh-transform', label: 'Transform / copy parts…', shortLabel: 'Transform' },
        { action: 'mesh-quality', label: 'Inspect mesh quality', shortLabel: 'Quality' },
      ];
    case 'node-set':
      return [{ action: 'nodeset-add', label: 'Create node set', shortLabel: 'New node set', primary: true }];
    case 'element-set':
      return [{ action: 'elementset-add', label: 'Create element set', shortLabel: 'New element set', primary: true }];
    case 'surface':
      return [{ action: 'surface-add', label: 'Create surface', shortLabel: 'New surface', primary: true }];
    case 'reference-point':
      return [{ action: 'rp-add', label: 'Create reference point', shortLabel: 'New reference point', primary: true }];
    case 'coordinate-system':
      return [{ action: 'cs-add', label: 'Create coordinate system', shortLabel: 'New coordinate system', primary: true }];
    case 'material':
      return [
        { action: 'material-add', label: 'Create elastic material', shortLabel: 'New material', primary: true },
        { action: 'material-library-add', label: 'Import from Engineering Library…', shortLabel: 'From library…' },
      ];
    case 'keywords':
      return [
        { action: 'keywords-edit', label: 'Edit CalculiX user keywords…', shortLabel: 'Edit keywords', primary: true },
      ];
    case 'section':
      return [{ action: 'section-add', label: 'Create solid section', shortLabel: 'New section', primary: true }];
    case 'constraint':
      return [
        { action: 'constraint-tie-add', label: 'Create tie constraint', shortLabel: 'Tie', primary: true },
        { action: 'constraint-rigid-add', label: 'Create rigid body', shortLabel: 'Rigid body' },
        { action: 'constraint-spring-add', label: 'Create surface spring', shortLabel: 'Surface spring' },
      ];
    case 'interaction':
      return [{ action: 'interaction-add', label: 'Create surface interaction', shortLabel: 'New interaction', primary: true }];
    case 'contact-pair':
      return [
        { action: 'contact-pair-add', label: 'Create contact pair', shortLabel: 'New contact pair', primary: true },
        { action: 'contact-auto-detect', label: 'Auto-detect contact pairs…', shortLabel: 'Auto-detect…' },
      ];
    case 'amplitude':
      return [
        { action: 'amplitude-add', label: 'Create tabular amplitude', shortLabel: 'New amplitude', primary: true },
        { action: 'amplitude-assign', label: 'Assign amplitude to condition', shortLabel: 'Assign…' },
      ];
    case 'initial-temperature':
      return [{ action: 'initial-temp-add', label: 'Create initial temperature', shortLabel: 'Initial temperature', primary: true }];
    case 'defined-temperature':
      return [{ action: 'defined-temp-add', label: 'Create defined temperature', shortLabel: 'Defined temperature', primary: true }];
    case 'step':
      return [
        { action: 'step-add', label: 'Create static step', shortLabel: 'New static step', primary: true },
        { action: 'analysis-step-add', label: 'Create Frequency / Buckle / Thermal step…', shortLabel: 'Thermal / Modal / Buckle' },
      ];
    case 'boundary':
      return [
        { action: 'boundary-add', label: 'Create displacement / rotation support', shortLabel: 'Displacement / rotation', primary: true },
        { action: 'support-add', label: 'Create fixed support', shortLabel: 'Fixed support' },
        { action: 'temp-bc-add', label: 'Create temperature BC', shortLabel: 'Temperature BC' },
      ];
    case 'temperature-bc':
      return [{ action: 'temp-bc-add', label: 'Create temperature BC', shortLabel: 'Temperature BC', primary: true }];
    case 'force':
      return [
        { action: 'force-add', label: 'Create nodal force (per node)', shortLabel: 'Nodal force', primary: true },
        { action: 'traction-add', label: 'Create surface traction (total force)', shortLabel: 'Surface traction' },
        { action: 'rp-force-add', label: 'Create reference-point force', shortLabel: 'RP force' },
        { action: 'pressure-add', label: 'Create uniform pressure', shortLabel: 'Pressure' },
        { action: 'gravity-add', label: 'Create gravity load', shortLabel: 'Gravity' },
        { action: 'centrifugal-add', label: 'Create centrifugal load', shortLabel: 'Centrifugal' },
        { action: 'thermal-load-add', label: 'Create thermal load (Film / Radiation / Flux)', shortLabel: 'Thermal load' },
      ];
    case 'thermal-load':
      return [{ action: 'thermal-load-add', label: 'Create thermal load (Film / Radiation / Flux)', shortLabel: 'Thermal load', primary: true }];
    case 'analysis-job':
      return [{ action: 'analysis-job-run', label: 'Run hosted CalculiX analysis…', shortLabel: 'Run analysis', primary: true }];
    case 'field-output':
      return [{ action: 'field-output-add', label: 'Create field output', shortLabel: 'New field output', primary: true }];
    case 'history-output':
      return [{ action: 'history-output-add', label: 'Create history output', shortLabel: 'New history output', primary: true }];
    default:
      return [];
  }
}

/** Contextual actions for a concrete model object (inspector action bar, right-click menu and double-click). */
export function itemActions(node: ActionTreeNode): ContextualAction[] {
  if (node.kind === 'collection' || node.kind === 'model') return collectionActions(node);
  const toggleLabel = node.active === false ? 'Activate' : 'Deactivate';
  if (node.editor === 'material' || node.editor === 'material-thermal') {
    const actions: ContextualAction[] = node.editor === 'material-thermal'
      ? [{ action: 'material-properties-save', label: 'Edit thermal & T-dependent tables', shortLabel: 'Thermal / T-tables', primary: true }]
      : [
          { action: 'material-save', label: 'Edit elastic properties', shortLabel: 'Edit', primary: true },
          { action: 'material-density-save', label: 'Edit elastic & density', shortLabel: 'Density' },
          { action: 'material-properties-save', label: 'Thermal & temperature tables…', shortLabel: 'Thermal / T-tables' },
          { action: 'material-plastic-save', label: 'Edit plasticity curve', shortLabel: 'Plasticity' },
        ];
    if (node.editor === 'material' && node.details.includes('Plastic')) {
      actions.push({ action: 'material-plastic-remove', label: 'Remove plasticity', shortLabel: 'Clear plasticity', danger: true });
    }
    actions.push(
      { action: 'material-rename', label: 'Rename material', shortLabel: 'Rename' },
      { action: 'material-remove', label: 'Remove unused material', shortLabel: 'Remove', danger: true },
    );
    return actions;
  }
  if (node.kind === 'section' || node.editor === 'section') {
    return [
      { action: 'section-assign', label: 'Assign material', shortLabel: 'Assign material', primary: true },
      { action: 'section-rename', label: 'Rename section', shortLabel: 'Rename' },
      { action: 'section-active', label: `${toggleLabel} section`, shortLabel: toggleLabel },
      { action: 'section-remove', label: 'Remove section', shortLabel: 'Remove', danger: true },
    ];
  }
  if (node.editor === 'cad-source') {
    return [
      { action: 'geometry-info', label: 'Geometry metadata & measurements', shortLabel: 'Metadata', primary: true },
      { action: 'geometry-remesh', label: 'Mesh setup & remesh…', shortLabel: 'Remesh' },
      { action: 'geometry-transform', label: 'Transform / copy CAD…', shortLabel: 'Transform' },
      { action: 'geometry-edit', label: 'Split / boolean / repair CAD…', shortLabel: 'Split / Edit' },
      { action: 'geometry-export', label: 'Export CAD…', shortLabel: 'Export' },
    ];
  }
  if (node.editor === 'cad-volume') {
    return [
      { action: 'geometry-transform', label: 'Transform / copy CAD volume…', shortLabel: 'Transform', primary: true },
      { action: 'geometry-edit', label: 'Split / boolean / repair CAD…', shortLabel: 'Split / Edit' },
      { action: 'geometry-export', label: 'Export volume CAD…', shortLabel: 'Export' },
      { action: 'geometry-info', label: 'Geometry metadata', shortLabel: 'Metadata' },
    ];
  }
  if (node.editor === 'cad-face') {
    return [
      { action: 'geometry-remesh', label: 'Refine face mesh size…', shortLabel: 'Face size', primary: true },
      { action: 'geometry-edit', label: 'Sweep / revolve face…', shortLabel: 'Sweep / Revolve' },
      { action: 'geometry-info', label: 'Geometry metadata', shortLabel: 'Metadata' },
    ];
  }
  if (node.editor === 'mesh-setup') {
    return [
      { action: 'geometry-remesh', label: 'Edit mesh setup & remesh…', shortLabel: 'Remesh', primary: true },
      { action: 'geometry-info', label: 'Mesher & kernel status', shortLabel: 'Status' },
    ];
  }
  if (node.editor === 'part') {
    return [
      { action: 'mesh-transform', label: 'Transform / copy part', shortLabel: 'Transform', primary: true },
      { action: 'part-isolate', label: 'Isolate this part', shortLabel: 'Isolate' },
      { action: 'part-ghost-others', label: 'Ghost other parts (20%)', shortLabel: 'Ghost others' },
      { action: 'part-show-all', label: 'Show all parts solid', shortLabel: 'Show all' },
      { action: 'part-rename', label: 'Rename part', shortLabel: 'Rename' },
      { action: 'part-active', label: `${toggleLabel} part`, shortLabel: toggleLabel },
      { action: 'mesh-quality', label: 'Inspect mesh quality', shortLabel: 'Quality' },
    ];
  }
  if (node.editor === 'keywords') {
    return [
      { action: 'keywords-edit', label: 'Edit CalculiX user keywords', shortLabel: 'Edit keywords', primary: true },
    ];
  }
  if (node.editor === 'coordinate-system') {
    return [
      { action: 'cs-save', label: 'Edit coordinate system', shortLabel: 'Edit', primary: true },
      { action: 'cs-rename', label: 'Rename coordinate system', shortLabel: 'Rename' },
      { action: 'cs-active', label: `${toggleLabel} coordinate system`, shortLabel: toggleLabel },
      { action: 'cs-remove', label: 'Remove coordinate system', shortLabel: 'Remove', danger: true },
    ];
  }
  if (node.editor === 'node-set') {
    return [
      { action: 'nodeset-save', label: 'Edit node set', shortLabel: 'Edit', primary: true },
      { action: 'nodeset-duplicate', label: 'Duplicate node set', shortLabel: 'Duplicate' },
      { action: 'nodeset-remove', label: 'Remove unused node set', shortLabel: 'Remove', danger: true },
    ];
  }
  if (node.editor === 'element-set') {
    return [
      { action: 'elementset-save', label: 'Edit element set', shortLabel: 'Edit', primary: true },
      { action: 'elementset-duplicate', label: 'Duplicate element set', shortLabel: 'Duplicate' },
      { action: 'elementset-remove', label: 'Remove unused element set', shortLabel: 'Remove', danger: true },
    ];
  }
  if (node.editor === 'surface') {
    return [
      { action: 'surface-save', label: 'Edit surface', shortLabel: 'Edit', primary: true },
      { action: 'surface-duplicate', label: 'Duplicate surface', shortLabel: 'Duplicate' },
      { action: 'surface-remove', label: 'Remove unused surface', shortLabel: 'Remove', danger: true },
    ];
  }
  if (node.editor === 'reference-point') {
    return [
      { action: 'rp-save', label: 'Edit reference point', shortLabel: 'Edit', primary: true },
      { action: 'rp-rename', label: 'Rename reference point', shortLabel: 'Rename' },
      { action: 'rp-remove', label: 'Remove reference point', shortLabel: 'Remove', danger: true },
    ];
  }
  if (node.editor === 'constraint') {
    const saveAction = node.definitionType === 'RigidBody'
      ? 'constraint-rigid-save'
      : node.definitionType === 'SurfaceSpring'
        ? 'constraint-spring-save'
        : 'constraint-tie-save';
    return [
      { action: saveAction, label: 'Edit constraint', shortLabel: 'Edit', primary: true },
      { action: 'constraint-rename', label: 'Rename constraint', shortLabel: 'Rename' },
      { action: 'constraint-active', label: `${toggleLabel} constraint`, shortLabel: toggleLabel },
      { action: 'constraint-remove', label: 'Remove constraint', shortLabel: 'Remove', danger: true },
    ];
  }
  if (node.editor === 'interaction') {
    return [
      { action: 'interaction-save', label: 'Edit surface interaction', shortLabel: 'Edit', primary: true },
      { action: 'interaction-rename', label: 'Rename surface interaction', shortLabel: 'Rename' },
      { action: 'interaction-remove', label: 'Remove surface interaction', shortLabel: 'Remove', danger: true },
    ];
  }
  if (node.editor === 'contact-pair') {
    return [
      { action: 'contact-pair-save', label: 'Edit contact pair', shortLabel: 'Edit', primary: true },
      { action: 'contact-pair-rename', label: 'Rename contact pair', shortLabel: 'Rename' },
      { action: 'contact-pair-active', label: `${toggleLabel} contact pair`, shortLabel: toggleLabel },
      { action: 'contact-pair-remove', label: 'Remove contact pair', shortLabel: 'Remove', danger: true },
    ];
  }
  if (node.editor === 'amplitude') {
    return [
      { action: 'amplitude-save', label: 'Edit amplitude curve', shortLabel: 'Edit', primary: true },
      { action: 'amplitude-rename', label: 'Rename amplitude', shortLabel: 'Rename' },
      { action: 'amplitude-assign', label: 'Assign to condition', shortLabel: 'Assign…' },
      { action: 'amplitude-remove', label: 'Remove unused amplitude', shortLabel: 'Remove', danger: true },
    ];
  }
  if (node.editor === 'step') {
    return [
      { action: 'step-save', label: 'Edit step settings', shortLabel: 'Edit', primary: true },
      { action: 'step-duplicate', label: 'Duplicate step', shortLabel: 'Duplicate' },
      { action: 'step-active', label: `${toggleLabel} step`, shortLabel: toggleLabel },
      { action: 'step-copy-conditions', label: 'Replace another step’s conditions…', shortLabel: 'Copy conditions' },
      { action: 'step-remove', label: 'Remove step', shortLabel: 'Remove', danger: true },
    ];
  }
  if (node.editor === 'boundary') {
    return [
      { action: 'boundary-save', label: 'Edit support', shortLabel: 'Edit', primary: true },
      { action: 'boundary-rename', label: 'Rename support', shortLabel: 'Rename' },
      { action: 'boundary-active', label: `${toggleLabel} support`, shortLabel: toggleLabel },
      { action: 'amplitude-assign', label: 'Assign amplitude', shortLabel: 'Amplitude…' },
      { action: 'boundary-remove', label: 'Remove support', shortLabel: 'Remove', danger: true },
    ];
  }
  if (node.editor === 'force') {
    return [
      { action: 'force-save', label: 'Edit force components', shortLabel: 'Edit', primary: true },
      { action: 'force-rename', label: 'Rename force', shortLabel: 'Rename' },
      { action: 'force-active', label: `${toggleLabel} force`, shortLabel: toggleLabel },
      { action: 'amplitude-assign', label: 'Assign amplitude', shortLabel: 'Amplitude…' },
      { action: 'force-remove', label: 'Remove force', shortLabel: 'Remove', danger: true },
    ];
  }
  if (node.editor === 'pressure') {
    return [
      { action: 'pressure-save', label: 'Edit pressure', shortLabel: 'Edit', primary: true },
      { action: 'pressure-active', label: `${toggleLabel} pressure`, shortLabel: toggleLabel },
      { action: 'pressure-remove', label: 'Remove pressure', shortLabel: 'Remove', danger: true },
    ];
  }
  if (node.editor === 'gravity') {
    return [
      { action: 'gravity-save', label: 'Edit gravity load', shortLabel: 'Edit', primary: true },
      { action: 'gravity-active', label: `${toggleLabel} gravity`, shortLabel: toggleLabel },
      { action: 'gravity-remove', label: 'Remove gravity load', shortLabel: 'Remove', danger: true },
    ];
  }
  if (node.editor === 'centrifugal') {
    return [
      { action: 'centrifugal-save', label: 'Edit centrifugal load', shortLabel: 'Edit', primary: true },
      { action: 'centrifugal-active', label: `${toggleLabel} centrifugal`, shortLabel: toggleLabel },
      { action: 'centrifugal-remove', label: 'Remove centrifugal load', shortLabel: 'Remove', danger: true },
    ];
  }
  if (node.editor === 'field-output') {
    return [
      { action: 'field-output-save', label: 'Edit field output', shortLabel: 'Edit', primary: true },
      { action: 'field-output-duplicate', label: 'Duplicate field output', shortLabel: 'Duplicate' },
      { action: 'field-output-active', label: `${toggleLabel} field output`, shortLabel: toggleLabel },
      { action: 'field-output-propagate', label: 'Propagate to following steps', shortLabel: 'Propagate' },
      { action: 'field-output-remove', label: 'Remove field output', shortLabel: 'Remove', danger: true },
    ];
  }
  if (node.editor === 'analysis-step') {
    return [
      { action: 'analysis-step-save', label: 'Edit analysis step', shortLabel: 'Edit', primary: true },
      { action: 'analysis-step-duplicate', label: 'Duplicate step', shortLabel: 'Duplicate' },
      { action: 'analysis-step-active', label: `${toggleLabel} step`, shortLabel: toggleLabel },
      { action: 'analysis-step-remove', label: 'Remove step', shortLabel: 'Remove', danger: true },
    ];
  }
  if (node.editor === 'initial-temperature') {
    return [
      { action: 'initial-temp-save', label: 'Edit initial temperature', shortLabel: 'Edit', primary: true },
      { action: 'initial-temp-active', label: `${toggleLabel} initial temperature`, shortLabel: toggleLabel },
      { action: 'initial-temp-remove', label: 'Remove initial temperature', shortLabel: 'Remove', danger: true },
    ];
  }
  if (node.editor === 'defined-temperature') {
    return [
      { action: 'defined-temp-save', label: 'Edit defined temperature', shortLabel: 'Edit', primary: true },
      { action: 'defined-temp-active', label: `${toggleLabel} defined temperature`, shortLabel: toggleLabel },
      { action: 'defined-temp-remove', label: 'Remove defined temperature', shortLabel: 'Remove', danger: true },
    ];
  }
  if (node.editor === 'temperature-bc') {
    return [
      { action: 'temp-bc-save', label: 'Edit temperature BC', shortLabel: 'Edit', primary: true },
      { action: 'temp-bc-active', label: `${toggleLabel} temperature BC`, shortLabel: toggleLabel },
      { action: 'temp-bc-remove', label: 'Remove temperature BC', shortLabel: 'Remove', danger: true },
    ];
  }
  if (node.editor === 'thermal-load') {
    return [
      { action: 'thermal-load-save', label: 'Edit thermal load', shortLabel: 'Edit', primary: true },
      { action: 'thermal-load-active', label: `${toggleLabel} thermal load`, shortLabel: toggleLabel },
      { action: 'thermal-load-remove', label: 'Remove thermal load', shortLabel: 'Remove', danger: true },
    ];
  }
  if (node.editor === 'analysis-job') {
    return [
      { action: 'analysis-job-inspect', label: 'Inspect job status, logs & results', shortLabel: 'Inspect / Open', primary: true },
      { action: 'analysis-job-run', label: 'Run new CalculiX analysis…', shortLabel: 'New run' },
    ];
  }
  if (node.editor === 'history-output') {
    return [
      { action: 'history-output-save', label: 'Edit history output', shortLabel: 'Edit', primary: true },
      { action: 'history-output-duplicate', label: 'Duplicate history output', shortLabel: 'Duplicate' },
      { action: 'history-output-active', label: `${toggleLabel} history output`, shortLabel: toggleLabel },
      { action: 'history-output-propagate', label: 'Propagate to following steps', shortLabel: 'Propagate' },
      { action: 'history-output-remove', label: 'Remove history output', shortLabel: 'Remove', danger: true },
    ];
  }
  return [];
}

/** Primary double-click action for a tree item. */
export function primaryItemAction(node: ActionTreeNode): ContextualAction | undefined {
  if (node.kind === 'collection' || node.kind === 'model') return undefined;
  return itemActions(node).find(item => item.primary) ?? itemActions(node)[0];
}

/** Builds contextual custom-tool entries from enabled user plugins. */
export function customToolActions(plugins: readonly CustomToolSummary[]): ContextualAction[] {
  return plugins
    .filter(p => p.enabled)
    .slice(0, 6)
    .map(p => ({
      action: `custom-tool:${p.slug}`,
      label: `Custom Tool · ${p.name}`,
      shortLabel: `⚡ ${p.name}`,
    }));
}
