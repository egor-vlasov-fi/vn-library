# mkprof.py <dest> [--size Default] [--motion Full] [--queue N] [--sounds 0] [--recent N] [--accent Theme] [--theme X] [--extra-long]
# Fresh copy of the copied live profile; EVERY entry is pointed at FakeGame (no real game can start). Never touches the live profile.
import json, os, shutil, sys, argparse
S = r'C:\Claude Projects\VN\_work\v1.32'
ap = argparse.ArgumentParser(); ap.add_argument('dest'); ap.add_argument('--size', default='Default'); ap.add_argument('--motion', default='Full')
ap.add_argument('--queue', type=int, default=-1); ap.add_argument('--sounds', type=int, default=0); ap.add_argument('--recent', type=int, default=-1)
ap.add_argument('--accent', default=None); ap.add_argument('--theme', default=None); ap.add_argument('--welcome', type=int, default=0)
ap.add_argument('--fixtures', type=int, default=1); ap.add_argument('--lastpage', default='Continue')
ap.add_argument('--unsave', default=''); ap.add_argument('--nocache', type=int, default=0)
ap.add_argument('--layout', default=None); ap.add_argument('--keepsteam', default='')  # v1.32: keep ONE Steam entry (always run with DryRun)
ap.add_argument('--libview', default=None)
a = ap.parse_args()
dest = a.dest
if os.path.exists(dest): shutil.rmtree(dest)
shutil.copytree(os.path.join(S, 'prof-base'), dest)
lib = os.path.join(dest, 'library.json')
d = json.load(open(lib, encoding='utf-8-sig'))
fake = r'C:\Claude Projects\VN\tools\VNLibrary.FakeGame\bin\Debug\net10.0-windows\win-x64\FakeGame.exe'
keep = {int(x) for x in a.keepsteam.split(',') if x}
for e in d['entries']:
    if e.get('steamAppId') in keep: continue  # DryRun only: Play is logged, never started
    for k in ('steamAppId', 'steamInstallDir', 'steamLibraryPath'): e.pop(k, None)
    e.update({'source': 'Local', 'exePath': fake, 'workingDirectory': os.path.dirname(fake), 'arguments': '--seconds 4', 'remapperEnabled': False})
if a.fixtures:
    # a long title + long synopsis, no artwork, no VNDB (missing-art / no-screenshot fixture)
    d['entries'].append({'id': 'f1f1f1f1-0000-4000-8000-000000000001', 'title': 'The Extraordinarily Long Title of a Visual Novel About Trains, Rain and Memory',
        'edition': 'Test', 'description': ('The last train carries memories its passengers would rather forget. Tonight, one of them is yours. ' * 3 + '\n\n' +
        'At every stop, someone leaves a small piece of their past behind. You take a seat by the window, holding a ticket you don\'t remember buying. ' * 4 + '\n\n' +
        'As the city lights disappear, a familiar voice calls your name from the next carriage. ' * 5).strip(),
        'source': 'Local', 'exePath': fake, 'workingDirectory': os.path.dirname(fake), 'arguments': '--seconds 5', 'remapperEnabled': False,
        'addedUtc': '2026-12-02T10:00:00Z', 'lastPlayedUtc': '2026-11-20T10:00:00Z', 'playTimeSeconds': 26280, 'readingStatus': 'Reading'})
# recent: give the first N entries a last-played time so Continue has N covers
if a.recent >= 0:
    for i, e in enumerate(d['entries']):
        if i < a.recent: e['lastPlayedUtc'] = '2026-12-0%dT0%d:00:00Z' % (1 + (i % 2), i % 10); e.setdefault('playTimeSeconds', 3600 * (i + 1))
        else: e.pop('lastPlayedUtc', None)
json.dump(d, open(lib, 'w', encoding='utf-8'), indent=2)
vals = {'tvSounds': bool(a.sounds), 'tvUiSize': a.size, 'tvMotion': a.motion, 'tvWelcome': bool(a.welcome), 'tvLastPage': a.lastpage}
if a.accent: vals['tvAccent'] = a.accent
if a.theme: vals['theme'] = a.theme
if a.layout: vals['tvDetailsLayout'] = a.layout
if a.libview: vals['tvLibraryView'] = a.libview
p = os.path.join(dest, 'settings.json'); s = json.load(open(p, encoding='utf-8-sig')); s.update(vals); s['windowMaximized'] = False
json.dump(s, open(p, 'w', encoding='utf-8'), indent=2)
pd = os.path.join(dest, 'preview-data.json'); sc = json.load(open(pd, encoding='utf-8-sig'))
sc.setdefault('settings', {}).setdefault('app', {}).setdefault('values', {}).update(vals)
if a.queue >= 0:
    ents = d['entries'][:a.queue]
    while len(ents) < a.queue: ents = ents + d['entries'][:a.queue - len(ents)]
    seen = []; items = []
    for i, e in enumerate(d['entries'][:a.queue]):
        items.append({'id': e['id'], 'title': e['title'], 'edition': e.get('edition', ''), 'addedUtc': '2026-12-02T10:00:0%dZ' % (i % 10)})
    sc['playNext'] = {'items': items, 'savedUtc': '2026-12-02T10:00:09Z'}
for vid in [x for x in a.unsave.split(',') if x]:
    w = sc.get('wantToRead', {}).get('items', [])
    sc['wantToRead']['items'] = [i for i in w if i.get('vnId') != vid]
    import glob
    for f in glob.glob(os.path.join(dest, 'art', 'wishlist', vid + '*')): os.remove(f)
if a.nocache:
    cd = os.path.join(dest, 'cache', 'screenshots')
    if os.path.isdir(cd): shutil.rmtree(cd)
json.dump(sc, open(pd, 'w', encoding='utf-8'), indent=1)
bad = [e['title'] for e in d['entries'] if (not e.get('exePath', '').endswith(r'\win-x64\FakeGame.exe') or e.get('steamAppId')) and e.get('steamAppId') not in keep]
if bad: raise SystemExit('UNSAFE ' + repr(bad))
print('ok', dest, len(d['entries']), 'entries')
