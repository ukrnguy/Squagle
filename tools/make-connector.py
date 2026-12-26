#!/usr/bin/env python3
"""Makes "Squagle for Claude.mcpb": the connector program and its manifest in one file that Claude can install.

Usage: tools/make-connector.py win-x64|win-arm64|linux-x64 [version] [output file]
The app ships the file from src/Squagle/Claude/. Manifest format: github.com/modelcontextprotocol/mcpb, MANIFEST.md.
"""
import json, os, subprocess, sys, tempfile, zipfile

repo = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
rid = sys.argv[1]
version = sys.argv[2] if len(sys.argv) > 2 else "0.0.1"
out = sys.argv[3] if len(sys.argv) > 3 else os.path.join(repo, "src", "Squagle", "Claude", "Squagle for Claude.mcpb")
exe = "squagle-connector" + (".exe" if rid.startswith("win") else "")
platform = "win32" if rid.startswith("win") else "linux"

manifest = {
    "manifest_version": "0.3",
    "name": "squagle",
    "display_name": "Squagle",
    "version": version,
    "description": "Ask Claude about the Squagle notebooks you choose to share.",
    "long_description": "Claude can search and read the notebooks you tick in Squagle (Settings, Claude), check a line of "
    "working and calculate with units. It can't change your notes. Nothing is shared until you tick a notebook.",
    "author": {"name": "Squagle"},
    "icon": "icon.png",
    "server": {
        "type": "binary",
        "entry_point": "server/" + exe,
        "mcp_config": {"command": "${__dirname}/server/" + exe, "args": []},
    },
    "tools": [
        {"name": "search_notes", "description": "Finds pages in the notebooks you share"},
        {"name": "open_page", "description": "Reads one page"},
        {"name": "flagged_steps", "description": "Lists steps that were worth another look, if you share your study record"},
        {"name": "check_line", "description": "Says whether a line of working follows"},
        {"name": "calculate", "description": "Calculates with units"},
    ],
    "prompts_generated": True,
    "keywords": ["notes", "engineering", "study"],
    "compatibility": {"platforms": [platform]},
}

with tempfile.TemporaryDirectory() as work:
    subprocess.run(["dotnet", "publish", os.path.join(repo, "src", "Squagle.Connector", "Squagle.Connector.csproj"), "-c", "Release",
                    "-r", rid, "-p:Version=" + version, "-o", work, "-v", "q", "-nologo"], check=True)
    os.makedirs(os.path.dirname(os.path.abspath(out)), exist_ok=True)
    with zipfile.ZipFile(out, "w", zipfile.ZIP_DEFLATED) as z:
        z.writestr("manifest.json", json.dumps(manifest, indent=2))
        z.write(os.path.join(repo, "src", "Squagle", "Assets", "Squagle.png"), "icon.png")
        for name in sorted(n for n in os.listdir(work) if not n.endswith(".pdb")):
            z.write(os.path.join(work, name), "server/" + name)
            print(f"  {name}: {os.path.getsize(os.path.join(work, name)) / 1e6:.1f} MB")
print(f"{out}: {os.path.getsize(out) / 1e6:.1f} MB")
