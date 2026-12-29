"""What has to be read until the answer is on the screen, with and without Pebbles. No AI is used, so the result is the same every time.
See the end of the file for how to start it.

Chats without Pebbles: the raw history files are searched for the words of the question. The lines holding most of its words are read first,
which is better than most people search. With Pebbles: find_evidence, then once more with a longer answer, then the messages around the best hits.
Code: which functions call one function, directly or over one step. The right list comes from Python's own parser."""
import ast, collections, json, os, re, shutil, subprocess, sys, time
from pathlib import Path
sys.path.insert(0, str(Path(__file__).parent)); from recall import rpc
CAP = 200_000  # tokens; about what fits into one conversation
SMALL = set('the a an is are was did does do we in on of for to and or it its which what why how where who when with by at from that this say said so many much now now? me ka ki ke ko tha thi aur kya kaise kyu hua hui'.split())
tok = lambda s: len(s) // 4
def words(q, app): return [w for w in dict.fromkeys(re.findall(r'[\w.@/-]{3,}', q.lower())) if w.strip('.') not in SMALL and w not in app.lower().split()]
def seen(need, text): return [bool(re.search(n, text, re.I)) for n in need]

def raw(home, q):
    t = time.time(); ws = words(q['q'], q['app']); L = []
    for f in home.rglob('*.jsonl'):
        for line in f.read_text('utf-8').splitlines():
            low = line.lower(); n = sum(w.rstrip('s.') in low for w in ws)
            if n: L.append((n, line))
    L.sort(key=lambda x: (-x[0], len(x[1]))); sec = time.time() - t; read = 0; got = [False] * len(q['need']); at1000 = None
    for _, line in L:
        line = line[:4000]; read += tok(line)
        if at1000 is None and read > 1000: at1000 = list(got)
        # an answer counts only in what somebody said, not in the words of a tool
        got = [a or b for a, b in zip(got, seen(q['need'], line))]
        if all(got) or read > CAP: break
    return dict(tokens=min(read, CAP), found=sum(got) / len(got), first=sum(at1000 if at1000 is not None else got) / len(got), seconds=round(sec, 2))

def pebbles(exe, env, q):
    t = time.time(); a = rpc(exe, env, [('find_evidence', dict(query=q['q']))])[0]; sec = time.time() - t; read = tok(a); got = seen(q['need'], a); first = sum(got) / len(got)
    if not all(got): a = rpc(exe, env, [('find_evidence', dict(query=q['q'], max_chars=8000))])[0]; read += tok(a); got = [x or y for x, y in zip(got, seen(q['need'], a))]
    if not all(got):
        for c, n in re.findall(r'^\[(\w+) #(\d+)\]', a, re.M)[:8]:
            b = rpc(exe, env, [('read_chat', dict(id=c, message=int(n)))])[0]; read += tok(b); got = [x or y for x, y in zip(got, seen(q['need'], b))]
            if all(got): break
    return dict(tokens=read, found=sum(got) / len(got), first=first, seconds=round(sec, 2))

def code(src, W, exe, env):
    """One function that several others call, and those are called again. Only names that exist once, so the right list is certain."""
    root = W / 'code' / src.name
    if not root.exists(): shutil.copytree(src, root, ignore=shutil.ignore_patterns('__pycache__', '*.pyd', '*.so')); (root / '.git').mkdir(); (root / '.git/HEAD').write_text('ref: refs/heads/main\n'); (root / 'pyproject.toml').write_text('')
    defs = collections.Counter(); calls = collections.defaultdict(set); text = {}
    for f in root.rglob('*.py'):
        s = f.read_text('utf-8', 'replace'); text[f] = s
        def walk(n, own):
            for c in ast.iter_child_nodes(n):
                if isinstance(c, (ast.FunctionDef, ast.AsyncFunctionDef)): defs[c.name] += 1; walk(c, c.name)
                else:
                    if isinstance(c, ast.Call) and own: calls[c.func.attr if isinstance(c.func, ast.Attribute) else getattr(c.func, 'id', '')].add(own)
                    walk(c, own)
        walk(ast.parse(s), '')
    one = {n for n, k in defs.items() if k == 1}; pick = []
    for n in sorted(one):
        a = calls[n] - {n}
        if len(n) > 5 and 2 <= len(a) <= 8 and a <= one:
            b = set().union(*(calls[x] for x in a)) - a - {n}
            if 2 <= len(b) <= 14 and b <= one: pick.append((len(a | b), n, a | b))
    pick.sort(reverse=True); out = []; subprocess.run([exe, '--test-codemap', str(root)], env=env, capture_output=True, timeout=120)
    for _, name, right in pick[:4]:
        # without: every place where the name stands, then every place where one of the callers stands, 40 lines around each
        read = 0; done = set()
        for n in [name, *calls[name]]:
            for f, s in text.items():
                rows = s.splitlines()
                for i, l in enumerate(rows):
                    if re.search(rf'\b{re.escape(n)}\s*\(', l):
                        read += tok(f'{f.name}:{i}: {l}')
                        for k in range(max(0, i - 30), min(len(rows), i + 10)):
                            if (f, k) not in done: done.add((f, k)); read += tok(rows[k]) + 1
        t = time.time(); a = rpc(exe, env, [('trace_calls', dict(name=name, project=str(root), depth=2))])[0]; sec = time.time() - t
        part = a.split('Called by', 1)[-1].split('  Calls (', 1)[0]; named = {x.split('.')[-1] for x in re.findall(r'^ {4,}([\w.<>]+) \S+:\d+', part, re.M)}
        out.append(dict(project=src.name, name=name, right=len(right), found=round(len(right & named) / len(right), 3), wrong=len([x for x in named - right if x in defs]), tokens_with=tok(a), tokens_without=read, seconds=round(sec, 2)))
    return out

def chat(a):
    W, versions, q = a; env = dict(os.environ, PEBBLES_HOME=str(W / q['dev'] / 'home')); r = dict(id=q['id'], kind=q['kind'], group='held out' if q['dev'] in ('hive', 'school') else 'tuning', without=raw(W / q['dev'] / 'home', q))
    for n, exe in versions: r[n] = pebbles(exe, dict(env, PEBBLES_DATA=str(W / q['dev'] / f'data-{n}')), q)
    return r
def project(a):
    W, n, exe, src = a; env = dict(os.environ, PEBBLES_HOME=str(W / 'codehome'), PEBBLES_DATA=str(W / f'codedata-{n}-{Path(src).name}')); subprocess.run([exe, '--test-access', 'Bench', 'technical'], env=env, capture_output=True); return [dict(r, version=n) for r in code(Path(src), W, exe, env)]

if __name__ == '__main__':
    # python effort.py <world> <name=Pebbles.exe,...> <chats|code> [project folder ...]   recall.py must have run before with the same names
    import concurrent.futures as cf
    W = Path(sys.argv[1]); versions = [x.split('=', 1) for x in sys.argv[2].split(',')]; (W / 'codehome').mkdir(exist_ok=True)
    with cf.ProcessPoolExecutor(5) as p:
        if sys.argv[3] == 'chats':
            rows = list(p.map(chat, [(W, versions, q) for q in json.loads((W / 'questions.json').read_text('utf-8'))])); (W / 'effort-chats.json').write_text(json.dumps(rows, indent=1), 'utf-8')
            for g in ('tuning', 'held out'):
                R = [r for r in rows if r['group'] == g]
                for s in ('without', *(n for n, _ in versions)): T = sorted(r[s]['tokens'] for r in R); print(g, s, 'first 1,000 tokens %.1f%%' % (100 * sum(r[s]['first'] for r in R) / len(R)), 'in the end %.1f%%' % (100 * sum(r[s]['found'] for r in R) / len(R)), 'tokens sum', sum(T), 'median', T[len(T) // 2])
        else:
            for s in sys.argv[4:]:
                if not (W / 'code' / Path(s).name).exists(): code(Path(s), W, versions[0][1], dict(os.environ, PEBBLES_HOME=str(W / 'codehome'), PEBBLES_DATA=str(W / 'codedata-copy')))
            rows = [r for l in p.map(project, [(W, n, e, s) for n, e in versions for s in sys.argv[4:]]) for r in l]; f = W / 'effort-code.json'; f.write_text(json.dumps(rows, indent=1), 'utf-8')
            for n, _ in versions:
                R = [r for r in rows if r['version'] == n]; print(n, len(R), 'functions, callers found %.1f%%' % (100 * sum(r['found'] * r['right'] for r in R) / sum(r['right'] for r in R)), 'extra names', sum(r['wrong'] for r in R), 'tokens', sum(r['tokens_with'] for r in R), 'without', sum(r['tokens_without'] for r in R)); [print('  ', r['project'], r['name'], r['right'], r['found'], r['wrong']) for r in R if r['found'] < 1 or r['wrong']]
