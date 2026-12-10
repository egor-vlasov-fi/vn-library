# phone.py <port> <cmd> [args]: the Mini App's Game Shelf calls with signed initData (what Telegram would pass), and the launcher's.
#   add <gameId> <title> | remove <gameId> | want | queue | search <q> | health | items | ops
import json, sys, urllib.request, urllib.error, uuid, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import dev
port, cmd, args = sys.argv[1], sys.argv[2], sys.argv[3:]
import urllib.parse
base = f'http://127.0.0.1:{port}'
def call(method, path, body=None, app=True):
    h = {'X-Telegram-Init-Data': dev.init_data()} if app else {'Authorization': 'Bearer ' + dev.API}
    data = json.dumps(body).encode() if body is not None else None
    if data: h['Content-Type'] = 'application/json'
    try:
        with urllib.request.urlopen(urllib.request.Request(base + path, data=data, method=method, headers=h), timeout=60) as r: return json.loads(r.read())
    except urllib.error.HTTPError as e: return {'http': e.code, **json.loads(e.read() or b'{}')}
if cmd == 'add': r = call('POST', '/app/api/games/add', {'gameId': args[0], 'title': args[1], 'opId': uuid.uuid4().hex})
elif cmd == 'remove': r = call('POST', '/app/api/games/remove', {'gameId': args[0], 'opId': uuid.uuid4().hex})
elif cmd == 'vnadd': r = call('POST', '/app/api/add', {'vnId': args[0], 'opId': uuid.uuid4().hex})
elif cmd == 'want': r = call('GET', '/app/api/games/want'); r = {'synced': r.get('synced'), 'items': [(i['id'], i['title'], i['status'], i.get('installed')) for i in r.get('items', [])]}
elif cmd == 'queue': r = call('GET', '/app/api/games/queue'); r = {'waiting': r.get('waiting'), 'items': [(o['id'], o['action'], o['gameId'], o['state'], o.get('note')) for o in r.get('items', [])]}
elif cmd == 'search': r = call('GET', '/app/api/games/search?q=' + urllib.parse.quote(args[0])); r = {'source': r.get('source'), 'igdb': r.get('igdb'), 'results': [(x['id'], x['title'], x.get('year'), x.get('note'), x['status']) for x in r.get('results', [])][:8]}
elif cmd == 'game':
    r = call('GET', '/app/api/games/game?id=' + urllib.parse.quote(args[0])); g = r.get('game') or {}
    r = {'http': r.get('http'), 'status': r.get('status'), 'title': g.get('title'), 'year': g.get('year'), 'platforms': g.get('platforms'), 'developer': g.get('developer'),
         'desc': len(g.get('description') or ''), 'cover': (g.get('cover') or '')[:70], 'shots': len(g.get('shots') or []), 'url': g.get('url'), 'source': g.get('source'), 'error': r.get('error')}
elif cmd == 'health': r = call('GET', '/v1/health', app=False)
elif cmd == 'items': r = call('GET', '/v1/items', app=False)
elif cmd == 'ops': r = call('GET', '/v1/games/ops', app=False)
elif cmd == 'code':
    import base64; r = 'vnlinbox1:' + base64.urlsafe_b64encode(json.dumps({'url': base, 'token': dev.API}).encode()).decode().rstrip('=')
print(json.dumps(r, ensure_ascii=False))
