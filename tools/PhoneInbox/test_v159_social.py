"""v1.59 sharing (titles and collections as snapshots), friends and profile privacy (python test_v159_social.py).

Two isolated accounts on one in-process service (the owner, an invited friend) and a Telegram user without an account; real HTTP,
signed initData, the launcher's API with each account's own token."""
import json, os, sys, unittest

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import vnl_inbox as v  # noqa: E402
import fake_telegram as ft  # noqa: E402
from test_vnl_inbox import ME  # noqa: E402
from test_v157_accounts import API, FRIEND, STRANGER, Base  # noqa: E402

SECRET_BITS = ("C:\\Games", "FakeGame.exe", "--windowed", "my private note", "save01.dat", "device-123", "coverHash", "abcdef0123456789abcdef0123456789")


def library(owner_titles=True):
    """A launcher snapshot with everything a careless client might send (paths, notes, play time); the service keeps only its fields."""
    items = [
        {"id": "a1", "title": "Ever17 -the out of infinity-", "shelf": "vn", "vnId": "v17", "status": "Finished", "playMinutes": 1200, "year": 2002,
         "coverUrl": "https://t.vndb.org/cv/91/1191.jpg", "coverHash": "abcdef0123456789abcdef0123456789", "favorite": True,
         "exePath": "C:\\Games\\Ever17\\FakeGame.exe", "arguments": "--windowed", "readingNote": "my private note", "lastPlayedUtc": "2026-12-01T10:00:00Z"},
        {"id": "a2", "title": "Saya no Uta", "shelf": "vn", "vnId": "v97", "status": "Reading", "playMinutes": 90, "year": 2003,
         "coverUrl": "https://t.vndb.org/cv/12/1212.jpg", "notInstalled": True},
        {"id": "a3", "title": "Hades", "shelf": "games", "gameId": "steam:1145360", "steamAppId": 1145360, "status": "Playing", "playMinutes": 600, "year": 2020,
         "coverUrl": "https://shared.akamai.steamstatic.com/store_item_assets/steam/apps/1145360/library_600x900_2x.jpg"},
    ]
    cols = [{"id": "c1", "name": "Favourites to share", "shelf": "vn", "ids": ["a2", "a1"], "smart": False}]
    return {"generatedUtc": "2026-12-13T10:00:00Z", "items": items, "collections": cols}


class SocialBase(Base):
    def setUp(self):
        super().setUp()
        code, r = self.join(FRIEND)
        self.assertEqual(code, 200, r)
        self.friend_token = self.pair(FRIEND)
        # the owner's PC shares its library
        c, r = self.s.call("PUT", "/v1/library", library(), token=API)
        self.assertEqual(c, 200, r)

    def share_from_app(self, body, user=ME):
        c, r = self.s.call("POST", "/app/api/shares", body, user=user)
        self.assertEqual(c, 200, r)
        return r

    def assert_no_private(self, obj):
        text = json.dumps(obj)
        for s in SECRET_BITS:
            self.assertNotIn(s, text, f"{s!r} leaked")
        for k in ("playMinutes", "status", "readingNote", "favorite", "lastPlayedUtc", "edition"):
            self.assertNotIn(f'"{k}"', text, f"{k} leaked")


class ShareTests(SocialBase):
    def test_title_link_from_the_mini_app_is_a_public_snapshot(self):
        s = self.share_from_app({"kind": "title", "itemId": "a1"})
        self.assertTrue(s["link"].startswith("https://t.me/fake_vnl_bot?start=sh_"), s)
        self.assertTrue(s["appLink"].endswith("startapp=sh_" + s["code"]))
        self.assertEqual(s["webLink"], "https://inbox.example.org/app/?share=" + s["code"])
        c, view = self.s.call("GET", f"/app/api/share/{s['code']}", user=FRIEND)
        self.assertEqual(c, 200, view)
        self.assertEqual((view["kind"], view["joined"], view["mine"]), ("title", True, False))
        self.assertEqual(view["from"], "T")  # the sender's Telegram name, not the placeholder "Owner"
        it = view["items"][0]
        self.assertEqual((it["title"], it["vnId"], it["year"], it["cover"], it["state"]), ("Ever17 -the out of infinity-", "v17", 2002, "https://t.vndb.org/cv/91/1191.jpg", None))
        self.assert_no_private(view)
        # the stored snapshot itself holds only the allowed fields
        row = self.s.accounts.db.execute("SELECT payload FROM shares WHERE code=?", (s["code"],)).fetchone()[0]
        self.assert_no_private(json.loads(row))

    def test_save_from_a_share_is_harmless_to_repeat(self):
        s = self.share_from_app({"kind": "title", "itemId": "a1"})
        c, r = self.s.call("POST", f"/app/api/share/{s['code']}/save", {"index": 0}, user=FRIEND)
        self.assertEqual(c, 200, r)
        self.assertEqual(r["state"], "want")
        c, r2 = self.s.call("POST", f"/app/api/share/{s['code']}/save", {"index": 0}, user=FRIEND)
        self.assertEqual((c, r2["state"]), (200, "want"))
        q = self.s.call("GET", "/app/api/queue", user=FRIEND)[1]
        self.assertEqual(sum(1 for i in q.get("items") or q.get("open") or [] if (i.get("vnId") or i.get("vn_id")) == "v17") <= 1, True)
        # the friend's add went to the friend's own queue: the owner's queue doesn't have it
        own = [i["key"] for i in self.s.store.open_items()]
        self.assertNotIn("vndb:v17", own)
        friend_pc = self.s.call("GET", "/v1/items", token=self.friend_token)[1]["items"]
        self.assertEqual([i["key"] for i in friend_pc].count("vndb:v17"), 1)

    def test_collection_from_the_launcher_imports_once_in_order(self):
        body = {"kind": "collection", "name": "Route picks", "shelf": "vn", "items": [
            {"title": "Saya no Uta", "vnId": "v97", "cover": "https://t.vndb.org/cv/12/1212.jpg", "exePath": "C:\\Games\\x.exe", "playMinutes": 5},
            {"title": "Ever17 -the out of infinity-", "vnId": "v17", "readingNote": "my private note"},
            {"title": "Hades", "shelf": "games", "gameId": "steam:1145360"}]}
        c, s = self.s.call("POST", "/v1/shares", body, token=API)
        self.assertEqual(c, 200, s)
        self.assertEqual((s["kind"], s["count"]), ("collection", 3))
        c, view = self.s.call("GET", f"/app/api/share/{s['code']}", user=FRIEND)
        self.assertEqual([i["title"] for i in view["items"]], ["Saya no Uta", "Ever17 -the out of infinity-", "Hades"])
        self.assert_no_private(view)
        c, r = self.s.call("POST", f"/app/api/share/{s['code']}/import", {}, user=FRIEND)
        self.assertEqual((c, r["result"], r["saved"]), (200, "imported", 3), r)
        c, again = self.s.call("POST", f"/app/api/share/{s['code']}/import", {}, user=FRIEND)
        self.assertEqual((c, again["result"]), (200, "already"))
        self.assertTrue(self.s.call("GET", f"/app/api/share/{s['code']}", user=FRIEND)[1]["imported"])
        # the friend's PC gets one new collection to make, in order; the owner's PC gets none
        imp = self.s.call("GET", "/v1/collections/imports", token=self.friend_token)[1]["imports"]
        self.assertEqual(len(imp), 1)
        self.assertEqual(([i["title"] for i in imp[0]["items"]], imp[0]["name"], imp[0]["from"]), (["Saya no Uta", "Ever17 -the out of infinity-", "Hades"], "Route picks", "T"))
        self.assertEqual(self.s.call("GET", "/v1/collections/imports", token=API)[1]["imports"], [])
        self.assertEqual(self.s.call("POST", f"/v1/collections/imports/{imp[0]['id']}/ack", {"result": "created Route picks"}, token=self.friend_token)[0], 200)
        self.assertEqual(self.s.call("GET", "/v1/collections/imports", token=self.friend_token)[1]["imports"], [])

    def test_collection_from_the_mini_app_keeps_the_pc_order(self):
        s = self.share_from_app({"kind": "collection", "collectionId": "c1"})
        view = self.s.call("GET", f"/app/api/share/{s['code']}", user=FRIEND)[1]
        self.assertEqual((view["name"], [i["vnId"] for i in view["items"]]), ("Favourites to share", ["v97", "v17"]))
        self.assert_no_private(view)

    def test_revoke_and_unknown_links(self):
        s = self.share_from_app({"kind": "title", "itemId": "a2"})
        self.assertEqual(self.s.call("POST", f"/app/api/shares/{s['id']}/revoke", {}, user=FRIEND)[1]["ok"], False)  # not theirs
        self.assertEqual(self.s.call("POST", f"/app/api/shares/{s['id']}/revoke", {}, user=ME)[1]["ok"], True)
        c, r = self.s.call("GET", f"/app/api/share/{s['code']}", user=FRIEND)
        self.assertEqual((c, r["state"]), (410, "revoked"))
        self.assertEqual(self.s.call("POST", f"/app/api/share/{s['code']}/save", {"index": 0}, user=FRIEND)[0], 410)
        self.assertEqual(self.s.call("GET", "/app/api/share/AAAAAAAAAAAAAAAAAAAAAA", user=FRIEND)[0], 404)
        mine = self.s.call("GET", "/app/api/shares", user=ME)[1]["shares"]
        self.assertTrue(mine[0]["revoked"] and mine[0]["code"] is None)

    def test_a_share_never_grants_access_or_works_as_another_code(self):
        s = self.share_from_app({"kind": "title", "itemId": "a1"})
        # a stranger may look (public catalog data) but not save, and has no account afterwards
        c, view = self.s.call("GET", f"/app/api/share/{s['code']}", user=STRANGER)
        self.assertEqual((c, view["joined"]), (200, False))
        c, r = self.s.call("POST", f"/app/api/share/{s['code']}/save", {"index": 0}, user=STRANGER)
        self.assertEqual((c, r.get("needInvite")), (409, True))
        self.assertEqual(self.s.call("GET", "/app/api/want", user=STRANGER)[0], 403)
        self.assertEqual(self.s.call("GET", "/app/api/library", user=STRANGER)[0], 403)
        # not an invitation, not a pairing code, not a launcher token
        self.assertNotEqual(self.s.call("POST", "/app/api/invite/redeem", {"code": s["code"]}, user=STRANGER)[0], 200)
        self.assertNotEqual(self.s.call("POST", "/v1/pair", {"code": s["code"]})[0], 200)
        self.assertEqual(self.s.call("GET", "/v1/items", token=s["code"])[0], 401)
        # the recipient never sees the sender's library or queue through it
        self.assertNotIn("Hades", json.dumps(self.s.call("GET", f"/app/api/share/{s['code']}", user=FRIEND)[1]))

    def test_a_bad_launcher_body_is_refused(self):
        self.assertEqual(self.s.call("POST", "/v1/shares", {"kind": "title", "title": {"title": ""}}, token=API)[0], 400)
        self.assertEqual(self.s.call("POST", "/v1/shares", {"kind": "collection", "name": "x", "items": []}, token=API)[0], 400)
        self.assertEqual(self.s.call("POST", "/v1/shares", {"kind": "title", "title": {"title": "x"}})[0], 401)


class FriendTests(SocialBase):
    def link(self, user=ME):
        c, r = self.s.call("POST", "/app/api/friends/link", {}, user=user)
        self.assertEqual(c, 200, r)
        return r

    def test_pending_accept_profile_and_remove(self):
        fl = self.link()
        self.assertTrue(fl["link"].endswith("start=fr_" + fl["code"]))
        self.assertEqual(self.s.call("GET", "/app/api/friends", user=ME)[1]["links"][0]["state"], "pending")
        # before accepting: not friends, no profile
        self.assertEqual(self.s.call("GET", f"/app/api/friends/{1}/profile", user=FRIEND)[0], 404)
        prev = self.s.call("GET", f"/app/api/friend/{fl['code']}", user=FRIEND)[1]
        self.assertEqual((prev["from"], prev["state"], prev["joined"]), ("T", "open", True))
        c, r = self.s.call("POST", f"/app/api/friend/{fl['code']}/accept", {}, user=FRIEND)
        self.assertEqual((c, r["result"]), (200, "accepted"))
        owner_id = r["id"]
        friends = self.s.call("GET", "/app/api/friends", user=FRIEND)[1]["friends"]
        self.assertEqual([f["name"] for f in friends], ["T"])
        # the link is single use
        self.assertEqual(self.s.call("POST", f"/app/api/friend/{fl['code']}/accept", {}, user=STRANGER)[0], 409)  # no account
        # stats are private until the owner turns them on
        c, p = self.s.call("GET", f"/app/api/friends/{owner_id}/profile", user=FRIEND)
        self.assertEqual((c, p["statsShared"], "stats" in p), (200, False, False))
        self.s.call("POST", "/app/api/privacy", {"shareStats": True}, user=ME)
        p = self.s.call("GET", f"/app/api/friends/{owner_id}/profile", user=FRIEND)[1]
        self.assertEqual(p["stats"]["vn"], {"titles": 2, "finished": 1, "playMinutes": 1290})
        self.assertEqual(p["stats"]["games"], {"titles": 1, "finished": 0, "playMinutes": 600})
        self.assertNotIn("live", p)  # current titles: a separate permission
        self.s.call("POST", "/app/api/privacy", {"shareStatus": True}, user=ME)
        p = self.s.call("GET", f"/app/api/friends/{owner_id}/profile", user=FRIEND)[1]
        # v1.60 saved Reading / Playing statuses are never presented as "now": only a launcher's running session (none here)
        self.assertEqual((p["live"], "now" in p["stats"]["vn"]), ([], False))
        self.assert_no_private({k: v for k, v in p.items() if k != "stats"})
        # privacy is independent from share links: a share still works with stats off, and stats don't open shares
        self.s.call("POST", "/app/api/privacy", {"shareStats": False, "shareStatus": False}, user=ME)
        self.assertNotIn("stats", self.s.call("GET", f"/app/api/friends/{owner_id}/profile", user=FRIEND)[1])
        # removed: no profile any more, for either side
        friend_id = self.s.call("GET", "/app/api/friends", user=ME)[1]["friends"][0]["id"]
        self.assertTrue(self.s.call("POST", f"/app/api/friends/{friend_id}/remove", {}, user=ME)[1]["ok"])
        self.assertEqual(self.s.call("GET", f"/app/api/friends/{owner_id}/profile", user=FRIEND)[0], 404)
        self.assertEqual(self.s.call("GET", f"/app/api/friends/{friend_id}/profile", user=ME)[0], 404)

    def test_decline_cancel_self_and_strangers(self):
        fl = self.link()
        self.assertEqual(self.s.call("POST", f"/app/api/friend/{fl['code']}/accept", {}, user=ME)[1]["state"], "self")
        self.assertEqual(self.s.call("POST", f"/app/api/friend/{fl['code']}/decline", {}, user=FRIEND)[1]["result"], "declined")
        self.assertEqual(self.s.call("GET", "/app/api/friends", user=ME)[1]["friends"], [])
        self.assertEqual(self.s.call("GET", "/app/api/friends", user=ME)[1]["links"][0]["state"], "declined")
        fl2 = self.link()
        self.assertTrue(self.s.call("POST", f"/app/api/friends/links/{fl2['id']}/cancel", {}, user=ME)[1]["ok"])
        self.assertEqual(self.s.call("POST", f"/app/api/friend/{fl2['code']}/accept", {}, user=FRIEND)[1]["state"], "cancelled")
        # someone without an account sees who it is from but can't accept
        fl3 = self.link()
        prev = self.s.call("GET", f"/app/api/friend/{fl3['code']}", user=STRANGER)[1]
        self.assertEqual((prev["joined"], prev["state"]), (False, "open"))
        self.assertEqual(self.s.call("POST", f"/app/api/friend/{fl3['code']}/accept", {}, user=STRANGER)[0], 409)
        # unauthorized: a profile of someone who isn't a friend, and no Telegram signature at all
        self.assertEqual(self.s.call("GET", "/app/api/friends/1/profile", user=FRIEND)[0], 404)
        self.assertEqual(self.s.call("GET", "/app/api/friends")[0], 401)

    def test_bot_start_links_open_the_app(self):
        fl = self.link()
        router = v.Router(self.s.hub)
        for who in (STRANGER, FRIEND):  # without an account, and a member (whose own bot would otherwise just show its menu)
            router.handle({"update_id": 99001 + who, "message": {"message_id": 1, "from": {"id": who}, "chat": {"id": who, "type": "private"}, "text": f"/start fr_{fl['code']}"}})
            sent = [m for m in ft.sent if m.get("chat_id") == who]
            self.assertTrue(sent and "friend=" + fl["code"] in json.dumps(sent[-1]), sent[-1:])
        sent = [m for m in ft.sent if m.get("chat_id") == STRANGER]
        self.assertTrue(sent and "friend=" + fl["code"] in json.dumps(sent[-1]), sent[-1:] if sent else ft.answers[-3:])


class LibraryTests(SocialBase):
    def test_not_installed_titles_reach_the_mini_app(self):
        lib = self.s.call("GET", "/app/api/library", user=ME)[1]
        flags = {i["id"]: i.get("notInstalled") for i in lib["items"]}
        self.assertEqual((flags["a1"], flags["a2"]), (False, True))


if __name__ == "__main__":
    unittest.main(verbosity=2)
