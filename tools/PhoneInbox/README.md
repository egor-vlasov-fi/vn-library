# VN Library phone inbox (Add from phone)

Search VNDB from your own Telegram bot's button menu (or send it a VNDB or Steam link) while your PC is off. The bot stores the
chosen work in a small queue on an always-on host and replies "Queued #N". The next time VN Library starts online it saves the title to **Want to read**, then marks the
link done (the bot tells you). Links it can't resolve on its own (a Steam bundle with several works, an unknown app) stay in
the queue and show under **Want to read › From phone** in TV Mode, where you choose a work, try again or dismiss.

The service stores the links you send and their import state and, from VN Library 1.41, a read-only copy of your Want to read
list (VNDB id, title, release date, VNDB cover address and its content rating, date saved) so the phone can show it while the
PC is off. Your library, play time, saves, local files and settings stay on the PC.

## What you need

* A Telegram bot token: talk to **@BotFather**, `/newbot`, copy the token.
* Your numeric Telegram user id: message **@userinfobot** (or any "my id" bot). Only this account is answered.
* An always-on machine with **Python 3.10+** (a small VPS, a Raspberry Pi, a NAS, a free cloud VM). No packages to install.
* A way for VN Library to reach it over **HTTPS**: a domain with Caddy/nginx in front, or a Cloudflare Tunnel. Telegram itself
  needs no inbound access (the bot long-polls Telegram).

## Set up

```sh
mkdir -p ~/vnl-inbox && cp vnl_inbox.py ~/vnl-inbox/ && cd ~/vnl-inbox
python3 vnl_inbox.py setup --config config.json       # random API token + bot token (typed hidden, checked) + your user id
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

## Host it on Railway

The folder has a `Dockerfile` for hosted mode (`python3 vnl_inbox.py serve`): every setting comes from environment
variables, the HTTP API listens on `0.0.0.0:$PORT`, and the SQLite queue lives on a volume at `/data`.

* Service settings: **Source** this repo and branch, **Root Directory** `/tools/PhoneInbox` (the Dockerfile there is used),
  **Watch Paths** `/tools/PhoneInbox/**`, **Healthcheck Path** `/healthz`, one replica (volumes allow no more).
* **Volume** mounted at `/data`. On Railway the service refuses to start without one, so the queue never lands on
  storage that a redeploy throws away.
* **Variables**: `VNL_API_TOKEN` (24+ characters, see below), `TELEGRAM_BOT_TOKEN`, `TELEGRAM_ALLOWED_USER_ID`. Without the
  two Telegram variables the service runs API only. Optional: `VNL_FIRST_ITEM_ID` (default 1001, see Notes),
  `VNL_NOTIFY_ON_IMPORT`, `VNL_SHOW_EXPLICIT_COVERS`, `VNL_PUBLIC_URL`, `VNL_MINIAPP_MENU` (see Mini App).
* **Networking**: generate a public domain (target port = the one the logs show, normally 8080).

Make the API token and the launcher's connection code on your PC once Railway shows the domain:

```powershell
python -I tools\PhoneInbox\vnl_inbox.py new-connect-code --url https://<your-service>.up.railway.app
```

It prints the `VNL_API_TOKEN=…` value for Railway and the matching `vnlinbox1:…` code for VN Library (both are secrets;
nothing is saved). Running it again makes a new pair; the old code stops working once the new token is live. Then check
`https://<your-service>.up.railway.app/healthz` answers `{"ok": true}`.

Cut-over from a local copy: only one poller may use a bot token at a time, so add the two Telegram variables only when
you stop the local bot. Let VN Library sync the local queue first (nothing waiting), then stop it, set the variables,
and paste the new code. The new queue starts numbering at #1001 so its items never meet the numbers VN Library
remembers from the local queue.

## Connect VN Library

```sh
python3 vnl_inbox.py connect-code --config config.json --url https://inbox.example.org
```

Copy the printed `vnlinbox1:…` code to the PC, then in TV Mode: **Settings › Add from phone › Paste connection code**
(or Type connection code). The code is stored encrypted for your Windows account in the profile (`phone-inbox.key`), never in
settings, backups or logs. From then on VN Library syncs at every start (and **Sync now** in the From phone sheet).

## Using it

* `/start` opens the menu: **Open VN Library** (the Mini App, when the service has an HTTPS address), **Search VNDB** and
  **Queue**. After that it's buttons and ordinary text.
* **Search VNDB**, then type a title (any text that isn't a link or a command also searches). Results show the official English
  title when VNDB has one, the year and developer, so originals, remakes and side stories are told apart ("Fata Morgana" →
  *The House in Fata Morgana (2012)* and *… A Requiem for Innocence (2015)* are separate choices).
* A result opens a card: cover, title, original titles, year, length, languages, a short spoiler-free description and the
  queue state. Buttons: **Add to Want to read**, **Open on VNDB**, **Back** (to the same results, even after a restart).
* **Add to Want to read** queues that exact VNDB id and says **Queued #N**; the card then shows "✓ Queued #N". When VN Library
  has synced, the bot says **Imported to Want to read** or **Already saved in Want to read**. Tapping again, or sending that
  work's link, never queues it twice.
* **Queue** (or `/queue`, `/status`): what is waiting, what needs attention in VN Library, and what was recently done.
* You can still send `https://vndb.org/v12402` or `https://store.steampowered.com/app/…` straight into the chat (several links
  in one message are fine). A repeated link is answered "Already waiting" or "Already added earlier"; a work reached through
  both its VNDB and its Steam link is saved once.
* A demo's Steam page saves the work it is a demo of (to read it); it never makes the full game count as owned.
* Old buttons (from a menu the service no longer knows) answer "That button is out of date" and show the menu. Covers VNDB
  rates as explicit are hidden unless `show_explicit_covers` is true. VNDB errors and empty results say so, with Try again.

## Mini App (v1.41)

The chat's menu button **Open VN Library** opens a touch app inside Telegram, served by the same service at `/app/`:

* **Search**: VNDB results with covers and years. A result opens its page: large cover, title, year, languages, estimated
  length, a short description, **Add to Want to read**, a **Screenshots** strip (thumbnails load when the section scrolls into
  view; tap for a full-screen viewer, swipe between them, ✕ / Back / swipe down to close) and facts. Back keeps the query and
  the scroll position.
* **Want to read**: the list VN Library last shared (including titles saved on the PC), with "Last synced". It stays
  browsable while the PC is off. Until a 1.41+ launcher has synced once it says so.
* **Queue**: Queued, Needs attention, Imported, Already saved (and Dismissed). Adding works while the PC is off.

Adding is the same queue as the chat: one item per VNDB work, whichever way it was sent. The button reads **Queued #N** when
the service has it and **Saved in Want to read** once VN Library confirmed it (or the shared list has it). Covers and
screenshots VNDB rates as explicit follow `VNL_SHOW_EXPLICIT_COVERS` (hidden by default; the page says how many).

Every API call carries Telegram's signed `initData`; the service checks the signature with the bot token, its age (24 h) and
the allowed user id. The bot token and the launcher token never reach the page. Only the allowed account's chat gets the menu
button (`setChatMenuButton` at start-up).

Settings: the address comes from `VNL_PUBLIC_URL` or, on Railway, from `RAILWAY_PUBLIC_DOMAIN` (set automatically when the
service has a public domain). `VNL_MINIAPP_MENU=false` turns the button off (the chat's menu button goes back to the command
list on the next start). Without an HTTPS address the bot works as before, without the Mini App button.

Local preview without Telegram: `_work/v1.41/dev.py` in the VN folder, not deployed (fake Telegram, real VNDB) prints a URL with test `initData` signed
with its fake bot token.

## Run it on this PC (local test)

```powershell
pwsh -File tools\PhoneInbox\run_local.ps1 -Setup    # once: bot token (hidden) + numeric user id
pwsh -File tools\PhoneInbox\run_local.ps1           # runs bot + API on http://127.0.0.1:8787 until Ctrl+C
```

Config, queue and log live in `%LOCALAPPDATA%\VNLibraryPhoneInbox` (outside the project folder). VN Library accepts plain
HTTP only for this PC's loopback address; any other address must be HTTPS. Only one copy of the bot may poll a token at a
time (Telegram rejects a second `getUpdates`), so stop the local one before you start a hosted one.

## Notes

* The queue is a SQLite file next to the config (`vnl-inbox.sqlite3`). Each Telegram update is stored exactly once (the
  update offset is saved in the same transaction), so restarts don't lose or repeat links.
* VN Library acknowledges an item only after it was saved locally or found already saved; a lost acknowledgement is repeated
  on the next start without saving twice.
* Search pages are kept in the same SQLite file (the newest 300), so Back and old cards work after restarts. Upgrading from
  v1.40 adds a `label` column in place; the launcher API is unchanged.
* `GET /healthz` answers `{"ok": true}` without a token and without any queue data (for the host's health check).
* v1.41 adds a `want_snapshot` table in place (nothing else changes; v1.40 launchers keep working and simply don't send a
  list). `PUT /v1/want` uses the launcher's token.
* Tests: `python3 -I test_vnl_inbox.py`. `fake_telegram.py` is a stand-in Telegram API (buttons, photos, edits) and VNDB search
  for local testing (`telegram_api_base` / `vndb_api_base` in the config).
