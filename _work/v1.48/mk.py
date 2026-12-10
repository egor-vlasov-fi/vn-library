# mk.py <dest> [--lastpage Library] [--keepapps] [--drop TEXT] [--set k=v;k=v]
# v1.44 (from v1.43, never copies phone-inbox.*): a fresh READ-ONLY copy of the LIVE profile (%LOCALAPPDATA%\VNLibrary) with the user's real settings. Every library entry
# points at FakeGame (Source Local), so no real game can start. --keepapps keeps each entry's steamAppId (classification only;
# Local entries never launch through Steam). --drop removes entries whose title contains TEXT (to test a fresh import).
# Never writes to the live profile.
import json, os, shutil, argparse
ap = argparse.ArgumentParser(); ap.add_argument('dest'); ap.add_argument('--lastpage', default='Library'); ap.add_argument('--keepapps', action='store_true')
ap.add_argument('--drop', default=''); ap.add_argument('--set', default='')
a = ap.parse_args()
live = os.path.join(os.environ['LOCALAPPDATA'], 'VNLibrary')
dest = os.path.abspath(a.dest)
if not dest.lower().startswith(r'c:\claude projects\vn\_work'.lower()): raise SystemExit('UNSAFE dest ' + dest)
if os.path.exists(dest): shutil.rmtree(dest)
shutil.copytree(live, dest, ignore=shutil.ignore_patterns('logs', '*.bak', 'phone-inbox.*', 'steam-web.key', 'steam-owned.json'))  # v1.43: never the live phone connection
fake = r'C:\Claude Projects\VN\tools\VNLibrary.FakeGame\bin\Debug\net10.0-windows\win-x64\FakeGame.exe'
if not os.path.exists(fake): raise SystemExit('no FakeGame ' + fake)
lib = os.path.join(dest, 'library.json')
d = json.load(open(lib, encoding='utf-8-sig'))
if a.drop: d['entries'] = [e for e in d['entries'] if a.drop.lower() not in e.get('title', '').lower()]
for e in d['entries']:
    for k in (('steamInstallDir', 'steamLibraryPath') if a.keepapps else ('steamAppId', 'steamInstallDir', 'steamLibraryPath')): e.pop(k, None)
    e.update({'source': 'Local', 'exePath': fake, 'workingDirectory': os.path.dirname(fake), 'arguments': '--seconds 4', 'remapperEnabled': False})
json.dump(d, open(lib, 'w', encoding='utf-8'), indent=2)
vals = {'tvLastPage': a.lastpage, 'tvWelcome': False}
for kv in [x for x in a.set.split(';') if x]:
    k, v = kv.split('=', 1)
    try: vals[k] = json.loads(v)
    except ValueError: vals[k] = v
p = os.path.join(dest, 'settings.json'); s = json.load(open(p, encoding='utf-8-sig')); s.update(vals); s['windowMaximized'] = False
json.dump(s, open(p, 'w', encoding='utf-8'), indent=2)
pd = os.path.join(dest, 'preview-data.json'); sc = json.load(open(pd, encoding='utf-8-sig'))
sc.setdefault('settings', {}).setdefault('app', {}).setdefault('values', {}).update(vals)
json.dump(sc, open(pd, 'w', encoding='utf-8'), indent=1)
bad = [e['title'] for e in d['entries'] if e.get('source') != 'Local' or not e.get('exePath', '').endswith(r'\win-x64\FakeGame.exe')]
if bad: raise SystemExit('UNSAFE ' + repr(bad))
print('ok', dest, len(d['entries']), 'entries', 'size', s.get('tvUiSize'), s.get('tvUiScale'), 'apps kept' if a.keepapps else 'apps dropped')

