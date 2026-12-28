"""ChatGPT, Claude and Gemini website exports, with made-up chats. Run: python tests/web.py <Pebbles.exe>"""
import json, os, re, sqlite3, subprocess, sys, tempfile, time, zipfile
from datetime import datetime, timedelta, timezone
from pathlib import Path
sys.stdout.reconfigure(encoding='utf-8')
EXE = str(Path(sys.argv[1]).resolve()); ROOT = Path(tempfile.mkdtemp(prefix='pebbles-web-')); (ROOT / 'home/Downloads').mkdir(parents=True); (ROOT / 'data').mkdir(); D = ROOT / 'home/Downloads'; ok = bad = 0
ENV = {**os.environ, 'PEBBLES_HOME': str(ROOT / 'home'), 'PEBBLES_DATA': str(ROOT / 'data')}
def check(n, g, i=''):
    global ok, bad; ok += bool(g); bad += not g; print(('PASS ' if g else 'FAIL ') + n + ('' if g else f'   -> {str(i)[:500]}'))
def run(*a): r = subprocess.run([EXE, *map(str, a)], env=ENV, capture_output=True, timeout=60); return (r.stdout + r.stderr).decode('utf-8', 'replace').strip()
def q(s): c = sqlite3.connect(ROOT / 'data/pebbles.db'); r = c.execute(s).fetchall(); c.close(); return r
def pack(p, files):
    with zipfile.ZipFile(p, 'w', zipfile.ZIP_DEFLATED) as z:
        for n, v in files.items(): z.writestr(n, v if isinstance(v, str) else json.dumps(v, ensure_ascii=False))
    return p
KEY = 'AIza' + 'Sy' + 'D' * 10 + 'q1w2e3r4t5y6u7i8o9p0abc'; T = 1790000000
def node(i, parent, role, text, **k): return {'id': i, 'parent': parent, 'children': [], 'message': {'id': 'm' + i, 'author': {'role': role}, 'create_time': T + int(k.get('t', 0)), 'recipient': k.get('to', 'all'), 'content': {'content_type': k.get('ct', 'text'), 'parts': [text]}, 'metadata': k.get('md', {})}}
def gpt(i, title, more=()):
    ns = [{'id': 'r', 'parent': None, 'children': [], 'message': None}, node('s', 'r', 'system', 'SYSTEMTEXT', md={'is_visually_hidden_from_conversation': True}), node('old', 's', 'user', 'OLDEDIT question'), node('a', 's', 'user', f'CampusBee ka login kaise banau? my key {KEY}', t=1), node('b', 'a', 'assistant', 'TOOLCALL', to='python', t=2), node('c', 'b', 'assistant', 'Use OAuth for CampusBee.', t=3), *more]
    return {'conversation_id': i, 'title': title, 'create_time': T, 'current_node': ns[-1]['id'], 'mapping': {n['id']: n for n in ns}}
run('--import')
z = pack(ROOT / 'gpt.zip', {'conversations.json': [gpt('g1', 'CampusBee login'), {'title': 'broken'}, gpt('g2', 'दूसरी चैट')], 'chat.html': '<html>'}); r = run('--web', z); check('ChatGPT file is read', r.startswith('ChatGPT chats 2 messages 4'), r)
t = ' '.join(x for x, in q('select text from msgs')); check('only the shown branch, no hidden or tool text', 'Use OAuth' in t and not any(w in t for w in ('OLDEDIT', 'SYSTEMTEXT', 'TOOLCALL')), t); check('a key goes to the vault, not into the chat', KEY not in t and '[hidden key]' in t and KEY.encode() not in (ROOT / 'data/pebbles.db').read_bytes(), t)
check('dates come from the chat', q("select started from chats where session='g1'")[0][0].startswith('2026-09'), q('select started from chats')); r = run('--web', z); check('the same file again adds nothing', 'messages 0' in r, r)
r = run('--web', pack(ROOT / 'gpt2.zip', {'conversations-000.json': [gpt('g1', 'CampusBee login', [node('d', 'c', 'user', 'NEWLINE add Google', t=9)])]})); check('a newer file adds only the new message', 'messages 1' in r, r)
r = run('--find', 'campus', 'bee'); check('"campus bee" finds CampusBee', 'CampusBee login' in r.splitlines()[0], r)
cl = [{'uuid': 'c1', 'name': 'Invoice idea', 'created_at': '2026-11-02T10:00:00Z', 'chat_messages': [{'uuid': 'x1', 'sender': 'human', 'text': 'invoice PDF kaise', 'content': [{'type': 'text', 'text': 'invoice PDF kaise'}], 'created_at': '2026-11-02T10:00:00Z'}, {'uuid': 'x2', 'sender': 'assistant', 'text': 'Use QuestPDF', 'content': [], 'created_at': '2026-11-02T10:00:09Z'}]}, {'uuid': 'c2', 'name': '', 'chat_messages': []}]
r = run('--web', pack(ROOT / 'claude.zip', {'conversations.json': cl, 'users.json': []})); check('Claude file is read', r.startswith('Claude.ai chats 1 messages 2'), r)
g = [{'header': 'Gemini Apps', 'title': 'Prompted ' + a, 'time': b, 'products': ['Gemini Apps'], 'safeHtmlItem': [{'html': f'<p>Answer {a} &amp; more</p>'}]} for a, b in [('TRIPPLAN Jaipur', '2026-10-05T09:00:00.1Z'), ('TRIPPLAN hotel', '2026-10-05T09:05:00Z'), ('Physics notes', '2026-10-07T09:00:00Z')]]
gz = {'Takeout/My Activity/Gemini Apps/MyActivity.json': g, 'Takeout/My Activity/Search/MyActivity.json': [{'title': 'Searched for PRIVATESEARCH', 'time': '2026-10-05T09:00:00Z'}]}
r = run('--web', pack(ROOT / 'gem.zip', gz)); check('Gemini file is read, one chat per day', r.startswith('Gemini chats 2 messages 6'), r); check('other Google activity is not read', not q("select 1 from msgs where text like '%PRIVATESEARCH%'")); check('answers are plain text', q("select 1 from msgs where text='Answer Physics notes & more'"))
card = lambda ask, at, ans, app='': f'<div class="outer-cell mdl-cell"><div class="mdl-grid"><div class="header-cell"><p class="mdl-typography--title">Gemini Apps<br></p></div><div class="content-cell mdl-cell mdl-cell--6-col mdl-typography--body-1">{ask}<br>{at}<br>{ans}</div><div class="content-cell mdl-cell mdl-cell--6-col mdl-typography--body-1 mdl-typography--text-right"></div><div class="content-cell mdl-cell--12-col mdl-typography--caption"><b>Products:</b><br>&emsp;Gemini Apps<br>' + (f'<a href="https://gemini.google.com/app/{app}">x</a>' if app else '') + '</div></div></div>'
page = '<html><body><div class="mdl-grid">' + card('Cleared previous feedback', 'Dec 23, 2026, 10:19:18\u202fAM IST', '') + card('Prompted Second PAGEWORD &amp; more', 'Dec 22, 2026, 1:05:00\u202fPM IST', '<p>Two</p>', 'abcdef0123456789') + ''.join(card(f'Prompted Filler {i}', 'Dec 1, 2026, 9:00:%02d\u202fAM IST' % (i % 60), '<p>' + 'x ' * 3000 + '</p>') for i in range(60)) + card('Prompted First PAGEWORD', 'Dec 20, 2026, 11:05:00\u202fPM IST', '<p>One with <strong>bold</strong></p><ul><li>point</li></ul>', 'abcdef0123456789') + '</div></body></html>'
big = pack(ROOT / 'h.zip', {'Takeout/My Activity/Gemini Apps/MyActivity.html': page, 'Takeout/My Activity/Gemini Apps/photo-1.png': 'x', 'Takeout/My Activity/Search/MyActivity.html': card('Searched for PRIVATEPAGE', 'Dec 22, 2026, 1:05:00\u202fPM IST', '')}); r = run('--web', big); check('a Google web page file is read, each chat by itself', r.startswith('Gemini chats 2 messages 124'), r)
g = q("select m.role,m.ts,m.text from msgs m join chats c on c.id=m.chat where c.session='abcdef0123456789' order by m.ts"); check('questions, answers and times are right', len(g) == 4 and g[0][2] == 'First PAGEWORD' and '23' in g[0][1] and 'bold' in g[1][2] and g[2][2] == 'Second PAGEWORD & more', g); check('nothing else from Google is read', not q("select 1 from msgs where text like '%PRIVATEPAGE%' or text like '%Cleared%'")); r = run('--web', big); check('and the same page adds nothing', 'messages 0' in r, r); r = run('--web', pack(ROOT / 'att.zip', {'Takeout/My Activity/Gemini Apps/page-1.html': '<html>', 'Takeout/My Activity/Gemini Apps/v.mp4': 'x'})); check('a part with only attachments is skipped', 'No ChatGPT, Claude or Gemini chats' in r, r); r = run('--web', pack(ROOT / 'n.zip', {'a.txt': 'x'})); check('another zip is refused', 'No ChatGPT, Claude or Gemini chats' in r, r); (ROOT / 'half.zip').write_bytes(z.read_bytes()[:300]); r = run('--web', ROOT / 'half.zip'); check('a half download is explained', 'not a complete' in r, r)
pack(D / 'gptnew.zip', {'conversations.json': [gpt('g9', 'From downloads')]}); check('Downloads is not touched before the user asks', run('--downloads') == 'done')
def since(x): p = ROOT / 'data/settings.json'; s = json.loads(p.read_text('utf-8-sig')) if p.exists() else {}; s['WebSince'] = x; p.write_text(json.dumps(s), 'utf-8')
since((datetime.now() - timedelta(minutes=5)).isoformat()); pack(D / 'photos.zip', {'a.jpg': 'x'}); (D / 'part.zip').write_bytes(b'PK\3\4half'); r = run('--downloads'); check('then the file is picked up by itself', 'ChatGPT chats 1' in r and r.count('chats') == 1, r); r = run('--downloads'); check('and only once', r == 'done', r)
# after reading: a small copy with only the chats, and the large file goes away
import random; noise = random.Random(1).randbytes(900_000)
def full(p):
    with zipfile.ZipFile(p, 'w') as z: z.writestr('Takeout/My Activity/Gemini Apps/MyActivity.html', page); z.writestr('Takeout/My Activity/Gemini Apps/photo.png', noise); z.writestr('Takeout/My Activity/Search/MyActivity.html', 'PRIVATEPAGE')
    return p
tk = full(D / 'takeout-9.zip'); r = run('--slim', tk); check('a file that was not read cannot be shrunk or removed', 'has not read this file' in r and 'has not read this file' in run('--bin', tk) and tk.exists(), r)
r = run('--downloads', 'all'); check('looking in Downloads finds an export by itself', 'Gemini chats 2' in r, r); r = run('--exports'); check('and says what can be saved', 'takeout-9.zip slim True' in r and '2 Gemini chats are in Pebbles' in r and 'photos' not in r, r)
small = Path(run('--slim', tk)); names = zipfile.ZipFile(small).namelist() if small.is_file() else []; check('the small copy holds only the chats', names == ['Takeout/My Activity/Gemini Apps/MyActivity.html'] and small.stat().st_size < 100_000 and tk.exists() and not list(D.glob('*.part')), (small, names))
check('and can be read again', 'Gemini chats 2 messages 0' in run('--web', small)); r = run('--bin', tk); check('the large file is removed, its chats stay', r == 'moved' and not tk.exists() and (ROOT / 'data/bin/takeout-9.zip').exists() and q("select count(*) from msgs where text like '%PAGEWORD%'")[0][0] == 2, r)
full(tk); run('--web', tk); tk.write_bytes(tk.read_bytes() + b'x'); r = run('--bin', tk); check('a file that changed after reading is not removed', 'changed since' in r and tk.exists(), r)
m = ROOT / 'MyActivity.html'; m.write_text('<html>' + card('Prompted Loose LOOSEWORD', 'Dec 2, 2026, 9:00:00\u202fAM IST', '<p>Yes</p>', 'feedbeef01') + card('Searched for LOOSEPRIVATE', 'Dec 2, 2026, 9:01:00\u202fAM IST', '').replace('Gemini Apps', 'Search') + '</html>', 'utf-8'); r = run('--web', m); check('a loose web page is read, only its Gemini part', 'Gemini chats 1 messages 2' in r and not q("select 1 from msgs where text like '%LOOSEPRIVATE%'"), r)
m = ROOT / 'conversations.json'; m.write_text(json.dumps([gpt('loose1', 'Loose file')]), 'utf-8'); r = run('--web', m); check('a loose conversations.json is read', r.startswith('ChatGPT chats 1'), r); m = ROOT / 'x.html'; m.write_text('<html>hi</html>'); r = run('--web', m); check('any other page is refused', 'No ChatGPT, Claude or Gemini chats' in r, r)
# a folder with a project's own name beats a word of another project; a chosen folder beats both
pj = ROOT / 'data/projects.json'; rules = json.loads(pj.read_text('utf-8-sig')) if pj.exists() else []
pj.write_text(json.dumps(rules + [{'Name': 'Kettle', 'About': '', 'Aliases': [], 'Folders': ['tools\\kettle'], 'Words': ['kettle']}, {'Name': 'kettle_test-01', 'About': '', 'Aliases': [], 'Folders': [], 'Words': []}, {'Name': 'Chosen', 'About': '', 'Aliases': [], 'Folders': ['C:\\code\\kettle_mine'], 'Words': []}]), 'utf-8')
for i, w in enumerate(['C:\\Users\\asha\\Documents\\kettle_test-01', 'C:\\tools\\kettle', 'C:\\code\\kettle_mine\\src', 'C:\\code\\kettle_mine-old']):
    p = ROOT / f'home/.claude/projects/x/place{i}.jsonl'; p.parent.mkdir(parents=True, exist_ok=True); p.write_text(json.dumps(dict(type='user', uuid=f'pl{i}', cwd=w, timestamp='2026-12-20T10:00:00Z', message=dict(content=[dict(type='text', text=f'PLACE{i} hello')]))) + '\n', 'utf-8')
run('--import'); r = [q(f"select project from chats where title like 'PLACE{i}%'")[0][0] for i in range(4)]; check('each folder goes to its own project', r == ['kettle_test-01', 'Kettle', 'Chosen', 'Kettle'], r)
# the ChatGPT app's own copy: a LevelDB log, and a table with Snappy blocks
import struct
def vi(n):
    o = b''
    while n > 127: o += bytes([n & 127 | 128]); n >>= 7
    return o + bytes([n])
def v8(x):
    if isinstance(x, bool): return b'T' if x else b'F'
    if isinstance(x, float): return b'N' + struct.pack('<d', x)
    if isinstance(x, str):
        try: b = x.encode('latin1'); return b'"' + vi(len(b)) + b
        except UnicodeEncodeError: b = x.encode('utf-16le'); return b'c' + vi(len(b)) + b
    if isinstance(x, list): return b'A' + vi(len(x)) + b''.join(map(v8, x)) + b'$' + vi(0) + vi(len(x))
    return b'o' + b''.join(v8(k) + v8(v) for k, v in x.items()) + b'{' + vi(len(x))
def lit(b): return vi(len(b)) + b''.join(bytes([62 << 2]) + struct.pack('<I', len(p) - 1)[:3] + p for p in [b[i:i + 60000] for i in range(0, len(b), 60000)])
def app(i, title, texts): return b'\x05' + b'\xff\x11\x02' + lit(b'\xff\x0f' + v8({'id': i, 'title': title, 'isArchived': False, 'updateTime': T + 0.5, 'messages': [{'id': f'm{k}' if k else 'client-created-root', 'text': t} for k, t in enumerate(['', *texts])]}))
def log(rs):
    b = struct.pack('<QI', 50, len(rs)) + b''.join(b'\x01' + vi(len(k)) + k + vi(len(v)) + v for k, v in rs); o = b''; first = True
    while True:
        room = 32768 - len(o) % 32768 - 7; part, b = b[:room], b[room:]; o += b'\0\0\0\0' + struct.pack('<HB', len(part), (1 if not b else 2) if first else (4 if not b else 3)) + part; first = False
        if not b: return o
def table(rs):
    def blk(es): return lit(b''.join(b'\0' + vi(len(k)) + vi(len(v)) + k + v for k, v in es) + struct.pack('<II', 0, 1))
    d = blk([(k + struct.pack('<Q', 7 << 8 | 1), v) for k, v in rs]); x = blk([(b'z' * 9, vi(0) + vi(len(d)))]); o = d + b'\1\0\0\0\0'; at = len(o); return o + x + b'\1\0\0\0\0' + (vi(0) + vi(0) + vi(at) + vi(len(x))).ljust(40, b'\0') + b'\x57\xfb\x80\x8b\x24\x75\x47\xdb'
G = ROOT / 'home/AppData/Local/Packages/OpenAI.ChatGPT-Desktop_2p2nqsd0c76g0/LocalCache/Roaming/ChatGPT/IndexedDB/https_chatgpt.com_0.indexeddb.leveldb'; G.mkdir(parents=True)
(G / '000005.ldb').write_bytes(table([(b'k1', app('p1', 'OLD title', ['old'])), (b'k2', app('p2', 'यात्रा योजना', ['जयपुर कैसे जाऊँ', 'ट्रेन से ' + 'x' * 70000]))])); (G / '000007.log').write_bytes(log([(b'k1', app('p1', 'From the app', [f'APPQUESTION {KEY}', 'APPANSWER'])), (b'k3', app('g1', 'CampusBee login', ['again', 'again']))]) + b'\x01broken')
run('--import'); L = q("select role,text,k from msgs where chat=(select id from chats where session='p1') order by id"); check('chats of the ChatGPT app are read, newest state wins', [x[0] for x in L] == ['user', 'ai'] and 'APPQUESTION' in L[0][1] and q("select title from chats where session='p1'") == [('From the app',)], L); check('keys in them are hidden too', L and KEY not in L[0][1])
check('compressed Hindi chats are read', 'यात्रा' in run('--find', 'जयपुर'), run('--find', 'जयपुर')); n = q('select count(*) from msgs'); run('--import'); check('looking again adds nothing', q('select count(*) from msgs') == n)
run('--web', pack(ROOT / 'gpt3.zip', {'conversations.json': [gpt('p1', 'From the app')]})); L = q("select k from msgs where chat=(select id from chats where session='p1')"); check('a later export replaces the copy', L and all(x[0].startswith('gpt/') for x in L), L)
# forgiving search; the right chat must come first among chats with similar words
other = [('campusnews', 'Campus news', 'campus b block ki news'), ('compass', 'Compass app', 'compass sensor ka code'), ('resume', 'Resume', 'resume me kya likhu'), ('light', 'रोशनी', 'रोशनी कम है'), ('rzp', 'Payment', 'Razorpay refund kaise kare'), ('face', 'Photos', 'face detection se photo sort')]
run('--web', pack(ROOT / 'more.zip', {'conversations.json': [{'uuid': a, 'name': b, 'chat_messages': [{'uuid': a + '1', 'sender': 'human', 'text': c, 'created_at': '2026-11-05T10:00:00Z'}]} for a, b, c in other]})); run('--import')
for typed, want in [('Campus B', 'CampusBee login'), ('kampus bee', 'CampusBee login'), ('cmapusbee', 'CampusBee login'), ('campasbee', 'CampusBee login'), ('कैंपस बी', 'CampusBee login'), ('razorpey', 'Payment'), ('रेज़रपे', 'Payment'), ('facedetection', 'Photos'), ('face ditection', 'Photos'), ('compass', 'Compass app')]:
    r = run('--find', typed); check(f'"{typed}" finds {want}', want in ' '.join(r.splitlines()[:2 if typed == 'Campus B' else 1]), r) # "campus b block" is an exact match and may stay first
r = run('--find', 'resume'); check('unlike words are left out', 'रोशनी' not in r and r.startswith('Claude.ai | '), r); check('nonsense finds nothing', run('--find', 'zzqqxxw') == '')
with sqlite3.connect(ROOT / 'data/pebbles.db') as c: c.execute("insert into msgs(chat,role,ts,text,k) values((select id from chats where session='rzp'),'user','2026-11-06 10:00:00',?,'odd')", ('ODDTEXT \ufffe \uffff refundz',))
c.close(); r = run('--import'); check('broken letters do not stop the import', 'ERROR' not in r and 'Payment' in run('--find', 'oddtxt'), r)
s = time.time(); big = [gpt(f'b{i}', f'Big {i}', [node('d', 'c', 'user', f'word{i} ' * 400, t=9)]) for i in range(1500)]; pack(ROOT / 'big.zip', {'conversations.json': big}); s = time.time(); r = run('--web', ROOT / 'big.zip'); s = time.time() - s; check('1,500 chats in under 45 seconds', 'chats 1500' in r and s < 45, (r, s)); print(f'{ok} passed, {bad} failed ({s:.0f} s for 1,500 chats)'); sys.exit(bad > 0)
