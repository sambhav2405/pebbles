"""Chat folders that a person moved: are they found, read once, and left unchanged?   python tests/chat_folders.py <Pebbles.exe>"""
import json, os, shutil, subprocess, sys, tempfile, uuid
from pathlib import Path
EXE = str(Path(sys.argv[1]).resolve()); ok = bad = 0
def check(n, g, i=''):
    global ok, bad; ok += bool(g); bad += not g; print(('PASS ' if g else 'FAIL ') + n + ('' if g else f'   -> {str(i)[:900]}'), flush=True)
with tempfile.TemporaryDirectory(dir=Path.home(), prefix='pebbles-folders-', ignore_cleanup_errors=True) as td:
    W = Path(td); H = W / 'home'; H.mkdir(); env = dict(os.environ, PEBBLES_HOME=str(H), PEBBLES_DATA=str(W / 'data')); env.pop('PEBBLES_MODEL', None)
    run = lambda *a: subprocess.run([EXE, *map(str, a)], env=env, capture_output=True, text=True, encoding='utf-8', errors='replace', timeout=120).stdout
    got = lambda out: int(out.split('messages ')[1].split()[0])
    def write(f, rows): f.parent.mkdir(parents=True, exist_ok=True); f.write_text('\n'.join(json.dumps(r) for r in rows) + '\n', 'utf-8')
    def claude(f, word, start=0, n=1):
        write(f, [dict(type=t, uuid=f'{word}{i}{t}', sessionId=f.stem, cwd=str(W), timestamp=f'2026-12-01T10:{i:02d}:0{s}Z', message=dict(role=t, content=[dict(type='text', text=f'{word} {t} message {i} about the garden plan')]))
                  for i in range(start, start + n) for s, t in enumerate(('user', 'assistant'))])
    def codex(f, word): write(f, [dict(type='session_meta', timestamp='2026-12-02T10:00:00Z', payload=dict(id=f.stem[-36:], cwd=str(W)))] +
                  [dict(type='response_item', timestamp=f'2026-12-02T10:01:0{i}Z', payload=dict(type='message', role=r, content=[dict(type=k, text=f'{word} {r} text about the kitchen plan')])) for i, (r, k) in enumerate((('user', 'input_text'), ('assistant', 'output_text')))])
    def gravity(root, word):
        d = str(uuid.uuid4()); write(root / 'brain' / d / '.system_generated/logs/transcript.jsonl', [dict(step_index=i, type=t, source=s, created_at=f'2026-12-03T10:0{i}:00Z', content=f'{word} {t} about the balcony plan') for i, (t, s) in enumerate((('USER_INPUT', 'USER_EXPLICIT'), ('PLANNER_RESPONSE', 'MODEL')))])
    far = W / 'other drive'; ids = [str(uuid.uuid4()) for _ in range(4)]
    claude(H / f'.claude/projects/x/{ids[0]}.jsonl', 'usualplace'); check('the usual folder is read without any setting', got(run('--import')) == 2)
    claude(far / f'claude data/projects/y/{ids[1]}.jsonl', 'movedclaude'); codex(far / f'my codex/sessions/2026/12/02/rollout-2026-12-02T10-00-00-{ids[2]}.jsonl', 'movedcodex'); gravity(far / 'ag/antigravity-ide', 'movedgravity')
    before = {p: p.read_bytes() for p in far.rglob('*') if p.is_file()}
    check('a moved folder is not read before it is added', got(run('--import')) == 0)
    o = run('--chat-folder', 'add', far / 'claude data'); check('Claude Code recognised from its main folder', 'added Claude Code chats' in o, o); n = run('--import'); check('its chats are read', got(n) == 2, n)
    o = run('--chat-folder', 'add', far / 'my codex/sessions'); check('Codex recognised from the sessions folder itself', 'added Codex chats' in o, o); n = run('--import'); check('its chats are read', got(n) == 2, n)
    o = run('--chat-folder', 'add', far / 'ag'); check('Antigravity recognised from the folder above', 'added Antigravity IDE chats' in o, o); n = run('--import'); check('its chats are read', got(n) == 2, n)
    n = run('--import'); check('nothing is read twice', got(n) == 0, n)
    with open(far / f'claude data/projects/y/{ids[1]}.jsonl', 'a', encoding='utf-8') as f: f.write(json.dumps(dict(type='user', uuid='later', sessionId=ids[1], cwd=str(W), timestamp='2026-12-04T10:00:00Z', message=dict(role='user', content='one later question about the garden'))) + '\n')
    n = run('--import'); check('a new message there is read', got(n) == 1, n)
    # the person copied everything: the same chat is in both folders, and only the new copy grows
    copy = W / 'copied'; shutil.copytree(H / '.claude', copy); claude(copy / f'projects/x/{ids[0]}.jsonl', 'usualplace', 0, 2)
    run('--chat-folder', 'add', copy); n = run('--import'); check('a copied chat is not stored twice, its new part is', got(n) == 2, n)
    o = run('--chat-folder', 'add', W / 'copied'); check('the same folder is not added twice', 'problem This folder is already' in o, o)
    o = run('--chat-folder', 'add', H / '.claude'); check('the usual folder is refused, it is read anyway', 'problem Pebbles already reads' in o, o)
    plain = W / 'photos'; write(plain / 'data/list.jsonl', [dict(name='tree', size=3)]); o = run('--chat-folder', 'add', plain); check('a folder without chats is refused', 'problem There are no' in o, o)
    check('only the new line was written there', all(p.read_bytes().startswith(b) for p, b in before.items()) and len([p for p in far.rglob('*') if p.is_file()]) == len(before))
    import sqlite3
    q = sqlite3.connect(W / 'data/pebbles.db'); total = q.execute('SELECT COUNT(*) FROM msgs').fetchone()[0]; q.close()
    run('--chat-folder', 'remove', far / 'claude data'); shutil.move(far / 'my codex', far / 'gone'); o = run('--chat-folder', 'list'); n = run('--import')
    check('a folder that is gone is shown as not found', 'Not found right now' in o, o)
    q = sqlite3.connect(W / 'data/pebbles.db'); check('saved chats stay after a folder is removed or gone', q.execute('SELECT COUNT(*) FROM msgs').fetchone()[0] == total and 'problems 0' in n, n); q.close()
print(f'\n{ok} passed, {bad} failed'); sys.exit(bad > 0)
