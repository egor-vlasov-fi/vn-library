# v1.42 end to end with the real launcher on an isolated profile and desktop, a local VN Inbox (fake Telegram, real VNDB).
import base64, json, os, shutil, subprocess, sys, time, urllib.request, urllib.parse
import dev
HERE = os.path.dirname(os.path.abspath(__file__))
NEW = r'C:\Claude Projects\VN\publish\VNLibrary-win-x64-v1.42.0-preview\VNLibrary.exe'
OLD = r'C:\Claude Projects\VN\publish\VNLibrary-win-x64-v1.41.0-preview\VNLibrary.exe'
res = []
def ok(c, m): res.append(c); print(('PASS ' if c else 'FAIL ') + m, flush=True)
def step(m): print(f'\n== {m}', flush=True)

class Server:
    def __init__(self, port, data): self.port, self.data, self.p = port, os.path.join(HERE, data), None
    def start(self, fresh=False):
        if fresh: shutil.rmtree(self.data, ignore_errors=True)
        self.log = open(os.path.join(HERE, f'e2e-server-{self.port}.log'), 'w' if fresh else 'a')
        self.p = subprocess.Popen([sys.executable, os.path.join(HERE, 'dev.py'), '--port', str(self.port), '--fake-port', str(self.port + 1), '--data', self.data], stdout=self.log, stderr=subprocess.STDOUT)
        for _ in range(50):
            try: urllib.request.urlopen(f'http://127.0.0.1:{self.port}/healthz', timeout=1); return
            except Exception: time.sleep(.2)
        raise SystemExit('server did not start')
    def stop(self):
        subprocess.run(['taskkill', '/F', '/T', '/PID', str(self.p.pid)], capture_output=True)
        self.p.wait(10); time.sleep(.5)
    def init(self): return urllib.parse.parse_qs(dev.app_url(self.port).split('#', 1)[1])['tgWebAppData'][0]
    def phone(self, method, path, body=None):
        h = {'X-Telegram-Init-Data': self.init(), **({'Content-Type': 'application/json'} if body else {})}
        with urllib.request.urlopen(urllib.request.Request(f'http://127.0.0.1:{self.port}/app/api/{path}', data=json.dumps(body).encode() if body else None, method=method, headers=h), timeout=30) as r:
            return json.loads(r.read())
    def status(self, vid): return self.phone('GET', f'pulse?ids={vid}')['states'][vid]['status']
    def code(self):
        raw = json.dumps({'url': f'http://127.0.0.1:{self.port}', 'token': dev.API}, separators=(',', ':')).encode()
        return 'vnlinbox1:' + base64.urlsafe_b64encode(raw).decode().rstrip('=')

def profile(name, srv):
    d = os.path.join(HERE, name)
    shutil.rmtree(d, ignore_errors=True); shutil.copytree(os.path.join(HERE, '..', 'v1.41', 'p-141'), d, ignore=shutil.ignore_patterns('logs', 'phone-inbox.*'))
    lib = json.load(open(os.path.join(d, 'library.json'), encoding='utf-8-sig'))
    assert all(e.get('source') == 'Local' and e.get('exePath', '').endswith('FakeGame.exe') for e in lib['entries']), 'unsafe profile'
    cf = os.path.join(HERE, f'{name}.code'); open(cf, 'w').write(srv.code())
    out = subprocess.run(['pwsh', '-NoProfile', '-File', os.path.join(HERE, 'setkey.ps1'), '-Profile', d, '-CodeFile', cf], capture_output=True, text=True).stdout.strip()
    os.remove(cf); assert out == 'key written', out
    return d

def want(d):
    return {i['vnId']: i for i in json.load(open(os.path.join(d, 'preview-data.json'), encoding='utf-8-sig'))['wantToRead']['items']}

class Launcher:
    def __init__(self, exe, d): self.exe, self.d, self.pid = exe, d, None
    def start(self):
        self.mark = self.lines()
        out = subprocess.run(['pwsh', '-NoProfile', '-File', os.path.join(HERE, 'vnd.ps1'), '-Action', 'start', '-Data', self.d, '-LauncherExe', self.exe], capture_output=True, text=True).stdout.strip().splitlines()[-1]
        self.pid, path = out.split('|', 1); print('   launcher', self.pid, path)
        return path
    def stop(self):
        subprocess.run(['pwsh', '-NoProfile', '-File', os.path.join(HERE, 'vnd.ps1'), '-Action', 'stop', '-Data', self.d, '-Id', self.pid], capture_output=True)
    def lines(self):
        p = os.path.join(self.d, 'logs', 'vnlibrary.log')
        return open(p, encoding='utf-8', errors='replace').read().splitlines() if os.path.exists(p) else []
    def wait(self, text, t=90):
        t0 = time.time()
        while time.time() - t0 < t:
            all_ = self.lines(); new = all_[len(self.mark):]
            idx = [k for k, l in enumerate(new) if text in l]
            if idx: self.mark = all_[:len(self.mark) + idx[0] + 1]; return time.time() - t0, new[idx[0]]
            time.sleep(.5)
        raise TimeoutError(text)

def killtest(): subprocess.run(['pwsh', '-NoProfile', '-File', os.path.join(HERE, 'killtest.ps1')], capture_output=True); time.sleep(1)
killtest()
def sh(line): return line.split(' ', 2)[-1][:150]
srv = Server(8793, 'data-e2e')
try:
    srv.start(fresh=True)
    d = profile('p-142', srv)
    before = want(d)
    ok('v4694' not in before and 'v3246' in before, f'isolated profile: {len(before)} Want titles (copy), Iriya no Sora not saved, Tsui no Sora saved')
    L = Launcher(NEW, d)

    step('1. launcher closed: add Iriya no Sora (v4694) from the phone')
    r = srv.phone('POST', 'add', {'vnId': 'v4694', 'title': 'Iriya no Sora, UFO no Natsu', 'opId': 'e2e-add-0001'})
    ok((r['result'], r['status']) == ('queued', 'adding'), f"phone: {r['result']} #{r['id']} → {r['status']}")

    step('2. open the launcher (v1.42.0): start-up sync imports it and shares the list')
    print('   exe', L.start())
    dt, line = L.wait('Want to read shared with the phone'); print('  ', sh(line))
    w = want(d)
    ok('v4694' in w, f'profile Want: Iriya no Sora saved ({len(w)} titles)')
    ok(srv.status('v4694') == 'saved', 'phone: saved (confirmed)')
    added_entry = w['v4694']

    step('3. remove it from the phone while the launcher runs (no restart, no Sync now)')
    added_entry = want(d)['v4694']  # as it is when removed (details are fetched after the import)
    t0 = time.time(); r = srv.phone('POST', 'remove', {'vnId': 'v4694', 'opId': 'e2e-rm-0001'})
    ok(r['status'] == 'removing', 'phone: removing (waiting for PC)')
    dt, line = L.wait('removed from Want to read (entry kept', 70); print('  ', sh(line))
    ok(dt < 60, f'applied by the 45 s check {time.time()-t0:.0f} s after the tap')
    L.wait('Want to read shared with the phone', 20)
    ok('v4694' not in want(d), 'profile Want: Iriya no Sora gone')
    q = srv.phone('GET', 'queue')
    ok(srv.status('v4694') == 'none' and [x['vnId'] for x in q['recentlyRemoved']] == ['v4694'], 'phone: none, listed in Recently removed')
    ok(q['removalsSupported'], 'service has seen a launcher that applies removals')

    step('4. Restore from the phone, synced again')
    t0 = time.time(); r = srv.phone('POST', 'add', {'vnId': 'v4694', 'opId': 'e2e-restore-0001'})
    ok((r['result'], r['status']) == ('queued', 'adding'), f"phone: restore queued #{r['id']}")
    dt, line = L.wait('restored to Want to read', 70); print('  ', sh(line))
    w = want(d)
    same = {k: added_entry.get(k) for k in ('vnId', 'title', 'addedUtc', 'reason')} == {k: (w.get('v4694') or {}).get(k) for k in ('vnId', 'title', 'addedUtc', 'reason')}
    ok(same, f"profile Want: the same entry is back, added {added_entry.get('addedUtc')} ({time.time()-t0:.0f} s after the tap)")
    if w.get('v4694') != added_entry: print('   differs:', [k for k in set(added_entry) | set(w.get('v4694') or {}) if added_entry.get(k) != (w.get('v4694') or {}).get(k)])
    L.wait('Want to read shared with the phone', 20)
    ok(srv.status('v4694') == 'saved', 'phone: saved')

    step('5. remove Tsui no Sora (an older entry with its cover/art), then close the launcher')
    tsui = want(d)['v3246']
    srv.phone('POST', 'remove', {'vnId': 'v3246'})
    L.wait('removed from Want to read (entry kept', 70)
    ok('v3246' not in want(d), 'profile Want: Tsui no Sora gone')
    cover = tsui.get('coverFile'); ok(not cover or os.path.exists(os.path.join(d, cover)), f'its cover file kept for a restore: {cover}')
    time.sleep(2); L.stop()
    st = json.load(open(os.path.join(d, 'phone-inbox.json'), encoding='utf-8-sig'))
    ok(any(x['vnId'] == 'v3246' and x.get('stash') for x in st['removals']), 'phone-inbox.json keeps the removed entry')

    step('6. launcher closed: Restore from the phone, then the service restarts (persistence)')
    r = srv.phone('POST', 'add', {'vnId': 'v3246'})
    srv.stop(); srv.start()
    ok(srv.status('v3246') == 'adding', 'after a service restart: the restore is still waiting')
    L.start()
    L.wait('restored to Want to read', 60); L.wait('Want to read shared with the phone', 20)
    ok(want(d).get('v3246') == tsui, 'profile Want: Tsui no Sora back exactly as it was (cover, notes, links, date)')
    ok(srv.status('v3246') == 'saved', 'phone: saved')
    L.stop()
    ok(all(want(d).get(k) == v for k, v in before.items()), 'every original Want title is as it was')
finally:
    killtest()
    try: srv.stop()
    except Exception: pass

# ---- backward compatibility with v1.41.0
srv = Server(8795, 'data-compat')
try:
    step('7. v1.41.0 launcher with the new service: adds still import, a removal is never taken for an add')
    srv.start(fresh=True)
    d = profile('p-142-old', srv)
    L = Launcher(OLD, d); print('   exe', L.start())
    L.wait('Want to read shared with the phone'); L.stop()
    r1 = srv.phone('POST', 'remove', {'vnId': 'v17'}); r2 = srv.phone('POST', 'add', {'vnId': 'v4694'})
    ok((r1['status'], r2['status']) == ('removing', 'adding'), 'phone: remove Ever17 + add Iriya no Sora')
    q = srv.phone('GET', 'queue'); ok(q['removalsSupported'] is False, 'Mini App knows no launcher applies removals yet (shows the 1.42 hint)')
    L.start(); L.wait('Want to read shared with the phone'); L.stop()
    w = want(d)
    ok('v4694' in w and 'v17' in w, 'v1.41.0 imported the add and left Ever17 alone')
    log = open(os.path.join(HERE, 'e2e-server-8795.log'), encoding='utf-8').read()
    ok('/v1/changes' not in log, 'v1.41.0 never asked for changes')
    ok(srv.status('v17') == 'removing', 'the removal still waits for a newer launcher')
    step('8. the same profile on v1.42.0 applies it')
    L = Launcher(NEW, d); L.start(); L.wait('removed from Want to read (entry kept', 60); L.wait('Want to read shared with the phone', 20); L.stop()
    ok('v17' not in want(d) and srv.status('v17') == 'none', 'v1.42.0 removed Ever17')
finally:
    killtest()
    try: srv.stop()
    except Exception: pass
print(f'\n{sum(res)}/{len(res)} passed')
