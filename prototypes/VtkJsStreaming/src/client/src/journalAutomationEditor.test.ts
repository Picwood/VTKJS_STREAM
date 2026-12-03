import { describe, expect, it } from 'vitest';
import {
  exitStatusBadgeClass,
  filterVocabularyEntries,
  formatDurationLabel,
  formatExitCodeLabel,
} from './journalAutomationEditor';

describe('journalAutomationEditor pure utilities (M13)', () => {
  it('maps PrePoMax unattended exit codes to badge styles and labels', () => {
    expect(exitStatusBadgeClass(0)).toBe('m11-pill green');
    expect(exitStatusBadgeClass(5)).toBe('m11-pill warn');
    expect(exitStatusBadgeClass(4)).toBe('m11-pill warn');
    expect(exitStatusBadgeClass(7)).toBe('m11-pill warn');
    expect(exitStatusBadgeClass(3)).toBe('m11-pill err');
    expect(exitStatusBadgeClass(-1)).toBe('m11-pill blue');

    expect(formatExitCodeLabel(0, 'Ok')).toBe('0 · Ok');
    expect(formatExitCodeLabel(5, 'PromptRefused')).toBe('5 · PromptRefused');
    expect(formatExitCodeLabel(7, 'Cancelled')).toBe('7 · Cancelled');
    expect(formatExitCodeLabel(-1, 'Running')).toBe('Running');
  });

  it('formats execution durations cleanly', () => {
    expect(formatDurationLabel(42)).toBe('42 ms');
    expect(formatDurationLabel(1520)).toBe('1.52 s');
    expect(formatDurationLabel(-5)).toBe('—');
  });

  it('filters API enum vocabulary entries case-insensitively', () => {
    const entries = [
      { argumentKey: 'unit_system', enumName: 'UnitSystemType', values: ['MM_TON_S_C', 'M_KG_S_C'], description: 'Engineering units' },
      { argumentKey: 'hardening', enumName: 'PlasticHardening', values: ['Isotropic', 'Kinematic'], description: 'Plasticity law' },
    ];
    expect(filterVocabularyEntries(entries, '')).toHaveLength(2);
    expect(filterVocabularyEntries(entries, 'kinematic')).toHaveLength(1);
    expect(filterVocabularyEntries(entries, 'UNIT_SYSTEM')[0]?.argumentKey).toBe('unit_system');
    expect(filterVocabularyEntries(entries, 'nonexistent')).toHaveLength(0);
  });
});
