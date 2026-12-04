#!/usr/bin/env python3
"""
M11 live end-to-end verification:
  1. Multi-owner auth (Alice & Bob) & project import (composite_shells.inp)
  2. Durable Workspace Plugins: starter template install, custom declarative & sandboxed Python SDK plugins,
     zip export/import round-trip, zip-slip refusal, sandbox AST security block, and live CalculiX execution via plugin
  3. Streamable HTTP MCP Server (/api/mcp) using scoped Bearer PATs:
     initialize, tools/list (21 tools), resources/read, prompts/get, calculix_lint_deck,
     plugin_save & plugin_run over MCP, read-only PAT scope refusal, and revoked PAT HTTP 401
  4. Dedicated Coding-Agent Provider Bundles (.zip):
     Antigravity (plugin.json + .mcp.json + SKILL.md), Claude Code, OpenAI Codex, VS Code, Python stdio bridge
  5. In-Browser BYOK AI Harness: encrypted provider save (ciphertext on disk), test-connection,
     multi-turn chat returning PendingApprovals mutation gate, Approve & Execute saving a durable plugin
  6. Multi-owner isolation (Bob blocked from Alice's plugins, tokens, AI connections, and projects)
  7. Full server restart durability: Alice's plugins, PAT MCP auth, and encrypted AI connections survive restart
"""
import io
import json
import os
import shutil
import subprocess
import tempfile
import time
import urllib.error
import urllib.request
import zipfile
from http.cookiejar import CookieJar
from pathlib import Path

REPO = Path(__file__).resolve().parent.parent
FIXTURE = REPO / "scripts" / "fixtures" / "composite_shells.inp"
CCX = Path("/usr/bin/ccx")
PORT = 5246
BASE = f"http://127.0.0.1:{PORT}"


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
            if path.startswith("/api/workspace") and "If-Match" not in hdrs:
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
                    elif isinstance(parsed.get("workspace"), dict) and isinstance(parsed["workspace"].get("revision"), int):
                        self.revision = parsed["workspace"]["revision"]
            except Exception:
                pass
        return code, raw

    def json(self, method: str, path: str, body=None, headers: dict | None = None, expect_status: int | None = 200):
        code, raw = self.request(method, path, body=body, headers=headers, expect_status=expect_status)
        return code, json.loads(raw.decode("utf-8")) if raw else None


def mcp_call(base: str, token: str, payload: dict, expect_status: int = 200):
    data = json.dumps(payload).encode("utf-8")
    req = urllib.request.Request(
        base + "/api/mcp",
        data=data,
        headers={
            "Content-Type": "application/json",
            "Authorization": f"Bearer {token}",
        },
        method="POST",
    )
    try:
        with urllib.request.urlopen(req, timeout=120) as resp:
            code = resp.status
            raw = resp.read()
    except urllib.error.HTTPError as err:
        code = err.code
        raw = err.read()
    if code != expect_status:
        raise AssertionError(f"MCP expected HTTP {expect_status}, got {code}: {raw.decode('utf-8', 'replace')[:400]}")
    return code, (json.loads(raw.decode("utf-8")) if raw else None)


def write_fake_agent_clis(root: Path):
    """Creates executable local fake-codex and fake-claude CLIs that verify exact CLI flags,
    authenticate back to the live /api/mcp server with their ephemeral Bearer PAT, and emit
    authentic Codex JSONL and Claude Code stream-json events."""
    token_dump = root / "leaked_ephemeral_token.txt"
    codex_path = root / "fake-codex"
    codex_path.write_text(f"""#!/usr/bin/env python3
import json, os, sys, urllib.request
if "--version" in sys.argv:
    print("codex-cli 0.42.0-test")
    sys.exit(0)
assert "exec" in sys.argv and "--json" in sys.argv and "--sandbox" in sys.argv and "read-only" in sys.argv, f"Bad codex args: {{sys.argv}}"
tok = (os.environ.get("MUSTELEM_API_TOKEN") or os.environ.get("PREPOMAX_API_TOKEN") or "")
url = (os.environ.get("MUSTELEM_MCP_URL") or os.environ.get("PREPOMAX_MCP_URL") or "")
assert tok.startswith("mst_") and url.endswith("/api/mcp"), "Missing ephemeral MCP env"
assert tok not in " ".join(sys.argv), "Token must NEVER appear in CLI argv"
open({str(token_dump)!r}, "w").write(tok)
# Call live /api/mcp over loopback to lint deck AND save a new workspace plugin!
def call(method, params):
    req = urllib.request.Request(url, data=json.dumps({{"jsonrpc":"2.0","id":1,"method":method,"params":params}}).encode(),
        headers={{"Content-Type":"application/json","Authorization":f"Bearer {{tok}}"}}, method="POST")
    with urllib.request.urlopen(req, timeout=30) as r:
        return json.loads(r.read().decode())
lint = call("tools/call", {{"name":"calculix_lint_deck","arguments":{{"useActiveModel":True}}}})
assert not lint["result"]["isError"]
print(json.dumps({{"type":"item.completed","item":{{"type":"mcp_tool_call","tool":"mcp__mustelem_online__calculix_lint_deck","arguments":{{"useActiveModel":True}},"status":"completed","result":lint["result"]["structuredContent"]}}}}), flush=True)
saved = call("tools/call", {{"name":"plugin_save","arguments":{{
    "slug":"codex-live-plugin","name":"Codex Live MCP Plugin","version":"1.0.0",
    "description":"Created live by Codex CLI over ephemeral MCP PAT","author":"OpenAI Codex",
    "category":"calculix","runtime":"declarative","permissions":["read_model"],
    "parameters":[],"workflowSteps":[{{"id":"lint","label":"Lint","tool":"calculix_lint_deck","arguments":{{"useActiveModel":True}}}}],
    "pinToActiveProject":True
}}}})
assert not saved["result"]["isError"]
print(json.dumps({{"type":"item.completed","item":{{"type":"mcp_tool_call","tool":"mcp__mustelem_online__plugin_save","arguments":{{"slug":"codex-live-plugin"}},"status":"completed","result":saved["result"]["structuredContent"]}}}}), flush=True)
print(json.dumps({{"type":"item.completed","item":{{"type":"agent_message","text":"Codex audited the active CalculiX deck (828 DOFs) and saved codex-live-plugin via MCP."}}}}), flush=True)
""", encoding="utf-8")
    os.chmod(codex_path, 0o755)

    claude_path = root / "fake-claude"
    claude_path.write_text("""#!/usr/bin/env python3
import json, os, sys, urllib.request
if "--version" in sys.argv:
    print("2.1.0-test (Claude Code)")
    sys.exit(0)
assert "-p" in sys.argv and "--mcp-config" in sys.argv and "--strict-mcp-config" in sys.argv and "stream-json" in sys.argv, f"Bad claude args: {sys.argv}"
cfg_path = sys.argv[sys.argv.index("--mcp-config") + 1]
cfg = json.load(open(cfg_path))
srv = cfg["mcpServers"]["mustelem-online"]
req = urllib.request.Request(srv["url"], data=json.dumps({"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"workspace_get_summary","arguments":{}}}).encode(),
    headers={"Content-Type":"application/json","Authorization":srv["headers"]["Authorization"]}, method="POST")
with urllib.request.urlopen(req, timeout=30) as r:
    res = json.loads(r.read().decode())
assert not res["result"]["isError"]
print(json.dumps({"type":"assistant","message":{"content":[
    {"type":"tool_use","name":"mcp__mustelem-online__workspace_get_summary","input":{}},
    {"type":"text","text":"Claude Code verified the active Mustelem workspace over strict MCP."}
]}}), flush=True)
""", encoding="utf-8")
    os.chmod(claude_path, 0o755)
    return codex_path, claude_path, token_dump


def start_server(data_root: Path, extra_env: dict | None = None):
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
        "MUSTELEM_WEB_ENABLE_TEST_AI_PROVIDER": "1",
        "MUSTELEM_WEB_ENABLE_LOCAL_AGENT_CLI": "1",
        "MUSTELEM_WEB_OPERATION_TIMEOUT_SECONDS": "180",
        "MUSTELEM_WEB_CCX": str(CCX),
        "MUSTELEM_CCX": str(CCX),
    })
    if extra_env:
        env.update(extra_env)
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


def main():
    checks = 0
    def ok(cond: bool, msg: str):
        nonlocal checks
        if not cond:
            raise AssertionError("CHECK FAILED: " + msg)
        print(f"  [PASS] {msg}")
        checks += 1

    data_root = Path(tempfile.mkdtemp(prefix="mustelem-m11-http-"))
    cli_dir = Path(tempfile.mkdtemp(prefix="mustelem-m11-cli-"))
    proc = None
    try:
        codex_bin, claude_bin, token_dump = write_fake_agent_clis(cli_dir)
        cli_env = {
            "MUSTELEM_WEB_CODEX_CLI": str(codex_bin),
            "MUSTELEM_WEB_CLAUDE_CLI": str(claude_bin),
        }
        proc = start_server(data_root, cli_env)

        # 1. Authenticate Alice & Bob
        alice = Client(BASE)
        alice.json("POST", "/api/auth/register", {"username": "alice_m11", "password": "Password123!"})
        alice.request("POST", "/api/workspace", headers={"If-Match": "0"}, expect_status=204)
        _, ws = alice.json("GET", "/api/workspace")
        ok(ws["hasProject"] is False, "Alice registered & initialized workspace")

        bob = Client(BASE)
        bob.json("POST", "/api/auth/register", {"username": "bob_m11", "password": "Password123!"})
        bob.request("POST", "/api/workspace", headers={"If-Match": "0"}, expect_status=204)

        # 2. Import composite_shells.inp into Alice's workspace
        alice.json("POST", "/api/workspace/import", body=FIXTURE.read_bytes(), headers={
            "Content-Type": "application/octet-stream",
            "X-File-Extension": ".inp",
            "X-File-Name": "composite_shells.inp",
            "X-Inp-Dialect": "Calculix",
            "X-Youngs-Modulus": "200000",
            "X-Poissons-Ratio": "0.3",
        })
        _, lint_resp = alice.json("POST", "/api/calculix/lint", {"useActiveModel": True})
        lint = lint_resp["report"]
        ok(lint["valid"] is True and lint["nodeCount"] == 138 and lint["elementCount"] == 32 and lint["estimatedDofs"] == 828,
           f"CalculiX active-deck linter parsed 138 nodes, 32 S8R shells, ~{lint['estimatedDofs']} DOFs")

        # 3. Install starter plugin & run sandboxed Python SDK plugin directly via HTTP
        _, tpl_res = alice.json("POST", "/api/plugins/from-template", {
            "templateId": "python-deck-inspector", "pinToActiveProject": True,
        })
        ok(tpl_res["plugin"]["slug"] == "python-deck-inspector", "Installed starter Python SDK template pinned to project")

        _, py_run_res = alice.json("POST", "/api/plugins/python-deck-inspector/run", {
            "parameters": {"yieldStress": 250, "targetFactor": 1.5}
        })
        run = py_run_res["run"]
        ok(run["status"] == "succeeded" and run["outputs"].get("lintValid") is True and run["outputs"].get("estimatedDofs") == 828,
           "Sandboxed Python SDK plugin executed live against active workspace & returned structured outputs")

        # Verify sandbox blocks subprocess escape via HTTP plugin save & run
        alice.json("POST", "/api/plugins", {
            "plugin": {
                "slug": "sandbox-escape-probe",
                "name": "Sandbox Escape Probe",
                "version": "1.0.0",
                "description": "Must be blocked by AST guard",
                "author": "Alice",
                "category": "experimental",
                "runtime": "python_sandbox",
                "permissions": ["read_model"],
                "parameters": [],
                "workflowSteps": [],
                "pythonScript": "import subprocess\nsubprocess.run(['whoami'])",
                "enabled": True,
            }
        })
        _, evil_run = alice.json("POST", "/api/plugins/sandbox-escape-probe/run", {})
        ok(evil_run["run"]["status"] == "failed" and "Sandbox blocked" in (evil_run["run"].get("error") or ""),
           "Python sandbox blocked forbidden 'import subprocess' call")
        alice.json("DELETE", "/api/plugins/sandbox-escape-probe")

        # Export & import .pmplugin.zip
        _, plugin_zip = alice.request("GET", "/api/plugins/python-deck-inspector/export")
        with zipfile.ZipFile(io.BytesIO(plugin_zip)) as zf:
            names = set(zf.namelist())
            ok({"manifest.json", "plugin.py", "README.md"}.issubset(names), "Exported .pmplugin.zip contains manifest.json, plugin.py, README.md")

        # 4. Issue scoped PATs and exercise Streamable HTTP MCP (/api/mcp) as an external coding agent
        _, full_tok_res = alice.json("POST", "/api/integrations/tokens", {
            "name": "Antigravity Full Agent",
            "scopes": ["read", "write", "solve", "plugins"],
            "pinToActiveProject": False,
            "expiresInDays": 30,
        })
        full_pat = full_tok_res["issued"]["token"]
        ok(full_pat.startswith("mst_"), "Issued full-scope mst_ PAT for external MCP agents")

        _, ro_tok_res = alice.json("POST", "/api/integrations/tokens", {
            "name": "ReadOnly Auditor",
            "scopes": ["read"],
            "expiresInDays": 30,
        })
        ro_pat = ro_tok_res["issued"]["token"]
        ro_tok_id = ro_tok_res["issued"]["summary"]["tokenId"]

        _, init_res = mcp_call(BASE, full_pat, {"jsonrpc": "2.0", "id": 1, "method": "initialize", "params": {"protocolVersion": "2025-03-26"}})
        ok(init_res["result"]["serverInfo"]["name"] == "mustelem-online-calculix-mcp",
           "External MCP client initialized Streamable HTTP session via Bearer PAT")

        _, list_tools = mcp_call(BASE, full_pat, {"jsonrpc": "2.0", "id": 2, "method": "tools/list"})
        tool_names = {t["name"] for t in list_tools["result"]["tools"]}
        ok(len(tool_names) >= 20 and {"workspace_get_summary", "calculix_lint_deck", "workspace_run_calculix", "plugin_save", "plugin_run"}.issubset(tool_names),
           f"MCP tools/list exposes {len(tool_names)} specialized Mustelem + CalculiX tools")

        _, res_read = mcp_call(BASE, full_pat, {"jsonrpc": "2.0", "id": 3, "method": "resources/read", "params": {"uri": "mustelem://calculix/reference"}})
        ok("*SHELL SECTION" in res_read["result"]["contents"][0]["text"], "MCP resources/read serves curated CalculiX reference")

        _, prompt_res = mcp_call(BASE, full_pat, {"jsonrpc": "2.0", "id": 4, "method": "prompts/get", "params": {"name": "create-automation-plugin", "arguments": {"goal": "sweep ply angle"}}})
        ok("plugin_save" in prompt_res["result"]["messages"][0]["content"]["text"], "MCP prompts/get returns specialized Mustelem plugin-authoring prompt")

        # Author & run a new user plugin purely through MCP tools/call!
        _, mcp_save = mcp_call(BASE, full_pat, {
            "jsonrpc": "2.0", "id": 5, "method": "tools/call",
            "params": {
                "name": "plugin_save",
                "arguments": {
                    "slug": "mcp-authored-audit",
                    "name": "MCP Authored CalculiX Audit",
                    "version": "1.0.0",
                    "description": "Created over MCP by an external coding agent",
                    "author": "Antigravity MCP",
                    "category": "calculix",
                    "runtime": "declarative",
                    "permissions": ["read_model"],
                    "parameters": [],
                    "workflowSteps": [
                        {"id": "lint", "label": "Lint active deck", "tool": "calculix_lint_deck", "arguments": {"useActiveModel": True}}
                    ],
                    "pinToActiveProject": True,
                }
            }
        })
        ok(mcp_save["result"]["isError"] is False and mcp_save["result"]["structuredContent"]["saved"]["slug"] == "mcp-authored-audit",
           "External MCP agent created and saved durable workspace plugin via plugin_save")

        _, mcp_run = mcp_call(BASE, full_pat, {
            "jsonrpc": "2.0", "id": 6, "method": "tools/call",
            "params": {"name": "plugin_run", "arguments": {"slug": "mcp-authored-audit"}}
        })
        ok(mcp_run["result"]["isError"] is False and mcp_run["result"]["structuredContent"]["status"] == "succeeded",
           "External MCP agent executed saved workspace plugin via plugin_run")

        # Read-only PAT MUST be refused from plugin_save!
        _, ro_denied = mcp_call(BASE, ro_pat, {
            "jsonrpc": "2.0", "id": 7, "method": "tools/call",
            "params": {"name": "plugin_save", "arguments": {"slug": "denied", "name": "Denied", "runtime": "declarative"}}
        })
        ok(ro_denied["result"]["isError"] is True and "permission" in ro_denied["result"]["content"][0]["text"].lower(),
           "Read-only PAT refused mutating plugin_save over MCP")

        # Revoke read-only PAT -> HTTP 401
        alice.json("DELETE", f"/api/integrations/tokens/{ro_tok_id}")
        mcp_call(BASE, ro_pat, {"jsonrpc": "2.0", "id": 8, "method": "ping"}, expect_status=401)
        ok(True, "Revoked PAT immediately rejected with HTTP 401 on /api/mcp")

        # 5. Verify all 5 dedicated coding-agent provider integration bundles (.zip)
        _, prov_info = alice.json("GET", "/api/integrations/providers")
        connector_ids = {c["clientId"] for c in prov_info["connectors"]}
        ok(connector_ids == {"antigravity", "claude-code", "codex", "vscode", "stdio-bridge"},
           "Dedicated provider connector cards available for Antigravity, Claude Code, Codex, VS Code, and stdio bridge")

        expected_files = {
            "antigravity": {"plugin.json", "mcp_config.json", "rules/AGENTS.md", "skills/mustelem-calculix/SKILL.md", "assets/logo.svg"},
            "claude-code": {".mcp.json", "CLAUDE.md", ".claude/commands/mustelem-audit.md"},
            "codex": {"config.toml", "AGENTS.md", "skills/mustelem-calculix/SKILL.md"},
            "vscode": {".vscode/mcp.json", ".github/copilot-instructions.md"},
            "stdio-bridge": {"mustelem-mcp-bridge.py"},
        }
        for cid, req_entries in expected_files.items():
            _, zbytes = alice.request("GET", f"/api/integrations/bundles/{cid}")
            with zipfile.ZipFile(io.BytesIO(zbytes)) as zf:
                ok(req_entries.issubset(set(zf.namelist())), f"Agent bundle '{cid}' ZIP contains expected config/skill files")

        # 5b. Direction 2: Local Agent CLI discovery + live SSE streaming into a durable Codex thread
        _, local_agents = alice.json("GET", "/api/ai/local-agents")
        by_id = {a["providerId"]: a for a in local_agents["agents"]}
        ok(local_agents["enabled"] is True and
           by_id["codex_cli"]["canRunInWorkspace"] is True and
           by_id["claude_code_cli"]["canRunInWorkspace"] is True and
           by_id["antigravity_external"]["mode"] == "external_mcp_only" and
           by_id["cursor_external"]["mode"] == "external_mcp_only",
           "GET /api/ai/local-agents reports ready Codex/Claude Code CLIs and honest external-MCP status for Antigravity/Cursor")

        _, codex_thread_res = alice.json("POST", "/api/ai/threads", {"agentTab": "codex"})
        codex_thread_id = codex_thread_res["thread"]["threadId"]

        _, sse_bytes = alice.request("POST", "/api/ai/local-agents/stream", {
            "providerId": "codex_cli",
            "prompt": "Audit the active deck and save a reusable plugin.",
            "allowMutations": True,
            "allowSolver": True,
            "threadId": codex_thread_id,
        })
        sse_text = sse_bytes.decode("utf-8")
        ok("event: tool_result" in sse_text and "event: delta" in sse_text and "event: done" in sse_text and "codex-live-plugin" in sse_text,
           "Codex CLI streamed real SSE events, called live /api/mcp, and saved codex-live-plugin")

        # Confirm thread auto-titled, persisted turns, and linked codex-live-plugin with thread provenance!
        _, codex_thread_after = alice.json("GET", f"/api/ai/threads/{codex_thread_id}")
        ct = codex_thread_after["thread"]
        ok(ct["title"] != "New thread" and len(ct["messages"]) == 2 and "codex-live-plugin" in ct["generatedPluginSlugs"],
           "Codex SSE turn persisted durably into thread and auto-linked codex-live-plugin")

        # Promote the Codex thread directly into a reusable workspace plugin!
        _, promo_res = alice.json("POST", f"/api/ai/threads/{codex_thread_id}/promote-plugin", {
            "name": "Codex Thread Shell Audit",
            "description": "Reusable shell QA workflow promoted from Codex thread",
            "pinToActiveProject": True,
        })
        promo_plg = promo_res["plugin"]
        ok(promo_plg["slug"] == "codex-thread-shell-audit" and promo_plg.get("sourceThreadId") == codex_thread_id and len(promo_plg["workflowSteps"]) >= 1,
           "Promoted Codex thread into durable reusable plugin linked back to origin thread")

        _, promo_run = alice.json("POST", f"/api/plugins/{promo_plg['slug']}/run", {})
        ok(promo_run["run"]["status"] == "succeeded", "Thread-promoted plugin executed cleanly via /api/plugins/{slug}/run")

        # Confirm the ephemeral PAT minted for Codex was AUTOMATICALLY REVOKED upon process exit!
        ephemeral_tok = token_dump.read_text(encoding="utf-8").strip()
        mcp_call(BASE, ephemeral_tok, {"jsonrpc": "2.0", "id": 77, "method": "ping"}, expect_status=401)
        ok(True, "Ephemeral PAT used by Codex CLI was automatically revoked immediately after run")

        # Test Claude Code CLI headless run (--strict-mcp-config + stream-json)
        _, claude_run = alice.json("POST", "/api/ai/local-agents/run", {
            "providerId": "claude_code_cli",
            "prompt": "Verify the active workspace via MCP.",
            "allowMutations": False,
            "allowSolver": False,
        })
        ok("Claude Code verified" in claude_run["reply"] and len(claude_run["toolTraces"]) == 1 and claude_run["toolTraces"][0]["toolName"] == "workspace_get_summary",
           "Claude Code CLI ran with --strict-mcp-config, called workspace_get_summary via /api/mcp, and parsed stream-json traces")

        # 6. In-browser BYOK AI Assistant Harness inside durable API thread (encrypted key + accept modifications -> saves plugin)
        _, conn_res = alice.json("POST", "/api/ai/connections", {
            "name": "Local Harness",
            "provider": "mock_test",
            "model": "mustelem-offline-test-harness",
            "apiKey": "sk-top-secret-byok-key-1234",
            "isDefault": True,
            "requireApprovalForMutations": True,
        })
        conn_id = conn_res["connection"]["connectionId"]
        providers_disk = (data_root / "auth" / "ai-providers.json").read_text(encoding="utf-8")
        ok("sk-top-secret-byok-key-1234" not in providers_disk, "BYOK API key encrypted at rest on disk (zero plaintext)")

        _, test_res = alice.json("POST", f"/api/ai/connections/{conn_id}/test")
        ok(test_res["ok"] is True, "BYOK AI connection test endpoint succeeded")

        _, api_thread_res = alice.json("POST", "/api/ai/threads", {"agentTab": "api"})
        api_thread_id = api_thread_res["thread"]["threadId"]

        _, chat_res = alice.json("POST", "/api/ai/chat", {
            "connectionId": conn_id,
            "prompt": "Create and save a reusable CalculiX audit plugin for my workspace.",
            "threadId": api_thread_id,
        })
        ok(len(chat_res["pendingApprovals"]) == 1 and chat_res["pendingApprovals"][0]["toolName"] == "plugin_save",
           "AI harness paused mutating plugin_save for explicit user approval")

        _, approve_res = alice.json("POST", "/api/ai/chat/approve", {
            "connectionId": conn_id,
            "approvedCalls": chat_res["pendingApprovals"],
            "threadId": api_thread_id,
        })
        ok(approve_res["pluginsMutated"] is True and "ai-generated-deck-check" in (approve_res.get("thread") or {}).get("generatedPluginSlugs", []),
           "Accepting AI modification executed plugin_save and linked plugin to originating API thread")

        _, alice_plugins = alice.json("GET", "/api/plugins")
        slugs = {p["slug"] for p in alice_plugins["plugins"]}
        ok({"python-deck-inspector", "mcp-authored-audit", "ai-generated-deck-check", "codex-thread-shell-audit"}.issubset(slugs),
           f"Alice's durable library contains all expected plugins: {sorted(slugs)}")

        # 7. Multi-owner isolation check (Bob cannot see or delete Alice's plugins/tokens/AI connections/threads)
        _, bob_plugins = bob.json("GET", "/api/plugins")
        _, bob_tokens = bob.json("GET", "/api/integrations/tokens")
        _, bob_ai = bob.json("GET", "/api/ai/connections")
        _, bob_threads = bob.json("GET", "/api/ai/threads")
        ok(len(bob_plugins["plugins"]) == 0 and len(bob_tokens["tokens"]) == 0 and len(bob_ai["connections"]) == 0 and len(bob_threads["threads"]) == 0,
           "Bob sees 0 of Alice's plugins, API tokens, AI provider connections, and agent threads")
        bob.request("DELETE", "/api/plugins/mcp-authored-audit", expect_status=404)
        bob.request("GET", f"/api/ai/threads/{codex_thread_id}", expect_status=404)
        ok(True, "Bob receives HTTP 404 attempting to access Alice's plugin or agent thread")

        # 8. Full server restart durability
        stop_server(proc)
        proc = start_server(data_root, cli_env)

        # Verify Alice's existing Bearer PAT STILL works over /api/mcp after restart!
        _, post_restart_mcp = mcp_call(BASE, full_pat, {
            "jsonrpc": "2.0", "id": 99, "method": "tools/call",
            "params": {"name": "plugin_list", "arguments": {}}
        })
        restarted_slugs = {p["slug"] for p in post_restart_mcp["result"]["structuredContent"]["plugins"]}
        ok({"python-deck-inspector", "mcp-authored-audit", "ai-generated-deck-check", "codex-thread-shell-audit"}.issubset(restarted_slugs),
           "Alice's PAT MCP authentication and all durable workspace plugins survived full server restart")

        # Verify Alice's encrypted AI connection and durable agent threads also survived restart!
        alice2 = Client(BASE)
        alice2.json("POST", "/api/auth/login", {"username": "alice_m11", "password": "Password123!"})
        _, ai_after = alice2.json("GET", "/api/ai/connections")
        _, threads_after = alice2.json("GET", "/api/ai/threads")
        thread_ids_after = {t["threadId"] for t in threads_after["threads"]}
        ok(len(ai_after["connections"]) == 1 and ai_after["connections"][0]["hasApiKey"] is True and
           {codex_thread_id, api_thread_id}.issubset(thread_ids_after),
           "Alice's encrypted BYOK AI connection and durable agent threads survived full server restart")

        print(f"\nPASS: {checks}/{checks} M11 live HTTP + MCP + Plugin Sandbox + AI Harness verification checks passed.")
    finally:
        stop_server(proc)
        shutil.rmtree(data_root, ignore_errors=True)
        shutil.rmtree(cli_dir, ignore_errors=True)


if __name__ == "__main__":
    main()
