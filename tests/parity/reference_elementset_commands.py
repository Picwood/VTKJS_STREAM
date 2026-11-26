"""Observe explicit/part-backed element sets and section references through unchanged Prepomac APIs."""
import json
import os
from pathlib import Path
from System.Windows.Forms import Application

destination = Path(os.environ['PREPOMAX_PARITY_OUTPUT'])
if destination.exists():
    raise RuntimeError('Refusing to overwrite reference output.')
controller = next(form for form in Application.OpenForms if form.GetType().FullName == 'PrePoMax.FrmMain').Controller
sets = pmx.model.element_sets


def entries(collection):
    return collection.values() if isinstance(collection, dict) else collection.Values


def selection(ids):
    return pmx.create.selection_by_ids('femodel', 'elements', 'elements', ids)


def snapshot():
    mesh = controller.Model.Mesh
    all_sets = {str(item.Name): item for item in entries(mesh.ElementSets)}
    parts = {int(part.PartId): part for part in entries(mesh.Parts)}
    def elements(name):
        item = all_sets.get(str(name))
        if item is None:
            return None
        if not item.CreatedFromParts:
            return sorted(int(value) for value in item.Labels)
        return sorted({int(value) for part in item.Labels for value in parts[int(part)].Labels})
    return {
        'elementSets': [{'name': str(item.Name), 'createdFromParts': bool(item.CreatedFromParts), 'elements': elements(item.Name)}
                        for item in entries(mesh.ElementSets) if str(item.Name).startswith('ES_')],
        'sections': [{'name': str(section.Name), 'region': str(section.RegionName), 'elements': elements(section.RegionName), 'material': str(section.MaterialName)}
                     for section in entries(controller.Model.Sections) if section.Name == 'COMPARE'],
    }


part_ids = [int(part.PartId) for part in entries(controller.Model.Mesh.Parts)]
sets.add('ES_PARTS', pmx.create.selection_by_ids('femodel', 'elements', 'parts', part_ids))
sets.add('ES_CASE', selection([1, 2]))
stages = [snapshot()]
refused = []
for name in ['left', ' ES_BAD ', 'Bad Name', 'Bad#', '123']:
    before = snapshot()
    try:
        sets.add(name, selection([1]))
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
    sets.replace('ES_CASE', selection=selection([999999]))
except Exception as error:
    if type(error).__name__ != 'PythonAPIException':
        raise
else:
    raise RuntimeError('Reference accepted an unknown element.')
if before != snapshot():
    raise RuntimeError('Refused membership changed state.')
sets.replace('ES_CASE', selection=selection([2]))
stages.append(snapshot())
pmx.model.materials.add('ELASTIC', pmx.create.elastic(1000, 0))
pmx.model.sections.add_solid('COMPARE', 'ELASTIC', pmx.create.region('ElementSetName', 'ES_CASE'))
stages.append(snapshot())
sets.rename('ES_CASE', 'ES_RENAMED')
stages.append(snapshot())
sets.replace('ES_RENAMED', selection=selection([1]))
stages.append(snapshot())
sets.add('ES_SPARE', selection([2]))
stages.append(snapshot())
sets.remove(['ES_SPARE'])
stages.append(snapshot())
sets.add('ES_SPARE', selection([1, 2]))
stages.append(snapshot())
sets.rename('ES_PARTS', 'ES_PARTS_RENAMED')
stages.append(snapshot())
destination.write_text(json.dumps({'stages': stages, 'unknownElementRefused': True, 'refusedNames': refused}, indent=2, allow_nan=False) + '\n')
print('TEST PASSED: bounded element-set commands reference')
