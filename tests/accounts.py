"""GitHub and LinkedIn features against a made-up GitHub on this PC and a made-up LinkedIn file. Run: python tests/accounts.py <Pebbles.exe> [keep folder]"""
import json, os, subprocess, sys, tempfile, threading, zipfile, shutil, csv, io
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
sys.stdout.reconfigure(encoding='utf-8')
EXE = str(Path(sys.argv[1]).resolve()); ROOT = Path(sys.argv[2]) if len(sys.argv) > 2 else Path(tempfile.mkdtemp(prefix='pebbles-test-')); (ROOT / 'home').mkdir(parents=True, exist_ok=True); (ROOT / 'data').mkdir(exist_ok=True); ok = bad = 0
def check(n, g, i=''):
    global ok, bad; ok += bool(g); bad += not g; print(('PASS ' if g else 'FAIL ') + n + ('' if g else f'   -> {str(i)[:500]}'))
KEY = 'AIza' + 'Sy' + 'D' * 10 + 'q1w2e3r4t5y6u7i8o9p0abc'; log = []; state = {'ignore': False, 'expired': False}
def repo(n, private=False, d='', **k): return dict(name=n, full_name='asha/' + n, private=private, description=d or None, language='Python', html_url='https://github.com/asha/' + n, fork=False, archived=False, topics=[], pushed_at='2026-12-20T10:00:00Z', **k)
R = {r['name']: r for r in [repo('shop-app', d='Online shop'), repo('bare'), repo('secret-lab', True, 'Hidden work'), *[repo(f'old-{i}', d='x') for i in range(120)]]}
DOC = {'shop-app': '# Shop app\nOnline shop with Razorpay. ' + 'More words. ' * 40 + KEY, 'secret-lab': '# Lab'}
class H(BaseHTTPRequestHandler):
    def log_message(s, *a): pass
    def out(s, code, body): b = body.encode() if isinstance(body, str) else json.dumps(body).encode(); s.send_response(code); s.send_header('Content-Length', str(len(b))); s.end_headers(); s.wfile.write(b)
    def go(s):
        n = int(s.headers.get('Content-Length') or 0); body = json.loads(s.rfile.read(n)) if n else None; p, _, q = s.path.partition('?'); log.append((s.command, p, body, s.headers.get('Authorization')))
        if state['expired']: return s.out(401, {'message': 'Bad credentials'})
        if p == '/user': return s.out(200, dict(login='asha', bio=None))
        if p == '/user/repos' and s.command == 'GET': pg = int(q.split('page=')[-1]); return s.out(200, list(R.values())[(pg - 1) * 100:pg * 100])
        if p == '/user/repos': 
            if body['name'] in R: return s.out(422, {'message': 'Repository creation failed.', 'errors': [{'message': 'name already exists on this account'}]})
            R[body['name']] = repo(body['name'], body['private'] and not state['ignore'], body['description']); return s.out(201, R[body['name']])
        x = p.split('/')[3]
        if p.endswith('/readme'): return s.out(200, DOC[x]) if x in DOC else s.out(404, {'message': 'Not Found'})
        if '/collaborators/' in p: return s.out(404, {'message': 'Not Found'}) if p.endswith('nobody') else s.out(201, {})
        if s.command == 'PATCH': R[x]['private'] = body['private']; return s.out(200, R[x])
        s.out(404, {})
    do_GET = do_POST = do_PUT = do_PATCH = go
S = ThreadingHTTPServer(('127.0.0.1', 0), H); threading.Thread(target=S.serve_forever, daemon=True).start()
ENV = {**os.environ, 'PEBBLES_HOME': str(ROOT / 'home'), 'PEBBLES_DATA': str(ROOT / 'data'), 'PEBBLES_TEST_GITHUB': f'http://127.0.0.1:{S.server_port}'}
def run(*a, **e): return subprocess.run([EXE, *a], env={**ENV, **e}, capture_output=True, timeout=60).stdout.decode('utf-8').strip()
def ask(*calls):
    L = [json.dumps(dict(jsonrpc='2.0', id=i, method='tools/call', params=dict(name=n, arguments=a)), ensure_ascii=False) for i, (n, a) in enumerate(calls)]; r = subprocess.run([EXE, '--mcp'], env=ENV, input=('\n'.join(L) + '\n').encode(), capture_output=True, timeout=60).stdout.decode('utf-8'); return [json.loads(x)['result']['content'][0]['text'] for x in r.splitlines()]
def linkedin(name, tables):
    p = ROOT / name
    with zipfile.ZipFile(p, 'w') as z:
        for n, rows in tables.items(): f = io.StringIO(); csv.writer(f).writerows(rows); z.writestr(n, f.getvalue())
    return str(p)
run('--test-access', 'Other app', 'technical', 'professional', 'study', 'personal')
r = run('--github'); check('all pages of repositories are read', r.startswith('repos 123 private 1'), r); check('real sign-in is never used in tests', all(a == 'Bearer test' for *_, a in log))
s, l = ask(('search_chats', {'query': 'Razorpay'}), ('review_public_profiles', {})); check('README can be searched', 'shop-app' in s, s); check('a key in a README is hidden and flagged', KEY not in s + l and 'README may contain a key' in l, l); check('weak repositories are pointed out', 'bare (public' in l and 'no description, no README' in l, l); check('private repository is marked', 'secret-lab (PRIVATE' in l, l)
r = run('--test-create', 'My new app!', 'ravi'); check('new repository is private and the friend invited', r.startswith('asha/My-new-app private True ravi is invited'), r); b = [x for x in log if x[0] == 'POST'][-1][2]; check('GitHub was asked for a private one', b['private'] is True, b)
r = run('--test-create', 'bare'); check('a taken name gives a clear message', 'already have a repository' in r, r); r = run('--test-create', 'lab2', 'nobody'); check('a wrong friend name is reported', 'was not invited' in r, r); state['ignore'] = True; r = run('--test-create', 'oops'); check('warns if GitHub made it public', r.startswith('ERROR') and 'it is public' in r, r); state['ignore'] = False
r = run('--test-hide', 'asha/bare'); check('make private', r == 'private' and R['bare']['private'], r); n = len(log); r = run('--test-create', 'x', PEBBLES_TEST_GITHUB='https://api.github.com'); check('command line cannot change a real account', r == 'Unknown option' and len(log) == n, r)
state['expired'] = True; r = run('--github'); state['expired'] = False; check('an ended sign-in is explained', 'no longer accepts' in r, r)
post = '"Launched our shop app today!"\n""\n"पहला ऑर्डर आ गया, बहुत खुशी है"'
z = linkedin('li.zip', {'Shares.csv': [['Date', 'ShareLink', 'ShareCommentary', 'SharedUrl', 'MediaUrl', 'Visibility'], ['2026-12-01 10:00:00', 'https://www.linkedin.com/feed/1', post, '', '', 'MEMBER_NETWORK'], ['2025-01-01 10:00:00', 'https://www.linkedin.com/feed/2', f'Old post, with comma {KEY}', '', '', 'MEMBER_NETWORK']],
  'Profile.csv': [['First Name', 'Last Name', 'Headline', 'Summary'], ['Asha', 'Rao', 'Student', 'I build apps']], 'Positions.csv': [['Company Name', 'Title', 'Description', 'Started On', 'Finished On'], ['Shop Co', 'Founder', '', 'Jan 2026', '']], 'Skills.csv': [['Name'], ['Python']], 'messages.csv': [['FROM', 'CONTENT'], ['Friend', 'SECRETDM hello']]})
r = run('--linkedin', z); check('posts and headline are read', r == 'posts 2 headline Student', r); s, l, m = ask(('search_chats', {'query': 'पहला ऑर्डर'}), ('review_public_profiles', {}), ('search_chats', {'query': 'SECRETDM'})); check('Hindi post can be searched', 'LinkedIn' in s and 'ऑर्डर' in s, s); check('review has jobs, skills, posts and dates', all(x in l for x in ('Founder at Shop Co', 'Python', 'Launched our shop', '1 in the last 90 days')), l); check('private messages are not read', 'SECRETDM' not in m and 'LinkedIn' not in m, m); check('key in a post is hidden', KEY not in l, l); check('posts are clean text', '""' not in l, l)
run('--linkedin', z); r = run('--linkedin', linkedin('x.zip', {'other.csv': [['a'], ['b']]})); check('a wrong file is explained', 'No posts or profile' in r, r); import sqlite3; c = sqlite3.connect(ROOT / 'data/pebbles.db'); check('opening it twice makes no doubles', c.execute("select count(*) from msgs m join chats c on c.id=m.chat where c.title='LinkedIn posts'").fetchone()[0] == 2); c.close()
S.shutdown()
if len(sys.argv) < 3 and not bad: shutil.rmtree(ROOT)
print(f'\n{ok} passed, {bad} failed')
