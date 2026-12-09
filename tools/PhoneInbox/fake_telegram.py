#!/usr/bin/env python3
"""
A tiny stand-in for the Telegram Bot API (and VNDB's search), for testing vnl_inbox.py without a real bot or network.

  python3 fake_telegram.py --port 8790
  POST /control/send   {"text": "...", "from_id": 4242, "chat_type": "private"}   a message "sent" to the bot
  POST /control/tap    {"message_id": N, "data": "..."} or {"label": "Add to Want to read"} (newest message with that
                       button), optional "from_id"                                  a button tap (callback_query)
  GET  /control/sent                                                                every message the bot sent, in order
  GET  /control/messages                                                            the chat as it stands (edits/deletes applied)
  GET  /control/answers                                                             answerCallbackQuery calls
  POST /control/config {"photo_fail": bool, "vndb": "ok"|"empty"|"error"|"real"}   failure switches
  POST /control/reset                                                               forget sent messages and answers
  /bot<token>/<method>   getUpdates, sendMessage, sendPhoto, editMessageText, editMessageCaption, deleteMessage,
                         answerCallbackQuery, sendChatAction, setMyCommands, getMe
  POST /vndb/kana/vn     canned VNDB search and id answers (Fata Morgana family, screenshots; "real" forwards to api.vndb.org)
"""
import argparse, json, threading, time, urllib.request
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

updates, sent, answers = [], [], []
messages = {}          # message_id -> {"chat_id", "text"|"caption", "photo", "reply_markup", "deleted"}
cond = threading.Condition()
next_update = [1000]
next_msg = [1]
config = {"photo_fail": False, "vndb": "ok"}


def _vn(i, title, en, alt, rel, langs, length, minutes, votes, desc, sexual=0.0):
    titles = [{"title": title, "lang": "ja", "official": True}] + ([{"title": en, "lang": "en", "official": True}] if en else [])
    return {"id": i, "title": title, "alttitle": alt, "titles": titles, "olang": "ja", "released": rel, "languages": langs,
            "length": length, "length_minutes": minutes, "length_votes": votes, "developers": [{"name": "NOVECT"}],
            "image": {"url": f"https://t.vndb.org/cv/{i}.jpg", "sexual": sexual, "violence": 0}, "rating": 88, "votecount": 9000,
            "description": desc}


VNDB = [
    _vn("v12402", "Fata Morgana no Yakata", "The House in Fata Morgana", "ファタモルガーナの館", "2012-12-31", ["en", "es", "fr", "it", "ja"], 4, 2116, 900,
        "A mansion, a maid and [spoiler]a secret[/spoiler] four tragedies.\n\n[From [url=https://store.steampowered.com]Steam[/url]]"),
    _vn("v28264", "Fata Morgana no Yakata: Gendai-hen", None, "ファタモルガーナの館 現代編", "2017-03-16", ["en", "ja"], 2, 480, 120, ""),
    _vn("v18397", "Fata Morgana no Yakata -Another Episodes-", "The House in Fata Morgana: A Requiem for Innocence",
        "ファタモルガーナの館 -Another Episodes-", "2015-08-16", ["en", "ja"], 3, 830, 300, "The story of [b]Requiem[/b]."),
    _vn("v99999", "Explicit Cover Test", None, None, None, [], None, None, 0, None, sexual=2.0),
]
# v1.41 screenshots (by id lookups only, as VNDB's detail fields): one explicit, one title without any
SHOTS = {
    "v12402": [{"url": f"https://t.vndb.org/sf/0{i}/1000{i}.jpg", "thumbnail": f"https://t.vndb.org/st/0{i}/1000{i}.jpg", "dims": [1280, 720],
                "thumbnail_dims": [256, 144], "sexual": 2.0 if i == 3 else 0.0, "violence": 0.0} for i in range(1, 5)],
    "v28264": [],
}


class H(BaseHTTPRequestHandler):
    def log_message(self, *a):
        pass

    def _json(self, obj, code=200):
        b = json.dumps(obj).encode()
        self.send_response(code); self.send_header("Content-Type", "application/json"); self.send_header("Content-Length", str(len(b))); self.end_headers(); self.wfile.write(b)

    def _body(self):
        n = int(self.headers.get("Content-Length", "0") or 0)
        return json.loads(self.rfile.read(n) or b"{}")

    def do_GET(self):
        if self.path == "/control/sent":
            return self._json({"sent": sent})
        if self.path == "/control/messages":
            return self._json({"messages": [dict(id=k, **v) for k, v in messages.items() if not v.get("deleted")]})
        if self.path == "/control/answers":
            return self._json({"answers": answers})
        self._json({"ok": False}, 404)

    def _update(self, body):
        with cond:
            next_update[0] += 1
            body["update_id"] = next_update[0]
            updates.append(body)
            cond.notify_all()
        return next_update[0]

    def _new_message(self, b, photo=None):
        with cond:
            mid = next_msg[0]; next_msg[0] += 1
            m = {"chat_id": b.get("chat_id"), "text": b.get("text") if photo is None else None, "caption": b.get("caption"),
                 "photo": photo, "reply_markup": b.get("reply_markup"), "parse_mode": b.get("parse_mode")}
            messages[mid] = m
            sent.append(dict(message_id=mid, **m))
        return self._json({"ok": True, "result": {"message_id": mid}})

    def do_POST(self):
        b = self._body()
        p = self.path
        if p == "/control/send":
            uid = b.get("from_id", 4242)
            with cond:
                next_msg[0] += 1; mid = next_msg[0]
            n = self._update({"message": {"message_id": mid, "from": {"id": uid}, "chat": {"id": uid, "type": b.get("chat_type", "private")},
                                          "date": int(time.time()), "text": b.get("text", "")}})
            return self._json({"ok": True, "update_id": n})
        if p == "/control/tap":
            mid, data = b.get("message_id"), b.get("data")
            if mid is None or data is None:  # find the newest live message with a button of that label
                for k in sorted(messages, reverse=True):
                    m = messages[k]
                    if m.get("deleted"):
                        continue
                    for row in (m.get("reply_markup") or {}).get("inline_keyboard", []):
                        for x in row:
                            if b.get("label") and b["label"] in x.get("text", "") and x.get("callback_data") and data is None:
                                mid, data = k, x["callback_data"]
                    if data is not None:
                        break
            if data is None:
                return self._json({"ok": False, "description": "no such button"}, 404)
            m = messages.get(mid, {})
            uid = b.get("from_id", 4242)
            msg = {"message_id": mid, "chat": {"id": m.get("chat_id", uid), "type": b.get("chat_type", "private")}, "date": int(time.time())}
            if m.get("photo"):
                msg["photo"] = [{"file_id": "x"}]; msg["caption"] = m.get("caption")
            else:
                msg["text"] = m.get("text")
            n = self._update({"callback_query": {"id": f"cb{time.time_ns()}", "from": {"id": uid}, "message": msg, "data": data}})
            return self._json({"ok": True, "update_id": n, "message_id": mid, "data": data})
        if p == "/control/config":
            config.update(b); return self._json({"ok": True, "config": config})
        if p == "/control/reset":
            with cond:
                sent.clear(); answers.clear()
            return self._json({"ok": True})
        if p.startswith("/vndb/"):
            mode = config.get("vndb")
            if mode == "error":
                return self._json({"error": "down"}, 503)
            if mode == "real":
                req = urllib.request.Request("https://api.vndb.org/kana/vn", data=json.dumps(b).encode(), headers={"Content-Type": "application/json", "User-Agent": "vnl-inbox-test/1"})
                with urllib.request.urlopen(req, timeout=20) as r:
                    return self._json(json.loads(r.read()))
            f = b.get("filters") or ["", "", ""]
            if f[0] == "id":  # one work by id (Mini App details), with screenshots when asked for
                res = [dict(v, **({"screenshots": SHOTS.get(v["id"], [])} if "screenshots" in b.get("fields", "") else {})) for v in VNDB if v["id"] == f[2]]
                return self._json({"results": [] if mode == "empty" else res, "more": False})
            q = str(f[2]).lower()
            res = [] if mode == "empty" else [v for v in VNDB if any(w in (v["title"] + " " + " ".join(t["title"] for t in v["titles"])).lower() for w in q.split())]
            return self._json({"results": res[: b.get("results", 10)], "more": False})
        if not p.startswith("/bot"):
            return self._json({"ok": False, "description": "Not Found"}, 404)
        method = p.rsplit("/", 1)[-1]
        if method == "getUpdates":
            off = int(b.get("offset", 0)); timeout = min(float(b.get("timeout", 0)), 5)
            end = time.time() + timeout
            with cond:
                while True:
                    res = [u for u in updates if u["update_id"] >= off]
                    if res or time.time() >= end:
                        break
                    cond.wait(max(0.05, end - time.time()))
            return self._json({"ok": True, "result": res})
        if method == "sendMessage":
            return self._new_message(b)
        if method == "sendPhoto":
            if config.get("photo_fail"):
                return self._json({"ok": False, "description": "Bad Request: wrong file identifier/HTTP URL specified"}, 400)
            return self._new_message(b, photo=b.get("photo"))
        if method in ("editMessageText", "editMessageCaption"):
            m = messages.get(b.get("message_id"))
            if not m or m.get("deleted"):
                return self._json({"ok": False, "description": "Bad Request: message to edit not found"}, 400)
            if (method == "editMessageCaption") != bool(m.get("photo")):
                return self._json({"ok": False, "description": "Bad Request: there is no text in the message to edit"}, 400)
            k = "caption" if m.get("photo") else "text"
            new = b.get(k)
            if new == m.get(k) and b.get("reply_markup") == m.get("reply_markup"):
                return self._json({"ok": False, "description": "Bad Request: message is not modified"}, 400)
            m[k] = new; m["reply_markup"] = b.get("reply_markup")
            sent.append({"edited": b.get("message_id"), k: new, "reply_markup": m["reply_markup"], "chat_id": m["chat_id"]})
            return self._json({"ok": True, "result": True})
        if method == "deleteMessage":
            m = messages.get(b.get("message_id"))
            if not m or m.get("deleted"):
                return self._json({"ok": False, "description": "Bad Request: message to delete not found"}, 400)
            m["deleted"] = True
            return self._json({"ok": True, "result": True})
        if method == "answerCallbackQuery":
            answers.append({"id": b.get("callback_query_id"), "text": b.get("text")})
            return self._json({"ok": True, "result": True})
        if method == "getMe":
            return self._json({"ok": True, "result": {"id": 1, "is_bot": True, "username": "fake_vnl_bot"}})
        if method == "setChatMenuButton":
            answers.append({"menu": b})
            return self._json({"ok": True, "result": True})
        if method in ("sendChatAction", "setMyCommands"):
            return self._json({"ok": True, "result": True})
        self._json({"ok": False, "description": "unknown method"}, 404)


if __name__ == "__main__":
    ap = argparse.ArgumentParser(); ap.add_argument("--port", type=int, default=8790); a = ap.parse_args()
    ThreadingHTTPServer(("127.0.0.1", a.port), H).serve_forever()
