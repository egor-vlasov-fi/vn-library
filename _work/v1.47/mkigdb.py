# mkigdb.py <profile>: after mk.py, Game Shelf from the LIVE games.json (read only): the Silent Hill 2 card (edition label set to
# "Enhanced Edition", a test argument added) and a Silent Hill 3 card (the live profile has SH3 only on Want to play) with a cover
# chosen by hand. Executables are inert copies under _work\v1.47\fakegames (sh2pc.exe, sh3.exe); runs use NO_LAUNCH as well.
import json, os, shutil, sys, uuid, glob
dest = os.path.abspath(sys.argv[1]); assert dest.lower().startswith(r'c:\claude projects\vn\_work\v1.47'), dest
live = os.path.join(os.environ['LOCALAPPDATA'], 'VNLibrary')
fk = r'C:\Claude Projects\VN\_work\v1.47\fakegames'
g = json.load(open(os.path.join(live, 'games.json'), encoding='utf-8-sig'))
sh2 = next(e for e in g['entries'] if 'silent hill 2' in e['title'].lower())
sh2.update(edition='Enhanced Edition', exePath=fk + r'\SH_2_DC\sh2pc.exe', workingDirectory=fk + r'\SH_2_DC', arguments='-test-arg')
sh2.pop('effectiveWorkingDirectory', None)
sh3id = str(uuid.UUID('5b3e0000-0000-4000-8000-000000000003'))
art = os.path.join(dest, 'art', sh3id.replace('-', '')); os.makedirs(art, exist_ok=True)
src_cover = sorted(glob.glob(os.path.join(live, 'art', '*', '*cover*.jpg')))[0]
own = os.path.join(art, 'cover-own' + os.path.splitext(src_cover)[1]); shutil.copy(src_cover, own)
sh3 = {k: v for k, v in sh2.items() if k in ('source', 'steamControllerMode', 'steamInputDisabledConfirmed', 'remapperEnabled')}
sh3.update(id=sh3id, title='Silent Hill 3', edition='', description='', exePath=fk + r'\SH3\sh3.exe', workingDirectory=fk + r'\SH3', arguments='',
           addedUtc='2026-12-10T14:00:00Z', lastPlayedUtc='2026-12-10T15:00:00Z', playTimeSeconds=1234, coverFile=os.path.relpath(own, dest),
           favorite=True, importedTitle='Silent Hill 3')
g['entries'] = [sh2, sh3]
g['meta'] = [m for m in g['meta'] if m['entryId'] == sh2['id']] + [{'entryId': sh3id, 'coverManual': True, 'descriptionManual': False, 'titleManual': False}]
for sub in ('cache\games',):
    s = os.path.join(live, sub)
    if os.path.isdir(s): shutil.copytree(s, os.path.join(dest, sub), dirs_exist_ok=True)
json.dump(g, open(os.path.join(dest, 'games.json'), 'w', encoding='utf-8'), indent=1)
bad = [e['title'] for e in g['entries'] if not e['exePath'].startswith(fk)]
if bad: raise SystemExit('UNSAFE ' + repr(bad))
for e in g['entries']: print(f"  {e['title']} [{e.get('edition')}] {e['exePath']} args='{e.get('arguments')}' play={e.get('playTimeSeconds')} cover={e.get('coverFile')}")
print('want', [w['id'] for w in g['want']])
