"""v1.61 Friends lists: a friend's running title in the list (same privacy rule as the profile), and the launcher cancels a
friend link (python test_v161_friends.py)."""
import json, os, sys, unittest

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from test_vnl_inbox import ME  # noqa: E402
from test_v157_accounts import API, FRIEND  # noqa: E402
from test_v160_activity import ActivityTests, SH2, TSUI, LEAKS  # noqa: E402


class FriendsListTests(ActivityTests):
    def lists(self):
        """(the friend's Mini App list, the friend's launcher list) as seen by FRIEND."""
        app = self.s.call("GET", "/app/api/friends", user=FRIEND)[1]
        pc = self.s.call("GET", "/v1/friends", token=self.friend_token)[1]
        return app, pc

    def owner_in(self, lst, owner_id):
        return next(f for f in lst["friends"] if f["id"] == owner_id)

    def test_live_title_in_the_list_follows_privacy(self):
        owner_id = self.befriend()
        self.assertEqual(self.put(4000, SH2)[0], 200)
        # private by default: no live field at all, in either list
        for lst in self.lists():
            self.assertNotIn("live", self.owner_in(lst, owner_id))
        # statistics only: still no live title (the profile rule needs both)
        self.s.call("POST", "/app/api/privacy", {"shareStats": True}, user=ME)
        for lst in self.lists():
            self.assertNotIn("live", self.owner_in(lst, owner_id))
        # both on: the running title, light card, nothing from the PC
        self.s.call("POST", "/app/api/privacy", {"shareStats": True, "shareStatus": True}, user=ME)
        for lst in self.lists():
            o = self.owner_in(lst, owner_id)
            self.assertEqual([x["title"] for x in o["live"]], ["Silent Hill 2"])
            self.assertEqual(o["live"][0]["gameId"], "igdb:481")
            self.assertNotIn("libId", o["live"][0])
            text = json.dumps(o)
            for s in LEAKS:
                self.assertNotIn(s, text, f"{s} leaked")
        # the list and the profile agree
        p = self.s.call("GET", f"/app/api/friends/{owner_id}/profile", user=FRIEND)[1]
        self.assertEqual(p["live"][0]["title"], self.owner_in(self.lists()[0], owner_id)["live"][0]["title"])
        # nothing running: an empty list (no saved status shown as now)
        self.put(4001, None)
        for lst in self.lists():
            self.assertEqual(self.owner_in(lst, owner_id)["live"], [])
        # a VN with a public cover
        self.put(4002, TSUI)
        o = self.owner_in(self.lists()[1], owner_id)
        self.assertEqual((o["live"][0]["vnId"], o["live"][0]["cover"]), ("v19", "https://t.vndb.org/cv/1/1.jpg"))
        # turned off again: gone at once
        self.s.call("POST", "/app/api/privacy", {"shareStatus": False}, user=ME)
        for lst in self.lists():
            self.assertNotIn("live", self.owner_in(lst, owner_id))

    def test_launcher_cancels_a_friend_link(self):
        fl = self.s.call("POST", "/v1/friends/link", {}, token=API)[1]
        links = self.s.call("GET", "/v1/friends", token=API)[1]["links"]
        pending = [l for l in links if l["state"] == "pending"]
        self.assertEqual(len(pending), 1)
        c, r = self.s.call("POST", f"/v1/friends/links/{pending[0]['id']}/cancel", {}, token=API)
        self.assertEqual((c, r["result"]), (200, "cancelled"))
        self.assertEqual([l["state"] for l in self.s.call("GET", "/v1/friends", token=API)[1]["links"]], ["cancelled"])
        # again, or someone else's link: refused, nothing changes
        self.assertEqual(self.s.call("POST", f"/v1/friends/links/{pending[0]['id']}/cancel", {}, token=API)[0], 410)
        other = self.s.call("POST", "/v1/friends/link", {}, token=self.friend_token)[1]
        oid = [l for l in self.s.call("GET", "/v1/friends", token=self.friend_token)[1]["links"] if l["state"] == "pending"][0]["id"]
        self.assertEqual(self.s.call("POST", f"/v1/friends/links/{oid}/cancel", {}, token=API)[0], 410)
        self.assertEqual([l["state"] for l in self.s.call("GET", "/v1/friends", token=self.friend_token)[1]["links"]], ["pending"])
        # the cancelled code no longer works for the person it was sent to
        self.assertNotEqual(self.s.call("POST", f"/app/api/friend/{fl['code']}/accept", {}, user=FRIEND)[0], 200)
        self.assertTrue(other["code"])


if __name__ == "__main__":
    unittest.main()
