import { describe, expect, it } from 'vitest';
import { actionTitle, collectionActions, itemActions, primaryItemAction, type ActionTreeNode } from './treeActions';

function node(partial: Partial<ActionTreeNode>): ActionTreeNode {
  return {
    key: 'k',
    kind: 'item',
    name: 'Item',
    step: null,
    details: '',
    editor: null,
    creator: null,
    regionKind: null,
    children: [],
    ...partial,
  };
}

describe('treeActions', () => {
  it('maps creatable collections to contextual create actions', () => {
    expect(collectionActions(node({ kind: 'collection', creator: 'material' })).map(a => a.action)).toEqual(['material-add', 'material-library-add']);
    expect(collectionActions(node({ kind: 'collection', creator: 'boundary' })).map(a => a.action)).toEqual(['boundary-add', 'support-add', 'temp-bc-add']);
    expect(collectionActions(node({ kind: 'collection', creator: 'temperature-bc' })).map(a => a.action)).toEqual(['temp-bc-add']);
    expect(collectionActions(node({ kind: 'collection', creator: 'amplitude' })).map(a => a.action)).toEqual(['amplitude-add', 'amplitude-assign']);
    expect(collectionActions(node({ kind: 'collection', creator: 'constraint' })).map(a => a.action)).toEqual(['constraint-tie-add', 'constraint-rigid-add', 'constraint-spring-add']);
    expect(collectionActions(node({ kind: 'collection', creator: 'force' })).map(a => a.action)).toEqual([
      'force-add', 'traction-add', 'rp-force-add', 'pressure-add', 'gravity-add', 'centrifugal-add', 'thermal-load-add',
    ]);
    expect(collectionActions(node({ kind: 'collection', creator: 'thermal-load' })).map(a => a.action)).toEqual(['thermal-load-add']);
    expect(collectionActions(node({ kind: 'collection', creator: 'initial-temperature' })).map(a => a.action)).toEqual(['initial-temp-add']);
    expect(collectionActions(node({ kind: 'collection', creator: 'defined-temperature' })).map(a => a.action)).toEqual(['defined-temp-add']);
    expect(collectionActions(node({ kind: 'collection', creator: 'step' })).map(a => a.action)).toEqual(['step-add', 'analysis-step-add']);
    expect(collectionActions(node({ kind: 'collection', creator: 'analysis-job' })).map(a => a.action)).toEqual(['analysis-job-run']);
    expect(collectionActions(node({ kind: 'collection', creator: 'reference-point' })).map(a => a.action)).toEqual(['rp-add']);
    expect(collectionActions(node({ kind: 'collection', creator: 'interaction' })).map(a => a.action)).toEqual(['interaction-add']);
    expect(collectionActions(node({ kind: 'collection', creator: 'contact-pair' })).map(a => a.action)).toEqual(['contact-pair-add', 'contact-auto-detect']);
    expect(collectionActions(node({ kind: 'collection', creator: 'field-output' })).map(a => a.action)).toEqual(['field-output-add']);
    expect(collectionActions(node({ kind: 'collection', creator: 'history-output' })).map(a => a.action)).toEqual(['history-output-add']);
    expect(collectionActions(node({ kind: 'collection', creator: null }))).toEqual([]);
  });

  it('exposes full lifecycle actions for M05/M08 materials, loads, constraints, contacts, steps and jobs', () => {
    const mat = node({ kind: 'material', name: 'Steel', editor: 'material', details: 'Elastic, Density, Plastic' });
    expect(itemActions(mat).map(a => a.action)).toEqual([
      'material-save', 'material-density-save', 'material-properties-save', 'material-plastic-save', 'material-plastic-remove', 'material-rename', 'material-remove',
    ]);
    expect(primaryItemAction(mat)?.action).toBe('material-save');

    const tMat = node({ kind: 'material', name: 'Alloy', editor: 'material-thermal', details: 'T-dep · Elastic, ThermalConductivity' });
    expect(primaryItemAction(tMat)?.action).toBe('material-properties-save');

    const job = node({ kind: 'analysis-job', name: 'ThermalRun', editor: 'analysis-job' });
    expect(primaryItemAction(job)?.action).toBe('analysis-job-inspect');

    const inactiveSec = node({ kind: 'section', name: 'Sec-1', editor: 'section', active: false });
    expect(itemActions(inactiveSec).find(a => a.action === 'section-active')?.shortLabel).toBe('Activate');

    const rigid = node({ kind: 'constraint', name: 'RB-1', editor: 'constraint', definitionType: 'RigidBody', active: true });
    expect(primaryItemAction(rigid)?.action).toBe('constraint-rigid-save');

    const fieldOut = node({ kind: 'field-output', name: 'FO-1', editor: 'field-output', step: 'Step-1', active: true });
    expect(itemActions(fieldOut).map(a => a.action)).toEqual([
      'field-output-save', 'field-output-duplicate', 'field-output-active', 'field-output-propagate', 'field-output-remove',
    ]);

    const histOut = node({ kind: 'history-output', name: 'HO-1', editor: 'history-output', step: 'Step-1', active: false });
    expect(itemActions(histOut).find(a => a.action === 'history-output-active')?.shortLabel).toBe('Activate');
  });

  it('formats floating editor titles clearly', () => {
    expect(actionTitle('material-add', 'Materials')).toBe('Create elastic material');
    expect(actionTitle('material-save', 'Steel')).toBe('Edit elastic material · Steel');
    expect(actionTitle('constraint-tie-save', 'Bond')).toBe('Edit tie constraint · Bond');
    expect(actionTitle('field-output-propagate', 'stress')).toBe('Propagate field output · stress');
  });
});
