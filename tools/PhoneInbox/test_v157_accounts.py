"""v1.57 accounts: friends with libraries of their own on one service (python test_v157_accounts.py).

Real HTTP against an in-process server, fake Telegram + VNDB (fake_telegram.py), signed Mini App initData for each user."""
import importlib.util, json, os, shutil, sqlite3, sys, tempfile, threading, time, unittest, urllib.error, urllib.request
from http.server import ThreadingHTTPServer

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import vnl_inbox as v  # noqa: E402
import fake_telegram as ft  # noqa: E402
from test_vnl_inbox import BASE, BOT, ME, reset_fake, signed  # noqa: E402

FRIEND, STRANGER = 777, 778
API = "owner-launcher-api-token-0123456789"


class Server:
    def __init__(self, d, app_url="https://inbox.example.org/app/"):
        self.dir = d
        self.store = v.Store(os.path.join(d, "vnl-inbox.sqlite3"), 1001)
        self.tg = v.Telegram(BOT, BASE)
        self.cfg = {"api_token": API, "telegram_token": BOT, "allowed_user_id": ME, "notify_on_import": True, "data_dir": d,
                    "miniapp_url": app_url, "games_catalog": False}
        self.app = v.MiniApp(self.store, v.Vndb(BASE + "/vndb/kana"), ME)
        self.accounts = v.Accounts(d, self.store.path, ME)
        self.hub = v.Hub(self.accounts, self.store, self.cfg, self.tg, self.app.vndb, app_url, owner_app=self.app)
        self.httpd = ThreadingHTTPServer(("127.0.0.1", 0), v.make_handler(self.store, self.tg, self.cfg, self.app, self.hub))
        threading.Thread(target=self.httpd.serve_forever, daemon=True).start()
        self.base = f"http://127.0.0.1:{self.httpd.server_address[1]}"

    def stop(self):
        self.httpd.shutdown(); self.httpd.server_close()
        for c in self.hub._ctx.values():
            try:
                c.store.db.close()
            except Exception:
                pass
        self.accounts.db.close()

    def call(self, method, path, body=None, user=None, token=None, headers=None):
        h = dict(headers or {})
        if user is not None:
            h["X-Telegram-Init-Data"] = user if isinstance(user, str) else signed(user)
        if token:
            h["Authorization"] = f"Bearer {token}"
        data = None if body is None else json.dumps(body).encode()
        if data is not None:
            h["Content-Type"] = "application/json"
        req = urllib.request.Request(self.base + path, data=data, method=method, headers=h)
        try:
            with urllib.request.urlopen(req, timeout=15) as r:
                return r.status, json.loads(r.read() or b"{}")
        except urllib.error.HTTPError as e:
            with e:
                return e.code, json.loads(e.read() or b"{}")


class Base(unittest.TestCase):
    def setUp(self):
        reset_fake()
        self.dir = tempfile.mkdtemp()
        self.s = Server(self.dir)

    def tearDown(self):
        self.s.stop()
        shutil.rmtree(self.dir, ignore_errors=True)

    def invite(self, user=ME, **kw):
        return self.s.call("POST", "/app/api/invites", kw, user=user)

    def join(self, user=FRIEND):
        code, inv = self.invite()
        self.assertEqual(code, 200, inv)
        return self.s.call("POST", "/app/api/invite/redeem", {"code": inv["code"]}, user=user)

    def pair(self, user=FRIEND, device="Friend PC"):
        c, p = self.s.call("POST", "/app/api/pairing", {}, user=user)
        self.assertEqual(c, 200, p)
        c, r = self.s.call("POST", "/v1/pair", {"code": p["display"], "device": device})
        self.assertEqual(c, 200, r)
        return r["token"]


class InviteTests(Base):
    def test_stranger_needs_an_invitation(self):
        c, b = self.s.call("GET", "/app/api/want", user=FRIEND)
        self.assertEqual((c, b.get("needInvite")), (403, True))
        self.assertEqual(self.s.call("POST", "/app/api/add", {"vnId": "v17"}, user=FRIEND)[0], 403)

    def test_owner_creates_a_single_use_invitation_that_makes_an_account(self):
        c, inv = self.invite()
        self.assertEqual(c, 200)
        self.assertTrue(inv["link"].startswith("https://t.me/fake_vnl_bot?start=inv_"), inv)
        self.assertEqual(inv["link"].split("inv_")[1], inv["code"])
        c, r = self.s.call("POST", "/app/api/invite/redeem", {"code": inv["code"]}, user=FRIEND)
        self.assertEqual((c, r["result"]), (200, "created"))
        self.assertEqual(self.s.call("GET", "/app/api/want", user=FRIEND)[0], 200)
        me = self.s.call("GET", "/app/api/me", user=FRIEND)[1]
        self.assertEqual((me["role"], me["owner"], me["name"]), ("member", False, "T"))
        # the menu button is set for the friend's chat
        self.assertTrue(any(a.get("menu", {}).get("chat_id") == FRIEND for a in ft.answers))
        # reuse by someone else: refused, and no account for them
        c, r = self.s.call("POST", "/app/api/invite/redeem", {"code": inv["code"]}, user=STRANGER)
        self.assertEqual((c, r["result"]), (410, "used"))
        self.assertEqual(self.s.call("GET", "/app/api/want", user=STRANGER)[0], 403)
        lst = self.s.call("GET", "/app/api/invites", user=ME)[1]
        self.assertEqual(lst["invites"][0]["state"], "used")
        self.assertNotIn("code", lst["invites"][0])  # codes are never listed

    def test_expiry_revocation_and_bad_codes(self):
        _, a = self.invite()
        with self.s.accounts._lock:
            self.s.accounts.db.execute("UPDATE invites SET expires_utc='2000-01-01T00:00:00Z' WHERE id=?", (a["id"],))
        self.assertEqual(self.s.call("POST", "/app/api/invite/redeem", {"code": a["code"]}, user=FRIEND)[1]["result"], "expired")
        _, b = self.invite()
        self.assertTrue(self.s.call("POST", f"/app/api/invites/{b['id']}/revoke", {}, user=ME)[1]["ok"])
        self.assertEqual(self.s.call("POST", "/app/api/invite/redeem", {"code": b["code"]}, user=FRIEND)[1]["result"], "revoked")
        for bad in ("", "x", "A" * 30, b["code"][:-1] + ("A" if b["code"][-1] != "A" else "B")):
            self.assertIn(self.s.call("POST", "/app/api/invite/redeem", {"code": bad}, user=FRIEND)[1]["result"], ("invalid",), bad)
        self.assertEqual(self.s.call("GET", "/app/api/want", user=FRIEND)[0], 403)
        # a tampered signature never redeems
        _, c = self.invite()
        self.assertEqual(self.s.call("POST", "/app/api/invite/redeem", {"code": c["code"]}, user=signed(FRIEND, tamper=True))[0], 401)

    def test_only_the_owner_manages_invitations(self):
        self.join()
        self.assertEqual(self.invite(user=FRIEND)[0], 403)
        self.assertEqual(self.s.call("GET", "/app/api/invites", user=FRIEND)[0], 403)
        self.assertEqual(self.s.call("POST", "/app/api/members/1/disable", {}, user=FRIEND)[0], 403)

    def test_a_member_keeps_their_account_and_the_invitation_stays_unused(self):
        self.join()
        _, inv = self.invite()
        self.assertEqual(self.s.call("POST", "/app/api/invite/redeem", {"code": inv["code"]}, user=FRIEND)[1]["result"], "member")
        self.assertEqual(self.s.call("GET", "/app/api/invites", user=ME)[1]["invites"][0]["state"], "open")

    def test_disable_removes_access_and_tokens(self):
        self.join()
        tok = self.pair()
        fid = [m for m in self.s.accounts.members() if m["role"] == "member"][0]["id"]
        self.assertTrue(self.s.call("POST", f"/app/api/members/{fid}/disable", {}, user=ME)[1]["ok"])
        self.assertEqual(self.s.call("GET", "/app/api/want", user=FRIEND)[0], 403)
        self.assertEqual(self.s.call("GET", "/v1/items", token=tok)[0], 401)
        self.assertFalse(self.s.accounts.disable(1))  # never the owner


class PairingTests(Base):
    def test_one_time_short_lived_code(self):
        self.join()
        c, p = self.s.call("POST", "/app/api/pairing", {}, user=FRIEND)
        self.assertRegex(p["display"], r"^[A-Z2-9]{4}-[A-Z2-9]{4}$")
        self.assertTrue(p["bundle"].startswith("vnlpair1:"))
        self.assertEqual(self.s.call("POST", "/v1/pair", {"code": "ZZZZ-ZZZZ"})[0], 400)
        c, r = self.s.call("POST", "/v1/pair", {"code": p["display"].lower(), "device": "Friend PC"})
        self.assertEqual(c, 200)
        self.assertEqual(r["account"]["role"], "member")
        self.assertGreaterEqual(len(r["token"]), 40)
        self.assertEqual(self.s.call("POST", "/v1/pair", {"code": p["display"]})[1]["result"], "used")
        self.assertEqual(self.s.call("GET", "/v1/health", token=r["token"])[1]["account"]["role"], "member")
        # stored only as a hash
        rows = self.s.accounts.db.execute("SELECT hash FROM tokens").fetchall()
        self.assertNotIn(r["token"], json.dumps(rows))
        devs = self.s.call("GET", "/app/api/me", user=FRIEND)[1]["devices"]
        self.assertEqual([d["device"] for d in devs], ["Friend PC"])
        self.assertTrue(self.s.call("POST", f"/app/api/devices/{devs[0]['id']}/revoke", {}, user=FRIEND)[1]["ok"])
        self.assertEqual(self.s.call("GET", "/v1/health", token=r["token"])[0], 401)

    def test_expired_and_replaced_codes(self):
        self.join()
        _, p1 = self.s.call("POST", "/app/api/pairing", {}, user=FRIEND)
        _, p2 = self.s.call("POST", "/app/api/pairing", {}, user=FRIEND)  # a new code replaces the first
        self.assertEqual(self.s.call("POST", "/v1/pair", {"code": p1["code"]})[1]["result"], "expired")
        with self.s.accounts._lock:
            self.s.accounts.db.execute("UPDATE pairings SET expires_utc='2000-01-01T00:00:00Z'")
        self.assertEqual(self.s.call("POST", "/v1/pair", {"code": p2["code"]})[1]["result"], "expired")

    def test_guessing_is_throttled(self):
        for _ in range(v.PAIR_FAIL_LIMIT):
            self.assertEqual(self.s.call("POST", "/v1/pair", {"code": "ABCD-EFGH"})[0], 400)
        self.join()
        _, p = self.s.call("POST", "/app/api/pairing", {}, user=FRIEND)
        self.assertEqual(self.s.call("POST", "/v1/pair", {"code": p["code"]})[0], 429)  # even a right code waits now


class IsolationTests(Base):
    def setUp(self):
        super().setUp()
        self.join()
        self.ftok = self.pair()

    def test_each_account_sees_only_its_own_queue_lists_and_library(self):
        # both add different titles while their PCs are offline
        self.assertEqual(self.s.call("POST", "/app/api/add", {"vnId": "v12402", "opId": "owner-op-0001"}, user=ME)[1]["result"], "queued")
        self.assertEqual(self.s.call("POST", "/app/api/add", {"vnId": "v17", "opId": "friend-op-001"}, user=FRIEND)[1]["result"], "queued")
        own = self.s.call("GET", "/v1/items", token=API)[1]["items"]
        fr = self.s.call("GET", "/v1/items", token=self.ftok)[1]["items"]
        self.assertEqual([i["key"] for i in own], ["vndb:v12402"])
        self.assertEqual([i["key"] for i in fr], ["vndb:v17"])
        self.assertEqual(own[0]["id"], fr[0]["id"])  # both queues number from 1001: an id never selects another account's item
        # the friend acknowledges "their" #1001: the owner's #1001 stays open
        self.assertEqual(self.s.call("POST", f"/v1/items/{fr[0]['id']}/ack", {"result": "imported", "vnId": "v17", "title": "Friend VN"}, token=self.ftok)[0], 200)
        self.assertEqual([i["key"] for i in self.s.call("GET", "/v1/items", token=API)[1]["items"]], ["vndb:v12402"])
        self.assertEqual(self.s.call("GET", "/v1/items", token=self.ftok)[1]["items"], [])
        # Want to read snapshots and libraries
        self.s.call("PUT", "/v1/want", {"generatedUtc": "2026-12-13T00:00:00Z", "items": [{"vnId": "v17", "title": "Friend VN"}]}, token=self.ftok)
        self.s.call("PUT", "/v1/library", {"generatedUtc": "2026-12-13T00:00:00Z", "items": [
            {"id": "e1", "title": "Friend Game", "shelf": "vn", "vnId": "v17", "coverUrl": "https://t.vndb.org/cv/1.jpg", "status": "Reading",
             "exePath": "C:\\Games\\secret.exe", "workingDirectory": "C:\\Users\\friend"}],  # scan-secrets: test-fixture (a fake path that must be dropped)
            "collections": [{"id": "c1", "name": "Cozy", "ids": ["e1", "nope"]}]}, token=self.ftok)
        self.assertEqual([i["id"] for i in self.s.call("GET", "/app/api/want", user=FRIEND)[1]["items"]], ["v17"])
        self.assertFalse(any(i["id"] == "v17" for i in self.s.call("GET", "/app/api/want", user=ME)[1]["items"]))
        lib = self.s.call("GET", "/app/api/library", user=FRIEND)[1]
        self.assertEqual([i["title"] for i in lib["items"]], ["Friend Game"])
        self.assertEqual(lib["collections"][0]["ids"], ["e1"])
        self.assertNotIn("secret.exe", json.dumps(lib))
        self.assertFalse(self.s.call("GET", "/app/api/library", user=ME)[1]["synced"])
        # the friend's file holds no owner data and vice versa
        fdb = os.path.join(self.dir, "accounts", "2.sqlite3")
        self.assertTrue(os.path.exists(fdb))
        with sqlite3.connect(fdb) as c:
            self.assertEqual([r[0] for r in c.execute("SELECT key FROM items")], ["vndb:v17"])
            self.assertNotIn("secret.exe", c.execute("SELECT items FROM library_snapshot").fetchone()[0])
        with sqlite3.connect(self.s.store.path) as c:
            self.assertEqual([r[0] for r in c.execute("SELECT key FROM items")], ["vndb:v12402"])

    def test_request_fields_cannot_select_another_account(self):
        self.s.call("POST", "/app/api/add", {"vnId": "v12402", "opId": "owner-op-0002"}, user=ME)
        # account / user / device fields in bodies, queries and headers are ignored: only the credential decides
        tricks = {"account": 1, "accountId": 1, "userId": ME, "user": {"id": ME}, "device": "owner"}
        self.assertEqual(self.s.call("GET", "/v1/items?account=1&user=42", token=self.ftok, headers={"X-Account": "1", "X-User-Id": str(ME)})[1]["items"], [])
        c, b = self.s.call("POST", "/v1/items/1001/ack", {"result": "dismissed", **tricks}, token=self.ftok)
        self.assertEqual(c, 404)  # the friend has no #1001
        self.assertEqual(len(self.s.call("GET", "/v1/items", token=API)[1]["items"]), 1)
        self.assertEqual(self.s.call("GET", "/app/api/queue", user=signed(FRIEND, tamper=True))[0], 401)  # user id changed after signing
        q = self.s.call("GET", "/app/api/queue", user=FRIEND)[1]
        self.assertEqual(q["items"], [])
        # an opId reused by another account is that account's own operation
        self.assertEqual(self.s.call("POST", "/app/api/add", {"vnId": "v17", "opId": "owner-op-0002", **tricks}, user=FRIEND)[1]["result"], "queued")
        self.assertEqual([i["key"] for i in self.s.call("GET", "/v1/items", token=self.ftok)[1]["items"]], ["vndb:v17"])
        # a token that was never issued, or the owner's token with a byte changed
        self.assertEqual(self.s.call("GET", "/v1/items", token="x" * 43)[0], 401)
        self.assertEqual(self.s.call("GET", "/v1/items", token=API[:-1] + "!")[0], 401)

    def test_offline_add_retry_and_lost_acknowledgement(self):
        r1 = self.s.call("POST", "/app/api/add", {"vnId": "v17", "opId": "friend-retry-01"}, user=FRIEND)[1]
        r2 = self.s.call("POST", "/app/api/add", {"vnId": "v17", "opId": "friend-retry-01"}, user=FRIEND)[1]  # a retried request
        r3 = self.s.call("POST", "/app/api/add", {"vnId": "v17", "opId": "friend-retry-02"}, user=FRIEND)[1]  # a second tap
        self.assertEqual((r1["result"], r2.get("repeat"), r3["result"]), ("queued", True, "waiting"))
        items = self.s.call("GET", "/v1/items", token=self.ftok)[1]["items"]
        self.assertEqual(len(items), 1)
        self.assertEqual(self.s.call("GET", "/app/api/want", user=FRIEND)[1]["items"][0]["status"], "adding")  # pending until the PC confirms
        # restart of the service: still waiting
        self.s.stop()
        self.s = Server(self.dir)
        self.assertEqual(len(self.s.call("GET", "/v1/items", token=self.ftok)[1]["items"]), 1)
        # the launcher saves it, the acknowledgement is lost, it acknowledges again on the next sync
        ack = {"result": "imported", "vnId": "v17", "title": "Friend VN"}
        self.assertTrue(self.s.call("POST", f"/v1/items/{items[0]['id']}/ack", ack, token=self.ftok)[1]["changed"])
        self.assertFalse(self.s.call("POST", f"/v1/items/{items[0]['id']}/ack", ack, token=self.ftok)[1]["changed"])
        self.assertEqual(self.s.call("GET", "/v1/items", token=self.ftok)[1]["items"], [])
        st = self.s.call("GET", "/app/api/want", user=FRIEND)[1]["items"]
        self.assertEqual([(i["id"], i["status"]) for i in st], [("v17", "saved")])
        self.assertEqual(self.s.call("POST", "/app/api/add", {"vnId": "v17", "opId": "friend-retry-03"}, user=FRIEND)[1]["result"], "saved")


class BotRoutingTests(Base):
    def upd(self, uid, sender, text):
        return {"update_id": uid, "message": {"message_id": 0, "from": {"id": sender, "first_name": "F"}, "chat": {"id": sender, "type": "private"}, "text": text}}

    def test_each_chat_uses_its_own_queue_and_strangers_get_only_the_invite_button(self):
        router = v.Router(self.s.hub)
        router.handle(self.upd(5001, STRANGER, "https://vndb.org/v17"))
        self.assertEqual(self.s.store.counts(), {})
        self.assertFalse([m for m in ft.sent if m.get("chat_id") == STRANGER])
        router.handle(self.upd(5002, STRANGER, "/start inv_" + "a" * 24))
        b = [m for m in ft.sent if m.get("chat_id") == STRANGER][-1]
        self.assertIn("/app/?invite=" + "a" * 24, json.dumps(b))
        self.join()
        router.handle(self.upd(5003, FRIEND, "https://vndb.org/v17"))
        router.handle(self.upd(5004, ME, "https://vndb.org/v12402"))
        router.handle(self.upd(5004, ME, "https://vndb.org/v12402"))  # a repeated update after a restart
        fctx = self.s.hub.ctx(self.s.accounts.by_tg(FRIEND))
        self.assertEqual([i["key"] for i in fctx.store.open_items()], ["vndb:v17"])
        self.assertEqual([i["key"] for i in self.s.store.open_items()], ["vndb:v12402"])
        self.assertEqual(int(self.s.store.meta("last_update_id")), 5004)  # the global offset lives in the owner's file


class MigrationTests(unittest.TestCase):
    """A copy of a single-account database (written by the production version) is served as the owner's account, in place, and the
    production version still serves it after this version ran (rollback)."""

    PROD = os.environ.get("VNL_PROD_SRC")  # vnl_inbox.py of the deployed branch, for the rollback check

    def test_existing_queue_becomes_the_owner_account_in_place(self):
        reset_fake()
        d = tempfile.mkdtemp()
        try:
            old = v.Store(os.path.join(d, "vnl-inbox.sqlite3"), 1001)
            old.receive(1, ME, v.parse_links("https://vndb.org/v12402 https://vndb.org/v17"))
            old.put_want([{"vnId": "v2002", "title": "Saved"}], "2026-12-01T00:00:00Z")
            v.GameOps(old).op("add", "igdb:1", "Game", None, "op-before-1")
            old.db.close()
            before = {t: n for t, n in sqlite3.connect(os.path.join(d, "vnl-inbox.sqlite3")).execute(
                "SELECT 'items', COUNT(*) FROM items UNION ALL SELECT 'want', count FROM want_snapshot UNION ALL SELECT 'ops', COUNT(*) FROM game_ops")}
            s = Server(d)
            try:
                items = s.call("GET", "/v1/items", token=API)[1]["items"]  # the existing token still works
                self.assertEqual([i["key"] for i in items], ["vndb:v12402", "vndb:v17"])
                self.assertTrue(any(i["id"] == "v2002" for i in s.call("GET", "/app/api/want", user=ME)[1]["items"]))
                self.assertEqual(s.call("GET", "/app/api/me", user=ME)[1]["role"], "owner")
                self.assertEqual(s.accounts.owner()["dbFile"], "vnl-inbox.sqlite3")
            finally:
                s.stop()
            after = {t: n for t, n in sqlite3.connect(os.path.join(d, "vnl-inbox.sqlite3")).execute(
                "SELECT 'items', COUNT(*) FROM items UNION ALL SELECT 'want', count FROM want_snapshot UNION ALL SELECT 'ops', COUNT(*) FROM game_ops")}
            self.assertEqual(before, after)
            self.assertTrue(os.path.exists(os.path.join(d, "accounts.sqlite3")))  # the registry beside the queue; the queue file kept its name
            # start again: the registry is reused (one owner), nothing renumbered
            s = Server(d)
            try:
                self.assertEqual([m["role"] for m in s.accounts.members()], ["owner"])
                self.assertEqual(len(s.call("GET", "/v1/items", token=API)[1]["items"]), 2)
            finally:
                s.stop()
            if self.PROD and os.path.exists(self.PROD):  # rollback: the production version opens the same file
                spec = importlib.util.spec_from_file_location("vnl_prod", self.PROD)
                prod = importlib.util.module_from_spec(spec)
                spec.loader.exec_module(prod)
                st = prod.Store(os.path.join(d, "vnl-inbox.sqlite3"), 1001)
                self.assertEqual([i["key"] for i in st.open_items()], ["vndb:v12402", "vndb:v17"])
                self.assertEqual(st.get_want()["items"][0]["vnId"], "v2002")
                st.db.close()
        finally:
            shutil.rmtree(d, ignore_errors=True)


if __name__ == "__main__":
    unittest.main()
