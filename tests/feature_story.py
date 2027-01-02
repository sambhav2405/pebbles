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
    def call(app, name='feature_history', **k):
        r = subprocess.run([EXE, '--mcp', '--app', app], env=env, input=(json.dumps(dict(jsonrpc='2.0', id=1, method='tools/call', params=dict(name=name, arguments=k))) + '\n').encode(), capture_output=True, timeout=100); return json.loads(r.stdout.decode('utf-8'))['result']['content'][0]['text']
    for q in [q for q in qs if q['path'].endswith('login.js')]:
        t = call('open', feature=q['q'], project='fitlog'); check(f"{q['lang']}: every change, what was said and the code", all(c in t for c in q['commits']) and all(s[:40] in t for s in q['said']) and 'app/login.js' in t, t)
    t = call('open', feature='Fitlog weekly chart we made before'); check('the project is recognised from the words', 'Project fitlog' in t and 'drawChart' in t, t); lines = [l[:10] for l in t.split('Old to new:')[1].splitlines() if l[:2] == '20']; check('from old to new', lines == sorted(lines) and len(lines) >= 4, t)
    t = call('open', feature='coupon', project='fitlog', max_chars=1200); check('stays inside the size that was asked for', len(t) <= 1300, len(t)); t = call('open', feature='zeppelin', project='fitlog'); check('a feature that is not there says so', 'Nothing about' in t, t)
    t = call('study-only', feature='login', project='fitlog'); check('an app without the technical part gets nothing', 'login.js' not in t and 'technical part' in t, t)
    # polling/notif stem matching, cross-project repo-linked chats, Antigravity brain/*.md + view_file steps
    (code / 'app/notif.js').write_text('function pollNotif(){\n  return 1;\n}\n', 'utf-8')
    feature.git(code, 'add', '-A'); feature.git(code, 'commit', '-qm', 'Add real-time poll and notif'); nh = feature.git(code, 'rev-parse', '--short=7', 'HEAD')
    run('--test-codemap', code)
    t = call('open', feature='realtime polling notifications', project='fitlog'); check('stemming matches poll/notif commits', nh in t, t)
    other = W / 'small/other-app'; other.mkdir(parents=True); feature.git(other, 'init', '-q', '-b', 'main')
    (other / 'scan.js').write_text('function qrScan(){\n  return 42;\n}\n', 'utf-8')
    feature.git(other, 'add', '-A'); feature.git(other, 'commit', '-qm', 'Add QR scanner UI'); qh = feature.git(other, 'rev-parse', '--short=7', 'HEAD')
    sf = W / 'fitlog/home/.claude/projects/small/11111111-1111-4111-a111-111111111111.jsonl'; sf.parent.mkdir(parents=True, exist_ok=True)
    sf.write_text(json.dumps(dict(type='user', uuid='sm1', sessionId='11111111-1111-4111-a111-111111111111', cwd=str(other), timestamp=feature.dt.datetime.now(feature.dt.timezone.utc).strftime('%Y-%m-%dT%H:%M:%SZ'), message=dict(role='user', content=[dict(type='text', text='Build the QR scanner UI in Small Apps')])) ) + '\n', 'utf-8')
    ag_dir = W / 'fitlog/home/.gemini/antigravity/brain/22222222-2222-4222-a222-222222222222'; (ag_dir / '.system_generated/logs').mkdir(parents=True)
    (ag_dir / 'task.md').write_text('# Checklist\n- Verify UNIQUE_CONST_XYZ in consts.dart\n', 'utf-8')
    now_iso = feature.dt.datetime.now(feature.dt.timezone.utc).strftime('%Y-%m-%dT%H:%M:%SZ')
    (ag_dir / '.system_generated/logs/transcript_full.jsonl').write_text('\n'.join([
        json.dumps(dict(step_index=1, type='USER_INPUT', source='USER_EXPLICIT', created_at=now_iso, content='Fix fitlog app')),
        json.dumps(dict(step_index=2, type='PLANNER_RESPONSE', source='MODEL', created_at=now_iso, content='Checking consts in the app.', tool_calls=[dict(name='view_file', args=dict(AbsolutePath=str(code / 'app/consts.js'), StartLine=1, EndLine=20))]))]) + '\n', 'utf-8')
    run('--import'); run('--test-codemap', other)
    t = call('open', feature='QR scanner', project='other-app'); check('cross-project cwd/repo links chat into feature_history', qh in t and 'from chat' in t, t)
    t1 = call('open', 'find_evidence', query='UNIQUE_CONST_XYZ'); t2 = call('open', 'find_evidence', query='app/consts.js'); t3 = call('study-only', 'find_evidence', query='app/consts.js')
    check('Antigravity brain task.md and view_file step searchable, respecting permissions', 'UNIQUE_CONST_XYZ' in t1 and 'consts.js' in t2 and 'consts.js' not in t3, (t1, t2, t3))
    sc_txt = call('open', 'search_chats', query='QR scanner', scope='all')
    import re as _re; cid_m = _re.search(r'\[([^\]]+)\]', sc_txt)
    if cid_m:
        dig = call('open', 'read_chat', chat_id=cid_m.group(1), concise=True)
        check('Ponytail read_chat concise digest mode works', 'Ponytail digest' in dig and 'Key turns' in dig, dig)
    else:
        check('Ponytail read_chat concise digest mode works', False, sc_txt)
finally:
    import shutil, stat
    shutil.rmtree(W, onexc=lambda f, p, e: (os.chmod(p, stat.S_IWRITE), f(p)))
print(f'{ok} passed, {bad} failed'); sys.exit(bad > 0)
