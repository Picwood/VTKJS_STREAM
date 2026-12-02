import { describe, expect, it } from 'vitest';
import {
  buildOrientationGlyphsForVtk,
  buildSampleDiscreteOrientationsXml,
  formatCompositeLayupSummary,
  parseCompositeLayersText,
  type OrientationGlyphTriadView,
} from './compositeEditor';

describe('M10 compositeEditor helpers', () => {
  it('parses ply rows including parameter equations and ignores comments/blank lines', () => {
    const parsed = parseCompositeLayersText('# Comment\n0.5, Ply, 0\n\n=T, Ply_2, =Angle\n');
    expect(parsed).toEqual([
      { thickness: '0.5', materialName: 'Ply', angle: '0' },
      { thickness: '=T', materialName: 'Ply_2', angle: '=Angle' },
    ]);
  });

  it('refuses malformed or empty ply rows', () => {
    expect(() => parseCompositeLayersText('   \n# only comments')).toThrow(/at least one ply/i);
    expect(() => parseCompositeLayersText('0.5, Ply')).toThrow(/Invalid ply row/);
  });

  it('formats symmetric and asymmetric laminate stack notations', () => {
    expect(formatCompositeLayupSummary([{ angleDeg: 0 }, { angleDeg: 90 }], true)).toBe('[0° / 90°]s');
    expect(formatCompositeLayupSummary([{ angleDeg: 45 }, { angleDeg: -45 }], false)).toBe('[45° / -45°]');
  });

  it('builds valid VTK.js oriented-arrow glyphs for fiber (1) and transverse (2) axes', () => {
    const triads: OrientationGlyphTriadView[] = [
      {
        elementId: 1,
        orientationName: 'Orient_1',
        origin: [12.5, 12.5, 0],
        axis1: [1, 0, 0],
        axis2: [0, 1, 0],
        normal: [0, 0, 1],
        characteristicLength: 25,
      },
      {
        elementId: 2,
        orientationName: 'Orient_1',
        origin: [37.5, 12.5, 0],
        axis1: [0.8660254, 0.5, 0],
        axis2: [-0.5, 0.8660254, 0],
        normal: [0, 0, 1],
        characteristicLength: 25,
      },
    ];
    const glyphs = buildOrientationGlyphsForVtk(triads, true, true);
    expect(glyphs).toHaveLength(2);
    const fiber = glyphs[0]!;
    const transverse = glyphs[1]!;
    expect(fiber.name).toBe('m10-fiber-axis-1');
    expect(fiber.kind).toBe('oriented-arrow');
    expect(fiber.points).toHaveLength(2);
    expect(fiber.directions[0]).toEqual([1, 0, 0]);
    expect(fiber.symbolSize).toBeGreaterThan(0);
    expect(transverse.name).toBe('m10-transverse-axis-2');
    expect(transverse.directions[0]).toEqual([0, 1, 0]);
    expect(buildOrientationGlyphsForVtk([], true, true)).toEqual([]);
    expect(buildOrientationGlyphsForVtk(triads, false, false)).toEqual([]);
  });

  it('produces valid DiscreteOrientations sample XML with GlobalRosette and StackingPoints', () => {
    const xml = buildSampleDiscreteOrientationsXml();
    expect(xml).toContain('<DiscreteOrientations>');
    expect(xml).toContain('<GlobalRosette');
    expect(xml).toContain('<Units Length="mm" Angle="deg" />');
    expect(xml).toContain('<StackingPoint Id="1">');
    expect(xml).toContain('<StackingPoint Id="2">');
  });
});
