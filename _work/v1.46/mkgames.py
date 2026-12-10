# mkgames.py <profile> <source profile> [--fav]: copies Game Shelf data (games.json, their art, cache\games) from a test profile;
# every game's executable becomes FakeGame (--seconds 4) so a test can't start a real game. Want items kept.
import json, os, shutil, sys
dest, src = os.path.abspath(sys.argv[1]), os.path.abspath(sys.argv[2])
assert dest.lower().startswith(r'c:\claude projects\vn\_work'), dest
fake = r'C:\Claude Projects\VN\tools\VNLibrary.FakeGame\bin\Debug\net10.0-windows\win-x64\FakeGame.exe'
g = json.load(open(os.path.join(src, 'games.json'), encoding='utf-8-sig'))
for e in g['entries']:
    e.update({'source': 'Local', 'exePath': fake, 'workingDirectory': os.path.dirname(fake), 'arguments': '--seconds 4'})
    a = os.path.join(src, 'art', e['id'].replace('-', ''))
    if os.path.isdir(a): shutil.copytree(a, os.path.join(dest, 'art', e['id'].replace('-', '')), dirs_exist_ok=True)
if os.path.isdir(os.path.join(src, 'cache', 'games')): shutil.copytree(os.path.join(src, 'cache', 'games'), os.path.join(dest, 'cache', 'games'), dirs_exist_ok=True)
if '--fav' in sys.argv and g['entries']:
    g['entries'][0]['favorite'] = True
json.dump(g, open(os.path.join(dest, 'games.json'), 'w', encoding='utf-8'), indent=1)
bad = [e['title'] for e in g['entries'] if e['exePath'] != fake]
if bad: raise SystemExit('UNSAFE ' + repr(bad))
print('games', len(g['entries']), 'want', len(g['want']))
