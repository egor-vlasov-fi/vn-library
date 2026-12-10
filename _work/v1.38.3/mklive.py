# mklive.py <dest> [--lastpage Continue] [--motion keep|Full|Reduced|Off]
# v1.38.3: a fresh READ-ONLY copy of the LIVE profile (%LOCALAPPDATA%\VNLibrary) with the user's real UI size/scale, theme,
# lighting, background, layouts and Motion. Only changes: every library entry points at FakeGame (no real game can start),
# the start page (so a run starts on the page under test) and the welcome screen off. Never writes to the live profile.
import json, os, shutil, sys, argparse
ap = argparse.ArgumentParser(); ap.add_argument('dest'); ap.add_argument('--lastpage', default='Continue'); ap.add_argument('--motion', default='keep'); ap.add_argument('--set', default='')  # k=v;k=v (json values) diagnostic overrides
a = ap.parse_args()
live = os.path.join(os.environ['LOCALAPPDATA'], 'VNLibrary')
dest = os.path.abspath(a.dest)
if not dest.lower().startswith(r'c:\claude projects\vn\_work'.lower()): raise SystemExit('UNSAFE dest ' + dest)
if os.path.exists(dest): shutil.rmtree(dest)
shutil.copytree(live, dest, ignore=shutil.ignore_patterns('logs', '*.bak'))
fake = r'C:\Claude Projects\VN\tools\VNLibrary.FakeGame\bin\Debug\net10.0-windows\win-x64\FakeGame.exe'
if not os.path.exists(fake): raise SystemExit('no FakeGame ' + fake)
lib = os.path.join(dest, 'library.json')
d = json.load(open(lib, encoding='utf-8-sig'))
for e in d['entries']:
    for k in ('steamAppId', 'steamInstallDir', 'steamLibraryPath'): e.pop(k, None)
    e.update({'source': 'Local', 'exePath': fake, 'workingDirectory': os.path.dirname(fake), 'arguments': '--seconds 4', 'remapperEnabled': False})
json.dump(d, open(lib, 'w', encoding='utf-8'), indent=2)
vals = {'tvLastPage': a.lastpage, 'tvWelcome': False}
if a.motion != 'keep': vals['tvMotion'] = a.motion
for kv in [x for x in a.set.split(';') if x]:
    k, v = kv.split('=', 1); vals[k] = json.loads(v)
p = os.path.join(dest, 'settings.json'); s = json.load(open(p, encoding='utf-8-sig')); s.update(vals); s['windowMaximized'] = False
json.dump(s, open(p, 'w', encoding='utf-8'), indent=2)
pd = os.path.join(dest, 'preview-data.json'); sc = json.load(open(pd, encoding='utf-8-sig'))
sc.setdefault('settings', {}).setdefault('app', {}).setdefault('values', {}).update(vals)
json.dump(sc, open(pd, 'w', encoding='utf-8'), indent=1)
bad = [e['title'] for e in d['entries'] if not e.get('exePath', '').endswith(r'\win-x64\FakeGame.exe') or e.get('steamAppId')]
if bad: raise SystemExit('UNSAFE ' + repr(bad))
print('ok', dest, len(d['entries']), 'entries', 'motion', s.get('tvMotion'), 'size', s.get('tvUiSize'), s.get('tvUiScale'), 'lighting', s.get('tvCinematicLighting'))
