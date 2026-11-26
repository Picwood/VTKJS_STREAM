"""Observe imported material tables, sections and exported definition blocks without editing Prepomac."""
import json
import os
from pathlib import Path
from System.Windows.Forms import Application

destination = Path(os.environ['PREPOMAX_PARITY_OUTPUT'])
if destination.exists():
    raise RuntimeError('Refusing to overwrite reference output.')
model = next(form for form in Application.OpenForms if form.GetType().FullName == 'PrePoMax.FrmMain').Controller.Model


def entries(collection):
    return collection.values() if isinstance(collection, dict) else collection.Values


def prop(value):
    kind = value.GetType().Name
    if kind == 'Elastic':
        rows = value.YoungsPoissonsTemp
    elif kind == 'Density':
        rows = value.DensityTemp
    else:
        raise RuntimeError('Unexpected fixture property: ' + str(kind))
    return {'kind': str(kind), 'rows': [[float(cell.Value) for cell in row] for row in rows]}


sets = {str(item.Name): item for item in entries(model.Mesh.ElementSets)}
snapshot = {
    'nodes': [{'id': int(node.Id), 'xyz': [float(node.X), float(node.Y), float(node.Z)]} for node in sorted(entries(model.Mesh.Nodes), key=lambda item: item.Id)],
    'elements': [{'id': int(element.Id), 'kind': str(element.GetType().Name), 'nodes': [int(value) for value in element.NodeIds]}
                 for element in sorted(entries(model.Mesh.Elements), key=lambda item: item.Id)],
    'materials': [{'name': str(material.Name), 'temperatureDependent': bool(material.TemperatureDependent), 'properties': [prop(value) for value in material.Properties]}
                  for material in entries(model.Materials)],
    'sections': [{'name': str(section.Name), 'material': str(section.MaterialName), 'region': str(section.RegionName),
                  'regionType': str(section.RegionType), 'thickness': float(section.Thickness.Value),
                  'elements': sorted(int(value) for value in sets[str(section.RegionName)].Labels)}
                 for section in entries(model.Sections)],
}
destination.write_text(json.dumps(snapshot, indent=2, allow_nan=False) + '\n')
pmx.export_to_calculix(str(destination) + '.inp')
print('TEST PASSED: bounded INP material/section import reference')
