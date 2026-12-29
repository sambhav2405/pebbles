"""CSV of feature.py.   python feature_report.py <output folder> <feature.json> ..."""
import csv, json, sys
Q = [q for p in sys.argv[2:] for q in json.load(open(p, encoding='utf-8'))]; O = sys.argv[1]
with open(O + '/features.csv', 'w', newline='', encoding='utf-8-sig') as f:
    w = csv.writer(f); w.writerow(['project', 'group', 'language', 'question'] + [f'{n}_{k}' for n in ('without', 'pebbles_older_tools', 'pebbles_feature_history') for k in ('code_changes', 'said', 'code_place', 'wrong_changes', 'tokens')])
    for q in Q: w.writerow([q['dev'], 'not seen while building' if q['group'] == 'held out' else 'used while building', q['lang'], q['q']] + [round(q[s][k], 2) for s in ('git', 'before', 'one') for k in ('commits', 'said', 'code', 'wrong', 'tokens')])
