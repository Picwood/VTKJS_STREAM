#!/usr/bin/env python3
"""Compare bounded solid-section create/rename/remove/recreate states with a captured Prepomac runtime."""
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
import urllib.request
import uuid

TRIAL = Path(__file__).resolve().parents[1]
REPO = TRIAL.parents[2]
SPEC = importlib.util.spec_from_file_location("section_lifecycle_runner", TRIAL / "scripts/run-web-parity.py")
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
    fixture = TRIAL / "tests/parity/fixtures/cube-mesh.inp"
    RUN.execute([dotnet, str(probe), "prepare", str(fixture), str(output / "initial.pma")], TRIAL, output / "prepare.log")
    adapter = TRIAL / "tests/parity/reference_section_lifecycle.py"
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
    if "TEST PASSED: bounded section lifecycle reference" not in (output / "reference-process.log").read_text():
        raise RuntimeError("Reference adapter did not finish.")
    reference = json.loads((output / "reference.json").read_text())
    with socket.socket() as port_probe:
        port_probe.bind(("127.0.0.1", 0))
        port = port_probe.getsockname()[1]
    stages, receipts = [], []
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

            def snapshot():
                index = len(stages)
                project = output / f"web-stage-{index}.pma"
                project.write_bytes(web.call("/api/workspace/download/project"))
                target = output / f"web-stage-{index}.json"
                RUN.execute([dotnet, str(probe), "read-sections", str(project), str(target)], TRIAL, output / f"read-{index}.log")
                stages.append(json.loads(target.read_text()))

            def submit(path, **fields):
                request = dict(fields, operationId=str(uuid.uuid4()), expectedRevision=web.revision)
                reply = json.loads(web.call("/api/workspace/commands/" + path, request))
                receipts.append(reply["receipt"])
                web.describe()
                return reply["receipt"]

            def refused(path, **fields):
                """True when the web rejects the request and leaves the project and revision unchanged."""
                before = web.call("/api/workspace/download/project")
                revision = web.revision
                body = json.dumps(dict(fields, operationId=str(uuid.uuid4()), expectedRevision=revision)).encode()
                request = urllib.request.Request(web.base + "/api/workspace/commands/" + path, data=body, method="POST", headers={
                    "X-Workspace-Request": "1", "If-Match": str(revision), "Content-Type": "application/json"})
                try:
                    with web.client.open(request, timeout=45):
                        accepted = True
                except urllib.error.HTTPError as error:
                    if error.code not in (400, 409):
                        raise
                    accepted = False
                current = web.describe()["revision"]
                unchanged = before == web.call("/api/workspace/download/project") and revision == current
                if not accepted and not unchanged:
                    raise RuntimeError("A rejected web section command changed state.")
                return not accepted

            elastic = web.describe()["materialIdentities"][0]["id"]
            other = submit("material/create", name="OTHER", youngsModulus=700, poissonsRatio=.2)["materialId"]
            state = web.describe()
            original = state["sections"][0]
            region = next(item for item in state["sectionRegions"] if item["regionType"] == "PartName")
            target = {"regionType": region["regionType"], "region": region["name"]}
            snapshot()
            created = submit("section/create", name="override", materialId=other, **target)
            section_id = created["sectionId"]
            snapshot()
            create_names = {name: refused("section/create", name=name, materialId=other, **target) for name in reference["refusedCreateNames"]}
            missing_material = refused("section/create", name="unassigned", materialId=str(uuid.uuid4()), **target)
            submit("section/rename", sectionId=section_id, newName="renamed")
            snapshot()
            rename_names = {name: refused("section/rename", sectionId=section_id, newName=name) for name in reference["refusedRenameNames"]}
            submit("section/rename", sectionId=section_id, newName="RENAMED")
            snapshot()
            deactivation_refused = refused("section/active", sectionId=section_id, active=False)
            if not deactivation_refused:
                # The web accepted it. Undo so the remaining checkpoints stay comparable.
                web.call("/api/workspace/undo", b"")
                web.describe()
            submit("section/remove", sectionId=section_id)
            snapshot()
            recreated = submit("section/create", name="override", materialId=elastic, **target)
            snapshot()
            ids = [item["id"] for item in web.describe()["sectionIdentities"]]
            if recreated["sectionId"] == section_id or ids[0] != original["id"]:
                raise RuntimeError("Recreation reused a deleted ID or changed an unrelated ID.")
        finally:
            process.terminate()
            try:
                process.wait(timeout=20)
            except subprocess.TimeoutExpired:
                process.kill()
                process.wait()
    verify_reference()
    candidate = {"stages": stages, "refusedCreateNames": create_names, "refusedRenameNames": rename_names,
                 "missingMaterialRefused": missing_material, "deactivationRefused": deactivation_refused}
    raw = RUN.COMPARE.differences(reference, candidate)
    # Known, reported deviation: Prepomac has no section activation; the web command exists.
    deviations = [item for item in raw if "deactivationRefused" in json.dumps(item)]
    differences = [item for item in raw if item not in deviations]
    negative = []
    for name, mutate in [
        ("wrong-created-material", lambda value: value["stages"][1]["sections"][1].update(material="ELASTIC")),
        ("wrong-created-elements", lambda value: value["stages"][1]["sections"][1].update(elements=[2])),
        ("rename-not-applied", lambda value: value["stages"][2]["sections"][1].update(name="override")),
        ("removed-wrong-section", lambda value: value["stages"][4]["sections"][0].update(name="RENAMED")),
        ("accepted-refused-name", lambda value: value["refusedCreateNames"].update({"Bad#": False})),
        ("section-left-inactive", lambda value: value["stages"][3]["sections"][1].update(active=False)),
    ]:
        altered = copy.deepcopy(candidate)
        mutate(altered)
        found = [item for item in RUN.COMPARE.differences(reference, altered) if item not in deviations]
        negative.append({"case": name, "detected": bool(found), "differences": found})
    RUN.write(output / "web.json", candidate)
    RUN.write(output / "comparison.json", {"passed": not differences, "differences": differences, "rawDifferences": raw, "reportedDeviations": deviations})
    RUN.write(output / "receipts.json", receipts)
    RUN.write(output / "negative-controls.json", negative)
    summary = {"schema": "prepomac.section-lifecycle-evidence/1", "passed": not differences and all(item["detected"] for item in negative),
               "exactCheckpoints": len(stages), "negativeControlsDetected": sum(item["detected"] for item in negative),
               "refusedCreateNames": create_names, "refusedRenameNames": rename_names, "missingMaterialRefused": missing_material,
               "reportedDeviations": deviations, "recreatedIdIsNew": True, "referenceSourceAndRuntimeDrift": [],
               "claim": "Bounded solid-section create on a part, rename, case-only rename, removal and recreation. Section activation is a web-only command and is reported as a deviation, not parity. Region change, duplication, other section types and full source scripts are open."}
    RUN.write(output / "summary.json", summary)
    print(json.dumps(summary, indent=2))
    return 0 if summary["passed"] else 1


if __name__ == "__main__":
    raise SystemExit(main())
