#!/usr/bin/env python3
"""Amplitude authoring: public desktop commands, production HTTP, exact exports and all solver frames."""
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
def module(name, path):
    spec = importlib.util.spec_from_file_location(name, TRIAL / path)
    value = importlib.util.module_from_spec(spec); spec.loader.exec_module(value); return value
RUN = module('amplitude_edit_tools', 'scripts/run-web-parity.py')
EXPORT = module('amplitude_edit_exports', 'scripts/run-inp-static-parity.py')


def curve_blocks(text):
    result = []; current = None
    for line in text.splitlines():
        line = line.strip()
        if not line or line.startswith('**'): continue
        if line.startswith('*'):
            current = None
            fields = [field.strip() for field in line.split(',')]
            if fields[0].upper() != '*AMPLITUDE': continue
            options = {pair[0].upper(): pair[1].strip() for field in fields[1:] if len(pair := field.split('=',1)) == 2}
            current = dict(name=options['NAME'], time=options.get('TIME','STEP TIME').upper(), shiftX=float(options.get('SHIFTX','0')), shiftY=float(options.get('SHIFTY','0')), values=[])
            result.append(current)
        elif current is not None: current['values'].extend(float(value.strip()) for value in line.rstrip(',').split(','))
    return result


def effective_mechanical(blocks):
    """Materialize the bounded named-region numeric BOUNDARY/CLOAD export.
    Preserve raw block diffs separately: generated names can cause equivalent
    complete resets instead of desktop patches/inherited declarations.
    """
    boundaries, loads, steps = {}, {}, []
    for block in blocks:
        key, options, rows = block['keyword'], block['options'], block['rows']
        if key == '*STEP':
            step = dict(options=options, controls=[], boundaries=[], loads=[])
            seen = set(); modified = set()
        elif key == '*STATIC': step['controls'].append(block)
        elif key in ('*BOUNDARY', '*CLOAD'):
            if key not in seen and options.get('OP', 'MOD').upper() == 'NEW':
                if key == '*BOUNDARY': boundaries.clear()
                else: loads.clear()
            seen.add(key)
            amplitude = options.get('AMPLITUDE', 'Default')
            if key == '*BOUNDARY':
                if options.get('FIXED') is not None: raise RuntimeError('Fixed-hold export requires another comparison policy.')
                for region, first, last, value in rows:
                    for dof in range(int(first), int(last) + 1): boundaries[region, dof] = [value, amplitude]
            else:
                for region, dof, value in rows:
                    load_key = (region, int(dof))
                    if load_key not in modified: loads[load_key] = {}; modified.add(load_key)
                    contributions = loads[load_key]
                    contributions[amplitude] = contributions.get(amplitude, 0) + value
        elif key == '*END STEP':
            step['boundaries'] = [[*region_dof, *value] for region_dof, value in sorted(boundaries.items())]
            step['loads'] = [[*region_dof, amplitude, value] for region_dof, parts in sorted(loads.items()) for amplitude, value in sorted(parts.items()) if value != 0]
            steps.append(step)
    return steps


def main():
    parser = argparse.ArgumentParser(description=__doc__); parser.add_argument('--baseline',type=Path,required=True); parser.add_argument('--output',type=Path,required=True)
    args = parser.parse_args(); output = args.output.resolve(); output.mkdir(parents=True,exist_ok=False)
    capture = json.loads(args.baseline.read_text())
    def verify():
        for item in capture['sources'] + capture['referenceBinaries']:
            if RUN.digest(REPO / item['path']) != item['sha256']: raise RuntimeError('Reference drift: ' + item['path'])
    verify()
    for project in ['tests/Parity.Probe','PrePoMax.Web']:
        RUN.execute(['dotnet','build',project,'-c','Release','-v:q'],TRIAL/'portable',output/(Path(project).name+'-build.log'))
    probe = TRIAL/'portable/tests/Parity.Probe/bin/Release/net10.0/Parity.Probe.dll'
    fixture = TRIAL/'tests/parity/fixtures/amplitude-edit.inp'; adapter = TRIAL/'tests/parity/reference_amplitude_editing.py'
    tracked = [Path(__file__),fixture,adapter,TRIAL/'scripts/run-web-parity.py',TRIAL/'scripts/run-inp-static-parity.py',TRIAL/'tests/parity/compare.py',TRIAL/'portable/tests/Parity.Probe/Program.cs']
    tracked.extend(TRIAL/path for path in ['prototypes/VtkJsStreaming/src/client/workspace.html','prototypes/VtkJsStreaming/src/client/src/workspace.ts','prototypes/VtkJsStreaming/src/client/src/amplitudeEditor.ts'])
    for folder in ['PrePoMax.Application','PrePoMax.Persistence','PrePoMax.Web']: tracked.extend((TRIAL/'portable'/folder).glob('*.cs'))
    RUN.write(output/'inputs.json',{'captureSha256':RUN.digest(args.baseline),'implementationSha256':{str(path.relative_to(REPO)):RUN.digest(path) for path in sorted(set(tracked))}})
    desktop = output/'desktop'; desktop.mkdir()
    command = ['xvfb-run','-a',str(REPO/'macOS/PrePoMax/bin/Release/net10.0/PrePoMax.com'),'--noSettingsSave','-f',str(fixture),'-u','M_KG_S_C','--script',str(adapter),'-g','No','-x','Yes','-w',str(desktop),'--report',str(desktop/'run.json'),'--timeout','90']
    RUN.write(desktop/'invocation.json',command)
    RUN.execute(command,REPO,desktop/'process.log',dict(os.environ,PREPOMAX_PARITY_OUTPUT=str(desktop),PREPOMAX_GPU='system'),timeout=110)
    report = json.loads((desktop/'run.json').read_text())
    if report['exitCode'] or report['exitStatus']!='Ok' or report['invocation']['settingsSaved'] or 'TEST PASSED: amplitude lifecycle reference' not in (desktop/'process.log').read_text(): raise RuntimeError('Reference contract failed.')
    def assign(step, kind, amplitude): return (step,kind,amplitude)
    curve = dict(name='Browser-ramp',timeSpan='StepTime',shiftX=.125,shiftY=.25,points=[[0,0],[.5,1],[1,.25]])
    changed = dict(curve,timeSpan='TotalTime',shiftX=0,shiftY=0,points=[[0,0],[.5,.5],[1,1],[2,.25],[3,.5]])
    stages = [
        ('initial',[]), ('created',[dict(action='amplitude-add',**curve)]),
        ('support',[assign('Load','Support','Browser-ramp')]), ('force',[assign('Load','NodalForce','Browser-ramp')]),
        ('assigned-all',[assign(step,kind,'Browser-ramp') for step in ['Hold','Reload'] for kind in ['Support','NodalForce']]),
        ('edited',[dict(action='amplitude-save',**changed)]),
        ('renamed',[dict(action='amplitude-rename',name='Browser-ramp',newName='Edited-ramp')]),
        ('detached',[assign('Load','Support','Default')]), ('reattached',[assign('Load','Support','Edited-ramp')]),
        ('removed-unused',[dict(action='amplitude-remove',name='Pulse')]),
    ]
    with socket.socket() as sock: sock.bind(('127.0.0.1',0)); port=sock.getsockname()[1]
    comparisons=[]; negative=[]
    with (output/'host.log').open('wb') as log:
        process=subprocess.Popen(['bash','scripts/start-web-workspace.sh'],cwd=TRIAL,env=dict(os.environ,PREPOMAX_WEB_PORT=str(port)),stdout=log,stderr=subprocess.STDOUT)
        try:
            web=RUN.Web(f'http://127.0.0.1:{port}'); deadline=time.monotonic()+35
            while True:
                try:web.call('/workspace.html');break
                except (urllib.error.URLError,ConnectionError):
                    if process.poll() is not None or time.monotonic()>deadline:raise RuntimeError('Host did not start.')
                    time.sleep(.1)
            RUN.Web(web.base).call('/api/workspace/amplitude?name=Pulse',expected=401)
            web.call('/api/workspace',b'',expected=204)
            web.call('/api/workspace/import',fixture.read_bytes(),headers={'X-File-Extension':'.inp','X-Youngs-Modulus':'1000','X-Poissons-Ratio':'0'}); web.describe()
            for stage, operations in stages:
                for edit in operations:
                    if isinstance(edit,tuple):
                        step,kind,amplitude=edit
                        target=next(item for item in web.describe()['amplitudeTargets'] if item['step']==step and item['kind']==kind and (kind=='NodalForce' or any(s['step']==step and s['name']==item['name'] and s['region']=='LEFT' for s in web.describe()['supports'])))
                        edit=dict(action='amplitude-assign',step=step,name=target['name'],targetKind=kind,amplitudeName=amplitude)
                    web.call('/api/workspace/edit',edit);web.describe()
                folder=output/stage;folder.mkdir();(folder/'web.pma').write_bytes(web.call('/api/workspace/download/project'))
                RUN.execute(['dotnet',str(probe),'read-inp-amplitudes',str(folder/'web.pma'),str(folder/'web.json')],TRIAL,folder/'read.log')
                def values(model,deck):return {'model':json.loads(model.read_text()),'mechanical':effective_mechanical(EXPORT.definition_blocks(deck.read_text())),'curves':curve_blocks(deck.read_text())}
                expected=values(desktop/(stage+'.json'),desktop/(stage+'.json.inp'));candidate=values(folder/'web.json',folder/'web.json.inp')
                raw_diff=RUN.COMPARE.differences(EXPORT.definition_blocks((desktop/(stage+'.json.inp')).read_text()),EXPORT.definition_blocks((folder/'web.json.inp').read_text()))
                RUN.write(folder/'raw-mechanical-export-differences.json',{'rawBlocksMatch':not raw_diff,'differences':raw_diff,'reason':'Generated condition names can produce complete resets instead of equivalent patches/inheritance.'})
                diff=RUN.COMPARE.differences(expected,candidate);RUN.write(folder/'comparison.json',{'passed':not diff,'differences':diff});comparisons.append({'stage':stage,'passed':not diff})
                if stage=='renamed':
                    raw=json.loads((desktop/'raw-rename.json').read_text());raw_diff=RUN.COMPARE.differences(candidate['model'],raw)
                    if not raw_diff:raise RuntimeError('Expected raw desktop rename-link discrepancy changed; review reference behavior.')
                    RUN.write(folder/'raw-desktop-rename-differences.json',{'passed':False,'knownReferenceDifference':True,'differences':raw_diff})
                    saved=web.call('/api/workspace/download/project');web.call('/api/workspace/undo',b'');assert 'Browser-ramp' in [x['name'] for x in web.describe()['amplitudes']]
                    web.call('/api/workspace/redo',b'');web.describe();assert web.call('/api/workspace/download/project')==saved
            saved=web.call('/api/workspace/download/project');revision=web.revision
            for label,edit in [
                ('remove-used',dict(action='amplitude-remove',name='Edited-ramp')),
                ('duplicate-times',dict(action='amplitude-add',**dict(curve,name='Bad',points=[[0,0],[0,1]]))),
                ('reserved-name',dict(action='amplitude-add',**dict(curve,name='Default'))),
                ('unknown-curve',dict(action='amplitude-assign',step='Load',name=web.describe()['amplitudeTargets'][0]['name'],targetKind='Support',amplitudeName='Absent')),
            ]:
                web.call('/api/workspace/edit',edit,expected=400);assert web.describe()['revision']==revision and web.call('/api/workspace/download/project')==saved
                negative.append({'case':label,'detected':True})
            detail=json.loads(web.call('/api/workspace/amplitude?name=Edited-ramp'));assert detail['revision']==revision and detail['curve']['points']==changed['points']
            web.call('/api/workspace/import',saved,headers={'X-File-Extension':'.pma'});web.describe()
            (output/'reopened.pma').write_bytes(web.call('/api/workspace/download/project'))
            RUN.execute(['dotnet',str(probe),'read-inp-amplitudes',str(output/'reopened.pma'),str(output/'reopened.json')],TRIAL,output/'reopen.log')
            assert json.loads((output/'reopened.json').read_text())==json.loads((output/'removed-unused/web.json').read_text())
            frames=[]
            for name,deck in [('desktop',desktop/'removed-unused.json.inp'),('web',output/'removed-unused/web.json.inp')]:
                folder=output/('solver-'+name);folder.mkdir();shutil.copyfile(deck,folder/'analysis.inp')
                RUN.execute(['ccx','-i','analysis'],folder,folder/'process.log',dict(os.environ,OMP_NUM_THREADS='1',CCX_NPROC_RESULTS='1'),timeout=60)
                web.call('/api/workspace/results',(folder/'analysis.frd').read_bytes());web.describe();(folder/'attached.pma').write_bytes(web.call('/api/workspace/download/project'))
                RUN.execute(['dotnet',str(probe),'read-inp-displacement-frames',str(folder/'attached.pma'),str(folder/'frames.json')],TRIAL,folder/'read.log');frames.append(json.loads((folder/'frames.json').read_text()))
            diff=RUN.COMPARE.differences(*frames);solver_passed=len(frames[0])==12 and not diff
            RUN.write(output/'solver-comparison.json',{'passed':solver_passed,'frames':len(frames[0]),'differences':diff})
            edited=dict(changed,name='Edited-ramp',points=[[0,0],[.5,.5],[1,1],[2,.25],[3,.6]])
            assert web.describe()['fields'];web.call('/api/workspace/edit',dict(action='amplitude-save',**edited));assert not web.describe()['fields']
            web.call('/api/workspace/undo',b'');assert web.describe()['fields'];RUN.write(output/'result-invalidation.json',{'clearedOnCurveEdit':True,'restoredByUndo':True})
            expected=json.loads((desktop/'removed-unused.json').read_text())
            for label,mutate in [('wrong-ordinate',lambda obj:obj['amplitudes'][0]['points'][1].__setitem__(1,99)),('wrong-time-basis',lambda obj:obj['amplitudes'][0].update(timeSpan='StepTime')),('missing-support-link',lambda obj:obj['steps'][0]['boundaries'][0].update(amplitude='Default'))]:
                altered=copy.deepcopy(expected);mutate(altered);negative.append({'case':label,'detected':bool(RUN.COMPARE.differences(expected,altered))})
        finally:
            process.terminate()
            try:process.wait(timeout=20)
            except subprocess.TimeoutExpired:process.kill();process.wait()
    verify();passed=all(item['passed'] for item in comparisons) and solver_passed and all(item['detected'] for item in negative)
    RUN.write(output/'negative-controls.json',negative)
    summary={'qualificationPassed':passed,'stageComparisons':comparisons,'negativeControlsDetected':sum(item['detected'] for item in negative),'externalSolverCompared':solver_passed,'framesCompared':len(frames[0]),'referenceSourceAndRuntimeDrift':[],'rawDesktopRenameMatches':False,'claim':'Bounded tabular amplitude authoring and static node-set support/nodal-force assignment. Ten exact desktop command-oracle checkpoints including exported curves and materialized mechanical state; raw reset/patch differences are retained; reference rename requires explicit public-command link repair. Twelve emitted all-node U1 frames match between desktop/browser external CalculiX solves. No general analysis or Abaqus solver qualification.'}
    RUN.write(output/'summary.json',summary);print(json.dumps(summary,indent=2));return 0 if passed else 1

if __name__=='__main__':raise SystemExit(main())
