"""Tests for Part 2: check_before_work, diverged branches, no-git, Protect block, and install-local.ps1 guards."""
import json
import os
import shutil
import subprocess
import sys
import tempfile

EXE = sys.argv[1] if len(sys.argv) > 1 else os.path.join(
    os.path.dirname(__file__), "..", "bin", "Debug", "net8.0-windows10.0.19041.0", "Pebbles.exe"
)

def run(cmd, cwd=None, env=None):
    return subprocess.run(cmd, cwd=cwd, env=env, capture_output=True, text=True, encoding="utf-8", timeout=30)

def mcp_check(env, folder):
    reqs = [
        {"jsonrpc": "2.0", "id": 1, "method": "initialize", "params": {"protocolVersion": "2025-06-18", "clientInfo": {"name": "guard_test"}}},
        {"jsonrpc": "2.0", "id": 2, "method": "tools/call", "params": {"name": "check_before_work", "arguments": {"folder": folder}}},
    ]
    r = subprocess.run([EXE, "--mcp"], input="\n".join(json.dumps(x) for x in reqs) + "\n", env=env, capture_output=True, text=True, encoding="utf-8", timeout=30)
    assert r.returncode == 0, r.stderr
    lines = [json.loads(l) for l in r.stdout.strip().splitlines()]
    return lines[-1]["result"]["content"][0]["text"]

def main():
    tmp = tempfile.mkdtemp(prefix="pebbles_guard_")
    data = os.path.join(tmp, "data")
    os.makedirs(data)
    env = {**os.environ, "PEBBLES_DATA": data, "PEBBLES_HOME": data}

    # 1. No-git folder -> OK
    nogit = os.path.join(tmp, "nogit")
    os.makedirs(nogit)
    with open(os.path.join(nogit, "package.json"), "w") as f:
        json.dump({"name": "demo", "version": "1.0.0"}, f)
    out = mcp_check(env, nogit)
    assert out.startswith("OK (no git"), out
    print("PASS no-git folder returns OK")

    # 2. Git repo with main (1.0.0) and newer worktree v2 (1.1.0)
    repo = os.path.join(tmp, "repo")
    os.makedirs(repo)
    run(["git", "init", "-b", "main"], cwd=repo)
    run(["git", "config", "user.name", "Test"], cwd=repo)
    run(["git", "config", "user.email", "test@example.com"], cwd=repo)
    with open(os.path.join(repo, "package.json"), "w") as f:
        json.dump({"name": "demo", "version": "1.0.0"}, f)
    run(["git", "add", "."], cwd=repo)
    run(["git", "commit", "-m", "v1"], cwd=repo)

    wt_new = os.path.join(tmp, "repo-v2")
    run(["git", "worktree", "add", "-b", "v2", wt_new], cwd=repo)
    with open(os.path.join(wt_new, "package.json"), "w") as f:
        json.dump({"name": "demo", "version": "1.1.0"}, f)
    run(["git", "add", "."], cwd=wt_new)
    run(["git", "commit", "-m", "v2"], cwd=wt_new)

    out_old = mcp_check(env, repo)
    assert out_old.startswith("STOP:"), out_old
    assert "v1.1.0" in out_old and "repo-v2" in out_old, out_old
    print("PASS old worktree returns STOP with newest folder & version")

    out_new = mcp_check(env, wt_new)
    assert out_new.startswith("OK "), out_new
    print("PASS newest worktree returns OK")

    # 3. Diverged branches with equal version
    wt_div = os.path.join(tmp, "repo-div")
    run(["git", "worktree", "add", "-b", "feature-x", wt_div, "main"], cwd=repo)
    with open(os.path.join(wt_div, "package.json"), "w") as f:
        json.dump({"name": "demo", "version": "1.1.0"}, f)
    run(["git", "add", "."], cwd=wt_div)
    run(["git", "commit", "-m", "diverge"], cwd=wt_div)
    out_div = mcp_check(env, wt_div)
    assert "diverged" in out_div.lower() or "separate ways" in out_div.lower(), out_div
    print("PASS diverged branches detected honestly")

    # 4. install-local.ps1 refuses lower version
    ps1 = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "packaging", "install-local.ps1"))
    fake_install = os.path.join(tmp, "installed")
    os.makedirs(fake_install)
    shutil.copy2(EXE, os.path.join(fake_install, "Pebbles.exe"))
    r_inst = run(["powershell", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", ps1,
                  "-SourceDir", os.path.dirname(EXE), "-InstallDir", fake_install, "-WhatIf"])
    assert r_inst.returncode != 0 and "not higher" in (r_inst.stdout + r_inst.stderr).lower(), (r_inst.returncode, r_inst.stdout, r_inst.stderr)
    print("PASS install-local.ps1 refuses same/lower version")

    shutil.rmtree(tmp, ignore_errors=True)
    print("ALL guard.py checks PASSED")

if __name__ == "__main__":
    main()
