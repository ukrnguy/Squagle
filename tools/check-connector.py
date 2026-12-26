#!/usr/bin/env python3
"""Installs a connector bundle the way Claude does (unpacks it), starts its program and asks it questions.

Usage: tools/check-connector.py <bundle.mcpb> <notebook.sqn>
Fails if a tool doesn't answer, if an unlisted notebook is read, or if the notebook file changes.
"""
import hashlib, json, os, re, sqlite3, subprocess, sys, tempfile, zipfile

bundle, notebook = sys.argv[1], os.path.abspath(sys.argv[2])
sys.stdout.reconfigure(encoding="utf-8")


def digest():
    with open(notebook, "rb") as f:
        return hashlib.sha256(f.read()).hexdigest()


with tempfile.TemporaryDirectory(ignore_cleanup_errors=True) as home:
    with zipfile.ZipFile(bundle) as z:
        z.extractall(home)
    manifest = json.load(open(os.path.join(home, "manifest.json"), encoding="utf-8"))
    command = manifest["server"]["mcp_config"]["command"].replace("${__dirname}", home)
    if os.name != "nt":
        os.chmod(command, 0o755)
    db = sqlite3.connect(notebook)
    notebook_id, title = db.execute("SELECT id, title FROM notebooks").fetchone()
    db.close()
    before = digest()
    listed = os.path.join(home, "connector.json")

    def share(notebooks, record=None):
        with open(listed, "w", encoding="utf-8") as f:
            json.dump({"Notebooks": notebooks, "StudyRecord": record}, f)

    share([])
    server = subprocess.Popen([command, "--list", listed], stdin=subprocess.PIPE, stdout=subprocess.PIPE, encoding="utf-8")
    count = 0

    def ask(method, params):
        global count
        count += 1
        server.stdin.write(json.dumps({"jsonrpc": "2.0", "id": count, "method": method, "params": params}) + "\n")
        server.stdin.flush()
        while True:
            line = server.stdout.readline()
            if not line:
                raise SystemExit(f"The connector closed during {method} (exit code {server.poll()})")
            reply = json.loads(line)
            if reply.get("id") == count:
                if "error" in reply:
                    raise SystemExit(f"{method}: {reply['error']}")
                return reply["result"]

    def tool(name, **arguments):
        result = ask("tools/call", {"name": name, "arguments": arguments})
        text = "\n".join(c["text"] for c in result["content"])
        if result.get("isError"):
            raise SystemExit(f"{name}: {text}")
        print(f"--- {name} {arguments}\n{text[:1500]}")
        return text

    def need(ok, what):
        if not ok:
            raise SystemExit("FAILED: " + what)

    hello = ask("initialize", {"protocolVersion": "2025-06-18", "capabilities": {}, "clientInfo": {"name": "check", "version": "1"}})
    print(hello["serverInfo"], hello["protocolVersion"])
    server.stdin.write('{"jsonrpc":"2.0","method":"notifications/initialized"}\n')
    tools = ask("tools/list", {})["tools"]
    need({t["name"] for t in tools} == {t["name"] for t in manifest["tools"]}, "the tools match the manifest")
    need(all(t["annotations"]["readOnlyHint"] for t in tools), "every tool is marked read-only")
    need({p["name"] for p in ask("prompts/list", {})["prompts"]} == {"hint", "quiz"}, "both prompts are there")
    need("not the answer" in json.dumps(ask("prompts/get", {"name": "hint", "arguments": {}})), "the hint prompt answers")
    need("flagged_steps" in json.dumps(ask("prompts/get", {"name": "quiz", "arguments": {"notebook": title}})), "the quiz prompt answers")
    need("No notebooks are shared" in tool("search_notes"), "an empty list shares nothing")
    share([{"Id": "0" * 32, "Title": title, "Path": notebook}])
    need("not shared" in tool("search_notes"), "another notebook at a listed path is refused")
    share([{"Id": notebook_id, "Title": title, "Path": notebook}])
    pages = tool("search_notes")
    need("NOTES-" in pages, "notes are marked as notes")
    tool("open_page", page=re.search(r"page id (\w{32})", pages).group(1))
    need("follows" in tool("check_line", line="x = 2", above=["2x + 1 = 5"]), "a right line follows")
    need("another look" in tool("check_line", line="x = 3", above=["2x + 1 = 5"]), "a wrong line is noticed")
    need("49.05 N" in tool("calculate", lines="F = 5 kg * 9.81 m/s^2").replace("49.1", "49.05"), "units work")
    need("study record is not shared" in tool("flagged_steps"), "flagged steps need the study record's own tick")
    share([{"Id": notebook_id, "Title": title, "Path": notebook}], os.path.join(home, "study.db"))
    need("No flagged steps" in tool("flagged_steps", state="open", days=7), "no record yet is a plain answer")
    server.stdin.close()
    server.wait(10)
    need(digest() == before, "the notebook file is unchanged")
    print("Connector check passed")
