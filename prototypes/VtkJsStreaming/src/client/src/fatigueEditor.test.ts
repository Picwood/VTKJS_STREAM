import { describe, expect, it } from 'vitest';
import {
  buildSvgPolylinePoints,
  computeEffectiveSnValues,
  formatFatigueMetric,
  inverseNormalCdf,
} from './fatigueEditor';

describe('fatigueEditor pure utilities (M12)', () => {
  it('computes Acklam inverse standard normal CDF accurately', () => {
    expect(inverseNormalCdf(0.5)).toBeCloseTo(0, 10);
    expect(inverseNormalCdf(0.977)).toBeCloseTo(1.99539331, 6);
    expect(inverseNormalCdf(0.023)).toBeCloseTo(-1.99539331, 6);
    expect(inverseNormalCdf(0.999)).toBeCloseTo(3.0902323, 5);
    expect(() => inverseNormalCdf(0)).toThrow(RangeError);
    expect(() => inverseNormalCdf(1)).toThrow(RangeError);
  });

  it('computes survival probability shift factor and effective ds1 / ds2', () => {
    const base = { ds1: 100, n1: 2e6, n2: 1e7, m1: 3, gf: 1.0, ps: 97.7, std: 0.2 };
    const at977 = computeEffectiveSnValues(base);
    expect(at977.shiftFactor).toBeCloseTo(1.0, 12);
    expect(at977.effectiveDs1).toBeCloseTo(100, 12);
    expect(at977.effectiveDs2).toBeCloseTo(100 * Math.pow(0.2, 1 / 3), 9);

    const at50 = computeEffectiveSnValues({ ...base, ps: 50 });
    const expectedShift = Math.pow(10, inverseNormalCdf(0.977) * 0.2 / 3);
    expect(at50.shiftFactor).toBeCloseTo(expectedShift, 9);
    expect(at50.effectiveDs1).toBeCloseTo(100 * expectedShift, 9);
    expect(at50.effectiveDs1).toBeGreaterThan(at977.effectiveDs1);

    const withSafety = computeEffectiveSnValues({ ...base, gf: 1.25 });
    expect(withSafety.effectiveDs2).toBeCloseTo(at977.effectiveDs2 / 1.25, 9);
  });

  it('formats fatigue metrics cleanly for summary cards', () => {
    expect(formatFatigueMetric(null, 'life')).toBe('∞');
    expect(formatFatigueMetric(1e16, 'life')).toBe('∞');
    expect(formatFatigueMetric(1.5e6, 'life')).toBe('1.500e+6');
    expect(formatFatigueMetric(1250.4, 'life')).toBe('1250.4');
    expect(formatFatigueMetric(0, 'damage')).toBe('0');
    expect(formatFatigueMetric(1.5e-5, 'damage')).toBe('1.500e-5');
    expect(formatFatigueMetric(0.4521, 'damage')).toBe('0.4521');
    expect(formatFatigueMetric(null, 'ur')).toBe('—');
    expect(formatFatigueMetric(0.75234, 'ur')).toBe('0.7523');
  });

  it('builds valid SVG polyline points for signal & FFT charts', () => {
    expect(buildSvgPolylinePoints([0], [1], 320, 76)).toBe('');
    const pts = buildSvgPolylinePoints([0, 0.5, 1.0], [-1, 1, 0], 320, 76, 6);
    const coords = pts.split(' ').map(pair => pair.split(',').map(Number));
    expect(coords).toHaveLength(3);
    expect(coords[0]).toEqual([6, 70]);
    expect(coords[1]).toEqual([160, 6]);
    expect(coords[2]).toEqual([314, 38]);
  });
});
