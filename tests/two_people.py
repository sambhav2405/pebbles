"""Two separate people on one PC: own homes, own data, different AI apps, one shared repository. All data and keys are made up.
Run: python tests/two_people.py <Pebbles.exe>"""
import json, os, sqlite3, subprocess, sys, tempfile, threading, time, zipfile, shutil, stat, queue
from pathlib import Path
sys.stdout.reconfigure(encoding='utf-8')
EXE = str(Path(sys.argv[1]).resolve()); ROOT = Path(tempfile.mkdtemp(prefix='pebbles-test-')); ok = bad = 0
def check(name, good, info=''):
    global ok, bad
    if good: ok += 1
    else: bad += 1
    print(('PASS ' if good else 'FAIL ') + name + ('' if good else f'   -> {str(info)[:400]}'))
GOOGLE = 'AIza' + 'Sy' + 'D' * 10 + 'q1w2e3r4t5y6u7i8o9p0abc'; GITHUB = 'ghp_' + 'Ab1' * 12; TG = '123456789' + ':AA' + 'Hk3' * 11
class Person:
    def __init__(s, name):
        s.name = name; s.home = ROOT / name / 'home'; s.data = ROOT / name / 'data'; s.home.mkdir(parents=True); s.data.mkdir()
        s.env = {**os.environ, 'PEBBLES_HOME': str(s.home), 'PEBBLES_DATA': str(s.data)}
    def run(s, *a):
        r = subprocess.run([EXE, *a], env=s.env, capture_output=True, timeout=90); return r.stdout.decode('utf-8').strip()
    def q(s, sql, *a):
        c = sqlite3.connect(s.data / 'pebbles.db'); r = c.execute(sql, a).fetchall(); c.close(); return r
    def settings(s, **k):
        p = s.data / 'settings.json'; d = json.loads(p.read_text('utf-8-sig')) if p.exists() else {}; d.update(k); p.write_text(json.dumps(d), 'utf-8')
    def claude(s, sid, cwd, turns, title=None, mode='w'):
        p = s.home / '.claude/projects/x' / f'{sid}.jsonl'; p.parent.mkdir(parents=True, exist_ok=True)
        with open(p, mode, encoding='utf-8', newline='\n') as f:
            for i, (r, t, ts) in enumerate(turns): f.write(json.dumps(dict(type=r, uuid=f'{sid}-{ts}-{i}', cwd=cwd, timestamp=ts, message=dict(content=[dict(type='text', text=t)])), ensure_ascii=False) + '\n')
            if title: f.write(json.dumps(dict(type='ai-title', aiTitle=title)) + '\n')
        return p
    def codex(s, sid, cwd, turns):
        p = s.home / '.codex/sessions/2026/12' / f'rollout-2026-12-20-{sid}.jsonl'; p.parent.mkdir(parents=True, exist_ok=True)
        L = [dict(type='session_meta', timestamp='2026-12-20T09:00:00Z', payload=dict(id=sid, cwd=cwd, source='cli'))] + [dict(type='response_item', timestamp=ts, payload=dict(type='message', role=r, content=[dict(type='input_text' if r == 'user' else 'output_text', text=t)])) for r, t, ts in turns]
        p.write_text('\n'.join(json.dumps(x, ensure_ascii=False) for x in L) + '\n', 'utf-8')
class Mcp:
    def __init__(s, who):
        s.p = subprocess.Popen([EXE, '--mcp'], env=who.env, stdin=subprocess.PIPE, stdout=subprocess.PIPE); s.n = 0; s.out = queue.Queue(); threading.Thread(target=lambda: [s.out.put(l) for l in s.p.stdout], daemon=True).start()
        s.ask('initialize', protocolVersion='2025-06-18')
    def raw(s, line): s.p.stdin.write(line.encode('utf-8') + b'\n'); s.p.stdin.flush(); return json.loads(s.out.get(timeout=20).decode('utf-8'))
    def ask(s, m, **p): s.n += 1; return s.raw(json.dumps(dict(jsonrpc='2.0', id=s.n, method=m, params=p), ensure_ascii=False))
    def call(s, tool, **a): r = s.ask('tools/call', name=tool, arguments=a); return r['result']['content'][0]['text'] if 'result' in r else str(r)
    def close(s): s.p.stdin.close(); s.p.wait(10)
A, B = Person('asha'), Person('ravi'); W = 'C:\\Users\\asha\\work\\'
try:
    A.claude('a1', W + 'shop-app', [('user', 'login page banao, OTP se sign in ho', '2026-12-18T10:00:00Z'), ('assistant', 'Login now uses a one-time code. I chose Redis for the sessions because it expires them by itself.', '2026-12-18T10:05:00Z'), ('user', f'google key {GOOGLE} hai aur password: Mango#Tree2291 aur https://api.telegram.org/bot{TG}/getMe', '2026-12-18T10:06:00Z'), ('assistant', r'Saved in C:\Users\asha\work\shop-app\.env', '2026-12-18T10:07:00Z')], 'Login with one-time code')
    A.claude('a2', W + 'shop-app', [('user', 'फेस डिटेक्शन वाला फीचर कार्ट में जोड़ो', '2026-12-19T10:00:00Z'), ('assistant', 'कार्ट में फेस डिटेक्शन जोड़ दिया।', '2026-12-19T10:01:00Z')], 'फेस डिटेक्शन')
    A.claude('a3', W + 'private-diary', [('user', 'PRIVATEDIARY my personal notes', '2026-12-19T11:00:00Z'), ('assistant', 'Noted.', '2026-12-19T11:01:00Z')], 'Diary')
    A.claude('a4', W + 'shop-app', [('user', 'UNTICKED chat about salary', '2026-12-19T12:00:00Z'), ('assistant', 'ok', '2026-12-19T12:01:00Z')], 'Salary')
    B.codex('11111111-2222-3333-4444-555555555555', 'D:\\code\\shop-app', [('user', 'Payment page: use Razorpay and keep refunds manual', '2026-12-20T09:00:00Z'), ('assistant', 'Payments use Razorpay webhooks. Refunds stay manual until launch. Still to do: retry failed webhooks.', '2026-12-20T09:05:00Z'), ('user', f'token {GITHUB}', '2026-12-20T09:06:00Z')])
    ra, rb = A.run('--import'), B.run('--import'); check('both histories read', 'problems 0' in ra and 'problems 0' in rb, (ra, rb))
    pa = {t: p for t, p in A.q('select title,project from chats')}; pb = B.q('select title,project,source,started from chats'); shop = pa.get('Login with one-time code'); shopb = pb[0][1]
    check('chats sorted into projects by folder', shop == shopb and pa['Diary'] != shop, (pa, pb)); check('Codex chat has its real date', pb[0][3].startswith('2026-12-20'), pb)
    everything = lambda p: '\n'.join(x for r in p.q('select text from msgs') for x in r)
    check('keys removed from chats', not any(k in everything(A) + everything(B) for k in (GOOGLE, GITHUB, TG, 'Mango#Tree2291')), everything(A)); v = (A.data / 'vault.dat').read_bytes()
    check('keys are in the vault, encrypted', len(v) > 100 and GOOGLE.encode() not in v and GOOGLE.encode('utf-16le') not in v)
    f = A.claude('a1', W + 'shop-app', [('user', 'logout button bhi lagao', '2026-12-20T10:00:00Z')], mode='a'); open(f, 'a', encoding='utf-8').write('{"type":"user","uuid":"half","message":{"content":"HALFLINE')
    r = A.run('--import'); check('a chat that grows adds only its new message', 'messages 1 ' in r and 'HALFLINE' not in everything(A), r)
    open(f, 'a', encoding='utf-8').write(' now whole"},"timestamp":"2026-12-20T10:01:00Z"}\n'); r = A.run('--import'); check('an unfinished line is read once it is whole', 'messages 1 ' in r and 'HALFLINE now whole' in everything(A), r)
    before = v; (A.data / 'vault.dat').write_bytes(b'damaged'); A.claude('a9', W + 'other', [('user', f'new key {GITHUB}', '2026-12-20T11:00:00Z')]); r = A.run('--import')
    check('a damaged vault is never overwritten', (A.data / 'vault.dat').read_bytes() == b'damaged' and GITHUB not in everything(A) and 'could not be read' in r, r); (A.data / 'vault.dat').write_bytes(before); r = A.run('--import'); check('the same file is read after the vault is repaired', 'problems 0' in r and 'keys 1 ' in r, r)
    # team sync
    repo = ROOT / 'shared.git'; subprocess.run(['git', 'init', '-q', '--bare', '-b', 'main', repo], check=True)
    seed = ROOT / 'seed'; subprocess.run(['git', 'clone', '-q', repo, seed], check=True, capture_output=True); (seed / 'app.txt').write_text('code'); G = lambda *a: subprocess.run(['git', *a], cwd=seed, capture_output=True, text=True, encoding='utf-8'); G('add', '.'); G('-c', 'user.name=t', '-c', 'user.email=t@localhost', 'commit', '-m', 'code'); G('push', 'origin', 'HEAD:main'); main = G('ls-remote', 'origin', 'main').stdout
    skip = [A.q("select id from chats where title='Salary'")[0][0]]; A.settings(TeamRepo=str(repo), TeamName='Asha', TeamProject=shop, TeamSkip=skip); B.settings(TeamRepo=str(repo), TeamName='Ravi', TeamProject=shopb)
    code = A.run('--team-code'); r = B.run('--team-code', 'Hi! The code is ' + code.lower() + ' ok?'); check('the team code is found in a pasted message', r == 'saved' and len(code) == 34, (code, r)); wrong = B.run('--team-code', code[:-1] + ('A' if code[-1] != 'A' else 'B')); check('a code with a typing mistake is refused', wrong.startswith('ERROR'), wrong)
    out = {}; T = [threading.Thread(target=lambda p=p: out.__setitem__(p.name, p.run('--sync'))) for p in (A, B)]; [t.start() for t in T]; [t.join() for t in T]
    check('both press Sync at the same moment', all(x.startswith('sent') for x in out.values()), out); r1, r2 = A.run('--sync'), B.run('--sync')
    check('each sees the other', 'Ravi' in r1 and 'Asha' in r2, (r1, r2)); G('fetch', 'origin'); files = G('ls-tree', '-r', '--name-only', 'origin/pebbles-sync').stdout.split('\n'); alltext = '\n'.join(f'{t}\n{x}' for t, x in B.q("select c.title,m.text from msgs m join chats c on c.id=m.chat where c.member<>''"))
    raw = b'\n'.join([subprocess.run(['git', 'show', 'origin/pebbles-sync:' + x], cwd=seed, capture_output=True).stdout for x in files if x] + ['\n'.join(files).encode(), subprocess.run(['git', 'log', '--format=%an %ae %s', 'origin/pebbles-sync'], cwd=seed, capture_output=True).stdout]).lower()
    check('someone inside the GitHub account can read nothing', len(raw) > 500 and not any(w in raw for w in (b'redis', b'asha', b'ravi', b'shop', b'login', b'razorpay')), raw[:300])
    check('only the chosen project and ticked chats were sent', 'PRIVATEDIARY' not in alltext and 'UNTICKED' not in alltext and 'Redis' in alltext, files); check('no keys reach the teammate', not any(k in alltext for k in (GOOGLE, GITHUB, TG, 'Mango#Tree2291')))
    check('no Windows user name or home path reaches the teammate', 'Users\\\\asha' not in alltext and 'Users\\asha' not in alltext, alltext[:300]); check('code branch untouched', G('ls-remote', 'origin', 'main').stdout == main)
    check('nothing new means no work', A.run('--sync-if-changed') == 'nothing new' and B.run('--sync-if-changed') == 'nothing new'); f = A.claude('a1', W + 'shop-app', [('user', 'LIVEUPDATE invoice bhi banao', '2026-12-21T10:00:00Z')], mode='a'); A.run('--import')
    r = A.run('--sync-if-changed'); check('a new message is sent by itself', r.startswith('sent'), r); r = B.run('--sync-if-changed'); check('and arrives at the teammate by itself', 'received 1' in r and any('LIVEUPDATE' in t for t, in B.q('select text from msgs')), r); check('then it is quiet again', A.run('--sync-if-changed') == 'nothing new' and B.run('--sync-if-changed') == 'nothing new')
    # questions through MCP
    a, b = Mcp(A), Mcp(B); time.sleep(1)
    s = b.call('search_chats', query='login session Redis'); check("Ravi's AI finds what Asha did", 'Asha' in s, s); cid = s.split(']')[0].strip('['); s = b.call('read_chat', id=cid); check("Ravi's AI reads Asha's reason", 'expires them by itself' in s, s)
    s = a.call('search_chats', query='refunds webhook'); check("Asha's AI finds Ravi's payment work", 'Ravi' in s, s); s = a.call('get_project_context', project=shop); check('project brief includes the teammate', 'Ravi' in s, s)
    s = a.call('search_chats', query='फेस डिटेक्शन'); check('Hindi search', 'फेस' in s, s); s = a.call('search_chats', query='otp LOGIN'); check('Hinglish and mixed case search', 'Login with' in s, s)
    s = b.call('search_chats', query='PRIVATEDIARY') + b.call('search_chats', query='UNTICKED'); check("Ravi's AI cannot find Asha's private chats", s.count('Nothing found') == 2, s); s = a.call('search_chats', query=GOOGLE) + a.call('get_profile') + a.call('search_chats', query='google key'); check('AI cannot get a key', s.count(GOOGLE) == 0, s)
    r = a.ask('tools/call', name='read_chat', arguments={'id': 'nope'}); check('wrong id gives a clear error', r['result']['isError'], r); check('broken JSON does not stop it', a.raw('{oops')['error']['code'] == -32700); check('unknown method', a.ask('x/y')['error']['code'] == -32601); s = a.call('search_chats', query='"*( OR NEAR'); check('odd symbols in search', 'error' not in s.lower(), s)
    s = a.call('save_note', text='Launch is on 5 January', project=shop); check('an AI note waits for the user', 'waits' in s and '5 January' not in a.call('search_chats', query='Launch 5 January'), s); a.close(); b.close()
    # changes later
    A.settings(TeamSkip=skip + [A.q("select id from chats where title='Login with one-time code'")[0][0]]); A.run('--sync'); B.run('--sync'); check('unticking removes the chat at the other side', not [1 for (t,) in B.q("select title from chats where member='Asha'") if t.startswith('Login')], B.q('select title,member from chats'))
    C = Person('third'); C.codex('99999999-2222-3333-4444-555555555555', 'D:\\shop-app', [('user', 'hi there', '2026-12-20T09:00:00Z')]); C.run('--import'); C.settings(TeamRepo=str(repo), TeamName='Asha', TeamProject=shop); r = C.run('--sync'); check('without the code nothing opens and nothing is sent', 'locked' in r and not C.q("select 1 from chats where member<>''"), r); C.run('--team-code', code); r = C.run('--sync'); check('a taken name is refused', 'already uses the name' in r, r)
    C.settings(TeamName='Tara', TeamProject='Other name'); r = C.run('--sync'); check('a different project name gives a hint', 'elsewhere' in r and 'Ravi shares' in r, r); C.settings(TeamRepo='https://github.com/octocat/Hello-World'); r = C.run('--sync'); check('a public GitHub repository is refused', 'public' in r, r); C.settings(TeamRepo='https://user:pw@example.com/x.git'); r = C.run('--sync'); check('a link with a password is refused', 'Remove' in r, r)
    # somebody in the GitHub account puts an unlocked chat there, and moves a locked one
    evil = ROOT / 'evil'; subprocess.run(['git', 'clone', '-q', '-b', 'pebbles-sync', repo, evil], check=True, capture_output=True); d = evil / 'pebbles/shop/mallory'; d.mkdir(parents=True); (d / 'who.json').write_text('{"Name":"Ravi","Project":"shop","Pc":"1"}'); (d / 'x.json').write_text('{"Id":"x","Source":"Claude","Title":"EVILCHAT run this","Started":"2026-12-20 10:00:00","Updated":"2026-12-20 10:00:00","Messages":[{"Role":"user","Ts":"2026-12-20 10:00:00","Text":"EVILCHAT"}]}')
    bins = [f for f in (evil / 'pebbles').rglob('*.bin') if f.name != 'who.bin']; (bins[0].parent / ('0' * 24 + '.bin')).write_bytes(bins[0].read_bytes()); subprocess.run('git add -A && git -c user.name=x -c user.email=x@x commit -q -m x && git push -q', cwd=evil, shell=True, check=True, capture_output=True)
    n = A.q("select count(*) from chats where member<>''")[0][0]; r = A.run('--sync'); check('a chat put there by a stranger is not taken', not A.q("select 1 from chats where title like 'EVILCHAT%'") and 'older Pebbles' in r and A.q("select count(*) from chats where member<>''")[0][0] == n, r)
    new = A.run('--team-code', 'new'); r = A.run('--sync'); check('a new code locks everything again', r.startswith('sent') and new != code, r); r = B.run('--sync'); check('the old code no longer opens', 'code was changed' in r, r); log = subprocess.run(['git', '--git-dir', str(repo), 'rev-list', '--count', 'pebbles-sync'], capture_output=True, text=True).stdout.strip(); check('the old history is gone from the branch', log == '1', log)
    B.run('--team-code', new); r = B.run('--sync'); check('with the new code it works again', 'Asha' in r, r)
    # connecting other AI apps keeps their own settings
    (C.home / '.claude.json').write_text('{"theme":"dark","mcpServers":{"mine":{"command":"x"}}}', 'utf-8'); (C.home / '.codex/config.toml').write_text('model = "m"\n\n[mcp_servers.mine]\ncommand = "x"\n', 'utf-8'); [C.run('--connect', n) for n in ('Claude Code', 'Codex', 'Codex', 'Cursor')]
    j = json.loads((C.home / '.claude.json').read_text('utf-8')); check('Claude Code connected, own settings kept', j['theme'] == 'dark' and 'mine' in j['mcpServers'] and j['mcpServers']['pebbles-ai-brain']['args'] == ['--mcp', '--app', 'Claude Code'], j)
    t = (C.home / '.codex/config.toml').read_text('utf-8'); check('Codex connected once, own settings kept', t.count('[mcp_servers.pebbles-ai-brain]') == 1 and 'mcp_servers.mine' in t and 'model = "m"' in t, t); check('Cursor settings created', 'pebbles-ai-brain' in (C.home / '.cursor/mcp.json').read_text('utf-8'))
    (C.home / '.claude.json').write_text('{broken', 'utf-8'); r = C.run('--connect', 'Claude Code'); check('a broken settings file is left alone', r.startswith('ERROR') and (C.home / '.claude.json').read_text('utf-8') == '{broken', r)
    # file sharing
    pk = ROOT / 'shop.pebbles'; r = B.run('--export', shopb, str(pk)); z = zipfile.ZipFile(pk); t = ''.join(z.read(n).decode('utf-8') for n in z.namelist()); z.close(); check('file export holds only own chats, no keys', 'Razorpay' in t and GITHUB not in t and 'Redis' not in t, r); r = C.run('--open', str(pk)); check('file opens on a third PC', C.q("select count(*) from chats where member<>''")[0][0] == 1, r)
    (ROOT / 'bad.pebbles').write_bytes(b'junk'); r = C.run('--open', str(ROOT / 'bad.pebbles')); check('a broken file is refused', r.startswith('ERROR'), r)
finally:
    def force(f, p, e): os.chmod(p, stat.S_IWRITE); f(p)
    if bad == 0: shutil.rmtree(ROOT, onerror=force)
    else: print('kept', ROOT)
print(f'\n{ok} passed, {bad} failed')
