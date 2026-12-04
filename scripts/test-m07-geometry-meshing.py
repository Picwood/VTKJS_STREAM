#!/usr/bin/env python3
"""End-to-end M07 (Geometry operations, CAD metadata/transforms/splits/exports, Gmsh mesher settings,
unavailable-tool blocking, structured C3D20/C3D15 meshing, and full geometry-to-CalculiX-result workflow)."""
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

REPO = Path(__file__).resolve().parent.parent
PORT = int((os.environ.get("MUSTELEM_M07_PORT") or os.environ.get("PREPOMAX_M07_PORT") or "5197"))
BASE = f"http://localhost:{PORT}"
MODELS = Path("/home/flopipo/prepomac/APIs/Python/Test_Scripts/Models")
CCX = Path((os.environ.get("MUSTELEM_CCX") or os.environ.get("PREPOMAX_CCX")) or shutil.which("ccx") or "/usr/bin/ccx")
GMSH = Path((os.environ.get("MUSTELEM_GMSH") or os.environ.get("PREPOMAX_GMSH")) or shutil.which("gmsh") or "/usr/bin/gmsh")

if not GMSH.is_file() or not os.access(GMSH, os.X_OK):
    raise SystemExit(f"Gmsh binary not found at {GMSH}.")
if not CCX.is_file() or not os.access(CCX, os.X_OK):
    raise SystemExit(f"CalculiX binary not found at {CCX}.")


class Client:
    def __init__(self, base: str):
        self.base = base
        self.opener = urllib.request.build_opener(urllib.request.HTTPCookieProcessor())
        self.revision = 0

    def request(self, method: str, path: str, body=None, headers=None, expect=200):
        hdrs = dict(headers or {})
        if method != "GET":
            hdrs.setdefault("X-Workspace-Request", "1")
            if self.revision is not None and path != "/api/workspace":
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
        if isinstance(expect, tuple):
            ok = code in expect
        else:
            ok = code == expect
        if not ok:
            raise AssertionError(f"{method} {path}: expected HTTP {expect}, got {code}: {raw.decode('utf-8', 'replace')[:400]}")
        parsed = None
        if raw and resp_headers.get("Content-Type", "").startswith("application/json"):
            parsed = json.loads(raw.decode("utf-8"))
            if isinstance(parsed, dict) and "revision" in parsed:
                self.revision = int(parsed["revision"])
        return code, parsed, raw, resp_headers

    def get_json(self, path: str):
        _, parsed, _, _ = self.request("GET", path)
        return parsed

    def post_json(self, path: str, payload: dict, expect=200):
        _, parsed, _, _ = self.request("POST", path, body=payload, expect=expect)
        return parsed


def start_server(data_root: Path):
    env = os.environ.copy()
    env["MUSTELEM_WEB_PORT"] = str(PORT)
    env["MUSTELEM_WEB_DATA_ROOT"] = str(data_root)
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
            with urllib.request.urlopen(BASE + "/workspace.html", timeout=2) as r:
                if r.status == 200:
                    return proc
        except Exception:
            time.sleep(0.25)
    proc.terminate()
    raise RuntimeError("Timed out waiting for web workspace server.")


def stop_server(proc):
    if proc and proc.poll() is None:
        proc.terminate()
        try:
            proc.wait(timeout=10)
        except subprocess.TimeoutExpired:
            proc.kill()


def assert_check(cond: bool, label: str):
    if not cond:
        raise AssertionError("FAIL: " + label)
    print(f"PASS: {label}")


def main():
    tmp = Path(tempfile.mkdtemp(prefix="mustelem-m07-http-"))
    data_root = tmp / "data"
    data_root.mkdir()
    server = None
    try:
        server = start_server(data_root)
        client = Client(BASE)
        client.request("POST", "/api/workspace", expect=204)
        ws = client.get_json("/api/workspace")
        client.revision = ws["revision"]

        # 1. M07-T03: Capability check before any import (Gmsh/OCC available, Netgen/MMG/QuadWild blocked)
        caps = client.get_json("/api/workspace/geometry")
        meshers = {m["id"]: m for m in caps["capabilities"]["meshers"]}
        assert_check(
            meshers["gmsh"]["available"] is True and bool(meshers["gmsh"]["kernelVersion"]),
            f"Gmsh available ({meshers['gmsh']['version']}, OCC {meshers['gmsh']['kernelVersion']})",
        )
        assert_check(
            all(not meshers[k]["available"] and meshers[k]["status"] == "blocked_unavailable" for k in ("netgen", "mmg", "quadwild")),
            "Unavailable meshers (Netgen, MMG, QuadWild) are explicitly reported as blocked_unavailable",
        )

        # 2. M07-T01: Import L_bracket_r.step via /api/workspace/import
        step_path = MODELS / "L_bracket_r.step"
        assert_check(step_path.is_file(), f"Fixture exists: {step_path.name}")
        _, imp, _, _ = client.request(
            "POST",
            "/api/workspace/import",
            body=step_path.read_bytes(),
            headers={
                "Content-Type": "application/octet-stream",
                "X-File-Extension": ".step",
                "X-File-Name": urllib.parse.quote(step_path.name),
                "X-Youngs-Modulus": "210000",
                "X-Poissons-Ratio": "0.3",
                "X-Mesh-Max-Size": "15",
                "X-Mesh-Min-Size": "3",
                "X-Mesh-Algorithm": "Delaunay",
                "X-Mesh-Order": "1",
                "X-Mesh-Optimize": "true",
            },
        )
        assert_check(imp.get("geometryImport") is True, "STEP CAD file imported and meshed through /api/workspace/import")

        ws = client.get_json("/api/workspace")
        geo = ws["geometry"]
        assert_check(
            geo["hasGeometry"] and geo["fileName"] == "L_bracket_r.step" and geo["format"] == "STEP"
            and geo["topology"]["volumes"] == 1 and geo["topology"]["surfaces"] == 9
            and geo["totalVolume"] > 0 and geo["totalSurfaceArea"] > 0 and len(geo["faces"]) == 9,
            "STEP geometry inspection reports exact 1 vol / 9 faces topology, measurements, and metadata",
        )
        assert_check(
            ws["tree"][0]["children"][0]["name"] == "Geometry",
            "Model tree exposes Geometry branch ahead of Mesh when CAD source is retained",
        )
        # Selecting a Geometry CAD face resolves filled-face highlight membership
        first_face_tag = geo["faces"][0]["tag"]
        hl = client.get_json(f"/api/workspace/selection?key=model/geometry/faces/{first_face_tag}")
        assert_check(hl["kind"] == "surface" and len(hl["faceNodes"]) > 0, "CAD face selection returns filled-face highlight polygons")

        # 3. M07-T03: Unavailable mesher request is explicitly refused (HTTP 400) leaving project unchanged
        rev_before = client.revision
        client.post_json("/api/workspace/geometry/remesh", {"maxSize": 15, "mesher": "netgen"}, expect=400)
        client.post_json("/api/workspace/geometry/remesh", {"maxSize": 15, "mesher": "mmg"}, expect=400)
        assert_check(client.revision == rev_before, "Requesting Netgen or MMG is blocked with HTTP 400 and preserves revision")

        # 4. M07-T03: Remesh with 2nd-order HXT + BoxMeshSize + CadFaceMeshSize
        base_elements = ws["summary"]["elements"]
        b = geo["bounds"]
        remesh = client.post_json(
            "/api/workspace/geometry/remesh",
            {
                "mesher": "gmsh",
                "maxSize": 15.0,
                "minSize": 2.0,
                "algorithm": "Hxt",
                "optimize": True,
                "secondOrder": True,
                "sizeBox": {
                    "meshSize": 6.0,
                    "xMin": b[0], "yMin": b[1], "zMin": b[2],
                    "xMax": (b[0] + b[3]) * 0.5, "yMax": b[4], "zMax": b[5],
                },
                "faceSize": {"faceTag": first_face_tag, "meshSize": 4.0, "transitionDistance": 20.0},
            },
        )
        assert_check(
            remesh["report"]["elements"] > base_elements
            and any(t["calculixType"] == "C3D10" for t in remesh["report"]["elementTypes"]),
            f"HXT 2nd-order remesh with box & CAD face refinement increased elements ({base_elements} -> {remesh['report']['elements']} C3D10)",
        )

        # 5. M07-T02: SplitByPlane (conformal 2 volumes) + invalidates stale face sizing + Export STEP / single-volume BREP / STL
        mid = [(b[0] + b[3]) * 0.5, (b[1] + b[4]) * 0.5, (b[2] + b[5]) * 0.5]
        split = client.post_json(
            "/api/workspace/geometry/edit",
            {
                "operation": "SplitByPlane",
                "originX": mid[0], "originY": mid[1], "originZ": mid[2],
                "normalX": 1, "normalY": 0, "normalZ": 0,
                "maxSize": 16.0, "secondOrder": False,
            },
        )
        assert_check(
            split["report"]["beforeVolumes"] == 1
            and split["report"]["afterVolumes"] == 2
            and split["report"]["faceSizingInvalidated"] is True,
            "SplitByPlane splits STEP into 2 conformal volumes and explicitly invalidates stale CadFaceMeshSize",
        )
        qual = client.get_json("/api/workspace/mesh/quality")
        assert_check(qual["invertedCount"] == 0, "Split conformal multi-volume mesh has 0 inverted elements")

        _, _, step_bytes, _ = client.request("GET", "/api/workspace/geometry/export?format=step")
        _, _, brep_vol1, _ = client.request("GET", "/api/workspace/geometry/export?format=brep&volumeTag=1")
        _, _, stl_bytes, _ = client.request("GET", "/api/workspace/geometry/export?format=stl&stlSize=15")
        assert_check(
            len(step_bytes) > 500 and len(brep_vol1) > 200 and len(stl_bytes) > 500,
            f"CAD exports work for assembly STEP ({len(step_bytes)} B), per-volume BREP ({len(brep_vol1)} B), and STL ({len(stl_bytes)} B)",
        )

        # 6. M07-T02: BooleanFuse reunites split volumes + CAD Translate Copy doubles volume count
        fuse = client.post_json("/api/workspace/geometry/edit", {"operation": "BooleanFuse", "maxSize": 16.0})
        assert_check(fuse["report"]["beforeVolumes"] == 2 and fuse["report"]["afterVolumes"] == 1, "BooleanFuse reunites split volumes (2 -> 1)")
        copy_tf = client.post_json(
            "/api/workspace/geometry/transform",
            {"operation": "Translate", "copy": True, "dx": 120, "dy": 0, "dz": 0, "maxSize": 18.0},
        )
        assert_check(copy_tf["report"]["afterVolumes"] == 2, "CAD Translate Copy duplicates solid volume (1 -> 2)")

        # 7. M07-T04: Structured Transfinite Hexahedral meshing (C3D20) on sweep_grid4.brep
        grid4 = MODELS / "sweep_grid4.brep"
        _, _, _, _ = client.request(
            "POST",
            "/api/workspace/import",
            body=grid4.read_bytes(),
            headers={
                "Content-Type": "application/octet-stream",
                "X-File-Extension": ".brep",
                "X-File-Name": grid4.name,
                "X-Youngs-Modulus": "210000",
                "X-Poissons-Ratio": "0.3",
                "X-Mesh-Max-Size": "10",
                "X-Mesh-Order": "2",
                "X-Mesh-Structured": "true",
                "X-Mesh-Divisions": "3",
            },
        )
        grid_geo = client.get_json("/api/workspace/geometry")
        grid_qual = client.get_json("/api/workspace/mesh/quality")
        assert_check(
            grid_geo["topology"]["volumes"] == 4
            and grid_geo["elementTypes"] == [{"type": "ParabolicHexa", "calculixType": "C3D20", "count": 32}]
            and grid_qual["invertedCount"] == 0,
            "Structured transfinite meshing of 4-block sweep_grid4.brep yields 32 C3D20 hexahedra with 0 inverted elements",
        )

        # 8. M07-T01 + M07-T04: Non-watertight STL refusal + Full cube.stl -> Gmsh -> Model -> Real CCX -> FRD -> Restart!
        open_stl = MODELS / "open_shell.stl"
        rev_before_open = client.revision
        client.request(
            "POST",
            "/api/workspace/import",
            body=open_stl.read_bytes(),
            headers={
                "Content-Type": "application/octet-stream",
                "X-File-Extension": ".stl",
                "X-File-Name": open_stl.name,
                "X-Mesh-Max-Size": "0.5",
            },
            expect=400,
        )
        assert_check(client.revision == rev_before_open, "Non-watertight open_shell.stl is cleanly rejected with HTTP 400")

        cube_stl = MODELS / "cube.stl"
        client.request(
            "POST",
            "/api/workspace/import",
            body=cube_stl.read_bytes(),
            headers={
                "Content-Type": "application/octet-stream",
                "X-File-Extension": ".stl",
                "X-File-Name": cube_stl.name,
                "X-Youngs-Modulus": "210000",
                "X-Poissons-Ratio": "0.3",
                "X-Mesh-Max-Size": "0.5",
                "X-Mesh-Order": "2",
            },
        )
        ws = client.get_json("/api/workspace")
        cube_geo = ws["geometry"]
        assert_check(
            cube_geo["format"] == "STL" and cube_geo["elementTypes"][0]["calculixType"] == "C3D10",
            f"Watertight cube.stl meshed into {cube_geo['elementTypes'][0]['count']} C3D10 solid elements",
        )

        # Author BC on bottom CAD face nodes & pressure on opposite CAD face!
        # Find lowest-Z face and highest-Z face from CAD topology
        z_faces = sorted(cube_geo["faces"], key=lambda f: f["bounds"][2] + f["bounds"][5])
        bottom_face = z_faces[0]
        top_face = z_faces[-1]
        bottom_hl = client.get_json(f"/api/workspace/selection?key=model/geometry/faces/{bottom_face['tag']}")
        bottom_nodes = bottom_hl["nodes"]
        assert_check(len(bottom_nodes) >= 3 and top_face["meshSurfaceName"], "Resolved bottom CAD face nodes and top CAD face surface")

        client.post_json(
            "/api/workspace/commands/nodeset/create",
            {"operationId": "00000000-0000-4000-8000-000000000701", "expectedRevision": client.revision, "name": "BOTTOM_FIX", "nodeIds": ",".join(map(str, bottom_nodes))},
        )
        step_name = ws["steps"][0]["name"]
        client.post_json(
            "/api/workspace/edit",
            {"action": "support-add", "step": step_name, "name": "FixBottom", "region": "BOTTOM_FIX"},
        )
        client.post_json(
            "/api/workspace/edit",
            {"action": "pressure-add", "step": step_name, "name": "TopPressure", "region": top_face["meshSurfaceName"], "magnitude": 100.0},
        )
        # Export CalculiX .inp and solve with real /usr/bin/ccx
        _, _, inp_bytes, _ = client.request("GET", "/api/workspace/download/input")
        inp_text = inp_bytes.decode("utf-8")
        assert_check("*SOLID SECTION" in inp_text.upper() and "*DLOAD" in inp_text.upper() and "*BOUNDARY" in inp_text.upper(),
                     "Exported CalculiX deck contains complete solid section, boundary, and CAD-face pressure definitions")

        solve_dir = tmp / "ccx_run"
        solve_dir.mkdir()
        (solve_dir / "cube.inp").write_bytes(inp_bytes)
        ccx_proc = subprocess.run([str(CCX), "-i", "cube"], cwd=str(solve_dir), capture_output=True, text=True, timeout=120)
        frd_file = solve_dir / "cube.frd"
        dat_file = solve_dir / "cube.dat"
        assert_check(ccx_proc.returncode == 0 and frd_file.is_file() and frd_file.stat().st_size > 0,
                     f"Real CalculiX solved CAD/STL-derived model cleanly (FRD {frd_file.stat().st_size if frd_file.is_file() else 0} bytes)")

        # Upload FRD + DAT results back into workspace and inspect displacement probe
        client.request("POST", "/api/workspace/results", body=frd_file.read_bytes(),
                       headers={"Content-Type": "application/octet-stream", "X-File-Name": "cube.frd"})
        if dat_file.is_file() and dat_file.stat().st_size > 0:
            client.request("POST", "/api/workspace/results/dat", body=dat_file.read_bytes(),
                           headers={"Content-Type": "application/octet-stream", "X-File-Name": "cube.dat"})
        ws_res = client.get_json("/api/workspace")
        disp_idx = next(i for i, f in enumerate(ws_res["fields"]) if f["name"] == "DISP" and f["component"] in ("ALL", "U3"))
        summary = client.get_json(f"/api/workspace/results/summary?field={disp_idx}")
        assert_check(summary["maximum"] > 0 and summary["valueCount"] == ws_res["summary"]["nodes"],
                     f"Uploaded FRD results verified: max DISP = {summary['maximum']:.4e} across {summary['valueCount']} nodes")

        # 9. Restart server and verify retained CAD/STL source, topology, mesh setup, and FRD results survive reload!
        saved_rev = client.revision
        saved_sha = cube_geo["sha256"]
        stop_server(server)
        server = start_server(data_root)
        ws_reloaded = client.get_json("/api/workspace")
        assert_check(
            ws_reloaded["revision"] == saved_rev
            and ws_reloaded["hasFrd"] is True
            and ws_reloaded["geometry"]["hasGeometry"] is True
            and ws_reloaded["geometry"]["sha256"] == saved_sha
            and ws_reloaded["geometry"]["meshingSetup"]["secondOrder"] is True,
            "Restart preserves retained CAD/STL geometry SHA-256, topology, Gmsh setup, and FRD results durably",
        )
        print("ALL M07 HTTP + REAL CALCULIX CHECKS PASSED.")
    finally:
        stop_server(server)
        shutil.rmtree(tmp, ignore_errors=True)


if __name__ == "__main__":
    main()
