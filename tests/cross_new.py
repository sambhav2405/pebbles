"""macOS and Linux: locked personal chats, the tool for the live server, the shortcut, a second start and updates.   python tests/cross_new.py <pebbles or Pebbles.app>"""
import functools, hashlib, http.server, os, platform, shutil, subprocess, sys, tempfile, threading, time
from pathlib import Path
SRC = Path(sys.argv[1]).resolve(); APP = SRC.suffix == '.app'; EXE = str(SRC / 'Contents/MacOS/pebbles' if APP else SRC); ok = bad = 0
def check(n, g, i=''):
    global ok, bad; ok += bool(g); bad += not g; print(('PASS ' if g else 'FAIL ') + n + ('' if g else f'   -> {str(i)[:1500]}'), flush=True)
def until(f, s=60):
    end = time.time() + s
    while time.time() < end:
        if f(): return True
        time.sleep(.3)
    return False
def has(p, t): return p.exists() and t in p.read_text()
with tempfile.TemporaryDirectory(ignore_cleanup_errors=True) as td:
    W = Path(td); subprocess.run([sys.executable, str(Path(__file__).with_name('demo_data.py')), td], check=True)
    def env(n, **k): (W / n).mkdir(exist_ok=True); return dict(os.environ, PEBBLES_HOME=str(W / 'home'), PEBBLES_DATA=str(W / n / 'data'), **k)
    def run(e, *a, exe=EXE, t=280): r = subprocess.run([exe, *a], env=e, capture_output=True, timeout=t); return r.stdout.decode('utf-8', 'replace') + r.stderr.decode('utf-8', 'replace')[-900:]
    o = run(env('usb'), '--test-usb'); check('a personal chat from a phone is locked', 'PASS' in o, o)
    e = env('b'); run(e, '--import'); a, b = run(e, '--backup'), run(e, '--backup'); check('the same backup is not kept twice', a == b and len(list((W / 'b/data/backups').glob('*.db'))) == 1, (a, b))
    o = run(env('cloud'), '--test-cloud', 'x'); check("Cloudflare's tool arrives and prepares the live server", 'own Node' in o and 'True' in o, o)
    # shortcut and second start
    s = W / 'keys'; s.mkdir(); e = env('key', PEBBLES_SHOTS=str(s), PEBBLES_KEY='1'); run(e, '--import'); p = subprocess.Popen([EXE], env=e); hits = s / 'key-hits.txt'
    check('the shortcut is set', until(lambda: has(s / 'key-ready.txt', 'set')) and (s / 'key-ready.txt').read_text() == 'set', [x.name for x in s.iterdir()]); time.sleep(1)
    run(e, '--read-now'); check('a desktop shortcut reaches the open window', until(lambda: has(hits, '1'), 8), hits.exists() and hits.read_text())
    t = time.time(); r = subprocess.run([EXE], env=e, timeout=30); check('a second start gives way to the open window', r.returncode == 0 and p.poll() is None and until(lambda: not (W / 'key/data/window.word').exists(), 5), time.time() - t)
    if sys.platform == 'darwin': r = subprocess.run(['osascript', '-e', 'tell application "System Events" to key code 35 using {control down, option down}'], capture_output=True, timeout=30); pressed = r.returncode == 0
    else: subprocess.run(['xdotool', 'key', 'ctrl+alt+p'], check=True); pressed = True
    if pressed: check('pressing the keys works from anywhere', until(lambda: has(hits, '2'), 8), hits.read_text())
    else: print('SKIP pressing the keys: this Mac does not let a test press keys', r.stderr[-200:])
    (s / 'key-done.txt').write_text(''); p.wait(20)
    # updates: a made-up newer version from this computer
    www = W / 'www'; www.mkdir(); srv = http.server.ThreadingHTTPServer(('127.0.0.1', 0), functools.partial(http.server.SimpleHTTPRequestHandler, directory=str(www)));
    threading.Thread(target=srv.serve_forever, daemon=True).start(); inst = W / 'inst'; inst.mkdir(); new = W / 'new'; new.mkdir()
    if APP:
        name = 'Pebbles-Mac.dmg' if platform.machine() == 'arm64' else 'Pebbles-Mac-Intel.dmg'; here = inst / 'Pebbles.app'; shutil.copytree(SRC, here, symlinks=True); shutil.copytree(SRC, new / 'Pebbles.app', symlinks=True); (new / 'Pebbles.app/Contents/Resources/new.txt').write_text('new'); mark = here / 'Contents/Resources/new.txt'; exe = str(here / 'Contents/MacOS/pebbles')
        subprocess.run(['codesign', '--force', '--deep', '-s', '-', str(new / 'Pebbles.app')], check=True); pack = lambda: any(subprocess.run(['hdiutil', 'create', '-volname', 'P', '-srcfolder', str(new), '-ov', '-format', 'UDZO', str(www / name)]).returncode == 0 or time.sleep(5) for _ in range(4))
    else:
        name = 'Pebbles-Linux.tar.gz'; here = inst / 'pebbles'; shutil.copytree(SRC.parent, here); shutil.copytree(SRC.parent, new / 'pebbles'); (new / 'pebbles/new.txt').write_text('new'); mark = here / 'new.txt'; exe = str(here / 'pebbles'); pack = lambda: subprocess.run(['tar', 'czf', str(www / name), '-C', str(new), 'pebbles'], check=True)
    def publish(): (www / 'SHA256SUMS.txt').write_text(hashlib.sha256((www / name).read_bytes()).hexdigest() + '  ' + name + '\n')
    s = W / 'shots'; s.mkdir(); e = env('up', PEBBLES_SHOTS=str(s), PEBBLES_TEST_UPDATE=f'http://127.0.0.1:{srv.server_port}'); run(e, '--import'); first = lambda: (s / 'cross-chats.png').exists()
    (www / name).write_bytes(b'not a package' * 99); publish(); f = run(e, '--update-get', '99.0.0', exe=exe).strip().splitlines()[0]; run(e, '--update-run', f, exe=exe)
    check('a broken package leaves the old version, which opens again', until(first, 90) and Path(exe).exists() and not mark.exists(), (f, (W / 'up/data/update.log').read_text()[-700:])); until(lambda: (s / 'cross-vault-open.png').exists() or (s / 'cross-failed.txt').exists(), 90); time.sleep(4); [x.unlink() for x in s.iterdir()]
    (www / name).write_bytes(b'changed'); o = run(e, '--update-get', '99.0.0', exe=exe); check('a changed download is refused', o.startswith('no:'), o)
    pack(); publish(); f = run(e, '--update-get', '99.0.0', exe=exe).strip().splitlines()[0]; run(e, '--update-run', f, exe=exe)
    check('the new version takes the place of the old one and opens', until(lambda: mark.exists() and first(), 120), (f, (W / 'up/data/update.log').read_text()[-900:])); check('nothing is left over', until(lambda: [x.name for x in inst.iterdir()] == [here.name] and not Path(f).exists(), 15), [x.name for x in inst.iterdir()]); until(lambda: (s / 'cross-vault-open.png').exists(), 60); time.sleep(3)
print(f'{ok} passed, {bad} failed'); sys.exit(bad > 0)
