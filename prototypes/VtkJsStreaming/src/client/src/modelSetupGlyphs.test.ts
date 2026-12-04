import { describe, expect, it } from 'vitest';
import { toHostSetupGlyphs } from './modelSetupGlyphs';

describe('modelSetupGlyphs', () => {
  it('converts finite backend FE glyphs to HostDirectionalGlyph entries', () => {
    const result = toHostSetupGlyphs([
      {
        name: 'Force · Step-1 · Load-1',
        category: 'force',
        kind: 'oriented-arrow',
        points: [[0, 10, 0]],
        directions: [[0, -1, 0]],
        rgba: [220, 38, 38, 255],
        symbolSize: 2.5,
      },
      {
        name: 'BC · Step-1 · Fixed-1',
        category: 'boundary',
        kind: 'general-cone',
        points: [[0, 0, 0], [5, 0, 0]],
        directions: [[0, 0, 1], [0, 0, 1]],
        rgba: [22, 163, 74, 255],
        symbolSize: 2.5,
      },
      {
        name: 'Invalid empty',
        category: 'force',
        kind: 'oriented-arrow',
        points: [],
        directions: [],
        rgba: [0, 0, 0, 255],
        symbolSize: 1,
      },
    ]);

    expect(result).toHaveLength(2);
    expect(result[0]!.kind).toBe('oriented-arrow');
    expect(result[0]!.symbolSize).toBe(2.5);
    expect(result[1]!.points).toHaveLength(2);
    expect(result[1]!.rgba).toEqual([22, 163, 74, 255]);
  });
});
