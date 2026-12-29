"""Makes the chat history of six made-up developers, in the real file formats of Claude Code, Codex and Antigravity.
Nothing in it comes from a real person. Same seed, same files: anybody can repeat the benchmark.   python make_world.py <folder>"""
import datetime as dt, json, random, sys
from pathlib import Path

# kind, question, words a right answer must hold (| = any of them), words that show an outdated or invented answer
DEVS = {
 'shop': dict(app='Harbor Books', cwd='C:/work/harbor-books', tech='React, Node, Postgres and Stripe',
  nouns='cart,checkout page,search box,order email,stock table,coupon form,book cover image,admin list,invoice PDF,shipping label,wish list,login page'.split(','),
  files='src/cart/useCart.ts,src/pages/Checkout.tsx,server/orders.js,server/mailer.js,src/api/client.ts,server/stock.js,src/pages/Search.tsx,db/migrations/014_coupons.sql'.split(','),
  facts=[
   ('old decision', 'Why did we drop Redis for the Harbor Books session store, and what did we use in its place?', ['memory|RAM|512', 'Postgres'], [],
     'After looking at the numbers: the small server has only 512 MB of RAM and Redis was pushed out by the kernel twice a day. Decision: sessions now live in a Postgres table called web_sessions, cleaned every hour. Redis is gone from docker-compose.'),
   ('changed value', 'What is the current free shipping limit in Harbor Books?', ['45'], ['is 30', 'is €30', '30 euro'],
     ['Free shipping starts at 30 euro. I set FREE_SHIPPING_FROM = 30 in server/orders.js.', 'Changed as you asked: free shipping now starts at 45 euro, because the parcel price went up. FREE_SHIPPING_FROM = 45, and the old limit of 30 is removed everywhere.']),
   ('helper report', 'Which exact version of the PDF library did the review of the Harbor Books invoice code find, and what was wrong with it?', ['2\\.13\\.1', 'leak|memory|font'], [],
     'Dependency review finished. server/invoice.js uses pdfkit pinned at 2.13.1. That release keeps every embedded font in memory, so each invoice leaks about 3 MB until the process restarts. Upgrading needs a change in registerFont.'),
   ('long answer', 'What retry rule did we agree for failed Stripe webhooks in Harbor Books?', ['5|five', '90'], [],
     'Webhook rule: a failed Stripe webhook is tried 5 times, 90 seconds apart, and then written to the table webhook_dead for a person to look at.'),
   ('bug cause', 'In Harbor Books, what caused books to appear twice in the cart, and which file was fixed?', ['useCart', 'StrictMode|strict mode|effect|twice'], [],
     'Found it. The duplicate line items came from an effect in src/cart/useCart.ts that ran twice under React StrictMode and added the pending item each time. I moved the merge into the reducer, so a second run changes nothing.'),
   ('two apps', 'For Harbor Books: on which day of the week does the stock sync run, and which supplier format does it read?', ['Tuesday', 'ONIX'], [],
     ['The stock sync job is scheduled for every Tuesday at 04:10, when the supplier has finished its own update.', 'The supplier file is ONIX 3.0 XML, not CSV. The parser is in server/stock.js and reads only the Product nodes.']),
   ('Hinglish question', 'Harbor Books me search slow kyu tha aur kaunsa index lagaya tha?', ['trigram|gin|pg_trgm', 'ILIKE|like|scan'], [],
     'The search took 2.4 s because title ILIKE did a full table scan. I added a GIN index with pg_trgm on books.title and it answers in 35 ms.'),
   ('file place', 'Where was the poster for the Harbor Books summer sale saved?', ['summer-sale-poster-v3\\.png'], [],
     'The poster is ready: C:\\work\\harbor-books\\design\\out\\summer-sale-poster-v3.png (1080x1350). Version 1 and 2 had the wrong date and were deleted.')]),
 'android': dict(app='Trailbuddy', cwd='D:/dev/trailbuddy', tech='Kotlin, Jetpack Compose and Room',
  nouns='map screen,route recorder,photo pin,offline tiles,step counter,settings page,share card,login screen,elevation chart,notification,widget,backup screen'.split(','),
  files='app/src/main/java/map/MapScreen.kt,app/src/main/java/track/RecorderService.kt,app/src/main/java/data/RouteDao.kt,app/build.gradle.kts,app/src/main/java/ui/ShareCard.kt,app/src/main/java/sync/BackupWorker.kt'.split(','),
  facts=[
   ('old decision', 'Why did Trailbuddy move away from Google Maps, and to which map library?', ['MapLibre', 'offline|price|cost|bill'], [],
     'We compared both. Google Maps does not allow saving tiles for offline hikes, and offline use is the point of the app. Decision: MapLibre with OpenStreetMap tiles.'),
   ('changed value', 'How often does Trailbuddy save a GPS point now?', ['8 ?s|8 sec|eight sec|8,?000'], ['every 3 sec', 'every 3 s'],
     ['The recorder stores a GPS point every 3 seconds (INTERVAL_MS = 3000).', 'Battery test done. The recorder now stores a point every 8 seconds, INTERVAL_MS = 8000 in RecorderService.kt. With the earlier 3 seconds a day hike used 41% of the battery.']),
   ('helper report', 'What did the review of the Trailbuddy release build say about the minimum Android version and the blocking permission?', ['26', 'ACCESS_BACKGROUND_LOCATION|background location'], [],
     'Release build review: minSdk is 26, targetSdk 35. The Play upload is blocked by ACCESS_BACKGROUND_LOCATION, which is in the manifest although the recorder runs as a foreground service. Remove that line.'),
   ('long answer', 'What naming scheme did we settle on for Trailbuddy backup files?', ['trail-|tb-', 'zst|zstd'], [],
     'Backup names: tb-<device>-<yyyymmdd>.zst, at most 14 kept per device, the oldest is removed first.'),
   ('bug cause', 'What made Trailbuddy lose the route after a phone call, and where was it fixed?', ['RecorderService', 'START_NOT_STICKY|sticky|null intent|restart'], [],
     'The route vanished because the system stopped the service during the call and RecorderService.kt returned START_NOT_STICKY, so it never came back. It now returns START_STICKY and reloads the open route from Room.'),
   ('two apps', 'For Trailbuddy: what colour is the marker for water places, and how many days do cached tiles stay?', ['teal|0E7C7B', '60'], [],
     ['Marker colours are final: water places are teal #0E7C7B, huts are brown, viewpoints are orange.', 'Tile cache: cached tiles stay for 60 days, then the worker removes them. The size limit is 400 MB.']),
   ('Hinglish question', 'Trailbuddy ka app open hone me time kyu lag raha tha aur kitna kam hua?', ['font|main thread|emoji', '0\\.7|700'], [],
     'Cold start took 3.1 s because the emoji font was loaded on the main thread before the first frame. It is loaded later now and the start takes 0.7 s.'),
   ('file place', 'Where is the signed release APK of Trailbuddy 1.8?', ['trailbuddy-1\\.8-signed\\.apk'], [],
     'Signed build finished: D:\\dev\\trailbuddy\\release\\out\\trailbuddy-1.8-signed.apk, 18.2 MB.')]),
 'data': dict(app='Soilsense', cwd='C:/lab/soilsense', tech='Python, pandas, LightGBM and FastAPI',
  nouns='moisture model,sensor import,weather join,training script,report chart,API route,missing values,feature table,alert rule,unit test,dashboard,cron job'.split(','),
  files='soil/train.py,soil/clean.py,soil/features.py,api/main.py,soil/weather.py,reports/plot.py,tests/test_clean.py,soil/alerts.py'.split(','),
  facts=[
   ('old decision', 'Why does Soilsense use LightGBM and not the LSTM?', ['LightGBM', 'small|few|rows|overfit|explain'], [],
     'The LSTM overfits: we only have 11,400 rows from 9 fields. LightGBM gives a lower error (2.8 against 4.1) and can be explained to the farmers. Decision: LightGBM stays, the LSTM branch is closed.'),
   ('changed value', 'At what soil moisture does Soilsense send the dry alert today?', ['17'], ['is 22', 'below 22'],
     ['The dry alert is sent below 22 percent moisture. DRY_LIMIT = 22 in soil/alerts.py.', 'The farmers got too many messages, so DRY_LIMIT is now 17 percent. The former limit of 22 is only in the old reports.']),
   ('helper report', 'What did the data check of the Soilsense sensors say about the broken sensor and the share of missing rows?', ['S-?14', '6\\.3'], [],
     'Data check complete. Sensor S-14 repeats the value 0.31 since 2 June and has to be excluded. Over all sensors 6.3 percent of the rows are missing, mostly at night.'),
   ('long answer', 'Which split did we choose to validate the Soilsense model?', ['field|GroupKFold', '2025|season|last'], [],
     'Validation split: GroupKFold by field, and the whole 2025 season is kept aside as the final test. No random split, because neighbouring hours leak.'),
   ('bug cause', 'Why were the Soilsense predictions shifted by hours, and which file was fixed?', ['weather\\.py', 'UTC|time ?zone|timezone'], [],
     'The weather service sends UTC and the sensors send local time, so the join in soil/weather.py was off by 5.5 hours. Both are turned into UTC before the join now, and a test covers it.'),
   ('two apps', 'For Soilsense: on which port does the API run, and how long are raw readings kept?', ['8077', '18 months|18-month|18 month'], [],
     ['The API listens on port 8077, because 8000 is taken by the lab wiki.', 'Retention: raw readings are kept for 18 months, daily means forever.']),
   ('Hinglish question', 'Soilsense ki training itni slow kyu thi aur kaise fast hui?', ['parquet', 'csv|parse|read'], [],
     'Most of the 14 minutes went into reading the CSV files again for every fold. The features are stored once as parquet now and the training takes 95 seconds.'),
   ('file place', 'Where was the Soilsense report PDF for the co-op saved?', ['coop-report-june\\.pdf'], [],
     'The report is done: C:\\lab\\soilsense\\reports\\out\\coop-report-june.pdf, 12 pages.')]),
 'game': dict(app='Lantern Keep', cwd='E:/games/lantern-keep', tech='Godot and GDScript',
  nouns='enemy path,lantern light,save slot,boss fight,tile map,main menu,jump feel,door puzzle,sound mix,inventory bar,camera shake,rain effect'.split(','),
  files='player/player.gd,enemy/ghost.gd,world/light_map.gd,save/save_game.gd,ui/menu.gd,world/rain.gdshader,enemy/boss.gd,world/doors.gd'.split(','),
  facts=[
   ('old decision', 'Why did we give up multiplayer in Lantern Keep?', ['light|sync|bandwidth|desync', 'single|solo|cut|co-op|drop'], [],
     'After the prototype: the dynamic light map would have to be synchronised every frame, about 900 KB per second for each player, and two people cannot carry one lantern anyway. Decision: Lantern Keep is single player, the network code is deleted.'),
   ('changed value', 'How long does a full lantern burn in Lantern Keep now?', ['140'], ['is 90', '90 seconds now'],
     ['A full lantern burns for 90 seconds (OIL_SECONDS = 90).', 'Testers felt rushed, so a full lantern now burns 140 seconds. OIL_SECONDS = 140 in player/player.gd, the earlier 90 is gone.']),
   ('helper report', 'What did the performance check of Lantern Keep name as the slowest part, and how many milliseconds did it take?', ['light_map|light map', '11\\.4'], [],
     'Performance check: the slowest part of a frame is world/light_map.gd with 11.4 ms, because it redraws all 220 lights. Next is the rain shader with 2.1 ms.'),
   ('long answer', 'What rule did we fix for ghosts and mirrors in Lantern Keep?', ['mirror', '4|four'], [],
     'Ghost rule: a ghost that sees itself in a mirror freezes for 4 seconds and drops its key. This works once per room.'),
   ('bug cause', 'Why did save slot 2 get empty in Lantern Keep, and which file has the fix?', ['save_game', 'quit|temp|rename|written|half|interrupt'], [],
     'Slot 2 was emptied when the game was closed while saving: save/save_game.gd opened the real file for writing at once. It writes a temporary file and renames it at the end now.'),
   ('two apps', 'For Lantern Keep: how many rooms has the final map, and which key opens the hint page?', ['37', '\\bH\\b|H key|key H'], [],
     ['The final map has 37 rooms, 6 of them secret.', 'The hint page opens with the H key, or with the left shoulder button on a pad.']),
   ('Hinglish question', 'Lantern Keep me jump ajeeb kyu lagta tha aur kya change kiya?', ['gravity|coyote|fall', '0\\.1|100|1\\.6'], [],
     'The jump felt floaty because gravity was the same up and down. Falling now uses 1.6 times the gravity, and there is a coyote time of 0.1 s.'),
   ('file place', 'Where was the Lantern Keep trailer saved?', ['lantern-trailer-final\\.mp4'], [],
     'The trailer is rendered: E:\\games\\lantern-keep\\press\\lantern-trailer-final.mp4, 58 seconds, 1080p.')]),
}
# written after the search was finished, and measured once
DEVS['hive'] = dict(app='Hive Watch', cwd='', tech='C++, ESP32 and MQTT',
  nouns='scale reading,wifi reconnect,battery gauge,web panel,temperature probe,firmware upload,LED pattern,log buffer,queen alert,config page,deep sleep,case drawing'.split(','),
  files='src/main.cpp,src/scale.cpp,src/net/mqtt.cpp,src/power.cpp,web/panel.js,lib/probe/probe.h,platformio.ini,src/alerts.cpp'.split(','),
  facts=[
   ('old decision', 'Why did Hive Watch switch from WiFi to LoRa for the outer hives?', ['LoRa', '340|range|far|reach|distance|metre|meter'], [], 'Measured it in the field: the outer hives are 340 metres from the house and the WiFi signal ends at 90. Decision: the outer hives talk over LoRa on 868 MHz, only the gateway uses WiFi.'),
   ('changed value', 'How often do the hives of Hive Watch report their weight at present?', ['20 ?min|twenty'], ['every 5 min'], ['Each hive reports its weight every 5 minutes, REPORT_EVERY = 300.', 'The battery only lasted 11 days, so each hive reports its weight every 20 minutes from now on. REPORT_EVERY = 1200 replaces the earlier 300.']),
   ('helper report', 'Which pin conflict did the board review of Hive Watch find?', ['GPIO ?12', 'boot|flash|strap'], [], 'Board review done. The load cell clock sits on GPIO12, which is a strapping pin: when it is high at power on, the chip selects the wrong flash voltage and does not boot. Move the clock to GPIO27.'),
   ('long answer', 'What did we plan as the calibration steps for the Hive Watch scale?', ['2 ?kg|two kilo', '10 kg|ten kilo'], [], 'Calibration: tare with an empty plate, then a 2 kg weight, then a 10 kg weight, and store the factor with the temperature of that moment.'),
   ('bug cause', 'Why did Hive Watch restart by itself at night, and where was that repaired?', ['mqtt', 'watchdog|block'], [], 'The nightly restarts came from the watchdog: src/net/mqtt.cpp waited up to 15 s for the broker and blocked the loop. The connect runs in small steps now and never waits longer than 200 ms.'),
   ('two apps', 'For Hive Watch: what does a red double blink mean, and how many days of readings fit into the memory?', ['probe|sensor', '26'], [], ['LED codes: red double blink means the temperature probe is missing, a slow green pulse means all is well.', 'The ring buffer holds 26 days of readings before the oldest are overwritten.']),
   ('Hinglish question', 'Hive Watch ki battery jaldi kyu khatam ho rahi thi aur ab kitne din chalti hai?', ['sleep|regulator|LED', '74'], [], 'The battery drained fast because the voltage regulator kept drawing 9 mA in deep sleep. With the new regulator the battery lasts 74 days.'),
   ('file place', 'Where is the drawing of the Hive Watch case for the 3D printer?', ['hive-case-v5\\.stl'], [], 'The case is exported: C:\\make\\hive-watch\\cad\\hive-case-v5.stl, wall 2.4 mm, prints without supports.')])
DEVS['school'] = dict(app='Class Rota', cwd='', tech='Django, HTMX and SQLite',
  nouns='timetable grid,teacher list,room picker,absence form,print view,parent mail,import of pupils,swap request,holiday calendar,admin page,search field,week view'.split(','),
  files='rota/models.py,rota/views.py,rota/solver.py,templates/week.html,rota/imports.py,static/print.css,rota/mail.py,rota/tests/test_solver.py'.split(','),
  facts=[
   ('old decision', 'Why does Class Rota use SQLite and not Postgres?', ['SQLite', 'one|single|backup|copy|file|small|server'], [], 'Each school runs its own small copy with at most 40 users, and a backup is just one file that the secretary can copy. Decision: we stay with SQLite and switch on WAL mode.'),
   ('changed value', 'What is the latest time a swap request can be sent in Class Rota today?', ['19:00|7 ?pm'], ['until 17:00'], ['Swap requests are accepted until 17:00 of the day before.', 'Teachers asked for more time: swap requests are accepted until 19:00 of the day before. SWAP_UNTIL was 17:00 until now.']),
   ('helper report', 'What did the security review of Class Rota find in the import of pupils?', ['zip|\\.\\./|path', 'imports'], [], 'Security review: rota/imports.py unpacks the uploaded ZIP with extractall, so a file name with ../ can leave the folder. Check every name first. No other serious finding.'),
   ('long answer', 'In which order does the Class Rota solver fill the week?', ['lab', 'part-time|part time'], [], 'Solver order: first lessons that need the lab, then teachers who work part-time, then double lessons, and all the rest at the end.'),
   ('bug cause', 'Why did parents get the Class Rota mail twice, and which file was corrected?', ['mail\\.py', 'worker|two process|signal|both'], [], 'Parents got two mails because gunicorn ran two workers and each of them started the timer in rota/mail.py. Now a row in the table mail_lock decides who sends.'),
   ('two apps', 'For Class Rota: how many lessons per day are allowed for one class, and what paper size does the print view use?', ['8|eight', 'A3'], [], ['Limit: one class has at most 8 lessons per day, the solver rejects more.', 'The print view is laid out for A3 landscape, because A4 was not readable on the wall.']),
   ('Hinglish question', 'Class Rota me timetable banne me itna time kyu lagta tha aur kaise fast kiya?', ['room|conflict|query|database', 'bitmask|bit mask|memory|0\\.8|set'], [], 'Building the timetable took 50 s because every try asked the database for free rooms. The rooms are kept as bitmasks in memory now and it takes 0.8 s.'),
   ('file place', 'Where was the handbook PDF for the Class Rota teachers put?', ['teacher-handbook-2026\\.pdf'], [], 'The handbook is finished: D:\\web\\class-rota\\docs\\teacher-handbook-2026.pdf, 14 pages with pictures.')])
ASK = ['the {n} looks wrong on small screens, can you check', 'please clean up the code of the {n}', 'write a test for the {n}', 'the {n} is slow sometimes', 'explain how the {n} works', 'rename things in the {n} so they are easier to read', 'the {n} shows an old value after a change', 'can we make the {n} nicer', 'what is left to do for the {n}']
SAY = ['I looked at the {n}. The part in {f} did two things at once, so I split it into two functions. Nothing changes for the user.', 'The {n} is covered by three tests now. They are next to {f}. All of them pass.', 'I measured the {n}: {a} ms before and {b} ms after. The change is in {f}.', 'The {n} gets its data from {f}. It asks once, keeps the answer for {a} seconds and asks again after a change.', 'Done. The spacing of the {n} follows the same steps as the other pages now, see {f}.', 'There were {b} warnings about the {n}. I fixed them in {f} and left the behaviour as it was.', 'I would keep the {n} as it is for now. A change in {f} would touch {b} other places, and the gain is small.', 'Open points for the {n}: an empty state, a limit of {a} entries, and one comment in {f} that is out of date.']

def make(root, seed=11):
    qs = []
    for d, w in DEVS.items():
        r = random.Random(f'{seed}{d}'); home = Path(root) / d / 'home'; n = [0]; name = w['app']; slug = name.lower().replace(' ', '-')
        code = Path(root).resolve() / d / 'code' / slug; (code / '.git').mkdir(parents=True, exist_ok=True); (code / '.git/HEAD').write_text('ref: refs/heads/main\n'); w = {**w, 'cwd': str(code).replace('\\', '/')}
        iso = lambda t: t.strftime('%Y-%m-%dT%H:%M:%S.000Z')
        def uid(): n[0] += 1; return f'{n[0]:08x}-{r.randrange(16**4):04x}-4{r.randrange(16**3):03x}-a{r.randrange(16**3):03x}-{r.randrange(16**12):012x}'
        def fill(s): return s.format(n=r.choice(w['nouns']), f=r.choice(w['files']), a=r.randrange(12, 900), b=r.randrange(2, 60))
        def talk(k): return [x for _ in range(k) for x in ((fill('user:' + r.choice(ASK)), None), ('ai:' + ' '.join(fill(s) for s in r.sample(SAY, r.randrange(2, 5))), None))]
        def bulk(k): return '\n'.join(f'{i:5d}  {fill(r.choice(SAY))}' for i in range(k))  # what a tool printed
        def write(app, day, turns, helper=None):
            t = day.replace(hour=r.randrange(8, 20), minute=r.randrange(60)); sid = uid(); L = []; title = f'{name}: ' + r.choice(w['nouns'])
            step = 0
            for x, _ in turns:
                role, text = x.split(':', 1); t += dt.timedelta(seconds=r.randrange(30, 400)); step += 1; tool = role == 'ai' and r.random() < .55
                if app == 'Claude':
                    L.append(dict(type='user' if role == 'user' else 'assistant', uuid=uid(), sessionId=sid, cwd=w['cwd'], timestamp=iso(t), message=dict(role=role, content=[dict(type='text', text=text)])))
                    if tool: i = uid(); L += [dict(type='assistant', uuid=uid(), sessionId=sid, cwd=w['cwd'], timestamp=iso(t), message=dict(role='assistant', content=[dict(type='tool_use', id=i, name='Read', input=dict(file_path=w['cwd'] + '/' + r.choice(w['files'])))])), dict(type='user', uuid=uid(), sessionId=sid, cwd=w['cwd'], timestamp=iso(t), message=dict(role='user', content=[dict(type='tool_result', tool_use_id=i, content=bulk(r.randrange(20, 160)))]))]
                elif app == 'Codex':
                    L.append(dict(type='response_item', timestamp=iso(t), payload=dict(type='message', id='msg_' + uid(), role='user' if role == 'user' else 'assistant', content=[dict(type='input_text' if role == 'user' else 'output_text', text=text)])))
                    if tool: i = 'call_' + uid(); L += [dict(type='response_item', timestamp=iso(t), payload=dict(type='function_call', name='shell', call_id=i, arguments=json.dumps(dict(command=['cat', r.choice(w['files'])])))), dict(type='response_item', timestamp=iso(t), payload=dict(type='function_call_output', call_id=i, output=bulk(r.randrange(20, 160))))]
                else:
                    e = dict(step_index=step, type='USER_INPUT' if role == 'user' else 'PLANNER_RESPONSE', created_at=iso(t), content=text)
                    if tool: e['tool_calls'] = [dict(name='view_file', args=dict(AbsolutePath=(w['cwd'] + '/' + r.choice(w['files'])).replace('/', '\\')))]
                    L.append(e)
                    if tool: step += 1; L.append(dict(step_index=step, type='VIEW_FILE', created_at=iso(t), content=bulk(r.randrange(20, 160))))
            if app == 'Claude': f = home / '.claude/projects' / slug / f'{sid}.jsonl'; L.append(dict(type='ai-title', aiTitle=title, sessionId=sid))
            elif app == 'Codex': f = home / '.codex/sessions' / t.strftime('%Y/%m/%d') / f'rollout-{t:%Y-%m-%dT%H-%M-%S}-{sid}.jsonl'; L.insert(0, dict(type='session_meta', timestamp=iso(t), payload=dict(id=sid, cwd=w['cwd'])))
            else: f = home / '.gemini/antigravity/brain' / sid / '.system_generated/logs/transcript_full.jsonl'
            f.parent.mkdir(parents=True, exist_ok=True); f.write_text('\n'.join(json.dumps(x, ensure_ascii=False) for x in L) + '\n', 'utf-8')
            if helper:
                h = f.parent / sid / 'subagents' / f'agent-{uid()[:8]}.jsonl'; h.parent.mkdir(parents=True)
                h.write_text('\n'.join(json.dumps(x) for x in [dict(type='user', uuid=uid(), isSidechain=True, cwd=w['cwd'], timestamp=iso(t), message=dict(role='user', content='Look into it and report.')), dict(type='user', uuid=uid(), isSidechain=True, timestamp=iso(t), message=dict(role='user', content=[dict(type='tool_result', tool_use_id='x', content=bulk(300))])), dict(type='assistant', uuid=uid(), isSidechain=True, cwd=w['cwd'], timestamp=iso(t), message=dict(role='assistant', content=[dict(type='text', text=helper)]))]) + '\n', 'utf-8')
        start = dt.datetime(2026, 1, 12); day = lambda a, b: start + dt.timedelta(days=r.randrange(a, b)); apps = ['Claude', 'Codex', 'Antigravity']
        for i in range(90): write(apps[i % 3], day(0, 300), talk(r.randrange(2, 26)))
        def around(fact, q, deep=8): return talk(r.randrange(2, deep)) + [('user:' + q, None), ('ai:' + fact, None)] + talk(r.randrange(2, deep))
        for i, (kind, q, need, bad, fact) in enumerate(w['facts']):
            app = apps[(i + len(d)) % 3]
            if kind == 'changed value': write('Codex', day(20, 60), around(fact[0], 'set this up as we said')); write('Antigravity', day(230, 280), around(fact[1], 'change this please, it does not fit any more'))
            elif kind == 'two apps': write('Claude', day(100, 140), around(fact[0], 'fix this as we discussed')); write('Codex', day(150, 200), around(fact[1], 'and settle this one too'))
            elif kind == 'helper report': write('Claude', day(60, 200), talk(6) + [('user:let a helper look into this and tell me when it is finished', None), ('ai:The helper has finished. Its report is saved with it.', None)] + talk(6), helper=fact)
            elif kind == 'long answer': para = [' '.join(fill(s) for s in r.sample(SAY, 4)) for _ in range(60)]; para.insert(33, fact); write('Codex', day(60, 200), around('Here is the whole plan.\n\n' + '\n\n'.join(para), 'write down the whole plan', 5))
            elif kind == 'bug cause': write('Claude', day(80, 220), talk(150) + [('user:it happens again, please find the reason', None), ('ai:' + fact, None)] + talk(60))
            elif kind == 'old decision': write(app, day(0, 15), around(fact, 'so what do we do then? decide'))
            else: write(app, day(40, 260), around(fact, 'can you do this now'))
            qs.append(dict(id=f'{d}-{i + 1}', dev=d, app=name, kind=kind, q=q, need=need, bad=bad))
    (Path(root) / 'questions.json').write_text(json.dumps(qs, indent=1, ensure_ascii=False), 'utf-8'); return qs

if __name__ == '__main__': print(len(make(sys.argv[1])), 'questions')
