"""Two people with a live server between them, all on this PC. Needs Node; PEBBLES_WRANGLER may name an installed wrangler.js. Run: python tests/live.py <Pebbles.exe>"""
from pathlib import Path
exec(Path(__file__).with_name('invite.py').read_text('utf-8').split('\ntry:\n')[0])
import hashlib, socket, time, urllib.request, queue
GATE = 'testgate'; W = os.environ.get('PEBBLES_WRANGLER')
class Relay:
    def __init__(s):
        with socket.socket() as x: x.bind(('127.0.0.1', 0)); s.port = x.getsockname()[1]
        s.dir = ROOT / 'relay'; shutil.copytree(Path(__file__).parent.parent / 'relay', s.dir); f = s.dir / 'wrangler.json'; j = json.loads(f.read_text('utf-8')); j['vars']['GATE'] = hashlib.sha256(GATE.encode()).hexdigest(); f.write_text(json.dumps(j), 'utf-8'); s.at = f'http://127.0.0.1:{s.port}#{GATE}'; s.p = None
    def start(s):
        cmd = ['node', W] if W else [shutil.which('npx'), '-y', 'wrangler@4.177.0']
        s.p = subprocess.Popen([*cmd, 'dev', '--port', str(s.port), '--ip', '127.0.0.1', '--inspector-port', '0'], cwd=s.dir, env={**os.environ, 'WRANGLER_SEND_METRICS': 'false', 'CI': '1'}, stdin=subprocess.DEVNULL, stdout=open(ROOT / 'relay.log', 'ab'), stderr=subprocess.STDOUT)
        for _ in range(240):
            try:
                if b'Pebbles' in urllib.request.urlopen(f'http://127.0.0.1:{s.port}/', timeout=2).read(): return
            except OSError: time.sleep(.5)
        raise SystemExit('the relay did not start: ' + (ROOT / 'relay.log').read_text('utf-8', 'replace')[-600:])
    def stop(s): subprocess.run(['taskkill', '/T', '/F', '/PID', str(s.p.pid)], capture_output=True); s.p.wait(20)
class On:
    """Pebbles open on one PC."""
    def __init__(s, who): s.p = subprocess.Popen([EXE, '--test-relay', '100'], env=who.env, stdin=subprocess.PIPE, stdout=subprocess.PIPE); s.q = queue.Queue(); s.all = []; threading.Thread(target=lambda: [s.q.put(l.decode('utf-8', 'replace').strip()) for l in s.p.stdout], daemon=True).start()
    def say(s, t): s.p.stdin.write((t + '\n').encode()); s.p.stdin.flush()
    def wait(s, word, sec=20):
        end = time.time() + sec
        while time.time() < end:
            try: l = s.q.get(timeout=max(.05, end - time.time())); s.all.append(l)
            except queue.Empty: break
            if word in l: return l
        return ''
    def end(s):
        try: s.say('end')
        except OSError: pass
        s.p.wait(20)
def until(f, sec=15):
    end = time.time() + sec
    while time.time() < end:
        if f(): return True
        time.sleep(.1)
    return False
relay = Relay()
try:
    boot = threading.Thread(target=relay.start); boot.start()
    A = Person('asha', [('shop-app', 'login page', 'I chose Redis for sessions.')]); B = Person('ravi', [('Shop_App', 'payment page', 'Refunds stay manual.'), ('diary', 'DIARYWORD', 'ok')]); shop = A.q('select project from chats')[0][0]
    A.settings(TeamName='Asha', TeamAuto=True, LiveServer=relay.at); A.run('--test-invite', shop, 'ravi'); A.run('--sync'); B.run('--test-join'); B.run('--team-code', A.run('--team-code')); r = B.run('--sync')
    check('the friend gets the live address with the first sync', B.settings()['TeamLive'] == relay.at, (r, B.settings().get('TeamLive'))); check('and needs none of their own', B.settings().get('LiveServer', '') == '')
    mine = B.q("select project from chats where member='' and title like 'payment%'")[0][0]; B.run('--team-share', mine); B.run('--sync'); A.run('--sync'); check('everybody can use it', A.settings()['TeamLive'] == relay.at and not A.settings()['TeamOld'], A.settings()); boot.join()
    repo = next(iter(repos.values()))['html_url']; blob = subprocess.run(['git', '--git-dir', repo, 'log', '-p', '--all', '--text'], capture_output=True).stdout; check('the address on GitHub is locked', GATE.encode() not in blob and b'127.0.0.1' not in blob); pushes = lambda: subprocess.run(['git', '--git-dir', repo, 'rev-parse', 'pebbles-sync'], capture_output=True, text=True).stdout; p0 = pushes()
    a, b = On(A), On(B); check('both are connected', a.wait(' live') and b.wait(' live')); check('each sees that the other is there', a.wait('live with 1') and b.wait('live with 1') or 'live with 1' in ' '.join(a.all + b.all), (a.all, b.all))
    # messages
    ms = []
    for i in range(6): t = time.time(); a.say(f'say message number {i}'); l = b.wait('got 1 from Asha', 10); ms.append(int(l.split()[0]) - t * 1000 if l else 99999)
    check('messages arrive without GitHub', max(ms) < 5000 and pushes() == p0, ms); print(f'     from pressing Send to the other PC: {sorted(ms)[len(ms) // 2]:.0f} ms in the middle, {max(ms):.0f} ms at most'); r = B.run('--team-talk').splitlines(); check('in the right order', r == [f'Asha: message number {i}' for i in range(6)], r)
    a.say('say my key is ghp_' + 'a1B2' * 9); b.wait('got 1'); check('keys in messages stay here', 'ghp_a1B2' not in B.run('--team-talk'))
    # a long chat grows by one message
    f = A.dir / 'home/.claude/projects/x/asha0.jsonl'; from_ = lambda i, r, t: json.dumps(dict(type=r, uuid=f'big{i}', cwd='C:\\code\\shop-app', timestamp=time.strftime('%Y-%m-%dT%H:%M:%S', time.gmtime()) + 'Z', message=dict(content=[dict(type='text', text=t)])))
    with f.open('a', encoding='utf-8') as h: h.write('\n'.join(from_(i, 'user' if i % 2 else 'assistant', f'line {i} of a long chat') for i in range(300)) + '\n')
    A.run('--import'); a.say('push'); n = lambda who, x: who.q("select count(*) from msgs m join chats c on c.id=m.chat where c.member<>'' and m.text like ?", x)[0][0]; check('a long chat arrives', until(lambda: n(B, 'line % of a long chat') == 300), n(B, 'line % of a long chat')); keep = B.q("select id from msgs where text='line 3 of a long chat'")[0][0]
    sent0 = A.q("select v from marks where k like 'live-puts|%'")[0][0]
    with f.open('a', encoding='utf-8') as h: h.write(from_(900, 'user', 'NEWLINE at the end') + '\n')
    A.run('--import'); t = time.time(); a.say('push'); check('its next message too', until(lambda: n(B, 'NEWLINE%') == 1)); print(f'     a new message in a chat of 300: {(time.time() - t) * 1000:.0f} ms'); time.sleep(.5); sent = A.q("select v from marks where k like 'live-puts|%'")[0][0] - sent0; check('and only two pieces were sent for it', sent <= 2, sent); check('nothing old was written again', B.q("select id from msgs where text='line 3 of a long chat'")[0][0] == keep)
    c = B.q("select title,n,project,summary from chats where member='Asha' and source='Claude'"); check('title, count and project are right', any(x[1] == 303 and x[2] == mine and x[0] for x in c), c); check('no chat of another project came', not n(A, '%DIARYWORD%')); check('GitHub was still not needed', pushes() == p0)
    # GitHub is behind now: it must not take anything back
    r = B.run('--sync'); check('an older copy on GitHub takes nothing back', n(B, 'NEWLINE%') == 1 and len(B.run('--team-talk').splitlines()) == 7, r); A.run('--sync'); B.run('--sync'); check('and once GitHub has it all, nothing is double', n(B, 'NEWLINE%') == 1 and n(B, 'line % of a long chat') == 300 and len(B.run('--team-talk').splitlines()) == 7)
    # one PC is off
    b.end(); a.say('say while you were away'); time.sleep(1.5); a.end(); b = On(B); check('who was off gets it when they come back, with the sender off', b.wait('got 1 from Asha'), b.all); check('once', B.run('--team-talk').count('while you were away') == 1)
    # taking a chat back
    a = On(A); a.wait(' live'); big = A.q("select id from chats where source='Claude'")[0][0]; A.settings(TeamSkip=[big]); a.say('push'); check('a chat that is no longer shared goes away there', until(lambda: n(B, 'line % of a long chat') == 0)); A.settings(TeamSkip=[]); a.say('push'); check('and comes back when shared again', until(lambda: n(B, 'line % of a long chat') == 300))
    # the server is gone for a while
    relay.stop(); a.wait('not live'); check('without the server the team goes on over GitHub', a.all[-1].endswith('not live with 0'), a.all[-3:]); A.run('--team-say', 'over GitHub'); A.run('--sync'); B.run('--sync'); check('nothing is lost', 'over GitHub' in B.run('--team-talk')); relay.start(); check('and it connects again by itself', a.wait(' live', 60)); b.wait(' live', 60); a.say('say back again'); check('and works', until(lambda: 'back again' in B.run('--team-talk'), 20)); check('still nothing double', B.run('--team-talk').count('over GitHub') == 1)
    # the server is made anew and empty
    a.end(); b.end(); relay.stop(); shutil.rmtree(relay.dir / '.wrangler', ignore_errors=True); relay.start(); a, b = On(A), On(B); a.wait(' live'); b.wait(' live'); a.say('say on a new server'); check('an empty new server works at once', until(lambda: 'on a new server' in B.run('--team-talk')))
    # somebody with the address but another code, and a friend with an older Pebbles
    b.end(); a.end(); relay.stop()
    check('what lies on the server is locked', b'message number' not in b''.join(x.read_bytes() for x in (relay.dir / '.wrangler').rglob('*') if x.is_file()))
    relay.start()
    A.run('--team-code', 'new'); r = A.run('--sync'); a = On(A); check('a new code uses a new room', a.wait(' live') and 'live with 1' not in ' '.join(a.all), (r, a.all)); a.end()
    A.settings(LiveServer=''); A.run('--sync'); check('turning it off ends it for the team', A.settings()['TeamLive'] == '', A.settings()['TeamLive'])
finally:
    for x in ('a', 'b'):
        if x in globals() and globals()[x].p.poll() is None: globals()[x].p.kill()
    if relay.p: relay.stop()
    def force(f, p, e):
        try: os.chmod(p, stat.S_IWRITE); f(p)
        except OSError: pass
    if bad == 0: shutil.rmtree(ROOT, onerror=force)
    else: print('kept', ROOT)
print(f'\n{ok} passed, {bad} failed')
