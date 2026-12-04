import { describe, expect, it } from 'vitest';
import { buildResultsTreeBranches } from './resultsTree';

describe('resultsTree', () => {
  it('builds structured branches for fields, result sets, cards, histories, and fatigue', () => {
    const branches = buildResultsTreeBranches({
      hasProject: true,
      readOnly: false,
      hasFrd: true,
      selectedFieldIndex: 1,
      fields: [
        { name: 'DISP', component: 'MAG', step: 1, increment: 1, time: 1 },
        { name: 'STRESS', component: 'MISES', step: 1, increment: 1, time: 1 },
      ],
      resultSets: [
        {
          id: 'rs1',
          name: 'Static Run',
          frdFileName: 'run.frd',
          frdBytes: 1024,
          frdSha256: 'abc',
          datFileName: null,
          datBytes: 0,
          hasDat: false,
          source: 'frd',
          revision: 1,
          createdUtc: '2026-01-01T00:00:00Z',
          hasComplex: false,
          active: true,
        },
      ],
      postProcessing: null,
      histories: [
        {
          set: 'NSET_1',
          field: 'RF',
          component: 'RF1',
          unit: 'N',
          entries: ['1'],
          samples: 10,
          minimumTime: 0,
          maximumTime: 1,
        },
      ],
    });

    expect(branches.map(b => b.key)).toEqual([
      'results/sets',
      'results/fields',
      'results/tools',
      'results/histories',
      'results/fatigue',
    ]);
    const fieldsBranch = branches.find(b => b.key === 'results/fields')!;
    expect(fieldsBranch.entries[1]!.active).toBe(true);
    expect(fieldsBranch.entries[1]!.label).toBe('STRESS · MISES');
  });

  it('returns empty list when no project is open', () => {
    expect(buildResultsTreeBranches({
      hasProject: false,
      readOnly: false,
      hasFrd: false,
      selectedFieldIndex: null,
      fields: [],
      resultSets: [],
      postProcessing: null,
      histories: [],
    })).toEqual([]);
  });
});
