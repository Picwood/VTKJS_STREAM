#!/usr/bin/env python3
"""Qualify bounded static history against desktop editing and the external solver.
Raw desktop INP differences are retained separately and are not labelled passes.
"""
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
spec = importlib.util.spec_from_file_location('history_tools', TRIAL / 'scripts/run-web-parity.py')
RUN = importlib.util.module_from_spec(spec)
spec.loader.exec_module(RUN)


def effective(snapshot):
    steps = []
    for step in snapshot['steps']:
        item = {key: value for key, value in step.items() if key not in ('boundaries', 'loads')}
        boundaries, forces = {}, {}
        for bc in step['boundaries']:
            for node in bc['nodes']:
                for dof, value in enumerate(bc['values'], 1):
                    if value is not None:
                        key = (node, dof)
                        if key in boundaries and boundaries[key] != value:
                            raise RuntimeError('Conflicting effective supports.')
                        boundaries[key] = value
        for load in step['loads']:
            for node in load['nodes']:
                for dof, value in enumerate(load['values'], 1):
                    forces[node, dof] = forces.get((node, dof), 0) + value
        item['boundaries'] = [[*key, value] for key, value in sorted(boundaries.items())]
        item['loads'] = [[*key, value] for key, value in sorted(forces.items()) if value != 0]
        steps.append(item)
    return {'steps': steps}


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
    adapter = TRIAL / 'tests/parity/reference_inp_history.py'
    fixture_root = TRIAL / 'tests/parity/fixtures'
    tracked = [Path(__file__), adapter, TRIAL / 'portable/tests/Parity.Probe/Program.cs', TRIAL / 'scripts/run-web-parity.py', TRIAL / 'tests/parity/compare.py', *fixture_root.glob('static-history-*.inp')]
    for folder in ['PrePoMax.Application', 'PrePoMax.Persistence', 'PrePoMax.Web']:
        tracked.extend((TRIAL / 'portable' / folder).glob('*.cs'))
    RUN.write(output / 'inputs.json', {'captureSha256': RUN.digest(args.baseline), 'implementationSha256': {str(p.relative_to(REPO)): RUN.digest(p) for p in sorted(set(tracked))}})

    def desktop(folder, fixture, mode):
        folder.mkdir()
        command = ['xvfb-run', '-a', str(REPO / 'macOS/PrePoMax/bin/Release/net10.0/PrePoMax.com'), '--noSettingsSave', '-f', str(fixture), '-u', 'M_KG_S_C', '--script', str(adapter), '-g', 'No', '-x', 'Yes', '-w', str(folder), '--report', str(folder / 'run.json'), '--timeout', '90']
        RUN.write(folder / 'invocation.json', command)
        RUN.execute(command, REPO, folder / 'process.log', dict(os.environ, PREPOMAX_PARITY_OUTPUT=str(folder / 'model.json'), PREPOMAX_HISTORY_ORACLE=mode, PREPOMAX_GPU='system'), timeout=110)
        report = json.loads((folder / 'run.json').read_text())
        if report['exitCode'] or report['exitStatus'] != 'Ok' or report['invocation']['settingsSaved'] or 'TEST PASSED: bounded INP static import reference' not in (folder / 'process.log').read_text():
            raise RuntimeError('Desktop reference contract failed.')
        return effective(json.loads((folder / 'model.json').read_text()))

    editor = desktop(output / 'desktop-editor', fixture_root / 'static-history-first.inp', 'editor')
    RUN.write(output / 'desktop-editor/effective.json', editor)
    with socket.socket() as sock:
        sock.bind(('127.0.0.1', 0))
        port = sock.getsockname()[1]
    comparisons, negative, raw_results, solver_results = [], [], [], []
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
            for dialect in ['calculix', 'abaqus']:
                case = output / dialect
                case.mkdir()
                fixture = fixture_root / f'static-history-{dialect}.inp'
                raw = desktop(case / 'desktop-raw', fixture, 'raw')
                raw_diff = RUN.COMPARE.differences(editor, raw)
                if not raw_diff:
                    raise RuntimeError('Expected raw desktop history difference was not observed; review the reference.')
                RUN.write(case / 'desktop-raw-differences.json', {'passed': False, 'expectedKnownLimitation': True, 'differences': raw_diff})
                raw_results.append({'dialect': dialect, 'rawImportMatches': False, 'differences': len(raw_diff)})
                headers = {'X-File-Extension': '.inp', 'X-Youngs-Modulus': '999', 'X-Poissons-Ratio': '.1', 'X-Inp-History-Dialect': dialect}
                reply = json.loads(web.call('/api/workspace/import', fixture.read_bytes(), headers=headers))
                RUN.write(case / 'import-report.json', reply)
                if any(not any(key in row for key in ('*NODE FILE', '*EL FILE', '*NODE PRINT')) for row in reply['importWarnings']):
                    raise RuntimeError('Unexpected skipped definitions: ' + str(reply))
                web.describe()
                project = web.call('/api/workspace/download/project')
                (case / 'web.pma').write_bytes(project)
                RUN.execute(['dotnet', str(probe), 'read-inp-static', str(case / 'web.pma'), str(case / 'model.json')], TRIAL, case / 'read.log')
                candidate = effective(json.loads((case / 'model.json').read_text()))
                RUN.write(case / 'effective.json', candidate)
                diff = RUN.COMPARE.differences(editor, candidate)
                RUN.write(case / 'comparison.json', {'passed': not diff, 'differences': diff})
                comparisons.append({'dialect': dialect, 'passed': not diff})
                revision = web.revision
                for label, data, bad_headers in [
                    ('invalid-dialect', fixture.read_bytes(), dict(headers, **{'X-Inp-History-Dialect': 'guess'})),
                    ('invalid-operation', fixture.read_bytes().replace(b'OP=MOD', b'OP=INVALID'), headers),
                ]:
                    web.call('/api/workspace/import', data, headers=bad_headers, expected=400)
                    if web.describe()['revision'] != revision or web.call('/api/workspace/download/project') != project:
                        raise RuntimeError('Rejected history import changed project.')
                    negative.append({'dialect': dialect, 'case': label, 'detected': True})
                web.call('/api/workspace/import', project, headers={'X-File-Extension': '.pma'})
                if len(web.describe()['steps']) != 4:
                    raise RuntimeError('History lost on PMA reupload.')
                # All-node, final-frame comparison in every step through the real FRD upload route.
                fingerprints = []
                for name, deck in [('source', fixture), ('desktop-editor', output / 'desktop-editor/model.json.inp'), ('web', case / 'model.json.inp')]:
                    folder = case / ('solver-' + name)
                    folder.mkdir()
                    shutil.copyfile(deck, folder / 'analysis.inp')
                    RUN.execute(['ccx', '-i', 'analysis'], folder, folder / 'process.log', dict(os.environ, OMP_NUM_THREADS='1', CCX_NPROC_RESULTS='1'), timeout=60)
                    web.call('/api/workspace/results', (folder / 'analysis.frd').read_bytes())
                    web.describe()
                    (folder / 'attached.pma').write_bytes(web.call('/api/workspace/download/project'))
                    RUN.execute(['dotnet', str(probe), 'read-inp-displacement-history', str(folder / 'attached.pma'), str(folder / 'history.json')], TRIAL, folder / 'read.log')
                    fingerprints.append(json.loads((folder / 'history.json').read_text()))
                expected = [.001, .001, .003, 0]
                solver_diff = [RUN.COMPARE.differences(fingerprints[0], item) for item in fingerprints[1:]]
                passed = len(fingerprints[0]) == 4 and not any(solver_diff) and all(abs(item['Maximum'] - value) < 1e-7 for item, value in zip(fingerprints[0], expected))
                RUN.write(case / 'solver-comparison.json', {'passed': passed, 'expectedMaxima': expected, 'absoluteTolerance': 1e-7, 'differences': solver_diff})
                solver_results.append({'dialect': dialect, 'passed': passed})
                for label, mutate in [
                    ('lost-inheritance', lambda item: item['steps'][1].update(boundaries=[])),
                    ('old-load-accumulated', lambda item: item['steps'][2]['loads'][0].__setitem__(2, 1)),
                    ('same-step-addition-lost', lambda item: item['steps'][2]['loads'][0].__setitem__(2, .5)),
                    ('reset-ignored', lambda item: item['steps'][3].update(loads=[[2, 1, .75]])),
                ]:
                    altered = copy.deepcopy(editor)
                    mutate(altered)
                    negative.append({'dialect': dialect, 'case': label, 'detected': bool(RUN.COMPARE.differences(editor, altered))})
        finally:
            process.terminate()
            try: process.wait(timeout=20)
            except subprocess.TimeoutExpired:
                process.kill()
                process.wait()
    verify()
    passed = all(item['passed'] for item in comparisons + solver_results) and all(item['detected'] for item in negative)
    RUN.write(output / 'negative-controls.json', negative)
    summary = {'qualificationPassed': passed, 'desktopEditorComparisons': comparisons, 'solverComparisons': solver_results, 'rawDesktopImport': raw_results, 'negativeControlsDetected': sum(item['detected'] for item in negative), 'referenceSourceAndRuntimeDrift': [], 'claim': 'Bounded named/numeric-region static histories, explicit dialect reset rules. Matches desktop editing effective conditions and external CalculiX final U1 fields across all four steps. Raw desktop INP import differences retained; no general INP or Abaqus solver equivalence claim.'}
    RUN.write(output / 'summary.json', summary)
    print(json.dumps(summary, indent=2))
    return 0 if passed else 1

if __name__ == '__main__':
    raise SystemExit(main())
