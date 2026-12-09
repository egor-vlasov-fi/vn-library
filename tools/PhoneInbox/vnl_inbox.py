#!/usr/bin/env python3
"""
VN Library phone inbox: a private Telegram bot and a durable link queue that runs on an always-on host.

You send a VNDB or Steam link to your bot while your PC is off; the bot stores it in a SQLite queue and replies that it was
stored. The next time VN Library starts online it fetches the open items, saves each title to Want to read locally, and only
then acknowledges the item here. Your library, saves and Want to read list never leave the PC: this service only knows the
links you sent and their import state.

Standard library only (Python 3.10+). One file. Telegram is read with long polling (outbound HTTPS only, no webhook or public
Telegram endpoint needed). The launcher talks to the small HTTP API below with a bearer token; put it behind HTTPS (Caddy,
nginx or a Cloudflare Tunnel) or use --tls-cert/--tls-key.

Commands
  python3 vnl_inbox.py init   --config CONFIG     create a config with a new random API token (edit the Telegram fields)
  python3 vnl_inbox.py run    --config CONFIG     run the bot and the API (until stopped)
  python3 vnl_inbox.py connect-code --config CONFIG --url https://inbox.example.org
                                                  print the connection code to paste into VN Library (contains the token)

Config (JSON, keep it private: chmod 600):
  telegram_token      the bot token from @BotFather
  allowed_user_id     your numeric Telegram user id (messages from anyone else are ignored without a reply)
  api_token           random secret the launcher sends as "Authorization: Bearer ..."
  db_path             SQLite file (default: next to the config)
  listen              "127.0.0.1:8787" (default)
  telegram_api_base   default "https://api.telegram.org" (tests point it at a fake)
  notify_on_import    true: the bot tells you when VN Library imported (or could not resolve) a link

API (all JSON; every call needs the bearer token)
  GET  /v1/health                         {"ok": true, "version": 1, "open": N}
  GET  /v1/items                          {"items": [open items, oldest first]}
  POST /v1/items/<id>/ack   {"result": "imported"|"present"|"dismissed", "vnId"?, "title"?, "note"?}
  POST /v1/items/<id>/note  {"note": "..."}            (stays open; shown by /status)
"""
from __future__ import annotations

import argparse
import base64
import hmac
import json
import logging
import os
import re
import secrets
import sqlite3
import ssl
import sys
import threading
import time
import urllib.error
import urllib.parse
import urllib.request
from datetime import datetime, timezone
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

VERSION = 1
log = logging.getLogger("vnl-inbox")

# ---------------------------------------------------------------- links

_VNDB = re.compile(r"(?:https?://)?(?:www\.)?vndb\.org/(v\d+)\b", re.I)
_STEAM = re.compile(r"(?:https?://)?(?:store\.steampowered\.com|steamcommunity\.com)/app/(\d+)\b|(?:https?://)?s\.team/a/(\d+)\b", re.I)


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

# ---------------------------------------------------------------- store


class Store:
    """The durable queue. One SQLite file, WAL; every change is one transaction."""

    def __init__(self, path: str):
        self.path = path
        self._lock = threading.Lock()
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
        """)

    def meta(self, k: str, default: str | None = None) -> str | None:
        r = self.db.execute("SELECT v FROM meta WHERE k=?", (k,)).fetchone()
        return r[0] if r else default

    def receive(self, update_id: int, chat_id: int, links: list[tuple[str, str, str]]) -> list[dict]:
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
                    prev = self.db.execute("SELECT id, state, title FROM items WHERE key=? AND state!='dismissed' ORDER BY id DESC LIMIT 1", (key,)).fetchone()
                    if prev:
                        results.append({"id": prev[0], "url": url, "dup": True, "state": prev[1], "title": prev[2]})
                        continue
                    cur = self.db.execute("INSERT INTO items(kind,key,url,received_utc,update_id,chat_id) VALUES(?,?,?,?,?,?)",
                                          (kind, key, url, now_utc(), update_id, chat_id))
                    results.append({"id": cur.lastrowid, "url": url, "dup": False, "state": "open", "title": None})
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
        r = self.db.execute("SELECT id,kind,key,url,state,note,vn_id,title,chat_id FROM items WHERE id=?", (item_id,)).fetchone()
        return None if not r else dict(zip(["id", "kind", "key", "url", "state", "note", "vnId", "title", "chatId"], r))

    def ack(self, item_id: int, result: str, vn_id: str | None, title: str | None, note: str | None) -> tuple[bool, bool]:
        """(found, changed). Acknowledging again is harmless (idempotent)."""
        with self._lock:
            r = self.db.execute("SELECT state FROM items WHERE id=?", (item_id,)).fetchone()
            if not r:
                return False, False
            if r[0] != "open":
                return True, False
            self.db.execute("UPDATE items SET state=?, vn_id=?, title=?, note=COALESCE(?, note), done_utc=? WHERE id=?",
                            (result, vn_id, title, note, now_utc(), item_id))
            return True, True

    def note(self, item_id: int, note: str) -> tuple[bool, bool]:
        with self._lock:
            r = self.db.execute("SELECT state, note FROM items WHERE id=?", (item_id,)).fetchone()
            if not r:
                return False, False
            changed = r[0] == "open" and r[1] != note
            self.db.execute("UPDATE items SET note=?, attempts=attempts+1 WHERE id=? AND state='open'", (note, item_id))
            return True, changed

    def counts(self) -> dict:
        return {s: n for s, n in self.db.execute("SELECT state, COUNT(*) FROM items GROUP BY state")}

    def recent(self, n: int = 8) -> list[tuple]:
        return self.db.execute("SELECT id,state,url,title,note FROM items ORDER BY id DESC LIMIT ?", (n,)).fetchall()

# ---------------------------------------------------------------- telegram


class Telegram:
    def __init__(self, token: str, base: str = "https://api.telegram.org"):
        self._base = f"{base.rstrip('/')}/bot{token}/"

    def call(self, method: str, payload: dict, timeout: float = 70) -> dict:
        data = json.dumps(payload).encode()
        req = urllib.request.Request(self._base + method, data=data, headers={"Content-Type": "application/json"})
        with urllib.request.urlopen(req, timeout=timeout) as r:
            body = json.loads(r.read().decode())
        if not body.get("ok"):
            raise RuntimeError(f"Telegram {method}: {body.get('description')}")
        return body

    def send(self, chat_id: int, text: str) -> None:
        try:
            self.call("sendMessage", {"chat_id": chat_id, "text": text, "disable_web_page_preview": True}, timeout=20)
        except Exception as e:  # a lost confirmation never loses the stored link
            log.warning("reply not sent: %s", type(e).__name__)


HELP = ("Send me a VNDB or Steam link (vndb.org/v… or store.steampowered.com/app/…). I keep it until VN Library starts online "
        "and adds it to Want to read.\n/status shows what is waiting.")


def handle_update(store: Store, tg: Telegram, allowed_user: int, upd: dict) -> None:
    uid = int(upd.get("update_id", 0))
    msg = upd.get("message") or upd.get("edited_message")
    sender = (msg or {}).get("from", {}).get("id")
    chat_id = (msg or {}).get("chat", {}).get("id")
    if not msg or sender != allowed_user or (msg.get("chat", {}).get("type") != "private"):
        if msg and sender != allowed_user:
            log.info("update %s from an unauthorized account ignored", uid)
        store.skip_update(uid)
        return
    text = msg.get("text") or msg.get("caption") or ""
    for e in (msg.get("entities") or []) + (msg.get("caption_entities") or []):
        if e.get("type") == "text_link" and e.get("url"):
            text += " " + e["url"]
    if text.strip().startswith("/status"):
        store.skip_update(uid)
        c = store.counts()
        lines = [f"Waiting: {c.get('open', 0)} · imported: {c.get('imported', 0) + c.get('present', 0)} · dismissed: {c.get('dismissed', 0)}"]
        for i, st, url, title, note in store.recent():
            lines.append(f"#{i} {st}: {title or url}" + (f" — {note}" if note and st == 'open' else ""))
        tg.send(chat_id, "\n".join(lines))
        return
    links = parse_links(text)
    if not links:
        store.skip_update(uid)
        tg.send(chat_id, HELP)
        return
    stored = store.receive(uid, chat_id, links)
    if not stored:
        return  # already processed (a repeated update after a restart)
    replies = []
    for s in stored:
        if not s["dup"]:
            replies.append(f"Stored #{s['id']}: {s['url']}\nIt will be added to Want to read the next time VN Library starts online.")
        elif s["state"] == "open":
            replies.append(f"Already waiting as #{s['id']}: {s['url']}")
        else:
            replies.append(f"Already added earlier (#{s['id']}): {s['title'] or s['url']}")
    log.info("update %s: %d link(s), %d new", uid, len(stored), sum(1 for s in stored if not s["dup"]))
    tg.send(chat_id, "\n\n".join(replies))


def poll_forever(store: Store, tg: Telegram, allowed_user: int, stop: threading.Event) -> None:
    backoff = 1.0
    while not stop.is_set():
        try:
            offset = int(store.meta("last_update_id", "0") or 0) + 1
            body = tg.call("getUpdates", {"offset": offset, "timeout": 50, "allowed_updates": ["message", "edited_message"]})
            for upd in body.get("result", []):
                handle_update(store, tg, allowed_user, upd)
            backoff = 1.0
        except Exception as e:
            log.warning("Telegram poll failed (%s); retrying in %.0f s", type(e).__name__, backoff)
            stop.wait(backoff)
            backoff = min(backoff * 2, 60)

# ---------------------------------------------------------------- API


def make_handler(store: Store, tg: Telegram | None, cfg: dict):
    token = cfg["api_token"].encode()
    notify = bool(cfg.get("notify_on_import", True))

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
            b = json.dumps(obj).encode()
            self.send_response(code)
            self.send_header("Content-Type", "application/json")
            self.send_header("Content-Length", str(len(b)))
            self.send_header("Cache-Control", "no-store")
            self.end_headers()
            self.wfile.write(b)

        def _body(self) -> dict:
            n = int(self.headers.get("Content-Length", "0") or 0)
            if n > 65536:
                raise ValueError("body too large")
            return json.loads(self.rfile.read(n).decode() or "{}") if n else {}

        def do_GET(self):
            if not self._auth():
                return
            path = urllib.parse.urlparse(self.path).path
            if path == "/v1/health":
                return self._send(200, {"ok": True, "version": VERSION, "open": len(store.open_items())})
            if path == "/v1/items":
                return self._send(200, {"items": store.open_items()})
            self._send(404, {"error": "not found"})

        def do_POST(self):
            if not self._auth():
                return
            m = re.fullmatch(r"/v1/items/(\d+)/(ack|note)", urllib.parse.urlparse(self.path).path)
            if not m:
                return self._send(404, {"error": "not found"})
            try:
                body = self._body()
            except (ValueError, json.JSONDecodeError):
                return self._send(400, {"error": "bad body"})
            item_id, op = int(m.group(1)), m.group(2)
            if op == "ack":
                result = body.get("result")
                if result not in ("imported", "present", "dismissed"):
                    return self._send(400, {"error": "result must be imported, present or dismissed"})
                found, changed = store.ack(item_id, result, body.get("vnId"), body.get("title"), body.get("note"))
                if not found:
                    return self._send(404, {"error": "no such item"})
                if changed and notify and tg and (it := store.get(item_id)) and it.get("chatId"):
                    what = {"imported": "Added to Want to read", "present": "Already in Want to read", "dismissed": "Dismissed in VN Library"}[result]
                    tg.send(it["chatId"], f"{what}: {body.get('title') or it['url']} (#{item_id})")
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
    return cfg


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


def cmd_connect_code(a) -> int:
    cfg = load_config(a.config)
    raw = json.dumps({"url": a.url.rstrip("/"), "token": cfg["api_token"]}, separators=(",", ":")).encode()
    print("vnlinbox1:" + base64.urlsafe_b64encode(raw).decode().rstrip("="))
    return 0


def cmd_run(a) -> int:
    cfg = load_config(a.config)
    if not cfg.get("api_token") or len(cfg["api_token"]) < 24:
        print("api_token missing or too short", file=sys.stderr)
        return 2
    store = Store(cfg["db_path"])
    tg = None
    stop = threading.Event()
    if cfg.get("telegram_token") and not str(cfg["telegram_token"]).startswith("PASTE") and int(cfg.get("allowed_user_id") or 0) > 0:
        tg = Telegram(cfg["telegram_token"], cfg["telegram_api_base"])
        threading.Thread(target=poll_forever, args=(store, tg, int(cfg["allowed_user_id"]), stop), daemon=True, name="telegram").start()
        log.info("Telegram polling started for one authorized account")
    else:
        log.warning("Telegram not configured: API only")
    host, port = cfg["listen"].rsplit(":", 1)
    httpd = ThreadingHTTPServer((host, int(port)), make_handler(store, tg, cfg))
    if a.tls_cert:
        ctx = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
        ctx.load_cert_chain(a.tls_cert, a.tls_key)
        httpd.socket = ctx.wrap_socket(httpd.socket, server_side=True)
    log.info("API listening on %s:%s (%s)", host, port, "TLS" if a.tls_cert else "plain HTTP: put it behind HTTPS")
    try:
        httpd.serve_forever()
    except KeyboardInterrupt:
        pass
    finally:
        stop.set()
        httpd.server_close()
    return 0


def main(argv=None) -> int:
    logging.basicConfig(level=logging.INFO, format="%(asctime)s %(levelname)s %(message)s")
    p = argparse.ArgumentParser(description="VN Library phone inbox (Telegram bot + durable link queue)")
    sub = p.add_subparsers(dest="cmd", required=True)
    for name in ("init", "run", "connect-code"):
        s = sub.add_parser(name)
        s.add_argument("--config", required=True)
        if name == "run":
            s.add_argument("--tls-cert")
            s.add_argument("--tls-key")
        if name == "connect-code":
            s.add_argument("--url", required=True, help="the HTTPS address VN Library uses to reach this service")
    a = p.parse_args(argv)
    return {"init": cmd_init, "run": cmd_run, "connect-code": cmd_connect_code}[a.cmd](a)


if __name__ == "__main__":
    sys.exit(main())
