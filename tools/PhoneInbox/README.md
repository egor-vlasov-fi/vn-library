# VN Library phone inbox (Add from phone)

Send a VNDB or Steam link to your own Telegram bot while your PC is off. The bot stores it in a small queue on an always-on
host and replies "Stored #N". The next time VN Library starts online it saves the title to **Want to read**, then marks the
link done (the bot tells you). Links it can't resolve on its own (a Steam bundle with several works, an unknown app) stay in
the queue and show under **Want to read › From phone** in TV Mode, where you choose a work, try again or dismiss.

The service only stores the links you send and their import state. Your library, Want to read list and saves stay on the PC.

## What you need

* A Telegram bot token: talk to **@BotFather**, `/newbot`, copy the token.
* Your numeric Telegram user id: message **@userinfobot** (or any "my id" bot). Only this account is answered.
* An always-on machine with **Python 3.10+** (a small VPS, a Raspberry Pi, a NAS, a free cloud VM). No packages to install.
* A way for VN Library to reach it over **HTTPS**: a domain with Caddy/nginx in front, or a Cloudflare Tunnel. Telegram itself
  needs no inbound access (the bot long-polls Telegram).

## Set up

```sh
mkdir -p ~/vnl-inbox && cp vnl_inbox.py ~/vnl-inbox/ && cd ~/vnl-inbox
python3 vnl_inbox.py init --config config.json        # creates config.json (chmod 600) with a random API token
nano config.json                                      # set telegram_token and allowed_user_id
python3 vnl_inbox.py run --config config.json         # bot + API on 127.0.0.1:8787
```

Put HTTPS in front, for example Caddy (`/etc/caddy/Caddyfile`):

```
inbox.example.org {
    reverse_proxy 127.0.0.1:8787
}
```

or a Cloudflare Tunnel to `http://127.0.0.1:8787`. Then run it as a service (systemd example):

```ini
[Unit]
Description=VN Library phone inbox
After=network-online.target
[Service]
WorkingDirectory=/home/you/vnl-inbox
ExecStart=/usr/bin/python3 /home/you/vnl-inbox/vnl_inbox.py run --config /home/you/vnl-inbox/config.json
Restart=always
[Install]
WantedBy=multi-user.target
```

## Connect VN Library

```sh
python3 vnl_inbox.py connect-code --config config.json --url https://inbox.example.org
```

Copy the printed `vnlinbox1:…` code to the PC, then in TV Mode: **Settings › Add from phone › Paste connection code**
(or Type connection code). The code is stored encrypted for your Windows account in the profile (`phone-inbox.key`), never in
settings, backups or logs. From then on VN Library syncs at every start (and **Sync now** in the From phone sheet).

## Using it

* Send `https://vndb.org/v12402` or `https://store.steampowered.com/app/…` (several links in one message are fine).
* `/status` shows what is waiting and the latest results.
* A repeated link is answered "Already waiting" or "Already added earlier"; a work reached through both its VNDB and its
  Steam link is saved once.
* A demo's Steam page saves the work it is a demo of (to read it); it never makes the full game count as owned.

## Notes

* The queue is a SQLite file next to the config (`vnl-inbox.sqlite3`). Each Telegram update is stored exactly once (the
  update offset is saved in the same transaction), so restarts don't lose or repeat links.
* VN Library acknowledges an item only after it was saved locally or found already saved; a lost acknowledgement is repeated
  on the next start without saving twice.
* Tests: `python3 test_vnl_inbox.py`. `fake_telegram.py` is a stand-in Telegram API for local testing
  (`telegram_api_base` in the config).
