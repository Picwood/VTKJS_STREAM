"""Bounded solid-section creation, rename, activation, removal and recreation through real Prepomac APIs."""
import json
import os
from pathlib import Path
from System.Windows.Forms import Application

destination = Path(os.environ['PREPOMAX_PARITY_OUTPUT'])
if destination.exists():
    raise RuntimeError('Refusing to overwrite reference output.')
controller = next(form for form in Application.OpenForms if form.GetType().FullName == 'PrePoMax.FrmMain').Controller
materials = pmx.model.materials
sections = pmx.model.sections
materials.add('ELASTIC', pmx.create.elastic(1000, 0))
materials.add('OTHER', pmx.create.elastic(700, .2))


def part_selection():
    return pmx.create.selection_by_ids('femodel', 'parts', 'parts', [pmx.model.parts.first().id])


sections.add_solid('solid-1', 'ELASTIC', part_selection())


def entries(collection):
    return collection.values() if isinstance(collection, dict) else collection.Values


def elements(section):
    # Compare the elements a section covers, not how each application names its region.
    mesh = controller.Model.Mesh
    kind = str(section.RegionType)
    if kind == 'PartName':
        return sorted(int(value) for value in mesh.Parts[section.RegionName].Labels)
    if kind == 'ElementSetName':
        region = mesh.ElementSets[section.RegionName]
        if region.CreatedFromParts:
            parts = {int(part.PartId): part for part in entries(mesh.Parts)}
            return sorted({int(value) for part_id in region.Labels for value in parts[int(part_id)].Labels})
        return sorted(int(value) for value in region.Labels)
    raise RuntimeError('Unexpected reference section region type: ' + kind)


def snapshot():
    return {'sections': [{'name': str(section.Name), 'material': str(section.MaterialName), 'active': bool(section.Active),
                          'kind': section.GetType().Name, 'elements': elements(section)}
                         for section in entries(controller.Model.Sections)],
            'materials': [str(material.Name) for material in entries(controller.Model.Materials)]}


def refused(action, label):
    before = snapshot()
    try:
        action()
    except Exception as error:
        if type(error).__name__ != 'PythonAPIException':
            raise
    else:
        return False
    if snapshot() != before:
        raise RuntimeError('Refused operation changed reference state: ' + label)
    return True


stages = [snapshot()]
sections.add_solid('override', 'OTHER', part_selection())
stages.append(snapshot())
# Recorded, not asserted: the comparison decides whether the web refuses the same names.
create_names = {name: refused(lambda name=name: sections.add_solid(name, 'OTHER', part_selection()), 'create ' + name)
                for name in ['Bad Name', 'Bad#', '123', ' padded ', 'OVERRIDE', 'solid-1']}
missing_material = refused(lambda: sections.add_solid('unassigned', 'MISSING', part_selection()), 'missing material')
sections.rename('override', 'renamed')
stages.append(snapshot())
rename_names = {name: refused(lambda name=name: sections.rename('renamed', name), 'rename ' + name)
                for name in ['Bad Name', 'Bad#', '123', ' padded ', 'SOLID-1', 'solid-1']}
sections.rename('renamed', 'RENAMED')
stages.append(snapshot())
# Prepomac refuses section activation changes; record that instead of assuming it.
deactivation_refused = refused(lambda: sections.deactivate(['RENAMED']), 'deactivate')
sections.remove(['RENAMED'])
stages.append(snapshot())
sections.add_solid('override', 'ELASTIC', part_selection())
stages.append(snapshot())
destination.write_text(json.dumps({'stages': stages, 'refusedCreateNames': create_names, 'refusedRenameNames': rename_names,
                                   'missingMaterialRefused': missing_material,
                                   'deactivationRefused': deactivation_refused}, indent=2, allow_nan=False) + '\n')
print('TEST PASSED: bounded section lifecycle reference')
