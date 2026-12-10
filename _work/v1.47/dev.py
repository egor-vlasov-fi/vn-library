# dev.py [--port 8871] [--data DIR] [--igdb real|fake|dead|off]  v1.47: VN Inbox (this repo's tools/PhoneInbox) with the Mini App against fake
# Telegram. --igdb real: the always2l8.com Twitch app's credentials, loaded from that project's .env.local into the server's environment only
# (never printed); fake: fake_igdb.py (recorded answers); dead: credentials set but IGDB unreachable (fallback); off: no credentials.
import argparse, hashlib, hmac, json, os, subprocess, sys, time, urllib.parse
HERE = os.path.dirname(os.path.abspath(__file__))
SRC = r'C:\Claude Projects\VN\tools\PhoneInbox'
TOKEN, USER = '123456:TEST-fake-token-for-dev', 42
API = 'dev-api-token-0123456789-abcdefghij'

def init_data(user=USER, token=TOKEN, age=0):
    f = {'auth_date': str(int(time.time()) - age), 'query_id': 'AAEdev', 'user': json.dumps({'id': user, 'first_name': 'Dev', 'language_code': 'en'}, separators=(',', ':'))}
    dcs = '\n'.join(f'{k}={f[k]}' for k in sorted(f))
    secret = hmac.new(b'WebAppData', token.encode(), hashlib.sha256).digest()
    f['hash'] = hmac.new(secret, dcs.encode(), hashlib.sha256).hexdigest()
    return urllib.parse.urlencode(f)

def app_url(port, user=USER):
    theme = json.dumps({'bg_color': '#0e0e15', 'text_color': '#ffffff'})
    return f'http://127.0.0.1:{port}/app/#' + urllib.parse.urlencode({'tgWebAppData': init_data(user), 'tgWebAppVersion': '8.0', 'tgWebAppPlatform': 'ios', 'tgWebAppThemeParams': theme})

def website_igdb_env():
    out = {}
    for line in open(r'C:\Claude Projects\Always 2 L 8\.env.local', encoding='utf-8'):
        line = line.strip()
        if line.startswith(('IGDB_CLIENT_ID=', 'IGDB_CLIENT_SECRET=')):
            k, v = line.split('=', 1); out[k] = v.strip().strip('"').strip("'")
    return out

if __name__ == '__main__':
    ap = argparse.ArgumentParser(); ap.add_argument('--port', type=int, default=8871); ap.add_argument('--fake-port', type=int, default=8872)
    ap.add_argument('--igdb-port', type=int, default=8873); ap.add_argument('--data', default=os.path.join(HERE, 'srv')); ap.add_argument('--igdb', default='real')
    ap.add_argument('--url-only', action='store_true')
    a = ap.parse_args()
    if a.url_only: print(app_url(a.port)); sys.exit()
    os.makedirs(a.data, exist_ok=True)
    procs = [subprocess.Popen([sys.executable, '-I', os.path.join(SRC, 'fake_telegram.py'), '--port', str(a.fake_port)])]
    env = dict(os.environ, VNL_API_TOKEN=API, TELEGRAM_BOT_TOKEN=TOKEN, TELEGRAM_ALLOWED_USER_ID=str(USER), PORT=str(a.port), VNL_LISTEN_HOST='127.0.0.1',
               VNL_DATA_DIR=a.data, TELEGRAM_API_BASE=f'http://127.0.0.1:{a.fake_port}', VNDB_API_BASE=f'http://127.0.0.1:{a.fake_port}/vndb/kana')
    for k in [k for k in env if k.startswith(('RAILWAY_', 'IGDB_'))]: env.pop(k)
    if a.igdb == 'real':
        env.update(website_igdb_env())
    elif a.igdb == 'fake':
        procs.append(subprocess.Popen([sys.executable, '-I', os.path.join(SRC, 'fake_igdb.py'), '--port', str(a.igdb_port)]))
        env.update(IGDB_CLIENT_ID='fake-igdb-client', IGDB_CLIENT_SECRET='fake-igdb-secret', IGDB_TEST_API_BASE=f'http://127.0.0.1:{a.igdb_port}/v4',
                   IGDB_TEST_TOKEN_URL=f'http://127.0.0.1:{a.igdb_port}/oauth2/token')
    elif a.igdb == 'dead':
        env.update(website_igdb_env()); env.update(IGDB_TEST_API_BASE='http://127.0.0.1:9/v4', IGDB_TEST_TOKEN_URL='http://127.0.0.1:9/oauth2/token')
    print('APP', app_url(a.port), 'IGDB mode', a.igdb, flush=True)
    try:
        subprocess.call([sys.executable, '-I', os.path.join(SRC, 'vnl_inbox.py'), 'serve'], env=env)
    finally:
        for p in procs: p.terminate()
