# played.py <dest> : (test copies only) every entry gets a recent last-played time and some play time, so Recently played is long.
import json, sys, os, datetime
dest = os.path.abspath(sys.argv[1])
if not dest.lower().startswith(r'c:\claude projects\vn\_work'.lower()): raise SystemExit('UNSAFE dest ' + dest)
lib = os.path.join(dest, 'library.json')
d = json.load(open(lib, encoding='utf-8-sig'))
now = datetime.datetime.now(datetime.timezone.utc)
order = sorted(d['entries'], key=lambda e: 0 if 'Sakura' in e['title'] else 1)  # the long title first, as in the report
for i, e in enumerate(order):
    e['lastPlayedUtc'] = (now - datetime.timedelta(hours=3 + 20 * i)).strftime('%Y-%m-%dT%H:%M:%S.0000000Z')
    e['playTimeSeconds'] = 240 + 3600 * i
json.dump(d, open(lib, 'w', encoding='utf-8'), indent=2)
pd = os.path.join(dest, 'preview-data.json'); sc = json.load(open(pd, encoding='utf-8-sig'))
for e in order:
    v = sc.get('entries', {}).get(e['id'], {}).get('values')
    if v is not None: v['playTimeSeconds'] = e['playTimeSeconds']
json.dump(sc, open(pd, 'w', encoding='utf-8'), indent=1)
print('played', len(order))
