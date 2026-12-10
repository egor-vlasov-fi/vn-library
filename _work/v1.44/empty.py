# empty.py <profile> : test-only: nothing played (no last-played, no play time, no Steam time), no artwork files, no favorites
# marked, empty Play Next and Want to read. Only touches the copied test profile.
import json, sys, os, shutil
d = sys.argv[1]; assert d.lower().startswith(r'c:\claude projects\vn\_work'), d
p = os.path.join(d, 'library.json'); L = json.load(open(p, encoding='utf-8-sig'))
for e in L['entries']:
    for k in ('lastPlayedUtc', 'playTimeSeconds', 'steamPlaytimeMinutes', 'steamLastPlayedUtc', 'coverFile', 'bannerFile', 'backgroundFile'): e.pop(k, None)
    e['favorite'] = False
    if e.get('vndb'): e['vndb']['screenshots'] = []; e['vndb'].pop('coverFile', None); e['vndb'].pop('coverUrl', None)
json.dump(L, open(p, 'w', encoding='utf-8'), indent=2)
pd = os.path.join(d, 'preview-data.json'); sc = json.load(open(pd, encoding='utf-8-sig'))
for k in ('wantToRead', 'playNext'): sc.pop(k, None)
for rec in (sc.get('entries') or {}).values():
    v = rec.get('values') or {}
    for k in ('lastPlayedUtc', 'playTimeSeconds', 'steamPlaytimeMinutes', 'steamLastPlayedUtc', 'coverFile', 'bannerFile', 'backgroundFile', 'favorite'): v.pop(k, None)
json.dump(sc, open(pd, 'w', encoding='utf-8'), indent=1)
shutil.rmtree(os.path.join(d, 'art'), ignore_errors=True)
print('ok empty')
