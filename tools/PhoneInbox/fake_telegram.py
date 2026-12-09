#!/usr/bin/env python3
"""
A tiny stand-in for the Telegram Bot API, for testing vnl_inbox.py without a real bot or network.

  python3 fake_telegram.py --port 8790
  POST /control/send   {"text": "...", "from_id": 4242, "chat_type": "private"}   a message "sent" to the bot
  GET  /control/sent                                                               what the bot replied (sendMessage calls)
  /bot<token>/getUpdates, /bot<token>/sendMessage                                  the two methods vnl_inbox.py uses
"""
import argparse, json, threading, time
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

updates, sent = [], []
cond = threading.Condition()
next_id = [1000]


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
        self._json({"ok": False}, 404)

    def do_POST(self):
        b = self._body()
        if self.path == "/control/send":
            with cond:
                next_id[0] += 1
                uid = b.get("from_id", 4242)
                updates.append({"update_id": next_id[0], "message": {"message_id": next_id[0], "from": {"id": uid}, "chat": {"id": uid, "type": b.get("chat_type", "private")},
                                                                     "date": int(time.time()), "text": b.get("text", "")}})
                cond.notify_all()
            return self._json({"ok": True, "update_id": next_id[0]})
        if self.path.endswith("/getUpdates"):
            off = int(b.get("offset", 0)); timeout = min(float(b.get("timeout", 0)), 5)
            end = time.time() + timeout
            with cond:
                while True:
                    res = [u for u in updates if u["update_id"] >= off]
                    if res or time.time() >= end:
                        break
                    cond.wait(max(0.05, end - time.time()))
            return self._json({"ok": True, "result": res})
        if self.path.endswith("/sendMessage"):
            sent.append({"chat_id": b.get("chat_id"), "text": b.get("text")})
            return self._json({"ok": True, "result": {"message_id": len(sent)}})
        self._json({"ok": False, "description": "unknown method"}, 404)


if __name__ == "__main__":
    ap = argparse.ArgumentParser(); ap.add_argument("--port", type=int, default=8790); a = ap.parse_args()
    ThreadingHTTPServer(("127.0.0.1", a.port), H).serve_forever()
