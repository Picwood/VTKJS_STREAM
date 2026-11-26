#!/usr/bin/env python3
"""Compare bounded node-set membership, rename, dependencies and unused removal with captured Prepomac."""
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
import uuid

TRIAL = Path(__file__).resolve().parents[1]
REPO = TRIAL.parents[2]
SPEC = importlib.util.spec_from_file_location("nodeset_commands_runner", TRIAL / "scripts/run-web-parity.py")
RUN = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(RUN)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--baseline", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    output = args.output.resolve()
    output.mkdir(parents=True, exist_ok=False)
    baseline = args.baseline.resolve()
    capture = json.loads(baseline.read_text())

    def verify_reference():
        for item in capture["sources"] + capture["referenceBinaries"]:
            if RUN.digest(REPO / item["path"]) != item["sha256"]:
                raise RuntimeError("Reference source/runtime drift: " + item["path"])

    verify_reference()
    dotnet = shutil.which("dotnet")
    if not dotnet:
        raise RuntimeError("The .NET SDK is required.")
    for project in ["tests/Parity.Probe/Parity.Probe.csproj", "PrePoMax.Web/PrePoMax.Web.csproj"]:
        RUN.execute([dotnet, "build", project, "-c", "Release", "--nologo", "-v:q"], TRIAL / "portable", output / (Path(project).stem + "-build.log"))
    probe = TRIAL / "portable/tests/Parity.Probe/bin/Release/net10.0/Parity.Probe.dll"
    fixture = TRIAL / "tests/parity/fixtures/cube-mesh.inp"
    RUN.execute([dotnet, str(probe), "prepare", str(fixture), str(output / "initial.pma")], TRIAL, output / "prepare.log")
    adapter = TRIAL / "tests/parity/reference_nodeset_commands.py"
    command = [str(REPO / "macOS/PrePoMax/bin/Release/net10.0/PrePoMax.com"), "--noSettingsSave", "-f", str(fixture), "-u", "M_KG_S_C",
               "--script", str(adapter), "-g", "No", "-x", "Yes", "-w", str(output), "--report", str(output / "reference-run.json"), "--timeout", "90"]
    if shutil.which("xvfb-run"):
        command = ["xvfb-run", "-a", *command]
    files = [Path(__file__), adapter, TRIAL / "scripts/run-web-parity.py", TRIAL / "tests/parity/compare.py",
             TRIAL / "portable/tests/Parity.Probe/Program.cs", TRIAL / "prototypes/VtkJsStreaming/src/client/src/workspace.ts",
             TRIAL / "prototypes/VtkJsStreaming/src/client/workspace.html"]
    for folder in ["PrePoMax.Application", "PrePoMax.Persistence", "PrePoMax.Web"]:
        files.extend((TRIAL / "portable" / folder).glob("*.cs"))
    RUN.write(output / "inputs.json", {"captureSha256": RUN.digest(baseline), "fixtureSha256": RUN.digest(fixture), "referenceInvocation": command,
                                      "implementationSha256": {str(path.relative_to(REPO)): RUN.digest(path) for path in sorted(set(files))},
                                      "webAssemblies": {path.name: RUN.digest(path) for path in (TRIAL / "portable/PrePoMax.Web/bin/Release/net10.0").glob("*.dll")}})
    RUN.execute(command, REPO, output / "reference-process.log", dict(os.environ, PREPOMAX_PARITY_OUTPUT=str(output / "reference.json"), PREPOMAX_GPU="system"), timeout=110)
    report = json.loads((output / "reference-run.json").read_text())
    if report["exitCode"] != 0 or report["exitStatus"] != "Ok" or report["invocation"]["settingsSaved"]:
        raise RuntimeError("Reference report/settings-preservation contract failed.")
    if "TEST PASSED: bounded node-set commands reference" not in (output / "reference-process.log").read_text():
        raise RuntimeError("Reference adapter did not finish.")
    reference = json.loads((output / "reference.json").read_text())
    with socket.socket() as port_probe:
        port_probe.bind(("127.0.0.1", 0))
        port = port_probe.getsockname()[1]
    stages, receipts, refused = [], [], []
    with (output / "web-host.log").open("wb") as log:
        process = subprocess.Popen(["bash", "scripts/start-web-workspace.sh"], cwd=TRIAL, env=dict(os.environ, PREPOMAX_WEB_PORT=str(port)), stdout=log, stderr=subprocess.STDOUT)
        try:
            web = RUN.Web(f"http://localhost:{port}")
            deadline = time.monotonic() + 30
            while True:
                try:
                    web.call("/workspace.html")
                    break
                except (urllib.error.URLError, ConnectionError):
                    if process.poll() is not None or time.monotonic() > deadline:
                        raise RuntimeError("Web host not ready; inspect web-host.log.")
                    time.sleep(.1)
            web.call("/api/workspace", b"", expected=204)
            web.call("/api/workspace/import", (output / "initial.pma").read_bytes(), headers={"X-File-Extension": ".pma"})
            web.describe()

            def snapshot(index):
                project = output / f"web-stage-{index}.pma"
                project.write_bytes(web.call("/api/workspace/download/project"))
                target = output / f"web-stage-{index}.json"
                RUN.execute([dotnet, str(probe), "read-nodesets", str(project), str(target)], TRIAL, output / f"read-{index}.log")
                stages.append(json.loads(target.read_text()))

            def submit(kind, **fields):
                request = dict(fields, operationId=str(uuid.uuid4()), expectedRevision=web.revision)
                reply = json.loads(web.call("/api/workspace/commands/nodeset/" + kind, request))
                receipts.append(reply["receipt"])
                web.describe()
                return reply["receipt"]

            def rejected_create(**fields):
                before = web.call("/api/workspace/download/project")
                revision = web.revision
                web.call("/api/workspace/commands/nodeset/create", dict(fields, operationId=str(uuid.uuid4()), expectedRevision=revision), expected=400)
                if before != web.call("/api/workspace/download/project") or revision != web.describe()["revision"]:
                    raise RuntimeError("Rejected node-set operation changed state.")

            created = submit("create", name="NS_CASE", nodeIds="1,3")
            set_id = created["nodeSetId"]
            snapshot(0)
            for name in reference["refusedNames"]:
                rejected_create(name=name, nodeIds="1")
                refused.append(name)
            before = web.call("/api/workspace/download/project")
            revision = web.revision
            web.call("/api/workspace/commands/nodeset/update", {"operationId": str(uuid.uuid4()), "expectedRevision": revision,
                     "nodeSetId": set_id, "nodeIds": "999999"}, expected=400)
            if before != web.call("/api/workspace/download/project") or revision != web.describe()["revision"]:
                raise RuntimeError("Rejected membership changed the project.")
            submit("update", nodeSetId=set_id, nodeIds="2,4")
            snapshot(1)
            web.call("/api/workspace/edit", {"action": "support-add", "name": "Hold", "step": "load-1", "region": "NS_CASE"})
            web.describe()
            web.call("/api/workspace/edit", {"action": "force-add", "name": "Pull", "step": "load-1", "region": "NS_CASE", "f1": 1, "f2": 0, "f3": 0})
            web.describe()
            snapshot(2)
            submit("update", nodeSetId=set_id, newName="NS_RENAMED")
            snapshot(3)
            submit("update", nodeSetId=set_id, nodeIds="1,8")
            snapshot(4)
            spare = submit("create", name="NS_SPARE", nodeIds="5,6")
            snapshot(5)
            submit("remove", nodeSetId=spare["nodeSetId"])
            snapshot(6)
            recreated = submit("create", name="NS_SPARE", nodeIds="7,8")
            snapshot(7)
            if recreated["nodeSetId"] == spare["nodeSetId"] or not any(item["id"] == set_id for item in web.describe()["nodeSetIdentities"]):
                raise RuntimeError("Recreation reused an old ID or rename lost entity identity.")
        finally:
            process.terminate()
            try:
                process.wait(timeout=20)
            except subprocess.TimeoutExpired:
                process.kill()
                process.wait()
    verify_reference()
    candidate = {"stages": stages, "unknownNodeRefused": True, "refusedNames": refused}
    differences = RUN.COMPARE.differences(reference, candidate)
    definitions = RUN.COMPARE.differences([stage["nodeSets"] for stage in reference["stages"]], [stage["nodeSets"] for stage in stages])
    expected_web = copy.deepcopy(reference)
    known = []
    for index in range(3, 8):
        nodes = next(item["nodes"] for item in reference["stages"][index]["nodeSets"] if item["name"] == "NS_RENAMED")
        for kind in ["supports", "forces"]:
            expected_web["stages"][index][kind][0].update(region="NS_RENAMED", nodes=nodes)
            known.extend([
                {"path": f"$.stages[{index}].{kind}[0].region", "reference": "NS_CASE", "candidate": "NS_RENAMED"},
                {"path": f"$.stages[{index}].{kind}[0].nodes", "reference": None, "candidate": nodes},
            ])
    unexpected = [item for item in differences if item not in known]
    policy_differences = RUN.COMPARE.differences(expected_web, candidate)
    negative = []
    for name, mutate in [
        ("wrong-membership", lambda value: value["stages"][1]["nodeSets"][0]["nodes"].__setitem__(0, 1)),
        ("dangling-support", lambda value: value["stages"][3]["supports"][0].update(region="NS_CASE")),
        ("dangling-force", lambda value: value["stages"][3]["forces"][0].update(region="NS_CASE")),
        ("wrong-recreated-membership", lambda value: value["stages"][7]["nodeSets"][1]["nodes"].__setitem__(0, 1)),
    ]:
        altered = copy.deepcopy(candidate)
        mutate(altered)
        found = RUN.COMPARE.differences(expected_web, altered)
        negative.append({"case": name, "detected": bool(found), "differences": found})
    RUN.write(output / "web.json", candidate)
    RUN.write(output / "comparison.json", {"passed": not differences, "differences": differences})
    RUN.write(output / "definition-comparison.json", {"passed": not definitions, "differences": definitions})
    RUN.write(output / "reference-policy.json", {"passed": not policy_differences, "differences": policy_differences,
              "policy": "Renamed sets remain the target of their support/force references. Raw desktop differences remain in comparison.json."})
    RUN.write(output / "receipts.json", receipts)
    RUN.write(output / "negative-controls.json", negative)
    passed = not definitions and not policy_differences and not unexpected and all(item["detected"] for item in negative)
    summary = {"schema": "prepomac.nodeset-commands-evidence/1", "qualificationPassed": passed,
               "rawExactParityPassed": not differences, "definitionParityPassed": not definitions, "referenceIntegrityPassed": not policy_differences,
               "referenceDeviations": differences, "unexpectedDifferences": unexpected,
               "definitionCheckpoints": len(stages), "negativeControlsDetected": sum(item["detected"] for item in negative),
               "refusedNames": refused, "unknownNodeRefused": True, "recreatedIdIsNew": True, "referenceSourceAndRuntimeDrift": [],
               "claim": "Bounded explicit node sets, reference-preserving rename/membership and unused removal/recreation. Derived-surface membership and opaque regions remain guarded; full M01 and source-script parity remain open."}
    RUN.write(output / "summary.json", summary)
    print(json.dumps(summary, indent=2))
    return 0 if passed else 1


if __name__ == "__main__":
    raise SystemExit(main())
