"""v1.60 live activity: each paired PC's launcher reports the game it tracks as running (python test_v160_activity.py)."""
import json, os, sys, time, unittest

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import vnl_inbox as v  # noqa: E402
from test_vnl_inbox import ME  # noqa: E402
from test_v157_accounts import API, FRIEND  # noqa: E402
from test_v159_social import SocialBase  # noqa: E402

SH2 = {"title": "Silent Hill 2", "shelf": "games", "gameId": "igdb:481", "libId": "468d152a243242f1a3ad2bd637192fcb", "startedUtc": "2026-12-13T21:21:21Z",
       # what a careless client might add: all dropped
       "exePath": "C:\\Games\\SH_2_DC\\sh2pc.exe", "arguments": "-w", "device": "GAMING-PC", "pid": 8512, "process": "sh2pc.exe"}
TSUI = {"title": "Tsui no Sora Remake", "shelf": "vn", "vnId": "v19", "cover": "https://t.vndb.org/cv/1/1.jpg", "libId": "0" * 32}
LEAKS = ("sh2pc", "SH_2_DC", "GAMING-PC", "8512", "-w\"", "Friend PC", "exePath", "device\"")


class ActivityTests(SocialBase):
    def put(self, seq, playing, token=API):
        return self.s.call("PUT", "/v1/activity", {"seq": seq, "playing": playing}, token=token)

    def befriend(self):
        fl = self.s.call("POST", "/app/api/friends/link", {}, user=ME)[1]
        owner_id = self.s.call("POST", f"/app/api/friend/{fl['code']}/accept", {}, user=FRIEND)[1]["id"]
        return owner_id

    def main_pc(self):
        return self.s.call("GET", "/app/api/me", user=ME)[1]["mainPc"]

    def test_reading_status_is_not_activity_and_the_running_game_is(self):
        # the reported case: Tsui no Sora marked Reading in the library, Silent Hill 2 running
        lib = self.s.call("GET", "/app/api/library", user=ME)[1]
        self.assertIn("Reading", [i["status"] for i in lib["items"]])
        owner_id = self.befriend()
        self.s.call("POST", "/app/api/privacy", {"shareStats": True, "shareStatus": True}, user=ME)
        self.assertEqual(self.main_pc()["activity"], "unknown")  # never reported (an older launcher)
        p = self.s.call("GET", f"/app/api/friends/{owner_id}/profile", user=FRIEND)[1]
        self.assertEqual(p["live"], [])
        self.assertEqual(self.put(1000, SH2)[0], 200)
        mp = self.main_pc()
        self.assertEqual((mp["activity"], mp["playing"]["title"], mp["playing"]["libId"]), ("playing", "Silent Hill 2", SH2["libId"]))
        p = self.s.call("GET", f"/app/api/friends/{owner_id}/profile", user=FRIEND)[1]
        self.assertEqual([x["title"] for x in p["live"]], ["Silent Hill 2"])
        self.assertEqual(p["live"][0]["gameId"], "igdb:481")
        self.assertNotIn("libId", p["live"][0])
        text = json.dumps(p) + json.dumps(self.s.call("GET", "/app/api/me", user=ME)[1]["mainPc"])
        for s in LEAKS:
            self.assertNotIn(s, text, f"{s} leaked")
        stored = self.s.accounts.db.execute("SELECT playing FROM activity").fetchone()[0]
        for s in LEAKS:
            self.assertNotIn(s, stored, f"{s} stored")
        # exit: cleared
        self.assertEqual(self.put(1001, None)[0], 200)
        self.assertEqual((self.main_pc()["activity"], self.main_pc()["playing"]), ("idle", None))
        self.assertEqual(self.s.call("GET", f"/app/api/friends/{owner_id}/profile", user=FRIEND)[1]["live"], [])

    def test_out_of_order_and_quick_switch(self):
        self.put(2000, TSUI)
        self.put(2002, SH2)                     # switched games
        c, r = self.put(2001, None)             # the first game's exit arrives late
        self.assertEqual((c, r["stale"]), (200, True))
        self.assertEqual(self.main_pc()["playing"]["title"], "Silent Hill 2")
        self.put(2003, None)
        self.assertIsNone(self.main_pc()["playing"])

    def test_stale_heartbeat_and_unpaired_device(self):
        self.put(3000, SH2, token=self.friend_token)
        me = self.s.call("GET", "/app/api/me", user=FRIEND)[1]
        dev = me["devices"][0]
        self.assertEqual((dev["activity"], dev["playing"]["title"]), ("playing", "Silent Hill 2"))
        self.assertIsNone(me["mainPc"])  # only the owner has a main PC
        # no heartbeat for longer than the TTL: stale, nothing shown
        self.s.accounts.db.execute("UPDATE activity SET updated_ts=updated_ts-?", (v.ACTIVITY_TTL + 5,))
        dev = self.s.call("GET", "/app/api/me", user=FRIEND)[1]["devices"][0]
        self.assertEqual((dev["activity"], dev["playing"]), ("stale", None))
        self.put(3001, SH2, token=self.friend_token)  # heartbeat again
        self.assertEqual(self.s.call("GET", "/app/api/me", user=FRIEND)[1]["devices"][0]["activity"], "playing")
        # unpaired: the record goes and the old token can't write a new one
        self.assertTrue(self.s.call("POST", f"/app/api/devices/{dev['id']}/revoke", {}, user=FRIEND)[1]["ok"])
        self.assertEqual(self.s.accounts.db.execute("SELECT COUNT(*) FROM activity WHERE device_id=?", (dev["id"],)).fetchone()[0], 0)
        self.assertEqual(self.put(3002, SH2, token=self.friend_token)[0], 401)

    def test_privacy_controls_live_activity(self):
        owner_id = self.befriend()
        self.put(4000, SH2)
        for stats, status, shown in ((False, False, False), (True, False, False), (False, True, False), (True, True, True)):
            self.s.call("POST", "/app/api/privacy", {"shareStats": stats, "shareStatus": status}, user=ME)
            p = self.s.call("GET", f"/app/api/friends/{owner_id}/profile", user=FRIEND)[1]
            self.assertEqual(bool(p.get("live")), shown, (stats, status))

    def test_bad_bodies(self):
        self.assertEqual(self.put("x", None)[0], 400)
        self.assertEqual(self.put(1, {"shelf": "vn"})[0], 400)  # no title
        self.assertEqual(self.s.call("PUT", "/v1/activity", {"seq": 1, "playing": None})[0], 401)


if __name__ == "__main__":
    unittest.main()
