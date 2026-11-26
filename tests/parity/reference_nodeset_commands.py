"""Bounded node-set membership, rename and dependent BC/load readback using unchanged Prepomac APIs."""
import json
import os
from pathlib import Path
from System.Windows.Forms import Application

destination = Path(os.environ['PREPOMAX_PARITY_OUTPUT'])
if destination.exists():
    raise RuntimeError('Refusing to overwrite reference output.')
controller = next(form for form in Application.OpenForms if form.GetType().FullName == 'PrePoMax.FrmMain').Controller
sets = pmx.model.node_sets
step = pmx.model.steps.add_static('load-1')


def selection(ids):
    return pmx.create.selection_by_ids('femodel', 'nodes', 'nodes', ids)


def entries(collection):
    return collection.values() if isinstance(collection, dict) else collection.Values


def snapshot():
    mesh = controller.Model.Mesh
    stored = next(item for item in controller.Model.StepCollection.StepsList if item.Name == 'load-1')
    def nodes(name):
        return sorted(int(value) for value in sets[str(name)].get_node_ids()) if sets.contains(str(name)) else None
    return {
        'nodeSets': [{'name': str(item.Name), 'nodes': sorted(int(value) for value in item.Labels)}
                     for item in entries(mesh.NodeSets) if str(item.Name).startswith('NS_')],
        'supports': [{'name': str(item.Name), 'region': str(item.RegionName), 'nodes': nodes(item.RegionName)}
                     for item in entries(stored.BoundaryConditions) if item.Name == 'Hold'],
        'forces': [{'name': str(item.Name), 'region': str(item.RegionName), 'nodes': nodes(item.RegionName),
                    'values': [float(item.F1.Value), float(item.F2.Value), float(item.F3.Value)]}
                   for item in entries(stored.Loads) if item.Name == 'Pull'],
    }


sets.add('NS_CASE', selection([1, 3]))
stages = [snapshot()]
refused = []
for name in ['left', ' NS_BAD ', 'Bad Name', 'Bad#', '123']:
    before = snapshot()
    try:
        sets.add(name, selection([1]))
    except Exception as error:
        if type(error).__name__ != 'PythonAPIException':
            raise
        refused.append(name)
    else:
        raise RuntimeError('Reference accepted an invalid/colliding name: ' + name)
    if snapshot() != before:
        raise RuntimeError('Rejected creation changed reference state.')
before = snapshot()
try:
    sets.replace('NS_CASE', selection=selection([999999]))
except Exception as error:
    if type(error).__name__ != 'PythonAPIException':
        raise
else:
    raise RuntimeError('Reference accepted an unknown source node.')
if snapshot() != before:
    raise RuntimeError('Rejected membership changed reference state.')
sets.replace('NS_CASE', selection=selection([2, 4]))
stages.append(snapshot())
region = pmx.create.region('NodeSetName', 'NS_CASE')
step.bcs.add_fixed('Hold', region)
step.loads.add_concentrated_force('Pull', region, f1=1, f2=0, f3=0)
stages.append(snapshot())
sets.rename('NS_CASE', 'NS_RENAMED')
stages.append(snapshot())
sets.replace('NS_RENAMED', selection=selection([1, 8]))
stages.append(snapshot())
sets.add('NS_SPARE', selection([5, 6]))
stages.append(snapshot())
sets.remove(['NS_SPARE'])
stages.append(snapshot())
sets.add('NS_SPARE', selection([7, 8]))
stages.append(snapshot())
destination.write_text(json.dumps({'stages': stages, 'unknownNodeRefused': True, 'refusedNames': refused}, indent=2, allow_nan=False) + '\n')
print('TEST PASSED: bounded node-set commands reference')
