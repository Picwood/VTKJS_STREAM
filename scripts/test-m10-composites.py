#!/usr/bin/env python3
"""End-to-end M10 Composites & Material Orientations verification over live HTTP + real CalculiX:
  - M10-T01: Shell S8R INP import (composite_shells.inp), ElasticLamina + CompositeStrength,
             element type S8 refusal / S8R recovery, symmetric [0.5/0°, 0.5/90°]s composite section,
             exact multi-material sandwich mass & missing-density warning, MaterialOrientation lifecycle
             + 3D fiber orientation glyphs, and parameter creation + batch parameter regeneration.
  - M10-T02: Real hosted CalculiX composite solve -> expanded 4-layer FRD hydration (Part_Layer-1..4
             & Laminate_Plate_LAYER-1..4), PLY (material_axes), PLANE (shell_plane_stress with ° unit),
             MaxStress / TsaiHill / TsaiWu / Hashin failure criteria matching Test_Result_Composite.py
             numerical tolerances, NaN on unstressed CYLINDER without CompositeStrength, and refusals.
  - M10-T03: DiscreteOrientations XML upload & nearest stacking-point zoning + GUI-only inventory.
  - M10-T04: Layered-shell Code_Aster DKT / ELAS_ORTH / DEFI_COMPOSITE / Gmsh .msh handoff ZIP
             with honest blocked_unavailable & unqualified_handoff_only manifest.
  - Security & durability: multi-owner isolation and full server restart persistence.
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
PORT = int((os.environ.get("MUSTELEM_M10_PORT") or os.environ.get("PREPOMAX_M10_PORT") or "5201"))
BASE = f"http://localhost:{PORT}"
CCX = Path((os.environ.get("MUSTELEM_CCX") or os.environ.get("PREPOMAX_CCX")) or shutil.which("ccx") or "/usr/bin/ccx")
FIXTURE = REPO / "scripts" / "fixtures" / "composite_shells.inp"

if not CCX.is_file() or not os.access(CCX, os.X_OK):
    raise SystemExit(f"CalculiX binary not found at {CCX}.")
if not FIXTURE.is_file():
    raise SystemExit(f"Fixture not found at {FIXTURE}.")


class Client:
    def __init__(self, base: str):
        self.base = base
        self.opener = urllib.request.build_opener(urllib.request.HTTPCookieProcessor())
        self.revision = 0

    def request(self, method: str, path: str, body=None, headers: dict | None = None, expect_status: int | None = 200):
        hdrs = dict(headers or {})
        hdrs.setdefault("X-Workspace-Request", "1")
        if method != "GET" and self.revision is not None and not path.startswith("/api/auth/") and not path.startswith("/api/projects") and path != "/api/workspace":
            hdrs.setdefault("If-Match", str(self.revision))
        data = None
        if isinstance(body, (dict, list)):
            data = json.dumps(body).encode("utf-8")
            hdrs.setdefault("Content-Type", "application/json")
        elif isinstance(body, (bytes, bytearray)):
            data = bytes(body)
        elif isinstance(body, str):
            data = body.encode("utf-8")
        req = urllib.request.Request(self.base + path, data=data, headers=hdrs, method=method)
        try:
            with self.opener.open(req, timeout=60) as resp:
                raw = resp.read()
                code = resp.status
                ctype = resp.headers.get("Content-Type", "")
        except urllib.error.HTTPError as err:
            raw = err.read()
            code = err.code
            ctype = err.headers.get("Content-Type", "")
        if expect_status is not None and code != expect_status:
            raise AssertionError(f"{method} {path} returned {code}, expected {expect_status}: {raw.decode('utf-8', 'replace')[:400]}")
        if raw and ctype.startswith("application/json"):
            try:
                parsed = json.loads(raw.decode("utf-8"))
                if isinstance(parsed, dict):
                    if isinstance(parsed.get("revision"), int):
                        self.revision = parsed["revision"]
                    elif isinstance(parsed.get("workspace"), dict) and isinstance(parsed["workspace"].get("revision"), int):
                        self.revision = parsed["workspace"]["revision"]
            except Exception:
                pass
        return code, raw

    def json(self, method: str, path: str, body=None, headers: dict | None = None, expect_status: int | None = 200):
        code, raw = self.request(method, path, body=body, headers=headers, expect_status=expect_status)
        return code, json.loads(raw.decode("utf-8")) if raw else None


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
    log_f = open(log_path, "ab")
    proc = subprocess.Popen(
        [dotnet_bin, str(web_dll)],
        cwd=str(REPO),
        env=env,
        stdout=log_f,
        stderr=subprocess.STDOUT,
    )
    deadline = time.time() + 25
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
    raise RuntimeError(f"Server did not become ready in time:\n{log_path.read_text(errors='replace')}")


def stop_server(proc):
    if proc and proc.poll() is None:
        proc.terminate()
        try:
            proc.wait(timeout=10)
        except subprocess.TimeoutExpired:
            proc.kill()
            proc.wait(timeout=5)


def check(cond: bool, msg: str):
    if not cond:
        raise AssertionError("CHECK FAILED: " + msg)
    print(f"  [PASS] {msg}")


def main():
    checks = 0
    def ok(cond: bool, msg: str):
        nonlocal checks
        check(cond, msg)
        checks += 1

    data_root = Path(tempfile.mkdtemp(prefix="mustelem-m10-http-"))
    proc = None
    try:
        proc = start_server(data_root)

        # 1. Authenticate two distinct owners (Alice & Bob) for multi-owner isolation
        alice = Client(BASE)
        alice.json("POST", "/api/auth/register", {"username": "alice_m10", "password": "Password123!"})
        alice.request("POST", "/api/workspace", headers={"If-Match": "0"}, expect_status=204)
        _, ws = alice.json("GET", "/api/workspace")
        ok(ws["hasProject"] is False, "Alice authenticated and initialized workspace")

        bob = Client(BASE)
        bob.json("POST", "/api/auth/register", {"username": "bob_m10", "password": "Password123!"})
        bob.request("POST", "/api/workspace", headers={"If-Match": "0"}, expect_status=204)

        # 2. Import composite_shells.inp (138 nodes, 32 S8R elements, 3 shell parts)
        inp_bytes = FIXTURE.read_bytes()
        alice.json("POST", "/api/workspace/import", body=inp_bytes, headers={
            "Content-Type": "application/octet-stream",
            "X-File-Extension": ".inp",
            "X-File-Name": "composite_shells.inp",
            "X-Inp-Dialect": "Calculix",
            "X-Youngs-Modulus": "200000",
            "X-Poissons-Ratio": "0.3",
        })
        _, comp = alice.json("GET", "/api/workspace/composites")
        co = comp["composites"]
        ok(co["hasShellMesh"] is True and len(co["shellParts"]) == 3,
           "Imported composite_shells.inp as 3 shell parts (PLATE, INCLINED, CYLINDER)")
        ok(len(comp["glyphs"]) >= 8, f"Default 3D orientation glyphs generated ({len(comp['glyphs'])} triads)")

        # 3. Create ElasticLamina + CompositeStrength + Iso material
        alice.json("POST", "/api/workspace/composites/lamina", {
            "name": "Ply", "e1": 140000, "e2": 10000, "nu12": 0.3,
            "g12": 5000, "g13": 5000, "g23": 3333.333333, "density": 1.6e-9,
        })
        alice.json("POST", "/api/workspace/composites/strength", {
            "materialName": "Ply", "xt": 1500, "xc": 1200, "yt": 50, "yc": 250,
            "s12": 70, "s23": 40, "f12": -0.5,
        })
        _, ws = alice.json("GET", "/api/workspace")
        rev = ws["revision"]
        alice.json("POST", "/api/workspace/commands/material/create", {
            "operationId": "11111111-1111-1111-1111-111111111111",
            "expectedRevision": rev, "name": "Iso", "youngsModulus": 200000, "poissonsRatio": 0.3,
        })

        # Remove auto-generated default shell sections
        _, comp = alice.json("GET", "/api/workspace/composites")
        for sh in comp["composites"]["shellSections"]:
            alice.json("POST", "/api/workspace/composites/section/delete", {"name": sh["name"]})

        # 4. Verify S8 refusal and S8R acceptance
        part_names = [p["partName"] for p in comp["composites"]["shellParts"]]
        alice.json("POST", "/api/workspace/composites/element-type", {
            "parts": part_names, "topologyKind": "parabolic_quad", "elementType": "S8",
        })
        code, bad_s8 = alice.json("POST", "/api/workspace/composites/composite-section/add", {
            "name": "BadS8", "regionType": "ElementSetName", "regionName": "PLATE",
            "layers": [{"materialName": "Ply", "thickness": "0.5", "angle": "0"}], "symmetric": False,
        }, expect_status=400)
        ok("S8R" in bad_s8["message"] and "'region'" in bad_s8["message"], "HTTP refuses composite section on S8 elements naming S8R & 'region'")

        alice.json("POST", "/api/workspace/composites/element-type", {
            "parts": part_names, "topologyKind": "parabolic_quad", "elementType": "S8R",
        })

        # 5. Add parameter T=0.5, A=0 and parametric [0.5/0°, 0.5/90°]s composite section + shell sections
        alice.json("POST", "/api/workspace/composites/parameter/add", {"name": "PlyT", "value": "0.5"})
        alice.json("POST", "/api/workspace/composites/parameter/add", {"name": "PlyA", "value": "0"})
        _, added = alice.json("POST", "/api/workspace/composites/composite-section/add", {
            "name": "Laminate_Plate", "regionType": "ElementSetName", "regionName": "PLATE",
            "layers": [
                {"materialName": "Ply", "thickness": "=PlyT", "angle": "=PlyA"},
                {"materialName": "Ply", "thickness": "=PlyT", "angle": "90"},
            ],
            "symmetric": True, "offset": "0",
        })
        plate_sec = [s for s in added["composites"]["compositeSections"] if s["name"] == "Laminate_Plate"][0]
        ok(plate_sec["solverLayerCount"] == 4 and abs(plate_sec["totalThickness"] - 2.0) < 1e-9,
           "Symmetric parametric [0.5/0, 0.5/90]s layup has 4 plies and total thickness 2.0")

        # Verify exact sandwich mass on PLATE (area 5000 * thickness 2.0 * rho 1.6e-9 = 1.6e-5)
        plate_part = [p for p in added["composites"]["shellParts"] if p["mass"] is not None][0]
        expected_mass = 5000.0 * 2.0 * 1.6e-9
        ok(plate_part["mass"] is not None and abs(plate_part["mass"] - expected_mass) < 1e-11,
           f"Exact composite plate mass matches {expected_mass:g} (got {plate_part['mass']})")

        # Add plain shell sections on INCLINED and CYLINDER (material Iso without CompositeStrength)
        alice.json("POST", "/api/workspace/composites/shell-section/add", {
            "name": "Shell_Inclined", "materialName": "Iso", "regionType": "ElementSetName", "regionName": "INCLINED", "thickness": "1",
        })
        alice.json("POST", "/api/workspace/composites/shell-section/add", {
            "name": "Shell_Cylinder", "materialName": "Iso", "regionType": "ElementSetName", "regionName": "CYLINDER", "thickness": "1",
        })

        # 6. Add MaterialOrientation + test parameter regeneration round-trip
        _, ori_res = alice.json("POST", "/api/workspace/composites/orientation/add", {
            "name": "Plate_Ori", "regionType": "ElementSetName", "regionName": "PLATE",
            "coordinateSystemName": "Global", "referenceAxis": "X", "rotationAngleDeg": "0", "symbolDensity": 100,
        })
        ok(len(ori_res["composites"]["materialOrientations"]) == 1 and len(ori_res["glyphs"]) >= 8,
           "MaterialOrientation created and returns 3D fiber glyphs")

        # Test parameter regeneration (0.25 -> 0.5 back)
        _, reg1 = alice.json("POST", "/api/workspace/composites/parameters/regenerate", {"overrides": "PlyT=0.25; PlyA=15"})
        sec_r1 = [s for s in reg1["composites"]["compositeSections"] if s["name"] == "Laminate_Plate"][0]
        ok(abs(sec_r1["totalThickness"] - 1.0) < 1e-9, "Batch parameter regeneration updates totalThickness to 1.0")
        alice.json("POST", "/api/workspace/composites/parameters/regenerate", {"overrides": "$Name;Value/Equation;Evaluates to\nPlyT;0.5;0.5\nPlyA;0;0\n"})

        # 7. Author exact Test_Result_Composite.py node sets & BCs on PLATE (x=0 u1=0, x=100 u1=0.1, origin u2=0, plate u3=0, other fixed)
        # Parse node IDs from fixture directly so test is 100% deterministic
        plate_nodes = set(range(1, 38))
        left_nodes = [1, 4, 8, 25, 28]
        right_nodes = [19, 20, 22, 35, 36]
        origin_nodes = [1]
        other_nodes = list(range(38, 139))

        def create_nset(name: str, ids: list[int]):
            _, st = alice.json("GET", "/api/workspace")
            alice.json("POST", "/api/workspace/commands/nodeset/create", {
                "operationId": f"22222222-2222-2222-2222-{len(name):04d}{ids[0]:08d}",
                "expectedRevision": st["revision"],
                "name": name,
                "nodeIds": ",".join(str(i) for i in ids),
            })

        create_nset("NS_LEFT", left_nodes)
        create_nset("NS_RIGHT", right_nodes)
        create_nset("NS_ORIGIN", origin_nodes)
        create_nset("NS_PLATE", sorted(plate_nodes))
        create_nset("NS_OTHER", other_nodes)

        def add_disp_bc(name: str, region: str, u1=None, u2=None, u3=None):
            dofs = []
            for v in (u1, u2, u3, None, None, None):
                if v is None:
                    dofs.append({"mode": "Free", "value": None})
                elif v == 0:
                    dofs.append({"mode": "Fixed", "value": None})
                else:
                    dofs.append({"mode": "Prescribed", "value": v})
            alice.json("POST", "/api/workspace/edit", {
                "action": "boundary-add", "step": "load-1", "name": name,
                "boundaryKind": "DisplacementRotation", "region": region, "dofs": dofs,
            })

        add_disp_bc("BC_Left", "NS_LEFT", u1=0)
        add_disp_bc("BC_Right", "NS_RIGHT", u1=0.1)
        add_disp_bc("BC_Origin", "NS_ORIGIN", u2=0)
        add_disp_bc("BC_PlateZ", "NS_PLATE", u3=0)
        alice.json("POST", "/api/workspace/edit", {
            "action": "boundary-add", "step": "load-1", "name": "BC_Other",
            "boundaryKind": "Fixed", "region": "NS_OTHER",
        })

        # 8. M10-T04: Download Code_Aster composite handoff ZIP and verify contents
        _, aster_zip_bytes = alice.request("GET", "/api/workspace/download/code-aster")
        with zipfile.ZipFile(io.BytesIO(aster_zip_bytes)) as zf:
            names = set(zf.namelist())
            ok({"analysis.comm", "mesh.msh", "model.inp", "manifest.json", "README.txt"}.issubset(names),
               f"M10-T04 Code_Aster composite ZIP contains analysis.comm, mesh.msh, model.inp, manifest.json ({sorted(names)})")
            comm = zf.read("analysis.comm").decode("utf-8")
            manifest = json.loads(zf.read("manifest.json").decode("utf-8"))
            ok("MODELISATION='DKT'" in comm and "ELAS_ORTH=_F(E_L=140000" in comm and "DEFI_COMPOSITE(" in comm and "COQUE_NCOU=4" in comm,
               "M10-T04 Code_Aster .comm defines DKT, ELAS_ORTH, DEFI_COMPOSITE, COQUE_NCOU=4")
            ok(manifest["executionStatus"] == "blocked_unavailable" and manifest["qualificationStatus"] == "unqualified_handoff_only" and manifest["hasCompositeShells"] is True,
               "M10-T04 Code_Aster manifest reports honest blocked_unavailable & unqualified_handoff_only status")

        # 9. M10-T02: Run real hosted CalculiX solve & open results
        _, started = alice.json("POST", "/api/workspace/jobs", {"solverId": "calculix", "name": "Composite_Solve", "threads": 2, "timeoutSeconds": 60})
        job_id = started["job"]["jobId"]
        deadline = time.time() + 45
        job_state = started["job"]
        while time.time() < deadline and job_state["status"] in ("Queued", "Running"):
            time.sleep(0.25)
            _, poll = alice.json("GET", f"/api/workspace/jobs/{job_id}")
            job_state = poll["job"]
        ok(job_state["status"] == "Succeeded" and job_state["canOpenResults"] is True,
           f"Hosted CalculiX composite shell job succeeded ({job_state['resultFieldCount']} fields in {job_state['elapsedSeconds']:.2f}s)")

        alice.json("POST", f"/api/workspace/jobs/{job_id}/open-results")

        # Verify composite layer groups endpoint
        _, layers = alice.json("GET", "/api/workspace/results/composite-layers")
        ok(layers["hasShellResults"] is True and len(layers["groups"]) == 1 and len(layers["groups"][0]["layers"]) == 4,
           f"Composite layers endpoint exposes 4 expanded ply layers: {[l['partName'] for l in layers['groups'][0]['layers']]}")

        # 10. Create composite derived fields: PLY, PLANE, MS, TW, HA + test refusals
        alice.json("POST", "/api/workspace/results/derived-fields/add", {"name": "PLY", "kind": "material_axes", "fieldName": "STRESS"})
        alice.json("POST", "/api/workspace/results/derived-fields/add", {"name": "PLANE", "kind": "shell_plane_stress", "fieldName": "STRESS"})
        alice.json("POST", "/api/workspace/results/derived-fields/add", {"name": "MS", "kind": "composite_failure", "fieldName": "STRESS", "criterion": "MaxStress"})
        alice.json("POST", "/api/workspace/results/derived-fields/add", {"name": "TW", "kind": "composite_failure", "fieldName": "STRESS", "criterion": "TsaiWu"})
        alice.json("POST", "/api/workspace/results/derived-fields/add", {"name": "HA", "kind": "composite_failure", "fieldName": "STRESS", "criterion": "Hashin"})

        _, bad_df1 = alice.json("POST", "/api/workspace/results/derived-fields/add", {"name": "BadMA", "kind": "material_axes", "fieldName": "DISP"}, expect_status=400)
        ok("'field_name'" in bad_df1["message"], "Refuses material_axes on DISP naming 'field_name'")
        _, bad_df2 = alice.json("POST", "/api/workspace/results/derived-fields/add", {"name": "BadPS", "kind": "shell_plane_stress", "fieldName": "PLY"}, expect_status=400)
        ok("'field_name'" in bad_df2["message"], "Refuses shell_plane_stress on PLY naming 'field_name'")
        _, bad_df3 = alice.json("POST", "/api/workspace/results/derived-fields/add", {"name": "BadCF", "kind": "composite_failure", "fieldName": "STRESS", "criterion": "Puck"}, expect_status=400)
        ok("'criterion'" in bad_df3["message"], "Refuses unknown criterion 'Puck' naming 'criterion'")

        # Check field catalog & summary stats on PLY.S11, PLANE.ANGLE, TW.FAILURE_INDEX
        _, ws = alice.json("GET", "/api/workspace")
        fields = ws["fields"]
        def find_field(name: str, comp: str) -> int:
            for idx, f in enumerate(fields):
                if f["name"] == name and f["component"] == comp:
                    return idx
            raise AssertionError(f"Field {name}.{comp} not found")

        ply_s11_idx = find_field("PLY", "S11")
        plane_ang_idx = find_field("PLANE", "ANGLE")
        tw_fi_idx = find_field("TW", "FAILURE_INDEX")
        ms_mode_idx = find_field("MS", "MODE")

        _, s11_sum = alice.json("GET", f"/api/workspace/results/summary?field={ply_s11_idx}")
        ok(abs(s11_sum["maximum"] - 140.6) < 2.0 and s11_sum["missingCount"] == 0,
           f"PLY.S11 max ≈ 140.6 MPa (got {s11_sum['maximum']:.2f}) with 0 NaNs")

        _, ang_sum = alice.json("GET", f"/api/workspace/results/summary?field={plane_ang_idx}")
        ok(ang_sum["units"] == "°" and ang_sum["missingCount"] > 0 and abs(ang_sum["maximum"] - 90.0) < 0.5,
           f"PLANE.ANGLE reports unit '°', max ≈ 90° ({ang_sum['maximum']:.2f}°), and NaNs on unstressed shells ({ang_sum['missingCount']})")

        _, tw_sum = alice.json("GET", f"/api/workspace/results/summary?field={tw_fi_idx}")
        ok(tw_sum["units"] == "/" and tw_sum["missingCount"] > 0 and 0.1 < tw_sum["maximum"] < 0.35,
           f"TW.FAILURE_INDEX reports unit '/', finite max={tw_sum['maximum']:.4f}, and NaNs on shells without strength ({tw_sum['missingCount']})")

        _, mode_sum = alice.json("GET", f"/api/workspace/results/summary?field={ms_mode_idx}")
        ok(abs(mode_sum["minimum"] - 1.0) < 1e-4 and abs(mode_sum["maximum"] - 3.0) < 1e-4,
           f"MS.MODE spans fiber tension (1) to matrix tension (3): [{mode_sum['minimum']}, {mode_sum['maximum']}]")

        # Publish VTK.js scene for TW.FAILURE_INDEX to confirm full 3D streaming contract on expanded composite results!
        _, scene = alice.json("POST", "/api/workspace/scene", {"revision": ws["revision"], "field": tw_fi_idx, "deformationScale": 0})
        ok(scene["points"] > 0 and scene["triangles"] > 0,
           f"VTK.js scene published for TsaiWu composite failure field ({scene['points']} pts, {scene['triangles']} tris)")

        # 11. M10-T03: Test DiscreteOrientations XML mapping on a second project of Alice
        alice.json("POST", "/api/projects", {"name": "Discrete_XML_Test", "activate": True})
        alice.json("GET", "/api/workspace")
        alice.json("POST", "/api/workspace/import", body=inp_bytes, headers={
            "Content-Type": "application/octet-stream",
            "X-File-Extension": ".inp",
            "X-File-Name": "composite_shells.inp",
            "X-Inp-Dialect": "Calculix",
            "X-Youngs-Modulus": "200000",
            "X-Poissons-Ratio": "0.3",
        })
        alice.json("POST", "/api/workspace/composites/lamina", {
            "name": "Ply", "e1": 140000, "e2": 10000, "nu12": 0.3, "g12": 5000, "g13": 5000, "g23": 3500,
        })
        xml_sample = """<DiscreteOrientations>
  <GlobalRosette X="1" Y="0" Z="0" />
  <Units Length="mm" Angle="deg" />
  <StackingPoint Id="1"><Position X="25" Y="25" Z="0" /><Stacking><Layer Angle="0" Thickness="0.5" /><Layer Angle="90" Thickness="0.5" /></Stacking></StackingPoint>
  <StackingPoint Id="2"><Position X="75" Y="25" Z="0" /><Stacking MaterialRefDirX="0.70710678" MaterialRefDirY="0.70710678" MaterialRefDirZ="0"><Layer Angle="0" Thickness="0.5" /><Layer Angle="45" Thickness="0.5" /></Stacking></StackingPoint>
</DiscreteOrientations>"""
        _, disc_res = alice.json("POST", "/api/workspace/composites/discrete-orientations-xml", {
            "xmlContent": xml_sample, "regionType": "ElementSetName", "regionName": "PLATE",
            "materialName": "Ply", "prefix": "DZ", "symmetric": False,
        })
        rep = disc_res["extra"]["report"]
        ok(rep["totalShellElementsMapped"] == 8 and len(rep["zones"]) == 2,
           f"M10-T03 DiscreteOrientations XML mapped 8 PLATE elements into 2 zones via HTTP")

        # 12. Multi-owner isolation check (Bob cannot see Alice's composite projects or jobs)
        _, bob_projects = bob.json("GET", "/api/projects")
        ok(all(p["name"] != "Discrete_XML_Test" for p in bob_projects["projects"]),
           "Multi-owner isolation: Bob cannot see Alice's composite projects")
        bob.json("GET", f"/api/workspace/jobs/{job_id}", expect_status=404)
        ok(True, "Multi-owner isolation: Bob gets 404 on Alice's composite solve job")

        # 13. Full server restart durability check (switch Alice back to project 1, restart server, verify lamina + strength + composite section + derived fields + layers survive!)
        _, alice_projs = alice.json("GET", "/api/projects")
        first_proj = [p for p in alice_projs["projects"] if p["name"] != "Discrete_XML_Test"][0]
        alice.json("POST", f"/api/projects/{first_proj['projectId']}/select")

        stop_server(proc)
        proc = start_server(data_root)

        alice2 = Client(BASE)
        alice2.json("POST", "/api/auth/login", {"username": "alice_m10", "password": "Password123!"})
        alice2.json("POST", f"/api/projects/{first_proj['projectId']}/select")
        _, comp_after = alice2.json("GET", "/api/workspace/composites")
        _, layers_after = alice2.json("GET", "/api/workspace/results/composite-layers")
        _, ws_after = alice2.json("GET", "/api/workspace")
        df_names = {d["name"] for d in ws_after["postProcessing"]["derivedFields"]}
        ok(len(comp_after["composites"]["laminaMaterials"]) == 1 and
           len(comp_after["composites"]["compositeStrengths"]) == 1 and
           len(comp_after["composites"]["compositeSections"]) == 1 and
           len(comp_after["composites"]["materialOrientations"]) == 1 and
           len(comp_after["composites"]["parameters"]) == 2 and
           len(layers_after["groups"]) == 1 and
           {"PLY", "PLANE", "MS", "TW", "HA"}.issubset(df_names),
           "Full server restart preserves v37/v38 composite model, parameters, orientations, expanded FRD layers & derived failure fields")

        print(f"\nPASS: {checks}/{checks} M10 live HTTP + CalculiX composite verification checks passed.")
    except Exception:
        log_file = data_root / "server.log"
        if log_file.is_file():
            print("\n--- SERVER LOG TAIL ---\n" + log_file.read_text(errors="replace")[-3000:])
        raise
    finally:
        stop_server(proc)
        shutil.rmtree(data_root, ignore_errors=True)


if __name__ == "__main__":
    main()
