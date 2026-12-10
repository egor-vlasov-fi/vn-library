# v1.47 Mini App smoke (headless Edge, iPhone size, DPR 3) against the local service: IGDB search, Details (facts, IGDB link,
# screenshots), "In Game Shelf" for a matched library game, saving, and the fallback notice. Usage: ui.py <port> <tag>
import os, sys, time, json, shutil, urllib.request
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import dev
from cdp import Browser
port, tag = int(sys.argv[1]), sys.argv[2]
out = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'shots'); os.makedirs(out, exist_ok=True)
prof = os.path.join(os.environ['TEMP'], 'vnl-edge-147-' + tag); shutil.rmtree(prof, ignore_errors=True)
b = Browser(prof, port=9371, dpr=3)
res = []
def ok(c, m): res.append(bool(c)); print(('PASS ' if c else 'FAIL ') + m, flush=True)
def search(q):
    b.ev(f"(() => {{ const q=document.getElementById('gq'); q.value={json.dumps(q)}; q.dispatchEvent(new Event('input')); q.form && q.form.dispatchEvent(new Event('submit', {{cancelable:true}})); }})()")
    b.wait("document.querySelectorAll('#g-search-body .row[data-game]').length>0 || !!document.querySelector('#g-search-body .hint h2')", 30); time.sleep(1.2)
try:
    b.go(dev.app_url(port)); time.sleep(2)
    b.ev("document.getElementById('shelf-games').click()"); time.sleep(1)
    search('Silent Hill 2 Enhanced Edition')
    rows = b.ev("[...document.querySelectorAll('#g-search-body .row[data-game]')].map(r=>[r.dataset.game, r.querySelector('.t').textContent, (r.querySelector('.m')||{}).textContent||'', (r.querySelector('.pill')||{}).textContent||''])")
    for r in rows[:4]: print('   ', r)
    foot = b.ev("(document.querySelector('#g-search-body .foot')||{}).textContent||''") ; fb = b.ev("(document.querySelector('#g-search-body .muted-line')||{}).textContent||''")
    print('    foot:', foot, '| notice:', fb)
    if tag == 'live':
        ok(rows and rows[0][0] == 'igdb:481' and '2001' in rows[0][2], 'SH2 2001 first')
        ok(any(r[0] == 'igdb:222341' and 'Remake' in r[2] for r in rows), 'remake listed separately with its note')
        ok(rows[0][3] == 'In Game Shelf', 'matched library game shows In Game Shelf')
        ok('IGDB' in foot, 'source line says IGDB')
    else:
        ok('Steam, GOG and Wikidata' in fb, 'fallback notice shown: ' + fb)
    b.shot(f'{out}/ui-{tag}-1-search.png')
    target = 'igdb:222341' if tag == 'live' else rows[0][0]
    b.ev(f"document.querySelector('#g-search-body .row[data-game=\"{target}\"]').click()")
    b.wait("!document.querySelector('#g-details-body .loading-note')", 30); time.sleep(2.5)
    facts = b.ev("[...document.querySelectorAll('#g-details-body .fact')].map(f=>f.querySelector('.k').textContent+': '+f.querySelector('.v').textContent)")
    link = b.ev("[...document.querySelectorAll('#g-details-body .linkrow')].map(x=>x.textContent)")
    shots = b.ev("document.querySelectorAll('#g-details-body .shots img').length")
    loaded = b.ev("[...document.querySelectorAll('#g-details-body img')].filter(i=>i.complete&&i.naturalWidth>0).length")
    print('    facts:', facts, 'links:', link, 'shots:', shots, 'images loaded:', loaded)
    b.shot(f'{out}/ui-{tag}-2-details.png')
    b.ev("document.getElementById('g-details-scroll').scrollTop=99999"); time.sleep(1); b.shot(f'{out}/ui-{tag}-3-details-bottom.png')
    if tag == 'live':
        ok('Details from: IGDB' in facts and any('Open on IGDB' in x for x in link), 'IGDB source and link visible')
        ok(shots >= 6 and loaded >= 4, f'screenshots shown and loading ({loaded} loaded; CSP allows images.igdb.com)')
        ok(any(f.startswith('Platforms:') for f in facts), 'platforms shown')
        b.ev("[...document.querySelectorAll('#g-actions .btn.primary')][0].click()"); time.sleep(2)
        ok('Waiting for PC' in b.ev("document.getElementById('g-actions').textContent"), 'save → waiting for PC')
        b.shot(f'{out}/ui-{tag}-4-saved.png')
        b.ev("document.getElementById('g-details-back').click()"); time.sleep(1)
        b.ev("document.querySelector('#g-search-body .row[data-game=\"igdb:481\"]').click()"); b.wait("!document.querySelector('#g-details-body .loading-note')", 30); time.sleep(1.5)
        ok('Already in Game Shelf' in b.ev("document.getElementById('g-actions').textContent"), 'SH2 2001 Details: already in Game Shelf, no Save')
        b.shot(f'{out}/ui-{tag}-5-library.png')
    errs = b.ev("window.__errs||[]")
finally:
    b.close() if hasattr(b, 'close') else None
print('RESULT', sum(res), '/', len(res))
