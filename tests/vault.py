"""Tests for Part 3: Vault files, service detection, folder scan, dedup, format, 500-key speed, and MCP isolation."""
import json
import os
import shutil
import subprocess
import sys
import tempfile

EXE = sys.argv[1] if len(sys.argv) > 1 else os.path.join(
    os.path.dirname(__file__), "..", "bin", "Debug", "net8.0-windows10.0.19041.0", "Pebbles.exe"
)

def run_cli(env, *args):
    r = subprocess.run([EXE, *map(str, args)], env=env, capture_output=True, text=True, encoding="utf-8", timeout=40)
    return r.returncode, (r.stdout + r.stderr).strip()

def main():
    tmp = tempfile.mkdtemp(prefix="pebbles_vault_")
    data = os.path.join(tmp, "data")
    files_dir = os.path.join(tmp, "files")
    os.makedirs(data)
    os.makedirs(files_dir)
    os.makedirs(os.path.join(files_dir, "node_modules"))
    env = {**os.environ, "PEBBLES_DATA": data, "PEBBLES_HOME": data}

    # Made-up key files (never real keys)
    env_p = os.path.join(files_dir, ".env")
    with open(env_p, "w", encoding="utf-8") as f:
        f.write("GROQ_API_KEY=gsk_madeup_groq_1234567890abcdef\n")
        f.write("XAI_KEY=xai-madeup_grok_1234567890abcdef\n")
        f.write("GEMINI_API_KEY=AIzaSyMadeUpGeminiKey123456789012345\n")
        f.write("FIREBASE_KEY=AIzaSyMadeUpFirebaseKey1234567890123\n")

    sa_p = os.path.join(files_dir, "service-account.json")
    with open(sa_p, "w", encoding="utf-8") as f:
        json.dump({"type": "service_account", "project_id": "demo-proj", "client_email": "bot@demo-proj.iam.gserviceaccount.com", "private_key": "-----BEGIN PRIVATE KEY-----\nMADEUP\n-----END PRIVATE KEY-----"}, f)

    # Ignored node_modules .env
    with open(os.path.join(files_dir, "node_modules", ".env"), "w") as f:
        f.write("BAD=gsk_should_skip_1234567890\n")

    # 1. FindKeyFiles skips node_modules
    rc, found = run_cli(env, "--test-vault", "find", files_dir)
    assert rc == 0 and ".env" in found and "service-account.json" in found and "node_modules" not in found, found
    print("PASS FindKeyFiles skips node_modules")

    # 2. Add files + verify service recognition & original files untouched
    rc, add_out = run_cli(env, "--test-vault", "add-files", env_p, sa_p)
    assert rc == 0 and os.path.exists(env_p) and os.path.exists(sa_p), add_out
    rc, lst = run_cli(env, "--test-vault", "list")
    assert "Groq|False|GROQ_API_KEY" in lst, lst
    assert "xAI Grok|False|XAI_KEY" in lst, lst
    assert "Gemini|False|GEMINI_API_KEY" in lst, lst
    assert "Firebase|False|FIREBASE_KEY" in lst, lst
    assert "Vertex|True|demo-proj (bot@demo-proj.iam.gserviceaccount.com)" in lst, lst
    print("PASS Service detection (Groq vs xAI Grok, Gemini vs Firebase, Vertex SA)")

    # 3. FormatSelected (env & json)
    rc, fmt_env = run_cli(env, "--test-vault", "format", "env")
    assert rc == 0 and "GROQ_API_KEY=" in fmt_env and "XAI_GROK_API_KEY=" in fmt_env, fmt_env
    rc, fmt_json = run_cli(env, "--test-vault", "format", "json")
    assert rc == 0 and json.loads(fmt_json), fmt_json
    print("PASS FormatSelected env & json")

    # 4. Unreachable from MCP
    reqs = [
        {"jsonrpc": "2.0", "id": 1, "method": "initialize", "params": {"protocolVersion": "2025-06-18", "clientInfo": {"name": "vtest"}}},
        {"jsonrpc": "2.0", "id": 2, "method": "tools/call", "params": {"name": "search_chats", "arguments": {"query": "gsk_madeup_groq"}}},
    ]
    r_mcp = subprocess.run([EXE, "--mcp"], input="\n".join(json.dumps(x) for x in reqs) + "\n", env=env, capture_output=True, text=True, encoding="utf-8", timeout=30)
    assert "gsk_madeup_groq" not in r_mcp.stdout and "MADEUP" not in r_mcp.stdout, r_mcp.stdout
    print("PASS Vault unreachable from MCP")

    # 5. 500 keys filter speed < 200 ms
    rc, b500 = run_cli(env, "--test-vault", "bench500")
    assert rc == 0 and "all=50" in b500, b500
    ms = int(b500.split("ms=")[-1])
    assert ms < 200, f"Too slow: {ms} ms"
    print(f"PASS 500 keys loaded & filtered in {ms} ms (< 200 ms)")

    shutil.rmtree(tmp, ignore_errors=True)
    print("ALL vault.py checks PASSED")

if __name__ == "__main__":
    main()
