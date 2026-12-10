# A local stand-in for Steam's Web API (IPlayerService/GetOwnedGames), for VNLIBRARY_DEBUG_STEAM_API. Port in argv[1]; mode file
# argv[2] holds "ok" | "fail" | "private" | "denied". Logs each request without the key.
import http.server, json, sys, urllib.parse
port, modef = int(sys.argv[1]), sys.argv[2]
GAMES = [{"appid": 440, "name": "Team Fortress 2", "playtime_forever": 6120, "rtime_last_played": 1733000000},
         {"appid": 220, "name": "Half-Life 2", "playtime_forever": 900},
         {"appid": 108600, "name": "Project Zomboid", "playtime_forever": 30000},
         {"appid": 292030, "name": "The Witcher 3: Wild Hunt", "playtime_forever": 0},
         {"appid": 331470, "name": "Everlasting Summer", "playtime_forever": 600},
         {"appid": 1091500, "name": "Cyberpunk 2077", "playtime_forever": 0}]
class H(http.server.BaseHTTPRequestHandler):
    def do_GET(self):
        u = urllib.parse.urlparse(self.path); q = urllib.parse.parse_qs(u.query)
        mode = open(modef).read().strip()
        sys.stderr.write(f"GET {u.path} steamid={q.get('steamid')} appinfo={q.get('include_appinfo')} key={'yes' if q.get('key') else 'no'} mode={mode}\n")
        if mode == 'fail': self.send_response(503); self.end_headers(); return
        if mode == 'denied': self.send_response(403); self.end_headers(); return
        body = {"response": {}} if mode == 'private' else {"response": {"game_count": len(GAMES), "games": GAMES}}
        b = json.dumps(body).encode(); self.send_response(200); self.send_header('Content-Type', 'application/json'); self.send_header('Content-Length', str(len(b))); self.end_headers(); self.wfile.write(b)
    def log_message(self, *a): pass
http.server.ThreadingHTTPServer(('127.0.0.1', port), H).serve_forever()
