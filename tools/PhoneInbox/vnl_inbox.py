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
"""
from __future__ import annotations

import argparse
import base64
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
        for i in self.store.all_items():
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
            removals.append(row)
            # Recently removed: the newest removal of each work that is gone now (not saved again, not queued again)
            if c["state"] in ("applied", "absent") and c["vnId"] not in seen and (mem.get(c["vnId"]) or {}).get("status", "none") == "none":
                recently.append(row)
            seen.add(c["vnId"])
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
WEBAPP_FILES = {"index.html": "text/html; charset=utf-8", "app.js": "text/javascript; charset=utf-8", "app.css": "text/css; charset=utf-8"}
WEBAPP_CSP = ("default-src 'self'; script-src 'self' https://telegram.org; style-src 'self' 'unsafe-inline'; img-src 'self' https://t.vndb.org data:; "
              "connect-src 'self'; base-uri 'none'; form-action 'none'; frame-ancestors 'self' https://web.telegram.org https://*.telegram.org")

# ---------------------------------------------------------------- API


def make_handler(store: Store, tg: Telegram | None, cfg: dict, app: MiniApp | None = None):
    token = cfg["api_token"].encode()
    notify = bool(cfg.get("notify_on_import", True))
    bot_token = str(cfg.get("telegram_token") or "")
    allowed = int(cfg.get("allowed_user_id") or 0)

    class Handler(BaseHTTPRequestHandler):
        server_version = "vnl-inbox"
        sys_version = ""

        def log_message(self, fmt, *args):  # never logs headers (the token) or bodies
            log.info("%s %s -> %s", self.command, self.path.split("?")[0], args[1] if len(args) > 1 else "")

        def _auth(self) -> bool:
            h = self.headers.get("Authorization", "")
            ok = h.startswith("Bearer ") and hmac.compare_digest(h[7:].strip().encode(), token)
            if not ok:
                self._send(401, {"error": "unauthorized"})
            return ok

        def _send(self, code: int, obj: dict) -> None:
            b = json.dumps(obj, ensure_ascii=False).encode()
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
            b = json.loads(self.rfile.read(n).decode() or "{}") if n else {}
            if not isinstance(b, dict):
                raise ValueError("body must be an object")
            return b

        # -- v1.41 Mini App: static page (public, holds no data) and its API (Telegram initData of the allowed account)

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

        def _app_user(self) -> bool:
            if app is None or not bot_token or allowed <= 0:
                self._send(503, {"error": "The Mini App needs the Telegram bot settings on this service."})
                return False
            user = check_init_data(self.headers.get("X-Telegram-Init-Data", ""), bot_token)
            if user is None:
                self._send(401, {"error": "Open VN Library from the bot in Telegram (the session is missing or expired)."})
                return False
            if user["id"] != allowed:
                log.info("Mini App call from an unauthorized account refused")
                self._send(403, {"error": "This VN Library belongs to another Telegram account."})
                return False
            return True

        def _app_get(self, path: str, query: dict) -> None:
            if not self._app_user():
                return
            if path == "/app/api/search":
                return self._send(*app.search((query.get("q") or [""])[0]))
            if (m := re.fullmatch(r"/app/api/vn/(v\d+)", path)):
                return self._send(*app.details(m.group(1)))
            if path == "/app/api/queue":
                return self._send(*app.queue())
            if path == "/app/api/want":
                return self._send(*app.want())
            if path == "/app/api/pulse":
                return self._send(*app.pulse((query.get("ids") or [""])[0]))
            self._send(404, {"error": "not found"})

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
                return self._app_get(path, urllib.parse.parse_qs(u.query))
            if path.startswith("/app/"):
                return self._static(path[5:] or "index.html")
            if not self._auth():
                return
            if path == "/v1/health":  # v1.42: "changes" = removals waiting (VN Library 1.42 checks this between syncs)
                return self._send(200, {"ok": True, "version": VERSION, "open": len(store.open_items()), "changes": store.pending_counts()["removals"]})
            if path == "/v1/items":
                return self._send(200, {"items": store.open_items()})
            if path == "/v1/changes":  # v1.42: removals from the phone (never listed in /v1/items, so older launchers can't take them for adds)
                with store._lock:
                    store.db.execute("INSERT OR REPLACE INTO meta(k,v) VALUES('changes_client_utc',?)", (now_utc(),))
                return self._send(200, {"changes": store.pending_changes()})
            self._send(404, {"error": "not found"})

        def do_PUT(self):
            if urllib.parse.urlparse(self.path).path != "/v1/want":
                return self._send(404, {"error": "not found"})
            if not self._auth():
                return
            try:  # v1.41: the launcher's read-only copy of Want to read, after a successful sync
                items, gen = clean_want_snapshot(self._body(8 * 1024 * 1024))
            except (ValueError, json.JSONDecodeError) as e:
                return self._send(400, {"error": f"bad body: {e}"})
            stored = store.put_want(items, gen)
            log.info("Want to read snapshot: %d title(s)%s", len(items), "" if stored else " (older than the stored one: ignored)")
            self._send(200, {"ok": True, "count": len(items), "stale": not stored})

        def do_POST(self):
            path = urllib.parse.urlparse(self.path).path
            if path in ("/app/api/add", "/app/api/remove"):
                if not self._app_user():
                    return
                try:
                    body = self._body(4096)
                except (ValueError, json.JSONDecodeError):
                    return self._send(400, {"error": "bad body"})
                return self._send(*(app.add(body) if path.endswith("/add") else app.remove(body)))
            if not self._auth():
                return
            try:
                body = self._body()
            except (ValueError, json.JSONDecodeError):
                return self._send(400, {"error": "bad body"})
            if (c := re.fullmatch(r"/v1/changes/(\d+)/ack", path)):
                result = body.get("result")
                if result not in ("applied", "absent"):
                    return self._send(400, {"error": "result must be applied or absent"})
                found, changed, restore = store.ack_change(int(c.group(1)), result)
                if not found:
                    return self._send(404, {"error": "no such change"})
                log.info("change %s acknowledged (%s)%s", c.group(1), result, "; Undo came first, restore queued" if restore else "")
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
    cfg["notify_on_import"] = _flag(env.get("VNL_NOTIFY_ON_IMPORT"), True)
    cfg["show_explicit_covers"] = _flag(env.get("VNL_SHOW_EXPLICIT_COVERS"), False)
    # v1.41 the Mini App's address (Telegram opens only HTTPS): VNL_PUBLIC_URL, else the Railway domain
    pub = get("VNL_PUBLIC_URL") or (f"https://{get('RAILWAY_PUBLIC_DOMAIN')}" if get("RAILWAY_PUBLIC_DOMAIN") else "")
    if pub:
        if not pub.startswith("https://"):
            raise ConfigError("VNL_PUBLIC_URL must start with https:// (Telegram opens Mini Apps over HTTPS only)")
        cfg["miniapp_url"] = pub.rstrip("/") + "/app/"
    cfg["miniapp_menu"] = _flag(env.get("VNL_MINIAPP_MENU"), True)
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
        bot = Bot(store, tg, int(cfg["allowed_user_id"]), vndb, show_explicit, app_url)
        tg._try("setMyCommands", {"commands": [{"command": "start", "description": "Open VN Library"} if app_url else
                                               {"command": "start", "description": "Menu: Search VNDB, Queue"},
                                               {"command": "queue", "description": "What is waiting and what was imported"}]})
        set_menu_button(store, tg, int(cfg["allowed_user_id"]), app_url)
        threading.Thread(target=poll_forever, args=(store, tg, bot, stop), daemon=True, name="telegram").start()
        log.info("Telegram polling started for one authorized account")
    else:
        log.warning("Telegram not configured: API only")
    host, port = cfg["listen"].rsplit(":", 1)
    httpd = ThreadingHTTPServer((host, int(port)), make_handler(store, tg, cfg, app))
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
