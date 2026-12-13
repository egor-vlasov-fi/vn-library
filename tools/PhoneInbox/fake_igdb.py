#!/usr/bin/env python3
"""A local stand-in for Twitch's token endpoint, IGDB v4 /games and its image host (v1.47 tests and smoke runs).

Answers from fixtures/igdb_silent_hill.json (real IGDB answers recorded 2026-12-10). Credentials it accepts: client id
"fake-igdb-client", secret "fake-igdb-secret". POST /_mode {"mode": "ok" | "down" | "badcreds"} switches behaviour at run time;
GET /_stats gives the request counts. Run standalone:  python fake_igdb.py --port 8866
Point vnl_inbox.py at it with game_bases {"igdb_api": "http://127.0.0.1:8866/v4", "twitch_token": "http://127.0.0.1:8866/oauth2/token"}.
"""
import argparse, json, os, re, threading, urllib.parse
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

CLIENT, SECRET, TOKEN = "fake-igdb-client", "fake-igdb-secret", "fake-igdb-access-token"
FIXTURE = os.path.join(os.path.dirname(os.path.abspath(__file__)), "fixtures", "igdb_silent_hill.json")


class FakeIgdb:
    def __init__(self, port: int = 0):
        with open(FIXTURE, encoding="utf-8") as f:
            self.data = json.load(f)
        self.mode = "ok"
        self.stats = {"token": 0, "games": 0, "image": 0}
        self.queries: list[str] = []
        owner = self

        class H(BaseHTTPRequestHandler):
            def log_message(self, *a):
                pass

            def _send(self, code, body, ctype="application/json"):
                b = body if isinstance(body, bytes) else json.dumps(body).encode()
                self.send_response(code)
                self.send_header("Content-Type", ctype)
                self.send_header("Content-Length", str(len(b)))
                self.end_headers()
                self.wfile.write(b)

            def do_GET(self):
                if self.path == "/_stats":
                    return self._send(200, {**owner.stats, "mode": owner.mode})
                if self.path.startswith("/igdb/image/upload/"):
                    owner.stats["image"] += 1
                    return self._send(200, b"\xff\xd8\xff" + b"0" * 2048, "image/jpeg")
                self._send(404, {"error": "not found"})

            def do_POST(self):
                body = self.rfile.read(int(self.headers.get("Content-Length") or 0)).decode("utf-8")
                if self.path == "/_mode":
                    owner.mode = json.loads(body).get("mode", "ok")
                    return self._send(200, {"mode": owner.mode})
                if owner.mode == "down":
                    return self._send(503, {"message": "down"})
                if self.path == "/oauth2/token":
                    owner.stats["token"] += 1
                    f = urllib.parse.parse_qs(body)
                    if owner.mode == "badcreds" or f.get("client_id") != [CLIENT] or f.get("client_secret") != [SECRET]:
                        return self._send(400, {"status": 400, "message": "invalid client secret"})
                    return self._send(200, {"access_token": TOKEN, "expires_in": 5000000, "token_type": "bearer"})
                if self.path == "/v4/external_games":  # v1.50 Steam / GOG id → IGDB game (recorded answers, else nothing)
                    owner.stats["external"] = owner.stats.get("external", 0) + 1
                    owner.queries.append(body)
                    if self.headers.get("Client-ID") != CLIENT or self.headers.get("Authorization") != f"Bearer {TOKEN}":
                        return self._send(401, {"message": "Authorization Failure"})
                    return self._send(200, owner.data.get("queries", {}).get(body, []))
                if self.path == "/v4/games":
                    owner.stats["games"] += 1
                    owner.queries.append(body)
                    if self.headers.get("Client-ID") != CLIENT or self.headers.get("Authorization") != f"Bearer {TOKEN}":
                        return self._send(401, {"message": "Authorization Failure"})
                    if body in owner.data.get("queries", {}):  # v1.49 recorded answers to exact request bodies (Series)
                        return self._send(200, owner.data["queries"][body])
                    m = re.match(r'search "([^"]*)"', body)
                    if m:
                        found = {k.lower(): r for k, r in owner.data["search"].items()}
                        return self._send(200, found.get(m.group(1).lower(), []))
                    ids = re.search(r"where id = \(?([\d,]+)\)?", body)
                    found = [owner.data["games"][i] for i in (ids.group(1).split(",") if ids else []) if i in owner.data["games"]]
                    return self._send(200, found)
                self._send(404, {"message": "not found"})

        self.httpd = ThreadingHTTPServer(("127.0.0.1", port), H)
        self.port = self.httpd.server_address[1]
        self.base = f"http://127.0.0.1:{self.port}"
        self.bases = {"igdb_api": self.base + "/v4", "twitch_token": self.base + "/oauth2/token"}

    def start(self):
        threading.Thread(target=self.httpd.serve_forever, daemon=True).start()
        return self

    def stop(self):
        self.httpd.shutdown()
        self.httpd.server_close()


if __name__ == "__main__":
    ap = argparse.ArgumentParser()
    ap.add_argument("--port", type=int, default=8866)
    a = ap.parse_args()
    f = FakeIgdb(a.port)
    print(f"fake IGDB on {f.base}", flush=True)
    f.httpd.serve_forever()
