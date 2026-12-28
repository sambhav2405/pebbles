"""Continue a chat, commits, summaries, the About writer and search by meaning, with made-up chats and a made-up local AI.
Run: python tests/extras.py <Pebbles.exe>. Set PEBBLES_MODEL to a folder with the model to skip its 123 MB download."""
import json, os, re, subprocess, sys, tempfile, threading, time
from concurrent.futures import ThreadPoolExecutor
from datetime import datetime, timedelta, timezone
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
sys.stdout.reconfigure(encoding='utf-8')
EXE = str(Path(sys.argv[1]).resolve()); ROOT = Path(tempfile.mkdtemp(prefix='pebbles-extras-')); ok = bad = 0; ASKED = []; REPLY = {}
def check(n, g, i=''):
    global ok, bad; ok += bool(g); bad += not g; print(('PASS ' if g else 'FAIL ') + n + ('' if g else f'   -> {str(i)[:700]}'), flush=True)
class Fake(BaseHTTPRequestHandler):
    def log_message(self, *a): pass
    def send(self, o): b = json.dumps(o).encode(); self.send_response(200); self.send_header('Content-Length', str(len(b))); self.end_headers(); self.wfile.write(b)
    def do_GET(self): self.send({'models': [{'name': 'nomic-embed-text'}, {'name': 'tiny-chat'}]})
    def do_POST(self):
        r = json.loads(self.rfile.read(int(self.headers['Content-Length']))); p = r['prompt'] if 'prompt' in r else r['messages'][1]['content']; ASKED.append((r['model'], p)); m = re.search(r'Length: (\d+) words', p)
        part = re.search(r'about (\d+) words, instead', p); a = 'SUMMARYTEXT login was fixed' if not m else ' '.join(['word'] * (int(part[1]) if part else int(m[1]) if 'last draft had' in p or not REPLY.get('short') else 20)); self.send({'response': a, 'message': {'content': a}})
srv = ThreadingHTTPServer(('127.0.0.1', 0), Fake); threading.Thread(target=srv.serve_forever, daemon=True).start()
ENV = {**os.environ, 'PEBBLES_HOME': str(ROOT / 'home'), 'PEBBLES_DATA': str(ROOT / 'data'), 'PEBBLES_TEST_OLLAMA': f'http://127.0.0.1:{srv.server_port}'}
def run(*a, env=ENV, t=100): r = subprocess.run([EXE, *map(str, a)], env=env, capture_output=True, timeout=t); return (r.stdout + r.stderr).decode('utf-8', 'replace').strip()
NOW = datetime.now(timezone.utc).replace(microsecond=0); at = lambda m: (NOW - timedelta(minutes=m))
KEY = 'AIza' + 'Sy' + 'D' * 10 + 'q1w2e3r4t5y6u7i8o9p0abc'
def repo(n): d = ROOT / 'code' / n; d.mkdir(parents=True); git(d, 'init', '-q'); git(d, 'config', 'user.email', 'asha@example.com'); git(d, 'config', 'user.name', 'Asha'); return d
def git(d, *a, **e): return subprocess.run(['git', *a], cwd=d, check=True, capture_output=True, env={**os.environ, **e}).stdout.decode().strip()
def commit(d, msg, m, who='asha@example.com'):
    (d / 'a.txt').write_text(msg); git(d, 'add', '-A'); t = at(m).isoformat(); git(d, 'commit', '-q', '-m', msg, f'--author=Asha <{who}>' if 'asha' in who else f'--author=Ravi <{who}>', GIT_AUTHOR_DATE=t, GIT_COMMITTER_DATE=t); return git(d, 'rev-parse', 'HEAD')
shop, other = repo('shop-app'), repo('other-app')
def chat(sid, title, cwd, msgs, edits=None):
    f = ROOT / f'home/.claude/projects/x/{sid}.jsonl'; f.parent.mkdir(parents=True, exist_ok=True); L = []
    for i, (r, x, m) in enumerate(msgs):
        c = [dict(type='text', text=x)] + ([dict(type='tool_use', id='t', name='Edit', input=dict(file_path=str(edits), old_string='a', new_string='b'))] if edits and r == 'assistant' else [])
        L.append(dict(type=r, uuid=f'{sid}{i}', cwd=str(cwd), timestamp=at(m).isoformat().replace('+00:00', 'Z'), message=dict(content=c)))
    f.write_text('\n'.join(json.dumps(x, ensure_ascii=False) for x in L + [dict(type='ai-title', aiTitle=title)]) + '\n', 'utf-8')
A, B, C, D = (f'{x * 8}-1111-4222-8333-444444444444' for x in 'abcd')
chat(A, 'Login fix', shop, [('user', 'The login page crashes. My key is ' + KEY, 300), ('assistant', 'Fixed the null check. LASTWORDS', 290)])
# in Hindi letters: the model knows Hindi, but Hindi in English letters only a little
chat(B, 'Paise wapas', ROOT, [('user', 'ग्राहक को पैसे वापस कैसे करें', 200), ('assistant', 'पैसे वापस करने के लिए Razorpay का इस्तेमाल करें।', 195)], other / 'a.txt')
chat(C, 'Photo faces', ROOT, [('user', 'Sort pictures by the person who is in them', 5000), ('assistant', 'The app now finds faces and groups the photos of each person.', 4990)])
chat(D, 'Baking', ROOT, [('user', 'Which cocoa for a chocolate cake?', 9000), ('assistant', 'Use Dutch cocoa and bake for 35 minutes.', 8990)])
h1 = commit(shop, 'Fix login crash', 285); h2 = commit(shop, 'Much later work', 60); h3 = commit(shop, 'From a teammate', 284, 'ravi@example.com'); h4 = commit(other, 'Add refunds', 190)
run('--import'); run('--test-access', 'Other app', 'technical', 'professional', 'study', 'personal'); import sqlite3; c = sqlite3.connect(ROOT / 'data/pebbles.db'); I = {s: i for s, i in c.execute('select session,id from chats')}; c.close()

# commits
r = run('--commits', I[A]); check('a chat shows the commit made during it', 'Fix login crash' in r, r); check('not later work and not a teammate', 'Much later' not in r and 'teammate' not in r, r)
r = run('--commits', I[B]); check('also when the chat ran in another folder but edited files there', 'Add refunds' in r, r)
r = run('--commit', h1[:8]); check('a commit leads back to its chat', I[A] in r and I[D] not in r, r); check('an unknown or odd commit is refused calmly', 'not found' in run('--commit', 'deadbeef') and 'ERROR' not in run('--commit', '--all'), run('--commit', '--all'))

# summary and carrying on
r = run('--summarize', I[A]); check('a summary is written by the local AI', 'SUMMARYTEXT' in r, r); check('the embedding model is not used for writing', ASKED[-1][0] == 'tiny-chat'); check('no key goes to the AI', KEY not in ASKED[-1][1] and 'login page crashes' in ASKED[-1][1])
r = run('--handoff', I[A]); check('the text for another AI has goal, summary, commit and last words', all(x in r for x in ('login page crashes', 'SUMMARYTEXT', 'Fix login crash', 'LASTWORDS')), r); check('and no key', KEY not in r)

# About
(ROOT / 'data/me.md').write_text('# About me\n- Name: Asha\n- I build web shops FACTONE\n', 'utf-8')
for n in (30, 1500, 7000): r = run('--about', n, 'Simple and sweet', 'My AI apps', 'English', 'Mention my dog WISHTEXT'); check(f'an About of {n} words', f'[{n} words]' in r, r[:200])
p = next(x for _, x in reversed(ASKED) if '1500 words' in x); check('a very long About is written in parts', sum('This part' in x for _, x in ASKED) == 10); check('the request has facts, wishes, style and language', all(x in p for x in ('FACTONE', 'WISHTEXT', 'Simple and sweet', 'English', '1500 words')), p[:600])
REPLY['short'] = True; n = len(ASKED); r = run('--about', 200, 'Professional', 'Website or resume', 'Hindi'); check('a draft of the wrong length is written again once', '[200 words]' in r and len(ASKED) == n + 2, r[:200]); check('writing does not change About you by itself', 'FACTONE' in (ROOT / 'data/me.md').read_text('utf-8') and 'word word' not in (ROOT / 'data/me.md').read_text('utf-8'))
none = {**ENV, 'PEBBLES_TEST_OLLAMA': 'http://127.0.0.1:9'}; r = run('--about', 50, env=none); check('without an AI it says what to do', 'Choose a local AI' in r, r); check('the request can still be copied', 'FACTONE' in run('--about', 50, 'x', 'LinkedIn', 'English', '--request', env=none))

# through an AI app
def mcp(*calls):
    L = [dict(jsonrpc='2.0', id=0, method='initialize', params={})] + [dict(jsonrpc='2.0', id=i + 1, method='tools/call', params=dict(name=n, arguments=a)) for i, (n, a) in enumerate(calls)]
    r = subprocess.run([EXE, '--mcp'], input='\n'.join(map(json.dumps, L)).encode() + b'\n', env=ENV, capture_output=True, timeout=100).stdout.decode('utf-8'); return [json.loads(x)['result']['content'][0]['text'] for x in r.splitlines()[1:]]
(ROOT / 'data/me.md').write_text('# About me\n' + 'long text ' * 500 + 'THEEND', 'utf-8'); r = mcp(('read_chat', {'id': I[A]}), ('find_chats_for_commit', {'commit': h1}), ('get_profile', {}), ('get_profile', {'full': True}))
check('AI apps see the summary and the commits', 'SUMMARYTEXT' in r[0] and 'Fix login crash' in r[0], r[0]); check('AI apps can ask why a commit was made', I[A] in r[1], r[1]); check('a very long About is cut, and whole on request', 'THEEND' not in r[2] and 'full=true' in r[2] and 'THEEND' in r[3], r[2][-200:])

# search by meaning
r = run('--find', 'refund'); check('without the model only words count', 'Paise wapas' not in r, r); r = run('--get-model', t=300); check('the model is there', r == 'ready', r); r = run('--learn'); check('chats are learned', r.startswith('left 0'), r)
with ThreadPoolExecutor(2) as e: R = list(e.map(lambda x: run('--near', x), ('refund a customer', 'face recognition', 'dessert recipe')))
for x, w in zip(R, ('Paise wapas', 'Photo faces', 'Baking')): check(f'the nearest chat is {w}', w in x.splitlines()[1], x)
r = run('--find', 'face recognition'); check('search finds a chat that has none of the words', 'Photo faces' in r, r); r = run('--find', 'zzqqxxw'); check('gibberish still finds nothing', 'Photo' not in r and 'Login' not in r, r)
r = run('--learn'); check('nothing is learned twice', r.startswith('left 0') and int(re.search(r'in (\d+) ms', r)[1]) < 3000, r)
print(f'{ok} passed, {bad} failed'); sys.exit(bad > 0)
