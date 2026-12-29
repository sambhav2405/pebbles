"""Gets the small free models on macOS or Linux and asks one question.   python tests/cross_ai.py <pebbles>"""
import os, subprocess, sys, tempfile, time
from pathlib import Path
EXE = str(Path(sys.argv[1]).resolve()); bad = 0
def check(n, g, i=''):
    global bad; bad += not g; print(('PASS ' if g else 'FAIL ') + n + ('' if g else f'   -> {str(i)[:1500]}'), flush=True)
with tempfile.TemporaryDirectory(ignore_cleanup_errors=True) as td:
    W = Path(td); subprocess.run([sys.executable, str(Path(__file__).with_name('demo_data.py')), td], check=True); env = dict(os.environ, PEBBLES_HOME=str(W / 'home'), PEBBLES_DATA=str(W / 'data'))
    def run(*a, **e): t = time.time(); r = subprocess.run([EXE, *a], env=dict(env, **e), capture_output=True, timeout=600); return r.stdout.decode('utf-8', 'replace') + r.stderr.decode('utf-8', 'replace')[-900:], time.time() - t
    run('--import'); print(run('--best')[0].strip())
    o, s = run('--get-llm', '2b'); check(f'the engine and the model arrive, {s:.0f} s', 'ready' in o, o)
    o, s = run('--ask', '2b', 'How do customers sign in to the shop app?'); print(o[-700:]); check(f'a written answer on the processor, {s:.0f} s', 'code' in o.split('found', 1)[-1].lower(), o)
    if sys.platform == 'darwin': o, s = run('--ask', '2b', 'How do customers sign in to the shop app?', PEBBLES_TEST_PC='8,16'); check(f'a written answer with the graphics part allowed, {s:.0f} s', 'code' in o.split('found', 1)[-1].lower(), o)
    o, s = run('--get-model'); check(f'the search model arrives, {s:.0f} s', 'ready' in o, o)
sys.exit(bad > 0)
