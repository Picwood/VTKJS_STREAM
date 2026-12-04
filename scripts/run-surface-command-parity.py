#!/usr/bin/env python3
"""Compare bounded solid-surface membership, rename, dependencies and unused removal with captured Prepomac."""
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
SPEC = importlib.util.spec_from_file_location("surface_commands_runner", TRIAL / "scripts/run-web-parity.py")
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
    RUN.execute([dotnet, str(probe), "prepare", str(fixture), str(output / "initial.pma")], TRIAL, output / "prepare.log")
    adapter = TRIAL / "tests/parity/reference_surface_commands.py"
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
    if "TEST PASSED: bounded surface commands reference" not in (output / "reference-process.log").read_text():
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
                RUN.execute([dotnet, str(probe), "read-surfaces", str(project), str(target)], TRIAL, output / f"read-{index}.log")
                stages.append(json.loads(target.read_text()))

            def submit(kind, **fields):
                request = dict(fields, operationId=str(uuid.uuid4()), expectedRevision=web.revision)
                reply = json.loads(web.call("/api/workspace/commands/surface/" + kind, request))
                receipts.append(reply["receipt"])
                web.describe()
                return reply["receipt"]

            def rejected_create(**fields):
                before = web.call("/api/workspace/download/project")
                revision = web.revision
                web.call("/api/workspace/commands/surface/create", dict(fields, operationId=str(uuid.uuid4()), expectedRevision=revision), expected=400)
                if before != web.call("/api/workspace/download/project") or revision != web.describe()["revision"]:
                    raise RuntimeError("Rejected surface operation changed state.")

            created = submit("create", name="SU_CASE", faceIds="10,11")
            surface_id = created["surfaceId"]
            snapshot(0)
            for name in reference["refusedNames"]:
                rejected_create(name=name, faceIds="10")
                refused.append(name)
            before = web.call("/api/workspace/download/project")
            revision = web.revision
            web.call("/api/workspace/commands/surface/update", {"operationId": str(uuid.uuid4()), "expectedRevision": revision,
                     "surfaceId": surface_id, "faceIds": "9999990"}, expected=400)
            if before != web.call("/api/workspace/download/project") or revision != web.describe()["revision"]:
                raise RuntimeError("Rejected face membership changed state.")
            submit("update", surfaceId=surface_id, faceIds="12")
            snapshot(1)
            # Existing domain load creation establishes the dependent-load precondition.
            # This is not a claim that the browser offers traction creation yet.
            load_source = output / "load-source.pma"
            load_source.write_bytes(web.call("/api/workspace/download/project"))
            load_target = output / "with-traction.pma"
            RUN.execute([dotnet, str(probe), "attach-surface-traction", str(load_source), str(load_target)], TRIAL, output / "attach-traction.log")
            web.call("/api/workspace/import", load_target.read_bytes(), headers={"X-File-Extension": ".pma"})
            web.describe()
            snapshot(2)
            submit("update", surfaceId=surface_id, newName="SU_RENAMED")
            snapshot(3)
            submit("update", surfaceId=surface_id, faceIds="13")
            snapshot(4)
            spare = submit("create", name="SU_SPARE", faceIds="14")
            snapshot(5)
            submit("remove", surfaceId=spare["surfaceId"])
            snapshot(6)
            recreated = submit("create", name="SU_SPARE", faceIds="10,15")
            snapshot(7)
            if recreated["surfaceId"] == spare["surfaceId"] or not any(item["id"] == surface_id for item in web.describe()["surfaceIdentities"]):
                raise RuntimeError("Recreation reused a deleted ID or rename lost an identity.")
        finally:
            process.terminate()
            try:
                process.wait(timeout=20)
            except subprocess.TimeoutExpired:
                process.kill()
                process.wait()
    verify_reference()
    candidate = {"stages": stages, "unknownFaceRefused": True, "refusedNames": refused}
    differences = RUN.COMPARE.differences(reference, candidate)
    definitions = RUN.COMPARE.differences([stage["surfaces"] for stage in reference["stages"]], [stage["surfaces"] for stage in stages])
    expected_web = reference
    unexpected = differences
    policy_differences = differences
    negative = []
    for name, mutate in [
        ("wrong-faces", lambda value: value["stages"][1]["surfaces"][0]["faces"].__setitem__(0, 10)),
        ("dangling-traction", lambda value: value["stages"][3]["forces"][0].update(region="SU_CASE")),
        ("wrong-recreated-faces", lambda value: value["stages"][7]["surfaces"][1]["faces"].__setitem__(0, 11)),
        ("wrong-area", lambda value: value["stages"][0]["surfaces"][0].update(area=0)),
    ]:
        altered = copy.deepcopy(candidate)
        mutate(altered)
        found = RUN.COMPARE.differences(expected_web, altered)
        negative.append({"case": name, "detected": bool(found), "differences": found})
    RUN.write(output / "web.json", candidate)
    RUN.write(output / "comparison.json", {"passed": not differences, "differences": differences})
    RUN.write(output / "definition-comparison.json", {"passed": not definitions, "differences": definitions})
    RUN.write(output / "reference-policy.json", {"passed": not policy_differences, "differences": policy_differences,
              "policy": "Renamed surfaces remain the target of dependent loads. Raw desktop differences remain in comparison.json."})
    RUN.write(output / "receipts.json", receipts)
    RUN.write(output / "negative-controls.json", negative)
    passed = not differences and not definitions and not policy_differences and not unexpected and all(item["detected"] for item in negative)
    summary = {"schema": "prepomac.surface-commands-evidence/1", "qualificationPassed": passed,
               "rawExactParityPassed": not differences, "definitionParityPassed": not definitions, "referenceIntegrityPassed": not policy_differences,
               "referenceDeviations": differences, "unexpectedDifferences": unexpected,
               "definitionCheckpoints": len(stages), "negativeControlsDetected": sum(item["detected"] for item in negative),
               "refusedNames": refused, "unknownFaceRefused": True, "recreatedIdIsNew": True, "referenceSourceAndRuntimeDrift": [],
               "claim": "Bounded explicit solid surfaces, reference-preserving rename/membership and unused removal/recreation. Traction precondition is prepared by the domain service. Full M01 and source-script parity remain open."}
    RUN.write(output / "summary.json", summary)
    print(json.dumps(summary, indent=2))
    return 0 if passed else 1


if __name__ == "__main__":
    raise SystemExit(main())
