#!/usr/bin/env python3
"""Bounded INP material/solid-section import and export comparison against frozen Prepomac."""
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
spec = importlib.util.spec_from_file_location('inp_parity_tools', TRIAL / 'scripts/run-web-parity.py')
RUN = importlib.util.module_from_spec(spec)
spec.loader.exec_module(RUN)


def definition_blocks(text):
    """Compare all tokens in the bounded material/property/solid-section export, excluding comments."""
    blocks, current = [], None
    for line in text.splitlines():
        line = line.strip()
        if not line or line.startswith('**'):
            continue
        if line.startswith('*'):
            fields = [value.strip() for value in line.split(',') if value.strip()]
            keyword = fields[0].upper()
            current = None
            if keyword in ('*MATERIAL', '*DENSITY', '*ELASTIC', '*SOLID SECTION'):
                options = {}
                for value in fields[1:]:
                    pair = value.split('=', 1)
                    options[pair[0].strip().upper()] = pair[1].strip() if len(pair) == 2 else ''
                current = dict(keyword=keyword, options=options, rows=[])
                blocks.append(current)
        elif current is not None:
            values = [float(value.strip()) for value in line.rstrip(',').split(',')]
            if not all(math.isfinite(value) for value in values):
                raise RuntimeError('Nonfinite exported value.')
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
    for project in ['tests/Parity.Probe/Parity.Probe.csproj', 'PrePoMax.Web/PrePoMax.Web.csproj']:
        RUN.execute([dotnet, 'build', project, '-c', 'Release', '--nologo', '-v:q'], TRIAL / 'portable', output / (Path(project).stem + '-build.log'))
    probe = TRIAL / 'portable/tests/Parity.Probe/bin/Release/net10.0/Parity.Probe.dll'
    fixtures = [TRIAL / ('tests/parity/fixtures/material-sections-' + name + '.inp') for name in ['calculix', 'abaqus']]
    adapter = TRIAL / 'tests/parity/reference_inp_analysis.py'
    files = [Path(__file__), adapter, TRIAL / 'portable/tests/Parity.Probe/Program.cs', TRIAL / 'scripts/run-web-parity.py', TRIAL / 'tests/parity/compare.py', *fixtures]
    for folder in ['PrePoMax.Application', 'PrePoMax.Persistence', 'PrePoMax.Web']:
        files.extend((TRIAL / 'portable' / folder).glob('*.cs'))
    RUN.write(output / 'inputs.json', {'captureSha256': RUN.digest(args.baseline), 'implementationSha256': {str(path.relative_to(REPO)): RUN.digest(path) for path in sorted(set(files))}})
    with socket.socket() as probe_port:
        probe_port.bind(('127.0.0.1', 0))
        port = probe_port.getsockname()[1]
    comparisons, negative = [], []
    with (output / 'web-host.log').open('wb') as log:
        process = subprocess.Popen(['bash', 'scripts/start-web-workspace.sh'], cwd=TRIAL, env=dict(os.environ, PREPOMAX_WEB_PORT=str(port)), stdout=log, stderr=subprocess.STDOUT)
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
                RUN.execute(command, REPO, case / 'reference-process.log', dict(os.environ, PREPOMAX_PARITY_OUTPUT=str(case / 'reference.json'), PREPOMAX_GPU='system'), timeout=110)
                report = json.loads((case / 'reference-run.json').read_text())
                if report['exitCode'] != 0 or report['exitStatus'] != 'Ok' or report['invocation']['settingsSaved']:
                    raise RuntimeError('Reference run/settings-preservation contract failed.')
                if 'TEST PASSED: bounded INP material/section import reference' not in (case / 'reference-process.log').read_text():
                    raise RuntimeError('Reference adapter did not finish.')
                reply = json.loads(web.call('/api/workspace/import', fixture.read_bytes(), headers={'X-File-Extension': '.inp', 'X-Youngs-Modulus': '999', 'X-Poissons-Ratio': '.1'}))
                RUN.write(case / 'import-report.json', reply)
                if reply['importWarnings']:
                    raise RuntimeError('Supported fixture definitions were skipped: ' + str(reply['importWarnings']))
                web.describe()
                project = case / 'web.pma'
                project.write_bytes(web.call('/api/workspace/download/project'))
                RUN.execute([dotnet, str(probe), 'read-inp-analysis', str(project), str(case / 'web.json')], TRIAL, case / 'read.log')
                reference = json.loads((case / 'reference.json').read_text())
                candidate = json.loads((case / 'web.json').read_text())
                exported_reference = definition_blocks((case / 'reference.json.inp').read_text())
                exported_web = definition_blocks((case / 'web.json.inp').read_text())
                differences = RUN.COMPARE.differences({'model': reference, 'export': exported_reference}, {'model': candidate, 'export': exported_web})
                # Download and reopen through the real upload boundary, retaining the imported identities/definitions.
                ids = web.describe()['materialIdentities']
                web.call('/api/workspace/import', project.read_bytes(), headers={'X-File-Extension': '.pma'})
                reopened = web.describe()
                if reopened['materialIdentities'] != ids:
                    raise RuntimeError('PMA reopen changed imported identities.')
                RUN.write(case / 'export-reference.json', exported_reference)
                RUN.write(case / 'export-web.json', exported_web)
                RUN.write(case / 'comparison.json', {'passed': not differences, 'differences': differences})
                comparisons.append({'fixture': fixture.name, 'passed': not differences, 'differences': differences})
                expected = {'model': reference, 'export': exported_reference}
                for name, mutate in [
                    ('wrong-density', lambda item: item['model']['materials'][0]['properties'][0]['rows'][0].__setitem__(0, 1)),
                    ('lost-temperature-flag', lambda item: item['model']['materials'][1].update(temperatureDependent=False)),
                    ('wrong-section-material', lambda item: item['model']['sections'][0].update(material='Hot')),
                    ('wrong-exported-modulus', lambda item: next(block for block in item['export'] if block['keyword'] == '*ELASTIC')['rows'][0].__setitem__(0, 999)),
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
    passed = all(item['passed'] for item in comparisons) and all(item['detected'] for item in negative)
    RUN.write(output / 'negative-controls.json', negative)
    summary = {'qualificationPassed': passed, 'fixtures': comparisons, 'negativeControlsDetected': sum(item['detected'] for item in negative),
               'referenceSourceAndRuntimeDrift': [], 'claim': 'Bounded isotropic elastic/density tables, temperature flags, property order, solid-section assignments and their exported definition blocks. Full INP and analysis-step parity remain open.'}
    RUN.write(output / 'summary.json', summary)
    print(json.dumps(summary, indent=2))
    return 0 if passed else 1


if __name__ == '__main__':
    raise SystemExit(main())
