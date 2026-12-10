# Minimal Chrome DevTools Protocol client (stdlib only) for headless Edge: phone emulation, eval, screenshots.
import base64, json, os, socket, struct, subprocess, time, urllib.request
EDGE = r'C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe'

class WS:
    def __init__(self, url):
        host, rest = url[5:].split('/', 1); h, p = host.split(':')
        self.s = socket.create_connection((h, int(p))); key = base64.b64encode(os.urandom(16)).decode()
        self.s.sendall(f'GET /{rest} HTTP/1.1\r\nHost: {host}\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Key: {key}\r\nSec-WebSocket-Version: 13\r\n\r\n'.encode())
        buf = b''
        while b'\r\n\r\n' not in buf: buf += self.s.recv(1)
    def send(self, txt):
        b = txt.encode(); hdr = bytearray([0x81]); n = len(b); mask = os.urandom(4)
        if n < 126: hdr.append(0x80 | n)
        elif n < 65536: hdr.append(0x80 | 126); hdr += struct.pack('>H', n)
        else: hdr.append(0x80 | 127); hdr += struct.pack('>Q', n)
        self.s.sendall(bytes(hdr) + mask + bytes(c ^ mask[i % 4] for i, c in enumerate(b)))
    def _n(self, n):
        b = b''
        while len(b) < n:
            c = self.s.recv(n - len(b))
            if not c: raise EOFError
            b += c
        return b
    def recv(self):
        data = b''
        while True:
            h1, h2 = self._n(2); n = h2 & 0x7f
            if n == 126: n = struct.unpack('>H', self._n(2))[0]
            elif n == 127: n = struct.unpack('>Q', self._n(8))[0]
            data += self._n(n)
            if h1 & 0x80: return data.decode()

class Browser:
    def __init__(self, profile, port=9333, w=390, h=844, dpr=2):
        self.proc = subprocess.Popen([EDGE, '--headless=new', f'--remote-debugging-port={port}', f'--user-data-dir={profile}', '--no-first-run',
                                      '--hide-scrollbars', f'--window-size={w},{h}', 'about:blank'])
        for _ in range(50):
            try: tabs = json.load(urllib.request.urlopen(f'http://127.0.0.1:{port}/json')); break
            except Exception: time.sleep(0.2)
        page = next(t for t in tabs if t['type'] == 'page')
        self.ws = WS(page['webSocketDebuggerUrl']); self.i = 0; self.events = []
        self.cmd('Page.enable'); self.cmd('Runtime.enable')
        self.cmd('Emulation.setDeviceMetricsOverride', width=w, height=h, deviceScaleFactor=dpr, mobile=True)
        self.cmd('Emulation.setTouchEmulationEnabled', enabled=True, maxTouchPoints=5)
    def cmd(self, method, **params):
        self.i += 1; me = self.i
        self.ws.send(json.dumps({'id': me, 'method': method, 'params': params}))
        while True:
            m = json.loads(self.ws.recv())
            if m.get('id') == me:
                if 'error' in m: raise RuntimeError(m['error'])
                return m.get('result', {})
            self.events.append(m)
    def ev(self, js, wait=True):
        r = self.cmd('Runtime.evaluate', expression=js, awaitPromise=wait, returnByValue=True)
        if 'exceptionDetails' in r: raise RuntimeError(r['exceptionDetails'].get('exception', {}).get('description') or r['exceptionDetails'])
        return r.get('result', {}).get('value')
    def go(self, url): self.cmd('Page.navigate', url=url); time.sleep(1.5)
    def wait(self, js, t=15):
        end = time.time() + t
        while time.time() < end:
            if self.ev(js): return True
            time.sleep(0.25)
        raise TimeoutError(js)
    def shot(self, path, full=False):
        r = self.cmd('Page.captureScreenshot', format='png', captureBeyondViewport=full)
        open(path, 'wb').write(base64.b64decode(r['data'])); return path
    def swipe(self, x0, y0, x1, y1, steps=8):
        self.cmd('Input.dispatchTouchEvent', type='touchStart', touchPoints=[{'x': x0, 'y': y0}])
        for k in range(1, steps + 1):
            self.cmd('Input.dispatchTouchEvent', type='touchMove', touchPoints=[{'x': x0 + (x1 - x0) * k / steps, 'y': y0 + (y1 - y0) * k / steps}]); time.sleep(0.02)
        self.cmd('Input.dispatchTouchEvent', type='touchEnd', touchPoints=[])
    def tapxy(self, x, y):
        self.cmd('Input.dispatchTouchEvent', type='touchStart', touchPoints=[{'x': x, 'y': y}]); self.cmd('Input.dispatchTouchEvent', type='touchEnd', touchPoints=[])
    def logs(self):
        return [e['params'].get('exceptionDetails', {}).get('exception', {}).get('description') or [a.get('value') for a in e['params'].get('args', [])] for e in self.events if e.get('method') == 'Runtime.exceptionThrown' or (e.get('method') == 'Runtime.consoleAPICalled' and e['params'].get('type') in ('error', 'warning'))]
    def close(self): self.proc.terminate()
