"""CSV files from the measured results.   python report.py <recall.json> <effort-chats.json> <code-tuning.json> <code-held.json> <output folder>"""
import csv, json, statistics as st, sys
from pathlib import Path
R, C, T, H = (json.loads(Path(p).read_text('utf-8')) for p in sys.argv[1:5]); O = Path(sys.argv[5]); OLD, NEW = '2.33.1', 'new'
HELD = ('hive', 'school'); held = lambda i: i.split('-')[0] in HELD
ev = lambda v, f: 100 * st.mean(r['evidence'] for r in R if r['version'] == v and f(r['id']))
X = [r for r in C if held(r['id'])]
cf = lambda d, v: 100 * sum(r['found'] * r['right'] for r in d if r['version'] == v) / sum(r['right'] for r in d if r['version'] == v)
N = [r for r in H if r['version'] == NEW]
def save(name, head, rows):
    with open(O / name, 'w', newline='', encoding='utf-8') as f: w = csv.writer(f); w.writerow(head); w.writerows(rows)
by = {(r['id'], r['version']): r for r in R}; s = lambda i: 'not seen while improving' if held(i) else 'used while improving'
save('chats.csv', ['question', 'kind', 'group', 'without_first_try', 'pebbles_2.33.1_first_try', 'pebbles_2.35.0_first_try', 'without_found_in_the_end', 'pebbles_2.35.0_found_in_the_end', 'without_tokens_read', 'pebbles_2.35.0_tokens_read'],
     [[r['id'], r['kind'], s(r['id']), r['without']['first'], by[r['id'], OLD]['evidence'], by[r['id'], NEW]['evidence'], r['without']['found'], r[NEW]['found'], r['without']['tokens'], r[NEW]['tokens']] for r in C])
old = {(r['project'], r['name']): r for d in (T, H) for r in d if r['version'] == OLD}
save('code.csv', ['project', 'function', 'group', 'right_callers', 'found_2.33.1', 'found_2.35.0', 'wrong_extra_2.35.0', 'tokens_without', 'tokens_pebbles_2.35.0'],
     [[r['project'], r['name'], g, r['right'], round(old[r['project'], r['name']]['found'] * r['right']), round(r['found'] * r['right']), r['wrong'], r['tokens_without'], r['tokens_with']] for g, d in (('used while improving', T), ('not seen while improving', H)) for r in d if r['version'] == NEW])
allq = lambda i: True
save('summary.csv', ['measure', 'without_pebbles', 'pebbles_2.33.1', 'pebbles_2.35.0', 'better_is'], [
    ['chats: answer on first try %, 16 unseen questions', round(100 * st.mean(r['without']['first'] for r in X), 1), round(ev(OLD, held), 1), round(ev(NEW, held), 1), 'more'],
    ['chats: answer on first try %, all 48 questions', round(100 * st.mean(r['without']['first'] for r in C), 1), round(ev(OLD, allq), 1), round(ev(NEW, allq), 1), 'more'],
    ['chats: found in the end %, 16 unseen questions', round(100 * st.mean(r['without']['found'] for r in X), 1), '', round(100 * st.mean(r[NEW]['found'] for r in X), 1), 'more'],
    ['chats: average tokens read, 16 unseen questions', round(st.mean(r['without']['tokens'] for r in X)), '', round(st.mean(r[NEW]['tokens'] for r in X)), 'less'],
    ['chats: middle (median) tokens read, 16 unseen questions', st.median(r['without']['tokens'] for r in X), '', st.median(r[NEW]['tokens'] for r in X), 'less'],
    ['code: callers found %, 8 unseen functions', '', round(cf(H, OLD), 1), round(cf(H, NEW), 1), 'more'],
    ['code: average tokens, 8 unseen functions', round(st.mean(r['tokens_without'] for r in N)), '', round(st.mean(r['tokens_with'] for r in N)), 'less']])
print(open(O / 'summary.csv').read())
