import { describe, expect, it } from 'vitest';
import { elementEdgeLines } from './meshEdges';

function edges(lines: Uint32Array): string[] {
  const result: string[] = [];
  for (let offset = 0; offset < lines.length; offset += 3) {
    expect(lines[offset]).toBe(2);
    result.push([lines[offset + 1]!, lines[offset + 2]!].sort((a, b) => a - b).join('-'));
  }
  return result.sort();
}

describe('elementEdgeLines', () => {
  // Unit square 0-1-2-3 in z=0, then 1-4-5-2 beside it (coplanar) or folded up along edge 1-2.
  const flat = new Float32Array([0, 0, 0, 1, 0, 0, 1, 1, 0, 0, 1, 0, 2, 0, 0, 2, 1, 0]);
  const folded = new Float32Array([0, 0, 0, 1, 0, 0, 1, 1, 0, 0, 1, 0, 1, 0, 1, 1, 1, 1]);
  const twoQuads = new Uint32Array([0, 1, 2, 0, 2, 3, 1, 4, 5, 1, 5, 2]);

  it('drops the diagonal of a quadrilateral face and keeps its outline', () => {
    expect(edges(elementEdgeLines(new Uint32Array([0, 1, 2, 0, 2, 3]), flat, new Int32Array([7, 7])))).toEqual(['0-1', '0-3', '1-2', '2-3']);
  });

  it('keeps the edge between two elements even when they are coplanar', () => {
    expect(edges(elementEdgeLines(twoQuads, flat, new Int32Array([7, 7, 8, 8])))).toEqual(['0-1', '0-3', '1-2', '1-4', '2-3', '2-5', '4-5']);
  });

  it('keeps the edge between two faces of one element', () => {
    expect(edges(elementEdgeLines(twoQuads, folded, new Int32Array([7, 7, 7, 7])))).toEqual(['0-1', '0-3', '1-2', '1-4', '2-3', '2-5', '4-5']);
  });

  it('treats a gently curved second-order face as one face and honours the angle limit', () => {
    const curved = new Float32Array(flat); curved[14] = .2; curved[17] = .2; // Second quad tilted by about 11 degrees.
    const oneElement = new Int32Array([7, 7, 7, 7]);
    expect(edges(elementEdgeLines(twoQuads, curved, oneElement))).not.toContain('1-2');
    expect(edges(elementEdgeLines(twoQuads, curved, oneElement, 5))).toContain('1-2');
  });

  it('ignores degenerate and out-of-range triangles', () => {
    expect(elementEdgeLines(new Uint32Array([0, 0, 1, 0, 1, 99]), flat, new Int32Array([1, 1])).length).toBe(3);
    expect(elementEdgeLines(new Uint32Array([]), flat, new Int32Array([])).length).toBe(0);
  });
});
