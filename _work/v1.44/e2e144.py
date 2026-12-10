# v1.44 (copy of e2e143 with the new My Profile › Recently removed sheet) phone sync end to end: a local VN Inbox (v1.42 service, fake Telegram, real VNDB), the launcher on the isolated desktop with a
# FakeGame copy of the live profile (no live phone key). Checks: v1.42 add/remove still work; a phone removal restored on the PC
# (My Profile › Recently removed) shows as saved on the phone; a PC removal leaves the phone's list and the phone's re-add brings
# back the same kept entry.
import json, os, subprocess, sys, time
HERE = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'v1.43'))  # v1.44 copy: the v1.43 helpers
sys.path.insert(0, HERE)
os.environ['VNL_SRC'] = r'C:\Claude Projects\VN\tools\PhoneInbox'
sys.path.insert(0, os.path.join(HERE, '..', 'v1.42'))
import dev
import e2e_lib as E
EXE = sys.argv[1] if len(sys.argv) > 1 else r'C:\Claude Projects\VN\src\VNLibrary\bin\Debug\net10.0-windows\win-x64\VNLibrary.exe'
res = []
def ok(c, m): res.append(bool(c)); print(('PASS ' if c else 'FAIL ') + m, flush=True)
def step(m): print(f'\n== {m}', flush=True)
def send(pid, kind, text, wait=1.2):
    subprocess.run(['pwsh', '-NoProfile', '-File', os.path.join(HERE, 'send.ps1'), '-Id', str(pid), '-Kind', kind, '-Text', text], capture_output=True); time.sleep(wait)
def killtest(): subprocess.run(['pwsh', '-NoProfile', '-File', os.path.join(HERE, 'killtest.ps1')], capture_output=True); time.sleep(1)
def keep(e): return {k: e.get(k) for k in ('vnId', 'title', 'addedUtc', 'reason', 'coverFile', 'description', 'releases', 'linkedEntries')}

killtest()
srv = E.Server(8797, 'data-e2e143', HERE)
try:
    srv.start(fresh=True)
    d = E.profile(os.path.join(HERE, 'p-e2e'), srv, HERE)
    before = E.want(d)
    ok('v3246' in before and 'v12402' in before and 'v4694' not in before, f'isolated profile: {len(before)} Want titles')
    L = E.Launcher(EXE, d, HERE)
    print('   exe', L.start())
    L.wait('Want to read shared with the phone', 90)

    step('1. v1.42 add from the phone still imports')
    srv.phone('POST', 'add', {'vnId': 'v4694', 'title': 'Iriya no Sora, UFO no Natsu', 'opId': 'e143-add-1'})
    L.wait('saved to Want to read', 75); L.wait('Want to read shared with the phone', 30)
    ok('v4694' in E.want(d) and srv.status('v4694') == 'saved', 'Iriya no Sora imported; phone: saved')

    step('2. remove Tsui no Sora on the phone (applied by the 45 s check)')
    tsui = E.want(d)['v3246']
    srv.phone('POST', 'remove', {'vnId': 'v3246', 'opId': 'e143-rm-1'})
    L.wait('removed from Want to read (entry kept', 75); L.wait('Want to read shared with the phone', 30)
    q = srv.phone('GET', 'queue')
    ok('v3246' not in E.want(d) and srv.status('v3246') == 'none' and 'v3246' in [x['vnId'] for x in q['recentlyRemoved']], 'gone on the PC; phone: none, in its Recently removed')

    step('3. Restore it on the PC from My Profile › Recently removed')
    send(L.pid, 'n', 'Up', .6)
    send(L.pid, 'c', 'click:My Profile*', 2)
    send(L.pid, 'c', 'click:Recently removed*', 2)  # v1.44 the link opens the Recently removed sheet
    send(L.pid, 'c', 'click:Recently removed: Tsui no Sora*', 2)
    L.wait('restored on this PC', 20)
    L.wait('Want to read shared with the phone', 40)
    w = E.want(d)
    ok(keep(w.get('v3246') or {}) == keep(tsui), 'the same entry is back (date, cover, synopsis, releases, links)')
    q = srv.phone('GET', 'queue')
    ok(srv.status('v3246') == 'saved' and 'v3246' not in [x['vnId'] for x in q['recentlyRemoved']], 'phone: saved, no longer in its Recently removed')
    send(L.pid, 'n', 'Back', 1)

    step('4. remove Fata Morgana on the PC; the phone list follows; the phone adds it back')
    fata = E.want(d)['v12402']
    send(L.pid, 'c', 'click:TV Want to read', 1.5)
    send(L.pid, 'c', 'focus:Fata Morgana*', .8)
    send(L.pid, 'n', 'Menu', 1.2)
    send(L.pid, 'c', 'click:Remove from Want to read', 1.5)
    L.wait('removed on this PC', 10)
    L.wait('Want to read shared with the phone', 70)
    ok('v12402' not in E.want(d) and srv.status('v12402') == 'none', 'gone on the PC; phone: none')
    st = json.load(open(os.path.join(d, 'phone-inbox.json'), encoding='utf-8-sig'))
    loc = [r for r in st['removals'] if r['vnId'] == 'v12402']
    ok(loc and loc[0].get('origin') == 'pc' and loc[0]['id'] < 0 and loc[0].get('stash'), 'one history: phone-inbox.json keeps it (origin pc, local id, entry kept)')
    log = open(os.path.join(HERE, f'e2e-server-{srv.port}.log'), encoding='utf-8').read()
    ok(f"/v1/changes/{loc[0]['id']}" not in log if loc else False, 'the local removal is never sent to the service as a change')
    srv.phone('POST', 'add', {'vnId': 'v12402', 'opId': 'e143-add-2'})
    L.wait('kept entry from Recently removed', 75); L.wait('Want to read shared with the phone', 30)
    ok(keep(E.want(d).get('v12402') or {}) == keep(fata) and srv.status('v12402') == 'saved', 'the phone add brought back the same kept entry; phone: saved')

    L.stop()
    final = E.want(d)
    ok(all(keep(final.get(k) or {}) == keep(v) for k, v in before.items()), 'every original Want title is as it was')
finally:
    killtest()
    try: srv.stop()
    except Exception: pass
print(f'\n{sum(res)}/{len(res)} passed')
