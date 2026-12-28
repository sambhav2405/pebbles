"""How well Ask finds the right chat for people of other work and languages. All people and chats are made up.
Run: python tests/strangers.py <Pebbles.exe> [ask]   (with ask, the local AI also answers; needs PEBBLES_LLM)"""
import json, os, random, re, shutil, subprocess, sys, tempfile, time
from pathlib import Path
sys.stdout.reconfigure(encoding='utf-8')
EXE = str(Path(sys.argv[1]).resolve()); ROOT = Path(tempfile.mkdtemp(prefix='pebbles-str-')); MODEL = Path(os.environ.get('PEBBLES_TEST_MODEL') or Path(os.environ['LOCALAPPDATA']) / 'Pebbles/model'); bad = 0
# (what was said, how the AI ended, question in other words, what the answer must hold)
PEOPLE = {
 'nurse in Kenya, English': [
  ('My night shifts at the clinic move to Tuesdays and Fridays from January', 'I updated the rota: nights on Tuesday and Friday.', 'which days do I work late next year', 'Tuesday'),
  ('Our ward fridge for vaccines must stay between 2 and 8 degrees, make a log sheet', 'The log sheet has a row for morning and evening, limits 2 to 8 C.', 'what temperature do the vaccines need', '8'),
  ('I am saving for a used Toyota Vitz, budget 650,000 shillings', 'A 2014 Vitz fits that budget.', 'how much can I spend on a car', '650,000'),
  ('Wanjiru, my supervisor, wants the infection report by the 5th of each month', 'I set the report template with a reminder on the 3rd.', 'when is the infection report due', '5th'),
  ('make a chart of hand washing scores: March 61, April 74, May 83', 'The chart shows the rise from 61 to 83 percent.', 'did hand hygiene get better', '83'),
  ('My daughter Akinyi is allergic to peanuts, plan school lunches', 'Five lunches without peanuts are planned.', 'what must my child not eat', 'peanut')],
 'baker in Spain, Spanish': [
  ('Quiero abrir la segunda panadería en Triana en abril', 'Plan listo: apertura en Triana el 14 de abril.', '¿dónde abro el nuevo local?', 'Triana'),
  ('El horno grande consume 18 kW, ¿cuánto pago al mes?', 'Con 6 horas al día son unos 480 euros al mes.', '¿cuánto me cuesta la electricidad del horno?', '480'),
  ('La masa madre necesita reposar 14 horas a 5 grados', 'Apuntado en la receta: 14 horas en frío.', 'cuánto tiempo descansa la masa', '14'),
  ('Mi proveedor de harina ahora es Molinos Sierra, 0,62 euros el kilo', 'He cambiado el precio de la harina en la hoja.', '¿a quién compro la harina?', 'Molinos'),
  ('Haz una web sencilla con pedidos por WhatsApp', 'La web está lista en una página, los pedidos llegan por WhatsApp.', 'how do customers order online', 'WhatsApp'),
  ('Lucía trabaja los sábados, Marcos los domingos', 'El turno del fin de semana está hecho.', '¿quién viene el domingo?', 'Marcos')],
 'farmer in India, Hinglish': [
  ('gehu ki buwai 12 november ko ki thi, pani kab dena h', 'Pehla pani 21 din baad, yani 3 December ke aas paas.', 'maine wheat kab boya tha', '12 november'),
  ('tractor ka loan 14,500 rupaye mahina h, 3 saal ka', 'Kul 36 kist banengi.', 'har mahine kitni emi jati h', '14,500'),
  ('मेरी भैंस रोज़ 11 लीटर दूध देती है, हिसाब बना दो', 'महीने का करीब 330 लीटर बनता है।', 'buffalo kitna milk deti h', '11'),
  ('mandi me sarso ka bhav 5,650 chal rha h, bechu ya ruku', 'Agle hafte tak rukna thik ho sakta hai.', 'mustard ka rate kya tha', '5,650'),
  ('drip irrigation ki subsidy ka form bharna h, 55 percent milti h', 'Form ke liye jameen ke kagaz aur bank passbook chahiye.', 'सिंचाई पर सरकार कितनी मदद देती है', '55'),
  ('mera khet 4 bigha h or kuan sukh gya', 'Borewell ke liye pehle permission leni hogi.', 'kueye ka kya hua', 'sukh')]}
A = 'plan write fix explain compare translate shorten check list draw'.split(); B = 'a letter to the school|the poem about rain|my phone settings|a birthday speech|the train timetable|a noodle recipe|the maths homework|a football table|the garden photos|an old song|the rent contract|a travel plan for the coast|the kitchen shelf|a film review|the news about space|a workout for beginners|the wifi router|a short story|the holiday budget|an email to the bank'.split('|')
def person(who, facts):
    d = ROOT / re.sub(r'\W+', '-', who); home, data = d / 'home', d / 'data'; home.mkdir(parents=True); data.mkdir(); env = {**os.environ, 'PEBBLES_HOME': str(home), 'PEBBLES_DATA': str(data)}; env.pop('PEBBLES_PERSONAL', None); env['PEBBLES_PERSONAL'] = '1'; env['PEBBLES_MODEL'] = str(MODEL) if MODEL.exists() else str(d / 'none')
    rnd = random.Random(who); l = [[(f'{x} {y}, version {n}', f'Here it is. I {x}ed {y} and kept it short.')] for n, (x, y) in enumerate([(x, y) for x in A for y in B])]; rnd.shuffle(l); l = l[:150]
    for q, a, *_ in facts:  # each fact stands in the middle of a longer chat about something else
        l.append([(f'{rnd.choice(A)} {rnd.choice(B)}', 'Done.'), (q, a), (f'thanks, now {rnd.choice(A)} {rnd.choice(B)}', 'Done.')])
    rnd.shuffle(l); p = home / '.claude/projects/x'; p.mkdir(parents=True)
    for i, turns in enumerate(l):
        t0 = time.time() - 86400 * (200 - i); o = []
        for k, (q, a) in enumerate(turns): o += [dict(type=r, uuid=f'{i}-{k}{r}', cwd='', timestamp=time.strftime('%Y-%m-%dT%H:%M:%SZ', time.gmtime(t0 + k * 60)), message=dict(content=[dict(type='text', text=t)])) for r, t in (('user', q), ('assistant', a))]
        (p / f's{i}.jsonl').write_text('\n'.join(json.dumps(x, ensure_ascii=False) for x in o) + '\n', 'utf-8')
    def run(*a, t=200, **e): r = subprocess.run([EXE, *map(str, a)], env={**env, **e}, capture_output=True, timeout=t); return (r.stdout + r.stderr).decode('utf-8', 'replace')
    run('--import'); run('--learn') if MODEL.exists() else None; return run
try:
    from concurrent.futures import ThreadPoolExecutor
    with ThreadPoolExecutor(3) as ex: runs = dict(zip(PEOPLE, ex.map(lambda w: person(w, PEOPLE[w]), PEOPLE)))
    for who, facts in PEOPLE.items():
        for pc in (('strong PC', {}), ('no graphics card', {'PEBBLES_TEST_PC': '0,16'})):
            f = ROOT / 'q.txt'; f.write_text('\n'.join(x[2] for x in facts), 'utf-8'); r = runs[who]('--finds', 'find-light' if pc[1] else 'find', f, **pc[1]).split('=== ')[1:]
            miss = [ask for x, (q, a, ask, want) in zip(r, facts) if want.lower() not in x.split('<notes>')[-1].split('</notes>')[0].lower()] if len(r) == len(facts) else [r]
            if miss and 'show' in sys.argv: [print(x[-2600:]) for x in r if x.split('\n')[0].strip() in miss]
            print(f'{who}, {pc[0]}: {len(facts) - len(miss)} of {len(facts)}{" missed " + str(miss) if miss else ""}', flush=True); bad += len(miss) > (1 if MODEL.exists() else 4)
        if 'ask' in sys.argv:
            f = ROOT / 'q.txt'; f.write_text('\n'.join(x[2] for x in facts), 'utf-8'); r = runs[who]('--asks', os.environ.get('PEBBLES_TEST_AI', '4b'), f, t=500).split('=== ')[1:]
            for x, (q, a, ask, want) in zip(r, facts): s = x.split('\n', 2)[2].split('\n   [')[0].strip(); print(('  right ' if want.lower() in s.lower() else '  CHECK ') + re.search(r'\d+ ms', x)[0], '|', ask, '|', s[:200])
finally: shutil.rmtree(ROOT, ignore_errors=True)
print('ok' if not bad else f'{bad} failed'); sys.exit(bad > 0)
