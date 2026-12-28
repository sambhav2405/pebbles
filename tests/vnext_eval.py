"""Pebbles 2.22.0 evaluation suite (Part 9.2 & 9.3). All people, projects, and chats are made up."""
import json
import os
import re
import shutil
import sqlite3
import subprocess
import sys
import tempfile
import time

EXE = sys.argv[1] if len(sys.argv) > 1 else os.path.join(
    os.path.dirname(__file__), "..", "bin", "Debug", "net8.0-windows10.0.19041.0", "Pebbles.exe"
)

def run_cli(env, *args):
    r = subprocess.run([EXE, *map(str, args)], env=env, capture_output=True, text=True, encoding="utf-8", timeout=60)
    return r.returncode, (r.stdout + r.stderr).strip()

def run_mcp(env, reqs):
    proc = subprocess.Popen(
        [EXE, "--mcp"],
        stdin=subprocess.PIPE,
        stdout=subprocess.PIPE,
        stderr=subprocess.PIPE,
        env=env,
        text=True,
        encoding="utf-8",
    )
    out, err = proc.communicate("\n".join(json.dumps(r) for r in reqs) + "\n", timeout=60)
    if proc.returncode != 0:
        raise RuntimeError(f"MCP exited {proc.returncode}: {err}")
    res = {}
    for line in out.strip().splitlines():
        obj = json.loads(line)
        if "id" in obj:
            res[obj["id"]] = obj
    return res

def call_tool(res_map, rid):
    obj = res_map[rid]
    if obj.get("result", {}).get("isError"):
        raise AssertionError(f"Tool error for id={rid}: {obj['result']['content'][0]['text']}")
    return obj["result"]["content"][0]["text"]

def main():
    t0 = time.time()
    tmp = tempfile.mkdtemp(prefix="pebbles_vnext_eval_")
    env = os.environ.copy()
    env["PEBBLES_DATA"] = tmp
    env["PEBBLES_HOME"] = tmp
    db_path = os.path.join(tmp, "pebbles.db")

    # 1. Initialize DB via MCP + verify Part 7 removed tools
    init_res = run_mcp(env, [
        {"jsonrpc": "2.0", "id": 1, "method": "initialize", "params": {"protocolVersion": "2025-06-18", "clientInfo": {"name": "eval"}}},
        {"jsonrpc": "2.0", "id": 2, "method": "tools/list", "params": {}},
        {"jsonrpc": "2.0", "id": 3, "method": "tools/call", "params": {"name": "get_user_profile", "arguments": {}}},
        {"jsonrpc": "2.0", "id": 4, "method": "tools/call", "params": {"name": "memory_prune", "arguments": {"older_than_days": 30}}},
        {"jsonrpc": "2.0", "id": 5, "method": "tools/call", "params": {"name": "merge_projects", "arguments": {"target_project_id": "a", "source_project_ids": ["b"]}}},
        {"jsonrpc": "2.0", "id": 6, "method": "tools/call", "params": {"name": "export_project_bundle", "arguments": {"project_id": "a", "output_path": "x"}}},
        {"jsonrpc": "2.0", "id": 7, "method": "tools/call", "params": {"name": "generate_artifact", "arguments": {"type": "resume_1page"}}},
    ])
    tools = [t["name"] for t in init_res[2]["result"]["tools"]]
    for forbidden in ("get_user_profile", "update_user_profile", "memory_prune", "merge_projects", "split_project", "export_project_bundle", "import_project_bundle"):
        assert forbidden not in tools, f"Forbidden tool exposed: {forbidden}"
    for rid in (3, 4, 5, 6, 7):
        assert init_res[rid]["result"]["isError"], f"Expected error for forbidden call id={rid}"
    print("PASS Part 7 MCP privacy & forbidden tools refused")

    # 2. Seed made-up projects, 100 chats, hierarchy, discussion-only, password in chat
    con = sqlite3.connect(db_path)
    cur = con.cursor()
    now = "2026-12-26 10:00:00"

    # Multi-folder product: KiteShop + KiteEngine
    cur.execute("INSERT INTO projects VALUES('prj_kite','KiteShop','lin_kite','active',1,?,?)", (now, now))
    cur.execute("INSERT INTO project_components VALUES('cmp_kite_web','prj_kite','KiteShop','C:/work/KiteShop','','web',NULL,1)")
    cur.execute("INSERT INTO project_components VALUES('cmp_kite_eng','prj_kite','KiteEngine','C:/work/KiteEngine','','backend',NULL,1)")
    cur.execute("INSERT INTO project_aliases VALUES('als_kite','prj_kite','KiteEngine','component')")

    # Distinct apps in one parent folder: SmallApps/AppOne and SmallApps/AppTwo
    cur.execute("INSERT INTO projects VALUES('prj_app1','AppOne','lin_app1','active',0,?,?)", (now, now))
    cur.execute("INSERT INTO project_components VALUES('cmp_app1','prj_app1','AppOne','C:/SmallApps/AppOne','','android',NULL,0)")
    cur.execute("INSERT INTO projects VALUES('prj_app2','AppTwo','lin_app2','active',0,?,?)", (now, now))
    cur.execute("INSERT INTO project_components VALUES('cmp_app2','prj_app2','AppTwo','C:/SmallApps/AppTwo','','android',NULL,0)")

    # Renamed project: LanternApp -> Lantern360
    cur.execute("INSERT INTO projects VALUES('prj_lantern','Lantern360','lin_lantern','active',0,?,?)", (now, now))
    cur.execute("INSERT INTO project_aliases VALUES('als_lantern_old','prj_lantern','LanternApp','old_name')")

    # Seed 100 chats for KiteShop + 1 vault-cleanup chat in CleanupProj + 1 discussion-only chat
    for i in range(100):
        cid = f"c_kite_{i:03d}"
        ts = f"2026-12-{(i % 25) + 1:02d} 10:{i % 60:02d}:00"
        cur.execute("INSERT INTO chats(id,source,session,title,project,fixed,cwd,started,updated,n,member,summary,pending) VALUES(?,?,?,?,?,1,'',?,?,2,'','',0)",
                    (cid, "Claude", cid, f"KiteShop task {i}", "KiteShop", ts, ts))
        cur.execute("INSERT INTO msgs(chat,role,ts,text,k) VALUES(?,?,?,?,?)",
                    (cid, "user", ts, f"Implementing KiteShop module {i} with checkout validation", f"{cid}/0"))
        cur.execute("INSERT INTO msgs(chat,role,ts,text,k) VALUES(?,?,?,?,?)",
                    (cid, "ai", ts, f"Completed KiteShop module {i}.", f"{cid}/1"))
        cur.execute("INSERT INTO sec(m,chat,s,by) SELECT id,chat,'technical','rule' FROM msgs WHERE chat=?", (cid,))
        cur.execute("INSERT INTO thread_metadata VALUES(?,'prj_kite','cmp_kite_web','lin_kite','v2','execution',0.95,1)", (cid,))

    # Discussion-only chat in KiteShop
    cur.execute("INSERT INTO chats(id,source,session,title,project,fixed,cwd,started,updated,n,member,summary,pending) VALUES('c_disc','Claude','c_disc','Random idea','KiteShop',1,'',?,?,1,'','',0)", (now, now))
    cur.execute("INSERT INTO msgs(chat,role,ts,text,k) VALUES('c_disc','user',?,'Just brainstorming flying bicycles maybe','c_disc/0')", (now,))
    cur.execute("INSERT INTO sec(m,chat,s,by) SELECT id,chat,'technical','rule' FROM msgs WHERE chat='c_disc'")
    cur.execute("INSERT INTO thread_metadata VALUES('c_disc','prj_kite','cmp_kite_web','lin_kite','v2','discussion_only',0.9,1)")

    # Unrelated project with password in chat
    cur.execute("INSERT INTO chats(id,source,session,title,project,fixed,cwd,started,updated,n,member,summary,pending) VALUES('c_vault','Claude','c_vault','Vault cleanup','VaultCleanup',1,'',?,?,1,'','',0)", (now, now))
    cur.execute("INSERT INTO msgs(chat,role,ts,text,k) VALUES('c_vault','user',?,'My password is SuperSecret9912 for cleanup','c_vault/0')", (now,))
    cur.execute("INSERT INTO sec(m,chat,s,by) SELECT id,chat,'technical','rule' FROM msgs WHERE chat='c_vault'")
    cur.execute("INSERT INTO thread_metadata VALUES('c_vault','VaultCleanup','','','','execution',0.9,1)")

    # Code-over-chat footprint
    cur.execute("INSERT INTO execution_footprints VALUES('fp_01','c_kite_001','t1','prj_kite','cmp_kite_web','lin_kite','v2','C:/work/KiteShop','main','abc1234','abc1234','Switched checkout to SQLite WAL','','','[\"Checkout.cs\"]','applied',?,'local')", (now,))
    con.commit()
    con.close()

    # 3. MCP tests: wrong-chat isolation, 100-chat budget, 3-step search, timeline facts, code-over-chat
    mcp_res = run_mcp(env, [
        {"jsonrpc": "2.0", "id": 10, "method": "tools/call", "params": {"name": "search_chats", "arguments": {"query": "vault cleanup", "project": "KiteShop"}}},
        {"jsonrpc": "2.0", "id": 11, "method": "tools/call", "params": {"name": "get_project_context", "arguments": {"project": "KiteShop", "budget_tokens": 1200}}},
        {"jsonrpc": "2.0", "id": 12, "method": "tools/call", "params": {"name": "search_chats", "arguments": {"query": "checkout validation", "project": "KiteShop"}}},
        {"jsonrpc": "2.0", "id": 13, "method": "tools/call", "params": {"name": "read_chat", "arguments": {"id": "c_kite_001", "around": "checkout"}}},
        {"jsonrpc": "2.0", "id": 14, "method": "tools/call", "params": {"name": "search_scoped_memory", "arguments": {"project_id": "prj_kite", "query": "flying bicycles"}}},
        {"jsonrpc": "2.0", "id": 15, "method": "tools/call", "params": {"name": "get_execution_map", "arguments": {"project_id": "prj_kite", "feature_query": "checkout"}}},
        {"jsonrpc": "2.0", "id": 16, "method": "tools/call", "params": {"name": "fact_upsert", "arguments": {"project": "KiteShop", "subject": "KiteShop", "predicate": "uses_db", "object": "SQLite", "fact_text": "KiteShop uses SQLite", "valid_from": "2026-06-01 00:00:00"}}},
        {"jsonrpc": "2.0", "id": 17, "method": "tools/call", "params": {"name": "fact_upsert", "arguments": {"project": "KiteShop", "subject": "KiteShop", "predicate": "uses_db", "object": "Postgres", "fact_text": "KiteShop uses Postgres", "valid_from": "2026-12-01 00:00:00"}}},
        {"jsonrpc": "2.0", "id": 18, "method": "tools/call", "params": {"name": "fact_query", "arguments": {"project": "KiteShop", "as_of": "2026-07-01 00:00:00"}}},
        {"jsonrpc": "2.0", "id": 19, "method": "tools/call", "params": {"name": "fact_query", "arguments": {"project": "KiteShop"}}},
        {"jsonrpc": "2.0", "id": 20, "method": "tools/call", "params": {"name": "resolve_lineage", "arguments": {"project_or_alias": "LanternApp"}}},
    ])

    t10 = call_tool(mcp_res, 10)
    assert "Nothing found in project 'KiteShop'" in t10 and "VaultCleanup" not in t10, t10
    t11 = call_tool(mcp_res, 11)
    assert len(t11) <= 5600 and "Omitted" in t11, f"Budget exceeded or missing omitted list: len={len(t11)}"
    t12 = call_tool(mcp_res, 12)
    assert "why:" in t12 and "rank:" in t12 and "sure:" not in t12 and "size:" in t12, t12
    t13 = call_tool(mcp_res, 13)
    assert "Timeline around" in t13, t13
    t14 = json.loads(call_tool(mcp_res, 14))
    assert t14["low_confidence"] is True, t14
    t15 = json.loads(call_tool(mcp_res, 15))
    assert t15["truth_resolution"]["WinnerSource"] == "applied_footprint", t15
    assert "SQLite" in call_tool(mcp_res, 18) and "Postgres" in call_tool(mcp_res, 19), "Timeline then/now failed"
    t20 = json.loads(call_tool(mcp_res, 20))
    assert t20["canonical_name"] == "Lantern360", t20
    print("PASS Part 3, 4.1, 4.2, 4.3 checks")

    # 4. Password scrubber + 1-page resume PDF + Hindi PDF
    pdf_resume = os.path.join(tmp, "resume.pdf")
    code, out = run_cli(env, "--artifact", "resume_1page", "KiteShop", "-", pdf_resume)
    assert code == 0 and "pages=1" in out and os.path.exists(pdf_resume), out
    assert "SuperSecret9912" not in out

    hindi_md = os.path.join(tmp, "hindi.md")
    hindi_pdf = os.path.join(tmp, "hindi.pdf")
    with open(hindi_md, "w", encoding="utf-8") as f:
        f.write("# हिंदी रिपोर्ट\n\n## सारांश\n- यह प्रोजेक्ट हिंदी और English दोनों में सही छपना चाहिए।\n")
    code, out = run_cli(env, "--test-pdf", hindi_md, hindi_pdf)
    assert code == 0 and os.path.exists(hindi_pdf) and os.path.getsize(hindi_pdf) > 2000, out
    print("PASS 1-page resume PDF & Hindi PDF")

    # 5. Part 4.9: 12 Ask-write wordings (8 write + 4 question)
    writes = [
        ("mera resume likho", None),
        ("ek resume bnao detail me bdiya se", None),
        ("write a linkedin post for KiteShop", None),
        ("make a project report for KiteShop", None),
        ("draft an email for my project", None),
        ("create my bio", None),
        ("aur detail me", "mera resume likho"),
        ("English me", "mera resume likho"),
    ]
    for q, prev in writes:
        args = ["--test-ask-write", q] + ([prev] if prev else [])
        code, out = run_cli(env, *args)
        assert code == 0 and out.startswith("WRITE "), f"Expected WRITE for '{q}': {out}"
    questions = [
        "Mera resume kisne banaya tha",
        "When did I write my resume?",
        "What did I work on this week?",
        "Who made the LinkedIn post?",
    ]
    for q in questions:
        code, out = run_cli(env, "--test-ask-write", q)
        assert code == 0 and out == "QUESTION", f"Expected QUESTION for '{q}': {out}"
    print("PASS 4.9 12-wording Ask-write test (8 write, 4 question)")

    shutil.rmtree(tmp, ignore_errors=True)
    print(f"ALL vnext_eval checks PASSED in {time.time() - t0:.1f}s")

if __name__ == "__main__":
    main()
