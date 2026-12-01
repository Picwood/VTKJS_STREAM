import { describe, expect, it } from 'vitest';
import { buildFilledFaceOverlay, getNodeOverlayStride, maximumExactNodeOverlayPoints,
  maximumSampledNodeOverlayPoints } from './selectionOverlay';

describe('adaptive node selection overlays', () => {
  it('keeps overlays exact through one million rendered matches', () => {
    expect(getNodeOverlayStride(0)).toBe(1);
    expect(getNodeOverlayStride(maximumExactNodeOverlayPoints)).toBe(1);
  });

  it('uses a deterministic bounded stride for larger selections', () => {
    expect(getNodeOverlayStride(maximumExactNodeOverlayPoints + 1)).toBe(3);
    expect(getNodeOverlayStride(3_000_000)).toBe(6);
    expect(Math.ceil(8_000_000 / getNodeOverlayStride(8_000_000)))
      .toBeLessThanOrEqual(maximumSampledNodeOverlayPoints);
  });

  it('rejects invalid counts', () => {
    expect(() => getNodeOverlayStride(-1)).toThrow(/invalid/);
    expect(() => getNodeOverlayStride(1.5)).toThrow(/invalid/);
  });
});

describe('filled surface and element selection overlays', () => {
  // Single coplanar quad split into two triangles (0-1-2 and 0-2-3) on Z = 0
  const quadPositions = new Float32Array([
    0, 0, 0,
    1, 0, 0,
    1, 1, 0,
    0, 1, 0,
  ]);
  const quadConnectivity = new Uint32Array([0, 1, 2, 0, 2, 3]);

  it('emits filled polygon triangles and omits interior quad diagonals on coplanar surfaces', () => {
    const overlay = buildFilledFaceOverlay(quadConnectivity, quadPositions, [0, 1]);
    expect(overlay.triangleCount).toBe(2);
    expect(Array.from(overlay.polys)).toEqual([3, 0, 1, 2, 3, 0, 2, 3]);
    // 4 outer edges only — shared diagonal (0, 2) must be omitted
    expect(overlay.borderLines.length).toBe(4 * 3);
    expect(overlay.positions.length).toBe(4 * 3);
  });

  it('retains sharp crease edges between angled faces while keeping faces filled', () => {
    // Two orthogonal triangles sharing edge (0, 1): one in XY plane, one in XZ plane
    const positions = new Float32Array([
      0, 0, 0,
      1, 0, 0,
      0, 1, 0,
      0, 0, 1,
    ]);
    const connectivity = new Uint32Array([0, 1, 2, 0, 3, 1]);
    const overlay = buildFilledFaceOverlay(connectivity, positions, [0, 1]);
    expect(overlay.triangleCount).toBe(2);
    expect(overlay.polys.length).toBe(8);
    // 4 outer boundary edges + 1 90-degree crease edge = 5 lines
    expect(overlay.borderLines.length).toBe(5 * 3);
  });

  it('keeps element boundary edges when keepElementEdges is enabled', () => {
    const sourceElementIds = new Int32Array([10, 11]);
    const overlay = buildFilledFaceOverlay(quadConnectivity, quadPositions, [0, 1], {
      sourceElementIds,
      keepElementEdges: true,
    });
    expect(overlay.triangleCount).toBe(2);
    // Shared edge between element 10 and element 11 is kept (4 outer + 1 inter-element = 5)
    expect(overlay.borderLines.length).toBe(5 * 3);
  });
});
