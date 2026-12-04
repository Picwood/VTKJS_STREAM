#!/usr/bin/env python3
"""
End-to-end HTTP acceptance test for Mustelem.Web vertex-morphing thickness optimization:
  - Boots Mustelem.Web on an ephemeral localhost port
  - Uploads verbatim single-step CalculiX .inp decks (linear static + nonlinear NLGEOM contact + B32 beam)
  - Exercises /optimize/upload-inp, /inspect, /preview, /jobs (PARDISO & PaStiX), /verify,
    /open-iteration (thickened 3D FRD loading), and /export-inp (verbatim lossless *NODE patching).
"""

import http.cookiejar
import json
import os
import shutil
import socket
import subprocess
import sys
import tempfile
import time
import urllib.error
import urllib.request
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
WEB_DLL = ROOT / "portable" / "Mustelem.Web" / "bin" / "Release" / "net10.0" / "Mustelem.Web.dll"
RENDER_DLL = ROOT / "portable" / "Mustelem.ViewerHost" / "bin" / "Release" / "net10.0" / "Mustelem.ViewerHost.dll"
CLIENT_DIST = ROOT / "prototypes" / "VtkJsStreaming" / "src" / "client" / "dist"
CCX_OPTIM = ROOT / "CalculiX" / "ccx_2.23_Optim" / "ccx_2.21_MT_pardiso_pastix_optim"


def pick_free_port() -> int:
    with socket.socket(socket.AF_INET, socket.SOCK_STREAM) as s:
        s.bind(("127.0.0.1", 0))
        return s.getsockname()[1]


def format_id_lines(ids, per_line=10):
    return "\n".join(
        ", ".join(str(x) for x in ids[i : i + per_line])
        for i in range(0, len(ids), per_line)
    )


def build_linear_cantilever_inp() -> str:
    """4x2x2 C3D8 cantilever beam (L=40, W=20, H=10) loaded at tip, TOP_SURF morphable."""
    nx, ny, nz = 4, 2, 2
    dx, dy, dz = 10.0, 10.0, 5.0
    lines = ["*HEADING", "Linear static cantilever for web optimize E2E", "*NODE"]
    grid = {}
    nid = 1
    for k in range(nz + 1):
        for j in range(ny + 1):
            for i in range(nx + 1):
                grid[(i, j, k)] = nid
                lines.append(f"{nid}, {i * dx:.6f}, {j * dy:.6f}, {k * dz:.6f}")
                nid += 1

    lines.append("*ELEMENT, TYPE=C3D8, ELSET=EALL")
    eid = 1
    top_elems = []
    for k in range(nz):
        for j in range(ny):
            for i in range(nx):
                n1 = grid[(i, j, k)]
                n2 = grid[(i + 1, j, k)]
                n3 = grid[(i + 1, j + 1, k)]
                n4 = grid[(i, j + 1, k)]
                n5 = grid[(i, j, k + 1)]
                n6 = grid[(i + 1, j, k + 1)]
                n7 = grid[(i + 1, j + 1, k + 1)]
                n8 = grid[(i, j + 1, k + 1)]
                lines.append(f"{eid}, {n1}, {n2}, {n3}, {n4}, {n5}, {n6}, {n7}, {n8}")
                if k == nz - 1:
                    top_elems.append(eid)
                eid += 1

    fix_nodes = [grid[(0, j, k)] for j in range(ny + 1) for k in range(nz + 1)]
    tip_nodes = [grid[(nx, j, k)] for j in range(ny + 1) for k in range(nz + 1)]
    lines.append("*NSET, NSET=NFIX")
    lines.append(format_id_lines(fix_nodes))
    lines.append("*NSET, NSET=NTIP")
    lines.append(format_id_lines(tip_nodes))
    lines.append("*ELSET, ELSET=ETOP")
    lines.append(format_id_lines(top_elems))
    lines.append("*SURFACE, NAME=TOP_SURF, TYPE=ELEMENT")
    lines.append("ETOP, S2")
    lines.append("*MATERIAL, NAME=STEEL")
    lines.append("*ELASTIC")
    lines.append("210000., 0.3")
    lines.append("*SOLID SECTION, ELSET=EALL, MATERIAL=STEEL")
    lines.append("*BOUNDARY")
    lines.append("NFIX, 1, 3")
    lines.append("*STEP")
    lines.append("*STATIC")
    lines.append("*CLOAD")
    for n in tip_nodes:
        lines.append(f"{n}, 3, -250.0")
    lines.append("*NODE FILE")
    lines.append("U")
    lines.append("*EL FILE")
    lines.append("S")
    lines.append("*END STEP")
    return "\n".join(lines) + "\n"


def build_two_surface_cantilever_inp() -> str:
    """6x2x2 C3D8 cantilever (L=60, W=20, H=10) with two adjacent top surfaces: SURF_ROOT (x=0..30) and SURF_TIP (x=30..60)."""
    nx, ny, nz = 6, 2, 2
    dx, dy, dz = 10.0, 10.0, 5.0
    lines = ["*HEADING", "Two-surface cantilever for multi-mode SLP & coupled E2E", "*NODE"]
    grid = {}
    nid = 1
    for k in range(nz + 1):
        for j in range(ny + 1):
            for i in range(nx + 1):
                grid[(i, j, k)] = nid
                lines.append(f"{nid}, {i * dx:.6f}, {j * dy:.6f}, {k * dz:.6f}")
                nid += 1

    lines.append("*ELEMENT, TYPE=C3D8, ELSET=EALL")
    eid = 1
    root_elems = []
    tip_elems = []
    for k in range(nz):
        for j in range(ny):
            for i in range(nx):
                n1 = grid[(i, j, k)]
                n2 = grid[(i + 1, j, k)]
                n3 = grid[(i + 1, j + 1, k)]
                n4 = grid[(i, j + 1, k)]
                n5 = grid[(i, j, k + 1)]
                n6 = grid[(i + 1, j, k + 1)]
                n7 = grid[(i + 1, j + 1, k + 1)]
                n8 = grid[(i, j + 1, k + 1)]
                lines.append(f"{eid}, {n1}, {n2}, {n3}, {n4}, {n5}, {n6}, {n7}, {n8}")
                if k == nz - 1:
                    if i < 3:
                        root_elems.append(eid)
                    else:
                        tip_elems.append(eid)
                eid += 1

    fix_nodes = [grid[(0, j, k)] for j in range(ny + 1) for k in range(nz + 1)]
    tip_nodes = [grid[(nx, j, k)] for j in range(ny + 1) for k in range(nz + 1)]
    lines.append("*NSET, NSET=NFIX")
    lines.append(format_id_lines(fix_nodes))
    lines.append("*NSET, NSET=NTIP")
    lines.append(format_id_lines(tip_nodes))
    lines.append("*ELSET, ELSET=EROOT")
    lines.append(format_id_lines(root_elems))
    lines.append("*ELSET, ELSET=ETIP")
    lines.append(format_id_lines(tip_elems))
    lines.append("*SURFACE, NAME=SURF_ROOT, TYPE=ELEMENT")
    lines.append("EROOT, S2")
    lines.append("*SURFACE, NAME=SURF_TIP, TYPE=ELEMENT")
    lines.append("ETIP, S2")
    lines.append("*MATERIAL, NAME=STEEL")
    lines.append("*ELASTIC")
    lines.append("210000., 0.3")
    lines.append("*SOLID SECTION, ELSET=EALL, MATERIAL=STEEL")
    lines.append("*BOUNDARY")
    lines.append("NFIX, 1, 3")
    lines.append("*STEP")
    lines.append("*STATIC")
    lines.append("*CLOAD")
    for n in tip_nodes:
        lines.append(f"{n}, 3, -200.0")
    lines.append("*NODE FILE")
    lines.append("U")
    lines.append("*EL FILE")
    lines.append("S")
    lines.append("*END STEP")
    return "\n".join(lines) + "\n"


def build_nl_contact_beam_inp() -> str:
    """
    Single-step NLGEOM cantilever solid block (4x2x2 C3D8) with a lower contact pad
    (surface-to-surface frictional contact mu=0.2) + a separate B32 beam element.
    """
    nx, ny, nz = 4, 2, 2
    dx, dy, dz = 10.0, 10.0, 5.0
    lines = ["*HEADING", "NLGEOM frictional contact + B32 beam deck", "*NODE"]
    grid = {}
    nid = 1
    for k in range(nz + 1):
        for j in range(ny + 1):
            for i in range(nx + 1):
                grid[(i, j, k)] = nid
                lines.append(f"{nid}, {i * dx:.6f}, {j * dy:.6f}, {k * dz:.6f}")
                nid += 1

    # Lower rigid-like contact pad under x in [20, 40], z in [-5, -0.12]
    pad = {}
    for k in range(2):
        for j in range(ny + 1):
            for i in range(3):
                pad[(i, j, k)] = nid
                z = -5.0 if k == 0 else -0.12
                lines.append(f"{nid}, {(2 + i) * dx:.6f}, {j * dy:.6f}, {z:.6f}")
                nid += 1

    # Companion B32 beam (must stay protected and verbatim in export)
    b1, b2, b3 = nid, nid + 1, nid + 2
    lines.append(f"{b1}, 0.0, -15.0, 0.0")
    lines.append(f"{b2}, 10.0, -15.0, 0.0")
    lines.append(f"{b3}, 20.0, -15.0, 0.0")

    lines.append("*ELEMENT, TYPE=C3D8, ELSET=EBLOCK")
    eid = 1
    top_elems = []
    bot_contact_elems = []
    for k in range(nz):
        for j in range(ny):
            for i in range(nx):
                n1 = grid[(i, j, k)]
                n2 = grid[(i + 1, j, k)]
                n3 = grid[(i + 1, j + 1, k)]
                n4 = grid[(i, j + 1, k)]
                n5 = grid[(i, j, k + 1)]
                n6 = grid[(i + 1, j, k + 1)]
                n7 = grid[(i + 1, j + 1, k + 1)]
                n8 = grid[(i, j + 1, k + 1)]
                lines.append(f"{eid}, {n1}, {n2}, {n3}, {n4}, {n5}, {n6}, {n7}, {n8}")
                if k == nz - 1:
                    top_elems.append(eid)
                if k == 0 and i >= 2:
                    bot_contact_elems.append(eid)
                eid += 1

    lines.append("*ELEMENT, TYPE=C3D8, ELSET=EPAD")
    pad_elems = []
    for j in range(ny):
        for i in range(2):
            n1 = pad[(i, j, 0)]
            n2 = pad[(i + 1, j, 0)]
            n3 = pad[(i + 1, j + 1, 0)]
            n4 = pad[(i, j + 1, 0)]
            n5 = pad[(i, j, 1)]
            n6 = pad[(i + 1, j, 1)]
            n7 = pad[(i + 1, j + 1, 1)]
            n8 = pad[(i, j + 1, 1)]
            lines.append(f"{eid}, {n1}, {n2}, {n3}, {n4}, {n5}, {n6}, {n7}, {n8}")
            pad_elems.append(eid)
            eid += 1

    lines.append("*ELEMENT, TYPE=B32, ELSET=EBEAM")
    lines.append(f"{eid}, {b1}, {b2}, {b3}")

    fix_nodes = (
        [grid[(0, j, k)] for j in range(ny + 1) for k in range(nz + 1)]
        + [pad[(i, j, 0)] for i in range(3) for j in range(ny + 1)]
        + [b1, b2]
    )
    tip_nodes = [grid[(nx, j, k)] for j in range(ny + 1) for k in range(nz + 1)]

    lines.append("*NSET, NSET=NFIX")
    lines.append(format_id_lines(fix_nodes))
    lines.append("*NSET, NSET=NTIP")
    lines.append(format_id_lines(tip_nodes))
    lines.append("*ELSET, ELSET=ETOP")
    lines.append(format_id_lines(top_elems))
    lines.append("*ELSET, ELSET=EBOT_C")
    lines.append(format_id_lines(bot_contact_elems))
    lines.append("*ELSET, ELSET=EPAD_C")
    lines.append(format_id_lines(pad_elems))
    lines.append("*SURFACE, NAME=TOP_SURF, TYPE=ELEMENT")
    lines.append("ETOP, S2")
    lines.append("*SURFACE, NAME=SLAVE_SURF, TYPE=ELEMENT")
    lines.append("EBOT_C, S1")
    lines.append("*SURFACE, NAME=MASTER_SURF, TYPE=ELEMENT")
    lines.append("EPAD_C, S2")

    lines.append("*MATERIAL, NAME=STEEL")
    lines.append("*ELASTIC")
    lines.append("210000., 0.3")
    lines.append("*SOLID SECTION, ELSET=EBLOCK, MATERIAL=STEEL")
    lines.append("*SOLID SECTION, ELSET=EPAD, MATERIAL=STEEL")
    lines.append("*BEAM SECTION, ELSET=EBEAM, MATERIAL=STEEL, SECTION=RECT")
    lines.append("2.0, 2.0")
    lines.append("0., 1., 0.")

    lines.append("*SURFACE INTERACTION, NAME=CONT_INT")
    lines.append("*SURFACE BEHAVIOR, PRESSURE-OVERCLOSURE=LINEAR")
    lines.append("50000.")
    lines.append("*FRICTION")
    lines.append("0.2, 20000.")
    lines.append("*CONTACT PAIR, INTERACTION=CONT_INT, TYPE=SURFACE TO SURFACE")
    lines.append("SLAVE_SURF, MASTER_SURF")

    lines.append("*BOUNDARY")
    lines.append("NFIX, 1, 3")

    lines.append("*STEP, NLGEOM")
    lines.append("*STATIC")
    lines.append("0.25, 1.0, 1e-4, 0.5")
    lines.append("*CLOAD")
    for n in tip_nodes:
        lines.append(f"{n}, 3, -600.0")
    lines.append(f"{b3}, 3, -10.0")
    lines.append("*NODE FILE")
    lines.append("U")
    lines.append("*EL FILE")
    lines.append("S")
    lines.append("*END STEP")
    return "\n".join(lines) + "\n"


class WebClient:
    def __init__(self, base_url: str):
        self.base_url = base_url.rstrip("/")
        self.jar = http.cookiejar.CookieJar()
        self.opener = urllib.request.build_opener(urllib.request.HTTPCookieProcessor(self.jar))
        self.revision = 0

    def request(self, method: str, path: str, body=None, headers=None):
        hdrs = dict(headers or {})
        if method != "GET":
            hdrs.setdefault("X-Workspace-Request", "1")
            hdrs.setdefault("If-Match", str(self.revision))
        data = None
        if isinstance(body, (dict, list)):
            data = json.dumps(body).encode("utf-8")
            hdrs.setdefault("Content-Type", "application/json")
        elif isinstance(body, (bytes, bytearray)):
            data = bytes(body)
        elif isinstance(body, str):
            data = body.encode("utf-8")
        req = urllib.request.Request(self.base_url + path, data=data, headers=hdrs, method=method)
        try:
            with self.opener.open(req, timeout=180) as resp:
                raw = resp.read()
                return resp.status, dict(resp.headers), raw
        except urllib.error.HTTPError as e:
            err_body = e.read().decode("utf-8", errors="replace")
            raise RuntimeError(f"HTTP {e.code} on {method} {path}: {err_body}") from e

    def json_req(self, method: str, path: str, body=None, headers=None):
        _, _, raw = self.request(method, path, body=body, headers=headers)
        parsed = json.loads(raw.decode("utf-8"))
        if isinstance(parsed, dict) and isinstance(parsed.get("revision"), int):
            self.revision = parsed["revision"]
        return parsed


def poll_job(client: WebClient, job_id: str, check_verify: bool = False, timeout_s: float = 120.0):
    deadline = time.time() + timeout_s
    while time.time() < deadline:
        job = client.json_req("GET", f"/api/workspace/optimize/jobs/{job_id}")["job"]
        if not check_verify:
            if job["status"] not in ("Queued", "Running"):
                return job
        else:
            if job.get("verificationStatus") not in (None, "Running"):
                return job
        time.sleep(0.3)
    raise TimeoutError(f"Timed out waiting for job {job_id} (check_verify={check_verify})")


def assert_verbatim_non_node_lines(orig_inp: str, exported_inp: str):
    orig_lines = orig_inp.splitlines()
    exp_lines = exported_inp.splitlines()
    assert len(orig_lines) == len(exp_lines), f"Line count changed: {len(orig_lines)} vs {len(exp_lines)}"
    in_node = False
    changed_nodes = 0
    for idx, (a, b) in enumerate(zip(orig_lines, exp_lines), start=1):
        t = a.strip()
        if t.startswith("*") and not t.startswith("**"):
            kw = t.split(",")[0].strip().upper()
            in_node = kw == "*NODE"
            assert a == b, f"Keyword line {idx} changed: {a!r} != {b!r}"
        elif in_node and t and not t.startswith("**"):
            if a != b:
                changed_nodes += 1
        else:
            assert a == b, f"Non-*NODE line {idx} changed: {a!r} != {b!r}"
    assert changed_nodes > 0, "Expected at least one morphed *NODE coordinate to change"
    return changed_nodes


def main() -> int:
    for p in (WEB_DLL, RENDER_DLL, CLIENT_DIST / "workspace.html", CCX_OPTIM):
        assert p.exists(), f"Required build artifact missing: {p}"

    port = pick_free_port()
    base_url = f"http://127.0.0.1:{port}"
    tmp_root = Path(tempfile.mkdtemp(prefix="mustelem-web-optim-e2e-"))
    env = os.environ.copy()
    env.update(
        {
            "MUSTELEM_WEB_PORT": str(port),
            "MUSTELEM_WEB_WORK_ROOT": str(tmp_root / "data"),
            "MUSTELEM_WEB_CLIENT_ROOT": str(CLIENT_DIST),
            "MUSTELEM_WEB_RENDER_SERVER": str(RENDER_DLL),
            "MUSTELEM_WEB_CCX_OPTIM": str(CCX_OPTIM),
            "MUSTELEM_WEB_SOLVE_MAX_THREADS": "2",
            "MUSTELEM_WEB_OPTIM_DEFAULT_TIMEOUT": "120",
            "OMP_NUM_THREADS": "2",
        }
    )

    proc = subprocess.Popen(
        ["dotnet", str(WEB_DLL)],
        env=env,
        stdout=subprocess.PIPE,
        stderr=subprocess.STDOUT,
        text=True,
    )
    try:
        # Wait for server boot
        client = WebClient(base_url)
        boot_ok = False
        for _ in range(60):
            try:
                status, _, html = client.request("GET", "/workspace.html")
                if status == 200:
                    html_text = html.decode("utf-8")
                    assert 'id="optimize-tab"' in html_text, "Missing 03 Optimize tab in workspace.html"
                    assert 'id="optimize-panel"' in html_text, "Missing optimize-panel in workspace.html"
                    boot_ok = True
                    break
            except Exception:
                time.sleep(0.25)
        assert boot_ok, "Mustelem.Web did not become ready in time"
        print(f"[PASS] Mustelem.Web booted on {base_url} and serves 03 Optimize tab")

        # Initialize local workspace session (returns 204 No Content with session cookie)
        status, _, _ = client.request("POST", "/api/workspace")
        assert status in (200, 204), f"Unexpected bootstrap status: {status}"

        # ── Scenario A: Linear Static Cantilever (PARDISO + PaStiX) ──
        lin_inp = build_linear_cantilever_inp()
        up = client.json_req(
            "POST",
            "/api/workspace/optimize/upload-inp",
            body=lin_inp,
            headers={"X-File-Name": "cantilever_linear.inp"},
        )
        insp = up["inspection"]
        assert insp["hasInp"] is True
        assert insp["optimSolverAvailable"] is True
        assert insp["summary"]["isSupportedSingleStep"] is True
        assert "TOP_SURF" in insp["summary"]["surfaceNames"]

        prev = client.json_req(
            "POST",
            "/api/workspace/optimize/preview",
            body={
                "morph": {
                    "surfaceName": "TOP_SURF",
                    "transitionWidth": 0.0,
                    "bufferLayers": 4,
                    "smoothNormals": True,
                    "protectBoundaries": True,
                    "maxThickness": 5.0,
                    "minScaledJacobian": 0.10,
                }
            },
        )
        assert prev["morphFaceCount"] == 8
        assert prev["activeSurfaceNodeCount"] == 3
        assert prev["pinnedBoundaryNodeCount"] == 12
        assert prev["safeMaxThickness"] > 1.0
        print(
            f"[PASS] Linear preview: {prev['morphFaceCount']} faces, "
            f"{prev['activeSurfaceNodeCount']} active / {prev['pinnedBoundaryNodeCount']} pinned nodes, "
            f"safeMax={prev['safeMaxThickness']:.3f}"
        )

        # Run PARDISO optimization (target: reduce max von Mises IP on morph surface to 85% of baseline)
        # First find baseline via quick 15% stiffness gain run with PARDISO
        job_p = client.json_req(
            "POST",
            "/api/workspace/optimize/jobs",
            body={
                "name": "lin-pardiso",
                "morph": {
                    "surfaceName": "TOP_SURF",
                    "transitionWidth": 0.0,
                    "bufferLayers": 4,
                    "smoothNormals": True,
                    "protectBoundaries": True,
                    "maxThickness": 5.0,
                    "minScaledJacobian": 0.10,
                },
                "criteria": [
                    {
                        "kind": "stiffness_gain_pct",
                        "targetValue": 10.0,
                        "scopeKind": "all",
                        "scopeName": None,
                    }
                ],
                "solver": "pardiso",
                "reuseFactor": True,
                "symmetricFriction": True,
                "threads": 2,
                "maxEvaluations": 10,
            },
        )["job"]
        job_p = poll_job(client, job_p["jobId"])
        assert job_p["status"] == "Succeeded", f"PARDISO job failed: {job_p.get('error')}\n{job_p.get('logTail')}"
        assert job_p["feasible"] is True and job_p["optimalDeltaT"] > 0
        cont_hits = sum(h["fgmresHits"] for h in job_p["history"][1:] if h["ok"])
        cont_facts = sum(h["factorizations"] for h in job_p["history"][1:] if h["ok"])
        assert cont_hits > 0 and cont_facts == 0, f"Expected FGMRES factor reuse on linear static: hits={cont_hits}, facts={cont_facts}"
        print(
            f"[PASS] Linear PARDISO converged: dt*={job_p['optimalDeltaT']:.4f} in {len(job_p['history'])-1} evals "
            f"(cont fgmresHits={cont_hits}, cont factorizations={cont_facts})"
        )

        # Verify PARDISO result against fresh full-history solve
        client.json_req("POST", f"/api/workspace/optimize/jobs/{job_p['jobId']}/verify", body={})
        job_p = poll_job(client, job_p["jobId"], check_verify=True)
        assert job_p["verificationStatus"] == "Succeeded", f"Verify failed: {job_p.get('verificationError')}"
        vp = job_p["verification"]
        assert vp["vmIpDiffPct"] < 0.01 and vp["uMagDiffPct"] < 0.01 and vp["strainEnergyDiffPct"] < 0.01, f"Verify mismatch: {vp}"
        print(
            f"[PASS] Linear PARDISO verify exact: vmDiff={vp['vmIpDiffPct']:.4f}%, "
            f"uDiff={vp['uMagDiffPct']:.4f}%, enerDiff={vp['strainEnergyDiffPct']:.4f}%"
        )

        # Open optimal iteration FRD into workspace 3D viewer
        opened = client.json_req(
            "POST",
            f"/api/workspace/optimize/jobs/{job_p['jobId']}/open-iteration/{job_p['bestIterationIndex']}",
            body={},
        )
        ws_state = client.json_req("GET", "/api/workspace")
        assert len(ws_state.get("fields", [])) > 0, "Expected FRD fields after opening iteration"
        print(f"[PASS] Opened thickened iteration {opened['iteration']} FRD (rev={opened['revision']}, {len(ws_state['fields'])} fields)")

        # Export lossless patched .inp
        _, _, exp_bytes = client.request("GET", f"/api/workspace/optimize/jobs/{job_p['jobId']}/export-inp")
        changed_n = assert_verbatim_non_node_lines(lin_inp, exp_bytes.decode("utf-8"))
        print(f"[PASS] Exported patched linear .inp ({changed_n} *NODE lines updated, all other cards verbatim)")

        # Run PaStiX on the SAME workspace (verifies verbatim .inp survived opening iteration FRD!)
        job_x = client.json_req(
            "POST",
            "/api/workspace/optimize/jobs",
            body={
                "name": "lin-pastix",
                "morph": {
                    "surfaceName": "TOP_SURF",
                    "transitionWidth": 0.0,
                    "bufferLayers": 4,
                    "smoothNormals": True,
                    "protectBoundaries": True,
                    "maxThickness": 5.0,
                    "minScaledJacobian": 0.10,
                },
                "criteria": [
                    {
                        "kind": "stiffness_gain_pct",
                        "targetValue": 10.0,
                        "scopeKind": "all",
                        "scopeName": None,
                    }
                ],
                "solver": "pastix",
                "reuseFactor": True,
                "symmetricFriction": True,
                "threads": 2,
                "maxEvaluations": 10,
            },
        )["job"]
        job_x = poll_job(client, job_x["jobId"])
        assert job_x["status"] == "Succeeded", f"PaStiX job failed: {job_x.get('error')}\n{job_x.get('logTail')}"
        assert job_x["feasible"] is True
        assert abs(job_x["optimalDeltaT"] - job_p["optimalDeltaT"]) < 1e-2, (
            f"PaStiX vs PARDISO dt* mismatch: {job_x['optimalDeltaT']} vs {job_p['optimalDeltaT']}"
        )
        x_hits = sum(h["fgmresHits"] for h in job_x["history"][1:] if h["ok"])
        assert x_hits > 0, "Expected PaStiX FGMRES reuse hits"
        print(
            f"[PASS] Linear PaStiX converged: dt*={job_x['optimalDeltaT']:.4f} "
            f"(matches PARDISO {job_p['optimalDeltaT']:.4f}, fgmresHits={x_hits})"
        )

        # ── Scenario C: Two-Way Thinning (Δt* < 0, ΔV < 0) ──
        base_vm = job_p["history"][0]["maxVmIp"]
        thin_target = base_vm * 1.15  # Baseline already feasible -> optimizer thins to minimize mass
        job_thin = client.json_req(
            "POST",
            "/api/workspace/optimize/jobs",
            body={
                "name": "lin-thinning-pardiso",
                "morph": {
                    "surfaceName": "TOP_SURF",
                    "transitionWidth": 0.0,
                    "bufferLayers": 4,
                    "smoothNormals": True,
                    "protectBoundaries": True,
                    "minThickness": -2.0,
                    "maxThickness": 3.0,
                    "minScaledJacobian": 0.10,
                },
                "criteria": [
                    {
                        "kind": "von_mises_ip",
                        "targetValue": thin_target,
                        "scopeKind": "morph_surface",
                        "scopeName": None,
                    }
                ],
                "solver": "pardiso",
                "reuseFactor": True,
                "symmetricFriction": True,
                "threads": 2,
                "maxEvaluations": 12,
            },
        )["job"]
        job_thin = poll_job(client, job_thin["jobId"])
        assert job_thin["status"] == "Succeeded", f"Thinning job failed: {job_thin.get('error')}\n{job_thin.get('logTail')}"
        assert job_thin["feasible"] is True, f"Thinning job infeasible: {job_thin.get('statusReason')}"
        assert job_thin["optimalDeltaT"] < -0.1, f"Expected negative thinning Δt* < -0.1, got {job_thin['optimalDeltaT']}"
        best_thin = job_thin["history"][job_thin["bestIterationIndex"]]
        assert best_thin["volumeDelta"] < 0.0, f"Expected negative volumeDelta on thinning, got {best_thin['volumeDelta']}"
        assert best_thin["maxVmIp"] <= thin_target * 1.01, f"Thinning exceeded stress limit: {best_thin['maxVmIp']} > {thin_target}"
        thin_hits = sum(h["fgmresHits"] for h in job_thin["history"][1:] if h["ok"])
        thin_facts = sum(h["factorizations"] for h in job_thin["history"][1:] if h["ok"])
        assert thin_hits > 0 and thin_facts == 0, f"Expected FGMRES factor reuse during thinning: hits={thin_hits}, facts={thin_facts}"

        client.json_req("POST", f"/api/workspace/optimize/jobs/{job_thin['jobId']}/verify", body={})
        job_thin = poll_job(client, job_thin["jobId"], check_verify=True)
        assert job_thin["verificationStatus"] == "Succeeded", f"Thinning verify failed: {job_thin.get('verificationError')}"
        vt = job_thin["verification"]
        assert vt["vmIpDiffPct"] < 0.01 and vt["uMagDiffPct"] < 0.01 and vt["strainEnergyDiffPct"] < 0.01, f"Thinning verify mismatch: {vt}"
        _, _, thin_exp_bytes = client.request("GET", f"/api/workspace/optimize/jobs/{job_thin['jobId']}/export-inp")
        thin_changed = assert_verbatim_non_node_lines(lin_inp, thin_exp_bytes.decode("utf-8"))
        print(
            f"[PASS] Two-way thinning PARDISO converged: dt*={job_thin['optimalDeltaT']:.4f}, "
            f"dV={best_thin['volumeDelta']:.2f}, vm={best_thin['maxVmIp']:.2f}<={thin_target:.2f}, "
            f"verify diff={vt['vmIpDiffPct']:.4f}%, exported {thin_changed} nodes"
        )

        # ── Scenario D: Multi-Surface (Independent 2-Mode SLP + Coupled 2-Surface) ──
        ms_inp = build_two_surface_cantilever_inp()
        up_ms = client.json_req(
            "POST",
            "/api/workspace/optimize/upload-inp",
            body=ms_inp,
            headers={"X-File-Name": "cantilever_two_surface.inp"},
        )
        assert "SURF_ROOT" in up_ms["inspection"]["summary"]["surfaceNames"]
        assert "SURF_TIP" in up_ms["inspection"]["summary"]["surfaceNames"]

        # Preview coupled vs independent
        prev_c = client.json_req(
            "POST",
            "/api/workspace/optimize/preview",
            body={
                "multiMorph": {
                    "regions": [
                        {"label": "Root", "surfaceName": "SURF_ROOT", "minThickness": -1.5, "maxThickness": 4.0},
                        {"label": "Tip", "surfaceName": "SURF_TIP", "minThickness": -1.5, "maxThickness": 4.0},
                    ],
                    "coupled": True,
                    "transitionWidth": 0.0,
                    "bufferLayers": 4,
                    "smoothNormals": True,
                    "protectBoundaries": True,
                    "minScaledJacobian": 0.10,
                }
            },
        )
        assert prev_c["coupled"] is True and len(prev_c["modes"]) == 1
        assert prev_c["safeMinThickness"] < -0.5 and prev_c["safeMaxThickness"] > 1.0

        prev_i = client.json_req(
            "POST",
            "/api/workspace/optimize/preview",
            body={
                "multiMorph": {
                    "regions": [
                        {"label": "Root", "surfaceName": "SURF_ROOT", "minThickness": -1.5, "maxThickness": 4.0},
                        {"label": "Tip", "surfaceName": "SURF_TIP", "minThickness": -1.5, "maxThickness": 4.0},
                    ],
                    "coupled": False,
                    "transitionWidth": 0.0,
                    "bufferLayers": 4,
                    "smoothNormals": True,
                    "protectBoundaries": True,
                    "minScaledJacobian": 0.10,
                }
            },
        )
        assert prev_i["coupled"] is False and len(prev_i["modes"]) == 2
        assert all(m["safeMinThickness"] < -0.5 and m["safeMaxThickness"] > 1.0 for m in prev_i["modes"])
        print(
            f"[PASS] Multi-surface preview: coupled=1 mode ({prev_c['activeSurfaceNodeCount']} active nodes), "
            f"independent=2 modes (Root safe=[{prev_i['modes'][0]['safeMinThickness']:.2f},{prev_i['modes'][0]['safeMaxThickness']:.2f}], "
            f"Tip safe=[{prev_i['modes'][1]['safeMinThickness']:.2f},{prev_i['modes'][1]['safeMaxThickness']:.2f}])"
        )

        # Independent 2-Surface SLP (PARDISO) with two-way bounds [-1.5, 4.0]
        job_slp = client.json_req(
            "POST",
            "/api/workspace/optimize/jobs",
            body={
                "name": "multi-slp-pardiso",
                "multiMorph": {
                    "regions": [
                        {"label": "Root", "surfaceName": "SURF_ROOT", "minThickness": -1.5, "maxThickness": 4.0},
                        {"label": "Tip", "surfaceName": "SURF_TIP", "minThickness": -1.5, "maxThickness": 4.0},
                    ],
                    "coupled": False,
                    "transitionWidth": 0.0,
                    "bufferLayers": 4,
                    "smoothNormals": True,
                    "protectBoundaries": True,
                    "minScaledJacobian": 0.10,
                },
                "criteria": [
                    {
                        "kind": "stiffness_gain_pct",
                        "targetValue": 10.0,
                        "scopeKind": "all",
                        "scopeName": None,
                    }
                ],
                "solver": "pardiso",
                "reuseFactor": True,
                "symmetricFriction": True,
                "threads": 2,
                "maxEvaluations": 24,
            },
        )["job"]
        job_slp = poll_job(client, job_slp["jobId"])
        assert job_slp["status"] == "Succeeded", f"Multi-surface SLP job failed: {job_slp.get('error')}\n{job_slp.get('logTail')}"
        assert job_slp["feasible"] is True, f"Multi-surface SLP infeasible: {job_slp.get('statusReason')}"
        opt_vec = job_slp["optimalDeltaTVec"]
        assert len(opt_vec) == 2 and opt_vec[0] > opt_vec[1], (
            f"Expected SLP to thicken sensitive Root more than Tip: opt_vec={opt_vec}"
        )
        slp_hits = sum(h["fgmresHits"] for h in job_slp["history"][1:] if h["ok"])
        slp_facts = sum(h["factorizations"] for h in job_slp["history"][1:] if h["ok"])
        assert slp_hits > 0 and slp_facts == 0, f"Expected FGMRES reuse during SLP: hits={slp_hits}, facts={slp_facts}"

        client.json_req("POST", f"/api/workspace/optimize/jobs/{job_slp['jobId']}/verify", body={})
        job_slp = poll_job(client, job_slp["jobId"], check_verify=True)
        assert job_slp["verificationStatus"] == "Succeeded", f"SLP verify failed: {job_slp.get('verificationError')}"
        vslp = job_slp["verification"]
        assert vslp["vmIpDiffPct"] < 0.01 and vslp["uMagDiffPct"] < 0.01 and vslp["strainEnergyDiffPct"] < 0.01, f"SLP verify mismatch: {vslp}"
        assert len(vslp["deltaTVec"]) == 2

        open_slp = client.json_req(
            "POST",
            f"/api/workspace/optimize/jobs/{job_slp['jobId']}/open-iteration/{job_slp['bestIterationIndex']}",
            body={},
        )
        assert open_slp["revision"] > 0
        _, _, slp_exp_bytes = client.request("GET", f"/api/workspace/optimize/jobs/{job_slp['jobId']}/export-inp")
        slp_changed = assert_verbatim_non_node_lines(ms_inp, slp_exp_bytes.decode("utf-8"))
        print(
            f"[PASS] Multi-surface Independent SLP converged: dt*=[Root={opt_vec[0]:.3f}, Tip={opt_vec[1]:.3f}] "
            f"in {len(job_slp['history'])-1} evals (fgmresHits={slp_hits}, facts={slp_facts}), "
            f"verify diff={vslp['strainEnergyDiffPct']:.4f}%, exported {slp_changed} nodes"
        )

        # Coupled 2-Surface (PaStiX)
        job_cpl = client.json_req(
            "POST",
            "/api/workspace/optimize/jobs",
            body={
                "name": "multi-coupled-pastix",
                "multiMorph": {
                    "regions": [
                        {"label": "Root", "surfaceName": "SURF_ROOT", "minThickness": -1.5, "maxThickness": 4.0},
                        {"label": "Tip", "surfaceName": "SURF_TIP", "minThickness": -1.5, "maxThickness": 4.0},
                    ],
                    "coupled": True,
                    "transitionWidth": 0.0,
                    "bufferLayers": 4,
                    "smoothNormals": True,
                    "protectBoundaries": True,
                    "minScaledJacobian": 0.10,
                },
                "criteria": [
                    {
                        "kind": "stiffness_gain_pct",
                        "targetValue": 8.0,
                        "scopeKind": "all",
                        "scopeName": None,
                    }
                ],
                "solver": "pastix",
                "reuseFactor": True,
                "symmetricFriction": True,
                "threads": 2,
                "maxEvaluations": 10,
            },
        )["job"]
        job_cpl = poll_job(client, job_cpl["jobId"])
        assert job_cpl["status"] == "Succeeded", f"Coupled PaStiX failed: {job_cpl.get('error')}\n{job_cpl.get('logTail')}"
        assert job_cpl["feasible"] is True and job_cpl["coupled"] is True and job_cpl["optimalDeltaT"] > 0
        cpl_hits = sum(h["fgmresHits"] for h in job_cpl["history"][1:] if h["ok"])
        assert cpl_hits > 0
        print(
            f"[PASS] Multi-surface Coupled PaStiX converged: shared dt*={job_cpl['optimalDeltaT']:.4f} "
            f"in {len(job_cpl['history'])-1} evals (fgmresHits={cpl_hits})"
        )

        # ── Scenario B: Nonlinear NLGEOM + Frictional Contact + B32 Beam ──
        nl_inp = build_nl_contact_beam_inp()
        up_nl = client.json_req(
            "POST",
            "/api/workspace/optimize/upload-inp",
            body=nl_inp,
            headers={"X-File-Name": "nl_contact_beam.inp"},
        )
        s_nl = up_nl["inspection"]["summary"]
        assert s_nl["isSupportedSingleStep"] is True
        assert s_nl["hasNlgeom"] and s_nl["hasContact"] and s_nl["hasFriction"] and s_nl["hasBeams"]
        assert len(s_nl["protectedBeamNodeIds"]) == 3
        assert len(s_nl["protectedContactNodeIds"]) > 0

        job_nl = client.json_req(
            "POST",
            "/api/workspace/optimize/jobs",
            body={
                "name": "nl-contact-pardiso",
                "morph": {
                    "surfaceName": "TOP_SURF",
                    "transitionWidth": 0.0,
                    "bufferLayers": 4,
                    "smoothNormals": True,
                    "protectBoundaries": True,
                    "maxThickness": 5.0,
                    "minScaledJacobian": 0.10,
                },
                "criteria": [
                    {
                        "kind": "displacement_mag",
                        "targetValue": 0.1275,
                        "scopeKind": "nset",
                        "scopeName": "NTIP",
                    }
                ],
                "solver": "pardiso",
                "reuseFactor": True,
                "symmetricFriction": True,
                "threads": 2,
                "maxEvaluations": 10,
            },
        )["job"]
        job_nl = poll_job(client, job_nl["jobId"])
        assert job_nl["status"] == "Succeeded", f"NL contact job failed: {job_nl.get('error')}\n{job_nl.get('logTail')}"
        assert job_nl["feasible"] is True and job_nl["optimalDeltaT"] > 0, (
            f"NL job not feasible: reason={job_nl.get('statusReason')}, "
            f"history={[(h['deltaT'], h['ok'], h['strainEnergy'], h['maxVmIp'], h['maxUMag']) for h in job_nl['history']]}"
        )

        client.json_req("POST", f"/api/workspace/optimize/jobs/{job_nl['jobId']}/verify", body={})
        job_nl = poll_job(client, job_nl["jobId"], check_verify=True)
        assert job_nl["verificationStatus"] == "Succeeded", f"NL verify failed: {job_nl.get('verificationError')}"
        vnl = job_nl["verification"]
        assert vnl["vmIpDiffPct"] < 0.5 and vnl["uMagDiffPct"] < 0.5, f"NL verify mismatch: {vnl}"
        assert vnl["continuationIncrements"] <= vnl["freshIncrements"], f"Expected fewer continuation increments: {vnl}"
        assert vnl["continuationFactorizations"] < vnl["freshFactorizations"], f"Expected fewer continuation factorizations: {vnl}"

        _, _, nl_exp_bytes = client.request("GET", f"/api/workspace/optimize/jobs/{job_nl['jobId']}/export-inp")
        nl_exp_text = nl_exp_bytes.decode("utf-8")
        nl_changed = assert_verbatim_non_node_lines(nl_inp, nl_exp_text)
        assert "*CONTACT PAIR, INTERACTION=CONT_INT, TYPE=SURFACE TO SURFACE" in nl_exp_text
        assert "*ELEMENT, TYPE=B32, ELSET=EBEAM" in nl_exp_text

        open_nl = client.json_req(
            "POST",
            f"/api/workspace/optimize/jobs/{job_nl['jobId']}/open-iteration/{job_nl['bestIterationIndex']}",
            body={},
        )
        assert open_nl["revision"] > 0
        print(
            f"[PASS] NLGEOM+Contact+Friction+Beam PARDISO converged: dt*={job_nl['optimalDeltaT']:.4f}, "
            f"verify diff vm={vnl['vmIpDiffPct']:.4f}% u={vnl['uMagDiffPct']:.4f}%, "
            f"incs {vnl['continuationIncrements']} vs {vnl['freshIncrements']}, "
            f"facts {vnl['continuationFactorizations']} vs {vnl['freshFactorizations']}, "
            f"exported {nl_changed} moved nodes + verbatim contact/beam cards!"
        )
        print("ALL WEB OPTIMIZATION END-TO-END CHECKS PASSED!")
        return 0
    finally:
        proc.terminate()
        try:
            proc.wait(timeout=5)
        except subprocess.TimeoutExpired:
            proc.kill()
        shutil.rmtree(tmp_root, ignore_errors=True)


if __name__ == "__main__":
    sys.exit(main())
