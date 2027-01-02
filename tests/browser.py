"""The browser extension and its link to Pebbles, with made-up pages. Run: python tests/browser.py <Pebbles.exe>
The pages part needs Playwright and Edge or Chrome; without them only the link is tested."""
import json, os, shutil, sqlite3, struct, subprocess, sys, tempfile, threading, time
from pathlib import Path
sys.stdout.reconfigure(encoding='utf-8')
EXE = str(Path(sys.argv[1]).resolve()); ROOT = Path(tempfile.mkdtemp(prefix='pebbles-browser-')); HOME, DATA = ROOT / 'home', ROOT / 'data'; HOME.mkdir(); DATA.mkdir(); ok = bad = 0
ENV = {**os.environ, 'PEBBLES_HOME': str(HOME), 'PEBBLES_DATA': str(DATA), 'PEBBLES_TEST_OLLAMA': 'http://127.0.0.1:9'}; EXT = Path(__file__).resolve().parent.parent / 'extension'
ORIGIN = 'chrome-extension://ojhkafjjnkgdiodkgkeapoiplcdcjfgf/'; KEY = 'AIza' + 'Sy' + 'B' * 10 + 'q1w2e3r4t5y6u7i8o9p0abc'
def check(n, g, i=''):
    global ok, bad; ok += bool(g); bad += not g; print(('PASS ' if g else 'FAIL ') + n + ('' if g else f'   -> {str(i)[:600]}'), flush=True)
def run(*a): r = subprocess.run([EXE, *map(str, a)], env=ENV, capture_output=True, timeout=60); return (r.stdout + r.stderr).decode('utf-8', 'replace').strip()
def call(*ms, origin=ORIGIN):
    d = b''.join(struct.pack('<I', len(b)) + b for b in (m if isinstance(m, bytes) else json.dumps(m, ensure_ascii=False).encode() for m in ms)); r = subprocess.run([EXE, origin, '--parent-window=0'], env=ENV, input=d, capture_output=True, timeout=60).stdout; out = []
    while len(r) >= 4: n = struct.unpack('<I', r[:4])[0]; out.append(json.loads(r[4:4 + n])); r = r[4 + n:]
    return out
def q(s, *a): c = sqlite3.connect(DATA / 'pebbles.db'); r = c.execute(s, a).fetchall(); c.close(); return r
def chat(source, id, *m, whole=False): return dict(kind='chat', source=source, id=id, whole=whole, messages=[dict(role=r, text=t, **({'id': x[0]} if x else {})) for r, t, *x in m])
G = 'https://chatgpt.com/c/'; C1 = '11111111-2222-3333-4444-555555555555'
try:
    run('--import'); check('says hello', call({'kind': 'hello'}) == [{'ok': True, 'added': 0}]); check('another extension is refused', call({'kind': 'hello'}, origin='chrome-extension://aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa/') == [])
    page_sources = set(__import__('re').findall(r"source:\s*'([^']+)'", (EXT / 'page.js').read_text('utf-8')))
    popup_names = set(__import__('re').findall(r"'([^']+)':\s*'[^']+'", (EXT / 'popup.js').read_text('utf-8').splitlines()[0]))
    check('popup lists every site supported by the extension', page_sources <= popup_names, (page_sources - popup_names))
    r = call(chat('ChatGPT', C1, ('user', 'Fix the login code in my shop app', 'm1'), ('ai', 'I fixed the login.', 'm2'))); check('a chat is saved', r == [{'ok': True, 'added': 2}], r)
    r = call(chat('ChatGPT', C1, ('user', 'Fix the login code in my shop app', 'm1'), ('ai', 'I fixed the login. The session cookie had the wrong path, now it is set for the whole site.', 'm2'))); t = q("select text from msgs where k like '%m2'"); check('an answer that grew replaces the first piece', len(t) == 1 and 'cookie' in t[0][0], (r, t))
    r = call(chat('ChatGPT', C1, ('user', 'Fix the login code in my shop app', 'm1'))); check('nothing twice', r[0]['added'] == 0 and q('select count(*) from msgs')[0][0] == 2, r)
    call(chat('Gemini', 'abcdef0123456789', ('user', 'Use the key ' + KEY + ' in the app code'), ('ai', 'Better keep it in a file'))); check('keys go to the vault', not q("select 1 from msgs where text like '%q1w2e3%'") and (DATA / 'vault.dat').exists())
    call(chat('Claude.ai', '99999999-2222-3333-4444-555555555555', ('user', 'My mother has fever, which medicine PRIVWORD is right?'), ('ai', 'PRIVANSWER see a doctor'))); raw = b''.join(f.read_bytes() for f in DATA.glob('pebbles.db*')); check('a personal chat is locked at once', b'PRIVWORD' not in raw and b'PRIVANSWER' not in raw)
    call(chat('Claude.ai', '99999999-2222-3333-4444-555555555555', ('user', 'My mother has fever, which medicine PRIVWORD is right?'), ('ai', 'PRIVANSWER see a doctor'))); check('and not saved twice', q("select count(*) from msgs m join chats c on c.id=m.chat where c.source='Claude.ai'")[0][0] == 2)
    call(chat('Grok', 'abcdefab-1234-1234-1234-123456789012', ('ai', 'Whole page text about Python code one'), whole=True)); call(chat('Grok', 'abcdefab-1234-1234-1234-123456789012', ('ai', 'Whole page text about Python code one and two'), whole=True)); t = q("select text from msgs m join chats c on c.id=m.chat where c.source='Grok'"); check('an unknown page is kept once, in its newest form', t == [('Whole page text about Python code one and two',)], t)
    n = q('select count(*) from msgs')[0][0]; r = call(chat('Evil', 'abcdef0123456789', ('user', 'x' * 50)), chat('Gemini', '../../x', ('user', 'x' * 50)), b'not json', b'[1]'); check('odd requests change nothing', len(r) == 4 and not any(x['ok'] for x in r) and q('select count(*) from msgs')[0][0] == n, r)
    # the export of the same chat comes later
    import zipfile; card = lambda ask, at, ans: f'<div class="outer-cell"><div class="content-cell mdl-typography--body-1">{ask}<br>{at}<br>{ans}</div><div class="content-cell mdl-typography--text-right"></div><a href="https://gemini.google.com/app/feedfeed01234567">x</a></div>'
    call(chat('Gemini', 'feedfeed01234567', ('user', 'How do I sort a Python list in code?'), ('ai', 'Use sorted for that.\nIt returns a new list.')))
    with zipfile.ZipFile(ROOT / 'g.zip', 'w') as z: z.writestr('Takeout/My Activity/Gemini Apps/MyActivity.html', '<html>' + card('Prompted How do I sort a Python list in code?', 'Dec 20, 2026, 1:05:00 PM IST', '<p>Use <strong>sorted</strong> for that.</p><ul><li>It returns a new list.</li></ul>'))
    run('--web', ROOT / 'g.zip'); t = q("select count(*) from msgs m join chats c on c.id=m.chat where c.session='feedfeed01234567'")[0][0]; check('export and browser do not double a chat', t == 2, t); call(chat('Gemini', 'feedfeed01234567', ('user', 'How do I sort a Python list in code?'), ('ai', 'Use sorted for that.\nIt returns a new list.'))); t = q("select count(*) from msgs m join chats c on c.id=m.chat where c.session='feedfeed01234567'")[0][0]; check('also the other way round', t == 2, t)
    # an old chat opened again: known messages stay single, missing ones are added in their place
    old = 'abcabcabc0123456'; run('--web', ROOT / 'g.zip'); card2 = card('Prompted OLDTWO second question about code', 'Mar 5, 2026, 2:00:00 PM IST', '<p>OLDANS two</p>').replace('feedfeed01234567', old)
    with zipfile.ZipFile(ROOT / 'o.zip', 'w') as z: z.writestr('Takeout/My Activity/Gemini Apps/MyActivity.html', '<html>' + card2)
    run('--web', ROOT / 'o.zip'); r = call(chat('Gemini', old, ('user', 'OLDONE first question about code'), ('ai', 'OLDANS one'), ('user', 'OLDTWO second question about code'), ('ai', 'OLDANS two'))); t = [x[:10].strip() for x, in q("select m.text from msgs m join chats c on c.id=m.chat where c.session=? order by m.ts,m.id", old)]
    check('an old chat gets only what was missing, in the right order', r[0]['added'] == 2 and t == ['OLDONE fir', 'OLDANS one', 'OLDTWO sec', 'OLDANS two'], (r, t)); r = call(chat('Gemini', old, ('user', 'OLDONE first question about code'), ('ai', 'OLDANS one'), ('user', 'OLDTWO second question about code'), ('ai', 'OLDANS two'))); check('opened once more it adds nothing', r[0]['added'] == 0, r)
    call(chat('Gemini', 'aaaabbbbccccdddd', ('ai', 'MENUTEXT all chats PAGEBLOB'), whole=True)); call(chat('Gemini', 'aaaabbbbccccdddd', ('user', 'a code question'), ('ai', 'a code answer'))); t = q("select m.text from msgs m join chats c on c.id=m.chat where c.session='aaaabbbbccccdddd' order by m.ts,m.id"); check('a copy of the whole page goes once the messages are known', t == [('a code question',), ('a code answer',)], t)
    b = run('--brief', q("select id from chats where session=?", C1)[0][0]); check('task and result are found without AI', b.startswith('Task: Fix the login code') and 'Result: I fixed the login' in b, b)
    r_meta = call(chat('Meta AI', 'whatsapp-meta-ai', ('user', 'Explain binary search in Python'), ('ai', 'Binary search halves the sorted array each step.'))); check('Meta AI chat is saved', r_meta == [{'ok': True, 'added': 2}], r_meta)
    p = subprocess.Popen([EXE, '--test-live', '12'], env=ENV, stdout=subprocess.PIPE); p.stdout.readline(); p.wait(30)
    # the extension on made-up pages in a real browser
    try: from playwright.sync_api import sync_playwright
    except ImportError: sync_playwright = None
    if sync_playwright:
        old = {}; import winreg
        PAGES = {'chatgpt.com': '<main><nav>MENUTEXT</nav><div data-message-author-role="user" data-message-id="w1">WEBASK write python code</div><div data-message-author-role="assistant" data-message-id="w2">WEBANS part</div></main><script>setTimeout(()=>document.querySelectorAll("[data-message-id=w2]")[0].textContent="WEBANS part and the full end",3500)</script>',
                 'claude.ai': '<main><div data-testid="user-message">CLASK sort my code</div><div class="font-claude-response"><p>CLANS sorted</p></div></main>', 'gemini.google.com': '<main><user-query><h2>You said</h2><div class="query-text"><h5>Conversation with Gemini</h5><p>GEASK code</p></div></user-query><model-response><message-content>GEANS code ' + 'word ' * 40 + 'so <span data-math="x^2+1"><span class="katex"><span>x</span><sup>2</sup><span>+1</span></span></span> is it.</message-content></model-response></main>', 'www.perplexity.ai': '<main><nav>MENUTEXT my other chats</nav><div style="overflow-y:auto;height:120px"><div><h5 class="cdk-visually-hidden">You said</h5><p>NEWASK one code</p><button>edit</button></div><div><div><p>NEWANS one, a long enough answer about python code for this test</p></div><div><button><mat-icon fonticon="thumb_up">thumb_up</mat-icon></button><button>content_copy</button></div></div><div><p>NEWASK two code</p></div><div><div><p>NEWANS two, again a long enough answer about python code to be kept</p></div><div><button aria-label="Good response"></button></div></div><div style="height:400px"></div></div></main>', 'grok.com': '<main><nav>MENUTEXT</nav><div>GROKTEXT whole page of code talk that is long enough to keep</div></main>'}
        hosts = [r'Software\Google\Chrome\NativeMessagingHosts\com.pebbles.memory', r'Software\Microsoft\Edge\NativeMessagingHosts\com.pebbles.memory', r'Software\BraveSoftware\Brave-Browser\NativeMessagingHosts\com.pebbles.memory', r'Software\Chromium\NativeMessagingHosts\com.pebbles.memory']
        for k in hosts:
            try:
                with winreg.OpenKey(winreg.HKEY_CURRENT_USER, k) as h: old[k] = winreg.QueryValue(h, None)
            except OSError: old[k] = None
        try:
            run('--test-browser')
            with winreg.CreateKey(winreg.HKEY_CURRENT_USER, hosts[3]) as h: winreg.SetValue(h, None, winreg.REG_SZ, str(DATA / 'browser.json'))
            with sync_playwright() as pw:
                os.environ.update({k: ENV[k] for k in ('PEBBLES_HOME', 'PEBBLES_DATA')}); w = pw.chromium.launch_persistent_context(str(ROOT / 'profile'), channel='chromium' if os.environ.get('PEBBLES_TEST_CHROMIUM') else 'msedge', headless=False, env={**ENV}, args=[f'--disable-extensions-except={EXT}', f'--load-extension={EXT}', '--window-position=-2400,-2400'])
                w.route('**/*', lambda r: r.fulfill(content_type='text/html', body='<title>t</title>' + PAGES.get(r.request.url.split('/')[2], '')) if r.request.url.startswith('https://') else r.continue_())
                for u in (G + 'aaaaaaaa-2222-3333-4444-555555555555', 'https://claude.ai/chat/bbbbbbbb-2222-3333-4444-555555555555', 'https://gemini.google.com/app/cccccccc22223333', 'https://grok.com/c/dddddddd-2222-3333-4444-555555555555', 'https://www.perplexity.ai/search/ffffffff-2222-3333-4444-555555555555', G + 'eeeeeeee-2222-3333-4444-555555555555?temporary-chat=true', 'https://claude.ai/new'): w.new_page().goto(u)
                for _ in range(40):
                    time.sleep(1)
                    if q("select count(*) from chats where session like 'aaaaaaaa%' or session like 'bbbbbbbb%' or session like 'cccccccc%' or session like 'dddddddd%' or session like 'ffffffff%'")[0][0] == 5: break
                time.sleep(5); w.close()
            g = lambda s: [x for x, in q("select m.text from msgs m join chats c on c.id=m.chat where c.session like ? order by m.ts,m.id", s + '%')]
            check('ChatGPT page: only the messages, and the whole answer', g('aaaaaaaa') == ['WEBASK write python code', 'WEBANS part and the full end'], g('aaaaaaaa')); check('Claude page', g('bbbbbbbb') == ['CLASK sort my code', 'CLANS sorted'], g('bbbbbbbb')); check('Gemini page', g('cccccccc') == ['GEASK code', 'GEANS code ' + 'word ' * 40 + 'so $x^2+1$ is it.'], g('cccccccc')); check('another AI page as one text', len(g('dddddddd')) == 1 and 'GROKTEXT' in g('dddddddd')[0] and 'MENU' not in g('dddddddd')[0], g('dddddddd')); f = g('ffffffff'); check('a page with new inner names: questions and answers are found, without the menu', [x.split(',')[0] for x in f] == ['NEWASK one code', 'NEWANS one', 'NEWASK two code', 'NEWANS two'], f); check('temporary chats are left out', not g('eeeeeeee'))
        finally:
            for k, v in old.items():
                if v is None:
                    try: winreg.DeleteKey(winreg.HKEY_CURRENT_USER, k)
                    except OSError: pass
                else:
                    with winreg.CreateKey(winreg.HKEY_CURRENT_USER, k) as h: winreg.SetValue(h, None, winreg.REG_SZ, v)
finally:
    if bad == 0: shutil.rmtree(ROOT, ignore_errors=True)
print(f'\n{ok} passed, {bad} failed')
