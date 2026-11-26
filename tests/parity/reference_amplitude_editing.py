"""Public desktop amplitude lifecycle; raw rename and explicit reference repair retained separately."""
import json
import math
import os
from pathlib import Path
from System.Windows.Forms import Application
output = Path(os.environ['PREPOMAX_PARITY_OUTPUT'])
model = next(form for form in Application.OpenForms if form.GetType().FullName == 'PrePoMax.FrmMain').Controller.Model

def entries(value): return value.values() if isinstance(value, dict) else value.Values

def number(value):
    value = float(value.Value)
    return None if math.isnan(value) else value

def snapshot(name, export=True):
    value = {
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
    path = output / (name + '.json')
    if path.exists(): raise RuntimeError('Refusing to overwrite reference.')
    path.write_text(json.dumps(value, indent=2, allow_nan=False)+'\n')
    if export: pmx.export_to_calculix(str(path)+'.inp')

def assign(step_name, kind, amplitude):
    step = pmx.model.steps[step_name]
    source = next(step for step in model.StepCollection.StepsList if str(step.Name) == step_name)
    if kind == 'Support':
        name = next(str(bc.Name) for bc in entries(source.BoundaryConditions) if str(bc.RegionName) == 'LEFT')
        step.bcs.replace_displacement_rotation(name, amplitude_name=amplitude)
    else:
        step.loads.replace_concentrated_force(next(str(load.Name) for load in entries(source.Loads)), amplitude_name=amplitude)

snapshot('initial')
pmx.model.amplitudes.add('Browser-ramp', [[0,0],[.5,1],[1,.25]], time_span='StepTime', shift_time=.125, shift_amplitude=.25)
snapshot('created')
assign('Load', 'Support', 'Browser-ramp'); snapshot('support')
assign('Load', 'NodalForce', 'Browser-ramp'); snapshot('force')
for name in ['Hold','Reload']:
    assign(name,'Support','Browser-ramp'); assign(name,'NodalForce','Browser-ramp')
snapshot('assigned-all')
pmx.model.amplitudes.replace('Browser-ramp', time_amplitude=[[0,0],[.5,.5],[1,1],[2,.25],[3,.5]], time_span='TotalTime', shift_time=0, shift_amplitude=0)
snapshot('edited')
pmx.model.amplitudes.rename('Browser-ramp', 'Edited-ramp')
snapshot('raw-rename', export=False)
for name in ['Load','Hold','Reload']:
    assign(name,'Support','Edited-ramp'); assign(name,'NodalForce','Edited-ramp')
snapshot('renamed')
assign('Load','Support','Default'); snapshot('detached')
assign('Load','Support','Edited-ramp'); snapshot('reattached')
pmx.model.amplitudes.remove(['Pulse']); snapshot('removed-unused')
print('TEST PASSED: amplitude lifecycle reference')
