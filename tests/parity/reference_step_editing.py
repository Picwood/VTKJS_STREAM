"""Desktop public-command oracle for bounded static step settings and lifecycle."""
import json
import math
import os
from pathlib import Path
from System.Windows.Forms import Application
from System import Convert
output = Path(os.environ['PREPOMAX_PARITY_OUTPUT'])
model = next(form for form in Application.OpenForms if form.GetType().FullName == 'PrePoMax.FrmMain').Controller.Model

def entries(value): return value.values() if isinstance(value,dict) else value.Values

def number(value):
    value = float(value.Value)
    return None if math.isnan(value) else value

def snapshot(name):
    steps = []
    for step in model.StepCollection.StepsList:
        steps.append(dict(name=str(step.Name), active=bool(step.Active), nlgeom=bool(step.Nlgeom), mode=str(step.IncrementationType),
            period=float(step.TimePeriod), initial=float(step.InitialTimeIncrement), minimum=float(step.MinTimeIncrement), maximum=float(step.MaxTimeIncrement),
            maxIncrements=int(step.MaxIncrements), direct=bool(step.Direct), solver=str(step.SolverType), frequency=int(step.OutputFrequency), runAnalysis=bool(step.RunAnalysis),
            boundaries=[dict(name=str(bc.Name),kind=str(bc.GetType().Name),region=str(bc.RegionName),amplitude=str(bc.AmplitudeName),active=bool(bc.Active),
                values=[number(bc.U1),number(bc.U2),number(bc.U3),number(bc.UR1),number(bc.UR2),number(bc.UR3)]) for bc in entries(step.BoundaryConditions)],
            loads=[dict(name=str(load.Name),kind=str(load.GetType().Name),region=str(load.RegionName),amplitude=str(load.AmplitudeName),active=bool(load.Active),
                values=[number(load.F1),number(load.F2),number(load.F3)]) for load in entries(step.Loads)],
            outputs=[dict(name=str(item.Name),kind=str(item.GetType().Name),active=bool(item.Active),variables=int(Convert.ToInt32(item.Variables))) for item in entries(step.FieldOutputs)],
            history=[dict(name=str(item.Name),kind=str(item.GetType().Name)) for item in entries(step.HistoryOutputs)]))
    path=output/(name+'.json')
    if path.exists(): raise RuntimeError('Refusing to overwrite reference.')
    path.write_text(json.dumps(dict(steps=steps),indent=2,allow_nan=False)+'\n')
    pmx.export_to_calculix(str(path)+'.inp')

# The web INP import deliberately generates U/S requests. Set this same starting
# fixture through public commands instead of comparing different importer defaults.
step=pmx.model.steps['Pull']
snapshot('raw-import')
step.history_outputs.remove(list(step.history_outputs.get_names()))
step.field_outputs.remove(list(step.field_outputs.get_names()))
step.field_outputs.add_nodal('displacement',['U'])
step.field_outputs.add_element('stress',['S'])
snapshot('initial')
pmx.model.steps.replace_static('Pull',name='Base',incrementation_type='Automatic',time_period=2,initial_time_increment=.25,min_time_increment=1e-5,max_time_increment=.5,max_increments=80,solver_type='Spooles',output_frequency=1,nlgeom=False)
snapshot('edited')
pmx.model.steps.add_static('Next',incrementation_type='Automatic',time_period=1,initial_time_increment=.5,min_time_increment=1e-5,max_time_increment=.5,max_increments=60,solver_type='Spooles',output_frequency=1,nlgeom=False,copy_bcs_and_loads=True,run_analysis=True,perturbation=False)
snapshot('added')
pmx.model.steps['Next'].loads.replace_concentrated_force('Concentrated_force-1',f1=.5)
snapshot('independent')
pmx.model.steps.duplicate(['Base'])
name=next(str(step.Name) for step in model.StepCollection.StepsList if str(step.Name) not in ('Base','Next'))
pmx.model.steps.rename(name,'Base-copy')
snapshot('duplicated')
pmx.model.steps.deactivate(['Base-copy']);snapshot('inactive')
pmx.model.steps.activate(['Base-copy']);snapshot('reactivated')
# Explicit replacement of target conditions with public commands. Target
# settings/output requests are intentionally left in place.
target=pmx.model.steps['Base-copy']
target.bcs.remove(list(target.bcs.get_names()));target.loads.remove(list(target.loads.get_names()))
source=next(step for step in model.StepCollection.StepsList if str(step.Name)=='Next')
for bc in entries(source.BoundaryConditions):
    args={name:number(value) for name,value in [('u1',bc.U1),('u2',bc.U2),('u3',bc.U3),('ur1',bc.UR1),('ur2',bc.UR2),('ur3',bc.UR3)]}
    target.bcs.add_displacement_rotation(str(bc.Name),pmx.create.region('NodeSetName',str(bc.RegionName)),amplitude_name=str(bc.AmplitudeName),**args)
for load in entries(source.Loads):
    target.loads.add_concentrated_force(str(load.Name),pmx.create.region('NodeSetName',str(load.RegionName)),f1=number(load.F1),f2=number(load.F2),f3=number(load.F3),amplitude_name=str(load.AmplitudeName))
snapshot('copied')
pmx.model.steps.add_static('Empty',incrementation_type='Automatic',time_period=1,initial_time_increment=.5,min_time_increment=1e-5,max_time_increment=.5,max_increments=60,solver_type='Spooles',output_frequency=1,nlgeom=False,copy_bcs_and_loads=False,run_analysis=True,perturbation=False)
snapshot('empty')
pmx.model.steps.remove(['Empty']);snapshot('removed')
pmx.model.steps.replace_static('Base-copy',incrementation_type='Direct',time_period=1,initial_time_increment=.25)
snapshot('direct')
print('TEST PASSED: static step lifecycle reference')
