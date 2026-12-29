"""Questions to the own chats, the joined profile, the model for each PC and the notice of a new version. All people and chats are made up.
Run: python tests/ask.py <Pebbles.exe>"""
import json, os, re, shutil, sqlite3, subprocess, sys, tempfile, threading, time
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
sys.stdout.reconfigure(encoding='utf-8')
EXE = str(Path(sys.argv[1]).resolve()); ROOT = Path(tempfile.mkdtemp(prefix='pebbles-ask-')); ok = bad = 0; ASKED = []; TAG = ['v99.0.0']; FLAGS = {}; HITS = []; SLOW = []; SETUP = b'MZ made-up installer' * 9000; SUM = ['']; BREAK = []; CUT = []
def check(n, g, i=''):
    global ok, bad; ok += bool(g); bad += not g; print(('PASS ' if g else 'FAIL ') + n + ('' if g else f'   -> {str(i)[:700]}'), flush=True)
class Ai(BaseHTTPRequestHandler):
    def log_message(self, *a): pass
    def out(self, b, kind='application/json'): self.send_response(200); self.send_header('Content-Type', kind); self.send_header('Content-Length', str(len(b))); self.end_headers(); self.wfile.write(b)
    def do_GET(self):
        if self.path == '/api/tags': return self.out(json.dumps({'models': [{'name': 'tiny'}]}).encode())
        if self.path == '/SHA256SUMS.txt': return self.out(SUM[0].encode())
        if self.path == '/Pebbles-Setup.exe': return self.out(SETUP)
        HITS.append((self.path, dict(self.headers))); self.out(json.dumps({'tag_name': TAG[0], **FLAGS}).encode())
    def do_POST(self):
        r = json.loads(self.rfile.read(int(self.headers['Content-Length']))); t = r['messages'][1]['content']; ASKED.append(t)
        if SLOW: SLOW.pop(); time.sleep(9)
        if 'prepare a search' in r['messages'][0]['content']: a = json.dumps({'things': [['naav', 'sailing', 'boat']], 'general': 'binary' in t})
        elif '<chats>' in t: a = json.dumps({n: 'Boat Shop' if 'harbour' in x else 'Java help' if 'loop' in x else 'Phone and laptop' for n, x in re.findall(r'<chat n="(\d+)"[^>]*>(.*?)</chat>', t, re.S)})
        elif '<messages>' in t: a = json.dumps({'parts': ['technical'] * len(re.findall('<m n=', t)), 'facts': []})
        elif '<facts>' in t:
            if BREAK and BREAK.append(1) is None and len(BREAK) > 3: self.send_response(500); self.send_header('Content-Length', '0'); self.end_headers(); return
            rows = re.findall(r'^(\d+)\. (\d{4}-\d\d-\d\d) (.+)$', t.split('<facts>')[1], re.M); keep = {}
            for n, d, x in sorted(rows, key=lambda r: r[1]): keep['exam' if 'exam' in x else x] = (n, x)
            a = json.dumps({'lines': [{'n': [int(n)], 'line': x} for n, x in keep.values()]})
            if CUT: CUT.clear(); a = a[:-2] + ', {"n": [1], "line": "cut of'
        else: a = '<think>hm</think>It is on 14 March 2027 [1].\n\n[1]\n[2]'
        if not r.get('stream'): return self.out(json.dumps({'message': {'content': a}}).encode())
        self.out(b''.join(json.dumps({'message': {'content': a[i:i + 5]}, 'done': False}).encode() + b'\n' for i in range(0, len(a), 5)), 'application/x-ndjson')
srv = ThreadingHTTPServer(('127.0.0.1', 0), Ai); threading.Thread(target=srv.serve_forever, daemon=True).start(); srv.handle_error = lambda *a: None; URL = f'http://127.0.0.1:{srv.server_port}'
HOME, DATA = ROOT / 'home', ROOT / 'data'; HOME.mkdir(); DATA.mkdir(); ENV = {**os.environ, 'PEBBLES_HOME': str(HOME), 'PEBBLES_DATA': str(DATA), 'PEBBLES_TEST_OLLAMA': URL}; ENV.pop('PEBBLES_TIME', None); ENV.pop('PEBBLES_MODEL', None)
def run(*a, t=60, **env): r = subprocess.run([EXE, *map(str, a)], env={**ENV, **env}, capture_output=True, timeout=t); return (r.stdout + r.stderr).decode('utf-8', 'replace').strip()
def db(s, *a): c = sqlite3.connect(DATA / 'pebbles.db'); r = c.execute(s, a).fetchall(); c.commit(); c.close(); return r
def chat(sid, turns):
    p = HOME / '.claude/projects/x' / f'{sid}.jsonl'; p.parent.mkdir(parents=True, exist_ok=True)
    p.write_text(''.join(json.dumps(dict(type=r, uuid=f'{sid}{i}', cwd='', timestamp=ts, message=dict(content=[dict(type='text', text=t)])), ensure_ascii=False) + '\n' for i, (r, t, ts) in enumerate(turns)), 'utf-8')
try:
    (DATA / 'me.md').write_text('# Me\nI am Asha.\n', 'utf-8'); filler = 'code step about the shop database ' * 60
    chat('a', [('user', 'The sailing exam is in February I think', '2026-10-01T10:00:00Z'), ('assistant', 'ok', '2026-10-01T10:01:00Z')])
    chat('b', [('user', filler + ' and the sailing exam is on 14 March 2027 now ' + filler, '2026-12-10T10:00:00Z'), ('assistant', 'noted', '2026-12-10T10:01:00Z')])
    chat('c', [('user', 'kab kab server restart hota hai, when does it restart', '2026-12-12T10:00:00Z'), ('assistant', 'nightly', '2026-12-12T10:01:00Z')])
    chat('e', [('user', '8 jan ko kite race h, 3 december ko kite li thi, 2 marks and 4 may be enough', '2026-12-04T10:00:00Z'), ('assistant', 'ok', '2026-12-04T10:01:00Z')])
    chat('d', [('user', 'my mother has fever, SECRETWORD about the sailing exam', '2026-12-13T10:00:00Z'), ('assistant', 'rest', '2026-12-13T10:01:00Z')])
    r = run('--import'); check('chats are read', 'problems 0' in r, r)
    # questions
    r = run('--ask', 'find', 'sailing ka exam kab hai'); notes = r.split('<notes>')[-1]; check('the newest message that fits comes first', '14 March 2027' in notes.split('[2]')[0], notes[:900]); check('question words do not bring other chats', 'restart' not in notes, notes[:900]); check('locked chats stay out', 'SECRETWORD' not in r and 'mother' not in r, r[:900])
    r = run('--ask', 'find', 'kite race kab hai'); check('a day without a year gets the right year', '8 jan 2027 ko kite race' in r and '3 december 2026 ko' in r and '2 marks' in r and '4 may be' in r, r[-900:])
    r = run('--ask', 'ollama:tiny', 'when is the sailing exam'); check('the answer comes word by word, without the thinking', r.endswith('It is on 14 March 2027 [1].') and 'first word' in r, r); check('the notes and the question are sent to the local AI', '14 March 2027' in ASKED[-1] and 'My question: when is the sailing exam' in ASKED[-1], ASKED[-1][:300])
    r = run('--ask', 'ollama:tiny', 'naav wala paper kis din h'); check('the local AI widens the question first', 'plan ' in r and '14 March 2027' in ASKED[-1], ASKED[-1][-900:])
    r = run('--ask', 'ollama:tiny', 'what is a binary tree'); check('a general question is known as one', 'general True' in r, r)
    r = run('--ask', 'find', 'mother fever SECRETWORD'); check('personal chats stay out of questions', 'SECRETWORD about' not in r, r); r = run('--ask', 'find', 'mother fever SECRETWORD', PEBBLES_PERSONAL='1'); check('they are used once the user opened them', 'has fever' in r, r[-700:])
    a, b = run('--ask', 'ollama:tiny', 'kya main sailor hu') and ASKED[-1], run('--ask', 'ollama:tiny', 'mera sailing exam kab hai') and ASKED[-1]; check('only a yes or no question is warned about products', 'does not make me' in a and 'does not make me' not in b and 'answer exactly' in b, (a[-400:], b[-400:]))
    SLOW.append(1); t0 = time.time(); r = run('--ask', 'ollama:tiny', 'when is the sailing exam', PEBBLES_TEST_WAIT='3'); check('a graphics card taken by a game does not stop the answer', r.endswith('It is on 14 March 2027 [1].') and time.time() - t0 < 30, r)
    # topics
    pasted = '# Resume\n' + '- built a sailing tool\n' * 60; chat('p', [('user', pasted, '2026-12-14T10:00:00Z'), ('assistant', 'nice', '2026-12-14T10:01:00Z')]); (DATA / 'projects.json').write_text(json.dumps([{'Name': 'Boat Shop', 'About': 'sells boats', 'Words': ['boat shop']}]), 'utf-8')
    for sid, q in (('t1', 'my java loop never ends'), ('t2', 'wifi of my laptop is slow'), ('t3', 'hmm ok then'), ('t4', 'harbour lights'), ('t5', 'boat shop page needs a footer')): chat(sid, [('user', q, '2026-12-15T10:00:00Z'), ('assistant', 'ok', '2026-12-15T10:01:00Z')])
    run('--import'); place = lambda: dict(db('select session,project from chats')); p = place(); check('words give a topic at once', p['t1'] == 'Java help' and p['t2'] == 'Phone and laptop' and p['t3'] == 'Unsorted' and p['t5'] == 'Boat Shop', p)
    db("update chats set project='Mine', fixed=1 where session='t2'"); r = run('--topics', 'ollama:tiny'); p = place(); check('the local AI sorts the rest', p['t3'] == 'Phone and laptop' and 'left 0' in r, (p, r)); check('no project without a sign of it in the chat', p['t4'] != 'Boat Shop', p); check('the own choice stays', p['t2'] == 'Mine', p); check('a chat named after its project stays', p['t5'] == 'Boat Shop', p)
    n = len(ASKED); run('--topics', 'ollama:tiny'); check('sorted chats are not asked again', len(ASKED) == n); run('--sort'); check('a new sort keeps what the local AI chose', place()['t3'] == 'Phone and laptop', place()); check('topics are no projects for AI apps', 'Java help' not in run('--profile'))
    r = run('--ask', 'find', 'sailing tool resume'); check('copied text is marked as copied', 'Pasted: ' in r, r[-900:])
    SLOW.append(1); r = run('--refine', 'ollama:tiny', PEBBLES_TEST_WAIT='3'); check('reading waits for the graphics card and then goes on', 'left 0' in r and db('select count(*) from refined')[0][0] >= 5, r)
    # the way of 2026-07-28, next to the older ones
    P = 'io.modelcontextprotocol/'
    def talk(*m): x = subprocess.run([EXE, '--mcp'], input=''.join(json.dumps({'jsonrpc': '2.0', 'id': i, 'method': a, 'params': b}) + '\n' for i, (a, b) in enumerate(m)).encode(), env=ENV, capture_output=True, timeout=40); return [json.loads(l) for l in x.stdout.decode('utf-8').splitlines()]
    M = lambda v='2026-07-28': {'_meta': {P + 'protocolVersion': v, P + 'clientCapabilities': {}, P + 'clientInfo': {'name': 'newapp', 'version': '1'}}}
    d, l, c, g, o, e = talk(('server/discover', M()), ('tools/list', M()), ('tools/call', {**M(), 'name': 'get_profile', 'arguments': {}}), ('ping', M()), ('tools/list', M('1900-01-01')), ('tools/list', {'_meta': {P + 'protocolVersion': '2026-07-28'}}))
    base_tools = {'feature_history', 'get_profile', 'check_before_work', 'get_project_context', 'find_evidence', 'search_chats', 'read_chat', 'get_handoff', 'find_chats_for_commit', 'review_public_profiles', 'team_updates', 'save_note', 'scan_projects', 'get_repo_map', 'find_symbol', 'search_code', 'read_code_slice', 'get_project_dossier', 'find_feature', 'trace_calls', 'find_artifacts'}
    got_tools = {t['name'] for t in l['result']['tools']}
    check('an app can ask what Pebbles speaks', d['result']['supportedVersions'] == ['2026-07-28'] and d['result']['cacheScope'] == 'private' and d['result']['ttlMs'] > 0 and d['result']['_meta'][P + 'serverInfo']['name'] == 'pebbles-ai-brain', d); check('tools work without a greeting', got_tools == base_tools and l['result']['resultType'] == c['result']['resultType'] == 'complete' and not c['result']['isError'], (got_tools, c))
    check('a new app sees only technical', 'lets this app see: technical.' in c['result']['content'][0]['text'], c); check('what the version does not have is refused', g['error']['code'] == -32601 and o['error']['code'] == -32022 and o['error']['data'] == {'supported': ['2026-07-28'], 'requested': '1900-01-01'} and e['error']['code'] == -32602, (g, o, e))
    old = {v: talk(('initialize', {'protocolVersion': v, 'capabilities': {}, 'clientInfo': {'name': 'x'}}), ('tools/list', {})) for v in ('2024-11-05', '2025-06-18', '2025-11-25', '2026-07-28')}; check('older apps still greet first', all(a['result']['protocolVersion'] == ('2025-11-25' if v == '2026-07-28' else v) and set(b['result']) == {'tools'} for v, (a, b) in old.items()), old)
    # the joined profile
    ids = dict(db('select session,id from chats')); [db('insert into facts(chat,s,text) values(?,?,?)', ids[c], s, t) for c, s, t in (('a', 'study', 'The user has a sailing exam in February.'), ('b', 'study', 'The user has a sailing exam on 14 March 2027.'), ('b', 'professional', 'The user builds web shops.'), ('c', 'study', 'The user FACTHOME: my mother is ill.'))]
    r = run('--story', 'ollama:tiny'); check('the newer fact replaces the older one', '14 March 2027' in r and 'in February' not in r, r); check('something private is locked even in an open part', 'FACTHOME' not in r and db("select count(*) from story where s='personal' and text='' and b is not null")[0][0] == 1, db('select s,text from story'))
    check('the day comes from the facts', '| 2026-12-10 | The user has a sailing exam on 14 March' in r, r)
    n = len(ASKED); r = run('--story', 'ollama:tiny'); check('without new facts nothing is asked again', 'topics 0' in r and len(ASKED) == n, r)
    db('insert into facts(chat,s,text) values(?,?,?)', ids['b'], 'professional', 'The user sells plants.'); r = run('--story', 'ollama:tiny'); check('a new fact renews only its own topic', 'topics 1' in r and 'sells plants' in r and 'web shops' in r and '14 March' in r, r)
    r = run('--about', '500', 'Professional', 'LinkedIn', 'English', '--request'); check('an About text knows what the chats say', '14 March 2027' in r and 'sells plants' in r, r); check('and nothing personal', 'FACTHOME' not in r and 'mother' not in r)
    CUT.append(1); db('insert into facts(chat,s,text) values(?,?,?)', ids['b'], 'professional', 'The user repairs old radios.'); r = run('--story', 'ollama:tiny'); check('an answer that was cut off keeps its finished lines', not CUT and 'repairs old radios' in r and 'web shops' in r and 'cut of' not in r, r)
    # closing Pebbles in between loses nothing
    for i in range(130): db('insert into facts(chat,s,text) values(?,?,?)', ids['a'], 'technical', f'The planner has part {i} JOINWORD.')
    n = len(ASKED); BREAK.append(1); run('--story', 'ollama:tiny'); BREAK.clear(); had = db('select b from story_part'); check('joins that are done are kept, locked', 1 <= len(had) <= 2 and not any(b'JOINWORD' in b for b, in had), len(had)); first = [t for t in ASKED[n:]]
    n = len(ASKED); r = run('--story', 'ollama:tiny'); check('and are not asked again', 'topics 1' in r and sum(t in first for t in ASKED[n:]) < len(first) and db('select count(*) from story_part')[0][0] == 0, (len(first), len(ASKED) - n, r[:200]))
    r = run('--profile'); check('AI apps get the joined profile', 'Learned from all chats' in r and '14 March 2027' in r and 'FACTHOME' not in r, r)
    # each PC
    pcs = {'0,4': 'none', '0,16': '2b', '0.5,8': '2b', '4,8': '2b', '6,16': '4b', '8,32': '9b'}; got = {k: run('--best', PEBBLES_TEST_PC=k) for k in pcs}; check('each PC gets a model that fits', all(got[k].startswith(v + ' ') for k, v in pcs.items()), got); check('without a graphics card the processor does the work', 'light True' in got['0,16'] and 'light False' in got['6,16'], got)
    r = [run('--best', PEBBLES_TEST_PC=x, PEBBLES_LLM=str(ROOT / 'none')) for x in ('6,16,1', '6,16,0', '0,16,1')]; check('only a PC with an NVIDIA card is offered the large engine', 'cuda True' in r[0] and 'cuda False' in r[1] and 'cuda False' in r[2] and r[0].endswith('offered 801190449') and r[1].endswith('offered 0'), r)
    # a new version
    r = run('--newer', PEBBLES_TEST_UPDATE=URL); check('a newer version is noticed', r == '99.0.0', r); head = {k.lower(): v for k, v in HITS[0][1].items()}; check('the question holds nothing about the person', set(head) <= {'host', 'user-agent', 'accept', 'connection'} and head['user-agent'] == 'Pebbles' and HITS[0][0] == '/', HITS)
    settings = json.loads(run('--test-update-status', PEBBLES_TEST_UPDATE=URL))
    check('auto install starts off and a portable copy cannot install setup', settings == {'latest': '99.0.0', 'autoInstall': False, 'installer': False}, settings)
    for key in ('draft', 'prerelease'):
        FLAGS[key] = True
        check(f'{key} does not trigger an update', run('--newer', PEBBLES_TEST_UPDATE=URL) == 'none')
        FLAGS.clear()
    TAG[0] = 'v1.0.0'; check('an older one is not', run('--newer', PEBBLES_TEST_UPDATE=URL) == 'none'); check('offline it stays quiet', run('--newer', PEBBLES_TEST_UPDATE='http://127.0.0.1:9') == 'none')
    import hashlib; good = hashlib.sha256(SETUP).hexdigest(); up = Path(ENV['PEBBLES_DATA']) / 'update/Pebbles-Setup.exe'; get = lambda v='99.0.0': run('--update-get', v, PEBBLES_TEST_UPDATE=URL)
    SUM[0] = f'{good}  Pebbles-Setup.exe\n'; r = get(); check('the update is downloaded whole', r.endswith('Pebbles-Setup.exe') and up.read_bytes() == SETUP, r)
    SUM[0] = f"{'0' * 64}  Pebbles-Setup.exe\n"; r = get(); check('a changed file is deleted, not opened', r.startswith('no: The download was damaged') and not up.exists(), r); SUM[0] = f'{good}  Other.exe\n'; r = get(); check('without a fingerprint nothing is downloaded', 'no fingerprint' in r and not up.exists(), r)
    SUM[0] = f'{good}  Pebbles-Setup.exe\n'; r = get('1.0.0'); check('it never goes back to an older version', 'no newer' in r, r); r = run('--update-get', '99.0.0', PEBBLES_TEST_UPDATE='http://127.0.0.1:9'); check('a broken download says so', 'did not finish' in r, r)
finally: srv.shutdown(); shutil.rmtree(ROOT, ignore_errors=True)
print(f'{ok} passed, {bad} failed'); sys.exit(bad > 0)
