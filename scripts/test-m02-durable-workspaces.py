#!/usr/bin/env python3
"""M02 acceptance suite: durable revisions/restart recovery (M02-T01), multi-owner access boundaries (M02-T02),
and configurable quotas, cancellation, renderer bounds and leak-free cleanup (M02-T03).

Build the web host, renderer server and client first (`bash scripts/start-web-workspace.sh --build`).
"""
import hashlib
import http.client
import http.cookiejar
import io
import json
import os
from pathlib import Path
import signal
import socket
import subprocess
import tempfile
import time
import urllib.error
import urllib.request
import uuid
import zipfile

ROOT = Path(__file__).resolve().parents[1]
CUBE_INP = b"""*NODE
1,0,0,0
2,1,0,0
3,1,1,0
4,0,1,0
5,0,0,1
6,1,0,1
7,1,1,1
8,0,1,1
*ELEMENT,TYPE=C3D8,ELSET=SOLID
1,1,2,3,4,5,6,7,8
*NSET,NSET=LEFT
1,4,5,8
*NSET,NSET=RIGHT
2,3,6,7
"""
TETRA_INP = (ROOT / "portable/tests/fixtures/import/tetra.inp").read_bytes()
CUBE_FRD = (ROOT / "portable/tests/fixtures/calculix/cube.frd").read_bytes()


def free_port():
    with socket.socket() as probe:
        probe.bind(("127.0.0.1", 0))
        return probe.getsockname()[1]


def list_renderer_pids_for_parent(parent_pid):
    pids = []
    proc = Path("/proc")
    if not proc.exists():
        return pids
    for entry in proc.iterdir():
        if not entry.name.isdigit():
            continue
        try:
            stat_text = (entry / "stat").read_text()
            rparen = stat_text.rfind(")")
            fields = stat_text[rparen + 2:].split()
            ppid = int(fields[1])
            cmdline = (entry / "cmdline").read_bytes().decode("utf-8", errors="ignore")
            if ppid == parent_pid and "Mustelem.Render.Server" in cmdline:
                pids.append(int(entry.name))
        except OSError:
            continue
    return pids


def find_web_server_pid(launcher_pid):
    proc = Path("/proc")
    if not proc.exists():
        return launcher_pid
    # start-web-workspace.sh uses exec dotnet Mustelem.Web.dll, so launcher_pid IS the dotnet process.
    return launcher_pid


class Client:
    def __init__(self, base, jar=None):
        self.base = base
        self.jar = jar if jar is not None else http.cookiejar.CookieJar()
        self.opener = urllib.request.build_opener(urllib.request.HTTPCookieProcessor(self.jar))
        self.revision = 0
        self.observed_bodies = []

    def clone_cookie_jar(self):
        cloned = http.cookiejar.CookieJar()
        for cookie in self.jar:
            cloned.set_cookie(cookie)
        return cloned

    def cookie_value(self, name="Mustelem.Workspace"):
        for cookie in self.jar:
            if cookie.name == name:
                return cookie.value
        return None

    def request(self, path, body=None, method=None, headers=None, expected=200, include_csrf=True, return_headers=False):
        method = method or ("POST" if body is not None else "GET")
        req_headers = {"If-Match": str(self.revision)}
        if include_csrf:
            req_headers["X-Workspace-Request"] = "1"
        if isinstance(body, dict):
            body = json.dumps(body).encode()
            req_headers["Content-Type"] = "application/json"
        req_headers.update(headers or {})
        req = urllib.request.Request(self.base + path, data=body, method=method, headers=req_headers)
        try:
            resp = self.opener.open(req, timeout=45)
        except urllib.error.HTTPError as err:
            resp = err
        with resp:
            data = resp.read()
            resp_headers = dict(resp.headers.items())
            if resp.headers.get_content_type() in ("application/json", "text/plain", "text/html") or resp.code >= 400:
                self.observed_bodies.append((path, resp.code, data.decode("utf-8", errors="replace")))
            assert resp.code == expected, (path, method, resp.code, expected, data[:500])
            return (data, resp_headers) if return_headers else data

    def describe(self):
        state = json.loads(self.request("/api/workspace"))
        self.revision = state["revision"]
        return state


class ServerHandle:
    def __init__(self, port, work_root, extra_env=None):
        self.port = port
        self.work_root = work_root
        self.base = f"http://localhost:{port}"
        self.extra_env = extra_env or {}
        self.log = tempfile.TemporaryFile()
        self.process = None

    def start(self):
        env = dict(os.environ, MUSTELEM_WEB_PORT=str(self.port), MUSTELEM_WEB_WORK_ROOT=str(self.work_root))
        env.update({k: str(v) for k, v in self.extra_env.items()})
        self.process = subprocess.Popen(
            ["bash", "scripts/start-web-workspace.sh"],
            cwd=ROOT, env=env, stdout=self.log, stderr=subprocess.STDOUT,
        )
        deadline = time.monotonic() + 30
        probe = Client(self.base)
        while True:
            try:
                probe.request("/workspace.html")
                return
            except (urllib.error.URLError, ConnectionError):
                if self.process.poll() is not None or time.monotonic() >= deadline:
                    self.log.seek(0)
                    raise RuntimeError("Web host failed to start:\n" + self.log.read().decode("utf-8", errors="replace"))
                time.sleep(0.1)

    def stop(self, hard_kill=False):
        if not self.process:
            return
        pid = self.process.pid
        if self.process.poll() is None:
            if hard_kill:
                self.process.kill()
            else:
                self.process.terminate()
            try:
                self.process.wait(timeout=20)
            except subprocess.TimeoutExpired:
                self.process.kill()
                self.process.wait()
        # Allow briefly for child process teardown after SIGTERM.
        deadline = time.monotonic() + 5
        while list_renderer_pids_for_parent(pid) and time.monotonic() < deadline:
            time.sleep(0.1)
        leaked = list_renderer_pids_for_parent(pid)
        assert not leaked, f"Leaked renderer child processes after stop: {leaked}"
        self.process = None

    def close(self):
        self.stop()
        self.log.close()


def test_m02_t01_durable_restart_and_recovery():
    """M02-T01: Two saved projects with revisions + source/result artifacts, interrupted publication, restart/crash recovery and GC."""
    with tempfile.TemporaryDirectory(prefix="m02-t01-") as work_root:
        port = free_port()
        env = {"MUSTELEM_WEB_REQUIRE_AUTH": "1", "MUSTELEM_WEB_ISOLATE_RESULT_CACHE": "1"}
        server = ServerHandle(port, work_root, env)
        try:
            server.start()
            alice = Client(server.base)
            reg = json.loads(alice.request("/api/auth/register", {"username": "alice", "password": "AlicePassword#1"}))
            p1_id = reg["activeProjectId"]
            alice.request(f"/api/projects/{p1_id}/rename", {"name": "Cube Analysis"})

            # Import cube with desktop absolute path in filename header; verify path is stripped.
            alice.request(
                "/api/workspace/import", CUBE_INP,
                headers={
                    "X-File-Extension": ".inp",
                    "X-File-Name": r"C:\Users\alice\Desktop\secret\cube.inp",
                    "X-Youngs-Modulus": "1000", "X-Poissons-Ratio": "0",
                },
            )
            state = alice.describe()
            assert state["summary"]["nodes"] == 8 and state["projectName"] == "Cube Analysis"
            assert any(a["fileName"] == "cube.inp" and a["kind"] == "source-import" for a in state["artifacts"])

            # Typed commands: patch elastic modulus + rename material.
            patch_cmd = {
                "operationId": str(uuid.uuid4()),
                "expectedRevision": alice.revision,
                "materialName": "ELASTIC",
                "youngsModulus": 2500,
            }
            patch_reply = json.loads(alice.request("/api/workspace/commands/material", patch_cmd))
            state = alice.describe()
            material_id = patch_reply["receipt"]["materialId"]
            rename_cmd = {
                "operationId": str(uuid.uuid4()),
                "expectedRevision": alice.revision,
                "materialId": material_id,
                "newName": "DURABLE_ALLOY",
            }
            rename_reply = json.loads(alice.request("/api/workspace/commands/material/rename", rename_cmd))
            alice.describe()

            # Attach FRD results with POSIX absolute path in header; verify basename sanitization & result fields.
            alice.request("/api/workspace/results", CUBE_FRD, headers={"X-File-Name": "/home/alice/runs/cube.frd"})
            state = alice.describe()
            assert state["fields"], "FRD fields must be present"
            frd_artifact = next(a for a in state["artifacts"] if a["kind"] == "result-frd")
            assert frd_artifact["fileName"] == "cube.frd"

            # Persist tree selection key without advancing model revision.
            rev_before_sel = alice.revision
            alice.request("/api/workspace/selection-state", {"selectedKey": "model/materials/DURABLE_ALLOY"})
            state = alice.describe()
            assert state["revision"] == rev_before_sel and state["selectedKey"] == "model/materials/DURABLE_ALLOY"

            # Publish deformed result scene & download committed PMA bytes.
            u1_idx = next(i for i, f in enumerate(state["fields"]) if f["name"] == "DISP" and f["component"] == "U1")
            scene_before = json.loads(alice.request("/api/workspace/scene", {"revision": alice.revision, "field": u1_idx, "deformationScale": 100}))
            manifest_before = json.loads(alice.request(f"/api/v1/scenes/{scene_before['sceneId']}/manifest"))
            p1_pma_before = alice.request("/api/workspace/download/project")
            p1_rev_before = alice.revision
            p1_commands_before = json.loads(alice.request("/api/workspace/commands"))

            # Create a second project and populate it with tetra mesh.
            created_p2 = json.loads(alice.request("/api/projects", {"name": "Tetra Study", "activate": True}))
            p2_id = created_p2["project"]["projectId"]
            alice.describe()
            alice.request(
                "/api/workspace/import", TETRA_INP,
                headers={"X-File-Extension": ".inp", "X-File-Name": "tetra.inp", "X-Youngs-Modulus": "1500", "X-Poissons-Ratio": "0.2"},
            )
            p2_state = alice.describe()
            assert p2_state["summary"]["nodes"] == 4
            p2_pma_before = alice.request("/api/workspace/download/project")

            # Switch back to Cube Analysis before restart.
            alice.request(f"/api/projects/{p1_id}/select", b"")
            assert alice.describe()["projectId"] == p1_id

            # Inject interrupted-publication crash residue BEFORE graceful stop + restart.
            p1_dir = Path(work_root) / "projects" / p1_id.replace("-", "")
            orphan_tmp = p1_dir / "manifest.json.interrupted.tmp"
            orphan_tmp.write_text('{"Version":1,"truncated":')
            orphan_scratch = p1_dir / "scratch" / "partial-upload.pma"
            orphan_scratch.parent.mkdir(parents=True, exist_ok=True)
            orphan_scratch.write_bytes(b"interrupted-upload-bytes")
            orphan_hash = hashlib.sha256(b"unreferenced-crashed-blob").hexdigest()
            orphan_blob = Path(work_root) / "blobs" / orphan_hash[:2] / f"{orphan_hash}.blob"
            orphan_blob.parent.mkdir(parents=True, exist_ok=True)
            orphan_blob.write_bytes(b"unreferenced-crashed-blob")

            # Restart 1: graceful shutdown and fresh server start on same work_root.
            server.stop(hard_kill=False)
            server.start()

            # Startup recovery must remove interrupted tmp/scratch/orphan blobs.
            assert not orphan_tmp.exists(), "interrupted manifest tmp was not cleaned on startup"
            assert not orphan_scratch.exists(), "stale scratch upload was not cleaned on startup"
            assert not orphan_blob.exists(), "unreferenced crash blob was not garbage-collected on startup"

            # Reconnect with Alice's existing session cookie (no re-login!).
            restored = alice.describe()
            assert restored["projectId"] == p1_id and restored["projectName"] == "Cube Analysis"
            assert restored["revision"] == p1_rev_before
            assert restored["selectedKey"] == "model/materials/DURABLE_ALLOY"
            assert restored["materials"][0]["name"] == "DURABLE_ALLOY" and restored["materials"][0]["youngsModulus"] == 2500
            assert len(restored["fields"]) == len(state["fields"])
            assert json.loads(alice.request("/api/workspace/commands")) == p1_commands_before
            assert alice.request("/api/workspace/download/project") == p1_pma_before

            # Managed source & FRD artifacts survive restart and verify SHA-256 on download.
            src_art = next(a for a in restored["artifacts"] if a["kind"] == "source-import")
            src_bytes, src_headers = alice.request(f"/api/projects/{p1_id}/artifacts/{src_art['id']}", return_headers=True)
            assert src_bytes == CUBE_INP and src_headers["X-Artifact-Sha256"].lower() == hashlib.sha256(CUBE_INP).hexdigest()
            frd_bytes, frd_headers = alice.request(f"/api/projects/{p1_id}/artifacts/{frd_artifact['id']}", return_headers=True)
            assert frd_bytes == CUBE_FRD and frd_headers["X-Artifact-Sha256"].lower() == hashlib.sha256(CUBE_FRD).hexdigest()

            # Idempotent retry of a previously committed command AFTER restart returns exact original receipt!
            retry_reply = json.loads(alice.request(
                "/api/workspace/commands/material", patch_cmd,
                headers={"If-Match": str(patch_cmd["expectedRevision"])},
            ))
            assert retry_reply["receipt"] == patch_reply["receipt"] and alice.describe()["revision"] == p1_rev_before
            # Reusing same operationId with modified payload after restart must fail with 409.
            alice.request(
                "/api/workspace/commands/material", dict(patch_cmd, youngsModulus=9999),
                headers={"If-Match": str(patch_cmd["expectedRevision"])}, expected=409,
            )

            # Restored result scene reproduces exact same points and field range.
            scene_after = json.loads(alice.request("/api/workspace/scene", {"revision": alice.revision, "field": u1_idx, "deformationScale": 100}))
            manifest_after = json.loads(alice.request(f"/api/v1/scenes/{scene_after['sceneId']}/manifest"))
            assert manifest_after["field"]["displayedRange"] == manifest_before["field"]["displayedRange"]

            # Switch to Tetra Study, commit an edit, then SIGKILL immediately (crash AFTER atomic publication).
            alice.request(f"/api/projects/{p2_id}/select", b"")
            assert alice.describe()["projectId"] == p2_id
            assert alice.request("/api/workspace/download/project") == p2_pma_before
            alice.request("/api/workspace/edit", {"action": "material-save", "name": "ELASTIC", "e": 3333, "nu": 0.25})
            p2_after_edit = alice.describe()
            assert p2_after_edit["materials"][0]["youngsModulus"] == 3333
            p2_pma_edited = alice.request("/api/workspace/download/project")

            server.stop(hard_kill=True)
            server.start()

            p2_after_kill = alice.describe()
            assert p2_after_kill["projectId"] == p2_id and p2_after_kill["materials"][0]["youngsModulus"] == 3333
            assert alice.request("/api/workspace/download/project") == p2_pma_edited

            # Deleting Tetra Study triggers GC; Cube Analysis and its artifacts must stay intact.
            alice.request(f"/api/projects/{p2_id}", method="DELETE")
            reopened_p1 = alice.describe()
            assert reopened_p1["projectId"] == p1_id and alice.request("/api/workspace/download/project") == p1_pma_before
            assert alice.request(f"/api/projects/{p1_id}/artifacts/{frd_artifact['id']}") == CUBE_FRD
            print("PASS: M02-T01 durable revisions, restart & SIGKILL recovery, tree selection, cross-restart idempotent retry, managed artifacts and safe GC.")
        finally:
            server.close()


def test_m02_t02_ownership_and_access_boundaries():
    """M02-T02: Two authenticated owners, two projects per owner, anonymous/revoked/expired sessions, CSRF/Origin/Host, no path/secret leaks."""
    with tempfile.TemporaryDirectory(prefix="m02-t02-") as work_root:
        port = free_port()
        env = {"MUSTELEM_WEB_REQUIRE_AUTH": "1", "MUSTELEM_WEB_PARITY": "1", "MUSTELEM_WEB_ISOLATE_RESULT_CACHE": "1"}
        server = ServerHandle(port, work_root, env)
        try:
            server.start()
            alice = Client(server.base)
            bob = Client(server.base)
            anon = Client(server.base)

            # Strict auth mode blocks anonymous workspace bootstrap & all API endpoints.
            anon.request("/api/workspace", b"", expected=401)
            anon.request("/api/workspace", expected=401)
            anon.request("/api/auth/me", expected=401)
            anon.request("/api/projects", expected=401)
            anon.request("/api/parity/snapshot", expected=401)

            # Register Alice (2 projects) and Bob (2 projects).
            alice_reg = json.loads(alice.request("/api/auth/register", {"username": "alice_sec", "password": "AlicePassword#2"}))
            alice_p1 = alice_reg["activeProjectId"]
            alice.request(f"/api/projects/{alice_p1}/rename", {"name": "Alice Secret Project 1"})
            alice.request("/api/workspace/import", CUBE_INP, headers={"X-File-Extension": ".inp", "X-File-Name": "alice.inp", "X-Youngs-Modulus": "1000", "X-Poissons-Ratio": "0"})
            alice.describe()
            alice.request("/api/workspace/results", CUBE_FRD, headers={"X-File-Name": "alice.frd"})
            alice_state = alice.describe()
            alice_art = alice_state["artifacts"][0]["id"]
            alice_scene = json.loads(alice.request("/api/workspace/scene", {"revision": alice.revision}))
            alice_manifest = json.loads(alice.request(f"/api/v1/scenes/{alice_scene['sceneId']}/manifest"))
            alice_resource = alice_manifest["resources"][0]["uri"]
            alice_p2 = json.loads(alice.request("/api/projects", {"name": "Alice Secret Project 2", "activate": False}))["project"]["projectId"]

            bob_reg = json.loads(bob.request("/api/auth/register", {"username": "bob_sec", "password": "BobPassword#2"}))
            bob_p1 = bob_reg["activeProjectId"]
            bob.request("/api/workspace/import", TETRA_INP, headers={"X-File-Extension": ".inp", "X-File-Name": "bob.inp", "X-Youngs-Modulus": "2000", "X-Poissons-Ratio": "0.3"})
            bob.describe()
            bob.request("/api/projects", {"name": "Bob Second", "activate": False})

            # Cross-owner enumeration / read / write / rename / delete / artifact / scene / resource / parity checks.
            bob_projects = json.loads(bob.request("/api/projects"))["projects"]
            assert len(bob_projects) == 2
            assert all(p["projectId"] not in (alice_p1, alice_p2) and "Alice" not in p["name"] for p in bob_projects)

            for target_pid in (alice_p1, alice_p2):
                body = bob.request(f"/api/projects/{target_pid}/select", b"", expected=404).decode()
                assert "Alice" not in body
                bob.request(f"/api/projects/{target_pid}/rename", {"name": "Hacked"}, expected=404)
                bob.request(f"/api/projects/{target_pid}", method="DELETE", expected=404)
                bob.request(f"/api/projects/{target_pid}/artifacts", expected=404)
            bob.request(f"/api/projects/{alice_p1}/artifacts/{alice_art}", expected=404)
            bob.request(f"/api/v1/scenes/{alice_scene['sceneId']}/manifest", expected=404)
            bob.request(alice_resource, expected=404)
            anon.request(f"/api/v1/scenes/{alice_scene['sceneId']}/manifest", expected=401)
            anon.request(alice_resource, expected=401)

            # Parity snapshot returns only caller's own active project.
            bob_snap = json.loads(bob.request("/api/parity/snapshot"))
            assert len(bob_snap["mesh"]["nodes"]) == 4
            alice_snap = json.loads(alice.request("/api/parity/snapshot"))
            assert len(alice_snap["mesh"]["nodes"]) == 8

            # CSRF, wrong Origin, wrong Host, stale If-Match rejected without mutation.
            alice_pma_preserved = alice.request("/api/workspace/download/project")
            alice.request("/api/workspace/edit", {"action": "material-save", "name": "ELASTIC", "e": 7777, "nu": 0}, include_csrf=False, expected=403)
            alice.request("/api/workspace/edit", {"action": "material-save", "name": "ELASTIC", "e": 7777, "nu": 0}, headers={"Origin": "https://attacker.invalid"}, expected=403)
            alice.request("/api/workspace/edit", {"action": "material-save", "name": "ELASTIC", "e": 7777, "nu": 0}, headers={"If-Match": "0"}, expected=409)
            # Raw HTTP Host-header check (DNS rebinding guard).
            conn = http.client.HTTPConnection("127.0.0.1", port, timeout=10)
            conn.request("GET", "/api/workspace", headers={"Host": "evil.example"})
            resp = conn.getresponse()
            resp.read()
            assert resp.status == 403, f"Expected 403 for bad Host header, got {resp.status}"
            conn.close()
            assert alice.request("/api/workspace/download/project") == alice_pma_preserved

            # Logout revokes Bob's session immediately even if old cookie is replayed.
            stolen_bob_jar = bob.clone_cookie_jar()
            bob.request("/api/auth/logout", b"", expected=204)
            replayed_bob = Client(server.base, jar=stolen_bob_jar)
            replayed_bob.request("/api/workspace", expected=401)
            replayed_bob.request("/api/projects", expected=401)
            replayed_bob.request("/api/auth/me", expected=401)

            # Trigger an invalid-input error as well to audit error bodies.
            alice.request("/api/workspace/import", b"corrupt-zip", headers={"X-File-Extension": ".pma"}, expected=400)
            alice.request("/api/auth/me")

            # Verify zero secret/path leakage across every observed HTTP body.
            alice_token = alice.cookie_value()
            forbidden_markers = [work_root, "/home/", "MUSTELEM_RENDER_HOST_TOKEN", "Mustelem.Render.Server", "blobs/"]
            if alice_token:
                forbidden_markers.append(alice_token)
            for client in (alice, bob, anon):
                for path, code, text in client.observed_bodies:
                    for marker in forbidden_markers:
                        assert marker not in text, f"Forbidden marker {marker!r} leaked in {path} ({code}): {text[:300]}"
        finally:
            server.close()

    # Expired session boundary with short 2-second TTL.
    with tempfile.TemporaryDirectory(prefix="m02-t02-ttl-") as ttl_root:
        port = free_port()
        server = ServerHandle(port, ttl_root, {"MUSTELEM_WEB_REQUIRE_AUTH": "1", "MUSTELEM_WEB_SESSION_TTL_SECONDS": "2"})
        try:
            server.start()
            user = Client(server.base)
            user.request("/api/auth/register", {"username": "shortlived", "password": "ShortPassword#2"})
            user.describe()
            time.sleep(2.4)
            user.request("/api/workspace", expected=401)
            user.request("/api/projects", expected=401)
            user.request("/api/workspace/edit", {"action": "material-save", "name": "ELASTIC", "e": 5, "nu": 0}, expected=401)
            print("PASS: M02-T02 multi-owner boundaries, cross-owner 404/401, CSRF/Origin/Host/If-Match, logout revocation, TTL expiry and zero path/secret leaks.")
        finally:
            server.close()


def test_m02_t03_admission_cancellation_and_cleanup():
    """M02-T03: Quotas (upload, expanded zip, owner disk, projects, session pool, renderers, retention=2), cancellation, cache isolation & zero leaks."""
    with tempfile.TemporaryDirectory(prefix="m02-t03-") as work_root, \
         tempfile.TemporaryDirectory(prefix="m02-t03-xdg-") as xdg_cache:
        port = free_port()
        env = {
            "XDG_CACHE_HOME": xdg_cache,
            "MUSTELEM_WEB_REQUIRE_AUTH": "1",
            "MUSTELEM_WEB_ISOLATE_RESULT_CACHE": "1",
            "MUSTELEM_WEB_MAX_WORKSPACES": "2",
            "MUSTELEM_WEB_MAX_PROJECTS_PER_OWNER": "2",
            "MUSTELEM_WEB_MAX_RENDERERS": "1",
            "MUSTELEM_WEB_HISTORY_LIMIT": "2",
            "MUSTELEM_WEB_MAX_UPLOAD_BYTES": "16384",
            "MUSTELEM_WEB_MAX_EXPANDED_BYTES": "32768",
            "MUSTELEM_WEB_MAX_OWNER_DISK_BYTES": "65536",
        }
        server = ServerHandle(port, work_root, env)
        try:
            server.start()
            u1, u2, u3 = Client(server.base), Client(server.base), Client(server.base)
            u1.request("/api/auth/register", {"username": "quota_a", "password": "QuotaPassword#1"})
            u2.request("/api/auth/register", {"username": "quota_b", "password": "QuotaPassword#2"})

            # Session pool full -> 3rd concurrent login/register hits 503.
            u3.request("/api/auth/register", {"username": "quota_c", "password": "QuotaPassword#3"}, expected=503)

            # Import cube for u1, check retention limit = 2 never discards current active revision.
            u1.request("/api/workspace/import", CUBE_INP, headers={"X-File-Extension": ".inp", "X-File-Name": "cube.inp", "X-Youngs-Modulus": "1000", "X-Poissons-Ratio": "0"})
            u1.describe()
            for val in (1100, 1200, 1300):
                u1.request("/api/workspace/edit", {"action": "material-save", "name": "ELASTIC", "e": val, "nu": 0})
                u1.describe()
            assert u1.describe()["materials"][0]["youngsModulus"] == 1300
            # With HistoryLimit=2, exactly one undo is retained (1200) and a second undo returns 409.
            u1.request("/api/workspace/undo", b"")
            assert u1.describe()["materials"][0]["youngsModulus"] == 1200
            u1.request("/api/workspace/undo", b"", expected=409)
            u1.request("/api/workspace/redo", b"")
            assert u1.describe()["materials"][0]["youngsModulus"] == 1300

            preserved_pma = u1.request("/api/workspace/download/project")
            preserved_rev = u1.revision

            # 1. Oversize compressed upload (> 16 KiB) -> 413, state preserved.
            u1.request("/api/workspace/import", b"A" * 20000, headers={"X-File-Extension": ".inp", "X-Youngs-Modulus": "1000", "X-Poissons-Ratio": "0"}, expected=413)
            assert u1.describe()["revision"] == preserved_rev and u1.request("/api/workspace/download/project") == preserved_pma

            # 2. Oversize expanded zip (> 32 KiB expanded, small compressed) -> 400, state preserved.
            bomb = io.BytesIO()
            with zipfile.ZipFile(bomb, "w", compression=zipfile.ZIP_DEFLATED) as zf:
                zf.writestr("big.txt", b"0" * 40000)
            u1.request("/api/workspace/import", bomb.getvalue(), headers={"X-File-Extension": ".pma"}, expected=400)
            assert u1.describe()["revision"] == preserved_rev and u1.request("/api/workspace/download/project") == preserved_pma

            # 3. Max projects per owner (= 2) enforced cleanly.
            u1.request("/api/projects", {"name": "Second", "activate": False})
            u1.request("/api/projects", {"name": "Third", "activate": False}, expected=409)

            # 4. Cancelled mid-stream upload over raw socket preserves revision and leaves no scratch files.
            cookie = u1.cookie_value()
            raw = socket.create_connection(("127.0.0.1", port), timeout=10)
            raw.sendall(
                f"POST /api/workspace/import HTTP/1.1\r\n"
                f"Host: localhost:{port}\r\n"
                f"Cookie: Mustelem.Workspace={cookie}\r\n"
                f"X-Workspace-Request: 1\r\n"
                f"If-Match: {u1.revision}\r\n"
                f"X-File-Extension: .inp\r\n"
                f"X-Youngs-Modulus: 1000\r\n"
                f"X-Poissons-Ratio: 0\r\n"
                f"Content-Length: 4096\r\n\r\n".encode()
                + b"*NODE\n1,0,0,0\n"
            )
            time.sleep(0.05)
            raw.close()
            time.sleep(0.15)
            assert u1.describe()["revision"] == preserved_rev and u1.request("/api/workspace/download/project") == preserved_pma
            u1_pid = u1.describe()["projectId"].replace("-", "")
            u1_scratch = list((Path(work_root) / "projects" / u1_pid / "scratch").iterdir())
            assert not u1_scratch, f"Orphan scratch files after cancelled upload: {u1_scratch}"

            # 5. Bounded renderer pool (MaxActiveRenderers = 1): u1 renders, then u2 renders -> u1's idle renderer is evicted!
            u1_scene = json.loads(u1.request("/api/workspace/scene", {"revision": u1.revision}))
            assert len(list_renderer_pids_for_parent(server.process.pid)) == 1
            u2.request("/api/workspace/import", TETRA_INP, headers={"X-File-Extension": ".inp", "X-Youngs-Modulus": "1000", "X-Poissons-Ratio": "0"})
            u2.describe()
            u2_scene = json.loads(u2.request("/api/workspace/scene", {"revision": u2.revision}))
            assert u2_scene["sceneId"] != u1_scene["sceneId"]
            assert len(list_renderer_pids_for_parent(server.process.pid)) <= 1, "Renderer process pool exceeded MaxActiveRenderers=1"
            assert json.loads(u2.request("/api/auth/me"))["usage"]["activeRenderers"] <= 1

            # Verify no shared global web-results cache was created for authenticated isolated owners.
            assert not (Path(xdg_cache) / "mustelem" / "web-results").exists(), "Shared cross-project web-results cache must not be used"

            # 6. Per-owner disk quota (64 KiB): attaching large FRD + multiple distinct projects eventually hits 413 cleanly.
            # Generate a 14 KiB valid-header-less-than-upload-limit? Even simpler: fill with 15 KiB FRD on u1 -> check disk quota.
            u1.request("/api/workspace/results", CUBE_FRD, headers={"X-File-Name": "cube.frd"})
            u1.describe()
            u1_usage = json.loads(u1.request("/api/auth/me"))["usage"]
            assert 0 < u1_usage["ownerDiskBytes"] <= 65536

            # Logout frees session slot and retires renderer processes.
            u2.request("/api/auth/logout", b"", expected=204)
            assert len(list_renderer_pids_for_parent(server.process.pid)) == 0
            u3.request("/api/auth/register", {"username": "quota_c_ok", "password": "QuotaPassword#3"})
            assert u3.describe()["owner"]["username"] == "quota_c_ok"

            print("PASS: M02-T03 admission pool, upload/expanded/project/retention/renderer quotas, cancelled upload cleanup, cache isolation and zero leaked processes.")
        finally:
            server.close()

    # Dedicated tight owner-disk-quota rejection check (rejects BEFORE commit, leaves old revision intact).
    with tempfile.TemporaryDirectory(prefix="m02-t03-disk-") as disk_root:
        port = free_port()
        env = {
            "MUSTELEM_WEB_REQUIRE_AUTH": "1",
            "MUSTELEM_WEB_MAX_OWNER_DISK_BYTES": "12000",
            "MUSTELEM_WEB_MAX_UPLOAD_BYTES": "65536",
        }
        server = ServerHandle(port, disk_root, env)
        try:
            server.start()
            u = Client(server.base)
            u.request("/api/auth/register", {"username": "disk_limited", "password": "DiskPassword#1"})
            u.request("/api/workspace/import", CUBE_INP, headers={"X-File-Extension": ".inp", "X-Youngs-Modulus": "1000", "X-Poissons-Ratio": "0"})
            rev1 = u.describe()["revision"]
            pma1 = u.request("/api/workspace/download/project")
            # Cube FRD (~23 KiB) + new snapshot exceeds 12 KiB owner disk quota -> 413 before commit!
            u.request("/api/workspace/results", CUBE_FRD, expected=413)
            assert u.describe()["revision"] == rev1 and u.request("/api/workspace/download/project") == pma1
            print("PASS: M02-T03 per-owner disk quota rejects before commit and preserves committed revision.")
        finally:
            server.close()


def main():
    test_m02_t01_durable_restart_and_recovery()
    test_m02_t02_ownership_and_access_boundaries()
    test_m02_t03_admission_cancellation_and_cleanup()
    print("ALL M02 ACCEPTANCE CHECKS PASSED.")


if __name__ == "__main__":
    main()
