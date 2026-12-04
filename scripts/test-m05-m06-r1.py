#!/usr/bin/env python3
"""End-to-end M05 (static-solid authoring) + M06 (external CalculiX handoff & core post-processing) + R1 release qualification."""
import hashlib
import io
import json
import math
import os
from pathlib import Path
import shutil
import signal
import subprocess
import sys
import tempfile
import time
import urllib.error
import urllib.parse
import urllib.request
import zipfile

REPO = Path(__file__).resolve().parent.parent
PORT = int((os.environ.get("MUSTELEM_M05_M06_PORT") or os.environ.get("PREPOMAX_M05_M06_PORT") or "5194"))
BASE = f"http://localhost:{PORT}"
CCX = Path((os.environ.get("MUSTELEM_CCX") or os.environ.get("PREPOMAX_CCX")) or shutil.which("ccx") or "/usr/bin/ccx")
if not CCX.is_file() or not os.access(CCX, os.X_OK):
    raise SystemExit(f"CalculiX binary not found at {CCX}. Set MUSTELEM_CCX.")

CUBE_INP = """*NODE, NSET=ALLNODES
1, 0, 0, 0
2, 1, 0, 0
3, 1, 1, 0
4, 0, 1, 0
5, 0, 0, 1
6, 1, 0, 1
7, 1, 1, 1
8, 0, 1, 1
*ELEMENT, TYPE=C3D8, ELSET=SOLID
1, 1, 2, 3, 4, 5, 6, 7, 8
*NSET, NSET=LEFT
1, 4, 5, 8
*NSET, NSET=RIGHT
2, 3, 6, 7
*ELSET, ELSET=SOLID_S4
1
*ELSET, ELSET=SOLID_S6
1
*SURFACE, NAME=LOADED, TYPE=ELEMENT
SOLID_S4, S4
*SURFACE, NAME=FIXED_SURF, TYPE=ELEMENT
SOLID_S6, S6
"""


class Client:
    def __init__(self, base: str):
        self.base = base
        self.cookie = ""
        self.revision = 0

    def request(self, method: str, path: str, body=None, headers=None, expect_status=200):
        hdrs = {"Origin": self.base}
        if method != "GET":
            hdrs["X-Workspace-Request"] = "1"
            hdrs["If-Match"] = str(self.revision)
        if self.cookie:
            hdrs["Cookie"] = self.cookie
        data = None
        if isinstance(body, (dict, list)):
            data = json.dumps(body).encode("utf-8")
            hdrs["Content-Type"] = "application/json"
        elif isinstance(body, (bytes, bytearray)):
            data = bytes(body)
        if headers:
            hdrs.update(headers)
        req = urllib.request.Request(self.base + path, data=data, headers=hdrs, method=method)
        try:
            with urllib.request.urlopen(req, timeout=60) as resp:
                self._capture_cookie(resp.headers)
                raw = resp.read()
                status = resp.status
                resp_headers = dict(resp.headers.items())
        except urllib.error.HTTPError as err:
            self._capture_cookie(err.headers)
            raw = err.read()
            status = err.code
            resp_headers = dict(err.headers.items())
        if expect_status is not None and status != expect_status:
            raise AssertionError(f"{method} {path} returned {status} (expected {expect_status}): {raw.decode('utf-8', 'replace')}")
        return status, raw, resp_headers

    def _capture_cookie(self, headers):
        for val in headers.get_all("Set-Cookie") or []:
            pair = val.split(";", 1)[0].strip()
            if pair.startswith("Mustelem.Workspace="):
                self.cookie = pair

    def json(self, method: str, path: str, body=None, headers=None, expect_status=200):
        _, raw, _ = self.request(method, path, body=body, headers=headers, expect_status=expect_status)
        parsed = json.loads(raw.decode("utf-8")) if raw else None
        if isinstance(parsed, dict) and "revision" in parsed and expect_status == 200:
            self.revision = parsed["revision"]
        return parsed

    def edit(self, payload: dict, expect_status=200):
        return self.json("POST", "/api/workspace/edit", payload, expect_status=expect_status)


def start_server(work_root: Path):
    env = os.environ.copy()
    env["MUSTELEM_WEB_PORT"] = str(PORT)
    env["MUSTELEM_WEB_WORK_ROOT"] = str(work_root)
    env["MUSTELEM_WEB_REQUIRE_AUTH"] = "true"
    proc = subprocess.Popen(
        ["bash", str(REPO / "scripts/start-web-workspace.sh")],
        cwd=REPO,
        env=env,
        stdout=subprocess.PIPE,
        stderr=subprocess.STDOUT,
        text=True,
    )
    for _ in range(80):
        if proc.poll() is not None:
            out = proc.stdout.read() if proc.stdout else ""
            raise RuntimeError(f"Server exited early ({proc.returncode}): {out}")
        try:
            with urllib.request.urlopen(f"{BASE}/workspace.html", timeout=2) as resp:
                if resp.status == 200:
                    return proc
        except Exception:
            time.sleep(0.2)
    proc.terminate()
    raise RuntimeError("Server did not start in time")


def stop_server(proc):
    if proc and proc.poll() is None:
        proc.send_signal(signal.SIGTERM)
        try:
            proc.wait(timeout=10)
        except subprocess.TimeoutExpired:
            proc.kill()
            proc.wait(timeout=5)


def main():
    work_root = Path(tempfile.mkdtemp(prefix="mustelem-m05-m06-"))
    solve_dir = Path(tempfile.mkdtemp(prefix="mustelem-ccx-m06-"))
    server = None
    try:
        server = start_server(work_root)
        client = Client(BASE)

        # 1. Authenticated owner registration (M02 + M06-T04 hosted release gate).
        reg = client.json("POST", "/api/auth/register", {"username": "m06_engineer", "password": "StrongPassword123!"})
        assert reg["owner"]["username"] == "m06_engineer"
        ws = client.json("GET", "/api/workspace")
        client.revision = ws["revision"]

        # 2. Import analytic unit cube mesh (E=1000, nu=0) and author static-solid model via web API.
        client.json("POST", "/api/workspace/import", CUBE_INP.encode("utf-8"), headers={
            "Content-Type": "application/octet-stream",
            "X-File-Extension": ".inp",
            "X-File-Name": "analytic-cube.inp",
            "X-Youngs-Modulus": "1000",
            "X-Poissons-Ratio": "0",
            "X-Inp-History-Dialect": "Calculix",
        })
        ws = client.json("GET", "/api/workspace")
        step_name = ws["steps"][0]["name"]

        # Add supports: LEFT U1=0, ALLNODES U2=0 & U3=0.
        client.edit({
            "action": "boundary-add", "step": step_name, "name": "Left-X", "region": "LEFT",
            "boundaryKind": "DisplacementRotation",
            "dofs": [
                {"mode": "Prescribed", "value": 0}, {"mode": "Free"}, {"mode": "Free"},
                {"mode": "Free"}, {"mode": "Free"}, {"mode": "Free"},
            ],
        })
        client.edit({
            "action": "boundary-add", "step": step_name, "name": "Transverse-YZ", "region": "ALLNODES",
            "boundaryKind": "DisplacementRotation",
            "dofs": [
                {"mode": "Free"}, {"mode": "Prescribed", "value": 0}, {"mode": "Prescribed", "value": 0},
                {"mode": "Free"}, {"mode": "Free"}, {"mode": "Free"},
            ],
        })
        # Surface traction total force F_x = 1 on LOADED surface (distinct from per-node CLOAD!).
        client.edit({
            "action": "traction-add", "step": step_name, "name": "Axial-Traction",
            "region": "LOADED", "f1": 1.0, "f2": 0.0, "f3": 0.0,
        })
        # Add nodal history output on RIGHT so ccx emits clean .dat time histories.
        client.edit({
            "action": "history-output-add", "step": step_name, "name": "Right-Disp",
            "historyOutputSettings": {
                "name": "Right-Disp", "kind": "Nodal", "variables": ["U"],
                "regionType": "NodeSetName", "region": "RIGHT", "totals": "No", "global": True,
            },
        })

        # 3. M06-T01: Export portable handoff ZIP bundle and solve externally with CalculiX!
        _, zip_bytes, zip_hdrs = client.request("GET", "/api/workspace/download/handoff")
        with zipfile.ZipFile(io.BytesIO(zip_bytes)) as zf:
            names = set(zf.namelist())
            assert "handoff-manifest.json" in names and "README.txt" in names
            manifest = json.loads(zf.read("handoff-manifest.json").decode("utf-8"))
            inp_name = manifest["InputFileName"]
            inp_bytes = zf.read(inp_name)
            assert hashlib.sha256(inp_bytes).hexdigest() == manifest["InputSha256"]
            assert zip_hdrs.get("X-Input-Sha256") == manifest["InputSha256"]
            assert manifest["Nodes"] == 8 and manifest["Elements"] == 1 and manifest["ActiveSteps"] == 1

        stem = Path(inp_name).stem
        (solve_dir / inp_name).write_bytes(inp_bytes)
        run_ccx = subprocess.run([str(CCX), "-i", stem], cwd=solve_dir, capture_output=True, text=True, timeout=60)
        assert run_ccx.returncode == 0, f"ccx failed:\n{run_ccx.stdout}\n{run_ccx.stderr}"
        frd_path = solve_dir / f"{stem}.frd"
        dat_path = solve_dir / f"{stem}.dat"
        assert frd_path.is_file() and dat_path.is_file(), "ccx did not emit FRD and DAT"

        # 4. M06-T02/T03/T04: Upload FRD + DAT, verify analytic U1=0.001, deformation scale probe, histories & CSV!
        client.json("POST", "/api/workspace/results", frd_path.read_bytes(), headers={
            "Content-Type": "application/octet-stream", "X-File-Name": frd_path.name,
        })
        client.json("POST", "/api/workspace/results/dat", dat_path.read_bytes(), headers={
            "Content-Type": "application/octet-stream", "X-File-Name": dat_path.name,
        })
        ws = client.json("GET", "/api/workspace")
        assert ws["hasFrd"] and ws["hasDat"] and ws["lastHandoff"]["inputSha256"] == manifest["InputSha256"]

        # Locate DISP U1, U2, U3 field indices.
        fields = ws["fields"]
        u1_idx = next(i for i, f in enumerate(fields) if f["name"] == "DISP" and f["component"] == "U1")
        u2_idx = next(i for i, f in enumerate(fields) if f["name"] == "DISP" and f["component"] == "U2")
        u3_idx = next(i for i, f in enumerate(fields) if f["name"] == "DISP" and f["component"] == "U3")

        summary = client.json("GET", f"/api/workspace/results/summary?field={u1_idx}")
        assert summary["valueCount"] == 8
        assert math.isclose(summary["maximum"], 0.001, rel_tol=1e-5, abs_tol=1e-10), f"Unexpected max U1: {summary}"
        assert math.isclose(summary["minimum"], 0.0, abs_tol=1e-10)

        for loaded_node in (2, 3, 6, 7):
            p0 = client.json("GET", f"/api/workspace/results/probe?field={u1_idx}&nodeId={loaded_node}&scale=0")
            p10 = client.json("GET", f"/api/workspace/results/probe?field={u1_idx}&nodeId={loaded_node}&scale=10")
            pneg = client.json("GET", f"/api/workspace/results/probe?field={u1_idx}&nodeId={loaded_node}&scale=-5")
            assert math.isclose(p0["value"], 0.001, rel_tol=1e-5, abs_tol=1e-10)
            assert p0["value"] == p10["value"] == pneg["value"]
            assert p0["deformedX"] == p0["x"]
            assert math.isclose(p10["deformedX"], p10["x"] + 10.0 * p10["u1"], abs_tol=1e-12)
            assert math.isclose(pneg["deformedX"], pneg["x"] - 5.0 * pneg["u1"], abs_tol=1e-12)
            p_u2 = client.json("GET", f"/api/workspace/results/probe?field={u2_idx}&nodeId={loaded_node}&scale=0")
            p_u3 = client.json("GET", f"/api/workspace/results/probe?field={u3_idx}&nodeId={loaded_node}&scale=0")
            assert abs(p_u2["value"]) < 1e-10 and abs(p_u3["value"]) < 1e-10

        # History catalog, aligned table, and CSV/semicolon/TSV exports.
        hist_cat = client.json("GET", "/api/workspace/results/histories")
        u1_series = next(s for s in hist_cat["series"] if s["set"] == "RIGHT" and s["component"] == "U1")
        q = urllib.parse.urlencode({"set": u1_series["set"], "field": u1_series["field"], "component": u1_series["component"]})
        table = client.json("GET", f"/api/workspace/results/history?{q}")
        assert len(table["rows"]) >= 1 and len(table["columns"]) == 5
        assert all(math.isclose(float(v), 0.001, rel_tol=1e-5, abs_tol=1e-10) for v in table["rows"][-1][1:])

        _, csv_bytes, _ = client.request("GET", "/api/workspace/results/history/export?set=RIGHT&delimiter=comma")
        _, tsv_bytes, _ = client.request("GET", "/api/workspace/results/history/export?set=RIGHT&delimiter=tab")
        assert b"RIGHT." in csv_bytes and b"," in csv_bytes
        assert b"RIGHT." in tsv_bytes and b"\t" in tsv_bytes

        # Failed corrupt DAT upload must preserve existing FRD & DAT intact.
        rev_before_bad_dat = client.revision
        client.json("POST", "/api/workspace/results/dat", b"corrupt non-dat text", headers={
            "Content-Type": "application/octet-stream", "X-File-Name": "broken.dat",
        }, expect_status=400)
        assert client.revision == rev_before_bad_dat
        assert client.json("GET", "/api/workspace")["hasDat"] is True
        print("PASS: M06-T01/T02/T03/T04 analytic external CalculiX solve (U1=0.001), probe, DAT histories & CSV")

        # 5. M05 complete static-solid authoring project + CalculiX export check.
        client.json("POST", "/api/projects", {"name": "M05-Authoring", "activate": True})
        ws2 = client.json("GET", "/api/workspace")
        client.revision = ws2["revision"]
        client.json("POST", "/api/workspace/import", CUBE_INP.encode("utf-8"), headers={
            "Content-Type": "application/octet-stream", "X-File-Extension": ".inp", "X-File-Name": "m05-cube.inp",
            "X-Youngs-Modulus": "210000", "X-Poissons-Ratio": "0.3", "X-Inp-History-Dialect": "Calculix",
        })
        ws2 = client.json("GET", "/api/workspace")
        step1 = ws2["steps"][0]["name"]
        mat_name = ws2["materials"][0]["name"]
        body_region = ws2["sections"][0]["region"]

        client.edit({"action": "material-density-save", "name": mat_name, "e": 210000, "nu": 0.3, "density": 7.85e-9})
        client.edit({"action": "material-plastic-save", "name": mat_name, "hardening": "Isotropic",
                     "plasticPoints": [{"yieldStress": 250, "plasticStrain": 0}, {"yieldStress": 350, "plasticStrain": 0.05}]})
        client.edit({"action": "rp-add", "name": "RP-1", "x": 1.0, "y": 0.5, "z": 0.5})
        client.edit({"action": "constraint-tie-add", "name": "Tie-1", "masterSurface": "LOADED", "slaveSurface": "FIXED_SURF", "positionTolerance": 0.05, "adjust": True})
        client.edit({"action": "constraint-rigid-add", "name": "RB-1", "referencePoint": "RP-1", "regionType": "NodeSetName", "region": "RIGHT"})
        client.edit({"action": "constraint-spring-add", "name": "Spring-1", "region": "FIXED_SURF", "stiffnessPerArea": True, "k1": 100, "k2": 100, "k3": 100})
        client.edit({"action": "interaction-add", "name": "Law-1", "behaviorType": "Linear", "k": 1e6, "frictionCoefficient": 0.2})
        client.edit({"action": "contact-pair-add", "name": "Pair-1", "surfaceInteraction": "Law-1", "method": "SurfaceToSurface",
                     "masterSurface": "LOADED", "slaveSurface": "FIXED_SURF", "smallSliding": True, "adjust": True, "adjustmentSize": 0.01})
        client.edit({"action": "pressure-add", "step": step1, "name": "Press-1", "region": "LOADED", "magnitude": -10.0})
        client.edit({"action": "gravity-add", "step": step1, "name": "Grav-1", "region": body_region, "a1": 0, "a2": -9.81, "a3": 0})
        client.edit({"action": "centrifugal-add", "step": step1, "name": "Cent-1", "region": body_region,
                     "x": 0, "y": 0, "z": 0, "n1": 0, "n2": 0, "n3": 1, "rotationalSpeed": 50})
        client.edit({"action": "rp-force-add", "step": step1, "name": "RP-F", "region": "RP-1", "f1": 5, "f2": 0, "f3": 0})
        client.edit({"action": "step-add", "stepSettings": {"name": "Step-2"}, "copyPrevious": False})
        client.edit({"action": "field-output-add", "step": step1, "name": "Contact-FO",
                     "fieldOutputSettings": {"name": "Contact-FO", "kind": "Contact", "variables": ["CDIS", "CSTR"]}})
        client.edit({"action": "field-output-propagate", "step": step1, "name": "Contact-FO"})
        client.edit({"action": "history-output-add", "step": step1, "name": "Contact-HO",
                     "historyOutputSettings": {"name": "Contact-HO", "kind": "Contact", "variables": ["CDIS", "CF"],
                                               "regionType": "ContactPair", "region": "Pair-1", "totals": "No", "global": True}})
        # Atomic invalid rejection leaves revision unchanged.
        rev_m05 = client.revision
        client.edit({"action": "rp-remove", "name": "RP-1"}, expect_status=400)
        client.edit({"action": "interaction-remove", "name": "Law-1"}, expect_status=400)
        assert client.revision == rev_m05

        _, m05_inp, _ = client.request("GET", "/api/workspace/download/input")
        deck = m05_inp.decode("utf-8")
        for kw in ("*Density", "*Plastic", "*Tie", "*Rigid body", "*Surface interaction", "*Contact pair", "*Dload", "GRAV", "CENTRIF", "*Contact file", "*Contact print"):
            assert kw.lower() in deck.lower(), f"Missing exported keyword {kw}"
        print("PASS: M05-T01/T02/T03/T04 materials, loads, RPs, constraints, contacts, outputs & CalculiX export")

        # 6. M06-T02 Standalone FRD opening in a 3rd project + Server restart durability (M02 + M06-T04).
        client.json("POST", "/api/projects", {"name": "Standalone-FRD", "activate": True})
        ws3 = client.json("GET", "/api/workspace")
        client.revision = ws3["revision"]
        sa = client.json("POST", "/api/workspace/import", frd_path.read_bytes(), headers={
            "Content-Type": "application/octet-stream", "X-File-Extension": ".frd", "X-File-Name": frd_path.name,
        })
        assert sa["standaloneResults"] is True
        ws3 = client.json("GET", "/api/workspace")
        sa_u1 = next(i for i, f in enumerate(ws3["fields"]) if f["name"] == "DISP" and f["component"] == "U1")
        sa_probe = client.json("GET", f"/api/workspace/results/probe?field={sa_u1}&nodeId=2&scale=1")
        assert math.isclose(sa_probe["value"], 0.001, rel_tol=1e-5, abs_tol=1e-10)

        # Restart server and verify durable recovery across all 3 projects.
        stop_server(server)
        server = start_server(work_root)
        projs = client.json("GET", "/api/projects")["projects"]
        assert len(projs) == 3
        first_id = next(p["projectId"] for p in projs if p["name"] not in ("M05-Authoring", "Standalone-FRD"))
        client.json("POST", f"/api/projects/{first_id}/select")
        reopened = client.json("GET", "/api/workspace")
        assert reopened["hasFrd"] and reopened["hasDat"]
        assert reopened["lastHandoff"]["inputSha256"] == manifest["InputSha256"]
        reopened_hist = client.json("GET", "/api/workspace/results/histories")
        assert any(s["set"] == "RIGHT" and s["component"] == "U1" for s in reopened_hist["series"])
        print("PASS: M06 standalone FRD opening and cross-restart durable R1 handoff/FRD/DAT recovery")
    finally:
        stop_server(server)
        shutil.rmtree(work_root, ignore_errors=True)
        shutil.rmtree(solve_dir, ignore_errors=True)


if __name__ == "__main__":
    main()
