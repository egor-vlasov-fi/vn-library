# shared pieces of the v1.42 e2e (server, profile with a local connection key, launcher on the isolated desktop)
import base64, json, os, shutil, subprocess, sys, time, urllib.request, urllib.parse
import dev
class Server:
    def __init__(self, port, data, here): self.port, self.data, self.here, self.p = port, os.path.join(here, data), here, None
    def start(self, fresh=False):
        if fresh: shutil.rmtree(self.data, ignore_errors=True)
        self.log = open(os.path.join(self.here, f'e2e-server-{self.port}.log'), 'w' if fresh else 'a')
        self.p = subprocess.Popen([sys.executable, os.path.join(self.here, '..', 'v1.42', 'dev.py'), '--port', str(self.port), '--fake-port', str(self.port + 1), '--data', self.data], stdout=self.log, stderr=subprocess.STDOUT)
        for _ in range(50):
            try: urllib.request.urlopen(f'http://127.0.0.1:{self.port}/healthz', timeout=1); return
            except Exception: time.sleep(.2)
        raise SystemExit('server did not start')
    def stop(self):
        subprocess.run(['taskkill', '/F', '/T', '/PID', str(self.p.pid)], capture_output=True); self.p.wait(10); time.sleep(.5)
    def init(self): return urllib.parse.parse_qs(dev.app_url(self.port).split('#', 1)[1])['tgWebAppData'][0]
    def phone(self, method, path, body=None):
        h = {'X-Telegram-Init-Data': self.init(), **({'Content-Type': 'application/json'} if body else {})}
        with urllib.request.urlopen(urllib.request.Request(f'http://127.0.0.1:{self.port}/app/api/{path}', data=json.dumps(body).encode() if body else None, method=method, headers=h), timeout=30) as r:
            return json.loads(r.read())
    def status(self, vid): return self.phone('GET', f'pulse?ids={vid}')['states'][vid]['status']
    def code(self):
        raw = json.dumps({'url': f'http://127.0.0.1:{self.port}', 'token': dev.API}, separators=(',', ':')).encode()
        return 'vnlinbox1:' + base64.urlsafe_b64encode(raw).decode().rstrip('=')

def profile(d, srv, here):
    r = subprocess.run([sys.executable, os.path.join(here, 'mk.py'), d, '--set', 'tvIdleScreen=false'], capture_output=True, text=True).stdout.strip()
    assert r.startswith('ok'), r
    assert not os.path.exists(os.path.join(d, 'phone-inbox.key')), 'live key copied'
    lib = json.load(open(os.path.join(d, 'library.json'), encoding='utf-8-sig'))
    assert all(e.get('source') == 'Local' and e.get('exePath', '').endswith('FakeGame.exe') for e in lib['entries']), 'unsafe profile'
    cf = os.path.join(here, 'e2e.code'); open(cf, 'w').write(srv.code())
    out = subprocess.run(['pwsh', '-NoProfile', '-File', os.path.join(here, '..', 'v1.42', 'setkey.ps1'), '-Profile', d, '-CodeFile', cf], capture_output=True, text=True).stdout.strip()
    os.remove(cf); assert out == 'key written', out
    return d

def want(d): return {i['vnId']: i for i in json.load(open(os.path.join(d, 'preview-data.json'), encoding='utf-8-sig'))['wantToRead']['items']}

class Launcher:
    def __init__(self, exe, d, here): self.exe, self.d, self.here, self.pid = exe, d, here, None
    def start(self):
        self.mark = self.lines()
        out = subprocess.run(['pwsh', '-NoProfile', '-File', os.path.join(self.here, '..', 'v1.42', 'vnd.ps1'), '-Action', 'start', '-Data', self.d, '-LauncherExe', self.exe], capture_output=True, text=True).stdout.strip().splitlines()[-1]
        self.pid, path = out.split('|', 1)
        return path
    def stop(self): subprocess.run(['pwsh', '-NoProfile', '-File', os.path.join(self.here, '..', 'v1.42', 'vnd.ps1'), '-Action', 'stop', '-Data', self.d, '-Id', self.pid], capture_output=True)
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
