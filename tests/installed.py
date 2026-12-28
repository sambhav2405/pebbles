"""Asks an installed Pebbles who it is, the way an AI app does. Run: python tests/installed.py <Pebbles.exe>"""
import json, os, subprocess, sys
exe = os.path.expandvars(sys.argv[1]); env = {k: v for k, v in os.environ.items() if not k.startswith('PEBBLES')}
q = [dict(jsonrpc='2.0', id=1, method='initialize', params={}), dict(jsonrpc='2.0', id=2, method='tools/list'), dict(jsonrpc='2.0', id=3, method='tools/call', params=dict(name='get_profile', arguments={}))]
r = subprocess.run([exe, '--mcp'], env=env, input=('\n'.join(map(json.dumps, q)) + '\n').encode(), capture_output=True, timeout=90); out = [json.loads(x) for x in r.stdout.decode('utf-8').splitlines()]
assert out[0]['result']['serverInfo']['name'] == 'pebbles-ai-brain' and len(out[1]['result']['tools']) >= 6 and not out[2]['result']['isError'], out
setup = json.loads(subprocess.run([exe, '--setup'], env=env, capture_output=True, timeout=60).stdout.decode('utf-8'))['mcpServers']['pebbles-ai-brain']['command']
assert os.path.lexists(setup) and 'Program Files' not in setup, setup
print('PASS version', out[0]['result']['serverInfo']['version'], 'setup path is stable')
