"""Desktop public-editing oracle, starting with the first-step amplitude fixture."""
import json
import math
import os
from pathlib import Path
from System.Windows.Forms import Application

output = Path(os.environ['PREPOMAX_PARITY_OUTPUT'])
if output.exists():
    raise RuntimeError('Refusing to overwrite reference output.')
mode = os.environ['PREPOMAX_AMPLITUDE_MODE']
for name in ['Hold', 'Reload']:
    step = pmx.model.steps.add_static(name, time_period=1., initial_time_increment=.25,
        min_time_increment=1e-5, max_time_increment=.25, max_increments=40,
        incrementation_type='Automatic', nlgeom=True, perturbation=False,
        solver_type='Default', run_analysis=True, copy_bcs_and_loads=True)
    if mode == 'step' and name == 'Hold':
        step.loads.replace_concentrated_force(list(step.loads.get_names())[0], f1=.25 * .875, amplitude_name='Default')
        step.bcs.replace_displacement_rotation(list(step.bcs.get_names())[0], u1=.0001 * .875, amplitude_name='Default')
    if name == 'Reload':
        step.loads.replace_concentrated_force(list(step.loads.get_names())[0], f1=.5, amplitude_name='Pulse')
        step.bcs.replace_displacement_rotation(list(step.bcs.get_names())[0], u1=.0001, amplitude_name='Pulse')

model = next(form for form in Application.OpenForms if form.GetType().FullName == 'PrePoMax.FrmMain').Controller.Model

def entries(value):
    return value.values() if isinstance(value, dict) else value.Values

def number(value):
    value = float(value.Value)
    return None if math.isnan(value) else value

snapshot = {
    'amplitudes': [{'name': str(amp.Name), 'timeSpan': str(amp.TimeSpan), 'shiftX': float(amp.ShiftX), 'shiftY': float(amp.ShiftY),
                    'points': [[float(cell) for cell in row] for row in amp.TimeAmplitude]} for amp in entries(model.Amplitudes)],
    'steps': [{
        'name': str(step.Name), 'nlgeom': bool(step.Nlgeom), 'timePeriod': float(step.TimePeriod), 'initial': float(step.InitialTimeIncrement),
        'minimum': float(step.MinTimeIncrement), 'maximum': float(step.MaxTimeIncrement), 'maxIncrements': int(step.MaxIncrements),
        'boundaries': [{'region': str(bc.RegionName), 'amplitude': str(bc.AmplitudeName),
                        'values': [number(bc.U1), number(bc.U2), number(bc.U3), number(bc.UR1), number(bc.UR2), number(bc.UR3)]} for bc in entries(step.BoundaryConditions)],
        'loads': [{'region': str(load.RegionName), 'amplitude': str(load.AmplitudeName),
                   'values': [number(load.F1), number(load.F2), number(load.F3)]} for load in entries(step.Loads)],
    } for step in model.StepCollection.StepsList]
}
output.write_text(json.dumps(snapshot, indent=2, allow_nan=False) + '\n')
pmx.export_to_calculix(str(output) + '.inp')
print('TEST PASSED: bounded INP amplitude editing reference')
