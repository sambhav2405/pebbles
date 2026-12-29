"""How much of the story of an older feature is found from one sentence like "the login we built before"?  No AI is used.
python feature.py <empty folder> <Pebbles.exe>
Four made-up projects with real Git history and made-up chats. Two were used while building the tool (tuning), two only for the result (held out)."""
import concurrent.futures as cf, datetime as dt, json, os, random, re, statistics as st, subprocess, sys, time
from pathlib import Path
sys.path.insert(0, str(Path(__file__).parent)); from recall import rpc
# feature: file, functions, questions (English, Hinglish, Hindi), and its life: (day, title of the commit, function that changes, what was said). A title may say nothing about the feature.
P = {
 'noteleaf': dict(app='Noteleaf', group='tuning', other='tag list,editor toolbar,trash,font size,sidebar,word count'.split(','), features=[
  ('src/reminder.py', ['schedule_reminder', 'next_reminder'], ['the reminder feature we built earlier', 'wo reminder wala feature jo pehle banaya tha', 'वो रिमाइंडर वाला फीचर जो अपन ने पहले बनाया था'],
   [(3, 'Add reminders for notes', 'schedule_reminder', 'Reminders are in. A note can ring once at a given time.'), (60, 'Repeat every week', 'next_reminder', 'A reminder can come back every week now, the next date is worked out when it rings.'), (150, 'Fix off by one hour', 'next_reminder', 'The reminder rang an hour late after the clock change, it uses the zone of the user now.')]),
  ('src/export.py', ['export_pdf', 'page_layout'], ['how did the pdf export change over time', 'pdf export me ab tak kya kya update hua', 'पीडीएफ export वाले फीचर में क्या क्या अपडेट हुआ'],
   [(20, 'PDF export', 'export_pdf', 'Notes can be saved as PDF, one file for each note.'), (95, 'Wide tables no longer cut', 'page_layout', 'Tables in the PDF were cut at the right side, the page turns to landscape when a table is wide.'), (210, 'Smaller files', 'export_pdf', 'The PDF export puts only the used letters of a font into the file, 4 MB became 300 KB.')]),
  ('src/sync.py', ['push_changes', 'merge_notes'], ['tell me the history of the sync', 'apna sync kab bana tha aur kab badla', 'सिंक वाला काम पहले कब कब हुआ'],
   [(40, 'Sync between two computers', 'push_changes', 'Sync works: changed notes go to the shared folder and come back on the other computer.'), (130, 'Keep both versions on a conflict', 'merge_notes', 'When both sides changed a note, sync keeps both and marks the older one.'), (240, 'Retry three times', 'push_changes', 'Sync gave up when the network was away for a second, it tries three times now.')])]),
 'fitlog': dict(app='Fitlog', group='tuning', other='home tiles,language file,about box,icons,units,intro text'.split(','), features=[
  ('app/login.js', ['signIn', 'checkCode'], ['the login we made before, what happened to it', 'pehle jo login banaya tha uske saare updates batao', 'पहले जो लॉगिन बनाया था उसके सारे अपडेट बताओ'],
   [(5, 'Sign in with mail', 'signIn', 'People can log in with their mail address and a password.'), (70, 'Six digit code', 'checkCode', 'After the login a six digit code from the mail is asked.'), (190, 'Lock after five tries', 'checkCode', 'Five wrong codes lock the login for ten minutes.')]),
  ('app/chart.js', ['drawChart', 'scaleAxis'], ['the weekly chart feature, all changes', 'weekly chart wala feature kaise kaise badla', 'weekly चार्ट वाला पुराना फीचर ढूंढो'],
   [(25, 'Weekly chart', 'drawChart', 'The weekly chart shows seven bars, one for each day.'), (110, 'Start at zero', 'scaleAxis', 'The axis of the weekly chart began at the smallest value and looked wrong, it begins at zero.'), (230, 'Tidy up', 'drawChart', 'The chart draws on a canvas and no longer builds 700 elements.')]),
  ('app/coupon.js', ['applyCoupon', 'couponLimit'], ['coupon feature from before', 'coupon wala code pehle likha tha wo kahan h aur kya change hua', 'कूपन वाला कोड कहाँ है और क्या बदला'],
   [(50, 'Coupons for the paid plan', 'applyCoupon', 'A coupon lowers the price of the paid plan by a percentage.'), (140, 'One per person', 'couponLimit', 'People used a coupon many times, each person can use it once.'), (250, 'Round up', 'applyCoupon', 'With a coupon the price had three digits after the point, it is rounded up to a cent.')])]),
 'pantry': dict(app='Pantry Pal', group='held out', other='shelf colours,welcome text,help page,app icon,test data,footer'.split(','), features=[
  ('pantry/barcode.py', ['read_barcode', 'lookup_product'], ['the barcode scanner we built some time ago', 'barcode scan wala jo banaya tha uski history do', 'बारकोड scan वाला फीचर जो पहले बनाया था'],
   [(8, 'Scan a barcode with the camera', 'read_barcode', 'The camera reads a barcode and fills in the product.'), (85, 'Ask the second source', 'lookup_product', 'Many barcodes were unknown, a second free product list is asked when the first has nothing.'), (200, 'Faster in the dark', 'read_barcode', 'The barcode was not read in a dark kitchen, the light goes on by itself.')]),
  ('pantry/expiry.py', ['expiry_alert', 'days_left'], ['when did we change the expiry alert', 'expiry alert me kya kya badla ab tak', 'expiry अलर्ट वाला feature कब बना और कब बदला'],
   [(30, 'Tell when food expires', 'expiry_alert', 'An expiry alert comes two days before the date.'), (120, 'Different days for milk', 'days_left', 'The expiry alert for milk and fish comes one day before, for tins thirty days before.'), (235, 'Only one message a day', 'expiry_alert', 'Ten expiry alerts came at once, they are one message at 9 in the morning.')]),
  ('pantry/search.py', ['search_food', 'rank_hits'], ['history of the search box', 'search ka kaam pehle kab kiya tha', 'सर्च वाला काम पहले कब किया था'],
   [(45, 'Search', 'search_food', 'The search finds food by the start of its name.'), (160, 'Best first', 'rank_hits', 'The search puts food that is used often at the top.'), (245, 'Spelling mistakes', 'search_food', 'The search finds tomato also when tomatto is typed.')])]),
 'busline': dict(app='Busline', group='held out', other='colours,licence text,start picture,privacy page,sounds,credits'.split(','), features=[
  ('web/map.js', ['drawMap', 'moveBus'], ['the live map, everything we did on it', 'live map wala feature jo pehle banaya usme kya kya hua', 'लाइव मैप वाला फीचर कब कब अपडेट हुआ'],
   [(6, 'Live map', 'drawMap', 'The live map shows every bus as a dot.'), (75, 'No more jumping', 'moveBus', 'The buses jumped on the map, they glide from one place to the next.'), (205, 'Fewer requests', 'drawMap', 'The map loads only the part that is on the screen.')]),
  ('web/ticket.js', ['buyTicket', 'refundTicket'], ['the ticket refund we added earlier', 'ticket refund wala function pehle banaya tha, uske update', 'ticket refund वाला फंक्शन जो पहले बनाया था'],
   [(35, 'Buy a ticket', 'buyTicket', 'A ticket can be bought and stands under My tickets.'), (125, 'Money back', 'refundTicket', 'A ticket refund is possible until ten minutes before the bus leaves.'), (225, 'Do not pay twice', 'refundTicket', 'A double click made two refunds for one ticket, the second is ignored.')]),
  ('web/notify.js', ['sendDelay', 'quietHours'], ['delay notification feature, how did it get here', 'delay notification kab banaya aur kya change kiya', 'देरी वाला नोटिफिकेशन कब बनाया था'],
   [(55, 'Notification when a bus is late', 'sendDelay', 'A notification comes when the bus has a delay of more than five minutes.'), (145, 'Quiet at night', 'quietHours', 'No delay notification between 22 and 6.'), (255, 'Send again when it grows', 'sendDelay', 'A second notification comes when the delay doubles.')])])}
START = dt.datetime(2026, 1, 5, 10); iso = lambda t: t.strftime('%Y-%m-%dT%H:%M:%S.000Z')
def git(d, *a, at=None):
    e = dict(os.environ, GIT_AUTHOR_NAME='Dev', GIT_AUTHOR_EMAIL='dev@example.com', GIT_COMMITTER_NAME='Dev', GIT_COMMITTER_EMAIL='dev@example.com', GIT_CONFIG_GLOBAL=os.devnull)
    if at: e.update(GIT_AUTHOR_DATE=iso(at), GIT_COMMITTER_DATE=iso(at))
    return subprocess.run(['git', '-C', str(d), *a], env=e, capture_output=True, text=True, encoding='utf-8', check=True).stdout.strip()
def make(W, key):
    p = P[key]; r = random.Random(key); code = W / key / 'code' / key; code.mkdir(parents=True); home = W / key / 'home'; git(code, 'init', '-q', '-b', 'main'); js = p['features'][0][0].endswith('.js'); ver = {}
    def fn(name, v): n = v * 3 + 2; return (f'function {name}(value) {{\n' + ''.join(f'  value = value + {i * n};\n' for i in range(6)) + '  return value;\n}\n') if js else (f'def {name}(value):\n    """Part of the app.\n\n    More about it.\n    """\n' + ''.join(f'    value = value + {i * n}\n' for i in range(6)) + '    return value\n')
    def put(path, names): f = code / path; f.parent.mkdir(parents=True, exist_ok=True); f.write_text('\n'.join(fn(n, ver.get(n, 0)) for n in names), 'utf-8')
    events = []; truth = {}
    for i, (path, names, qs, life) in enumerate(p['features']):
        for k, (day, title, name, said) in enumerate(life): events.append((START + dt.timedelta(days=day), title, path, names if k == 0 else [name], names, said, (i, k)))
    for j in range(70): o = r.choice(p['other']); events.append((START + dt.timedelta(days=r.randrange(1, 262), hours=r.randrange(1, 9)), r.choice(['Change {}', 'Nicer {}', 'Fix {}', 'Clean up {}']).format(o), ('web/' if js else 'src/') + 'part_' + o.replace(' ', '_') + ('.js' if js else '.py'), ['show_' + o.replace(' ', '_')], ['show_' + o.replace(' ', '_')], f'The {o} is done, nothing else changed.', None))
    for n, (t, title, path, changed, names, said, who) in enumerate(sorted(events, key=lambda e: e[0])):
        for x in changed: ver[x] = ver.get(x, 0) + 1
        put(path, [x for x in names if x in ver or who is None or who[1] == 0]); git(code, 'add', '-A'); git(code, 'commit', '-qm', title, at=t)
        if who: truth[who] = (git(code, 'rev-parse', '--short=7', 'HEAD'), said)
        sid = f'{n:08x}-1111-4111-a111-{r.randrange(16**12):012x}'; turns = [('user', 'please go on with the ' + r.choice(p['other'])), ('assistant', 'Looked at it, it is fine as it is.')] * r.randrange(1, 5) + [('user', 'ok do this one now'), ('assistant', said)]
        f = home / '.claude/projects' / key / f'{sid}.jsonl'; f.parent.mkdir(parents=True, exist_ok=True); at = t - dt.timedelta(minutes=2 * len(turns) + 1); L = []
        for m, (role, text) in enumerate(turns): L.append(json.dumps(dict(type='user' if role == 'user' else 'assistant', uuid=f'{n}-{m}', sessionId=sid, cwd=str(code), timestamp=iso(at + dt.timedelta(minutes=2 * m)), message=dict(role=role, content=[dict(type='text', text=text)]))))
        f.write_text('\n'.join(L) + '\n', 'utf-8')
    return [dict(dev=key, group=p['group'], lang=lang, q=qs[l], path=path, names=names, commits=[truth[i, k][0] for k in range(len(life))], said=[truth[i, k][1] for k in range(len(life))]) for i, (path, names, qs, life) in enumerate(p['features']) for l, lang in enumerate(['English', 'Hinglish', 'Hindi'])]
def score(q, text): return dict(commits=sum(h in text for h in q['commits']) / len(q['commits']), said=sum(s[:45] in text for s in q['said']) / len(q['said']), code=float(Path(q['path']).name in text and any(n in text for n in q['names'])), wrong=len({h for h in re.findall(r'\b[0-9a-f]{7}\b', text)} & q['others']), tokens=len(text) // 4)
def run(a):
    W, exe, key = a; qs = make(W, key); code = W / key / 'code' / key; env = dict(os.environ, PEBBLES_HOME=str(W / key / 'home'), PEBBLES_DATA=str(W / key / 'data')); every = set(git(code, 'log', '--format=%h', '--abbrev=7').split())
    for a in (['--import'], ['--test-access', 'Bench', 'technical'], ['--test-codemap', str(code)]): subprocess.run([exe, *a], env=env, capture_output=True, timeout=170)
    for q in qs:
        q['others'] = every - set(q['commits']); ask = f"{P[key]['app']}: {q['q']}"; t = time.time(); a = rpc(exe, env, [('feature_history', dict(feature=q['q'], project=key))])[0]; sec = time.time() - t; q['one'] = dict(score(q, a), seconds=round(sec, 2))
        # the tools that were there before: passages, the parts of the code, and Git searched for the words
        words = [w for w in re.findall(r'\w{4,}', q['q'].lower()) if w not in 'feature wala pehle banaya uske updates history built before earlier changes change everything happened made badla kahan kiya tell when over time some added'.split()]
        b = '\n'.join(rpc(exe, env, [('find_evidence', dict(query=q['q'], project=key)), ('find_feature', dict(feature=' '.join(words) or q['q'], project=key))])); q['before'] = score(q, b)
        g = '\n'.join(git(code, 'log', '-i', '--format=%h %ad %s', '--abbrev=7', '--name-only', f'--grep={w}') for w in words[:4]); q['git'] = score(q, g); q['text'] = a; q['others'] = []
    return qs
if __name__ == '__main__':
    W = Path(sys.argv[1]).resolve(); exe = str(Path(sys.argv[2]).resolve()); keys = sys.argv[3].split(',') if len(sys.argv) > 3 else list(P)
    with cf.ThreadPoolExecutor(4) as p: Q = [q for l in p.map(run, [(W, exe, k) for k in keys]) for q in l]
    (W / 'feature.json').write_text(json.dumps(Q, indent=1, ensure_ascii=False), 'utf-8')
    for g in ('tuning', 'held out'):
        for lang in ('English', 'Hinglish', 'Hindi', ''):
            X = [q for q in Q if q['group'] == g and lang in ('', q['lang'])]
            if X: print(f'{g:9}{lang or "all":9}', ' | '.join(f"{n}: commits {100 * st.mean(q[n]['commits'] for q in X):.0f}% said {100 * st.mean(q[n]['said'] for q in X):.0f}% code {100 * st.mean(q[n]['code'] for q in X):.0f}% wrong {st.mean(q[n]['wrong'] for q in X):.1f} tok {st.mean(q[n]['tokens'] for q in X):.0f}" for n in ('one', 'before', 'git')), 's', round(st.mean(q['one']['seconds'] for q in X), 2))
