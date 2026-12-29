"""Chart and CSV of feature.py.   python feature_report.py <output folder> <feature.json> ..."""
import csv, json, statistics as st, sys
import matplotlib; matplotlib.use('Agg'); import matplotlib.pyplot as plt
Q = [q for p in sys.argv[2:] for q in json.load(open(p, encoding='utf-8'))]; X = [q for q in Q if q['group'] == 'held out']; O = sys.argv[1]
plt.rcParams.update({'font.family': 'Segoe UI', 'font.size': 13, 'text.color': '#191919', 'axes.edgecolor': '#d0d0d0'}); fig, ax = plt.subplots(figsize=(10, 6), dpi=150)
S = [('git', '#f47230', 'Without Pebbles (words searched in Git)'), ('before', '#00b894', 'Pebbles, older search tools'), ('one', '#257de0', 'Pebbles 2.36.0 (one question)')]; K = [('commits', 'Code changes found'), ('said', 'What was said about them'), ('code', 'Where the code is now')]
for i, (k, name) in enumerate(K):
    for j, (s, c, lab) in enumerate(S): y = (len(K) - i) * 1.0 + 0.27 * (1 - j); v = 100 * st.mean(q[s][k] for q in X); ax.barh(y, v, color=c, height=0.25, label=lab if i == 0 else None); ax.text(v + 1, y, f'{v:.0f}%', va='center', fontsize=12, fontweight='bold')
ax.set_yticks([3, 2, 1], [n for _, n in K]); ax.set_xticks([]); ax.set_xlim(0, 108); ax.tick_params(length=0); [ax.spines[s].set_visible(False) for s in ('top', 'right', 'bottom')]
fig.text(0.02, 0.97, '"The feature we built earlier": how much of its story is found', fontsize=17, fontweight='bold', va='top'); fig.text(0.02, 0.9, f'{len(X)} questions in English, Hinglish and Hindi about two made-up projects not used while building. More is better.', fontsize=11.5, color='#666666', va='top')
fig.legend(loc='lower left', bbox_to_anchor=(0.01, 0.0), ncol=3, frameon=False, fontsize=10.5); fig.tight_layout(rect=(0, 0.06, 1, 0.87)); fig.savefig(O + '/feature-story.png', facecolor='white')
with open(O + '/features.csv', 'w', newline='', encoding='utf-8-sig') as f:
    w = csv.writer(f); w.writerow(['project', 'group', 'language', 'question'] + [f'{n}_{k}' for n in ('without', 'pebbles_older_tools', 'pebbles_feature_history') for k in ('code_changes', 'said', 'code_place', 'wrong_changes', 'tokens')])
    for q in Q: w.writerow([q['dev'], 'not seen while building' if q['group'] == 'held out' else 'used while building', q['lang'], q['q']] + [round(q[s][k], 2) for s in ('git', 'before', 'one') for k in ('commits', 'said', 'code', 'wrong', 'tokens')])
