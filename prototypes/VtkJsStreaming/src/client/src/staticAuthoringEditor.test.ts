import { describe, expect, it } from 'vitest';
import { isStaticAuthoringAction, parseTwoColumnRows } from './staticAuthoringEditor';
import { formatMetric } from './resultsHistory';

describe('staticAuthoringEditor & resultsHistory helpers', () => {
  it('routes M05 authoring actions cleanly while leaving legacy handlers untouched', () => {
    for (const action of [
      'material-density-save', 'material-plastic-save', 'material-plastic-remove',
      'boundary-active', 'traction-add', 'rp-force-add', 'force-rename', 'force-active', 'force-remove',
      'pressure-add', 'gravity-add', 'centrifugal-add',
      'rp-add', 'constraint-tie-add', 'constraint-rigid-add', 'constraint-spring-add',
      'interaction-add', 'contact-pair-add', 'field-output-add', 'history-output-add',
    ]) {
      expect(isStaticAuthoringAction(action)).toBe(true);
    }
    for (const legacy of ['material-save', 'material-add', 'section-add', 'step-add', 'amplitude-add', 'boundary-save', 'force-add', 'force-save']) {
      expect(isStaticAuthoringAction(legacy)).toBe(false);
    }
  });

  it('parses plasticity two-column rows including Fortran D exponents and rejects malformed lines', () => {
    expect(parseTwoColumnRows('250, 0\n350 5.0D-2\n420\t0.15', 'plasticity')).toEqual([
      [250, 0],
      [350, 0.05],
      [420, 0.15],
    ]);
    expect(() => parseTwoColumnRows('', 'plasticity')).toThrow();
    expect(() => parseTwoColumnRows('250, 0, 1', 'plasticity')).toThrow();
    expect(() => parseTwoColumnRows('250, NaN', 'plasticity')).toThrow();
  });

  it('formats physical metrics cleanly across orders of magnitude', () => {
    expect(formatMetric(0)).toBe('0');
    expect(formatMetric(0.001)).toBe('0.001');
    expect(formatMetric(1.2345e-5)).toBe('1.2345e-5');
    expect(formatMetric(210000)).toBe('2.1000e+5');
    expect(formatMetric(Number.NaN)).toBe('—');
  });
});
