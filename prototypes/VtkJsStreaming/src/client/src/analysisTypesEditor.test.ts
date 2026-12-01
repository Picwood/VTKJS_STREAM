import { describe, expect, it } from 'vitest';
import {
  buildAnalysisTypesEdit,
  formatNumberTable,
  isAnalysisTypesAction,
  parseNumberTable,
} from './analysisTypesEditor';

function formOf(entries: Record<string, string>): FormData {
  const form = new FormData();
  for (const [k, v] of Object.entries(entries)) form.append(k, v);
  return form;
}

describe('analysisTypesEditor (M08)', () => {
  it('recognizes all M08 actions and rejects non-M08 actions', () => {
    expect(isAnalysisTypesAction('material-properties-save')).toBe(true);
    expect(isAnalysisTypesAction('model-properties-save')).toBe(true);
    expect(isAnalysisTypesAction('analysis-step-add')).toBe(true);
    expect(isAnalysisTypesAction('initial-temp-add')).toBe(true);
    expect(isAnalysisTypesAction('defined-temp-add')).toBe(true);
    expect(isAnalysisTypesAction('temp-bc-add')).toBe(true);
    expect(isAnalysisTypesAction('thermal-load-add')).toBe(true);
    expect(isAnalysisTypesAction('analysis-job-run')).toBe(true);
    expect(isAnalysisTypesAction('analysis-job-inspect')).toBe(true);
    expect(isAnalysisTypesAction('material-save')).toBe(false);
    expect(isAnalysisTypesAction('geometry-remesh')).toBe(false);
  });

  it('parses and formats temperature-dependent material tables cleanly', () => {
    const parsed = parseNumberTable('210000, 0.3, 20\n195000 0.31 200\n# comment\n', 2, 3, 'Elastic');
    expect(parsed).toEqual([
      [210000, 0.3, 20],
      [195000, 0.31, 200],
    ]);
    expect(formatNumberTable(parsed, true)).toBe('210000, 0.3, 20\n195000, 0.31, 200');
    expect(formatNumberTable(parsed, false)).toBe('210000, 0.3\n195000, 0.31');
    expect(() => parseNumberTable('210000', 2, 3, 'Elastic')).toThrow(/expected 2–3/);
    expect(() => parseNumberTable('210000, NaN', 2, 3, 'Elastic')).toThrow(/finite/);
  });

  it('builds complete material-properties-save payload with thermal + temperature tables', () => {
    const payload = buildAnalysisTypesEdit('material-properties-save', formOf({
      name: 'STEEL',
      temperatureDependent: 'on',
      elasticTable: '210000, 0.3, 20\n190000, 0.31, 300',
      densityTable: '7.85e-9, 20',
      conductivityTable: '50, 20\n45, 300',
      specificHeatTable: '460e6, 20',
      zeroTemperature: '20',
      expansionTable: '1.2e-5, 20\n1.3e-5, 300',
      plasticHardening: 'Isotropic',
      plasticTable: '',
    })) as { action: string; name: string; materialProperties: Record<string, unknown> };
    expect(payload.action).toBe('material-properties-save');
    expect(payload.name).toBe('STEEL');
    expect(payload.materialProperties.temperatureDependent).toBe(true);
    expect(payload.materialProperties.thermalConductivity).toEqual([[50, 20], [45, 300]]);
    expect(payload.materialProperties.thermalExpansion).toEqual({
      zeroTemperature: 20,
      rows: [[1.2e-5, 20], [1.3e-5, 300]],
    });
    expect(payload.materialProperties.plastic).toBeNull();
  });

  it('builds frequency, buckle, and heat-transfer analysis step payloads', () => {
    const freq = buildAnalysisTypesEdit('analysis-step-add', formOf({
      stepKind: 'Frequency',
      name: 'Modal-1',
      numOfFrequencies: '8',
      lowerFrequency: '10',
      upperFrequency: '2000',
      perturbation: 'on',
      storage: 'on',
      solverType: 'PaStiX',
    })) as { analysisStepSettings: Record<string, unknown> };
    expect(freq.analysisStepSettings.kind).toBe('Frequency');
    expect(freq.analysisStepSettings.numOfFrequencies).toBe(8);
    expect(freq.analysisStepSettings.lowerFrequency).toBe(10);
    expect(freq.analysisStepSettings.upperFrequency).toBe(2000);
    expect(freq.analysisStepSettings.perturbation).toBe(true);
    expect(freq.analysisStepSettings.storage).toBe(true);

    const heat = buildAnalysisTypesEdit('analysis-step-add', formOf({
      stepKind: 'HeatTransfer',
      name: 'Thermal-1',
      steadyState: 'on',
      deltmx: '5',
      timePeriod: '10',
      initialTimeIncrement: '1',
    })) as { analysisStepSettings: Record<string, unknown> };
    expect(heat.analysisStepSettings.kind).toBe('HeatTransfer');
    expect(heat.analysisStepSettings.steadyState).toBe(true);
    expect(heat.analysisStepSettings.deltmx).toBe(5);
  });

  it('builds thermal BC, defined temperature, and convective film payloads', () => {
    const tbc = buildAnalysisTypesEdit('temp-bc-add', formOf({
      step: 'Thermal-1',
      name: 'HotEnd',
      regionSpec: 'NodeSetName:LEFT',
      temperature: '120',
      amplitudeName: 'Default',
    }));
    expect(tbc).toMatchObject({
      action: 'temp-bc-add',
      step: 'Thermal-1',
      name: 'HotEnd',
      regionType: 'NodeSetName',
      region: 'LEFT',
      temperature: 120,
    });

    const film = buildAnalysisTypesEdit('thermal-load-add', formOf({
      step: 'Thermal-1',
      name: 'ConvectionRight',
      loadKind: 'FilmHeatTransfer',
      regionSpec: 'SurfaceName:RIGHT_SURF',
      sinkTemperature: '20',
      filmCoefficient: '25',
      amplitude: 'Default',
      secondaryAmplitude: 'Default',
    })) as { thermalLoadSettings: Record<string, unknown> };
    expect(film.thermalLoadSettings).toMatchObject({
      name: 'ConvectionRight',
      kind: 'FilmHeatTransfer',
      regionType: 'SurfaceName',
      region: 'RIGHT_SURF',
      sinkTemperature: 20,
      filmCoefficient: 25,
    });
  });
});
