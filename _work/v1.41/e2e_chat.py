"""End-to-end driver for the phone bot against fake_telegram.py (port 8790) and the real service (port 8787, real VNDB).

  python e2e.py queue     /start → Search VNDB → "Fata Morgana" → Requiem card → Add (twice) + Back; paste v12402 link + dup
  python e2e.py offline / after_restart   a link sent while the service is stopped, answered after restart
  python e2e.py check     after the launcher ran: the bot's Imported / Already saved messages and the Queue screen
Prints a transcript of what the "phone" sees. Never prints tokens."""
import json, sys, time, urllib.request

F = "http://127.0.0.1:8792"


def call(path, body=None):
    req = urllib.request.Request(F + path, data=None if body is None else json.dumps(body).encode(), headers={"Content-Type": "application/json"})
    with urllib.request.urlopen(req, timeout=20) as r:
        return json.loads(r.read())


def live():
    return call("/control/messages")["messages"]


def wait_for(pred, what, t=25):
    end = time.time() + t
    while time.time() < end:
        ms = live()
        if pred(ms):
            return ms
        time.sleep(0.3)
    raise SystemExit(f"FAIL: timed out waiting for {what}\n{json.dumps(live(), ensure_ascii=False, indent=1)[-3000:]}")


def show(m, tag=""):
    body = m.get("caption") or m.get("text") or ""
    btns = [b["text"] + (f" [url {b['url']}]" if b.get("url") else "") for row in (m.get("reply_markup") or {}).get("inline_keyboard", []) for b in row]
    print(f"--- #{m['id']}{' PHOTO ' + m['photo'] if m.get('photo') else ''} {tag}\n{body}\n  buttons: {btns}")


def last():
    return live()[-1]


def tap(label):
    n = len(call("/control/answers")["answers"])
    r = call("/control/tap", {"label": label, "from_id": 42})
    end = time.time() + 25
    while time.time() < end:
        a = call("/control/answers")["answers"]
        if len(a) > n:
            time.sleep(0.4)  # the screen change follows the answer
            print(f">>> tap “{label}” → toast: {a[-1]['text']!r}")
            return r
        time.sleep(0.2)
    raise SystemExit(f"FAIL: no answer to tap {label}")


def say(text, expect):
    before = {m["id"]: (m.get("text"), m.get("caption")) for m in live()}
    call("/control/send", {"text": text, "from_id": 42})
    print(f">>> send “{text}”")
    return wait_for(lambda ms: any(expect in (m.get("text") or m.get("caption") or "") and before.get(m["id"]) != (m.get("text"), m.get("caption")) for m in ms), expect)


def queue():
    say("/start", "Search VNDB and add")
    show(last(), "menu")
    tap("Search VNDB"); show(last(), "prompt")
    say("Fata Morgana", "VNDB results for")
    res = last(); show(res, "results")
    labels = [b["text"] for row in res["reply_markup"]["inline_keyboard"] for b in row]
    assert any(l.endswith("The House in Fata Morgana (2012)") for l in labels), labels
    assert any(l.endswith("The House in Fata Morgana: A Requiem for Innocence (2015)") for l in labels), labels
    tap("A Requiem for Innocence (2015)"); card = last(); show(card, "card")
    assert card.get("photo"), "card has a cover"
    tap("Back"); back = last(); show(back, "back")
    assert back["text"] == res["text"], "Back returns the same results"
    tap("A Requiem for Innocence (2015)")
    tap("Add to Want to read"); show(last(), "after Add")
    assert "Queued #" in last()["caption"]
    tap("✓ Queued")  # repeated tap
    say("https://vndb.org/v18397", "Already waiting as")
    show(last(), "pasted the same VN's link")
    say("https://vndb.org/v12402", "Queued #")
    show(last(), "pasted link (already in this profile's Want to read)")
    say("vndb.org/v12402 again", "Already waiting as")


def offline():
    # sent while the service is stopped: Telegram (here the fake) keeps it until the service polls again
    call("/control/send", {"text": "https://vndb.org/v28264"})
    print(">>> send “https://vndb.org/v28264” (service stopped)")


def after_restart():
    wait_for(lambda ms: any("Queued #" in (m.get("text") or "") and "v28264" in (m.get("text") or "") for m in ms), "reply after restart")
    show(last(), "reply after the service restarted")
    tap("Queue"); show(last(), "queue after restart")


def check():
    sent = call("/control/sent")["sent"]
    notes = [m.get("text") for m in sent if m.get("text") and ("Imported to Want to read" in m["text"] or "Already saved in Want to read" in m["text"] or "Needs attention" in m["text"])]
    print("bot notifications after the launcher sync:")
    for t in notes:
        print("   ", t)
    say("/queue", "<b>Queue</b>")
    show(last(), "queue")


if __name__ == "__main__":
    {"queue": queue, "offline": offline, "after_restart": after_restart, "check": check}[sys.argv[1]]()
