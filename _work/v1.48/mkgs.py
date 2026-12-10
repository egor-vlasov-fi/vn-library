# mkgs.py <profile>: after mk.py. Game Shelf cards -> FakeGame (no real game can start), plus a manual Want card with WIDE art
# ("Cyberpunk Arena (wide art test)": a 16:9 Cyberpunk frame as its cover) for the poster Contain check. Never touches the live profile.
import json, os, shutil, sys, uuid
d = os.path.abspath(sys.argv[1])
if not d.lower().startswith(r'c:\claude projects\vn\_work'.lower()): raise SystemExit('UNSAFE ' + d)
fake = r'C:\Claude Projects\VN\tools\VNLibrary.FakeGame\bin\Debug\net10.0-windows\win-x64\FakeGame.exe'
p = os.path.join(d, 'games.json'); g = json.load(open(p, encoding='utf-8-sig'))
for e in g['entries']:
    for k in ('steamAppId', 'steamInstallDir', 'steamLibraryPath'): e.pop(k, None)
    e.update({'source': 'Local', 'exePath': fake, 'workingDirectory': os.path.dirname(fake), 'arguments': '--seconds 4', 'remapperEnabled': False})
mid = 'manual:' + 'a' * 32
cache = os.path.join(d, 'cache', 'games', 'manual_' + 'a' * 32); os.makedirs(cache, exist_ok=True)
shutil.copy(os.path.join(d, 'cache', 'games', 'igdb_1877', 'shot-08.jpg'), os.path.join(cache, 'cover.jpg'))
json.dump({'id': mid, 'title': 'Cyberpunk Arena (wide art test)', 'year': 2025, 'description': 'Test card: its cover is a 16:9 frame.', 'coverFile': 'cache\games\manual_' + 'a' * 32 + '\cover.jpg', 'shots': []}, open(os.path.join(cache, 'info.json'), 'w', encoding='utf-8'), indent=1)
g['want'] = [w for w in g['want'] if w['id'] != mid] + [{'id': mid, 'title': 'Cyberpunk Arena (wide art test)', 'year': 2025, 'note': 'wide art test', 'coverFile': 'cache\games\manual_' + 'a' * 32 + '\cover.jpg', 'savedUtc': '2026-12-10T20:00:00Z', 'origin': 'pc'}]
json.dump(g, open(p, 'w', encoding='utf-8'), indent=2)
bad = [e['title'] for e in g['entries'] if e.get('exePath') != fake]
if bad: raise SystemExit('UNSAFE ' + repr(bad))
print('ok games', len(g['entries']), 'want', len(g['want']), [w['title'] for w in g['want']])
