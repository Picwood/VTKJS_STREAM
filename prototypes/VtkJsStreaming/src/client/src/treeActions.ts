export interface ActionTreeNode {
  key: string;
  kind: string;
  name: string;
  step: string | null;
  definitionType?: string;
  active?: boolean | null;
  details: string;
  editor: string | null;
  creator: string | null;
  regionKind: string | null;
  children: ActionTreeNode[];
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
  'nodeset-remove': 'Remove unused node set',
  'elementset-add': 'Create element set',
  'elementset-save': 'Edit element set',
  'elementset-remove': 'Remove unused element set',
  'surface-add': 'Create surface',
  'surface-save': 'Edit surface',
  'surface-remove': 'Remove unused surface',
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
};

export function actionTitle(action: string, targetName?: string | null): string {
  const base = ACTION_TITLES[action] ?? action;
  if (!targetName || action.endsWith('-add')) return base;
  return `${base} · ${targetName}`;
}

/** Actions offered when creating under a collection node (inline "+" button or right-click menu). */
export function collectionActions(node: ActionTreeNode): ContextualAction[] {
  switch (node.creator) {
    case 'node-set':
      return [{ action: 'nodeset-add', label: 'Create node set', shortLabel: 'New node set', primary: true }];
    case 'element-set':
      return [{ action: 'elementset-add', label: 'Create element set', shortLabel: 'New element set', primary: true }];
    case 'surface':
      return [{ action: 'surface-add', label: 'Create surface', shortLabel: 'New surface', primary: true }];
    case 'reference-point':
      return [{ action: 'rp-add', label: 'Create reference point', shortLabel: 'New reference point', primary: true }];
    case 'material':
      return [{ action: 'material-add', label: 'Create elastic material', shortLabel: 'New material', primary: true }];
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
      return [{ action: 'contact-pair-add', label: 'Create contact pair', shortLabel: 'New contact pair', primary: true }];
    case 'amplitude':
      return [
        { action: 'amplitude-add', label: 'Create tabular amplitude', shortLabel: 'New amplitude', primary: true },
        { action: 'amplitude-assign', label: 'Assign amplitude to condition', shortLabel: 'Assign…' },
      ];
    case 'step':
      return [{ action: 'step-add', label: 'Create static step', shortLabel: 'New step', primary: true }];
    case 'boundary':
      return [
        { action: 'boundary-add', label: 'Create displacement / rotation support', shortLabel: 'Displacement / rotation', primary: true },
        { action: 'support-add', label: 'Create fixed support', shortLabel: 'Fixed support' },
      ];
    case 'force':
      return [
        { action: 'force-add', label: 'Create nodal force (per node)', shortLabel: 'Nodal force', primary: true },
        { action: 'traction-add', label: 'Create surface traction (total force)', shortLabel: 'Surface traction' },
        { action: 'rp-force-add', label: 'Create reference-point force', shortLabel: 'RP force' },
        { action: 'pressure-add', label: 'Create uniform pressure', shortLabel: 'Pressure' },
        { action: 'gravity-add', label: 'Create gravity load', shortLabel: 'Gravity' },
        { action: 'centrifugal-add', label: 'Create centrifugal load', shortLabel: 'Centrifugal' },
      ];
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
  if (node.editor === 'material') {
    const actions: ContextualAction[] = [
      { action: 'material-save', label: 'Edit elastic properties', shortLabel: 'Edit', primary: true },
      { action: 'material-density-save', label: 'Edit elastic & density', shortLabel: 'Density' },
      { action: 'material-plastic-save', label: 'Edit plasticity curve', shortLabel: 'Plasticity' },
    ];
    if (node.details.includes('Plastic')) {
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
  if (node.editor === 'node-set') {
    return [
      { action: 'nodeset-save', label: 'Edit node set', shortLabel: 'Edit', primary: true },
      { action: 'nodeset-remove', label: 'Remove unused node set', shortLabel: 'Remove', danger: true },
    ];
  }
  if (node.editor === 'element-set') {
    return [
      { action: 'elementset-save', label: 'Edit element set', shortLabel: 'Edit', primary: true },
      { action: 'elementset-remove', label: 'Remove unused element set', shortLabel: 'Remove', danger: true },
    ];
  }
  if (node.editor === 'surface') {
    return [
      { action: 'surface-save', label: 'Edit surface', shortLabel: 'Edit', primary: true },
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
