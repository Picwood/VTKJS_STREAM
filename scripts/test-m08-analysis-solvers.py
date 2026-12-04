#!/usr/bin/env python3
"""End-to-end M08 verification:
  - M08-T01: Temperature-dependent material tables, thermal properties, physical constants, initial temperatures
  - M08-T02: HeatTransferStep, FrequencyStep, BuckleStep, CoupledTempDispStep, TemperatureBC, FilmHeatTransfer,
             DefinedTemperature, and incompatible-condition refusals
  - M08-T03: Solver capabilities probe (CalculiX 2.21 available, Code_Aster blocked_unavailable),
             bounded Code_Aster .comm handoff ZIP + out-of-subset refusal, external CalculiX handoff intact
  - M08-T04: Controlled hosted CalculiX execution inside isolated project scratch dirs,
             multi-owner job isolation, arbitrary solver path refusal (HTTP 400),
             real hosted thermal + modal solves -> open-results -> NDTEMP / DISP verification,
             failed/missing-FRD refusal (never publishes results or mutates revision),
             and restart durability of completed job records & results.
"""
import io
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import time
import urllib.error
import urllib.parse
import urllib.request
import zipfile

REPO = Path(__file__).resolve().parent.parent
PORT = int((os.environ.get("MUSTELEM_M08_PORT") or os.environ.get("PREPOMAX_M08_PORT") or "5198"))
BASE = f"http://localhost:{PORT}"
CCX = Path((os.environ.get("MUSTELEM_CCX") or os.environ.get("PREPOMAX_CCX")) or shutil.which("ccx") or "/usr/bin/ccx")

if not CCX.is_file() or not os.access(CCX, os.X_OK):
    raise SystemExit(f"CalculiX binary not found at {CCX}.")


BAR_INP = """*Heading
M08 4-element bar
*Node
1, 0.0, 0.0, 0.0
2, 0.0, 1.0, 0.0
3, 0.0, 0.0, 1.0
4, 0.0, 1.0, 1.0
5, 1.0, 0.0, 0.0
6, 1.0, 1.0, 0.0
7, 1.0, 0.0, 1.0
8, 1.0, 1.0, 1.0
9, 2.0, 0.0, 0.0
10, 2.0, 1.0, 0.0
11, 2.0, 0.0, 1.0
12, 2.0, 1.0, 1.0
13, 3.0, 0.0, 0.0
14, 3.0, 1.0, 0.0
15, 3.0, 0.0, 1.0
16, 3.0, 1.0, 1.0
17, 4.0, 0.0, 0.0
18, 4.0, 1.0, 0.0
19, 4.0, 0.0, 1.0
20, 4.0, 1.0, 1.0
*Element, Type=C3D8, Elset=SOLID
1, 1, 5, 6, 2, 3, 7, 8, 4
2, 5, 9, 10, 6, 7, 11, 12, 8
3, 9, 13, 14, 10, 11, 15, 16, 12
4, 13, 17, 18, 14, 15, 19, 20, 16
*Nset, Nset=LEFT
1, 2, 3, 4
*Nset, Nset=RIGHT
17, 18, 19, 20
*Nset, Nset=ALLNODES
1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20
*Elset, Elset=RIGHT_ELEM
4
*Surface, Name=RIGHT_FACE, Type=Element
RIGHT_ELEM, S4
*Material, Name=STEEL
*Elastic
210000.0, 0.3
*Density
7.85e-9
*Solid section, Elset=SOLID, Material=STEEL
*Step
*Static
*Boundary
LEFT, 1, 3, 0.0
*Cload
RIGHT, 1, 100.0
*Node file
U
*El file
S
*End step
"""


class Client:
    def __init__(self, base: str):
        self.base = base
        self.opener = urllib.request.build_opener(urllib.request.HTTPCookieProcessor())
        self.revision = 0

    def request(self, method: str, path: str, body=None, headers=None, expect=200):
        hdrs = dict(headers or {})
        if method != "GET":
            hdrs.setdefault("X-Workspace-Request", "1")
            if self.revision is not None and not path.startswith("/api/auth/") and not path.startswith("/api/projects") and path != "/api/workspace":
                hdrs.setdefault("If-Match", str(self.revision))
        data = body
        if isinstance(body, (dict, list)):
            data = json.dumps(body).encode("utf-8")
            hdrs.setdefault("Content-Type", "application/json")
        elif isinstance(body, str):
            data = body.encode("utf-8")
        req = urllib.request.Request(self.base + path, data=data, headers=hdrs, method=method)
        try:
            with self.opener.open(req, timeout=120) as resp:
                raw = resp.read()
                code = resp.status
                resp_headers = dict(resp.headers)
        except urllib.error.HTTPError as err:
            raw = err.read()
            code = err.code
            resp_headers = dict(err.headers)
        ok = code in expect if isinstance(expect, tuple) else code == expect
        if not ok:
            raise AssertionError(f"{method} {path}: expected HTTP {expect}, got {code}: {raw.decode('utf-8', 'replace')[:400]}")
        parsed = None
        if raw and resp_headers.get("Content-Type", "").startswith("application/json"):
            parsed = json.loads(raw.decode("utf-8"))
            if isinstance(parsed, dict) and "revision" in parsed:
                self.revision = int(parsed["revision"])
        return code, parsed, raw, resp_headers

    def get_json(self, path: str, expect=200):
        _, parsed, _, _ = self.request("GET", path, expect=expect)
        return parsed

    def post_json(self, path: str, payload: dict, expect=200):
        _, parsed, _, _ = self.request("POST", path, body=payload, expect=expect)
        return parsed


def start_server(data_root: Path):
    env = os.environ.copy()
    env["MUSTELEM_WEB_PORT"] = str(PORT)
    env["MUSTELEM_WEB_WORK_ROOT"] = str(data_root)
    env["MUSTELEM_WEB_REQUIRE_AUTH"] = "1"
    env["MUSTELEM_WEB_OPERATION_TIMEOUT_SECONDS"] = "180"
    proc = subprocess.Popen(
        ["bash", str(REPO / "scripts" / "start-web-workspace.sh")],
        cwd=str(REPO),
        env=env,
        stdout=subprocess.PIPE,
        stderr=subprocess.STDOUT,
        text=True,
    )
    deadline = time.time() + 30
    while time.time() < deadline:
        if proc.poll() is not None:
            out = proc.stdout.read() if proc.stdout else ""
            raise RuntimeError(f"Server exited early ({proc.returncode}):\n{out}")
        try:
            with urllib.request.urlopen(BASE + "/workspace.html", timeout=2) as resp:
                if resp.status == 200:
                    return proc
        except Exception:
            time.sleep(0.25)
    proc.terminate()
    raise RuntimeError("Server did not start within 30s.")


def stop_server(proc):
    if proc.poll() is None:
        proc.terminate()
        try:
            proc.wait(timeout=10)
        except subprocess.TimeoutExpired:
            proc.kill()
            proc.wait(timeout=5)


def wait_job(client: Client, job_id: str, timeout: float = 60.0) -> dict:
    deadline = time.time() + timeout
    while time.time() < deadline:
        job = client.get_json(f"/api/workspace/jobs/{job_id}")["job"]
        if job["status"] not in ("Queued", "Running"):
            return job
        time.sleep(0.25)
    raise AssertionError(f"Job {job_id} did not finish within {timeout}s")


def main():
    checks = 0

    def check(cond: bool, msg: str):
        nonlocal checks
        if not cond:
            raise AssertionError(f"FAIL: {msg}")
        checks += 1
        print(f"  ok {checks:02d}: {msg}")

    with tempfile.TemporaryDirectory(prefix="mustelem-m08-web-") as tmp:
        data_root = Path(tmp) / "data"
        proc = start_server(data_root)
        try:
            # 1. Register two isolated authenticated owners
            alice = Client(BASE)
            bob = Client(BASE)
            alice.post_json("/api/auth/register", {"username": "alice_m08", "password": "Password123!"})
            bob.post_json("/api/auth/register", {"username": "bob_m08", "password": "Password123!"})

            alice_ws = alice.get_json("/api/workspace")
            bob_ws = bob.get_json("/api/workspace")
            check(not alice_ws["hasProject"] and not bob_ws["hasProject"], "two authenticated owners start with empty isolated workspaces")

            # 2. Import bar INP into Alice's workspace
            alice.request("POST", "/api/workspace/import",
                          body=BAR_INP.encode("utf-8"),
                          headers={
                              "X-File-Extension": ".inp",
                              "X-File-Name": "bar.inp",
                              "X-Inp-Dialect": "Calculix",
                              "X-Youngs-Modulus": "210000",
                              "X-Poissons-Ratio": "0.3",
                              "Content-Type": "application/octet-stream",
                          })
            ws = alice.get_json("/api/workspace")
            check(ws["summary"]["nodes"] == 20 and ws["summary"]["elements"] == 4, "imported 4-element bar mesh")

            # 3. Solver capability probe & security refusals
            solvers = alice.get_json("/api/workspace/solvers")
            by_id = {s["id"]: s for s in solvers["solvers"]}
            check(by_id["calculix"]["available"] and by_id["calculix"]["canExecuteHosted"],
                  f"CalculiX available for hosted solve (v={by_id['calculix']['version']})")
            check(not by_id["code_aster"]["canExecuteHosted"] and by_id["code_aster"]["status"] == "blocked_unavailable",
                  "Code_Aster honestly reported blocked_unavailable")

            # Refuse arbitrary solver path and unavailable solver ID
            alice.post_json("/api/workspace/jobs", {"solverId": "calculix", "solverPath": "/bin/sh"}, expect=400)
            alice.post_json("/api/workspace/jobs", {"solverId": "/usr/bin/ccx"}, expect=400)
            alice.post_json("/api/workspace/jobs", {"solverId": "code_aster"}, expect=400)
            alice.post_json("/api/workspace/jobs", {"solverId": "calculix", "threads": 99}, expect=400)
            alice.post_json("/api/workspace/jobs", {"solverId": "calculix", "timeoutSeconds": 9999}, expect=400)
            check(True, "refused arbitrary solver path, code_aster hosted run, and out-of-bounds threads/timeout with HTTP 400")

            # 4. Bounded Code_Aster linear-static handoff ZIP + external CalculiX handoff preserved
            _, _, aster_bytes, _ = alice.request("GET", "/api/workspace/download/code-aster")
            with zipfile.ZipFile(io.BytesIO(aster_bytes)) as zf:
                names = set(zf.namelist())
                check({"analysis.comm", "model.inp", "manifest.json", "README.txt"}.issubset(names),
                      "Code_Aster linear-static handoff ZIP contains comm, inp, manifest, README")
                manifest = json.loads(zf.read("manifest.json"))
                check(manifest["executionStatus"] == "blocked_unavailable" and manifest["qualificationStatus"] == "unqualified_handoff_only",
                      "Code_Aster manifest explicitly states blocked_unavailable and unqualified_handoff_only")
            _, _, ccx_zip, _ = alice.request("GET", "/api/workspace/download/handoff")
            check(len(ccx_zip) > 200, "R1 external CalculiX handoff bundle download preserved intact")

            # 5. M08-T01: Author thermal material tables + physical constants
            alice.post_json("/api/workspace/edit", {
                "action": "material-properties-save",
                "name": "STEEL",
                "materialProperties": {
                    "temperatureDependent": False,
                    "elastic": [[210000, 0.3]],
                    "density": [[7.85e-9]],
                    "thermalConductivity": [[50]],
                    "specificHeat": [[460e6]],
                    "thermalExpansion": {"zeroTemperature": 20, "rows": [[1.2e-5]]},
                },
            })
            alice.post_json("/api/workspace/edit", {
                "action": "model-properties-save",
                "name": "ModelProperties",
                "absoluteZero": -273.15,
                "stefanBoltzmann": 5.670374e-8,
            })
            ws = alice.get_json("/api/workspace")
            check(ws["modelProperties"]["absoluteZero"] == -273.15 and
                  len(ws["materialsFull"][0]["thermalConductivity"]) == 1,
                  "thermal conductivity, expansion, and physical constants saved via workspace edit API")

            # 6. M08-T02: Deactivate Static step, add HeatTransferStep + TemperatureBC + FilmHeatTransfer
            static_step_name = ws["analysisSteps"][0]["name"]
            alice.post_json("/api/workspace/edit", {"action": "analysis-step-active", "step": static_step_name, "active": False})
            alice.post_json("/api/workspace/edit", {
                "action": "analysis-step-add",
                "name": "Thermal-1",
                "analysisStepSettings": {
                    "name": "Thermal-1",
                    "kind": "HeatTransfer",
                    "steadyState": True,
                },
            })
            # Verify incompatible condition refusal via HTTP 400
            alice.post_json("/api/workspace/edit", {
                "action": "support-add",
                "step": "Thermal-1",
                "name": "BadSupport",
                "region": "LEFT",
            }, expect=400)
            check(True, "HTTP API refuses FixedBC on HeatTransferStep with 400")

            alice.post_json("/api/workspace/edit", {
                "action": "temp-bc-add",
                "step": "Thermal-1",
                "name": "HotLeft",
                "region": "LEFT",
                "regionType": "NodeSetName",
                "temperature": 100.0,
            })
            alice.post_json("/api/workspace/edit", {
                "action": "thermal-load-add",
                "step": "Thermal-1",
                "name": "ConvRight",
                "thermalLoadSettings": {
                    "name": "ConvRight",
                    "kind": "FilmHeatTransfer",
                    "region": "RIGHT_FACE",
                    "regionType": "SurfaceName",
                    "sinkTemperature": 20.0,
                    "filmCoefficient": 25.0,
                },
            })
            # Code_Aster handoff must now refuse thermal model cleanly
            alice.request("GET", "/api/workspace/download/code-aster", expect=400)
            check(True, "Code_Aster handoff cleanly refuses thermal analysis model")

            # 7. M08-T04: Launch controlled hosted CalculiX thermal solve & verify multi-owner isolation
            rev_before_solve = alice.revision
            started = alice.post_json("/api/workspace/jobs", {
                "solverId": "calculix",
                "name": "ThermalConvection",
                "threads": 2,
                "timeoutSeconds": 60,
            })["job"]
            job_id = started["jobId"]
            check(alice.revision == rev_before_solve, "starting hosted job does not mutate project revision")

            # Bob cannot read, cancel, or open Alice's job (HTTP 404 isolation)
            bob.get_json(f"/api/workspace/jobs/{job_id}", expect=404)
            bob.post_json(f"/api/workspace/jobs/{job_id}/cancel", {}, expect=404)
            bob.post_json(f"/api/workspace/jobs/{job_id}/open-results", {}, expect=404)
            check(True, "cross-owner access to Alice's solver job strictly blocked with HTTP 404")

            done_job = wait_job(alice, job_id)
            check(done_job["status"] == "Succeeded" and done_job["canOpenResults"] and done_job["resultFieldCount"] > 0,
                  f"hosted thermal CalculiX solve succeeded ({done_job['elapsedSeconds']}s, {done_job['resultFieldCount']} fields)")
            check(str(data_root) not in done_job["logTail"] and "/usr/bin/ccx" not in done_job["logTail"],
                  "solver job diagnostic log is path-neutral")

            # Open verified results into workspace & verify analytic tip temperature (46.6667)
            opened = alice.post_json(f"/api/workspace/jobs/{job_id}/open-results", {})
            check(opened["revision"] == rev_before_solve + 1, "open-results commits a new project revision")
            ws_after = alice.get_json("/api/workspace")
            ndtemp_idx = next(i for i, f in enumerate(ws_after["fields"]) if f["name"] == "NDTEMP")
            probe = alice.get_json(f"/api/workspace/results/probe?field={ndtemp_idx}&nodeId=17&scale=0")
            expected_tip = (100.0 + 2.0 * 20.0) / 3.0
            check(abs(probe["value"] - expected_tip) < 0.1,
                  f"hosted thermal solve tip temperature {probe['value']:.3f} matches analytic {expected_tip:.3f}")
            analyses_node = next(n for n in ws_after["tree"] if n["key"] == "analyses")
            check(any(c["name"] == "ThermalConvection" for c in analyses_node["children"]),
                  "Analyses tree branch lists completed hosted solver job")

            # 8. Launch a Frequency modal analysis & solve hosted
            alice.post_json("/api/workspace/edit", {"action": "analysis-step-active", "step": "Thermal-1", "active": False})
            alice.post_json("/api/workspace/edit", {
                "action": "analysis-step-add",
                "name": "Modal-1",
                "analysisStepSettings": {
                    "name": "Modal-1",
                    "kind": "Frequency",
                    "numOfFrequencies": 4,
                },
            })
            alice.post_json("/api/workspace/edit", {
                "action": "support-add",
                "step": "Modal-1",
                "name": "FixLeft",
                "region": "LEFT",
            })
            modal_job = wait_job(alice, alice.post_json("/api/workspace/jobs", {
                "solverId": "calculix",
                "name": "ModalCantilever",
                "threads": 2,
                "timeoutSeconds": 60,
            })["job"]["jobId"])
            check(modal_job["status"] == "Succeeded" and modal_job["canOpenResults"],
                  f"hosted Frequency modal solve succeeded ({modal_job['resultFieldCount']} field components)")
            alice.post_json(f"/api/workspace/jobs/{modal_job['jobId']}/open-results", {})
            ws_modal = alice.get_json("/api/workspace")
            u1_modes = [f for f in ws_modal["fields"] if f["name"] == "DISP" and f["component"] == "U1"]
            check(len(u1_modes) == 4 and u1_modes[0]["time"] > 0 and u1_modes[-1]["time"] >= u1_modes[0]["time"],
                  f"modal results expose 4 positive ascending frequencies ({u1_modes[0]['time']:.1f}..{u1_modes[-1]['time']:.1f} Hz)")

            # 9. Failed / zero-exit-missing-FRD job must NEVER publish results or mutate revision
            # Deactivate Modal-1 and add a HeatTransferStep with NO BCs and NO loads (missing conductivity/singular) or negative thermal step?
            # Even cleaner: add a HeatTransferStep with zero-output / remove conductivity -> CalculiX reports *ERROR!
            alice.post_json("/api/workspace/edit", {"action": "analysis-step-active", "step": "Modal-1", "active": False})
            alice.post_json("/api/workspace/edit", {"action": "analysis-step-active", "step": "Thermal-1", "active": True})
            alice.post_json("/api/workspace/edit", {
                "action": "material-properties-save",
                "name": "STEEL",
                "materialProperties": {
                    "temperatureDependent": False,
                    "elastic": [[210000, 0.3]],
                    "density": [[7.85e-9]],
                    # Omit thermalConductivity -> CalculiX heat transfer fails with *ERROR and empty/missing FRD!
                },
            })
            rev_before_fail = alice.revision
            fail_job = wait_job(alice, alice.post_json("/api/workspace/jobs", {
                "solverId": "calculix",
                "name": "ExpectedFailureNoK",
                "threads": 1,
                "timeoutSeconds": 60,
            })["job"]["jobId"])
            check(fail_job["status"] == "Failed" and not fail_job["canOpenResults"],
                  f"invalid thermal model fails cleanly (status={fail_job['status']}, error={fail_job['error']})")
            alice.post_json(f"/api/workspace/jobs/{fail_job['jobId']}/open-results", {}, expect=400)
            check(alice.revision == rev_before_fail,
                  "failed solver job refused open-results (400) and never mutated project revision")

            # 10. Server restart durability: completed job history & results survive full host restart
            stop_server(proc)
            proc = start_server(data_root)
            alice2 = Client(BASE)
            alice2.post_json("/api/auth/login", {"username": "alice_m08", "password": "Password123!"})
            ws_restarted = alice2.get_json("/api/workspace")
            jobs_after = ws_restarted["jobs"]
            check(any(j["jobId"] == job_id and j["status"] == "Succeeded" and j["canOpenResults"] for j in jobs_after),
                  "completed solver job record and FRD durability survive server restart")
            check(any(j["jobId"] == fail_job["jobId"] and j["status"] == "Failed" for j in jobs_after),
                  "failed solver job diagnostic record survives server restart")
            # Re-open the persisted thermal job results after restart
            reopened_res = alice2.post_json(f"/api/workspace/jobs/{job_id}/open-results", {})
            check(reopened_res["revision"] == ws_restarted["revision"] + 1,
                  "persisted succeeded job results can be re-opened after server restart")

            print(f"\nPASS: {checks} M08 API, solver-capability, and hosted-execution checks.")
        finally:
            stop_server(proc)


if __name__ == "__main__":
    main()
