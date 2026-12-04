import { describe, expect, it } from 'vitest';
import { isMeshToolsAction, parseElementIdExpression } from './meshToolsEditor';
import { ACTION_TITLES, collectionActions, itemActions, type ActionTreeNode } from './treeActions';
import { actionCategory, actionSymbol, symbolMarkup } from './symbols';

describe('M03/M04 mesh tools and tree actions', () => {
  it('recognizes all M03/M04 mesh tool actions and titles', () => {
    const actions = [
      'nodeset-duplicate', 'elementset-duplicate', 'surface-duplicate',
      'part-rename', 'part-active',
      'cs-add', 'cs-save', 'cs-rename', 'cs-active', 'cs-remove',
      'mesh-transform', 'mesh-quality', 'mesh-delete-elements', 'mesh-append',
    ];
    for (const action of actions) {
      expect(isMeshToolsAction(action)).toBe(true);
      expect(ACTION_TITLES[action]).toBeTruthy();
      expect(symbolMarkup(actionSymbol(action))).toContain('<');
      expect(actionCategory(action).length).toBeGreaterThan(0);
    }
  });

  it('exposes duplicate on regions, transform/rename/active on parts, and CRUD on coordinate systems', () => {
    const makeNode = (overrides: Partial<ActionTreeNode>): ActionTreeNode => ({
      key: 'k', kind: 'item', name: 'Item', step: null, active: true, details: '',
      editor: null, creator: null, regionKind: null, children: [], ...overrides,
    });
    expect(itemActions(makeNode({ editor: 'node-set' })).map(a => a.action)).toContain('nodeset-duplicate');
    expect(itemActions(makeNode({ editor: 'element-set' })).map(a => a.action)).toContain('elementset-duplicate');
    expect(itemActions(makeNode({ editor: 'surface' })).map(a => a.action)).toContain('surface-duplicate');
    expect(itemActions(makeNode({ editor: 'part' })).map(a => a.action)).toEqual([
      'mesh-transform', 'part-isolate', 'part-ghost-others', 'part-show-all', 'part-rename', 'part-active', 'mesh-quality',
    ]);
    expect(itemActions(makeNode({ editor: 'coordinate-system' })).map(a => a.action)).toEqual([
      'cs-save', 'cs-rename', 'cs-active', 'cs-remove',
    ]);
    expect(collectionActions(makeNode({ kind: 'collection', creator: 'mesh' })).map(a => a.action)).toContain('mesh-append');
    expect(collectionActions(makeNode({ kind: 'collection', creator: 'coordinate-system' })).map(a => a.action)).toEqual(['cs-add']);
  });

  it('parses element ID expressions and ranges cleanly', () => {
    expect(parseElementIdExpression('5, 1:3, 10:14:2')).toEqual([1, 2, 3, 5, 10, 12, 14]);
    expect(() => parseElementIdExpression('')).toThrow();
    expect(() => parseElementIdExpression('0')).toThrow();
    expect(() => parseElementIdExpression('5:2')).toThrow();
    expect(() => parseElementIdExpression('abc')).toThrow();
  });
});
