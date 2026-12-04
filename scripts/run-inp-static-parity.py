#!/usr/bin/env python3
"""Bounded INP static-step/support/force import and export comparison against frozen Prepomac."""
import argparse
import copy
import importlib.util
import json
import math
import os
from pathlib import Path
import shutil
import socket
import subprocess
import time
import urllib.error

TRIAL = Path(__file__).resolve().parents[1]
REPO = TRIAL.parents[2]
spec = importlib.util.spec_from_file_location('inp_static_parity_tools', TRIAL / 'scripts/run-web-parity.py')
RUN = importlib.util.module_from_spec(spec)
spec.loader.exec_module(RUN)


def definition_blocks(text):
    """Compare all tokens in the bounded STEP/STATIC/BOUNDARY/CLOAD export, excluding comments."""
    blocks, current = [], None
    for line in text.splitlines():
        line = line.strip()
        if not line or line.startswith('**'):
            continue
        if line.startswith('*'):
            fields = [value.strip() for value in line.split(',') if value.strip()]
            keyword = fields[0].upper()
            current = None
            if keyword in ('*STEP', '*STATIC', '*BOUNDARY', '*CLOAD', '*END STEP'):
                options = {}
                for value in fields[1:]:
                    pair = value.split('=', 1)
                    options[pair[0].strip().upper()] = pair[1].strip() if len(pair) == 2 else ''
                current = dict(keyword=keyword, options=options, rows=[])
                blocks.append(current)
        elif current is not None:
            values = []
            for value in line.rstrip(',').split(','):
                try:
                    number = float(value.strip())
                    if not math.isfinite(number): raise RuntimeError('Nonfinite exported value.')
                    values.append(number)
                except ValueError:
                    values.append(value.strip())
            current['rows'].append(values)
    return blocks


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--baseline', type=Path, required=True)
    parser.add_argument('--output', type=Path, required=True)
    args = parser.parse_args()
    output = args.output.resolve()
    output.mkdir(parents=True, exist_ok=False)
    capture = json.loads(args.baseline.read_text())

    def verify():
        for item in capture['sources'] + capture['referenceBinaries']:
            if RUN.digest(REPO / item['path']) != item['sha256']:
                raise RuntimeError('Reference source/runtime drift: ' + item['path'])
    verify()
    dotnet = shutil.which('dotnet')
    for project in ['tests/Parity.Probe/Parity.Probe.csproj', 'Mustelem.Web/Mustelem.Web.csproj']:
        RUN.execute([dotnet, 'build', project, '-c', 'Release', '--nologo', '-v:q'], TRIAL / 'portable', output / (Path(project).stem + '-build.log'))
    probe = TRIAL / 'portable/tests/Parity.Probe/bin/Release/net10.0/Parity.Probe.dll'
    fixtures = [TRIAL / ('tests/parity/fixtures/static-step-' + name + '.inp') for name in ['calculix', 'abaqus']]
    adapter = TRIAL / 'tests/parity/reference_inp_static.py'
    files = [Path(__file__), adapter, TRIAL / 'portable/tests/Parity.Probe/Program.cs', TRIAL / 'scripts/run-web-parity.py', TRIAL / 'tests/parity/compare.py', *fixtures]
    for folder in ['Mustelem.Application', 'Mustelem.Persistence', 'Mustelem.Web']:
        files.extend((TRIAL / 'portable' / folder).glob('*.cs'))
    RUN.write(output / 'inputs.json', {'captureSha256': RUN.digest(args.baseline), 'implementationSha256': {str(path.relative_to(REPO)): RUN.digest(path) for path in sorted(set(files))}})
    with socket.socket() as probe_port:
        probe_port.bind(('127.0.0.1', 0))
        port = probe_port.getsockname()[1]
    comparisons, negative = [], []
    solver_checked = False
    with (output / 'web-host.log').open('wb') as log:
        process = subprocess.Popen(['bash', 'scripts/start-web-workspace.sh'], cwd=TRIAL, env=dict(os.environ, MUSTELEM_WEB_PORT=str(port)), stdout=log, stderr=subprocess.STDOUT)
        try:
            web = RUN.Web(f'http://localhost:{port}')
            deadline = time.monotonic() + 30
            while True:
                try:
                    web.call('/workspace.html')
                    break
                except (urllib.error.URLError, ConnectionError):
                    if process.poll() is not None or time.monotonic() > deadline:
                        raise RuntimeError('Web host did not start.')
                    time.sleep(.1)
            web.call('/api/workspace', b'', expected=204)
            for fixture in fixtures:
                case = output / fixture.stem
                case.mkdir()
                command = [str(REPO / 'macOS/PrePoMax/bin/Release/net10.0/PrePoMax.com'), '--noSettingsSave', '-f', str(fixture), '-u', 'M_KG_S_C',
                           '--script', str(adapter), '-g', 'No', '-x', 'Yes', '-w', str(case), '--report', str(case / 'reference-run.json'), '--timeout', '90']
                if shutil.which('xvfb-run'):
                    command = ['xvfb-run', '-a', *command]
                RUN.write(case / 'invocation.json', command)
                RUN.execute(command, REPO, case / 'reference-process.log', dict(os.environ, MUSTELEM_PARITY_OUTPUT=str(case / 'reference.json'), MUSTELEM_GPU='system'), timeout=110)
                report = json.loads((case / 'reference-run.json').read_text())
                if report['exitCode'] != 0 or report['exitStatus'] != 'Ok' or report['invocation']['settingsSaved']:
                    raise RuntimeError('Reference run/settings-preservation contract failed.')
                if 'TEST PASSED: bounded INP static import reference' not in (case / 'reference-process.log').read_text():
                    raise RuntimeError('Reference adapter did not finish.')
                reply = json.loads(web.call('/api/workspace/import', fixture.read_bytes(), headers={'X-File-Extension': '.inp', 'X-Youngs-Modulus': '999', 'X-Poissons-Ratio': '.1'}))
                RUN.write(case / 'import-report.json', reply)
                if any(not any(keyword in item for keyword in ('*NODE FILE', '*EL FILE', '*NODE PRINT')) for item in reply['importWarnings']):
                    raise RuntimeError('Supported static definitions were skipped: ' + str(reply['importWarnings']))
                web.describe()
                preserved = web.call('/api/workspace/download/project')
                previous_revision = web.revision
                invalid = fixture.read_text().replace('.1,1,1e-5,.2', 'NaN,1').replace('.2,2,.0001,.5', 'NaN,2')
                if invalid == fixture.read_text(): raise RuntimeError('Invalid-input control did not modify the fixture.')
                web.call('/api/workspace/import', invalid.encode(), headers={'X-File-Extension': '.inp', 'X-Youngs-Modulus': '999', 'X-Poissons-Ratio': '.1'}, expected=400)
                if web.describe()['revision'] != previous_revision or web.call('/api/workspace/download/project') != preserved:
                    raise RuntimeError('Rejected static import changed the workspace.')
                RUN.write(case / 'invalid-import-control.json', {'rejected': True, 'revisionUnchanged': True, 'projectBytesUnchanged': True})
                project = case / 'web.pma'
                project.write_bytes(web.call('/api/workspace/download/project'))
                RUN.execute([dotnet, str(probe), 'read-inp-static', str(project), str(case / 'web.json')], TRIAL, case / 'read.log')
                reference = json.loads((case / 'reference.json').read_text())
                candidate = json.loads((case / 'web.json').read_text())
                exported_reference = definition_blocks((case / 'reference.json.inp').read_text())
                exported_web = definition_blocks((case / 'web.json.inp').read_text())
                differences = RUN.COMPARE.differences({'model': reference, 'export': exported_reference}, {'model': candidate, 'export': exported_web})
                # Download and reopen through the real upload boundary, retaining the imported identities/definitions.
                identities = {key: web.describe()[key] for key in ['materialIdentities', 'sectionIdentities', 'nodeSetIdentities']}
                web.call('/api/workspace/import', project.read_bytes(), headers={'X-File-Extension': '.pma'})
                reopened = web.describe()
                if any(reopened[key] != value for key, value in identities.items()):
                    raise RuntimeError('PMA reopen changed imported identities.')
                if fixture.name == 'static-step-calculix.inp':
                    solver = shutil.which('ccx')
                    if not solver: raise RuntimeError('CalculiX is required for the analytic external-solver check.')
                    fingerprints = []
                    for name in ['reference', 'web']:
                        folder = case / ('solver-' + name)
                        folder.mkdir()
                        input_path = folder / 'analysis.inp'
                        input_path.write_bytes((case / (name + '.json.inp')).read_bytes())
                        RUN.execute([solver, '-i', 'analysis'], folder, folder / 'process.log', dict(os.environ, OMP_NUM_THREADS='1', CCX_NPROC_RESULTS='1'), timeout=60)
                        frd = folder / 'analysis.frd'
                        if not frd.is_file(): raise RuntimeError('Solver produced no FRD.')
                        web.call('/api/workspace/results', frd.read_bytes())
                        web.describe()
                        attached = folder / 'attached.pma'
                        attached.write_bytes(web.call('/api/workspace/download/project'))
                        target = folder / 'displacement.json'
                        RUN.execute([dotnet, str(probe), 'read-inp-displacement', str(attached), str(target)], TRIAL, folder / 'read.log')
                        fingerprints.append(json.loads(target.read_text()))
                    result_differences = RUN.COMPARE.differences(fingerprints[0], fingerprints[1])
                    if result_differences or abs(fingerprints[1]['Maximum'] - .001) > 1e-7:
                        raise RuntimeError('External solver comparison/analytic displacement failed: ' + str(result_differences))
                    RUN.write(case / 'solver-comparison.json', {'passed': True, 'expectedMaximum': .001, 'absoluteTolerance': 1e-7, 'reference': fingerprints[0], 'web': fingerprints[1]})
                    solver_checked = True
                RUN.write(case / 'export-reference.json', exported_reference)
                RUN.write(case / 'export-web.json', exported_web)
                RUN.write(case / 'comparison.json', {'passed': not differences, 'differences': differences})
                comparisons.append({'fixture': fixture.name, 'passed': not differences, 'differences': differences})
                expected = {'model': reference, 'export': exported_reference}
                for name, mutate in [
                    ('wrong-step-time', lambda item: item['model']['steps'][0].update(timePeriod=99)),
                    ('wrong-free-dof', lambda item: item['model']['steps'][0]['boundaries'][0]['values'].__setitem__(5, 0)),
                    ('wrong-force', lambda item: item['model']['steps'][0]['loads'][0]['values'].__setitem__(0, 1)),
                    ('wrong-exported-force', lambda item: next(block for block in item['export'] if block['keyword'] == '*CLOAD' and block['rows'])['rows'][0].__setitem__(2, 99)),
                ]:
                    altered = copy.deepcopy(expected)
                    mutate(altered)
                    found = RUN.COMPARE.differences(expected, altered)
                    negative.append({'fixture': fixture.name, 'case': name, 'detected': bool(found), 'differences': found})
        finally:
            process.terminate()
            try:
                process.wait(timeout=20)
            except subprocess.TimeoutExpired:
                process.kill()
                process.wait()
    verify()
    passed = all(item['passed'] for item in comparisons) and all(item['detected'] for item in negative) and solver_checked
    RUN.write(output / 'negative-controls.json', negative)
    summary = {'qualificationPassed': passed, 'fixtures': comparisons, 'negativeControlsDetected': sum(item['detected'] for item in negative),
               'referenceSourceAndRuntimeDrift': [], 'externalSolverCompared': solver_checked, 'claim': 'Bounded first static step, in-step displacement supports and translational CLOAD definitions plus their exported blocks; linear cube externally solved through both exports. Full history/inheritance, amplitudes and other procedures remain open.'}
    RUN.write(output / 'summary.json', summary)
    print(json.dumps(summary, indent=2))
    return 0 if passed else 1


if __name__ == '__main__':
    raise SystemExit(main())
