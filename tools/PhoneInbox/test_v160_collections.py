"""v1.60 collections made / edited on the phone (applied by the PC) and Share selection (python test_v160_collections.py)."""
import json, os, sys, unittest

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import vnl_inbox as v  # noqa: E402
from test_vnl_inbox import ME  # noqa: E402
from test_v157_accounts import API, FRIEND  # noqa: E402
from test_v159_social import SocialBase, SECRET_BITS  # noqa: E402

C1 = "c" * 32


class CollectionOpsTests(SocialBase):
    def op(self, body, user=ME):
        return self.s.call("POST", "/app/api/collections/ops", body, user=user)

    def test_create_retry_fold_and_ack(self):
        body = {"opId": "op-create-0001", "colId": C1, "kind": "create", "shelf": "vn", "name": "Phone picks",
                "items": [{"libId": "a2"}, {"vnId": "v12402", "title": "Fata Morgana", "cover": "https://t.vndb.org/cv/1/1.jpg", "exePath": "C:\\x.exe"}]}
        c, r = self.op(body)
        self.assertEqual((c, r["state"]), (200, "pending"))
        c2, r2 = self.op(body)                                 # a retry after a lost answer
        self.assertEqual((r2["id"], r2.get("repeat")), (r["id"], True))
        # an edit while the create still waits folds into it (the newest list wins)
        c3, r3 = self.op({"opId": "op-update-0002", "colId": C1, "kind": "update", "name": "Phone picks", "items": [{"vnId": "v12402", "title": "Fata Morgana"}]})
        self.assertEqual((r3["id"], r3.get("folded")), (r["id"], True))
        ops = self.s.call("GET", "/v1/collections/ops", token=API)[1]["ops"]
        self.assertEqual(len(ops), 1)
        self.assertEqual((ops[0]["kind"], [i.get("vnId") for i in ops[0]["items"]]), ("create", ["v12402"]))
        self.assertNotIn("exePath", json.dumps(ops))
        self.assertEqual(self.s.call("GET", "/v1/health", token=API)[1]["colOps"], 1)
        # the PC applies it
        self.assertTrue(self.s.call("POST", f"/v1/collections/ops/{ops[0]['id']}/ack", {"result": "applied"}, token=API)[1]["ok"])
        self.assertEqual(self.s.call("GET", "/v1/collections/ops", token=API)[1]["ops"], [])
        self.assertEqual(self.s.call("POST", f"/v1/collections/ops/{ops[0]['id']}/ack", {"result": "applied"}, token=API)[0], 404)
        mine = self.s.call("GET", "/app/api/collections/ops", user=ME)[1]["ops"]
        self.assertEqual(mine[0]["state"], "applied")

    def test_conflict_is_reported_not_overwritten(self):
        c, r = self.op({"opId": "op-update-0003", "colId": C1, "kind": "update", "name": "Renamed", "items": [{"libId": "a1"}], "baseRev": "0123abcd"})
        op = self.s.call("GET", "/v1/collections/ops", token=API)[1]["ops"][0]
        self.assertEqual(op["baseRev"], "0123abcd")
        self.s.call("POST", f"/v1/collections/ops/{op['id']}/ack", {"result": "conflict", "note": "changed on the PC"}, token=API)
        mine = self.s.call("GET", "/app/api/collections/ops", user=ME)[1]["ops"]
        self.assertEqual((mine[0]["state"], mine[0]["result"]), ("conflict", "changed on the PC"))

    def test_create_then_delete_before_the_pc(self):
        self.op({"opId": "op-create-0004", "colId": C1, "kind": "create", "name": "Oops", "items": []})
        c, r = self.op({"opId": "op-delete-0005", "colId": C1, "kind": "delete"})
        self.assertEqual(r["state"], "cancelled")
        self.assertEqual(self.s.call("GET", "/v1/collections/ops", token=API)[1]["ops"], [])

    def test_bad_ops_and_isolation(self):
        self.assertEqual(self.op({"opId": "x", "colId": C1, "kind": "create", "name": "a"})[0], 400)
        self.assertEqual(self.op({"opId": "op-create-0006", "colId": "zz", "kind": "create", "name": "a"})[0], 400)
        self.assertEqual(self.op({"opId": "op-create-0007", "colId": C1, "kind": "create", "name": ""})[0], 400)
        self.op({"opId": "op-create-0008", "colId": C1, "kind": "create", "name": "Friend's", "items": []}, user=FRIEND)
        self.assertEqual(self.s.call("GET", "/v1/collections/ops", token=API)[1]["ops"], [])  # the owner's PC never sees the friend's
        self.assertEqual(len(self.s.call("GET", "/v1/collections/ops", token=self.friend_token)[1]["ops"]), 1)

    def test_rev_passes_through_the_snapshot(self):
        lib = self.s.call("GET", "/app/api/library", user=ME)[1]
        self.assertIsNone(lib["collections"][0].get("rev"))
        body = json.loads(json.dumps(__import__("test_v159_social").library()))
        body["collections"][0]["rev"] = "deadbeef01"
        self.s.call("PUT", "/v1/library", body | {"generatedUtc": "2026-12-14T10:00:00Z"}, token=API)
        self.assertEqual(self.s.call("GET", "/app/api/library", user=ME)[1]["collections"][0]["rev"], "deadbeef01")


class SelectionTests(SocialBase):
    def test_selection_expiry_revoke_and_imports_stay(self):
        c, sh = self.s.call("POST", "/app/api/shares", {"kind": "selection", "days": 7, "items": [{"libId": "a3"}, {"libId": "a1"},
                            {"vnId": "v12402", "title": "Fata Morgana", "cover": "https://t.vndb.org/cv/1/1.jpg", "notes": "my private note"}]}, user=ME)
        self.assertEqual((c, sh["kind"], sh["count"], sh["title"]), (200, "selection", 3, "3 titles"))
        self.assertTrue(sh["expiresUtc"])
        c, view = self.s.call("GET", f"/app/api/share/{sh['code']}", user=FRIEND)
        self.assertEqual([i["title"] for i in view["items"]], ["Hades", "Ever17 -the out of infinity-", "Fata Morgana"])  # in order
        for bit in SECRET_BITS + ("playMinutes", "readingNote", "my private note"):
            self.assertNotIn(bit, json.dumps(view))
        c, r = self.s.call("POST", f"/app/api/share/{sh['code']}/import", {}, user=FRIEND)
        self.assertEqual(r["result"], "imported")
        self.assertEqual(self.s.call("POST", f"/app/api/share/{sh['code']}/import", {}, user=FRIEND)[1]["result"], "already")  # repeat: harmless
        friend_imports = self.s.call("GET", "/v1/collections/imports", token=self.friend_token)[1]["imports"]
        self.assertEqual(len(friend_imports), 1)
        # the sender turns the link off: the recipient's imported copy stays theirs
        self.assertTrue(self.s.call("POST", f"/app/api/shares/{sh['id']}/revoke", {}, user=ME)[1]["ok"])
        self.assertEqual(self.s.call("GET", f"/app/api/share/{sh['code']}", user=FRIEND)[0], 410)
        self.assertEqual(len(self.s.call("GET", "/v1/collections/imports", token=self.friend_token)[1]["imports"]), 1)
        # expiry
        c, sh2 = self.s.call("POST", "/app/api/shares", {"kind": "selection", "days": 1, "items": [{"libId": "a1"}]}, user=ME)
        self.s.accounts.db.execute("UPDATE shares SET expires_utc='2000-01-01T00:00:00Z' WHERE id=?", (sh2["id"],))
        c, r = self.s.call("GET", f"/app/api/share/{sh2['code']}", user=FRIEND)
        self.assertEqual((c, r["state"]), (410, "expired"))
        mine = {x["id"]: x for x in self.s.call("GET", "/app/api/shares", user=ME)[1]["shares"]}
        self.assertTrue(mine[sh2["id"]]["expired"] and mine[sh2["id"]]["revoked"])
        self.assertEqual(self.s.call("POST", "/app/api/shares", {"kind": "selection", "items": []}, user=ME)[0], 400)


if __name__ == "__main__":
    unittest.main()
