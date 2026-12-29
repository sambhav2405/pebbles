"""The history of one feature: found from everyday words, across chats and Git, and never past the permissions of an app."""
import json, os, subprocess, sys
from pathlib import Path
sys.path.insert(0, str(Path(__file__).parent / 'bench')); import feature
EXE = str(Path(sys.argv[1]).resolve()); bad = ok = 0
def check(n, g, i=''):
    global bad, ok; ok += bool(g); bad += not g; print(('PASS ' if g else 'FAIL ') + n + ('' if g else f'   -> {str(i)[:1500]}'), flush=True)
# Pebbles does not treat folders in Temp as projects, so the made-up one stands next to the tests
W = Path(__file__).resolve().parent.parent / 'obj' / f'feature-{os.getpid()}'
try:
    qs = feature.make(W, 'fitlog'); code = W / 'fitlog/code/fitlog'; env = dict(os.environ, PEBBLES_HOME=str(W / 'fitlog/home'), PEBBLES_DATA=str(W / 'data'))
    run = lambda *a: subprocess.run([EXE, *map(str, a)], env=env, capture_output=True, timeout=100).stdout.decode('utf-8')
    run('--import'); run('--test-access', 'open', 'technical'); run('--test-access', 'study-only', 'study'); run('--test-codemap', code)
    def call(app, **k):
        r = subprocess.run([EXE, '--mcp', '--app', app], env=env, input=(json.dumps(dict(jsonrpc='2.0', id=1, method='tools/call', params=dict(name='feature_history', arguments=k))) + '\n').encode(), capture_output=True, timeout=100); return json.loads(r.stdout.decode('utf-8'))['result']['content'][0]['text']
    for q in [q for q in qs if q['path'].endswith('login.js')]:
        t = call('open', feature=q['q'], project='fitlog'); check(f"{q['lang']}: every change, what was said and the code", all(c in t for c in q['commits']) and all(s[:40] in t for s in q['said']) and 'app/login.js' in t, t)
    t = call('open', feature='Fitlog weekly chart we made before'); check('the project is recognised from the words', 'Project fitlog' in t and 'drawChart' in t, t); lines = [l[:10] for l in t.split('Old to new:')[1].splitlines() if l[:2] == '20']; check('from old to new', lines == sorted(lines) and len(lines) >= 4, t)
    t = call('open', feature='coupon', project='fitlog', max_chars=1200); check('stays inside the size that was asked for', len(t) <= 1300, len(t)); t = call('open', feature='zeppelin', project='fitlog'); check('a feature that is not there says so', 'Nothing about' in t, t)
    t = call('study-only', feature='login', project='fitlog'); check('an app without the technical part gets nothing', 'login.js' not in t and 'technical part' in t, t)
finally:
    import shutil, stat
    shutil.rmtree(W, onexc=lambda f, p, e: (os.chmod(p, stat.S_IWRITE), f(p)))
print(f'{ok} passed, {bad} failed'); sys.exit(bad > 0)
