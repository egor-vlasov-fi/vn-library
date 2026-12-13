"""Tests for vnl_inbox.py (standard library only): python -I test_vnl_inbox.py.

The bot is driven with real Telegram/VNDB HTTP clients against fake_telegram.py running in-process."""
import json, logging, os, sqlite3, sys, tempfile, threading, unittest, urllib.parse, urllib.request, urllib.error
from http.server import ThreadingHTTPServer

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import vnl_inbox as v  # noqa: E402
import fake_telegram as ft  # noqa: E402

FAKE = ThreadingHTTPServer(("127.0.0.1", 0), ft.H)
threading.Thread(target=FAKE.serve_forever, daemon=True).start()
BASE = f"http://127.0.0.1:{FAKE.server_address[1]}"
ME = 42


def reset_fake():
    with ft.cond:
        ft.updates.clear(); ft.sent.clear(); ft.answers.clear(); ft.messages.clear()
    ft.config.update({"photo_fail": False, "vndb": "ok"})


class Chat:
    """One private chat with the bot: send text, tap buttons, read what the chat shows."""

    def __init__(self, store, allowed=ME):
        self.store = store
        self.tg = v.Telegram("TEST:fake", BASE)
        self.bot = v.Bot(store, self.tg, allowed, v.Vndb(BASE + "/vndb/kana"))
        self.uid = 100

    def next_uid(self):
        self.uid += 1
        return self.uid

    def send(self, text, sender=ME, chat_type="private", uid=None):
        u = {"update_id": uid or self.next_uid(), "message": {"message_id": 0, "from": {"id": sender}, "chat": {"id": sender, "type": chat_type}, "text": text}}
        self.bot.handle(u)
        return u

    def find(self, label):
        for mid in sorted(ft.messages, reverse=True):
            m = ft.messages[mid]
            if m.get("deleted"):
                continue
            for row in (m.get("reply_markup") or {}).get("inline_keyboard", []):
                for b in row:
                    if label in b["text"]:
                        return mid, b
        raise AssertionError(f"no button {label!r} in {self.live()}")

    def tap(self, label=None, data=None, mid=None, sender=ME, uid=None):
        if data is None:
            mid, b = self.find(label)
            data = b["callback_data"]
        m = ft.messages.get(mid, {"chat_id": sender})
        msg = {"message_id": mid, "chat": {"id": m["chat_id"], "type": "private"}}
        if m.get("photo"):
            msg["photo"] = [{"file_id": "x"}]
        u = {"update_id": uid or self.next_uid(), "callback_query": {"id": f"cb{self.uid}", "from": {"id": sender}, "message": msg, "data": data}}
        self.bot.handle(u)
        return u

    def live(self):
        return [dict(id=k, **m) for k, m in sorted(ft.messages.items()) if not m.get("deleted")]

    def last(self):
        return self.live()[-1]

    @staticmethod
    def body(m):
        return m.get("text") or m.get("caption") or ""

    @staticmethod
    def buttons(m):
        return [b for row in (m.get("reply_markup") or {}).get("inline_keyboard", []) for b in row]


class Base(unittest.TestCase):
    def setUp(self):
        reset_fake()
        self.dir = tempfile.mkdtemp()
        self.store = v.Store(os.path.join(self.dir, "q.sqlite3"))
        self.chat = Chat(self.store)


class LinkTests(Base):
    """The v1.40 behaviour: links pasted into the chat."""

    def test_links(self):
        self.assertEqual(v.parse_links("x https://vndb.org/v12402/chars and store.steampowered.com/app/5167480/Demo/ vndb.org/v12402"),
                         [("vndb", "vndb:v12402", "https://vndb.org/v12402"), ("steam", "steam:5167480", "https://store.steampowered.com/app/5167480/")])
        self.assertEqual(v.parse_links("hello"), [])
        self.assertEqual(v.parse_links("https://s.team/a/42")[0][1], "steam:42")

    def test_stores_once_per_update_and_survives_reopen(self):
        self.chat.send("https://vndb.org/v4", uid=10)
        self.chat.send("https://vndb.org/v4", uid=10)  # the same update again (restart)
        self.assertEqual(len(self.store.open_items()), 1)
        self.assertEqual(len(ft.sent), 1)
        self.assertIn("Queued #1", ft.sent[0]["text"])
        reopened = v.Store(self.store.path)
        self.assertEqual(reopened.meta("last_update_id"), "10")
        self.assertEqual(len(reopened.open_items()), 1)

    def test_repeated_link_is_not_queued_twice(self):
        self.chat.send("https://vndb.org/v4")
        self.chat.send("see vndb.org/v4 again")
        self.assertEqual(len(self.store.open_items()), 1)
        self.assertIn("Already waiting", self.chat.last()["text"])
        iid = self.store.open_items()[0]["id"]
        self.store.ack(iid, "imported", "v4", "CLANNAD", None)
        self.chat.send("https://vndb.org/v4")
        self.assertIn("Already in Want to read: CLANNAD", self.chat.last()["text"])  # v1.42: membership, not "added earlier"
        self.assertEqual(self.store.open_items(), [])

    def test_dismissed_link_can_be_sent_again(self):
        self.chat.send("https://vndb.org/v4")
        self.store.ack(self.store.open_items()[0]["id"], "dismissed", None, None, None)
        self.chat.send("https://vndb.org/v4")
        self.assertEqual(len(self.store.open_items()), 1)

    def test_only_the_authorized_private_chat(self):
        self.chat.send("https://vndb.org/v4", sender=7, uid=1)
        self.chat.send("https://vndb.org/v4", chat_type="group", uid=2)
        self.chat.send("/start", sender=7, uid=3)
        self.chat.send("Fata Morgana", sender=7, uid=4)
        self.assertEqual(self.store.open_items(), [])
        self.assertEqual(ft.sent, [])  # no reply to strangers
        self.assertEqual(self.store.meta("last_update_id"), "4")

    def test_ack_is_idempotent(self):
        self.chat.send("https://vndb.org/v4")
        iid = self.store.open_items()[0]["id"]
        self.assertEqual(self.store.ack(iid, "imported", "v4", "CLANNAD", None), (True, True))
        self.assertEqual(self.store.ack(iid, "present", "v4", "CLANNAD", None), (True, False))
        self.assertEqual(self.store.ack(999, "imported", None, None, None), (False, False))


class MenuTests(Base):
    def search_fata(self):
        self.chat.send("/start")
        self.chat.tap("Search VNDB")
        self.chat.send("Fata Morgana")
        return self.chat.last()

    def test_start_menu(self):
        self.chat.send("/start")
        m = self.chat.last()
        self.assertEqual([b["text"] for b in self.chat.buttons(m)], ["Search VNDB", "Queue"])
        self.chat.tap("Search VNDB")
        self.assertEqual(len(self.chat.live()), 1, "the menu turns into the prompt in place")
        self.assertIn("Send me a title", self.chat.last()["text"])

    def test_results_separate_original_and_requiem_with_years(self):
        m = self.search_fata()
        labels = [b["text"] for b in self.chat.buttons(m)]
        self.assertIn("1. The House in Fata Morgana (2012)", labels)
        self.assertIn("3. The House in Fata Morgana: A Requiem for Innocence (2015)", labels)
        self.assertIn("Fata Morgana no Yakata -Another Episodes-", m["text"])  # the romaji title too
        self.assertEqual(m["parse_mode"], "HTML")

    def test_card_back_and_add(self):
        results = self.search_fata()
        self.chat.tap("Requiem for Innocence")
        card = self.chat.last()
        self.assertEqual(card["photo"], "https://t.vndb.org/cv/v18397.jpg")
        cap = card["caption"]
        for s in ("<b>The House in Fata Morgana: A Requiem for Innocence</b>", "2015 · NOVECT", "Length: about 14 h (300 votes)",
                  "Languages: English, Japanese", "The story of Requiem."):
            self.assertIn(s, cap)
        bs = self.chat.buttons(card)
        self.assertEqual([b["text"] for b in bs], ["Add to Want to read", "Open on VNDB", "Back"])
        self.assertEqual(bs[1]["url"], "https://vndb.org/v18397")
        self.assertTrue(ft.messages[results["id"]]["deleted"], "results replaced by the card")
        # Back: the same results again
        self.chat.tap("Back")
        back = self.chat.last()
        self.assertEqual(back["text"], results["text"])
        self.assertEqual([b["callback_data"] for b in self.chat.buttons(back)], [b["callback_data"] for b in self.chat.buttons(results)])
        # Add: queued once with the exact id, the card says so
        self.chat.tap("Requiem for Innocence")
        self.chat.tap("Add to Want to read")
        items = self.store.open_items()
        self.assertEqual([(i["key"], i["url"]) for i in items], [("vndb:v18397", "https://vndb.org/v18397")])
        self.assertEqual(ft.answers[-1]["text"], "Queued #1")
        card = self.chat.last()
        self.assertIn("⏳ Queued #1", card["caption"])
        self.assertEqual(self.chat.buttons(card)[0]["text"], "✓ Queued #1")
        # repeated taps and the same link pasted: still one item
        self.chat.tap("✓ Queued #1")
        self.assertEqual(ft.answers[-1]["text"], "Already queued as #1")
        self.chat.send("https://vndb.org/v18397")
        self.assertIn("Already waiting as #1", self.chat.last()["text"])
        self.assertEqual(len(self.store.open_items()), 1)
        self.assertEqual(self.store.queue()[0][0]["title"], "The House in Fata Morgana: A Requiem for Innocence")

    def test_same_tap_twice_after_restart_is_one_item(self):
        self.search_fata()
        self.chat.tap("Requiem for Innocence")
        mid, b = self.chat.find("Add to Want to read")
        self.chat.tap(data=b["callback_data"], mid=mid, uid=500)
        restarted = Chat(v.Store(self.store.path))
        restarted.tap(data=b["callback_data"], mid=mid, uid=500)  # Telegram re-delivers the same update
        self.assertEqual(len(self.store.open_items()), 1)

    def test_states_after_the_launcher_reports(self):
        self.search_fata()
        self.chat.tap("Requiem for Innocence")
        self.chat.tap("Add to Want to read")
        iid = self.store.open_items()[0]["id"]
        self.store.ack(iid, "imported", "v18397", "Fata Morgana no Yakata -Another Episodes-", None)
        self.chat.tap("Back")
        self.assertIn("3. ✓ The House in Fata Morgana: A Requiem for Innocence (2015)", [b["text"] for b in self.chat.buttons(self.chat.last())])
        self.chat.tap("Requiem for Innocence")
        self.assertIn("✅ Imported to Want to read (#1)", self.chat.last()["caption"])
        self.assertIn("#1 Imported: The House in Fata Morgana: A Requiem for Innocence", self.chat.bot.queue_screen().text)
        self.chat.tap("✓ Imported #1")
        self.assertEqual(ft.answers[-1]["text"], "Imported earlier (#1)")
        self.assertEqual(self.store.open_items(), [])

    def test_stranger_cannot_tap(self):
        self.search_fata()
        mid, b = self.chat.find("Requiem for Innocence")
        n_sent, n_ans = len(ft.sent), len(ft.answers)
        self.chat.tap(data=b["callback_data"], mid=mid, sender=7)
        self.chat.tap(data="a:1:v18397", mid=mid, sender=7)
        self.assertEqual((len(ft.sent), len(ft.answers)), (n_sent, n_ans))
        self.assertEqual(self.store.open_items(), [])

    def test_old_buttons(self):
        self.chat.send("/start")
        mid = self.chat.last()["id"]
        self.chat.tap(data="v:999:v1", mid=mid)
        self.assertEqual(ft.answers[-1]["text"], "That button is out of date.")
        self.assertIn("older menu", self.chat.last()["text"])
        self.chat.tap(data="zzz", mid=self.chat.last()["id"])
        self.chat.tap(data="a:1:../etc", mid=self.chat.last()["id"])
        self.assertEqual(self.store.open_items(), [])
        # an Add button whose search page is gone still queues that exact work
        self.chat.tap(data="a:999:v12402", mid=self.chat.last()["id"])
        self.assertEqual([i["key"] for i in self.store.open_items()], ["vndb:v12402"])
        self.assertIn("Queued #1", self.chat.last()["text"])
        # a button of a deleted message (edit fails): a new message is sent instead
        self.chat.tap(data="q", mid=99999)
        self.assertIn("<b>Queue</b>", self.chat.last()["text"])

    def test_no_results_and_vndb_errors(self):
        ft.config["vndb"] = "empty"
        self.chat.send("zzzz nothing")
        self.assertIn("No VNDB results for “zzzz nothing”", self.chat.last()["text"])
        ft.config["vndb"] = "error"
        self.chat.send("Fata Morgana")
        m = self.chat.last()
        self.assertIn("didn't work: VNDB answered 503", m["text"])
        ft.config["vndb"] = "ok"
        self.chat.tap("Try again")
        self.assertIn("Requiem for Innocence", self.chat.last()["text"])
        self.chat.send("a")
        self.assertIn("at least two letters", self.chat.last()["text"])

    def test_cover_problems_and_missing_metadata(self):
        ft.config["photo_fail"] = True
        self.search_fata()
        self.chat.tap("Requiem for Innocence")
        card = self.chat.last()
        self.assertIsNone(card["photo"])
        self.assertIn("The cover couldn't be loaded", card["text"])
        self.chat.tap("Add to Want to read")  # a text card is updated in place too
        self.assertIn("⏳ Queued #1", self.chat.last()["text"])
        ft.config["photo_fail"] = False
        self.chat.send("Explicit")
        self.chat.tap("Explicit Cover Test")
        card = self.chat.last()
        self.assertIsNone(card["photo"])
        for s in ("Cover hidden (explicit)", "Length: unknown", "Languages: unknown", "No description on VNDB."):
            self.assertIn(s, card["text"])

    def test_queue_screen(self):
        self.chat.send("https://vndb.org/v4 https://vndb.org/v5 https://store.steampowered.com/app/77/")
        ids = [i["id"] for i in self.store.open_items()]
        self.store.ack(ids[0], "imported", "v4", "CLANNAD", None)
        self.store.note(ids[2], "Steam app 77 matches 2 works on VNDB. Choose one.")
        self.chat.send("/start")
        self.assertIn("Queue (1 waiting) · 1 need attention", [b["text"] for b in self.chat.buttons(self.chat.last())][1])
        self.chat.tap("Queue")
        q = self.chat.last()["text"]
        self.assertIn("⏳ Waiting for VN Library (1)\n#2 vndb.org/v5", q)
        self.assertIn("⚠️ Needs attention in VN Library (1)\n#3 store.steampowered.com/app/77\n    <i>Steam app 77 matches", q)
        self.assertIn("Recently done\n#1 Imported: CLANNAD", q)
        self.chat.tap("Refresh")  # not modified: stays one message
        self.assertEqual(sum(1 for m in self.chat.live() if "<b>Queue</b>" in (m["text"] or "")), 1)

    def test_text_outside_the_menu_searches_and_commands_show_the_menu(self):
        self.chat.send("Fata Morgana")
        self.assertIn("VNDB results", self.chat.last()["text"])
        self.chat.send("/whatever")
        self.assertIn("Search VNDB", [b["text"] for b in self.chat.buttons(self.chat.last())])


class UnitTests(unittest.TestCase):
    def test_clean_description(self):
        self.assertEqual(v.clean_description("Hi [spoiler]no[/spoiler]there [url=/v1]X[/url].\n\n\n\n[From [url=https://a]Steam[/url]]"), "Hi there X.")
        s = v.clean_description("word " * 200, 50)
        self.assertLessEqual(len(s), 51)
        self.assertTrue(s.endswith("…"))
        self.assertEqual(v.clean_description(None), "")
        self.assertEqual(v.clean_description("One.\n\n---------------\n\nTwo."), "One.\n\nTwo.")

    def test_upgrades_a_v140_database(self):
        p = os.path.join(tempfile.mkdtemp(), "old.sqlite3")
        db = sqlite3.connect(p)
        db.executescript("""CREATE TABLE meta (k TEXT PRIMARY KEY, v TEXT NOT NULL);
            CREATE TABLE items (id INTEGER PRIMARY KEY AUTOINCREMENT, kind TEXT NOT NULL, key TEXT NOT NULL, url TEXT NOT NULL,
                received_utc TEXT NOT NULL, update_id INTEGER, chat_id INTEGER, state TEXT NOT NULL DEFAULT 'open',
                note TEXT, vn_id TEXT, title TEXT, done_utc TEXT, attempts INTEGER NOT NULL DEFAULT 0);
            INSERT INTO items(kind,key,url,received_utc) VALUES('vndb','vndb:v4','https://vndb.org/v4','2026-12-09T00:00:00Z');
            INSERT INTO meta VALUES('last_update_id','77');""")
        db.commit(); db.close()
        s = v.Store(p)
        self.assertEqual([i["key"] for i in s.open_items()], ["vndb:v4"])
        self.assertEqual(s.meta("last_update_id"), "77")
        self.assertIsNone(s.get(1)["label"])
        self.assertEqual(s.get_search(s.save_search(1, "q", [], False, None))["results"], [])

    def test_lengths_and_languages(self):
        self.assertEqual(v.length_text({"minutes": 2116, "lvotes": 1}), "about 35 h (1 vote)")
        self.assertEqual(v.length_text({"minutes": 70, "lvotes": 3}), "about 70 min (3 votes)")
        self.assertEqual(v.length_text({"length": 5}), "Very long (over 50 h)")
        self.assertIsNone(v.length_text({}))
        self.assertEqual(v.langs_text({"langs": ["ru", "ja", "en", "fr", "de", "es", "it", "ko"], "olang": "ja"}),
                         "English, Japanese, French, German, Italian, Korean +2")


class ApiTests(unittest.TestCase):
    def setUp(self):
        reset_fake()
        d = tempfile.mkdtemp()
        self.store = v.Store(os.path.join(d, "q.sqlite3"))
        self.chat = Chat(self.store)
        self.token = "t" * 40
        self.httpd = ThreadingHTTPServer(("127.0.0.1", 0), v.make_handler(self.store, self.chat.tg, {"api_token": self.token, "notify_on_import": True}))
        threading.Thread(target=self.httpd.serve_forever, daemon=True).start()
        self.base = f"http://127.0.0.1:{self.httpd.server_address[1]}"
        self.chat.send("https://vndb.org/v4")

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
        self.assertEqual(set(body["items"][0]), {"id", "kind", "key", "url", "receivedUtc", "note", "attempts"})  # the v1.40 contract
        iid = body["items"][0]["id"]
        self.assertEqual(self.call("POST", f"/v1/items/{iid}/note", {"note": "Choose one"})[0], 200)
        self.assertIn("Needs attention", ft.sent[-1]["text"])
        self.assertEqual(self.call("POST", f"/v1/items/{iid}/ack", {"result": "bogus"})[0], 400)
        self.assertEqual(self.call("POST", f"/v1/items/{iid}/ack", {"result": "imported", "vnId": "v4", "title": "CLANNAD"}), (200, {"ok": True, "changed": True}))
        self.assertIn("Imported to Want to read: CLANNAD", ft.sent[-1]["text"])
        n = len(ft.sent)
        self.assertEqual(self.call("POST", f"/v1/items/{iid}/ack", {"result": "imported"}), (200, {"ok": True, "changed": False}))
        self.assertEqual(len(ft.sent), n)  # no second notification
        self.assertEqual(self.call("GET", "/v1/items")[1]["items"], [])

    def test_present_says_already_saved(self):
        iid = self.store.open_items()[0]["id"]
        self.call("POST", f"/v1/items/{iid}/ack", {"result": "present", "vnId": "v4", "title": "CLANNAD"})
        self.assertIn("Already saved in Want to read: CLANNAD", ft.sent[-1]["text"])


class HostedConfigTests(unittest.TestCase):
    """serve (Railway / Docker): settings from environment variables, the queue under the volume."""

    def setUp(self):
        self.d = tempfile.mkdtemp()
        self.env = {"VNL_API_TOKEN": "a" * 43, "TELEGRAM_BOT_TOKEN": "123:dummy", "TELEGRAM_ALLOWED_USER_ID": "42", "PORT": "7123",
                    "RAILWAY_ENVIRONMENT": "production", "RAILWAY_VOLUME_MOUNT_PATH": self.d}

    def test_railway_environment(self):
        c = v.env_config(self.env)
        self.assertEqual(c["listen"], "0.0.0.0:7123")
        self.assertEqual(c["db_path"], os.path.join(self.d, "vnl-inbox.sqlite3"))
        self.assertEqual((c["telegram_token"], c["allowed_user_id"], c["first_item_id"]), ("123:dummy", 42, 1001))
        self.assertEqual((c["notify_on_import"], c["show_explicit_covers"]), (True, False))
        self.assertEqual(c["telegram_api_base"], "https://api.telegram.org")

    def test_defaults_and_api_only(self):
        env = {"VNL_API_TOKEN": "a" * 43, "VNL_DATA_DIR": self.d}
        c = v.env_config(env)
        self.assertEqual(c["listen"], "0.0.0.0:8080")
        self.assertNotIn("telegram_token", c)

    def test_refuses_bad_settings_without_echoing_secrets(self):
        bad = [({"VNL_API_TOKEN": "short"}, "VNL_API_TOKEN"),
               ({"TELEGRAM_ALLOWED_USER_ID": "me"}, "numeric"),
               ({"TELEGRAM_BOT_TOKEN": ""}, "TELEGRAM_BOT_TOKEN is not"),
               ({"PORT": "http"}, "PORT"),
               ({"RAILWAY_VOLUME_MOUNT_PATH": ""}, "no Railway volume"),
               ({"RAILWAY_VOLUME_MOUNT_PATH": os.path.join(self.d, "missing")}, "does not exist")]
        for change, words in bad:
            with self.assertRaises(v.ConfigError) as e:
                v.env_config({**self.env, **change})
            self.assertIn(words, str(e.exception))
            self.assertNotIn("123:dummy", str(e.exception))
        self.assertEqual(v.env_config({**self.env, "RAILWAY_VOLUME_MOUNT_PATH": "", "VNL_DATA_DIR": self.d, "VNL_ALLOW_EPHEMERAL": "1"})["data_dir"], self.d)

    def test_new_queue_numbers_from_1001_and_old_queues_keep_theirs(self):
        st = v.Store(os.path.join(self.d, "new.sqlite3"), 1001)
        self.assertEqual(st.receive(1, ME, v.parse_links("https://vndb.org/v4"))[0]["id"], 1001)
        st.db.close()
        st = v.Store(os.path.join(self.d, "new.sqlite3"), 5000)  # reopening never renumbers
        self.assertEqual(st.receive(2, ME, v.parse_links("https://vndb.org/v5"))[0]["id"], 1002)
        old = v.Store(os.path.join(self.d, "old.sqlite3"))
        old.receive(1, ME, v.parse_links("https://vndb.org/v4"))
        old.db.close()
        self.assertEqual(v.Store(os.path.join(self.d, "old.sqlite3"), 1001).receive(2, ME, v.parse_links("https://vndb.org/v5"))[0]["id"], 2)

    def test_connection_codes_match_the_launcher_format(self):
        code = v.connect_code("https://vn-inbox-example.up.railway.app/", "b" * 43)
        self.assertTrue(code.startswith("vnlinbox1:"))
        raw = code[len("vnlinbox1:"):]
        self.assertEqual(json.loads(__import__("base64").urlsafe_b64decode(raw + "=" * (-len(raw) % 4))),
                         {"url": "https://vn-inbox-example.up.railway.app", "token": "b" * 43})
        self.assertIsNotNone(v._check_service_url("http://vn-inbox.example.org"))
        self.assertIsNone(v._check_service_url("http://127.0.0.1:8787"))


class HostedProcessTests(unittest.TestCase):
    """The production start (python -I vnl_inbox.py serve) as a separate process, against the fake Telegram and VNDB."""

    def setUp(self):
        reset_fake()
        import socket
        with socket.socket() as so:
            so.bind(("127.0.0.1", 0))
            self.port = so.getsockname()[1]
        self.d = tempfile.mkdtemp()
        self.token = "s" * 43
        self.env = {**os.environ, "VNL_API_TOKEN": self.token, "TELEGRAM_BOT_TOKEN": "123:dummy", "TELEGRAM_ALLOWED_USER_ID": str(ME),
                    "PORT": str(self.port), "RAILWAY_ENVIRONMENT": "production", "RAILWAY_VOLUME_MOUNT_PATH": self.d,
                    "TELEGRAM_API_BASE": BASE, "VNDB_API_BASE": BASE + "/vndb/kana", "PYTHONUNBUFFERED": "1",
                    # the real service binds 0.0.0.0 (checked above); here loopback, so no firewall prompt on a dev PC
                    "VNL_LISTEN_HOST": "127.0.0.1"}
        self.procs = []

    def tearDown(self):
        for p in self.procs:
            if p.poll() is None:
                p.kill()
            p.wait(10)
            p.stdout.close()

    def start(self):
        import subprocess
        p = subprocess.Popen([sys.executable, "-I", os.path.join(os.path.dirname(os.path.abspath(__file__)), "vnl_inbox.py"), "serve"],
                             env=self.env, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True)
        self.procs.append(p)
        self.wait(lambda: self.call("GET", "/healthz", token="")[0] == 200, "service up")
        return p

    def call(self, method, path, body=None, token=None):
        req = urllib.request.Request(f"http://127.0.0.1:{self.port}{path}", method=method, data=None if body is None else json.dumps(body).encode(),
                                     headers={"Authorization": f"Bearer {self.token if token is None else token}", "Content-Type": "application/json"})
        try:
            with urllib.request.urlopen(req, timeout=5) as r:
                return r.status, json.loads(r.read())
        except urllib.error.HTTPError as e:
            return e.code, json.loads(e.read())
        except (urllib.error.URLError, ConnectionError, TimeoutError):
            return 0, None

    def control(self, path, body):
        req = urllib.request.Request(BASE + path, data=json.dumps(body).encode(), headers={"Content-Type": "application/json"})
        with urllib.request.urlopen(req, timeout=5) as r:
            return json.loads(r.read())

    @staticmethod
    def wait(cond, what, timeout=15):
        import time
        end = time.time() + timeout
        while time.time() < end:
            if cond():
                return
            time.sleep(0.1)
        raise AssertionError(f"timed out waiting for: {what}")

    def test_production_start_end_to_end(self):
        p = self.start()
        self.assertEqual(self.call("GET", "/v1/items", token="wrong")[0], 401)
        self.assertEqual(self.call("GET", "/healthz", token=""), (200, {"ok": True}))
        # the menu, a search, a card and Add, through real HTTP polling
        self.control("/control/send", {"text": "/start", "from_id": ME})
        self.wait(lambda: any("Search VNDB" in json.dumps(m.get("reply_markup")) for m in ft.sent), "menu")
        self.control("/control/send", {"text": "Fata Morgana", "from_id": ME})
        self.wait(lambda: any("VNDB results" in (m.get("text") or "") for m in ft.messages.values()), "results")
        self.control("/control/tap", {"label": "The House in Fata Morgana (2012)", "from_id": ME})
        self.wait(lambda: any("Add to Want to read" in json.dumps(m.get("reply_markup")) for m in ft.messages.values() if not m.get("deleted")), "card")
        self.control("/control/tap", {"label": "Add to Want to read", "from_id": ME})
        self.wait(lambda: any(a["text"] == "Queued #1001" for a in ft.answers), "Queued #1001")
        self.control("/control/send", {"text": "https://store.steampowered.com/app/658620/", "from_id": ME})
        self.control("/control/send", {"text": "https://vndb.org/v4", "from_id": 999})  # a stranger: ignored
        self.wait(lambda: len(self.call("GET", "/v1/items")[1]["items"]) == 2, "two items")
        items = self.call("GET", "/v1/items")[1]["items"]
        self.assertEqual([(i["id"], i["key"]) for i in items], [(1001, "vndb:v12402"), (1002, "steam:658620")])
        self.assertEqual(set(items[0]), {"id", "kind", "key", "url", "receivedUtc", "note", "attempts"})  # the v1.40 contract
        self.assertEqual(self.call("GET", "/v1/health")[1], {"ok": True, "version": 1, "open": 2, "changes": 0, "gameOps": 0,
                                                        "catalog": {"igdb": "not_configured", "igdbRequests": 0},
                                                        "account": {"role": "owner", "name": "Owner"}, "library": True})  # v1.45 gameOps, v1.47 catalog, v1.57 account (older launchers ignore them)
        self.assertEqual(self.call("POST", "/v1/items/1001/ack", {"result": "imported", "vnId": "v12402", "title": "x"})[0], 200)
        self.wait(lambda: any("Imported to Want to read: The House in Fata Morgana (#1001)" == m.get("text") for m in ft.sent), "import notice")
        self.assertEqual(self.call("POST", "/v1/items/1002/note", {"note": "Choose one"})[0], 200)
        # a restart (redeploy) keeps the queue in the volume and never replays an update
        p.kill(); p.wait(10)
        n = len(ft.sent)
        self.start()
        self.assertEqual([i["id"] for i in self.call("GET", "/v1/items")[1]["items"]], [1002])
        import time
        time.sleep(1.5)
        self.assertEqual(len(ft.sent), n)
        self.assertTrue(os.path.exists(os.path.join(self.d, "vnl-inbox.sqlite3")))

    @unittest.skipUnless(hasattr(__import__("signal"), "SIGTERM") and os.name == "posix", "SIGTERM delivery is POSIX-only")
    def test_sigterm_stops_cleanly(self):
        import signal
        p = self.start()
        p.send_signal(signal.SIGTERM)
        self.assertEqual(p.wait(10), 0)
        self.assertIn("Stopped", p.stdout.read())

    def test_refuses_to_start_without_a_volume(self):
        import subprocess
        env = {**self.env, "RAILWAY_VOLUME_MOUNT_PATH": ""}
        r = subprocess.run([sys.executable, "-I", os.path.join(os.path.dirname(os.path.abspath(__file__)), "vnl_inbox.py"), "serve"],
                           env=env, capture_output=True, text=True, timeout=30)
        self.assertEqual(r.returncode, 2)
        self.assertIn("no Railway volume", r.stdout)
        self.assertNotIn(self.token, r.stdout + r.stderr)


# ---------------------------------------------------------------- v1.41 Mini App

import hashlib, hmac, time, urllib.parse  # noqa: E402

BOT = "123456:TEST-miniapp-token"


def signed(user=ME, token=BOT, auth=None, extra=None, tamper=False):
    f = {"auth_date": str(int(time.time()) if auth is None else auth), "query_id": "AAEq", "user": json.dumps({"id": user, "first_name": "T"}, separators=(",", ":"))}
    f.update(extra or {})
    dcs = "\n".join(f"{k}={f[k]}" for k in sorted(f))
    secret = hmac.new(b"WebAppData", token.encode(), hashlib.sha256).digest()
    f["hash"] = hmac.new(secret, dcs.encode(), hashlib.sha256).hexdigest()
    if tamper:
        f["user"] = f["user"].replace(str(user), str(user + 1))
    return urllib.parse.urlencode(f)


class InitDataTests(unittest.TestCase):
    def test_valid_and_invalid(self):
        self.assertEqual(v.check_init_data(signed(), BOT)["id"], ME)
        self.assertEqual(v.check_init_data(signed(extra={"signature": "abc", "chat_type": "sender"}), BOT)["id"], ME)
        self.assertIsNone(v.check_init_data(signed(tamper=True), BOT))                  # changed after signing
        self.assertIsNone(v.check_init_data(signed(token="999:other"), BOT))           # another bot's data
        self.assertIsNone(v.check_init_data(signed(auth=int(time.time()) - 2 * 86400), BOT))  # stale
        self.assertIsNone(v.check_init_data(signed(auth=int(time.time()) + 3600), BOT))       # from the future
        self.assertIsNone(v.check_init_data("", BOT))
        self.assertIsNone(v.check_init_data("user=%7B%22id%22%3A42%7D&auth_date=1", BOT))  # no hash
        self.assertIsNone(v.check_init_data(signed() + "&auth_date=1", BOT))           # a repeated field
        self.assertIsNone(v.check_init_data(signed(), ""))


class MiniAppHttpTests(unittest.TestCase):
    """The Mini App API and the launcher's Want to read snapshot over real HTTP (in-process server, fake Telegram + VNDB)."""

    API = "launcher-api-token-0123456789abcdef"

    def setUp(self):
        reset_fake()
        self.dir = tempfile.mkdtemp()
        self.start()

    def start(self):
        self.store = v.Store(os.path.join(self.dir, "q.sqlite3"), 1001)
        self.tg = v.Telegram(BOT, BASE)
        cfg = {"api_token": self.API, "telegram_token": BOT, "allowed_user_id": ME, "notify_on_import": True}
        self.app = v.MiniApp(self.store, v.Vndb(BASE + "/vndb/kana"), ME)
        self.httpd = ThreadingHTTPServer(("127.0.0.1", 0), v.make_handler(self.store, self.tg, cfg, self.app))
        threading.Thread(target=self.httpd.serve_forever, daemon=True).start()
        self.base = f"http://127.0.0.1:{self.httpd.server_address[1]}"

    def stop(self):
        self.httpd.shutdown(); self.httpd.server_close(); self.store.db.close()

    def tearDown(self):
        self.stop()

    def call(self, method, path, body=None, init=None, token=None, raw=False):
        h = {}
        if init is not None:
            h["X-Telegram-Init-Data"] = init
        if token:
            h["Authorization"] = f"Bearer {token}"
        data = None if body is None else json.dumps(body).encode()
        if data is not None:
            h["Content-Type"] = "application/json"
        req = urllib.request.Request(self.base + path, data=data, method=method, headers=h)
        try:
            with urllib.request.urlopen(req, timeout=10) as r:
                b = r.read()
                return r.status, (b if raw else json.loads(b or b"{}")), dict(r.headers)
        except urllib.error.HTTPError as e:
            b = e.read()
            return e.code, (b if raw else json.loads(b or b"{}")), dict(e.headers)

    def app_get(self, path, user=ME):
        return self.call("GET", path, init=signed(user))[:2]

    def test_needs_telegram_init_data_of_the_allowed_account(self):
        self.assertEqual(self.call("GET", "/app/api/queue")[0], 401)
        self.assertEqual(self.call("GET", "/app/api/queue", init=signed(tamper=True))[0], 401)
        self.assertEqual(self.app_get("/app/api/queue", user=777)[0], 403)
        self.assertEqual(self.call("POST", "/app/api/add", {"vnId": "v12402"}, init=signed(777))[0], 403)
        self.assertEqual(self.call("GET", "/app/api/queue", token=self.API)[0], 401)  # the launcher token is not a Telegram session
        self.assertEqual(self.app_get("/app/api/queue")[0], 200)
        self.assertEqual(self.store.counts(), {})

    def test_static_page(self):
        code, body, h = self.call("GET", "/app/", raw=True)
        self.assertEqual(code, 200)
        self.assertIn(b"telegram-web-app.js", body)
        self.assertIn("frame-ancestors", h["Content-Security-Policy"])
        self.assertEqual(self.call("GET", "/app/app.js", raw=True)[0], 200)
        for bad in ("/app/../vnl_inbox.py", "/app/..%2Fvnl_inbox.py", "/app/vnl_inbox.py", "/app/q.sqlite3"):
            self.assertEqual(self.call("GET", bad, raw=True)[0], 404, bad)
        self.assertEqual(self.call("GET", "/app", raw=True)[0], 200)  # redirected to /app/
        self.assertEqual(self.call("GET", "/healthz")[1], {"ok": True})

    def test_search_details_and_screenshots(self):
        code, r = self.app_get("/app/api/search?q=fata%20morgana")
        self.assertEqual(code, 200)
        ids = [x["id"] for x in r["results"]]
        self.assertEqual(ids[:3], ["v12402", "v28264", "v18397"])
        first = r["results"][0]
        self.assertEqual((first["title"], first["year"], first["saved"], first["status"], first["item"]), ("The House in Fata Morgana", "2012", False, "none", None))
        self.assertTrue(first["cover"].startswith("https://t.vndb.org/"))
        code, d = self.app_get("/app/api/vn/v12402")
        self.assertEqual(code, 200)
        self.assertEqual(d["length"], "~35 h")
        self.assertEqual(d["languages"][:2], ["English", "Japanese"])
        self.assertNotIn("spoiler", d["description"].lower())
        self.assertEqual(len(d["screenshots"]), 3)  # the explicit one is left out
        self.assertEqual(d["hiddenScreenshots"], 1)
        self.assertTrue(all("/st/" in s["thumb"] and "/sf/" in s["url"] for s in d["screenshots"]))
        code, d = self.app_get("/app/api/vn/v28264")
        self.assertEqual((code, d["screenshots"], d["hiddenScreenshots"]), (200, [], 0))  # a title without screenshots
        self.assertEqual(self.app_get("/app/api/vn/v424242")[0], 404)
        self.assertEqual(self.app_get("/app/api/vn/x1")[0], 404)
        self.assertEqual(self.app_get("/app/api/search?q=a")[0], 400)

    def test_explicit_cover_policy(self):
        r = self.app_get("/app/api/search?q=explicit")[1]["results"][0]
        self.assertEqual((r["cover"], r["coverHidden"]), (None, True))
        self.app.show_explicit = True
        self.app._cache.clear()
        r = self.app_get("/app/api/search?q=explicit")[1]["results"][0]
        self.assertTrue(r["cover"])
        self.assertEqual(len(self.app_get("/app/api/vn/v12402")[1]["screenshots"]), 4)

    def test_vndb_down(self):
        ft.config["vndb"] = "error"
        code, r = self.app_get("/app/api/search?q=fata")
        self.assertEqual(code, 502)
        self.assertIn("Try again", r["error"])
        self.assertEqual(self.app_get("/app/api/vn/v12402")[0], 502)

    def test_add_twice_is_one_item_and_survives_a_restart(self):
        self.app_get("/app/api/vn/v12402")
        last = self.store.meta("last_update_id")
        c1, a = self.call("POST", "/app/api/add", {"vnId": "v12402"}, init=signed())[:2]
        c2, b = self.call("POST", "/app/api/add", {"vnId": "V12402"}, init=signed())[:2]
        self.assertEqual((c1, a["id"], a["dup"], a["item"]["state"], a["status"]), (200, 1001, False, "open", "adding"))
        self.assertEqual((c2, b["id"], b["dup"]), (200, 1001, True))
        self.assertEqual(self.store.meta("last_update_id"), last)  # the Telegram offset is untouched
        self.assertEqual(self.store.open_items()[0]["url"], "https://vndb.org/v12402")
        self.assertEqual(self.store.get(1001)["label"], "The House in Fata Morgana")
        self.assertEqual(self.store.get(1001)["chatId"], ME)  # import notifications go to the owner's chat
        # the chat's card sees the same item (one queue for both)
        Chat(self.store).send("https://vndb.org/v12402")
        self.assertIn("Already waiting as #1001", ft.sent[-1]["text"])
        self.stop()
        self.start()  # a restart: same file
        self.assertEqual([i["id"] for i in self.store.open_items()], [1001])
        self.assertEqual(self.call("POST", "/app/api/add", {"vnId": "v12402"}, init=signed())[1]["dup"], True)
        q = self.app_get("/app/api/queue")[1]["items"]
        self.assertEqual([(i["id"], i["state"], i["vnId"], i["title"]) for i in q], [(1001, "open", "v12402", "The House in Fata Morgana")])
        self.assertEqual(self.call("POST", "/app/api/add", {"vnId": "x"}, init=signed())[0], 400)

    def test_queue_states_and_the_launcher(self):
        for vid in ("v12402", "v28264", "v18397"):
            self.call("POST", "/app/api/add", {"vnId": vid, "title": vid.upper()}, init=signed())
        self.call("POST", "/app/api/add", {"vnId": "v99999"}, init=signed())
        # the v1.40 launcher API: list, ack, note
        code, items, _ = self.call("GET", "/v1/items", token=self.API)
        self.assertEqual([i["key"] for i in items["items"]], ["vndb:v12402", "vndb:v28264", "vndb:v18397", "vndb:v99999"])
        self.call("POST", "/v1/items/1001/ack", {"result": "imported", "vnId": "v12402", "title": "The House in Fata Morgana"}, token=self.API)
        self.call("POST", "/v1/items/1002/ack", {"result": "present", "vnId": "v28264"}, token=self.API)
        self.call("POST", "/v1/items/1003/note", {"note": "Steam app matches 2 works"}, token=self.API)
        self.call("POST", "/v1/items/1004/ack", {"result": "dismissed"}, token=self.API)
        q = {i["id"]: i["state"] for i in self.app_get("/app/api/queue")[1]["items"]}
        self.assertEqual(q, {1001: "imported", 1002: "present", 1003: "attention", 1004: "dismissed"})
        self.assertTrue(self.app_get("/app/api/vn/v12402")[1]["saved"])
        self.assertEqual(self.app_get("/app/api/vn/v18397")[1]["item"]["note"], "Steam app matches 2 works")
        self.assertEqual(self.app_get("/app/api/vn/v18397")[1]["status"], "attention")
        self.assertTrue(any("Imported to Want to read" in (m.get("text") or "") and m["chat_id"] == ME for m in ft.sent))
        # a dismissed work can be added again
        self.assertEqual(self.call("POST", "/app/api/add", {"vnId": "v99999"}, init=signed())[1]["dup"], False)

    def test_want_snapshot(self):
        self.assertEqual(self.app_get("/app/api/want")[1], {"synced": False, "items": [], "seq": 0})
        snap = {"generatedUtc": "2026-12-09T12:00:00Z", "items": [
            {"vnId": "v4", "title": "CLANNAD", "released": "2004-04-28", "imageUrl": "https://t.vndb.org/cv/1/1.jpg", "imageSexual": 0, "imageViolence": 0,
             "addedUtc": "2026-12-01T10:00:00Z", "coverFile": "C:\\Users\\x\\covers\\v4.jpg", "playtime": 12345},  # scan-secrets: test-fixture
            {"vnId": "v99999", "title": "Explicit Cover Test", "imageUrl": "https://t.vndb.org/cv/2/2.jpg", "imageSexual": 2},
            {"vnId": "../etc", "title": "bad"}, {"vnId": "v4", "title": "dup"},
            {"vnId": "v5", "title": "Local", "imageUrl": "file:///C:/covers/v5.jpg"}]}
        self.assertEqual(self.call("PUT", "/v1/want", snap)[0], 401)
        self.assertEqual(self.call("PUT", "/v1/want", snap, init=signed())[0], 401)  # a Telegram session can't write it
        code, r, _ = self.call("PUT", "/v1/want", snap, token=self.API)
        self.assertEqual((code, r["count"]), (200, 3))
        stored = self.store.get_want()["items"]
        self.assertEqual(set(stored[0]), set(v.WANT_FIELDS))  # extra fields dropped
        self.assertNotIn("covers", json.dumps(stored))
        self.assertIsNone(stored[2]["imageUrl"])
        w = self.app_get("/app/api/want")[1]
        self.assertTrue(w["synced"])
        self.assertEqual([(i["id"], i["year"]) for i in w["items"]], [("v4", "2004"), ("v99999", None), ("v5", None)])
        self.assertEqual((w["items"][1]["cover"], w["items"][1]["coverHidden"]), (None, True))
        # saved on the PC → Saved in search and details; details work from the snapshot when VNDB is down
        self.assertTrue(self.app_get("/app/api/vn/v99999")[1]["saved"])
        ft.config["vndb"] = "error"
        code, d = self.app_get("/app/api/vn/v4")
        self.assertEqual((code, d["title"], d["saved"], d["partial"], d["screenshots"]), (200, "CLANNAD", True, True, None))
        # the list survives a restart (browsable while the PC is off)
        self.stop(); self.start()
        self.assertEqual(len(self.app_get("/app/api/want")[1]["items"]), 3)
        self.assertEqual(self.call("PUT", "/v1/want", {"items": "nope"}, token=self.API)[0], 400)
        self.assertEqual(self.call("PUT", "/v1/other", {}, token=self.API)[0], 404)

    def test_menu_button_and_start_menu(self):
        v.set_menu_button(self.store, self.tg, ME, "https://inbox.example.org/app/")
        self.assertEqual(ft.answers[-1]["menu"]["menu_button"]["web_app"]["url"], "https://inbox.example.org/app/")
        self.assertEqual(ft.answers[-1]["menu"]["chat_id"], ME)
        v.set_menu_button(self.store, self.tg, ME, None)  # turned off: back to the command list
        self.assertEqual(ft.answers[-1]["menu"]["menu_button"], {"type": "default"})
        n = len(ft.answers)
        v.set_menu_button(self.store, self.tg, ME, None)  # never set: left alone
        self.assertEqual(len(ft.answers), n)
        bot = v.Bot(self.store, self.tg, ME, None, app_url="https://inbox.example.org/app/")
        kb = bot.menu_screen().kb
        self.assertEqual(kb, [[{"text": "Open VN Library", "web_app": {"url": "https://inbox.example.org/app/"}}]])  # v1.42: one action
        self.assertEqual(v.Bot(self.store, self.tg, ME, None).menu_screen().kb[0][0]["callback_data"], "s")

    def test_miniapp_address_from_the_environment(self):
        env = {"VNL_API_TOKEN": "x" * 30, "VNL_DATA_DIR": self.dir}
        self.assertNotIn("miniapp_url", v.env_config(env))
        self.assertEqual(v.env_config({**env, "RAILWAY_PUBLIC_DOMAIN": "vn-inbox-example.up.railway.app", "RAILWAY_VOLUME_MOUNT_PATH": self.dir})["miniapp_url"],
                         "https://vn-inbox-example.up.railway.app/app/")
        self.assertEqual(v.env_config({**env, "VNL_PUBLIC_URL": "https://inbox.example.org/"})["miniapp_url"], "https://inbox.example.org/app/")
        self.assertFalse(v.env_config({**env, "VNL_MINIAPP_MENU": "false"})["miniapp_menu"])
        with self.assertRaises(v.ConfigError):
            v.env_config({**env, "VNL_PUBLIC_URL": "http://inbox.example.org"})


class V142Tests(unittest.TestCase):
    """v1.42 removal and recovery from the phone, membership from the synced list, the change sequence (over real HTTP)."""

    API = MiniAppHttpTests.API
    setUp, start, stop, tearDown, call, app_get = (MiniAppHttpTests.setUp, MiniAppHttpTests.start, MiniAppHttpTests.stop,
                                                    MiniAppHttpTests.tearDown, MiniAppHttpTests.call, MiniAppHttpTests.app_get)

    # -- helpers: the phone, the launcher (v1.42 sends X-VNL-Removals: 1; v1.41 doesn't)
    def phone(self, op, vid, op_id=None):
        body = {"vnId": vid, **({"opId": op_id} if op_id else {})}
        code, r = self.call("POST", f"/app/api/{op}", body, init=signed())[:2]
        self.assertEqual(code, 200, r)
        return r

    def launcher(self, method, path, body=None, new=True):
        h = {"Authorization": f"Bearer {self.API}", **({"X-VNL-Removals": "1"} if new else {})}
        data = None if body is None else json.dumps(body).encode()
        if data is not None:
            h["Content-Type"] = "application/json"
        try:
            with urllib.request.urlopen(urllib.request.Request(self.base + path, data=data, method=method, headers=h), timeout=10) as r:
                return r.status, json.loads(r.read() or b"{}")
        except urllib.error.HTTPError as e:
            return e.code, json.loads(e.read() or b"{}")

    def snapshot(self, vids, gen):
        code, r = self.launcher("PUT", "/v1/want", {"generatedUtc": gen, "items": [{"vnId": x, "title": "T " + x} for x in vids]})
        self.assertEqual(code, 200)
        return r

    def status(self, vid):
        return self.app_get(f"/app/api/pulse?ids={vid}")[1]["states"][vid]["status"]

    def shelf(self):
        return [i["id"] for i in self.app_get("/app/api/want")[1]["items"]]

    def import_open(self, new=True):
        """What a launcher sync does with the adds: import every open item."""
        for i in self.launcher("GET", "/v1/items", new=new)[1]["items"]:
            self.launcher("POST", f"/v1/items/{i['id']}/ack", {"result": "imported", "vnId": i["key"][5:], "title": "T"}, new=new)

    def apply_changes(self, on_pc):
        """What a v1.42 launcher sync does with the removals: apply each, then acknowledge (restores come back as adds)."""
        out = []
        for c in self.launcher("GET", "/v1/changes")[1]["changes"]:
            res = "applied" if c["vnId"] in on_pc else "absent"
            on_pc.discard(c["vnId"])
            out.append(self.launcher("POST", f"/v1/changes/{c['id']}/ack", {"result": res})[1])
        return out

    # -- the round trip the user asked for: add → remove → restore for the same VNDB id
    def test_add_remove_restore_round_trip(self):
        pc = set()
        a = self.phone("add", "v12402")
        self.assertEqual((a["result"], a["status"], a["id"]), ("queued", "adding", 1001))
        self.assertEqual(self.shelf(), ["v12402"])  # waiting for the PC, on the shelf as such
        self.import_open(); pc.add("v12402"); self.snapshot(sorted(pc), "2026-12-10T10:00:00Z")
        self.assertEqual(self.status("v12402"), "saved")
        r = self.phone("remove", "v12402")
        self.assertEqual((r["result"], r["status"]), ("removing", "removing"))
        self.assertEqual(self.shelf(), [])  # gone from the shelf at once (the snapshot still lists it)
        self.assertEqual(self.launcher("GET", "/v1/items")[1]["items"], [])  # never offered as an add
        self.assertEqual(self.launcher("GET", "/v1/health")[1]["changes"], 1)
        q = self.app_get("/app/api/queue")[1]
        self.assertEqual([(c["kind"], c["state"], c["vnId"]) for c in q["removals"]], [("remove", "pending", "v12402")])
        self.assertEqual(self.apply_changes(pc), [{"ok": True, "changed": True, "restoreQueued": False}])
        self.assertEqual(self.status("v12402"), "none")  # confirmed before the next snapshot arrives
        self.assertEqual([x["vnId"] for x in self.app_get("/app/api/queue")[1]["recentlyRemoved"]], ["v12402"])
        self.snapshot(sorted(pc), "2026-12-10T10:05:00Z")
        # Restore (after the Undo prompt is gone): a normal add, marked as a restore
        r = self.phone("add", "v12402")
        self.assertEqual((r["result"], r["status"], r["id"]), ("queued", "adding", 1002))
        self.assertTrue(self.store.get(1002)["origin"] == "restore")
        self.assertEqual(self.app_get("/app/api/queue")[1]["recentlyRemoved"], [])
        self.import_open(); pc.add("v12402")
        self.assertEqual(self.status("v12402"), "saved")
        self.assertTrue(any(m.get("text", "").startswith("Restored to Want to read") for m in ft.sent))
        self.snapshot(sorted(pc), "2026-12-10T10:10:00Z")
        self.assertEqual(self.shelf(), ["v12402"])

    def test_undo_before_the_pc_takes_it_cancels_safely(self):
        self.snapshot(["v4"], "2026-12-10T10:00:00Z")
        self.phone("remove", "v4")
        u = self.phone("add", "v4")  # Undo
        self.assertEqual((u["result"], u["status"]), ("undone", "saved"))
        self.assertEqual(self.launcher("GET", "/v1/changes")[1]["changes"], [])
        self.assertEqual(self.launcher("GET", "/v1/items")[1]["items"], [])  # nothing to restore: it never left the PC
        self.assertEqual(self.shelf(), ["v4"])
        self.assertEqual([c["state"] for c in self.app_get("/app/api/queue")[1]["removals"]], ["cancelled"])

    def test_undo_during_sync_loses_the_race_and_is_restored(self):
        pc = {"v4"}
        self.snapshot(["v4"], "2026-12-10T10:00:00Z")
        self.phone("remove", "v4")
        changes = self.launcher("GET", "/v1/changes")[1]["changes"]  # the PC has it ...
        self.phone("add", "v4")  # ... Undo reaches the service first
        pc.discard("v4")  # ... the PC removes it and acknowledges
        r = self.launcher("POST", f"/v1/changes/{changes[0]['id']}/ack", {"result": "applied"})[1]
        self.assertEqual(r, {"ok": True, "changed": True, "restoreQueued": True})
        self.assertEqual(self.status("v4"), "adding")
        items = self.launcher("GET", "/v1/items")[1]["items"]
        self.assertEqual([i["key"] for i in items], ["vndb:v4"])  # the normal sync flow puts it back
        self.import_open()
        self.assertEqual(self.status("v4"), "saved")
        # acknowledging again is harmless
        self.assertEqual(self.launcher("POST", f"/v1/changes/{changes[0]['id']}/ack", {"result": "applied"})[1]["changed"], False)

    def test_retries_and_double_taps(self):
        self.snapshot(["v4"], "2026-12-10T10:00:00Z")
        a = self.phone("remove", "v4", "op-remove-0001")
        b = self.phone("remove", "v4", "op-remove-0001")  # the same request again (a retry)
        self.assertEqual((a["changeId"], b["changeId"], b.get("repeat")), (a["changeId"], a["changeId"], True))
        self.phone("remove", "v4")  # a second tap
        self.assertEqual(len(self.launcher("GET", "/v1/changes")[1]["changes"]), 1)
        self.phone("add", "v4", "op-undo-00001")
        # a late retry of the first remove must not remove it again
        self.assertTrue(self.phone("remove", "v4", "op-remove-0001")["repeat"])
        self.assertEqual(self.launcher("GET", "/v1/changes")[1]["changes"], [])
        self.assertEqual(self.status("v4"), "saved")
        self.assertEqual(self.call("POST", "/app/api/remove", {"vnId": "v4", "opId": "x y"}, init=signed())[0], 400)

    def test_old_imports_never_block_or_fake_membership(self):
        self.phone("add", "v4"); self.import_open()
        self.snapshot(["v4"], "2026-12-10T10:00:00Z")
        self.snapshot([], "2026-12-10T11:00:00Z")  # removed on the PC itself
        self.assertEqual(self.status("v4"), "none")  # the old Imported item doesn't count any more
        self.assertEqual(self.shelf(), [])
        self.assertEqual(self.phone("add", "v4")["result"], "queued")  # and doesn't block adding it again
        Chat(self.store).send("https://vndb.org/v4")
        self.assertIn("Already waiting", ft.sent[-1]["text"])

    def test_stale_snapshots_are_ignored(self):
        self.snapshot(["v4"], "2026-12-10T11:00:00Z")
        self.assertTrue(self.snapshot([], "2026-12-10T10:00:00Z")["stale"])
        self.assertEqual(self.shelf(), ["v4"])

    def test_removing_a_title_still_waiting_cancels_the_add(self):
        self.phone("add", "v12402")
        r = self.phone("remove", "v12402")
        self.assertEqual((r["result"], r["status"]), ("cancelled", "none"))
        self.assertEqual(self.launcher("GET", "/v1/items")[1]["items"], [])
        self.assertEqual(self.launcher("GET", "/v1/changes")[1]["changes"], [])
        self.assertEqual(self.app_get("/app/api/queue")[1]["items"][0]["state"], "cancelled")
        self.assertEqual(self.phone("add", "v12402")["result"], "queued")  # Undo: queued again

    def test_cancel_racing_an_import(self):
        # a v1.41 launcher took the add, the phone cancelled it, then the launcher acknowledges: the PC is the truth
        self.phone("add", "v12402")
        items = self.launcher("GET", "/v1/items", new=False)[1]["items"]
        self.phone("remove", "v12402")
        self.assertEqual(self.launcher("POST", f"/v1/items/{items[0]['id']}/ack", {"result": "imported", "vnId": "v12402"}, new=False)[0], 200)
        self.assertEqual(self.status("v12402"), "saved")
        self.assertEqual(self.launcher("GET", "/v1/changes", new=False)[1]["changes"], [])
        # a v1.42 launcher in the same race: the phone's later intent wins (a removal is queued)
        self.phone("add", "v18397")
        items = self.launcher("GET", "/v1/items")[1]["items"]
        self.phone("remove", "v18397")
        self.launcher("POST", f"/v1/items/{items[0]['id']}/ack", {"result": "imported", "vnId": "v18397"})
        self.assertEqual(self.status("v18397"), "removing")
        self.assertEqual([c["vnId"] for c in self.launcher("GET", "/v1/changes")[1]["changes"]], ["v18397"])

    def test_simultaneous_removal_on_the_pc(self):
        self.snapshot(["v4"], "2026-12-10T10:00:00Z")
        self.phone("remove", "v4")
        self.assertEqual(self.apply_changes(set()), [{"ok": True, "changed": True, "restoreQueued": False}])  # absent on the PC
        self.assertEqual(self.status("v4"), "none")
        self.assertEqual([x["state"] for x in self.app_get("/app/api/queue")[1]["recentlyRemoved"]], ["absent"])

    def test_pending_work_survives_a_restart(self):
        self.snapshot(["v4"], "2026-12-10T10:00:00Z")
        self.phone("remove", "v4"); self.phone("add", "v12402")
        seq = self.store.seq()
        self.stop(); self.start()
        self.assertEqual((self.status("v4"), self.status("v12402")), ("removing", "adding"))
        self.assertEqual(self.store.seq(), seq)
        self.assertEqual(len(self.launcher("GET", "/v1/changes")[1]["changes"]), 1)

    def test_old_launcher_contract(self):
        self.snapshot(["v4"], "2026-12-10T10:00:00Z")
        self.phone("remove", "v4"); self.phone("add", "v12402")
        items = self.launcher("GET", "/v1/items", new=False)[1]["items"]
        self.assertEqual([i["key"] for i in items], ["vndb:v12402"])  # adds only
        self.assertEqual(set(items[0]), {"id", "kind", "key", "url", "receivedUtc", "note", "attempts"})
        self.assertFalse(self.app_get("/app/api/queue")[1]["removalsSupported"])  # no v1.42 launcher seen yet
        self.launcher("GET", "/v1/changes")
        self.assertTrue(self.app_get("/app/api/queue")[1]["removalsSupported"])

    def test_pulse(self):
        p0 = self.app_get("/app/api/pulse?ids=v4,v12402,bad")[1]
        self.assertEqual((p0["waiting"], p0["attention"], set(p0["states"])), (0, 0, {"v4", "v12402"}))
        self.phone("add", "v12402")
        p1 = self.app_get("/app/api/pulse?ids=v12402")[1]
        self.assertGreater(p1["seq"], p0["seq"])
        self.assertEqual((p1["waiting"], p1["states"]["v12402"]["status"]), (1, "adding"))
        self.import_open()
        p2 = self.app_get("/app/api/pulse?ids=v12402")[1]
        self.assertEqual((p2["waiting"], p2["states"]["v12402"]["status"]), (0, "saved"))
        self.assertGreater(p2["seq"], p1["seq"])
        self.assertEqual(self.call("GET", "/app/api/pulse")[0], 401)

    def test_bot_start_and_typed_titles_open_the_app(self):
        url = "https://inbox.example.org/app/"
        chat = Chat(self.store); chat.bot.app_url = url
        chat.send("/start")
        self.assertEqual(ft.sent[-1]["reply_markup"], {"inline_keyboard": [[{"text": "Open VN Library", "web_app": {"url": url}}]]})
        chat.send("tsui no sora")
        kb = ft.sent[-1]["reply_markup"]["inline_keyboard"]
        self.assertEqual(kb, [[{"text": "Search in VN Library", "web_app": {"url": url + "?q=tsui+no+sora"}}]])
        chat.send("https://vndb.org/v4")
        self.assertIn("Queued #1001", ft.sent[-1]["text"])
        self.assertEqual(ft.sent[-1]["reply_markup"]["inline_keyboard"], [[{"text": "Open VN Library", "web_app": {"url": url}}]])


class UpgradeTests(unittest.TestCase):
    def test_a_v140_production_database_upgrades_in_place(self):
        d = tempfile.mkdtemp()
        p = os.path.join(d, "q.sqlite3")
        old = sqlite3.connect(p)  # the shape of the database the v1.41 bot menu left behind
        old.executescript("""
            CREATE TABLE meta (k TEXT PRIMARY KEY, v TEXT NOT NULL);
            CREATE TABLE items (id INTEGER PRIMARY KEY AUTOINCREMENT, kind TEXT NOT NULL, key TEXT NOT NULL, url TEXT NOT NULL,
                received_utc TEXT NOT NULL, update_id INTEGER, chat_id INTEGER, state TEXT NOT NULL DEFAULT 'open', note TEXT, vn_id TEXT,
                title TEXT, done_utc TEXT, attempts INTEGER NOT NULL DEFAULT 0, label TEXT);
            CREATE TABLE searches (id INTEGER PRIMARY KEY AUTOINCREMENT, chat_id INTEGER, query TEXT NOT NULL, results TEXT,
                more INTEGER NOT NULL DEFAULT 0, error TEXT, created_utc TEXT NOT NULL);
            INSERT INTO sqlite_sequence(name, seq) VALUES('items', 1000);
            INSERT INTO items(kind,key,url,received_utc,update_id,chat_id,state,label) VALUES('vndb','vndb:v4','https://vndb.org/v4','2026-12-09T10:00:00Z',77,42,'imported','CLANNAD');
            INSERT INTO meta VALUES('last_update_id','77');
        """)
        old.commit(); old.close()
        s = v.Store(p, 1001)
        self.assertEqual(s.meta("last_update_id"), "77")
        self.assertEqual(s.get(1001)["state"], "imported")
        self.assertEqual(s.want_op("add", "v4", None, None, ME, None)["result"], "saved")  # imported before any snapshot: saved
        self.assertEqual(s.want_op("add", "v12402", "Fata", None, ME, None)["id"], 1002)
        self.assertIsNone(s.get_want())
        self.assertEqual(s.pending_changes(), [])


class ImageRecipeTests(unittest.TestCase):
    def test_the_container_gets_the_mini_app(self):
        here = os.path.dirname(os.path.abspath(__file__))
        docker = open(os.path.join(here, "Dockerfile"), encoding="utf-8").read()
        ignore = open(os.path.join(here, ".dockerignore"), encoding="utf-8").read().split()
        self.assertIn("COPY webapp/ /app/webapp/", docker)
        for f in v.WEBAPP_FILES:
            self.assertIn(f"!webapp/{f}", ignore)
            self.assertTrue(os.path.isfile(os.path.join(v.WEBAPP_DIR, f)), f)


class StubGames:
    """The game catalog without the network (v1.45 tests)."""
    def __init__(self, *a, **k):
        pass

    def search(self, q):
        hits = [{"id": "wd:Q752835", "title": "Silent Hill 2", "year": 2001, "note": "2001 survival horror video game", "cover": None, "pc": True, "also": []},
                {"id": "wd:Q114770599", "title": "Silent Hill 2", "year": 2024, "note": "2024 video game remake", "cover": "https://shared.akamai.steamstatic.com/x.jpg",
                 "pc": True, "also": ["steam:2124490"]}]
        return [h for h in hits if "silent" in q.lower()], q == "offline"

    def details(self, gid):
        return {"id": gid, "title": "Silent Hill 3", "year": 2003, "kind": "2003 horror video game", "description": "Heather.",
                "cover": "https://upload.wikimedia.org/wikipedia/en/c/ca/Sh3_boxart.jpg", "shots": ["https://evil.example/x.jpg", "https://upload.wikimedia.org/a.jpg"]}


class V145GameShelfTests(MiniAppHttpTests):
    """v1.45 Game Shelf on the phone: kept apart from the VN queue, confirmed by the launcher, surviving restarts."""

    def start(self):
        self._orig = v.GameCatalog
        v.GameCatalog = StubGames
        try:
            super().start()
        finally:
            v.GameCatalog = self._orig

    def post(self, path, body):
        return self.call("POST", path, body, init=signed())[:2]

    def launcher(self, method, path, body=None):
        return self.call(method, path, body, token=self.API)[:2]

    def test_search_and_details_with_states(self):
        c, r = self.app_get("/app/api/games/search?q=silent%20hill%202")
        self.assertEqual(200, c)
        self.assertEqual(["wd:Q752835", "wd:Q114770599"], [x["id"] for x in r["results"]])
        self.assertEqual("none", r["results"][0]["status"])
        c, r = self.app_get("/app/api/games/game?id=wd:Q837338")
        self.assertEqual(200, c)
        self.assertEqual(2003, r["game"]["year"])
        self.assertEqual(["https://upload.wikimedia.org/a.jpg"], r["game"]["shots"])  # only known image hosts
        self.assertEqual(400, self.app_get("/app/api/games/game?id=C:%5CGames%5Csh3.exe")[0])
        self.assertEqual(502, self.app_get("/app/api/games/search?q=offline")[0])

    def test_a_game_never_reaches_an_older_launcher(self):
        c, r = self.post("/app/api/games/add", {"gameId": "steam:2124490", "title": "SILENT HILL 2", "opId": "op-add-00001"})
        self.assertEqual((200, "queued", "adding"), (c, r["result"], r["status"]))
        self.assertEqual([], self.launcher("GET", "/v1/items")[1]["items"])        # what launchers before 1.45 read
        self.assertEqual([], self.launcher("GET", "/v1/changes")[1]["changes"])
        h = self.launcher("GET", "/v1/health")[1]
        self.assertEqual((0, 0, 1), (h["open"], h["changes"], h["gameOps"]))
        ops = self.launcher("GET", "/v1/games/ops")[1]["ops"]
        self.assertEqual([("add", "steam:2124490")], [(o["action"], o["gameId"]) for o in ops])

    def test_waits_until_the_launcher_confirms(self):
        self.post("/app/api/games/add", {"gameId": "wd:Q837338", "title": "Silent Hill 3", "opId": "op-add-00002"})
        w = self.app_get("/app/api/games/want")[1]
        self.assertEqual([("wd:Q837338", "adding")], [(i["id"], i["status"]) for i in w["items"]])
        self.assertFalse(w["synced"])
        op = self.launcher("GET", "/v1/games/ops")[1]["ops"][0]
        c, r = self.launcher("POST", f"/v1/games/ops/{op['id']}/ack", {"result": "applied"})
        self.assertEqual((200, True), (c, r["changed"]))
        self.assertFalse(self.launcher("POST", f"/v1/games/ops/{op['id']}/ack", {"result": "applied"})[1]["changed"])  # idempotent
        self.assertEqual("saved", self.app_get("/app/api/games/want")[1]["items"][0]["status"])
        q = self.app_get("/app/api/games/queue")[1]
        self.assertEqual(("applied", 0), (q["items"][0]["state"], q["waiting"]))
        self.assertEqual(400, self.launcher("POST", f"/v1/games/ops/{op['id']}/ack", {"result": "imported"})[0])

    def test_snapshot_keeps_no_paths_and_undo_of_a_removal(self):
        body = {"generatedUtc": "2026-12-10T10:00:00Z", "items": [
            {"gameId": "wd:Q752835", "title": "Silent Hill 2", "year": 2001, "installed": True, "exePath": r"C:\Games\SH_2_DC\sh2pc.exe", "arguments": "-w"},
            {"gameId": "not-a-game", "title": "x"}, {"gameId": "wd:Q752835", "title": "dup"}]}
        c, r = self.launcher("PUT", "/v1/games/want", body)
        self.assertEqual((200, 1), (c, r["count"]))
        row = self.store.db.execute("SELECT items FROM game_want").fetchone()[0]
        self.assertNotIn("sh2pc", row); self.assertNotIn("arguments", row)
        self.assertTrue(self.launcher("PUT", "/v1/games/want", {"generatedUtc": "2026-12-09T00:00:00Z", "items": []})[1]["stale"])
        w = self.app_get("/app/api/games/want")[1]
        self.assertEqual((True, "saved", True), (w["synced"], w["items"][0]["status"], w["items"][0]["installed"]))
        self.assertEqual("queued", self.post("/app/api/games/remove", {"gameId": "wd:Q752835", "opId": "op-rem-00001"})[1]["result"])
        self.assertEqual("removing", self.app_get("/app/api/games/want")[1]["items"][0]["status"])
        r = self.post("/app/api/games/add", {"gameId": "wd:Q752835", "opId": "op-undo-0001"})[1]  # Undo before the PC took it
        self.assertEqual(("undone", "saved"), (r["result"], r["status"]))
        self.assertEqual([], self.launcher("GET", "/v1/games/ops")[1]["ops"])
        again = self.post("/app/api/games/add", {"gameId": "wd:Q752835", "opId": "op-undo-0001"})[1]
        self.assertTrue(again["repeat"])

    def test_pending_changes_survive_a_restart(self):
        self.post("/app/api/games/add", {"gameId": "gog:1141086411", "title": "Silent Hill 4: The Room", "opId": "op-add-00003"})
        self.stop()
        self.start()
        ops = self.launcher("GET", "/v1/games/ops")[1]["ops"]
        self.assertEqual(["gog:1141086411"], [o["gameId"] for o in ops])
        self.assertEqual("Silent Hill 4: The Room", ops[0]["title"])

    def test_csp_allows_game_artwork_hosts(self):
        _, _, h = self.call("GET", "/app/", raw=True)
        self.assertIn("steamstatic.com", h["Content-Security-Policy"])
        self.assertIn("upload.wikimedia.org", h["Content-Security-Policy"])

    def test_game_rules(self):
        self.assertEqual("wd:Q752835", v.game_id("WD:q752835"))
        self.assertIsNone(v.game_id("vndb:v1"))
        self.assertEqual("Silent Hill 2", v.game_base_title("Silent Hill 2: Enhanced Edition"))
        self.assertEqual(100, v.game_score("silent hill II", "SILENT HILL 2"))
        self.assertIsNone(v.game_img("https://evil.example/a.jpg"))
        self.assertEqual("https://upload.wikimedia.org/wikipedia/en/e/e3/A.jpg",
                         v.wiki_original("https://thumb.wikimedia.org/wikipedia/en/thumb/e/e3/A.jpg/330px-A.jpg"))


class V147IgdbTests(V145GameShelfTests):
    """v1.47 IGDB as Game Shelf's primary catalog (fake Twitch + IGDB answering with real recorded answers), keyless fallback,
    the cache, secrets kept server-side, and no duplicate of a game the PC already has."""

    def setUp(self):
        import fake_igdb
        self.fake = fake_igdb.FakeIgdb().start()
        self._env = {k: os.environ.pop(k) for k in ("IGDB_CLIENT_ID", "IGDB_CLIENT_SECRET") if k in os.environ}
        self.igdb_cfg = {"igdb_client_id": fake_igdb.CLIENT, "igdb_client_secret": fake_igdb.SECRET, "game_bases": self.fake.bases}
        self.logs = []
        h = logging.Handler()
        h.emit = lambda r: self.logs.append(r.getMessage())
        v.log.addHandler(h)
        self._h = h
        super().setUp()

    def tearDown(self):
        super().tearDown()
        v.log.removeHandler(self._h)
        self.fake.stop()
        os.environ.update(self._env)

    def start(self):
        self._orig = v.GameCatalog
        v.GameCatalog = StubGames
        try:
            self.store = v.Store(os.path.join(self.dir, "q.sqlite3"), 1001)
            self.tg = v.Telegram(BOT, BASE)
            cfg = {"api_token": self.API, "telegram_token": BOT, "allowed_user_id": ME, "notify_on_import": True, **self.igdb_cfg}
            self.app = v.MiniApp(self.store, v.Vndb(BASE + "/vndb/kana"), ME)
            self.httpd = ThreadingHTTPServer(("127.0.0.1", 0), v.make_handler(self.store, self.tg, cfg, self.app))
            threading.Thread(target=self.httpd.serve_forever, daemon=True).start()
            self.base = f"http://127.0.0.1:{self.httpd.server_address[1]}"
        finally:
            v.GameCatalog = self._orig

    def mode(self, m):
        req = urllib.request.Request(self.fake.base + "/_mode", data=json.dumps({"mode": m}).encode(), method="POST")
        urllib.request.urlopen(req, timeout=5).read()

    # the old v1.45 expectations assumed the keyless catalog; with IGDB they are covered by the tests below
    def test_search_and_details_with_states(self):
        c, r = self.app_get("/app/api/games/search?q=" + urllib.parse.quote("Silent Hill 2: Enhanced Edition"))
        self.assertEqual((200, "IGDB", "ok"), (c, r["source"], r["igdb"]))
        ids = [(x["id"], x["year"]) for x in r["results"]]
        self.assertEqual(("igdb:481", 2001), ids[0])                  # the original first; the edition is left out of the search
        self.assertIn(("igdb:222341", 2024), ids)                      # the remake is a separate result
        remake = next(x for x in r["results"] if x["id"] == "igdb:222341")
        self.assertTrue(remake["note"].startswith("Remake"))
        self.assertIn("steam:2124490", remake["also"])
        self.assertTrue(r["results"][0]["cover"].startswith("https://images.igdb.com/igdb/image/upload/t_cover_big/"))
        self.assertEqual("https://www.igdb.com/games/silent-hill-2", r["results"][0]["url"])
        c, r = self.app_get("/app/api/games/search?q=Silent%20Hill%203")
        self.assertEqual(("igdb:482", 2003), (r["results"][0]["id"], r["results"][0]["year"]))
        c, r = self.app_get("/app/api/games/search?q=Silent%20Hill%202%20Remake")
        self.assertEqual("igdb:222341", r["results"][0]["id"])           # "remake" picks which one comes first

    def test_details_fields_and_cache(self):
        c, r = self.app_get("/app/api/games/game?id=igdb:481")
        g = r["game"]
        self.assertEqual((200, "Silent Hill 2", 2001, "Team Silent", ["PS2"]), (c, g["title"], g["year"], g["developer"], g["platforms"]))
        self.assertGreater(len(g["description"]), 300)
        self.assertEqual(6, len(g["shots"]))
        self.assertTrue(all(s.startswith("https://images.igdb.com/igdb/image/upload/t_1080p/") for s in g["shots"]))
        self.assertTrue(g["cover"].startswith("https://images.igdb.com/igdb/image/upload/t_cover_big_2x/"))
        self.assertEqual("https://www.igdb.com/games/silent-hill-3", self.app_get("/app/api/games/game?id=igdb:482")[1]["game"]["url"])
        n = self.fake.stats["games"]
        for _ in range(3):
            self.assertEqual(200, self.app_get("/app/api/games/game?id=igdb:481")[0])
        self.assertEqual(n, self.fake.stats["games"])                  # reopening Details asks IGDB nothing
        self.assertEqual(1, self.fake.stats["token"])                  # one token for every request
        self.stop(); self.start()                                       # a restart (redeploy keeps the volume)
        self.assertEqual("Silent Hill 2", self.app_get("/app/api/games/game?id=igdb:481")[1]["game"]["title"])
        self.assertEqual(n, self.fake.stats["games"])

    def test_launcher_uses_the_same_catalog(self):
        self.assertEqual(401, self.call("GET", "/v1/games/catalog/search?q=Silent%20Hill%203")[0])
        c, r = self.launcher("GET", "/v1/games/catalog/search?q=Silent%20Hill%203")
        self.assertEqual((200, "igdb:482"), (c, r["results"][0]["id"]))
        c, r = self.launcher("GET", "/v1/games/catalog/game?id=igdb:482")
        self.assertEqual((200, 2003, 6), (c, r["game"]["year"], len(r["game"]["shots"])))
        self.assertEqual("ok", self.launcher("GET", "/v1/health")[1]["catalog"]["igdb"])

    def test_fallback_when_igdb_is_down_or_unconfigured(self):
        self.mode("down")
        c, r = self.app_get("/app/api/games/search?q=silent%20hill%202")
        self.assertEqual((200, "fallback", "unavailable"), (c, r["source"], r["igdb"]))
        self.assertEqual(["wd:Q752835", "wd:Q114770599"], [x["id"] for x in r["results"]])
        self.assertEqual(200, self.app_get("/app/api/games/game?id=wd:Q837338")[0])   # saved cards keep working
        self.assertEqual(502, self.app_get("/app/api/games/game?id=igdb:482")[0])    # never cached, IGDB down
        self.launcher("PUT", "/v1/games/want", {"generatedUtc": "2026-12-10T10:00:00Z", "items": [{"gameId": "igdb:481", "title": "Silent Hill 2", "year": 2001}]})
        c, r = self.app_get("/app/api/games/game?id=igdb:481")                      # saved: what the PC said about it
        self.assertEqual((200, "Silent Hill 2", True, "saved"), (c, r["game"]["title"], r["game"]["offline"], r["status"]))
        self.assertEqual("unavailable", self.launcher("GET", "/v1/health")[1]["catalog"]["igdb"])
        self.mode("ok")
        r = self.app_get("/app/api/games/search?q=silent%20hill%203")[1]
        self.assertEqual("IGDB", r["source"])
        self.igdb_cfg = {"igdb_client_id": "", "igdb_client_secret": ""}
        self.stop(); self.start()
        before = dict(self.fake.stats)
        r = self.app_get("/app/api/games/search?q=silent%20hill%202%20x")[1]
        self.assertEqual(("fallback", "not_configured"), (r["source"], r["igdb"]))
        self.assertEqual(before, self.fake.stats)
        self.assertEqual(503, self.app_get("/app/api/games/game?id=igdb:999")[0])

    def test_bad_credentials_fall_back_and_never_leak(self):
        self.mode("badcreds")
        r = self.app_get("/app/api/games/search?q=silent%20hill%202")[1]
        self.assertEqual(("fallback", "invalid_credentials"), (r["source"], r["igdb"]))
        h = self.launcher("GET", "/v1/health")[1]
        self.assertEqual("invalid_credentials", h["catalog"]["igdb"])
        self.mode("ok")
        for p in ("/app/api/games/search?q=silent%20hill%203", "/app/api/games/game?id=igdb:482"):
            self.assertNotIn(b"fake-igdb-secret", self.call("GET", p, init=signed(), raw=True)[1])
            self.assertNotIn(b"fake-igdb-access-token", self.call("GET", p, init=signed(), raw=True)[1])
        self.assertNotIn(b"fake-igdb", self.call("GET", "/app/app.js", raw=True)[1])
        text = "\n".join(self.logs)
        self.assertNotIn("fake-igdb-secret", text)
        self.assertNotIn("fake-igdb-access-token", text)
        self.assertIn("IGDB", text)

    def test_csp_allows_game_artwork_hosts(self):
        _, _, h = self.call("GET", "/app/", raw=True)
        self.assertIn("https://images.igdb.com", h["Content-Security-Policy"])

    def test_a_matched_library_game_is_never_added_twice(self):
        body = {"generatedUtc": "2026-12-10T10:00:00Z", "items": [{"gameId": "wd:Q837338", "title": "Silent Hill 3", "year": 2003}],
                "library": [{"gameId": "igdb:481", "also": ["wd:Q752835", "C:\\x"], "title": "Silent Hill 2", "year": 2001, "exePath": "C:\\Games\\SH_2_DC\\sh2pc.exe"}]}
        self.assertEqual(200, self.launcher("PUT", "/v1/games/want", body)[0])
        row = self.store.db.execute("SELECT library FROM game_want").fetchone()[0]
        self.assertNotIn("sh2pc", row)
        r = self.app_get("/app/api/games/search?q=" + urllib.parse.quote("Silent Hill 2"))[1]
        st = {x["id"]: x["status"] for x in r["results"]}
        self.assertEqual(("library", "none"), (st["igdb:481"], st["igdb:222341"]))     # the 2024 remake is another game
        c, a = self.post("/app/api/games/add", {"gameId": "igdb:481", "opId": "op-sh2-00001"})
        self.assertEqual((200, "library"), (c, a["result"]))
        self.assertEqual([], self.launcher("GET", "/v1/games/ops")[1]["ops"])
        self.assertEqual("queued", self.post("/app/api/games/add", {"gameId": "igdb:222341", "opId": "op-sh2r-0001"})[1]["result"])
        # Silent Hill 3 is on Want to play under its older (Wikidata) id: the IGDB result is the same game
        r = self.app_get("/app/api/games/search?q=Silent%20Hill%203")[1]
        sh3 = r["results"][0]
        self.assertEqual(("igdb:482", "saved", "wd:Q837338"), (sh3["id"], sh3["status"], sh3["sameAs"]))
        self.assertEqual("saved", self.post("/app/api/games/add", {"gameId": "igdb:482", "opId": "op-sh3-00001"})[1]["result"])
        self.assertEqual("queued", self.post("/app/api/games/remove", {"gameId": "igdb:482", "opId": "op-sh3-00002"})[1]["result"])
        ops = self.launcher("GET", "/v1/games/ops")[1]["ops"]
        self.assertEqual([("add", "igdb:222341"), ("remove", "wd:Q837338")], [(o["action"], o["gameId"]) for o in ops])
        # an older launcher's snapshot (no library list) keeps the list it never sent
        self.launcher("PUT", "/v1/games/want", {"generatedUtc": "2026-12-10T11:00:00Z", "items": []})
        self.assertEqual("library", self.app_get("/app/api/games/game?id=igdb:481")[1]["status"])

    def test_rules(self):
        self.assertEqual("igdb:481", v.game_id("IGDB:481"))
        self.assertIsNone(v.game_id("igdb:abc"))
        self.assertTrue(v.same_game("Silent Hill 2: Enhanced Edition", 2001, "SILENT HILL 2", 2001))
        self.assertFalse(v.same_game("Silent Hill 2", 2001, "Silent Hill 2", 2024))
        self.assertFalse(v.same_game("Silent Hill 2", None, "Silent Hill 2", None))
        self.assertEqual('Silent Hill 2  x', v.igdb_text('Silent Hill 2"; x'))
        self.assertIsNone(v.igdb_img("../x", "1080p"))
        self.assertIsNone(v.wiki_free("https://upload.wikimedia.org/wikipedia/en/c/ca/Sh3_boxart.jpg"))
        self.assertEqual("https://upload.wikimedia.org/wikipedia/commons/a/a.jpg", v.wiki_free("https://upload.wikimedia.org/wikipedia/commons/a/a.jpg"))
        self.assertEqual("", v.env_config({"VNL_API_TOKEN": "x" * 30, "VNL_DATA_DIR": self.dir})["igdb_client_id"])
        cfg = v.env_config({"VNL_API_TOKEN": "x" * 30, "VNL_DATA_DIR": self.dir, "IGDB_CLIENT_ID": "a", "IGDB_CLIENT_SECRET": "b"})
        self.assertEqual(("a", "b"), (cfg["igdb_client_id"], cfg["igdb_client_secret"]))

class V150ResolveTests(V147IgdbTests):
    """v1.50 a Steam app's IGDB game from IGDB's external-game mapping only (answers recorded live 2026-12-11), cached, never by title;
    an additive endpoint (404 on older services, so older launchers never ask)."""

    def resolve(self, gid):
        return self.launcher("GET", "/v1/games/catalog/resolve?id=" + urllib.parse.quote(gid))

    def test_steam_apps_map_to_their_igdb_games(self):
        for app, igdb in (("524220", "igdb:11208"), ("220", "igdb:233"), ("2124490", "igdb:222341"), ("653530", "igdb:9643")):
            c, r = self.resolve("steam:" + app)
            self.assertEqual((200, "ok", igdb, "IGDB"), (c, r["status"], r["igdb"], r["source"]), app)
        # the Silent Hill 2 remake's app is the remake, never the 2001 original
        self.assertEqual("Silent Hill 2", self.resolve("steam:2124490")[1]["title"])
        self.assertEqual(2024, self.resolve("steam:2124490")[1]["year"])

    def test_ambiguous_editions_none_and_cache(self):
        c, r = self.resolve("steam:999001")
        self.assertEqual((200, "ambiguous", None), (c, r["status"], r["igdb"]))
        self.assertEqual(["igdb:990001", "igdb:990002"], [x["id"] for x in r["candidates"]])
        self.assertEqual(("ok", "igdb:990010"), (lambda x: (x["status"], x["igdb"]))(self.resolve("steam:999002")[1]))  # an edition folds into its game
        self.assertEqual(("none", None), (lambda x: (x["status"], x["igdb"]))(self.resolve("steam:1234567")[1]))
        n = self.fake.stats.get("external", 0)
        self.resolve("steam:524220"); self.resolve("steam:524220")
        self.assertLessEqual(self.fake.stats.get("external", 0), n + 1)  # cached after the first answer

    def test_other_ids_errors_and_auth(self):
        self.assertEqual(("ok", "igdb:481"), (lambda x: (x["status"], x["igdb"]))(self.resolve("igdb:481")[1]))
        self.assertEqual(("none", None), (lambda x: (x["status"], x["igdb"]))(self.resolve("wd:Q837338")[1]))
        self.assertEqual(400, self.resolve("nonsense")[0])
        self.assertEqual(401, self.call("GET", "/v1/games/catalog/resolve?id=steam:220")[0])
        self.mode("down")
        self.assertEqual(502, self.resolve("steam:400")[0])
        self.mode("ok")
        self.assertEqual("ok", self.resolve("steam:400")[1]["status"])  # an error was never cached


class V149SeriesTests(V147IgdbTests):
    """v1.49 Game Shelf Series: IGDB collections and explicit remake / remaster / port links (recorded live 2026-12-10), cached like
    Details, empty for a standalone game, an additive endpoint (the older ones are unchanged)."""

    def series(self, gid):
        return self.launcher("GET", "/v1/games/catalog/series?id=" + urllib.parse.quote(gid))

    def test_silent_hill_4_series(self):
        c, r = self.series("igdb:483")
        self.assertEqual((200, "Silent Hill", [63], "IGDB"), (c, r["series"]["name"], r["series"]["collections"], r["source"]))
        g = {x["id"]: x for x in r["games"]}
        self.assertTrue(g["igdb:483"]["current"])
        self.assertEqual(1, sum(x["current"] for x in r["games"]))
        # the original Silent Hill 2 and the 2024 remake are two cards, told apart by label, year and what the remake is of
        self.assertEqual(("Silent Hill 2", 2001, "Original", None), (g["igdb:481"]["title"], g["igdb:481"]["year"], g["igdb:481"]["label"], g["igdb:481"]["of"]))
        self.assertEqual(("Silent Hill 2", 2024, "Remake", {"id": "igdb:481", "title": "Silent Hill 2", "year": 2001}),
                         (g["igdb:222341"]["title"], g["igdb:222341"]["year"], g["igdb:222341"]["label"], g["igdb:222341"]["of"]))
        self.assertEqual(("Expanded edition", "igdb:481"), (g["igdb:22066"]["label"], g["igdb:22066"]["of"]["id"]))
        self.assertEqual("Remaster", g["igdb:222486"]["label"])
        # left out: the HD Collection bundle, cancelled games (Silent Hills, Silent Hill 5, Cold Heart)
        for gone in ("igdb:21600", "igdb:7611", "igdb:282697", "igdb:282700"):
            self.assertNotIn(gone, g)
        self.assertEqual(len(g), len(r["games"]))                               # no duplicate cards
        years = [x["year"] or 9999 for x in r["games"]]
        self.assertEqual(sorted(years), years)                                     # release order, unknown dates last
        self.assertEqual("upcoming", g["igdb:349441"]["status"])
        self.assertTrue(all(x["cover"] is None or x["cover"].startswith("https://images.igdb.com/igdb/image/upload/t_cover_big/") for x in r["games"]))

    def test_same_series_from_the_remake_and_cache(self):
        n = self.fake.stats["games"]
        c, r = self.series("igdb:222341")
        self.assertEqual(200, c)
        self.assertEqual(["igdb:222341"], [x["id"] for x in r["games"] if x["current"]])
        self.assertIn("igdb:481", [x["id"] for x in r["games"]])
        asked = self.fake.stats["games"] - n
        self.assertGreater(asked, 0)
        for _ in range(2):
            self.assertEqual(200, self.series("igdb:222341")[0])
        self.assertEqual(n + asked, self.fake.stats["games"])                     # cached
        self.stop(); self.start()
        self.assertEqual(len(r["games"]), len(self.series("igdb:222341")[1]["games"]))
        self.assertEqual(n + asked, self.fake.stats["games"])                     # SQLite survives a restart

    def test_unrelated_series_and_standalone_games(self):
        r = self.series("igdb:233")[1]
        self.assertEqual("Half-Life", r["series"]["name"])
        g = {x["id"]: x for x in r["games"]}
        self.assertEqual(("Original", "Port"), (g["igdb:231"]["label"], g["igdb:401474"]["label"]))
        self.assertFalse(any(x["title"].startswith("Silent Hill") for x in r["games"]))
        for standalone in ("igdb:9643", "igdb:11737"):                            # Return of the Obra Dinn; Outer Wilds (+ DLC, bundle)
            c, r = self.series(standalone)
            self.assertEqual((200, None, []), (c, r["series"], r["games"]))

    def test_errors_and_other_ids(self):
        self.assertEqual(401, self.call("GET", "/v1/games/catalog/series?id=igdb:483")[0])
        self.assertEqual(400, self.series("nonsense")[0])
        self.assertEqual((200, []), (lambda c_r: (c_r[0], c_r[1]["games"]))(self.series("steam:2124490")))
        self.mode("down")
        self.assertEqual(502, self.series("igdb:482")[0])
        self.mode("ok")
        self.igdb_cfg = {"igdb_client_id": "", "igdb_client_secret": ""}
        self.stop(); self.start()
        self.assertEqual(503, self.series("igdb:482")[0])
        self.assertNotIn("fake-igdb-secret", " ".join(self.logs))


if __name__ == "__main__":
    unittest.main()
