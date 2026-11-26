#!/usr/bin/env python3
"""Qualify support lifecycle through unchanged desktop commands and production web edits."""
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
spec = importlib.util.spec_from_file_location('support_tools', TRIAL / 'scripts/run-web-parity.py')
RUN = importlib.util.module_from_spec(spec); spec.loader.exec_module(RUN)
spec = importlib.util.spec_from_file_location('support_export_tools', TRIAL / 'scripts/run-inp-static-parity.py')
EXPORT = importlib.util.module_from_spec(spec); spec.loader.exec_module(EXPORT)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--baseline', type=Path, required=True)
    parser.add_argument('--output', type=Path, required=True)
    args = parser.parse_args(); output = args.output.resolve(); output.mkdir(parents=True, exist_ok=False)
    capture = json.loads(args.baseline.read_text())
    def verify():
        for item in capture['sources'] + capture['referenceBinaries']:
            if RUN.digest(REPO / item['path']) != item['sha256']: raise RuntimeError('Reference drift: ' + item['path'])
    verify()
    for project in ['tests/Parity.Probe', 'PrePoMax.Web']:
        RUN.execute(['dotnet', 'build', project, '-c', 'Release', '-v:q'], TRIAL / 'portable', output / (Path(project).name + '-build.log'))
    probe = TRIAL / 'portable/tests/Parity.Probe/bin/Release/net10.0/Parity.Probe.dll'
    adapter = TRIAL / 'tests/parity/reference_support_editing.py'; fixture = TRIAL / 'tests/parity/fixtures/support-edit.inp'
    tracked = [Path(__file__), adapter, fixture, TRIAL / 'portable/tests/Parity.Probe/Program.cs', TRIAL / 'scripts/run-web-parity.py', TRIAL / 'scripts/run-inp-static-parity.py', TRIAL / 'tests/parity/compare.py', TRIAL / 'prototypes/VtkJsStreaming/src/client/workspace.html', TRIAL / 'prototypes/VtkJsStreaming/src/client/src/workspace.ts']
    for folder in ['PrePoMax.Application', 'PrePoMax.Persistence', 'PrePoMax.Web']: tracked.extend((TRIAL / 'portable' / folder).glob('*.cs'))
    RUN.write(output / 'inputs.json', {'captureSha256': RUN.digest(args.baseline), 'implementationSha256': {str(p.relative_to(REPO)): RUN.digest(p) for p in sorted(set(tracked))}})
    reference = output / 'desktop'; reference.mkdir()
    command = ['xvfb-run', '-a', str(REPO / 'macOS/PrePoMax/bin/Release/net10.0/PrePoMax.com'), '--noSettingsSave', '-f', str(fixture), '-u', 'M_KG_S_C', '--script', str(adapter), '-g', 'No', '-x', 'Yes', '-w', str(reference), '--report', str(reference / 'run.json'), '--timeout', '90']
    RUN.write(reference / 'invocation.json', command)
    RUN.execute(command, REPO, reference / 'process.log', dict(os.environ, PREPOMAX_PARITY_OUTPUT=str(reference), PREPOMAX_GPU='system'), timeout=110)
    report = json.loads((reference / 'run.json').read_text())
    if report['exitCode'] or report['exitStatus'] != 'Ok' or report['invocation']['settingsSaved'] or 'TEST PASSED: support editing reference' not in (reference / 'process.log').read_text(): raise RuntimeError('Reference contract failed.')
    free = {'mode': 'Free'}
    def dofs(x=0): return [{'mode': 'Prescribed', 'value': x}, free, free, free, free, free]
    edits = [
        ('initial', None),
        ('edited', dict(action='boundary-save', name='Displacement_rotation-1', newName='Clamp', step='Pull', region='RIGHT', boundaryKind='DisplacementRotation', dofs=dofs(.0002))),
        ('added', dict(action='boundary-add', name='Probe', step='Pull', region='LEFT', boundaryKind='DisplacementRotation', dofs=[{'mode':'Prescribed','value':0},free,{'mode':'Prescribed','value':.002},{'mode':'Prescribed','value':.125},free,free])),
        ('renamed', dict(action='boundary-rename', name='Probe', newName='Probe-renamed', step='Pull')),
        ('removed', dict(action='boundary-remove', name='Probe-renamed', step='Pull')),
        ('held', dict(action='boundary-add', name='Hold', step='Pull', region='RIGHT', boundaryKind='DisplacementRotation', dofs=[free,{'mode':'Fixed'},free,free,free,free])),
        ('fixed', [dict(action='boundary-remove',name='Hold',step='Pull'), dict(action='support-add',name='Lock',region='LEFT',step='Pull')]),
        ('moved-fixed', dict(action='boundary-save',name='Lock',newName='Moved-lock',region='RIGHT',step='Pull',boundaryKind='Fixed',dofs=[])),
        ('final', [dict(action='boundary-remove',name='Moved-lock',step='Pull'),dict(action='boundary-save',name='Clamp',region='LEFT',step='Pull',boundaryKind='DisplacementRotation',dofs=dofs(.0002))]),
    ]
    with socket.socket() as sock: sock.bind(('127.0.0.1',0)); port=sock.getsockname()[1]
    comparisons=[]; negative=[]
    with (output/'host.log').open('wb') as log:
        process=subprocess.Popen(['bash','scripts/start-web-workspace.sh'],cwd=TRIAL,env=dict(os.environ,PREPOMAX_WEB_PORT=str(port)),stdout=log,stderr=subprocess.STDOUT)
        try:
            web=RUN.Web(f'http://127.0.0.1:{port}'); deadline=time.monotonic()+35
            while True:
                try: web.call('/workspace.html'); break
                except (urllib.error.URLError,ConnectionError):
                    if process.poll() is not None or time.monotonic()>deadline: raise RuntimeError('Host did not start.')
                    time.sleep(.1)
            web.call('/api/workspace',b'',expected=204)
            web.call('/api/workspace/import',fixture.read_bytes(),headers={'X-File-Extension':'.inp','X-Youngs-Modulus':'1000','X-Poissons-Ratio':'0'})
            web.describe()
            for stage, operations in edits:
                for edit in ([] if operations is None else operations if isinstance(operations,list) else [operations]):
                    web.call('/api/workspace/edit',edit); web.describe()
                folder=output/stage; folder.mkdir()
                project=web.call('/api/workspace/download/project'); (folder/'web.pma').write_bytes(project)
                RUN.execute(['dotnet',str(probe),'read-supports',str(folder/'web.pma'),str(folder/'web.json')],TRIAL,folder/'read.log')
                expected={'model':json.loads((reference/(stage+'.json')).read_text()),'export':EXPORT.definition_blocks((reference/(stage+'.json.inp')).read_text())}
                candidate={'model':json.loads((folder/'web.json').read_text()),'export':EXPORT.definition_blocks((folder/'web.json.inp').read_text())}
                diff=RUN.COMPARE.differences(expected,candidate)
                RUN.write(folder/'comparison.json',{'passed':not diff,'differences':diff}); comparisons.append({'stage':stage,'passed':not diff})
                if stage=='renamed':
                    web.call('/api/workspace/undo',b''); assert any(s['name']=='Probe' for s in web.describe()['supports'])
                    web.call('/api/workspace/redo',b''); assert web.call('/api/workspace/download/project')==project; web.describe()
            saved=web.call('/api/workspace/download/project'); revision=web.revision
            for label, edit in [
                ('all-free',dict(action='boundary-add',name='Bad',step='Pull',region='LEFT',boundaryKind='DisplacementRotation',dofs=[free]*6)),
                ('mixed-fixed-prescribed',dict(action='boundary-add',name='Bad',step='Pull',region='LEFT',boundaryKind='DisplacementRotation',dofs=[{'mode':'Fixed'},{'mode':'Prescribed','value':0},free,free,free,free])),
                ('invalid-region',dict(action='boundary-save',name='Clamp',step='Pull',region='Absent',boundaryKind='DisplacementRotation',dofs=dofs())),
                ('duplicate-name',dict(action='boundary-rename',name='Clamp',newName='DISPLACEMENT_ROTATION-2',step='Pull')),
            ]:
                web.call('/api/workspace/edit',edit,expected=400)
                assert web.describe()['revision']==revision and web.call('/api/workspace/download/project')==saved
                negative.append({'case':label,'detected':True})
            web.call('/api/workspace/import',saved,headers={'X-File-Extension':'.pma'}); web.describe()
            (output/'reopened.pma').write_bytes(web.call('/api/workspace/download/project'))
            RUN.execute(['dotnet',str(probe),'read-supports',str(output/'reopened.pma'),str(output/'reopened.json')],TRIAL,output/'reopen.log')
            assert json.loads((output/'reopened.json').read_text())==json.loads((output/'final/web.json').read_text())
            results=[]
            for name,deck in [('desktop',reference/'final.json.inp'),('web',output/'final/web.json.inp')]:
                folder=output/('solver-'+name); folder.mkdir(); shutil.copyfile(deck,folder/'analysis.inp')
                RUN.execute(['ccx','-i','analysis'],folder,folder/'process.log',dict(os.environ,OMP_NUM_THREADS='1',CCX_NPROC_RESULTS='1'),timeout=60)
                web.call('/api/workspace/results',(folder/'analysis.frd').read_bytes()); web.describe()
                (folder/'attached.pma').write_bytes(web.call('/api/workspace/download/project'))
                RUN.execute(['dotnet',str(probe),'read-inp-displacement',str(folder/'attached.pma'),str(folder/'displacement.json')],TRIAL,folder/'read.log')
                results.append(json.loads((folder/'displacement.json').read_text()))
            solver_diff=RUN.COMPARE.differences(*results); solver_passed=not solver_diff and abs(results[1]['Maximum']-.0012)<1e-7
            RUN.write(output/'solver-comparison.json',{'passed':solver_passed,'expectedMaximum':.0012,'absoluteTolerance':1e-7,'differences':solver_diff})
            assert web.describe()['fields']
            web.call('/api/workspace/edit',dict(action='boundary-save',name='Clamp',step='Pull',region='LEFT',boundaryKind='DisplacementRotation',dofs=dofs(.0003)))
            assert not web.describe()['fields']
            web.call('/api/workspace/undo',b''); assert web.describe()['fields']
            RUN.write(output/'result-invalidation.json',{'clearedOnSupportEdit':True,'restoredByUndo':True})
            expected=json.loads((reference/'final.json').read_text())
            for label, mutate in [('wrong-prescription',lambda obj:obj['supports'][0]['Dofs'][0].update(Value=.009)),('wrong-region',lambda obj:obj['supports'][0].update(Region='RIGHT')),('lost-amplitude',lambda obj:obj['supports'][0].update(Amplitude='Default'))]:
                altered=copy.deepcopy(expected);mutate(altered);negative.append({'case':label,'detected':bool(RUN.COMPARE.differences(expected,altered))})
        finally:
            process.terminate()
            try:process.wait(timeout=20)
            except subprocess.TimeoutExpired:process.kill();process.wait()
    verify()
    passed=all(item['passed'] for item in comparisons) and all(item['detected'] for item in negative) and solver_passed
    RUN.write(output/'negative-controls.json',negative)
    summary={'qualificationPassed':passed,'stageComparisons':comparisons,'negativeControlsDetected':sum(item['detected'] for item in negative),'externalSolverCompared':solver_passed,'referenceSourceAndRuntimeDrift':[],'claim':'Bounded real 3D static node-set support creation/replacement/rename/removal; numeric/free/fixed modes and amplitude links; exact desktop domain/mechanical export at nine stages and final analytic external solve. Rotations retained in the model; ordinary solid nodes have no rotational DOFs.'}
    RUN.write(output/'summary.json',summary);print(json.dumps(summary,indent=2));return 0 if passed else 1

if __name__=='__main__':raise SystemExit(main())
