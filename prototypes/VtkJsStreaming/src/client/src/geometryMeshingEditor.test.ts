import { describe, expect, it } from 'vitest';
import {
  isGeometryFileName,
  isGeometryMeshingAction,
} from './geometryMeshingEditor';
import { ACTION_TITLES, collectionActions, itemActions, primaryItemAction, type ActionTreeNode } from './treeActions';
import { actionCategory, actionSymbol, nodeCategory, nodeSymbol, symbolMarkup } from './symbols';

const makeNode = (overrides: Partial<ActionTreeNode>): ActionTreeNode => ({
  key: 'k', kind: 'item', name: 'Item', step: null, active: true, details: '',
  editor: null, creator: null, regionKind: null, children: [], ...overrides,
});

describe('M07 geometry, meshing actions, and symbols', () => {
  it('recognizes supported CAD and STL import extensions', () => {
    for (const file of ['L_bracket_r.step', 'part.STP', 'hull.iges', 'hull.IGS', 'box.brep', 'solid.geo', 'cube.stl']) {
      expect(isGeometryFileName(file)).toBe(true);
    }
    for (const file of ['mesh.inp', 'project.pma', 'results.frd', 'volume.msh', 'model.mesh', 'noext']) {
      expect(isGeometryFileName(file)).toBe(false);
    }
  });

  it('recognizes all M07 geometry and meshing actions with titles, categories, and SVG symbols', () => {
    const actions = ['geometry-info', 'geometry-remesh', 'geometry-transform', 'geometry-edit', 'geometry-export'];
    for (const action of actions) {
      expect(isGeometryMeshingAction(action)).toBe(true);
      expect(ACTION_TITLES[action]).toBeTruthy();
      expect(symbolMarkup(actionSymbol(action))).toContain('<');
      expect(actionCategory(action).length).toBeGreaterThan(0);
    }
    expect(isGeometryMeshingAction('material-add')).toBe(false);
  });

  it('exposes contextual geometry actions and symbols across Geometry collections and CAD nodes', () => {
    const geoCollection = makeNode({ key: 'model/geometry', kind: 'collection', creator: 'geometry' });
    expect(collectionActions(geoCollection).map(a => a.action)).toEqual([
      'geometry-remesh', 'geometry-info', 'geometry-transform', 'geometry-edit', 'geometry-export',
    ]);
    expect(nodeSymbol(geoCollection)).toBe('geometry');
    expect(nodeCategory(geoCollection)).toBe('Geometry');

    const setupCollection = makeNode({ key: 'model/geometry/mesh-setup', kind: 'collection', creator: 'mesh-setup' });
    expect(collectionActions(setupCollection).map(a => a.action)).toEqual(['geometry-remesh', 'geometry-info']);
    expect(nodeSymbol(setupCollection)).toBe('mesher');

    const cadFace = makeNode({ key: 'model/geometry/faces/3', kind: 'cad-face', editor: 'cad-face', regionKind: 'surface' });
    expect(itemActions(cadFace).map(a => a.action)).toEqual(['geometry-remesh', 'geometry-edit', 'geometry-info']);
    expect(primaryItemAction(cadFace)?.action).toBe('geometry-remesh');
    expect(nodeSymbol(cadFace)).toBe('surface');

    const cadVolume = makeNode({ key: 'model/geometry/volumes/1', kind: 'cad-volume', editor: 'cad-volume' });
    expect(itemActions(cadVolume).map(a => a.action)).toEqual(['geometry-transform', 'geometry-edit', 'geometry-export', 'geometry-info']);
    expect(primaryItemAction(cadVolume)?.action).toBe('geometry-transform');

    const cadSource = makeNode({ key: 'model/geometry/source', kind: 'cad-source', editor: 'cad-source' });
    expect(primaryItemAction(cadSource)?.action).toBe('geometry-info');
  });
});
