"""Independent public command lifecycle; snapshots include all support component modes."""
import json
import math
import os
from pathlib import Path
from System.Windows.Forms import Application

output = Path(os.environ['PREPOMAX_PARITY_OUTPUT'])
model = next(form for form in Application.OpenForms if form.GetType().FullName == 'PrePoMax.FrmMain').Controller.Model
step = pmx.model.steps['Pull']
left = pmx.create.region('NodeSetName', 'LEFT')
right = pmx.create.region('NodeSetName', 'RIGHT')

def entries(value):
    return value.values() if isinstance(value, dict) else value.Values

def dof(value):
    value = float(value.Value)
    return {'Mode': 'Free', 'Value': None} if math.isnan(value) else {'Mode': 'Fixed', 'Value': None} if math.isinf(value) else {'Mode': 'Prescribed', 'Value': value}

def snapshot(name):
    path = output / (name + '.json')
    if path.exists(): raise RuntimeError('Refusing to overwrite reference.')
    supports = []
    for source_step in model.StepCollection.StepsList:
        for bc in entries(source_step.BoundaryConditions):
            kind = str(bc.GetType().Name)
            if kind not in ('FixedBC', 'DisplacementRotation'): continue
            supports.append({'Step': str(source_step.Name), 'Name': str(bc.Name), 'Kind': 'Fixed' if kind == 'FixedBC' else kind,
                'Region': str(bc.RegionName), 'Amplitude': str(bc.AmplitudeName), 'CoordinateSystem': str(bc.CoordinateSystemName),
                'Active': bool(bc.Active), 'Dofs': [] if kind == 'FixedBC' else [dof(bc.U1), dof(bc.U2), dof(bc.U3), dof(bc.UR1), dof(bc.UR2), dof(bc.UR3)], 'EditingError': None})
    path.write_text(json.dumps({'supports': supports}, indent=2, allow_nan=False)+'\n')
    pmx.export_to_calculix(str(path)+'.inp')

snapshot('initial')
step.bcs.replace_displacement_rotation('Displacement_rotation-1', name='Clamp', region=right, u1=.0002)
snapshot('edited')
step.bcs.add_displacement_rotation('Probe', left, u1=0, u3=.002, ur1=.125)
snapshot('added')
step.bcs.rename('Probe', 'Probe-renamed')
snapshot('renamed')
step.bcs.remove(['Probe-renamed'])
snapshot('removed')
step.bcs.add_displacement_rotation('Hold', right, fixed_dofs=['U2'])
snapshot('held')
step.bcs.remove(['Hold'])
step.bcs.add_fixed('Lock', left)
snapshot('fixed')
step.bcs.replace_fixed('Lock', name='Moved-lock', region=right)
snapshot('moved-fixed')
step.bcs.remove(['Moved-lock'])
step.bcs.replace_displacement_rotation('Clamp', region=left, u1=.0002)
snapshot('final')
print('TEST PASSED: support editing reference')
