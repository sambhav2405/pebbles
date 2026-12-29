"""Pebbles for macOS and Linux: finds the chats, answers an AI app, keeps its permissions and draws its window.   python tests/cross.py <pebbles> [folder for pictures]"""
import json, os, stat, subprocess, sys, tempfile
from pathlib import Path
EXE = str(Path(sys.argv[1]).resolve()); ok = bad = 0
def check(n, g, i=''):
    global ok, bad; ok += bool(g); bad += not g; print(('PASS ' if g else 'FAIL ') + n + ('' if g else f'   -> {str(i)[:900]}'), flush=True)
with tempfile.TemporaryDirectory(ignore_cleanup_errors=True) as td:
    W = Path(td); shots = Path(sys.argv[2]).resolve() if len(sys.argv) > 2 else W / 'shots'; shots.mkdir(parents=True, exist_ok=True)
    subprocess.run([sys.executable, str(Path(__file__).with_name('demo_data.py')), td], check=True); env = dict(os.environ, PEBBLES_HOME=str(W / 'home'), PEBBLES_DATA=str(W / 'data'), PEBBLES_SHOTS=str(shots))
    run = lambda *a: subprocess.run([EXE, *a], env=env, capture_output=True, timeout=100)
    r = run('--import'); check('chats of Claude Code and Codex are found', b'messages 24' in r.stdout, (r.stdout, r.stderr))
    def rpc(app, *m): x = subprocess.run([EXE, '--mcp', '--app', app], env=env, input=''.join(json.dumps(dict(jsonrpc='2.0', id=i, method=a, params=b)) + '\n' for i, (a, b) in enumerate(m)).encode(), capture_output=True, timeout=60); return [json.loads(l)['result'] for l in x.stdout.decode('utf-8').splitlines()]
    call = lambda app, t, **k: rpc(app, ('tools/call', dict(name=t, arguments=k)))[0]['content'][0]['text']
    check('an AI app sees the tools', 'feature_history' in str(rpc('x', ('tools/list', {})))); t = call('x', 'find_evidence', query='how do customers sign in without a password', scope='all'); check('an answer in English', 'one-time code' in t, t); t = call('x', 'search_chats', query='भुगतान रसीद', scope='all'); check('a search in Hindi', 'भुगतान' in t, t)
    run('--test-access', 'closed', 'study'); t = call('closed', 'find_evidence', query='one-time code', scope='all'); check('an app without the technical part gets nothing', 'Sessions live in Redis' not in t, t)
    k = W / 'data/user.key'; check('the key file is only for this user', k.exists() and (os.name == 'nt' or stat.S_IMODE(k.stat().st_mode) == 0o600)); check('permissions are not readable as text', b'closed' not in (W / 'data/access.dat').read_bytes())
    r = run('--connect', 'Claude Code'); j = json.loads((W / 'home/.claude.json').read_text('utf-8')); check('Claude Code is connected to this program', 'pebbles' in j['mcpServers']['pebbles-ai-brain']['command'].lower(), j)
    v = lambda *a: run('--test-vault', *a).stdout.decode().splitlines()[:3]; f = W / 'data/vault.dat'
    a = v('made-up password 1', 'test key', 'made-up-value-77'); check('the vault keeps a key', a[:1] == ['open True'] and 'test key' in a[1], a); check('the vault file is not readable', f.exists() and b'made-up-value' not in f.read_bytes() and (os.name == 'nt' or stat.S_IMODE(f.stat().st_mode) == 0o600))
    a = v('another password 22'); check('a wrong password opens nothing', a[0] == 'open False' and 'test key' not in ''.join(a), a); a = v('made-up password 1'); check('the right one opens it, and locking closes it', a[0] == 'open True' and 'test key' in a[1] and a[2] == 'locked 0', a)
    r = run(); p = sorted(x.name[6:-4] for x in shots.glob('cross-*.png')); want = 'about answer ask chats guide map password projects settings-accounts settings-apps settings-browser settings-local settings-privacy settings-this team vault vault-open'.split(); check('the window opens and shows every page', p == want and min((shots / f'cross-{x}.png').stat().st_size for x in p) > 5000, (p, r.returncode, r.stderr[-700:], [x.read_text('utf-8')[:700] for x in shots.glob('*failed.txt')]))
c = subprocess.run([sys.executable, str(Path(__file__).parents[1] / 'cross/port.py'), '--check'], capture_output=True); check('the window is made from the newest Windows pages', c.returncode == 0, c.stdout[-300:])
print(f'{ok} passed, {bad} failed'); sys.exit(bad > 0)
