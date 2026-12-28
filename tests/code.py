"""Code on GitHub from inside Pebbles, and setting up the live server, with made-up accounts on this PC. Run: python tests/code.py <Pebbles.exe>"""
from pathlib import Path
exec(Path(__file__).with_name('invite.py').read_text('utf-8').split('\ntry:\n')[0])
import time
def git(d, *a): return subprocess.run(['git', '-C', str(d), '-c', 'user.name=x', '-c', 'user.email=x@x', *a], capture_output=True, text=True, encoding='utf-8')
lock = threading.Lock(); plain = check
def check(*a):
    with lock: plain(*a)
class Base:
    """One person with a project of their own, so the parts can run at the same time."""
    def __init__(s, name, save=True):
        s.A = Person(name, [('x', 'hi', 'ok')]); s.A.env.update(HOME=str(ROOT), XDG_CONFIG_HOME=str(ROOT)); s.d = ROOT / ('shop-' + name); s.d.mkdir(); s.name = name; s.f = f'{name}/My-Shop-{name}'
        if save: (s.d / 'app.js').write_text('let a = 2\n'); s.go('begin', 'My Shop ' + name); s.go('save')
    def go(s, *a, dir=None): return s.A.run('--test-code', str(dir or s.d), *a)
    @property
    def repo(s): return repos[s.f]['html_url']
    def there(s, b='main', at=None): return git(at or s.repo, 'ls-tree', '-r', '-z', '--name-only', b).stdout.split('\0')
    def clone(s): e = ROOT / ('other-' + s.name); git(ROOT, 'clone', '-q', s.repo, e); return e
def basic():
    b = Base('asha', False); A, d, go, there = b.A, b.d, b.go, b.there
    (d / 'package.json').write_text('{}'); (d / 'app.js').write_text('let a = 1\n'); (d / '.env').write_text('ENVWORD=1'); (d / 'node_modules/big').mkdir(parents=True); (d / 'node_modules/big/x.js').write_text('BIGWORD'); (d / 'dist').mkdir(); (d / 'dist/out.js').write_text('OUT'); KEY = 'ghp_' + 'a1B2' * 9; (d / 'config.js').write_text(f'const t = "{KEY}"\n'); (d / 'नया file.txt').write_text('ok', 'utf-8')
    r = go('see'); check('a plain folder is not on GitHub', r.startswith('repo False'), r); r = go('save'); check('and says so', 'not on GitHub yet' in r, r)
    r = go('begin', 'My Shop asha'); f = b.f; check('one press makes a private repository', r == 'ready' and repos[f]['private'], (r, list(repos))); repo = b.repo
    r = go('see'); check('files with keys are named, large folders are not even looked at', 'config.js holds a key' in r and '.env holds a key' in r and 'node_modules' not in r and 'dist' not in r, r)
    r = go('save'); t = there(); check('code goes out', 'app.js' in t and 'नया file.txt' in t and '.gitignore' in t, (r, t)); check('keys and large folders stay here', not any(x in t for x in ('.env', 'config.js')) and not any('node_modules' in x or 'dist/' in x for x in t), t); check('and it says so', 'saved to GitHub' in r and 'stay' in r, r)
    blob = git(repo, 'log', '-p', '--all', '--text').stdout; check('no key is anywhere in the history', KEY not in blob and 'ENVWORD' not in blob); check('the message names the files', 'Update ' in go('log'), go('log')); check('no private mail address in it', 'asha@users.noreply.github.com' in git(repo, 'log', '--format=%ae').stdout); check('the files are still here', (d / '.env').exists() and (d / 'config.js').exists())
    r = go('save'); check('nothing new, nothing sent', 'Everything is on GitHub already' in r, r); (d / 'app.js').write_text('let a = 2\n'); r = go('save', 'Two is better'); check('own words for a version', 'Two is better' in go('log') and '1 file saved' in r, r)
    go('fine'); go('save'); check('a file goes when the user says so', 'config.js' in there()); (d / 'config.js').write_text(f'const t = "{KEY}x"\n'); check('but only as it was then', 'config.js holds a key' in go('see'), go('see')); (d / 'config.js').write_text('const t = process.env.T\n'); go('save')
def team():
    b = Base('tara'); A, d, go, there = b.A, b.d, b.go, b.there
    # a teammate
    repo = b.repo; e = b.clone(); (e / 'pay.js').write_text('pay()\n'); git(e, 'add', '-A'); git(e, 'commit', '-qm', 'Payment'); git(e, 'push', '-q'); r = go('see'); check('new code of a teammate is noticed', 'behind 1' in r, r); check('and fetched', go('get') == 'True' and (d / 'pay.js').exists())
    (e / 'one.js').write_text('1\n'); git(e, 'add', '-A'); git(e, 'commit', '-qm', 'One'); git(e, 'push', '-q'); (d / 'two.js').write_text('2\n'); r = go('save'); check('both sent at once: both stay', 'saved' in r and {'one.js', 'two.js'} <= set(there()) and (d / 'one.js').exists(), r)
    git(e, 'pull', '-q'); (e / 'app.js').write_text('let a = 77\n'); git(e, 'commit', '-qam', 'Theirs'); git(e, 'push', '-q'); (d / 'app.js').write_text('let a = 88\n'); r = go('save'); check('the same line changed by both: explained', 'both changed app.js' in r, r); check('nothing is overwritten on either side', (d / 'app.js').read_text() == 'let a = 88\n' and git(repo, 'show', 'main:app.js').stdout == 'let a = 77\n'); check('and nothing is left half done', 'stuck \n' in go('see') + '\n' or 'stuck  waste' in go('see'), go('see')); git(d, 'merge', '-q', '-X', 'ours', 'origin/main', '-m', 'both'); go('save')
def branches():
    b = Base('bela'); A, d, go, there = b.A, b.d, b.go, b.there
    # branches
    r = go('go', 'new header'); check('a new branch', r == 'ok' and 'branch new-header' in go('see'), r); (d / 'head.js').write_text('h\n'); go('save'); check('saves there, not on main', 'head.js' in there('new-header') and 'head.js' not in there()); check('and back', go('go', 'main') == 'ok' and not (d / 'head.js').exists()); check('odd names are refused', 'does not work' in go('go', '--force'), go('go', '--force'))
def itself():
    b = Base('isha'); A, d, go, there = b.A, b.d, b.go, b.there
    # by itself
    (d / 'auto.js').write_text('1\n'); check('waits while files are being written', go('turn', '60', '0') == 'nothing' and 'auto.js' not in there()); check('not more often than set', go('turn', '0', '600') == 'nothing'); r = go('turn', '0', '0'); check('then saves', 'saved' in r and 'auto.js' in there(), r)
    e = b.clone(); git(e, 'pull', '-q'); (e / 'late.js').write_text('1\n'); git(e, 'add', '-A'); git(e, 'commit', '-qm', 'Late'); git(e, 'push', '-q'); r = go('turn', '0', '600'); check('gets the team\'s code by itself', 'New code' in r and (d / 'late.js').exists(), r); check('then rests', go('turn', '0', '0') == 'nothing'); (d / 'netlify.toml').write_text(''); check('a project that publishes a website is recognised', go('site') == 'Netlify')
    git(d, 'switch', '-q', '--detach'); (d / 'z.js').write_text('1'); check('on no branch it does nothing', go('turn', '0', '0') == 'nothing' and 'no branch' in go('save')); git(d, 'switch', '-q', 'main')
def old():
    b = Base('omi'); A, d, go, there = b.A, b.d, b.go, b.there
    # a project that already sent its node_modules
    h = ROOT / 'old'; h.mkdir(); git(h, 'init', '-q', '-b', 'main'); (h / 'node_modules/a').mkdir(parents=True); (h / 'node_modules/a/i.js').write_text('1'); (h / 'i.js').write_text('1'); git(h, 'add', '-A'); git(h, 'commit', '-qm', 'all'); r = go('see', dir=h); check('node_modules already in Git is pointed out', 'waste node_modules' in r, r)
    go('begin', 'old', dir=h); go('drop', dir=h); r = go('save', dir=h); t = there(at=repos['omi/old']['html_url']); check('and taken out, but kept here', 'i.js' in t and not any('node_modules' in x for x in t) and (h / 'node_modules/a/i.js').exists(), (r, t))
    big = d / 'film.bin'; big.write_bytes(b'0'); os.truncate(big, 101 << 20); check('files GitHub refuses are held back before sending', 'film.bin is larger than GitHub allows' in go('see'), go('see')); go('fine'); go('save'); check('also when told to send them', 'film.bin' not in there())
def cloud():
    b = Base('chitra', False); A, d, go, there = b.A, b.d, b.go, b.there
    # Cloudflare, with a stand-in for its tool
    fake = ROOT / 'tool.py'; fake.write_text('''import json, os, sys, pathlib
a = sys.argv[1:]; home = pathlib.Path(os.environ['XDG_CONFIG_HOME']); mode = pathlib.Path(__file__).with_name('mode').read_text()
if a[0] == 'login':
    if mode == 'closed': sys.exit(1)
    home.mkdir(parents=True, exist_ok=True); (home / 'token').write_text('t')
if a[0] == 'whoami': print(json.dumps(dict(loggedIn=(home / 'token').exists(), accounts=[dict(id='acc1', name='Asha account', type='standard')])))
if a[0] == 'deploy':
    c = json.loads((pathlib.Path(a[a.index('--cwd') + 1]) / 'wrangler.json').read_text()); pathlib.Path(__file__).with_name('deployed').write_text(json.dumps(c))
    if mode == 'noname': print('You need to register a workers.dev subdomain', file=sys.stderr); sys.exit(1)
    print('Deployed pebbles-relay triggers\\n  https://pebbles-relay.asha-1.workers.dev')
''', 'utf-8'); mode = lambda m: (ROOT / 'mode').write_text(m); A.env['PEBBLES_TEST_CLOUD'] = str(fake); login = A.dir / 'data/cloud/login'
    mode('closed'); r = A.run('--test-cloud'); check('a closed sign-in is explained', 'did not finish' in r and A.settings().get('LiveServer', '') == '', r); mode('noname'); r = A.run('--test-cloud'); check('a new account is told what to do', 'workers.dev name once' in r and 'onboarding' in r, r); check('the sign-in is not kept', not login.exists())
    mode('ok'); r = A.run('--test-cloud'); s = A.settings()['LiveServer']; check('one press sets up the live server', 'ready in Asha account' in r and s.startswith('https://pebbles-relay.asha-1.workers.dev#') and len(s.split('#')[1]) == 64, (r, s)); c = json.loads((ROOT / 'deployed').read_text()); import hashlib; check('Cloudflare gets only a fingerprint of the word', c['vars']['GATE'] == hashlib.sha256(s.split('#')[1].encode()).hexdigest() and c['account_id'] == 'acc1', c); check('Pebbles keeps no access to the account', not login.exists())
def tool():
    A = Person('nila', [('x', 'hi', 'ok')]); A.wait = 400; r = A.run('--test-cloud', 'real'); check("Cloudflare's real tool works with our server", r.endswith('True'), r)
def bare():
    A = Person('noor', [('x', 'hi', 'ok')]); A.wait = 400; A.env['PATH'] = os.pathsep.join(p for p in os.environ['PATH'].split(os.pathsep) if not (Path(p) / 'node.exe').exists()); r = A.run('--test-cloud', 'real'); check('also on a PC without Node', r.endswith('True') and 'own Node' in r, r[-400:])
broke = []
def part(f):
    try: f()
    except Exception: import traceback; broke.append(traceback.format_exc())
try:
    ts = [threading.Thread(target=part, args=(f,)) for f in (basic, team, branches, itself, old, cloud, tool, bare)]; [t.start() for t in ts]; [t.join() for t in ts]; check('every part ran to its end', not broke, broke)
finally:
    def force(f, p, e): os.chmod(p, stat.S_IWRITE); f(p)
    if bad == 0: shutil.rmtree(ROOT, onerror=force)
    else: print('kept', ROOT)
print(f'\n{ok} passed, {bad} failed')
