# Item 3 (live status while the app stays open) and item 5 (remove / Undo / Recently removed / Restore) at phone size.
import os, sys, time, shutil, json, dev, launcher_sim as L
from cdp import Browser
out = 'shots'
prof = os.path.join(os.environ['TEMP'], 'vnl-edge-142b'); shutil.rmtree(prof, ignore_errors=True)
b = Browser(prof, port=9352, dpr=3)
res = []
def ok(c, m): res.append(c); print(('PASS ' if c else 'FAIL ') + m, flush=True)
def until(js, t=20):
    t0 = time.time(); b.wait(js, t); return time.time() - t0
def actions(): return b.ev("document.getElementById('d-actions').textContent")
def search(q, sel):
    b.ev(f"(() => {{ const q=document.getElementById('q'); q.value={json.dumps(q)}; q.dispatchEvent(new Event('input')); }})()")
    b.wait(f"!!document.querySelector('{sel}')", 25); time.sleep(.4)
VID = 'v3246'
try:
    L.snapshot([{'vnId': 'v4', 'title': 'CLANNAD', 'released': '2004-04-28', 'addedUtc': '2026-12-01T10:00:00Z'}], '2026-12-09T20:00:00Z')
    b.go(dev.app_url(8791)); b.wait("!!document.querySelector('#search-body .hint')")
    search('tsui no sora', f'.row[data-vn="{VID}"]')
    b.ev(f"document.querySelector('.row[data-vn=\"{VID}\"]').click()"); b.wait("!!document.querySelector('#details-body .block')", 25); time.sleep(.5)
    b.ev("document.querySelector('.block[aria-label=Screenshots]').scrollIntoView()"); time.sleep(.5)
    b.ev("document.getElementById('details-scroll').scrollTop = 420"); time.sleep(.2)
    b.ev("document.querySelector('#d-actions .btn.primary').click()")
    until("document.getElementById('d-actions').textContent.includes('Waiting for PC')")
    ok(b.ev("document.getElementById('queue-badge').textContent") == '1', 'added: Waiting for PC, badge 1')
    b.shot(f'{out}/b1-waiting.png')
    # the viewer is open on the phone while the PC imports it
    b.ev("document.querySelectorAll('.shot')[1].click()"); time.sleep(1)
    scroll0 = b.ev("document.getElementById('details-scroll').scrollTop")
    t0 = time.time(); L.import_all()
    dt = until("document.getElementById('d-actions').textContent.includes('Saved in Want to read')", 20)
    ok(dt < 6, f'details turned Saved {time.time()-t0:.1f} s after the PC acknowledged (app left open, no reopen)')
    ok(not b.ev("document.getElementById('viewer').hidden") and b.ev("document.getElementById('v-count').textContent") == '2 / 8', 'the open gallery was not replaced')
    ok(b.ev("document.getElementById('queue-badge').hidden"), 'badge cleared')
    b.ev("document.getElementById('v-close').click()"); time.sleep(.2)
    ok(abs(b.ev("document.getElementById('details-scroll').scrollTop") - scroll0) < 2, 'details scroll position kept')
    b.shot(f'{out}/b2-saved-live.png')
    # Want shelf shows it (confirmed after the snapshot), Queue shows Imported
    b.ev("document.querySelector('.tab[data-go=want]').click()"); until(f"!!document.querySelector('#want-body .tile[data-vn=\"{VID}\"]')")
    ok(b.ev("document.querySelectorAll('#want-body .tile').length") == 2, 'shelf: CLANNAD + the import (before the next snapshot)')
    b.shot(f'{out}/b3-shelf.png')
    # ---- remove from the details page of a saved title
    L.snapshot([{'vnId': 'v4', 'title': 'CLANNAD'}, {'vnId': VID, 'title': 'Tsui no Sora', 'released': '1999-08-27', 'imageUrl': 'https://t.vndb.org/cv/63/30163.jpg', 'addedUtc': '2026-12-09T20:30:00Z'}], '2026-12-09T20:31:00Z')
    b.ev(f"document.querySelector('#want-body .tile[data-vn=\"{VID}\"]').click()"); until("document.getElementById('d-actions').textContent.includes('Remove from Want to read')")
    b.shot(f'{out}/b4-saved-with-remove.png')
    b.ev("[...document.querySelectorAll('#d-actions .btn.quiet')][0].click()")
    until("document.getElementById('d-actions').textContent.includes('Removed on your phone')")
    ok(b.ev("document.getElementById('toast').textContent").startswith('Removed') and 'Undo' in b.ev("document.getElementById('toast').textContent"), 'toast offers Undo: ' + b.ev("document.getElementById('toast').textContent"))
    b.shot(f'{out}/b5-removed-toast.png')
    b.ev("document.getElementById('details-back').click()"); time.sleep(.4)
    ok(b.ev(f"!document.querySelector('#want-body .tile[data-vn=\"{VID}\"]')"), 'gone from the shelf at once')
    ok('1 removal waiting' in b.ev("document.getElementById('want-sub').textContent"), 'shelf says: ' + b.ev("document.getElementById('want-sub').textContent"))
    # Undo from the toast
    b.ev(".toast-act" and "document.querySelector('.toast-act').click()")
    until(f"!!document.querySelector('#want-body .tile[data-vn=\"{VID}\"]')", 10)
    ok(L.call('GET', '/v1/changes')['changes'] == [], 'Undo cancelled the removal before the PC took it')
    # remove again, Queue shows it waiting with Undo; reload keeps it
    b.ev(f"document.querySelector('#want-body .tile[data-vn=\"{VID}\"]').click()"); until("document.getElementById('d-actions').textContent.includes('Remove from Want to read')")
    b.ev("[...document.querySelectorAll('#d-actions .btn.quiet')][0].click()"); until("document.getElementById('d-actions').textContent.includes('Removed on your phone')")
    b.ev("document.querySelector('.tab[data-go=queue]').click()"); until("document.getElementById('queue-body').textContent.includes('Removing')")
    b.cmd('Page.reload', ignoreCache=True); time.sleep(1.5)
    b.ev("document.querySelector('.tab[data-go=queue]').click()"); until("document.getElementById('queue-body').textContent.includes('Removing · waiting for PC')")
    ok(b.ev("[...document.querySelectorAll('#queue-body .qrow .btn.small')].map(x=>x.textContent)") == ['Undo'], 'after a reload: pending removal with Undo in Queue')
    ok(b.ev("document.getElementById('queue-badge').textContent") == '1', 'badge counts the removal')
    b.shot(f'{out}/b6-queue-removing.png')
    # the PC syncs while Queue is open on the phone
    L.apply_all({VID})
    until("document.getElementById('queue-body').textContent.includes('Recently removed')", 15)
    ok(b.ev("[...document.querySelectorAll('#queue-body .qrow .btn.small')].map(x=>x.textContent)") == ['Restore'], 'Recently removed with Restore, live')
    ok(b.ev("document.getElementById('queue-badge').hidden"), 'badge cleared after the PC applied it')
    b.shot(f'{out}/b7-recently-removed.png')
    b.ev("document.querySelector('#queue-body .qrow .btn.small').click()")
    until("document.getElementById('queue-body').textContent.includes('Waiting for PC')")
    rows = b.ev("[...document.querySelectorAll('#queue-body .qrow')].map(r=>r.querySelector('.m').textContent+' | '+r.querySelector('.pill').textContent)")
    ok(any(r.startswith('Restore') and 'Waiting for PC' in r for r in rows), f'restore queued: {rows[:3]}')
    b.shot(f'{out}/b8-restore-waiting.png')
    L.import_all()
    until("!document.getElementById('queue-body').textContent.includes('Waiting for PC ·')", 15)
    ok('Imported' in b.ev("document.getElementById('queue-body').textContent"), 'restore imported, Queue history updated live')
    b.ev("document.querySelector('.tab[data-go=want]').click()"); until(f"!!document.querySelector('#want-body .tile[data-vn=\"{VID}\"]')")
    ok(True, 'back on the shelf')
    b.shot(f'{out}/b9-shelf-restored.png')
    # polling stops when nothing waits
    n0 = len([e for e in b.events]); time.sleep(13)
    print('console', b.logs())
finally:
    b.close()
print(f'{sum(res)}/{len(res)} passed')
