import os, sys, time, dev
from cdp import Browser
out = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'shots'); os.makedirs(out, exist_ok=True)
b = Browser(os.path.join(os.environ['TEMP'], 'vnl-edge-prof'))
try:
    b.go(dev.app_url(8791)); b.wait("document.querySelector('#search-body .hint') !== null")
    b.shot(f'{out}/01-home.png')
    b.ev("(() => { const q=document.getElementById('q'); q.value='fata morgana'; q.dispatchEvent(new Event('input')); })()")
    b.wait("document.querySelectorAll('#search-body .row[data-vn]').length > 3"); time.sleep(1.5)
    b.shot(f'{out}/02-results.png')
    b.ev("document.getElementById('search-scroll').scrollTop = 220")
    b.ev("document.querySelector('.row[data-vn=\"v12402\"]').click()")
    b.wait("!!document.querySelector('#details-body .block')"); time.sleep(2)
    b.shot(f'{out}/03-details.png')
    b.ev("document.getElementById('details-scroll').scrollTop = 700"); time.sleep(2)
    b.shot(f'{out}/04-details-shots.png')
    print('thumbs loaded', b.ev("document.querySelectorAll('.shot img.ok').length"), 'of', b.ev("document.querySelectorAll('.shot').length"))
    print('logs', b.logs())
finally:
    b.close()
