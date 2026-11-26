# Build the desktop editing oracle from the first-step input using public commands.
import os
if os.environ.get('PREPOMAX_HISTORY_ORACLE') == 'editor':
    for name in ['Hold', 'Increase', 'Release']:
        step = pmx.model.steps.add_static(name, time_period=1.0, initial_time_increment=.1,
            min_time_increment=1e-5, max_time_increment=.2, max_increments=37,
            incrementation_type='Automatic', nlgeom=False, perturbation=False,
            solver_type='Default', run_analysis=True, copy_bcs_and_loads=True)
        if name == 'Increase':
            step.loads.replace_concentrated_force(list(step.loads.get_names())[0], f1=.75)
        elif name == 'Release':
            step.loads.remove(list(step.loads.get_names()))
"""Read bounded imported static-step definitions and export through unchanged Prepomac APIs."""
import json
import math
import os
from pathlib import Path
from System.Windows.Forms import Application

output = Path(os.environ['PREPOMAX_PARITY_OUTPUT'])
if output.exists():
    raise RuntimeError('Refusing to overwrite reference output.')
model = next(form for form in Application.OpenForms if form.GetType().FullName == 'PrePoMax.FrmMain').Controller.Model


def entries(value):
    return value.values() if isinstance(value, dict) else value.Values


def number(value):
    value = float(value.Value)
    return None if math.isnan(value) else value


sets = {str(item.Name): item for item in entries(model.Mesh.NodeSets)}
steps = []
for step in model.StepCollection.StepsList:
    if step.GetType().Name != 'StaticStep':
        continue
    steps.append({
        'name': str(step.Name), 'nlgeom': bool(step.Nlgeom), 'perturbation': bool(step.Perturbation), 'maxIncrements': int(step.MaxIncrements),
        'incrementationType': str(step.IncrementationType), 'timePeriod': float(step.TimePeriod), 'initial': float(step.InitialTimeIncrement),
        'minimum': float(step.MinTimeIncrement), 'maximum': float(step.MaxTimeIncrement),
        'boundaries': [{'name': str(bc.Name), 'kind': str(bc.GetType().Name), 'nodes': sorted(int(value) for value in sets[str(bc.RegionName)].Labels),
                        'values': [number(bc.U1), number(bc.U2), number(bc.U3), number(bc.UR1), number(bc.UR2), number(bc.UR3)]}
                       for bc in entries(step.BoundaryConditions)],
        'loads': [{'name': str(load.Name), 'kind': str(load.GetType().Name), 'nodes': sorted(int(value) for value in sets[str(load.RegionName)].Labels),
                   'values': [number(load.F1), number(load.F2), number(load.F3)]} for load in entries(step.Loads)]
    })
output.write_text(json.dumps({'steps': steps}, indent=2, allow_nan=False) + '\n')
pmx.export_to_calculix(str(output) + '.inp')
print('TEST PASSED: bounded INP static import reference')
