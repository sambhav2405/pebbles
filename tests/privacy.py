"""Parts of life, permission for each AI app, files with keys, the local AI and saving at once. All people, chats and keys are made up.
Run: python tests/privacy.py <Pebbles.exe>"""
import json, os, re, shutil, sqlite3, subprocess, sys, tempfile, threading, time, queue
from concurrent.futures import ThreadPoolExecutor
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
sys.stdout.reconfigure(encoding='utf-8')
EXE = str(Path(sys.argv[1]).resolve()); ROOT = Path(tempfile.mkdtemp(prefix='pebbles-privacy-')); ok = bad = 0; ASKED = []; ANSWER = {}
def check(n, g, i=''):
    global ok, bad; ok += bool(g); bad += not g; print(('PASS ' if g else 'FAIL ') + n + ('' if g else f'   -> {str(i)[:600]}'), flush=True)
class Ollama(BaseHTTPRequestHandler):
    def log_message(self, *a): pass
    def send(self, o): b = json.dumps(o).encode(); self.send_response(200); self.send_header('Content-Length', str(len(b))); self.end_headers(); self.wfile.write(b)
    def do_GET(self): self.send({'models': [{'name': 'nomic-embed-text'}, {'name': 'big:cloud', 'remote_host': 'https://ollama.com'}, {'name': 'tiny'}]})
    def do_POST(self):
        r = json.loads(self.rfile.read(int(self.headers['Content-Length']))); t = r['messages'][1]['content']; ASKED.append(t); m = re.findall(r'<m n="\d+">(.*?)</m>', t)
        self.send({'message': {'content': json.dumps({'parts': [ANSWER.get(next((k for k in ANSWER if k in x), ''), 'unsure') for x in m], 'facts': [{'n': g, 'part': 'technical', 'fact': 'FACTTECH the garden app uses SQLite'}, {'n': g, 'part': 'technical', 'fact': 'The user FACTHOME: my mother is ill'}] if (g := next((i for i, x in enumerate(m, 1) if 'TECHWORD' in x), 0)) else []})}})
srv = ThreadingHTTPServer(('127.0.0.1', 0), Ollama); threading.Thread(target=srv.serve_forever, daemon=True).start()
HOME, DATA = ROOT / 'home', ROOT / 'data'; HOME.mkdir(); DATA.mkdir(); ENV = {**os.environ, 'PEBBLES_HOME': str(HOME), 'PEBBLES_DATA': str(DATA), 'PEBBLES_TEST_OLLAMA': f'http://127.0.0.1:{srv.server_port}'}
def run(*a, t=60): r = subprocess.run([EXE, *map(str, a)], env=ENV, capture_output=True, timeout=t); return (r.stdout + r.stderr).decode('utf-8', 'replace').strip()
def q(s, *a): c = sqlite3.connect(DATA / 'pebbles.db'); r = c.execute(s, a).fetchall(); c.close(); return r
def chat(sid, folder, turns, mode='w'):
    p = HOME / '.claude/projects/x' / f'{sid}.jsonl'; p.parent.mkdir(parents=True, exist_ok=True)
    with open(p, mode, encoding='utf-8', newline='\n') as f:
        for i, (r, t, ts) in enumerate(turns): f.write(json.dumps(dict(type=r, uuid=f'{sid}{ts}{i}', cwd=folder, timestamp=ts, message=dict(content=[dict(type='text', text=t)])), ensure_ascii=False) + '\n')
class Mcp:
    def __init__(s, app=None, client='x'):
        s.p = subprocess.Popen([EXE, '--mcp'] + (['--app', app] if app else []), env=ENV, stdin=subprocess.PIPE, stdout=subprocess.PIPE); s.n = 0; s.q = queue.Queue(); threading.Thread(target=lambda: [s.q.put(l) for l in s.p.stdout], daemon=True).start(); s.ask('initialize', protocolVersion='2025-06-18', clientInfo={'name': client})
    def ask(s, m, **p): s.n += 1; s.p.stdin.write((json.dumps(dict(jsonrpc='2.0', id=s.n, method=m, params=p)) + '\n').encode()); s.p.stdin.flush(); return json.loads(s.q.get(timeout=40))
    def call(s, n, **a): return s.ask('tools/call', name=n, arguments=a)['result']['content'][0]['text']
    def close(s): s.p.stdin.close(); s.p.wait(10)
KEY = 'AIza' + 'Sy' + 'D' * 10 + 'q1w2e3r4t5y6u7i8o9p0abc'
try:
    code = ROOT / 'code' / 'garden'; (code / 'src').mkdir(parents=True); subprocess.run(['git', 'init', '-q'], cwd=code, check=True)
    (code / 'src/app.py').write_text(f'def water_plants():\n    key = "{KEY}"\n    return NEEDLE\n'); (code / '.env').write_text('DB_PASSWORD=NEEDLE-hunter-22\n'); (code / 'secrets.json').write_text('{"NEEDLE":"x"}'); (ROOT / 'outside.py').write_text('OUTSIDE = 1\n')
    (DATA / 'me.md').write_text('# Me\nI build small apps in Python with Kotlin on Android.\nMy mother MEMOTHER lives with me.\nI look for a job as a developer, resume MERESUME is ready.\n\n## How to talk to me\nShort MEMANNER replies please.\n', 'utf-8')
    chat('t1', str(code), [('user', 'Fix the bug in the garden app database code TECHWORD', '2026-12-20T10:00:00Z'), ('assistant', 'TECHANSWER fixed', '2026-12-20T10:01:00Z'), ('user', 'By the way my mother has fever, which medicine HOMEWORD is right', '2026-12-20T10:02:00Z'), ('assistant', 'HOMEANSWER rest', '2026-12-20T10:03:00Z')])
    chat('p1', '', [('user', 'meri behen ki shaadi SISTERWORD hai, kya gift du', '2026-12-20T11:00:00Z'), ('assistant', 'SISTERANSWER a watch', '2026-12-20T11:01:00Z')])
    chat('w1', '', [('user', 'Write my resume WORKWORD for a job interview', '2026-12-20T12:00:00Z'), ('assistant', 'WORKANSWER', '2026-12-20T12:01:00Z')])
    chat('s1', '', [('user', 'Notes for my semester exam STUDYWORD', '2026-12-20T13:00:00Z'), ('assistant', 'ok', '2026-12-20T13:01:00Z')])
    chat('u1', '', [('user', 'What about the blue one ODDWORD', '2026-12-20T14:00:00Z'), ('assistant', 'fine', '2026-12-20T14:01:00Z')])
    r = run('--import'); check('chats are read', 'problems 0' in r and q('select count(*) from chats')[0][0] == 5, r); run('--scan-projects', ROOT / 'code')
    raw = b''.join(f.read_bytes() for f in DATA.glob('pebbles.db*')); check('personal words are nowhere in the data file', not any(w in raw or w.lower() in raw for w in (b'HOMEWORD', b'SISTERWORD', b'HOMEANSWER', b'SISTERANSWER', b'shaadi')) and b'TECHWORD' in raw)
    chat('p1', '', [('user', 'aur papa LATERWORD ke liye', '2026-12-20T11:05:00Z')], 'a'); run('--import'); r = run('--import'); check('locked messages are not stored twice', q('select count(*) from msgs')[0][0] == 13, q('select count(*) from msgs'))
    # a new app
    a = Mcp('Antigravity'); prof = a.call('get_profile'); check('a new app gets the technical lines and how to talk', 'Kotlin' in prof and 'MEMANNER' in prof and not any(w in prof for w in ('MEMOTHER', 'MERESUME')), prof)
    s = {w: a.call('search_chats', query=w) for w in ('TECHWORD', 'HOMEWORD', 'SISTERWORD', 'WORKWORD', 'STUDYWORD', 'ODDWORD', 'mother', 'resume')}; check('it finds technical chats only', 'TECHWORD' in s['TECHWORD'] and all(v.startswith('Nothing found') for k, v in s.items() if k != 'TECHWORD'), s)
    ids = dict(q("select session,id from chats")); t = a.call('read_chat', id=ids['t1']); check('a mixed chat shows only its technical part', 'TECHANSWER' in t and 'HOME' not in t and 'medicine' not in t, t); t = [a.call('read_chat', id=ids[x]) for x in ('p1', 'w1', 's1', 'u1')]; check('it cannot open other chats by their id', all('No chat with that id' in x for x in t), t)
    t = a.call('get_project_context', project='garden') + a.call('get_project_dossier', project='garden') + a.call('get_project_context', project='Unsorted'); check('project briefs keep the rest out', not any(w in t for w in ('HOME', 'SISTER', 'WORKWORD', 'ODDWORD', str(ROOT / 'code').split(os.sep)[-2] + 'x')), t); check('public profiles need Professional', 'not opened' in a.call('review_public_profiles'))
    chat('art1', str(code), [('user', 'Save artifact screenshot at C:\\garden\\shot_99.png and send to alice@example.com', '2026-12-20T10:04:00Z'), ('assistant', 'Artifact shot_99.png saved.', '2026-12-20T10:04:30Z')]); run('--import')
    art = a.call('find_artifacts', query='shot_99.png', project='garden'); check('find_artifacts works without spurious contacts warning and keeps contacts masked', 'shot_99.png' in art and 'Contacts permission is off' not in art and 'alice@example.com' not in art, art)
    # files with keys
    e = a.call('read_code_slice', path=str(code / '.env')); f = a.call('read_code_slice', path=str(code / 'src/app.py')); check('.env is refused', 'hunter' not in e and 'does not show' in e, e); check('keys inside code are hidden', 'water_plants' in f and KEY not in f, f)
    e = [a.call('read_code_slice', path=str(x)) for x in (ROOT / 'outside.py', code / 'src/../../../outside.py', DATA / 'me.md', code / 'secrets.json', r'\\localhost\c$\x.py')]; check('files outside the projects are refused', not any('OUTSIDE' in x or 'MEMOTHER' in x or 'NEEDLE' in x for x in e), e)
    e = a.call('search_code', query='NEEDLE') + a.call('search_code', query='key ='); check('code search skips key files and hides keys', 'app.py' in e and 'hunter' not in e and 'secrets.json' not in e and KEY not in e, e); e = a.call('scan_projects', root=str(ROOT)); check('an AI cannot open a new folder itself', 'not open to AI apps' in e, e)
    # permission counts at once
    run('--test-access', 'Antigravity', 'technical', 'professional'); t = a.call('search_chats', query='WORKWORD'); check('a ticked part opens at once', 'WORKWORD' in t and a.call('search_chats', query='SISTERWORD').startswith('Nothing'), t)
    run('--test-access', 'Antigravity', 'technical', 'professional', 'study', 'personal'); t = a.call('search_chats', query='SISTERWORD') + a.call('read_chat', id=ids['t1']) + a.call('search_chats', query='ODDWORD') + a.call('get_profile'); check('with all four parts it reads everything', all(w in t for w in ('SISTERWORD', 'HOMEANSWER', 'ODDWORD', 'MEMOTHER')), t)
    b = Mcp(None, 'claude-code'); t = b.call('search_chats', query='SISTERWORD'); check('other apps do not get it with it', t.startswith('Nothing'), t); c = Mcp(None, 'Some <New> tool'); t = c.call('search_chats', query='WORKWORD'); check('an unknown app starts with technical', t.startswith('Nothing'), t)
    run('--test-access', 'Antigravity'); t = a.call('search_chats', query='TECHWORD') + a.call('read_code_slice', path=str(code / 'src/app.py')) + a.call('find_symbol', name='water'); check('without any part nothing is open', 'TECHWORD' not in t.replace('query', '') and 'water_plants' not in t, t)
    reads = q('select app,tool,what from reads'); check('every reading is on the list', ('Antigravity', 'search_chats', 'SISTERWORD') in reads and any(x[0] == 'Claude Code' for x in reads) and any('New' in x[0] and '<' not in x[0] for x in reads), reads[-5:]); [x.close() for x in (a, b, c)]
    (DATA / 'access.dat').write_bytes(b'everything'); a = Mcp('Antigravity'); check('a changed permission file opens nothing', a.call('search_chats', query='SISTERWORD').startswith('Nothing')); a.close()
    # by hand
    r = run('--test-section', ids['p1'], 'technical'); raw = q("select text from msgs where chat=?", ids['p1']); check('a chat moved by hand is unlocked', r == 'technical' and any('SISTERWORD' in x for x, in raw) and 'shaadi' in q('select title from chats where id=?', ids['p1'])[0][0], raw); run('--import'); check('and stays there', q("select distinct s from sec where chat=?", ids['p1']) == [('technical',)])
    run('--test-section', ids['p1'], 'personal'); raw = b''.join(f.read_bytes() for f in DATA.glob('pebbles.db*')); check('and can be locked again', b'SISTERANSWER' not in raw and b'sisteranswer' not in raw and b'shaadi' not in raw)
    # the local AI
    ANSWER.update({'ODDWORD': 'personal', 'TECHWORD': 'technical', 'WORKWORD': 'professional', 'STUDYWORD': 'study'}); r = run('--refine', 'ollama:big:cloud'); check('a cloud model in Ollama is refused', 'ERROR' in r and not ASKED, r); r = run('--refine', 'ollama:tiny'); check('the local AI reads what is new', 'left 0' in r and len(ASKED) > 0, r); check('it never gets locked chats', not any('SISTERWORD' in x or 'HOMEWORD' in x for x in ASKED), ASKED)
    check('what it finds personal is locked too', q("select text from msgs where chat=? limit 1", ids['u1'])[0][0].startswith('[Personal'), q("select text from msgs where chat=?", ids['u1'])); f = q('select s,text from facts'); check('a private fact is locked even if the AI files it wrongly', ('technical', 'FACTTECH the garden app uses SQLite') in f and ('personal', '') in f and not any('FACTHOME' in t for _, t in f), f)
    check('short chats share one question', len(ASKED) < 3, len(ASKED)); check('a fact belongs to the chat it came from', q("select distinct chat from facts") == [(ids['t1'],)], q('select chat from facts'))
    n = len(ASKED); run('--refine', 'ollama:tiny'); check('nothing is read twice', len(ASKED) == n)
    for i in range(3): chat(f'long{i}', '', [('user', f'LONG{i} code step {k} ' + 'x' * 300, f'2026-12-2{i}T09:{k:02}:00Z') for k in range(30)])
    run('--import'); del ASKED[:]; r = run('--refine', 'ollama:tiny'); firsts = [next((k for k, x in enumerate(ASKED) if f'LONG{i}' in x), 99) for i in range(3)]; ends = [max((k for k, x in enumerate(ASKED) if f'LONG{i}' in x), default=0) for i in range(3)]
    check('every chat is started before a long one is finished', 'left 0' in r and max(firsts) < min(ends), (r, firsts, ends)); every = ' '.join(ASKED); check('no message is left out or read twice', all(every.count(f'LONG{i} code step {k} ') == 1 + (k % 12 == 11 and k < 29) or every.count(f'LONG{i} code step {k} ') in (1, 2) for i in range(3) for k in range(30)))
    a = Mcp('Codex'); t = a.call('get_profile'); check('facts go only to apps with that part', 'FACTTECH' in t and 'FACTHOME' not in t, t); a.close()
    # at once
    p = subprocess.Popen([EXE, '--test-live', '14'], env=ENV, stdout=subprocess.PIPE); p.stdout.readline(); time.sleep(1); w = time.time(); chat('l1', '', [('user', 'LIVEWORD code fix', '2026-12-21T10:00:00Z')]); r = p.stdout.readline().decode(); check('a new message is saved within seconds', 'new 1' in r and time.time() - w < 9, (r, time.time() - w)); p.wait(20)
finally:
    if bad == 0: shutil.rmtree(ROOT, ignore_errors=True)
    else: print('kept', ROOT)
print(f'\n{ok} passed, {bad} failed')
