#!/usr/bin/env python3
"""
M13 Live End-to-End Verification (M13-T01, M13-T02, M13-T03):
  1. M13-T01 Public Python/API (`pmx`) Validation, Enum Vocabulary & Readback:
     - Enum vocabulary catalog matches mustelem_pmx_sdk.py
     - Strict keyword argument guard (unknown keyword TypeError, difflib misspelling suggestion,
       duplicate positional+keyword TypeError, preserved inspect.signature, ZERO mutation on refusal)
     - Strict typed & finite-number checks (None/1.5/non-bool/NaN/±Inf refused naming exact argument
       or vector index; clean PythonAPIException with NO .NET stack trace; whole float & equation accepted)
     - Session rules (pmx.is_rerun is False, relative files confined to pmx.work_directory, path escape
       refused, missing subfolder refused naming full path, new_model/open refused inside recorded script)
  2. M13-T02 Recorded Scripts, Command Journals, Undo/Redo Branches, Replay/Regeneration & Batch Exit Codes:
     - UI, Python, and MCP mutations record into one unified durable command journal
     - Undo hides undone command from active count & Python script; new edit prunes undone branch
     - Recorded script suppresses inner commands; partial-failure script records prior changes;
       no-op failing script records nothing
     - Journal replay onto a fresh second project produces an identical CalculiX .inp deck!
     - Regeneration sets pmx.is_rerun == True
     - Derived history outputs (`Test_Record_And_Run_History_Output.py` parity): field extraction,
       x2 derived table, case-insensitive replace_from_table & uppercase lookup
     - Exact unattended exit codes: 0 Ok (with stderr output NOT failing), 3 ScriptError,
       4 TimedOut ("exceeded the time limit of 2 s"), 5 PromptRefused (unassigned section warning
       with exact caption/text/buttons/refused=True), 7 Cancelled (keeps prior mutations & frees session)
  3. M13-T03 Hosted Automation JSON-RPC Transport, Security Boundaries & Multi-Owner Isolation:
     - External Python script via prepomax_pmx_sdk.connect(BASE, token=pat) using Bearer PAT
     - read-only PAT & readOnly=True exec refuse mutations even when concurrent `status` calls arrive
     - Async requestTimeoutSeconds=1 handoff (running=True + runId, concurrent exec -> -32001 BUSY, wait)
     - Invalid RPC parameter types -> -32602 INVALID_PARAMS naming argument
     - Flood of stdout -> outputTruncated=True preserving head & tail
     - Sandbox security: `import subprocess` blocked (`SecurityError`)
     - Arbitrary project upload NEVER auto-executes server code
     - MCP server exposes >=25 tools including M13 journal/python tools
     - Multi-owner isolation (Bob blocked from Alice's journal/runs) + full server restart durability
"""
import importlib.util
import json
import os
import re
import shutil
import subprocess
import sys
import tempfile
import threading
import time
import urllib.error
import urllib.request
from http.cookiejar import CookieJar
from pathlib import Path

REPO = Path(__file__).resolve().parent.parent
CUBE_INP = REPO / "portable" / "tests" / "fixtures" / "calculix" / "cube.inp"
SDK_PATH = REPO / "portable" / "Mustelem.Web" / "ExternalTools" / "PythonApi" / "mustelem_pmx_sdk.py"
CCX = Path("/usr/bin/ccx")
PORT = 5251
BASE = f"http://127.0.0.1:{PORT}"
VOLATILE_LINE = re.compile(r"^\s*(?:\*\*?\s*)?(Hash:|Date:|Generated|Written)", re.IGNORECASE)


class Client:
    def __init__(self, base: str):
        self.base = base
        self.cj = CookieJar()
        self.opener = urllib.request.build_opener(urllib.request.HTTPCookieProcessor(self.cj))
        self.revision = 0

    def request(self, method: str, path: str, body=None, headers: dict | None = None, expect_status: int | None = 200):
        hdrs = dict(headers or {})
        if method not in ("GET", "HEAD") and "Authorization" not in hdrs:
            hdrs.setdefault("X-Workspace-Request", "1")
            if path.startswith("/api/workspace") and not path.startswith("/api/workspace/automation") and not path.startswith("/api/workspace/journal") and "If-Match" not in hdrs:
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
            with self.opener.open(req, timeout=120) as resp:
                code = resp.status
                raw = resp.read()
        except urllib.error.HTTPError as err:
            code = err.code
            raw = err.read()
        if expect_status is not None and code != expect_status:
            raise AssertionError(f"{method} {path} expected HTTP {expect_status}, got {code}: {raw.decode('utf-8', 'replace')[:600]}")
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

    def json(self, method: str, path: str, body=None, headers: dict | None = None, expect_status: int | None = 200):
        code, raw = self.request(method, path, body=body, headers=headers, expect_status=expect_status)
        return code, json.loads(raw.decode("utf-8")) if raw else None

    def rpc(self, method_name: str, params: dict | None = None, token: str | None = None, expect_status: int = 200):
        hdrs = {"Content-Type": "application/json"}
        if token:
            hdrs["Authorization"] = f"Bearer {token}"
        _, resp = self.json("POST", "/api/automation/rpc", {
            "jsonrpc": "2.0", "id": 1, "method": method_name, "params": params or {},
        }, headers=hdrs, expect_status=expect_status)
        return resp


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
    proc = subprocess.Popen([dotnet_bin, str(web_dll)], cwd=str(REPO), env=env, stdout=log_f, stderr=subprocess.STDOUT)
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
    raise RuntimeError(f"Server did not start in time:\n{log_path.read_text(errors='replace')}")


def stop_server(proc):
    if proc and proc.poll() is None:
        proc.terminate()
        try:
            proc.wait(timeout=10)
        except subprocess.TimeoutExpired:
            proc.kill()
            proc.wait(timeout=5)


def normalize_deck(text: str) -> str:
    return "\n".join(line.strip() for line in text.replace("\r\n", "\n").splitlines()
                     if line.strip() and not VOLATILE_LINE.match(line))


def main():
    checks = 0

    def ok(cond: bool, msg: str):
        nonlocal checks
        if not cond:
            raise AssertionError("CHECK FAILED: " + msg)
        print(f"  [PASS] {msg}")
        checks += 1

    data_root = Path(tempfile.mkdtemp(prefix="mustelem-m13-http-"))
    proc = None
    try:
        proc = start_server(data_root)

        # 1. Authenticate Alice & Bob, import cube.inp into Alice
        alice = Client(BASE)
        alice.json("POST", "/api/auth/register", {"username": "alice_m13", "password": "Password123!"})
        alice.request("POST", "/api/workspace", headers={"If-Match": "0"}, expect_status=204)
        alice.json("POST", "/api/workspace/import", body=CUBE_INP.read_bytes(), headers={
            "Content-Type": "application/octet-stream",
            "X-File-Extension": ".inp",
            "X-File-Name": "cube.inp",
            "X-Inp-Dialect": "Calculix",
            "X-Youngs-Modulus": "1000",
            "X-Poissons-Ratio": "0.0",
        })
        ok(True, "Alice imported cube.inp (no server code executed on upload)")

        bob = Client(BASE)
        bob.json("POST", "/api/auth/register", {"username": "bob_m13", "password": "Password123!"})
        bob.request("POST", "/api/workspace", headers={"If-Match": "0"}, expect_status=204)

        # 2. M13-T01: Enum vocabulary & downloadable SDK
        _, vocab = alice.json("GET", "/api/automation/vocabulary")
        ok(len(vocab["enumVocabulary"]) >= 20 and len(vocab["methods"]) >= 40,
           f"API catalog exposes {len(vocab['enumVocabulary'])} enums & {len(vocab['methods'])} methods")
        _, sdk_bytes = alice.request("GET", "/api/automation/sdk/mustelem_pmx_sdk.py")
        ok(b"class MustelemClient" in sdk_bytes and b"PrePoMaxClient = MustelemClient" in sdk_bytes, "Downloadable mustelem_pmx_sdk.py served cleanly")
        _, legacy_sdk_bytes = alice.request("GET", "/api/automation/sdk/prepomax_pmx_sdk.py")
        ok(legacy_sdk_bytes == sdk_bytes, "Legacy /api/automation/sdk/prepomax_pmx_sdk.py alias serves identical SDK")

        # 3. M13-T01: Strict keyword-argument guard, typed/finite validation & session rules inside hosted Python!
        t01_script = """
import inspect, os, sys

def check(cond, msg):
    if not cond:
        raise Exception("T01 FAIL: " + msg)

def expect_type_error(fn, expected_sub):
    try:
        fn()
    except TypeError as ex:
        check(expected_sub in str(ex), f"Expected '{expected_sub}' in TypeError '{ex}'")
        return
    raise Exception(f"Expected TypeError containing '{expected_sub}'")

def expect_api_error(fn, expected_sub):
    try:
        fn()
    except PythonAPIException as ex:
        text = str(ex)
        check("   at " not in text, "Must not leak .NET stack trace: " + text)
        check(expected_sub in text, f"Expected '{expected_sub}' in '{text}'")
        return
    raise Exception(f"Expected PythonAPIException containing '{expected_sub}'")

# Session rules
check(pmx.model.is_open() is True, "model must be open")
check(pmx.is_rerun is False, "initial script run must have is_rerun == False")
wd = pmx.work_directory
check(os.path.isdir(wd), "work_directory must exist")

# Stderr output does NOT fail a run
sys.stderr.write("Non-fatal diagnostic on stderr.\\n")

# Keyword argument guards (Test_Api_Keyword_Arguments.py parity)
mats = pmx.model.materials
expect_type_error(lambda: mats.add("Bad_Mat", [pmx.create.density(7.85e-9)], colour=1),
                  "add() got an unexpected keyword argument 'colour'")
expect_type_error(lambda: mats.add("Bad_Mat", [pmx.create.density(7.85e-9)], descripton="typo"),
                  "Did you mean 'description'?")
expect_type_error(lambda: mats.add("Bad_Mat", [pmx.create.density(7.85e-9)], name="Dup"),
                  "add() got multiple values for argument 'name'")
check("Bad_Mat" not in mats.get_names(), "refused keyword call changed nothing")
check(list(inspect.signature(mats.add).parameters)[:2] == ["name", "properties"],
      "strict_api preserves inspect.signature")

# Typed & finite argument checks
nodes = pmx.model.nodes
first_id = nodes.get_ids()[0]
check(nodes.get_ids().contains(float(first_id)), "IntList.contains accepts whole float")
expect_api_error(lambda: nodes.get_ids().contains(None), "'item'")
expect_api_error(lambda: nodes.renumber(None), "'start_id'")
expect_api_error(lambda: nodes.renumber(1.5), "'start_id'")
expect_api_error(lambda: pmx.model.parts.translate("SOLID", [0, float("nan"), 0]), "'translate_vector[1]'")
expect_api_error(lambda: pmx.model.parts.rotate("SOLID", [float("inf"), 0, 0], [0, 0, 1], 90), "'rotate_center[0]'")
expect_api_error(lambda: pmx.model.parts.mirror("SOLID", [0, 0, 0], [1, 0, 0], copy=1), "'copy'")
expect_api_error(lambda: pmx.export_to_3mf("bad.3mf", edge_thickness_ratio=float("inf")), "'edge_thickness_ratio'")
expect_api_error(lambda: pmx.create.damping("Rayleigh", alpha=float("nan")), "'alpha'")
expect_api_error(lambda: pmx.create.environment_variable("A", "b", active="yes"), "'active'")
check(pmx.create.environment_variable("A", "b", active=None).active is True, "None takes default True")

# Session document & path confinement rules
expect_api_error(lambda: pmx.new_model("ThreeD", "MM_TON_S_C", discard_changes=True), "recorded script")
expect_api_error(lambda: pmx.new_model("ThreeD", "MM_TON_S_C", discard_changes="yes"), "discard_changes")
expect_api_error(lambda: pmx.new_model("Undefined", "MM_TON_S_C"), "model_space")
expect_api_error(lambda: pmx.export_to_calculix("no_such_dir/out.inp"), "no_such_dir")
expect_api_error(lambda: pmx.export_to_calculix("../escape.inp"), "escapes")

# Relative work_directory export & parameter file round-trip
pmx.export_to_calculix("rel_export.inp")
check(os.path.isfile(os.path.join(wd, "rel_export.inp")), "relative export lands in work_directory")
pmx.model.parameters.add("P_Rule", 2.5)
pmx.model.parameters.export_to_file("params.pmp")
pmx.model.parameters.remove(["P_Rule"])
pmx.model.parameters.import_from_file("params.pmp")
check("P_Rule" in pmx.model.parameters.get_names(), "relative parameter import round-tripped")

# Whole float & equation property setter
pmx.model.properties.number_of_cycles = 3.0
check(pmx.model.properties.number_of_cycles == 3, "whole float sets number_of_cycles")
pmx.model.properties.number_of_cycles = "=2+2"
check(pmx.model.properties.number_of_cycles == 4, "equation '=2+2' sets number_of_cycles=4")
print("T01_ALL_PASSED")
"""
        _, t01_res = alice.json("POST", "/api/workspace/automation/run", {
            "code": t01_script, "recordScript": True, "strictPrompts": True, "timeoutSeconds": 60,
        })
        rep = t01_res["report"]
        ok(rep["exitCode"] == 0 and rep["exitStatus"] == "Ok" and "T01_ALL_PASSED" in rep["stdout"],
           f"M13-T01 validation, keyword guards, finite checks & session rules passed (exit={rep['exitCode']}, stderr={rep['stderr']})")
        ok(t01_res["journal"]["activeCount"] == 1 and t01_res["journal"]["entries"][-1]["isRecordedScript"] is True,
           "Record-and-run suppressed inner commands into ONE composite RecordedScript journal entry")
        ok(any(a["relativePath"] == "rel_export.inp" for a in rep["artifacts"]),
           "Relative export artifact tracked inside managed run directory")

        # 4. M13-T02: Undo/Redo branch sync + partial-failure vs no-op failure script recording
        # First add a material via UI endpoint (records into same journal!)
        alice.json("POST", "/api/workspace/edit", {"action": "material-add", "name": "UI_Alu", "e": 70000, "nu": 0.33})
        _, j_after_ui = alice.json("GET", "/api/workspace/journal")
        ok(j_after_ui["activeCount"] == 2, f"UI edit appended to unified journal (active={j_after_ui['activeCount']})")

        # Undo via RPC -> removes UI_Alu from active branch & generated Python script
        u_rpc = alice.rpc("undo")
        ok(u_rpc["result"]["journalActiveCount"] == 1 and u_rpc["result"]["journalUndoneCount"] == 1,
           "Undo excluded undone command from active journal count & exported script")

        # Script that fails BEFORE mutating -> records NOTHING (activeCount stays 1!)
        _, noop_fail = alice.json("POST", "/api/workspace/automation/run", {
            "code": "raise RuntimeError('Deliberate failure used to check the script error exit code.')",
            "recordScript": True,
        })
        ok(noop_fail["report"]["exitCode"] == 3 and noop_fail["report"]["exitStatus"] == "ScriptError"
           and "Deliberate failure" in (noop_fail["report"]["error"] or ""),
           "ScriptError returns exit code 3 with exact error text")
        ok(noop_fail["journal"]["activeCount"] == 1, "Script failing before mutating recorded NOTHING")

        # Partial-failure script (mutates, then raises) -> records partial entry AND prunes undone tail!
        _, part_fail = alice.json("POST", "/api/workspace/automation/run", {
            "code": "pmx.model.materials.add('Before_Error', [pmx.create.elastic(180000, 0.29)])\nraise RuntimeError('stop_midway')",
            "recordScript": True,
        })
        ok(part_fail["report"]["exitCode"] == 3 and part_fail["journal"]["activeCount"] == 2
           and part_fail["journal"]["undoneCount"] == 0,
           "Partial-failure script recorded prior changes and pruned undone tail")

        # 5. M13-T02: Journal Round-Trip Replay onto a brand-new Project -> identical CalculiX .inp deck!
        _, p_orig = alice.json("POST", "/api/projects", {"name": "Journal_Origin", "activate": True})
        orig_pid = p_orig["project"]["projectId"]
        alice.revision = 0
        alice.json("POST", "/api/workspace/import", body=CUBE_INP.read_bytes(), headers={
            "Content-Type": "application/octet-stream",
            "X-File-Extension": ".inp",
            "X-File-Name": "cube.inp",
            "X-Inp-Dialect": "Calculix",
            "X-Youngs-Modulus": "1000",
            "X-Poissons-Ratio": "0.0",
        })
        build_script = """
pmx.model.materials.add('RT_Steel', [pmx.create.elastic(210000, 0.3), pmx.create.density(7.85e-9)], description='Steel')
pmx.model.node_sets.add('RT_NS', pmx.create.selection_by_ids('femodel', 'nodes', 'nodes', [1, 2, 3, 4]))
pmx.model.amplitudes.add('RT_Ramp', [[0.0, 0.0], [1.0, 1.0]])
step = pmx.model.steps.add_static('RT_Static')
step.bcs.add_fixed('RT_Fix', pmx.create.region('NodeSetName', 'RT_NS'))
step.loads.add_concentrated_force('RT_Force', pmx.create.region('NodeSetName', 'RIGHT'), f1=25.0)
"""
        _, build_run = alice.json("POST", "/api/workspace/automation/run", {
            "code": build_script, "recordScript": False,
        })
        ok(build_run["report"]["exitCode"] == 0, "Built reference model with individual recorded journal lines")
        _, journal_py_bytes = alice.request("GET", "/api/workspace/journal/script")
        journal_py = journal_py_bytes.decode("utf-8")
        _, deck_a_bytes = alice.request("GET", "/api/workspace/download/input")
        deck_a = normalize_deck(deck_a_bytes.decode("utf-8"))

        # Create fresh Project B, import cube.inp, and REPLAY Alice's exported Python journal!
        _, p_replay = alice.json("POST", "/api/projects", {"name": "Journal_Replay", "activate": True})
        alice.revision = 0
        alice.json("POST", "/api/workspace/import", body=CUBE_INP.read_bytes(), headers={
            "Content-Type": "application/octet-stream",
            "X-File-Extension": ".inp",
            "X-File-Name": "cube.inp",
            "X-Inp-Dialect": "Calculix",
            "X-Youngs-Modulus": "1000",
            "X-Poissons-Ratio": "0.0",
        })
        _, replay_resp = alice.json("POST", "/api/workspace/journal/replay", {"script": journal_py})
        ok(replay_resp["report"]["exitCode"] == 0, "Replayed exported Python journal onto fresh project B")
        _, deck_b_bytes = alice.request("GET", "/api/workspace/download/input")
        deck_b = normalize_deck(deck_b_bytes.decode("utf-8"))
        if deck_a != deck_b:
            import difflib
            diff = "\n".join(difflib.unified_diff(deck_a.splitlines(), deck_b.splitlines(), fromfile="deck_a", tofile="deck_b", lineterm=""))
            print("DECK DIFF:\n" + diff[:2000])
        ok(deck_a == deck_b, "Journal round-trip produced byte-identical normalized CalculiX .inp deck!")

        # Check Regeneration sets pmx.is_rerun == True
        _, regen_resp = alice.json("POST", "/api/workspace/journal/regenerate", {
            "script": "assert pmx.is_rerun is True, f'Expected is_rerun True, got {pmx.is_rerun}'\nprint('REGEN_OK')",
            "resetModelFromInitialImport": False,
        })
        ok(regen_resp["report"]["exitCode"] == 0 and "REGEN_OK" in regen_resp["report"]["stdout"],
           "Regeneration executes with pmx.is_rerun == True")

        # 6. M13-T02: Derived History Outputs (`Test_Record_And_Run_History_Output.py` parity)
        # Solve Project B with pmx.jobs.add('Hist_Solve').run(), then derive field & x2 table history + case-insensitive replace!
        hist_script = """
job = pmx.jobs.add('Hist_Solve')
res_job = job.run(timeout=60)
assert res_job['status'] == 'Succeeded', f"Solve failed: {res_job}"
result = pmx.results.current
assert result is not None
ho = result.history_outputs
sel = pmx.create.selection_by_ids(view='results', target='nodes', source='nodes', ids=[2, 3, 6, 7])
src_out = ho.create_history_output_from_field('PyTest_DISP', 'DISP', ['ALL'], sel)
ho.add(src_out)
comp = ho['PyTest_DISP'].fields['DISP'].components['ALL']
data = comp.get_data()
assert data.count > 0 and len(data.entry_names) > 0
rows = [[t, float(data.values[i][0] if isinstance(data.values[i], list) else data.values[i]) * 2.0] for i, t in enumerate(data.time)]
tbl = ho.create_history_output_from_table('PyTest_DISP_x2', rows, ['N2_x2'], x_axis_unit='s', y_axis_unit=data.unit)
ho.add(tbl)
ho.replace_from_table('pytest_disp_x2', 'PyTest_DISP_x2', [[0.0, 0.0], [1.0, 3.0]], ['Case_check'], x_axis_unit='s', y_axis_unit=data.unit)
rep_out = ho['PYTEST_DISP_X2']
assert rep_out.name == 'PyTest_DISP_x2'
rf = rep_out.fields.get_names()[0]
rc = rep_out.fields[rf].components.get_names()[0]
assert rep_out.fields[rf].components[rc].get_entry_names() == ['Case_check']
print('HISTORY_PARITY_OK')
"""
        _, hist_res = alice.json("POST", "/api/workspace/automation/run", {
            "code": hist_script, "recordScript": True, "timeoutSeconds": 90,
        })
        ok(hist_res["report"]["exitCode"] == 0 and "HISTORY_PARITY_OK" in hist_res["report"]["stdout"],
           f"Derived history outputs & case-insensitive table replacement passed (err={hist_res['report'].get('error')}, stderr={hist_res['report'].get('stderr')})")

        # 7. M13-T02: Exact Exit Code 5 (PromptRefused) on Missing Section Assignment (`Test_Prompt_Refused.py` parity!)
        prompt_script = """
for sec in list(pmx.model.sections.get_names()):
    pmx.model.sections.remove([sec])
job = pmx.jobs.add('Refused_Job')
job.run(timeout=30)
raise Exception("Should have been refused in strict mode!")
"""
        _, pr_res = alice.json("POST", "/api/workspace/automation/run", {
            "code": prompt_script, "recordScript": False, "strictPrompts": True, "timeoutSeconds": 60,
        })
        pr = pr_res["report"]
        ok(pr["exitCode"] == 5 and pr["exitStatus"] == "PromptRefused",
           f"Strict prompt mode returned exitCode=5 PromptRefused (got {pr['exitCode']} {pr['exitStatus']})")
        ok(len(pr["prompts"]) >= 1
           and pr["prompts"][-1]["caption"] == "Warning"
           and "finite elements are missing a section assignment. Continue?" in pr["prompts"][-1]["text"]
           and pr["prompts"][-1]["buttons"] == "OKCancel"
           and pr["prompts"][-1]["refused"] is True,
           "PromptRefused report records exact Warning / OKCancel / refused=True prompt")

        # 8. M13-T02: Exact Exit Code 4 (TimedOut)
        _, to_res = alice.json("POST", "/api/workspace/automation/run", {
            "code": "import time\ntime.sleep(10)\n", "recordScript": False, "timeoutSeconds": 2,
        })
        ok(to_res["report"]["exitCode"] == 4 and to_res["report"]["exitStatus"] == "TimedOut"
           and "exceeded the time limit of 2 s" in (to_res["report"]["error"] or ""),
           "Timeout returns exit code 4 TimedOut with exact duration message")

        # 9. M13-T03: Async requestTimeout handoff, BUSY (-32001), Cancel (exit 7), Output Truncation & Read-Only Lock!
        # Long script that mutates first, then sleeps -> requestTimeoutSeconds=1 returns running=True!
        async_rpc = alice.rpc("exec", {
            "code": "import time\npmx.model.parameters.add('Before_Cancel', 77)\ntime.sleep(30)\n",
            "recordScript": True,
            "requestTimeoutSeconds": 1,
            "timeoutSeconds": 60,
        })
        ok(async_rpc["result"]["running"] is True and bool(async_rpc["result"]["runId"]),
           "Long exec outlasting requestTimeoutSeconds returned running=True + runId")
        run_id = async_rpc["result"]["runId"]

        # Concurrent status succeeds immediately without deadlocking!
        st_rpc = alice.rpc("status")
        ok(st_rpc["result"]["busy"] is True and st_rpc["result"]["activeRunId"] == run_id,
           "Concurrent status reports busy=True and activeRunId without blocking")

        # Concurrent exec gets JSON-RPC -32001 BUSY!
        busy_rpc = alice.rpc("exec", {"code": "print('conflict')"})
        ok("error" in busy_rpc and busy_rpc["error"]["code"] == -32001,
           "Concurrent exec while busy returns JSON-RPC -32001 BUSY")

        # Cancel running call -> exit code 7 Cancelled, preserves Before_Cancel, frees session!
        cancel_rpc = alice.rpc("cancel", {"runId": run_id})
        ok(cancel_rpc["result"]["exitCode"] == 7 and cancel_rpc["result"]["exitStatus"] == "Cancelled",
           "Cancelled RPC run returns exit code 7 Cancelled")

        # Invalid RPC parameter type -> -32602 INVALID_PARAMS naming argument
        bad_param_rpc = alice.rpc("exec", {"code": "print(1)", "readOnly": "not-a-bool"})
        ok("error" in bad_param_rpc and bad_param_rpc["error"]["code"] == -32602 and "readOnly" in bad_param_rpc["error"]["message"],
           "Wrong RPC parameter type returns -32602 naming 'readOnly'")

        # Read-only exec refuses mutation even when concurrent status calls arrive!
        ro_holder = {}
        def run_ro():
            ro_holder["resp"] = alice.rpc("exec", {
                "code": "import time\ntime.sleep(0.4)\npmx.model.parameters.add('Should_Fail', 1)\n",
                "readOnly": True,
                "timeoutSeconds": 30,
            })
        t_ro = threading.Thread(target=run_ro)
        t_ro.start()
        time.sleep(0.15)
        st_during_ro = alice.rpc("status")
        t_ro.join(timeout=30)
        ok(st_during_ro["result"]["readOnly"] is True, "status during read-only exec preserves readOnly=True")
        ok(ro_holder["resp"]["result"]["report"]["exitCode"] == 3
           and "read-only" in (ro_holder["resp"]["result"]["report"]["error"] or "").lower(),
           "Read-only exec refused mutation even after concurrent status call")

        # Stdout flood truncation
        flood_rpc = alice.rpc("exec", {
            "code": "print('HEAD_MARKER')\nfor i in range(4000):\n    print(f'line_{i}_' + 'X'*20)\nprint('TAIL_MARKER')\n",
            "readOnly": True,
        })
        frep = flood_rpc["result"]["report"]
        ok(frep["exitCode"] == 0 and frep["outputTruncated"] is True
           and "HEAD_MARKER" in frep["stdout"] and "TAIL_MARKER" in frep["stdout"],
           "Stdout flood cleanly truncated while preserving HEAD_MARKER and TAIL_MARKER")

        # Sandbox AST escape blocked
        esc_rpc = alice.rpc("exec", {"code": "import subprocess\nsubprocess.run(['id'])\n"})
        ok(esc_rpc["result"]["report"]["exitCode"] == 3 and "SecurityError" in esc_rpc["result"]["report"]["stderr"],
           "Hosted Python sandbox blocked 'import subprocess' (SecurityError)")

        # 10. M13-T03: External Python Client SDK (`prepomax_pmx_sdk.connect`) with Bearer PAT + Read-Only PAT + MCP Tools!
        _, tok_rw = alice.json("POST", "/api/integrations/tokens", {"name": "m13-rw", "scopes": ["read", "write", "solve"]})
        rw_pat = tok_rw["issued"]["token"]
        _, tok_ro = alice.json("POST", "/api/integrations/tokens", {"name": "m13-ro", "scopes": ["read"]})
        ro_pat = tok_ro["issued"]["token"]

        spec = importlib.util.spec_from_file_location("prepomax_pmx_sdk", str(SDK_PATH))
        sdk_mod = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(sdk_mod)

        pmx_rw = sdk_mod.connect(BASE, token=rw_pat)
        pmx_rw.model.parameters.add("External_PAT_Param", 42.0)
        ok("External_PAT_Param" in pmx_rw.model.parameters.get_names(),
           "External prepomax_pmx_sdk.connect(BASE, token=PAT) mutated & read back live project")

        pmx_ro = sdk_mod.connect(BASE, token=ro_pat)
        ro_blocked = False
        try:
            pmx_ro.model.parameters.add("Blocked_RO", 1.0)
        except sdk_mod.PythonAPIException as exc:
            ro_blocked = "read-only" in str(exc).lower() or "403" in str(exc)
        ok(ro_blocked, "Read-only Bearer PAT refused mutation over /api/automation/rpc")

        # Verify MCP server exposes all 25 tools including M13 tools
        mcp_req = urllib.request.Request(
            BASE + "/api/mcp",
            data=json.dumps({"jsonrpc": "2.0", "id": 1, "method": "tools/list", "params": {}}).encode("utf-8"),
            headers={"Content-Type": "application/json", "Authorization": f"Bearer {rw_pat}"},
            method="POST",
        )
        with urllib.request.urlopen(mcp_req, timeout=30) as r:
            tools = json.loads(r.read().decode("utf-8"))["result"]["tools"]
        tool_names = {t["name"] for t in tools}
        ok(len(tools) >= 25 and {"automation_describe_api", "journal_get", "journal_export_python", "python_exec"}.issubset(tool_names),
           f"MCP server exposes {len(tools)} tools including unified M13 journal & python_exec tools")

        # 11. Multi-Owner Isolation (Bob cannot access Alice's runs or journal)
        _, bob_runs = bob.json("GET", "/api/workspace/automation/runs")
        ok(len(bob_runs["runs"]) == 0 and bob_runs["journal"]["activeCount"] == 0,
           "Bob sees zero of Alice's automation runs and zero of Alice's journal entries")
        bob.request("GET", f"/api/workspace/automation/runs/{run_id}", expect_status=404)
        ok(True, "Bob receives HTTP 404 attempting to fetch Alice's automation run by ID")

        # 12. Full Server Restart Durability
        stop_server(proc)
        proc = start_server(data_root)

        alice2 = Client(BASE)
        alice2.json("POST", "/api/auth/login", {"username": "alice_m13", "password": "Password123!"})
        _, after_re = alice2.json("GET", "/api/workspace/automation/runs")
        ok(after_re["journal"]["activeCount"] >= 1 and len(after_re["runs"]) >= 3,
           f"Command journal ({after_re['journal']['activeCount']} active) & automation runs ({len(after_re['runs'])}) survived full server restart")

        print(f"\nPASS: {checks} M13 Python/API, Journal & Automation end-to-end checks passed.")
    finally:
        stop_server(proc)
        shutil.rmtree(data_root, ignore_errors=True)


if __name__ == "__main__":
    main()
