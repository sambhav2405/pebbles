"""What Pebbles has, questions about it, the oldest Antigravity chats and long texts in pieces. All people and chats are made up.
Run: python tests/holdings.py <Pebbles.exe>"""
import json, os, re, shutil, sqlite3, subprocess, sys, tempfile, uuid
from pathlib import Path
sys.stdout.reconfigure(encoding='utf-8')
EXE = str(Path(sys.argv[1]).resolve()); ROOT = Path(tempfile.mkdtemp(prefix='pebbles-have-')); ok = bad = 0
def check(n, g, i=''):
    global ok, bad; ok += bool(g); bad += not g; print(('PASS ' if g else 'FAIL ') + n + ('' if g else f'   -> {str(i)[:700]}'), flush=True)
HOME, DATA = ROOT / 'home', ROOT / 'data'; HOME.mkdir(); DATA.mkdir(); ENV = {**os.environ, 'PEBBLES_HOME': str(HOME), 'PEBBLES_DATA': str(DATA)}; [ENV.pop(k, None) for k in ('PEBBLES_TIME', 'PEBBLES_MODEL', 'PEBBLES_PERSONAL')]
def run(*a, t=60, **env): r = subprocess.run([EXE, *map(str, a)], env={**ENV, **env}, capture_output=True, timeout=t); return (r.stdout + r.stderr).decode('utf-8', 'replace').strip()
def db(s, *a): c = sqlite3.connect(DATA / 'pebbles.db'); r = c.execute(s, a).fetchall(); c.commit(); c.close(); return r
def say(*q): f = ROOT / 'q.txt'; f.write_text('\n'.join(q), 'utf-8'); return [x for x in run('--asks', 'ollama:none', f).split('=== ') if x]
def claude(sid, turns):
    p = HOME / '.claude/projects/x' / f'{sid}.jsonl'; p.parent.mkdir(parents=True, exist_ok=True); p.write_text(''.join(json.dumps(dict(type=r, uuid=f'{sid}{i}', cwd='', timestamp=ts, message=dict(content=[dict(type='text', text=t)])), ensure_ascii=False) + '\n' for i, (r, t, ts) in enumerate(turns)), 'utf-8')
def brain(root, sid, turns):
    p = HOME / f'.gemini/{root}/brain/{sid}/.system_generated/logs/transcript.jsonl'; p.parent.mkdir(parents=True); p.write_text(''.join(json.dumps(dict(type='USER_INPUT' if r == 'user' else 'PLANNER_RESPONSE', step_index=i, created_at=ts, content=t)) + '\n' for i, (r, t, ts) in enumerate(turns)), 'utf-8')
ID = lambda: str(uuid.uuid4())
def search(chats):
    p = HOME / '.gemini/antigravity/conversation_summaries.db'; p.parent.mkdir(parents=True, exist_ok=True); p.unlink(missing_ok=True); c = sqlite3.connect(p)
    c.execute('create table conversation_summaries(conversation_id text, title text, step_count int, last_modified_time text, workspace_uris text, agent_name text)'); c.execute('create virtual table conversations_fts using fts5(conversation_id, chunk_index, user_step_byte_offsets, agent_step_byte_offsets, user_body, agent_body)')
    for sid, title, at, agent, me, ai in chats:
        def body(l):
            b = b''; o = []
            for step, t in l: o.append([step, len(b)]); b += t.encode()
            return json.dumps(o).encode(), b.decode()
        (uo, ub), (ao, ab) = body(me), body(ai); c.execute('insert into conversation_summaries values(?,?,?,?,?,?)', (sid, title, 9, at, '', agent)); c.execute('insert into conversations_fts values(?,?,?,?,?,?)', (sid, 0, uo, ao, ub, ab)); c.execute('insert into conversations_fts values(?,?,?,?,?,?)', (sid, -1, None, None, '', ''))
    c.commit(); c.close()
try:
    claude('c1', [('user', 'the kite shop needs a till', '2026-08-02T10:00:00Z'), ('assistant', 'done', '2026-08-02T10:01:00Z')]); claude('c2', [('user', 'kite shop colours', '2026-11-05T10:00:00Z'), ('assistant', 'done', '2026-11-05T10:01:00Z')])
    a, i, old, sub, both = ID(), ID(), ID(), ID(), ID()
    brain('antigravity', a, [('user', 'make the lamp app', '2026-10-03T10:00:00Z'), ('ai', 'made', '2026-10-03T10:01:00Z')]); brain('antigravity-ide', i, [('user', 'lamp app menu', '2026-06-03T10:00:00Z'), ('ai', 'made', '2026-06-03T10:01:00Z')])
    search([(old, 'Old lamp', '2026-03-21T13:16:15Z', '', [(0, 'पहला सवाल about the OLDLAMP'), (4, 'second question')], [(2, 'first answer ä'), (6, 'second answer')]), (sub, 'helper', '2026-03-22T13:16:15Z', 'browser', [(0, 'SUBAGENT work')], [(1, 'x')]), (a, 'Lamp', '2026-10-03T10:01:00Z', '', [(0, 'make the lamp app')], [(1, 'made')])])
    r = run('--import'); check('chats are read', 'problems 0' in r, r)
    m = db('select role,text,ts from msgs where chat=(select id from chats where session=?) order by ts,id', old); check('a locked old Antigravity chat comes back from its search file, in order', [x[:2] for x in m] == [('user', 'पहला सवाल about the OLDLAMP'), ('ai', 'first answer ä'), ('user', 'second question'), ('ai', 'second answer')], m); check('with its title and day', db('select title from chats where session=?', old) == [('Old lamp',)] and m[-1][2].startswith('2026-03-21'), (db('select title from chats where session=?', old), m))
    check('helpers of Antigravity are no chats of the person', not db("select 1 from msgs where text like '%SUBAGENT%'")); check('a chat it can read itself is not there twice', db('select count(*) from msgs where chat=(select id from chats where session=?)', a) == [(2,)])
    r = run('--import'); check('nothing is read twice', 'messages 0' in r, r)
    h = {x.split(' | ')[0]: x.split(' | ') for x in run('--holdings').splitlines()}; check('each app is counted by itself', set(h) == {'Claude Code', 'Antigravity', 'Antigravity IDE'} and h['Claude Code'][1] == '2 chats, 4 messages' and h['Antigravity IDE'][1] == '1 chat, 2 messages', h)
    check('from when to when', h['Claude Code'][2] == '2 Aug 2026 to 5 Nov 2026' and h['Antigravity'][2].startswith('21 Mar 2026 to 3 Oct'), h); check('empty months are named', h['Claude Code'][3] == 'Nothing from Sep 2026 to Oct 2026', h)
    r = say('antigravity ka kitna purana data h tumhare pass', 'how old are my claude chats', 'तुम्हारे पास जेमिनी की कितनी पुरानी चैट हैं', 'mujhe ye btao gemini browser ki chat tumhare pass h kya', 'tumhare pass kitni chats hain')
    check('a question about the data is counted, not guessed', all('counted' in x for x in r) and len(r) == 5, r); check('in the language of the question', '21 Mar 2026 se 3 Oct 2026 tak' in r[0] and 'from 2 Aug 2026 to 5 Nov 2026' in r[1] and 'कोई chat अभी मेरे पास नहीं' in r[2] and 'nahi hai' in r[3], r); check('all apps when none is named', r[4].count('\n- ') == 3, r[4])
    db("insert into code_files(project_root,path,lang,lines) values('C:/k','a.py','python',4000)")
    r = say('konsi coding language use krta hu', 'which programming language do I use most'); check('languages come from the code itself', 'Sabse zyada Python' in r[0] and 'Mostly Python' in r[1], r)
    r = run('--reply', 'kite shop ki kitni purani chat hai', 'mere data science project ka kya hua', 'how many users does the lamp app have', 'antigravity me lamp app kab banaya'); check('a question about a topic is left to the search', r.split() == ['none'] * 4, r)
    # long texts in pieces, only where the model is
    model = Path(os.environ.get('PEBBLES_TEST_MODEL') or Path(os.environ['LOCALAPPDATA']) / 'Pebbles/model')
    if model.exists():
        ENV['PEBBLES_MODEL'] = str(model); fill = 'We looked at the shelf layout and moved a few boxes around the room. ' * 14
        claude('long', [('user', fill + 'The parrot escaped through the kitchen window on Sunday. ' + fill, '2026-11-20T10:00:00Z'), ('assistant', 'ok', '2026-11-20T10:01:00Z')]); [claude(f'n{k}', [('user', t, '2026-11-21T10:00:00Z'), ('assistant', 'ok', '2026-11-21T10:01:00Z')]) for k, t in enumerate(('paint the garden fence green', 'bake bread with less salt', 'tune the guitar strings', 'book a train to the coast'))]
        run('--import'); r = run('--learn', t=200); check('all chats are learned', r.startswith('left 0'), r); check('a long text becomes several pieces', db("select count(*) from bits where chat=(select id from chats where session='long')")[0][0] >= 3)
        r = run('--ask', 'find', 'which bird flew away from the house'); check('the middle of a long text is found by its meaning', 'parrot escaped' in r, r[-900:])
        n = db('select max(id) from bits'); claude('n0', [('user', 'paint the garden fence green', '2026-11-21T10:00:00Z'), ('assistant', 'ok', '2026-11-21T10:01:00Z'), ('user', 'and the gate blue', '2026-11-21T11:00:00Z')]); run('--import'); r = run('--learn', t=100); check('only the chat with something new is learned again', r.startswith('left 0') and db('select count(distinct chat) from bits where id>?', n[0][0]) == [(1,)], r)
    else: print('note: the search model is not here, pieces were not checked')
    pic, auto = ID(), ID(); LOG = lambda s: HOME / f'.gemini/antigravity/brain/{s}/.system_generated/logs/transcript.jsonl'
    for s, first in ((pic, True), (auto, False)):
        LOG(s).parent.mkdir(parents=True); l = [dict(type='PLANNER_RESPONSE', step_index=1, created_at='2026-10-05T10:01:00Z', content='The LANTERN picture shows a loose wire.')]
        if first: l.insert(0, dict(type='USER_INPUT', source='USER_EXPLICIT', step_index=0, created_at='2026-10-05T10:00:00Z', content='<USER_REQUEST>\n\n</USER_REQUEST>\n<ADDITIONAL_METADATA>\nThe time is 10.\n</ADDITIONAL_METADATA>'))
        LOG(s).write_text(''.join(json.dumps(x) + '\n' for x in l), 'utf-8')
    run('--import'); run('--import'); check('a chat that starts with only a picture is kept', db("select role from msgs where chat=(select id from chats where session=?) order by ts", pic) == [('user',), ('ai',)], db('select session from chats')); check('an automatic run without a person is not', not db('select 1 from chats where session=?', auto))
finally: shutil.rmtree(ROOT, ignore_errors=True)
print(f'{ok} passed, {bad} failed'); sys.exit(bad > 0)
