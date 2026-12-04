#!/usr/bin/env python3
"""Static step authoring through unchanged desktop public commands and production HTTP."""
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

TRIAL=Path(__file__).resolve().parents[1]; REPO=TRIAL.parents[2]
def module(name,path):
    spec=importlib.util.spec_from_file_location(name,TRIAL/path); value=importlib.util.module_from_spec(spec);spec.loader.exec_module(value);return value
RUN=module('step_tools','scripts/run-web-parity.py')
EXPORT=module('step_exports','scripts/run-inp-static-parity.py')
NORMALIZE=module('step_normalization','scripts/run-amplitude-editing-parity.py')


def main():
    parser=argparse.ArgumentParser(description=__doc__);parser.add_argument('--baseline',type=Path,required=True);parser.add_argument('--output',type=Path,required=True)
    args=parser.parse_args();output=args.output.resolve();output.mkdir(parents=True,exist_ok=False);capture=json.loads(args.baseline.read_text())
    def verify():
        for item in capture['sources']+capture['referenceBinaries']:
            if RUN.digest(REPO/item['path'])!=item['sha256']:raise RuntimeError('Reference drift: '+item['path'])
    verify()
    for project in ['tests/Parity.Probe','Mustelem.Web']:
        RUN.execute(['dotnet','build',project,'-c','Release','-v:q'],TRIAL/'portable',output/(Path(project).name+'-build.log'))
    probe=TRIAL/'portable/tests/Parity.Probe/bin/Release/net10.0/Parity.Probe.dll'
    fixture=TRIAL/'tests/parity/fixtures/support-edit.inp';adapter=TRIAL/'tests/parity/reference_step_editing.py'
    paths=[Path(__file__),fixture,adapter,TRIAL/'scripts/run-web-parity.py',TRIAL/'scripts/run-inp-static-parity.py',TRIAL/'scripts/run-amplitude-editing-parity.py',TRIAL/'tests/parity/compare.py',TRIAL/'portable/tests/Parity.Probe/Program.cs']
    paths.extend(TRIAL/path for path in ['prototypes/VtkJsStreaming/src/client/workspace.html','prototypes/VtkJsStreaming/src/client/src/workspace.ts','prototypes/VtkJsStreaming/src/client/src/stepEditor.ts'])
    for folder in ['Mustelem.Application','Mustelem.Persistence','Mustelem.Web']:paths.extend((TRIAL/'portable'/folder).glob('*.cs'))
    RUN.write(output/'inputs.json',{'captureSha256':RUN.digest(args.baseline),'implementationSha256':{str(path.relative_to(REPO)):RUN.digest(path) for path in sorted(set(paths))}})
    reference=output/'desktop';reference.mkdir()
    command=['xvfb-run','-a',str(REPO/'macOS/PrePoMax/bin/Release/net10.0/PrePoMax.com'),'--noSettingsSave','-f',str(fixture),'-u','M_KG_S_C','--script',str(adapter),'-g','No','-x','Yes','-w',str(reference),'--report',str(reference/'run.json'),'--timeout','90']
    RUN.write(reference/'invocation.json',command);RUN.execute(command,REPO,reference/'process.log',dict(os.environ,MUSTELEM_PARITY_OUTPUT=str(reference),MUSTELEM_GPU='system'),timeout=110)
    report=json.loads((reference/'run.json').read_text())
    if report['exitCode'] or report['exitStatus']!='Ok' or report['invocation']['settingsSaved'] or 'TEST PASSED: static step lifecycle reference' not in (reference/'process.log').read_text():raise RuntimeError('Reference contract failed.')
    settings=dict(name='Base',nlgeom=False,incrementationType='Automatic',timePeriod=2,initialTimeIncrement=.25,minTimeIncrement=1e-5,maxTimeIncrement=.5,maxIncrements=80,solverType='Spooles',outputFrequency=1)
    next_settings=dict(settings,name='Next',timePeriod=1,initialTimeIncrement=.5,maxIncrements=60)
    stages=[
        ('initial',None), ('edited',dict(action='step-save',step='Pull',name='Base',stepSettings=settings)),
        ('added',dict(action='step-add',name='Next',stepSettings=next_settings,copyPrevious=True)),
        ('independent',dict(action='force-save',step='Next',name='Concentrated_force-1',f1=.5,f2=0,f3=0)),
        ('duplicated',dict(action='step-duplicate',step='Base',newName='Base-copy')),
        ('inactive',dict(action='step-active',step='Base-copy',active=False)),
        ('reactivated',dict(action='step-active',step='Base-copy',active=True)),
        ('copied',dict(action='step-copy-conditions',step='Next',targetStep='Base-copy')),
        ('empty',dict(action='step-add',name='Empty',stepSettings=dict(next_settings,name='Empty'),copyPrevious=False)),
        ('removed',dict(action='step-remove',step='Empty')),
        ('direct',dict(action='step-save',step='Base-copy',name='Base-copy',stepSettings=dict(settings,name='Base-copy',incrementationType='Direct',timePeriod=1))),
    ]
    with socket.socket() as sock:sock.bind(('127.0.0.1',0));port=sock.getsockname()[1]
    comparisons=[];negative=[]
    with (output/'host.log').open('wb') as log:
        process=subprocess.Popen(['bash','scripts/start-web-workspace.sh'],cwd=TRIAL,env=dict(os.environ,MUSTELEM_WEB_PORT=str(port)),stdout=log,stderr=subprocess.STDOUT)
        try:
            web=RUN.Web(f'http://127.0.0.1:{port}');deadline=time.monotonic()+35
            while True:
                try:web.call('/workspace.html');break
                except (urllib.error.URLError,ConnectionError):
                    if process.poll() is not None or time.monotonic()>deadline:raise RuntimeError('Host did not start.')
                    time.sleep(.1)
            web.call('/api/workspace',b'',expected=204);web.call('/api/workspace/import',fixture.read_bytes(),headers={'X-File-Extension':'.inp','X-Youngs-Modulus':'1000','X-Poissons-Ratio':'0'});web.describe()
            for stage,edit in stages:
                if edit:web.call('/api/workspace/edit',edit);web.describe()
                folder=output/stage;folder.mkdir();project=web.call('/api/workspace/download/project');(folder/'web.pma').write_bytes(project)
                RUN.execute(['dotnet',str(probe),'read-step-lifecycle',str(folder/'web.pma'),str(folder/'web.json')],TRIAL,folder/'read.log')
                expected={'model':json.loads((reference/(stage+'.json')).read_text()),'mechanical':NORMALIZE.effective_mechanical(EXPORT.definition_blocks((reference/(stage+'.json.inp')).read_text()))}
                candidate={'model':json.loads((folder/'web.json').read_text()),'mechanical':NORMALIZE.effective_mechanical(EXPORT.definition_blocks((folder/'web.json.inp').read_text()))}
                raw=RUN.COMPARE.differences(EXPORT.definition_blocks((reference/(stage+'.json.inp')).read_text()),EXPORT.definition_blocks((folder/'web.json.inp').read_text()))
                RUN.write(folder/'raw-mechanical-export-differences.json',{'rawBlocksMatch':not raw,'differences':raw,'reason':'Equivalent complete resets versus patches are compared through materialized named-region state.'})
                differences=RUN.COMPARE.differences(expected,candidate);RUN.write(folder/'comparison.json',{'passed':not differences,'differences':differences});comparisons.append({'stage':stage,'passed':not differences})
                if stage=='inactive':
                    assert not web.describe()['steps'][-1]['active']
                    assert len(candidate['mechanical'])==2
                    web.call('/api/workspace/undo',b'');assert web.describe()['steps'][-1]['active']
                    web.call('/api/workspace/redo',b'');web.describe();assert web.call('/api/workspace/download/project')==project
            saved=web.call('/api/workspace/download/project');revision=web.revision
            for label,edit in [
                ('duplicate-name',dict(action='step-duplicate',step='Base',newName='NEXT')),
                ('invalid-period',dict(action='step-save',step='Base',stepSettings=dict(settings,timePeriod=0))),
                ('same-step-copy',dict(action='step-copy-conditions',step='Base',targetStep='Base')),
                ('nonlinear-sequence',dict(action='step-save',step='Base',stepSettings=dict(settings,nlgeom=True))),
                ('invalid-solver',dict(action='step-save',step='Base',stepSettings=dict(settings,solverType='Unknown'))),
            ]:
                web.call('/api/workspace/edit',edit,expected=400);assert web.describe()['revision']==revision and web.call('/api/workspace/download/project')==saved
                negative.append({'case':label,'detected':True})
            web.call('/api/workspace/edit',dict(action='step-remove',step='Base-copy'),expected=409,headers={'If-Match':str(revision-1)})
            assert web.describe()['revision']==revision and web.call('/api/workspace/download/project')==saved
            negative.append({'case':'stale-revision','detected':True})
            web.call('/api/workspace/import',saved,headers={'X-File-Extension':'.pma'});web.describe();(output/'reopened.pma').write_bytes(web.call('/api/workspace/download/project'))
            RUN.execute(['dotnet',str(probe),'read-step-lifecycle',str(output/'reopened.pma'),str(output/'reopened.json')],TRIAL,output/'reopen.log')
            assert json.loads((output/'reopened.json').read_text())==json.loads((output/'direct/web.json').read_text())
            results=[]
            for name,deck in [('desktop',reference/'direct.json.inp'),('web',output/'direct/web.json.inp')]:
                folder=output/('solver-'+name);folder.mkdir();shutil.copyfile(deck,folder/'analysis.inp')
                RUN.execute(['ccx','-i','analysis'],folder,folder/'process.log',dict(os.environ,OMP_NUM_THREADS='1',CCX_NPROC_RESULTS='1'),timeout=60)
                web.call('/api/workspace/results',(folder/'analysis.frd').read_bytes());web.describe();(folder/'attached.pma').write_bytes(web.call('/api/workspace/download/project'))
                RUN.execute(['dotnet',str(probe),'read-inp-displacement-history',str(folder/'attached.pma'),str(folder/'displacement.json')],TRIAL,folder/'read.log');results.append(json.loads((folder/'displacement.json').read_text()))
            differences=RUN.COMPARE.differences(*results);expected_maxima=[.001,.002,.002]
            solver_passed=not differences and len(results[1])==3 and all(abs(frame['Maximum']-value)<1e-7 for frame,value in zip(results[1],expected_maxima))
            RUN.write(output/'solver-comparison.json',{'passed':solver_passed,'expectedMaxima':expected_maxima,'absoluteTolerance':1e-7,'differences':differences})
            assert web.describe()['fields'];web.call('/api/workspace/edit',dict(action='step-active',step='Base-copy',active=False));assert not web.describe()['fields']
            web.call('/api/workspace/undo',b'');assert web.describe()['fields'];RUN.write(output/'result-invalidation.json',{'clearedOnStepEdit':True,'restoredByUndo':True})
            expected=json.loads((reference/'direct.json').read_text())
            for label,change in [('wrong-period',lambda obj:obj['steps'][0].update(period=99)),('lost-copied-load',lambda obj:obj['steps'][2].update(loads=[])),('lost-output-request',lambda obj:obj['steps'][2].update(outputs=[])),('wrong-active-state',lambda obj:obj['steps'][2].update(active=False))]:
                altered=copy.deepcopy(expected);change(altered);negative.append({'case':label,'detected':bool(RUN.COMPARE.differences(expected,altered))})
        finally:
            process.terminate()
            try:process.wait(timeout=20)
            except subprocess.TimeoutExpired:process.kill();process.wait()
    verify();passed=all(item['passed'] for item in comparisons) and solver_passed and all(item['detected'] for item in negative)
    RUN.write(output/'negative-controls.json',negative);summary={'qualificationPassed':passed,'stageComparisons':comparisons,'negativeControlsDetected':sum(item['detected'] for item in negative),'externalSolverCompared':solver_passed,'referenceSourceAndRuntimeDrift':[],'claim':'Bounded static step settings, copied/empty creation, independent duplication, activation, replacement of target supports/loads, removal and direct mode. Eleven exact desktop public-command domain/materialized mechanical-export checkpoints; raw reset/patch differences retained and all-node final U1 frames in three external-solver steps; numerical maxima .001/.002/.002. Initial desktop field/history outputs explicitly aligned to web import U/S requests with no history; raw import retained. Full step/analysis parity remains open.'}
    RUN.write(output/'summary.json',summary);print(json.dumps(summary,indent=2));return 0 if passed else 1

if __name__=='__main__':raise SystemExit(main())
