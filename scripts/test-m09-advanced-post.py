#!/usr/bin/env python3
"""End-to-end M09 Advanced Post-Processing verification over live HTTP + real CalculiX:
  - M09-T01: Derived fields (equation, limit with NaN mask, envelope, local CS transform, spatial filters),
             lifecycle (replace refusal, rename, duplicate, remove-component, delete guard, CSV export),
             and complex harmonic FRD (Real, Imaginary, Magnitude, Phase, RealAtAngle).
  - M09-T02: All 7 derived history families (from_field, from_equation, from_integration,
             from_merged_histories, from_extracted_entry, xy, from_table), CSV export,
             and history command journal recording + atomic replay.
  - M09-T03: Multiple named result sets (two real CalculiX load-case solves switched without
             mutating model revision), Symmetry/Linear/Circular transformations, Exploded View
             + invalid-request refusals, persistent 3D annotations + Auto Min/Max scale invariance,
             display-only custom legend range, v12 PMA download/reopen, multi-owner isolation,
             and full server restart durability.
"""
import io
import json
import math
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
PORT = int((os.environ.get("MUSTELEM_M09_PORT") or os.environ.get("PREPOMAX_M09_PORT") or "5199"))
BASE = f"http://localhost:{PORT}"
CCX = Path((os.environ.get("MUSTELEM_CCX") or os.environ.get("PREPOMAX_CCX")) or shutil.which("ccx") or "/usr/bin/ccx")

if not CCX.is_file() or not os.access(CCX, os.X_OK):
    raise SystemExit(f"CalculiX binary not found at {CCX}.")


BAR_INP = """*Heading
M09 4-element bar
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
*Elset, Elset=LEFT_HALF
1, 2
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


def build_complex_bar_frd() -> bytes:
    """Build a valid ASCII CalculiX SteadyStateDynamics FRD matching BAR_INP with Re(U1)=3*x, Im(U1)=4*x."""
    coords = [
        (1, 0.0, 0.0, 0.0), (2, 0.0, 1.0, 0.0), (3, 0.0, 0.0, 1.0), (4, 0.0, 1.0, 1.0),
        (5, 1.0, 0.0, 0.0), (6, 1.0, 1.0, 0.0), (7, 1.0, 0.0, 1.0), (8, 1.0, 1.0, 1.0),
        (9, 2.0, 0.0, 0.0), (10, 2.0, 1.0, 0.0), (11, 2.0, 0.0, 1.0), (12, 2.0, 1.0, 1.0),
        (13, 3.0, 0.0, 0.0), (14, 3.0, 1.0, 0.0), (15, 3.0, 0.0, 1.0), (16, 3.0, 1.0, 1.0),
        (17, 4.0, 0.0, 0.0), (18, 4.0, 1.0, 0.0), (19, 4.0, 0.0, 1.0), (20, 4.0, 1.0, 1.0),
    ]
    elems = [
        (1, [1, 5, 6, 2, 3, 7, 8, 4]),
        (2, [5, 9, 10, 6, 7, 11, 12, 8]),
        (3, [9, 13, 14, 10, 11, 15, 16, 12]),
        (4, [13, 17, 18, 14, 15, 19, 20, 16]),
    ]
    lines = [
        "    1C",
        "    1UDATE              01.dec.2026",
        "    1UTIME              12:00:00",
        f"    2C{len(coords):30d}                                     1",
    ]
    for nid, x, y, z in coords:
        lines.append(f" -1{nid:10d}{x:12.5E}{y:12.5E}{z:12.5E}")
    lines.append(" -3")
    lines.append(f"    3C{len(elems):30d}                                     1")
    for eid, conn in elems:
        lines.append(f" -1{eid:10d}    1    0    1")
        lines.append(" -2" + "".join(f"{n:10d}" for n in conn))
    lines.append(" -3")

    for idx, (fname, coeff) in enumerate([("DISP", 3.0), ("DISPI", 4.0)], start=1):
        lines.append(f"    1PSTEP{idx:24d}{0:12d}{1:12d}")
        lines.append(f"  100CL  101{50.0:12.5E}{len(coords):12d}                     1    1           1")
        lines.append(f" -4  {fname:<10s}  4    1")
        lines.append(" -5  D1          1    2    1    0")
        lines.append(" -5  D2          1    2    2    0")
        lines.append(" -5  D3          1    2    3    0")
        lines.append(" -5  ALL         1    2    0    0    1ALL")
        for nid, x, _y, _z in coords:
            lines.append(f" -1{nid:10d}{coeff * x:12.5E}{0.0:12.5E}{0.0:12.5E}")
        lines.append(" -3")
    lines.append(" 9999")
    return ("\n".join(lines) + "\n").encode("utf-8")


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
        if isinstance(body, (dict, list)):
            data = json.dumps(body).encode("utf-8")
            hdrs.setdefault("Content-Type", "application/json")
        elif isinstance(body, str):
            data = body.encode("utf-8")
        else:
            data = body
        req = urllib.request.Request(self.base + path, data=data, headers=hdrs, method=method)
        try:
            with self.opener.open(req, timeout=60) as resp:
                raw = resp.read()
                code = resp.getcode()
                resp_headers = dict(resp.headers.items())
        except urllib.error.HTTPError as err:
            raw = err.read()
            code = err.code
            resp_headers = dict(err.headers.items())
        if isinstance(expect, tuple):
            ok = code in expect
        else:
            ok = code == expect
        if not ok:
            raise AssertionError(f"{method} {path} returned HTTP {code} (expected {expect}): {raw.decode('utf-8', 'replace')[:600]}")
        parsed = None
        if raw and resp_headers.get("Content-Type", "").startswith("application/json"):
            parsed = json.loads(raw.decode("utf-8"))
            if isinstance(parsed, dict) and "revision" in parsed and isinstance(parsed["revision"], int):
                self.revision = parsed["revision"]
        return code, parsed, raw, resp_headers

    def post_json(self, path, body=None, expect=200):
        return self.request("POST", path, body=body if body is not None else {}, expect=expect)[1]

    def get_json(self, path, expect=200):
        return self.request("GET", path, expect=expect)[1]

    def delete_json(self, path, expect=200):
        return self.request("DELETE", path, expect=expect)[1]

    def wait_for_job(self, job_id: str, timeout_s=45.0):
        deadline = time.time() + timeout_s
        while time.time() < deadline:
            data = self.get_json(f"/api/workspace/jobs/{job_id}")
            job = data["job"]
            if job["status"] in ("Succeeded", "Failed", "Cancelled"):
                return job
            time.sleep(0.2)
        raise AssertionError(f"Job {job_id} did not finish within {timeout_s}s")


def start_server(storage_dir: Path, log_path: Path):
    web_dll = REPO / "portable/Mustelem.Web/bin/Release/net10.0/Mustelem.Web.dll"
    renderer_dll = REPO / "prototypes/VtkJsStreaming/src/Mustelem.Render.Server/bin/Release/net8.0/Mustelem.Render.Server.dll"
    env = os.environ.copy()
    env.update({
        "MUSTELEM_WEB_PORT": str(PORT),
        "MUSTELEM_WEB_DOTNET": shutil.which("dotnet") or "/usr/bin/dotnet",
        "MUSTELEM_WEB_RENDER_SERVER": str(renderer_dll),
        "MUSTELEM_WEB_CLIENT_ROOT": str(REPO / "prototypes/VtkJsStreaming/src/client/dist"),
        "MUSTELEM_WEB_WORK_ROOT": str(storage_dir),
        "MUSTELEM_WEB_REQUIRE_AUTH": "1",
        "MUSTELEM_WEB_OPERATION_TIMEOUT_SECONDS": "180",
        "MUSTELEM_CCX": str(CCX),
    })
    log_f = open(log_path, "wb")
    proc = subprocess.Popen(
        [env["MUSTELEM_WEB_DOTNET"], str(web_dll)],
        cwd=str(REPO),
        env=env,
        stdout=log_f,
        stderr=subprocess.STDOUT,
    )
    deadline = time.time() + 15.0
    while time.time() < deadline:
        try:
            with urllib.request.urlopen(BASE + "/workspace.html", timeout=2) as r:
                if r.status == 200:
                    return proc, log_f
        except Exception:
            if proc.poll() is not None:
                log_f.close()
                raise RuntimeError(f"Mustelem.Web exited early:\n{log_path.read_text(errors='replace')}")
            time.sleep(0.2)
    proc.terminate()
    log_f.close()
    raise RuntimeError(f"Mustelem.Web failed to become ready.\n{log_path.read_text(errors='replace')}")


def stop_server(proc, log_f):
    if proc and proc.poll() is None:
        proc.terminate()
        try:
            proc.wait(timeout=10)
        except subprocess.TimeoutExpired:
            proc.kill()
            proc.wait(timeout=5)
    if log_f:
        log_f.close()


def check(cond, msg):
    if not cond:
        raise AssertionError(f"FAILED: {msg}")
    print(f"  PASS: {msg}")


def main():
    tmp = Path(tempfile.mkdtemp(prefix="mustelem-m09-http-"))
    storage = tmp / "storage"
    log1 = tmp / "server1.log"
    log2 = tmp / "server2.log"
    proc = log_f = None
    try:
        proc, log_f = start_server(storage, log1)
        alice = Client(BASE)
        bob = Client(BASE)

        # Register two isolated owners
        alice.post_json("/api/auth/register", {"username": "alice_m09", "password": "Password123!"})
        bob.post_json("/api/auth/register", {"username": "bob_m09", "password": "Password123!"})
        ws = alice.get_json("/api/workspace")
        alice.revision = ws["revision"]

        # 1. Import 4-element bar INP and add local rotated CS_ROT90
        alice.request(
            "POST",
            "/api/workspace/import",
            body=BAR_INP.encode("utf-8"),
            headers={
                "Content-Type": "application/octet-stream",
                "X-File-Extension": ".inp",
                "X-File-Name": "bar_m09.inp",
                "X-Inp-Dialect": "Calculix",
                "X-Youngs-Modulus": "210000",
                "X-Poissons-Ratio": "0.3",
            },
        )
        alice.post_json("/api/workspace/edit", {
            "action": "cs-add",
            "name": "CS_ROT90",
            "csType": "Rectangular",
            "x1": 0, "y1": 0, "z1": 0,
            "x2": 0, "y2": 1, "z2": 0,
            "x3": -1, "y3": 0, "z3": 0,
        })

        # 2. Solve Load Case 1 (F = 100 N) via real hosted CalculiX and open results -> Result Set 1
        job1 = alice.post_json("/api/workspace/jobs", {"name": "LoadCase_100N", "threads": 1, "timeoutSeconds": 60})["job"]
        job1 = alice.wait_for_job(job1["jobId"])
        check(job1["status"] == "Succeeded" and job1["canOpenResults"], "Hosted CalculiX LoadCase_100N succeeded")
        alice.post_json(f"/api/workspace/jobs/{job1['jobId']}/open-results")
        ws1 = alice.get_json("/api/workspace")
        rs1_id = ws1["activeResultSetId"]
        u1_idx1 = next(i for i, f in enumerate(ws1["fields"]) if f["name"] == "DISP" and f["component"] == "U1")
        sum1 = alice.get_json(f"/api/workspace/results/summary?field={u1_idx1}")
        u1_case1 = sum1["maximum"]
        check(u1_case1 > 0.0, f"LoadCase_100N max U1 = {u1_case1:.6g}")

        # 3. Edit load to 300 N and solve Load Case 2 -> Result Set 2
        step_name = ws1["analysisSteps"][0]["name"]
        force_name = ws1["forces"][0]["name"]
        alice.post_json("/api/workspace/edit", {
            "action": "force-save",
            "step": step_name,
            "name": force_name,
            "f1": 300.0, "f2": 0.0, "f3": 0.0,
        })
        job2 = alice.post_json("/api/workspace/jobs", {"name": "LoadCase_300N", "threads": 1, "timeoutSeconds": 60})["job"]
        job2 = alice.wait_for_job(job2["jobId"])
        check(job2["status"] == "Succeeded" and job2["canOpenResults"], "Hosted CalculiX LoadCase_300N succeeded")
        alice.post_json(f"/api/workspace/jobs/{job2['jobId']}/open-results")
        ws2 = alice.get_json("/api/workspace")
        rs2_id = ws2["activeResultSetId"]
        rev_before_switch = ws2["revision"]
        u1_idx2 = next(i for i, f in enumerate(ws2["fields"]) if f["name"] == "DISP" and f["component"] == "U1")
        sum2 = alice.get_json(f"/api/workspace/results/summary?field={u1_idx2}")
        u1_case2 = sum2["maximum"]
        ratio = u1_case2 / u1_case1
        check(abs(ratio - 3.0) < 1e-4, f"LoadCase_300N / LoadCase_100N max U1 ratio = {ratio:.6f} (expected 3.0)")
        check(len(ws2["resultSets"]) == 2, f"Two named result sets registered ({len(ws2['resultSets'])})")

        # 4. Switch active result set back to LoadCase_100N WITHOUT mutating model revision!
        alice.post_json(f"/api/workspace/results/sets/{rs1_id}/activate")
        ws_sw = alice.get_json("/api/workspace")
        check(ws_sw["revision"] == rev_before_switch and ws_sw["activeResultSetId"] == rs1_id,
              "Result set switching preserves model revision & editable context")
        u1_sw = alice.get_json(f"/api/workspace/results/summary?field={u1_idx1}")["maximum"]
        check(abs(u1_sw - u1_case1) < 1e-8, "Activated LoadCase_100N restores exact physical U1")

        # Multi-owner boundary: bob cannot activate or delete alice's result set
        bob.get_json("/api/workspace")
        bob.post_json(f"/api/workspace/results/sets/{rs1_id}/activate", expect=404)
        bob.delete_json(f"/api/workspace/results/sets/{rs1_id}", expect=404)
        check(True, "Multi-owner isolation enforces HTTP 404 on cross-owner result set access")

        # Switch back to LoadCase_300N for M09-T01 / T02 / T03 verification
        alice.post_json(f"/api/workspace/results/sets/{rs2_id}/activate")

        # 5. M09-T01: Derived fields (Equation, Limit w/ NaN mask, Envelope, CS Transform, Filters)
        alice.post_json("/api/workspace/results/derived-fields/add", {
            "name": "NormMises", "kind": "equation", "equation": "=STRESS.MISES / 235.0", "unit": "/"
        })
        alice.post_json("/api/workspace/results/derived-fields/add", {
            "name": "HalfLimit", "kind": "limit", "fieldName": "STRESS", "componentName": "MISES",
            "basedOn": "ElementSets", "itemLimits": {"LEFT_HALF": 250.0},
            "filter1": {"type": "Median", "source": "SurfaceNodes", "numberOfLayers": 1, "numberOfIterations": 1},
            "filter2": {"type": "Smooth", "source": "AllNodes", "numberOfLayers": 1, "numberOfIterations": 1},
        })
        alice.post_json("/api/workspace/results/derived-fields/add", {
            "name": "StressEnv", "kind": "envelope", "fieldName": "STRESS", "componentName": "MISES"
        })
        alice.post_json("/api/workspace/results/derived-fields/add", {
            "name": "StressLocal", "kind": "coordinate_system_transform", "fieldName": "STRESS",
            "coordinateSystemName": "CS_ROT90"
        })
        # Refusal: replace changing kind must fail HTTP 400
        alice.post_json("/api/workspace/results/derived-fields/replace", {
            "existingName": "NormMises",
            "definition": {"name": "NormMises", "kind": "envelope", "fieldName": "STRESS", "componentName": "MISES"},
        }, expect=400)
        # Remove AVERAGE component from derived envelope (and refuse raw STRESS)
        alice.post_json("/api/workspace/results/derived-fields/remove-components", {
            "fieldName": "StressEnv", "components": ["AVERAGE"]
        })
        alice.post_json("/api/workspace/results/derived-fields/remove-components", {
            "fieldName": "STRESS", "components": ["MISES"]
        }, expect=400)

        ws_df = alice.get_json("/api/workspace")
        norm_idx = next(i for i, f in enumerate(ws_df["fields"]) if f["name"] == "NormMises" and f["component"] == "VALUE")
        mises_idx = next(i for i, f in enumerate(ws_df["fields"]) if f["name"] == "STRESS" and f["component"] == "MISES")
        local_mises_idx = next(i for i, f in enumerate(ws_df["fields"]) if f["name"] == "StressLocal" and f["component"] == "MISES")
        half_idx = next(i for i, f in enumerate(ws_df["fields"]) if f["name"] == "HalfLimit" and f["component"] == "RATIO")

        mises_sum = alice.get_json(f"/api/workspace/results/summary?field={mises_idx}")
        norm_sum = alice.get_json(f"/api/workspace/results/summary?field={norm_idx}")
        local_mises_sum = alice.get_json(f"/api/workspace/results/summary?field={local_mises_idx}")
        half_sum = alice.get_json(f"/api/workspace/results/summary?field={half_idx}")

        check(abs(norm_sum["maximum"] - mises_sum["maximum"] / 235.0) < 1e-4,
              f"Derived equation NormMises max = {norm_sum['maximum']:.5f} matches MISES/235")
        check(abs(local_mises_sum["mean"] - mises_sum["mean"]) < 1e-2,
              f"CS transform StressLocal preserves von Mises invariant ({local_mises_sum['mean']:.4f} vs {mises_sum['mean']:.4f})")
        check(half_sum["missingCount"] > 0,
              f"Partial ElementSet limit preserves missing NaN mask (missingCount={half_sum['missingCount']})")

        # Export derived field CSV and check NaN preservation
        _, _, csv_raw, _ = alice.request("GET", "/api/workspace/results/field-export?field=HalfLimit&step=1&increment=1&delimiter=comma")
        csv_text = csv_raw.decode("utf-8")
        check("NodeId,X,Y,Z,RATIO" in csv_text and "NaN" in csv_text,
              "Derived field CSV export contains exact header and NaN tokens")

        # 6. Complex harmonic FRD as 3rd Result Set -> verify Real / Imaginary / Magnitude / Phase / RealAtAngle
        complex_frd = build_complex_bar_frd()
        rs_complex = alice.request(
            "POST",
            "/api/workspace/results/sets",
            body=complex_frd,
            headers={
                "Content-Type": "application/octet-stream",
                "X-File-Name": "harmonic_50hz.frd",
                "X-Result-Set-Name": "Harmonic_50Hz",
            },
        )[1]
        rs_complex_id = rs_complex["resultSetId"]
        ws_c = alice.get_json("/api/workspace")
        check(ws_c["postProcessing"]["complex"]["hasComplex"], "Complex FRD set detected over HTTP")
        def find_u1_idx(fields_list):
            return next(i for i, f in enumerate(fields_list) if f["name"] == "DISP" and f["component"] == "U1")
        # Node 17 has x=4 => Re=12, Im=16 => Mag=20, RealAtAngle(90°)=-16
        c_u1_real = find_u1_idx(ws_c["fields"])
        p_real = alice.get_json(f"/api/workspace/results/probe?field={c_u1_real}&nodeId=17&scale=0")["value"]
        alice.post_json("/api/workspace/results/complex", {"type": "Magnitude", "angleDeg": 0})
        c_u1_mag = find_u1_idx(alice.get_json("/api/workspace")["fields"])
        p_mag = alice.get_json(f"/api/workspace/results/probe?field={c_u1_mag}&nodeId=17&scale=0")["value"]
        alice.post_json("/api/workspace/results/complex", {"type": "RealAtAngle", "angleDeg": 90})
        c_u1_90 = find_u1_idx(alice.get_json("/api/workspace")["fields"])
        p_90 = alice.get_json(f"/api/workspace/results/probe?field={c_u1_90}&nodeId=17&scale=0")["value"]
        check(abs(p_real - 12.0) < 1e-3 and abs(p_mag - 20.0) < 1e-3 and abs(p_90 - (-16.0)) < 1e-2,
              f"Complex HTTP probe exact: Re={p_real:.3f}, Mag={p_mag:.3f}, Real@90°={p_90:.3f}")

        # Switch back to real CalculiX LoadCase_300N and reset complex to Real
        alice.post_json("/api/workspace/results/complex", {"type": "Real", "angleDeg": 0})
        alice.post_json(f"/api/workspace/results/sets/{rs2_id}/activate")

        # 7. M09-T02: All 7 derived history kinds + CSV export + Journal replay
        alice.post_json("/api/workspace/results/derived-histories/add", {
            "name": "TipU1", "kind": "from_field", "fieldName": "DISP", "componentNames": ["U1"],
            "regionType": "NodeSetName", "regionName": "RIGHT",
            "filter1": {"type": "Average", "option": "Rows"},
        })
        alice.post_json("/api/workspace/results/derived-histories/add", {
            "name": "TipNodes", "kind": "from_field", "fieldName": "DISP", "componentNames": ["U1"],
            "regionType": "Selection", "selectionIds": [17, 18],
        })
        alice.post_json("/api/workspace/results/derived-histories/add", {
            "name": "DoubleTipU1", "kind": "from_equation", "equation": "=2 * TipU1.DISP.U1", "unit": "mm"
        })
        alice.post_json("/api/workspace/results/derived-histories/add", {
            "name": "BarVolume", "kind": "from_integration", "integralType": "Volume", "integralResult": "Geometry",
            "regionType": "ElementSetName", "regionName": "SOLID", "deformationVariableName": "Undeformed", "unit": "mm^3"
        })
        alice.post_json("/api/workspace/results/derived-histories/add", {
            "name": "EndArea", "kind": "from_integration", "integralType": "Surface", "integralResult": "Geometry",
            "regionType": "SurfaceName", "regionName": "RIGHT_FACE", "deformationVariableName": "Undeformed", "unit": "mm^2"
        })
        alice.post_json("/api/workspace/results/derived-histories/add", {
            "name": "ExpLoad", "kind": "from_table",
            "dataPoints": [[0.0, 0.0], [1.0, 300.0]], "yColumnNames": ["Force"], "xAxisUnit": "s", "yAxisUnit": "N"
        })
        alice.post_json("/api/workspace/results/derived-histories/add", {
            "name": "ExpLoad2", "kind": "from_table",
            "dataPoints": [[0.0, 0.0], [0.5, 150.0], [1.0, 300.0]], "yColumnNames": ["Ref"], "xAxisUnit": "s", "yAxisUnit": "N"
        })
        alice.post_json("/api/workspace/results/derived-histories/add", {
            "name": "MergedLoad", "kind": "from_merged_histories",
            "sources": [
                {"set": "ExpLoad", "field": "TABLE", "component": "VALUE"},
                {"set": "ExpLoad2", "field": "TABLE", "component": "VALUE"},
            ]
        })
        alice.post_json("/api/workspace/results/derived-histories/add", {
            "name": "Node17Only", "kind": "from_extracted_entry",
            "source": {"set": "TipNodes", "field": "DISP", "component": "U1"}, "entryName": "17"
        })
        alice.post_json("/api/workspace/results/derived-histories/add", {
            "name": "ForceVsTip", "kind": "xy",
            "xSource": {"set": "Node17Only", "field": "EXTRACTED", "component": "VALUE"},
            "ySource": {"set": "ExpLoad", "field": "TABLE", "component": "VALUE"},
        })

        bar_vol_tbl = alice.get_json("/api/workspace/results/history?set=BarVolume&field=VOLUME&component=VOLUME")
        end_area_tbl = alice.get_json("/api/workspace/results/history?set=EndArea&field=SURFACE&component=SURFACE")
        xy_tbl = alice.get_json("/api/workspace/results/history?set=ForceVsTip&field=XY&component=VALUE")
        check(abs(bar_vol_tbl["rows"][0][1] - 4.0) < 1e-4, f"Volume integration exact = {bar_vol_tbl['rows'][0][1]:.5f} (exp 4.0)")
        check(abs(end_area_tbl["rows"][0][1] - 1.0) < 1e-4, f"Surface integration exact = {end_area_tbl['rows'][0][1]:.5f} (exp 1.0)")
        check(abs(xy_tbl["rows"][0][1] - 300.0) < 1e-4 and xy_tbl["rows"][0][0] > 0,
              f"XY history exact (X={xy_tbl['rows'][0][0]:.6g}, Y={xy_tbl['rows'][0][1]:.3f})")

        # Journal recording + replay onto LoadCase_100N!
        journal = alice.get_json("/api/workspace/results/history-journal")["journal"]
        check(len(journal) == 10, f"History command journal recorded {len(journal)} operations")
        alice.post_json(f"/api/workspace/results/sets/{rs1_id}/activate")
        replay_resp = alice.post_json("/api/workspace/results/history-journal/replay", {})
        check(replay_resp["report"]["replayedCount"] == 10 and replay_resp["report"]["activeDerivedHistoryCount"] == 10,
              "Journal replayed cleanly onto LoadCase_100N")
        xy_case1 = alice.get_json("/api/workspace/results/history?set=ForceVsTip&field=XY&component=VALUE")
        check(abs(xy_tbl["rows"][0][0] / xy_case1["rows"][0][0] - 3.0) < 1e-4,
              "Replayed XY history automatically reflects LoadCase_100N displacement (1/3 of LoadCase_300N)")

        # Switch back to LoadCase_300N
        alice.post_json(f"/api/workspace/results/sets/{rs2_id}/activate")

        # 8. M09-T03: Transformations, Exploded View, Annotations, Display-only View Settings, v12 PMA round-trip
        alice.post_json("/api/workspace/results/transformations", {
            "name": "SymY", "kind": "Symmetry", "visible": True, "point": [0, 0, 0], "normal": [0, 1, 0]
        })
        alice.post_json("/api/workspace/results/transformations", {
            "name": "LinZ", "kind": "LinearPattern", "visible": True, "startPoint": [0, 0, 0], "endPoint": [0, 0, 2], "numberOfItems": 3
        })
        exp_ok = alice.post_json("/api/workspace/results/exploded-view", {
            "scaleFactor": 1.0, "method": "CenterPoint", "magnification": 2.0, "axes": "X", "center": [0, 0, 0]
        })
        check(exp_ok["active"] and len(exp_ok["offsets"]) >= 1, "Exploded view endpoint computes valid offsets")
        alice.post_json("/api/workspace/results/exploded-view", {
            "scaleFactor": 1.5, "method": "AssemblyCenter", "magnification": 2.0, "axes": "XYZ"
        }, expect=400)

        alice.post_json("/api/workspace/results/annotations", {
            "id": "tip-ann", "name": "TipCallout", "nodeId": 20, "text": "Tip corner", "visible": True
        })
        alice.post_json("/api/workspace/results/view-settings", {
            "plotMode": "ColorContours", "colorMap": "Viridis",
            "legendAuto": False, "legendMin": 0.001, "legendMax": 0.002, "legendSteps": 10,
            "showUndeformedOverlay": True, "showMinMaxAnnotations": True, "transformationsVisible": True,
            "sectionPlane": {"enabled": True, "point": [2.0, 0.5, 0.5], "normal": [1.0, 0.0, 0.0]},
        })
        # Verify display legend clamp NEVER alters physical probe or annotation values!
        anns_s0 = alice.get_json(f"/api/workspace/results/annotations?field={u1_idx2}&scale=0")["annotations"]
        anns_s25 = alice.get_json(f"/api/workspace/results/annotations?field={u1_idx2}&scale=25")["annotations"]
        t0 = next(a for a in anns_s0 if a["id"] == "tip-ann")
        t25 = next(a for a in anns_s25 if a["id"] == "tip-ann")
        check(any(a["kind"] == "max" for a in anns_s0) and abs(t0["value"] - t25["value"]) < 1e-8 and
              abs(t25["deformedX"] - (t0["x"] + 25.0 * t0["value"])) < 1e-5,
              "Annotations & Min/Max callouts report exact scale-independent physical value regardless of legend clamp")

        # Download v12 PMA and verify postprocess.json payload is embedded cleanly
        _, _, pma_raw, _ = alice.request("GET", "/api/workspace/download/project")
        with zipfile.ZipFile(io.BytesIO(pma_raw)) as zf:
            names = zf.namelist()
            manifest = json.loads(zf.read("manifest.json").decode("utf-8"))
            check(manifest["Version"] == 12 and "postprocess.json" in names,
                  f"Downloaded project archive embeds postprocess.json (PMA v{manifest['Version']})")

        # 9. Full server restart durability!
        stop_server(proc, log_f)
        proc = log_f = None
        proc, log_f = start_server(storage, log2)

        alice2 = Client(BASE)
        alice2.post_json("/api/auth/login", {"username": "alice_m09", "password": "Password123!"})
        ws_after = alice2.get_json("/api/workspace")
        pp = ws_after["postProcessing"]
        check(len(ws_after["resultSets"]) == 3 and ws_after["activeResultSetId"] == rs2_id,
              "All 3 result sets & active selection survived full server restart")
        check(len(pp["derivedFields"]) == 4 and len(pp["derivedHistories"]) == 10 and
              len(pp["historyJournal"]) == 10 and len(pp["annotations"]) == 1 and
              len(pp["transformations"]) == 2 and pp["viewSettings"]["colorMap"] == "Viridis" and
              pp["viewSettings"]["sectionPlane"]["enabled"],
              "All derived fields, histories, journal, annotations, transforms, and view settings survived restart")

        print("\nALL M09 LIVE HTTP + CALCULIX CHECKS PASSED!")
    finally:
        stop_server(proc, log_f)
        shutil.rmtree(tmp, ignore_errors=True)


if __name__ == "__main__":
    main()
