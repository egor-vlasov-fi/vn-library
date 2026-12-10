# noart.py <profile> : test-only: Doki Doki Literature Club! loses its cover, VNDB cover and screenshots (the "missing artwork" case)
import json, sys, os
d = sys.argv[1]; assert d.lower().startswith(r'c:\claude projects\vn\_work'), d
p = os.path.join(d, 'library.json'); L = json.load(open(p, encoding='utf-8-sig'))
for e in L['entries']:
    if e.get('vndbId') == 'v21905':
        e.pop('coverFile', None)
        if e.get('vndb'): e['vndb']['screenshots'] = []; e['vndb'].pop('coverFile', None); e['vndb'].pop('coverUrl', None)
json.dump(L, open(p, 'w', encoding='utf-8'), indent=2); print('ok noart')
