"""Charts and CSV files from the measured results.   python report.py <recall.json> <effort-chats.json> <code-tuning.json> <code-held.json> <output folder>"""
import csv, json, statistics as st, sys
from pathlib import Path
import matplotlib; matplotlib.use('Agg'); import matplotlib.pyplot as plt
R, C, T, H = (json.loads(Path(p).read_text('utf-8')) for p in sys.argv[1:5]); O = Path(sys.argv[5]); OLD, NEW = '2.33.1', 'new'
BLUE, ORANGE, AQUA, INK, GREY = '#257de0', '#f47230', '#00b894', '#191919', '#666666'
HELD = ('hive', 'school'); held = lambda i: i.split('-')[0] in HELD
plt.rcParams.update({'font.family': 'Segoe UI', 'font.size': 13, 'text.color': INK, 'axes.edgecolor': '#d0d0d0'})
def bars(file, title, sub, rows, fmt, top):
    """rows: (label, value, colour)"""
    fig, ax = plt.subplots(figsize=(10, 1.5 + 0.75 * len(rows)), dpi=150); y = range(len(rows))[::-1]
    ax.barh(list(y), [r[1] for r in rows], color=[r[2] for r in rows], height=0.55); ax.set_yticks(list(y), [r[0] for r in rows]); ax.set_xlim(0, top); ax.set_xticks([]); ax.tick_params(length=0)
    for k, r in zip(y, rows): ax.text(r[1] + top * 0.012, k, fmt(r[1]), va='center', fontweight='bold')
    [ax.spines[s].set_visible(False) for s in ('top', 'right', 'bottom')]; fig.text(0.02, 0.97, title, fontsize=17, fontweight='bold', va='top'); fig.text(0.02, 0.97 - 0.42 / fig.get_figheight(), sub, fontsize=11.5, color=GREY, va='top')
    fig.tight_layout(rect=(0, 0, 1, 1 - 0.8 / fig.get_figheight())); fig.savefig(O / file, facecolor='white'); plt.close(fig)
pct = lambda v: f'{v:.0f}%'
ev = lambda v, f: 100 * st.mean(r['evidence'] for r in R if r['version'] == v and f(r['id']))
bars('first-try.png', 'Is the answer there on the first try?', '16 questions about two made-up projects that were not used while improving the search. More is better.',
     [('Without Pebbles\n(word search in the history files)', 100 * st.mean(r['without']['first'] for r in C if held(r['id'])), ORANGE), ('Pebbles before (2.33.1)', ev(OLD, held), AQUA), ('Pebbles now (2.35.0)', ev(NEW, held), BLUE)], pct, 108)
X = [r for r in C if held(r['id'])]
bars('reading.png', 'How much must an AI read for one answer?', 'Average tokens per question, same 16 questions. Less is better.', [('Without Pebbles', st.mean(r['without']['tokens'] for r in X), ORANGE), ('Pebbles now (2.35.0)', st.mean(r[NEW]['tokens'] for r in X), BLUE)], lambda v: f'{v:,.0f} tokens', 62000)
cf = lambda d, v: 100 * sum(r['found'] * r['right'] for r in d if r['version'] == v) / sum(r['right'] for r in d if r['version'] == v)
bars('code-callers.png', '"Who uses this function?" How many of them are found', '8 functions of two open source projects (rich, paramiko) not used while fixing. More is better.', [('Pebbles before (2.33.1)', cf(H, OLD), AQUA), ('Pebbles now (2.35.0)', cf(H, NEW), BLUE)], pct, 108)
N = [r for r in H if r['version'] == NEW]
bars('code-reading.png', 'How much must an AI read to find them?', 'Average tokens per function, same 8 functions. Less is better.', [('Without Pebbles\n(search, then read around each hit)', st.mean(r['tokens_without'] for r in N), ORANGE), ('Pebbles now (2.35.0)', st.mean(r['tokens_with'] for r in N), BLUE)], lambda v: f'{v:,.0f} tokens', 5000)
kinds = list(dict.fromkeys(r['kind'] for r in R)); val = lambda k, v: 100 * st.mean(r['evidence'] for r in R if r['kind'] == k and r['version'] == v); kinds.sort(key=lambda k: -val(k, NEW))
fig, ax = plt.subplots(figsize=(10, 7), dpi=150)
for i, k in enumerate(kinds):
    y = len(kinds) - i
    for v, c, d in ((OLD, AQUA, -0.19), (NEW, BLUE, 0.19)): ax.barh(y + d, val(k, v), color=c, height=0.34, label={OLD: 'Before (2.33.1)', NEW: 'Now (2.35.0)'}[v] if i == 0 else None); ax.text(val(k, v) + 1, y + d, pct(val(k, v)), va='center', fontsize=11)
ax.set_yticks([len(kinds) - i for i in range(len(kinds))], [k[0].upper() + k[1:] for k in kinds]); ax.set_xticks([]); ax.set_xlim(0, 108); ax.tick_params(length=0); [ax.spines[s].set_visible(False) for s in ('top', 'right', 'bottom')]
h, l = ax.get_legend_handles_labels(); fig.legend(h[::-1], l[::-1], loc='upper right', bbox_to_anchor=(0.98, 0.9), frameon=False, ncol=2); fig.text(0.02, 0.975, 'Strong and weak kinds of questions', fontsize=17, fontweight='bold', va='top'); fig.text(0.02, 0.92, 'Answer found on the first try, 6 questions of each kind (all 48).', fontsize=11.5, color=GREY, va='top'); fig.tight_layout(rect=(0, 0, 1, 0.87)); fig.savefig(O / 'kinds.png', facecolor='white')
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
