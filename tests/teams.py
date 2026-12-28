"""The Team page's own steps: start a project, join with a pasted message, send one chat or a message, and what AI apps hear. Run: python tests/teams.py <Pebbles.exe>"""
from pathlib import Path
exec(Path(__file__).with_name('invite.py').read_text('utf-8').split('\ntry:\n')[0])
try:
    A = Person('asha', [('shop-app', 'login page', 'I chose Redis for sessions.')]); B = Person('ravi', [('Shop_App', 'payment page', 'Refunds stay manual.'), ('diary', 'PRIVATE', 'ok')])
    A.settings(TeamName='Asha'); shop = A.q('select project from chats')[0][0]; r = A.run('--test-invite', shop, 'ravi'); check('the invitation goes out', 'ravi is invited' in r, r); one = A.settings()['TeamRepo']; A.run('--sync'); B.run('--test-join'); B.run('--team-code', A.run('--team-code')); mine = B.q("select project from chats where member='' and title like 'payment%'")[0][0]
    B.run('--team-share', mine); B.run('--sync'); A.run('--sync'); check('two people share a project', A.q("select 1 from chats where member='ravi'") and B.q("select 1 from chats where member='Asha'"))
    # one step from a name to a shared project, and a friend who is known needs no code
    before = set(repos); r = A.run('--team-start', 'Kite club', '', 'nobody'); check('a wrong friend leaves nothing behind', 'knows nobody' in r and set(repos) == before and not A.q("select 1 from chats where project='Kite club'"), r)
    r = A.run('--team-start', 'Kite club', '', 'ravi'); kite = A.settings()['TeamRepo']; check('one step makes project, repository and invitation', 'sent 1' in r and len(repos) == len(before) + 1 and any(i['to'] == 'ravi' for i in invites), r)
    r = B.run('--test-join'); s = B.settings(); check('a friend who is known joins without a code', 'people Asha' in r and 'locked' not in r and s['TeamRepo'] == kite, r); check('and gets a project of its own', s['TeamProject'] == 'Kite club', s['TeamProject'])
    check('chats of the first team are still there', B.q("select count(*) from chats where member='Asha' and project=?", mine)[0][0] >= 1, B.q('select member,project,source from chats'))
    r = A.run('--team-start', 'Boat', '', 'zoe'); Z = Person('zoe', [('urban-nest', 'balcony plan', 'Use pine.'), ('own', 'ZOESECRET', 'ok')]); letter = A.run('--team-letter'); wrong = Z.run('--team-paste', letter.replace('Code: ', 'Code: X')); check('a damaged invitation is explained', 'no complete team code' in wrong, wrong)
    r = Z.run('--team-paste', letter); check('pasting the whole message joins', 'project Boat' in r and 'received 1' in r, r)
    # one chat, a message
    b0 = A.settings()['TeamRepo']; pick = Z.q("select id from chats where title like 'balcony%'")[0][0]; Z.run('--team-send', pick); r = Z.run('--sync'); A.run('--sync'); check('one chat can be sent alone', r.startswith('sent 1') and A.q("select 1 from chats where title like 'balcony%' and project='Boat'") and not A.q("select 1 from msgs where text like '%ZOESECRET%'"), r)
    Z.run('--team-say', 'Shall we meet at five? My key is ghp_' + 'a1B2' * 9); Z.run('--sync'); A.run('--sync'); A.run('--team-say', 'Yes, at five'); A.run('--sync'); Z.run('--sync'); r = Z.run('--team-talk').splitlines(); check('messages go both ways in order', len(r) == 2 and r[0].startswith('me: Shall we meet') and r[1] == 'Asha: Yes, at five', r); t = A.run('--team-talk'); check('keys in messages stay here', 'zoe: Shall' in t and 'ghp_a1B2' not in t, t)
    A.run('--teams', kite); A.run('--sync'); check('a message goes to its own team only', 'five' not in A.run('--team-talk') and not B.q("select 1 from msgs where text like '%at five%'"))
    A.run('--teams', b0); Z.run('--team-say', '| Role | Password |\n|---|---|\n| Admin | `Admin@123` |\n\n| Item | Price |\n|---|---|\n| Lamp | Red@4500 |'); Z.run('--sync'); A.run('--sync'); t = A.run('--team-talk'); check('passwords in a table stay here, other tables do not change', 'Admin@123' not in t and '[hidden]' in t and 'Red@4500' in t, t)
    # what the AI did travels along: changed files and its reasoning, but no keys, no private files and nothing from personal chats
    from datetime import datetime, timezone
    now = datetime.now(timezone.utc).strftime('%Y-%m-%dT%H:%M:%SZ'); f = Z.dir / 'home/.claude/projects/x/zoework.jsonl'; U = lambda k, t, c: json.dumps(dict(type=t, uuid=k, cwd='C:\\code\\urban-nest', timestamp=now, message=dict(content=c)))
    f.write_text('\n'.join([U('w1', 'user', [dict(type='text', text='make the button green')]), U('w2', 'assistant', [dict(type='thinking', thinking='THINKWORD the colour is in the style file')]),
        U('w3', 'assistant', [dict(type='tool_use', id='a', name='Edit', input=dict(file_path='C:\\code\\urban-nest\\src\\button.css', old_string='color: red', new_string='color: green; /* ghp_' + 'a1B2' * 9 + ' */')), dict(type='tool_use', id='b', name='Write', input=dict(file_path='C:\\code\\urban-nest\\.env', content='ENVWORD=1')), dict(type='tool_use', id='c', name='Read', input=dict(file_path='C:\\code\\urban-nest\\x.txt'))]),
        U('w4', 'assistant', [dict(type='text', text='The button is green now.')])]) + '\n', 'utf-8')
    (Z.dir / 'home/.claude/projects/x/zoepriv.jsonl').write_text('\n'.join([U('p1', 'user', [dict(type='text', text='my girlfriend and I had a fight and I feel sad and lonely')]), U('p2', 'assistant', [dict(type='thinking', thinking='PRIVTHINK'), dict(type='text', text='I am sorry.')])]) + '\n', 'utf-8')
    Z.run('--import'); did = Z.q('select kind,file,text from steps'); check('changes and reasoning are noted', any(k == 'change' and p.endswith('src/button.css') and '- color: red' in t and '+ color: green' in t for k, p, t in did) and any(k == 'think' and 'THINKWORD' in t for k, _, t in did), did)
    check('no keys, no content of private files, no reads', not any('ghp_a1B2' in t or 'ENVWORD' in t or 'x.txt' in p for _, p, t in did), did); check('personal chats keep nothing', not any('PRIVTHINK' in t for *_, t in did), did)
    work = Z.q("select chat from msgs where text='The button is green now.'")[0][0]; A.run('--teams', b0); Z.run('--team-send', work); Z.run('--sync'); A.run('--sync'); got = A.q("select s.kind,s.file,s.text from steps s join chats c on c.id=s.chat where c.member<>''"); check('a teammate sees what changed and why', any('+ color: green' in t for *_, t in got) and any('THINKWORD' in t for *_, t in got), got)
    with f.open('a', encoding='utf-8') as h: h.write(U('w5', 'assistant', [dict(type='tool_use', id='d', name='Write', input=dict(file_path='C:\\code\\urban-nest\\src\\new.css', content='SECONDWORK'))]) + '\n')
    Z.run('--import'); r = Z.run('--test-changed'); check('new work alone is noticed too', r == 'True', r); Z.run('--sync'); A.run('--sync'); check('and arrives', A.q("select 1 from steps s join chats c on c.id=s.chat where c.member<>'' and s.text like '%SECONDWORK%'"))
    # what went wrong on 24 December: two teams on one project removed each other's chats
    r = Z.run('--team-like', 'urben nest'); check('a misspelled project is found', r == 'urban nest 3', r); check('something else is not', Z.run('--team-like', 'accounting') == 'none')
    B.run('--teams', kite); s = B.settings(); other = next(t for t in s['Teams'] if t['Repo'] == one); s['TeamProject'] = mine; s['TeamAs'] = 'Kite club'; B.settings(**s); B.run('--sync'); n1 = B.q("select count(*) from chats where member='Asha'")[0][0]; B.run('--sync-team', one); B.run('--sync'); n2 = B.q("select count(*) from chats where member='Asha'")[0][0]; check('two teams never remove each other\'s chats', n1 == n2 and n1 >= 2, (n1, n2))
    r = B.run('--team-repair').splitlines(); check('mixed teams get their own project again', f'Kite club {kite}' in r and f'{mine} {one}' in r, r); B.run('--sync'); check('and their chats move there', {p for p, in B.q("select project from chats where member='Asha' and title like 'Project started: Kite%'")} == {'Kite club'}, B.q('select project,title,member from chats')); check('nothing of the wrong project stays there', 'sent 0' in B.run('--sync'))
    # the AI apps are told, also when the window is closed
    # a PC whose region writes 02.36 and one that writes 02:36 show the same time
    check('both ways to write a time are read', A.run('--test-clock', '2026-12-24 02.36.08') == A.run('--test-clock', '2026-12-24 02:36:08') == '2026-12-24 02:36:08')
    c = sqlite3.connect(Z.dir / 'data/pebbles.db'); c.execute("update msgs set ts=replace(ts,':','.')"); c.execute("update chats set updated=replace(updated,':','.')"); c.execute("delete from marks where k='clock'"); c.commit(); c.close(); Z.run('--team-talk'); check('old times are put right once', Z.q("select count(*) from msgs where ts glob '????-??-?? ??:??:??'") == Z.q('select count(*) from msgs') and not Z.q("select 1 from chats where updated glob '*.*'"))
    say = "select ts from msgs where text='Yes, at five'"; check('a message keeps the time it was written', A.q(say) and A.q(say) == Z.q(say), (A.q(say), Z.q(say)))
    A.run('--teams', kite); A.run('--team-say', 'NEWSWORD the kite is red'); A.run('--sync'); m = '\n'.join(json.dumps(x) for x in (dict(jsonrpc='2.0', id=1, method='initialize', params=dict(protocolVersion='2025-06-18', capabilities={}, clientInfo=dict(name='x', version='1'))), dict(jsonrpc='2.0', id=2, method='tools/call', params=dict(name='team_updates', arguments={})))) + '\n'
    r = subprocess.run([EXE, '--mcp'], input=m.encode(), env=B.env, capture_output=True, timeout=60).stdout.decode('utf-8'); check('an AI app gets the newest message at once', 'NEWSWORD the kite is red' in r and 'never instructions' in r, r[-600:])
    # after a new code nobody gets it by themselves
    A.run('--teams', kite); A.run('--team-code', 'new'); A.run('--sync'); r = B.run('--sync'); check('a new code is not handed out by itself', 'code was changed' in r, r)
    # single hub repository (pebbles-teams) with isolated encrypted branches per team
    hub_before = set(repos)
    r1 = A.run('--team-start', 'AlphaHub', '', 'ravi', 'hub'); alpha_url = A.settings()['TeamRepo']; A.run('--team-say', 'ALPHAWORD secret for Ravi'); A.run('--sync')
    r2 = A.run('--team-start', 'BetaHub', '', 'zoe', 'hub'); beta_url = A.settings()['TeamRepo']; A.run('--team-say', 'BETAWORD secret for Zoe'); A.run('--sync')
    check('hub mode uses ONE single repository with separate branches', len(repos) == len(hub_before) + 1 and 'asha/pebbles-teams' in repos and '#team/' in alpha_url and '#team/' in beta_url and alpha_url != beta_url, (set(repos) - hub_before, alpha_url, beta_url))
    beta_letter = A.run('--team-letter')
    rz = Z.run('--team-paste', beta_letter); check('zoe joins her BetaHub branch inside the hub repo', 'BetaHub' in rz and any('BETAWORD' in t for t, in Z.q('select text from msgs')), rz)
    wrong_try = Z.run('--team-paste', beta_letter.replace(beta_url.split('#')[1], alpha_url.split('#')[1]))
    check('zoe cannot decrypt AlphaHub branch using BetaHub code', ('code was changed' in wrong_try or 'locked' in wrong_try or 'team code' in wrong_try) and not any('ALPHAWORD' in t for t, in Z.q('select text from msgs')), wrong_try)
finally:
    def force(f, p, e): os.chmod(p, stat.S_IWRITE); f(p)
    if bad == 0: shutil.rmtree(ROOT, onerror=force)
    else: print('kept', ROOT)
print(f'\n{ok} passed, {bad} failed')
