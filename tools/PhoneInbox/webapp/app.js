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
    try { if (S.viewer || S.detailsId) tg.BackButton.show(); else tg.BackButton.hide(); } catch (_) { }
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
  const VIEW = { search: 'v-search', want: 'v-want', queue: 'v-queue' };
  const SCROLLER = { search: 'search-scroll', want: 'want-scroll', queue: 'queue-scroll' };
  const TAB_NAME = { search: 'Search', want: 'Want to read', queue: 'Queue' };

  function go(tab) {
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
    pulse();
  }

  function back() {
    if (S.viewer) return closeViewer();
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
    if (recently.length) kids.push(h('div', { class: 'section-label', text: 'Recently removed' }), h('div', { class: 'list' }, recently.map((c) => queueRow(c, actionBtn('Restore', 'add', c)))));
    if (history.length) kids.push(h('div', { class: 'section-label', text: 'History' }), h('div', { class: 'list' }, history.map((i) => queueRow(i))));
    if (items.length || removals.length) kids.push(h('p', { class: 'foot', text: 'Changes are accepted while your PC is off. VN Library applies them the next time it syncs.' }));
    $('queue-sub').textContent = waiting.length || attention.length
      ? [waiting.length ? `${waiting.length} waiting for VN Library` : null, attention.length ? `${attention.length} need${attention.length === 1 ? 's' : ''} attention` : null].filter(Boolean).join(' · ')
      : 'Nothing waiting for VN Library.';
    fill($('queue-body'), kids);
    setBadge(waiting.length + attention.length);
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
    if (S.detailsId) ids.add(S.detailsId);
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
      setBadge(p.waiting + p.attention);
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
    if (S.detailsId) loadDetails(S.detailsId, true);
    else if (S.tab === 'want') loadWant();
    else if (S.tab === 'queue') loadQueue();
    pulse();
  }

  // ---------------------------------------------------------------- start
  function start() {
    setupTelegram();
    if (!initData) {
      gate('VN Library', 'Open this app from the VN Library bot in Telegram (menu button “Open VN Library”).');
      return;
    }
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
  }

  start();
})();
