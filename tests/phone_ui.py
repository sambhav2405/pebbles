"""Whose PC may get the chats of a phone? Real taps on an EMULATOR, never on a phone in use.   python tests/phone_ui.py <adb> <apk>"""
import hashlib, re, subprocess, sys, tempfile, time
from pathlib import Path
A, APK = sys.argv[1:3]; PKG = 'app.pebbles.usbinbox'; D = f'/sdcard/Android/data/{PKG}/files'; ok = bad = 0
def adb(*a): return subprocess.run([A, *a], capture_output=True, timeout=90).stdout.decode('utf-8', 'replace')
def sh(c): return adb('shell', c)
if 'emulator' not in adb('devices') or sh('getprop ro.kernel.qemu').strip() != '1' and 'sdk' not in sh('getprop ro.product.model'): sys.exit('Only for an emulator.')
def check(n, g, i=''):
    global ok, bad; ok += bool(g); bad += not g; print(('PASS ' if g else 'FAIL ') + n + ('' if g else f'   -> {str(i)[:1500]}'), flush=True)
def see():
    for _ in range(6):
        r = sh('uiautomator dump /data/local/tmp/u.xml >/dev/null 2>&1; cat /data/local/tmp/u.xml; rm -f /data/local/tmp/u.xml')
        if '<node' in r: break
        time.sleep(1)
    g = lambda n, k: (re.search(rf' {k}="([^"]*)"', n) or [0, ''])[1]
    return [(g(n, 'text'), [int(v) for v in re.findall(r'\d+', g(n, 'bounds'))]) for n in re.findall(r'<node[^>]*>', r)]
def text(): return ' | '.join(t for t, _ in see() if t)
def wait(t, s=20):
    end = time.time() + s
    while time.time() < end:
        x = text()
        if t.lower() in x.lower(): return x
        time.sleep(.5)
    return ''
def tap(t):
    for x, b in see():
        if x.lower() == t.lower(): sh(f'input tap {(b[0] + b[2]) // 2} {(b[1] + b[3]) // 2}'); time.sleep(1.5); return True
    print('   no button', t, '|', text()[:600]); return False
def key(p):
    subprocess.run(f'openssl genrsa 3072 2>/dev/null | openssl rsa -pubout -outform DER -out {p} 2>/dev/null', shell=True, check=True); n = int.from_bytes(hashlib.sha256(p.read_bytes()).digest()[:8], 'big') & (2 ** 63 - 1); c = f'{n % 10 ** 8:08d}'; return c[:4] + ' ' + c[4:]
def offer(p): sh('input keyevent 3'); adb('push', str(p), D + '/pending_receiver.der'); time.sleep(1); sh(f'am start -n {PKG}/.Inbox'); time.sleep(3)
def files(): return sh(f'ls {D}').split()
with tempfile.TemporaryDirectory() as t:
    mine, other = Path(t) / 'mine.der', Path(t) / 'other.der'; c1, c2 = key(mine), key(other)
    adb('install', '-r', APK); sh(f'pm grant {PKG} android.permission.POST_NOTIFICATIONS'); sh('input keyevent 82'); sh(f'am start -n {PKG}/.Inbox'); check('the app starts', wait('Pair PC', 60), text())
    offer(mine); tap('Confirm PC'); check('the phone shows the code of the PC', c1 in wait('Code:'), (c1, text())); tap('Pair'); time.sleep(1); check('without a screen lock nothing is paired', 'pending_receiver.der' in files() and not [f for f in files() if f.endswith('.pbu')], files())
    sh('locksettings set-pin 1234'); offer(mine); tap('Confirm PC'); tap('Pair'); check('the phone asks for its screen lock', wait('Pair this PC'), text()); sh('input text 1234'); sh('input keyevent 66'); check('then the PC is paired', wait('PC paired'), text()); check('and the key is saved', 'pending_receiver.der' not in files() and any(f.endswith('.pbu') for f in files()), files())
    offer(other); tap('Confirm PC'); x = wait('different PC'); check('a different PC is named as one, with its own code', c2 in x and c1 not in x, x or text()); tap('Pair'); time.sleep(1); sh('input keyevent 4'); time.sleep(1); sh('input keyevent 4'); sh(f'am start -n {PKG}/.Inbox'); time.sleep(2)
    check('without the screen lock it gets nothing', 'pending_receiver.der' in files(), files()); tap('Confirm PC'); tap('Do not pair'); check('it can be refused', 'pending_receiver.der' not in files(), files()); tap('PC paired'); check('my own PC is still the one', c1 in wait('Code of your PC'), text())
    tap('Remove this PC'); check('my PC can be removed', wait('Pair PC'), text())
print(f'{ok} passed, {bad} failed'); sys.exit(bad > 0)
