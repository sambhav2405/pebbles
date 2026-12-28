"""The live relay itself: keeps, passes on, refuses strangers. Run: python tests/relay_server.py ws://127.0.0.1:8791 <gate>"""
import asyncio, json, os, secrets, sys, time, websockets
URL, GATE = sys.argv[1], sys.argv[2]; ok = bad = 0
def check(n, good, info=''):
    global ok, bad
    if good: ok += 1
    else: bad += 1
    print(('PASS ' if good else 'FAIL ') + n + ('' if good else f'   -> {str(info)[:300]}'))
class C:
    async def open(s, room, key, who='aa', gate=GATE):
        s.ws = await websockets.connect(f'{URL}/v1/{room}', additional_headers={'Authorization': 'Bearer ' + key, 'X-Pebbles-Gate': gate, 'X-Pebbles-Who': who}, max_size=None); return s
    async def send(self, d=b'', **h): j = json.dumps(h).encode(); await self.ws.send(len(j).to_bytes(2, 'big') + j + d)
    async def get(s, *kinds, wait=10):
        while True:
            m = await asyncio.wait_for(s.ws.recv(), wait)
            if isinstance(m, str): return m, b''
            n = int.from_bytes(m[:2], 'big'); h = json.loads(m[2:2 + n])
            if h['t'] in kinds: return h, m[2 + n:]
async def refused(f):
    try: await f; return 0
    except websockets.InvalidStatus as e: return e.response.status_code
async def main():
    room, key = secrets.token_hex(32), secrets.token_hex(32)
    check('without the gate nothing opens', await refused(C().open(room, key, gate='x')) == 403)
    a = await C().open(room, key, 'aa'); check('another key does not open the room', await refused(C().open(room, 'f' * 64)) == 403)
    b = await C().open(room, key, 'bb'); h, _ = await a.get('here'); h, _ = await a.get('here'); check('both see who is there', sorted(h['who']) == ['aa', 'bb'], h)
    times = []
    for i in range(20):
        d = os.urandom(900); t = time.perf_counter(); await a.send(d, t='put', k=f'p/x/{i:02x}.live', n=i); h, got = await b.get('item'); times.append((time.perf_counter() - t) * 1000)
        if got != d: check('bytes arrive unchanged', False)
    check('20 pieces arrive', len(times) == 20); times.sort(); print(f'     one way: middle {times[10]:.0f} ms, slowest {times[-1]:.0f} ms')
    await a.send(b'new', t='put', k='p/x/00.live', n=50); h, _ = await a.get('ok'); 
    while h['n'] != 50: h, _ = await a.get('ok')
    await a.send(t='del', k='p/x/01.live', n=51)
    while h['n'] != 51: h, _ = await a.get('ok')
    await b.ws.close(); c = await C().open(room, key, 'cc'); await c.send(t='get', s=0); items = {}
    while True:
        h, d = await c.get('item', 'now')
        if h['t'] == 'now':
            if not h['more']: break
            await c.send(t='get', s=h['s'])
        else: items[h['k']] = d
    check('who was away gets everything once, in its newest form', len(items) == 19 and items['p/x/00.live'] == b'new' and 'p/x/01.live' not in items, len(items)); last = h['s']
    await c.send(t='get', s=last); h, _ = await c.get('now'); check('and nothing twice', not h['more'] and h['s'] == last, h)
    big = [os.urandom(900_000) for _ in range(8)]
    for i, d in enumerate(big): await a.send(d, t='put', k=f'p/y/{i:02x}.live', n=100 + i)
    n = 0
    while n < 8: h, d = await c.get('item'); n += d == big[int(h['k'][4:6], 16)]
    check('large pieces arrive', n == 8); e = await C().open(room, key, 'ee'); await e.send(t='get', s=last); n = pages = 0
    while True:
        h, d = await e.get('item', 'now')
        if h['t'] == 'now': pages += 1; 
        else: n += 1; continue
        if not h['more']: break
        await e.send(t='get', s=h['s'])
    check('many large pieces come in several pages', n == 8 and pages > 2, (n, pages))
    await a.send(os.urandom(1_000_001), t='put', k='p/z/00.live', n=200); h, _ = await a.get('no'); check('too large is refused, not cut', h['why'] == 'large')
    await a.ws.send('ping'); m, _ = await a.get('pong'); check('a ping is answered', m == 'pong')
    f = await C().open(room, key); await f.send(t='put', k='../x y', n=1)
    try: await f.get('ok'); check('odd names are refused', False)
    except websockets.ConnectionClosed: check('odd names are refused', True)
    for i in range(8): await a.send(t='del', k=f'p/y/{i:02x}.live', n=300 + i)
    for i in range(20): await a.send(t='del', k=f'p/x/{i:02x}.live', n=400 + i)
    while h.get('n') != 419: h, _ = await a.get('ok')
    for x in (a, c, e): await x.ws.close()
asyncio.run(main()); print(f'\n{ok} passed, {bad} failed')
