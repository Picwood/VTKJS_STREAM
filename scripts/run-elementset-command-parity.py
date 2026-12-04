#!/usr/bin/env python3
"""Compare bounded element-set membership, rename, dependencies and unused removal with captured Prepomac."""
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
SPEC = importlib.util.spec_from_file_location("elementset_commands_runner", TRIAL / "scripts/run-web-parity.py")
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
    for project in ["tests/Parity.Probe/Parity.Probe.csproj", "Mustelem.Web/Mustelem.Web.csproj"]:
        RUN.execute([dotnet, "build", project, "-c", "Release", "--nologo", "-v:q"], TRIAL / "portable", output / (Path(project).stem + "-build.log"))
    probe = TRIAL / "portable/tests/Parity.Probe/bin/Release/net10.0/Parity.Probe.dll"
    fixture = TRIAL / "tests/parity/fixtures/two-cubes.inp"
    RUN.execute([dotnet, str(probe), "prepare-elementsets", str(fixture), str(output / "initial.pma")], TRIAL, output / "prepare.log")
    adapter = TRIAL / "tests/parity/reference_elementset_commands.py"
    command = [str(REPO / "macOS/PrePoMax/bin/Release/net10.0/PrePoMax.com"), "--noSettingsSave", "-f", str(fixture), "-u", "M_KG_S_C",
               "--script", str(adapter), "-g", "No", "-x", "Yes", "-w", str(output), "--report", str(output / "reference-run.json"), "--timeout", "90"]
    if shutil.which("xvfb-run"):
        command = ["xvfb-run", "-a", *command]
    files = [Path(__file__), adapter, TRIAL / "scripts/run-web-parity.py", TRIAL / "tests/parity/compare.py",
             TRIAL / "portable/tests/Parity.Probe/Program.cs", TRIAL / "prototypes/VtkJsStreaming/src/client/src/workspace.ts",
             TRIAL / "prototypes/VtkJsStreaming/src/client/workspace.html"]
    for folder in ["Mustelem.Application", "Mustelem.Persistence", "Mustelem.Web"]:
        files.extend((TRIAL / "portable" / folder).glob("*.cs"))
    RUN.write(output / "inputs.json", {"captureSha256": RUN.digest(baseline), "fixtureSha256": RUN.digest(fixture), "referenceInvocation": command,
                                      "implementationSha256": {str(path.relative_to(REPO)): RUN.digest(path) for path in sorted(set(files))},
                                      "webAssemblies": {path.name: RUN.digest(path) for path in (TRIAL / "portable/Mustelem.Web/bin/Release/net10.0").glob("*.dll")}})
    RUN.execute(command, REPO, output / "reference-process.log", dict(os.environ, MUSTELEM_PARITY_OUTPUT=str(output / "reference.json"), MUSTELEM_GPU="system"), timeout=110)
    report = json.loads((output / "reference-run.json").read_text())
    if report["exitCode"] != 0 or report["exitStatus"] != "Ok" or report["invocation"]["settingsSaved"]:
        raise RuntimeError("Reference report/settings-preservation contract failed.")
    if "TEST PASSED: bounded element-set commands reference" not in (output / "reference-process.log").read_text():
        raise RuntimeError("Reference adapter did not finish.")
    reference = json.loads((output / "reference.json").read_text())
    with socket.socket() as port_probe:
        port_probe.bind(("127.0.0.1", 0))
        port = port_probe.getsockname()[1]
    stages, receipts, refused = [], [], []
    with (output / "web-host.log").open("wb") as log:
        process = subprocess.Popen(["bash", "scripts/start-web-workspace.sh"], cwd=TRIAL, env=dict(os.environ, MUSTELEM_WEB_PORT=str(port)), stdout=log, stderr=subprocess.STDOUT)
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
                RUN.execute([dotnet, str(probe), "read-elementsets", str(project), str(target)], TRIAL, output / f"read-{index}.log")
                stages.append(json.loads(target.read_text()))

            def submit(kind, **fields):
                request = dict(fields, operationId=str(uuid.uuid4()), expectedRevision=web.revision)
                reply = json.loads(web.call("/api/workspace/commands/elementset/" + kind, request))
                receipts.append(reply["receipt"])
                web.describe()
                return reply["receipt"]

            def rejected_create(**fields):
                before = web.call("/api/workspace/download/project")
                revision = web.revision
                web.call("/api/workspace/commands/elementset/create", dict(fields, operationId=str(uuid.uuid4()), expectedRevision=revision), expected=400)
                if before != web.call("/api/workspace/download/project") or revision != web.describe()["revision"]:
                    raise RuntimeError("Rejected element-set operation changed state.")

            state = web.describe()
            parts_id = next(item["id"] for item in state["elementSetIdentities"] if item["name"] == "ES_PARTS")
            material_id = state["materialIdentities"][0]["id"]
            created = submit("create", name="ES_CASE", elementIds="1,2")
            set_id = created["elementSetId"]
            snapshot(0)
            for name in reference["refusedNames"]:
                rejected_create(name=name, elementIds="1")
                refused.append(name)
            before = web.call("/api/workspace/download/project")
            revision = web.revision
            web.call("/api/workspace/commands/elementset/update", {"operationId": str(uuid.uuid4()), "expectedRevision": revision,
                     "elementSetId": set_id, "elementIds": "999999"}, expected=400)
            if before != web.call("/api/workspace/download/project") or revision != web.describe()["revision"]:
                raise RuntimeError("Rejected membership changed the project.")
            submit("update", elementSetId=set_id, elementIds="2")
            snapshot(1)
            web.call("/api/workspace/commands/section/create", {"operationId": str(uuid.uuid4()), "expectedRevision": web.revision,
                     "name": "COMPARE", "materialId": material_id, "regionType": "ElementSetName", "region": "ES_CASE"})
            web.describe()
            snapshot(2)
            submit("update", elementSetId=set_id, newName="ES_RENAMED")
            snapshot(3)
            submit("update", elementSetId=set_id, elementIds="1")
            snapshot(4)
            spare = submit("create", name="ES_SPARE", elementIds="2")
            snapshot(5)
            submit("remove", elementSetId=spare["elementSetId"])
            snapshot(6)
            recreated = submit("create", name="ES_SPARE", elementIds="1,2")
            snapshot(7)
            submit("update", elementSetId=parts_id, newName="ES_PARTS_RENAMED")
            snapshot(8)
            if recreated["elementSetId"] == spare["elementSetId"] or not any(item["id"] == set_id for item in web.describe()["elementSetIdentities"]):
                raise RuntimeError("Recreation reused a deleted ID or rename lost an identity.")
        finally:
            process.terminate()
            try:
                process.wait(timeout=20)
            except subprocess.TimeoutExpired:
                process.kill()
                process.wait()
    verify_reference()
    candidate = {"stages": stages, "unknownElementRefused": True, "refusedNames": refused}
    differences = RUN.COMPARE.differences(reference, candidate)
    definitions = RUN.COMPARE.differences([stage["elementSets"] for stage in reference["stages"]], [stage["elementSets"] for stage in stages])
    expected_web = copy.deepcopy(reference)
    known = []
    for index in range(3, 9):
        elements = next(item["elements"] for item in reference["stages"][index]["elementSets"] if item["name"] == "ES_RENAMED")
        expected_web["stages"][index]["sections"][0].update(region="ES_RENAMED", elements=elements)
        known.extend([
            {"path": f"$.stages[{index}].sections[0].region", "reference": "ES_CASE", "candidate": "ES_RENAMED"},
            {"path": f"$.stages[{index}].sections[0].elements", "reference": None, "candidate": elements},
        ])
    unexpected = [item for item in differences if item not in known]
    policy_differences = RUN.COMPARE.differences(expected_web, candidate)
    negative = []
    for name, mutate in [
        ("wrong-membership", lambda value: value["stages"][1]["elementSets"][1]["elements"].__setitem__(0, 1)),
        ("dangling-section", lambda value: value["stages"][3]["sections"][0].update(region="ES_CASE")),
        ("wrong-recreated-membership", lambda value: value["stages"][7]["elementSets"][2]["elements"].__setitem__(0, 2)),
        ("wrong-binding-kind", lambda value: value["stages"][8]["elementSets"][0].update(createdFromParts=True)),
    ]:
        altered = copy.deepcopy(candidate)
        mutate(altered)
        found = RUN.COMPARE.differences(expected_web, altered)
        negative.append({"case": name, "detected": bool(found), "differences": found})
    RUN.write(output / "web.json", candidate)
    RUN.write(output / "comparison.json", {"passed": not differences, "differences": differences})
    RUN.write(output / "definition-comparison.json", {"passed": not definitions, "differences": definitions})
    RUN.write(output / "reference-policy.json", {"passed": not policy_differences, "differences": policy_differences,
              "policy": "Renamed sets remain the target of their section references. Raw desktop differences remain in comparison.json."})
    RUN.write(output / "receipts.json", receipts)
    RUN.write(output / "negative-controls.json", negative)
    passed = not definitions and not policy_differences and not unexpected and all(item["detected"] for item in negative)
    summary = {"schema": "prepomac.elementset-commands-evidence/1", "qualificationPassed": passed,
               "rawExactParityPassed": not differences, "definitionParityPassed": not definitions, "referenceIntegrityPassed": not policy_differences,
               "referenceDeviations": differences, "unexpectedDifferences": unexpected,
               "definitionCheckpoints": len(stages), "negativeControlsDetected": sum(item["detected"] for item in negative),
               "refusedNames": refused, "unknownElementRefused": True, "recreatedIdIsNew": True, "referenceSourceAndRuntimeDrift": [],
               "claim": "Bounded explicit element sets, reference-preserving rename/membership and unused removal/recreation. Surface-backed membership and opaque regions remain guarded; full M01 and source-script parity remain open."}
    RUN.write(output / "summary.json", summary)
    print(json.dumps(summary, indent=2))
    return 0 if passed else 1


if __name__ == "__main__":
    raise SystemExit(main())
