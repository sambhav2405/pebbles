"""Tests for Part 4: Journey calculation (concurrent AI apps, midnight chat, 3 line counts, no-git)."""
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

def run_cli(env, *args):
    r = subprocess.run([EXE, *map(str, args)], env=env, capture_output=True, text=True, encoding="utf-8", timeout=40)
    return r.returncode, (r.stdout + r.stderr).strip()

def main():
    tmp = tempfile.mkdtemp(prefix="pebbles_journey_")
    data = os.path.join(tmp, "data")
    proj_dir = os.path.join(tmp, "packages", "DemoProj")
    os.makedirs(data)
    os.makedirs(proj_dir)
    # A parent named packages is allowed. Generated files inside the project stay excluded.
    os.makedirs(os.path.join(proj_dir, "bin"))
    with open(os.path.join(proj_dir, "bin", "generated.py"), "w") as ignored:
        ignored.write("ignored = True")
    env = {**os.environ, "PEBBLES_DATA": data, "PEBBLES_HOME": data}

    # Source file without git (10 non-blank lines)
    with open(os.path.join(proj_dir, "app.py"), "w", encoding="utf-8") as f:
        f.write("\n".join(f"x_{i} = {i}" for i in range(10)) + "\n\n")

    # Initialize DB
    run_cli(env, "--sections")
    con = sqlite3.connect(os.path.join(data, "pebbles.db"))
    cur = con.cursor()
    # Two AI apps at the same time (10:00 and 10:10 -> same session = 15 min = 0.25h -> ~0.3h) + chat after midnight (00:30, 00:40 -> 15 min = 0.25h) -> total 0.5h
    cur.execute("INSERT INTO chats(id,source,session,title,project,fixed,cwd,started,updated,n,member,summary,pending) VALUES('jc1','Claude','jc1','Day','DemoProj',1,?,'2026-12-20 10:00:00','2026-12-20 10:10:00',2,'','',0)", (proj_dir,))
    cur.execute("INSERT INTO chats(id,source,session,title,project,fixed,cwd,started,updated,n,member,summary,pending) VALUES('jc2','Codex','jc2','Concurrent','DemoProj',1,?,'2026-12-20 10:05:00','2026-12-20 10:10:00',1,'','',0)", (proj_dir,))
    cur.execute("INSERT INTO chats(id,source,session,title,project,fixed,cwd,started,updated,n,member,summary,pending) VALUES('jc3','Claude','jc3','Midnight','DemoProj',1,?,'2026-12-21 00:30:00','2026-12-21 00:40:00',2,'','',0)", (proj_dir,))

    cur.execute("INSERT INTO msgs(chat,role,ts,text,k) VALUES('jc1','user','2026-12-20 10:00:00','start','jc1/0')")
    cur.execute("INSERT INTO msgs(chat,role,ts,text,k) VALUES('jc1','ai','2026-12-20 10:10:00','```python\na=1\nb=2\nc=3\n```','jc1/1')")
    cur.execute("INSERT INTO msgs(chat,role,ts,text,k) VALUES('jc2','user','2026-12-20 10:05:00','parallel','jc2/0')")
    cur.execute("INSERT INTO msgs(chat,role,ts,text,k) VALUES('jc3','user','2026-12-21 00:30:00','night','jc3/0')")
    cur.execute("INSERT INTO msgs(chat,role,ts,text,k) VALUES('jc3','ai','2026-12-21 00:40:00','done','jc3/1')")
    con.commit()
    con.close()

    rc, out = run_cli(env, "--test-journey", "DemoProj")
    assert rc == 0, out
    rep = json.loads(out)
    assert rep["HasGit"] is False, rep
    assert rep["Chats"] == 3 and rep["Messages"] == 5, rep
    assert rep["ActiveDays"] == 2 and rep["LongestStreak"] == 2, rep
    assert abs(rep["HoursWorked"] - 0.5) <= 0.1, f"Expected ~0.5h (concurrent counted once), got {rep['HoursWorked']}"
    assert rep["LinesNow"] == 10 and rep["LinesInChats"] == 3, rep
    print(f"PASS journey.py: {rep['HoursWorked']}h, {rep['ActiveDays']} days, streak={rep['LongestStreak']}, now={rep['LinesNow']}, chat_lines={rep['LinesInChats']}, HasGit={rep['HasGit']}")

    shutil.rmtree(tmp, ignore_errors=True)
    print("ALL journey.py checks PASSED")

if __name__ == "__main__":
    main()
