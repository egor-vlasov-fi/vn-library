"""Tests for vnl_inbox.py (standard library only): python -I test_vnl_inbox.py."""
import json, os, sys, tempfile, threading, unittest, urllib.request, urllib.error
from http.server import ThreadingHTTPServer

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import vnl_inbox as v  # noqa: E402


class FakeTg:
    def __init__(self): self.sent = []
    def send(self, chat_id, text): self.sent.append((chat_id, text))


def upd(uid, text, sender=42, chat_type="private"):
    return {"update_id": uid, "message": {"from": {"id": sender}, "chat": {"id": sender, "type": chat_type}, "text": text}}


class StoreTests(unittest.TestCase):
    def setUp(self):
        self.dir = tempfile.mkdtemp()
        self.store = v.Store(os.path.join(self.dir, "q.sqlite3"))
        self.tg = FakeTg()

    def test_links(self):
        self.assertEqual(v.parse_links("x https://vndb.org/v12402/chars and store.steampowered.com/app/5167480/Demo/ vndb.org/v12402"),
                         [("vndb", "vndb:v12402", "https://vndb.org/v12402"), ("steam", "steam:5167480", "https://store.steampowered.com/app/5167480/")])
        self.assertEqual(v.parse_links("hello"), [])
        self.assertEqual(v.parse_links("https://s.team/a/42")[0][1], "steam:42")

    def test_stores_once_per_update_and_survives_reopen(self):
        v.handle_update(self.store, self.tg, 42, upd(10, "https://vndb.org/v4"))
        v.handle_update(self.store, self.tg, 42, upd(10, "https://vndb.org/v4"))  # the same update again (restart)
        self.assertEqual(len(self.store.open_items()), 1)
        self.assertEqual(len(self.tg.sent), 1)
        reopened = v.Store(self.store.path)
        self.assertEqual(reopened.meta("last_update_id"), "10")
        self.assertEqual(len(reopened.open_items()), 1)

    def test_repeated_link_is_not_queued_twice(self):
        v.handle_update(self.store, self.tg, 42, upd(1, "https://vndb.org/v4"))
        v.handle_update(self.store, self.tg, 42, upd(2, "see vndb.org/v4 again"))
        self.assertEqual(len(self.store.open_items()), 1)
        self.assertIn("Already waiting", self.tg.sent[-1][1])
        iid = self.store.open_items()[0]["id"]
        self.store.ack(iid, "imported", "v4", "CLANNAD", None)
        v.handle_update(self.store, self.tg, 42, upd(3, "https://vndb.org/v4"))
        self.assertIn("Already added earlier", self.tg.sent[-1][1])
        self.assertEqual(self.store.open_items(), [])

    def test_dismissed_link_can_be_sent_again(self):
        v.handle_update(self.store, self.tg, 42, upd(1, "https://vndb.org/v4"))
        self.store.ack(self.store.open_items()[0]["id"], "dismissed", None, None, None)
        v.handle_update(self.store, self.tg, 42, upd(2, "https://vndb.org/v4"))
        self.assertEqual(len(self.store.open_items()), 1)

    def test_only_the_authorized_private_chat(self):
        v.handle_update(self.store, self.tg, 42, upd(1, "https://vndb.org/v4", sender=7))
        v.handle_update(self.store, self.tg, 42, upd(2, "https://vndb.org/v4", chat_type="group"))
        self.assertEqual(self.store.open_items(), [])
        self.assertEqual(self.tg.sent, [])  # no reply to strangers
        self.assertEqual(self.store.meta("last_update_id"), "2")

    def test_ack_is_idempotent(self):
        v.handle_update(self.store, self.tg, 42, upd(1, "https://vndb.org/v4"))
        iid = self.store.open_items()[0]["id"]
        self.assertEqual(self.store.ack(iid, "imported", "v4", "CLANNAD", None), (True, True))
        self.assertEqual(self.store.ack(iid, "present", "v4", "CLANNAD", None), (True, False))
        self.assertEqual(self.store.ack(999, "imported", None, None, None), (False, False))


class ApiTests(unittest.TestCase):
    def setUp(self):
        d = tempfile.mkdtemp()
        self.store = v.Store(os.path.join(d, "q.sqlite3"))
        self.tg = FakeTg()
        self.token = "t" * 40
        self.httpd = ThreadingHTTPServer(("127.0.0.1", 0), v.make_handler(self.store, self.tg, {"api_token": self.token, "notify_on_import": True}))
        threading.Thread(target=self.httpd.serve_forever, daemon=True).start()
        self.base = f"http://127.0.0.1:{self.httpd.server_address[1]}"
        v.handle_update(self.store, self.tg, 42, upd(1, "https://vndb.org/v4"))

    def tearDown(self):
        self.httpd.shutdown()

    def call(self, method, path, body=None, token=None):
        req = urllib.request.Request(self.base + path, method=method, data=None if body is None else json.dumps(body).encode(),
                                     headers={"Authorization": f"Bearer {token or self.token}", "Content-Type": "application/json"})
        try:
            with urllib.request.urlopen(req) as r:
                return r.status, json.loads(r.read())
        except urllib.error.HTTPError as e:
            return e.code, json.loads(e.read())

    def test_needs_the_token(self):
        self.assertEqual(self.call("GET", "/v1/items", token="wrong")[0], 401)
        self.assertEqual(self.call("GET", "/v1/health")[1]["open"], 1)

    def test_list_ack_note(self):
        code, body = self.call("GET", "/v1/items")
        iid = body["items"][0]["id"]
        self.assertEqual(self.call("POST", f"/v1/items/{iid}/note", {"note": "Choose one"})[0], 200)
        self.assertIn("Needs attention", self.tg.sent[-1][1])
        self.assertEqual(self.call("POST", f"/v1/items/{iid}/ack", {"result": "bogus"})[0], 400)
        self.assertEqual(self.call("POST", f"/v1/items/{iid}/ack", {"result": "imported", "vnId": "v4", "title": "CLANNAD"}), (200, {"ok": True, "changed": True}))
        self.assertIn("Added to Want to read: CLANNAD", self.tg.sent[-1][1])
        n = len(self.tg.sent)
        self.assertEqual(self.call("POST", f"/v1/items/{iid}/ack", {"result": "imported"}), (200, {"ok": True, "changed": False}))
        self.assertEqual(len(self.tg.sent), n)  # no second notification
        self.assertEqual(self.call("GET", "/v1/items")[1]["items"], [])


if __name__ == "__main__":
    unittest.main()
