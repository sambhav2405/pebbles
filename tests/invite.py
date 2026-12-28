"""One person invites, the other joins, all inside Pebbles. Two made-up GitHub accounts on this PC. Run: python tests/invite.py <Pebbles.exe>"""
import json, os, re, shutil, sqlite3, stat, subprocess, sys, tempfile, threading
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
sys.stdout.reconfigure(encoding='utf-8')
EXE = str(Path(sys.argv[1]).resolve()); ROOT = Path(tempfile.mkdtemp(prefix='pebbles-test-')); ok = bad = 0
def check(n, g, i=''):
    global ok, bad; ok += bool(g); bad += not g; print(('PASS ' if g else 'FAIL ') + n + ('' if g else f'   -> {str(i)[:500]}'))
repos, invites, members, tried, strict, drop = {}, [], {}, [], {'on': True}, []
def server(login):
    class H(BaseHTTPRequestHandler):
        def log_message(s, *a): pass
        def out(s, code, body=None): b = b'' if body is None else json.dumps(body).encode(); s.send_response(code); s.send_header('Content-Length', str(len(b))); s.end_headers(); s.wfile.write(b)
        def go(s):
            n = int(s.headers.get('Content-Length') or 0); body = json.loads(s.rfile.read(n)) if n else {}; p, _, q = s.path.partition('?'); v = s.command
            if p == '/user': return s.out(200, dict(login=login))
            if p.startswith('/users/'): return s.out(404, {'message': 'Not Found'}) if p.endswith('/nobody') else s.out(200, {})
            if p == '/user/repos' and v == 'POST':
                f = f"{login}/{body['name']}"; again = f in repos; d = ROOT / (body['name'] + '.git'); subprocess.run(['git', 'init', '-q', '--bare', '-b', 'main', d], check=True); repos[f] = dict(name=body['name'], full_name=f, private=body['private'], description=body['description'], html_url=str(d)); drop.append(again) if drop else None
                if drop[:1] == ['next']: drop[0] = 'done'; s.close_connection = True; return
                return s.out(201, repos[f])
            if p == '/user/repos': return s.out(200, [r for f, r in repos.items() if login in members.get(f, [])] if 'collaborator' in q else [])
            if p == '/user/repository_invitations': return s.out(200, [dict(id=i['id'], repository=repos[i['full']], inviter=dict(login=i['by'])) for i in invites if i['to'] == login])
            m = re.fullmatch(r'/user/repository_invitations/(\d+)', p)
            if m and v == 'PATCH': i = next(x for x in invites if x['id'] == int(m[1]) and x['to'] == login); invites.remove(i); members.setdefault(i['full'], []).append(login); return s.out(204)
            m = re.fullmatch(r'/repos/([^/]+/[^/]+)/collaborators/(.+)', p)
            if m: 
                if m[2] == 'nobody': return s.out(404, {'message': 'Not Found'})
                if m[2] in members.get(m[1], []): return s.out(204)
                invites.append(dict(id=len(invites) + 7, full=m[1], to=m[2], by=login)); return s.out(201, {})
            m = re.fullmatch(r'/repos/([^/]+/[^/]+)/invitations', p)
            if m: return s.out(200, [dict(id=i['id'], invitee=dict(login=i['to'])) for i in invites if i['full'] == m[1]])
            m = re.fullmatch(r'/repos/([^/]+/[^/]+)', p)
            if m and v == 'DELETE': tried.append(m[1]); return s.out(403, {'message': 'Must have admin rights'}) if strict['on'] else (repos.pop(m[1]), s.out(204))[1]
            m = re.fullmatch(r'/repos/([^/]+/[^/]+)', p); s.out(200, repos[m[1]]) if m and m[1] in repos else s.out(404, {'message': 'Not Found'})
        do_GET = do_POST = do_PUT = do_PATCH = do_DELETE = go
    x = ThreadingHTTPServer(('127.0.0.1', 0), H); threading.Thread(target=x.serve_forever, daemon=True).start(); return x.server_port
class Person:
    def __init__(s, login, chats):
        s.dir = ROOT / login; (s.dir / 'data').mkdir(parents=True); s.env = {**os.environ, 'PEBBLES_HOME': str(s.dir / 'home'), 'PEBBLES_DATA': str(s.dir / 'data'), 'PEBBLES_TEST_GITHUB': f'http://127.0.0.1:{server(login)}'}
        for i, (folder, q, a) in enumerate(chats):
            f = s.dir / f'home/.claude/projects/x/{login}{i}.jsonl'; f.parent.mkdir(parents=True, exist_ok=True); f.write_text('\n'.join(json.dumps(dict(type=r, uuid=f'{login}{i}{r}', cwd='C:\\code\\' + folder, timestamp='2026-12-20T10:00:00Z', message=dict(content=[dict(type='text', text=t)]))) for r, t in (('user', q), ('assistant', a))) + '\n', 'utf-8')
        (s.dir / 'home').mkdir(exist_ok=True); s.run('--import')
    def run(s, *a): return subprocess.run([EXE, *a], env=s.env, capture_output=True, timeout=getattr(s, "wait", 120)).stdout.decode('utf-8').strip()
    def q(s, sql, *a): c = sqlite3.connect(s.dir / 'data/pebbles.db'); r = c.execute(sql, a).fetchall(); c.close(); return r
    def settings(s, **k):
        import time
        p = s.dir / 'data/settings.json'
        for attempt in range(20):
            try:
                d = json.loads(p.read_text('utf-8-sig')) if p.exists() else {}
                if k:
                    d.update(k)
                    temp = p.with_suffix('.fixture')
                    temp.write_text(json.dumps(d), 'utf-8')
                    temp.replace(p)
                return d
            except PermissionError:
                # A running Windows test client can briefly hold the settings file.
                if attempt == 19:
                    raise
                time.sleep(.05)
def sent(repo): return subprocess.run(['git', '--git-dir', str(repo), 'ls-tree', '-r', '--name-only', 'pebbles-sync'], capture_output=True, text=True).stdout
try:
    A = Person('asha', [('shop-app', 'login page', 'I chose Redis for sessions.')]); B = Person('ravi', [('Shop_App', 'payment page', 'Refunds stay manual.'), ('diary', 'PRIVATE', 'ok')]); C = Person('tara', [('website', 'start page', 'Blue header.')])
    shop = A.q('select project from chats')[0][0]; A.settings(TeamName='Asha')
    r = A.run('--test-invite', shop, 'nobody'); check('a wrong name is explained', 'knows nobody' in r, r); r = A.run('--test-invite', shop, 'asha'); check('cannot invite yourself', 'your own' in r, r)
    r = A.run('--test-invite', shop, '@ravi'); f = next(iter(repos)); repo = repos[f]['html_url']; check('invite makes one private repository', 'ravi is invited' in r and repos[f]['private'] and len(repos) == 1, r); check('inviting sends no chats', sent(repo) == '')
    r = A.run('--waiting'); check('the inviter sees who has not accepted', r == 'waiting ravi', r)
    r = B.run('--test-join'); check('the invitation shows who and what', f'{f} from asha' in r, r); check('joining before the first sync is fine', 'received 0' in r, r); r = B.run('--sync'); check('the invited person is asked for the code', 'team code' in r, r); code = A.run('--team-code'); B.run('--team-code', code); r = B.run('--sync'); check('and says what to wait for', 'has not synced yet' in r, r)
    r = A.run('--waiting'); check('and nobody after accepting', r == 'waiting', r)
    r = A.run('--sync'); check('inviter syncs', r.startswith('sent 1'), r); B.settings(TeamRepo=''); r = B.run('--test-join'); check('joined repository is offered again without an invitation', 'offer 0' in r and 'people Asha' in r and 'received 1' in r, r)
    check('joining sends nothing of the new person', 'ravi' not in sent(repo).lower(), sent(repo)); s = B.settings(); mine = B.q("select project from chats where member='' and title like 'payment%'")[0][0]; check('their own project is matched by itself', s['TeamProject'] == mine, (s, mine))
    r = B.run('--sync'); check('someone who joined sends nothing by syncing', r.startswith('sent 0'), r); B.run('--team-share', mine); r = B.run('--sync'); check('then they share only that project', r.startswith('sent 1'), r); r = A.run('--sync'); check('the inviter gets it, no renaming', 'people ravi' in r and 'received 1' in r and 'elsewhere' not in r, r); check('other chats stay private', len(sent(repo).split()) == 5, sent(repo))
    check('both see one project', A.q('select count(distinct project) from chats')[0][0] == 1 and {p for p, in B.q("select project from chats where member='Asha'")} == {mine})
    r = A.run('--test-invite', shop, 'tara'); check('a third person uses the same repository', len(repos) == 1 and 'tara is invited' in r, r); r = C.run('--test-join'); check('GitHub access alone does not open the chats', 'locked' in r and not C.q("select 1 from chats where member<>''"), r); C.run('--team-code', code); C.settings(TeamRepo='', TeamJoin=False); r = C.run('--test-join'); check('someone without that project gets it under its own name', f'project {shop}' in r and 'received 2' in r, r)
    web = C.q("select project from chats where member=''")[0][0]; C.run('--team-share', web); r = C.run('--sync'); check('a differently named project can be linked', 'sent 1' in r and 'elsewhere' not in r, r); check('received chats move along without doubles', C.q("select count(*),count(distinct project) from chats where member<>''")[0] == (2, 1) and C.q("select project from chats where member='Asha'")[0][0] == web, C.q('select member,project from chats'))
    r = A.run('--sync'); check('and reaches the others', 'tara' in r, r); repos[f]['private'] = False; r = A.run('--test-invite', shop, 'someone'); check('a public repository stops the invitation', 'is public' in r and not invites, r)
    # several teams at once: each has its own people, project and repository
    repos[f]['private'] = True; one = A.settings()['TeamRepo']; r = A.run('--teams', 'new'); check('a new team keeps the old one in the list', r == f'other {shop} {one}' and A.settings()['TeamRepo'] == '', r)
    p = A.dir / 'home/.claude/projects/x/blog.jsonl'; p.write_text(json.dumps(dict(type='user', uuid='bl1', cwd='C:\\code\\blog', timestamp='2026-12-21T10:00:00Z', message=dict(content=[dict(type='text', text='BLOGWORD first post')]))) + '\n', 'utf-8'); A.run('--import')
    D = Person('dev', [('music', 'song', 'ok')]); r = A.run('--test-invite', 'blog', 'dev'); two = A.settings()['TeamRepo']; check('the second team has its own repository', two != one and len(repos) == 2, r)
    code2 = A.run('--team-code'); r = A.run('--sync'); check('and gets only its own project', r.startswith('sent 1') and code2 != code, r); D.run('--test-join'); D.run('--team-code', code2); D.run('--sync'); t = ' '.join(x for x, in D.q("select m.text from msgs m join chats c on c.id=m.chat where c.member<>''")); check('its people never see the other project', 'BLOGWORD' in t and 'Redis' not in t and 'login' not in t, t)
    p.write_text(p.read_text('utf-8') + json.dumps(dict(type='user', uuid='bl2', cwd='C:\\code\\blog', timestamp='2026-12-21T10:05:00Z', message=dict(content=[dict(type='text', text='BLOGNEXT')]))) + '\n', 'utf-8')
    r = A.run('--teams', one); check('the user can go back to the first team', f'open {shop} {one}' in r and f'other blog {two}' in r and A.settings()['TeamProject'] == shop, r); A.run('--import')
    r = A.run('--sync-team', two); check('a team that is not open stays in sync', r.startswith('sent 1'), r); D.run('--sync'); check('with new messages', D.q("select 1 from msgs where text='BLOGNEXT'")); s = A.settings(); check('and the open team is untouched', s['TeamRepo'] == one and s['TeamProject'] == shop and s['Teams'][0]['Last'], s)
    r = B.run('--sync'); check('the first team does not get the second project', not B.q("select 1 from msgs where text like 'BLOG%'"), r); r = A.run('--teams', 'leave', two); check('leaving deletes nothing', two not in r and one in r and sent(two) and A.q("select 1 from msgs where text='BLOGNEXT'"), r)
    # a new project gets its own private repository, and the owner can delete it again
    r = A.run('--test-place', 'garden'); g = 'asha/pebbles-garden'; check('a new project gets a private repository', r == g + ' private True' and repos[g]['private'] and not [i for i in invites if i['full'] == g], r); n = len(repos); A.run('--test-place', 'garden'); check('and only one', len(repos) == n)
    drop.append('next'); r = A.run('--test-place', 'lake'); check('a dropped connection makes no second repository', r == 'asha/pebbles-lake private True' and drop == ['done', False], (r, drop)); drop.clear()
    r = B.run('--test-delete', g); check('only the owner can delete it', 'Only the owner' in r and not tried, r); r = A.run('--test-delete', g); check('when GitHub refuses, the user is sent to its page', r == 'deleted False' and g in repos, r); strict['on'] = False
    repos[g]['description'] = 'My real code'; r = A.run('--test-delete', g); check('a repository Pebbles did not make is never deleted', 'did not make' in r and g in repos and len(tried) == 1, r); repos[g]['description'] = 'Pebbles team chats'; r = A.run('--test-delete', g); check('its own is deleted', r == 'deleted True' and g not in repos, r); r = A.run('--test-delete', g); check('one that is gone already is no problem', r == 'deleted True', r)
    # someone who joined gets chats by themselves, without sending anything
    A.run('--teams', one); E = Person('esha', [('esha-secret', 'ESHASECRET', 'ok')]); A.run('--test-invite', shop, 'esha'); A.run('--sync'); E.run('--test-join'); E.run('--team-code', code); r = E.run('--test-changed', 'receive'); check('a joined team is looked at', r == 'True', r); E.run('--test-receive'); check('chats come without pressing Sync', E.q("select 1 from chats where member='Asha'")); r = E.run('--test-changed', 'receive'); check('and then it rests until there is something new', r == 'False', r)
    q = A.dir / 'home/.claude/projects/x/asha0.jsonl'; q.write_text(q.read_text('utf-8') + json.dumps(dict(type='user', uuid='late1', cwd='C:\\code\\shop-app', timestamp='2026-12-21T12:00:00Z', message=dict(content=[dict(type='text', text='LATEWORD')]))) + '\n', 'utf-8'); A.run('--import'); A.run('--sync'); r = E.run('--test-changed', 'receive'); E.run('--test-receive'); check('new messages follow', r == 'True' and E.q("select 1 from msgs where text='LATEWORD'"), r); check('nothing of the new person was sent', 'esha' not in ' '.join(x for x, in A.q("select member from chats")).lower() and not A.q("select 1 from msgs where text like '%ESHASECRET%'"))
finally:
    def force(f, p, e): os.chmod(p, stat.S_IWRITE); f(p)
    if bad == 0: shutil.rmtree(ROOT, onerror=force)
    else: print('kept', ROOT)
print(f'\n{ok} passed, {bad} failed')
