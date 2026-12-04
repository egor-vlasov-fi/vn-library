# mkprof.py <dest> [--size Default] [--motion Full] [--queue N] [--sounds 0] [--recent N] [--accent Theme] [--theme X] [--extra-long]
# Fresh copy of the copied live profile; EVERY entry is pointed at FakeGame (no real game can start). Never touches the live profile.
import json, os, shutil, sys, argparse
S = r'C:\Claude Projects\VN\_work\v1.37'
ap = argparse.ArgumentParser(); ap.add_argument('dest'); ap.add_argument('--size', default='Default'); ap.add_argument('--motion', default='Full')
ap.add_argument('--queue', type=int, default=-1); ap.add_argument('--sounds', type=int, default=0); ap.add_argument('--recent', type=int, default=-1)
ap.add_argument('--accent', default=None); ap.add_argument('--theme', default=None); ap.add_argument('--welcome', type=int, default=0)
ap.add_argument('--fixtures', type=int, default=1); ap.add_argument('--lastpage', default='Continue')
ap.add_argument('--unsave', default=''); ap.add_argument('--nocache', type=int, default=0)
ap.add_argument('--layout', default=None); ap.add_argument('--keepsteam', default='')  # v1.32: keep ONE Steam entry (always run with DryRun)
ap.add_argument('--libview', default=None)
ap.add_argument('--dupshots', type=int, default=0)  # v1.33: copies of Tsui's own screenshot (test copy only)
ap.add_argument('--addvn', default='')  # v1.33: 'v24:Title' adds a FakeGame entry linked to that VNDB work
ap.add_argument('--bg', default='')  # v1.33: TV background: Artwork | Theme | <image path>
ap.add_argument('--tagdemo', type=int, default=0)  # v1.35: neutral user tags (one long) on DDLC / Subarashiki (test copy only)
ap.add_argument('--mineshots', type=int, default=0)  # v1.35: N 'own' screenshots for the --addvn edition (copies of the test shot)
ap.add_argument('--empty', type=int, default=0)  # v1.35: an empty library (Discover with no games)
ap.add_argument('--wantlayout', default='')  # v1.35: Rail | Single
ap.add_argument('--wantfill', type=int, default=0)  # v1.33: clone saved titles up to N (fake ids, same saved data: no VNDB fetch)
ap.add_argument('--oneshot', default='')  # v1.36: keep one screenshot of these saved titles (comma list)
ap.add_argument('--nodate', default='')  # v1.36: drop addedUtc of these saved titles (an older entry without a date)
ap.add_argument('--hidecover', default='')  # v1.36: these saved titles' covers hidden by the content filter (no own poster)
ap.add_argument('--libsort', default='')  # v1.36: tvLibrarySort
ap.add_argument('--wantsort', default='')  # v1.36: tvWantSort
ap.add_argument('--steamroot', default='')  # v1.37: steamPathOverride (a synthetic Steam folder ONLY)
ap.add_argument('--wantposter', default='')  # v1.37: give these saved titles a custom poster (copy of their cover; test copy only)
ap.add_argument('--libfill', type=int, default=0)  # v1.37: clone library entries (FakeGame) up to N for multi-row grids
a = ap.parse_args()
if a.steamroot and not os.path.isabs(a.steamroot): a.steamroot = os.path.join(S, a.steamroot)
if a.steamroot and '_work' not in a.steamroot: raise SystemExit('UNSAFE steamroot ' + a.steamroot)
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
if a.libfill:
    import copy, uuid
    base = [e for e in d['entries']]; k = 0
    while len(d['entries']) < a.libfill:
        c = copy.deepcopy(base[k % len(base)]); k += 1
        c['id'] = str(uuid.UUID(int=0xc0c0 << 96 | k)); c['title'] = 'Copy %02d %s' % (k, c['title']); c.pop('lastPlayedUtc', None); c['pinned'] = False
        d['entries'].append(c)
if a.fixtures:
    # a long title + long synopsis, no artwork, no VNDB (missing-art / no-screenshot fixture)
    d['entries'].append({'id': 'f1f1f1f1-0000-4000-8000-000000000001', 'title': 'The Extraordinarily Long Title of a Visual Novel About Trains, Rain and Memory',
        'edition': 'Test', 'description': ('The last train carries memories its passengers would rather forget. Tonight, one of them is yours. ' * 3 + '\n\n' +
        'At every stop, someone leaves a small piece of their past behind. You take a seat by the window, holding a ticket you don\'t remember buying. ' * 4 + '\n\n' +
        'As the city lights disappear, a familiar voice calls your name from the next carriage. ' * 5).strip(),
        'source': 'Local', 'exePath': fake, 'workingDirectory': os.path.dirname(fake), 'arguments': '--seconds 5', 'remapperEnabled': False,
        'addedUtc': '2026-12-02T10:00:00Z', 'lastPlayedUtc': '2026-11-20T10:00:00Z', 'playTimeSeconds': 26280, 'readingStatus': 'Reading'})
if a.addvn:
    vid, t = a.addvn.split(':', 1)
    d['entries'].insert(0, {'id': 'f1f1f1f1-0000-4000-8000-000000000002', 'title': t, 'edition': 'Test', 'vndbId': vid, 'source': 'Local', 'exePath': fake,
        'workingDirectory': os.path.dirname(fake), 'arguments': '--seconds 4', 'remapperEnabled': False, 'addedUtc': '2026-12-03T10:00:00Z'})
# recent: give the first N entries a last-played time so Continue has N covers
if a.recent >= 0:
    for i, e in enumerate(d['entries']):
        if i < a.recent: e['lastPlayedUtc'] = '2026-12-0%dT0%d:00:00Z' % (1 + (i % 2), i % 10); e.setdefault('playTimeSeconds', 3600 * (i + 1))
        else: e.pop('lastPlayedUtc', None)
if a.addvn: d['entries'][0]['title'] = d['entries'][0]['title'].replace('_', ' '); d['entries'][0]['lastPlayedUtc'] = '2026-12-03T09:00:00Z'; d['entries'][0]['playTimeSeconds'] = 600
json.dump(d, open(lib, 'w', encoding='utf-8'), indent=2)
vals = {'tvSounds': bool(a.sounds), 'tvUiSize': a.size, 'tvMotion': a.motion, 'tvWelcome': bool(a.welcome), 'tvLastPage': a.lastpage}
if a.accent: vals['tvAccent'] = a.accent
if a.theme: vals['theme'] = a.theme
if a.layout: vals['tvDetailsLayout'] = a.layout
if a.libview: vals['tvLibraryView'] = a.libview
if a.wantlayout: vals['tvWantDetailsLayout'] = a.wantlayout
if a.libsort: vals['tvLibrarySort'] = a.libsort
if a.wantsort: vals['tvWantSort'] = a.wantsort
if a.bg in ('Artwork', 'Theme'): vals['tvBackground'] = a.bg
elif a.bg: vals['tvBackground'] = 'Image'; vals['tvBackgroundImage'] = a.bg
p = os.path.join(dest, 'settings.json'); s = json.load(open(p, encoding='utf-8-sig')); s.update(vals); s['windowMaximized'] = False
if a.steamroot: s['steamPathOverride'] = a.steamroot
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
if a.dupshots:
    sd = os.path.join(dest, 'screenshots', '6ed23067706d4170927b5188259b4311'); src = os.path.join(sd, '2026-11-30_10-44-01-468.png')
    for k in range(a.dupshots): shutil.copy(src, os.path.join(sd, '2026-11-30_10-4%d-01-468.png' % (5 + k)))
if a.mineshots and a.addvn:
    src = os.path.join(dest, 'screenshots', '6ed23067706d4170927b5188259b4311', '2026-11-30_10-44-01-468.png')
    md = os.path.join(dest, 'screenshots', 'f1f1f1f1000040008000000000000002'); os.makedirs(md, exist_ok=True)
    for k in range(a.mineshots): shutil.copy(src, os.path.join(md, '2026-12-0%d_10-00-00-000.png' % (1 + k)))
if a.wantfill:
    import copy
    w = sc['wantToRead']['items']; base = list(w); k = 0
    while len(w) < a.wantfill:
        c = copy.deepcopy(base[k % len(base)]); k += 1
        c['vnId'] = 'v99%05d' % k; c['title'] = 'Saved %02d %s' % (len(w) + 1, c['title']); c.pop('backgroundArt', None)
        w.append(c)
for it in sc.get('wantToRead', {}).get('items', []):
    if it['vnId'] in a.oneshot.split(','): it['screenshots'] = it.get('screenshots', [])[:1]
    if it['vnId'] in a.nodate.split(','): it.pop('addedUtc', None)
    if it['vnId'] in a.hidecover.split(','): it['imageSexual'] = 2; it.pop('coverFile', None); it.pop('posterArt', None)
for it in sc.get('wantToRead', {}).get('items', []):
    if it['vnId'] in a.wantposter.split(',') and it.get('coverFile'):
        rel = os.path.join('art', 'wishlist', it['vnId'] + '-poster.jpg'); shutil.copy(os.path.join(dest, it['coverFile']), os.path.join(dest, rel))
        it['addedUtc'] = '2026-12-04T02:00:00Z'  # newest saved: first on the shelf
        it['posterArt'] = {'file': rel, 'sourceUrl': None, 'framing': {'focusX': 0.5, 'focusY': 0.3, 'fit': 0, 'zoom': 1.2}, 'setUtc': '2026-12-04T01:00:00Z'}
if a.tagdemo:
    ids = {e['title']: e['id'] for e in d['entries']}
    dd = ids.get('Doki Doki Literature Club!'); sh = ids.get('Subarashiki Hibi ~Furenzoku Sonzai~')
    sc['tags'] = {'items': [
        {'id': 'a0000000-0000-4000-8000-000000000001', 'name': 'comfy', 'createdUtc': '2026-12-03T10:00:00Z', 'entries': [x for x in (dd, sh) if x]},
        {'id': 'a0000000-0000-4000-8000-000000000002', 'name': 'rainy day', 'createdUtc': '2026-12-03T10:00:01Z', 'entries': [x for x in (dd,) if x]},
        {'id': 'a0000000-0000-4000-8000-000000000003', 'name': 'a very long tag for a slow weekend read by the window', 'createdUtc': '2026-12-03T10:00:02Z', 'entries': [x for x in (dd,) if x]},
    ], 'savedUtc': '2026-12-03T10:00:03Z'}
if a.nocache:
    cd = os.path.join(dest, 'cache', 'screenshots')
    if os.path.isdir(cd): shutil.rmtree(cd)
json.dump(sc, open(pd, 'w', encoding='utf-8'), indent=1)
if a.empty:
    d['entries'] = []; json.dump(d, open(lib, 'w', encoding='utf-8'), indent=2)
    sc['playNext'] = {'items': [], 'savedUtc': '2026-12-02T10:00:09Z'}; sc['tags'] = {'items': [], 'savedUtc': '2026-12-02T10:00:09Z'}
    json.dump(sc, open(pd, 'w', encoding='utf-8'), indent=1)
bad = [e['title'] for e in d['entries'] if (not e.get('exePath', '').endswith(r'\win-x64\FakeGame.exe') or e.get('steamAppId')) and e.get('steamAppId') not in keep]
if bad: raise SystemExit('UNSAFE ' + repr(bad))
print('ok', dest, len(d['entries']), 'entries')
