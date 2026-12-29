"""One chat from the phone's screen, from Share and from the browser, with made-up texts. Run: python tests/phone.py <Pebbles.exe>"""
import json, os, sqlite3, struct, subprocess, sys, tempfile
from pathlib import Path
sys.stdout.reconfigure(encoding='utf-8'); EXE = str(Path(sys.argv[1]).resolve()); ok = bad = 0
ORIGIN = 'chrome-extension://ojhkafjjnkgdiodkgkeapoiplcdcjfgf/'
class Box:
    def __init__(s):
        s.t = tempfile.TemporaryDirectory(prefix='pebbles-phone-', ignore_cleanup_errors=True); r = Path(s.t.name); (r / 'home').mkdir(); s.d = r / 'data'; s.d.mkdir(); s.env = {**os.environ, 'PEBBLES_HOME': str(r / 'home'), 'PEBBLES_DATA': str(s.d), 'PEBBLES_TEST_OLLAMA': 'http://127.0.0.1:9'}
    def run(s, *a, inp=None):
        r = subprocess.run([EXE, *map(str, a)], env=s.env, input=inp, capture_output=True, timeout=60); assert r.returncode == 0, (r.stdout + r.stderr)[-800:]; return r.stdout
    def phone(s, *l): (s.d / 'p.json').write_text(json.dumps(l, ensure_ascii=False), encoding='utf-8'); return s.run('--test-phone', s.d / 'p.json').decode('utf-8').split()
    def web(s, id, *m, source='Gemini'): b = json.dumps(dict(kind='chat', source=source, id=id, whole=False, messages=[dict(role=r, text=t) for r, t in m]), ensure_ascii=False).encode(); s.run(ORIGIN, '--parent-window=0', inp=struct.pack('<I', len(b)) + b)
    def show(s):
        o = []
        for x in s.run('--test-phone-show').decode('utf-8').splitlines():
            if x.startswith('# '): o.append((x[2:].split(' | ')[0], []))
            elif x: o[-1][1].append(x)
        return o
def check(n, g, i=''):
    global ok, bad; ok += bool(g); bad += not g; print(('PASS ' if g else 'FAIL ') + n + ('' if g else f'   -> {str(i)[:1500]}'), flush=True)
def pk(*l, at='2026-12-28 12:00:00', source='Gemini', kind='screen'): return dict(source=source, at=at, kind=kind, text='\n'.join(t for _, t in l), roles=''.join(r for r, _ in l))
Q1, A1 = 'मुझे साइकिल का पंचर घर पर ठीक करना है, कौन सा सामान चाहिए होगा?', 'आपको टायर लीवर, रबर का पैच, गोंद और हवा भरने का पंप चाहिए होगा, बस इतना ही।'
Q2, A2 = 'और अगर ट्यूब दो जगह से फटी हो तब क्या करना सही रहेगा मेरे लिए?', 'दो छेद पास में हों तो एक बड़ा पैच लगाएँ, वरना हर छेद पर अलग पैच लगाना बेहतर है।'
Q3, A3 = 'समय', 'पूरा काम करीब बीस मिनट में हो जाता है अगर सामान पहले से सामने रखा हो।'
Q4, A4 = 'अगली बार पंचर न हो इसके लिए रोज़ क्या देखना चाहिए मुझे बताओ', 'हवा का दबाव देखें और टायर में फँसे काँच या कील हर हफ़्ते निकालते रहें।'
u, a = 'u', 'a'

b = Box(); r = b.phone(pk((u, Q1), (a, A1)), pk((u, Q1), (a, A1), (u, Q2), (a, A2[:40])), pk((a, A1), (u, Q2), (a, A2), (u, Q3), (a, A3)), pk((u, Q2), (a, A2), (u, Q3), (a, A3))); s = b.show()
W = [f'user: {Q1}', f'ai: {A1}', f'user: {Q2}', f'ai: {A2}', f'user: {Q3}', f'ai: {A3}']
check('four looks at one chat are one chat, with who said what', len(s) == 1 and s[0][1] == W, s); check('nothing new is not added again', r == ['added', 'added', 'added', 'known'], r)
b.web('abcdef0123456789', ('user', Q1), ('ai', A1), ('user', Q2), ('ai', A2), ('user', Q3), ('ai', A3)); s = b.show()
check('the browser version takes over, without doubles', len(s) == 1 and s[0] == ('Gemini', W), s); c = sqlite3.connect(b.d / 'pebbles.db'); check('and no copy from the phone is left', c.execute("select count(*) from msgs where k like 'usb/%'").fetchone()[0] == 0); c.close()

b = Box(); b.web('abcdef0123456789', ('user', Q1), ('ai', A1), ('user', Q4), ('ai', A4)); b.phone(pk((a, A1), (u, Q2), (a, A2), (u, Q3), (a, A3), (u, Q4), (a, A4[:30]))); s = b.show()
full = W + [f'user: {Q4}', f'ai: {A4}']; check('a gap in the browser chat is filled from the phone, in its place', len(s) == 1 and s[0][1] == full, s)
b.web('abcdef0123456789', ('user', Q1), ('ai', A1), ('user', Q2), ('ai', A2), ('user', Q3), ('ai', A3), ('user', Q4), ('ai', A4)); s = b.show(); check('scrolling up in the browser later adds nothing twice', len(s) == 1 and sorted(s[0][1]) == sorted(full) and s[0][1] == full, s)
r = b.phone(pk((a, A2), kind='share')); check('sharing an answer that is there already changes nothing', r == ['known'] and b.show() == s, r)

b = Box(); b.phone(pk((u, Q1), (a, A1)), pk((u, Q1), (a, 'साइकिल की दुकान पर ले जाएँ, वहाँ दस मिनट में बीस रुपये में ठीक हो जाएगी।'), at='2026-12-28 13:00:00')); s = b.show(); check('the same question in two chats stays two chats', len(s) == 2, s)
b = Box(); b.phone(pk((u, Q1), (a, A1)), pk((u, Q1), (a, A1), source='Claude')); s = b.show(); check('two different apps are never joined', len(s) == 2, s)
b = Box(); r = b.phone(pk((a, A2), kind='share'), pk((u, Q2), (a, A2), (u, Q3), (a, A3))); b.web('abcdef0123456789', ('user', Q1), ('ai', A1), ('user', Q2), ('ai', A2), ('user', Q3), ('ai', A3)); s = b.show(); check('Share first, screen second, browser last: one chat', len(s) == 1 and s[0][1] == W, s)
b = Box(); old = lambda *l, at: dict(source='Gemini', at=at, text='\n'.join(l)); b.phone(old(Q1, A1[:30], A1[:50], A1, at='2026-12-28 12:00:00'), old(A1, Q2, A2, at='2026-12-28 12:01:00')); s = b.show(); check('old pieces without names are joined, half answers go', len(s) == 1 and s[0][1] == [f'note: {Q1} / {A1} / {Q2} / {A2}'], s)
b = Box(); b.web('abcdef0123456789', ('user', Q1), ('ai', A1), ('user', Q4), ('ai', A4)); b.phone(old(Q1, A1, Q2, A2[:40], A2, Q3, A3, at='2026-12-28 12:01:00')); s = b.show(); words = ' '.join(' '.join(x[1]) for x in s)
check('an old piece fills the browser chat too, no line is lost', len(s) == 1 and all(x in words for x in (Q1, A1, Q2, A2, Q3, A3, Q4, A4)), s)
b = Box(); b.web('abcdef0123456789', ('user', Q1), ('ai', A1), ('user', Q4), ('ai', A4)); b.phone(old(Q2, A2, 'यह लाइन सिर्फ़ फ़ोन पर थी और कहीं नहीं दिखी', at='2026-12-28 12:01:00')); c = sqlite3.connect(b.d / 'pebbles.db'); c.execute("update chats set updated='2026-12-27 10:00:00'"); c.commit(); c.close()
b.web('abcdef0123456789', ('user', Q1), ('ai', A1), ('user', Q2), ('ai', A2), ('user', Q4), ('ai', A4)); s = b.show(); check('a piece saved before the browser came keeps its own line', len(s) == 1 and 'सिर्फ़ फ़ोन पर' in str(s), s)
b = Box(); b.phone(old(Q1, A1, Q2, A2, at='2026-12-28 12:00:00'), old('अलग बात जो किसी से नहीं मिलती बस यहीं है', 'दूसरी अलग बात भी यहीं लिखी हुई है', at='2026-12-28 12:01:00')); c = sqlite3.connect(b.d / 'pebbles.db'); c.execute("update msgs set role='user'"); c.commit(); c.close(); b.run('--usb-tidy'); s = b.show(); check('pieces of the earlier version: no name is claimed', len(s) == 2 and all(x[1][0].startswith('note: ') for x in s), s)
raw = b''.join(f.read_bytes() for f in b.d.iterdir() if f.is_file() and f.name != 'p.json'); check('phone texts are locked in the file', Q2.encode() not in raw and Q2[:20].encode() not in raw)
print(f'{ok} passed, {bad} failed'); sys.exit(bad > 0)
