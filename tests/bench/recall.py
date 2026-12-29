"""How often is the answer in what Pebbles returns? No AI is used, so the result is the same every time.   python recall.py <world folder> <name=Pebbles.exe> ..."""
import concurrent.futures as cf, json, os, re, shutil, subprocess, sys, time
from pathlib import Path
def rpc(exe, env, calls):
    m = [dict(jsonrpc='2.0', id=0, method='initialize', params=dict(protocolVersion='2025-06-18', capabilities={}, clientInfo=dict(name='bench')))] + [dict(jsonrpc='2.0', id=i + 1, method='tools/call', params=dict(name=t, arguments=a)) for i, (t, a) in enumerate(calls)]
    r = subprocess.run([exe, '--mcp', '--app', 'Bench'], input='\n'.join(map(json.dumps, m)).encode() + b'\n', capture_output=True, env=env, timeout=170)
    return [''.join(c.get('text', '') for c in json.loads(l)['result']['content']) for l in r.stdout.decode('utf-8').splitlines()[1:]]
def one(a):
    name, exe, dev, W, qs = a; data = W / dev / f'data-{name}'; shutil.rmtree(data, ignore_errors=True); env = dict(os.environ, PEBBLES_HOME=str(W / dev / 'home'), PEBBLES_DATA=str(data)); t = time.time()
    subprocess.run([exe, '--import'], env=env, check=True, capture_output=True, timeout=170); imp = time.time() - t; t = time.time()
    ev = rpc(exe, env, [('find_evidence', dict(query=q['q'], scope='all')) for q in qs]); s = (time.time() - t) / len(qs); se = rpc(exe, env, [('search_chats', dict(query=q['q'], scope='all')) for q in qs])
    ok = lambda q, x: sum(bool(re.search(n, x, re.I)) for n in q['need']) / len(q['need'])
    return [dict(version=name, id=q['id'], kind=q['kind'], evidence=ok(q, a), search=ok(q, b), tokens=len(a) // 4, import_s=round(imp, 1), call_s=round(s, 2)) for q, a, b in zip(qs, ev, se)]
if __name__ == '__main__':
    W = Path(sys.argv[1]); qs = json.loads((W / 'questions.json').read_text('utf-8')); devs = sorted({q['dev'] for q in qs}); jobs = [(n, e, d, W, [q for q in qs if q['dev'] == d]) for n, e in (x.split('=', 1) for x in sys.argv[2:]) for d in devs]
    with cf.ThreadPoolExecutor(3) as p: rows = [r for l in p.map(one, jobs) for r in l]
    (W / 'recall.json').write_text(json.dumps(rows, indent=1), 'utf-8')
    for n in dict.fromkeys(r['version'] for r in rows):
        R = [r for r in rows if r['version'] == n]; print(n, 'answer in one call %.1f%%' % (100 * sum(r['evidence'] for r in R) / len(R)), 'in the chat list %.1f%%' % (100 * sum(r['search'] for r in R) / len(R)), 'tokens', sum(r['tokens'] for r in R) // len(R), 'import s', R[0]['import_s'], 'call s', R[0]['call_s'])
        print('   ', {k: round(sum(r['evidence'] for r in R if r['kind'] == k) / len(devs), 2) for k in dict.fromkeys(r['kind'] for r in R)}, 'missed', [r['id'] for r in R if r['evidence'] < 1])
