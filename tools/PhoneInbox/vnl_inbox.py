#!/usr/bin/env python3
"""
VN Library phone inbox: a private Telegram bot and a durable link queue that runs on an always-on host.

On your phone you search VNDB from the bot's button menu or its Mini App (or paste a VNDB / Steam link); the bot stores the
chosen work in a SQLite queue and replies "Queued #N". The next time VN Library starts online it fetches the open items, saves
each title to Want to read locally, and only then acknowledges the item here (the bot then says "Imported" or "Already saved").
From v1.41 the launcher also sends a read-only copy of Want to read (VNDB id, title, release date, VNDB cover address and its
content rating, date saved) after each sync, so the Mini App can show the list while the PC is off. Your library, play time,
saves, local files and settings never leave the PC.

Standard library only (Python 3.10+). One file. Telegram is read with long polling (outbound HTTPS only, no webhook or public
Telegram endpoint needed). The launcher talks to the small HTTP API below with a bearer token; put it behind HTTPS (Caddy,
nginx or a Cloudflare Tunnel) or use --tls-cert/--tls-key.

Commands
  python3 vnl_inbox.py init   --config CONFIG     create a config with a new random API token (edit the Telegram fields)
  python3 vnl_inbox.py setup  --config CONFIG     create/complete the config interactively (bot token is read hidden)
  python3 vnl_inbox.py run    --config CONFIG     run the bot and the API (until stopped)
  python3 vnl_inbox.py connect-code --config CONFIG --url https://inbox.example.org
                                                  print the connection code to paste into VN Library (contains the token)
  python3 vnl_inbox.py serve                      hosted mode (Railway, Docker): settings from environment variables
  python3 vnl_inbox.py new-connect-code --url https://<service>.up.railway.app
                                                  make a new API token for a hosted service: prints the value for its
                                                  VNL_API_TOKEN variable and the matching connection code

Hosted mode (serve) environment
  VNL_API_TOKEN             the launcher's bearer token (24+ characters; new-connect-code makes one)   required
  TELEGRAM_BOT_TOKEN        the bot token from @BotFather          (both unset: API only, no Telegram polling)
  TELEGRAM_ALLOWED_USER_ID  your numeric Telegram user id
  PORT                      HTTP port, bound on 0.0.0.0 (Railway sets it; default 8080)
  VNL_DATA_DIR              where the SQLite queue lives (default: RAILWAY_VOLUME_MOUNT_PATH, else /data). On Railway the
                            service refuses to start without a volume, so the queue never lands on throwaway storage.
  VNL_FIRST_ITEM_ID         the first item number of a new queue (default 1001, so a moved queue's numbers never meet
                            the ones VN Library remembers from an earlier queue)
  VNL_NOTIFY_ON_IMPORT, VNL_SHOW_EXPLICIT_COVERS   true/false;  TELEGRAM_API_BASE, VNDB_API_BASE   for tests
  VNL_PUBLIC_URL            the service's HTTPS address for the Mini App (default: https://$RAILWAY_PUBLIC_DOMAIN)
  VNL_MINIAPP_MENU          true (default): the chat's menu button and the /start menu open the Mini App; false: no
                            Mini App button (a menu button this service set earlier goes back to the command list)
  VNL_LISTEN_HOST (default 0.0.0.0), VNL_ALLOW_EPHEMERAL=1 (start on Railway without a volume)   for tests
  IGDB_CLIENT_ID            v1.47 a Twitch application's Client ID      (both unset: Game Shelf uses Steam / GOG / Wikidata only)
  IGDB_CLIENT_SECRET        v1.47 its Client Secret. Used only for Twitch's token request; never logged or sent to a client
  IGDB_TEST_API_BASE, IGDB_TEST_TOKEN_URL   tests only: a local fake (fake_igdb.py) on 127.0.0.1

Config (JSON, keep it private: chmod 600):
  telegram_token      the bot token from @BotFather
  allowed_user_id     your numeric Telegram user id (messages and button taps from anyone else are ignored without a reply)
  api_token           random secret the launcher sends as "Authorization: Bearer ..."
  db_path             SQLite file (default: next to the config)
  listen              "127.0.0.1:8787" (default)
  telegram_api_base   default "https://api.telegram.org" (tests point it at a fake)
  vndb_api_base       default "https://api.vndb.org/kana" (tests point it at a fake)
  notify_on_import    true: the bot tells you when VN Library imported (or could not resolve) an item
  show_explicit_covers false (default): covers VNDB rates as explicit are not shown on cards

API (all JSON; every call needs the bearer token)
  GET  /healthz                           {"ok": true}   (no token, no data: for the host's health check)
  GET  /v1/health                         {"ok": true, "version": 1, "open": N}
  GET  /v1/items                          {"items": [open items, oldest first]}
  POST /v1/items/<id>/ack   {"result": "imported"|"present"|"dismissed", "vnId"?, "title"?, "note"?}
  POST /v1/items/<id>/note  {"note": "..."}            (stays open; shown in Queue)
  PUT  /v1/want             {"generatedUtc", "items": [{vnId, title, released, imageUrl, imageSexual, imageViolence, addedUtc}]}
                            v1.41: the launcher's read-only copy of Want to read after each sync (other fields are dropped)
  GET  /v1/changes                        v1.42 {"changes": [pending removals from the phone, oldest first]}
  POST /v1/changes/<id>/ack {"result": "applied"|"absent"}   v1.42 -> {"ok", "changed", "restoreQueued"}

Mini App (v1.41; Telegram's signed initData of the allowed account in the X-Telegram-Init-Data header, checked here)
  GET  /app/                the page (index.html, app.js, app.css: public, no data)
  GET  /app/api/search?q=   VNDB search with each work's queue / saved state
  GET  /app/api/vn/<vid>    one work: cover, metadata, short description, screenshots (explicit ones left out by policy)
  POST /app/api/add         {"vnId", "opId"?}: queued once per work (the same queue and dedup as the chat); also Undo / Restore
  POST /app/api/remove      {"vnId", "opId"?}  v1.42: Remove from Want to read (a pending removal for the PC)
  GET  /app/api/pulse?ids=  v1.42: the change sequence, what waits, and the states of the given works
  GET  /app/api/queue       queued, needs attention, imported, already saved, dismissed
  GET  /app/api/want        the last Want to read snapshot and when it arrived

Game Shelf (v1.45; kept apart from the VN queue so launchers before 1.45 never see a game)
  GET  /v1/games/ops                      {"ops": [pending adds / removals for Want to play, oldest first]}
  POST /v1/games/ops/<id>/ack {"result": "applied"|"present"|"absent"|"failed", "note"?}
  PUT  /v1/games/want         {"generatedUtc", "items": [{gameId, title, year, coverUrl, note, installed, addedUtc}]}
  GET  /app/api/games/search?q=   game catalog search (v1.47: IGDB, else Steam, GOG, Wikidata / Wikipedia) with each game's state
  GET  /v1/games/catalog/search?q= | /v1/games/catalog/game?id=   v1.47 the same catalog for the launcher (bearer token)
  GET  /v1/games/catalog/series?id=igdb:<n>   v1.49 the game's series from IGDB's collections and its explicit remake / remaster /
                                  port / expanded-edition links (never guessed from titles); 404 on services before 1.49
  GET  /v1/games/catalog/resolve?id=steam:<appid>|gog:<id>   v1.50 the IGDB game a store id is, from IGDB's own external-game
                                  mapping only: {"status": "ok"|"none"|"ambiguous", "igdb": "igdb:<n>"|null, "candidates"}; 404 before 1.50
  GET  /app/api/games/game?id=    one game: cover, year, description, screenshots
  POST /app/api/games/add | /app/api/games/remove   {"gameId", "title"?, "opId"?}   (the opposite action undoes a waiting one)
  GET  /app/api/games/want | queue | pulse?ids=

Accounts (v1.57; one service, several people, each with their own SQLite file; see README "Friends")
  POST /v1/pair              {"code", "device"} (no other credential) -> {"token", "account"}: a one-time code from the Mini App
  PUT  /v1/library           {"generatedUtc", "items": [...], "collections": [...]}: titles, ids, status, play time, public cover URLs
  GET  /app/api/me | library                       the signed-in account, its PCs; its synced library and collections
  GET  /app/api/libitem/<id>                        v1.58.1 more about one synced title: VNDB's page, else the Steam store's (a demo: its full game's)
  GET  /app/api/avatar                             v1.58.1 the signed-in user's profile photo, read by the bot -> /app/avatar/<hash>.jpg
  POST /app/api/pairing                            a pairing code for this account (10 minutes, single use)
  POST /app/api/devices/<id>/revoke                remove a paired PC
  POST /app/api/invites  |  GET /app/api/invites   owner: create an invitation (72 h, single use) | list invitations and people
  POST /app/api/invites/<id>/revoke | /app/api/members/<id>/disable   owner
  POST /app/api/invite/redeem {"code"}             a Telegram user (initData) accepts an invitation

v1.60 (see README "Live activity, usernames, collections on the phone")
  PUT  /v1/activity {"seq", "playing"}               the game this PC's launcher tracks as running (or null); stale after 150 s
  GET  /v1/friends | /v1/friends/<id>/profile | /v1/users/lookup?handle=     the launcher's Friends panel (same rules as the app)
  POST /v1/friends/request | /v1/friends/requests/<id>/<accept|decline|cancel> | /v1/friends/link
  GET  /v1/collections/ops  ·  POST /v1/collections/ops/<id>/ack {"result"}   collection edits made on the phone
  POST /app/api/handle | /app/api/friends/request | /app/api/friends/requests/<id>/<action> | /app/api/collections/ops
  GET  /app/api/users/lookup?handle= | /app/api/friends/preview | /app/api/collections/ops
"""
from __future__ import annotations

import argparse
import base64
import binascii
import getpass
import hashlib
import hmac
import html
import json
import logging
import os
import re
import secrets
import signal
import sqlite3
import ssl
import sys
import threading
import time
import urllib.error
import urllib.parse
import urllib.request
from dataclasses import dataclass, field
from datetime import datetime, timezone
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

VERSION = 1
USER_AGENT = "vnl-inbox/1"
log = logging.getLogger("vnl-inbox")

# ---------------------------------------------------------------- links

_VNDB = re.compile(r"(?:https?://)?(?:www\.)?vndb\.org/(v\d+)\b", re.I)
_STEAM = re.compile(r"(?:https?://)?(?:store\.steampowered\.com|steamcommunity\.com)/app/(\d+)\b|(?:https?://)?s\.team/a/(\d+)\b", re.I)
_VID = re.compile(r"v[1-9]\d{0,7}")


def parse_links(text: str) -> list[tuple[str, str, str]]:
    """(kind, key, url) for every VNDB work or Steam app link in a message, in order, without repeats."""
    found: list[tuple[int, str, str, str]] = []
    for m in _VNDB.finditer(text or ""):
        vid = m.group(1).lower()
        found.append((m.start(), "vndb", f"vndb:{vid}", f"https://vndb.org/{vid}"))
    for m in _STEAM.finditer(text or ""):
        app = m.group(1) or m.group(2)
        if app and int(app) > 0:
            found.append((m.start(), "steam", f"steam:{int(app)}", f"https://store.steampowered.com/app/{int(app)}/"))
    out, seen = [], set()
    for _, kind, key, url in sorted(found):
        if key not in seen:
            seen.add(key)
            out.append((kind, key, url))
    return out


def now_utc() -> str:
    return datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")


def _utc_days_ago(days: float) -> str:
    return datetime.fromtimestamp(time.time() - days * 86400, timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")

# ---------------------------------------------------------------- store


class Store:
    """The durable queue (and the bot's search pages). One SQLite file, WAL; every change is one transaction."""

    KEEP_SEARCHES = 300

    def __init__(self, path: str, first_item_id: int = 1):
        self.path = path
        self._lock = threading.RLock()
        self.db = sqlite3.connect(path, check_same_thread=False, isolation_level=None)
        self.db.execute("PRAGMA journal_mode=WAL")
        self.db.execute("PRAGMA synchronous=FULL")
        self.db.executescript("""
            CREATE TABLE IF NOT EXISTS meta (k TEXT PRIMARY KEY, v TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS items (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                kind TEXT NOT NULL, key TEXT NOT NULL, url TEXT NOT NULL,
                received_utc TEXT NOT NULL, update_id INTEGER, chat_id INTEGER,
                state TEXT NOT NULL DEFAULT 'open',          -- open | imported | present | dismissed
                note TEXT, vn_id TEXT, title TEXT, done_utc TEXT, attempts INTEGER NOT NULL DEFAULT 0);
            CREATE INDEX IF NOT EXISTS items_key ON items(key);
            CREATE INDEX IF NOT EXISTS items_state ON items(state);
            CREATE TABLE IF NOT EXISTS searches (
                id INTEGER PRIMARY KEY AUTOINCREMENT, chat_id INTEGER, query TEXT NOT NULL,
                results TEXT, more INTEGER NOT NULL DEFAULT 0, error TEXT, created_utc TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS want_snapshot (
                id INTEGER PRIMARY KEY CHECK (id = 1), items TEXT NOT NULL, count INTEGER NOT NULL,
                generated_utc TEXT, received_utc TEXT NOT NULL);
        """)
        # v1.41 bot menu: the title known when an item was queued from a search card (v1.40 databases are upgraded in place)
        cols = {r[1] for r in self.db.execute("PRAGMA table_info(items)")}
        if "label" not in cols:
            self.db.execute("ALTER TABLE items ADD COLUMN label TEXT")
        # v1.42: when an item was finished (on the change sequence, see _bump), where it came from, and what the phone showed of it
        for col in ("done_seq INTEGER", "origin TEXT", "info TEXT"):
            if col.split()[0] not in cols:
                self.db.execute(f"ALTER TABLE items ADD COLUMN {col}")
        if "seq" not in {r[1] for r in self.db.execute("PRAGMA table_info(want_snapshot)")}:
            self.db.execute("ALTER TABLE want_snapshot ADD COLUMN seq INTEGER")
        # v1.42 removals from the phone. Kept apart from items: VN Library 1.41 and older read /v1/items only, so they can never
        # take a removal for an add. state: pending | cancelled (undone before the PC took it) | applied | absent (not on the PC)
        self.db.executescript("""
            CREATE TABLE IF NOT EXISTS changes (
                id INTEGER PRIMARY KEY AUTOINCREMENT, action TEXT NOT NULL, vn_id TEXT NOT NULL, title TEXT, info TEXT,
                state TEXT NOT NULL DEFAULT 'pending', note TEXT, created_utc TEXT NOT NULL, done_utc TEXT, done_seq INTEGER,
                restore_item INTEGER);
            CREATE INDEX IF NOT EXISTS changes_vn ON changes(vn_id);
            CREATE INDEX IF NOT EXISTS changes_state ON changes(state);
            CREATE TABLE IF NOT EXISTS requests (op_id TEXT PRIMARY KEY, response TEXT NOT NULL, created_utc TEXT NOT NULL);
        """)
        # a new queue may start numbering above 1 (a moved queue: VN Library keys what it remembers by item number)
        if first_item_id > 1 and not self.db.execute("SELECT 1 FROM sqlite_sequence WHERE name='items'").fetchone()                 and not self.db.execute("SELECT 1 FROM items LIMIT 1").fetchone():
            self.db.execute("INSERT INTO sqlite_sequence(name, seq) VALUES('items', ?)", (first_item_id - 1,))

    def meta(self, k: str, default: str | None = None) -> str | None:
        r = self.db.execute("SELECT v FROM meta WHERE k=?", (k,)).fetchone()
        return r[0] if r else default

    # v1.58 the phone's Queue: "Clear Recently removed" / "Clear History" hide finished entries up to now. Nothing is deleted:
    # imports, removals and memberships stay exactly as they were (sync and Want to read depend on them); pending entries and
    # entries finished later always show.
    QUEUE_CLEAR_KEYS = {("vn", "removed"): "queue_cleared_removed_utc", ("vn", "history"): "queue_cleared_history_utc",
                        ("games", "history"): "games_cleared_history_utc"}

    def clear_queue_view(self, shelf: str, scope: str) -> str:
        k = self.QUEUE_CLEAR_KEYS[(shelf, scope)]
        t = now_utc()
        with self._lock:
            self.db.execute("INSERT OR REPLACE INTO meta(k,v) VALUES(?,?)", (k, t))
        return t

    def cleared(self, shelf: str, scope: str) -> str:
        return self.meta(self.QUEUE_CLEAR_KEYS[(shelf, scope)]) or ""

    def receive(self, update_id: int, chat_id: int, links: list[tuple[str, str, str]], labels: dict | None = None) -> list[dict]:
        """Store the links of one Telegram update and advance the update offset in the same transaction (exactly once)."""
        results = []
        with self._lock:
            self.db.execute("BEGIN IMMEDIATE")
            try:
                last = int(self.meta("last_update_id", "0") or 0)
                if update_id <= last:
                    self.db.execute("ROLLBACK")
                    return []
                for kind, key, url in links:
                    label = (labels or {}).get(key)
                    if kind == "vndb":
                        r = self._add_intent(key[5:], label, None, chat_id, update_id, url)
                        results.append({"id": r["id"], "url": url, "dup": r["result"] != "queued", "state": r["itemState"], "title": r["title"] or label,
                                        "result": r["result"]})
                        continue
                    # a Steam link: one open item per link; an earlier import of it counts only while its work is still saved
                    prev = self.db.execute("SELECT id, title, label FROM items WHERE key=? AND state='open' ORDER BY id DESC LIMIT 1", (key,)).fetchone()
                    if prev:
                        results.append({"id": prev[0], "url": url, "dup": True, "state": "open", "title": prev[2] or prev[1], "result": "waiting"})
                        continue
                    done = self.db.execute("SELECT id, vn_id, title, label FROM items WHERE key=? AND state IN ('imported','present') AND vn_id IS NOT NULL "
                                           "ORDER BY id DESC LIMIT 1", (key,)).fetchone()
                    if done and self._membership(done[1])["status"] == "saved":
                        results.append({"id": done[0], "url": url, "dup": True, "state": "present", "title": done[3] or done[2], "result": "saved"})
                        continue
                    cur = self.db.execute("INSERT INTO items(kind,key,url,received_utc,update_id,chat_id,label,origin) VALUES(?,?,?,?,?,?,?,'chat')",
                                          (kind, key, url, now_utc(), update_id, chat_id, label))
                    self._bump()
                    results.append({"id": cur.lastrowid, "url": url, "dup": False, "state": "open", "title": label, "result": "queued"})
                self.db.execute("INSERT OR REPLACE INTO meta(k,v) VALUES('last_update_id',?)", (str(update_id),))
                self.db.execute("COMMIT")
            except Exception:
                self.db.execute("ROLLBACK")
                raise
        return results

    def skip_update(self, update_id: int) -> None:
        with self._lock:
            self.db.execute("INSERT OR REPLACE INTO meta(k,v) VALUES('last_update_id',?)", (str(max(update_id, int(self.meta("last_update_id", "0") or 0))),))

    def open_items(self) -> list[dict]:
        rows = self.db.execute("SELECT id,kind,key,url,received_utc,note,attempts FROM items WHERE state='open' ORDER BY id").fetchall()
        return [{"id": r[0], "kind": r[1], "key": r[2], "url": r[3], "receivedUtc": r[4], "note": r[5], "attempts": r[6]} for r in rows]

    def get(self, item_id: int) -> dict | None:
        r = self.db.execute("SELECT id,kind,key,url,state,note,vn_id,title,chat_id,label,origin FROM items WHERE id=?", (item_id,)).fetchone()
        return None if not r else dict(zip(["id", "kind", "key", "url", "state", "note", "vnId", "title", "chatId", "label", "origin"], r))

    def find_key(self, key: str) -> dict | None:
        """What the chat's cards show for a link key: its open item ("open"), or "present" while its work is saved, else None.
        v1.42: an old Imported item no longer counts once the title was removed (membership comes from the synced list)."""
        with self._lock:
            if key.startswith("vndb:"):
                m = self._membership(key[5:])
                if m["status"] in ("adding", "attention"):
                    return {"id": m["item"]["id"], "state": "open", "title": m["item"]["title"]}
                if m["status"] == "saved":
                    it = m["item"] or {}
                    return {"id": it.get("id"), "state": it.get("state") if it.get("state") in ("imported", "present") else "present", "title": it.get("title")}
                return None
            r = self.db.execute("SELECT id,title,label FROM items WHERE key=? AND state='open' ORDER BY id DESC LIMIT 1", (key,)).fetchone()
            return None if not r else {"id": r[0], "state": "open", "title": r[2] or r[1]}

    def ack(self, item_id: int, result: str, vn_id: str | None, title: str | None, note: str | None,
            removals_supported: bool = False) -> tuple[bool, bool]:
        """(found, changed). Acknowledging again is harmless (idempotent).
        v1.42: an item the phone cancelled while VN Library was already importing it is recorded as the PC reports it (the PC is
        the truth). When that launcher can apply removals, the phone's later intent wins: a removal is queued for it."""
        with self._lock:
            self.db.execute("BEGIN IMMEDIATE")
            try:
                r = self.db.execute("SELECT state, key FROM items WHERE id=?", (item_id,)).fetchone()
                if not r:
                    self.db.execute("ROLLBACK")
                    return False, False
                if r[0] == "open":
                    self.db.execute("UPDATE items SET state=?, vn_id=?, title=?, note=COALESCE(?, note), done_utc=?, done_seq=? WHERE id=?",
                                    (result, vn_id, title, note, now_utc(), self._bump(), item_id))
                    self.db.execute("COMMIT")
                    return True, True
                if r[0] == "cancelled" and result in ("imported", "present"):
                    self.db.execute("UPDATE items SET state=?, vn_id=?, title=COALESCE(?, title), note=?, done_utc=?, done_seq=? WHERE id=?",
                                    (result, vn_id, title, "Saved on the PC before the cancel arrived", now_utc(), self._bump(), item_id))
                    vid = (vn_id or (r[1][5:] if r[1].startswith("vndb:") else "")).lower()
                    if result == "imported" and removals_supported and _VID.fullmatch(vid) and not self._pending_change(vid):
                        self._insert_change(vid, title, None, "Cancelled on the phone while the PC was importing it")
                    self.db.execute("COMMIT")
                    return True, False
                self.db.execute("ROLLBACK")
                return True, False
            except Exception:
                self.db.execute("ROLLBACK")
                raise

    def note(self, item_id: int, note: str) -> tuple[bool, bool]:
        with self._lock:
            r = self.db.execute("SELECT state, note FROM items WHERE id=?", (item_id,)).fetchone()
            if not r:
                return False, False
            changed = r[0] == "open" and r[1] != note
            self.db.execute("UPDATE items SET note=?, attempts=attempts+1 WHERE id=? AND state='open'", (note, item_id))
            if changed:
                self._bump()
            return True, changed

    # -- v1.42 change sequence, membership and phone operations

    def _bump(self) -> int:
        """The change sequence: every state change the phone can see takes the next number, so the Mini App can ask "anything
        new?" cheaply, and a queue result can be ordered against the Want to read snapshot it came before or after."""
        n = int(self.meta("seq", "0") or 0) + 1
        self.db.execute("INSERT OR REPLACE INTO meta(k,v) VALUES('seq',?)", (str(n),))
        return n

    def seq(self) -> int:
        return int(self.meta("seq", "0") or 0)

    def _snapshot(self) -> tuple[int, dict[str, dict]]:
        r = self.db.execute("SELECT items, COALESCE(seq, 0) FROM want_snapshot WHERE id=1").fetchone()
        if not r:
            return -1, {}
        return r[1], {i["vnId"]: i for i in json.loads(r[0])}

    def _pending_change(self, vid: str):
        return self.db.execute("SELECT id, title, created_utc, info FROM changes WHERE vn_id=? AND state='pending' ORDER BY id DESC LIMIT 1", (vid,)).fetchone()

    def _insert_change(self, vid: str, title: str | None, info: dict | None, note: str | None = None) -> int:
        cur = self.db.execute("INSERT INTO changes(action,vn_id,title,info,state,note,created_utc) VALUES('remove',?,?,?,'pending',?,?)",
                              (vid, title, json.dumps(info, ensure_ascii=False) if info else None, note, now_utc()))
        self._bump()
        return cur.lastrowid

    def memberships(self, only: set[str] | None = None) -> dict[str, dict]:
        """VNDB id → where the work stands, for every work the phone knows about (or just `only`).

        Membership = the last Want to read snapshot, overridden by any queue result the service recorded after that snapshot
        arrived (an import or a removal the PC confirmed), then by the pending operation (at most one per work).
        status: saved | adding (queued, waiting for the PC) | attention | removing (removal waiting for the PC) | none."""
        with self._lock:
            snap_seq, snap = self._snapshot()
            vids = set(snap) if only is None else set(only)
            if only is None:
                vids |= {r[0] for r in self.db.execute("SELECT DISTINCT vn_id FROM changes")}
                vids |= {r[0][5:] for r in self.db.execute("SELECT DISTINCT key FROM items WHERE key LIKE 'vndb:%'")}
            return {v: self._membership(v, snap_seq, snap) for v in vids if v}

    def _membership(self, vid: str, snap_seq: int | None = None, snap: dict | None = None) -> dict:
        if snap is None:
            snap_seq, snap = self._snapshot()
        key = "vndb:" + vid
        saved = vid in snap
        last_item = self.db.execute("SELECT id, state, COALESCE(label,title), done_seq FROM items WHERE key=? AND state IN ('imported','present') "
                                    "ORDER BY COALESCE(done_seq,0) DESC, id DESC LIMIT 1", (key,)).fetchone()
        last_change = self.db.execute("SELECT id, done_seq FROM changes WHERE vn_id=? AND state IN ('applied','absent') ORDER BY COALESCE(done_seq,0) DESC LIMIT 1",
                                      (vid,)).fetchone()
        newest = max([(last_item[3] or 0, True) if last_item else (-1, saved), (last_change[1] or 0, False) if last_change else (-1, saved)])
        if newest[0] > snap_seq:
            saved = newest[1]
        open_ = self.db.execute("SELECT id, note, COALESCE(label,title), received_utc FROM items WHERE key=? AND state='open' ORDER BY id DESC LIMIT 1", (key,)).fetchone()
        pend = self._pending_change(vid)
        item = ({"id": open_[0], "state": "open", "note": open_[1], "title": open_[2], "receivedUtc": open_[3]} if open_ else
                {"id": last_item[0], "state": last_item[1], "note": None, "title": last_item[2]} if last_item else None)
        change = {"id": pend[0], "state": "pending", "createdUtc": pend[2]} if pend else None
        if pend:
            status = "removing"
        elif open_ and not saved:
            status = "attention" if open_[1] else "adding"
        else:
            status = "saved" if saved else "none"
        return {"status": status, "item": item, "change": change, "inSnapshot": vid in snap}

    def _add_intent(self, vid: str, title: str | None, info: dict | None, chat_id: int | None, update_id: int | None, url: str | None = None,
                    origin: str = "phone") -> dict:
        """Inside a transaction: the user wants `vid` in Want to read. A pending removal is cancelled (Undo); a saved or already
        queued work is left as it is; otherwise one item is queued (a restore when the work was removed before)."""
        m = self._membership(vid)
        if m["change"]:
            self.db.execute("UPDATE changes SET state='cancelled', done_utc=?, done_seq=? WHERE id=? AND state='pending'",
                            (now_utc(), self._bump(), m["change"]["id"]))
            m = self._membership(vid)
            if m["status"] == "saved":
                return {"result": "undone", "id": (m["item"] or {}).get("id"), "itemState": "present", "title": title or (m["item"] or {}).get("title")}
        if m["status"] in ("adding", "attention"):
            return {"result": "waiting", "id": m["item"]["id"], "itemState": "open", "title": m["item"]["title"]}
        if m["status"] == "saved":
            it = m["item"] or {}
            return {"result": "saved", "id": it.get("id"), "itemState": it.get("state") if it.get("state") in ("imported", "present") else "present",
                    "title": it.get("title") or title}
        removed_before = self.db.execute("SELECT 1 FROM changes WHERE vn_id=? AND state IN ('applied','absent') LIMIT 1", (vid,)).fetchone()
        cur = self.db.execute("INSERT INTO items(kind,key,url,received_utc,update_id,chat_id,label,origin,info) VALUES('vndb',?,?,?,?,?,?,?,?)",
                              ("vndb:" + vid, url or f"https://vndb.org/{vid}", now_utc(), update_id, chat_id, title,
                               "restore" if removed_before else origin, json.dumps(info, ensure_ascii=False) if info else None))
        self._bump()
        return {"result": "queued", "id": cur.lastrowid, "itemState": "open", "title": title}

    def _remove_intent(self, vid: str, title: str | None, info: dict | None) -> dict:
        """Inside a transaction: the user wants `vid` out of Want to read. A queued add that the PC hasn't taken yet is cancelled;
        a saved work gets one pending removal for the next sync."""
        m = self._membership(vid)
        if m["change"]:
            return {"result": "removing", "changeId": m["change"]["id"]}
        out = {"result": "none"}
        if m["item"] and m["item"]["state"] == "open":
            self.db.execute("UPDATE items SET state='cancelled', note='Cancelled on the phone', done_utc=?, done_seq=? WHERE id=? AND state='open'",
                            (now_utc(), self._bump(), m["item"]["id"]))
            out = {"result": "cancelled", "itemId": m["item"]["id"]}
        if m["status"] == "saved":
            _, snap = self._snapshot()
            s = snap.get(vid) or {}
            keep = {k: s.get(k) for k in ("released", "imageUrl", "imageSexual", "imageViolence", "addedUtc") if s.get(k) is not None}
            cid = self._insert_change(vid, s.get("title") or title, {**(info or {}), **keep} or None)
            out = {"result": "removing", "changeId": cid}
        return out

    def want_op(self, op: str, vid: str, title: str | None, info: dict | None, chat_id: int | None, op_id: str | None) -> dict:
        """The phone's add / remove (Undo and Restore are adds). One transaction; a repeated opId gets the first answer back, so
        retries and double taps never apply an older intent twice."""
        with self._lock:
            self.db.execute("BEGIN IMMEDIATE")
            try:
                if op_id:
                    r = self.db.execute("SELECT response FROM requests WHERE op_id=?", (op_id,)).fetchone()
                    if r:
                        self.db.execute("ROLLBACK")
                        return {**json.loads(r[0]), "repeat": True}
                out = self._add_intent(vid, title, info, chat_id, None) if op == "add" else self._remove_intent(vid, title, info)
                out = {k: v for k, v in out.items() if k != "itemState"}
                if op_id:
                    self.db.execute("INSERT INTO requests(op_id,response,created_utc) VALUES(?,?,?)", (op_id, json.dumps(out), now_utc()))
                    self.db.execute("DELETE FROM requests WHERE created_utc < ?", (_utc_days_ago(14),))
                self.db.execute("COMMIT")
                return out
            except Exception:
                self.db.execute("ROLLBACK")
                raise

    def pending_changes(self) -> list[dict]:
        rows = self.db.execute("SELECT id, action, vn_id, title, created_utc FROM changes WHERE state='pending' ORDER BY id").fetchall()
        return [{"id": r[0], "action": r[1], "vnId": r[2], "title": r[3], "createdUtc": r[4]} for r in rows]

    def ack_change(self, change_id: int, result: str) -> tuple[bool, bool, bool]:
        """(found, changed, restore queued). VN Library applied a removal ("applied") or the work wasn't in its list ("absent").
        Idempotent. When Undo reached the service first but the PC had already removed the work, an add is queued so the next
        sync puts it back (from VN Library's own copy of the entry)."""
        with self._lock:
            self.db.execute("BEGIN IMMEDIATE")
            try:
                r = self.db.execute("SELECT state, vn_id, title FROM changes WHERE id=?", (change_id,)).fetchone()
                if not r:
                    self.db.execute("ROLLBACK")
                    return False, False, False
                state, vid, title = r
                restore = False
                if state == "pending":
                    self.db.execute("UPDATE changes SET state=?, done_utc=?, done_seq=? WHERE id=?", (result, now_utc(), self._bump(), change_id))
                    changed = True
                elif state == "cancelled":
                    note = "Removed on the PC before Undo arrived; restoring it" if result == "applied" else "Not in Want to read on the PC"
                    self.db.execute("UPDATE changes SET state=?, note=?, done_utc=?, done_seq=? WHERE id=?", (result, note, now_utc(), self._bump(), change_id))
                    if result == "applied":
                        a = self._add_intent(vid, title, None, None, None, origin="restore")
                        restore = a["result"] == "queued"
                        if restore:
                            self.db.execute("UPDATE changes SET restore_item=? WHERE id=?", (a["id"], change_id))
                    changed = True
                else:
                    changed = False
                self.db.execute("COMMIT")
                return True, changed, restore
            except Exception:
                self.db.execute("ROLLBACK")
                raise

    def history(self, days: int = 45, limit: int = 60) -> list[dict]:
        """Pending removals and the recently finished ones (newest first) for the phone's Queue: waiting, Recently removed, history."""
        rows = self.db.execute("SELECT id, vn_id, title, info, state, note, created_utc, done_utc FROM changes WHERE state='pending' OR created_utc >= ? "
                               "ORDER BY COALESCE(done_utc, created_utc) DESC, id DESC LIMIT ?", (_utc_days_ago(days), limit)).fetchall()
        return [{"id": r[0], "vnId": r[1], "title": r[2], "info": json.loads(r[3]) if r[3] else {}, "state": r[4], "note": r[5],
                 "createdUtc": r[6], "doneUtc": r[7]} for r in rows]

    def pending_counts(self) -> dict:
        with self._lock:
            o = self.db.execute("SELECT COUNT(*), SUM(CASE WHEN note IS NOT NULL AND note!='' THEN 1 ELSE 0 END) FROM items WHERE state='open'").fetchone()
            c = self.db.execute("SELECT COUNT(*) FROM changes WHERE state='pending'").fetchone()[0]
        return {"open": o[0] or 0, "attention": o[1] or 0, "removals": c or 0}

    def counts(self) -> dict:
        return {s: n for s, n in self.db.execute("SELECT state, COUNT(*) FROM items GROUP BY state")}

    def recent(self, n: int = 8) -> list[tuple]:
        return self.db.execute("SELECT id,state,url,COALESCE(label,title),note FROM items ORDER BY id DESC LIMIT ?", (n,)).fetchall()

    def queue(self, done: int = 8) -> tuple[list[dict], list[dict]]:
        """(open items oldest first, the most recent finished ones) for the Queue screen."""
        cols = ["id", "state", "url", "title", "note", "done_utc"]
        sql = "SELECT id,state,url,COALESCE(label,title),note,done_utc FROM items "  # the title picked on the card first
        o = [dict(zip(cols, r)) for r in self.db.execute(sql + "WHERE state='open' ORDER BY id")]
        d = [dict(zip(cols, r)) for r in self.db.execute(sql + "WHERE state!='open' ORDER BY COALESCE(done_utc,'') DESC, id DESC LIMIT ?", (done,))]
        return o, d

    def save_search(self, chat_id: int, query: str, results: list[dict] | None, more: bool, error: str | None) -> int:
        with self._lock:
            cur = self.db.execute("INSERT INTO searches(chat_id,query,results,more,error,created_utc) VALUES(?,?,?,?,?,?)",
                                  (chat_id, query, None if results is None else json.dumps(results, ensure_ascii=False), int(more), error, now_utc()))
            sid = cur.lastrowid
            self.db.execute("DELETE FROM searches WHERE id <= ?", (sid - self.KEEP_SEARCHES,))
            return sid

    def get_search(self, sid: int) -> dict | None:
        r = self.db.execute("SELECT id,chat_id,query,results,more,error FROM searches WHERE id=?", (sid,)).fetchone()
        if not r:
            return None
        return {"id": r[0], "chatId": r[1], "query": r[2], "results": None if r[3] is None else json.loads(r[3]), "more": bool(r[4]), "error": r[5]}

    # -- v1.41 Mini App

    def all_items(self, done: int = 60) -> list[dict]:
        """Open items (oldest first) and the most recent finished ones, with what the Mini App shows of each."""
        cols = ["id", "state", "key", "url", "title", "note", "receivedUtc", "doneUtc", "origin", "info"]
        sql = "SELECT id,state,key,url,COALESCE(label,title),note,received_utc,done_utc,origin,info FROM items "
        with self._lock:
            o = [dict(zip(cols, r)) for r in self.db.execute(sql + "WHERE state='open' ORDER BY id")]
            d = [dict(zip(cols, r)) for r in self.db.execute(sql + "WHERE state!='open' ORDER BY COALESCE(done_utc,'') DESC, id DESC LIMIT ?", (done,))]
        for i in o + d:
            i["info"] = json.loads(i["info"]) if i["info"] else {}
        return o + d

    def put_want(self, items: list[dict], generated_utc: str | None) -> bool:
        """The launcher's read-only copy of Want to read (replaces the previous one). v1.42: it takes the next change-sequence
        number, so queue results recorded before it give way to it and later ones override it. A snapshot generated before the
        one already stored (a slow, out-of-order upload) is ignored: False."""
        with self._lock:
            self.db.execute("BEGIN IMMEDIATE")
            try:
                cur = self.db.execute("SELECT generated_utc FROM want_snapshot WHERE id=1").fetchone()
                if cur and cur[0] and generated_utc and generated_utc < cur[0]:
                    self.db.execute("ROLLBACK")
                    return False
                self.db.execute("INSERT OR REPLACE INTO want_snapshot(id,items,count,generated_utc,received_utc,seq) VALUES(1,?,?,?,?,?)",
                                (json.dumps(items, ensure_ascii=False), len(items), generated_utc, now_utc(), self._bump()))
                self.db.execute("COMMIT")
                return True
            except Exception:
                self.db.execute("ROLLBACK")
                raise

    def get_want(self) -> dict | None:
        with self._lock:
            r = self.db.execute("SELECT items,generated_utc,received_utc FROM want_snapshot WHERE id=1").fetchone()
        return None if not r else {"items": json.loads(r[0]), "generatedUtc": r[1], "receivedUtc": r[2]}

# ---------------------------------------------------------------- VNDB

VNDB_FIELDS = ("title,alttitle,titles.title,titles.lang,titles.official,olang,released,description,languages,length,"
               "length_minutes,length_votes,image.url,image.thumbnail,image.sexual,image.violence,developers.name,rating,votecount")
# v1.41 Mini App details: the work's screenshots (each with its own content rating)
VNDB_DETAIL_FIELDS = VNDB_FIELDS + ",screenshots.url,screenshots.thumbnail,screenshots.dims,screenshots.thumbnail_dims,screenshots.sexual,screenshots.violence"

LANGS = {"en": "English", "ja": "Japanese", "zh-Hans": "Chinese (Simplified)", "zh-Hant": "Chinese (Traditional)", "zh": "Chinese",
         "ko": "Korean", "es": "Spanish", "fr": "French", "de": "German", "it": "Italian", "ru": "Russian", "pt-br": "Portuguese (Brazil)",
         "pt-pt": "Portuguese", "pl": "Polish", "uk": "Ukrainian", "vi": "Vietnamese", "id": "Indonesian", "th": "Thai", "tr": "Turkish",
         "ar": "Arabic", "cs": "Czech", "hu": "Hungarian", "nl": "Dutch", "sv": "Swedish", "fi": "Finnish", "da": "Danish", "no": "Norwegian",
         "ro": "Romanian", "el": "Greek", "he": "Hebrew", "ca": "Catalan", "bg": "Bulgarian", "ms": "Malay", "fa": "Persian", "tl": "Tagalog"}
LENGTHS = {1: "Very short (under 2 h)", 2: "Short (2–10 h)", 3: "Medium (10–30 h)", 4: "Long (30–50 h)", 5: "Very long (over 50 h)"}


class VndbError(Exception):
    pass


def clean_description(s: str | None, limit: int = 450) -> str:
    """VNDB's description without markup, spoilers or the source line, cut at a word boundary."""
    s = s or ""
    s = re.sub(r"\[spoiler\].*?\[/spoiler\]", "", s, flags=re.S | re.I)
    s = re.sub(r"\[url=[^\]]*\](.*?)\[/url\]", r"\1", s, flags=re.S | re.I)
    s = re.sub(r"\[/?(?:b|i|u|s|quote|raw|code)\]", "", s, flags=re.I)
    s = re.sub(r"\[(?:From|Source|Translated from|Edited from)[^\]\n]*\]\s*$", "", s.strip(), flags=re.I)
    s = re.sub(r"(?m)^[ \t]*[-=_*~]{3,}[ \t]*$", "", s)  # separator lines
    s = re.sub(r"[ \t]+\n", "\n", s)
    s = re.sub(r"\n{3,}", "\n\n", s).strip()
    if len(s) > limit:
        cut = s[:limit]
        cut = cut[: cut.rfind(" ")] if " " in cut[limit // 2:] else cut
        s = cut.rstrip(" ,;:.\n") + "…"
    return s


def _display_title(r: dict) -> str:
    """The official English title when VNDB has one (so remakes and sequels read as they're known), else the main title."""
    for t in r.get("titles") or []:
        if t.get("lang") == "en" and t.get("official") and t.get("title"):
            return t["title"]
    return r.get("title") or r.get("id") or "?"


def is_explicit(img: dict | None) -> bool:
    """The bot's artwork policy: VNDB's average sexual or violence rating of 1.5 or more (0 safe, 1 suggestive, 2 explicit)."""
    img = img or {}
    return (img.get("sexual") or 0) >= 1.5 or (img.get("violence") or 0) >= 1.5


def compact_vn(r: dict) -> dict:
    """What the bot keeps of one VNDB result (stored with the search, so Back and the card need no second request)."""
    img = r.get("image") or {}
    year = (r.get("released") or "")[:4]
    return {
        "id": r.get("id"),
        "title": _display_title(r),
        "romaji": r.get("title"),
        "original": r.get("alttitle"),
        "year": year if year.isdigit() else ("TBA" if r.get("released") == "TBA" else None),
        "devs": [d.get("name") for d in (r.get("developers") or []) if d.get("name")][:3],
        "langs": r.get("languages") or [],
        "olang": r.get("olang"),
        "length": r.get("length"),
        "minutes": r.get("length_minutes"),
        "lvotes": r.get("length_votes") or 0,
        "cover": img.get("url"),
        "thumb": img.get("thumbnail"),
        "explicit": is_explicit(img),
        "rating": r.get("rating"),
        "votes": r.get("votecount") or 0,
        "desc": clean_description(r.get("description"), 700),
    }


class Vndb:
    """VNDB's public Kana API (no account needed)."""

    def __init__(self, base: str = "https://api.vndb.org/kana", timeout: float = 15):
        self._url = base.rstrip("/") + "/vn"
        self._timeout = timeout

    def search(self, query: str, n: int = 8) -> tuple[list[dict], bool]:
        data = self._post({"filters": ["search", "=", query], "fields": VNDB_FIELDS, "sort": "searchrank", "results": n})
        return [compact_vn(x) for x in data.get("results") or [] if x.get("id")], bool(data.get("more"))

    def get(self, vid: str) -> tuple[dict, list[dict]] | None:
        """One work by its VNDB id with its screenshots (raw, each with sexual/violence), or None when VNDB has no such work."""
        data = self._post({"filters": ["id", "=", vid], "fields": VNDB_DETAIL_FIELDS, "results": 1})
        r = next((x for x in data.get("results") or [] if x.get("id") == vid), None)
        return None if r is None else (compact_vn(r), list(r.get("screenshots") or []))

    def _post(self, body: dict) -> dict:
        req = urllib.request.Request(self._url, data=json.dumps(body).encode(), headers={"Content-Type": "application/json", "User-Agent": USER_AGENT})
        try:
            with urllib.request.urlopen(req, timeout=self._timeout) as r:
                data = json.loads(r.read().decode())
        except urllib.error.HTTPError as e:
            raise VndbError("VNDB is busy right now" if e.code == 429 else f"VNDB answered {e.code}") from None
        except (urllib.error.URLError, TimeoutError, OSError) as e:
            raise VndbError("VNDB couldn't be reached") from None
        except ValueError:
            raise VndbError("VNDB sent an unreadable answer") from None
        return data if isinstance(data, dict) else {}

# ---------------------------------------------------------------- telegram


class TelegramError(Exception):
    pass


class Telegram:
    def __init__(self, token: str, base: str = "https://api.telegram.org"):
        self._base = f"{base.rstrip('/')}/bot{token}/"
        self._files = f"{base.rstrip('/')}/file/bot{token}/"  # v1.58.1 profile photos (getFile paths)

    def download(self, file_path: str, limit: int) -> bytes:
        """v1.58.1 a file the bot may read (getFile's file_path), at most limit bytes; the token never leaves this process."""
        req = urllib.request.Request(self._files + urllib.parse.quote(file_path), headers={"User-Agent": USER_AGENT})
        with urllib.request.urlopen(req, timeout=15) as r:
            data = r.read(limit + 1)
        if len(data) > limit:
            raise ValueError("file too large")
        return data

    def call(self, method: str, payload: dict, timeout: float = 70) -> dict:
        data = json.dumps(payload).encode()
        req = urllib.request.Request(self._base + method, data=data, headers={"Content-Type": "application/json"})
        try:
            with urllib.request.urlopen(req, timeout=timeout) as r:
                body = json.loads(r.read().decode())
        except urllib.error.HTTPError as e:  # Telegram answers errors with 4xx and a JSON description (never the URL/token)
            try:
                desc = json.loads(e.read().decode()).get("description")
            except Exception:
                desc = None
            raise TelegramError(f"{method}: {desc or e.code}") from None
        if not body.get("ok"):
            raise TelegramError(f"{method}: {body.get('description')}")
        return body

    def _try(self, method: str, payload: dict, quiet: tuple[str, ...] = ()) -> dict | None:
        try:
            return self.call(method, payload, timeout=20)
        except TelegramError as e:
            if not any(q in str(e) for q in quiet):
                log.warning("Telegram %s", e)
        except Exception as e:  # a lost reply never loses a stored item
            log.warning("Telegram %s not sent: %s", method, type(e).__name__)
        return None

    @staticmethod
    def _opts(kb, html_mode: bool) -> dict:
        o: dict = {}
        if kb is not None:
            o["reply_markup"] = {"inline_keyboard": kb}
        if html_mode:
            o["parse_mode"] = "HTML"
        return o

    def send(self, chat_id: int, text: str, kb=None, html_mode: bool = False) -> int | None:
        r = self._try("sendMessage", {"chat_id": chat_id, "text": text, "disable_web_page_preview": True, **self._opts(kb, html_mode)})
        return (r or {}).get("result", {}).get("message_id")

    def send_photo(self, chat_id: int, photo: str, caption: str, kb=None) -> int | None:
        r = self._try("sendPhoto", {"chat_id": chat_id, "photo": photo, "caption": caption, **self._opts(kb, True)})
        return (r or {}).get("result", {}).get("message_id")

    def edit(self, chat_id: int, message_id: int, text: str, kb=None, caption: bool = False) -> bool:
        if caption:
            payload = {"chat_id": chat_id, "message_id": message_id, "caption": text, **self._opts(kb, True)}
        else:
            payload = {"chat_id": chat_id, "message_id": message_id, "text": text, "disable_web_page_preview": True, **self._opts(kb, True)}
        try:
            self.call("editMessageCaption" if caption else "editMessageText", payload, timeout=20)
            return True
        except TelegramError as e:
            if "not modified" in str(e):
                return True
            log.info("Telegram edit not possible (%s); sending a new message", e)
        except Exception as e:
            log.warning("Telegram edit failed: %s", type(e).__name__)
        return False

    def delete(self, chat_id: int, message_id: int) -> None:
        self._try("deleteMessage", {"chat_id": chat_id, "message_id": message_id}, quiet=("can't be deleted", "not found"))

    def answer(self, callback_id: str, text: str | None = None) -> None:
        self._try("answerCallbackQuery", {"callback_query_id": callback_id, **({"text": text} if text else {})}, quiet=("query is too old",))

    def typing(self, chat_id: int) -> None:
        self._try("sendChatAction", {"chat_id": chat_id, "action": "typing"})

# ---------------------------------------------------------------- bot


def esc(s) -> str:
    return html.escape(str(s), quote=False)


def btn(text: str, data: str | None = None, url: str | None = None) -> dict:
    return {"text": text, "url": url} if url else {"text": text, "callback_data": data}


@dataclass
class Screen:
    text: str
    kb: list = field(default_factory=list)
    photo: str | None = None
    refresh: bool = False  # an update of the message the button was on (edit it whatever its type)


HELP = ("Send me a VNDB or Steam link (vndb.org/v… or store.steampowered.com/app/…), or type a title to search VNDB. "
        "VN Library adds it to Want to read the next time it starts online.")

STATE_WORDS = {"open": "Queued", "imported": "Imported", "present": "Already saved", "dismissed": "Dismissed", "cancelled": "Cancelled"}


def length_text(vn: dict) -> str | None:
    m, n = vn.get("minutes"), vn.get("lvotes") or 0
    if m and n:
        about = f"about {round(m / 60)} h" if m >= 90 else f"about {m} min"
        return f"{about} ({n} vote{'s' if n != 1 else ''})"
    return LENGTHS.get(vn.get("length"))


def langs_text(vn: dict, n: int = 6) -> str | None:
    codes = list(vn.get("langs") or [])
    if not codes:
        return None
    o = vn.get("olang")
    codes.sort(key=lambda c: (c != "en", c != o, LANGS.get(c, c)))  # English and the original language first
    names = [LANGS.get(c, c) for c in codes]
    return ", ".join(names[:n]) + (f" +{len(names) - n}" if len(names) > n else "")


class Bot:
    """The button menu: Search VNDB → results → card → Add to Want to read; Queue; pasted links. Stateless apart from the store."""

    def __init__(self, store: Store, tg, allowed_user: int, vndb: Vndb | None = None, show_explicit: bool = False, app_url: str | None = None):
        self.store, self.tg, self.allowed, self.vndb, self.show_explicit = store, tg, int(allowed_user), vndb, show_explicit
        self.app_url = app_url  # v1.41 the Mini App (an "Open VN Library" button on the menu)

    # -- updates

    def handle(self, upd: dict) -> None:
        uid = int(upd.get("update_id", 0))
        try:
            if upd.get("callback_query"):
                self._callback(uid, upd["callback_query"])
            else:
                self._message(uid, upd.get("message"), upd.get("edited_message"))
        except Exception as e:  # never stall the poll loop on one update (its content is not logged)
            log.warning("update %s failed (%s); skipped", uid, type(e).__name__)
            self.store.skip_update(uid)

    def _authorized(self, uid: int, sender, chat: dict | None) -> bool:
        if sender != self.allowed or (chat is not None and chat.get("type") != "private"):
            if sender != self.allowed:
                log.info("update %s from an unauthorized account ignored", uid)
            self.store.skip_update(uid)
            return False
        return True

    def _message(self, uid: int, msg: dict | None, edited: dict | None) -> None:
        m = msg or edited
        if not m:
            self.store.skip_update(uid)
            return
        if not self._authorized(uid, m.get("from", {}).get("id"), m.get("chat", {})):
            return
        chat_id = m["chat"]["id"]
        text = m.get("text") or m.get("caption") or ""
        for e in (m.get("entities") or []) + (m.get("caption_entities") or []):
            if e.get("type") == "text_link" and e.get("url"):
                text += " " + e["url"]
        cmd = text.strip().split()[0].split("@")[0].lower() if text.strip().startswith("/") else None
        if cmd in ("/status", "/queue"):
            self.store.skip_update(uid)
            self.show(chat_id, None, self.queue_screen())
            return
        links = parse_links(text)
        if links:
            self._links(uid, chat_id, links)
            return
        self.store.skip_update(uid)
        if edited:
            return  # an edited message never starts a search
        if cmd or not text.strip():
            self.show(chat_id, None, self.menu_screen())
            return
        if self.app_url:  # v1.42 searching lives in the Mini App: one button that opens it with the title already typed
            q = " ".join(text.split())[:100]
            self.tg.send(chat_id, f"Search VNDB for “{esc(q)}” in VN Library:", [[self.app_button("Search in VN Library", q)]], html_mode=True)
            return
        self.search(chat_id, None, text)

    def _links(self, uid: int, chat_id: int, links) -> None:
        stored = self.store.receive(uid, chat_id, links)
        if not stored:
            return  # already processed (a repeated update after a restart)
        replies = []
        for s in stored:
            r = s.get("result")
            if not s["dup"]:
                replies.append(f"Queued #{s['id']}: {s['url']}\nIt will be added to Want to read the next time VN Library starts online.")
            elif s["state"] == "open":
                replies.append(f"Already waiting as #{s['id']}: {s['url']}")
            elif r == "undone":
                replies.append(f"Kept in Want to read (the removal waiting for your PC was cancelled): {s['title'] or s['url']}")
            else:
                replies.append(f"Already in Want to read: {s['title'] or s['url']}")
        log.info("update %s: %d link(s), %d new", uid, len(stored), sum(1 for s in stored if not s["dup"]))
        kb = [[self.app_button()]] if self.app_url else [[btn("Queue", "q"), btn("Search VNDB", "s")]]
        self.tg.send(chat_id, "\n\n".join(replies), kb)

    def _callback(self, uid: int, cq: dict) -> None:
        msg = cq.get("message") or {}
        if not self._authorized(uid, cq.get("from", {}).get("id"), msg.get("chat") if msg else None):
            return
        chat_id = (msg.get("chat") or {}).get("id") or cq["from"]["id"]
        src = {"id": msg["message_id"], "photo": bool(msg.get("photo"))} if msg.get("message_id") else None
        data = str(cq.get("data") or "")
        parts = data.split(":")
        if parts[0] == "a" and len(parts) == 3:
            return self._add(uid, cq, chat_id, src, parts[1], parts[2])  # commits the update offset with the item
        self.store.skip_update(uid)
        if data == "s" and self.app_url:  # an older menu's Search VNDB: searching is in the Mini App now
            data = "m"
        if data in ("m", "s", "q"):
            self.tg.answer(cq["id"])
            return self.show(chat_id, src, {"m": self.menu_screen, "s": self.prompt_screen, "q": self.queue_screen}[data]())
        search = self._search_of(parts[1]) if len(parts) >= 2 else None
        if parts[0] == "v" and len(parts) == 3 and search and (vn := self._vn_in(search, parts[2])):
            self.tg.answer(cq["id"])
            return self.show(chat_id, src, self.card_screen(search["id"], vn))
        if parts[0] == "b" and len(parts) == 2 and search:
            self.tg.answer(cq["id"])
            return self.show(chat_id, src, self.results_screen(search))
        if parts[0] == "t" and len(parts) == 2 and search:
            self.tg.answer(cq["id"], "Searching again…")
            return self.search(chat_id, src, search["query"])
        log.info("update %s: out-of-date button", uid)
        self.tg.answer(cq["id"], "That button is out of date.")
        self.show(chat_id, src, self.menu_screen("That button is from an older menu."))

    def _search_of(self, sid: str) -> dict | None:
        return self.store.get_search(int(sid)) if sid.isdigit() else None

    @staticmethod
    def _vn_in(search: dict, vid: str) -> dict | None:
        return next((v for v in search.get("results") or [] if v.get("id") == vid), None)

    def _add(self, uid: int, cq: dict, chat_id: int, src, sid: str, vid: str) -> None:
        vid = vid.lower()
        if not _VID.fullmatch(vid):
            self.store.skip_update(uid)
            self.tg.answer(cq["id"], "That button is out of date.")
            return self.show(chat_id, src, self.menu_screen("That button is from an older menu."))
        search = self._search_of(sid)
        vn = self._vn_in(search, vid) if search else None
        key = f"vndb:{vid}"
        stored = self.store.receive(uid, chat_id, [("vndb", key, f"https://vndb.org/{vid}")], {key: vn["title"] if vn else None})
        if not stored:
            self.tg.answer(cq["id"])
            return  # this tap was already handled (repeated update after a restart)
        s = stored[0]
        log.info("update %s: add %s -> #%s%s", uid, vid, s["id"], " (already queued)" if s["dup"] else "")
        toast = (f"Queued #{s['id']}" if not s["dup"] else
                 f"Already queued as #{s['id']}" if s["state"] == "open" else
                 "Kept in Want to read" if s.get("result") == "undone" else
                 f"{STATE_WORDS.get(s['state'], s['state'])} earlier (#{s['id']})" if s["id"] else "Already in Want to read")
        self.tg.answer(cq["id"], toast)
        if vn:
            self.show(chat_id, src, Screen(**{**self.card_screen(search["id"], vn).__dict__, "refresh": True}))
        else:  # an old card whose search page is gone: the item is queued all the same
            what = s["title"] or f"https://vndb.org/{vid}"
            self.tg.send(chat_id, f"{toast}: {what}", [[self.app_button()]] if self.app_url else [[btn("Queue", "q"), btn("Menu", "m")]])

    # -- search

    def search(self, chat_id: int, src, query: str) -> None:
        query = " ".join(query.split())[:100]
        if len(query) < 2:
            return self.show(chat_id, src, Screen("Type at least two letters of a title.", [[btn("Menu", "m")]]))
        if self.vndb is None:
            return self.show(chat_id, src, Screen("Search isn't available on this inbox.", [[btn("Menu", "m")]]))
        self.tg.typing(chat_id)
        try:
            results, more, err = *self.vndb.search(query), None
        except VndbError as e:
            results, more, err = None, False, str(e)
            log.warning("VNDB search failed: %s", e)
        sid = self.store.save_search(chat_id, query, results, more, err)
        self.show(chat_id, src, self.results_screen(self.store.get_search(sid)))

    # -- screens

    def app_button(self, text: str = "Open VN Library", q: str | None = None) -> dict:
        """v1.42 an inline button that opens the Mini App (with a search already typed when q is given)."""
        url = self.app_url + ("?" + urllib.parse.urlencode({"q": q}) if q else "")
        return {"text": text, "web_app": {"url": url}}

    def menu_screen(self, note: str | None = None) -> Screen:
        if self.app_url:  # v1.42: one action; Search, Want to read and Queue are inside the Mini App
            lines = ([f"<i>{esc(note)}</i>", ""] if note else []) + [
                "<b>VN Library</b>",
                "Search VNDB, add to Want to read and check what's waiting for your PC in the app.",
                "You can also paste a VNDB or Steam link here."]
            return Screen("\n".join(lines), [[self.app_button()]])
        o, _ = self.store.queue(done=0)
        waiting = sum(1 for i in o if not i["note"])
        attention = len(o) - waiting
        lines = ([f"<i>{esc(note)}</i>", ""] if note else []) + [
            "<b>VN Library</b>",
            "Search VNDB and add a title to Want to read, or paste a VNDB or Steam link here.",
            "VN Library imports queued titles the next time it starts online."]
        q = "Queue" + (f" ({waiting} waiting)" if waiting else "") + (f" · {attention} need attention" if attention else "")
        kb = [[btn("Search VNDB", "s")], [btn(q, "q")]]
        if self.app_url:
            kb.insert(0, [{"text": "Open VN Library", "web_app": {"url": self.app_url}}])
        return Screen("\n".join(lines), kb)

    @staticmethod
    def prompt_screen() -> Screen:
        return Screen("Send me a title to search on VNDB (English, romaji or Japanese).", [[btn("Menu", "m")]])

    def results_screen(self, s: dict) -> Screen:
        q = esc(s["query"])
        if s["error"] or s["results"] is None:
            return Screen(f"Search for “{q}” didn't work: {esc(s['error'] or 'no answer')}. Try again in a moment.",
                          [[btn("Try again", f"t:{s['id']}")], [btn("New search", "s"), btn("Menu", "m")]])
        res = s["results"]
        if not res:
            return Screen(f"No VNDB results for “{q}”. Check the spelling, or try the romaji or Japanese title.",
                          [[btn("Search again", "s"), btn("Menu", "m")]])
        lines, kb = [f"VNDB results for “{q}” — tap one:"], []
        for n, v in enumerate(res, 1):
            state = self.store.find_key(f"vndb:{v['id']}")
            mark = "✓ " if state else ""
            meta = " · ".join(x for x in [v.get("year"), ", ".join(v.get("devs") or [])] if x)
            alt = v.get("romaji") if v.get("romaji") and v["romaji"] != v["title"] else None
            lines.append(f"\n{n}. {mark}<b>{esc(v['title'])}</b>" + (f" — {esc(meta)}" if meta else "") + (f"\n    <i>{esc(alt)}</i>" if alt else ""))
            label = f"{n}. {mark}{v['title']}"
            label = (label[:62].rstrip() + "…" if len(label) > 63 else label) + (f" ({v['year']})" if v.get("year") else "")
            kb.append([btn(label, f"v:{s['id']}:{v['id']}")])
        if s["more"]:
            lines.append("\nNot here? Send a longer or more exact title.")
        kb.append([btn("New search", "s"), btn("Menu", "m")])
        return Screen("\n".join(lines), kb)

    def card_screen(self, sid: int, vn: dict) -> Screen:
        vid = vn["id"]
        item = self.store.find_key(f"vndb:{vid}")
        head = [f"<b>{esc(vn['title'])}</b>"]
        alt = [x for x in [vn.get("romaji"), vn.get("original")] if x and x != vn["title"]]
        if alt:
            head.append(f"<i>{esc(' · '.join(alt))}</i>")
        meta = " · ".join(x for x in [vn.get("year"), ", ".join(vn.get("devs") or [])] if x)
        if meta:
            head.append(esc(meta))
        head.append(f"Length: {esc(length_text(vn) or 'unknown')}")
        head.append(f"Languages: {esc(langs_text(vn) or 'unknown')}")
        if vn.get("rating") and vn.get("votes"):
            head.append(f"VNDB rating {vn['rating'] / 10:.1f} ({vn['votes']} votes)")
        photo = vn.get("cover") if vn.get("cover") and (self.show_explicit or not vn.get("explicit")) else None
        if vn.get("cover") and not photo:
            head.append("<i>Cover hidden (explicit)</i>")
        if item:
            st = item["state"]
            tail = {"open": f"⏳ Queued #{item['id']}: VN Library adds it to Want to read the next time it starts online.",
                    "imported": f"✅ Imported to Want to read (#{item['id']}).",
                    "present": f"✅ Already saved in Want to read (#{item['id']})." if item["id"] else "✅ In Want to read."}[st]
        else:
            tail = ""
        # a photo caption holds 1024 characters: the description gets what's left
        fixed = len(html.unescape(re.sub(r"<[^>]+>", "", "\n".join(head) + tail))) + 8
        desc = clean_description(vn.get("desc"), max(0, min(450, 1024 - fixed))) or "No description on VNDB."
        text = "\n".join(head) + "\n\n" + esc(desc) + (f"\n\n{tail}" if tail else "")
        add = (btn("Add to Want to read", f"a:{sid}:{vid}") if not item else
               btn(f"✓ {STATE_WORDS[item['state']]} #{item['id']}" if item["id"] else "✓ In Want to read", f"a:{sid}:{vid}"))
        kb = [[add], [btn("Open on VNDB", url=f"https://vndb.org/{vid}"), btn("Back", f"b:{sid}")]]
        return Screen(text, kb, photo)

    def queue_screen(self) -> Screen:
        o, d = self.store.queue()
        waiting = [i for i in o if not i["note"]]
        attention = [i for i in o if i["note"]]

        def name(i):
            return esc(i["title"] or i["url"].replace("https://", "").rstrip("/"))

        lines = ["<b>Queue</b>"]
        lines.append(f"\n⏳ Waiting for VN Library ({len(waiting)})" if waiting else "\nNothing waiting for VN Library.")
        lines += [f"#{i['id']} {name(i)}" for i in waiting]
        if attention:
            lines.append(f"\n⚠️ Needs attention in VN Library ({len(attention)})")
            lines += [f"#{i['id']} {name(i)}\n    <i>{esc(i['note'])}</i>" for i in attention]
        if d:
            lines.append("\nRecently done")
            lines += [f"#{i['id']} {STATE_WORDS.get(i['state'], i['state'])}: {name(i)}" for i in d]
        kb = [[self.app_button()], [btn("Refresh", "q")]] if self.app_url else [[btn("Refresh", "q"), btn("Search VNDB", "s")], [btn("Menu", "m")]]
        return Screen("\n".join(lines)[:4000], kb)

    # -- rendering

    def show(self, chat_id: int, src, screen: Screen) -> None:
        """Replace the message the button was on (edit when the types allow it, else send anew and delete it), or send."""
        if src and (screen.refresh or (not screen.photo and not src["photo"])):
            if self.tg.edit(chat_id, src["id"], screen.text, screen.kb, caption=src["photo"]):
                return
        mid = None
        if screen.photo:
            mid = self.tg.send_photo(chat_id, screen.photo, screen.text, screen.kb)
        if mid is None:
            mid = self.tg.send(chat_id, screen.text + ("\n\n<i>(The cover couldn't be loaded.)</i>" if screen.photo else ""), screen.kb, html_mode=True)
        if src and mid is not None:
            self.tg.delete(chat_id, src["id"])


def handle_update(store: Store, tg, allowed_user: int, upd: dict, vndb: Vndb | None = None) -> None:
    Bot(store, tg, allowed_user, vndb).handle(upd)


def poll_forever(store: Store, tg: Telegram, bot: Bot, stop: threading.Event) -> None:
    backoff = 1.0
    while not stop.is_set():
        try:
            offset = int(store.meta("last_update_id", "0") or 0) + 1
            body = tg.call("getUpdates", {"offset": offset, "timeout": 50, "allowed_updates": ["message", "edited_message", "callback_query"]})
            for upd in body.get("result", []):
                bot.handle(upd)
            backoff = 1.0
        except Exception as e:
            log.warning("Telegram poll failed (%s); retrying in %.0f s", type(e).__name__, backoff)
            stop.wait(backoff)
            backoff = min(backoff * 2, 60)

# ---------------------------------------------------------------- Mini App (v1.41)

INIT_DATA_MAX_AGE = 24 * 3600  # Telegram signs initData once when the Mini App opens; a day covers a long session


def check_init_data(init_data: str, bot_token: str, max_age: int = INIT_DATA_MAX_AGE, now: float | None = None) -> dict | None:
    """Telegram's Mini App initData check: HMAC-SHA256 over the sorted "key=value" lines (all fields but hash) with the key
    HMAC-SHA256("WebAppData", bot token). Returns the user object when the signature is valid and fresh, else None."""
    if not init_data or not bot_token or len(init_data) > 8192:
        return None
    try:
        pairs = urllib.parse.parse_qsl(init_data, keep_blank_values=True, strict_parsing=True)
    except ValueError:
        return None
    fields: dict[str, str] = {}
    for k, val in pairs:
        if k in fields:
            return None  # a repeated field is never sent by Telegram
        fields[k] = val
    got = fields.pop("hash", "")
    if not re.fullmatch(r"[0-9a-f]{64}", got):
        return None
    check = "\n".join(f"{k}={fields[k]}" for k in sorted(fields))
    secret = hmac.new(b"WebAppData", bot_token.encode(), hashlib.sha256).digest()
    if not hmac.compare_digest(hmac.new(secret, check.encode(), hashlib.sha256).hexdigest(), got):
        return None
    try:
        auth = int(fields.get("auth_date", "0"))
        user = json.loads(fields.get("user", "null"))
    except ValueError:
        return None
    t = time.time() if now is None else now
    if not isinstance(user, dict) or not isinstance(user.get("id"), int) or auth <= 0 or t - auth > max_age or auth - t > 300:
        return None
    return user


def short_length(vn: dict) -> str | None:
    """"~32 h" (VNDB's vote average) or the length category's span."""
    m, n = vn.get("minutes"), vn.get("lvotes") or 0
    if m and n:
        return f"~{round(m / 60)} h" if m >= 90 else f"~{m} min"
    return {1: "< 2 h", 2: "2–10 h", 3: "10–30 h", 4: "30–50 h", 5: "50+ h"}.get(vn.get("length"))


class MiniApp:
    """The Mini App's API (search, details with screenshots, add, queue, Want to read), apart from HTTP so it can be tested.
    Every call has already been authorized as the one allowed Telegram account."""

    CACHE_SECONDS = 3600
    CACHE_MAX = 300

    def __init__(self, store: Store, vndb: Vndb | None, chat_id: int, show_explicit: bool = False):
        self.store, self.vndb, self.chat_id, self.show_explicit = store, vndb, int(chat_id), show_explicit
        self._cache: dict[str, tuple[float, dict]] = {}
        self._cache_lock = threading.Lock()

    # -- helpers

    def _art(self, url: str | None, explicit: bool) -> tuple[str | None, bool]:
        """(url to show, hidden by the explicit-artwork policy)."""
        if not url:
            return None, False
        if explicit and not self.show_explicit:
            return None, True
        return url, False

    def _want(self) -> tuple[dict | None, dict[str, dict]]:
        w = self.store.get_want()
        return w, ({i["vnId"]: i for i in w["items"]} if w else {})

    @staticmethod
    def _state(m: dict | None) -> dict:
        """What the phone shows for one work (v1.42): status saved | adding | attention | removing | none, the queue item behind
        it ({id, state, note}: the waiting add, or the import that confirmed it) and the pending removal ({id})."""
        m = m or {"status": "none", "item": None, "change": None}
        it = m.get("item")
        return {"status": m["status"], "saved": m["status"] == "saved",
                "item": {"id": it["id"], "state": it["state"], "note": it.get("note")} if it else None, "change": m.get("change")}

    def _states(self, vids) -> dict[str, dict]:
        mem = self.store.memberships(set(vids))
        return {v: self._state(mem.get(v)) for v in vids}

    def _info(self, vid: str, title: str | None = None) -> dict:
        """What the phone may need later to show a work it can't look up (its cover, year): from the VNDB cache."""
        vn = (self._cached(vid) or {}).get("vn") or self._cached(vid + ":basic") or {}
        out = {k: v for k, v in {"cover": vn.get("cover"), "thumb": vn.get("thumb"), "explicit": bool(vn.get("explicit")), "year": vn.get("year")}.items() if v}
        return out

    def _cover_of(self, vid: str | None, info: dict | None, saved: dict) -> tuple[str | None, bool]:
        """(cover url, hidden by policy) for a queue or shelf row: the VNDB cache, what was kept with the row, or the last sync."""
        if not vid:
            return None, False
        vn = (self._cached(vid) or {}).get("vn") or self._cached(vid + ":basic") or {}
        if vn.get("cover") or vn.get("thumb"):
            return self._art(vn.get("thumb") or vn.get("cover"), vn.get("explicit", False))
        info = info or {}
        if info.get("cover") or info.get("thumb"):
            return self._art(info.get("thumb") or info.get("cover"), bool(info.get("explicit")))
        if info.get("imageUrl"):
            return self._art(info["imageUrl"], is_explicit({"sexual": info.get("imageSexual"), "violence": info.get("imageViolence")}))
        if vid in saved:
            sv = saved[vid]
            return self._art(sv.get("imageUrl"), is_explicit({"sexual": sv.get("imageSexual"), "violence": sv.get("imageViolence")}))
        return None, False

    def _remember(self, vid: str, d: dict) -> None:
        with self._cache_lock:
            self._cache[vid] = (time.time(), d)
            if len(self._cache) > self.CACHE_MAX:
                for k, _ in sorted(self._cache.items(), key=lambda kv: kv[1][0])[: len(self._cache) - self.CACHE_MAX]:
                    del self._cache[k]

    def _cached(self, vid: str) -> dict | None:
        with self._cache_lock:
            hit = self._cache.get(vid)
        return hit[1] if hit and time.time() - hit[0] < self.CACHE_SECONDS else None

    def _card(self, v: dict, states: dict) -> dict:
        cover, hidden = self._art(v.get("thumb") or v.get("cover"), v.get("explicit", False))
        return {"id": v["id"], "title": v["title"], "original": v.get("original") or (v.get("romaji") if v.get("romaji") != v["title"] else None),
                "year": v.get("year"), "devs": v.get("devs") or [], "cover": cover, "coverHidden": hidden, **states[v["id"]]}

    # -- calls (each returns (HTTP status, JSON object))

    def search(self, q: str) -> tuple[int, dict]:
        q = " ".join((q or "").split())[:100]
        if len(q) < 2:
            return 400, {"error": "Type at least two letters of a title."}
        if self.vndb is None:
            return 503, {"error": "Search isn't available on this inbox."}
        try:
            res, more = self.vndb.search(q, 20)
        except VndbError as e:
            log.warning("Mini App search failed: %s", e)
            return 502, {"error": f"{e}. Try again in a moment."}
        for v in res:  # a result's basics are enough for the top of its details page while the full entry loads
            if not self._cached(v["id"]):
                self._remember(v["id"] + ":basic", v)
        states = self._states([v["id"] for v in res])
        return 200, {"query": q, "results": [self._card(v, states) for v in res], "more": more}

    def details(self, vid: str) -> tuple[int, dict]:
        vid = (vid or "").lower()
        if not _VID.fullmatch(vid):
            return 400, {"error": "Not a VNDB id."}
        w, saved = self._want()
        d, err = self._cached(vid), None
        if d is None and self.vndb is not None:
            try:
                got = self.vndb.get(vid)
                if got is None:
                    return 404, {"error": f"{vid} isn't on VNDB."}
                vn, shots = got
                d = {"vn": vn, "shots": shots}
                self._remember(vid, d)
            except VndbError as e:
                log.warning("Mini App details of %s failed: %s", vid, e)
                err = str(e)
        if d is None:  # VNDB unreachable: what the search or the last Want to read sync knew
            basic = self._cached(vid + ":basic")
            snap = saved.get(vid)
            if not basic and not snap:
                return 502, {"error": f"{err or 'VNDB is not available'}. Try again in a moment."}
            vn = basic or {"id": vid, "title": snap["title"], "year": (snap.get("released") or "")[:4] or None, "cover": snap.get("imageUrl"),
                           "explicit": is_explicit({"sexual": snap.get("imageSexual"), "violence": snap.get("imageViolence")})}
            d = {"vn": vn, "shots": None}
        vn = d["vn"]
        cover, hidden = self._art(vn.get("cover"), vn.get("explicit", False))
        shots, hidden_shots = [], 0
        for s in d["shots"] or []:
            if not s.get("url"):
                continue
            if is_explicit(s) and not self.show_explicit:
                hidden_shots += 1
                continue
            dims, tdims = s.get("dims") or [0, 0], s.get("thumbnail_dims") or [0, 0]
            shots.append({"url": s["url"], "thumb": s.get("thumbnail") or s["url"], "w": dims[0], "h": dims[1], "tw": tdims[0], "th": tdims[1]})
        langs = list(vn.get("langs") or [])
        o = vn.get("olang")
        langs.sort(key=lambda c: (c != "en", c != o, LANGS.get(c, c)))
        return 200, {
            "id": vid, "title": vn.get("title"), "romaji": vn.get("romaji") if vn.get("romaji") != vn.get("title") else None,
            "original": vn.get("original"), "year": vn.get("year"), "devs": vn.get("devs") or [],
            "languages": [LANGS.get(c, c) for c in langs], "length": short_length(vn), "lengthText": length_text(vn),
            "rating": round(vn["rating"] / 10, 1) if vn.get("rating") and vn.get("votes") else None, "votes": vn.get("votes") or 0,
            "description": vn.get("desc") or None, "cover": cover, "coverHidden": hidden,
            "screenshots": None if d["shots"] is None else shots, "hiddenScreenshots": hidden_shots,
            "partial": d["shots"] is None, "vndbUrl": f"https://vndb.org/{vid}",
            **self._states([vid])[vid]}

    def add(self, body: dict) -> tuple[int, dict]:
        """Add to Want to read; also Undo of a removal and Restore (v1.42). {"result": queued | waiting | saved | undone, ...state}."""
        return self._op("add", body)

    def remove(self, body: dict) -> tuple[int, dict]:
        """v1.42 Remove from Want to read (membership only). {"result": removing | cancelled | none, ...state}."""
        return self._op("remove", body)

    def _op(self, op: str, body: dict) -> tuple[int, dict]:
        vid = str(body.get("vnId") or "").lower()
        if not _VID.fullmatch(vid):
            return 400, {"error": "Not a VNDB id."}
        op_id = str(body.get("opId") or "")[:64] or None
        if op_id and not re.fullmatch(r"[A-Za-z0-9_-]{8,64}", op_id):
            return 400, {"error": "bad opId"}
        known = self._cached(vid) or {}
        title = (known.get("vn") or {}).get("title") or (self._cached(vid + ":basic") or {}).get("title") or str(body.get("title") or "")[:200] or None
        r = self.store.want_op(op, vid, title, self._info(vid), self.chat_id, op_id)
        log.info("Mini App: %s %s -> %s%s", op, vid, r.get("result"), " (repeat)" if r.get("repeat") else "")
        st = self._states([vid])[vid]
        out = {**r, **st, "seq": self.store.seq()}
        if op == "add" and st["item"]:  # v1.41 clients read these
            out.update(id=st["item"]["id"], dup=r.get("result") != "queued")
        return 200, out

    def queue(self) -> tuple[int, dict]:
        _, saved = self._want()
        mem = self.store.memberships()
        out = []
        cleared_hist, cleared_rem = self.store.cleared("vn", "history"), self.store.cleared("vn", "removed")  # v1.58
        for i in self.store.all_items():
            if i["state"] != "open" and cleared_hist and (i["doneUtc"] or "") and i["doneUtc"] <= cleared_hist:
                continue  # v1.58 cleared from History (the item itself is kept)
            vid = i["key"][5:] if i["key"].startswith("vndb:") else None
            st = ("attention" if i["note"] else "open") if i["state"] == "open" else i["state"]
            cover, _ = self._cover_of(vid, i["info"], saved)
            out.append({"id": i["id"], "kind": "add", "state": st, "vnId": vid, "title": i["title"] or i["url"].replace("https://", "").rstrip("/"),
                        "url": i["url"], "note": i["note"], "receivedUtc": i["receivedUtc"], "doneUtc": i["doneUtc"], "cover": cover,
                        "restore": i["origin"] == "restore"})
        removals, recently, seen = [], [], set()
        for c in self.store.history():
            cover, _ = self._cover_of(c["vnId"], c["info"], saved)
            row = {"id": c["id"], "kind": "remove", "state": c["state"], "vnId": c["vnId"], "title": c["title"] or c["vnId"], "note": c["note"],
                   "createdUtc": c["createdUtc"], "doneUtc": c["doneUtc"], "cover": cover,
                   "year": (c["info"].get("year") or (c["info"].get("released") or "")[:4] or None)}
            # Recently removed: the newest removal of each work that is gone now (not saved again, not queued again)
            is_recent = c["state"] in ("applied", "absent") and c["vnId"] not in seen and (mem.get(c["vnId"]) or {}).get("status", "none") == "none"
            seen.add(c["vnId"])
            done = c["doneUtc"] or ""
            if is_recent and cleared_rem and done and done <= cleared_rem:
                continue  # v1.58 cleared from Recently removed (the work stays removed; it doesn't fall back into History either)
            if c["state"] != "pending" and not is_recent and cleared_hist and done and done <= cleared_hist:
                continue  # v1.58 cleared from History
            removals.append(row)
            if is_recent:
                recently.append(row)
        return 200, {"items": out, "removals": removals, "recentlyRemoved": recently[:30], "seq": self.store.seq(),
                     "removalsSupported": bool(self.store.meta("changes_client_utc"))}

    def want(self) -> tuple[int, dict]:
        """The shelf: the last synced list with what happened since (confirmed imports and removals, removals waiting for the PC
        left out) plus the adds waiting for the PC, marked as such."""
        w, saved = self._want()
        mem = self.store.memberships()
        items, removing = [], 0
        for i in (w or {}).get("items", []):
            m = mem.get(i["vnId"]) or {"status": "saved"}
            if m["status"] == "removing":
                removing += 1
            if m["status"] in ("removing", "none"):
                continue
            cover, hidden = self._art(i.get("imageUrl"), is_explicit({"sexual": i.get("imageSexual"), "violence": i.get("imageViolence")}))
            items.append({"id": i["vnId"], "title": i["title"], "year": (i.get("released") or "")[:4] or None, "cover": cover,
                          "coverHidden": hidden, "addedUtc": i.get("addedUtc"), **self._state(m)})
        extra = {r["key"][5:]: r for r in self.store.all_items(done=200) if r["key"].startswith("vndb:")}
        for vid, m in mem.items():
            if vid in saved or m["status"] not in ("saved", "adding", "attention"):
                continue
            row = extra.get(vid) or {}
            vn = (self._cached(vid) or {}).get("vn") or self._cached(vid + ":basic") or {}
            cover, hidden = self._cover_of(vid, row.get("info"), saved)
            title = (m.get("item") or {}).get("title") or vn.get("title") or vid
            items.append({"id": vid, "title": title, "year": vn.get("year") or (row.get("info") or {}).get("year"), "cover": cover, "coverHidden": hidden,
                          "addedUtc": row.get("receivedUtc"), **self._state(m)})
        if not w and not items:
            return 200, {"synced": False, "items": [], "seq": self.store.seq()}
        return 200, {"synced": bool(w), "receivedUtc": (w or {}).get("receivedUtc"), "generatedUtc": (w or {}).get("generatedUtc"),
                     "items": items, "removing": removing, "seq": self.store.seq()}

    def pulse(self, ids: str | None) -> tuple[int, dict]:
        """v1.42 the cheap "anything new?" call the open Mini App makes while something waits for the PC: the change sequence,
        what's waiting (for the badge) and the states of the works on screen (at most 40)."""
        vids = [v for v in dict.fromkeys((ids or "").lower().split(",")) if _VID.fullmatch(v)][:40]
        c = self.store.pending_counts()
        return 200, {"seq": self.store.seq(), "waiting": c["open"] - c["attention"] + c["removals"], "attention": c["attention"],
                     "states": self._states(vids) if vids else {}}


# ---------------------------------------------------------------- v1.45 Game Shelf
#
# Game Shelf (the launcher's second shelf) on the phone: catalog search, game details, Want to play and its queue. Everything here is
# kept apart from VN Library's items and changes: its own table (game_ops) and its own launcher endpoints (/v1/games/...), so a
# launcher older than 1.45 never sees a game and can't import one as a visual novel. Executables and launch settings never leave
# the PC; the snapshot the launcher sends says only whether a game is installed.

_GAME_ID = re.compile(r"(igdb:[1-9]\d{0,9}|steam:[1-9]\d{0,9}|gog:[1-9]\d{0,14}|wd:Q[1-9]\d{0,10}|manual:[0-9a-f]{8,40})")
GAME_IMG_HOSTS = ("https://shared.akamai.steamstatic.com/", "https://cdn.akamai.steamstatic.com/", "https://images.gog-statics.com/",
                  "https://images-1.gog-statics.com/", "https://images-2.gog-statics.com/", "https://images-3.gog-statics.com/",
                  "https://images-4.gog-statics.com/", "https://upload.wikimedia.org/", "https://images.igdb.com/igdb/image/upload/")


def game_id(raw) -> str | None:
    s = str(raw or "").strip()
    if ":" not in s:
        return None
    kind, val = s.split(":", 1)
    kind = kind.lower()
    s = f"{kind}:{val.upper() if kind == 'wd' else val.lower()}"
    return s if _GAME_ID.fullmatch(s) else None


def game_img(url) -> str | None:
    u = str(url or "")
    return u if len(u) < 600 and u.startswith(GAME_IMG_HOSTS) else None


def _gnorm(s: str | None) -> str:
    t = (s or "").lower().replace("&", " and ").replace("’", "'")
    t = re.sub(r"[™®©]", "", t)
    t = re.sub(r"[^\w]+", " ", t).strip()
    words = {"ii": "2", "iii": "3", "iv": "4", "v": "5", "the": ""}
    return " ".join(w for w in (words.get(x, x) for x in t.split()) if w)


_EDITION = re.compile(r"^(?P<base>.+?)\s*(?:[:\-–—(\[]\s*)?(?:the\s+)?(enhanced edition|definitive edition|director'?s cut|complete edition|special edition|"
                      r"game of the year edition|goty edition|goty|gold edition|ultimate edition|deluxe edition|collector'?s edition|anniversary edition|"
                      r"remastered|hd remaster|restless dreams)\s*[)\]]?$", re.I)


def game_base_title(q: str) -> str:
    m = _EDITION.match((q or "").strip())
    return m.group("base").strip(" :-–—") if m else (q or "").strip()


def game_score(q: str, title: str) -> int:
    a, b = _gnorm(game_base_title(q)), _gnorm(title)
    if not a or not b:
        return 0
    if a == b:
        return 100
    if b.startswith(a + " "):
        return 70
    if a.startswith(b + " "):
        return 60
    qs, ts = set(a.split()), set(b.split())
    return round(50 * len(qs & ts) / max(len(qs), len(ts)))


def game_year(s) -> int | None:
    m = re.search(r"(19[5-9]\d|20\d\d)", str(s or ""))
    return int(m.group(1)) if m else None


def game_text(html_text: str | None, limit: int = 1600) -> str:
    t = re.sub(r"<\s*(br|/p|/li|/h\d)\s*/?\s*>", "\n", html_text or "", flags=re.I)
    t = html.unescape(re.sub(r"<[^>]+>", "", t))
    t = re.sub(r"[ \t\r\f\v]+", " ", t)
    t = re.sub(r" *\n *", "\n", t)
    t = re.sub(r"\n{3,}", "\n\n", t).strip()
    if len(t) > limit:
        cut = t.rfind(" ", 0, limit)
        t = t[: cut if cut > limit // 2 else limit].rstrip() + "…"
    return t


class GameCatalog:
    """The launcher's game catalog, the same keyless sources (v1.45): Steam store, GOG, Wikidata + English Wikipedia."""

    VIDEO_GAME, EDITION = "Q7889", "Q60997816"
    PC = {"Q1406", "Q47604", "Q16338", "Q3251801", "Q14116"}

    def __init__(self, timeout: float = 15, bases: dict | None = None):
        self.timeout = timeout
        b = bases or {}
        self.steam = b.get("steam", "https://store.steampowered.com")
        self.gog_catalog = b.get("gog_catalog", "https://catalog.gog.com")
        self.gog_api = b.get("gog_api", "https://api.gog.com")
        self.wikidata = b.get("wikidata", "https://www.wikidata.org")
        self.wikipedia = b.get("wikipedia", "https://en.wikipedia.org")

    def _get(self, url: str):
        req = urllib.request.Request(url, headers={"User-Agent": "vnl-inbox/1 (VN Library Game Shelf; personal)", "Accept": "application/json"})
        for attempt in (1, 2):
            try:
                with urllib.request.urlopen(req, timeout=self.timeout) as r:
                    return json.loads(r.read().decode("utf-8"))
            except urllib.error.HTTPError as e:
                if e.code in (429, 500, 502, 503, 504) and attempt == 1:
                    time.sleep(0.8)
                    continue
                return None
            except (urllib.error.URLError, TimeoutError, OSError, ValueError):
                if attempt == 1:
                    time.sleep(0.5)
                    continue
                raise

    @staticmethod
    def steam_cover(app: int) -> str:
        return f"https://shared.akamai.steamstatic.com/store_item_assets/steam/apps/{app}/library_600x900_2x.jpg"

    def _entities(self, ids, sitelinks=False) -> dict:
        ids = list(dict.fromkeys(ids))[:50]
        if not ids:
            return {}
        d = self._get(f"{self.wikidata}/w/api.php?action=wbgetentities&ids={'|'.join(ids)}&props=claims|labels|descriptions"
                      f"{'|sitelinks' if sitelinks else ''}&languages=en&sitefilter=enwiki&format=json") or {}
        return {k: v for k, v in (d.get("entities") or {}).items() if isinstance(v, dict) and "missing" not in v}

    @staticmethod
    def _ids(e, p):
        return [((c.get("mainsnak") or {}).get("datavalue") or {}).get("value", {}).get("id") for c in (e.get("claims") or {}).get(p, [])
                if isinstance(((c.get("mainsnak") or {}).get("datavalue") or {}).get("value"), dict)]

    @staticmethod
    def _strs(e, p):
        return [str(((c.get("mainsnak") or {}).get("datavalue") or {}).get("value")) for c in (e.get("claims") or {}).get(p, [])
                if isinstance(((c.get("mainsnak") or {}).get("datavalue") or {}).get("value"), (str, int))]

    @staticmethod
    def _first_year(e):
        ys = []
        for c in (e.get("claims") or {}).get("P577", []):
            t = (((c.get("mainsnak") or {}).get("datavalue") or {}).get("value") or {}).get("time")
            if isinstance(t, str) and len(t) > 5 and t[1:5].isdigit() and 1950 < int(t[1:5]) < 2100:
                ys.append(int(t[1:5]))
        return min(ys) if ys else None

    def _label(self, e):
        return ((e.get("labels") or {}).get("en") or {}).get("value")

    def _desc(self, e):
        return ((e.get("descriptions") or {}).get("en") or {}).get("value")

    def search(self, query: str) -> tuple[list[dict], bool]:
        """(results, every source unreachable). Each result: {id, title, year, note, cover, pc, also}."""
        q = game_base_title(re.sub(r"\s+", " ", query or "").strip())
        out, failed = {}, 0
        res = {}
        threads = []

        def run(name, fn):
            try:
                res[name] = fn(q)
            except Exception as e:  # one source down: the others still answer
                log.warning("Game catalog: %s search failed (%s)", name, type(e).__name__)
                res[name] = None

        for name, fn in (("wd", self._search_wd), ("steam", self._search_steam), ("gog", self._search_gog)):
            t = threading.Thread(target=run, args=(name, fn), daemon=True)
            t.start()
            threads.append(t)
        for t in threads:
            t.join(self.timeout * 2 + 5)
        failed = sum(1 for k in ("wd", "steam", "gog") if res.get(k) is None)
        merged = list(res.get("wd") or [])
        for h_ in (res.get("steam") or []) + (res.get("gog") or []):
            same = next((x for x in merged if x["id"] == h_["id"] or h_["id"] in x["also"] or (
                _gnorm(x["title"]) == _gnorm(h_["title"]) and x.get("year") and h_.get("year") and abs(x["year"] - h_["year"]) <= 1
                and (x["id"].startswith("wd:") or h_["id"].startswith("wd:")))), None)
            if same:
                same["cover"] = same.get("cover") or h_.get("cover")
                same["pc"] = same["pc"] or h_["pc"]
                same["also"] = list(dict.fromkeys(same["also"] + [h_["id"]]))
            else:
                merged.append(h_)
        merged = [x for x in merged if game_score(q, x["title"]) >= 30 or _gnorm(q) in _gnorm(x["title"])]
        merged.sort(key=lambda x: (-game_score(q, x["title"]), not x["pc"], x.get("year") or 9999))
        merged = merged[:20]
        # Wikidata works have no picture of their own: their Wikipedia box art (two small requests each, in parallel, first six)
        def cover(x):
            try:
                e = self._entities([x["id"][3:]], sitelinks=True).get(x["id"][3:]) or {}
                wp = (((e.get("sitelinks") or {}).get("enwiki")) or {}).get("title")
                if wp:
                    summ = self._get(f"{self.wikipedia}/api/rest_v1/page/summary/{urllib.parse.quote(wp.replace(' ', '_'))}") or {}
                    x["cover"] = game_img(wiki_free(wiki_original((summ.get("originalimage") or {}).get("source"))))
            except Exception:
                pass
        ts = [threading.Thread(target=cover, args=(x,), daemon=True) for x in merged if x["id"].startswith("wd:") and not x.get("cover")][:6]
        for t in ts:
            t.start()
        for t in ts:
            t.join(self.timeout + 2)
        return merged, failed == 3

    def _search_steam(self, q):
        d = self._get(f"{self.steam}/api/storesearch/?term={urllib.parse.quote(q)}&l=english&cc=US") or {}
        return [{"id": f"steam:{i['id']}", "title": i["name"], "year": None, "note": "On Steam", "cover": self.steam_cover(int(i["id"])), "pc": True, "also": []}
                for i in d.get("items") or [] if isinstance(i, dict) and i.get("id") and i.get("name") and i.get("type", "app") == "app"]

    def _search_gog(self, q):
        d = self._get(f"{self.gog_catalog}/v1/catalog?limit=10&query=like:{urllib.parse.quote(q)}&order=desc:score&productType=in:game,pack") or {}
        out = []
        for p in d.get("products") or []:
            if not isinstance(p, dict) or not p.get("id") or not p.get("title"):
                continue
            dev = (p.get("developers") or [None])[0]
            out.append({"id": f"gog:{p['id']}", "title": p["title"], "year": game_year(p.get("releaseDate")), "note": f"On GOG · {dev}" if dev else "On GOG",
                        "cover": game_img(p.get("coverVertical")), "pc": True, "also": []})
        return out

    def _search_wd(self, q):
        s = self._get(f"{self.wikidata}/w/api.php?action=wbsearchentities&search={urllib.parse.quote(q)}&language=en&type=item&limit=15&format=json") or {}
        found = [(x.get("id"), x.get("label"), x.get("description")) for x in s.get("search") or [] if isinstance(x, dict) and x.get("id")]
        ents = self._entities([f[0] for f in found])
        works = []
        for fid, _, _ in found:
            e = ents.get(fid)
            if not e:
                continue
            types = self._ids(e, "P31")
            if self.VIDEO_GAME in types:
                works.append(fid)
            elif self.EDITION in types and self._ids(e, "P629"):
                works.append(self._ids(e, "P629")[0])
        works = list(dict.fromkeys(works))
        ents.update(self._entities([w for w in works if w not in ents]))
        out = []
        for w in works:
            e = ents.get(w)
            if not e:
                continue
            label = self._label(e) or next((f[1] for f in found if f[0] == w), None)
            if not label:
                continue
            also = [f"steam:{int(s)}" for s in self._strs(e, "P1733") if str(s).isdigit()]
            out.append({"id": f"wd:{w}", "title": label, "year": self._first_year(e), "note": self._desc(e) or next((f[2] for f in found if f[0] == w), None),
                        "cover": self.steam_cover(int(also[0][6:])) if also else None, "pc": any(p in self.PC for p in self._ids(e, "P400")), "also": also})
        return out

    def details(self, gid: str) -> dict | None:
        """{id, title, year, kind, developer, description, cover, shots[]} or None."""
        kind, val = gid.split(":", 1)
        if kind == "steam":
            return self._steam(int(val), gid)
        if kind == "gog":
            return self._gog(val)
        if kind == "wd":
            return self._wd(val)
        return None

    def _steam(self, app: int, gid: str):
        d = (self._get(f"{self.steam}/api/appdetails?appids={app}&l=english") or {}).get(str(app)) or {}
        data = d.get("data") if d.get("success") else None
        if not isinstance(data, dict):
            return None
        short, about = game_text(data.get("short_description"), 600), game_text(data.get("about_the_game"), 1600)
        return {"id": gid, "title": data.get("name") or f"Steam app {app}", "year": game_year((data.get("release_date") or {}).get("date")),
                "kind": "Game on Steam", "developer": (data.get("developers") or [None])[0], "description": about if len(about) > len(short) + 40 else short,
                "cover": self.steam_cover(app), "shots": [s.get("path_full").split("?")[0] for s in (data.get("screenshots") or [])[:8] if s.get("path_full")]}

    def _gog(self, pid: str):
        d = self._get(f"{self.gog_api}/products/{pid}?expand=description,screenshots&locale=en-US") or {}
        if not d.get("title"):
            return None
        shots = [s["formatter_template_url"].replace("{formatter}", "ggvgl_2x").replace(".png", ".jpg") for s in (d.get("screenshots") or [])[:8]
                 if isinstance(s, dict) and s.get("formatter_template_url")]
        cover = None
        try:
            c = self._get(f"{self.gog_catalog}/v1/catalog?limit=10&query=like:{urllib.parse.quote(d['title'])}&productType=in:game,pack") or {}
            mine = next((p for p in c.get("products") or [] if str(p.get("id")) == pid), None)
            cover = game_img((mine or {}).get("coverVertical"))
        except Exception:
            pass
        desc = d.get("description") or {}
        return {"id": f"gog:{pid}", "title": d["title"], "year": game_year(d.get("release_date")), "kind": "Game on GOG", "developer": None,
                "description": game_text(desc.get("full") or desc.get("lead")), "cover": cover, "shots": shots}

    def _wd(self, q: str):
        e = self._entities([q], sitelinks=True).get(q)
        if not e:
            return None
        if self.VIDEO_GAME not in self._ids(e, "P31") and self._ids(e, "P629"):
            w = self._ids(e, "P629")[0]
            if w != q:
                return self._wd(w)
        out = {"id": f"wd:{q}", "title": self._label(e) or q, "year": self._first_year(e), "kind": self._desc(e), "developer": None,
               "description": None, "cover": None, "shots": []}
        dev = self._ids(e, "P178")
        if dev:
            out["developer"] = self._label(self._entities(dev[:1]).get(dev[0]) or {})
        steam = [int(s) for s in self._strs(e, "P1733") if str(s).isdigit()]
        if steam:
            s = self._steam(steam[0], out["id"])
            if s:
                s.update(id=out["id"], year=out["year"] or s["year"], kind=out["kind"] or s["kind"], developer=out["developer"] or s["developer"])
                return s
        wp = (((e.get("sitelinks") or {}).get("enwiki")) or {}).get("title")
        if not wp:
            return out
        page = urllib.parse.quote(wp.replace(" ", "_"))
        summ = self._get(f"{self.wikipedia}/api/rest_v1/page/summary/{page}") or {}
        out["cover"] = wiki_free(wiki_original(((summ.get("originalimage") or {}).get("source"))))
        ex = self._get(f"{self.wikipedia}/w/api.php?action=query&prop=extracts&exintro=1&explaintext=1&redirects=1&format=json&titles={urllib.parse.quote(wp)}") or {}
        text = next((p.get("extract") for p in ((ex.get("query") or {}).get("pages") or {}).values() if p.get("extract")), None)
        out["description"] = game_text(text or summ.get("extract"), 1600)
        media = self._get(f"{self.wikipedia}/api/rest_v1/page/media-list/{page}") or {}
        cover_name = (out["cover"] or "").rsplit("/", 1)[-1]
        for m in media.get("items") or []:
            if m.get("type") != "image":
                continue
            name = re.sub(r"^File:", "", m.get("title") or "")
            if name.replace(" ", "_") == urllib.parse.unquote(cover_name) or name.lower().endswith(".svg") or "logo" in name.lower():
                continue
            src = wiki_free(((m.get("srcset") or [{}])[-1]).get("src"))
            if src:
                out["shots"].append(wiki_original("https:" + src if src.startswith("//") else src))
            if len(out["shots"]) >= 6:
                break
        return out


class IgdbError(Exception):
    """kind: not_configured | invalid_credentials | unavailable (network, timeout, 5xx, 429, odd answer)."""

    def __init__(self, kind: str, message: str):
        super().__init__(message)
        self.kind = kind


class _NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):  # the token never follows a redirect
        return None


class IgdbClient:
    """v1.47 IGDB (api.igdb.com/v4) with a Twitch application's credentials (IGDB_CLIENT_ID, IGDB_CLIENT_SECRET).
    The secret goes only to Twitch's token endpoint; the app access token lives in this process's memory, is reused until shortly
    before it expires (or IGDB answers 401) and is never logged, stored or sent to a client. IGDB allows 4 requests a second:
    requests are spaced, a 429 / 5xx / network failure is retried once, every request has a timeout."""

    def __init__(self, client_id: str | None, secret: str | None, bases: dict | None = None, timeout: float = 10):
        b = bases or {}
        self.client_id, self._secret = (client_id or "").strip(), (secret or "").strip()
        self.api = b.get("igdb_api", "https://api.igdb.com/v4").rstrip("/")
        self.token_url = b.get("twitch_token", "https://id.twitch.tv/oauth2/token")
        self.timeout = timeout
        self._token: str | None = None
        self._expires = 0.0
        self._lock = threading.Lock()
        self._gap = threading.Lock()
        self._last = 0.0
        self._open = urllib.request.build_opener(_NoRedirect()).open
        self.requests = 0  # upstream IGDB calls (tests and the log check the cache with it)

    @property
    def configured(self) -> bool:
        return bool(self.client_id and self._secret)

    def _access(self, renew: bool = False) -> str:
        if not self.configured:
            raise IgdbError("not_configured", "IGDB_CLIENT_ID and IGDB_CLIENT_SECRET are not set")
        with self._lock:
            if not renew and self._token and time.time() < self._expires:
                return self._token
            self._token = None
            body = urllib.parse.urlencode({"client_id": self.client_id, "client_secret": self._secret, "grant_type": "client_credentials"}).encode()
            try:
                with self._open(urllib.request.Request(self.token_url, data=body, method="POST"), timeout=self.timeout) as r:
                    d = json.loads(r.read().decode("utf-8"))
            except urllib.error.HTTPError as e:
                if e.code in (400, 401, 403):
                    raise IgdbError("invalid_credentials", f"Twitch refused IGDB_CLIENT_ID / IGDB_CLIENT_SECRET ({e.code})") from None
                raise IgdbError("unavailable", f"Twitch sign-in answered {e.code}") from None
            except (urllib.error.URLError, TimeoutError, OSError, ValueError) as e:
                raise IgdbError("unavailable", f"Twitch sign-in unreachable ({type(e).__name__})") from None
            tok = d.get("access_token") if isinstance(d, dict) else None
            if not isinstance(tok, str) or not tok:
                raise IgdbError("unavailable", "Twitch sign-in returned no token")
            secs = d.get("expires_in")
            life = secs - 60 if isinstance(secs, (int, float)) and secs > 120 else 3600
            self._token, self._expires = tok, time.time() + life
            log.info("IGDB: app access token issued (valid for about %d h)", life // 3600)
            return tok

    def post(self, endpoint: str, query: str) -> list:
        tok = self._access()
        renewed = retried = False
        while True:
            with self._gap:  # 4 requests a second at most
                wait = self._last + 0.26 - time.time()
                if wait > 0:
                    time.sleep(wait)
                self._last = time.time()
            req = urllib.request.Request(f"{self.api}/{endpoint}", data=query.encode("utf-8"), method="POST",
                                         headers={"Client-ID": self.client_id, "Authorization": "Bearer " + tok, "Accept": "application/json",
                                                  "Content-Type": "text/plain", "User-Agent": "vnl-inbox/1 (VN Library Game Shelf; personal)"})
            self.requests += 1
            try:
                with self._open(req, timeout=self.timeout) as r:
                    d = json.loads(r.read().decode("utf-8"))
                if not isinstance(d, list):
                    raise IgdbError("unavailable", "IGDB returned an unreadable answer")
                return d
            except urllib.error.HTTPError as e:
                if e.code == 401 and not renewed:
                    renewed = True
                    tok = self._access(renew=True)
                    continue
                if (e.code == 429 or e.code >= 500) and not retried:
                    retried = True
                    time.sleep(1.0)
                    continue
                if e.code in (401, 403):
                    raise IgdbError("invalid_credentials", f"IGDB refused the credentials ({e.code})") from None
                raise IgdbError("unavailable", f"IGDB answered {e.code}") from None
            except (urllib.error.URLError, TimeoutError, OSError, ValueError) as e:
                if not retried:
                    retried = True
                    time.sleep(0.5)
                    continue
                raise IgdbError("unavailable", f"IGDB unreachable ({type(e).__name__})") from None


IGDB_IMG = "https://images.igdb.com/igdb/image/upload/"
IGDB_PAGE = "https://www.igdb.com/games/"
# IGDB game_type: 0 main game, 1 DLC, 2 expansion, 3 bundle, 4 standalone expansion, 5 mod, 6 episode, 7 season, 8 remake, 9 remaster,
# 10 expanded game, 11 port, 12 fork, 13 pack, 14 update. Editions of one release (Deluxe, Day One) have a version_parent.
IGDB_SKIP_TYPES = {1, 5, 6, 7, 13, 14}
IGDB_TYPE_LABEL = {2: "Expansion", 3: "Bundle", 4: "Standalone expansion", 8: "Remake", 9: "Remaster", 10: "Expanded edition", 11: "Port", 12: "Fork"}
IGDB_TYPE_RANK = {0: 0, 8: 1, 10: 2, 9: 2, 11: 2, 4: 3, 2: 4, 12: 4, 3: 5}
IGDB_PC_PLATFORMS = {6, 13, 14, 3}  # Windows PC, DOS, Mac, Linux
_IGDB_IMAGE_ID = re.compile(r"[a-z0-9]{2,40}")


def igdb_img(image_id, size: str) -> str | None:
    s = str(image_id or "")
    return f"{IGDB_IMG}t_{size}/{s}.jpg" if _IGDB_IMAGE_ID.fullmatch(s) else None


def igdb_text(q: str) -> str:
    """A search text Apicalypse can't misread: no quotes, backslashes, semicolons or control characters."""
    return re.sub(r'[\\";\x00-\x1f]+', " ", q or "").strip()[:100]


class IgdbCatalog:
    """v1.47 IGDB as Game Shelf's primary catalog (search and Details for the launcher and the Mini App alike)."""

    SEARCH_FIELDS = ("id,name,slug,url,first_release_date,game_type,version_parent,platforms.abbreviation,platforms.name,cover.image_id,"
                     "external_games.external_game_source,external_games.uid")
    DETAIL_FIELDS = ("id,name,slug,url,first_release_date,game_type,summary,storyline,platforms.abbreviation,platforms.name,cover.image_id,"
                     "screenshots.image_id,genres.name,involved_companies.developer,involved_companies.company.name,"
                     "external_games.external_game_source,external_games.uid")

    def __init__(self, client: IgdbClient):
        self.client = client

    @staticmethod
    def _year(g) -> int | None:
        t = g.get("first_release_date")
        if isinstance(t, (int, float)):
            y = time.gmtime(t).tm_year
            return y if 1950 < y < 2100 else None
        return None

    @staticmethod
    def _platforms(g) -> list[str]:
        out = []
        for p in g.get("platforms") or []:
            if isinstance(p, dict):
                n = p.get("abbreviation") or p.get("name")
                if isinstance(n, str) and n and n not in out:
                    out.append(n[:40])
        return out[:12]

    @staticmethod
    def _pc(g) -> bool:
        return any(isinstance(p, dict) and p.get("id") in IGDB_PC_PLATFORMS for p in g.get("platforms") or [])

    @staticmethod
    def _also(g) -> list[str]:
        out = []
        for e in g.get("external_games") or []:
            if not isinstance(e, dict):
                continue
            src, uid = e.get("external_game_source", e.get("category")), str(e.get("uid") or "")
            if src == 1 and uid.isdigit():
                out.append(f"steam:{int(uid)}")
            elif src == 5 and uid.isdigit():
                out.append(f"gog:{int(uid)}")
        return [x for x in dict.fromkeys(out) if game_id(x)][:8]

    @staticmethod
    def _url(g) -> str:
        u = g.get("url")
        if isinstance(u, str) and u.startswith(IGDB_PAGE) and len(u) < 200:
            return u
        slug = g.get("slug")
        return IGDB_PAGE + slug if isinstance(slug, str) and re.fullmatch(r"[a-z0-9-]{1,120}", slug) else f"https://www.igdb.com/g/{int(g['id']):x}"

    def _note(self, g) -> str | None:
        parts = [IGDB_TYPE_LABEL.get(g.get("game_type")), ", ".join(self._platforms(g)[:5]) or None]
        return " · ".join(p for p in parts if p) or None

    def search(self, query: str) -> list[dict]:
        q = igdb_text(game_base_title(query))
        # "Silent Hill 2 Remake": IGDB names the remake "Silent Hill 2"; the word only says which one to list first
        want = None
        m = re.fullmatch(r"(?i)(.+?)[\s:(\-]+(remake|remaster(?:ed)?)\)?", q)
        if m and len(m.group(1).strip()) >= 2:
            q, want = m.group(1).strip(), (8 if m.group(2).lower() == "remake" else 9)
        if len(q) < 2:
            return []
        rows = self.client.post("games", f'search "{q}"; fields {self.SEARCH_FIELDS}; where version_parent = null; limit 40;')
        out = []
        for g in rows:
            if not isinstance(g, dict) or not isinstance(g.get("id"), int) or not isinstance(g.get("name"), str):
                continue
            if g.get("game_type") in IGDB_SKIP_TYPES:
                continue
            if not (game_score(q, g["name"]) >= 30 or _gnorm(q) in _gnorm(g["name"])):
                continue
            out.append({"id": f"igdb:{g['id']}", "title": g["name"][:200], "year": self._year(g), "note": self._note(g),
                        "cover": igdb_img((g.get("cover") or {}).get("image_id"), "cover_big"), "pc": self._pc(g), "also": self._also(g),
                        "platforms": self._platforms(g), "url": self._url(g), "source": "IGDB",
                        "_rank": -1 if want is not None and g.get("game_type") == want else IGDB_TYPE_RANK.get(g.get("game_type"), 3)})
        # the exact title first; among equal titles the original game before its remake / remaster / port, then the oldest
        out.sort(key=lambda x: (-game_score(q, x["title"]), x["_rank"], x.get("year") or 9999))
        for x in out:
            x.pop("_rank", None)
        return out[:20]

    def details(self, igdb_id: int) -> dict | None:
        rows = self.client.post("games", f"fields {self.DETAIL_FIELDS}; where id = {int(igdb_id)}; limit 1;")
        g = next((r for r in rows if isinstance(r, dict) and r.get("id") == int(igdb_id)), None)
        if not g:
            return None
        texts = [game_text(g.get("summary"), 1600)]
        story = game_text(g.get("storyline"), 1600)
        if story and story[:80] not in texts[0]:
            texts.append(story)
        dev = next((c["company"]["name"] for c in g.get("involved_companies") or [] if isinstance(c, dict) and c.get("developer")
                    and isinstance((c.get("company") or {}).get("name"), str)), None)
        genres = [x["name"] for x in g.get("genres") or [] if isinstance(x, dict) and isinstance(x.get("name"), str)][:3]
        kind = " · ".join(p for p in [IGDB_TYPE_LABEL.get(g.get("game_type")), ", ".join(genres) or None] if p) or None
        shot_ids = [s.get("image_id") for s in g.get("screenshots") or [] if isinstance(s, dict)][:10]
        cover_id = (g.get("cover") or {}).get("image_id")
        return {"id": f"igdb:{g['id']}", "title": str(g.get("name") or f"IGDB game {igdb_id}")[:200], "year": self._year(g), "kind": kind,
                "developer": dev, "description": "\n\n".join(t for t in texts if t) or None, "platforms": self._platforms(g), "pc": self._pc(g),
                "cover": igdb_img(cover_id, "cover_big_2x"), "coverLarge": igdb_img(cover_id, "1080p"),
                "shots": [u for u in (igdb_img(s, "1080p") for s in shot_ids) if u],
                "thumbs": [u for u in (igdb_img(s, "screenshot_big") for s in shot_ids) if u],
                "also": self._also(g), "url": self._url(g), "source": "IGDB"}

    EXTERNAL_SOURCES = {"steam": 1, "gog": 5}

    def resolve_external(self, kind: str, uid: str) -> dict:
        """v1.50 the IGDB game a Steam app (or GOG product) is, from IGDB's explicit external_games mapping only (never by title).
        One game = "ok". Several: editions whose version_parent is another candidate are the same release, so they fold into it;
        anything still left over is "ambiguous" (the candidates are listed, none is chosen). No mapping = "none"."""
        src = self.EXTERNAL_SOURCES[kind]
        if not uid.isdigit():
            return {"status": "none", "igdb": None, "candidates": []}
        rows = self.client.post("external_games", f'fields game,uid,external_game_source; where external_game_source = {src} & uid = "{int(uid)}"; limit 20;')
        ids = sorted({r["game"] for r in rows if isinstance(r, dict) and isinstance(r.get("game"), int) and str(r.get("uid")) == str(int(uid))})
        if not ids:
            return {"status": "none", "igdb": None, "candidates": []}
        games = self.client.post("games", f"fields id,name,first_release_date,game_type,version_parent; where id = ({','.join(map(str, ids))}); limit 20;")
        games = [g for g in games if isinstance(g, dict) and g.get("id") in ids]
        known = {g["id"] for g in games}
        left = [g for g in games if (self._ids(g.get("version_parent")) or [None])[0] not in known]
        cands = [{"id": f"igdb:{g['id']}", "title": str(g.get("name") or "")[:200], "year": self._year(g)} for g in (left or games)]
        if len(left) == 1:
            return {"status": "ok", "igdb": f"igdb:{left[0]['id']}", "title": cands[0]["title"], "year": cands[0]["year"], "candidates": cands}
        if not games:
            return {"status": "none", "igdb": None, "candidates": []}
        return {"status": "ambiguous", "igdb": None, "candidates": cands}

    SERIES_FIELDS = ("id,name,slug,url,first_release_date,game_type,game_status.status,version_parent,parent_game,remakes,remasters,"
                     "expanded_games,ports,standalone_expansions,cover.image_id,platforms.abbreviation,platforms.name,"
                     "external_games.external_game_source,external_games.uid")
    SERIES_MAX = 200

    @staticmethod
    def _ids(v) -> list[int]:
        v = v if isinstance(v, list) else [v] if v is not None else []
        return [x if isinstance(x, int) else x.get("id") for x in v if isinstance(x, int) or (isinstance(x, dict) and isinstance(x.get("id"), int))]

    def series(self, igdb_id: int) -> dict | None:
        """v1.49 the game's series: the members of its IGDB collections (Silent Hill: collection 63) plus the games IGDB links to it
        explicitly (parent_game, remakes, remasters, expanded_games, ports, standalone_expansions, and the same links of its parent).
        Every card says what it is: "Remake" of which game and year, "Original" when a listed remake / remaster / port points at it.
        Nothing is matched by title. None = IGDB doesn't know the id; "games": [] = no other titles (a standalone game)."""
        gid = int(igdb_id)
        rows = self.client.post("games", f"fields {self.SERIES_FIELDS},collections.name; where id = {gid}; limit 1;")
        g = next((r for r in rows if isinstance(r, dict) and r.get("id") == gid), None)
        if not g:
            return None
        cols = [c for c in g.get("collections") or [] if isinstance(c, dict) and isinstance(c.get("id"), int)][:3]
        found: dict[int, dict] = {gid: g}
        if cols:
            ids = ",".join(str(c["id"]) for c in cols)
            for r in self.client.post("games", f"fields {self.SERIES_FIELDS}; where collections = ({ids}) & version_parent = null; "
                                               f"sort first_release_date asc; limit {self.SERIES_MAX};"):
                if isinstance(r, dict) and isinstance(r.get("id"), int):
                    found.setdefault(r["id"], r)
        # explicit links of the game (and of its parent: a remake's siblings), fetched when the collection didn't list them
        linked = {i for f in IGDB_RELATION_FIELDS for i in self._ids(g.get(f))}
        parent = self._ids(g.get("parent_game"))
        missing = [i for i in linked if i not in found]
        if missing:
            for r in self.client.post("games", f"fields {self.SERIES_FIELDS}; where id = ({','.join(map(str, sorted(missing)[:50]))}); limit 50;"):
                if isinstance(r, dict) and isinstance(r.get("id"), int):
                    found.setdefault(r["id"], r)
        if parent and parent[0] in found:
            sib = [i for f in IGDB_RELATION_FIELDS[1:] for i in self._ids(found[parent[0]].get(f)) if i not in found]
            if sib:
                for r in self.client.post("games", f"fields {self.SERIES_FIELDS}; where id = ({','.join(map(str, sorted(sib)[:50]))}); limit 50;"):
                    if isinstance(r, dict) and isinstance(r.get("id"), int):
                        found.setdefault(r["id"], r)

        def status(r) -> str | None:
            st = (r.get("game_status") or {}).get("status") if isinstance(r.get("game_status"), dict) else None
            return st.strip().lower() if isinstance(st, str) else None

        def kept(r) -> bool:
            if r["id"] == gid:
                return True
            return (r.get("game_type", 0) in IGDB_SERIES_TYPES and r.get("version_parent") is None
                    and status(r) not in IGDB_SERIES_DROP_STATUS and isinstance(r.get("name"), str))

        keep = {i: r for i, r in found.items() if kept(r)}
        # parents named on remake / remaster / port cards, when the parent itself isn't listed
        pids = {self._ids(r.get("parent_game"))[0] for r in keep.values() if self._ids(r.get("parent_game"))}
        names = {i: (r.get("name"), self._year(r)) for i, r in found.items() if isinstance(r.get("name"), str)}
        need = sorted(p for p in pids if p not in names)
        if need:
            for r in self.client.post("games", f"fields id,name,first_release_date; where id = ({','.join(map(str, need[:50]))}); limit 50;"):
                if isinstance(r, dict) and isinstance(r.get("id"), int) and isinstance(r.get("name"), str):
                    names[r["id"]] = (r["name"], self._year(r))
        now = time.time()
        out = []
        for i, r in keep.items():
            t = r.get("game_type", 0)
            of = None
            if t != 0 and (p := self._ids(r.get("parent_game"))) and p[0] in names:
                of = {"id": f"igdb:{p[0]}", "title": str(names[p[0]][0])[:200], "year": names[p[0]][1]}
            derived = [x for f in ("remakes", "remasters", "expanded_games", "ports") for x in self._ids(r.get(f)) if x in keep]
            label = IGDB_SERIES_LABEL.get(t) or ("Original" if derived else None)
            st = status(r)
            rel = r.get("first_release_date")
            upcoming = not isinstance(rel, (int, float)) or rel > now
            out.append({"id": f"igdb:{i}", "title": str(r.get("name") or f"IGDB game {i}")[:200], "year": self._year(r), "label": label, "of": of,
                        "status": "upcoming" if upcoming and st in (None, "alpha", "beta") else st or "released",
                        "cover": igdb_img((r.get("cover") or {}).get("image_id"), "cover_big"), "pc": self._pc(r),
                        "platforms": self._platforms(r)[:6], "also": self._also(r), "url": self._url(r), "current": i == gid,
                        "_t": t, "_d": rel if isinstance(rel, (int, float)) else float("inf")})
        out.sort(key=lambda x: (x["_d"], IGDB_TYPE_RANK.get(x["_t"], 3), x["title"].lower(), x["id"]))
        for x in out:
            x.pop("_t"); x.pop("_d")
        if len(out) < 2:
            out = []
        name = " / ".join(str(c.get("name")) for c in cols if isinstance(c.get("name"), str))[:120] or None
        return {"id": f"igdb:{gid}", "series": {"name": name or (out[0]["title"] if out else None), "collections": [c["id"] for c in cols]} if out else None,
                "games": out, "source": "IGDB"}


# v1.49 Series: which IGDB game types are separate titles of a series (main games, standalone expansions, remakes, remasters,
# expanded editions, ports, forks). DLC, expansions that need the base game, bundles (their games are listed on their own), mods,
# episodes, seasons, packs and updates are left out; so are retail editions (version_parent) and cancelled / rumored entries.
IGDB_SERIES_TYPES = {0, 4, 8, 9, 10, 11, 12}
IGDB_SERIES_LABEL = {4: "Standalone expansion", 8: "Remake", 9: "Remaster", 10: "Expanded edition", 11: "Port", 12: "Fork"}
IGDB_SERIES_DROP_STATUS = {"cancelled", "rumored"}
IGDB_RELATION_FIELDS = ("parent_game", "remakes", "remasters", "expanded_games", "ports", "standalone_expansions")


def wiki_free(u: str | None) -> str | None:
    """v1.47 English Wikipedia's own uploads (/wikipedia/en/) are non-free (fair use for the article only): never imported.
    Wikimedia Commons files are free and stay usable."""
    return u if u and "/wikipedia/en/" not in u else None


def wiki_original(u: str | None) -> str | None:
    if not u:
        return None
    u = u.split("?")[0]
    t = u.find("/thumb/")
    if t > 0 and u.rfind("/") > t + 7:
        u = u[:t].replace("//thumb.wikimedia.org", "//upload.wikimedia.org") + "/" + u[t + 7: u.rfind("/")]
    return u


class GameOps:
    """Game Shelf's phone operations and Want to play snapshot, in the same SQLite file as the VN queue (own tables, same
    change sequence). state: pending | cancelled (undone on the phone first) | applied | present (already there) | absent (not there)
    | failed (the PC couldn't apply it; the note says why)."""

    def __init__(self, store: Store):
        self.store, self.db = store, store.db
        with store._lock:
            self.db.executescript("""
                CREATE TABLE IF NOT EXISTS game_ops (
                    id INTEGER PRIMARY KEY AUTOINCREMENT, action TEXT NOT NULL, game_id TEXT NOT NULL, title TEXT, info TEXT,
                    state TEXT NOT NULL DEFAULT 'pending', note TEXT, created_utc TEXT NOT NULL, done_utc TEXT, done_seq INTEGER);
                CREATE INDEX IF NOT EXISTS game_ops_id ON game_ops(game_id);
                CREATE INDEX IF NOT EXISTS game_ops_state ON game_ops(state);
                CREATE TABLE IF NOT EXISTS game_want (
                    id INTEGER PRIMARY KEY CHECK (id = 1), items TEXT NOT NULL, count INTEGER NOT NULL, generated_utc TEXT, received_utc TEXT NOT NULL, seq INTEGER);
                CREATE TABLE IF NOT EXISTS catalog_cache (k TEXT PRIMARY KEY, v TEXT NOT NULL, t REAL NOT NULL);
            """)
            # v1.47 the launcher's matched library games (catalog ids only), so the phone never adds a game the PC already has
            if "library" not in [r[1] for r in self.db.execute("PRAGMA table_info(game_want)")]:
                self.db.execute("ALTER TABLE game_want ADD COLUMN library TEXT")

    def snapshot(self) -> tuple[int, dict, dict | None]:
        r = self.db.execute("SELECT items, COALESCE(seq,0), generated_utc, received_utc FROM game_want WHERE id=1").fetchone()
        if not r:
            return -1, {}, None
        items = json.loads(r[0])
        return r[1], {i["gameId"]: i for i in items}, {"generatedUtc": r[2], "receivedUtc": r[3], "items": items}

    def library(self) -> list[dict]:
        """v1.47 [{gameId, also[], title, year}] of the launcher's matched library games (empty before a 1.47 launcher sends it)."""
        r = self.db.execute("SELECT library FROM game_want WHERE id=1").fetchone()
        try:
            return json.loads(r[0]) if r and r[0] else []
        except ValueError:
            return []

    def put_want(self, items: list[dict], generated: str | None, library: list[dict] | None = None) -> bool:
        with self.store._lock:
            old = self.db.execute("SELECT generated_utc FROM game_want WHERE id=1").fetchone()
            if old and old[0] and generated and generated < old[0]:
                return False
            self.db.execute("BEGIN IMMEDIATE")
            try:
                seq = self.store._bump()
                if library is None:  # a launcher before 1.47: the library list it never sent stays as it was
                    r = self.db.execute("SELECT library FROM game_want WHERE id=1").fetchone()
                    lib = r[0] if r else None
                else:
                    lib = json.dumps(library, ensure_ascii=False)
                self.db.execute("INSERT OR REPLACE INTO game_want(id,items,count,generated_utc,received_utc,seq,library) VALUES(1,?,?,?,?,?,?)",
                                (json.dumps(items, ensure_ascii=False), len(items), generated, now_utc(), seq, lib))
                self.db.execute("COMMIT")
                return True
            except Exception:
                self.db.execute("ROLLBACK")
                raise

    def membership(self, gid: str, snap_seq=None, snap=None) -> dict:
        if snap is None:
            snap_seq, snap, _ = self.snapshot()
        saved = gid in snap
        done = self.db.execute("SELECT action, state, COALESCE(done_seq,0) FROM game_ops WHERE game_id=? AND state IN ('applied','present','absent') "
                               "ORDER BY COALESCE(done_seq,0) DESC, id DESC LIMIT 1", (gid,)).fetchone()
        if done and done[2] > snap_seq:
            saved = done[0] == "add"
        pend = self.db.execute("SELECT id, action, created_utc, note FROM game_ops WHERE game_id=? AND state='pending' ORDER BY id DESC LIMIT 1", (gid,)).fetchone()
        failed = self.db.execute("SELECT id, note FROM game_ops WHERE game_id=? AND state='failed' AND COALESCE(done_seq,0) > ? ORDER BY id DESC LIMIT 1",
                                 (gid, snap_seq)).fetchone()
        if pend:
            status = "removing" if pend[1] == "remove" else ("saved" if saved else "adding")
        elif failed and not saved:
            status = "attention"
        else:
            status = "saved" if saved else "none"
        s = snap.get(gid) or {}
        return {"status": status, "saved": status == "saved", "installed": bool(s.get("installed")) if saved else False,
                "op": {"id": pend[0], "action": pend[1], "createdUtc": pend[2]} if pend else None, "note": failed[1] if failed and not pend else None}

    def states(self, ids) -> dict:
        with self.store._lock:
            snap_seq, snap, _ = self.snapshot()
            return {g: self.membership(g, snap_seq, snap) for g in ids}

    def op(self, action: str, gid: str, title: str | None, info: dict | None, op_id: str | None) -> dict:
        """The phone's add / remove (Undo is the opposite action). One transaction; a repeated opId gets the first answer."""
        with self.store._lock:
            self.db.execute("BEGIN IMMEDIATE")
            try:
                if op_id:
                    r = self.db.execute("SELECT response FROM requests WHERE op_id=?", ("g-" + op_id,)).fetchone()
                    if r:
                        self.db.execute("ROLLBACK")
                        return {**json.loads(r[0]), "repeat": True}
                m = self.membership(gid)
                pend = m["op"]
                if pend and pend["action"] != action:  # Undo: the opposite change was still waiting for the PC
                    self.db.execute("UPDATE game_ops SET state='cancelled', done_utc=?, done_seq=? WHERE id=? AND state='pending'",
                                    (now_utc(), self.store._bump(), pend["id"]))
                    out = {"result": "undone"}
                elif pend:
                    out = {"result": "waiting", "opId": pend["id"]}
                elif action == "add" and m["status"] == "saved":
                    out = {"result": "saved"}
                elif action == "remove" and m["status"] != "saved":
                    out = {"result": "none"}
                else:
                    cur = self.db.execute("INSERT INTO game_ops(action,game_id,title,info,state,created_utc) VALUES(?,?,?,?,'pending',?)",
                                          (action, gid, title, json.dumps(info, ensure_ascii=False) if info else None, now_utc()))
                    self.store._bump()
                    out = {"result": "queued", "opId": cur.lastrowid}
                if op_id:
                    self.db.execute("INSERT INTO requests(op_id,response,created_utc) VALUES(?,?,?)", ("g-" + op_id, json.dumps(out), now_utc()))
                self.db.execute("COMMIT")
                return out
            except Exception:
                self.db.execute("ROLLBACK")
                raise

    def pending(self) -> list[dict]:
        rows = self.db.execute("SELECT id, action, game_id, title, info, created_utc FROM game_ops WHERE state='pending' ORDER BY id").fetchall()
        return [{"id": r[0], "action": r[1], "gameId": r[2], "title": r[3], "info": json.loads(r[4]) if r[4] else {}, "createdUtc": r[5]} for r in rows]

    def ack(self, op_id: int, result: str, note: str | None) -> tuple[bool, bool]:
        """(found, changed). Idempotent: a repeated ack of a finished operation changes nothing."""
        with self.store._lock:
            r = self.db.execute("SELECT state FROM game_ops WHERE id=?", (op_id,)).fetchone()
            if not r:
                return False, False
            if r[0] != "pending":
                return True, False
            self.db.execute("BEGIN IMMEDIATE")
            try:
                self.db.execute("UPDATE game_ops SET state=?, note=?, done_utc=?, done_seq=? WHERE id=? AND state='pending'",
                                (result, (note or "")[:300] or None, now_utc(), self.store._bump(), op_id))
                self.db.execute("COMMIT")
                return True, True
            except Exception:
                self.db.execute("ROLLBACK")
                raise

    def history(self, limit: int = 60) -> list[dict]:
        rows = self.db.execute("SELECT id, action, game_id, title, info, state, note, created_utc, done_utc FROM game_ops ORDER BY id DESC LIMIT ?", (limit,)).fetchall()
        return [{"id": r[0], "action": r[1], "gameId": r[2], "title": r[3], "info": json.loads(r[4]) if r[4] else {}, "state": r[5], "note": r[6],
                 "createdUtc": r[7], "doneUtc": r[8]} for r in rows]

    def waiting(self) -> int:
        return self.db.execute("SELECT COUNT(*) FROM game_ops WHERE state='pending'").fetchone()[0] or 0


GAME_WANT_FIELDS = ("gameId", "title", "year", "coverUrl", "note", "installed", "addedUtc")


def clean_game_snapshot(body: dict) -> tuple[list[dict], str | None]:
    """The launcher's Want to play snapshot: catalog id, title, year, cover address, a short note, installed or not, saved date.
    Nothing else is kept (no paths, no launch settings)."""
    raw = body.get("items")
    if not isinstance(raw, list) or len(raw) > 10000:
        raise ValueError("items must be a list (at most 10000)")
    out, seen = [], set()
    for x in raw:
        if not isinstance(x, dict):
            raise ValueError("every item must be an object")
        gid = game_id(x.get("gameId"))
        if not gid or gid in seen:
            continue
        seen.add(gid)
        y = x.get("year")
        out.append({"gameId": gid, "title": str(x.get("title") or gid)[:200], "year": y if isinstance(y, int) and 1950 < y < 2100 else None,
                    "coverUrl": game_img(x.get("coverUrl")), "note": str(x.get("note") or "")[:200] or None, "installed": bool(x.get("installed")),
                    "addedUtc": str(x.get("addedUtc") or "")[:40] or None})
    gen = body.get("generatedUtc")
    return out, (str(gen)[:40] if gen else None)


def clean_game_library(body: dict) -> list[dict] | None:
    """v1.47 the launcher's matched library games: catalog id, its other ids, title, year. None when the launcher sent no list."""
    raw = body.get("library")
    if raw is None:
        return None
    if not isinstance(raw, list) or len(raw) > 10000:
        raise ValueError("library must be a list (at most 10000)")
    out, seen = [], set()
    for x in raw:
        if not isinstance(x, dict):
            raise ValueError("every library game must be an object")
        gid = game_id(x.get("gameId"))
        also = [a for a in dict.fromkeys(game_id(v) for v in (x.get("also") or [])[:20] if isinstance(x.get("also"), list)) if a and a != gid]
        if not gid or gid in seen:
            continue
        seen.add(gid)
        y = x.get("year")
        out.append({"gameId": gid, "also": also, "title": str(x.get("title") or "")[:200] or None,
                    "year": y if isinstance(y, int) and 1950 < y < 2100 else None})
    return out


def same_game(t1, y1, t2, y2) -> bool:
    """One game under two catalog ids: the same title (editions left out) and the same known year. Without both years: never
    (Silent Hill 2 (2001) and its 2024 remake share a title)."""
    return bool(t1 and t2 and isinstance(y1, int) and y1 == y2 and _gnorm(game_base_title(t1)) == _gnorm(game_base_title(t2)))


class GamesApp:
    """The Game Shelf catalog and phone API: search and Details for the Mini App and the launcher (v1.47: IGDB first, the keyless
    sources when IGDB is off, down or has no match), add, remove, Want to play, queue, pulse."""

    CACHE_SECONDS = 3600
    SEARCH_TTL, DETAILS_TTL, FALLBACK_TTL = 12 * 3600, 7 * 86400, 600

    def __init__(self, ops: GameOps, catalog: GameCatalog | None, igdb: IgdbCatalog | None = None):
        self.ops, self.catalog, self.igdb = ops, catalog, igdb
        self._cache: dict[str, tuple[float, dict]] = {}
        self._lock = threading.Lock()
        self.igdb_state = "ok" if igdb and igdb.client.configured else "not_configured"

    def _cached(self, key, ttl=None):
        with self._lock:
            v = self._cache.get(key)
            return v[1] if v and time.time() - v[0] < (ttl or self.CACHE_SECONDS) else None

    def _put(self, key, v):
        with self._lock:
            if len(self._cache) > 400:
                self._cache.clear()
            self._cache[key] = (time.time(), v)

    # v1.47 catalog answers survive restarts (SQLite next to the queue), so reopening Details never asks IGDB again
    def _stored(self, key, ttl):
        v = self._cached(key, ttl)
        if v is not None:
            return v
        st = self.ops.store
        with st._lock:
            r = st.db.execute("SELECT v, t FROM catalog_cache WHERE k=?", (key,)).fetchone()
        if not r or time.time() - r[1] > ttl:
            return None
        try:
            v = json.loads(r[0])
        except ValueError:
            return None
        self._put(key, v)
        return v

    def _store(self, key, v):
        self._put(key, v)
        st = self.ops.store
        with st._lock:
            st.db.execute("INSERT OR REPLACE INTO catalog_cache(k,v,t) VALUES(?,?,?)", (key, json.dumps(v, ensure_ascii=False), time.time()))
            if st.db.execute("SELECT COUNT(*) FROM catalog_cache").fetchone()[0] > 3000:
                st.db.execute("DELETE FROM catalog_cache WHERE k IN (SELECT k FROM catalog_cache ORDER BY t LIMIT 500)")

    def _igdb_failed(self, e: IgdbError, what: str):
        if self.igdb_state != e.kind:
            log.warning("IGDB %s: %s (falling back to the keyless catalog)", what, e)
        self.igdb_state = e.kind

    def catalog_search(self, q: str) -> tuple[list[dict], str, str]:
        """(results, source "IGDB" | "fallback", igdb state ok | no_match | not_configured | invalid_credentials | unavailable)."""
        key = "s:" + _gnorm(q)
        if self.igdb and self.igdb.client.configured:
            hit = self._stored("igdb" + key, self.SEARCH_TTL)
            if hit is not None and hit:
                return hit, "IGDB", "ok"
            try:
                res = self.igdb.search(q) if hit is None else []
                self.igdb_state = "ok"
                if res:
                    self._store("igdb" + key, res)
                    return res, "IGDB", "ok"
                if hit is None:
                    self._store("igdb" + key, [])
                state = "no_match"
            except IgdbError as e:
                self._igdb_failed(e, "search")
                state = e.kind
        else:
            state = "not_configured"
        fb = self._cached("fb" + key, self.FALLBACK_TTL)
        if fb is None:
            if not self.catalog:
                raise IgdbError("unavailable", "no catalog")
            fb, down = self.catalog.search(q)
            if down:
                raise IgdbError("unavailable", "every keyless source failed")
            self._put("fb" + key, fb)
        return [{**x, "source": x.get("source") or "fallback"} for x in fb], "fallback", state

    def catalog_details(self, gid: str) -> dict | None:
        """One game's Details: cached (memory, then SQLite), else IGDB for igdb: ids, else the keyless source of the id."""
        if gid.startswith("igdb:"):
            d = self._stored("igdb:g:" + gid, self.DETAILS_TTL)
            if d is not None:
                return d
            if not (self.igdb and self.igdb.client.configured):
                raise IgdbError("not_configured", "IGDB is not set up on this service")
            try:
                d = self.igdb.details(int(gid[5:]))
                self.igdb_state = "ok"
            except IgdbError as e:
                self._igdb_failed(e, "details")
                raise
            if d is not None:
                self._store("igdb:g:" + gid, d)
            return d
        d = self._cached("game:" + gid)
        if d is not None:
            return d
        d = self.catalog.details(gid) if self.catalog else None
        if d is not None:
            d["cover"] = game_img(d.get("cover"))
            d["shots"] = [x for x in (game_img(u) for u in d.get("shots") or []) if x]
            d.setdefault("source", "Wikidata / Wikipedia" if gid.startswith("wd:") else "Steam" if gid.startswith("steam:") else "GOG")
            self._put("game:" + gid, d)
        return d

    def _known(self, gid: str) -> dict:
        return self._cached("igdb:g:" + gid, self.DETAILS_TTL) or self._cached("game:" + gid) or self._cached("hit:" + gid) or {}

    def resolve(self, gid: str, title=None, year=None, snap=None, lib=None) -> tuple[str, dict | None]:
        """(the id Want to play knows this game by, the matched library game or None). A game is the same when an id matches (its
        own or one of its other ids, e.g. a Steam app) or, failing that, the title and year match."""
        if snap is None:
            _, snap, _ = self.ops.snapshot()
        if lib is None:
            lib = self.ops.library()
        k = self._known(gid)
        title, year = title or k.get("title"), year if isinstance(year, int) else k.get("year")
        ids = {gid, *[a for a in k.get("also") or [] if game_id(a)]}
        for x in lib:
            if x["gameId"] in ids or ids & set(x.get("also") or []):
                return gid, x
        if gid in snap:
            return gid, None
        for sid in snap:
            if sid in ids:
                return sid, None
        for x in lib:
            if same_game(title, year, x.get("title"), x.get("year")):
                return gid, x
        for sid, s in snap.items():
            if same_game(title, year, s.get("title"), s.get("year")):
                return sid, None
        return gid, None

    def states(self, ids, hints: dict | None = None) -> dict:
        with self.ops.store._lock:
            snap_seq, snap, _ = self.ops.snapshot()
            lib = self.ops.library()
            out = {}
            for g in ids:
                h = (hints or {}).get(g) or {}
                key, in_lib = self.resolve(g, h.get("title"), h.get("year"), snap, lib)
                m = self.ops.membership(key, snap_seq, snap)
                if in_lib and m["status"] in ("none", "attention"):
                    m = {**m, "status": "library", "saved": False, "installed": True, "note": None}
                if in_lib:
                    m["library"] = in_lib.get("title") or True
                if key != g:
                    m["sameAs"] = key
                out[g] = m
            return out

    def search(self, q: str) -> tuple[int, dict]:
        q = re.sub(r"\s+", " ", q or "").strip()[:100]
        if len(q) < 2:
            return 400, {"error": "Type at least two letters."}
        if not self.catalog and not self.igdb:
            return 503, {"error": "The game catalog is off on this service."}
        try:
            results, source, state = self.catalog_search(q)
        except IgdbError:
            return 502, {"error": "The game catalog couldn't be reached. Try again in a moment."}
        except Exception as e:
            log.warning("Game catalog search failed: %s", type(e).__name__)
            return 502, {"error": "The game catalog couldn't be reached. Try again in a moment."}
        for r in results:
            self._put("hit:" + r["id"], r)
        st = self.states([r["id"] for r in results], {r["id"]: r for r in results})
        # the membership's note is the PC's failure note: it replaces the catalog's note only when that needs attention (before 1.47
        # it always did, so result rows lost their "Remake · PC, PS5" line)
        return 200, {"query": q, "source": source, "igdb": state, "seq": self.ops.store.seq(),
                     "results": [{**r, **st[r["id"]], "note": st[r["id"]]["note"] if st[r["id"]]["status"] == "attention" else r.get("note")} for r in results]}

    def details(self, raw: str) -> tuple[int, dict]:
        gid = game_id(raw)
        if not gid:
            return 400, {"error": "Not a game id."}
        d = None
        if gid.startswith("manual:"):
            _, snap, _ = self.ops.snapshot()
            s = snap.get(gid) or {}
            d = {"id": gid, "title": s.get("title") or "Game", "year": s.get("year"), "kind": "Added by you on the PC", "description": None,
                 "cover": s.get("coverUrl"), "shots": [], "source": "manual"}
        if d is None:
            try:
                d = self.catalog_details(gid)
            except IgdbError as e:
                # v1.47 a saved game stays usable: what the PC's snapshot (or the phone's own change) says about it
                if (saved := self._saved_card(gid)) is not None:
                    d = saved
                elif e.kind == "not_configured":
                    return 503, {"error": "IGDB isn't set up on this service yet, so this game's details can't be fetched."}
                else:
                    return 502, {"error": "The game catalog couldn't be reached. Try again in a moment."}
            except Exception as e:
                log.warning("Game catalog details failed: %s", type(e).__name__)
                return 502, {"error": "The game catalog couldn't be reached. Try again in a moment."}
            if d is None:
                return 404, {"error": "The catalog doesn't know this game any more."}
        return 200, {"game": d, **self.states([gid], {gid: d})[gid], "seq": self.ops.store.seq()}

    def _saved_card(self, gid: str) -> dict | None:
        _, snap, _ = self.ops.snapshot()
        s = snap.get(gid)
        lib = next((x for x in self.ops.library() if x["gameId"] == gid), None)
        r = self.ops.db.execute("SELECT title, info FROM game_ops WHERE game_id=? ORDER BY id DESC LIMIT 1", (gid,)).fetchone()
        if not (s or lib or r):
            return None
        info = json.loads(r[1]) if r and r[1] else {}
        return {"id": gid, "title": (s or {}).get("title") or (lib or {}).get("title") or (r[0] if r else None) or "Game",
                "year": (s or {}).get("year") or (lib or {}).get("year") or info.get("year"), "kind": (s or {}).get("note") or info.get("note"),
                "description": None, "cover": (s or {}).get("coverUrl") or info.get("cover"), "shots": [], "source": "saved", "offline": True}

    def catalog_series(self, gid: str) -> dict | None:
        """v1.49 cached like Details (memory, then SQLite, 7 days)."""
        d = self._stored("igdb:series:" + gid, self.DETAILS_TTL)
        if d is not None:
            return d
        if not (self.igdb and self.igdb.client.configured):
            raise IgdbError("not_configured", "IGDB is not set up on this service")
        try:
            d = self.igdb.series(int(gid[5:]))
            self.igdb_state = "ok"
        except IgdbError as e:
            self._igdb_failed(e, "series")
            raise
        if d is not None:
            self._store("igdb:series:" + gid, d)
        return d

    def resolve_route(self, raw: str) -> tuple[int, dict]:
        """v1.50 GET /v1/games/catalog/resolve?id=steam:<appid> (or gog:<id>): the IGDB game it is, by IGDB's external-game mapping.
        Cached like Details (memory, then SQLite, 7 days); errors are never cached."""
        gid = game_id(raw)
        if not gid:
            return 400, {"error": "Not a game id."}
        kind, uid = gid.split(":", 1)
        if kind == "igdb":
            return 200, {"id": gid, "status": "ok", "igdb": gid, "candidates": [], "source": "IGDB"}
        if kind not in IgdbCatalog.EXTERNAL_SOURCES:
            return 200, {"id": gid, "status": "none", "igdb": None, "candidates": [], "source": None}
        key = "igdb:ext:" + gid
        d = self._stored(key, self.DETAILS_TTL)
        if d is None:
            if not (self.igdb and self.igdb.client.configured):
                return 503, {"error": "IGDB isn't set up on this service yet, so this game can't be looked up."}
            try:
                d = self.igdb.resolve_external(kind, uid)
                self.igdb_state = "ok"
            except IgdbError as e:
                self._igdb_failed(e, "resolve")
                return (503 if e.kind == "not_configured" else 502), {"error": "The game catalog couldn't be reached. Try again in a moment."}
            except Exception as e:
                log.warning("Game catalog resolve failed: %s", type(e).__name__)
                return 502, {"error": "The game catalog couldn't be reached. Try again in a moment."}
            self._store(key, d)
        return 200, {"id": gid, **d, "source": "IGDB"}

    def series(self, raw: str) -> tuple[int, dict]:
        """v1.49 GET /v1/games/catalog/series?id=igdb:<n>. Other ids have no IGDB series: an empty answer, not an error."""
        gid = game_id(raw)
        if not gid:
            return 400, {"error": "Not a game id."}
        if not gid.startswith("igdb:"):
            return 200, {"id": gid, "series": None, "games": [], "source": None}
        try:
            d = self.catalog_series(gid)
        except IgdbError as e:
            if e.kind == "not_configured":
                return 503, {"error": "IGDB isn't set up on this service yet, so series can't be fetched."}
            return 502, {"error": "The game catalog couldn't be reached. Try again in a moment."}
        except Exception as e:
            log.warning("Game catalog series failed: %s", type(e).__name__)
            return 502, {"error": "The game catalog couldn't be reached. Try again in a moment."}
        if d is None:
            return 404, {"error": "The catalog doesn't know this game any more."}
        return 200, d

    def op(self, action: str, body: dict) -> tuple[int, dict]:
        gid = game_id(body.get("gameId"))
        if not gid:
            return 400, {"error": "Not a game id."}
        op_id = str(body.get("opId") or "")[:64] or None
        if op_id and not re.fullmatch(r"[A-Za-z0-9_-]{8,64}", op_id):
            return 400, {"error": "bad opId"}
        known = self._known(gid)
        y0 = body.get("year")
        key, in_lib = self.resolve(gid, known.get("title") or str(body.get("title") or "")[:200] or None, known.get("year") or (y0 if isinstance(y0, int) else None))
        if action == "add" and in_lib:
            log.info("Mini App: game add %s -> already in the library as %s", gid, in_lib.get("gameId"))
            return 200, {"result": "library", **self.states([gid])[gid], "seq": self.ops.store.seq()}
        _, snap, _ = self.ops.snapshot()
        s = snap.get(key) or {}
        title = s.get("title") or known.get("title") or str(body.get("title") or "")[:200] or None
        y = s.get("year") or known.get("year") or y0
        info = {k: v for k, v in {"year": y if isinstance(y, int) else None, "cover": game_img(s.get("coverUrl") or known.get("cover") or body.get("cover")),
                                  "note": known.get("note") or known.get("kind")}.items() if v}
        r = self.ops.op(action, key, title, info or None, op_id)
        log.info("Mini App: game %s %s%s -> %s%s", action, gid, f" (as {key})" if key != gid else "", r.get("result"), " (repeat)" if r.get("repeat") else "")
        return 200, {**r, **self.states([gid])[gid], "seq": self.ops.store.seq()}

    def want(self) -> tuple[int, dict]:
        """Want to play as last synced, with what happened since: confirmed changes applied, adds waiting shown as waiting,
        removals waiting left in with their state (so Undo stays one tap away)."""
        with self.ops.store._lock:
            snap_seq, snap, w = self.ops.snapshot()
            ids = list(snap) + [g for (g,) in self.ops.db.execute("SELECT DISTINCT game_id FROM game_ops") if g not in snap]
            mem = {g: self.ops.membership(g, snap_seq, snap) for g in ids}
            latest = {r[0]: (r[1], json.loads(r[2]) if r[2] else {}) for r in self.ops.db.execute(
                "SELECT game_id, title, info FROM game_ops WHERE id IN (SELECT MAX(id) FROM game_ops GROUP BY game_id)")}
        items = []
        for g in ids:
            m = mem[g]
            if m["status"] == "none":
                continue
            s = snap.get(g) or {}
            title, info = latest.get(g, (None, {}))
            items.append({"id": g, "title": s.get("title") or title or g, "year": s.get("year") or info.get("year"), "cover": s.get("coverUrl") or info.get("cover"),
                          "note": s.get("note") or info.get("note"), "addedUtc": s.get("addedUtc"), **m})
        return 200, {"synced": w is not None, "generatedUtc": (w or {}).get("generatedUtc"), "receivedUtc": (w or {}).get("receivedUtc"),
                     "items": items, "seq": self.ops.store.seq()}

    def queue(self) -> tuple[int, dict]:
        cleared = self.ops.store.cleared("games", "history")  # v1.58 Clear History hides finished operations up to then
        rows = [{"id": o["id"], "action": o["action"], "gameId": o["gameId"], "title": o["title"] or o["gameId"], "state": o["state"], "note": o["note"],
                 "year": o["info"].get("year"), "cover": o["info"].get("cover"), "createdUtc": o["createdUtc"], "doneUtc": o["doneUtc"]}
                for o in self.ops.history() if not (cleared and o["doneUtc"] and o["doneUtc"] <= cleared)]
        return 200, {"items": rows, "waiting": self.ops.waiting(), "seq": self.ops.store.seq(),
                     "pcSeen": self.ops.store.meta("games_client_utc")}

    def pulse(self, ids: str | None) -> tuple[int, dict]:
        gids = [g for g in dict.fromkeys(game_id(x) for x in (ids or "").split(",")) if g][:40]
        return 200, {"seq": self.ops.store.seq(), "waiting": self.ops.waiting(), "states": self.states(gids) if gids else {}}


WANT_FIELDS = ("vnId", "title", "released", "imageUrl", "imageSexual", "imageViolence", "addedUtc")


def clean_want_snapshot(body: dict) -> tuple[list[dict], str | None]:
    """The launcher's Want to read snapshot, keeping only the fields needed to browse it (anything else is dropped)."""
    raw = body.get("items")
    if not isinstance(raw, list) or len(raw) > 10000:
        raise ValueError("items must be a list (at most 10000)")
    out, seen = [], set()
    for x in raw:
        if not isinstance(x, dict):
            raise ValueError("every item must be an object")
        vid = str(x.get("vnId") or "").lower()
        if not _VID.fullmatch(vid) or vid in seen:
            continue
        seen.add(vid)
        img = x.get("imageUrl")
        img = img if isinstance(img, str) and img.startswith("https://") and len(img) < 500 else None

        def num(k):
            try:
                return max(0.0, min(2.0, float(x.get(k) or 0)))
            except (TypeError, ValueError):
                return 0.0
        out.append({"vnId": vid, "title": str(x.get("title") or vid)[:300], "released": str(x.get("released") or "")[:10] or None,
                    "imageUrl": img, "imageSexual": num("imageSexual"), "imageViolence": num("imageViolence"),
                    "addedUtc": str(x.get("addedUtc") or "")[:40] or None})
    gen = body.get("generatedUtc")
    return out, (str(gen)[:40] if gen else None)


WEBAPP_DIR = os.path.join(os.path.dirname(os.path.abspath(__file__)), "webapp")
WEBAPP_FILES = {"index.html": "text/html; charset=utf-8", "app.js": "text/javascript; charset=utf-8", "app.css": "text/css; charset=utf-8",
                "account.js": "text/javascript; charset=utf-8", "social.js": "text/javascript; charset=utf-8",
                "collections.js": "text/javascript; charset=utf-8"}  # v1.60 collections on the phone  # v1.57 Library and Account; v1.59 sharing, friends  # v1.57 Library and Account
WEBAPP_CSP = ("default-src 'self'; script-src 'self' https://telegram.org; style-src 'self' 'unsafe-inline'; img-src 'self' https://t.vndb.org https://shared.akamai.steamstatic.com https://cdn.akamai.steamstatic.com https://*.gog-statics.com https://upload.wikimedia.org https://images.igdb.com https://t.me data:; "
              "connect-src 'self'; base-uri 'none'; form-action 'none'; frame-ancestors 'self' https://web.telegram.org https://*.telegram.org")

# ---------------------------------------------------------------- v1.57 accounts (friends with libraries of their own)
#
# One deployed service, several people. Each account has its own SQLite file (queue, removals, Want to read / Want to play
# snapshots, game operations, library snapshot), so one account's requests can only ever open that account's file: the account
# comes from a verified credential (a launcher token, or Telegram's signed Mini App initData), never from an id in a request.
#
# The owner is the Telegram account in TELEGRAM_ALLOWED_USER_ID (unchanged). On the first start of this version the registry
# (accounts.sqlite3, next to the queue) is created and the EXISTING queue file is registered as the owner's, in place: nothing is
# copied, renamed or rewritten, and VNL_API_TOKEN keeps working as the owner's launcher token. Friends join only through an
# invitation the owner creates in the Mini App (single use, expiring, revocable); there is no open "first user becomes owner".
# A friend's launcher pairs with a short one-time code shown in their Mini App, which gives that PC a token of its own (stored
# here only as a SHA-256 hash). Rolling back to an older version ignores the registry and the friends' files: the owner's queue
# works as before, and the friends' data waits on the volume.

INVITE_HOURS = 72
PAIR_MINUTES = 10
PAIR_ALPHABET = "ABCDEFGHJKMNPQRSTVWXYZ23456789"  # no 0/O, 1/I/L, U
PAIR_FAIL_LIMIT = 12  # failed pairing attempts per client address per 10 minutes
_INVITE_RE = re.compile(r"[A-Za-z0-9_-]{16,64}")


def _sha(s: str) -> str:
    return hashlib.sha256(s.encode()).hexdigest()


def norm_pair_code(s: str | None) -> str:
    return re.sub(r"[\s-]", "", str(s or "")).upper()[:16]


def pair_code_display(code: str) -> str:
    return code[:4] + "-" + code[4:]


def pair_bundle(url: str, code: str) -> str:
    """The pairing code with the service address, for a launcher that doesn't know the address yet: "vnlpair1:" + base64url."""
    raw = json.dumps({"url": url.rstrip("/"), "code": code}, separators=(",", ":")).encode()
    return "vnlpair1:" + base64.urlsafe_b64encode(raw).decode().rstrip("=")


class Accounts:
    """The account registry (accounts.sqlite3). Thread-safe; every change is one transaction."""

    def __init__(self, data_dir: str, owner_db: str, owner_tg: int | None):
        self.dir = data_dir
        os.makedirs(os.path.join(data_dir, "accounts"), exist_ok=True)
        self.path = os.path.join(data_dir, "accounts.sqlite3")
        self._lock = threading.RLock()
        self.db = sqlite3.connect(self.path, check_same_thread=False, isolation_level=None)
        self.db.execute("PRAGMA journal_mode=WAL")
        self.db.execute("PRAGMA synchronous=FULL")
        self.db.executescript("""
            CREATE TABLE IF NOT EXISTS meta (k TEXT PRIMARY KEY, v TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS accounts (
                id INTEGER PRIMARY KEY AUTOINCREMENT, tg_user_id INTEGER UNIQUE, role TEXT NOT NULL, name TEXT,
                db_file TEXT NOT NULL, created_utc TEXT NOT NULL, disabled_utc TEXT);
            CREATE TABLE IF NOT EXISTS tokens (
                id INTEGER PRIMARY KEY AUTOINCREMENT, hash TEXT NOT NULL UNIQUE, account_id INTEGER NOT NULL, device TEXT,
                created_utc TEXT NOT NULL, last_used_utc TEXT, revoked_utc TEXT);
            CREATE TABLE IF NOT EXISTS invites (
                id INTEGER PRIMARY KEY AUTOINCREMENT, hash TEXT NOT NULL UNIQUE, created_by INTEGER NOT NULL, created_utc TEXT NOT NULL,
                expires_utc TEXT NOT NULL, used_by INTEGER, used_utc TEXT, revoked_utc TEXT, note TEXT);
            CREATE TABLE IF NOT EXISTS pairings (
                id INTEGER PRIMARY KEY AUTOINCREMENT, hash TEXT NOT NULL UNIQUE, account_id INTEGER NOT NULL, created_utc TEXT NOT NULL,
                expires_utc TEXT NOT NULL, used_utc TEXT, device TEXT);
        """)
        self._fails: dict[str, list[float]] = {}
        self._ensure_owner(owner_db, owner_tg)

    # -- the owner (migration from the single-account service)

    def _rel(self, path: str) -> str:
        a, d = os.path.abspath(path), os.path.abspath(self.dir)
        return os.path.relpath(a, d) if os.path.dirname(a) == d or a.startswith(d + os.sep) else a

    def _ensure_owner(self, owner_db: str, owner_tg: int | None) -> None:
        with self._lock:
            self.db.execute("BEGIN IMMEDIATE")
            try:
                row = self.db.execute("SELECT id, tg_user_id, db_file FROM accounts WHERE role='owner'").fetchone()
                if not row:
                    self.db.execute("INSERT INTO accounts(id, tg_user_id, role, name, db_file, created_utc) VALUES(1, ?, 'owner', 'Owner', ?, ?)",
                                    (owner_tg or None, self._rel(owner_db), now_utc()))
                    self.db.execute("INSERT OR REPLACE INTO meta(k,v) VALUES('migrated_utc', ?)", (now_utc(),))
                    log.info("Accounts: registry created; the existing queue is the owner's account (kept in place, nothing copied)")
                else:
                    if owner_tg and row[1] != owner_tg:
                        clash = self.db.execute("SELECT id FROM accounts WHERE tg_user_id=? AND id<>?", (owner_tg, row[0])).fetchone()
                        if clash:
                            log.error("Accounts: TELEGRAM_ALLOWED_USER_ID belongs to a friend's account; the owner's Telegram id was left as it was")
                        else:
                            self.db.execute("UPDATE accounts SET tg_user_id=? WHERE id=?", (owner_tg, row[0]))
                            log.warning("Accounts: the owner's Telegram id changed with TELEGRAM_ALLOWED_USER_ID")
                    if self._rel(owner_db) != row[2]:
                        self.db.execute("UPDATE accounts SET db_file=? WHERE id=?", (self._rel(owner_db), row[0]))
                self.db.execute("COMMIT")
            except Exception:
                self.db.execute("ROLLBACK")
                raise

    # -- lookups

    @staticmethod
    def _acct(r) -> dict | None:
        return None if not r else {"id": r[0], "tg": r[1], "role": r[2], "name": r[3], "dbFile": r[4], "createdUtc": r[5], "disabled": bool(r[6])}

    _COLS = "id, tg_user_id, role, name, db_file, created_utc, disabled_utc"

    def owner(self) -> dict:
        with self._lock:
            return self._acct(self.db.execute(f"SELECT {self._COLS} FROM accounts WHERE role='owner'").fetchone())

    def get(self, account_id: int) -> dict | None:
        with self._lock:
            return self._acct(self.db.execute(f"SELECT {self._COLS} FROM accounts WHERE id=?", (account_id,)).fetchone())

    def by_tg(self, uid: int | None) -> dict | None:
        """The active account of a Telegram user (a disabled one counts as none)."""
        if not uid:
            return None
        with self._lock:
            a = self._acct(self.db.execute(f"SELECT {self._COLS} FROM accounts WHERE tg_user_id=?", (int(uid),)).fetchone())
        return a if a and not a["disabled"] else None

    def by_token(self, token: str) -> dict | None:
        if not token or len(token) < 24:
            return None
        with self._lock:
            r = self.db.execute("SELECT id, account_id, last_used_utc FROM tokens WHERE hash=? AND revoked_utc IS NULL", (_sha(token),)).fetchone()
            if not r:
                return None
            a = self.get(r[1])
            if not a or a["disabled"]:
                return None
            if not r[2] or r[2][:15] != now_utc()[:15]:  # last use, at most every ~10 minutes
                self.db.execute("UPDATE tokens SET last_used_utc=? WHERE id=?", (now_utc(), r[0]))
            return a

    def token_id(self, token: str) -> int | None:
        """v1.60 the paired device a launcher token belongs to (its tokens row id)."""
        with self._lock:
            r = self.db.execute("SELECT id FROM tokens WHERE hash=? AND revoked_utc IS NULL", (_sha(token),)).fetchone()
        return r[0] if r else None

    def db_path(self, a: dict) -> str:
        f = a["dbFile"]
        return f if os.path.isabs(f) else os.path.join(self.dir, f)

    # -- invitations (owner only; the caller checks the role)

    def create_invite(self, by: int, hours: float = INVITE_HOURS, note: str | None = None) -> dict:
        code = secrets.token_urlsafe(18)
        exp = datetime.fromtimestamp(time.time() + max(0.1, min(hours, 24 * 14)) * 3600, timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")
        with self._lock:
            cur = self.db.execute("INSERT INTO invites(hash, created_by, created_utc, expires_utc, note) VALUES(?,?,?,?,?)",
                                  (_sha(code), by, now_utc(), exp, (note or "")[:80] or None))
        log.info("Accounts: invitation #%s created (expires %s)", cur.lastrowid, exp)
        return {"id": cur.lastrowid, "code": code, "expiresUtc": exp}

    def invites(self, limit: int = 30) -> list[dict]:
        with self._lock:
            rows = self.db.execute("SELECT i.id, i.created_utc, i.expires_utc, i.used_utc, i.revoked_utc, i.note, a.name FROM invites i "
                                   "LEFT JOIN accounts a ON a.id=i.used_by ORDER BY i.id DESC LIMIT ?", (limit,)).fetchall()
        now = now_utc()
        out = []
        for r in rows:
            state = "used" if r[3] else "revoked" if r[4] else "expired" if r[2] <= now else "open"
            out.append({"id": r[0], "createdUtc": r[1], "expiresUtc": r[2], "state": state, "usedUtc": r[3], "usedBy": r[6] if r[3] else None, "note": r[5]})
        return out

    def revoke_invite(self, invite_id: int) -> bool:
        with self._lock:
            n = self.db.execute("UPDATE invites SET revoked_utc=? WHERE id=? AND used_utc IS NULL AND revoked_utc IS NULL", (now_utc(), invite_id)).rowcount
        if n:
            log.info("Accounts: invitation #%s revoked", invite_id)
        return bool(n)

    def redeem(self, code: str, user: dict) -> tuple[str, dict | None]:
        """("created" | "member" | "invalid" | "expired" | "used" | "revoked" | "disabled", account). Single use: one transaction marks
        the invitation used and creates the account. A user who already has an account keeps it and the invitation stays unused."""
        uid = int(user["id"])
        if not _INVITE_RE.fullmatch(code or ""):
            return "invalid", None
        with self._lock:
            self.db.execute("BEGIN IMMEDIATE")
            try:
                have = self._acct(self.db.execute(f"SELECT {self._COLS} FROM accounts WHERE tg_user_id=?", (uid,)).fetchone())
                if have:
                    self.db.execute("ROLLBACK")
                    return ("disabled", None) if have["disabled"] else ("member", have)
                inv = self.db.execute("SELECT id, expires_utc, used_utc, revoked_utc FROM invites WHERE hash=?", (_sha(code),)).fetchone()
                why = "invalid" if not inv else "used" if inv[2] else "revoked" if inv[3] else "expired" if inv[1] <= now_utc() else None
                if why:
                    self.db.execute("ROLLBACK")
                    return why, None
                name = " ".join(x for x in [user.get("first_name"), user.get("last_name")] if x)[:60] or (user.get("username") or "Friend")[:60]
                cur = self.db.execute("INSERT INTO accounts(tg_user_id, role, name, db_file, created_utc) VALUES(?, 'member', ?, '', ?)", (uid, name, now_utc()))
                aid = cur.lastrowid
                self.db.execute("UPDATE accounts SET db_file=? WHERE id=?", (os.path.join("accounts", f"{aid}.sqlite3"), aid))
                self.db.execute("UPDATE invites SET used_by=?, used_utc=? WHERE id=?", (aid, now_utc(), inv[0]))
                self.db.execute("COMMIT")
            except Exception:
                self.db.execute("ROLLBACK")
                raise
        log.info("Accounts: invitation #%s accepted; account %s created", inv[0], aid)
        return "created", self.get(aid)

    def members(self) -> list[dict]:
        with self._lock:
            rows = self.db.execute("SELECT a.id, a.role, a.name, a.created_utc, a.disabled_utc, (SELECT COUNT(*) FROM tokens t WHERE t.account_id=a.id AND t.revoked_utc IS NULL) "
                                   "FROM accounts a ORDER BY a.id").fetchall()
        return [{"id": r[0], "role": r[1], "name": r[2], "createdUtc": r[3], "disabled": bool(r[4]), "devices": r[5]} for r in rows]

    def disable(self, account_id: int) -> bool:
        """Removes a friend's access (their data stays in their file); their launcher tokens stop working."""
        with self._lock:
            n = self.db.execute("UPDATE accounts SET disabled_utc=? WHERE id=? AND role<>'owner' AND disabled_utc IS NULL", (now_utc(), account_id)).rowcount
            if n:
                self.db.execute("UPDATE tokens SET revoked_utc=? WHERE account_id=? AND revoked_utc IS NULL", (now_utc(), account_id))
        if n:
            log.info("Accounts: account %s disabled", account_id)
        return bool(n)

    # -- pairing a launcher

    def new_pairing(self, account_id: int, minutes: float = PAIR_MINUTES) -> dict:
        code = "".join(secrets.choice(PAIR_ALPHABET) for _ in range(8))
        exp = datetime.fromtimestamp(time.time() + minutes * 60, timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")
        with self._lock:
            self.db.execute("BEGIN IMMEDIATE")
            try:  # a new code replaces the account's unused ones
                self.db.execute("UPDATE pairings SET expires_utc=? WHERE account_id=? AND used_utc IS NULL AND expires_utc>?", (now_utc(), account_id, now_utc()))
                self.db.execute("INSERT INTO pairings(hash, account_id, created_utc, expires_utc) VALUES(?,?,?,?)", (_sha(code), account_id, now_utc(), exp))
                self.db.execute("COMMIT")
            except Exception:
                self.db.execute("ROLLBACK")
                raise
        log.info("Accounts: pairing code made for account %s (expires %s)", account_id, exp)
        return {"code": code, "display": pair_code_display(code), "expiresUtc": exp}

    def throttled(self, client: str) -> bool:
        now = time.time()
        with self._lock:
            f = [t for t in self._fails.get(client, []) if now - t < 600]
            self._fails[client] = f
            return len(f) >= PAIR_FAIL_LIMIT

    def _failed(self, client: str) -> None:
        with self._lock:
            self._fails.setdefault(client, []).append(time.time())
            if len(self._fails) > 2000:
                self._fails = dict(list(self._fails.items())[-1000:])

    def pair(self, code: str, device: str | None, client: str) -> tuple[str, dict | None, str | None]:
        """("ok", account, token) or ("invalid" | "expired" | "used" | "throttled", None, None). The token is returned once and stored
        only as a hash. A code works once: a retried request after a lost answer needs a new code (the first token stays valid
        until the user revokes that device)."""
        if self.throttled(client):
            return "throttled", None, None
        c = norm_pair_code(code)
        if len(c) != 8 or any(ch not in PAIR_ALPHABET for ch in c):
            self._failed(client)
            return "invalid", None, None
        dev = re.sub(r"[\x00-\x1f]", "", str(device or "PC"))[:60] or "PC"
        token = secrets.token_urlsafe(32)
        with self._lock:
            self.db.execute("BEGIN IMMEDIATE")
            try:
                r = self.db.execute("SELECT id, account_id, expires_utc, used_utc FROM pairings WHERE hash=?", (_sha(c),)).fetchone()
                why = "invalid" if not r else "used" if r[3] else "expired" if r[2] <= now_utc() else None
                a = self.get(r[1]) if r and not why else None
                if not why and (not a or a["disabled"]):
                    why = "invalid"
                if why:
                    self.db.execute("ROLLBACK")
                    self._failed(client)
                    return why, None, None
                self.db.execute("UPDATE pairings SET used_utc=?, device=? WHERE id=?", (now_utc(), dev, r[0]))
                self.db.execute("INSERT INTO tokens(hash, account_id, device, created_utc) VALUES(?,?,?,?)", (_sha(token), a["id"], dev, now_utc()))
                self.db.execute("COMMIT")
            except Exception:
                self.db.execute("ROLLBACK")
                raise
        log.info("Accounts: a launcher (%s) paired with account %s", dev, a["id"])
        return "ok", a, token

    def devices(self, account_id: int) -> list[dict]:
        with self._lock:
            rows = self.db.execute("SELECT id, device, created_utc, last_used_utc FROM tokens WHERE account_id=? AND revoked_utc IS NULL ORDER BY id DESC",
                                   (account_id,)).fetchall()
        return [{"id": r[0], "device": r[1], "createdUtc": r[2], "lastUsedUtc": r[3]} for r in rows]

    def revoke_device(self, account_id: int, token_id: int) -> bool:
        with self._lock:
            n = self.db.execute("UPDATE tokens SET revoked_utc=? WHERE id=? AND account_id=? AND revoked_utc IS NULL", (now_utc(), token_id, account_id)).rowcount
        if n:
            log.info("Accounts: device %s of account %s revoked", token_id, account_id)
        return bool(n)


@dataclass
class AccountCtx:
    """One account's queue, Mini App and Game Shelf, all on that account's own SQLite file."""
    account: dict
    store: "Store"
    gops: "GameOps"
    games: "GamesApp"
    app: "MiniApp | None"
    bot: "Bot | None"


class Hub:
    """Account → its context, created on first use and kept. The owner's context uses the queue the service opened at start."""

    def __init__(self, accounts: Accounts, owner_store: "Store", cfg: dict, tg=None, vndb=None, app_url: str | None = None,
                 owner_app: "MiniApp | None" = None, catalog=None, igdb=None):
        self.accounts, self.owner_store, self.cfg, self.tg, self.vndb, self.app_url = accounts, owner_store, cfg, tg, vndb, app_url
        self.owner_app, self.catalog, self.igdb = owner_app, catalog, igdb
        self.show_explicit = bool(cfg.get("show_explicit_covers", False))
        self._ctx: dict[int, AccountCtx] = {}
        self._lock = threading.Lock()

    def ctx(self, a: dict) -> AccountCtx:
        with self._lock:
            c = self._ctx.get(a["id"])
            if c is None:
                store = self.owner_store if a["role"] == "owner" else Store(self.accounts.db_path(a), int(self.cfg.get("first_item_id") or 1001) or 1001)
                gops = GameOps(store)
                games = GamesApp(gops, self.catalog, self.igdb)
                app = self.owner_app if a["role"] == "owner" and self.owner_app is not None else (
                    MiniApp(store, self.vndb, int(a["tg"] or 0), self.show_explicit) if self.vndb is not None or self.owner_app is not None else None)
                bot = Bot(store, self.tg, int(a["tg"]), self.vndb, self.show_explicit, self.app_url) if self.tg is not None and a["tg"] else None
                c = self._ctx[a["id"]] = AccountCtx(a, store, gops, games, app, bot)
            else:
                c.account = a
            return c

    def owner_ctx(self) -> AccountCtx:
        return self.ctx(self.accounts.owner())


class Router:
    """v1.57 the Telegram updates of every account: each account's chat runs on its own queue (the same Bot as before). The
    getUpdates offset stays in the owner's queue file, as before. Someone without an account gets an answer only for an
    invitation link (/start inv_…): a button that opens the Mini App, where the invitation is checked with Telegram's signature."""

    def __init__(self, hub: Hub):
        self.hub = hub

    @staticmethod
    def _sender(upd: dict) -> tuple[int | None, dict | None, dict | None]:
        if upd.get("callback_query"):
            cq = upd["callback_query"]
            return (cq.get("from") or {}).get("id"), (cq.get("message") or {}).get("chat"), None
        m = upd.get("message") or upd.get("edited_message") or {}
        return (m.get("from") or {}).get("id"), m.get("chat"), m

    def handle(self, upd: dict) -> None:
        uid = int(upd.get("update_id", 0))
        owner_store = self.hub.owner_store
        try:
            sender, chat, msg = self._sender(upd)
            a = self.hub.accounts.by_tg(sender) if sender else None
            ctx = self.hub.ctx(a) if a else None
            sm = re.fullmatch(r"/start(?:@\w+)?\s+(sh|fr)_([A-Za-z0-9_-]{16,40})", ((msg or {}).get("text") or "").strip())
            if sm and chat and chat.get("type") == "private" and self.hub.tg is not None and self.hub.app_url:  # v1.59 a share or friend link
                share = sm.group(1) == "sh"
                self.hub.tg.send(chat["id"], "Someone shared something from VN Library with you." if share else "You got a friend request in VN Library.",
                                 [[{"text": "Open it" if share else "Open friend request",
                                    "web_app": {"url": self.hub.app_url + ("?share=" if share else "?friend=") + sm.group(2)}}]])
                log.info("update %s: %s link (opens the Mini App)", uid, "share" if share else "friend")
            elif ctx and ctx.bot:
                ctx.bot.handle(upd)
            elif msg and chat and chat.get("type") == "private" and self.hub.tg is not None:
                text = (msg.get("text") or "").strip()
                m = re.fullmatch(r"/start(?:@\w+)?\s+inv_([A-Za-z0-9_-]{16,64})", text)
                if m and self.hub.app_url:
                    self.hub.tg.send(chat["id"], "You're invited to VN Library: your own list, and adding titles to VN Library on your PC from here. "
                                                 "Open the app to accept.",
                                     [[{"text": "Accept invitation", "web_app": {"url": self.hub.app_url + "?invite=" + m.group(1)}}]])  # the query (Telegram uses the hash)
                    log.info("update %s: invitation link from a new account (opens the Mini App)", uid)
                elif sender:
                    log.info("update %s from an account without access ignored", uid)
        except Exception as e:  # never stall the poll loop (the content is not logged)
            log.warning("update %s failed (%s); skipped", uid, type(e).__name__)
        owner_store.skip_update(uid)  # the global offset (idempotent)


LIBRARY_COVER_HOSTS = ("https://t.vndb.org/",) + GAME_IMG_HOSTS


def clean_library_snapshot(body: dict) -> tuple[list[dict], list[dict], str | None]:
    """v1.57 the launcher's library for the Mini App: titles, ids, status, favourite, play time, last played and a public cover
    address (VNDB / store / IGDB CDNs only), plus collection names and members. Local paths, executables, saves and personal
    artwork never reach the service (anything not listed here is dropped)."""
    raw = body.get("items")
    if not isinstance(raw, list) or len(raw) > 20000:
        raise ValueError("items must be a list (at most 20000)")
    items, seen = [], set()
    for x in raw:
        if not isinstance(x, dict):
            raise ValueError("every item must be an object")
        iid = str(x.get("id") or "")[:64]
        if not re.fullmatch(r"[A-Za-z0-9_:.-]{1,64}", iid) or iid in seen:
            continue
        seen.add(iid)
        cover = x.get("coverUrl")
        cover = cover if isinstance(cover, str) and len(cover) < 500 and cover.startswith(LIBRARY_COVER_HOSTS) else None
        vid = str(x.get("vnId") or "").lower()
        gid = game_id(x.get("gameId")) if x.get("gameId") else None

        def num(k, hi):
            try:
                return max(0, min(hi, int(x.get(k) or 0)))
            except (TypeError, ValueError):
                return 0

        def frac(k):
            try:
                return max(0.0, min(2.0, float(x.get(k) or 0)))
            except (TypeError, ValueError):
                return 0.0
        ch = str(x.get("coverHash") or "").lower()  # v1.58 the cover the PC shows, uploaded as a small JPEG (PUT /v1/covers)
        items.append({"id": iid, "title": str(x.get("title") or iid)[:300], "shelf": "games" if x.get("shelf") == "games" else "vn",
                      "coverHash": ch if _COVER_HASH.fullmatch(ch) else None,
                      "vnId": vid if _VID.fullmatch(vid) else None, "gameId": gid, "edition": str(x.get("edition") or "")[:60] or None,
                      "status": str(x.get("status") or "")[:30] or None, "favorite": bool(x.get("favorite")),
                      "playMinutes": num("playMinutes", 10_000_000), "lastPlayedUtc": str(x.get("lastPlayedUtc") or "")[:40] or None,
                      "year": num("year", 3000) or None, "coverUrl": cover, "coverSexual": frac("coverSexual"), "coverViolence": frac("coverViolence"),
                      # v1.58.1 a title without VNDB data (an installed demo): its Steam app, demo flag and the full game Steam names for it
                      "steamAppId": num("steamAppId", 99_999_999) or None, "demo": bool(x.get("demo")),
                      "baseSteamAppId": (num("baseSteamAppId", 99_999_999) or None) if x.get("demo") else None,
                      "notInstalled": bool(x.get("notInstalled"))})  # v1.59 in Library without a copy on the PC
    cols = []
    rawc = body.get("collections") or []
    if not isinstance(rawc, list) or len(rawc) > 500:
        raise ValueError("collections must be a list (at most 500)")
    for c in rawc:
        if not isinstance(c, dict):
            continue
        ids = [str(i)[:64] for i in (c.get("ids") or []) if str(i)[:64] in seen][:20000]
        rev = str(c.get("rev") or "")
        cols.append({"id": str(c.get("id") or "")[:64], "name": str(c.get("name") or "Collection")[:120], "shelf": "games" if c.get("shelf") == "games" else "vn",
                     "ids": ids, "smart": bool(c.get("smart")), "rev": rev if re.fullmatch(r"[0-9a-f]{8,40}", rev) else None})  # v1.60 the PC's revision
    gen = body.get("generatedUtc")
    return items, cols, (str(gen)[:40] if gen else None)


# ---------------------------------------------------------------- v1.58.1 Steam store details for synced titles without VNDB data
# A library title can be a Steam app VNDB knows nothing about (an installed demo). Its Details read the store: the app's own page, and for
# a demo whose page is empty, the full game Steam names for it (the store's "fullgame", else the parent the launcher read from Steam's
# appinfo and synced as baseSteamAppId) — never a title match. Public data, so one cache serves every account. Price is never read.
STEAM_SHOT_HOSTS = ("https://shared.akamai.steamstatic.com/", "https://cdn.akamai.steamstatic.com/")  # what the Mini App's CSP allows
STEAM_PAGE_HOSTS = ("store.steampowered.com", "steamcommunity.com", "steamstore-a.akamaihd.net")


def steam_news_url(url: str | None, app: int) -> str:
    """A Steam-hosted news page as is; an external post becomes the game's news hub (the Mini App opens Steam pages only)."""
    try:
        u = urllib.parse.urlparse(url or "")
        if u.scheme == "https" and u.hostname in STEAM_PAGE_HOSTS:
            return url
    except ValueError:
        pass
    return f"https://store.steampowered.com/news/app/{app}"


def steam_release_line(own: dict | None, base: dict | None, is_demo: bool) -> str | None:
    def when(r):
        return (r or {}).get("date", "").replace(",", "").strip() or None
    o, b = (own or {}).get("release_date"), (base or {}).get("release_date")
    parts = []
    if when(o):
        if is_demo:
            parts.append(("Demo coming " if o.get("coming_soon") else "Demo out ") + when(o))
        else:
            parts.append(("Coming " if o.get("coming_soon") else "Released ") + when(o))
    if when(b) and when(b) != when(o):
        parts.append(("full game coming " if b.get("coming_soon") else "full game released ") + when(b) if parts else ("Coming " if b.get("coming_soon") else "Released ") + when(b))
    return " · ".join(parts) or None


def steam_merge(app: int, own: dict | None, base_id: int | None, base: dict | None, news: dict | None) -> dict:
    """The Mini App's view of one Steam app (pure; tests use the recorded answers for 5167480 / 4818880)."""
    def text(d):
        if not d:
            return None
        s, a = game_text(d.get("short_description"), 600), game_text(d.get("about_the_game"), 2400)
        t = a if len(a) > len(s) + 40 else s
        return t or None

    def shots(d):
        out = []
        for s in (d or {}).get("screenshots") or []:
            full, th = s.get("path_full") or "", s.get("path_thumbnail") or ""
            if not full.startswith(STEAM_SHOT_HOSTS):
                continue
            m = re.search(r"\.(\d{3,4})x(\d{3,4})\.jpg", full)
            w, hh = (int(m.group(1)), int(m.group(2))) if m else (1920, 1080)
            mt = re.search(r"\.(\d{3,4})x(\d{3,4})\.jpg", th)
            out.append({"url": full, "thumb": th if th.startswith(STEAM_SHOT_HOSTS) else full, "w": w, "h": hh,
                        "tw": int(mt.group(1)) if mt else 600, "th": int(mt.group(2)) if mt else 338})
            if len(out) >= 16:
                break
        return out

    def trailer(d, page):
        ms = (d or {}).get("movies") or []
        m = next((x for x in ms if x.get("highlight")), ms[0] if ms else None)
        if not m:
            return None
        th = m.get("thumbnail") or ""
        return {"name": str(m.get("name") or "Trailer")[:120], "url": f"https://store.steampowered.com/app/{page}/", "thumb": th if th.startswith(STEAM_SHOT_HOSTS) else None}

    is_demo = (own or {}).get("type") == "demo"
    use_base = base is not None and base_id and base_id != app
    desc, from_base = text(own), False
    if not desc and use_base and (desc := text(base)):
        from_base = True
    sh = shots(own)
    shots_base = False
    if not sh and use_base and (sh := shots(base)):
        shots_base = True
    page = base_id if use_base else app
    tr = trailer(own, app) or (trailer(base, base_id) if use_base else None)
    items = []
    for n in ((news or {}).get("appnews") or {}).get("newsitems") or []:
        if not n.get("title"):
            continue
        items.append({"title": str(n["title"])[:200], "url": steam_news_url(n.get("url"), page),
                      "date": datetime.fromtimestamp(int(n.get("date") or 0), timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")})
        if len(items) >= 5:
            break
    devs = (own or {}).get("developers") or (base or {}).get("developers") or []
    return {"appId": app, "demo": is_demo, "name": (own or {}).get("name"), "baseAppId": base_id if use_base else None,
            "baseName": (base or {}).get("name") if use_base else None, "description": desc, "descriptionFromBase": from_base,
            "screenshots": sh, "screenshotsFromBase": shots_base, "releaseLine": steam_release_line(own, base if use_base else None, is_demo),
            "developer": str(devs[0])[:120] if devs else None, "trailer": tr, "news": items,
            "storeUrl": f"https://store.steampowered.com/app/{page}/", "newsUrl": f"https://store.steampowered.com/news/app/{page}"}


class SteamStore:
    """appdetails + news through a small cache (a day while the game is coming, a week otherwise; the last answer when Steam fails)."""

    def __init__(self, store_base: str = "https://store.steampowered.com", api_base: str = "https://api.steampowered.com"):
        self.store_base, self.api_base = store_base.rstrip("/"), api_base.rstrip("/")
        self._cache: dict[tuple, tuple[float, dict]] = {}
        self._lock = threading.Lock()
        self.requests = 0

    def _get(self, url: str) -> dict | None:
        self.requests += 1
        req = urllib.request.Request(url, headers={"User-Agent": USER_AGENT, "Accept": "application/json"})
        with urllib.request.urlopen(req, timeout=15) as r:
            return json.loads(r.read().decode("utf-8"))

    def _data(self, app: int) -> dict | None:
        d = self._get(f"{self.store_base}/api/appdetails?appids={app}&l=english") or {}
        x = d.get(str(app)) or {}
        return x.get("data") if x.get("success") else None

    def info(self, app: int, base_id: int | None) -> dict | None:
        key = (app, base_id)
        with self._lock:
            hit = self._cache.get(key)
        if hit and time.time() < hit[0]:
            return hit[1]
        try:
            own = self._data(app)
            fg = ((own or {}).get("fullgame") or {}).get("appid")
            parent = int(fg) if str(fg or "").isdigit() and int(fg) > 0 else (base_id if base_id and base_id != app else None)
            base = self._data(parent) if parent else None
            try:
                news = self._get(f"{self.api_base}/ISteamNews/GetNewsForApp/v2/?appid={parent or app}&count=5&maxlength=1&format=json")
            except (urllib.error.URLError, OSError, ValueError):
                news = None
            got = steam_merge(app, own, parent, base, news)
        except (urllib.error.URLError, OSError, ValueError) as e:
            log.warning("Steam store %s unavailable: %s", app, type(e).__name__)
            return hit[1] if hit else None
        coming = any(((x or {}).get("release_date") or {}).get("coming_soon") for x in (own, base))
        with self._lock:
            self._cache[key] = (time.time() + (86400 if coming else 7 * 86400), got)
        log.info("Steam store %s: description %s, %d screenshot(s), trailer %s, %d news%s", app,
                 "from the full game" if got["descriptionFromBase"] else ("own" if got["description"] else "none"), len(got["screenshots"]),
                 "yes" if got["trailer"] else "no", len(got["news"]), f", full game {got['baseAppId']}" if got["baseAppId"] else "")
        return got


# ---------------------------------------------------------------- v1.58.1 profile photos through the bot
# Telegram puts photo_url in a Mini App's initData only when it was opened from the attachment menu; a normal launch (menu button, link,
# Swiftgram) has none, so Account fell back to initials. The service asks the bot for the signed-in user's photo instead
# (getUserProfilePhotos → getFile → the file), keeps it in memory under a content hash and serves /app/avatar/<hash>.jpg. The bot token
# stays on the service: the client only ever sees that path. A user who hides their photo from bots simply keeps the initials.
AVATAR_MAX_BYTES = 512 * 1024


class Avatars:
    def __init__(self, tg: "Telegram | None", file_base: str, ttl: float = 6 * 3600):
        self.tg, self.file_base, self.ttl = tg, file_base.rstrip("/"), ttl
        self._by_user: dict[int, tuple[float, str | None]] = {}
        self._files: dict[str, bytes] = {}
        self._lock = threading.Lock()

    def get(self, h: str) -> bytes | None:
        with self._lock:
            return self._files.get(h)

    def url_for(self, uid: int) -> tuple[str | None, str]:
        """(/app/avatar/<hash>.jpg or None, why)."""
        with self._lock:
            hit = self._by_user.get(uid)
        if hit and time.time() < hit[0]:
            return (f"/app/avatar/{hit[1]}.jpg" if hit[1] else None), "cached" if hit[1] else "no photo"
        if self.tg is None:
            return None, "no bot"
        try:
            ph = self.tg.call("getUserProfilePhotos", {"user_id": uid, "limit": 1}, timeout=10)["result"]
            sizes = (ph.get("photos") or [[]])[0] if ph.get("total_count") else []
            if not sizes:
                with self._lock:
                    self._by_user[uid] = (time.time() + self.ttl, None)
                return None, "no photo"
            best = min(sizes, key=lambda s: abs(int(s.get("width") or 0) - 320))
            fp = self.tg.call("getFile", {"file_id": best["file_id"]}, timeout=10)["result"].get("file_path")
            if not fp or ".." in fp:
                return None, "no file"
            data = self.tg.download(fp, AVATAR_MAX_BYTES)
            if data[:3] != b"\xff\xd8\xff":
                return None, "not a JPEG"
        except (TelegramError, urllib.error.URLError, OSError, ValueError, KeyError, TypeError) as e:
            log.warning("Profile photo of a Mini App user not available: %s", type(e).__name__ if not isinstance(e, TelegramError) else e)
            return None, "unavailable"
        h = hashlib.sha256(data).hexdigest()[:32]
        with self._lock:
            old = self._by_user.get(uid)
            self._by_user[uid] = (time.time() + self.ttl, h)
            self._files[h] = data
            if old and old[1] and old[1] != h and all(v[1] != old[1] for v in self._by_user.values()):
                self._files.pop(old[1], None)
        return f"/app/avatar/{h}.jpg", "bot"


# ---------------------------------------------------------------- v1.58 cover thumbnails
# The PC uploads the cover it shows (its own or a custom one) as a small JPEG, keyed by the first 32 hex digits of its SHA-256. Only
# pictures the current library snapshot refers to are kept (older ones are pruned with each snapshot); the Mini App loads them from
# /app/cover/<account>/<hash>.jpg (an <img> can't send the Telegram signature; the 128-bit content hash is the capability). Paths
# never reach the service: only the image bytes, after a type and size check.
_COVER_HASH = re.compile(r"[0-9a-f]{32}")
COVER_MAX_BYTES = 300 * 1024


def _covers_table(store: "Store") -> None:
    store.db.execute("CREATE TABLE IF NOT EXISTS covers (hash TEXT PRIMARY KEY, data BLOB NOT NULL, kind TEXT NOT NULL, received_utc TEXT NOT NULL)")


def cover_kind(data: bytes) -> str | None:
    if data[:3] == b"\xff\xd8\xff":
        return "image/jpeg"
    if data[:8] == b"\x89PNG\r\n\x1a\n":
        return "image/png"
    if data[:4] == b"RIFF" and data[8:12] == b"WEBP":
        return "image/webp"
    return None


def covers_referenced(store: "Store") -> set[str]:
    lib = library_get(store)
    return {i["coverHash"] for i in (lib or {}).get("items", []) if i.get("coverHash")}


def covers_have(store: "Store") -> set[str]:
    with store._lock:
        _covers_table(store)
        return {r[0] for r in store.db.execute("SELECT hash FROM covers")}


def covers_prune(store: "Store", keep: set[str]) -> int:
    with store._lock:
        _covers_table(store)
        gone = [r[0] for r in store.db.execute("SELECT hash FROM covers") if r[0] not in keep]
        for h in gone:
            store.db.execute("DELETE FROM covers WHERE hash=?", (h,))
        return len(gone)


def covers_put(store: "Store", entries: list, referenced: set[str]) -> tuple[int, int]:
    """(stored, refused): each {"hash", "data": base64}; the bytes must hash to the name, be an image and at most 300 KB, and be
    referenced by the current snapshot (nothing else is kept)."""
    stored = refused = 0
    with store._lock:
        _covers_table(store)
        for e in entries[:2000]:
            try:
                h = str(e.get("hash") or "").lower()
                data = base64.b64decode(str(e.get("data") or ""), validate=True)
            except (ValueError, AttributeError, binascii.Error):
                refused += 1
                continue
            kind = cover_kind(data)
            if (not _COVER_HASH.fullmatch(h) or h not in referenced or kind is None or len(data) > COVER_MAX_BYTES
                    or hashlib.sha256(data).hexdigest()[:32] != h):
                refused += 1
                continue
            store.db.execute("INSERT OR REPLACE INTO covers(hash, data, kind, received_utc) VALUES(?,?,?,?)", (h, data, kind, now_utc()))
            stored += 1
    return stored, refused


def covers_get(store: "Store", h: str) -> tuple[bytes, str] | None:
    with store._lock:
        try:
            r = store.db.execute("SELECT data, kind FROM covers WHERE hash=?", (h,)).fetchone()
        except sqlite3.OperationalError:
            return None
    return (bytes(r[0]), r[1]) if r else None


def library_put(store: "Store", items: list[dict], cols: list[dict], generated: str | None) -> bool:
    with store._lock:
        store.db.execute("CREATE TABLE IF NOT EXISTS library_snapshot (id INTEGER PRIMARY KEY CHECK (id = 1), items TEXT NOT NULL, collections TEXT NOT NULL, "
                         "count INTEGER NOT NULL, generated_utc TEXT, received_utc TEXT NOT NULL)")
        old = store.db.execute("SELECT generated_utc FROM library_snapshot WHERE id=1").fetchone()
        if old and old[0] and generated and generated < old[0]:
            return False
        store.db.execute("INSERT OR REPLACE INTO library_snapshot(id, items, collections, count, generated_utc, received_utc) VALUES(1,?,?,?,?,?)",
                         (json.dumps(items, ensure_ascii=False), json.dumps(cols, ensure_ascii=False), len(items), generated, now_utc()))
        return True


def library_get(store: "Store") -> dict | None:
    with store._lock:
        try:
            r = store.db.execute("SELECT items, collections, generated_utc, received_utc FROM library_snapshot WHERE id=1").fetchone()
        except sqlite3.OperationalError:
            return None
    return None if not r else {"items": json.loads(r[0]), "collections": json.loads(r[1]), "generatedUtc": r[2], "receivedUtc": r[3]}


# ---------------------------------------------------------------- v1.59 sharing and friends
# A share link is a capability for a SNAPSHOT of public catalog data (a title, or a collection's titles in order) made from explicit
# fields only: title, shelf, VNDB / game id, Steam app, year and a public cover address. It never carries notes, paths, launch
# arguments, saves, device ids, play time, statuses or the PC's own artwork, and it never grants anything on the sender's account:
# it is not an invitation or a pairing code (other tables, other prefixes). The sender can turn a link off; it then answers "no longer
# available". Anyone signed in with Telegram may look at a link; saving or importing needs an account (an invitation, as before).
# Friends are separate again: a friend link (single use, 14 days) or nothing; a friend sees a name and photo, and statistics only
# when that person turned them on (off by default), current reading / playing only when that is on too.
SHARE_MAX_ITEMS = 500
SHARE_MAX_ACTIVE = 300
FRIEND_LINK_DAYS = 14
_SHARE_CODE = re.compile(r"[A-Za-z0-9_-]{16,40}")


def share_item(x: dict) -> dict | None:
    """One title as a share carries it (anything not listed here is dropped)."""
    if not isinstance(x, dict):
        return None
    title = str(x.get("title") or "").strip()[:300]
    if not title:
        return None
    vid = str(x.get("vnId") or "").lower()
    gid = game_id(x.get("gameId")) if x.get("gameId") else None
    cover = x.get("cover") or x.get("coverUrl")
    cover = cover if isinstance(cover, str) and len(cover) < 500 and cover.startswith(LIBRARY_COVER_HOSTS) else None

    def num(k, lo, hi):
        try:
            v = int(x.get(k) or 0)
            return v if lo <= v <= hi else None
        except (TypeError, ValueError):
            return None
    try:
        sexual = max(0.0, min(2.0, float(x.get("coverSexual") or 0)))
    except (TypeError, ValueError):
        sexual = 0.0
    return {"title": title, "shelf": "games" if x.get("shelf") == "games" else "vn", "vnId": vid if _VID.fullmatch(vid) else None, "gameId": gid,
            "steamAppId": num("steamAppId", 1, 99_999_999), "year": num("year", 1970, 2100), "cover": cover, "coverSexual": sexual}


def share_payload(body: dict) -> dict | None:
    """A title or a collection from a client (the launcher or the Mini App), cleaned. None: nothing shareable."""
    kind = body.get("kind")
    if kind == "title":
        it = share_item(body.get("title") or {})
        return {"kind": "title", "items": [it]} if it else None
    if kind in ("collection", "selection"):  # v1.60 a selection: a one-off group of titles (no collection behind it)
        raw = body.get("items")
        if not isinstance(raw, list):
            return None
        items = [i for i in (share_item(x) for x in raw[:SHARE_MAX_ITEMS]) if i]
        name = str(body.get("name") or "").strip()[:120] or (f"{len(items)} title{'s' if len(items) != 1 else ''}" if kind == "selection" else "")
        if not items or not name:
            return None
        return {"kind": kind, "name": name, "shelf": "games" if body.get("shelf") == "games" else "vn", "items": items}
    return None


def library_stats(lib: dict | None) -> dict:
    """VN Library and Game Shelf separately, from the synced library: titles, finished, total play time. v1.60: saved Reading /
    Playing statuses are no longer reported as "now" (live activity comes from the launcher's running session, class Activity)."""
    out = {}
    for shelf in ("vn", "games"):
        items = [i for i in (lib or {}).get("items") or [] if (i.get("shelf") or "vn") == shelf]
        out[shelf] = {"titles": len(items), "finished": sum(1 for i in items if (i.get("status") or "").lower() in ("finished", "completed")),
                      "playMinutes": sum(int(i.get("playMinutes") or 0) for i in items)}
    return out


class Social:
    """Shares, friends and profile privacy, in the account registry (accounts.sqlite3), because they connect accounts."""

    def __init__(self, accounts: "Accounts"):
        self.acc = accounts
        self.db = accounts.db
        self._lock = accounts._lock
        with self._lock:
            self.db.executescript("""
                CREATE TABLE IF NOT EXISTS shares (
                    id INTEGER PRIMARY KEY AUTOINCREMENT, code TEXT NOT NULL UNIQUE, account_id INTEGER NOT NULL, kind TEXT NOT NULL,
                    title TEXT NOT NULL, payload TEXT NOT NULL, created_utc TEXT NOT NULL, revoked_utc TEXT, opens INTEGER NOT NULL DEFAULT 0);
                CREATE TABLE IF NOT EXISTS share_imports (
                    id INTEGER PRIMARY KEY AUTOINCREMENT, share_id INTEGER NOT NULL, account_id INTEGER NOT NULL, created_utc TEXT NOT NULL,
                    delivered_utc TEXT, UNIQUE(share_id, account_id));
                CREATE TABLE IF NOT EXISTS friend_links (
                    id INTEGER PRIMARY KEY AUTOINCREMENT, code TEXT NOT NULL UNIQUE, account_id INTEGER NOT NULL, created_utc TEXT NOT NULL,
                    expires_utc TEXT NOT NULL, used_by INTEGER, used_utc TEXT, declined_utc TEXT, revoked_utc TEXT);
                CREATE TABLE IF NOT EXISTS friendships (
                    id INTEGER PRIMARY KEY AUTOINCREMENT, a INTEGER NOT NULL, b INTEGER NOT NULL, created_utc TEXT NOT NULL, removed_utc TEXT,
                    removed_by INTEGER, UNIQUE(a, b));
                CREATE TABLE IF NOT EXISTS privacy (account_id INTEGER PRIMARY KEY, share_stats INTEGER NOT NULL DEFAULT 0,
                    share_status INTEGER NOT NULL DEFAULT 0, updated_utc TEXT);
            """)
            cols = {r[1] for r in self.db.execute("PRAGMA table_info(accounts)").fetchall()}
            if "username" not in cols:  # v1.59 for "Send to <friend>" (Telegram @username, when the person has one)
                self.db.execute("ALTER TABLE accounts ADD COLUMN username TEXT")
            if "tg_name" not in cols:  # v1.59 the Telegram name others see (the owner's registry name is the placeholder "Owner")
                self.db.execute("ALTER TABLE accounts ADD COLUMN tg_name TEXT")
            if "photo_url" not in cols:  # v1.60 the profile photo address Telegram gives the Mini App (a fallback when the bot can't read one)
                self.db.execute("ALTER TABLE accounts ADD COLUMN photo_url TEXT")
            scols = {r[1] for r in self.db.execute("PRAGMA table_info(shares)").fetchall()}
            if "expires_utc" not in scols:  # v1.60 a link can expire on its own (Share selection: 1, 7 or 30 days, or never)
                self.db.execute("ALTER TABLE shares ADD COLUMN expires_utc TEXT")
            if "handle" not in cols:  # v1.60 the in-app username people add you by (unset until you choose one: nobody can find you before)
                self.db.execute("ALTER TABLE accounts ADD COLUMN handle TEXT")
            self.db.executescript("""
                CREATE UNIQUE INDEX IF NOT EXISTS accounts_handle ON accounts(handle) WHERE handle IS NOT NULL;
                CREATE TABLE IF NOT EXISTS friend_requests (
                    id INTEGER PRIMARY KEY AUTOINCREMENT, from_id INTEGER NOT NULL, to_id INTEGER NOT NULL, created_utc TEXT NOT NULL,
                    state TEXT NOT NULL DEFAULT 'pending', answered_utc TEXT);
                CREATE INDEX IF NOT EXISTS friend_requests_to ON friend_requests(to_id, state);
            """)
        self._lookups: dict[int, list[float]] = {}

    # -- who is who

    def note_user(self, account_id: int, user: dict) -> None:
        u = str(user.get("username") or "")[:40] or None
        if u and not re.fullmatch(r"[A-Za-z0-9_]{4,40}", u):
            u = None
        n = " ".join(str(x) for x in [user.get("first_name"), user.get("last_name")] if x).strip()[:60] or None
        ph = str(user.get("photo_url") or "")
        if ph.startswith("https://t.me/i/userpic/") and len(ph) < 300 and not re.search(r"[\s\"'<>]", ph):
            with self._lock:
                self.db.execute("UPDATE accounts SET photo_url=? WHERE id=? AND COALESCE(photo_url,'') <> ?", (ph, account_id, ph))
        with self._lock:
            self.db.execute("UPDATE accounts SET username=?, tg_name=? WHERE id=? AND (COALESCE(username,'') <> COALESCE(?, '') OR COALESCE(tg_name,'') <> COALESCE(?, ''))",
                            (u, n, account_id, u, n))

    def person(self, account_id: int) -> dict | None:
        with self._lock:
            r = self.db.execute("SELECT id, name, username, tg_user_id, disabled_utc, tg_name, handle, photo_url FROM accounts WHERE id=?", (account_id,)).fetchone()
        return None if not r or r[4] else {"id": r[0], "name": r[5] or r[1] or "Friend", "username": r[2], "tg": r[3], "handle": r[6], "photoUrl": r[7]}

    # -- v1.60 usernames and friend requests inside the app

    HANDLE = re.compile(r"[a-z][a-z0-9_]{2,19}")
    RESERVED = {"admin", "owner", "support", "vnlibrary", "vn_library", "friend", "friends", "settings", "telegram"}

    @classmethod
    def norm_handle(cls, raw) -> str | None:
        h = str(raw or "").strip().lstrip("@").lower()
        return h if cls.HANDLE.fullmatch(h) else None

    def set_handle(self, account_id: int, raw) -> tuple[str, str | None]:
        """("ok" | "invalid" | "taken" | "reserved", the handle). An empty value removes it (nobody can find you by name then)."""
        if raw is None or str(raw).strip() == "":
            with self._lock:
                self.db.execute("UPDATE accounts SET handle=NULL WHERE id=?", (account_id,))
            return "ok", None
        h = self.norm_handle(raw)
        if h is None:
            return "invalid", None
        if h in self.RESERVED:
            return "reserved", None
        with self._lock:
            other = self.db.execute("SELECT id FROM accounts WHERE handle=?", (h,)).fetchone()
            if other and other[0] != account_id:
                return "taken", None
            self.db.execute("UPDATE accounts SET handle=? WHERE id=?", (h, account_id))
        log.info("Friends: account %s set a username", account_id)
        return "ok", h

    def lookup_allowed(self, account_id: int) -> bool:
        """At most 30 username lookups a minute per account (exact names only, but no guessing in bulk)."""
        now = time.time()
        with self._lock:
            t = [x for x in self._lookups.get(account_id, []) if now - x < 60]
            if len(t) >= 30:
                self._lookups[account_id] = t
                return False
            t.append(now)
            self._lookups[account_id] = t
            return True

    def by_handle(self, raw) -> dict | None:
        h = self.norm_handle(raw)
        if h is None:
            return None
        with self._lock:
            r = self.db.execute("SELECT id FROM accounts WHERE handle=? AND disabled_utc IS NULL", (h,)).fetchone()
        return self.person(r[0]) if r else None

    def relation(self, me: int, other: int) -> str:
        """"self" | "friends" | "outgoing" (my request waits) | "incoming" (theirs waits) | "none"."""
        if me == other:
            return "self"
        if self.are_friends(me, other):
            return "friends"
        with self._lock:
            r = self.db.execute("SELECT from_id FROM friend_requests WHERE state='pending' AND ((from_id=? AND to_id=?) OR (from_id=? AND to_id=?)) ORDER BY id DESC",
                                (me, other, other, me)).fetchone()
        return "none" if not r else "outgoing" if r[0] == me else "incoming"

    def _befriend(self, x: int, y: int) -> None:
        """Inside a transaction: x and y are friends (an earlier removed friendship comes back)."""
        a, b = self._pair(x, y)
        if self.db.execute("SELECT 1 FROM friendships WHERE a=? AND b=?", (a, b)).fetchone():
            self.db.execute("UPDATE friendships SET removed_utc=NULL, removed_by=NULL, created_utc=? WHERE a=? AND b=?", (now_utc(), a, b))
        else:
            self.db.execute("INSERT INTO friendships(a, b, created_utc) VALUES(?,?,?)", (a, b, now_utc()))

    def request(self, me: int, other: int) -> tuple[str, int | None]:
        """Send a friend request. ("sent" | "already_sent" | "accepted" (they had asked you: now friends) | "friends" | "self" |
        "limit" | "missing", request id)."""
        if me == other:
            return "self", None
        if self.person(other) is None:
            return "missing", None
        with self._lock:
            self.db.execute("BEGIN IMMEDIATE")
            try:
                a, b = self._pair(me, other)
                if self.db.execute("SELECT 1 FROM friendships WHERE a=? AND b=? AND removed_utc IS NULL", (a, b)).fetchone():
                    self.db.execute("ROLLBACK"); return "friends", None
                mine = self.db.execute("SELECT id FROM friend_requests WHERE from_id=? AND to_id=? AND state='pending'", (me, other)).fetchone()
                if mine:
                    self.db.execute("ROLLBACK"); return "already_sent", mine[0]
                theirs = self.db.execute("SELECT id FROM friend_requests WHERE from_id=? AND to_id=? AND state='pending'", (other, me)).fetchone()
                if theirs:  # both asked: that's a yes
                    self.db.execute("UPDATE friend_requests SET state='accepted', answered_utc=? WHERE id=?", (now_utc(), theirs[0]))
                    self._befriend(me, other)
                    self.db.execute("COMMIT"); log.info("Friends: request #%s accepted by a request back", theirs[0]); return "accepted", theirs[0]
                n = self.db.execute("SELECT COUNT(*) FROM friend_requests WHERE from_id=? AND state='pending'", (me,)).fetchone()[0]
                if n >= 30:
                    self.db.execute("ROLLBACK"); return "limit", None
                rid = self.db.execute("INSERT INTO friend_requests(from_id, to_id, created_utc) VALUES(?,?,?)", (me, other, now_utc())).lastrowid
                self.db.execute("COMMIT")
            except Exception:
                self.db.execute("ROLLBACK")
                raise
        log.info("Friends: account %s sent request #%s", me, rid)
        return "sent", rid

    def answer_request(self, me: int, rid: int, action: str) -> tuple[str, int | None]:
        """action accept | decline (the recipient) or cancel (the sender). ("accepted" | "declined" | "cancelled" | "gone", other id)."""
        with self._lock:
            self.db.execute("BEGIN IMMEDIATE")
            try:
                r = self.db.execute("SELECT from_id, to_id FROM friend_requests WHERE id=? AND state='pending'", (rid,)).fetchone()
                ok = r and ((action == "cancel" and r[0] == me) or (action in ("accept", "decline") and r[1] == me))
                if not ok:
                    self.db.execute("ROLLBACK"); return "gone", None
                state = {"accept": "accepted", "decline": "declined", "cancel": "cancelled"}[action]
                self.db.execute("UPDATE friend_requests SET state=?, answered_utc=? WHERE id=?", (state, now_utc(), rid))
                if action == "accept":
                    self._befriend(r[0], r[1])
                self.db.execute("COMMIT")
            except Exception:
                self.db.execute("ROLLBACK")
                raise
        log.info("Friends: request #%s %s", rid, state)
        return state, r[0] if r[0] != me else r[1]

    def requests_of(self, me: int) -> dict:
        with self._lock:
            rows = self.db.execute("SELECT id, from_id, to_id, created_utc FROM friend_requests WHERE state='pending' AND (from_id=? OR to_id=?) ORDER BY id DESC LIMIT 60",
                                   (me, me)).fetchall()
        inc, out = [], []
        for rid, f, t, at in rows:
            p = self.person(t if f == me else f)
            if p:
                (out if f == me else inc).append({"id": rid, "createdUtc": at, "person": self.card(p)})
        return {"incoming": inc, "outgoing": out}

    @staticmethod
    def card(p: dict) -> dict:
        """What anyone may see of a person: name, username and whether they have a photo (the photo itself: /app/api/people/<id>/photo)."""
        return {"id": p["id"], "name": p["name"], "handle": p.get("handle"), "username": p.get("username")}

    # -- shares

    def create_share(self, account_id: int, payload: dict, days: int | None = None) -> dict:
        exp = datetime.fromtimestamp(time.time() + days * 86400, timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ") if days else None
        with self._lock:
            n = self.db.execute("SELECT COUNT(*) FROM shares WHERE account_id=? AND revoked_utc IS NULL", (account_id,)).fetchone()[0]
            if n >= SHARE_MAX_ACTIVE:
                raise ValueError(f"You have {n} active share links. Turn some off first.")
            code = secrets.token_urlsafe(15)
            title = payload["name"] if payload["kind"] in ("collection", "selection") else payload["items"][0]["title"]
            cur = self.db.execute("INSERT INTO shares(code, account_id, kind, title, payload, created_utc, expires_utc) VALUES(?,?,?,?,?,?,?)",
                                  (code, account_id, payload["kind"], title[:300], json.dumps(payload, ensure_ascii=False), now_utc(), exp))
        log.info("Sharing: account %s shared a %s (%d title(s)) as link #%s", account_id, payload["kind"], len(payload["items"]), cur.lastrowid)
        return {"id": cur.lastrowid, "code": code, "kind": payload["kind"], "title": title, "count": len(payload["items"]), "expiresUtc": exp}

    def shares_of(self, account_id: int, limit: int = 60) -> list[dict]:
        with self._lock:
            rows = self.db.execute("SELECT id, code, kind, title, created_utc, revoked_utc, opens, (SELECT COUNT(*) FROM share_imports i WHERE i.share_id=s.id), expires_utc "
                                   "FROM shares s WHERE account_id=? ORDER BY id DESC LIMIT ?", (account_id, limit)).fetchall()
        now = now_utc()
        return [{"id": r[0], "code": r[1] if not r[5] and not (r[8] and r[8] <= now) else None, "kind": r[2], "title": r[3], "createdUtc": r[4],
                 "revoked": bool(r[5]) or bool(r[8] and r[8] <= now), "expired": bool(r[8] and r[8] <= now and not r[5]), "expiresUtc": r[8], "opens": r[6], "imports": r[7]} for r in rows]

    def revoke_share(self, account_id: int, share_id: int) -> bool:
        with self._lock:
            n = self.db.execute("UPDATE shares SET revoked_utc=? WHERE id=? AND account_id=? AND revoked_utc IS NULL", (now_utc(), share_id, account_id)).rowcount
        if n:
            log.info("Sharing: link #%s turned off by its owner", share_id)
        return bool(n)

    def get_share(self, code: str, count_open: bool = False) -> dict | None:
        if not _SHARE_CODE.fullmatch(code or ""):
            return None
        with self._lock:
            r = self.db.execute("SELECT id, account_id, kind, title, payload, created_utc, revoked_utc, expires_utc FROM shares WHERE code=?", (code,)).fetchone()
            expired = bool(r and r[7] and r[7] <= now_utc())
            if r and count_open and not r[6] and not expired:
                self.db.execute("UPDATE shares SET opens=opens+1 WHERE id=?", (r[0],))
        # v1.60 an expired link reads like a turned-off one (what was saved or imported from it stays with the recipient)
        return None if not r else {"id": r[0], "owner": r[1], "kind": r[2], "title": r[3], "payload": json.loads(r[4]), "createdUtc": r[5], "revoked": bool(r[6]) or expired,
                                   "expired": expired, "expiresUtc": r[7]}

    def note_import(self, share_id: int, account_id: int) -> bool:
        """True the first time this account imports this collection (later imports change nothing)."""
        with self._lock:
            try:
                self.db.execute("INSERT INTO share_imports(share_id, account_id, created_utc) VALUES(?,?,?)", (share_id, account_id, now_utc()))
                return True
            except sqlite3.IntegrityError:
                return False

    def imported(self, share_id: int, account_id: int) -> bool:
        with self._lock:
            return self.db.execute("SELECT 1 FROM share_imports WHERE share_id=? AND account_id=?", (share_id, account_id)).fetchone() is not None

    # -- friends

    def create_friend_link(self, account_id: int) -> dict:
        code = secrets.token_urlsafe(15)
        exp = datetime.fromtimestamp(time.time() + FRIEND_LINK_DAYS * 86400, timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")
        with self._lock:
            open_n = self.db.execute("SELECT COUNT(*) FROM friend_links WHERE account_id=? AND used_utc IS NULL AND declined_utc IS NULL AND revoked_utc IS NULL AND expires_utc>?",
                                     (account_id, now_utc())).fetchone()[0]
            if open_n >= 20:
                raise ValueError("You have 20 friend links waiting. Cancel some first.")
            cur = self.db.execute("INSERT INTO friend_links(code, account_id, created_utc, expires_utc) VALUES(?,?,?,?)", (code, account_id, now_utc(), exp))
        log.info("Friends: account %s made friend link #%s", account_id, cur.lastrowid)
        return {"id": cur.lastrowid, "code": code, "expiresUtc": exp}

    def friend_link(self, code: str) -> dict | None:
        if not _SHARE_CODE.fullmatch(code or ""):
            return None
        with self._lock:
            r = self.db.execute("SELECT id, account_id, expires_utc, used_by, used_utc, declined_utc, revoked_utc FROM friend_links WHERE code=?", (code,)).fetchone()
        if not r:
            return None
        state = "accepted" if r[4] else "declined" if r[5] else "cancelled" if r[6] else "expired" if r[2] <= now_utc() else "open"
        return {"id": r[0], "from": r[1], "state": state, "usedBy": r[3]}

    def _pair(self, x: int, y: int) -> tuple[int, int]:
        return (x, y) if x < y else (y, x)

    def are_friends(self, x: int, y: int) -> bool:
        a, b = self._pair(x, y)
        with self._lock:
            return self.db.execute("SELECT 1 FROM friendships WHERE a=? AND b=? AND removed_utc IS NULL", (a, b)).fetchone() is not None

    def answer_link(self, code: str, account_id: int, accept: bool) -> tuple[str, int | None]:
        """("accepted" | "declined" | "self" | "already" | "invalid" | "used" | "expired" | "cancelled", the inviter)."""
        with self._lock:
            self.db.execute("BEGIN IMMEDIATE")
            try:
                link = self.friend_link(code)
                if not link:
                    self.db.execute("ROLLBACK"); return "invalid", None
                inviter = link["from"]
                if inviter == account_id:
                    self.db.execute("ROLLBACK"); return "self", inviter
                if link["state"] != "open":
                    self.db.execute("ROLLBACK")
                    return ("already", inviter) if link["state"] == "accepted" and link["usedBy"] == account_id else ("used" if link["state"] in ("accepted", "declined") else link["state"], inviter)
                if not accept:
                    self.db.execute("UPDATE friend_links SET declined_utc=?, used_by=? WHERE id=?", (now_utc(), account_id, link["id"]))
                    self.db.execute("COMMIT"); return "declined", inviter
                self.db.execute("UPDATE friend_links SET used_utc=?, used_by=? WHERE id=?", (now_utc(), account_id, link["id"]))
                self._befriend(inviter, account_id)
                # v1.60 a request between the two that still waits is answered by this
                self.db.execute("UPDATE friend_requests SET state='accepted', answered_utc=? WHERE state='pending' AND ((from_id=? AND to_id=?) OR (from_id=? AND to_id=?))",
                                (now_utc(), inviter, account_id, account_id, inviter))
                self.db.execute("COMMIT")
            except Exception:
                self.db.execute("ROLLBACK")
                raise
        log.info("Friends: link #%s %s", link["id"], "accepted" if accept else "declined")
        return "accepted", inviter

    def remove_friend(self, account_id: int, other: int) -> bool:
        a, b = self._pair(account_id, other)
        with self._lock:
            n = self.db.execute("UPDATE friendships SET removed_utc=?, removed_by=? WHERE a=? AND b=? AND removed_utc IS NULL", (now_utc(), account_id, a, b)).rowcount
        if n:
            log.info("Friends: a friendship was removed")
        return bool(n)

    def friends_of(self, account_id: int) -> list[dict]:
        with self._lock:
            rows = self.db.execute("SELECT CASE WHEN a=? THEN b ELSE a END, created_utc FROM friendships WHERE (a=? OR b=?) AND removed_utc IS NULL ORDER BY created_utc",
                                   (account_id, account_id, account_id)).fetchall()
        out = []
        for other, since in rows:
            p = self.person(other)
            if p:
                out.append(self.card(p) | {"sinceUtc": since})
        return out

    def links_of(self, account_id: int) -> list[dict]:
        with self._lock:
            rows = self.db.execute("SELECT id, created_utc, expires_utc, used_utc, declined_utc, revoked_utc FROM friend_links WHERE account_id=? ORDER BY id DESC LIMIT 20",
                                   (account_id,)).fetchall()
        now = now_utc()
        return [{"id": r[0], "createdUtc": r[1], "expiresUtc": r[2],
                 "state": "accepted" if r[3] else "declined" if r[4] else "cancelled" if r[5] else "expired" if r[2] <= now else "pending"} for r in rows]

    def cancel_link(self, account_id: int, link_id: int) -> bool:
        with self._lock:
            return bool(self.db.execute("UPDATE friend_links SET revoked_utc=? WHERE id=? AND account_id=? AND used_utc IS NULL AND declined_utc IS NULL AND revoked_utc IS NULL",
                                        (now_utc(), link_id, account_id)).rowcount)

    # -- privacy (both off until the person turns them on)

    def privacy(self, account_id: int) -> dict:
        with self._lock:
            r = self.db.execute("SELECT share_stats, share_status FROM privacy WHERE account_id=?", (account_id,)).fetchone()
        return {"shareStats": bool(r and r[0]), "shareStatus": bool(r and r[1])}

    def set_privacy(self, account_id: int, stats: bool | None, status: bool | None) -> dict:
        cur = self.privacy(account_id)
        s = cur["shareStats"] if stats is None else bool(stats)
        t = cur["shareStatus"] if status is None else bool(status)
        with self._lock:
            self.db.execute("INSERT INTO privacy(account_id, share_stats, share_status, updated_utc) VALUES(?,?,?,?) "
                            "ON CONFLICT(account_id) DO UPDATE SET share_stats=excluded.share_stats, share_status=excluded.share_status, updated_utc=excluded.updated_utc",
                            (account_id, int(s), int(t), now_utc()))
        log.info("Friends: account %s profile privacy: statistics %s, current titles %s", account_id, "shared" if s else "private", "shared" if t else "private")
        return {"shareStats": s, "shareStatus": t}


# the launcher's imported collections: the recipient's own store (its PC turns each into a new collection once)
# ---------------------------------------------------------------- v1.60 live activity (what each paired PC is running right now)

ACTIVITY_TTL = 150      # seconds without a launcher heartbeat (it sends one every 60 s while a game runs): the record is stale
_LIB_ID = re.compile(r"[0-9a-f]{32}")


def activity_title(x) -> dict | None:
    """The running title a launcher reports: public catalog fields (share_item) plus its library id and start time. No device
    names, paths, arguments or process details are accepted (anything not listed is dropped)."""
    it = share_item(x) if isinstance(x, dict) else None
    if it is None:
        return None
    lid = str(x.get("libId") or "").lower()
    it["libId"] = lid if _LIB_ID.fullmatch(lid) else None
    st = str(x.get("startedUtc") or "")
    it["startedUtc"] = st if re.fullmatch(r"\d{4}-\d\d-\d\dT\d\d:\d\d:\d\dZ", st) else None
    return it


class Activity:
    """One short-lived record per paired PC (the main token is device 0): the game its launcher is tracking as running, or none.
    Written only by that PC's launcher; a lower sequence number than the stored one (an older request arriving late) is ignored.
    Revoking the device deletes it; a record without a heartbeat for ACTIVITY_TTL seconds counts as unknown."""

    def __init__(self, accounts: "Accounts"):
        self.db, self._lock = accounts.db, accounts._lock
        with self._lock:
            self.db.executescript("""
                CREATE TABLE IF NOT EXISTS activity (account_id INTEGER NOT NULL, device_id INTEGER NOT NULL, seq INTEGER NOT NULL,
                    playing TEXT, updated_utc TEXT NOT NULL, updated_ts REAL NOT NULL, PRIMARY KEY(account_id, device_id));
            """)

    def put(self, account_id: int, device_id: int, seq: int, playing: dict | None) -> bool:
        with self._lock:
            r = self.db.execute("SELECT seq FROM activity WHERE account_id=? AND device_id=?", (account_id, device_id)).fetchone()
            if r and seq < r[0]:
                return False
            self.db.execute("INSERT OR REPLACE INTO activity(account_id, device_id, seq, playing, updated_utc, updated_ts) VALUES(?,?,?,?,?,?)",
                            (account_id, device_id, seq, json.dumps(playing, ensure_ascii=False) if playing else None, now_utc(), time.time()))
        return True

    def clear_device(self, account_id: int, device_id: int) -> None:
        with self._lock:
            self.db.execute("DELETE FROM activity WHERE account_id=? AND device_id=?", (account_id, device_id))

    def of(self, account_id: int) -> dict[int, dict]:
        """device id -> {"state": "playing"|"idle"|"stale", "playing", "updatedUtc"}; a device that never reported is absent (unknown)."""
        with self._lock:
            rows = self.db.execute("SELECT device_id, playing, updated_utc, updated_ts FROM activity WHERE account_id=?", (account_id,)).fetchall()
        out = {}
        for dev, playing, upd, ts in rows:
            stale = time.time() - ts > ACTIVITY_TTL
            p = json.loads(playing) if playing else None
            out[dev] = {"state": "stale" if stale else "playing" if p else "idle", "playing": None if stale else p, "updatedUtc": upd}
        return out

    def live(self, account_id: int) -> list[dict]:
        """The titles running on any of the account's PCs now (fresh records only), newest start first, one per title."""
        seen, out = set(), []
        for a in sorted((v["playing"] for v in self.of(account_id).values() if v["playing"]), key=lambda p: p.get("startedUtc") or "", reverse=True):
            k = (a.get("vnId") or a.get("gameId") or a.get("title") or "").lower()
            if k not in seen:
                seen.add(k)
                out.append(a)
        return out


def collection_imports_table(store: "Store") -> None:
    store.db.execute("CREATE TABLE IF NOT EXISTS collection_imports (id INTEGER PRIMARY KEY AUTOINCREMENT, share_id INTEGER NOT NULL UNIQUE, name TEXT NOT NULL, "
                     "shelf TEXT NOT NULL, items TEXT NOT NULL, from_name TEXT, created_utc TEXT NOT NULL, delivered_utc TEXT, result TEXT)")


def collection_import_add(store: "Store", share_id: int, payload: dict, from_name: str | None) -> bool:
    with store._lock:
        collection_imports_table(store)
        try:
            store.db.execute("INSERT INTO collection_imports(share_id, name, shelf, items, from_name, created_utc) VALUES(?,?,?,?,?,?)",
                             (share_id, payload["name"], payload["shelf"], json.dumps(payload["items"], ensure_ascii=False), from_name, now_utc()))
            return True
        except sqlite3.IntegrityError:
            return False


def collection_imports_pending(store: "Store") -> list[dict]:
    with store._lock:
        collection_imports_table(store)
        rows = store.db.execute("SELECT id, name, shelf, items, from_name, created_utc FROM collection_imports WHERE delivered_utc IS NULL ORDER BY id").fetchall()
    return [{"id": r[0], "name": r[1], "shelf": r[2], "items": json.loads(r[3]), "from": r[4], "createdUtc": r[5]} for r in rows]


def collection_import_ack(store: "Store", import_id: int, result: str) -> bool:
    with store._lock:
        collection_imports_table(store)
        return bool(store.db.execute("UPDATE collection_imports SET delivered_utc=?, result=? WHERE id=? AND delivered_utc IS NULL",
                                     (now_utc(), result[:200], import_id)).rowcount)


# ---------------------------------------------------------------- v1.60 collections made and edited on the phone
# The phone never edits the PC's file directly: each change is an op with the client's own id (a retry or a double tap stores it once)
# that the paired launcher applies at its next sync and acknowledges. An edit carries the collection's revision as the phone last saw
# it (baseRev); the PC applies it only when its collection is still at that revision, else it keeps its own and answers "conflict" (the
# phone says so; nothing is silently overwritten). Edits of one collection still waiting are folded into one op (the newest list wins,
# the first base revision is kept).

COL_OP_KINDS = ("create", "update", "delete")
_COL_ID = re.compile(r"[0-9a-f]{32}")
_OP_ID = re.compile(r"[A-Za-z0-9_-]{8,64}")


def col_ref(x) -> dict | None:
    """A title in a phone-edited collection: the PC's library id, else a catalog id (VNDB / game) with its public name and cover."""
    if not isinstance(x, dict):
        return None
    lid = str(x.get("libId") or x.get("id") or "").lower()
    if _COL_ID.fullmatch(lid):
        return {"libId": lid}
    it = share_item(x)
    if it and (it["vnId"] or it["gameId"]):
        return {k: it[k] for k in ("title", "shelf", "vnId", "gameId", "steamAppId", "year", "cover")}
    return None


def col_ops_table(store: "Store") -> None:
    store.db.execute("CREATE TABLE IF NOT EXISTS collection_ops (id INTEGER PRIMARY KEY AUTOINCREMENT, op_id TEXT NOT NULL UNIQUE, col_id TEXT NOT NULL, "
                     "kind TEXT NOT NULL, shelf TEXT NOT NULL, payload TEXT NOT NULL, base_rev TEXT, created_utc TEXT NOT NULL, state TEXT NOT NULL DEFAULT 'pending', "
                     "result TEXT, done_utc TEXT)")


def col_op_add(store: "Store", body: dict) -> tuple[int, dict]:
    op_id, col_id, kind = str(body.get("opId") or ""), str(body.get("colId") or "").lower(), body.get("kind")
    if not _OP_ID.fullmatch(op_id) or not _COL_ID.fullmatch(col_id) or kind not in COL_OP_KINDS:
        return 400, {"error": "An edit needs opId, colId (32 hex) and kind create | update | delete."}
    shelf = "games" if body.get("shelf") == "games" else "vn"
    payload = {}
    if kind != "delete":
        name = str(body.get("name") or "").strip()[:60]
        raw = body.get("items") or []
        if not name or not isinstance(raw, list) or len(raw) > 2000:
            return 400, {"error": "A collection needs a name (and at most 2000 titles)."}
        items, seen = [], set()
        for r in (col_ref(x) for x in raw):
            k = r and (r.get("libId") or r.get("vnId") or r.get("gameId"))
            if r and k not in seen:
                seen.add(k); items.append(r)
        payload = {"name": name, "items": items}
    base = str(body.get("baseRev") or "") or None
    with store._lock:
        col_ops_table(store)
        old = store.db.execute("SELECT id, state FROM collection_ops WHERE op_id=?", (op_id,)).fetchone()
        if old:  # a retry: the same op, stored once
            return 200, {"id": old[0], "state": old[1], "repeat": True}
        wait = store.db.execute("SELECT id, kind FROM collection_ops WHERE col_id=? AND state='pending' ORDER BY id DESC", (col_id,)).fetchone()
        if wait and kind == "update" and wait[1] in ("create", "update"):  # fold into the op still waiting
            store.db.execute("UPDATE collection_ops SET payload=? WHERE id=?", (json.dumps(payload, ensure_ascii=False), wait[0]))
            store.db.execute("INSERT INTO collection_ops(op_id, col_id, kind, shelf, payload, base_rev, created_utc, state, result, done_utc) VALUES(?,?,?,?,?,?,?,?,?,?)",
                             (op_id, col_id, kind, shelf, "{}", base, now_utc(), "folded", f"into #{wait[0]}", now_utc()))
            return 200, {"id": wait[0], "state": "pending", "folded": True}
        if wait and kind == "delete" and wait[1] == "create":  # made and deleted before the PC saw it: nothing to do there
            store.db.execute("UPDATE collection_ops SET state='cancelled', done_utc=? WHERE id=?", (now_utc(), wait[0]))
            store.db.execute("INSERT INTO collection_ops(op_id, col_id, kind, shelf, payload, base_rev, created_utc, state, result, done_utc) VALUES(?,?,?,?,?,?,?,?,?,?)",
                             (op_id, col_id, kind, shelf, "{}", base, now_utc(), "cancelled", "never reached the PC", now_utc()))
            return 200, {"id": wait[0], "state": "cancelled"}
        cur = store.db.execute("INSERT INTO collection_ops(op_id, col_id, kind, shelf, payload, base_rev, created_utc) VALUES(?,?,?,?,?,?,?)",
                               (op_id, col_id, kind, shelf, json.dumps(payload, ensure_ascii=False), base, now_utc()))
    log.info("Collections: phone %s of a collection queued (#%s, %d title(s))", kind, cur.lastrowid, len(payload.get("items") or []))
    return 200, {"id": cur.lastrowid, "state": "pending"}


def col_ops_list(store: "Store", pending_only: bool) -> list[dict]:
    with store._lock:
        col_ops_table(store)
        q = "SELECT id, op_id, col_id, kind, shelf, payload, base_rev, created_utc, state, result, done_utc FROM collection_ops WHERE state NOT IN ('folded') "
        rows = store.db.execute(q + ("AND state='pending' ORDER BY id" if pending_only else "ORDER BY id DESC LIMIT 60")).fetchall()
    return [{"id": r[0], "opId": r[1], "colId": r[2], "kind": r[3], "shelf": r[4], **json.loads(r[5]), "baseRev": r[6], "createdUtc": r[7], "state": r[8],
             "result": r[9], "doneUtc": r[10]} for r in rows]


def col_ops_waiting(store: "Store") -> int:
    with store._lock:
        col_ops_table(store)
        return store.db.execute("SELECT COUNT(*) FROM collection_ops WHERE state='pending'").fetchone()[0]


def col_op_ack(store: "Store", op: int, result: str, note: str) -> bool:
    state = result if result in ("applied", "conflict", "failed", "gone") else "failed"
    with store._lock:
        col_ops_table(store)
        n = store.db.execute("UPDATE collection_ops SET state=?, result=?, done_utc=? WHERE id=? AND state='pending'", (state, note[:200], now_utc(), op)).rowcount
    log.info("Collections: phone edit #%s on the PC: %s", op, state)
    return bool(n)


# ---------------------------------------------------------------- API


def make_handler(store: Store, tg: Telegram | None, cfg: dict, app: MiniApp | None = None, hub: "Hub | None" = None):
    token = cfg["api_token"].encode()
    notify = bool(cfg.get("notify_on_import", True))
    bot_token = str(cfg.get("telegram_token") or "")
    allowed = int(cfg.get("allowed_user_id") or 0)

    # v1.47 IGDB first (credentials from IGDB_CLIENT_ID / IGDB_CLIENT_SECRET; never sent to a client), the keyless sources as fallback.
    # The launcher uses the same catalog through /v1/games/catalog/..., so the secret never leaves this service.
    igdb_client = IgdbClient(cfg.get("igdb_client_id") or os.environ.get("IGDB_CLIENT_ID"), cfg.get("igdb_client_secret") or os.environ.get("IGDB_CLIENT_SECRET"),
                             bases=cfg.get("game_bases"))
    log.info("Game catalog: IGDB %s", "configured" if igdb_client.configured else "not configured (IGDB_CLIENT_ID / IGDB_CLIENT_SECRET unset): keyless sources only")
    catalog = None if cfg.get("games_catalog") is False else GameCatalog(bases=cfg.get("game_bases"))
    igdb = IgdbCatalog(igdb_client) if cfg.get("games_catalog") is not False else None
    # v1.57 accounts: the registry lives beside the owner's queue; the owner's queue is this store, as before
    if hub is None:
        accounts = Accounts(cfg.get("data_dir") or os.path.dirname(os.path.abspath(store.path)), store.path, allowed or None)
        hub = Hub(accounts, store, cfg, tg, getattr(app, "vndb", None), cfg.get("miniapp_url") if cfg.get("miniapp_menu", True) else None,
                  owner_app=app, catalog=catalog, igdb=igdb)
    else:
        hub.catalog = hub.catalog or catalog
        hub.igdb = hub.igdb or igdb
        hub.owner_app = hub.owner_app or app
    accounts = hub.accounts
    social = Social(accounts)  # v1.59 sharing, friends, profile privacy
    activity = Activity(accounts)  # v1.60 what each PC is running now
    # v1.58.1 Steam store details for synced titles without VNDB data, and profile photos through the bot (one of each per service)
    steam = SteamStore(cfg.get("steam_store_base") or "https://store.steampowered.com", cfg.get("steam_api_base") or "https://api.steampowered.com")
    avatars = Avatars(tg, cfg.get("telegram_api_base") or "https://api.telegram.org")
    mu = str(cfg.get("miniapp_url") or "")
    public_url = str(cfg.get("public_url") or (mu[:-len("/app/")] if mu.endswith("/app/") else "")).rstrip("/")
    bot_name: dict = {}

    def bot_username() -> str | None:
        if "u" not in bot_name and tg is not None:
            me = tg._try("getMe", {}) if hasattr(tg, "_try") else None
            bot_name["u"] = ((me or {}).get("result") or me or {}).get("username") if isinstance(me, dict) else None
        return bot_name.get("u")

    class Handler(BaseHTTPRequestHandler):
        server_version = "vnl-inbox"
        sys_version = ""

        def log_message(self, fmt, *args):  # never logs headers (the token) or bodies
            log.info("%s %s -> %s", self.command, self.path.split("?")[0], args[1] if len(args) > 1 else "")

        def _launcher(self) -> AccountCtx | None:
            """v1.57 the account of a launcher token: VNL_API_TOKEN is the owner's (as before); a paired PC has its own token."""
            h = self.headers.get("Authorization", "")
            t = h[7:].strip() if h.startswith("Bearer ") else ""
            a = None
            self._device_id = None
            if t and hmac.compare_digest(t.encode(), token):
                a = accounts.owner()
                self._device_id = 0  # v1.60 the main PC (the service's connection code)
            elif t:
                a = accounts.by_token(t)
                self._device_id = accounts.token_id(t) if a else None
            if a is None:
                self._send(401, {"error": "unauthorized"})
                return None
            return hub.ctx(a)

        def parse_request(self):  # one handler serves every request of a kept-alive connection: each starts unread
            self._read_body = False
            return super().parse_request()

        def _send(self, code: int, obj: dict) -> None:
            b = json.dumps(obj, ensure_ascii=False).encode()
            # v1.47 an answer before the body was read (401, 404): read it first (small ones), so the client isn't reset mid-upload
            if not getattr(self, "_read_body", False) and self.command in ("POST", "PUT"):
                self._read_body = True
                n = int(self.headers.get("Content-Length", "0") or 0)
                if 0 < n <= 4 * 1024 * 1024:
                    self.rfile.read(n)
                elif n:
                    self.close_connection = True
            self.send_response(code)
            self.send_header("Content-Type", "application/json; charset=utf-8")
            self.send_header("Content-Length", str(len(b)))
            self.send_header("Cache-Control", "no-store")
            self.send_header("X-Content-Type-Options", "nosniff")
            self.end_headers()
            self.wfile.write(b)

        def _body(self, limit: int = 65536) -> dict:
            n = int(self.headers.get("Content-Length", "0") or 0)
            if n > limit:
                raise ValueError("body too large")
            self._read_body = True
            b = json.loads(self.rfile.read(n).decode() or "{}") if n else {}
            if not isinstance(b, dict):
                raise ValueError("body must be an object")
            return b

        def _client(self) -> str:
            # Railway's proxy puts the caller first in X-Forwarded-For; used only to slow down guessing pairing codes
            return (self.headers.get("X-Forwarded-For", "").split(",")[0].strip() or self.client_address[0])[:64]

        # -- v1.41 Mini App: static page (public, holds no data) and its API (Telegram initData; v1.57 any account's)

        def _static(self, name: str) -> None:
            ctype, b = WEBAPP_FILES.get(name), None  # a fixed list of files: no path from the request reaches the disk
            if ctype:
                try:
                    with open(os.path.join(WEBAPP_DIR, name), "rb") as f:
                        b = f.read()
                except OSError:
                    pass
            if b is None:
                return self._send(404, {"error": "not found"})
            self.send_response(200)
            self.send_header("Content-Type", ctype)
            self.send_header("Content-Length", str(len(b)))
            self.send_header("Cache-Control", "no-cache")
            self.send_header("X-Content-Type-Options", "nosniff")
            self.send_header("Referrer-Policy", "no-referrer")
            self.send_header("Content-Security-Policy", WEBAPP_CSP)
            self.end_headers()
            self.wfile.write(b)

        def _tg_user(self) -> dict | None:
            if not bot_token or allowed <= 0:
                self._send(503, {"error": "The Mini App needs the Telegram bot settings on this service."})
                return None
            user = check_init_data(self.headers.get("X-Telegram-Init-Data", ""), bot_token)
            if user is None:
                self._send(401, {"error": "Open VN Library from the bot in Telegram (the session is missing or expired)."})
            return user

        def _app_ctx(self) -> AccountCtx | None:
            """The signed-in Telegram user's account (v1.57: the owner or an invited friend). No account: 403 with needInvite."""
            if app is None and hub.owner_app is None:
                self._send(503, {"error": "The Mini App needs the Telegram bot settings on this service."})
                return None
            user = self._tg_user()
            if user is None:
                return None
            a = accounts.by_tg(user["id"])
            if a is None:
                log.info("Mini App call from an account without access refused")
                self._send(403, {"error": "This VN Library is private. Ask its owner for an invitation link.", "needInvite": True})
                return None
            social.note_user(a["id"], user)  # v1.59 the Telegram @username, for "Send to <friend>"
            c = hub.ctx(a)
            if c.app is None:
                self._send(503, {"error": "The Mini App isn't available on this service."})
                return None
            return c

        def _owner_only(self, c: AccountCtx) -> bool:
            if c.account["role"] != "owner":
                self._send(403, {"error": "Only the owner can do that."})
                return False
            return True

        def _cover(self, account_id: int, h: str) -> None:
            """v1.58 a cover thumbnail of that account (unknown account or picture: 404; nothing else is revealed)."""
            a = accounts.get(account_id)
            got = covers_get(hub.ctx(a).store, h) if a and not a.get("disabled") else None
            if got is None:
                return self._send(404, {"error": "not found"})
            data, kind = got
            self.send_response(200)
            self.send_header("Content-Type", kind)
            self.send_header("Content-Length", str(len(data)))
            self.send_header("Cache-Control", "public, max-age=31536000, immutable")
            self.send_header("X-Content-Type-Options", "nosniff")
            self.end_headers()
            self.wfile.write(data)

        def _activity_card(self, c: AccountCtx, p: dict, own: bool, lib: dict | None = None) -> dict:
            """v1.60 a running title as a card: title, poster, shelf and catalog ids (for Details). The account owner sees the PC's
            own cover thumbnail; anyone else only a public catalog cover (the PC's cover, else the catalog's)."""
            show = bool(cfg.get("show_explicit_covers", False))
            cover = None
            if own and p.get("libId"):
                lib = lib if lib is not None else library_get(c.store)
                it = next((i for i in (lib or {}).get("items") or [] if i.get("id") == p["libId"]), None)
                if it and it.get("coverHash") and it["coverHash"] in covers_have(c.store):
                    cover = f"/app/cover/{c.account['id']}/{it['coverHash']}.jpg"
            if cover is None and p.get("cover") and (show or float(p.get("coverSexual") or 0) < 1.5):
                cover = p["cover"]
            if cover is None and p.get("gameId") and c.games is not None:
                try:
                    code, d = c.games.details(p["gameId"])
                    cover = ((d.get("game") or d).get("cover") if code == 200 else None) or None
                except Exception as e:  # a catalog hiccup leaves the card without a poster
                    log.info("Activity: no catalog cover for %s (%s)", p["gameId"], e)
            return {"title": p["title"], "shelf": p["shelf"], "vnId": p.get("vnId"), "gameId": p.get("gameId"), "steamAppId": p.get("steamAppId"),
                    "year": p.get("year"), "cover": cover, "startedUtc": p.get("startedUtc"), **({"libId": p.get("libId")} if own else {})}

        def _me(self, c: AccountCtx) -> dict:
            a = c.account
            lib = library_get(c.store)
            act = activity.of(a["id"])

            def with_act(d: dict, dev: int) -> dict:  # v1.60 the game running on that PC (or idle / unknown)
                r = act.get(dev)
                return d | {"activity": "unknown" if r is None else r["state"], "activityUtc": r and r["updatedUtc"],
                            "playing": self._activity_card(c, r["playing"], True, lib) if r and r["playing"] else None}
            return {"name": a["name"], "role": a["role"], "owner": a["role"] == "owner", "devices": [with_act(d, d["id"]) for d in accounts.devices(a["id"])],
                    "mainPc": with_act({}, 0) if a["role"] == "owner" else None,
                    "librarySynced": bool(lib), "libraryReceivedUtc": (lib or {}).get("receivedUtc"),
                    "serviceUrl": public_url or None, "invites": a["role"] == "owner"}

        def _libitem(self, c: AccountCtx, iid: str) -> tuple[int, dict]:
            """v1.58.1 what a synced library title's Details add to what the library already says: VNDB's page when the title is
            linked to VNDB, else the Steam store's (the full game's for a demo whose page is empty), else nothing more."""
            lib = library_get(c.store)
            it = next((i for i in (lib or {}).get("items") or [] if i.get("id") == iid), None)
            if it is None:
                return 404, {"error": "This title isn't in the library your PC shared."}
            if it.get("vnId"):
                code, d = c.app.details(it["vnId"])
                return code, ({"source": "vndb", **d} if code == 200 else d)
            if it.get("steamAppId"):
                got = steam.info(int(it["steamAppId"]), it.get("baseSteamAppId"))
                if got is None:
                    return 502, {"error": "The Steam store isn't answering. Try again in a moment."}
                return 200, {"source": "steam", **got}
            return 200, {"source": None}

        def _avatar(self, c: AccountCtx) -> tuple[int, dict]:
            uid = c.account.get("tg")  # the signed-in account's own Telegram user (checked by _app_ctx)
            if not uid:
                return 200, {"url": None, "why": "no Telegram user"}
            url, why = avatars.url_for(int(uid))
            return 200, {"url": url, "why": why}

        def _avatar_file(self, h: str) -> None:
            data = avatars.get(h)
            if data is None:
                return self._send(404, {"error": "not found"})
            self.send_response(200)
            self.send_header("Content-Type", "image/jpeg")
            self.send_header("Content-Length", str(len(data)))
            self.send_header("Cache-Control", "private, max-age=21600")
            self.send_header("X-Content-Type-Options", "nosniff")
            self.end_headers()
            self.wfile.write(data)

        def _library(self, c: AccountCtx) -> tuple[int, dict]:
            lib = library_get(c.store)
            if not lib:
                return 200, {"synced": False, "items": [], "collections": []}
            show = bool(cfg.get("show_explicit_covers", False))
            have = covers_have(c.store)  # v1.58 the PC's own cover thumbnails come first (what the PC shows), then a public address
            items = []
            for i in lib["items"]:
                explicit = is_explicit({"sexual": i.get("coverSexual"), "violence": i.get("coverViolence")})
                own = f"/app/cover/{c.account['id']}/{i['coverHash']}.jpg" if i.get("coverHash") in have else None
                cover = (own or i.get("coverUrl")) if not (explicit and not show) else None
                items.append({k: i.get(k) for k in ("id", "title", "shelf", "vnId", "gameId", "edition", "status", "favorite", "playMinutes", "lastPlayedUtc", "year",
                                                    "steamAppId", "demo", "notInstalled")}  # v1.58.1, v1.59
                             | {"cover": cover, "coverHidden": bool(i.get("coverUrl")) and cover is None})
            return 200, {"synced": True, "receivedUtc": lib["receivedUtc"], "generatedUtc": lib["generatedUtc"], "items": items, "collections": lib["collections"]}

        def _app_get(self, path: str, query: dict) -> None:
            c = self._app_ctx()
            if c is None:
                return
            ap, games = c.app, c.games
            if path == "/app/api/search":
                return self._send(*ap.search((query.get("q") or [""])[0]))
            if (m := re.fullmatch(r"/app/api/vn/(v\d+)", path)):
                return self._send(*ap.details(m.group(1)))
            if path == "/app/api/queue":
                return self._send(*ap.queue())
            if path == "/app/api/want":
                return self._send(*ap.want())
            if path == "/app/api/pulse":
                return self._send(*ap.pulse((query.get("ids") or [""])[0]))
            if path == "/app/api/me":  # v1.57 who is signed in, this account's PCs
                return self._send(200, self._me(c))
            if path == "/app/api/collections/ops":  # v1.60 my collection edits: waiting, applied, conflicts
                return self._send(200, {"ops": col_ops_list(c.store, False)})
            if path == "/app/api/library":  # v1.57 this account's synced library and collections
                return self._send(*self._library(c))
            if (m := re.fullmatch(r"/app/api/libitem/([A-Za-z0-9_:.-]{1,64})", path)):  # v1.58.1 more about one synced title
                return self._send(*self._libitem(c, m.group(1)))
            if path == "/app/api/avatar":  # v1.58.1 the signed-in user's profile photo, read by the bot
                return self._send(*self._avatar(c))
            if path == "/app/api/invites":  # v1.57 owner only: invitations and members (codes are never listed)
                if not self._owner_only(c):
                    return
                return self._send(200, {"invites": accounts.invites(), "members": accounts.members()})
            if path.startswith("/app/api/games/") and games is not None:  # v1.45 Game Shelf
                arg = lambda k: (query.get(k) or [""])[0]
                route = {"search": lambda: games.search(arg("q")), "game": lambda: games.details(arg("id")), "want": games.want,
                         "queue": games.queue, "pulse": lambda: games.pulse(arg("ids"))}.get(path[len("/app/api/games/"):])
                if route:
                    return self._send(*route())
            self._send(404, {"error": "not found"})

        # ------------------------------------------------ v1.59 sharing and friends (see Social)

        def _links(self, prefix: str, code: str) -> dict:
            name = bot_username()
            return {"link": f"https://t.me/{name}?start={prefix}_{code}" if name else None,
                    "appLink": f"https://t.me/{name}?startapp={prefix}_{code}" if name else None,
                    "webLink": (hub.app_url + f"?{'share' if prefix == 'sh' else 'friend'}={code}") if hub.app_url else None}

        def _share_cover(self, it: dict) -> dict:
            show = bool(cfg.get("show_explicit_covers", False))
            hidden = bool(it.get("cover")) and is_explicit({"sexual": it.get("coverSexual")}) and not show
            return {k: it.get(k) for k in ("title", "shelf", "vnId", "gameId", "steamAppId", "year")} | {"cover": None if hidden else it.get("cover"), "coverHidden": hidden}

        def _share_states(self, c: "AccountCtx | None", items: list[dict]) -> list[str | None]:
            """For the person looking: in their Library already, on their Want list, or neither (None)."""
            if c is None:
                return [None] * len(items)
            lib = library_get(c.store) or {}
            lib_vn = {i.get("vnId") for i in lib.get("items") or [] if i.get("vnId")}
            lib_games = {i.get("gameId") for i in lib.get("items") or [] if i.get("gameId")}
            vids = [i["vnId"] for i in items if i.get("vnId")]
            vst = c.app._states(vids) if c.app is not None and vids else {}
            gids = [i.get("gameId") or (f"steam:{i['steamAppId']}" if i.get("steamAppId") and not i.get("vnId") else None) for i in items]
            gst = c.games.states([g for g in gids if g]) if c.games is not None and any(gids) else {}
            out = []
            for it, g in zip(items, gids):
                if it.get("vnId") and it["vnId"] in lib_vn or g and g in lib_games:
                    out.append("library")
                elif it.get("vnId"):
                    s = vst.get(it["vnId"]) or {}
                    out.append("want" if s.get("saved") or s.get("status") in ("saved", "adding") else None)
                elif g:
                    s = gst.get(g) or {}
                    out.append("library" if s.get("status") == "library" else "want" if s.get("saved") or s.get("status") in ("saved", "adding") else None)
                else:
                    out.append(None)
            return out

        def _share_view(self, code: str) -> None:
            user = self._tg_user()
            if user is None:
                return
            sh = social.get_share(code, count_open=True)
            if sh is None:
                return self._send(404, {"error": "This shared link doesn't exist. Check that the whole link was copied.", "state": "missing"})
            if sh["revoked"]:
                return self._send(410, {"error": "This link has expired." if sh.get("expired") else "This shared item is no longer available: its owner turned the link off.",
                                        "state": "expired" if sh.get("expired") else "revoked"})
            a = accounts.by_tg(user["id"])
            c = hub.ctx(a) if a else None
            p = sh["payload"]
            owner = social.person(sh["owner"])
            states = self._share_states(c, p["items"])
            items = [self._share_cover(it) | {"state": st, "index": n} for n, (it, st) in enumerate(zip(p["items"], states))]
            log.info("Sharing: link #%s opened (%s)", sh["id"], "an account" if a else "no account yet")
            return self._send(200, {"kind": p["kind"], "name": p.get("name"), "shelf": p.get("shelf") or items[0]["shelf"], "from": (owner or {}).get("name") or "Someone",
                                    "mine": bool(a and a["id"] == sh["owner"]), "joined": a is not None, "imported": bool(a) and social.imported(sh["id"], a["id"]),
                                    "items": items, "createdUtc": sh["createdUtc"]})

        def _share_save_one(self, c: "AccountCtx", it: dict) -> tuple[int, dict]:
            if it.get("vnId") and c.app is not None:
                return c.app.add({"vnId": it["vnId"], "title": it["title"]})
            gid = it.get("gameId") or (f"steam:{it['steamAppId']}" if it.get("steamAppId") else None)
            if gid and c.games is not None:
                return c.games.op("add", {"gameId": gid, "title": it["title"], "year": it.get("year"), "cover": it.get("cover")})
            return 400, {"error": "This title has no VNDB or store entry, so it can't be saved to a list."}

        def _social_get(self, path: str, query: dict) -> bool:
            if (m := re.fullmatch(r"/app/api/share/([A-Za-z0-9_-]{16,40})", path)):
                self._share_view(m.group(1)); return True
            if (m := re.fullmatch(r"/app/api/friend/([A-Za-z0-9_-]{16,40})", path)):  # a friend link, before accepting
                user = self._tg_user()
                if user is None:
                    return True
                fl = social.friend_link(m.group(1))
                if fl is None:
                    self._send(404, {"error": "This friend link doesn't exist.", "state": "missing"}); return True
                a = accounts.by_tg(user["id"])
                who = social.person(fl["from"])
                state = "self" if a and a["id"] == fl["from"] else "friends" if a and social.are_friends(a["id"], fl["from"]) else fl["state"]
                self._send(200, {"from": (who or {}).get("name") or "Someone", "state": state, "joined": a is not None}); return True
            if path not in ("/app/api/shares", "/app/api/friends", "/app/api/privacy", "/app/api/friends/preview", "/app/api/users/lookup") and not re.fullmatch(r"/app/api/friends/\d+/profile", path):
                return False
            c = self._app_ctx()
            if c is None:
                return True
            a = c.account
            if path == "/app/api/shares":
                self._send(200, {"shares": [s | (self._links("sh", s["code"]) if s["code"] else {}) for s in social.shares_of(a["id"])]}); return True
            if path == "/app/api/friends":
                me = social.person(a["id"]) or {}
                self._send(200, {"friends": [self._friend_card(f) for f in social.friends_of(a["id"])],
                                 "links": social.links_of(a["id"]), "privacy": social.privacy(a["id"]),
                                 "requests": social.requests_of(a["id"]), "handle": me.get("handle"), "name": me.get("name")}); return True
            if path == "/app/api/privacy":
                self._send(200, social.privacy(a["id"])); return True
            if path == "/app/api/friends/preview":  # v1.60 my own profile exactly as a friend sees it (the same builder)
                self._send(200, self._profile_view(a["id"]) | {"preview": True}); return True
            if path == "/app/api/users/lookup":  # v1.60 an exact username, before sending a request
                if not social.lookup_allowed(a["id"]):
                    self._send(429, {"error": "Too many lookups. Wait a minute and try again."}); return True
                p = social.by_handle((query.get("handle") or [""])[0])
                if p is None:
                    self._send(200, {"found": False}); return True
                self._send(200, {"found": True, "person": social.card(p) | {"avatar": self._photo(p)}, "relation": social.relation(a["id"], p["id"])}); return True
            fid = int(re.fullmatch(r"/app/api/friends/(\d+)/profile", path).group(1))
            if not social.are_friends(a["id"], fid) or social.person(fid) is None:
                log.info("Friends: a profile request for someone who isn't a friend refused")
                self._send(404, {"error": "This person isn't on your friends list.", "state": "notFriends"}); return True
            self._send(200, self._profile_view(fid)); return True

        def _photo(self, p: dict) -> str | None:
            """v1.60 a person's photo: the one the bot reads (served here), else the address Telegram gave their Mini App."""
            url = avatars.url_for(int(p["tg"]))[0] if p.get("tg") else None
            return url or p.get("photoUrl")

        def _friend_card(self, f: dict) -> dict:
            """v1.61 a friend in a list: the card and photo, plus "live" (what runs on their PC now) under exactly the rule of their
            profile (statistics and "what I'm playing" both shared). A light card: title, shelf, catalog ids and a public cover the
            launcher already sent (no catalog lookups for a list, never the owner's own cover thumbnails or device details)."""
            out = f | {"avatar": self._photo(social.person(f["id"]) or {})}
            pv = social.privacy(f["id"])
            if pv["shareStatus"] and pv["shareStats"]:
                show = bool(cfg.get("show_explicit_covers", False))
                live = activity.live(f["id"])[:1]
                out["live"] = [{"title": p["title"], "shelf": p["shelf"], "vnId": p.get("vnId"), "gameId": p.get("gameId"),
                                "cover": p.get("cover") if p.get("cover") and (show or float(p.get("coverSexual") or 0) < 1.5) else None} for p in live]
            return out

        def _profile_view(self, fid: int) -> dict:
            """v1.60 what friends see of account fid: name, username, photo; with statistics on: titles, finished and play time per
            shelf; with "what I'm playing now" on too: the titles running on their PCs now. The friend's real view and the owner's
            "Preview what friends see" both come from here, so they can't disagree."""
            other = social.person(fid) or {"id": fid, "name": "Friend"}
            pv = social.privacy(fid)
            out = social.card(other) | {"statsShared": pv["shareStats"], "statusShared": pv["shareStatus"] and pv["shareStats"], "avatar": self._photo(other)}
            fa = accounts.get(fid)
            if pv["shareStats"]:
                lib = library_get(hub.ctx(fa).store) if fa else None
                out["synced"] = bool(lib)
                out["stats"] = library_stats(lib)
            if pv["shareStatus"] and pv["shareStats"]:  # live activity only (the launcher's running session), never a saved status; no device details
                out["live"] = [self._activity_card(hub.ctx(fa), p, False) for p in activity.live(fid)] if fa else []
            return out

        def _social_post(self, path: str) -> bool:
            share = re.fullmatch(r"/app/api/share/([A-Za-z0-9_-]{16,40})/(save|import)", path)
            friend = re.fullmatch(r"/app/api/friend/([A-Za-z0-9_-]{16,40})/(accept|decline)", path)
            mine = re.fullmatch(r"/app/api/(shares/(\d+)/revoke|friends/(\d+)/remove|friends/links/(\d+)/cancel|shares|friends/link|privacy|handle|friends/request|friends/requests/(\d+)/(accept|decline|cancel))", path)
            if not (share or friend or mine):
                return False
            user = self._tg_user()
            if user is None:
                return True
            if accounts.by_tg(user["id"]) is None:  # looking is open to everyone signed in; doing needs an account (an invitation)
                self._send(409, {"error": "Saving and adding friends need your own VN Library. Ask the person who sent this for an invitation; after you join, open this link again.",
                                 "needInvite": True}); return True
            c = self._app_ctx()
            if c is None:
                return True
            a = c.account
            try:
                body = self._body(4096)
            except (ValueError, json.JSONDecodeError):
                self._send(400, {"error": "bad body"}); return True
            if share:
                sh = social.get_share(share.group(1))
                if sh is None or sh["revoked"]:
                    self._send(410, {"error": "This shared item is no longer available: its owner turned the link off.", "state": "revoked" if sh else "missing"}); return True
                items = sh["payload"]["items"]
                if share.group(2) == "save":
                    try:
                        it = items[int(body.get("index") or 0)]
                    except (ValueError, IndexError, TypeError):
                        self._send(400, {"error": "No such title in this share."}); return True
                    code, r = self._share_save_one(c, it)
                    log.info("Sharing: a title from link #%s saved (%s)", sh["id"], r.get("result") or code)
                    self._send(code, r | {"state": self._share_states(c, [it])[0]}); return True
                if sh["payload"]["kind"] not in ("collection", "selection"):
                    self._send(400, {"error": "Only a collection or a selection can be imported."}); return True
                first = social.note_import(sh["id"], a["id"])
                if not first:
                    self._send(200, {"result": "already", "message": "You imported this collection before; nothing was added twice."}); return True
                saved = 0
                for it in items:
                    code, _ = self._share_save_one(c, it)
                    saved += code == 200
                owner = social.person(sh["owner"])
                collection_import_add(c.store, sh["id"], sh["payload"], (owner or {}).get("name"))
                log.info("Sharing: collection from link #%s imported (%d of %d titles saved; the PC makes the collection)", sh["id"], saved, len(items))
                self._send(200, {"result": "imported", "saved": saved, "count": len(items)}); return True
            if friend:
                status, inviter = social.answer_link(friend.group(1), a["id"], friend.group(2) == "accept")
                words = {"self": "That's your own friend link.", "invalid": "This friend link doesn't exist.", "used": "This friend link was already used.",
                         "expired": "This friend link has expired. Ask for a new one.", "cancelled": "This friend link was cancelled."}
                if status in words:
                    self._send(400 if status in ("self", "invalid") else 410, {"error": words[status], "state": status}); return True
                who = social.person(inviter) if inviter else None
                self._send(200, {"result": status, "name": (who or {}).get("name"), "id": inviter if status in ("accepted", "already") else None}); return True
            if path == "/app/api/shares":
                lib = library_get(c.store) or {}
                days = body.get("days")
                days = int(days) if isinstance(days, int) and days in (1, 7, 30) else None
                if body.get("kind") == "selection":  # v1.60 Share selection: titles picked on the phone, in that order (public fields only)
                    by_id = {i["id"]: i for i in lib.get("items") or []}
                    picked = []
                    for x in (body.get("items") or [])[:SHARE_MAX_ITEMS]:
                        if isinstance(x, dict) and x.get("libId") in by_id:
                            it = by_id[x["libId"]]; picked.append(it | {"cover": it.get("coverUrl")})
                        elif isinstance(x, dict):
                            picked.append({k: x.get(k) for k in ("title", "shelf", "vnId", "gameId", "steamAppId", "year", "cover")})
                    payload = share_payload({"kind": "selection", "name": body.get("name"), "shelf": body.get("shelf"), "items": picked})
                    if payload is None:
                        self._send(400, {"error": "Pick at least one title."}); return True
                    try:
                        sh = social.create_share(a["id"], payload, days)
                    except ValueError as e:
                        self._send(429, {"error": str(e)}); return True
                    self._send(200, sh | self._links("sh", sh["code"]) | {"friends": social.friends_of(a["id"])}); return True
                if body.get("kind") == "collection":
                    col = next((x for x in lib.get("collections") or [] if x.get("id") == str(body.get("collectionId") or "")), None)
                    if col is None:
                        self._send(404, {"error": "That collection isn't in the library your PC shared."}); return True
                    by_id = {i["id"]: i for i in lib.get("items") or []}
                    payload = share_payload({"kind": "collection", "name": col.get("name"), "shelf": col.get("shelf"),
                                             "items": [by_id[i] | {"cover": by_id[i].get("coverUrl")} for i in col.get("ids") or [] if i in by_id]})
                else:
                    it = next((i for i in lib.get("items") or [] if i.get("id") == str(body.get("itemId") or "")), None)
                    payload = share_payload({"kind": "title", "title": (it | {"cover": it.get("coverUrl")}) if it else {}}) if it or not body.get("vnId") else \
                        share_payload({"kind": "title", "title": {"title": body.get("title"), "vnId": body.get("vnId")}})
                if payload is None:
                    self._send(400, {"error": "Nothing to share there."}); return True
                try:
                    s = social.create_share(a["id"], payload)
                except ValueError as e:
                    self._send(429, {"error": str(e)}); return True
                self._send(200, s | self._links("sh", s["code"]) | {"friends": social.friends_of(a["id"])}); return True
            if path == "/app/api/friends/link":
                try:
                    fl = social.create_friend_link(a["id"])
                except ValueError as e:
                    self._send(429, {"error": str(e)}); return True
                self._send(200, fl | self._links("fr", fl["code"])); return True
            if path == "/app/api/privacy":
                self._send(200, social.set_privacy(a["id"], body.get("shareStats"), body.get("shareStatus"))); return True
            if path == "/app/api/handle":  # v1.60 choose (or clear) the username people add you by
                st, h = social.set_handle(a["id"], body.get("handle"))
                words = {"invalid": "Use 3–20 letters, digits or _ , starting with a letter.", "taken": "That username is taken.", "reserved": "That username is reserved."}
                self._send(200 if st == "ok" else 409 if st == "taken" else 400, {"handle": h} if st == "ok" else {"error": words[st], "state": st}); return True
            if path == "/app/api/friends/request":  # v1.60 a request to someone found by their exact username
                self._send(*self._friend_request(a["id"], body)); return True
            if mine.group(5):
                st, other = social.answer_request(a["id"], int(mine.group(5)), mine.group(6))
                if st == "gone":
                    self._send(410, {"error": "This request was already answered or cancelled.", "state": "gone"}); return True
                who = social.person(other) if other else None
                self._send(200, {"result": st, "id": other, "name": (who or {}).get("name")}); return True
            if mine.group(2):
                self._send(200, {"ok": social.revoke_share(a["id"], int(mine.group(2)))}); return True
            if mine.group(3):
                self._send(200, {"ok": social.remove_friend(a["id"], int(mine.group(3)))}); return True
            if mine.group(4):
                self._send(200, {"ok": social.cancel_link(a["id"], int(mine.group(4)))}); return True
            return False

        def _friends_launcher(self, method: str, path: str, a: dict) -> bool:
            q = urllib.parse.parse_qs(urllib.parse.urlparse(self.path).query)
            if method == "GET" and path == "/v1/friends":
                me = social.person(a["id"]) or {}
                self._send(200, {"friends": [self._friend_card(f) for f in social.friends_of(a["id"])],
                                 "requests": social.requests_of(a["id"]), "handle": me.get("handle"), "name": me.get("name"), "privacy": social.privacy(a["id"]),
                                 "links": social.links_of(a["id"])}); return True
            if method == "GET" and (m := re.fullmatch(r"/v1/friends/(\d+)/profile", path)):
                fid = int(m.group(1))
                if not social.are_friends(a["id"], fid) or social.person(fid) is None:
                    self._send(404, {"error": "This person isn't on your friends list.", "state": "notFriends"}); return True
                self._send(200, self._profile_view(fid)); return True
            if method == "GET" and path == "/v1/users/lookup":
                if not social.lookup_allowed(a["id"]):
                    self._send(429, {"error": "Too many lookups. Wait a minute and try again."}); return True
                p = social.by_handle((q.get("handle") or [""])[0])
                self._send(200, {"found": False} if p is None else {"found": True, "person": social.card(p) | {"avatar": self._photo(p)}, "relation": social.relation(a["id"], p["id"])}); return True
            if method != "POST":
                self._send(405, {"error": "method not allowed"}); return True
            try:
                body = self._body(4096)
            except (ValueError, json.JSONDecodeError):
                self._send(400, {"error": "bad body"}); return True
            if path == "/v1/friends/request":
                self._send(*self._friend_request(a["id"], body)); return True
            if path == "/v1/friends/link":
                try:
                    fl = social.create_friend_link(a["id"])
                except ValueError as e:
                    self._send(429, {"error": str(e)}); return True
                self._send(200, fl | self._links("fr", fl["code"])); return True
            if (lk := re.fullmatch(r"/v1/friends/links/(\d+)/cancel", path)):  # v1.61 the launcher cancels a pending friend link (as the Mini App)
                if not social.cancel_link(a["id"], int(lk.group(1))):
                    self._send(410, {"error": "This link was already used, cancelled or expired.", "state": "gone"}); return True
                self._send(200, {"result": "cancelled"}); return True
            m = re.fullmatch(r"/v1/friends/requests/(\d+)/(accept|decline|cancel)", path)
            if m is None:
                self._send(404, {"error": "not found"}); return True
            st, other = social.answer_request(a["id"], int(m.group(1)), m.group(2))
            if st == "gone":
                self._send(410, {"error": "This request was already answered or cancelled.", "state": "gone"}); return True
            self._send(200, {"result": st, "id": other, "name": ((social.person(other) or {}) if other else {}).get("name")}); return True

        def _friend_request(self, me: int, body: dict) -> tuple[int, dict]:
            p = social.by_handle(body.get("handle")) if body.get("handle") else None
            if p is None:
                return 404, {"error": "No one has that username.", "state": "missing"}
            st, rid = social.request(me, p["id"])
            words = {"self": "That's your own username.", "friends": f"You and {p['name']} are already friends.", "limit": "You have 30 requests waiting. Cancel some first.",
                     "missing": "No one has that username."}
            if st in words:
                return (400 if st in ("self", "missing") else 409 if st == "friends" else 429), {"error": words[st], "state": st}
            return 200, {"result": st, "requestId": rid, "person": social.card(p)}

        def _social_launcher(self, method: str, path: str) -> bool:
            """The launcher's side: share a title or collection (a snapshot it builds from explicit fields), list / turn off its links,
            and the collections imported on the phone (each becomes a new collection on the PC once)."""
            friends = path in ("/v1/friends", "/v1/friends/request", "/v1/friends/link", "/v1/users/lookup") or                 re.fullmatch(r"/v1/friends/\d+/profile|/v1/friends/requests/\d+/(accept|decline|cancel)|/v1/friends/links/\d+/cancel", path)
            if not (friends or path in ("/v1/shares", "/v1/collections/imports") or re.fullmatch(r"/v1/shares/\d+/revoke|/v1/collections/imports/\d+/ack", path)):
                return False
            c = self._launcher()
            if c is None:
                return True
            a = c.account
            if friends:  # v1.60 the launcher's Friends panel: the same account, the same rules as the Mini App
                return self._friends_launcher(method, path, a)
            if method == "GET" and path == "/v1/shares":
                self._send(200, {"shares": [s | (self._links("sh", s["code"]) if s["code"] else {}) for s in social.shares_of(a["id"])]}); return True
            if method == "GET" and path == "/v1/collections/imports":
                self._send(200, {"imports": collection_imports_pending(c.store)}); return True
            try:
                body = self._body(2 * 1024 * 1024)
            except (ValueError, json.JSONDecodeError):
                self._send(400, {"error": "bad body"}); return True
            if path == "/v1/shares":
                payload = share_payload(body)
                if payload is None:
                    self._send(400, {"error": "Nothing to share (a title needs a name; a collection a name and titles)."}); return True
                try:
                    s = social.create_share(a["id"], payload)
                except ValueError as e:
                    self._send(429, {"error": str(e)}); return True
                self._send(200, s | self._links("sh", s["code"])); return True
            if (m := re.fullmatch(r"/v1/shares/(\d+)/revoke", path)):
                self._send(200, {"ok": social.revoke_share(a["id"], int(m.group(1)))}); return True
            m = re.fullmatch(r"/v1/collections/imports/(\d+)/ack", path)
            ok = collection_import_ack(c.store, int(m.group(1)), str(body.get("result") or "created"))
            log.info("Sharing: imported collection %s made on the PC (%s)", m.group(1), str(body.get("result") or "created")[:60])
            self._send(200 if ok else 404, {"ok": ok}); return True

        def do_GET(self):
            u = urllib.parse.urlparse(self.path)
            path = u.path
            if path == "/healthz":  # liveness only: no token needed, nothing about the queue
                return self._send(200, {"ok": True})
            if path == "/app":
                self.send_response(301)
                self.send_header("Location", "/app/")
                self.send_header("Content-Length", "0")
                self.end_headers()
                return
            if path.startswith("/app/api/"):
                if self._social_get(path, urllib.parse.parse_qs(u.query)):  # v1.59
                    return
                return self._app_get(path, urllib.parse.parse_qs(u.query))
            if (m := re.fullmatch(r"/app/cover/(\d{1,9})/([0-9a-f]{32})\.jpg", path)):  # v1.58 a library cover thumbnail
                return self._cover(int(m.group(1)), m.group(2))
            if (m := re.fullmatch(r"/app/avatar/([0-9a-f]{32})\.jpg", path)):  # v1.58.1 a profile photo (the 128-bit hash is the capability)
                return self._avatar_file(m.group(1))
            if path.startswith("/app/"):
                return self._static(path[5:] or "index.html")
            if self._social_launcher("GET", path):  # v1.59 shares and imported collections (launchers before 1.59 never ask)
                return
            c = self._launcher()
            if c is None:
                return
            store, gops, games = c.store, c.gops, c.games
            if path == "/v1/health":  # v1.42: "changes" = removals waiting (VN Library 1.42 checks this between syncs)
                return self._send(200, {"ok": True, "version": VERSION, "open": len(store.open_items()), "changes": store.pending_counts()["removals"],
                                        "gameOps": gops.waiting(),  # v1.45: Game Shelf operations waiting (launchers before 1.45 ignore it)
                                        "colOps": col_ops_waiting(store),  # v1.60 collection edits from the phone waiting (launchers before 1.60 ignore it)
                                        # v1.47: ok | not_configured | invalid_credentials | unavailable | no_match, and IGDB calls since start
                                        "catalog": {"igdb": games.igdb_state, "igdbRequests": games.igdb.client.requests if games.igdb else 0},
                                        "account": {"role": c.account["role"], "name": c.account["name"]}, "library": True})  # v1.57
            if path == "/v1/items":
                return self._send(200, {"items": store.open_items()})
            if path == "/v1/collections/ops":  # v1.60 collection edits from the phone, oldest first
                return self._send(200, {"ops": col_ops_list(store, True)})
            if path == "/v1/games/ops":  # v1.45 Game Shelf: the phone's adds and removals for Want to play, oldest first
                with store._lock:
                    store.db.execute("INSERT OR REPLACE INTO meta(k,v) VALUES('games_client_utc',?)", (now_utc(),))
                return self._send(200, {"ops": gops.pending()})
            if path in ("/v1/games/catalog/search", "/v1/games/catalog/game"):  # v1.47 the launcher's catalog (same as the Mini App's)
                arg = (urllib.parse.parse_qs(u.query).get("q" if path.endswith("search") else "id") or [""])[0]
                return self._send(*(games.search(arg) if path.endswith("search") else games.details(arg)))
            if path == "/v1/games/catalog/series":  # v1.49 Game Shelf Series (launchers before 1.49 never ask)
                return self._send(*games.series((urllib.parse.parse_qs(u.query).get("id") or [""])[0]))
            if path == "/v1/games/catalog/resolve":  # v1.50 a Steam / GOG id → its IGDB game (launchers before 1.50 never ask)
                return self._send(*games.resolve_route((urllib.parse.parse_qs(u.query).get("id") or [""])[0]))
            if path == "/v1/changes":  # v1.42: removals from the phone (never listed in /v1/items, so older launchers can't take them for adds)
                with store._lock:
                    store.db.execute("INSERT OR REPLACE INTO meta(k,v) VALUES('changes_client_utc',?)", (now_utc(),))
                return self._send(200, {"changes": store.pending_changes()})
            self._send(404, {"error": "not found"})

        def do_PUT(self):
            path = urllib.parse.urlparse(self.path).path
            if path not in ("/v1/games/want", "/v1/want", "/v1/library", "/v1/covers", "/v1/activity"):
                return self._send(404, {"error": "not found"})
            c = self._launcher()
            if c is None:
                return
            if path == "/v1/activity":  # v1.60 the game this PC's launcher tracks as running (or none); a heartbeat while it runs
                try:
                    body = self._body(64 * 1024)
                    seq = int(body.get("seq"))
                    if not 0 <= seq < 2 ** 62:
                        raise ValueError("seq out of range")
                    playing = activity_title(body.get("playing")) if body.get("playing") else None
                    if body.get("playing") and playing is None:
                        raise ValueError("playing has no title")
                except (ValueError, TypeError, AttributeError, json.JSONDecodeError) as e:
                    return self._send(400, {"error": f"bad body: {e}"})
                if self._device_id is None:
                    return self._send(401, {"error": "unauthorized"})
                fresh = activity.put(c.account["id"], self._device_id, seq, playing)
                log.info("Activity: account %s device %s %s%s", c.account["id"], self._device_id,
                         f"playing ({playing['shelf']})" if playing else "idle", "" if fresh else " (older than the stored one: ignored)")
                return self._send(200, {"ok": True, "stale": not fresh, "ttl": ACTIVITY_TTL})
            if path == "/v1/library":  # v1.57 the launcher's library and collections for the Mini App (no paths, no files)
                try:
                    items, cols, gen = clean_library_snapshot(self._body(8 * 1024 * 1024))
                except (ValueError, json.JSONDecodeError) as e:
                    return self._send(400, {"error": f"bad body: {e}"})
                stored = library_put(c.store, items, cols, gen)
                # v1.58 cover thumbnails: drop the ones no title uses any more, and ask for the ones the service doesn't have yet
                refs = covers_referenced(c.store)
                pruned = covers_prune(c.store, refs)
                missing = sorted(refs - covers_have(c.store))[:2000]
                log.info("Library snapshot: %d title(s), %d collection(s)%s; covers: %d to upload, %d pruned", len(items), len(cols),
                         "" if stored else " (older than the stored one: ignored)", len(missing), pruned)
                return self._send(200, {"ok": True, "count": len(items), "stale": not stored, "missingCovers": missing})
            if path == "/v1/covers":  # v1.58 the cover thumbnails the last snapshot asked for (images only, hash-checked)
                try:
                    body = self._body(12 * 1024 * 1024)
                    entries = body.get("covers") if isinstance(body, dict) else None
                    if not isinstance(entries, list):
                        raise ValueError("covers must be a list")
                except (ValueError, json.JSONDecodeError) as e:
                    return self._send(400, {"error": f"bad body: {e}"})
                stored_n, refused = covers_put(c.store, entries, covers_referenced(c.store))
                log.info("Cover thumbnails: %d stored, %d refused", stored_n, refused)
                return self._send(200, {"ok": True, "stored": stored_n, "refused": refused})
            if path == "/v1/games/want":  # v1.45 Game Shelf's Want to play snapshot
                try:
                    gbody = self._body(4 * 1024 * 1024)
                    gitems, ggen = clean_game_snapshot(gbody)
                    glib = clean_game_library(gbody)  # v1.47
                except (ValueError, json.JSONDecodeError) as e:
                    return self._send(400, {"error": f"bad body: {e}"})
                stored = c.gops.put_want(gitems, ggen, glib)
                log.info("Want to play snapshot: %d game(s)%s%s", len(gitems), "" if glib is None else f", {len(glib)} matched library game(s)",
                         "" if stored else " (older than the stored one: ignored)")
                return self._send(200, {"ok": True, "count": len(gitems), "stale": not stored})
            try:  # v1.41: the launcher's read-only copy of Want to read, after a successful sync
                items, gen = clean_want_snapshot(self._body(8 * 1024 * 1024))
            except (ValueError, json.JSONDecodeError) as e:
                return self._send(400, {"error": f"bad body: {e}"})
            stored = c.store.put_want(items, gen)
            log.info("Want to read snapshot: %d title(s)%s", len(items), "" if stored else " (older than the stored one: ignored)")
            self._send(200, {"ok": True, "count": len(items), "stale": not stored})

        def _app_post(self, path: str) -> None:
            """v1.57 Mini App actions that aren't the queue: invitations, pairing, devices (+ the queue's own below)."""
            if path == "/app/api/invite/redeem":  # the one call a Telegram user without an account may make
                user = self._tg_user()
                if user is None:
                    return
                try:
                    body = self._body(2048)
                except (ValueError, json.JSONDecodeError):
                    return self._send(400, {"error": "bad body"})
                status, a = accounts.redeem(str(body.get("code") or "").strip(), user)
                if status in ("created", "member"):
                    if status == "created" and tg is not None and hub.app_url:
                        set_menu_button(hub.ctx(a).store, tg, int(user["id"]), hub.app_url)
                    return self._send(200, {"ok": True, "result": status, "name": a["name"]})
                words = {"invalid": "That invitation link isn't valid.", "expired": "That invitation has expired. Ask for a new one.",
                         "used": "That invitation was already used. Ask for a new one.", "revoked": "That invitation was cancelled.",
                         "disabled": "Your access to this VN Library was removed."}
                return self._send(410 if status in ("expired", "used", "revoked") else 403 if status == "disabled" else 400, {"error": words[status], "result": status})
            c = self._app_ctx()
            if c is None:
                return
            try:
                body = self._body(4096)
            except (ValueError, json.JSONDecodeError):
                return self._send(400, {"error": "bad body"})
            a = c.account
            if path == "/app/api/invites":
                if not self._owner_only(c):
                    return
                inv = accounts.create_invite(a["id"], float(body.get("hours") or INVITE_HOURS), body.get("note"))
                name = bot_username()
                link = f"https://t.me/{name}?start=inv_{inv['code']}" if name else None
                return self._send(200, {**inv, "link": link, "appLink": f"https://t.me/{name}?startapp=inv_{inv['code']}" if name else None})
            if (m := re.fullmatch(r"/app/api/invites/(\d+)/revoke", path)):
                if not self._owner_only(c):
                    return
                return self._send(200, {"ok": accounts.revoke_invite(int(m.group(1)))})
            if (m := re.fullmatch(r"/app/api/members/(\d+)/disable", path)):
                if not self._owner_only(c):
                    return
                return self._send(200, {"ok": accounts.disable(int(m.group(1)))})
            if path == "/app/api/queue/clear":  # v1.58 hide this account's finished queue entries (Recently removed or History)
                shelf, scope = str(body.get("shelf") or "vn"), str(body.get("scope") or "")
                if (shelf, scope) not in Store.QUEUE_CLEAR_KEYS:
                    return self._send(400, {"error": "Choose Recently removed or History."})
                t = c.store.clear_queue_view(shelf, scope)
                log.info("Mini App: %s %s cleared up to %s (nothing deleted; pending entries kept)", shelf, scope, t)
                return self._send(200, {"ok": True, "clearedUtc": t, "seq": c.store.seq()})
            if path == "/app/api/pairing":  # a one-time code for this account's PC
                p = accounts.new_pairing(a["id"])
                return self._send(200, {**p, "url": public_url or None, "bundle": pair_bundle(public_url, p["code"]) if public_url else None})
            if (m := re.fullmatch(r"/app/api/devices/(\d+)/revoke", path)):
                ok = accounts.revoke_device(a["id"], int(m.group(1)))
                if ok:
                    activity.clear_device(a["id"], int(m.group(1)))  # v1.60 an unpaired PC shows no activity
                return self._send(200, {"ok": ok})
            self._send(404, {"error": "not found"})

        def do_POST(self):
            path = urllib.parse.urlparse(self.path).path
            if path == "/v1/pair":  # v1.57 a launcher exchanges a one-time pairing code for its own token (no other credential)
                try:
                    body = self._body(2048)
                except (ValueError, json.JSONDecodeError):
                    return self._send(400, {"error": "bad body"})
                status, a, tok = accounts.pair(str(body.get("code") or ""), body.get("device"), self._client())
                if status == "ok":
                    return self._send(200, {"ok": True, "token": tok, "account": {"name": a["name"], "role": a["role"]}, "url": public_url or None})
                words = {"invalid": "That pairing code isn't valid.", "expired": "That pairing code has expired. Make a new one in the app.",
                         "used": "That pairing code was already used. Make a new one in the app.", "throttled": "Too many attempts. Wait a few minutes."}
                return self._send(429 if status == "throttled" else 400, {"error": words[status], "result": status})
            if path.startswith("/app/api/") and self._social_post(path):  # v1.59 sharing and friends
                return
            if self._social_launcher("POST", path):  # v1.59
                return
            if path in ("/app/api/invite/redeem", "/app/api/invites", "/app/api/pairing", "/app/api/queue/clear") or re.fullmatch(r"/app/api/(invites|members|devices)/\d+/(revoke|disable)", path):
                return self._app_post(path)
            if path == "/app/api/collections/ops":  # v1.60 make / edit / delete a collection on the phone (applied by the PC)
                c = self._app_ctx()
                if c is None:
                    return
                try:
                    body = self._body(512 * 1024)
                except (ValueError, json.JSONDecodeError):
                    return self._send(400, {"error": "bad body"})
                code, r = col_op_add(c.store, body)
                return self._send(code, r | ({"waiting": col_ops_waiting(c.store)} if code == 200 else {}))
            if path in ("/app/api/games/add", "/app/api/games/remove"):  # v1.45
                c = self._app_ctx()
                if c is None:
                    return
                if c.games is None:
                    return self._send(404, {"error": "not found"})
                try:
                    body = self._body(4096)
                except (ValueError, json.JSONDecodeError):
                    return self._send(400, {"error": "bad body"})
                return self._send(*c.games.op("add" if path.endswith("/add") else "remove", body))
            if path in ("/app/api/add", "/app/api/remove"):
                c = self._app_ctx()
                if c is None:
                    return
                try:
                    body = self._body(4096)
                except (ValueError, json.JSONDecodeError):
                    return self._send(400, {"error": "bad body"})
                return self._send(*(c.app.add(body) if path.endswith("/add") else c.app.remove(body)))
            c = self._launcher()
            if c is None:
                return
            store, gops = c.store, c.gops
            try:
                body = self._body()
            except (ValueError, json.JSONDecodeError):
                return self._send(400, {"error": "bad body"})
            if (co := re.fullmatch(r"/v1/collections/ops/(\d+)/ack", path)):  # v1.60
                ok = col_op_ack(store, int(co.group(1)), str(body.get("result") or ""), str(body.get("note") or ""))
                return self._send(200 if ok else 404, {"ok": ok})
            if (g := re.fullmatch(r"/v1/games/ops/(\d+)/ack", path)):  # v1.45
                result = body.get("result")
                if result not in ("applied", "present", "absent", "failed"):
                    return self._send(400, {"error": "result must be applied, present, absent or failed"})
                found, changed = gops.ack(int(g.group(1)), result, body.get("note"))
                if not found:
                    return self._send(404, {"error": "no such game operation"})
                log.info("game operation %s acknowledged (%s)", g.group(1), result)
                return self._send(200, {"ok": True, "changed": changed})
            if (ch := re.fullmatch(r"/v1/changes/(\d+)/ack", path)):
                result = body.get("result")
                if result not in ("applied", "absent"):
                    return self._send(400, {"error": "result must be applied or absent"})
                found, changed, restore = store.ack_change(int(ch.group(1)), result)
                if not found:
                    return self._send(404, {"error": "no such change"})
                log.info("change %s acknowledged (%s)%s", ch.group(1), result, "; Undo came first, restore queued" if restore else "")
                return self._send(200, {"ok": True, "changed": changed, "restoreQueued": restore})
            m = re.fullmatch(r"/v1/items/(\d+)/(ack|note)", path)
            if not m:
                return self._send(404, {"error": "not found"})
            item_id, op = int(m.group(1)), m.group(2)
            if op == "ack":
                result = body.get("result")
                if result not in ("imported", "present", "dismissed"):
                    return self._send(400, {"error": "result must be imported, present or dismissed"})
                # v1.42 launchers say they apply removals (an import that raced a cancel on the phone is then removed again)
                found, changed = store.ack(item_id, result, body.get("vnId"), body.get("title"), body.get("note"),
                                           removals_supported=self.headers.get("X-VNL-Removals") == "1")
                if not found:
                    return self._send(404, {"error": "no such item"})
                if changed and notify and tg and (it := store.get(item_id)) and it.get("chatId"):
                    what = {"imported": "Restored to Want to read" if it.get("origin") == "restore" else "Imported to Want to read",
                            "present": "Already saved in Want to read", "dismissed": "Dismissed in VN Library"}[result]
                    tg.send(it["chatId"], f"{what}: {it.get('label') or body.get('title') or it['url']} (#{item_id})")
                return self._send(200, {"ok": True, "changed": changed})
            note = str(body.get("note", ""))[:500]
            found, changed = store.note(item_id, note)
            if not found:
                return self._send(404, {"error": "no such item"})
            if changed and notify and tg and (it := store.get(item_id)) and it.get("chatId"):
                tg.send(it["chatId"], f"Needs attention in VN Library (#{item_id}): {note}")
            self._send(200, {"ok": True})

    return Handler

# ---------------------------------------------------------------- main


def load_config(path: str) -> dict:
    with open(path, encoding="utf-8") as f:
        cfg = json.load(f)
    cfg.setdefault("db_path", os.path.join(os.path.dirname(os.path.abspath(path)), "vnl-inbox.sqlite3"))
    cfg.setdefault("listen", "127.0.0.1:8787")
    cfg.setdefault("telegram_api_base", "https://api.telegram.org")
    cfg.setdefault("vndb_api_base", "https://api.vndb.org/kana")
    return cfg


def _write_private(path: str, cfg: dict) -> None:
    """Writes the config readable only by this account (0600 on Unix; under the user's own profile on Windows)."""
    tmp = path + ".tmp"
    fd = os.open(tmp, os.O_WRONLY | os.O_CREAT | os.O_TRUNC, 0o600)
    with os.fdopen(fd, "w", encoding="utf-8") as f:
        json.dump(cfg, f, indent=2)
    os.replace(tmp, path)


def cmd_init(a) -> int:
    if os.path.exists(a.config):
        print(f"{a.config} exists; not overwritten", file=sys.stderr)
        return 1
    cfg = {"telegram_token": "PASTE-BOT-TOKEN", "allowed_user_id": 0, "api_token": secrets.token_urlsafe(32),
           "listen": "127.0.0.1:8787", "notify_on_import": True}
    fd = os.open(a.config, os.O_WRONLY | os.O_CREAT | os.O_EXCL, 0o600)
    with os.fdopen(fd, "w", encoding="utf-8") as f:
        json.dump(cfg, f, indent=2)
    print(f"Created {a.config}. Fill in telegram_token and allowed_user_id, then run: vnl_inbox.py run --config {a.config}")
    return 0


def cmd_setup(a) -> int:
    """Interactive: the bot token is read without echo and checked with Telegram (getMe); nothing secret is printed."""
    d = os.path.dirname(os.path.abspath(a.config))
    os.makedirs(d, exist_ok=True)
    cfg = {}
    if os.path.exists(a.config):
        with open(a.config, encoding="utf-8") as f:
            cfg = json.load(f)
    cfg.setdefault("api_token", secrets.token_urlsafe(32))
    cfg.setdefault("listen", "127.0.0.1:8787")
    cfg.setdefault("notify_on_import", True)
    have = bool(cfg.get("telegram_token")) and not str(cfg["telegram_token"]).startswith("PASTE")
    tok = getpass.getpass("Bot token from @BotFather (input hidden" + ("; Enter keeps the saved one" if have else "") + "): ").strip()
    if tok:
        cfg["telegram_token"] = tok
    elif not have:
        print("No token entered; nothing changed.", file=sys.stderr)
        return 1
    try:
        me = Telegram(cfg["telegram_token"], cfg.get("telegram_api_base", "https://api.telegram.org")).call("getMe", {}, timeout=20)["result"]
        print(f"Token works: this is @{me.get('username')}.")
    except Exception as e:
        print(f"Telegram didn't accept that token ({e}); nothing saved.", file=sys.stderr)
        return 1
    cur = int(cfg.get("allowed_user_id") or 0)
    uid = input("Your numeric Telegram user id" + (f" [Enter keeps {cur}]" if cur else "") + ": ").strip()
    if uid:
        if not uid.isdigit() or int(uid) <= 0:
            print("That isn't a numeric user id; nothing saved.", file=sys.stderr)
            return 1
        cfg["allowed_user_id"] = int(uid)
    elif not cur:
        print("No user id entered; nothing saved.", file=sys.stderr)
        return 1
    _write_private(a.config, cfg)
    print(f"Saved {a.config}. Start the service with: python vnl_inbox.py run --config \"{a.config}\"")
    return 0


class ConfigError(Exception):
    pass


def _flag(v: str | None, default: bool) -> bool:
    return default if v is None or not v.strip() else v.strip().lower() in ("1", "true", "yes", "on")


def env_config(env=None) -> dict:
    """The hosted (Railway / Docker) configuration, from environment variables only. Secrets are never echoed in errors."""
    env = os.environ if env is None else env
    get = lambda k: (env.get(k) or "").strip()  # noqa: E731
    cfg: dict = {"api_token": get("VNL_API_TOKEN")}
    if len(cfg["api_token"]) < 24:
        raise ConfigError("VNL_API_TOKEN is missing or shorter than 24 characters (make one with: vnl_inbox.py new-connect-code --url ...)")
    tok, uid = get("TELEGRAM_BOT_TOKEN"), get("TELEGRAM_ALLOWED_USER_ID")
    if tok or uid:
        if not tok:
            raise ConfigError("TELEGRAM_ALLOWED_USER_ID is set but TELEGRAM_BOT_TOKEN is not")
        if not uid.isdigit() or int(uid) <= 0:
            raise ConfigError("TELEGRAM_ALLOWED_USER_ID must be your numeric Telegram user id")
        cfg["telegram_token"], cfg["allowed_user_id"] = tok, int(uid)
    port = get("PORT") or "8080"
    if not port.isdigit() or not 0 < int(port) < 65536:
        raise ConfigError(f"PORT must be a port number (got {port!r})")
    cfg["listen"] = f"{get('VNL_LISTEN_HOST') or '0.0.0.0'}:{int(port)}"
    on_railway = bool(get("RAILWAY_ENVIRONMENT") or get("RAILWAY_ENVIRONMENT_NAME") or get("RAILWAY_SERVICE_ID"))
    data = get("VNL_DATA_DIR") or get("RAILWAY_VOLUME_MOUNT_PATH") or "/data"
    if on_railway and not get("RAILWAY_VOLUME_MOUNT_PATH") and not _flag(get("VNL_ALLOW_EPHEMERAL"), False):
        raise ConfigError("no Railway volume is attached: add a volume mounted at /data (the queue must survive redeploys)")
    if not os.path.isdir(data):
        raise ConfigError(f"data directory {data} does not exist (mount the volume there or set VNL_DATA_DIR)")
    cfg["data_dir"] = data
    cfg["db_path"] = os.path.join(data, "vnl-inbox.sqlite3")
    first = get("VNL_FIRST_ITEM_ID") or "1001"
    if not first.isdigit() or int(first) < 1:
        raise ConfigError("VNL_FIRST_ITEM_ID must be a positive number")
    cfg["first_item_id"] = int(first)
    cfg["telegram_api_base"] = get("TELEGRAM_API_BASE") or "https://api.telegram.org"
    cfg["vndb_api_base"] = get("VNDB_API_BASE") or "https://api.vndb.org/kana"
    cfg["steam_store_base"] = get("STEAM_STORE_BASE") or "https://store.steampowered.com"  # v1.58.1 tests point these at a stand-in
    cfg["steam_api_base"] = get("STEAM_API_BASE") or "https://api.steampowered.com"
    cfg["notify_on_import"] = _flag(env.get("VNL_NOTIFY_ON_IMPORT"), True)
    cfg["show_explicit_covers"] = _flag(env.get("VNL_SHOW_EXPLICIT_COVERS"), False)
    # v1.41 the Mini App's address (Telegram opens only HTTPS): VNL_PUBLIC_URL, else the Railway domain
    pub = get("VNL_PUBLIC_URL") or (f"https://{get('RAILWAY_PUBLIC_DOMAIN')}" if get("RAILWAY_PUBLIC_DOMAIN") else "")
    if pub:
        if not pub.startswith("https://"):
            raise ConfigError("VNL_PUBLIC_URL must start with https:// (Telegram opens Mini Apps over HTTPS only)")
        cfg["miniapp_url"] = pub.rstrip("/") + "/app/"
        cfg["public_url"] = pub.rstrip("/")  # v1.57 the address a paired launcher uses
    cfg["miniapp_menu"] = _flag(env.get("VNL_MINIAPP_MENU"), True)
    # v1.47 IGDB (a Twitch application's Client ID and Client Secret); optional: without them Game Shelf uses the keyless sources
    cfg["igdb_client_id"], cfg["igdb_client_secret"] = get("IGDB_CLIENT_ID"), get("IGDB_CLIENT_SECRET")
    if bool(cfg["igdb_client_id"]) != bool(cfg["igdb_client_secret"]):
        log.warning("Only one of IGDB_CLIENT_ID / IGDB_CLIENT_SECRET is set: IGDB stays off until both are")
    # tests only: a local stand-in for Twitch and IGDB (fake_igdb.py). Only loopback addresses, so the secret can't be sent elsewhere.
    bases = {k: get(e) for k, e in (("igdb_api", "IGDB_TEST_API_BASE"), ("twitch_token", "IGDB_TEST_TOKEN_URL")) if get(e)}
    for k, u in bases.items():
        if not re.match(r"^http://(127\.0\.0\.1|localhost):\d+/", u):
            raise ConfigError(f"{k}: IGDB_TEST_* addresses must be http://127.0.0.1:<port>/... (tests only)")
    if bases:
        cfg["game_bases"] = bases
    return cfg


def connect_code(url: str, token: str) -> str:
    raw = json.dumps({"url": url.rstrip("/"), "token": token}, separators=(",", ":")).encode()
    return "vnlinbox1:" + base64.urlsafe_b64encode(raw).decode().rstrip("=")


def _check_service_url(url: str) -> str | None:
    u = urllib.parse.urlparse(url.strip())
    if u.scheme == "https" and u.hostname:
        return None
    if u.scheme == "http" and u.hostname in ("127.0.0.1", "localhost", "::1"):
        return None
    return "the address must be https://… (VN Library accepts plain http only for this PC's own address)"


def cmd_connect_code(a) -> int:
    if a.env:
        token = (os.environ.get("VNL_API_TOKEN") or "").strip()
        if len(token) < 24:
            print("VNL_API_TOKEN is missing or shorter than 24 characters", file=sys.stderr)
            return 2
    elif a.config:
        token = load_config(a.config)["api_token"]
    else:
        print("give --config CONFIG, or --env to use VNL_API_TOKEN", file=sys.stderr)
        return 2
    if (why := _check_service_url(a.url)):
        print(why, file=sys.stderr)
        return 2
    print(connect_code(a.url, token))
    return 0


def cmd_new_connect_code(a) -> int:
    """A new random API token for a hosted service, and the connection code that goes with it. Nothing is stored."""
    if (why := _check_service_url(a.url)):
        print(why, file=sys.stderr)
        return 2
    token = secrets.token_urlsafe(32)
    print("1. In Railway (service vn-inbox > Variables), set:")
    print(f"   VNL_API_TOKEN={token}")
    print("   and let it redeploy.")
    print("2. Then in VN Library: TV Mode > Settings > Add from phone > Paste connection code:")
    print(f"   {connect_code(a.url, token)}")
    print("The old code stops working once the new token is live. Both lines are secrets: don't share them.")
    return 0


def cmd_serve(a) -> int:
    try:
        cfg = env_config()
    except ConfigError as e:
        log.error("Not started: %s", e)
        return 2
    log.info("Hosted mode: queue at %s", cfg["db_path"])
    return serve(cfg)


def cmd_run(a) -> int:
    cfg = load_config(a.config)
    if not cfg.get("api_token") or len(cfg["api_token"]) < 24:
        print("api_token missing or too short", file=sys.stderr)
        return 2
    return serve(cfg, a.tls_cert, a.tls_key)


def _stop_on_sigterm() -> None:
    """A container stop (SIGTERM) ends serve_forever like Ctrl+C, so the database is closed cleanly."""
    def on_term(signum, frame):
        raise KeyboardInterrupt
    try:
        signal.signal(signal.SIGTERM, on_term)
    except (ValueError, OSError, AttributeError):  # not the main thread, or no SIGTERM on this platform
        pass


def set_menu_button(store: Store, tg, chat_id: int, app_url: str | None) -> None:
    """v1.41: the chat's menu button opens the Mini App (only the allowed account's chat). Without an address, a button this
    service set earlier goes back to Telegram's default (the command list), so turning the Mini App off leaves no dead button."""
    if app_url:
        if tg._try("setChatMenuButton", {"chat_id": chat_id, "menu_button": {"type": "web_app", "text": "Open VN Library", "web_app": {"url": app_url}}}):
            with store._lock:
                store.db.execute("INSERT OR REPLACE INTO meta(k,v) VALUES('menu_button',?)", (app_url,))
            log.info("Menu button opens the Mini App at %s", app_url)
    elif store.meta("menu_button"):
        if tg._try("setChatMenuButton", {"chat_id": chat_id, "menu_button": {"type": "default"}}):
            with store._lock:
                store.db.execute("DELETE FROM meta WHERE k='menu_button'")
            log.info("Menu button reset to the command list")


def serve(cfg: dict, tls_cert: str | None = None, tls_key: str | None = None) -> int:
    store = Store(cfg["db_path"], int(cfg.get("first_item_id") or 1))
    tg = None
    app = None
    stop = threading.Event()
    if cfg.get("telegram_token") and not str(cfg["telegram_token"]).startswith("PASTE") and int(cfg.get("allowed_user_id") or 0) > 0:
        tg = Telegram(cfg["telegram_token"], cfg["telegram_api_base"])
        vndb = Vndb(cfg["vndb_api_base"])
        show_explicit = bool(cfg.get("show_explicit_covers", False))
        app_url = cfg.get("miniapp_url") if cfg.get("miniapp_menu", True) else None
        app = MiniApp(store, vndb, int(cfg["allowed_user_id"]), show_explicit)
        tg._try("setMyCommands", {"commands": [{"command": "start", "description": "Open VN Library"} if app_url else
                                               {"command": "start", "description": "Menu: Search VNDB, Queue"},
                                               {"command": "queue", "description": "What is waiting and what was imported"}]})
        set_menu_button(store, tg, int(cfg["allowed_user_id"]), app_url)
    else:
        log.warning("Telegram not configured: API only")
    # v1.57 accounts: the registry beside the queue (the existing queue is the owner's, in place); every account's chat and Mini App
    accounts = Accounts(cfg.get("data_dir") or os.path.dirname(os.path.abspath(cfg["db_path"])), cfg["db_path"], int(cfg.get("allowed_user_id") or 0) or None)
    hub = Hub(accounts, store, cfg, tg, app.vndb if app else None, cfg.get("miniapp_url") if cfg.get("miniapp_menu", True) else None, owner_app=app)
    log.info("Accounts: %d (owner and invited friends)", len(accounts.members()))
    if tg is not None:
        threading.Thread(target=poll_forever, args=(store, tg, Router(hub), stop), daemon=True, name="telegram").start()
        log.info("Telegram polling started (the owner's and invited accounts' chats)")
    host, port = cfg["listen"].rsplit(":", 1)
    httpd = ThreadingHTTPServer((host, int(port)), make_handler(store, tg, cfg, app, hub))
    if tls_cert:
        ctx = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
        ctx.load_cert_chain(tls_cert, tls_key)
        httpd.socket = ctx.wrap_socket(httpd.socket, server_side=True)
    log.info("API listening on %s:%s (%s)", host, port, "TLS" if tls_cert else "plain HTTP: put it behind HTTPS")
    _stop_on_sigterm()
    try:
        httpd.serve_forever()
    except KeyboardInterrupt:
        pass
    finally:
        stop.set()
        httpd.server_close()
        log.info("Stopped")
    return 0


def main(argv=None) -> int:
    # stdout: hosts such as Railway show stderr lines as errors
    logging.basicConfig(level=logging.INFO, format="%(asctime)s %(levelname)s %(message)s", stream=sys.stdout)
    p = argparse.ArgumentParser(description="VN Library phone inbox (Telegram bot + durable link queue)")
    sub = p.add_subparsers(dest="cmd", required=True)
    for name in ("init", "setup", "run", "connect-code", "serve", "new-connect-code"):
        s = sub.add_parser(name)
        if name in ("init", "setup", "run"):
            s.add_argument("--config", required=True)
        if name == "run":
            s.add_argument("--tls-cert")
            s.add_argument("--tls-key")
        if name == "connect-code":
            s.add_argument("--config")
            s.add_argument("--env", action="store_true", help="use VNL_API_TOKEN from the environment (hosted mode)")
        if name in ("connect-code", "new-connect-code"):
            s.add_argument("--url", required=True, help="the HTTPS address VN Library uses to reach this service")
    a = p.parse_args(argv)
    return {"init": cmd_init, "setup": cmd_setup, "run": cmd_run, "connect-code": cmd_connect_code,
            "serve": cmd_serve, "new-connect-code": cmd_new_connect_code}[a.cmd](a)


if __name__ == "__main__":
    sys.exit(main())
