#!/usr/bin/env python3
"""Bounded tabular INP amplitude qualification against desktop editing and all solver frames."""
import argparse
import copy
import importlib.util
import json
import os
from pathlib import Path
import shutil
import socket
import subprocess
import time
import urllib.error

TRIAL = Path(__file__).resolve().parents[1]
REPO = TRIAL.parents[2]
spec = importlib.util.spec_from_file_location('amplitude_tools', TRIAL / 'scripts/run-web-parity.py')
RUN = importlib.util.module_from_spec(spec)
spec.loader.exec_module(RUN)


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
    for project in ['tests/Parity.Probe', 'PrePoMax.Web']:
        RUN.execute(['dotnet', 'build', project, '-c', 'Release', '-v:q'], TRIAL / 'portable', output / (Path(project).name + '-build.log'))
    probe = TRIAL / 'portable/tests/Parity.Probe/bin/Release/net10.0/Parity.Probe.dll'
    adapter = TRIAL / 'tests/parity/reference_inp_amplitudes.py'
    fixture_root = TRIAL / 'tests/parity/fixtures'
    tracked = [Path(__file__), adapter, TRIAL / 'portable/tests/Parity.Probe/Program.cs', TRIAL / 'scripts/run-web-parity.py', TRIAL / 'tests/parity/compare.py', *fixture_root.glob('amplitude-*.inp'),
               TRIAL / 'prototypes/VtkJsStreaming/src/client/workspace.html', TRIAL / 'prototypes/VtkJsStreaming/src/client/src/workspace.ts']
    for folder in ['PrePoMax.Application', 'PrePoMax.Persistence', 'PrePoMax.Web']:
        tracked.extend((TRIAL / 'portable' / folder).glob('*.cs'))
    RUN.write(output / 'inputs.json', {'captureSha256': RUN.digest(args.baseline), 'implementationSha256': {str(p.relative_to(REPO)): RUN.digest(p) for p in sorted(set(tracked))}})
    with socket.socket() as sock:
        sock.bind(('127.0.0.1', 0))
        port = sock.getsockname()[1]
    comparisons, negative, solver_results = [], [], []
    with (output / 'host.log').open('wb') as log:
        process = subprocess.Popen(['bash', 'scripts/start-web-workspace.sh'], cwd=TRIAL, env=dict(os.environ, PREPOMAX_WEB_PORT=str(port)), stdout=log, stderr=subprocess.STDOUT)
        try:
            web = RUN.Web(f'http://127.0.0.1:{port}')
            deadline = time.monotonic() + 35
            while True:
                try:
                    web.call('/workspace.html')
                    break
                except (urllib.error.URLError, ConnectionError):
                    if process.poll() is not None or time.monotonic() > deadline:
                        raise RuntimeError('Host did not start.')
                    time.sleep(.1)
            web.call('/api/workspace', b'', expected=204)
            for mode, dialect in [('step', 'Calculix'), ('total', 'Abaqus')]:
                case = output / mode
                case.mkdir()
                fixture = fixture_root / f'amplitude-{mode}.inp'
                first = fixture_root / f'amplitude-{mode}-first.inp'
                desktop = case / 'desktop'
                desktop.mkdir()
                command = ['xvfb-run', '-a', str(REPO / 'macOS/PrePoMax/bin/Release/net10.0/PrePoMax.com'), '--noSettingsSave', '-f', str(first), '-u', 'M_KG_S_C', '--script', str(adapter), '-g', 'No', '-x', 'Yes', '-w', str(desktop), '--report', str(desktop / 'run.json'), '--timeout', '90']
                RUN.write(desktop / 'invocation.json', command)
                RUN.execute(command, REPO, desktop / 'process.log', dict(os.environ, PREPOMAX_PARITY_OUTPUT=str(desktop / 'model.json'), PREPOMAX_AMPLITUDE_MODE=mode, PREPOMAX_GPU='system'), timeout=110)
                report = json.loads((desktop / 'run.json').read_text())
                if report['exitCode'] or report['exitStatus'] != 'Ok' or report['invocation']['settingsSaved'] or 'TEST PASSED: bounded INP amplitude editing reference' not in (desktop / 'process.log').read_text():
                    raise RuntimeError('Desktop reference contract failed.')
                headers = {'X-File-Extension': '.inp', 'X-Youngs-Modulus': '999', 'X-Poissons-Ratio': '.1', 'X-Inp-History-Dialect': dialect}
                reply = json.loads(web.call('/api/workspace/import', fixture.read_bytes(), headers=headers))
                RUN.write(case / 'import-report.json', reply)
                if any(not any(key in row for key in ('*NODE FILE', '*EL FILE')) for row in reply['importWarnings']):
                    raise RuntimeError('Unexpected skipped definitions: ' + str(reply))
                web.describe()
                project = web.call('/api/workspace/download/project')
                (case / 'web.pma').write_bytes(project)
                RUN.execute(['dotnet', str(probe), 'read-inp-amplitudes', str(case / 'web.pma'), str(case / 'web.json')], TRIAL, case / 'read.log')
                candidate = json.loads((case / 'web.json').read_text())
                reference = json.loads((desktop / 'model.json').read_text())
                diff = RUN.COMPARE.differences(reference, candidate)
                RUN.write(case / 'comparison.json', {'passed': not diff, 'differences': diff})
                comparisons.append({'mode': mode, 'dialect': dialect, 'passed': not diff})
                revision = web.revision
                invalid = fixture.read_bytes().replace(b'0,0,.5,1', b'0,NaN,.5,1')
                assert invalid != fixture.read_bytes()
                web.call('/api/workspace/import', invalid, headers=headers, expected=400)
                if web.describe()['revision'] != revision or web.call('/api/workspace/download/project') != project:
                    raise RuntimeError('Rejected amplitude import changed project.')
                negative.append({'mode': mode, 'case': 'nonfinite-curve-atomic-rejection', 'detected': True})
                web.call('/api/workspace/import', project, headers={'X-File-Extension': '.pma'})
                web.describe()
                (case / 'reopened.pma').write_bytes(web.call('/api/workspace/download/project'))
                RUN.execute(['dotnet', str(probe), 'read-inp-amplitudes', str(case / 'reopened.pma'), str(case / 'reopened.json')], TRIAL, case / 'reopen.log')
                if RUN.COMPARE.differences(candidate, json.loads((case / 'reopened.json').read_text())):
                    raise RuntimeError('Amplitude state lost on reupload.')
                fingerprints = []
                for name, deck in [('source', fixture), ('desktop', desktop / 'model.json.inp'), ('web', case / 'web.json.inp')]:
                    folder = case / ('solver-' + name)
                    folder.mkdir()
                    shutil.copyfile(deck, folder / 'analysis.inp')
                    RUN.execute(['ccx', '-i', 'analysis'], folder, folder / 'process.log', dict(os.environ, OMP_NUM_THREADS='1', CCX_NPROC_RESULTS='1'), timeout=60)
                    web.call('/api/workspace/results', (folder / 'analysis.frd').read_bytes())
                    web.describe()
                    (folder / 'attached.pma').write_bytes(web.call('/api/workspace/download/project'))
                    RUN.execute(['dotnet', str(probe), 'read-inp-displacement-frames', str(folder / 'attached.pma'), str(folder / 'frames.json')], TRIAL, folder / 'read.log')
                    fingerprints.append(json.loads((folder / 'frames.json').read_text()))
                differences = [RUN.COMPARE.differences(fingerprints[0], value) for value in fingerprints[1:]]
                steps = {item['Field']['Step'] for item in fingerprints[0]}
                passed = len(fingerprints[0]) >= 12 and len(steps) == 3 and not any(differences)
                RUN.write(case / 'solver-comparison.json', {'passed': passed, 'frames': len(fingerprints[0]), 'steps': len(steps), 'differences': differences})
                solver_results.append({'mode': mode, 'passed': passed, 'frames': len(fingerprints[0])})
                for label, mutate in [
                    ('wrong-time-base', lambda item: item['amplitudes'][0].update(timeSpan='TotalTime' if mode == 'step' else 'StepTime')),
                    ('wrong-ordinate', lambda item: item['amplitudes'][0]['points'][1].__setitem__(1, 99)),
                    ('lost-force-link', lambda item: item['steps'][0]['loads'][0].update(amplitude='Default')),
                    ('lost-support-link', lambda item: item['steps'][0]['boundaries'][0].update(amplitude='Default')),
                    ('wrong-held-magnitude', lambda item: item['steps'][1]['loads'][0]['values'].__setitem__(0, 99)),
                ]:
                    altered = copy.deepcopy(reference)
                    mutate(altered)
                    negative.append({'mode': mode, 'case': label, 'detected': bool(RUN.COMPARE.differences(reference, altered))})
        finally:
            process.terminate()
            try: process.wait(timeout=20)
            except subprocess.TimeoutExpired:
                process.kill()
                process.wait()
    verify()
    passed = all(item['passed'] for item in comparisons + solver_results) and all(item['detected'] for item in negative)
    RUN.write(output / 'negative-controls.json', negative)
    summary = {'qualificationPassed': passed, 'desktopEditingComparisons': comparisons, 'solverComparisons': solver_results, 'negativeControlsDetected': sum(item['detected'] for item in negative), 'referenceSourceAndRuntimeDrift': [], 'claim': 'Bounded relative tabular model-level amplitudes, named support/force links, step-time endpoint hold and total-time continuation. All-node U1 compared for every emitted frame across three nonlinear-static steps, via source/desktop/browser external CalculiX solves. No general nonlinear or Abaqus solver qualification.'}
    RUN.write(output / 'summary.json', summary)
    print(json.dumps(summary, indent=2))
    return 0 if passed else 1

if __name__ == '__main__':
    raise SystemExit(main())
