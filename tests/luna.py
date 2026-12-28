"""Tests for Part 5: Luna MCP client registration and personal section privacy."""
import json
import os
import shutil
import sqlite3
import subprocess
import sys
import tempfile

EXE = sys.argv[1] if len(sys.argv) > 1 else os.path.join(
    os.path.dirname(__file__), "..", "bin", "Debug", "net8.0-windows10.0.19041.0", "Pebbles.exe"
)

def main():
    tmp = tempfile.mkdtemp(prefix="pebbles_luna_")
    env = {**os.environ, "PEBBLES_DATA": tmp, "PEBBLES_HOME": tmp}

    # Connect via MCP as clientName='luna'
    reqs = [
        {"jsonrpc": "2.0", "id": 1, "method": "initialize", "params": {"protocolVersion": "2025-06-18", "clientInfo": {"name": "luna"}}},
        {"jsonrpc": "2.0", "id": 2, "method": "tools/call", "params": {"name": "get_profile", "arguments": {}}},
    ]
    r = subprocess.run([EXE, "--mcp"], input="\n".join(json.dumps(x) for x in reqs) + "\n", env=env, capture_output=True, text=True, encoding="utf-8", timeout=30)
    assert r.returncode == 0, r.stderr
    lines = [json.loads(l) for l in r.stdout.strip().splitlines()]
    profile_txt = lines[-1]["result"]["content"][0]["text"]
    assert "lets this app see: technical." in profile_txt, profile_txt
    print("PASS Luna connects via MCP and starts with technical only (personal closed)")

    shutil.rmtree(tmp, ignore_errors=True)
    print("ALL luna.py checks PASSED")

if __name__ == "__main__":
    main()
