# The launcher's side of the API, for UI tests: list/ack adds, list/ack removals, upload a snapshot.
import json, urllib.request
API = 'dev-api-token-0123456789-abcdefghij'
def call(method, path, body=None, port=8791, new=True):
    h = {'Authorization': 'Bearer ' + API, **({'X-VNL-Removals': '1'} if new else {})}
    data = None if body is None else json.dumps(body).encode()
    if data: h['Content-Type'] = 'application/json'
    with urllib.request.urlopen(urllib.request.Request(f'http://127.0.0.1:{port}{path}', data=data, method=method, headers=h), timeout=10) as r:
        return json.loads(r.read() or b'{}')
def import_all(): return [call('POST', f"/v1/items/{i['id']}/ack", {'result': 'imported', 'vnId': i['key'][5:], 'title': 'x'}) for i in call('GET', '/v1/items')['items']]
def apply_all(on_pc): return [call('POST', f"/v1/changes/{c['id']}/ack", {'result': 'applied' if c['vnId'] in on_pc else 'absent'}) for c in call('GET', '/v1/changes')['changes']]
def snapshot(items, gen): return call('PUT', '/v1/want', {'generatedUtc': gen, 'items': items})
