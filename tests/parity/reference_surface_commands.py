"""Bounded surface operations through unchanged public Prepomac APIs."""
import json
import os
from pathlib import Path
from System.Windows.Forms import Application

destination = Path(os.environ['PREPOMAX_PARITY_OUTPUT'])
if destination.exists():
    raise RuntimeError('Refusing to overwrite reference output.')
controller = next(form for form in Application.OpenForms if form.GetType().FullName == 'PrePoMax.FrmMain').Controller
surfaces = pmx.model.surfaces
step = pmx.model.steps.add_static('load-1')


def entries(collection):
    return collection.values() if isinstance(collection, dict) else collection.Values


def selection(ids):
    return pmx.create.selection_by_ids('femodel', 'surfaces', 'element_faces', ids)


def snapshot():
    def faces(name):
        return sorted(int(value) for value in surfaces[str(name)].get_face_ids()) if surfaces.contains(str(name)) else None
    return {
        'surfaces': [{'name': str(item.Name), 'type': str(item.Type), 'faces': faces(item.Name), 'area': float(item.Area)}
                     for item in entries(controller.Model.Mesh.Surfaces) if str(item.Name).startswith('SU_')],
        'forces': [{'name': str(item.Name), 'region': str(item.RegionName), 'faces': faces(item.RegionName),
                    'values': [float(item.F1.Value), float(item.F2.Value), float(item.F3.Value)]}
                   for stored in controller.Model.StepCollection.StepsList for item in entries(stored.Loads) if item.Name == 'Pull'],
    }


surfaces.add('SU_CASE', selection([10, 11]))
stages = [snapshot()]
refused = []
for name in ['left', ' SU_BAD ', 'Bad Name', 'Bad#', '123']:
    before = snapshot()
    try:
        surfaces.add(name, selection([10]))
    except Exception as error:
        if type(error).__name__ != 'PythonAPIException':
            raise
        refused.append(name)
    else:
        raise RuntimeError('Reference accepted an invalid/colliding name: ' + name)
    if before != snapshot():
        raise RuntimeError('Refused creation changed state.')
before = snapshot()
try:
    surfaces.replace('SU_CASE', selection=selection([9999990]))
except Exception as error:
    if type(error).__name__ != 'PythonAPIException':
        raise
else:
    raise RuntimeError('Reference accepted an unknown face.')
if before != snapshot():
    raise RuntimeError('Refused membership changed state.')
surfaces.replace('SU_CASE', selection=selection([12]))
stages.append(snapshot())
step.loads.add_surface_traction('Pull', pmx.create.region('SurfaceName', 'SU_CASE'), f1=1, f2=0, f3=0)
stages.append(snapshot())
surfaces.rename('SU_CASE', 'SU_RENAMED')
stages.append(snapshot())
surfaces.replace('SU_RENAMED', selection=selection([13]))
stages.append(snapshot())
surfaces.add('SU_SPARE', selection([14]))
stages.append(snapshot())
surfaces.remove(['SU_SPARE'])
stages.append(snapshot())
surfaces.add('SU_SPARE', selection([10, 15]))
stages.append(snapshot())
destination.write_text(json.dumps({'stages': stages, 'unknownFaceRefused': True, 'refusedNames': refused}, indent=2, allow_nan=False) + '\n')
print('TEST PASSED: bounded surface commands reference')
