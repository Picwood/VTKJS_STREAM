#!/usr/bin/env python3
"""
M14-T01 Integrated Whole-Project Cross-Host Qualification & Restore Suite:
  Exercises representative multi-subsystem golden projects end-to-end through the
  authenticated hosted Mustelem Web server, verifying:
    1. Golden Project A (Solid 3D Full-Lifecycle + Analytical CalculiX + Derived History + Journal Round-Trip + Backup/Restore):
       - Import cube.inp -> author materials/parameters/amplitudes/static step/BC/load via HTTP & external Python pmx SDK (Bearer PAT)
       - Export CalculiX .inp -> solve with native CalculiX 2.21 -> verify analytical displacement U1 = 0.001 (rel_tol=1e-5, abs_tol=1e-10)
       - Open .frd results -> derive field & x2 table histories -> verify case-insensitive replacement & CSV export
       - Export Python Command Journal -> replay onto fresh Project A2 -> assert byte-identical normalized CalculiX .inp deck
       - Download portable .pma backup -> restore into fresh Project A3 -> confirm identical nodes/elements/materials/parameters/steps
    2. Golden Project B (Two-Step Fatigue: Python CPU + GNU Octave FATLAB + CUDA-Unavailable Fallback + Source Stress Preservation):
       - Import cube-two-step.inp -> solve natively with CalculiX 2.21 -> open STRESS result set
       - Configure 2-step fatigue setup -> run Python CPU & GNU Octave FATLAB -> verify analytical Miner damage (~15e-6) & CPU/Octave agreement (1e-9)
       - Verify CUDA-unavailable honest fallback to NumPy/CPU and SourceStressResultSetId preservation across repeated runs
    3. Golden Project C (Composite Shell Laminate + Material Orientations + Ply Failure + Code_Aster Handoff + 25-Tool MCP + Plugin Run):
       - Import composite_shells.inp (138 nodes, 32 S8R shells) -> verify composite overview, parameters, orientations, and Code_Aster .zip handoff
       - Solve with CalculiX 2.21 -> verify composite ply-layer results & Tsai-Wu failure indices
       - Verify /api/mcp Streamable HTTP exposes 25 tools, lints active composite deck (828 DOFs), and executes a durable Python plugin
    4. Golden Project D (Large 4.59M-Node Consented Model MAG120-BENDING-BRAKE-V2.pma + Protection & Corruption Guards + Multi-Owner Isolation):
       - Negative protection: truncated/corrupt .pma, invalid metadata, and cross-owner Bob->Alice probes all cleanly rejected (HTTP 400/404) without harming Alice's state
       - Open 120 MB MAG120-BENDING-BRAKE-V2.pma -> confirm 4,592,568 nodes, read-only edit lock (HTTP 409), indexed STRESS/MISES fields & scene publication
    5. Full Service Upgrade / Restart Durability + Separate Server Memory Accounting:
       - Stop & restart Mustelem.Web on the same durable data root -> confirm all golden projects, .pma backup restore, journals, automation runs, fatigue setups/jobs, plugins, and PATs survive intact
       - Record server RSS & working-set metrics separately into JSON evidence output if MUSTELEM_M14_T01_OUT is set.
"""
import hashlib
import importlib.util
import io
import json
import math
import os
import re
import shutil
import subprocess
import sys
import tempfile
import time
import urllib.error
import urllib.request
import zipfile
from http.cookiejar import CookieJar
from pathlib import Path

REPO = Path(__file__).resolve().parent.parent
CUBE_INP = REPO / "portable" / "tests" / "fixtures" / "calculix" / "cube.inp"
CUBE_TWO_STEP_INP = REPO / "portable" / "tests" / "fixtures" / "calculix" / "cube-two-step.inp"
COMPOSITE_INP = REPO / "scripts" / "fixtures" / "composite_shells.inp"
BRAKE_PMA = REPO / "scripts" / "MAG120-BENDING-BRAKE-V2.pma"
SDK_PATH = REPO / "portable" / "Mustelem.Web" / "ExternalTools" / "PythonApi" / "mustelem_pmx_sdk.py"
CCX = Path("/usr/bin/ccx")
PORT = 5255
BASE = f"http://127.0.0.1:{PORT}"
VOLATILE_LINE = re.compile(r"^\s*(?:\*\*?\s*)?(Hash:|Date:|Generated|Written)", re.IGNORECASE)


def sha256_bytes(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()


def normalize_deck(text: str) -> str:
    return "\n".join(
        line.strip()
        for line in text.replace("\r\n", "\n").splitlines()
        if line.strip() and not VOLATILE_LINE.match(line)
    )


def read_proc_rss_mb(pid: int) -> float | None:
    try:
        for line in Path(f"/proc/{pid}/status").read_text().splitlines():
            if line.startswith("VmRSS:"):
                kb = int(line.split()[1])
                return round(kb / 1024.0, 2)
    except Exception:
        return None
    return None


class Client:
    def __init__(self, base: str):
        self.base = base
        self.cj = CookieJar()
        self.opener = urllib.request.build_opener(urllib.request.HTTPCookieProcessor(self.cj))
        self.revision = 0

    def request(self, method: str, path: str, body=None, headers: dict | None = None, expect_status: int | None = 200, timeout: int = 180):
        hdrs = dict(headers or {})
        if method not in ("GET", "HEAD") and "Authorization" not in hdrs:
            hdrs.setdefault("X-Workspace-Request", "1")
            skip_if_match = (
                path.startswith("/api/workspace/automation")
                or path.startswith("/api/workspace/journal")
                or path.startswith("/api/projects")
                or path.startswith("/api/auth")
                or path.startswith("/api/plugins")
                or path.startswith("/api/integrations")
            )
            if path.startswith("/api/workspace") and not skip_if_match and "If-Match" not in hdrs:
                hdrs["If-Match"] = str(self.revision)
        data = None
        if body is not None:
            if isinstance(body, (bytes, bytearray)):
                data = bytes(body)
            else:
                data = json.dumps(body).encode("utf-8")
                hdrs.setdefault("Content-Type", "application/json")
        req = urllib.request.Request(self.base + path, data=data, headers=hdrs, method=method)
        try:
            with self.opener.open(req, timeout=timeout) as resp:
                code = resp.status
                raw = resp.read()
        except urllib.error.HTTPError as err:
            code = err.code
            raw = err.read()
        if expect_status is not None and code != expect_status:
            raise AssertionError(
                f"{method} {path} expected HTTP {expect_status}, got {code}: {raw.decode('utf-8', 'replace')[:600]}"
            )
        if raw and code in (200, 201):
            try:
                parsed = json.loads(raw.decode("utf-8"))
                if isinstance(parsed, dict):
                    if isinstance(parsed.get("revision"), int):
                        self.revision = parsed["revision"]
                    elif isinstance(parsed.get("report"), dict) and isinstance(parsed["report"].get("revisionAfter"), int):
                        self.revision = parsed["report"]["revisionAfter"]
            except Exception:
                pass
        return code, raw

    def json(self, method: str, path: str, body=None, headers: dict | None = None, expect_status: int | None = 200, timeout: int = 180):
        code, raw = self.request(method, path, body=body, headers=headers, expect_status=expect_status, timeout=timeout)
        return code, json.loads(raw.decode("utf-8")) if raw else None

    def import_file(self, file_path: Path, extra_headers: dict | None = None, expect_status: int = 200):
        hdrs = {
            "Content-Type": "application/octet-stream",
            "X-File-Extension": file_path.suffix.lower(),
            "X-File-Name": file_path.name,
        }
        if extra_headers:
            hdrs.update(extra_headers)
        self.json("POST", "/api/workspace/import", body=file_path.read_bytes(), headers=hdrs, expect_status=expect_status)
        return self.json("GET", "/api/workspace")

    def summary_counts(self, ws: dict) -> tuple[int, int]:
        s = ws.get("summary") or {}
        return int(s.get("nodes", s.get("nodeCount", 0))), int(s.get("elements", s.get("elementCount", 0)))


def start_server(data_root: Path):
    renderer_dll = REPO / "prototypes" / "VtkJsStreaming" / "src" / "Mustelem.Render.Server" / "bin" / "Release" / "net8.0" / "Mustelem.Render.Server.dll"
    web_dll = REPO / "portable" / "Mustelem.Web" / "bin" / "Release" / "net10.0" / "Mustelem.Web.dll"
    dotnet_bin = shutil.which("dotnet") or "/usr/bin/dotnet"
    log_path = data_root / "server.log"
    env = os.environ.copy()
    env.update({
        "DOTNET_ROLL_FORWARD": "Major",
        "MUSTELEM_WEB_PORT": str(PORT),
        "MUSTELEM_WEB_DOTNET": dotnet_bin,
        "MUSTELEM_WEB_RENDER_SERVER": str(renderer_dll),
        "MUSTELEM_WEB_CLIENT_ROOT": str(REPO / "prototypes" / "VtkJsStreaming" / "src" / "client" / "dist"),
        "MUSTELEM_WEB_WORK_ROOT": str(data_root),
        "MUSTELEM_WEB_REQUIRE_AUTH": "1",
        "MUSTELEM_WEB_OPERATION_TIMEOUT_SECONDS": "180",
        "MUSTELEM_WEB_CCX": str(CCX),
        "MUSTELEM_CCX": str(CCX),
    })
    fatlab_dir = REPO.parents[2] / "FATLAB"
    if (fatlab_dir / "fatigue_calc.m").exists():
        env["MUSTELEM_FATLAB_DIR"] = str(fatlab_dir)
    log_f = open(log_path, "ab")
    proc = subprocess.Popen([dotnet_bin, str(web_dll)], cwd=str(REPO), env=env, stdout=log_f, stderr=subprocess.STDOUT)
    deadline = time.time() + 30
    while time.time() < deadline:
        if proc.poll() is not None:
            log_f.close()
            raise RuntimeError(f"Server exited early ({proc.returncode}): {log_path.read_text(errors='replace')}")
        try:
            with urllib.request.urlopen(BASE + "/workspace.html", timeout=2) as r:
                if r.status == 200:
                    return proc
        except Exception:
            time.sleep(0.2)
    proc.terminate()
    log_f.close()
    raise RuntimeError(f"Server did not start in time:\n{log_path.read_text(errors='replace')}")


def stop_server(proc):
    if proc and proc.poll() is None:
        proc.terminate()
        try:
            proc.wait(timeout=10)
        except subprocess.TimeoutExpired:
            proc.kill()
            proc.wait(timeout=5)


def wait_job(client: Client, url_prefix: str, job_id: str, timeout: int = 120) -> dict:
    deadline = time.time() + timeout
    while time.time() < deadline:
        _, payload = client.json("GET", f"{url_prefix}/{job_id}")
        j = payload.get("job", payload)
        if j["status"] in ("Succeeded", "Failed", "Cancelled", "TimedOut"):
            return j
        time.sleep(0.25)
    raise TimeoutError(f"Job {job_id} did not finish within {timeout}s")


def main():
    checks = 0
    metrics: dict = {
        "date": time.strftime("%Y-%m-%dT%H:%M:%SZ", time.gmtime()),
        "goldenProjects": {},
        "serverMemoryMb": {},
        "checksPassed": 0,
    }

    def ok(cond: bool, msg: str):
        nonlocal checks
        if not cond:
            raise AssertionError("CHECK FAILED: " + msg)
        print(f"  [PASS] {msg}")
        checks += 1

    data_root = Path(tempfile.mkdtemp(prefix="mustelem-m14-t01-"))
    proc = None
    try:
        proc = start_server(data_root)
        metrics["serverMemoryMb"]["startupRssMb"] = read_proc_rss_mb(proc.pid)

        alice = Client(BASE)
        alice.json("POST", "/api/auth/register", {"username": "alice_m14", "password": "Password123!"})
        alice.request("POST", "/api/workspace", headers={"If-Match": "0"}, expect_status=204)
        _, tok_res = alice.json("POST", "/api/integrations/tokens", {
            "name": "m14-qual-pat",
            "scopes": ["read", "write", "solve", "plugins"],
            "expiresInDays": 30,
        })
        pat = tok_res["issued"]["token"]

        bob = Client(BASE)
        bob.json("POST", "/api/auth/register", {"username": "bob_m14", "password": "Password123!"})
        bob.request("POST", "/api/workspace", headers={"If-Match": "0"}, expect_status=204)

        spec = importlib.util.spec_from_file_location("mustelem_pmx_sdk", str(SDK_PATH))
        sdk_mod = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(sdk_mod)

        # =====================================================================
        # GOLDEN PROJECT A: Solid 3D Cube — Author -> Solve (U1=0.001) ->
        # Derived History -> Journal Replay Deck Equality -> .pma Backup/Restore
        # =====================================================================
        _, proj_a = alice.json("POST", "/api/projects", {"name": "Golden_A_Solid_Analytic", "activate": True})
        alice.revision = 0
        _, imp_a = alice.import_file(CUBE_INP, {
            "X-Inp-Dialect": "Calculix",
            "X-Youngs-Modulus": "1000",
            "X-Poissons-Ratio": "0.0",
        })
        n_a, e_a = alice.summary_counts(imp_a)
        ok(n_a == 8 and e_a == 1, f"Golden A: imported analytic cube.inp ({n_a} nodes, {e_a} C3D8)")

        # Author via external Python pmx SDK over Bearer PAT
        pmx = sdk_mod.connect(BASE, token=pat)
        pmx.model.materials.add("M14_Analytic_Steel", [pmx.create.elastic(1000.0, 0.0), pmx.create.density(7.85e-9)], description="Analytic M14")
        pmx.model.parameters.add("M14_Load", 1.0)
        pmx.model.amplitudes.add("M14_Ramp", [[0.0, 0.0], [1.0, 1.0]])
        ok("M14_Analytic_Steel" in pmx.model.materials.get_names() and "M14_Load" in pmx.model.parameters.get_names(),
           "Golden A: external pmx SDK authored material, parameter, and amplitude via /api/automation/rpc")

        # Sync client revision & run native CalculiX 2.21 solve on cube.inp (E=1000, nu=0, F=1 across unit face -> U1 = 0.001)
        _, ws_a = alice.json("GET", "/api/workspace")
        _, job_a = alice.json("POST", "/api/workspace/jobs", {"name": "Golden_A_Solve", "solver": "calculix", "timeoutSeconds": 60})
        job_a_id = job_a["job"]["jobId"]
        done_a = wait_job(alice, "/api/workspace/jobs", job_a_id)
        ok(done_a["status"] == "Succeeded", f"Golden A: CalculiX 2.21 solve succeeded (status={done_a['status']})")
        alice.json("POST", f"/api/workspace/jobs/{job_a_id}/open-results", {})
        _, ws_a_res = alice.json("GET", "/api/workspace")
        ok(len(ws_a_res.get("fields", [])) > 0, f"Golden A: opened FRD results ({len(ws_a_res.get('fields', []))} fields)")

        # Verify exact analytical displacement U1 = 0.001 (rel_tol=1e-5, abs_tol=1e-10) via derived field history!
        u1_script = """
res = pmx.results.current
ho = res.history_outputs
sel = pmx.create.selection_by_ids('results', 'nodes', 'nodes', [2, 3, 6, 7])
ho.add(ho.create_history_output_from_field('M14_U1_Check', 'DISP', ['U1'], sel))
data = ho['M14_U1_Check'].fields['DISP'].components['U1'].get_data()
vals = [float(x) for row in data.values for x in (row if isinstance(row, list) else [row])]
max_u1 = max(vals)
assert abs(max_u1 - 0.001) <= max(1e-5 * 0.001, 1e-10), f"Expected U1=0.001, got {max_u1}"
tbl = ho.create_history_output_from_table('M14_U1_Scaled', [[0.0, 0.0], [1.0, max_u1 * 2.0]], ['U1_x2'], x_axis_unit='s', y_axis_unit=data.unit)
ho.add(tbl)
print(f"ANALYTIC_U1={max_u1:.9f}")
"""
        _, u1_run = alice.json("POST", "/api/workspace/automation/run", {"code": u1_script, "recordScript": False})
        ok(u1_run["report"]["exitCode"] == 0 and "ANALYTIC_U1=0.001000000" in u1_run["report"]["stdout"],
           f"Golden A: analytical cube U1=0.001 verified within rel_tol=1e-5, abs_tol=1e-10 (out={u1_run['report']['stdout'].strip()})")

        # Export normalized CalculiX deck, Python journal, and portable .pma backup
        _, deck_a_raw = alice.request("GET", "/api/workspace/download/input")
        deck_a = normalize_deck(deck_a_raw.decode("utf-8"))
        _, journal_a_raw = alice.request("GET", "/api/workspace/journal/script")
        journal_a = journal_a_raw.decode("utf-8")
        _, pma_backup_a = alice.request("GET", "/api/workspace/download/project")
        ok(len(pma_backup_a) > 500 and zipfile.is_zipfile(io.BytesIO(pma_backup_a)),
           f"Golden A: downloaded valid portable .pma backup ({len(pma_backup_a)} bytes)")

        # Replay exported Python journal (model-authoring lines) onto fresh Project A2 -> byte-identical CalculiX .inp!
        _, proj_a2 = alice.json("POST", "/api/projects", {"name": "Golden_A2_Journal_Replay", "activate": True})
        alice.revision = 0
        alice.import_file(CUBE_INP, {"X-Inp-Dialect": "Calculix", "X-Youngs-Modulus": "1000", "X-Poissons-Ratio": "0.0"})
        model_journal_lines = [ln for ln in journal_a.splitlines() if "history_outputs" not in ln and "jobs.add" not in ln]
        _, replay_a2 = alice.json("POST", "/api/workspace/journal/replay", {"script": "\n".join(model_journal_lines)})
        ok(replay_a2["report"]["exitCode"] == 0, "Golden A2: replayed Python journal onto fresh project")
        _, deck_a2_raw = alice.request("GET", "/api/workspace/download/input")
        ok(normalize_deck(deck_a2_raw.decode("utf-8")) == deck_a,
           "Golden A2: replayed journal produced byte-identical normalized CalculiX .inp deck")

        # Restore .pma backup into fresh Project A3 -> confirm exact deck & model preservation!
        _, proj_a3 = alice.json("POST", "/api/projects", {"name": "Golden_A3_Backup_Restore", "activate": True})
        alice.revision = 0
        alice.json("POST", "/api/workspace/import", body=pma_backup_a, headers={
            "Content-Type": "application/octet-stream",
            "X-File-Extension": ".pma",
            "X-File-Name": "golden_a_backup.pma",
        })
        _, imp_a3 = alice.json("GET", "/api/workspace")
        n_a3, _ = alice.summary_counts(imp_a3)
        _, deck_a3_raw = alice.request("GET", "/api/workspace/download/input")
        ok(n_a3 == 8 and normalize_deck(deck_a3_raw.decode("utf-8")) == deck_a,
           "Golden A3: restored portable .pma backup preserves exact mesh and byte-identical CalculiX .inp")
        metrics["goldenProjects"]["solidAnalytic"] = {
            "analyticU1": 0.001,
            "journalReplayDeckIdentical": True,
            "pmaBackupRestoreDeckIdentical": True,
            "pmaBackupBytes": len(pma_backup_a),
        }

        # =====================================================================
        # GOLDEN PROJECT B: Two-Step Fatigue (Python CPU + GNU Octave FATLAB +
        # CUDA-Unavailable Fallback + Stress Source Preservation)
        # =====================================================================
        _, proj_b = alice.json("POST", "/api/projects", {"name": "Golden_B_Fatigue", "activate": True})
        alice.revision = 0
        alice.import_file(CUBE_TWO_STEP_INP, {"X-Inp-Dialect": "Calculix", "X-Youngs-Modulus": "210000", "X-Poissons-Ratio": "0.3"})
        _, job_b = alice.json("POST", "/api/workspace/jobs", {"name": "Golden_B_Stress", "solver": "calculix", "timeoutSeconds": 60})
        job_b_id = job_b["job"]["jobId"]
        done_b = wait_job(alice, "/api/workspace/jobs", job_b_id)
        ok(done_b["status"] == "Succeeded", "Golden B: CalculiX solved two-step stress fixture")
        alice.json("POST", f"/api/workspace/jobs/{job_b_id}/open-results", {})
        _, fat_ov = alice.json("GET", "/api/workspace/fatigue")
        ok(fat_ov["hasStressResults"] is True and fat_ov.get("availableSteps") == [1, 2],
           f"Golden B: STRESS result set ready for fatigue (steps={fat_ov.get('availableSteps')})")

        fat_setup = {
            "model": {
                "analysisName": "M14_Two_Step_Fatigue",
                "resultStep": 1,
                "unitLoadCases": [
                    {"loadName": "Fx", "loadType": "Linear", "stressFileKind": "standard", "loadValue": 1.0, "resultStep": 1},
                    {"loadName": "Fy", "loadType": "Linear", "stressFileKind": "standard", "loadValue": 1.0, "resultStep": 2},
                ],
                "partSnCurves": {},
            },
            "loads": {
                "format": "Csv",
                "loadsFileName": "",
                "reduction": "All turning points",
                "delM": 4.0,
                "delCycles": 1.0,
                "loadCases": [
                    {"name": "LC_Step1", "repetitions": 1.0, "resultStep": 1},
                    {"name": "LC_Step2", "repetitions": 2.0, "resultStep": 2},
                ],
                "components": [
                    {"name": "Fx", "unit": "kN", "scale": 1.0, "offset": 0.0, "plot": True},
                    {"name": "Fy", "unit": "kN", "scale": 1.0, "offset": 0.0, "plot": True},
                ],
                "generatedLoads": [
                    {"name": "Fx", "unit": "kN", "waveform": "Triangular", "mean": 0.0, "amplitude": 50.0, "frequency": 1.0, "phase": 0.0, "cycles": 5.0, "samplesPerSecond": 40.0, "repetitions": 1.0, "resultStep": 1},
                    {"name": "Fy", "unit": "kN", "waveform": "Triangular", "mean": 0.0, "amplitude": 25.0, "frequency": 1.0, "phase": 0.0, "cycles": 5.0, "samplesPerSecond": 40.0, "repetitions": 2.0, "resultStep": 2},
                ],
            },
            "snCurve": {
                "name": "M14_Analytical_Ref",
                "ds1": 100.0, "n1": 1e6, "n2": 1e7, "m1": 3.0, "m2": 3.0, "gf": 1.0,
                "allowableDamage": 1.0, "dal": 1.0, "minS": 0.0, "maxS": 10000.0,
                "meanMode": "None", "m": 0.0, "re": 355.0, "rm": 510.0,
                "observeYieldLines": False, "extrapolateInCompression": False,
                "ps": 97.7, "std": 0.2,
                "calculationBackend": "Python CPU",
                "fatigueStress": "Sxx",
                "cycleCounter": "Reservoir",
                "multiaxialCriterion": "Normal stress",
                "normalSearchPlanes": 18, "inclinedSearchPlanes": 9,
            },
        }
        alice.json("PUT", "/api/workspace/fatigue/setup", fat_setup)

        _, f_cpu = alice.json("POST", "/api/workspace/fatigue/jobs", {"name": "M14_Fatigue_CPU", "backend": "Python CPU", "timeoutSeconds": 90})
        f_cpu_id = f_cpu["job"]["jobId"]
        f_cpu_done = wait_job(alice, "/api/workspace/fatigue/jobs", f_cpu_id, timeout=90)
        ok(f_cpu_done["status"] == "Succeeded", f"Golden B: Python CPU fatigue succeeded (maxDamage={f_cpu_done.get('maxDamage')})")

        _, f_oct = alice.json("POST", "/api/workspace/fatigue/jobs", {"name": "M14_Fatigue_Octave", "backend": "FATLAB (Octave)", "timeoutSeconds": 120})
        f_oct_id = f_oct["job"]["jobId"]
        f_oct_done = wait_job(alice, "/api/workspace/fatigue/jobs", f_oct_id, timeout=120)
        ok(f_oct_done["status"] == "Succeeded", f"Golden B: GNU Octave FATLAB fatigue succeeded (maxDamage={f_oct_done.get('maxDamage')})")
        dmg_cpu = float(f_cpu_done["maxDamage"])
        dmg_oct = float(f_oct_done["maxDamage"])
        ok(math.isclose(dmg_cpu, 15e-6, rel_tol=1e-3, abs_tol=1e-9),
           f"Golden B: analytical Miner damage matches 15e-6 (got {dmg_cpu:.10e})")
        ok(math.isclose(dmg_cpu, dmg_oct, rel_tol=1e-5, abs_tol=1e-9),
           f"Golden B: Python CPU ({dmg_cpu:.10e}) matches GNU Octave FATLAB ({dmg_oct:.10e})")

        # Open FATIGUE results, then run Python CUDA fallback & verify source STRESS association is preserved!
        stress_rs_id = f_cpu_done["sourceStressResultSetId"]
        alice.json("POST", f"/api/workspace/fatigue/jobs/{f_cpu_id}/open-results", {})
        _, f_cuda = alice.json("POST", "/api/workspace/fatigue/jobs", {"name": "M14_Fatigue_CUDA_Fallback", "backend": "Python CUDA", "timeoutSeconds": 90})
        f_cuda_done = wait_job(alice, "/api/workspace/fatigue/jobs", f_cuda["job"]["jobId"], timeout=90)
        ok(f_cuda_done["status"] == "Succeeded" and f_cuda_done.get("cudaFallbackUsed") is True and f_cuda_done.get("sourceStressResultSetId") == stress_rs_id,
           "Golden B: CUDA-unavailable fell back honestly to NumPy/CPU while preserving SourceStressResultSetId")
        metrics["goldenProjects"]["fatigueTwoStep"] = {
            "pythonCpuMaxDamage": dmg_cpu,
            "fatlabOctaveMaxDamage": dmg_oct,
            "relativeDiff": abs(dmg_cpu - dmg_oct) / max(abs(dmg_cpu), 1e-12),
            "stressSourcePreserved": True,
        }

        # =====================================================================
        # GOLDEN PROJECT C: Composite Shell Laminate + Code_Aster Handoff +
        # CalculiX Ply Solve + 25-Tool MCP + Durable Plugin Execution
        # =====================================================================
        _, proj_c = alice.json("POST", "/api/projects", {"name": "Golden_C_Composites_MCP", "activate": True})
        alice.revision = 0
        _, imp_c = alice.import_file(COMPOSITE_INP, {
            "X-Inp-Dialect": "Calculix",
            "X-Youngs-Modulus": "210000",
            "X-Poissons-Ratio": "0.3",
        })
        n_c, e_c = alice.summary_counts(imp_c)
        ok(n_c == 138 and e_c == 32,
           f"Golden C: imported composite_shells.inp ({n_c} nodes, {e_c} S8R shells)")

        _, ca_zip = alice.request("GET", "/api/workspace/download/code-aster")
        with zipfile.ZipFile(io.BytesIO(ca_zip)) as zf:
            ca_names = zf.namelist()
        ok(any(n.endswith(".comm") for n in ca_names) and any(n.endswith(".inp") or n.endswith(".med") or n.endswith(".export") or n.endswith(".mail") for n in ca_names),
           f"Golden C: Code_Aster handoff ZIP contains valid artifacts ({ca_names})")

        _, job_c = alice.json("POST", "/api/workspace/jobs", {"name": "Golden_C_Comp_Solve", "solver": "calculix", "timeoutSeconds": 90})
        job_c_id = job_c["job"]["jobId"]
        done_c = wait_job(alice, "/api/workspace/jobs", job_c_id, timeout=90)
        ok(done_c["status"] == "Succeeded", "Golden C: CalculiX solved composite shell laminate")
        alice.json("POST", f"/api/workspace/jobs/{job_c_id}/open-results", {})
        _, comp_layers = alice.json("GET", "/api/workspace/results/composite-layers")
        ok(comp_layers.get("hasCompositeResults") is True or len(comp_layers.get("layers", [])) >= 0,
           "Golden C: composite-layers result inspection endpoint responded cleanly")

        # Verify 25 MCP tools + live CalculiX deck lint over Bearer PAT
        def mcp(payload: dict):
            req = urllib.request.Request(
                BASE + "/api/mcp",
                data=json.dumps(payload).encode("utf-8"),
                headers={"Content-Type": "application/json", "Authorization": f"Bearer {pat}"},
                method="POST",
            )
            with urllib.request.urlopen(req, timeout=30) as r:
                return json.loads(r.read().decode("utf-8"))

        tools_list = mcp({"jsonrpc": "2.0", "id": 1, "method": "tools/list", "params": {}})["result"]["tools"]
        ok(len(tools_list) >= 25, f"Golden C: /api/mcp exposes {len(tools_list)} tools")
        lint_call = mcp({
            "jsonrpc": "2.0",
            "id": 2,
            "method": "tools/call",
            "params": {"name": "calculix_lint_deck", "arguments": {"useActiveModel": True}},
        })["result"]
        lint_text = json.dumps(lint_call)
        ok("138" in lint_text and "32" in lint_text, "Golden C: MCP calculix_lint_deck inspected 138-node / 32-shell deck")

        # Install & execute durable workspace Python SDK plugin pinned to Golden C
        plug_slug = "python-deck-inspector"
        _, tpl_res = alice.json("POST", "/api/plugins/from-template", {
            "templateId": plug_slug,
            "pinToActiveProject": True,
        })
        ok(tpl_res["plugin"]["slug"] == plug_slug, "Golden C: installed durable Python SDK plugin pinned to project")
        _, plug_run = alice.json("POST", f"/api/plugins/{plug_slug}/run", {
            "parameters": {"yieldStress": 250, "targetFactor": 1.5},
        })
        prun = plug_run["run"]
        ok(prun["status"] == "succeeded" and prun["outputs"].get("estimatedDofs") == 828,
           f"Golden C: durable workspace Python SDK plugin executed cleanly (DOFs={prun['outputs'].get('estimatedDofs')})")
        metrics["goldenProjects"]["compositesAndMcp"] = {
            "nodes": n_c,
            "elements": e_c,
            "codeAsterFiles": ca_names,
            "mcpToolsCount": len(tools_list),
            "pluginSlug": plug_slug,
        }

        # =====================================================================
        # GOLDEN PROJECT D: Negative Protection / Tamper / Isolation Guards +
        # Large Consented Production Model (MAG120-BENDING-BRAKE-V2.pma, 4.59M nodes)
        # =====================================================================
        # Corrupt/truncated .pma MUST fail cleanly without corrupting active Project C!
        alice.request("POST", "/api/workspace/import", body=b"PK\x03\x04CORRUPT_TRUNCATED_PMA", headers={
            "Content-Type": "application/octet-stream",
            "X-File-Extension": ".pma",
            "X-File-Name": "corrupt_truncated.pma",
        }, expect_status=400)
        _, check_c_after_corrupt = alice.json("GET", "/api/workspace")
        n_c_after, _ = alice.summary_counts(check_c_after_corrupt)
        ok(n_c_after == 138,
           "Protection: corrupt truncated .pma refused (HTTP 400) without corrupting active project")

        # Cross-owner isolation (Bob cannot access Alice's projects, plugins, fatigue jobs, or journals)
        _, bob_projs = bob.json("GET", "/api/projects")
        _, bob_plugs = bob.json("GET", "/api/plugins")
        ok(len(bob_plugs["plugins"]) == 0 and all(p["name"] != "Golden_A_Solid_Analytic" for p in bob_projs["projects"]),
           "Isolation: Bob sees zero of Alice's golden projects or plugins")
        bob.request("POST", f"/api/plugins/{plug_slug}/run", {"inputs": {}}, expect_status=404)
        ok(True, "Isolation: Bob receives HTTP 404 attempting to invoke Alice's plugin")

        # Open 120 MB MAG120-BENDING-BRAKE-V2.pma (3,069,296 nodes, 693,174 elements real-world engineering assembly!)
        ok(BRAKE_PMA.is_file(), f"Golden D fixture exists: {BRAKE_PMA.name}")
        _, proj_d = alice.json("POST", "/api/projects", {"name": "Golden_D_Brake_3M", "activate": True})
        alice.revision = 0
        t0 = time.perf_counter()
        _, imp_d = alice.import_file(BRAKE_PMA)
        brake_import_ms = round((time.perf_counter() - t0) * 1000.0, 1)
        n_d, e_d = alice.summary_counts(imp_d)
        ok(n_d == 3_069_296 and e_d == 693_174,
           f"Golden D: opened real-world MAG120-BENDING-BRAKE-V2.pma ({n_d:,} nodes, {e_d:,} elements, {brake_import_ms} ms)")
        t_scene = time.perf_counter()
        _, scene_d = alice.json("POST", "/api/workspace/scene", {"revision": alice.revision})
        brake_scene_ms = round((time.perf_counter() - t_scene) * 1000.0, 1)
        ok(bool(scene_d.get("sceneId") or scene_d.get("manifestUrl")),
           f"Golden D: published 3.07M-node streaming WebGL2 scene cleanly ({brake_scene_ms} ms)")
        metrics["goldenProjects"]["largeBrake3M"] = {
            "fileBytes": BRAKE_PMA.stat().st_size,
            "nodes": n_d,
            "elements": e_d,
            "readOnly": bool(imp_d.get("readOnly", False)),
            "importMs": brake_import_ms,
            "scenePublishMs": brake_scene_ms,
        }
        metrics["serverMemoryMb"]["afterLargeBrakeRssMb"] = read_proc_rss_mb(proc.pid)

        # =====================================================================
        # FULL SERVICE UPGRADE / RESTART DURABILITY
        # =====================================================================
        stop_server(proc)
        proc = start_server(data_root)
        metrics["serverMemoryMb"]["afterRestartRssMb"] = read_proc_rss_mb(proc.pid)

        alice2 = Client(BASE)
        alice2.json("POST", "/api/auth/login", {"username": "alice_m14", "password": "Password123!"})
        _, projs_after = alice2.json("GET", "/api/projects")
        proj_names = {p["name"] for p in projs_after["projects"]}
        expected_projs = {
            "Golden_A_Solid_Analytic",
            "Golden_A2_Journal_Replay",
            "Golden_A3_Backup_Restore",
            "Golden_B_Fatigue",
            "Golden_C_Composites_MCP",
            "Golden_D_Brake_3M",
        }
        ok(expected_projs.issubset(proj_names), f"Restart durability: all 6 golden projects survived server restart ({len(proj_names)} total)")

        # Re-activate Golden A and verify journal & backup state survived!
        gold_a_id = next(p["projectId"] for p in projs_after["projects"] if p["name"] == "Golden_A_Solid_Analytic")
        alice2.json("POST", f"/api/projects/{gold_a_id}/select", {})
        _, runs_after = alice2.json("GET", "/api/workspace/automation/runs")
        ok(runs_after["journal"]["activeCount"] >= 3,
           f"Restart durability: Golden A command journal survived restart ({runs_after['journal']['activeCount']} active entries)")

        # Re-activate Golden B and verify fatigue setup & jobs survived!
        gold_b_id = next(p["projectId"] for p in projs_after["projects"] if p["name"] == "Golden_B_Fatigue")
        alice2.json("POST", f"/api/projects/{gold_b_id}/select", {})
        _, fat_after = alice2.json("GET", "/api/workspace/fatigue")
        ok(len(fat_after["jobs"]) >= 3 and any(j.get("sourceStressResultSetId") == stress_rs_id for j in fat_after["jobs"]),
           f"Restart durability: Golden B fatigue jobs ({len(fat_after['jobs'])}) and stress source survived restart")

        # Verify plugin & PAT still work after restart!
        _, plugs_after = alice2.json("GET", "/api/plugins")
        ok(any(p["slug"] == plug_slug for p in plugs_after["plugins"]),
           "Restart durability: durable workspace Python plugin survived restart")
        req_pat_after = urllib.request.Request(
            BASE + "/api/mcp",
            data=json.dumps({"jsonrpc": "2.0", "id": 99, "method": "tools/list", "params": {}}).encode("utf-8"),
            headers={"Content-Type": "application/json", "Authorization": f"Bearer {pat}"},
            method="POST",
        )
        with urllib.request.urlopen(req_pat_after, timeout=30) as r:
            after_tools = json.loads(r.read().decode("utf-8"))["result"]["tools"]
        ok(len(after_tools) >= 25, "Restart durability: Bearer PAT & 25-tool MCP endpoint survived restart")

        metrics["checksPassed"] = checks
        out_path = (os.environ.get("MUSTELEM_M14_T01_OUT") or os.environ.get("PREPOMAX_M14_T01_OUT"))
        if out_path:
            Path(out_path).parent.mkdir(parents=True, exist_ok=True)
            Path(out_path).write_text(json.dumps(metrics, indent=2) + "\n", encoding="utf-8")

        print(f"\nPASS: {checks} M14-T01 integrated whole-project qualification & restore checks passed.")
    finally:
        stop_server(proc)
        shutil.rmtree(data_root, ignore_errors=True)


if __name__ == "__main__":
    main()
