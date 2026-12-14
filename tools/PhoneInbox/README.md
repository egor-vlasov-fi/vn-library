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
  v1.47: `IGDB_CLIENT_ID`, `IGDB_CLIENT_SECRET` (see Game catalog: IGDB).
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

## Game catalog: IGDB (v1.47)

Game Shelf (on the phone and in VN Library on the PC) searches **IGDB** first: title, release year, platforms, description, cover,
screenshots and a link to the game's IGDB page. VN Library asks this service (`/v1/games/catalog/search`, `/v1/games/catalog/game`
with its own token), so the IGDB credentials exist only here.

Set two Railway variables, from a Twitch application (dev.twitch.tv › Console › Applications, Client Type *Confidential*):

- `IGDB_CLIENT_ID`: the application's Client ID
- `IGDB_CLIENT_SECRET`: its Client Secret

The secret is sent only to Twitch's token endpoint. The access token stays in the service's memory (reused until it expires) and is
never logged or sent to a phone or PC. Answers are cached in the SQLite file on the volume (search 12 h, Details 7 days), so reopening
Details doesn't ask IGDB again. `/v1/health` reports `catalog.igdb`: `ok`, `not_configured`, `invalid_credentials`, `unavailable`
or `no_match`.

Without the variables, or when IGDB is down or has no match, search uses the keyless sources (Steam, GOG, Wikidata), and the
phone says so. Saved games stay usable. English Wikipedia's own (non-free) pictures are no longer used: a missing picture stays empty.
A game the PC already has (matched by any of its ids, or by title and year) shows "In Game Shelf" and is never added twice.

## Connect VN Library

```sh
python3 vnl_inbox.py connect-code --config config.json --url https://inbox.example.org
```

Copy the printed `vnlinbox1:…` code to the PC, then in TV Mode: **Settings › Add from phone › Paste connection code**
(or Type connection code). The code is stored encrypted for your Windows account in the profile (`phone-inbox.key`), never in
settings, backups or logs. From then on VN Library syncs at every start (and **Sync now** in the From phone sheet).

## Using it

* `/start` answers with one button, **Open VN Library** (v1.42: Search, Want to read and Queue are all inside the Mini App).
  Typing a title answers with **Search in VN Library**, which opens the Mini App with that search. Without an HTTPS address
  (a local test) the chat menu below is used instead: **Search VNDB** and **Queue**.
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
  in one message are fine). A repeated link is answered "Already waiting" or "Already in Want to read" (v1.42: from the synced
  list, so a title removed since can be sent again); a work reached through both its VNDB and its Steam link is saved once.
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
* **Queue**: Needs attention, Waiting for PC (adds and removals, with Undo), Recently removed (with Restore) and History.
  Changes are accepted while the PC is off.

Adding is the same queue as the chat: one item per VNDB work, whichever way it was sent. The button reads **Queued #N** when
the service has it (v1.42: **Waiting for PC**) and **Saved in Want to read** once VN Library confirmed it (or the shared list has it).
Screenshots: VNDB's thumbnails are only 136 px wide, so on a sharp phone screen a strip cell loads the original when the
thumbnail would be stretched (only cells near the view; the thumbnail shows until it arrives), at the frame's own shape. The
viewer shows the original (the largest VNDB has), whole, never enlarged past its own size. Covers and
screenshots VNDB rates as explicit follow `VNL_SHOW_EXPLICIT_COVERS` (hidden by default; the page says how many).

Every API call carries Telegram's signed `initData`; the service checks the signature with the bot token, its age (24 h) and
the allowed user id. The bot token and the launcher token never reach the page. Only the allowed account's chat gets the menu
button (`setChatMenuButton` at start-up).

Settings: the address comes from `VNL_PUBLIC_URL` or, on Railway, from `RAILWAY_PUBLIC_DOMAIN` (set automatically when the
service has a public domain). `VNL_MINIAPP_MENU=false` turns the button off (the chat's menu button goes back to the command
list on the next start). Without an HTTPS address the bot works as before, without the Mini App button.

Local preview without Telegram: `_work/v1.41/dev.py` in the VN folder, not deployed (fake Telegram, real VNDB) prints a URL with test `initData` signed
with its fake bot token.

## Removing from the phone (v1.42)

A saved title's page has **Remove from Want to read** (membership only: play time, library entries and files on the PC are not
touched). The phone shows the result at once; VN Library applies it at its next sync and the service records the outcome.

* **Removals** are kept in their own table and listed at `GET /v1/changes`, never in `/v1/items`, so VN Library 1.41 and older
  keep importing adds and can never take a removal for an add (it simply waits for a 1.42+ launcher; the page says so).
* **Undo** (toast, details page, Queue) and **Restore** (Queue › Recently removed) are adds: before the PC took the removal it is
  cancelled; after, a normal add is queued and VN Library 1.42 puts back the entry it kept (cover, artwork, notes, links, date
  added) instead of a fresh copy. Kept entries expire after 30 days.
* **Membership** (what the phone shows as saved) = the last Want to read snapshot from the PC, overridden by any import or
  removal the PC confirmed after that snapshot arrived, then by the pending operation. Old Imported items are history only.
  Every recorded change takes the next number of one sequence, which orders results against snapshots and lets the open Mini
  App ask "anything new?" (`/app/api/pulse`) cheaply.
* **Retries**: every phone operation carries an `opId`; a repeated request gets the first answer back and is never applied
  again. Repeated taps are harmless (one pending operation per work at most).

How conflicts resolve:

| Situation | Result |
|---|---|
| Undo before the PC synced | the removal is cancelled; nothing happens on the PC |
| Undo reaches the service after the PC removed it, but before its acknowledgement (a race) | the acknowledgement is answered with a restore; VN Library imports it in the same sync from the kept entry |
| Remove on the phone while the add is still waiting | the add is cancelled. If VN Library had already taken it: a 1.42 launcher gets a removal queued (the phone's later intent wins); a 1.41 launcher's import stands (the PC is the truth) |
| Removed on the PC and on the phone | the phone's removal is acknowledged "absent"; nothing else happens |
| Saved again on the PC while a removal's acknowledgement was lost | the removal is only acknowledged again, never applied twice, so the PC's save stays |
| Phone removal vs. a PC edit of the same title before the next sync | the phone's operation is applied at that sync (it is the later intent); the snapshot that follows is the new truth |
| A snapshot generated before the stored one arrives late | ignored |

Launcher API additions (bearer token): `GET /v1/changes` → `{"changes": [{id, action: "remove", vnId, title, createdUtc}]}`;
`POST /v1/changes/<id>/ack {"result": "applied"|"absent"}` → `{"ok", "changed", "restoreQueued"}`; `/v1/health` adds
`"changes"`. VN Library 1.42 sends `X-VNL-Removals: 1`, checks `/v1/health` every 45 s while running and syncs when something
waits, and shares Want to read again a few seconds after it changes on the PC.

Mini App live updates: while the app is on screen and something waits for the PC it calls `/app/api/pulse` (every 4 s for three
minutes after a change, then every 12 s; never while hidden or when nothing waits). When the number moved, only the visible
parts are redrawn in place: the details action area, the Queue list and badge, the shelf. An open card or gallery is not
replaced and scroll positions stay. Returning to the app, switching tabs and every tap check at once.

## Friends: several libraries on one service (v1.57)

One deployment serves several people. Each has their own queue, Want to read / Want to play, library and collections; nobody sees or
changes anyone else's. Nothing to set per friend: no Railway variable changes, no Telegram ids to type.

**How it works.** The owner is the Telegram account in `TELEGRAM_ALLOWED_USER_ID` (unchanged). Each account has its own SQLite file:
the owner keeps the existing `/data/vnl-inbox.sqlite3`, friends get `/data/accounts/<n>.sqlite3`, and the registry is
`/data/accounts.sqlite3`. A request's account always comes from a verified credential: a launcher's token (the owner's
`VNL_API_TOKEN`, or a paired PC's own token, stored only as a SHA-256 hash) or Telegram's signed Mini App initData. Ids in a request
(item numbers, titles, op ids) are looked up inside that account's own file only.

**Invite a friend (owner).** Mini App › Account (person icon, top right) › **Create invitation** › Share in Telegram. The link
(`https://t.me/<bot>?start=inv_…`) works **once**, expires after **72 hours**, and can be cancelled in the same list until it is used.
The friend opens it, taps **Accept invitation**, and the Mini App creates their account (checked with Telegram's signature; a link
someone else already used, an expired or a cancelled one is refused). The owner can **Remove access** later (their data stays on the
volume; their PCs stop syncing). There is no open sign-up: without an invitation the bot ignores a stranger and the Mini App says it
is private.

**Pair a PC (anyone).** Mini App › Account › **Make a pairing code** shows an 8-character code (e.g. `K7QM-4TZP`), valid **once** for
**10 minutes**. On the PC: VN Library › TV Settings › Add from phone › **Pair with code**. If VN Library doesn't know the service
address it asks for it (type `https://<service> K7QM-4TZP`), or use **Copy full code for the PC** (`vnlpair1:…`) with Paste connection
code. Wrong codes are rate-limited (12 per address per 10 minutes). Paired PCs are listed under Account › Your PCs (Remove revokes one).

**Offline and retries.** Adds from the phone wait on the service until that account's PC syncs; they show as *Waiting for PC* and turn
*Saved* only after that PC acknowledged them. Retried requests (same opId) and repeated taps never queue twice; a lost acknowledgement
is repeated by the PC on its next sync without importing twice.

**Library page.** VN Library 1.57+ uploads, after each sync, the titles of both shelves (title, VNDB / store id, edition, status,
favourite, play time, last played, year), a public cover address (VNDB / Steam / IGDB only) and collection names with their members.
Executables, paths, saves, screenshots and your own artwork files never leave the PC.

### Deploying the multi-account version (Railway)

* **No new variables are required.** Optional: `VNL_PUBLIC_URL` (already used; with it, or `RAILWAY_PUBLIC_DOMAIN`, the Mini App also
  shows the full pairing code with the address). Existing variables keep their meaning.
* **Storage**: the same volume at `/data`. New files appear beside the queue: `accounts.sqlite3` (+ `-wal`/`-shm`) and `accounts/`.
* **Migration**: automatic and in place on the first start: the registry is created and the existing queue file is registered as the
  owner's account. Nothing is copied, renamed or rewritten; the owner's PC keeps working with its existing connection code.
  Before deploying, take a volume backup (Railway › service › Volume › Backups › Back up now).
* **Rollback**: redeploy the previous commit. The older version ignores `accounts.sqlite3` and `accounts/`, so the owner's queue
  works exactly as before; friends can't sign in until the new version is back (their data stays on the volume).
* **Bot**: the menu button for a friend's chat is set when they accept the invitation. One poller per bot token, as before.

## Sharing and friends (v1.59)

* **Share links** (`https://t.me/<bot>?start=sh_<code>`, also `?startapp=` and `<app url>?share=<code>`): a snapshot of public catalog
  fields made from explicit fields only (title, shelf, VNDB / game id, Steam app, year, public cover address). Created from the Mini
  App (Library title Details › Share, a collection chip › Share) or by a paired launcher (`POST /v1/shares`). Anyone signed in with
  Telegram can look (`GET /app/api/share/<code>`); saving a title or importing a collection needs an account. A link is never an
  invitation, a pairing code or a token. The owner turns links off (`POST /app/api/shares/<id>/revoke`); they then answer 410.
* **Imported collections** wait in the recipient's own queue file (`collection_imports`) until their PC (1.59+) makes the collection
  (`GET /v1/collections/imports`, `POST /v1/collections/imports/<id>/ack`); importing twice changes nothing.
* **Friends**: a single-use friend link (`fr_<code>`, 14 days) the other person accepts or declines; remove any time. A friend's
  profile shows a name and photo; statistics (VN Library and Game Shelf separately) only when that person turned them on
  (`POST /app/api/privacy`), current titles only with a second switch. Both are off by default.

### Deploying the sharing version (Railway)

* Additive only: new tables in `accounts.sqlite3` (`shares`, `share_imports`, `friend_links`, `friendships`, `privacy`), one new
  column `accounts.username` (`ALTER TABLE … ADD COLUMN`), and `collection_imports` in each account's queue file, created on first
  use. Existing queues, invitations, pairings and libraries are untouched. No new environment variables.
* The image must include `webapp/social.js` (listed in `.dockerignore`).
* Older launchers keep working (they never ask for the new endpoints); a 1.59 launcher against an older service says sharing isn't
  available there. Rollback = redeploy the previous image; the new tables are ignored by it.

## Live activity, usernames, collections on the phone (v1.60)

* **Live activity**: a 1.60 launcher reports the game it is actually running (a confirmed session, never a saved Reading / Playing
  status) with `PUT /v1/activity {"seq", "playing": {title, shelf, vnId | gameId, steamAppId, year, cover, libId, startedUtc} | null}`:
  one short-lived record per paired PC (`activity` in `accounts.sqlite3`; the main token is device 0). A lower `seq` than the stored one
  is ignored (an old request arriving late); a heartbeat every 60 s keeps it fresh and after 150 s without one it counts as stale.
  Revoking the PC deletes it; an older launcher never reports, so its PC shows nothing (unknown). `GET /app/api/me` adds per device
  `activity` (playing | idle | stale | unknown) and `playing` (title + poster) for the account owner. A friend's profile has `live`
  (title, poster, catalog ids) only when that person shares statistics **and** current titles; never a device, path, argument or process.
  Saved statuses are no longer reported as "now".
* **Usernames and requests**: `POST /app/api/handle {"handle"}` (3–20 of a–z 0–9 _, unique, case-insensitive; empty = none: nobody can
  find you by name). `GET /app/api/users/lookup?handle=` (exact match only, 30 per minute) shows the person before
  `POST /app/api/friends/request {"handle"}`; the recipient answers with `POST /app/api/friends/requests/<id>/accept|decline`, the
  sender can `…/cancel`. Asking someone who already asked you makes you friends; duplicates and requests to yourself are refused.
  Friend links keep working. `GET /app/api/friends/preview` is your profile built by the same code as the friend's view.
* **Launcher Friends panel**: `GET /v1/friends`, `GET /v1/friends/<id>/profile`, `GET /v1/users/lookup`, `POST /v1/friends/request`,
  `POST /v1/friends/requests/<id>/<action>`, `POST /v1/friends/link` with the PC's token: the same account and rules.
* **Collections made on the phone**: `POST /app/api/collections/ops {"opId", "colId", "kind": create|update|delete, "shelf", "name",
  "items", "baseRev"}`; the same `opId` twice is stored once, edits of a collection still waiting are folded into one. The PC applies
  them at its next sync (`GET /v1/collections/ops`, `POST /v1/collections/ops/<id>/ack {"result": applied|conflict|failed|gone}`) and
  answers `conflict` when its collection no longer has the revision the phone saw (`rev`, now passed through in the library snapshot);
  nothing is overwritten. `GET /app/api/collections/ops` lists the phone's edits and their results; `/v1/health` adds `colOps`.
* **Share selection**: `POST /app/api/shares {"kind": "selection", "items": [{libId} | {title, vnId | gameId, cover}], "days": 1|7|30}`:
  a one-off ordered snapshot (public catalog fields only) that can expire or be turned off on its own; imports and saves stay with the
  recipient.

### Deploying the v1.60 version (Railway)

* Additive only: in `accounts.sqlite3` the tables `activity` and `friend_requests`, the columns `accounts.handle` (unique index where
  set), `accounts.photo_url` and `shares.expires_utc` (`ALTER TABLE … ADD COLUMN`); `collection_ops` in each account's queue file, made
  on first use. Existing friendships, links, shares, queues and libraries are untouched. No new environment variables.
* The image must include `webapp/collections.js` (added to `.dockerignore`). The Mini App's CSP now allows `https://t.me` images
  (Telegram's own profile-photo address, used when the bot can't read a photo).
* Older launchers keep working (they never call the new endpoints). Rollback = redeploy the previous image; it ignores the new tables
  and columns.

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
