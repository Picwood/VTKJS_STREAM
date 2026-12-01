import { describe, expect, it } from 'vitest';
import {
  buildConvergenceChartModel,
  buildMorphDeltaMap,
  criterionRatio,
  formatDeltaTVec,
  formatVerificationDeltaRows,
  validateMultiMorphOptimizationRequest,
  validateOptimizationRequest,
  type MorphEvalMetricsView,
  type MultiSurfaceMorphPayload,
  type OptimizationCriterionSpec,
  type OptimizationVerificationView,
  type VertexMorphPayload,
} from './optimizeEditor';

function sampleEval(overrides: Partial<MorphEvalMetricsView> = {}): MorphEvalMetricsView {
  return {
    ok: true,
    deltaT: 0,
    maxVmIp: 200,
    maxVmIpElem: 1,
    maxVmNodal: 195,
    maxVmNodalNode: 12,
    maxUMag: 2.0,
    maxUNode: 55,
    maxUx: 0.2,
    maxUy: 0.1,
    maxUz: 1.98,
    strainEnergy: 100,
    morphVolume: 500,
    volumeDelta: 0,
    minXsj: 1.2,
    wallSeconds: 0.4,
    newtonIters: 1,
    increments: 1,
    solves: 1,
    factorizations: 1,
    symReuses: 0,
    fgmresHits: 0,
    fgmresIters: 0,
    frdFileName: 'model.frd',
    errorCode: null,
    errorMessage: null,
    ...overrides,
  };
}

function sampleMorph(overrides: Partial<VertexMorphPayload> = {}): VertexMorphPayload {
  return {
    surfaceName: 'TOP_SURF',
    faceIds: null,
    transitionWidth: 1.0,
    bufferLayers: 4,
    smoothNormals: true,
    protectBoundaries: true,
    maxThickness: 3.0,
    minScaledJacobian: 0.1,
    ...overrides,
  };
}

describe('optimizeEditor validation and chart model', () => {
  it('accepts valid named-surface and picked-face optimization payloads', () => {
    const criteria: OptimizationCriterionSpec[] = [
      { kind: 'von_mises_ip', targetValue: 150, scopeKind: 'morph_surface', scopeName: null },
      { kind: 'displacement_mag', targetValue: 1.2, scopeKind: 'nset', scopeName: 'TIP_NODES' },
      { kind: 'stiffness_gain_pct', targetValue: 20, scopeKind: 'all', scopeName: null },
    ];
    expect(validateOptimizationRequest(sampleMorph(), criteria, 'pardiso')).toEqual({ ok: true });
    expect(
      validateOptimizationRequest(sampleMorph({ surfaceName: null, faceIds: [12, 22] }), criteria, 'pastix'),
    ).toEqual({ ok: true });
  });

  it('rejects missing surface, empty criteria, invalid solver, or conflicting same-family scopes', () => {
    const validCrit: OptimizationCriterionSpec[] = [
      { kind: 'von_mises_ip', targetValue: 150, scopeKind: 'morph_surface', scopeName: null },
    ];
    expect(validateOptimizationRequest(sampleMorph({ surfaceName: null, faceIds: [] }), validCrit, 'pardiso').ok).toBe(false);
    expect(validateOptimizationRequest(sampleMorph(), [], 'pardiso').ok).toBe(false);
    expect(validateOptimizationRequest(sampleMorph(), validCrit, 'spooles').ok).toBe(false);

    const conflictingStress: OptimizationCriterionSpec[] = [
      { kind: 'von_mises_ip', targetValue: 150, scopeKind: 'morph_surface', scopeName: null },
      { kind: 'von_mises_nodal', targetValue: 150, scopeKind: 'elset', scopeName: 'EALL' },
    ];
    expect(validateOptimizationRequest(sampleMorph(), conflictingStress, 'pardiso').ok).toBe(false);
  });

  it('computes normalized criterion ratios including stiffness gain %', () => {
    const base = sampleEval({ deltaT: 0, maxVmIp: 200, strainEnergy: 120, volumeDelta: 0 });
    const thickened = sampleEval({ deltaT: 1.5, maxVmIp: 120, strainEnergy: 100, volumeDelta: 60 });

    expect(
      criterionRatio({ kind: 'von_mises_ip', targetValue: 150, scopeKind: 'morph_surface', scopeName: null }, base, thickened),
    ).toBeCloseTo(0.8, 6);
    // 20% stiffness gain => target W = 120 / 1.2 = 100 => ratio = 100 / 100 = 1.0
    expect(
      criterionRatio({ kind: 'stiffness_gain_pct', targetValue: 20, scopeKind: 'all', scopeName: null }, base, thickened),
    ).toBeCloseTo(1.0, 6);
    expect(
      criterionRatio({ kind: 'volume_delta', targetValue: 120, scopeKind: 'morph_surface', scopeName: null }, base, thickened),
    ).toBeCloseTo(0.5, 6);
  });

  it('builds convergence chart model filtering out failed iterations', () => {
    const history: MorphEvalMetricsView[] = [
      sampleEval({ deltaT: 0, maxVmIp: 200 }),
      sampleEval({ ok: false, deltaT: 5.0, errorCode: 'negative_jacobian' }),
      sampleEval({ deltaT: 1.2, maxVmIp: 140 }),
    ];
    const criteria: OptimizationCriterionSpec[] = [
      { kind: 'von_mises_ip', targetValue: 150, scopeKind: 'morph_surface', scopeName: null },
    ];
    const model = buildConvergenceChartModel(history, criteria);
    expect(model.series).toHaveLength(1);
    expect(model.series[0]?.points).toHaveLength(2);
    expect(model.series[0]?.points[0]?.iter).toBe(0);
    expect(model.series[0]?.points[1]?.iter).toBe(2);
    expect(model.maxDeltaT).toBeCloseTo(1.2, 6);
  });

  it('formats full-history verification delta rows', () => {
    const v: OptimizationVerificationView = {
      deltaT: 1.5,
      solver: 'pastix',
      continuationMaxVmIp: 142.5,
      freshMaxVmIp: 142.52,
      vmIpDiffPct: 0.014,
      continuationMaxVmNodal: 138.1,
      freshMaxVmNodal: 138.1,
      vmNodalDiffPct: 0,
      continuationMaxUMag: 0.91,
      freshMaxUMag: 0.9102,
      uMagDiffPct: 0.022,
      continuationStrainEnergy: 54.3,
      freshStrainEnergy: 54.31,
      strainEnergyDiffPct: 0.018,
      continuationWallSeconds: 0.12,
      freshWallSeconds: 0.65,
      continuationIncrements: 1,
      freshIncrements: 4,
      continuationFactorizations: 0,
      freshFactorizations: 15,
    };
    const rows = formatVerificationDeltaRows(v);
    expect(rows).toHaveLength(5);
    expect(rows[0]?.delta).toBe('0.014%');
    expect(rows[4]?.continuation).toBe('1 / 0');
    expect(rows[4]?.fresh).toBe('4 / 15');
  });

  it('builds a clean node-delta map for live 3D morph previews', () => {
    const map = buildMorphDeltaMap([
      { nodeId: 10, x: 1, y: 2, z: 3, dx: 0, dy: 0, dz: 1 },
      { nodeId: 11, x: 2, y: 2, z: 3, dx: Number.NaN, dy: 0, dz: 1 },
      { nodeId: 12, x: 3, y: 2, z: 3, dx: 0.5, dy: 0.5, dz: 0.707 },
    ]);
    expect(map.size).toBe(2);
    expect(map.get(10)).toEqual([0, 0, 1]);
    expect(map.has(11)).toBe(false);
    expect(map.get(12)).toEqual([0.5, 0.5, 0.707]);
  });

  it('supports two-way thinning bounds and multi-surface validation', () => {
    const validCrit: OptimizationCriterionSpec[] = [
      { kind: 'von_mises_ip', targetValue: 150, scopeKind: 'morph_surface', scopeName: null },
    ];
    // Pure thinning [min=-1.5, max=0] and two-way [min=-1.5, max=2.5] are valid
    expect(validateOptimizationRequest(sampleMorph({ minThickness: -1.5, maxThickness: 0 }), validCrit, 'pardiso')).toEqual({ ok: true });
    expect(validateOptimizationRequest(sampleMorph({ minThickness: -1.5, maxThickness: 2.5 }), validCrit, 'pastix')).toEqual({ ok: true });
    // Invalid bounds: min > 0, max < 0, or zero span [0, 0]
    expect(validateOptimizationRequest(sampleMorph({ minThickness: 0.5, maxThickness: 2.0 }), validCrit, 'pardiso').ok).toBe(false);
    expect(validateOptimizationRequest(sampleMorph({ minThickness: -1.0, maxThickness: -0.2 }), validCrit, 'pardiso').ok).toBe(false);
    expect(validateOptimizationRequest(sampleMorph({ minThickness: 0, maxThickness: 0 }), validCrit, 'pardiso').ok).toBe(false);

    const multi: MultiSurfaceMorphPayload = {
      regions: [
        { label: 'Root', surfaceName: 'SURF_ROOT', faceIds: null, minThickness: -1.0, maxThickness: 3.0 },
        { label: 'Tip', surfaceName: 'SURF_TIP', faceIds: null, minThickness: -1.5, maxThickness: 2.0 },
      ],
      coupled: false,
      transitionWidth: 0,
      bufferLayers: 4,
      smoothNormals: true,
      protectBoundaries: true,
      minScaledJacobian: 0.1,
    };
    expect(validateMultiMorphOptimizationRequest(multi, validCrit, 'pardiso')).toEqual({ ok: true });
    expect(
      validateMultiMorphOptimizationRequest({ ...multi, regions: [multi.regions[0]!, { ...multi.regions[1]!, surfaceName: null, faceIds: [] }] }, validCrit, 'pardiso').ok,
    ).toBe(false);

    expect(formatDeltaTVec(null, -0.75)).toBe('-0.75');
    expect(formatDeltaTVec([1.25], 1.25)).toBe('1.25');
    expect(formatDeltaTVec([1.25, -0.5], 1.25)).toBe('[1.25, -0.5]');
  });
});
