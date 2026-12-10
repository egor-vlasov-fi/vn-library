# dev.py [--port 8791] [--data DIR] [--vndb real|fake]  — VN Inbox with the Mini App against fake Telegram (+ real VNDB by default).
# Prints a browser URL carrying test initData signed with the fake bot token for user 42 (what Telegram would pass).
import argparse, hashlib, hmac, json, os, subprocess, sys, threading, time, urllib.parse
HERE = os.path.dirname(os.path.abspath(__file__))
SRC = os.environ.get('VNL_SRC') or os.path.join(os.environ['TEMP'], 'claude', '9df78a1d7477b659', '55793a1d-b99f-4809-b24f-ec5baac112ab', 'scratchpad', 'repo', 'tools', 'PhoneInbox')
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

if __name__ == '__main__':
    ap = argparse.ArgumentParser(); ap.add_argument('--port', type=int, default=8791); ap.add_argument('--fake-port', type=int, default=8792)
    ap.add_argument('--data', default=os.path.join(HERE, 'data')); ap.add_argument('--vndb', default='real'); ap.add_argument('--url-only', action='store_true')
    a = ap.parse_args()
    if a.url_only: print(app_url(a.port)); sys.exit()
    os.makedirs(a.data, exist_ok=True)
    fake = subprocess.Popen([sys.executable, '-I', os.path.join(SRC, 'fake_telegram.py'), '--port', str(a.fake_port)])
    env = dict(os.environ, VNL_API_TOKEN=API, TELEGRAM_BOT_TOKEN=TOKEN, TELEGRAM_ALLOWED_USER_ID=str(USER), PORT=str(a.port), VNL_LISTEN_HOST='127.0.0.1',
               VNL_DATA_DIR=a.data, TELEGRAM_API_BASE=f'http://127.0.0.1:{a.fake_port}',
               VNDB_API_BASE='https://api.vndb.org/kana' if a.vndb == 'real' else f'http://127.0.0.1:{a.fake_port}/vndb/kana')
    for k in [k for k in env if k.startswith('RAILWAY_')]: env.pop(k)
    print('APP', app_url(a.port), flush=True)
    try:
        subprocess.call([sys.executable, '-I', os.path.join(SRC, 'vnl_inbox.py'), 'serve'], env=env)
    finally:
        fake.terminate()
