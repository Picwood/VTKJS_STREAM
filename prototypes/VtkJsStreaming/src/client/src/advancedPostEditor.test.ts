import { describe, expect, it } from 'vitest';
import {
  buildAnimationSchedule,
  buildColorMapPalette,
  buildScalarLegendState,
  computeSectionPlaneFromSlider,
  parseLimitMap,
  parseTableRows,
  toHostAnnotations,
  validateCaptureOptions,
  type ResultFieldRef,
  type ResultViewSettingsView,
} from './advancedPostEditor';

describe('M09 advancedPostEditor helpers', () => {
  it('generates valid RGB color palettes for all 5 color maps', () => {
    for (const name of ['CoolToWarm', 'Rainbow', 'Viridis', 'Plasma', 'Grayscale']) {
      const colors = buildColorMapPalette(name, 8);
      expect(colors).toHaveLength(8);
      for (const [r, g, b] of colors) {
        expect(r).toBeGreaterThanOrEqual(0);
        expect(r).toBeLessThanOrEqual(1);
        expect(g).toBeGreaterThanOrEqual(0);
        expect(g).toBeLessThanOrEqual(1);
        expect(b).toBeGreaterThanOrEqual(0);
        expect(b).toBeLessThanOrEqual(1);
      }
    }
  });

  it('builds display-only scalar legend state without altering physical summary values', () => {
    const summary = {
      field: { name: 'STRESS', component: 'MISES', step: 1, increment: 1, time: 1 },
      valueCount: 8,
      units: 'MPa',
      minimum: 10,
      minimumNodeId: 1,
      maximum: 200,
      maximumNodeId: 8,
      mean: 105,
      sha256: 'abc',
    };
    const settings: ResultViewSettingsView = {
      plotMode: 'ColorContours',
      colorMap: 'Viridis',
      legendAuto: false,
      legendMin: 50,
      legendMax: 150,
      legendSteps: 10,
      showUndeformedOverlay: false,
      showMinMaxAnnotations: true,
      transformationsVisible: true,
      sectionPlane: null,
    };
    const legend = buildScalarLegendState(summary, settings, {
      hasComplex: true,
      activeType: 'RealAtAngle',
      angleDeg: 45,
      availableTypes: ['Real', 'RealAtAngle'],
    });
    expect(legend.minimum).toBe(50);
    expect(legend.maximum).toBe(150);
    expect(legend.colors).toHaveLength(10);
    expect(legend.complexComponent).toBe('Real @ 45°');
    expect(legend.minMaxType).toBe('Custom range');
    // Original summary untouched
    expect(summary.minimum).toBe(10);
    expect(summary.maximum).toBe(200);
  });

  it('parses table rows and rejects malformed or inconsistent rows', () => {
    expect(parseTableRows('0, 0, 1\n1, 10, 21\n2; 20; 41')).toEqual([
      [0, 0, 1],
      [1, 10, 21],
      [2, 20, 41],
    ]);
    expect(() => parseTableRows('')).toThrow();
    expect(() => parseTableRows('0, 1\n1, 2, 3')).toThrow();
    expect(() => parseTableRows('0, NaN')).toThrow();
  });

  it('parses AllElements and named limit maps cleanly', () => {
    expect(parseLimitMap('235', 'AllElements')).toEqual({ 'All elements': 235 });
    expect(parseLimitMap('Part-1 = 250\nPart-2: 355', 'Parts')).toEqual({ 'Part-1': 250, 'Part-2': 355 });
    expect(() => parseLimitMap('Part-1 = -10', 'Parts')).toThrow();
    expect(() => parseLimitMap('BadLineWithoutSeparator', 'Parts')).toThrow();
  });

  it('computes section plane origins and normals along X/Y/Z with flip', () => {
    const bounds = [0, 10, -4, 4, 2, 6] as const;
    const px = computeSectionPlaneFromSlider(bounds, 'X', 0.25, false);
    expect(px.point).toEqual([2.5, 0, 4]);
    expect(px.normal).toEqual([1, 0, 0]);
    const pz = computeSectionPlaneFromSlider(bounds, 'Z', 0.5, true);
    expect(pz.point).toEqual([5, 0, 4]);
    expect(pz.normal).toEqual([0, 0, -1]);
  });

  it('builds deterministic animation schedules for frames, scale sweeps, and complex phases', () => {
    const fields: ResultFieldRef[] = [
      { name: 'DISP', component: 'U1', step: 1, increment: 2, time: 1.0 },
      { name: 'DISP', component: 'U1', step: 1, increment: 1, time: 0.5 },
      { name: 'STRESS', component: 'MISES', step: 1, increment: 1, time: 0.5 },
    ];
    const frameSched = buildAnimationSchedule(fields, 0, 'frames', 10);
    expect(frameSched.map(s => s.fieldIndex)).toEqual([1, 0]);
    expect(frameSched[0]!.label).toContain('1.1');

    const scaleSched = buildAnimationSchedule(fields, 0, 'scale', 20, 5);
    expect(scaleSched).toHaveLength(5);
    expect(scaleSched[0]!.scale).toBe(0);
    expect(scaleSched[4]!.scale).toBe(20);

    const complexSched = buildAnimationSchedule(fields, 0, 'complex', 5, 12);
    expect(complexSched).toHaveLength(12);
    expect(complexSched[0]!.complexAngleDeg).toBe(0);
    expect(complexSched[3]!.complexAngleDeg).toBe(90);
  });

  it('converts resolved annotations into VtkSceneView HostAnnotations', () => {
    const hostAnns = toHostAnnotations([{
      id: '__max', name: 'Max', kind: 'max', nodeId: 8, text: 'Max: 200 MPa (#8)',
      value: 200, units: 'MPa', x: 1, y: 1, z: 1, deformedX: 1.5, deformedY: 1, deformedZ: 1,
      visible: true, offset: [12, -20],
    }]);
    expect(hostAnns).toHaveLength(1);
    expect(hostAnns[0]!.anchorPoint).toEqual([1.5, 1, 1]);
    expect(hostAnns[0]!.drawBackground).toBe(true);
    expect(hostAnns[0]!.drawBorder).toBe(true);
  });

  it('validates PNG capture options and refuses out-of-range magnification', () => {
    expect(validateCaptureOptions(true, 2)).toEqual({ transparent: true, magnification: 2 });
    expect(() => validateCaptureOptions(false, 0)).toThrow();
    expect(() => validateCaptureOptions(false, 5)).toThrow();
    expect(() => validateCaptureOptions(false, 1.5)).toThrow();
  });
});
