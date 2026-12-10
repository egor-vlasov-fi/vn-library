# addwant.py <profile> : test-only edits: CLANNAD (v4, installed FakeGame) and Subarashiki Hibi (v3144, its exe made missing) saved to Want to read
import json, sys, os, copy
d = sys.argv[1]
assert d.lower().startswith(r'c:\claude projects\vn\_work'), d
pd = os.path.join(d, 'preview-data.json'); sc = json.load(open(pd, encoding='utf-8-sig'))
items = sc['wantToRead']['items']; base = items[0]
for vid, title in (('v4', 'CLANNAD'), ('v3144', 'Subarashiki Hibi ~Furenzoku Sonzai~')):
    if any(i['vnId'] == vid for i in items): continue
    it = {k: v for k, v in base.items() if k in ('addedUtc', 'reason')}
    it.update({'vnId': vid, 'title': title, 'releases': [], 'languages': []})
    items.insert(0, it)
json.dump(sc, open(pd, 'w', encoding='utf-8'), indent=1)
lib = os.path.join(d, 'library.json'); L = json.load(open(lib, encoding='utf-8-sig'))
for e in L['entries']:
    if e.get('vndbId') == 'v3144': e['exePath'] = r'C:\Claude Projects\VN\_work\v1.43\missing\Game.exe'
json.dump(L, open(lib, 'w', encoding='utf-8'), indent=2)
print('ok', len(items), 'want')
