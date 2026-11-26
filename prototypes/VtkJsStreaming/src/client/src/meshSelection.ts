/** Provisional mesh selection and its history. Independent of the viewport and of applied model edits. */
export type SelectionOperation = 'replace' | 'add' | 'subtract' | 'intersect' | 'invert';

export const maximumSelectionItems = 100000;
export const maximumSelectionSteps = 32;

/** Plain click replaces; Shift adds, Ctrl removes and Shift+Ctrl intersects, as in the desktop application. */
export function selectionOperation(event: { shiftKey: boolean; ctrlKey: boolean; metaKey?: boolean }): SelectionOperation {
  const control = event.ctrlKey || event.metaKey === true;
  if (event.shiftKey && control) return 'intersect';
  if (event.shiftKey) return 'add';
  if (control) return 'subtract';
  return 'replace';
}

function checked(ids: Iterable<number>): Set<number> {
  const result = new Set<number>();
  for (const id of ids) {
    if (!Number.isSafeInteger(id) || id <= 0) throw new RangeError('Mesh IDs must be positive integers.');
    result.add(id);
    if (result.size > maximumSelectionItems) throw new RangeError('Select at most 100000 mesh items.');
  }
  return result;
}

function equal(left: ReadonlySet<number>, right: ReadonlySet<number>): boolean {
  if (left.size !== right.size) return false;
  for (const id of left) if (!right.has(id)) return false;
  return true;
}

/** One kind of mesh item (nodes today; elements and faces use the same combination rules). */
export class MeshSelection {
  #history: Set<number>[];

  public constructor(ids: Iterable<number> = []) {
    this.#history = [checked(ids)];
  }

  public get ids(): number[] {
    return [...this.#history[this.#history.length - 1]!].sort((left, right) => left - right);
  }

  public get count(): number {
    return this.#history[this.#history.length - 1]!.size;
  }

  public get canUndo(): boolean {
    return this.#history.length > 1;
  }

  /** `invert` expects the complete selectable universe as `ids`. Returns whether the selection changed. */
  public apply(ids: Iterable<number>, operation: SelectionOperation = 'replace'): boolean {
    const incoming = checked(ids);
    const current = this.#history[this.#history.length - 1]!;
    let result: Set<number>;
    if (operation === 'replace') result = incoming;
    else if (operation === 'add') { result = new Set(current); for (const id of incoming) result.add(id); }
    else if (operation === 'subtract') { result = new Set(current); for (const id of incoming) result.delete(id); }
    else if (operation === 'intersect') { result = new Set(); for (const id of current) if (incoming.has(id)) result.add(id); }
    else { result = new Set(); for (const id of incoming) if (!current.has(id)) result.add(id); }
    if (result.size > maximumSelectionItems) throw new RangeError('Select at most 100000 mesh items.');
    if (equal(result, current)) return false;
    this.#history.push(result);
    if (this.#history.length > maximumSelectionSteps + 1) this.#history.splice(0, this.#history.length - maximumSelectionSteps - 1);
    return true;
  }

  public undo(): boolean {
    if (this.#history.length <= 1) return false;
    this.#history.pop();
    return true;
  }
}
