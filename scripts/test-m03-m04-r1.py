#!/usr/bin/env python3
"""End-to-end M03 (tree/selection/highlight) + M04 (mesh append, regions, CS, transforms, quality, delete/undo) acceptance test."""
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
PORT = int((os.environ.get("MUSTELEM_M03_M04_PORT") or os.environ.get("PREPOMAX_M03_M04_PORT") or "5195"))
BASE = f"http://localhost:{PORT}"
CCX = Path((os.environ.get("MUSTELEM_CCX") or os.environ.get("PREPOMAX_CCX")) or shutil.which("ccx") or "/usr/bin/ccx")
if not CCX.is_file() or not os.access(CCX, os.X_OK):
    raise SystemExit(f"CalculiX binary not found at {CCX}. Set MUSTELEM_CCX.")

BASE_INP = """*NODE, NSET=ALLNODES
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
*SURFACE, NAME=LOADED, TYPE=ELEMENT
SOLID_S4, S4
"""

# Deliberately colliding IDs, names, and coincident coordinates to verify explicit remapping & no implicit welding.
COLLIDING_APPEND_INP = """*NODE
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
*SURFACE, NAME=LOADED, TYPE=ELEMENT
SOLID, S4
"""

INVERTED_INP = """*NODE
1, 0, 0, 0
2, 1, 0, 0
3, 1, 1, 0
4, 0, 1, 0
5, 0, 0, 1
6, 1, 0, 1
7, 1, 1, 1
8, 0, 1, 1
9, 3, 0, 0
10, 4, 0, 0
11, 4, 1, 0
12, 3, 1, 0
13, 3, 0, -1
14, 4, 0, -1
15, 4, 1, -1
16, 3, 1, -1
*ELEMENT, TYPE=C3D8, ELSET=SOLID
1, 1, 2, 3, 4, 5, 6, 7, 8
2, 9, 10, 11, 12, 13, 14, 15, 16
*NSET, NSET=LEFT
1, 4, 5, 8
*NSET, NSET=RIGHT
2, 3, 6, 7
*SURFACE, NAME=TOP_SURF, TYPE=ELEMENT
SOLID, S2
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
                status = resp.status
                raw = resp.read()
                sc = resp.headers.get("Set-Cookie")
                if sc:
                    self.cookie = sc.split(";", 1)[0]
                resp_headers = dict(resp.headers.items())
        except urllib.error.HTTPError as err:
            status = err.code
            raw = err.read()
            resp_headers = dict(err.headers.items())
        if status != expect_status:
            raise AssertionError(f"{method} {path}: expected {expect_status}, got {status}: {raw.decode('utf-8', 'replace')}")
        return raw, resp_headers

    def get_json(self, path: str, expect_status=200):
        raw, _ = self.request("GET", path, expect_status=expect_status)
        return json.loads(raw.decode("utf-8"))

    def post_json(self, path: str, payload: dict, expect_status=200):
        raw, _ = self.request("POST", path, body=payload, expect_status=expect_status)
        data = json.loads(raw.decode("utf-8")) if raw else {}
        if expect_status == 200 and isinstance(data, dict) and "revision" in data:
            self.revision = int(data["revision"])
        return data

    def edit(self, payload: dict, expect_status=200):
        return self.post_json("/api/workspace/edit", payload, expect_status=expect_status)


def check(cond: bool, msg: str):
    if not cond:
        raise AssertionError("FAIL: " + msg)
    print("PASS:", msg)


def start_server(work_root: Path):
    env = os.environ.copy()
    env["MUSTELEM_WEB_PORT"] = str(PORT)
    env["MUSTELEM_WEB_WORK_ROOT"] = str(work_root)
    proc = subprocess.Popen(
        ["bash", str(REPO / "scripts/start-web-workspace.sh")],
        cwd=REPO,
        env=env,
        stdout=subprocess.PIPE,
        stderr=subprocess.STDOUT,
        text=True,
    )
    deadline = time.time() + 30
    while time.time() < deadline:
        if proc.poll() is not None:
            out = proc.stdout.read() if proc.stdout else ""
            raise RuntimeError(f"Mustelem.Web exited early ({proc.returncode}): {out}")
        try:
            urllib.request.urlopen(BASE + "/workspace.html", timeout=2).read()
            return proc
        except Exception:
            time.sleep(0.2)
    proc.terminate()
    raise RuntimeError("Mustelem.Web did not become ready in time.")


def main():
    tmp = Path(tempfile.mkdtemp(prefix="mustelem-m03-m04-"))
    server = None
    try:
        server = start_server(tmp / "storage")

        c = Client(BASE)
        c.request("POST", "/api/workspace", expect_status=204)
        ws = c.get_json("/api/workspace")
        c.revision = ws["revision"]

        # 1. Import base mesh with surface
        raw, _ = c.request("POST", "/api/workspace/import", body=BASE_INP.encode("utf-8"), headers={
            "Content-Type": "application/octet-stream",
            "X-File-Extension": ".inp",
            "X-File-Name": "base.inp",
            "X-Youngs-Modulus": "210000",
            "X-Poissons-Ratio": "0.3",
            "X-Inp-History-Dialect": "Calculix",
        })
        c.revision = json.loads(raw)["revision"]
        ws = c.get_json("/api/workspace")
        check(ws["summary"]["nodes"] == 8 and ws["summary"]["elements"] == 1 and len(ws["parts"]) == 1,
              "M03/M04: imported base mesh with 1 part")
        part_name = ws["parts"][0]["name"]

        # 2. M03-T02: Tree selection highlight returns filled faceNodes for surfaces & elements for parts
        surf_hl = c.get_json("/api/workspace/selection?key=" + urllib.parse.quote("model/mesh/surfaces/LOADED"))
        check(surf_hl["kind"] == "surface" and len(surf_hl["faceNodes"]) == 1 and len(surf_hl["faceNodes"][0]) == 4,
              "M03-T02: surface tree selection returns filled faceNodes")
        part_hl = c.get_json("/api/workspace/selection?key=" + urllib.parse.quote(f"model/mesh/parts/{part_name}"))
        check(part_hl["kind"] == "element" and part_hl["elements"] == [1],
              "M03-T02: part tree selection returns exact element IDs")

        # 3. M03-T01: Part rename + single-part deactivation guard
        c.edit({"action": "part-rename", "name": part_name, "newName": "Main_Block"})
        c.edit({"action": "part-active", "name": "Main_Block", "active": False}, expect_status=400)
        ws = c.get_json("/api/workspace")
        check(ws["parts"][0]["name"] == "Main_Block" and ws["parts"][0]["active"] is True,
              "M03-T01: part rename persisted and sole-part deactivation refused cleanly")

        # 4. M04-T01: Mesh append with deliberate ID/name/coordinate collisions + atomic bad append refusal
        rev_before_bad = c.revision
        c.request("POST", "/api/workspace/mesh/append", body=b"*NODE\n1, bad, 0, 0\n", headers={
            "Content-Type": "application/octet-stream",
            "X-File-Extension": ".inp",
            "X-File-Name": "broken.inp",
        }, expect_status=400)
        check(c.get_json("/api/workspace")["revision"] == rev_before_bad,
              "M04-T01: malformed mesh append fails atomically without changing revision")

        raw, _ = c.request("POST", "/api/workspace/mesh/append", body=COLLIDING_APPEND_INP.encode("utf-8"), headers={
            "Content-Type": "application/octet-stream",
            "X-File-Extension": ".inp",
            "X-File-Name": "second.inp",
        })
        appended = json.loads(raw)
        c.revision = appended["revision"]
        report = appended["report"]
        check(report["addedNodes"] == 8 and report["addedElements"] == 1 and report["nodeIdOffset"] == 8,
              "M04-T01: colliding mesh append offsets IDs without welding coincident nodes")
        check("LOADED" in report["renamedSurfaces"] and "SOLID" in report["renamedElementSets"],
              "M04-T01: colliding sets and surfaces are explicitly renamed and reported")
        ws = c.get_json("/api/workspace")
        check(ws["summary"]["nodes"] == 16 and ws["summary"]["elements"] == 2 and len(ws["parts"]) == 2,
              "M04-T01: combined workspace holds 16 nodes, 2 elements, 2 parts")

        # Multi-part active toggle now succeeds while Main_Block remains active
        second_part = report["addedParts"][0]
        c.edit({"action": "part-active", "name": second_part, "active": False})
        ws = c.get_json("/api/workspace")
        check(next(p for p in ws["parts"] if p["name"] == second_part)["active"] is False,
              "M03-T01: second part deactivated cleanly while primary part remains active")
        c.edit({"action": "part-active", "name": second_part, "active": True})

        # 5. M04-T02 / M04-T03: Duplicate regions + Coordinate Systems + local-CS Support (*Transform)
        c.edit({"action": "nodeset-duplicate", "name": "LEFT", "newName": "LEFT_DUP"})
        c.edit({"action": "elementset-duplicate", "name": "SOLID", "newName": "SOLID_DUP"})
        c.edit({"action": "surface-duplicate", "name": "LOADED", "newName": "LOADED_DUP"})
        c.edit({"action": "cs-add", "name": "CS_Cyl", "csType": "Cylindrical",
                "x1": 0, "y1": 0, "z1": 0, "x2": 1, "y2": 0, "z2": 0, "x3": 0, "y3": 0, "z3": 1})
        c.edit({"action": "cs-add", "name": "CS_Rect", "csType": "Rectangular",
                "x1": 0, "y1": 0, "z1": 0, "x2": 0, "y2": 1, "z2": 0, "x3": -1, "y3": 0, "z3": 0})
        ws = c.get_json("/api/workspace")
        step_name = ws["steps"][0]["name"]
        c.edit({"action": "boundary-add", "step": step_name, "name": "Fix_Local", "region": "LEFT_DUP",
                "boundaryKind": "DisplacementRotation", "coordinateSystem": "CS_Rect",
                "dofs": [{"mode": "Prescribed", "value": 0}, {"mode": "Prescribed", "value": 0}, {"mode": "Prescribed", "value": 0},
                         {"mode": "Free", "value": None}, {"mode": "Free", "value": None}, {"mode": "Free", "value": None}]})
        # Removal of referenced CS must fail
        c.edit({"action": "cs-remove", "name": "CS_Rect"}, expect_status=400)
        c.edit({"action": "cs-rename", "name": "CS_Rect", "newName": "CS_Rect_2"})
        c.edit({"action": "cs-remove", "name": "CS_Cyl"})

        # 6. M04-T04: Transform (Translate Copy + Mirror Copy) + Quality check
        c.edit({"action": "mesh-transform", "operation": "Translate", "parts": ["Main_Block"], "copy": True,
                "dx": 5, "dy": 0, "dz": 0})
        c.edit({"action": "mesh-transform", "operation": "Mirror", "parts": ["Main_Block"], "copy": True,
                "x": 0, "y": 0, "z": 0, "n1": 1, "n2": 0, "n3": 0})
        qual = c.get_json("/api/workspace/mesh/quality")
        check(qual["totalElements"] == 4 and qual["invertedCount"] == 0,
              "M04-T04: translate-copy and mirror-copy preserve positive orientation with 0 inverted elements")

        # 7. M04-T04: Inverted element detection, diagnostic set, deletion, Undo/Redo, and real CalculiX solve!
        raw, _ = c.request("POST", "/api/workspace/import", body=INVERTED_INP.encode("utf-8"), headers={
            "Content-Type": "application/octet-stream",
            "X-File-Extension": ".inp",
            "X-File-Name": "inverted.inp",
            "X-Youngs-Modulus": "210000",
            "X-Poissons-Ratio": "0.3",
            "X-Inp-History-Dialect": "Calculix",
        })
        c.revision = json.loads(raw)["revision"]
        qual = c.get_json("/api/workspace/mesh/quality")
        check(qual["invertedCount"] == 1 and qual["invertedElementIds"] == [2],
              "M04-T04: quality endpoint detects inverted element ID 2")

        c.edit({"action": "mesh-inverted-set", "name": "Bad_Elems"})
        c.edit({"action": "mesh-delete-elements", "elements": [2]})
        qual_after = c.get_json("/api/workspace/mesh/quality")
        check(qual_after["totalElements"] == 1 and qual_after["invertedCount"] == 0,
              "M04-T04: deleting bad element leaves 1 valid element and 0 inverted")

        # Undo restores exact inverted mesh & diagnostic set; Redo reapplies deletion
        c.post_json("/api/workspace/undo", {})
        qual_undo = c.get_json("/api/workspace/mesh/quality")
        check(qual_undo["totalElements"] == 2 and qual_undo["invertedCount"] == 1,
              "M04-T04: undo restores exact deleted element and nodes")
        c.post_json("/api/workspace/redo", {})
        qual_redo = c.get_json("/api/workspace/mesh/quality")
        check(qual_redo["totalElements"] == 1 and qual_redo["invertedCount"] == 0,
              "M04-T04: redo reapplies element deletion cleanly")

        # Add a local CS, BC & Force on the cleaned mesh, export .inp and solve with real CalculiX!
        ws = c.get_json("/api/workspace")
        step_name = ws["steps"][0]["name"]
        c.edit({"action": "cs-add", "name": "CS_Solve", "csType": "Rectangular",
                "x1": 0, "y1": 0, "z1": 0, "x2": 1, "y2": 0, "z2": 0, "x3": 0, "y3": 1, "z3": 0})
        c.edit({"action": "boundary-add", "step": step_name, "name": "Fix_Left", "region": "LEFT",
                "boundaryKind": "DisplacementRotation", "coordinateSystem": "CS_Solve",
                "dofs": [{"mode": "Prescribed", "value": 0}, {"mode": "Prescribed", "value": 0}, {"mode": "Prescribed", "value": 0},
                         {"mode": "Free", "value": None}, {"mode": "Free", "value": None}, {"mode": "Free", "value": None}]})
        c.edit({"action": "force-add", "step": step_name, "name": "Pull_Right", "region": "RIGHT",
                "f1": 100.0, "f2": 0.0, "f3": 0.0})

        inp_bytes, _ = c.request("GET", "/api/workspace/download/input")
        inp_text = inp_bytes.decode("utf-8")
        check("*Transform" in inp_text, "M04-T03: exported CalculiX input includes *Transform for local coordinate system")

        solve_dir = tmp / "ccx-solve"
        solve_dir.mkdir()
        (solve_dir / "job.inp").write_bytes(inp_bytes)
        run = subprocess.run([str(CCX), "-i", "job"], cwd=solve_dir, capture_output=True, text=True, timeout=60)
        check(run.returncode == 0 and (solve_dir / "job.frd").is_file(),
              f"M04-T04: real CalculiX solved cleaned + local-CS model cleanly (rc={run.returncode})")
        print("ALL M03 & M04 HTTP/CCX ACCEPTANCE CHECKS PASSED!")
    finally:
        if server is not None:
            server.terminate()
            try:
                server.wait(timeout=5)
            except subprocess.TimeoutExpired:
                server.kill()
        shutil.rmtree(tmp, ignore_errors=True)


if __name__ == "__main__":
    main()
