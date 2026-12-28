"""Isolated tests for the USB receiver, loopback-only LAN test, and evidence tools."""
from pathlib import Path
import json, os, sqlite3, subprocess, sys, tempfile
exe = str(Path(sys.argv[1]).resolve())
with tempfile.TemporaryDirectory() as td:
    data = Path(td) / 'data'
    home = Path(td) / 'home'
    home.mkdir()
    env = dict(os.environ, PEBBLES_HOME=str(home), PEBBLES_DATA=str(data))
    def run(*args, request=None):
        r = subprocess.run([exe,*args], input=request, capture_output=True, timeout=75, env=env)
        assert r.returncode == 0, r.stdout[-200:]
        return r.stdout.decode('utf8')
    print(run('--test-usb'))
    assert 'lan ok' in run('--test-lan')
    print('PASS loopback, wrong key, and personal isolation')
    con = sqlite3.connect(data/'pebbles.db')
    with con:
        for i in range(4):
            chat = 'evid'+str(i)
            date = '2026-12-25 10:00:00'
            con.execute("INSERT INTO chats(id,source,session,title,project,fixed,cwd,started,updated,n) VALUES(?,?,?,?,?,1,'',?,?,1)",(chat,'Claude',chat,'Test','Alpha' if i!=1 else 'Beta',date,date))
            msg = 'The tangerine widget is in Header.cs. support@example.com. Call 9876543210.' if i in (0,3) else 'The tangerine widget is in PrivateOnly.cs.'
            row = con.execute("INSERT INTO msgs(chat,role,ts,text,k) VALUES(?,'ai',?,?,?)",(chat,date,msg,chat)).lastrowid
            con.execute("INSERT INTO sec VALUES(?,?,?,'user')",(row,chat,'personal' if i==2 else 'technical'))
    con.close()
    def ask(**args):
        req = dict(jsonrpc='2.0', id=1, method='tools/call', params=dict(name='find_evidence',arguments=dict(query='tangerine',**args)))
        obj = json.loads(run('--mcp','--app','inbox-test',request=(json.dumps(req)+'\n').encode()))
        return obj['result']['content'][0]['text']
    assert 'Choose a project' in ask()
    s = ask(project='Alpha',source='Claude',max_chars=320)
    assert s.count('Header.cs')==1 and len(s)<=320 and 'PrivateOnly' not in s and '9876543210' not in s and 'support@example' not in s and '2026-12-25' in s,s
    assert 'No matching' in ask(project='Alpha',source='Gemini')
    import zipfile
    (data/'private-web.on').touch()
    archive=Path(td)/'sample.zip'
    item=dict(header='Gemini Apps',title='Prompted CanaryPrivateWeb', time='2026-10-05T09:00:00.1Z',products=['Gemini Apps'],safeHtmlItem=[dict(html='<p>CanaryPrivateAnswer</p>')])
    with zipfile.ZipFile(archive,'w') as z:
        z.writestr('Takeout/My Activity/Gemini Apps/MyActivity.json',json.dumps([item]))
    assert 'messages 2' in run('--web',str(archive))
    assert 'messages 0' in run('--web',str(archive))
    with sqlite3.connect(data/'pebbles.db') as db:
        assert db.execute("SELECT count(*) FROM msgs m JOIN chats c ON c.id=m.chat JOIN sealed s ON s.k=m.k JOIN sec p ON p.m=m.id WHERE c.source='Gemini' AND m.text='[Personal, locked]' AND p.s='personal'").fetchone()[0]==2
        assert db.execute("SELECT count(*) FROM fts WHERE fts MATCH 'CanaryPrivateWeb'").fetchone()[0]==0
    db.close()
    for path in [data/'import-counts.log',*data.glob('pebbles.db*')]:
        assert b'CanaryPrivate' not in path.read_bytes(),path.name
    print('PASS private Gemini import, audit, FTS, duplicate archive')
    print('PASS explicit scope, project isolation, redaction, dates, deduplication, source and output limit')
