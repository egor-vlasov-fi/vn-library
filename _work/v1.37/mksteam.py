# mksteam.py [--ext-missing] [--no-sg]  — synthetic Steam root for v1.37 tests (never the real Steam folder).
#   steam-fake      main library: STEINS;GATE 0 (825630, a different work) and a same-name "STEINS;GATE" under AppID 999001
#   steam-fake-ext  second library: STEINS;GATE (412830, the AppID VNDB lists for v2002)
import os, shutil, sys
W = r'C:\Claude Projects\VN\_work\v1.37'
R = os.path.join(W, 'steam-fake'); EXT = os.path.join(W, 'steam-fake-ext')
for d in (R, EXT):
    if os.path.exists(d): shutil.rmtree(d)

def man(lib, app, name, d):
    sa = os.path.join(lib, 'steamapps'); os.makedirs(os.path.join(sa, 'common', d), exist_ok=True)
    with open(os.path.join(sa, 'appmanifest_%d.acf' % app), 'w') as f:
        f.write('"AppState"\n{\n "appid" "%d"\n "name" "%s"\n "StateFlags" "4"\n "installdir" "%s"\n "SizeOnDisk" "1000"\n}\n' % (app, name, d))

os.makedirs(os.path.join(R, 'steamapps'))
esc = lambda p: p.replace('\\', '\\\\')
with open(os.path.join(R, 'steamapps', 'libraryfolders.vdf'), 'w') as f:
    f.write('"libraryfolders"\n{\n "0" { "path" "%s" }\n "1" { "path" "%s" }\n}\n' % (esc(R), esc(EXT)))
man(R, 825630, 'STEINS;GATE 0', 'STEINS;GATE 0')
man(R, 999001, 'STEINS;GATE', 'STEINS;GATE Other')
if '--ext-missing' not in sys.argv and '--no-sg' not in sys.argv: man(EXT, 412830, 'STEINS;GATE', 'STEINS;GATE')
print('ok', R)
