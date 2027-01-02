"""One chat about two apps: does each question get only the part of its own app?   python tests/two_apps.py <Pebbles.exe>"""
import json, os, subprocess, sys, tempfile
from pathlib import Path
EXE = str(Path(sys.argv[1]).resolve()); ok = bad = 0
def check(n, g, i=''):
    global ok, bad; ok += bool(g); bad += not g; print(('PASS ' if g else 'FAIL ') + n + ('' if g else f'   -> {str(i)[:1800]}'), flush=True)
with tempfile.TemporaryDirectory(dir=Path.home(), prefix='pebbles-two-', ignore_cleanup_errors=True) as td:
    W = Path(td); H = W / 'home'; code = W / 'code'; env = dict(os.environ, PEBBLES_HOME=str(H), PEBBLES_DATA=str(W / 'data')); env.pop('PEBBLES_MODEL', None)
    for p in ('music-player', 'billing-desk'):
        (code / p).mkdir(parents=True); (code / p / 'notify.py').write_text('def send_notification(user):\n    return user\n'); g = lambda *a: subprocess.run(['git', '-C', str(code / p), '-c', 'user.name=t', '-c', 'user.email=t@example.com', *a], capture_output=True, check=True); g('init', '-q'); g('add', '.'); g('commit', '-qm', 'Start')
    n = 0
    def chat(name, cwd, turns, day):
        global n; f = H / f'.claude/projects/x/{name}.jsonl'; f.parent.mkdir(parents=True, exist_ok=True); L = []
        for m, (role, text, edit) in enumerate(turns):
            n += 1; c = [dict(type='text', text=text)]
            if edit: c.append(dict(type='tool_use', id=f't{n}', name='Edit', input=dict(file_path=str(code / edit[0]), old_string='return user', new_string=edit[1])))
            L.append(json.dumps(dict(type=role, uuid=f'u{n}', cwd=str(cwd), timestamp=f'2026-12-{day:02d}T10:{m:02d}:00Z', message=dict(role=role, content=c))))
        f.write_text('\n'.join(L) + '\n', 'utf-8')
    chat('a', code / 'music-player', [('user', 'Start the music-player app with a playlist page.', None), ('assistant', 'The playlist page of music-player is ready.', None)], 1)
    chat('b', code / 'billing-desk', [('user', 'Start the billing-desk app with an invoice page.', None), ('assistant', 'The invoice page of billing-desk is ready.', None)], 2)
    chat('mix', code / 'music-player', [
        ('user', 'In music-player change the notification: show the cover of the song.', None), ('assistant', 'Done. The notification now shows the album cover, marker VIOLET.', ('music-player/notify.py', 'return cover(user)  # VIOLET')),
        ('user', 'Make it quieter too, like billing-desk does.', None), ('assistant', 'The notification has no sound at night now, marker INDIGO.', ('music-player/notify.py', 'return quiet(user)  # INDIGO')),
        ('user', 'Now the other app, billing-desk: its notification should come three days before an invoice is due.', None), ('assistant', 'Done. The reminder goes out three days before the due date, marker SAFFRON.', ('billing-desk/notify.py', 'return due(user)  # SAFFRON')),
        ('user', 'And only by mail, not as a popup.', None), ('assistant', 'The notification goes out by mail only, marker COPPER.', ('billing-desk/notify.py', 'return mail(user)  # COPPER')),
        ('user', 'Back to music-player, the notification needs a skip button.', None), ('assistant', 'Added a skip button to the notification, marker CRIMSON.', ('music-player/notify.py', 'return skip(user)  # CRIMSON'))], 3)
    r = subprocess.run([EXE, '--import'], env=env, capture_output=True, timeout=100); print(r.stdout.decode()[-200:].strip()); 
    subprocess.run([EXE, '--scan-projects', str(code)], env=env, capture_output=True, timeout=100)
    def call(t, **k):
        x = subprocess.run([EXE, '--mcp', '--app', 'x'], env=env, input=(json.dumps(dict(jsonrpc='2.0', id=1, method='tools/call', params=dict(name=t, arguments=k))) + '\n').encode(), capture_output=True, timeout=100); return json.loads(x.stdout.decode('utf-8').splitlines()[0])['result']['content'][0]['text']
    sp = call('scan_projects'); check('scan_projects stays inside isolated test home', 'Found 2 projects' in sp and 'music-player' in sp and 'billing-desk' in sp, sp)
    M, B = ('VIOLET', 'INDIGO', 'CRIMSON'), ('SAFFRON', 'COPPER')
    for tool, args in (('find_evidence', lambda p: dict(query='what was changed in the notification', project=p)), ('find_evidence', lambda p: dict(query=f'what was changed in the notification of {p}')), ('search_chats', lambda p: dict(query='notification', project=p)), ('feature_history', lambda p: dict(feature='notification', project=p)), ('get_project_context', lambda p: dict(project=p))):
        for p, mine, other in (('music-player', M, B), ('billing-desk', B, M)):
            a = args(p); t = call(tool, **a); got = [x for x in mine if x in t or x == 'SAFFRON' and 'three days' in t]; wrong = [x for x in other if x in t]; lab = f"{tool}{'' if 'project' in a else ' without a project'}, {p}"
            if tool in ('search_chats', 'get_project_context'): check(f'{lab}: nothing of the other app', not wrong, t); print('     got', got)
            else: check(f'{lab}: its own part {len(got)}/{len(mine)}, of the other app {len(wrong)}', len(got) == len(mine) and not wrong, t)
print(f'{ok} passed, {bad} failed'); sys.exit(bad > 0)
