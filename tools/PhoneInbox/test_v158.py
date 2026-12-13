"""v1.58: library cover thumbnails from the PC, and clearing the phone Queue's Recently removed / History (python test_v158.py).

Real HTTP against an in-process server (the v1.57 test harness), fake Telegram, signed Mini App initData."""
import base64, hashlib, json, os, sys, unittest, urllib.error, urllib.request

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import vnl_inbox as v  # noqa: E402
from test_v157_accounts import API, FRIEND, Base  # noqa: E402
from test_vnl_inbox import ME  # noqa: E402

JPEG = b"\xff\xd8\xff\xe0" + b"\x00\x10JFIF\x00" + os.urandom(64) + b"\xff\xd9"


def h32(b):
    return hashlib.sha256(b).hexdigest()[:32]


def lib_item(iid, title, shelf="vn", cover_hash=None, cover_url=None):
    return {"id": iid, "title": title, "shelf": shelf, "coverHash": cover_hash, "coverUrl": cover_url, "playMinutes": 90}


class Covers(Base):
    def put_lib(self, items, token=API, gen="2026-12-13T10:00:00Z"):
        return self.s.call("PUT", "/v1/library", {"generatedUtc": gen, "items": items, "collections": []}, token=token)

    def get_raw(self, path):
        try:
            with urllib.request.urlopen(self.s.base + path, timeout=10) as r:
                return r.status, r.read(), r.headers.get("Content-Type")
        except urllib.error.HTTPError as e:
            with e:
                return e.code, b"", None

    def test_missing_covers_upload_serve_and_library_uses_them(self):
        a, b = JPEG, JPEG[:-2] + b"\x01\xff\xd9"
        c, r = self.put_lib([lib_item("i1", "Sakura no Uta", cover_hash=h32(a)),
                             lib_item("i2", "Silent Hill 2", "games", cover_hash=h32(b)),
                             lib_item("i3", "NieR", "games", cover_url="https://shared.akamai.steamstatic.com/store_item_assets/steam/apps/524220/library_600x900_2x.jpg")])
        self.assertEqual(c, 200, r)
        self.assertEqual(sorted(r["missingCovers"]), sorted([h32(a), h32(b)]))
        c, r = self.s.call("PUT", "/v1/covers", {"covers": [{"hash": h32(a), "data": base64.b64encode(a).decode()},
                                                            {"hash": h32(b), "data": base64.b64encode(b).decode()}]}, token=API)
        self.assertEqual((c, r["stored"], r["refused"]), (200, 2, 0))
        c, lib = self.s.call("GET", "/app/api/library", user=ME)
        self.assertEqual(c, 200)
        by = {i["id"]: i for i in lib["items"]}
        self.assertTrue(by["i1"]["cover"].startswith("/app/cover/") and by["i1"]["cover"].endswith(h32(a) + ".jpg"))
        self.assertTrue(by["i3"]["cover"].startswith("https://"))  # no thumbnail: the public address, as before
        for it in lib["items"]:  # never a PC path
            self.assertNotRegex(str(it.get("cover") or ""), r"^[A-Za-z]:\\|\\\\|file:")
        code, data, kind = self.get_raw(by["i1"]["cover"])
        self.assertEqual((code, data, kind), (200, a, "image/jpeg"))
        # the next snapshot asks for nothing more
        c, r = self.put_lib([lib_item("i1", "Sakura no Uta", cover_hash=h32(a)), lib_item("i2", "Silent Hill 2", "games", cover_hash=h32(b))], gen="2026-12-13T10:01:00Z")
        self.assertEqual(r["missingCovers"], [])

    def test_bad_or_unasked_covers_are_refused(self):
        a = JPEG
        self.put_lib([lib_item("i1", "A", cover_hash=h32(a))])
        not_image = b"<script>alert(1)</script>"
        c, r = self.s.call("PUT", "/v1/covers", {"covers": [
            {"hash": h32(a), "data": base64.b64encode(a + b"x").decode()},       # bytes don't match the name
            {"hash": h32(not_image), "data": base64.b64encode(not_image).decode()},  # not referenced and not an image
            {"hash": "zz", "data": "!!"},
            {"hash": h32(b"\xff\xd8\xff" + b"0" * (v.COVER_MAX_BYTES + 10)), "data": base64.b64encode(b"\xff\xd8\xff" + b"0" * (v.COVER_MAX_BYTES + 10)).decode()},
        ]}, token=API)
        self.assertEqual((c, r["stored"], r["refused"]), (200, 0, 4))
        self.assertEqual(self.s.call("PUT", "/v1/covers", {"covers": []})[0], 401)  # the launcher token is required

    def test_pruned_when_no_title_uses_them_and_accounts_are_separate(self):
        a = JPEG
        self.put_lib([lib_item("i1", "A", cover_hash=h32(a))])
        self.s.call("PUT", "/v1/covers", {"covers": [{"hash": h32(a), "data": base64.b64encode(a).decode()}]}, token=API)
        owner_id = self.s.accounts.owner()["id"]
        self.assertEqual(self.get_raw(f"/app/cover/{owner_id}/{h32(a)}.jpg")[0], 200)
        # a friend's account never serves the owner's picture
        self.assertEqual(self.join()[0], 200)
        friend = self.s.accounts.by_tg(FRIEND)
        self.assertEqual(self.get_raw(f"/app/cover/{friend['id']}/{h32(a)}.jpg")[0], 404)
        # the title changed its cover: the old one is dropped with the next snapshot
        self.put_lib([lib_item("i1", "A", cover_hash=None)], gen="2026-12-13T11:00:00Z")
        self.assertEqual(self.get_raw(f"/app/cover/{owner_id}/{h32(a)}.jpg")[0], 404)

    def test_older_snapshots_without_hashes_still_work(self):
        c, r = self.put_lib([{"id": "i1", "title": "Old launcher", "coverUrl": "https://t.vndb.org/cv/1/1.jpg"}])
        self.assertEqual((c, r["missingCovers"]), (200, []))
        c, lib = self.s.call("GET", "/app/api/library", user=ME)
        self.assertEqual(lib["items"][0]["cover"], "https://t.vndb.org/cv/1/1.jpg")


class QueueClear(Base):
    def seed(self, store):
        db = store.db
        with store._lock:
            db.execute("INSERT INTO items(kind,key,url,received_utc,state,title,done_utc) VALUES('vndb','vndb:v1','https://vndb.org/v1','2026-12-01T00:00:00Z','open','Waiting one',NULL)")
            db.execute("INSERT INTO items(kind,key,url,received_utc,state,title,done_utc) VALUES('vndb','vndb:v2','https://vndb.org/v2','2026-12-01T00:00:00Z','imported','Old test import','2026-12-02T00:00:00Z')")
            db.execute("INSERT INTO changes(action,vn_id,title,state,created_utc,done_utc) VALUES('remove','v3','Removed test','applied','2026-12-03T00:00:00Z','2026-12-03T00:01:00Z')")
            db.execute("INSERT INTO changes(action,vn_id,title,state,created_utc,done_utc) VALUES('remove','v4','Pending removal','pending','2026-12-13T00:00:00Z',NULL)")
        # timestamps are relative to "now"; history() keeps 45 days, so use recent dates
        with store._lock:
            now = v.now_utc()
            db.execute("UPDATE changes SET created_utc=?, done_utc=? WHERE vn_id='v3'", (now, now))
            db.execute("UPDATE changes SET created_utc=? WHERE vn_id='v4'", (now,))

    def queue(self):
        c, q = self.s.call("GET", "/app/api/queue", user=ME)
        self.assertEqual(c, 200, q)
        return q

    def test_clear_scopes_only_hide_finished_entries(self):
        st = self.s.store
        self.seed(st)
        before_items = st.db.execute("SELECT COUNT(*) FROM items").fetchone()[0]
        before_changes = st.db.execute("SELECT COUNT(*) FROM changes").fetchone()[0]
        q = self.queue()
        self.assertEqual([r["vnId"] for r in q["recentlyRemoved"]], ["v3"])
        self.assertIn("Old test import", [i["title"] for i in q["items"]])
        # Recently removed
        import time; time.sleep(1.1)
        c, r = self.s.call("POST", "/app/api/queue/clear", {"shelf": "vn", "scope": "removed"}, user=ME)
        self.assertEqual(c, 200, r)
        q = self.queue()
        self.assertEqual(q["recentlyRemoved"], [])
        self.assertNotIn("v3", [x["vnId"] for x in q["removals"]])          # doesn't drop into History either
        self.assertIn("v4", [x["vnId"] for x in q["removals"] if x["state"] == "pending"])  # waiting removal kept
        self.assertIn("Old test import", [i["title"] for i in q["items"]])  # History untouched by that scope
        # History
        c, r = self.s.call("POST", "/app/api/queue/clear", {"shelf": "vn", "scope": "history"}, user=ME)
        q = self.queue()
        self.assertEqual([i["title"] for i in q["items"]], ["Waiting one"])  # the open item stays
        self.assertIn("v4", [x["vnId"] for x in q["removals"]])
        # nothing was deleted (imports and removals still drive Want to read and the PC's sync)
        self.assertEqual(st.db.execute("SELECT COUNT(*) FROM items").fetchone()[0], before_items)
        self.assertEqual(st.db.execute("SELECT COUNT(*) FROM changes").fetchone()[0], before_changes)
        self.assertEqual([i["url"] for i in self.s.call("GET", "/v1/items", token=API)[1]["items"]], ["https://vndb.org/v1"])  # the PC still gets the waiting add
        # a bad scope is refused
        self.assertEqual(self.s.call("POST", "/app/api/queue/clear", {"shelf": "vn", "scope": "everything"}, user=ME)[0], 400)

    def test_clear_is_per_account(self):
        self.seed(self.s.store)
        self.assertEqual(self.join()[0], 200)
        c, r = self.s.call("POST", "/app/api/queue/clear", {"shelf": "vn", "scope": "removed"}, user=FRIEND)
        self.assertEqual(c, 200)
        self.assertEqual([r["vnId"] for r in self.queue()["recentlyRemoved"]], ["v3"])  # the owner's list is untouched
        self.assertEqual(self.s.call("POST", "/app/api/queue/clear", {"shelf": "vn", "scope": "history"})[0], 401)  # signed initData required


if __name__ == "__main__":
    unittest.main(verbosity=2)
