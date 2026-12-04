import { describe, expect, it } from 'vitest';
import { ACTION_TITLES } from './treeActions';
import { actionCategory, actionMenuSymbol, actionSymbol, nodeCategory, nodeSymbol, symbolMarkup, symbolTone, type SymbolId } from './symbols';

describe('symbols', () => {
  it('maps every workspace action to a valid symbol, menu symbol and category', () => {
    for (const action of Object.keys(ACTION_TITLES)) {
      const sym = actionSymbol(action);
      const menuSym = actionMenuSymbol(action);
      expect(symbolMarkup(sym).length).toBeGreaterThan(20);
      expect(symbolMarkup(menuSym).length).toBeGreaterThan(20);
      expect(symbolTone(sym)).toBeTruthy();
      expect(actionCategory(action).length).toBeGreaterThan(2);
    }
    expect(actionSymbol('support-add')).toBe('support-fixed');
    expect(actionSymbol('boundary-add')).toBe('boundary');
    expect(actionMenuSymbol('material-remove')).toBe('remove');
    expect(actionMenuSymbol('step-duplicate')).toBe('duplicate');
  });

  it('never embeds SVG text elements that would pollute DOM textContent', () => {
    const ids: SymbolId[] = [
      'model', 'geometry', 'mesh', 'part', 'node-set', 'element-set', 'surface', 'feature',
      'reference-point', 'cylinder', 'coordinate-system', 'material', 'section', 'constraint',
      'contact', 'interaction', 'contact-pair', 'distribution', 'amplitude', 'initial-condition',
      'steps', 'step', 'history-output', 'field-output', 'boundary', 'support-fixed', 'load',
      'defined-field', 'analysis', 'results', 'export', 'upload', 'project', 'edit', 'rename',
      'duplicate', 'toggle', 'copy-conditions', 'remove',
    ];
    for (const id of ids) {
      const markup = symbolMarkup(id);
      expect(markup).not.toMatch(/<text\b|<title\b/i);
    }
  });

  it('maps Mustelem model tree branches and items to domain symbols', () => {
    const cases: Array<[Parameters<typeof nodeSymbol>[0], SymbolId, string]> = [
      [{ key: 'model', kind: 'model', editor: null, creator: null }, 'model', 'Model'],
      [{ key: 'model/mesh', kind: 'collection', editor: null, creator: null }, 'mesh', 'Mesh'],
      [{ key: 'model/mesh/node-sets', kind: 'collection', editor: null, creator: 'node-set' }, 'node-set', 'Node Set'],
      [{ key: 'model/materials', kind: 'collection', editor: null, creator: 'material' }, 'material', 'Material'],
      [{ key: 'model/materials/Steel', kind: 'material', editor: 'material', creator: null }, 'material', 'Material'],
      [{ key: 'model/sections/Sec-1', kind: 'section', editor: 'section', creator: null }, 'section', 'Section'],
      [{ key: 'model/steps', kind: 'collection', editor: null, creator: 'step' }, 'steps', 'Analysis Steps'],
      [{ key: 'model/steps/Step-1', kind: 'step', editor: 'step', creator: null }, 'step', 'Static Step'],
      [{ key: 'model/steps/Step-1/bcs', kind: 'collection', editor: null, creator: 'boundary' }, 'boundary', 'Boundary Condition'],
      [{ key: 'model/steps/Step-1/loads', kind: 'collection', editor: null, creator: 'force' }, 'load', 'Load'],
      [{ key: 'model/steps/Step-1/field-outputs', kind: 'collection', editor: null, creator: 'field-output' }, 'field-output', 'Field Output'],
      [{ key: 'analyses', kind: 'collection', editor: null, creator: null }, 'analysis', 'Analysis'],
    ];
    for (const [node, expectedSym, expectedCategory] of cases) {
      expect(nodeSymbol(node)).toBe(expectedSym);
      expect(nodeCategory(node)).toBe(expectedCategory);
    }
  });
});
