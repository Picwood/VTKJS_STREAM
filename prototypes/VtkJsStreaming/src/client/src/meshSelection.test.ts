import { describe, expect, it } from 'vitest';
import { MeshSelection, maximumSelectionSteps, selectionOperation } from './meshSelection';

describe('MeshSelection', () => {
  it('combines picks as replace, add, subtract, intersect and invert', () => {
    const selection = new MeshSelection([3, 1]);
    expect(selection.ids).toEqual([1, 3]);
    selection.apply([2, 3], 'add');
    expect(selection.ids).toEqual([1, 2, 3]);
    selection.apply([1, 9], 'subtract');
    expect(selection.ids).toEqual([2, 3]);
    selection.apply([3, 4], 'intersect');
    expect(selection.ids).toEqual([3]);
    selection.apply([1, 2, 3, 4], 'invert');
    expect(selection.ids).toEqual([1, 2, 4]);
    selection.apply([7]);
    expect(selection.ids).toEqual([7]);
  });

  it('records only real changes and undoes them in order', () => {
    const selection = new MeshSelection();
    expect(selection.canUndo).toBe(false);
    expect(selection.apply([1])).toBe(true);
    expect(selection.apply([1], 'add')).toBe(false);
    expect(selection.apply([2], 'add')).toBe(true);
    expect(selection.undo()).toBe(true);
    expect(selection.ids).toEqual([1]);
    expect(selection.undo()).toBe(true);
    expect(selection.count).toBe(0);
    expect(selection.undo()).toBe(false);
  });

  it('bounds its history and rejects invalid or excessive IDs without changing state', () => {
    const selection = new MeshSelection();
    for (let id = 1; id <= maximumSelectionSteps + 10; id += 1) selection.apply([id], 'add');
    let undone = 0;
    while (selection.undo()) undone += 1;
    expect(undone).toBe(maximumSelectionSteps);
    const before = selection.ids;
    expect(() => selection.apply([0], 'add')).toThrow(RangeError);
    expect(() => selection.apply([1.5], 'add')).toThrow(RangeError);
    expect(() => selection.apply(Array.from({ length: 100001 }, (_, index) => index + 1))).toThrow(RangeError);
    expect(selection.ids).toEqual(before);
  });

  it('maps keyboard modifiers to the desktop selection operations', () => {
    expect(selectionOperation({ shiftKey: false, ctrlKey: false })).toBe('replace');
    expect(selectionOperation({ shiftKey: true, ctrlKey: false })).toBe('add');
    expect(selectionOperation({ shiftKey: false, ctrlKey: true })).toBe('subtract');
    expect(selectionOperation({ shiftKey: true, ctrlKey: true })).toBe('intersect');
    expect(selectionOperation({ shiftKey: false, ctrlKey: false, metaKey: true })).toBe('subtract');
  });
});
