/* VN Library Mini App. Plain JS, no build step. Every API call carries Telegram's signed initData; the server checks it. */
(() => {
  'use strict';

  const tg = window.Telegram && window.Telegram.WebApp;
  const initData = (tg && tg.initData) || '';
  const $ = (id) => document.getElementById(id);

  // ---------------------------------------------------------------- tiny DOM helper (text only: never innerHTML)
  /** Only real children: null, undefined and false are skipped. (DOM methods turn them into the text "null".) */
  const kidsOf = (kids) => kids.flat(Infinity).filter((k) => k != null && k !== false && k !== '');
  const asNode = (k) => (k.nodeType ? k : document.createTextNode(String(k)));
  function fill(el, ...kids) { el.replaceChildren(...kidsOf(kids).map(asNode)); return el; }
  function h(tag, attrs, ...kids) {
    const el = document.createElement(tag);
    for (const [k, v] of Object.entries(attrs || {})) {
      if (v == null || v === false) continue;
      if (k === 'class') el.className = v;
      else if (k === 'text') el.textContent = v;
      else if (k.startsWith('on')) el.addEventListener(k.slice(2), v);
      else el.setAttribute(k, v === true ? '' : v);
    }
    for (const kid of kidsOf(kids)) el.append(asNode(kid));
    return el;
  }
  const SVG = 'http://www.w3.org/2000/svg';
  function icon(paths) {
    const s = document.createElementNS(SVG, 'svg');
    s.setAttribute('viewBox', '0 0 24 24'); s.setAttribute('class', 'ico'); s.setAttribute('aria-hidden', 'true');
    for (const [tag, a] of paths) { const p = document.createElementNS(SVG, tag); for (const k in a) p.setAttribute(k, a[k]); s.append(p); }
    return s;
  }
  const IC = {
    bookmark: () => icon([['path', { d: 'M6 3.5h12v17l-6-4.2-6 4.2z' }]]),
    clock: () => icon([['circle', { cx: 12, cy: 12, r: 9 }], ['path', { d: 'M12 7v5l3 2' }]]),
    check: () => icon([['circle', { cx: 12, cy: 12, r: 9 }], ['path', { d: 'm8 12.5 2.6 2.6L16.5 9' }]]),
    warn: () => icon([['path', { d: 'M12 3.5 2.8 19.5h18.4z' }], ['path', { d: 'M12 10v4.2M12 17.2v.1' }]]),
    chev: () => icon([['path', { d: 'm9 6 6 6-6 6' }]]),
    ext: () => icon([['path', { d: 'M14 4h6v6M20 4l-9 9M18 14v5a1 1 0 0 1-1 1H5a1 1 0 0 1-1-1V7a1 1 0 0 1 1-1h5' }]]),
    remove: () => icon([['path', { d: 'M6 3.5h12v17l-6-4.2-6 4.2z' }], ['path', { d: 'M9.2 9.5h5.6' }]]),
    undo: () => icon([['path', { d: 'M9 14 4 9l5-5' }], ['path', { d: 'M4 9h10.5a5.5 5.5 0 0 1 0 11H11' }]]),
  };

  // ---------------------------------------------------------------- state
  const S = {
    tab: 'search',
    q: '', searchSeq: 0, results: null,
    states: {},                  // vnId -> {status, saved, item, change}   status: saved | adding | attention | removing | none
    want: null, wantFilter: '', wantStale: false,
    queue: null, queueStale: false,
    details: null, detailsId: null, detailsOrigin: null, detailsSeq: 0,
    viewer: null,
    scrollMemo: {},
    seq: null, waiting: 0, removalsSupported: true,
    busy: 0,                     // operations in flight (a pulse never redraws over a tap that is being answered)
  };

  // ---------------------------------------------------------------- Telegram
  function haptic(kind) { try { tg && tg.HapticFeedback && tg.HapticFeedback.notificationOccurred(kind); } catch (_) { /* older clients */ } }
  function tap() { try { tg && tg.HapticFeedback && tg.HapticFeedback.selectionChanged(); } catch (_) { } }
  function openLink(url) { if (tg && tg.openLink) tg.openLink(url); else window.open(url, '_blank', 'noopener'); }
  function setupTelegram() {
    if (!tg) return;
    try {
      tg.ready();
      tg.expand();
      if (tg.isVersionAtLeast && tg.isVersionAtLeast('6.1')) { tg.setHeaderColor('#0e0e15'); tg.setBackgroundColor('#0e0e15'); }
      if (tg.isVersionAtLeast && tg.isVersionAtLeast('7.10') && tg.setBottomBarColor) tg.setBottomBarColor('#11111a');
      if (tg.isVersionAtLeast && tg.isVersionAtLeast('7.7') && tg.disableVerticalSwipes) tg.disableVerticalSwipes(); // our lists scroll; don't close the app
      if (tg.BackButton) tg.BackButton.onClick(back);
      if (tg.onEvent) tg.onEvent('activated', () => refreshAll());
    } catch (_) { /* a client without these methods still works */ }
  }
  function syncBackButton() {
    if (!tg || !tg.BackButton) return;
    try { if (S.viewer || S.detailsId || G.detailsId) tg.BackButton.show(); else tg.BackButton.hide(); } catch (_) { }
  }

  // ---------------------------------------------------------------- API
  class ApiError extends Error { constructor(msg, status) { super(msg); this.status = status; } }
  async function api(path, opts = {}) {
    let r;
    try {
      r = await fetch('api/' + path, {
        method: opts.method || 'GET',
        headers: { 'X-Telegram-Init-Data': initData, ...(opts.body ? { 'Content-Type': 'application/json' } : {}) },
        body: opts.body ? JSON.stringify(opts.body) : undefined,
        signal: opts.signal,
        cache: 'no-store',
      });
    } catch (e) {
      if (e.name === 'AbortError') throw e;
      throw new ApiError('No connection to VN Inbox. Check your internet and try again.', 0);
    }
    let body = {};
    try { body = await r.json(); } catch (_) { }
    if (r.status === 401 || r.status === 403) gate('VN Library', body.error || 'Open VN Library from the bot in Telegram.');
    if (!r.ok) throw new ApiError(body.error || `VN Inbox answered ${r.status}.`, r.status);
    if (typeof body.seq === 'number') noteSeq(body.seq);
    return body;
  }

  function gate(title, text) {
    fill($('gate'), h('div', {}, h('h1', { text: title }), h('p', { text })));
    $('gate').hidden = false;
  }

  let toastTimer = 0;
  /** A short message over the tab bar; with an action (Undo) it stays a little longer. */
  function toast(text, action) {
    const t = $('toast');
    fill(t, h('span', { text }), action ? h('button', { type: 'button', class: 'toast-act', text: action.label, onclick: () => { hideToast(); action.run(); } }) : null);
    t.classList.toggle('has-act', !!action);
    t.hidden = false;
    clearTimeout(toastTimer);
    toastTimer = setTimeout(hideToast, action ? 6500 : 2600);
  }
  function hideToast() { clearTimeout(toastTimer); $('toast').hidden = true; }

  function opId() {
    try { if (crypto.randomUUID) return crypto.randomUUID().replace(/-/g, ''); } catch (_) { }
    return Date.now().toString(36) + Math.random().toString(36).slice(2, 12);
  }

  // ---------------------------------------------------------------- shared bits
  function remember(id, st) {
    if (!id || !st || !st.status) return;
    S.states[id] = { status: st.status, saved: st.status === 'saved', item: st.item || null, change: st.change || null };
  }
  function stateOf(id) { return S.states[id] || { status: 'none', saved: false, item: null, change: null }; }

  function pillFor(st) {
    switch (st && st.status) {
      case 'saved': return h('span', { class: 'pill saved', text: 'Saved' });
      case 'adding': return h('span', { class: 'pill queued', text: 'Waiting for PC' });
      case 'attention': return h('span', { class: 'pill attention', text: 'Needs attention' });
      case 'removing': return h('span', { class: 'pill dismissed', text: 'Removing' });
      default: return null;
    }
  }

  function initials(title) {
    const w = String(title || '?').replace(/^(the|a)\s+/i, '').trim();
    return (w[0] || '?').toUpperCase();
  }

  /** An <img> that fades in when loaded and calls fail() when it can't load. */
  function img(src, attrs, fail) {
    const el = h('img', { alt: '', decoding: 'async', referrerpolicy: 'no-referrer', ...attrs });
    el.addEventListener('load', () => el.classList.add('ok'));
    el.addEventListener('error', () => { el.remove(); if (fail) fail(); });
    if (src) el.src = src;
    return el;
  }

  function posterInner(cls, item) {
    const box = h('div', { class: cls });
    const ph = (why) => h('div', { class: 'ph' }, h('span', {}, initials(item.title), why ? h('small', { text: why }) : null));
    if (item.cover) box.append(img(item.cover, { loading: 'lazy' }, () => box.append(ph('No image'))));
    else box.append(ph(item.coverHidden ? 'Cover hidden' : 'No cover'));
    return box;
  }

  function ago(iso) {
    if (!iso) return '';
    const t = Date.parse(iso);
    if (!t) return '';
    const s = Math.max(0, (Date.now() - t) / 1000);
    if (s < 60) return 'just now';
    if (s < 3600) return `${Math.round(s / 60)} min ago`;
    if (s < 86400) return `${Math.round(s / 3600)} h ago`;
    if (s < 172800) return 'yesterday';
    return new Date(t).toLocaleDateString(undefined, { day: 'numeric', month: 'short', year: s > 300 * 86400 ? 'numeric' : undefined });
  }

  function skeletonRows(n) {
    return h('div', { class: 'list skeleton', 'aria-hidden': 'true' },
      Array.from({ length: n }, () => h('div', { class: 'row' }, h('div', { class: 'thumb' }),
        h('div', { class: 'txt' }, h('div', { class: 'bar', style: 'width:72%' }), h('div', { class: 'bar', style: 'width:40%' })))));
  }

  function errorBox(msg, retry) {
    return h('div', { class: 'notice err' }, h('div', { text: msg }), retry ? h('button', { class: 'btn', type: 'button', onclick: retry, text: 'Try again' }) : null);
  }

  /** Redraws a list without moving it: the scroll position is put back after the new rows are in. */
  function keepScroll(scrollerId, draw) {
    const sc = $(scrollerId), top = sc.scrollTop;
    draw();
    sc.scrollTop = top;
  }

  // ---------------------------------------------------------------- navigation
  const VIEW = { search: 'v-search', want: 'v-want', queue: 'v-queue', library: 'v-library', account: 'v-account' };
  // v1.57 Library and Account are pages of their own on both shelves (the library shows the selected shelf's titles)
  const SCROLLER = { search: 'search-scroll', want: 'want-scroll', queue: 'queue-scroll', library: 'lib-scroll', account: 'acct-scroll' };
  const TAB_NAME = { search: 'Search', want: 'Want to read', queue: 'Queue', library: 'Library', account: 'Back' }; // v1.60 Details from a friend's profile or Your PCs
  const EXTRA = { library: true, account: true };

  function go(tab) {
    if (S.shelf === 'games' && !EXTRA[tab]) return gGo(tab); // v1.45 Game Shelf's own pages
    if (EXTRA[tab]) { if (G.detailsId) gCloseDetails(false); for (const k in GVIEW) $(GVIEW[k]).hidden = true; } // v1.57
    if (S.viewer) closeViewer();
    if (S.detailsId) closeDetails(tab === S.detailsOrigin);
    if (tab === S.tab && !$(VIEW[tab]).hidden) {
      if (tab === 'search') $('q').focus();
      if (tab === 'queue') loadQueue();
      return;
    }
    if (!$(VIEW[S.tab]).hidden) S.scrollMemo[S.tab] = $(SCROLLER[S.tab]).scrollTop;
    for (const k in VIEW) $(VIEW[k]).hidden = k !== tab;
    S.tab = tab;
    document.querySelectorAll('.tab').forEach((b) => { if (b.dataset.go === tab) b.setAttribute('aria-current', 'page'); else b.removeAttribute('aria-current'); });
    if (tab === 'want' && S.want) keepScroll(SCROLLER.want, renderWant);
    if (tab === 'queue' && S.queue) keepScroll(SCROLLER.queue, renderQueue);
    $(SCROLLER[tab]).scrollTop = S.scrollMemo[tab] || 0;
    if (tab === 'want') loadWant();
    if (tab === 'queue') loadQueue();
    if (tab === 'search') renderSearchStates();
    if (EXTRA[tab] && window.VNLX) window.VNLX.show(tab, S.shelf); // v1.57
    pulse();
  }

  function back() {
    if (window.VNLCol && window.VNLCol.isOpen()) return window.VNLCol.close(); // v1.60 the collection editor / Share selection
    if (window.VNLSocial && window.VNLSocial.isOpen()) return window.VNLSocial.close(); // v1.59 a share, friend or profile page
    if (S.viewer) return closeViewer();
    if (G.detailsId) return gCloseDetails(true); // v1.45
    if (S.detailsId) return closeDetails(true);
  }

  // ---------------------------------------------------------------- search
  const RECENT_KEY = 'vnl.recent';
  /** Recent searches: only real queries (strings of 2–100 characters), newest first, no repeats. Anything else is dropped. */
  function recent() {
    let raw;
    try { raw = JSON.parse(localStorage.getItem(RECENT_KEY) || '[]'); } catch (_) { raw = []; }
    if (!Array.isArray(raw)) raw = [];
    const out = [], seen = new Set();
    for (const x of raw) {
      if (typeof x !== 'string') continue;
      const q = x.replace(/\s+/g, ' ').trim();
      if (q.length < 2 || q.length > 100 || seen.has(q.toLowerCase())) continue;
      seen.add(q.toLowerCase()); out.push(q);
      if (out.length === 8) break;
    }
    return out;
  }
  function pushRecent(q) {
    try { localStorage.setItem(RECENT_KEY, JSON.stringify([q, ...recent().filter((x) => x.toLowerCase() !== q.toLowerCase())].slice(0, 8))); } catch (_) { }
  }

  function renderSearchHome() {
    const r = recent();
    fill($('search-body'),
      h('div', { class: 'hint' }, h('h2', { text: 'Find a visual novel' }),
        h('p', { text: 'Search VNDB by title — English, romaji or Japanese.' }),
        h('p', { text: 'Add it to Want to read here; VN Library saves it the next time it opens on your PC.' })),
      r.length ? h('div', { class: 'section-label', text: 'Recent searches' }) : null,
      r.length ? h('div', { class: 'recent' }, r.map((q) => h('button', { class: 'chip-btn', type: 'button', text: q, onclick: () => { $('q').value = q; onQueryInput(); runSearch(q); } }))) : null);
  }

  let debounce = 0, searchAbort = null;
  function onQueryInput() {
    const q = $('q').value;
    $('q-clear').hidden = !q;
    clearTimeout(debounce);
    if (q.trim().length < 2) {
      if (searchAbort) searchAbort.abort();
      S.q = ''; S.results = null;
      if (!q.trim()) renderSearchHome();
      return;
    }
    debounce = setTimeout(() => runSearch(q), 550);
  }

  async function runSearch(raw) {
    const q = String(raw || '').replace(/\s+/g, ' ').trim();
    if (q.length < 2) return;
    if (q === S.q && S.results) return;
    clearTimeout(debounce);
    if (searchAbort) searchAbort.abort();
    searchAbort = new AbortController();
    const seq = ++S.searchSeq;
    S.q = q;
    fill($('search-body'), skeletonRows(6));
    $('search-scroll').scrollTop = 0;
    try {
      const r = await api('search?q=' + encodeURIComponent(q), { signal: searchAbort.signal });
      if (seq !== S.searchSeq) return;
      r.results.forEach((v) => remember(v.id, v));
      S.results = r;
      pushRecent(q);
      renderResults();
    } catch (e) {
      if (e.name === 'AbortError' || seq !== S.searchSeq) return;
      S.results = null;
      fill($('search-body'), errorBox(e.message, () => { S.q = ''; runSearch(q); }));
    }
  }

  function resultRow(v) {
    const meta = [v.year, (v.devs || []).join(', ')].filter(Boolean).join(' · ');
    return h('button', { class: 'row', type: 'button', 'data-vn': v.id, onclick: () => openDetails(v.id, 'search', v) },
      posterInner('thumb', v),
      h('div', { class: 'txt' },
        h('div', { class: 't', text: v.title }),
        v.original ? h('div', { class: 'o', text: v.original }) : null,
        meta ? h('div', { class: 'm', text: meta }) : null,
        h('div', { class: 'pills' }, pillFor(stateOf(v.id)))),
      IC.chev());
  }

  function renderResults() {
    const r = S.results;
    if (!r) return;
    if (!r.results.length) {
      fill($('search-body'), h('div', { class: 'hint' }, h('h2', { text: 'No matches' }),
        h('p', { text: `Nothing on VNDB for “${r.query}”.` }), h('p', { text: 'Check the spelling, or try the romaji or Japanese title.' })));
      return;
    }
    fill($('search-body'), h('div', { class: 'list' }, r.results.map(resultRow)),
      r.more ? h('p', { class: 'foot', text: 'Not here? Try a longer or more exact title.' }) : null);
  }

  /** Updates only the state pills of the rows on screen (keeps the scroll position and loaded images). */
  function renderSearchStates() {
    document.querySelectorAll('#search-body .row[data-vn]').forEach((row) => {
      const holder = row.querySelector('.pills');
      if (holder) fill(holder, pillFor(stateOf(row.dataset.vn)));
    });
  }

  // ---------------------------------------------------------------- details
  function openDetails(id, origin, seed) {
    tap();
    if (S.viewer) closeViewer();
    S.scrollMemo[origin] = $(SCROLLER[origin]).scrollTop;
    S.detailsOrigin = origin;
    S.detailsId = id;
    S.details = null;
    $('details-back-label').textContent = TAB_NAME[origin];
    $(VIEW[origin]).hidden = true;
    $('v-details').hidden = false;
    $('details-scroll').scrollTop = 0;
    if (seed && seed.status) remember(id, seed);
    renderDetails(seed ? { ...seed, loading: true } : { id, title: '', loading: true });
    syncBackButton();
    loadDetails(id);
    pulse();
  }

  function closeDetails(restoreOrigin) {
    S.detailsSeq++;
    S.detailsId = null;
    S.libItem = null;
    S.details = null;
    $('v-details').hidden = true;
    fill($('details-body'));
    if (restoreOrigin) {
      const o = S.detailsOrigin;
      $(VIEW[o]).hidden = false;
      if (o === 'search') renderSearchStates();
      if (o === 'want' && S.want) renderWant();
      if (o === 'queue' && S.queue) renderQueue();
      $(SCROLLER[o]).scrollTop = S.scrollMemo[o] || 0;
      if (o === 'want' && S.wantStale) loadWant();
      if (o === 'queue') loadQueue();
      if (o === 'account' && window.VNLSocial) window.VNLSocial.detailsClosed(); // v1.60 back to the friend's profile
    }
    syncBackButton();
  }

  async function loadDetails(id, quiet) {
    const seq = ++S.detailsSeq;
    try {
      const d = await api('vn/' + encodeURIComponent(id));
      if (seq !== S.detailsSeq || S.detailsId !== id) return;
      remember(id, d);
      S.details = d;
      if (quiet) renderActions(); else renderDetails(d);
    } catch (e) {
      if (seq !== S.detailsSeq || S.detailsId !== id || quiet) return;
      const body = $('details-body');
      body.querySelectorAll('.loading-note').forEach((n) => n.remove());
      body.append(errorBox(e.message, () => { renderDetails({ id, title: '', loading: true }); loadDetails(id); }));
    }
  }

  function hero(d) {
    const box = h('div', { class: 'hero' });
    const shots = d.screenshots || [];
    let src = d.cover, note = null;
    if (!src && shots.length) src = shots[0].url;
    if (!d.cover) note = d.coverHidden ? 'Cover hidden (explicit)' : (d.loading ? null : (shots.length ? null : 'No cover on VNDB'));
    if (src) {
      box.append(h('div', { class: 'bg', style: `background-image:url("${encodeURI(src)}")` }));
      box.append(img(src, { class: 'art', fetchpriority: 'high' }, () => box.append(h('div', { class: 'ph-note', text: 'The image couldn’t be loaded' }))));
    }
    if (note) box.append(h('div', { class: 'ph-note', text: note }));
    return box;
  }

  function langsShort(langs) {
    if (!langs || !langs.length) return null;
    return langs.slice(0, 2).join(', ') + (langs.length > 2 ? ` +${langs.length - 2}` : '');
  }

  function renderDetails(d) {
    const body = $('details-body');
    const meta = [d.year, langsShort(d.languages), d.length].filter(Boolean);
    const alt = [d.original, d.romaji].filter((x) => x && x !== d.title);
    const kids = [
      hero(d),
      h('div', { class: 'dhead' },
        h('h1', { text: d.title || ' ' }),
        alt.length ? h('div', { class: 'alt', text: alt.join(' · ') }) : null,
        meta.length ? h('div', { class: 'meta' }, meta.map((m) => h('span', { text: m }))) : null),
    ];
    if (d.description) {
      const long = d.description.length > 150 || d.description.includes('\n');
      const p = h('p', { class: 'desc' + (long ? ' clamp' : ''), text: d.description });
      kids.push(p);
      if (long) {
        const more = h('button', { class: 'more', type: 'button', text: 'Read more', onclick: () => { const c = p.classList.toggle('clamp'); more.textContent = c ? 'Read more' : 'Show less'; } });
        kids.push(more);
      }
    } else if (!d.loading) {
      kids.push(h('p', { class: 'desc', style: 'color:var(--muted)', text: 'No description on VNDB.' }));
    }
    kids.push(h('div', { id: 'd-actions' }));
    if (d.loading) {
      kids.push(h('p', { class: 'muted-line loading-note', style: 'margin-top:22px', text: 'Loading details from VNDB…' }));
    } else {
      kids.push(screenshotsBlock(d));
      kids.push(factsBlock(d));
    }
    fill(body, kids);
    renderActions(d);
  }

  /** The action area of the details page, from the work's current state (redrawn alone: the rest of the page stays). */
  function renderActions(dIn) {
    const d = dIn || S.details;
    const box = document.getElementById('d-actions');
    if (!box || !d || !d.id) return;
    const st = stateOf(d.id);
    const it = st.item;
    const out = [];
    if (st.status === 'saved') {
      out.push(h('div', { class: 'actions' }, h('button', { class: 'btn done', type: 'button', disabled: true }, IC.check(), 'Saved in Want to read')));
      out.push(h('div', { class: 'status saved' }, IC.check(), h('div', { class: 'grow' },
        h('div', { class: 's1', text: 'In Want to read on your PC' }),
        h('div', { class: 's2', text: it && (it.state === 'imported' || it.state === 'present') ? `Confirmed by VN Library · #${it.id}` : 'From the last sync of VN Library' }))));
      const rm = h('button', { class: 'btn quiet', type: 'button', onclick: () => change('remove', d, rm) }, IC.remove(), 'Remove from Want to read');
      out.push(h('div', { class: 'actions minor' }, rm));
    } else if (st.status === 'removing') {
      const undo = h('button', { class: 'btn', type: 'button', onclick: () => change('add', d, undo) }, IC.undo(), 'Undo');
      out.push(h('div', { class: 'status' }, IC.clock(), h('div', { class: 'grow' },
        h('div', { class: 's1', text: 'Removed on your phone' }),
        h('div', { class: 's2', text: S.removalsSupported ? 'Leaves Want to read on your PC at the next sync' : 'Applies when VN Library 1.42 or newer syncs on your PC' })), undo));
    } else if (st.status === 'attention') {
      out.push(h('div', { class: 'status attention' }, IC.warn(), h('div', { class: 'grow' },
        h('div', { class: 's1', text: `Needs attention · #${it ? it.id : ''}` }),
        it && it.note ? h('div', { class: 's2', text: it.note }) : null,
        h('div', { class: 's2', text: 'Resolve it in VN Library on your PC: TV Mode › Want to read › From phone.' }))));
    } else if (st.status === 'adding') {
      out.push(h('div', { class: 'actions' }, h('button', { class: 'btn wait', type: 'button', disabled: true }, IC.clock(), 'Waiting for PC')));
      out.push(h('div', { class: 'status' }, IC.clock(), h('div', { class: 'grow' },
        h('div', { class: 's1', text: `${d.title || 'Queued'}${it ? ` · #${it.id}` : ''}` }),
        h('div', { class: 's2', text: 'Added to Want to read when VN Library syncs on your PC' }))));
    } else {
      const b = h('button', { class: 'btn primary', type: 'button', onclick: () => change('add', d, b) }, IC.bookmark(), 'Add to Want to read');
      out.push(h('div', { class: 'actions' }, b));
    }
    fill(box, out);
  }

  /** Add (also Undo and Restore) or Remove. The answer is the new state; a lost answer is retried once with the same opId,
   *  which the service recognises, so a retry never applies an older intent twice. */
  async function change(kind, d, button, quiet) {
    const label = button ? button.lastChild.textContent : null;
    if (button) { button.disabled = true; button.lastChild.textContent = kind === 'add' ? (stateOf(d.id).status === 'removing' ? 'Undoing…' : 'Adding…') : 'Removing…'; }
    const body = { vnId: d.id, title: d.title, opId: opId() };
    S.busy++;
    try {
      let r;
      try { r = await api(kind, { method: 'POST', body }); } catch (e) {
        if (e.status !== 0) throw e;
        r = await api(kind, { method: 'POST', body }); // one retry when the connection dropped
      }
      remember(d.id, r);
      haptic('success');
      afterChange(d, kind, r, quiet);
      return r;
    } catch (e) {
      haptic('error');
      toast(e.message);
      if (button && button.isConnected) { button.disabled = false; button.lastChild.textContent = label; }
      return null;
    } finally {
      S.busy--;
    }
  }

  function afterChange(d, kind, r, quiet) {
    const title = d.title || 'This title';
    if (!quiet) {
      if (kind === 'remove' && r.status === 'removing') toast(`Removed “${short(title)}”`, { label: 'Undo', run: () => change('add', d, null) });
      else if (kind === 'remove' && r.result === 'cancelled') toast('Request cancelled', { label: 'Undo', run: () => change('add', d, null) });
      else if (kind === 'remove') toast('Not in Want to read');
      else if (r.result === 'undone') toast('Kept in Want to read');
      else if (r.result === 'queued') toast(r.item && r.item.id ? `Waiting for PC · #${r.item.id}` : 'Waiting for PC');
      else if (r.status === 'saved') toast('Already in Want to read');
      else if (r.status === 'adding') toast('Already waiting for your PC');
    }
    // the shelf drops a removal at once and shows an add as waiting; the server's answer replaces this on the next load
    if (S.want && S.want.items) {
      const items = S.want.items.filter((i) => i.id !== d.id || !['removing', 'none'].includes(r.status));
      const has = items.some((i) => i.id === d.id);
      if (!has && ['adding', 'attention', 'saved'].includes(r.status)) items.unshift({ id: d.id, title: d.title || d.id, year: d.year, cover: d.cover, coverHidden: d.coverHidden, addedUtc: new Date().toISOString() });
      S.want.items = items.map((i) => (i.id === d.id ? { ...i, ...stateOf(d.id) } : i));
    }
    S.wantStale = true; S.queueStale = true;
    renderActions();
    renderSearchStates();
    if (!$(VIEW.want).hidden && S.want) keepScroll(SCROLLER.want, renderWant);
    if (!$(VIEW.queue).hidden) loadQueue();
    pulse();
  }

  function short(t) { return t.length > 28 ? t.slice(0, 27).trimEnd() + '…' : t; }

  // -- screenshots. The strip shows each frame whole (its own aspect ratio). VNDB's thumbnails are tiny (136 px wide), so a cell
  //    takes the original when the thumbnail would be stretched on this screen; cells load only as they come into view, and the
  //    thumbnail shows underneath until the original arrives. The viewer always shows the original, never enlarged past its size.
  const CELL_H = 132;
  function shotRatio(s) { return s.w > 0 && s.h > 0 ? Math.min(2.4, Math.max(0.5, s.w / s.h)) : 4 / 3; }
  function shotSrc(s, cssWidth) {
    const need = cssWidth * (window.devicePixelRatio || 1);
    if (!s.url || (s.tw && s.tw >= need * 0.85) || s.thumb === s.url) return s.thumb || s.url;
    return s.url;
  }

  function screenshotsBlock(d) {
    const shots = d.screenshots;
    const head = h('h2', {}, 'Screenshots', shots && shots.length ? h('small', { text: String(shots.length) }) : null);
    const block = h('section', { class: 'block', 'aria-label': 'Screenshots' }, head);
    if (shots == null) {
      block.append(h('p', { class: 'muted-line', text: 'Screenshots couldn’t be loaded from VNDB right now.' }));
      return block;
    }
    if (!shots.length) {
      block.append(h('p', { class: 'muted-line', text: d.hiddenScreenshots ? `${d.hiddenScreenshots} screenshot${d.hiddenScreenshots === 1 ? '' : 's'} hidden (explicit).` : 'No screenshots on VNDB for this title.' }));
      return block;
    }
    const strip = h('div', { class: 'strip', role: 'list' });
    const maxW = Math.round(window.innerWidth * 0.82);
    shots.forEach((s, i) => {
      const w = Math.min(maxW, Math.round(CELL_H * shotRatio(s)));
      const cell = h('button', { class: 'shot', type: 'button', role: 'listitem', 'aria-label': `Screenshot ${i + 1} of ${shots.length}`,
        style: `width:${w}px;height:${CELL_H}px` + (s.thumb ? `;background-image:url("${encodeURI(s.thumb)}")` : ''),
        'data-src': shotSrc(s, w), onclick: () => openViewer(shots, i) });
      strip.append(cell);
    });
    block.append(strip);
    if (d.hiddenScreenshots) block.append(h('p', { class: 'muted-line', style: 'margin-top:8px;font-size:13.5px', text: `${d.hiddenScreenshots} more hidden (explicit).` }));
    lazyStrip(block, strip);
    return block;
  }

  function loadThumb(cell) {
    if (cell.dataset.loaded) return;
    cell.dataset.loaded = '1';
    cell.append(img(cell.dataset.src, {}, () => { if (!cell.style.backgroundImage) cell.append(h('div', { class: 'ph', text: 'Couldn’t load' })); }));
  }

  function lazyStrip(block, strip) {
    if (!('IntersectionObserver' in window)) { strip.querySelectorAll('.shot').forEach(loadThumb); return; }
    const inner = new IntersectionObserver((es) => es.forEach((e) => { if (e.isIntersecting) { loadThumb(e.target); inner.unobserve(e.target); } }),
      { root: strip, rootMargin: '0px 35% 0px 35%' });
    const outer = new IntersectionObserver((es) => {
      if (es.some((e) => e.isIntersecting)) { outer.disconnect(); strip.querySelectorAll('.shot').forEach((c) => inner.observe(c)); }
    }, { root: $('details-scroll'), rootMargin: '0px 0px 160px 0px' });
    outer.observe(block);
  }

  function factsBlock(d) {
    const rows = [];
    const fact = (k, v) => v && rows.push(h('div', { class: 'fact' }, h('div', { class: 'k', text: k }), h('div', { class: 'v', text: v })));
    fact((d.devs || []).length > 1 ? 'Developers' : 'Developer', (d.devs || []).join(', '));
    fact('Original title', d.original && d.original !== d.title ? d.original : null);
    fact('Romaji', d.romaji);
    fact('Released', d.year);
    fact('Length', d.lengthText);
    fact('Languages', (d.languages || []).join(', '));
    fact('VNDB rating', d.rating ? `${d.rating.toFixed(1)} (${d.votes} votes)` : null);
    rows.push(h('button', { class: 'linkrow', type: 'button', onclick: () => openLink(d.vndbUrl) }, 'Open on VNDB', IC.ext()));
    return h('section', { class: 'block', 'aria-label': 'About' }, h('h2', { text: 'About' }), h('div', { class: 'facts' }, rows));
  }

  // ---------------------------------------------------------------- v1.58.1 details of a synced Library title
  // Every Library tile opens Details at once, a title without a VNDB id too (an installed demo). What the PC synced (cover, title, edition,
  // status, play time) is drawn first and never redrawn: the hero, the title and the library card stay where they are whether more
  // arrives quickly, late or not at all. VNDB's page (or the Steam store's, for a Steam title) fills only the part below them. A title
  // opened before is drawn whole at once from memory, then refreshed quietly (redrawn only when the answer changed).
  const LIBD = new Map(); // library item id -> the last answer of api/libitem
  function libPlay(min) {
    if (!min) return null;
    if (min < 60) return `${min} min played`;
    const hrs = Math.floor(min / 60), m = min % 60;
    return (m ? `${hrs} h ${m} min` : `${hrs} h`) + ' played';
  }

  function openLibDetails(item) {
    tap();
    if (S.viewer) closeViewer();
    if (S.detailsId) closeDetails(false);
    S.scrollMemo.library = $(SCROLLER.library).scrollTop;
    S.detailsOrigin = 'library';
    S.detailsId = 'lib:' + item.id;
    S.details = null;
    S.libItem = item;
    $('details-back-label').textContent = TAB_NAME.library;
    $(VIEW.library).hidden = true;
    $('v-details').hidden = false;
    $('details-scroll').scrollTop = 0;
    const known = LIBD.get(item.id) || null;
    renderLibDetails(item, known);
    syncBackButton();
    loadLibDetails(item);
  }

  function libHero(item) {
    const box = h('div', { class: 'hero lib-hero', 'data-cover': item.cover ? '1' : '0' });
    if (item.cover) {
      box.append(h('div', { class: 'bg', style: `background-image:url("${encodeURI(item.cover)}")` }));
      box.append(img(item.cover, { class: 'art contain', fetchpriority: 'high' }, () => box.append(h('div', { class: 'hero-ph', text: item.title }))));
    } else box.append(h('div', { class: 'hero-ph', text: item.coverHidden ? 'Cover hidden' : item.title }));
    return box;
  }

  /** The hero had no picture of its own: a picture from VNDB / Steam fades in inside the same box (its size never changes). */
  function libHeroArt(d) {
    const box = document.querySelector('#details-body .lib-hero');
    if (!box || box.dataset.cover === '1' || box.dataset.late) return;
    const src = (d && (d.cover || (d.screenshots && d.screenshots[0] && d.screenshots[0].url))) || null;
    if (!src) return;
    box.dataset.late = '1';
    box.prepend(h('div', { class: 'bg', style: `background-image:url("${encodeURI(src)}")` }));
    box.append(img(src, { class: 'art' + (d.cover ? ' contain' : '') }, () => { }));
  }

  function renderLibDetails(item, d) {
    const body = $('details-body');
    const meta = [item.edition, item.year ? String(item.year) : null, item.demo ? 'Demo' : null].filter(Boolean);
    const card = h('div', { class: 'status lib-status' }, item.favorite ? h('span', { class: 'lib-star', text: '★', 'aria-label': 'Favourite' }) : IC.check(),
      h('div', { class: 'grow' },
        h('div', { class: 's1', text: [item.status || 'In your library', item.notInstalled ? 'not installed on your PC' : null].filter(Boolean).join(' · ') }),
        h('div', { class: 's2', text: [libPlay(item.playMinutes) || 'Not played yet', item.lastPlayedUtc ? `last played ${ago(item.lastPlayedUtc)}` : null].filter(Boolean).join(' · ') })));
    fill(body,
      libHero(item),
      h('div', { class: 'dhead' }, h('h1', { text: item.title }), h('div', { class: 'meta' }, (meta.length ? meta : [item.shelf === 'games' ? 'Game Shelf' : 'VN Library']).map((m) => h('span', { text: m })))),
      h('div', { class: 'actions lib-primary', id: 'lib-primary' }, card,
        window.VNLSocial ? h('button', { type: 'button', class: 'btn quiet small lib-share', text: 'Share', 'aria-label': `Share ${item.title}`, onclick: () => window.VNLSocial.shareItem(item) }) : null),
      h('div', { id: 'lib-more' }));
    fillLibMore(item, d);
  }

  /** Everything below the library card: loading lines, then the description, trailer and news, screenshots and facts. */
  function fillLibMore(item, d, err) {
    const box = document.getElementById('lib-more');
    if (!box) return;
    if (err) {
      fill(box, h('div', { class: 'lib-err' }, h('p', { class: 'muted-line', text: `More about this title couldn’t be loaded. ${err}` }),
        h('button', { class: 'btn small', type: 'button', text: 'Try again', onclick: () => { fillLibMore(item, null); loadLibDetails(item); } })));
      return;
    }
    if (!d) {
      fill(box, h('div', { class: 'skeleton lib-skel', 'aria-hidden': 'true' }, ['92%', '86%', '58%'].map((w) => h('div', { class: 'bar', style: `width:${w}` }))),
        h('p', { class: 'muted-line loading-note', text: item.vnId ? 'Loading details from VNDB…' : item.steamAppId ? 'Loading details from the Steam store…' : '' }));
      return;
    }
    const kids = [];
    if (d.description) {
      const long = d.description.length > 150 || d.description.includes('\n');
      const p = h('p', { class: 'desc' + (long ? ' clamp' : ''), text: d.description });
      kids.push(p);
      if (long) {
        const more = h('button', { class: 'more', type: 'button', text: 'Read more', onclick: () => { const c = p.classList.toggle('clamp'); more.textContent = c ? 'Read more' : 'Show less'; } });
        kids.push(more);
      }
    }
    if (d.source === 'steam') {
      const rows = [];
      if (d.trailer) rows.push(h('button', { class: 'linkrow', type: 'button', onclick: () => openLink(d.trailer.url) }, h('span', {}, 'Watch the trailer', h('small', { class: 'lr-sub', text: `${d.trailer.name} · Steam store page` })), IC.ext()));
      (d.news || []).slice(0, 3).forEach((n) => rows.push(h('button', { class: 'linkrow', type: 'button', onclick: () => openLink(n.url) },
        h('span', {}, n.title, h('small', { class: 'lr-sub', text: `Steam news · ${ago(n.date)}` })), IC.ext())));
      if ((d.news || []).length) rows.push(h('button', { class: 'linkrow', type: 'button', onclick: () => openLink(d.newsUrl) }, 'All Steam news', IC.ext()));
      if (rows.length) kids.push(h('section', { class: 'block', 'aria-label': 'Trailer and news' }, h('h2', { text: d.trailer ? 'Trailer & news' : 'News' }), h('div', { class: 'facts' }, rows)));
      if (d.screenshots && d.screenshots.length) kids.push(screenshotsBlock(d));
      const facts = [];
      const fact = (k, v) => v && facts.push(h('div', { class: 'fact' }, h('div', { class: 'k', text: k }), h('div', { class: 'v', text: v })));
      fact('Release', d.releaseLine);
      fact('Developer', d.developer);
      fact('Steam', d.baseAppId ? `From the full game's store page (${d.baseName || 'AppID ' + d.baseAppId}); this demo stays as it is on your PC` : `AppID ${d.appId}`);
      facts.push(h('button', { class: 'linkrow', type: 'button', onclick: () => openLink(d.storeUrl) }, 'Open the Steam store page', IC.ext()));
      kids.push(h('section', { class: 'block', 'aria-label': 'About' }, h('h2', { text: 'About' }), h('div', { class: 'facts' }, facts)));
    } else if (d.source === 'vndb') {
      if (!d.description) kids.push(h('p', { class: 'desc', style: 'color:var(--muted)', text: 'No description on VNDB.' }));
      kids.push(screenshotsBlock(d));
      kids.push(factsBlock(d));
    } else {
      kids.push(h('p', { class: 'muted-line lib-none', text: 'VN Library on your PC hasn’t linked this title to VNDB or a store page, so there is nothing more to show here.' }));
    }
    fill(box, kids);
    libHeroArt(d);
  }

  async function loadLibDetails(item, quiet) {
    const seq = ++S.detailsSeq;
    const key = 'lib:' + item.id;
    try {
      const d = await api('libitem/' + encodeURIComponent(item.id));
      if (seq !== S.detailsSeq || S.detailsId !== key) return;
      const prev = LIBD.get(item.id);
      LIBD.set(item.id, d);
      if (d.source === 'vndb' && d.id) remember(d.id, d);
      if (prev && JSON.stringify(prev) === JSON.stringify(d)) return; // the same: nothing moves
      fillLibMore(item, d);
    } catch (e) {
      if (seq !== S.detailsSeq || S.detailsId !== key || LIBD.has(item.id) || quiet) return; // keep what is shown
      fillLibMore(item, null, e.message);
    }
  }

  // ---------------------------------------------------------------- viewer
  function openViewer(shots, index) {
    tap();
    const track = $('v-track');
    fill(track, shots.map((s, i) => h('div', { class: 'v-slide', 'data-i': i, 'data-src': s.url || s.thumb, 'data-w': s.w || '', 'data-h': s.h || '' })));
    S.viewer = { shots, index };
    const v = $('viewer');
    v.classList.remove('closing');
    v.hidden = false;
    track.style.transform = '';
    requestAnimationFrame(() => { track.scrollLeft = index * track.clientWidth; showSlide(index); });
    syncBackButton();
  }

  function loadSlide(i) {
    const slide = $('v-track').children[i];
    if (!slide || slide.dataset.loaded) return;
    slide.dataset.loaded = '1';
    const note = h('div', { class: 'ph', text: 'Loading…' });
    slide.append(note);
    // the original at its own size at most (a small original is not blown up), the whole frame (never cropped)
    const big = img(slide.dataset.src, { alt: `Screenshot ${i + 1}`, width: slide.dataset.w || null, height: slide.dataset.h || null },
      () => { note.textContent = 'This screenshot couldn’t be loaded.'; });
    big.addEventListener('load', () => note.remove());
    slide.append(big);
  }

  function showSlide(i) {
    if (!S.viewer) return;
    S.viewer.index = i;
    $('v-count').textContent = `${i + 1} / ${S.viewer.shots.length}`;
    loadSlide(i); loadSlide(i + 1); loadSlide(i - 1);
  }

  function closeViewer() {
    if (!S.viewer) return;
    S.viewer = null;
    $('viewer').hidden = true;
    fill($('v-track'));
    syncBackButton();
  }

  function setupViewer() {
    const track = $('v-track');
    let raf = 0;
    track.addEventListener('scroll', () => {
      cancelAnimationFrame(raf);
      raf = requestAnimationFrame(() => {
        if (!S.viewer || !track.clientWidth) return;
        const i = Math.round(track.scrollLeft / track.clientWidth);
        if (i !== S.viewer.index) showSlide(i);
      });
    }, { passive: true });
    $('v-close').addEventListener('click', closeViewer);
    // swipe down to close
    let y0 = null, x0 = 0, dy = 0;
    const v = $('viewer');
    v.addEventListener('touchstart', (e) => { if (e.touches.length === 1) { y0 = e.touches[0].clientY; x0 = e.touches[0].clientX; dy = 0; } }, { passive: true });
    v.addEventListener('touchmove', (e) => {
      if (y0 == null) return;
      const ny = e.touches[0].clientY - y0, nx = e.touches[0].clientX - x0;
      if (dy === 0 && Math.abs(nx) > Math.abs(ny)) { y0 = null; return; } // a sideways swipe: the track handles it
      dy = Math.max(0, ny);
      track.style.transform = `translateY(${dy}px)`;
      v.style.background = `rgba(0,0,0,${Math.max(0.35, 1 - dy / 500)})`;
    }, { passive: true });
    v.addEventListener('touchend', () => {
      if (y0 == null) return;
      y0 = null;
      v.style.background = '';
      if (dy > 110) closeViewer(); else track.style.transform = '';
      dy = 0;
    });
    window.addEventListener('resize', () => { if (S.viewer) track.scrollLeft = S.viewer.index * track.clientWidth; });
  }

  // ---------------------------------------------------------------- Want to read
  async function loadWant() {
    if (!S.want) fill($('want-body'), skeletonRows(4));
    try {
      const w = await api('want');
      S.want = w; S.wantStale = false;
      w.items.forEach((i) => remember(i.id, i));
      if (!$(VIEW.want).hidden) keepScroll(SCROLLER.want, renderWant);
    } catch (e) {
      if (!S.want) fill($('want-body'), errorBox(e.message, loadWant));
      else if (!$(VIEW.want).hidden) toast(e.message);
    }
  }

  function renderWant() {
    const w = S.want;
    const sub = $('want-sub');
    if (!w.synced && !w.items.length) {
      sub.textContent = '';
      fill($('want-body'), h('div', { class: 'hint' },
        h('h2', { text: 'Not synced yet' }),
        h('p', { text: 'Your Want to read list appears here after VN Library syncs with Add from phone.' }),
        h('p', { text: 'Open VN Library 1.41 or newer on your PC with Add from phone connected. After that, the last synced list is here even while the PC is off.' })));
      return;
    }
    const waiting = w.items.filter((i) => i.status === 'adding' || i.status === 'attention').length;
    const n = w.items.length;
    sub.textContent = [`${n} title${n === 1 ? '' : 's'}`, w.synced ? `Last synced ${ago(w.receivedUtc)}` : 'Not synced yet',
      waiting ? `${waiting} waiting for PC` : null, w.removing ? `${w.removing} removal${w.removing === 1 ? '' : 's'} waiting` : null].filter(Boolean).join(' · ');
    if (!n) {
      fill($('want-body'), h('div', { class: 'hint' }, h('h2', { text: 'Nothing saved yet' }), h('p', { text: 'Search for a novel and add it to Want to read.' }),
        h('button', { class: 'btn', type: 'button', text: 'Search VNDB', onclick: () => go('search') })));
      return;
    }
    fill($('want-body'),
      n > 9 ? h('div', { class: 'filter' }, wantFilterInput()) : null,
      h('div', { id: 'want-grid' }));
    renderWantGrid();
  }

  function wantFilterInput() {
    const input = h('input', { type: 'search', placeholder: 'Filter saved titles', 'aria-label': 'Filter saved titles', value: S.wantFilter, enterkeyhint: 'done' });
    input.addEventListener('input', () => { S.wantFilter = input.value; renderWantGrid(); });
    return input;
  }

  function renderWantGrid() {
    const w = S.want;
    const f = S.wantFilter.trim().toLowerCase();
    const items = [...w.items].sort((a, b) => String(b.addedUtc || '').localeCompare(String(a.addedUtc || ''))).filter((i) => !f || String(i.title).toLowerCase().includes(f));
    const grid = $('want-grid');
    if (!grid) return;
    fill(grid, items.length
      ? h('div', { class: 'grid' }, items.map((i) => {
        const st = stateOf(i.id);
        const flag = st.status === 'adding' ? h('span', { class: 'flag wait' }, IC.clock(), 'Waiting for PC')
          : st.status === 'attention' ? h('span', { class: 'flag warn' }, IC.warn(), 'Needs attention') : null;
        const poster = posterInner('poster', i);
        if (flag) poster.append(flag);
        return h('button', { class: 'tile', type: 'button', 'data-vn': i.id, onclick: () => openDetails(i.id, 'want', i) },
          poster, h('div', { class: 't', text: i.title }), i.year ? h('div', { class: 'm', text: i.year }) : null);
      }))
      : h('p', { class: 'hint', text: `No saved title matches “${S.wantFilter}”.` }));
  }

  // ---------------------------------------------------------------- Queue
  async function loadQueue() {
    if (!S.queue) fill($('queue-body'), skeletonRows(4));
    try {
      const q = await api('queue');
      S.queue = q; S.queueStale = false;
      S.removalsSupported = q.removalsSupported !== false;
      if (!$(VIEW.queue).hidden) keepScroll(SCROLLER.queue, renderQueue);
      else setBadge(countWaiting(q));
    } catch (e) {
      if (!S.queue) fill($('queue-body'), errorBox(e.message, loadQueue));
      else if (!$(VIEW.queue).hidden) toast(e.message);
    }
  }

  function countWaiting(q) {
    return q.items.filter((i) => i.state === 'open' || i.state === 'attention').length + (q.removals || []).filter((c) => c.state === 'pending').length;
  }

  const ADD_WORD = { open: ['Waiting for PC', 'queued'], attention: ['Needs attention', 'attention'], imported: ['Imported', 'saved'], present: ['Already saved', 'saved'],
    dismissed: ['Dismissed', 'dismissed'], cancelled: ['Cancelled', 'dismissed'] };
  const REMOVE_WORD = { pending: ['Removing · waiting for PC', 'queued'], applied: ['Removed', 'dismissed'], absent: ['Removed', 'dismissed'], cancelled: ['Removal undone', 'dismissed'] };

  /** One queue row: the main part opens the title; an optional action (Undo, Restore) sits beside it. */
  function queueRow(i, action) {
    const remove = i.kind === 'remove';
    const [word, cls] = (remove ? REMOVE_WORD : ADD_WORD)[i.state] || [i.state, 'dismissed'];
    const waiting = remove ? i.state === 'pending' : i.state === 'open' || i.state === 'attention';
    const when = waiting ? `${remove ? 'removed' : 'added'} ${ago(remove ? i.createdUtc : i.receivedUtc)}` : ago(i.doneUtc);
    const what = remove ? 'Remove' : i.restore ? 'Restore' : (i.id ? `#${i.id}` : '');
    const txt = h('div', { class: 'txt' },
      h('div', { class: 't', text: i.title }),
      h('div', { class: 'm', text: [what, when].filter(Boolean).join(' · ') }),
      i.note && (i.state === 'attention' || remove) ? h('div', { class: i.state === 'attention' ? 'note' : 'note muted', text: i.note }) : null,
      h('div', { class: 'pills' }, h('span', { class: `pill ${cls}`, text: word })));
    const inner = [posterInner('thumb', { title: i.title, cover: i.cover }), txt];
    const open = i.vnId ? () => openDetails(i.vnId, 'queue', { id: i.vnId, title: i.title, cover: i.cover, ...stateOf(i.vnId) }) : null;
    const main = open ? h('button', { class: 'rowmain', type: 'button', onclick: open }, inner, action ? null : IC.chev()) : h('div', { class: 'rowmain' }, inner);
    return h('div', { class: 'row qrow', 'data-vn': i.vnId || null }, main, action);
  }

  function actionBtn(label, kind, i) {
    const b = h('button', { class: 'btn small', type: 'button', onclick: () => change(kind, { id: i.vnId, title: i.title, cover: i.cover }, b) }, label === 'Undo' ? IC.undo() : IC.bookmark(), label);
    return b;
  }

  function renderQueue() {
    const q = S.queue;
    const items = q.items.map((i) => ({ ...i, kind: 'add' }));
    const removals = (q.removals || []).map((c) => ({ ...c, kind: 'remove' }));
    const attention = items.filter((i) => i.state === 'attention');
    const waitingAdds = items.filter((i) => i.state === 'open');
    const waitingRemovals = removals.filter((c) => c.state === 'pending');
    const recently = (q.recentlyRemoved || []).map((c) => ({ ...c, kind: 'remove' }));
    const recentIds = new Set(recently.map((c) => c.id));
    const history = [...items.filter((i) => !['open', 'attention'].includes(i.state)), ...removals.filter((c) => c.state !== 'pending' && !recentIds.has(c.id))]
      .sort((a, b) => String(b.doneUtc || '').localeCompare(String(a.doneUtc || ''))).slice(0, 40);
    const waiting = [...waitingAdds, ...waitingRemovals].sort((a, b) => String(b.receivedUtc || b.createdUtc || '').localeCompare(String(a.receivedUtc || a.createdUtc || '')));
    const kids = [];
    if (!items.length && !removals.length) {
      kids.push(h('div', { class: 'hint' }, h('h2', { text: 'Queue is empty' }), h('p', { text: 'Titles you add or remove on your phone wait here until VN Library syncs on your PC.' })));
    }
    if (attention.length) kids.push(h('div', { class: 'section-label', text: `Needs attention · ${attention.length}` }), h('div', { class: 'list' }, attention.map((i) => queueRow(i))));
    if (waiting.length) kids.push(h('div', { class: 'section-label', text: `Waiting for PC · ${waiting.length}` }),
      h('div', { class: 'list' }, waiting.map((i) => queueRow(i, i.kind === 'remove' && i.vnId ? actionBtn('Undo', 'add', i) : null))));
    if (waitingRemovals.length && !S.removalsSupported) kids.push(h('p', { class: 'foot', text: 'Removals apply when VN Library 1.42 or newer syncs on your PC.' }));
    if (recently.length) kids.push(clearHead('Recently removed', 'vn', 'removed', recently.length), h('div', { class: 'list' }, recently.map((c) => queueRow(c, actionBtn('Restore', 'add', c)))));
    if (history.length) kids.push(clearHead('History', 'vn', 'history', history.length), h('div', { class: 'list' }, history.map((i) => queueRow(i))));
    if (items.length || removals.length) kids.push(h('p', { class: 'foot', text: 'Changes are accepted while your PC is off. VN Library applies them the next time it syncs.' }));
    $('queue-sub').textContent = waiting.length || attention.length
      ? [waiting.length ? `${waiting.length} waiting for VN Library` : null, attention.length ? `${attention.length} need${attention.length === 1 ? 's' : ''} attention` : null].filter(Boolean).join(' · ')
      : 'Nothing waiting for VN Library.';
    fill($('queue-body'), kids);
    if (S.shelf !== 'games') setBadge(waiting.length + attention.length);
  }

  // v1.58 Clear on Recently removed and History: hides the finished entries listed there (the service keeps them, and nothing on
  // the PC, in Want to read or in the library changes). Waiting entries and entries finished later still show.
  function confirmAsk(text, run) {
    const go = () => { Promise.resolve(run()).catch((e) => toast(e.message)); };
    try { if (tg && tg.showConfirm && tg.isVersionAtLeast && tg.isVersionAtLeast('6.2')) { tg.showConfirm(text, (ok) => { if (ok) go(); }); return; } } catch (_) { }
    if (window.confirm(text)) go();
  }

  function clearHead(label, shelf, scope, n) {
    const words = scope === 'removed'
      ? `Clear Recently removed? ${n === 1 ? 'The title' : `The ${n} titles`} listed there ${n === 1 ? 'disappears' : 'disappear'} from this list. ${n === 1 ? 'It stays' : 'They stay'} removed from Want to read. Waiting changes, Want to read and your library are not changed.`
      : `Clear History? ${n === 1 ? 'The finished entry' : `The ${n} finished entries`} listed there ${n === 1 ? 'disappears' : 'disappear'} from this list. Waiting changes, imported titles, Want to read and your library are not changed.`;
    const b = h('button', { type: 'button', class: 'clear-btn', text: 'Clear', 'aria-label': `Clear ${label}`, onclick: () => confirmAsk(words, async () => {
      tap();
      await api('queue/clear', { method: 'POST', body: { shelf, scope } });
      toast(scope === 'removed' ? 'Recently removed cleared' : 'History cleared');
      if (shelf === 'games') { G.queue = null; gLoadQueue(); } else { S.queue = null; loadQueue(); }
    }) });
    return h('div', { class: 'section-label with-action' }, h('span', { text: label }), b);
  }

  function setBadge(n) { const b = $('queue-badge'); b.hidden = !n; b.textContent = n > 99 ? '99+' : String(n); }

  // ---------------------------------------------------------------- live updates
  // The service numbers every change it records (a queued add, an import the PC confirmed, a removal, a new Want to read sync).
  // While something waits for the PC and the app is on screen, a tiny "pulse" asks for that number (and the states of the titles
  // on screen); only when it moved is the visible page updated in place. Nothing is polled while the app is hidden or idle.
  let pulseTimer = 0, pulseBusy = false, lastMove = 0;

  function noteSeq(seq) {
    if (S.seq !== null && seq !== S.seq) lastMove = Date.now();
    S.seq = seq;
  }

  function idsOnScreen() {
    const ids = new Set();
    if (S.detailsId && !S.detailsId.startsWith('lib:')) ids.add(S.detailsId); // v1.58.1 a library title isn't a Want to read state
    if (S.tab === 'search' && !S.detailsId) document.querySelectorAll('#search-body .row[data-vn]').forEach((r) => ids.add(r.dataset.vn));
    return [...ids].slice(0, 40);
  }

  async function pulse() {
    clearTimeout(pulseTimer);
    if (document.visibilityState === 'hidden' || !initData) return;
    if (pulseBusy) return;
    pulseBusy = true;
    const before = S.seq;
    let p = null;
    try { p = await api('pulse?ids=' + encodeURIComponent(idsOnScreen().join(','))); } catch (_) { /* offline: try again later */ }
    pulseBusy = false;
    if (p) {
      S.waiting = p.waiting;
      if (S.shelf !== 'games') setBadge(p.waiting + p.attention);
      Object.entries(p.states || {}).forEach(([id, st]) => remember(id, st));
      if (before !== null && p.seq !== before && !S.busy) applyMove();
      else if (!S.busy) { renderSearchStates(); renderActions(); }
    }
    schedulePulse(p);
  }

  /** Something changed on the service: update what is on screen in place (no page is replaced, scroll positions stay). */
  function applyMove() {
    S.wantStale = true; S.queueStale = true;
    renderSearchStates();
    if (S.detailsId) renderActions(); // only the action area: an open card or gallery is never redrawn
    if (S.viewer) return;
    if (!S.detailsId && S.tab === 'want') loadWant();
    if (!S.detailsId && S.tab === 'queue') loadQueue();
  }

  function schedulePulse(p) {
    clearTimeout(pulseTimer);
    if (document.visibilityState === 'hidden') return;
    const pending = p ? p.waiting > 0 : S.waiting > 0;
    if (!pending) return; // nothing waiting for the PC: no polling (tabs, Undo and returning to the app still check)
    const fresh = Date.now() - lastMove < 3 * 60 * 1000;
    pulseTimer = setTimeout(pulse, fresh ? 4000 : 12000);
  }

  /** Back in the app (or Telegram says it is active again): check now, and redraw the visible page from the service. */
  function refreshAll() {
    if (document.visibilityState === 'hidden') return;
    if (S.shelf === 'games') { if (G.detailsId) gLoadDetails(G.detailsId, true); else gShow(G.tab); gPulse(); return; } // v1.45
    if (S.detailsId && S.detailsId.startsWith('lib:')) { if (S.libItem) loadLibDetails(S.libItem, true); } // v1.58.1
    else if (S.detailsId) loadDetails(S.detailsId, true);
    else if (S.tab === 'want') loadWant();
    else if (S.tab === 'queue') loadQueue();
    pulse();
  }

  // ---------------------------------------------------------------- v1.45 Game Shelf
  // The launcher's second shelf. Its own calls (api/games/...), its own views; Want to play and its queue live apart from VN Library's
  // (an older VN Library on the PC never sees a game). Paths and launch settings stay on the PC: the phone only knows "installed".
  const SHELF_KEY = 'vnl.shelf';
  const G = { tab: 'search', q: '', seq: 0, results: null, states: {}, want: null, queue: null, details: null, detailsId: null, origin: null, dseq: 0, memo: {}, waiting: 0, busy: 0 };
  const GVIEW = { search: 'g-search', want: 'g-want', queue: 'g-queue', account: 'v-account' }; // v1.60 account: a friend's or a PC's running game
  const GSCROLL = { search: 'g-search-scroll', want: 'g-want-scroll', queue: 'g-queue-scroll', account: 'acct-scroll' };
  const GNAME = { search: 'Search', want: 'Want to play', queue: 'Queue', account: 'Back' };
  S.shelf = 'vn';

  function gRemember(id, st) { if (id && st && st.status) G.states[id] = { status: st.status, installed: !!st.installed, op: st.op || null, note: st.note || null, library: st.library || null }; }
  function gState(id) { return G.states[id] || { status: 'none', installed: false, op: null, note: null }; }
  function gPill(st) {
    switch (st && st.status) {
      case 'saved': return st.installed ? h('span', { class: 'pill installed', text: 'Installed' }) : h('span', { class: 'pill saved', text: 'Saved' });
      case 'adding': return h('span', { class: 'pill queued', text: 'Waiting for PC' });
      case 'removing': return h('span', { class: 'pill dismissed', text: 'Removing' });
      case 'attention': return h('span', { class: 'pill attention', text: 'Needs attention' });
      case 'library': return h('span', { class: 'pill installed', text: 'In Game Shelf' }); // v1.47 already a game on the PC
      default: return null;
    }
  }
  const gCard = (x) => ({ title: x.title, cover: x.cover || x.coverUrl || null });

  function setShelf(shelf, quiet) {
    if (shelf !== 'vn' && shelf !== 'games') shelf = 'vn';
    if (shelf === S.shelf && !quiet) return;
    if (!quiet) tap();
    if (S.viewer) closeViewer();
    if (S.detailsId) closeDetails(false);
    if (G.detailsId) gCloseDetails(false);
    S.shelf = shelf;
    try { localStorage.setItem(SHELF_KEY, shelf); } catch (_) { }
    $('shelf-vn').setAttribute('aria-selected', String(shelf === 'vn'));
    $('shelf-games').setAttribute('aria-selected', String(shelf === 'games'));
    $('tab-want-label').textContent = shelf === 'games' ? 'Want to play' : 'Want to read';
    for (const k in VIEW) $(VIEW[k]).hidden = true;
    for (const k in GVIEW) $(GVIEW[k]).hidden = true;
    if (EXTRA[S.tab]) { // v1.57 Library / Account stay open: the library switches to this shelf's titles
      $(VIEW[S.tab]).hidden = false;
      if (window.VNLX) window.VNLX.show(S.tab, shelf);
      syncBackButton();
      return;
    }
    const tab = shelf === 'games' ? G.tab : S.tab;
    document.querySelectorAll('.tab').forEach((b) => { if (b.dataset.go === tab) b.setAttribute('aria-current', 'page'); else b.removeAttribute('aria-current'); });
    if (shelf === 'games') { $(GVIEW[G.tab]).hidden = false; gShow(G.tab); gPulse(); }
    else { $(VIEW[S.tab]).hidden = false; if (S.tab === 'want') loadWant(); if (S.tab === 'queue') loadQueue(); pulse(); }
    syncBackButton();
  }

  function gGo(tab) {
    if (G.detailsId) gCloseDetails(tab === G.origin);
    $('v-library').hidden = $('v-account').hidden = true; // v1.57 the shelf-independent pages give way
    if (!$(GVIEW[G.tab]).hidden) G.memo[G.tab] = $(GSCROLL[G.tab]).scrollTop;
    for (const k in GVIEW) $(GVIEW[k]).hidden = k !== tab;
    G.tab = tab;
    document.querySelectorAll('.tab').forEach((b) => { if (b.dataset.go === tab) b.setAttribute('aria-current', 'page'); else b.removeAttribute('aria-current'); });
    $(GSCROLL[tab]).scrollTop = G.memo[tab] || 0;
    gShow(tab);
    gPulse();
  }

  function gShow(tab) {
    if (tab === 'search') { if (G.results) gRenderResults(); else gRenderHome(); }
    if (tab === 'want') gLoadWant();
    if (tab === 'queue') gLoadQueue();
  }

  // -- search
  const GRECENT = 'vnl.grecent';
  function gRecent() { try { const r = JSON.parse(localStorage.getItem(GRECENT) || '[]'); return Array.isArray(r) ? r.filter((x) => typeof x === 'string' && x.length >= 2 && x.length <= 100).slice(0, 8) : []; } catch (_) { return []; } }
  function gPushRecent(q) { try { localStorage.setItem(GRECENT, JSON.stringify([q, ...gRecent().filter((x) => x.toLowerCase() !== q.toLowerCase())].slice(0, 8))); } catch (_) { } }

  function gRenderHome() {
    const r = gRecent();
    fill($('g-search-body'),
      h('div', { class: 'hint' }, h('h2', { text: 'Find a game' }),
        h('p', { text: 'Search the IGDB game catalog by title. When IGDB can’t answer, Steam, GOG and Wikidata are searched instead.' }),
        h('p', { text: 'Save it to Want to play here; VN Library adds it to Game Shelf the next time it syncs on your PC. Linking it to an executable happens on the PC.' })),
      r.length ? h('div', { class: 'section-label', text: 'Recent searches' }) : null,
      r.length ? h('div', { class: 'recent' }, r.map((q) => h('button', { class: 'chip-btn', type: 'button', text: q, onclick: () => { $('gq').value = q; $('gq-clear').hidden = false; gSearch(q); } }))) : null);
  }

  let gAbort = null, gDebounce = 0;
  async function gSearch(raw) {
    const q = String(raw || '').replace(/\s+/g, ' ').trim();
    if (q.length < 2) return;
    if (q === G.q && G.results) return;
    clearTimeout(gDebounce);
    if (gAbort) gAbort.abort();
    gAbort = new AbortController();
    const seq = ++G.seq;
    G.q = q;
    fill($('g-search-body'), skeletonRows(6));
    $('g-search-scroll').scrollTop = 0;
    try {
      const r = await api('games/search?q=' + encodeURIComponent(q), { signal: gAbort.signal });
      if (seq !== G.seq) return;
      r.results.forEach((x) => gRemember(x.id, x));
      G.results = r;
      gPushRecent(q);
      gRenderResults();
    } catch (e) {
      if (e.name === 'AbortError' || seq !== G.seq) return;
      G.results = null;
      fill($('g-search-body'), errorBox(e.message, () => { G.q = ''; gSearch(q); }));
    }
  }

  function gRow(x, origin) {
    const meta = [x.year, x.note].filter(Boolean).join(' · ');
    return h('button', { class: 'row', type: 'button', 'data-game': x.id, onclick: () => gOpenDetails(x.id, origin, x) },
      posterInner('thumb', gCard(x)),
      h('div', { class: 'txt' }, h('div', { class: 't', text: x.title }), meta ? h('div', { class: 'm', text: meta }) : null,
        h('div', { class: 'pills' }, gPill(gState(x.id)))),
      IC.chev());
  }

  function gRenderResults() {
    const r = G.results;
    if (!r) return;
    if (!r.results.length) {
      fill($('g-search-body'), h('div', { class: 'hint' }, h('h2', { text: 'No matches' }), h('p', { text: `Nothing in the game catalog for “${r.query}”.` }),
        h('p', { text: 'Check the spelling. A game no catalog knows can be added by hand on the PC.' })));
      return;
    }
    // v1.47 which catalog answered: IGDB, or the keyless sources when IGDB is off, down or has no match
    const why = { no_match: 'IGDB has no match', not_configured: 'IGDB isn’t set up on the service', invalid_credentials: 'IGDB refused the service’s credentials', unavailable: 'IGDB can’t be reached right now' }[r.igdb];
    fill($('g-search-body'), r.source === 'fallback' ? h('p', { class: 'muted-line', style: 'margin:0 22px 12px', text: `${why || 'IGDB didn’t answer'}: results from Steam, GOG and Wikidata.` }) : null,
      h('div', { class: 'list' }, r.results.map((x) => gRow(x, 'search'))),
      h('p', { class: 'foot', text: r.source === 'IGDB' ? 'Results from IGDB. Games that share a title show their year: an original and its remake are different games.'
        : 'Games that share a title show their year: an original and its remake are different games.' }));
  }

  function gRenderStates() {
    document.querySelectorAll('#g-search-body .row[data-game], #g-want-body .row[data-game]').forEach((row) => {
      const holder = row.querySelector('.pills');
      if (holder) fill(holder, gPill(gState(row.dataset.game)));
    });
  }

  // -- Want to play
  async function gLoadWant() {
    if (!G.want) fill($('g-want-body'), skeletonRows(5));
    try { G.want = await api('games/want'); G.want.items.forEach((x) => gRemember(x.id, x)); gRenderWant(); }
    catch (e) { if (!G.want) fill($('g-want-body'), errorBox(e.message, gLoadWant)); }
  }

  function gRenderWant() {
    const w = G.want;
    if (!w) return;
    const waiting = w.items.filter((x) => x.status === 'adding' || x.status === 'removing').length;
    $('g-want-sub').textContent = !w.synced
      ? (w.items.length ? 'Not synced from your PC yet · waiting changes shown' : 'VN Library on your PC hasn’t shared Want to play yet.')
      : `${w.items.filter((x) => x.status !== 'removing').length} saved · synced ${ago(w.receivedUtc)}${waiting ? ` · ${waiting} waiting for PC` : ''}`;
    if (!w.items.length) {
      fill($('g-want-body'), h('div', { class: 'hint' }, h('h2', { text: 'Nothing saved yet' }), h('p', { text: 'Search for a game and save it to Want to play.' })));
      return;
    }
    keepScroll('g-want-scroll', () => fill($('g-want-body'), h('div', { class: 'list' }, w.items.map((x) => gRow(x, 'want')))));
  }

  // -- Queue
  async function gLoadQueue() {
    if (!G.queue) fill($('g-queue-body'), skeletonRows(4));
    try { G.queue = await api('games/queue'); gRenderQueue(); }
    catch (e) { if (!G.queue) fill($('g-queue-body'), errorBox(e.message, gLoadQueue)); }
  }

  const GSTATE = {
    pending: ['Waiting for PC', 'queued', IC.clock], applied: ['Synced', 'saved', IC.check], present: ['Already there', 'saved', IC.check],
    absent: ['Wasn’t there', 'dismissed', IC.check], cancelled: ['Undone', 'dismissed', IC.undo], failed: ['Couldn’t apply', 'attention', IC.warn],
  };
  function gRenderQueue() {
    const q = G.queue;
    if (!q) return;
    G.waiting = q.waiting;
    $('g-queue-sub').textContent = q.waiting ? `${q.waiting} waiting for VN Library` : 'Nothing waiting for VN Library.';
    if (!q.items.length) {
      fill($('g-queue-body'), h('div', { class: 'hint' }, h('h2', { text: 'No changes yet' }), h('p', { text: 'Games you save or remove here wait in this list until your PC confirms them.' })));
      return;
    }
    const row = (o) => {
      const [label, cls, ic] = GSTATE[o.state] || [o.state, 'dismissed', IC.clock];
      const what = o.action === 'remove' ? 'Remove from Want to play' : 'Save to Want to play';
      return h('button', { class: 'row', type: 'button', onclick: () => gOpenDetails(o.gameId, 'queue', { id: o.gameId, title: o.title, year: o.year, cover: o.cover }) },
        posterInner('thumb', { title: o.title, cover: o.cover }),
        h('div', { class: 'txt' }, h('div', { class: 't', text: o.title }), h('div', { class: 'm', text: `${what} · ${ago(o.doneUtc || o.createdUtc)}` }),
          o.note ? h('div', { class: 'm', text: o.note }) : null, h('div', { class: 'pills' }, h('span', { class: 'pill ' + cls }, ic(), label))),
        IC.chev());
    };
    const waitingOps = q.items.filter((o) => !o.doneUtc), doneOps = q.items.filter((o) => o.doneUtc);
    fill($('g-queue-body'), waitingOps.length ? h('div', { class: 'section-label', text: `Waiting for PC · ${waitingOps.length}` }) : null,
      waitingOps.length ? h('div', { class: 'list' }, waitingOps.map(row)) : null,
      doneOps.length ? clearHead('History', 'games', 'history', doneOps.length) : null,
      doneOps.length ? h('div', { class: 'list' }, doneOps.map(row)) : null,
      h('p', { class: 'foot', text: 'Changes are accepted while your PC is off; “Synced” appears once VN Library has applied them.' }));
  }

  // -- Details
  function gOpenDetails(id, origin, seed) {
    tap();
    G.memo[origin] = $(GSCROLL[origin]).scrollTop;
    G.origin = origin; G.detailsId = id; G.details = null;
    $('g-details-back-label').textContent = GNAME[origin];
    $(GVIEW[origin]).hidden = true;
    $('g-details').hidden = false;
    $('g-details-scroll').scrollTop = 0;
    if (seed && seed.status) gRemember(id, seed);
    gRenderDetails({ ...(seed || {}), id, loading: true });
    syncBackButton();
    gLoadDetails(id);
  }

  function gCloseDetails(restore) {
    G.dseq++;
    G.detailsId = null; G.details = null;
    $('g-details').hidden = true;
    fill($('g-details-body'));
    if (restore && G.origin) {
      $(GVIEW[G.origin]).hidden = false;
      $(GSCROLL[G.origin]).scrollTop = G.memo[G.origin] || 0;
      if (G.origin === 'search') gRenderStates();
      if (G.origin === 'want') gLoadWant();
      if (G.origin === 'queue') gLoadQueue();
      if (G.origin === 'account' && window.VNLSocial) window.VNLSocial.detailsClosed(); // v1.60 back to the friend's profile
    }
    syncBackButton();
  }

  async function gLoadDetails(id, quiet) {
    const seq = ++G.dseq;
    try {
      const d = await api('games/game?id=' + encodeURIComponent(id));
      if (seq !== G.dseq || G.detailsId !== id) return;
      gRemember(id, d);
      G.details = d.game;
      if (quiet) gRenderActions(); else gRenderDetails(d.game);
    } catch (e) {
      if (seq !== G.dseq || G.detailsId !== id || quiet) return;
      const body = $('g-details-body');
      body.querySelectorAll('.loading-note').forEach((n) => n.remove());
      body.append(errorBox(e.message, () => gLoadDetails(id)));
    }
  }

  function gRenderDetails(d) {
    const kind = d.kind || d.note;
    // "2024 video game remake developed by Bloober Team" already says the year and the developer
    const meta = [kind && d.year && String(kind).startsWith(String(d.year)) ? null : d.year, kind,
      d.developer && kind && String(kind).toLowerCase().includes(String(d.developer).toLowerCase().split(' ')[0]) ? null : d.developer].filter(Boolean);
    const box = h('div', { class: 'hero' });
    if (d.cover) {
      box.append(h('div', { class: 'bg', style: `background-image:url("${encodeURI(d.cover)}")` }));
      box.append(img(d.cover, { class: 'art', fetchpriority: 'high' }, () => box.append(h('div', { class: 'ph-note', text: 'The image couldn’t be loaded' }))));
    } else if (!d.loading) box.append(h('div', { class: 'ph-note', text: 'No cover in the catalog' }));
    const kids = [box, h('div', { class: 'dhead' }, h('h1', { text: d.title || ' ' }), meta.length ? h('div', { class: 'meta' }, meta.map((m) => h('span', { text: String(m) }))) : null)];
    if (d.description) {
      const long = d.description.length > 150 || d.description.includes('\n');
      const p = h('p', { class: 'desc' + (long ? ' clamp' : ''), text: d.description });
      kids.push(p);
      if (long) { const more = h('button', { class: 'more', type: 'button', text: 'Read more', onclick: () => { const c = p.classList.toggle('clamp'); more.textContent = c ? 'Read more' : 'Show less'; } }); kids.push(more); }
    } else if (!d.loading) kids.push(h('p', { class: 'desc', style: 'color:var(--muted)', text: d.offline ? 'The game catalog can’t be reached right now: showing what your PC saved.' : 'No description in the catalog.' }));
    kids.push(h('div', { id: 'g-actions' }));
    if (d.loading) kids.push(h('p', { class: 'muted-line loading-note', style: 'margin-top:22px', text: 'Loading details…' }));
    else {
      const shots = (d.thumbs && d.thumbs.length ? d.thumbs : d.shots) || []; // v1.47 IGDB: screen-sized thumbnails for the strip
      if (shots.length) kids.push(h('div', { class: 'section-label', text: 'Screenshots' }), h('div', { class: 'shots' }, shots.map((s) => img(s, { loading: 'lazy' }))));
      kids.push(gFacts(d));
    }
    fill($('g-details-body'), kids);
    gRenderActions(d);
  }

  // v1.47 the game's facts and where they come from, with a link to the catalog page (IGDB)
  function gFacts(d) {
    const rows = [];
    const fact = (k, v) => v && rows.push(h('div', { class: 'fact' }, h('div', { class: 'k', text: k }), h('div', { class: 'v', text: v })));
    fact('Released', d.year);
    fact('Platforms', (d.platforms || []).join(', '));
    fact('Developer', d.developer);
    fact('Details from', d.source === 'manual' ? 'Entered on your PC' : d.source === 'saved' ? 'Saved on your PC' : d.source || null);
    if (d.url && /^https:\/\/www\.igdb\.com\//.test(d.url)) rows.push(h('button', { class: 'linkrow', type: 'button', onclick: () => openLink(d.url) }, 'Open on IGDB', IC.ext()));
    return rows.length ? h('section', { class: 'block', 'aria-label': 'About' }, h('h2', { text: 'About' }), h('div', { class: 'facts' }, rows)) : null;
  }

  function gRenderActions(dIn) {
    const d = dIn || G.details;
    const box = document.getElementById('g-actions');
    if (!box || !d || !d.id) return;
    const st = gState(d.id);
    const out = [];
    if (st.status === 'library') { // v1.47 a game the PC already has (matched): never added a second time
      out.push(h('div', { class: 'status saved' }, IC.check(), h('div', { class: 'grow' },
        h('div', { class: 's1', text: 'Already in Game Shelf on your PC' }),
        h('div', { class: 's2', text: typeof st.library === 'string' ? `As “${st.library}”` : 'Matched to this game' }))));
    } else if (st.status === 'saved') {
      out.push(h('div', { class: 'actions' }, h('button', { class: 'btn done', type: 'button', disabled: true }, IC.check(), 'Saved in Want to play')));
      out.push(h('div', { class: 'status saved' }, IC.check(), h('div', { class: 'grow' },
        h('div', { class: 's1', text: st.installed ? 'Installed on your PC' : 'In Want to play on your PC' }),
        h('div', { class: 's2', text: st.installed ? 'Linked to its executable in Game Shelf' : 'Link it to its executable in Game Shelf on your PC' }))));
      const rm = h('button', { class: 'btn quiet', type: 'button', onclick: () => gChange('remove', d, rm) }, IC.remove(), 'Remove from Want to play');
      out.push(h('div', { class: 'actions minor' }, rm));
    } else if (st.status === 'removing') {
      const undo = h('button', { class: 'btn', type: 'button', onclick: () => gChange('add', d, undo) }, IC.undo(), 'Undo');
      out.push(h('div', { class: 'status' }, IC.clock(), h('div', { class: 'grow' }, h('div', { class: 's1', text: 'Removed on your phone' }),
        h('div', { class: 's2', text: 'Leaves Want to play at the next sync (a game installed on the PC stays in Game Shelf)' })), undo));
    } else if (st.status === 'adding') {
      const undo = h('button', { class: 'btn', type: 'button', onclick: () => gChange('remove', d, undo) }, IC.undo(), 'Undo');
      out.push(h('div', { class: 'status' }, IC.clock(), h('div', { class: 'grow' }, h('div', { class: 's1', text: 'Waiting for PC' }),
        h('div', { class: 's2', text: 'Added to Want to play when VN Library syncs on your PC' })), undo));
    } else {
      if (st.status === 'attention' && st.note) out.push(h('div', { class: 'status attention' }, IC.warn(), h('div', { class: 'grow' }, h('div', { class: 's1', text: 'The PC couldn’t apply the last change' }), h('div', { class: 's2', text: st.note }))));
      const b = h('button', { class: 'btn primary', type: 'button', onclick: () => gChange('add', d, b) }, IC.bookmark(), 'Save to Want to play');
      out.push(h('div', { class: 'actions' }, b));
    }
    fill(box, out);
  }

  async function gChange(kind, d, button) {
    if (button) button.disabled = true;
    const body = { gameId: d.id, title: d.title, year: typeof d.year === 'number' ? d.year : undefined, cover: d.cover || undefined, opId: opId() };
    G.busy++;
    try {
      let r;
      try { r = await api('games/' + kind, { method: 'POST', body }); }
      catch (e) { if (e.status) throw e; r = await api('games/' + kind, { method: 'POST', body }); } // a lost answer: the same opId again
      gRemember(d.id, r);
      haptic('success');
      toast(r.result === 'undone' ? 'Undone' : r.result === 'library' ? 'Already in Game Shelf on your PC' : kind === 'add' ? (r.status === 'saved' ? 'Already in Want to play' : 'Saved · waiting for your PC') : 'Removed · waiting for your PC',
        r.result === 'queued' ? { label: 'Undo', run: () => gChange(kind === 'add' ? 'remove' : 'add', d) } : null);
      G.want = null; G.queue = null;
    } catch (e) {
      haptic('error');
      toast(e.message);
    } finally {
      G.busy--;
      gRenderActions(); gRenderStates();
      gPulse();
    }
  }

  // -- live updates (only while a change waits for the PC)
  let gTimer = 0, gBusyPulse = false;
  async function gPulse() {
    clearTimeout(gTimer);
    if (S.shelf !== 'games' || document.visibilityState === 'hidden' || !initData || gBusyPulse) return;
    gBusyPulse = true;
    const ids = new Set();
    if (G.detailsId) ids.add(G.detailsId);
    document.querySelectorAll('#g-search-body .row[data-game], #g-want-body .row[data-game]').forEach((r) => ids.add(r.dataset.game));
    let p = null;
    try { p = await api('games/pulse?ids=' + encodeURIComponent([...ids].slice(0, 40).join(','))); } catch (_) { }
    gBusyPulse = false;
    if (!p) return;
    const moved = G.lastSeq != null && p.seq !== G.lastSeq;
    G.lastSeq = p.seq; G.waiting = p.waiting;
    setBadge(p.waiting);
    Object.entries(p.states || {}).forEach(([id, st]) => gRemember(id, st));
    if (!G.busy) {
      gRenderStates(); gRenderActions();
      if (moved && !G.detailsId && G.tab === 'want') gLoadWant();
      if (moved && !G.detailsId && G.tab === 'queue') gLoadQueue();
    }
    if (p.waiting > 0) gTimer = setTimeout(gPulse, 5000);
  }

  function gStart() {
    $('shelf-vn').addEventListener('click', () => setShelf('vn'));
    $('shelf-games').addEventListener('click', () => setShelf('games'));
    $('g-search-form').addEventListener('submit', (e) => { e.preventDefault(); gSearch($('gq').value); $('gq').blur(); });
    $('gq').addEventListener('input', () => {
      const q = $('gq').value;
      $('gq-clear').hidden = !q;
      clearTimeout(gDebounce);
      if (q.trim().length < 2) { if (gAbort) gAbort.abort(); G.q = ''; G.results = null; if (!q.trim()) gRenderHome(); return; }
      gDebounce = setTimeout(() => gSearch(q), 650);
    });
    $('gq-clear').addEventListener('click', () => { $('gq').value = ''; $('gq-clear').hidden = true; G.q = ''; G.results = null; gRenderHome(); $('gq').focus(); });
    $('g-details-back').addEventListener('click', back);
    let saved = 'vn';
    try { saved = localStorage.getItem(SHELF_KEY) || 'vn'; } catch (_) { }
    if (saved === 'games') setShelf('games', true);
  }

  // ---------------------------------------------------------------- start
  /** v1.57 an invitation link (t.me/<bot>?start=inv_… opens the app with #invite=…, or ?startapp=inv_… as start_param): accepted
   *  first, with Telegram's signed initData (the service checks it), so the rest of the app opens on the new account. */
  async function acceptInvite() {
    let code = null;
    try { const qv = new URLSearchParams(location.search).get('invite'); if (qv && /^[A-Za-z0-9_-]{16,64}$/.test(qv)) code = qv; } catch (_) { }
    try { const m = /(?:^|[#&])invite=([A-Za-z0-9_-]{16,64})/.exec(location.hash || ''); if (!code && m) code = m[1]; } catch (_) { }
    try { const sp = tg && tg.initDataUnsafe && tg.initDataUnsafe.start_param; if (!code && sp && /^inv_[A-Za-z0-9_-]{16,64}$/.test(sp)) code = sp.slice(4); } catch (_) { }
    if (!code) return true;
    try { history.replaceState(null, '', location.pathname + location.hash.replace(/(^#|&)invite=[^&]*/, '$1')); } catch (_) { }
    try {
      const r = await api('invite/redeem', { method: 'POST', body: { code } });
      toast(r.result === 'created' ? `Welcome, ${r.name}! This is your own VN Library.` : 'You already have access.');
      haptic('success');
      return true;
    } catch (e) {
      gate('Invitation', e.message || 'That invitation could not be used.');
      return false;
    }
  }

  async function start() {
    setupTelegram();
    if (!initData) {
      gate('VN Library', 'Open this app from the VN Library bot in Telegram (menu button “Open VN Library”).');
      return;
    }
    // v1.57 helpers for account.js (Library, Account: pairing a PC, invitations)
    window.VNL = { h, fill, api, toast, haptic, tap, openLink, ago, $, IC, tg, skeletonRows, errorBox, openDetails, gOpenDetails, go, openLibDetails };
    if (!(await acceptInvite())) return;
    setTimeout(() => { try { if (window.VNLSocial) window.VNLSocial.boot(); } catch (_) { } }, 0); // v1.59 a share / friend link (social.js loads after this file)
    setTimeout(() => { try { if (window.VNLCol) window.VNLCol.boot(); } catch (_) { } }, 0); // v1.60 resend collection edits saved offline
    $('acct-open').addEventListener('click', () => { tap(); go('account'); });
    $('search-form').addEventListener('submit', (e) => { e.preventDefault(); runSearch($('q').value); $('q').blur(); });
    $('q').addEventListener('input', onQueryInput);
    $('q-clear').addEventListener('click', () => { $('q').value = ''; onQueryInput(); $('q').focus(); });
    $('details-back').addEventListener('click', back);
    document.querySelectorAll('.tab').forEach((b) => b.addEventListener('click', () => { tap(); go(b.dataset.go); }));
    document.addEventListener('keydown', (e) => { if (e.key === 'Escape') back(); });
    document.addEventListener('visibilitychange', () => { if (document.visibilityState === 'visible') refreshAll(); else clearTimeout(pulseTimer); });
    window.addEventListener('focus', () => pulse());
    setupViewer();
    renderSearchHome();
    // a title typed in the chat opens the app with its search ("Search in VN Library")
    let q0 = null;
    try { q0 = new URLSearchParams(location.search).get('q'); } catch (_) { }
    if (q0 && q0.trim().length >= 2) { $('q').value = q0.trim().slice(0, 100); onQueryInput(); runSearch($('q').value); }
    pulse();
    loadQueue();
    gStart(); // v1.45 Game Shelf (opens on the shelf the phone used last)
  }

  start();
})();
