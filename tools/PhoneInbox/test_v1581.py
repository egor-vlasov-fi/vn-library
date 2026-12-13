"""v1.58.1: Details for any synced Library title (Steam store data for a demo without VNDB), profile photos through the bot, the snapshot's
Steam fields (python test_v1581.py). Real HTTP against an in-process server, fake Telegram + VNDB + Steam (fake_telegram.py, recorded
Steam answers for Sakura no Uta's demo 5167480 and its full game 4818880)."""
import json, os, sys, unittest, urllib.error, urllib.request

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import vnl_inbox as v  # noqa: E402
import fake_telegram as ft  # noqa: E402
from test_v157_accounts import API, FRIEND, Base  # noqa: E402
from test_vnl_inbox import BASE, BOT, ME  # noqa: E402

FIX = os.path.join(os.path.dirname(os.path.abspath(__file__)), "fixtures")
SAKURA = {"id": "s1", "title": "Sakura no Uta -To Dance Over the Cherry Blossoms- Demo", "shelf": "vn", "steamAppId": 5167480, "demo": True,
          "baseSteamAppId": 4818880, "edition": None, "playMinutes": 0}
DDLC = {"id": "d1", "title": "Doki Doki Literature Club!", "shelf": "vn", "vnId": "v21905", "steamAppId": 698780, "playMinutes": 250, "status": "Finished"}
LOCAL = {"id": "l1", "title": "A local title", "shelf": "vn", "playMinutes": 0}


def fixture(name):
    with open(os.path.join(FIX, name), encoding="utf-8") as f:
        return json.load(f)


class Merge(unittest.TestCase):
    def test_demo_is_filled_from_its_full_game(self):
        own = fixture("steam_appdetails_5167480.json")["5167480"]["data"]
        base = fixture("steam_appdetails_4818880.json")["4818880"]["data"]
        d = v.steam_merge(5167480, own, 4818880, base, fixture("steam_news_4818880.json"))
        self.assertEqual((d["appId"], d["demo"], d["baseAppId"]), (5167480, True, 4818880))
        self.assertTrue(d["descriptionFromBase"] and d["description"].startswith("—What comes after happiness?") or "happiness" in d["description"])
        self.assertTrue(d["screenshotsFromBase"])
        self.assertEqual(len(d["screenshots"]), 8)
        self.assertTrue(all(s["url"].startswith(v.STEAM_SHOT_HOSTS) for s in d["screenshots"]))
        self.assertEqual(d["releaseLine"], "Demo out 14 Oct 2026 · full game coming 16 Dec 2026")
        self.assertEqual(d["trailer"]["url"], "https://store.steampowered.com/app/4818880/")
        self.assertEqual(len(d["news"]), 1)
        self.assertTrue(d["news"][0]["url"].startswith("https://steamstore-a.akamaihd.net/news/"))
        self.assertEqual(d["storeUrl"], "https://store.steampowered.com/app/4818880/")

    def test_no_parent_means_nothing_from_another_app(self):
        own = fixture("steam_appdetails_5167480.json")["5167480"]["data"]
        d = v.steam_merge(5167480, own, None, None, None)
        self.assertEqual((d["baseAppId"], d["description"], d["screenshots"], d["trailer"]), (None, None, [], None))
        self.assertEqual(d["releaseLine"], "Demo out 14 Oct 2026")

    def test_external_news_opens_the_news_hub(self):
        self.assertEqual(v.steam_news_url("https://blog.example.com/x", 4818880), "https://store.steampowered.com/news/app/4818880")
        self.assertEqual(v.steam_news_url("http://store.steampowered.com/news/1", 1), "https://store.steampowered.com/news/app/1")


class LibraryDetails(Base):
    def setUp(self):
        self._mh = v.make_handler

        def mh(store, tg, cfg, app=None, hub=None):
            cfg.update({"steam_store_base": BASE + "/steam", "steam_api_base": BASE + "/steam", "telegram_api_base": BASE})
            return self._mh(store, tg, cfg, app, hub)
        v.make_handler = mh
        ft.config.update({"steam": "ok", "avatar": "ok", "steam_delay": 0, "vndb_delay": 0})
        ft.steam_calls.clear(); ft.file_calls.clear()
        super().setUp()

    def tearDown(self):
        super().tearDown()
        v.make_handler = self._mh

    def put_lib(self, items):
        return self.s.call("PUT", "/v1/library", {"generatedUtc": "2026-12-13T15:00:00Z", "items": items, "collections": []}, token=API)

    def test_snapshot_keeps_the_steam_fields_and_the_library_lists_them(self):
        self.assertEqual(self.put_lib([SAKURA, DDLC, LOCAL, {"id": "x", "title": "Bad", "steamAppId": "abc", "baseSteamAppId": 5, "demo": False}])[0], 200)
        c, lib = self.s.call("GET", "/app/api/library", user=ME)
        by = {i["id"]: i for i in lib["items"]}
        self.assertEqual((by["s1"]["steamAppId"], by["s1"]["demo"]), (5167480, True))
        self.assertIsNone(by["x"]["steamAppId"])
        stored = v.library_get(self.s.store)["items"]
        self.assertEqual(next(i for i in stored if i["id"] == "s1")["baseSteamAppId"], 4818880)
        self.assertIsNone(next(i for i in stored if i["id"] == "x")["baseSteamAppId"])  # only a demo names a full game

    def test_demo_without_vndb_gets_store_details_from_its_full_game(self):
        self.put_lib([SAKURA])
        c, d = self.s.call("GET", "/app/api/libitem/s1", user=ME)
        self.assertEqual(c, 200, d)
        self.assertEqual((d["source"], d["appId"], d["baseAppId"]), ("steam", 5167480, 4818880))
        self.assertTrue(d["description"])
        self.assertEqual(len(d["screenshots"]), 8)
        self.assertEqual(d["releaseLine"], "Demo out 14 Oct 2026 · full game coming 16 Dec 2026")
        self.assertIsNotNone(d["trailer"])
        n = len(ft.steam_calls)
        self.assertEqual(self.s.call("GET", "/app/api/libitem/s1", user=ME)[1], d)
        self.assertEqual(len(ft.steam_calls), n)  # cached: a repeat open asks Steam nothing

    def test_vndb_title_gets_vndb_details_and_local_title_nothing_more(self):
        self.put_lib([DDLC, LOCAL])
        c, d = self.s.call("GET", "/app/api/libitem/d1", user=ME)
        self.assertEqual((c, d["source"], d["id"], d["title"]), (200, "vndb", "v21905", "Doki Doki Literature Club!"))
        self.assertEqual(len(d["screenshots"]), 3)
        self.assertEqual(self.s.call("GET", "/app/api/libitem/l1", user=ME), (200, {"source": None}))
        self.assertEqual(self.s.call("GET", "/app/api/libitem/nope", user=ME)[0], 404)
        self.assertEqual(self.s.call("GET", "/app/api/libitem/s1")[0], 401)  # signed Mini App calls only

    def test_steam_down_is_an_error_the_page_can_retry(self):
        self.put_lib([SAKURA])
        ft.config["steam"] = "error"
        c, d = self.s.call("GET", "/app/api/libitem/s1", user=ME)
        self.assertEqual(c, 502, d)
        ft.config["steam"] = "ok"
        self.assertEqual(self.s.call("GET", "/app/api/libitem/s1", user=ME)[0], 200)

    def test_friends_library_is_their_own(self):
        self.put_lib([SAKURA])
        self.assertEqual(self.join()[0], 200)
        self.assertEqual(self.s.call("GET", "/app/api/libitem/s1", user=FRIEND)[0], 404)


class Avatar(Base):
    def setUp(self):
        ft.config.update({"avatar": "ok"})
        ft.file_calls.clear()
        super().setUp()

    def raw(self, path):
        try:
            with urllib.request.urlopen(self.s.base + path, timeout=10) as r:
                return r.status, r.read(), r.headers.get("Content-Type")
        except urllib.error.HTTPError as e:
            with e:
                return e.code, b"", None

    def test_photo_through_the_bot_without_the_token(self):
        c, r = self.s.call("GET", "/app/api/avatar", user=ME)
        self.assertEqual((c, r["why"]), (200, "bot"), r)
        self.assertRegex(r["url"], r"^/app/avatar/[0-9a-f]{32}\.jpg$")
        self.assertNotIn(BOT, json.dumps(r))
        code, data, kind = self.raw(r["url"])
        self.assertEqual((code, kind), (200, "image/jpeg"))
        with open(os.path.join(FIX, "avatar_320.jpg"), "rb") as f:
            self.assertEqual(data, f.read())
        self.assertEqual(ft.file_calls, ["photos/file_p42_320.jpg"])  # the 320 px size, for this user
        self.assertEqual(self.s.call("GET", "/app/api/avatar", user=ME)[1]["why"], "cached")
        self.assertEqual(len(ft.file_calls), 1)
        self.assertEqual(self.raw("/app/avatar/" + "0" * 32 + ".jpg")[0], 404)

    def test_no_photo_or_bot_error_keeps_initials(self):
        ft.config["avatar"] = "none"
        self.assertEqual(self.s.call("GET", "/app/api/avatar", user=ME)[1], {"url": None, "why": "no photo"})
        self.assertEqual(self.join()[0], 200)
        ft.config["avatar"] = "error"
        self.assertEqual(self.s.call("GET", "/app/api/avatar", user=FRIEND)[1], {"url": None, "why": "unavailable"})
        self.assertEqual(self.s.call("GET", "/app/api/avatar")[0], 401)

    def test_each_account_gets_its_own_user(self):
        self.assertEqual(self.join()[0], 200)
        self.s.call("GET", "/app/api/avatar", user=FRIEND)
        self.assertEqual(ft.file_calls, [f"photos/file_p{FRIEND}_320.jpg"])


if __name__ == "__main__":
    unittest.main(verbosity=1)
