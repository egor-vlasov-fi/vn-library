/* VN Library Mini App. Plain JS, no build step. Every API call carries Telegram's signed initData; the server checks it. */
(() => {
  'use strict';

  const tg = window.Telegram && window.Telegram.WebApp;
  const initData = (tg && tg.initData) || '';
  const $ = (id) => document.getElementById(id);

  // ---------------------------------------------------------------- tiny DOM helper (text only: never innerHTML)
  function h(tag, attrs, ...kids) {
    const el = document.createElement(tag);
    for (const [k, v] of Object.entries(attrs || {})) {
      if (v == null || v === false) continue;
      if (k === 'class') el.className = v;
      else if (k === 'text') el.textContent = v;
      else if (k.startsWith('on')) el.addEventListener(k.slice(2), v);
      else el.setAttribute(k, v === true ? '' : v);
    }
    for (const kid of kids.flat()) if (kid != null && kid !== false) el.append(kid.nodeType ? kid : document.createTextNode(String(kid)));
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
  };

  // ---------------------------------------------------------------- state
  const S = {
    tab: 'search',
    q: '', searchSeq: 0, results: null,
    states: {},                  // vnId -> {queue, saved}
    want: null, wantFilter: '',
    queue: null,
    details: null, detailsId: null, detailsOrigin: null, detailsSeq: 0,
    viewer: null,
    scrollMemo: {},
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
      if (tg.onEvent) tg.onEvent('activated', refreshVisible);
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
    return body;
  }

  function gate(title, text) {
    const g = $('gate');
    g.replaceChildren(h('div', {}, h('h1', { text: title }), h('p', { text })));
    g.hidden = false;
  }

  let toastTimer = 0;
  function toast(text) {
    const t = $('toast');
    t.textContent = text; t.hidden = false;
    clearTimeout(toastTimer);
    toastTimer = setTimeout(() => { t.hidden = true; }, 2600);
  }

  // ---------------------------------------------------------------- shared bits
  function remember(id, st) {
    if (!id || !st) return;
    S.states[id] = { queue: st.queue || null, saved: !!st.saved };
  }
  function stateOf(id) { return S.states[id] || { queue: null, saved: false }; }

  function pillFor(st) {
    if (!st) return null;
    if (st.saved) return h('span', { class: 'pill saved', text: 'Saved' });
    const q = st.queue;
    if (!q) return null;
    if (q.state === 'open' && q.note) return h('span', { class: 'pill attention', text: 'Needs attention' });
    if (q.state === 'open') return h('span', { class: 'pill queued', text: `Queued #${q.id}` });
    if (q.state === 'imported' || q.state === 'present') return h('span', { class: 'pill saved', text: 'Saved' });
    return null;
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

  // ---------------------------------------------------------------- navigation
  const VIEW = { search: 'v-search', want: 'v-want', queue: 'v-queue' };
  const SCROLLER = { search: 'search-scroll', want: 'want-scroll', queue: 'queue-scroll' };
  const TAB_NAME = { search: 'Search', want: 'Want to read', queue: 'Queue' };

  function go(tab) {
    if (S.viewer) closeViewer();
    if (S.detailsId) closeDetails(tab === S.detailsOrigin);
    if (tab === S.tab && !$(VIEW[tab]).hidden) {
      if (tab === 'search') $('q').focus();
      return;
    }
    if (!$(VIEW[S.tab]).hidden) S.scrollMemo[S.tab] = $(SCROLLER[S.tab]).scrollTop;
    for (const k in VIEW) $(VIEW[k]).hidden = k !== tab;
    S.tab = tab;
    document.querySelectorAll('.tab').forEach((b) => { if (b.dataset.go === tab) b.setAttribute('aria-current', 'page'); else b.removeAttribute('aria-current'); });
    $(SCROLLER[tab]).scrollTop = S.scrollMemo[tab] || 0;
    if (tab === 'want') loadWant();
    if (tab === 'queue') loadQueue();
    if (tab === 'search') renderSearchStates();
  }

  function back() {
    if (S.viewer) return closeViewer();
    if (S.detailsId) return closeDetails(true);
  }

  // ---------------------------------------------------------------- search
  const RECENT_KEY = 'vnl.recent';
  function recent() { try { return JSON.parse(localStorage.getItem(RECENT_KEY) || '[]').slice(0, 8); } catch (_) { return []; } }
  function pushRecent(q) {
    try { localStorage.setItem(RECENT_KEY, JSON.stringify([q, ...recent().filter((x) => x.toLowerCase() !== q.toLowerCase())].slice(0, 8))); } catch (_) { }
  }

  function renderSearchHome() {
    const r = recent();
    $('search-body').replaceChildren(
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
    const q = raw.replace(/\s+/g, ' ').trim();
    if (q.length < 2) return;
    if (q === S.q && S.results) return;
    clearTimeout(debounce);
    if (searchAbort) searchAbort.abort();
    searchAbort = new AbortController();
    const seq = ++S.searchSeq;
    S.q = q;
    $('search-body').replaceChildren(skeletonRows(6));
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
      $('search-body').replaceChildren(errorBox(e.message, () => { S.q = ''; runSearch(q); }));
    }
  }

  function resultRow(v) {
    const meta = [v.year, (v.devs || []).join(', ')].filter(Boolean).join(' · ');
    const pill = pillFor(stateOf(v.id));
    return h('button', { class: 'row', type: 'button', 'data-vn': v.id, onclick: () => openDetails(v.id, 'search', v) },
      posterInner('thumb', v),
      h('div', { class: 'txt' },
        h('div', { class: 't', text: v.title }),
        v.original ? h('div', { class: 'o', text: v.original }) : null,
        meta ? h('div', { class: 'm', text: meta }) : null,
        h('div', { class: 'pills' }, pill)),
      IC.chev());
  }

  function renderResults() {
    const r = S.results;
    if (!r) return;
    if (!r.results.length) {
      $('search-body').replaceChildren(h('div', { class: 'hint' }, h('h2', { text: 'No matches' }),
        h('p', { text: `Nothing on VNDB for “${r.query}”.` }), h('p', { text: 'Check the spelling, or try the romaji or Japanese title.' })));
      return;
    }
    $('search-body').replaceChildren(h('div', { class: 'list' }, r.results.map(resultRow)),
      r.more ? h('p', { class: 'foot', text: 'Not here? Try a longer or more exact title.' }) : null);
  }

  /** Updates only the state pills of the rows on screen (keeps the scroll position and loaded images). */
  function renderSearchStates() {
    document.querySelectorAll('#search-body .row[data-vn]').forEach((row) => {
      const holder = row.querySelector('.pills');
      if (holder) holder.replaceChildren(pillFor(stateOf(row.dataset.vn)) || '');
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
    renderDetails(seed ? { ...seed, loading: true } : { id, title: '', loading: true });
    syncBackButton();
    loadDetails(id);
  }

  function closeDetails(restoreOrigin) {
    S.detailsSeq++;
    S.detailsId = null;
    S.details = null;
    $('v-details').hidden = true;
    $('details-body').replaceChildren();
    if (restoreOrigin) {
      const o = S.detailsOrigin;
      $(VIEW[o]).hidden = false;
      $(SCROLLER[o]).scrollTop = S.scrollMemo[o] || 0;
      if (o === 'search') renderSearchStates();
      if (o === 'want' && S.want) renderWant();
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
    let src = d.cover, contain = false, note = null;
    if (!src && shots.length) { src = shots[0].url; contain = false; }
    if (!d.cover) note = d.coverHidden ? 'Cover hidden (explicit)' : (d.loading ? null : (shots.length ? null : 'No cover on VNDB'));
    if (src) {
      box.append(h('div', { class: 'bg', style: `background-image:url("${encodeURI(src)}")` }));
      box.append(img(src, { class: 'art' + (contain ? ' contain' : ''), fetchpriority: 'high' }, () => box.append(h('div', { class: 'ph-note', text: 'The image couldn’t be loaded' }))));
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
    body.replaceChildren(...kids);
    renderActions(d);
  }

  function renderActions(dIn) {
    const d = dIn || S.details;
    const box = document.getElementById('d-actions');
    if (!box || !d) return;
    const st = stateOf(d.id);
    const q = st.queue;
    const out = [];
    if (st.saved) {
      out.push(h('div', { class: 'actions' }, h('button', { class: 'btn done', type: 'button', disabled: true }, IC.check(), 'Saved in Want to read')));
      out.push(h('div', { class: 'status saved' }, IC.check(), h('div', { class: 'grow' },
        h('div', { class: 's1', text: 'In Want to read on your PC' }),
        h('div', { class: 's2', text: q && (q.state === 'imported' || q.state === 'present') ? `Confirmed by VN Library · #${q.id}` : 'From the last sync of VN Library' }))));
    } else if (q && q.state === 'open' && q.note) {
      out.push(h('div', { class: 'status attention' }, IC.warn(), h('div', { class: 'grow' },
        h('div', { class: 's1', text: `Needs attention · #${q.id}` }),
        h('div', { class: 's2', text: q.note }),
        h('div', { class: 's2', text: 'Resolve it in VN Library on your PC: TV Mode › Want to read › From phone.' }))));
    } else if (q && q.state === 'open') {
      out.push(h('div', { class: 'actions' }, h('button', { class: 'btn wait', type: 'button', disabled: true }, IC.clock(), `Queued · #${q.id}`)));
      out.push(h('div', { class: 'status' }, IC.clock(), h('div', { class: 'grow' },
        h('div', { class: 's1', text: d.title || 'Queued' }),
        h('div', { class: 's2', text: 'Syncs when VN Library opens on your PC' }))));
    } else if (!d.loading || d.id) {
      const b = h('button', { class: 'btn primary', type: 'button', onclick: () => add(d, b) }, IC.bookmark(), 'Add to Want to read');
      out.push(h('div', { class: 'actions' }, b));
    }
    box.replaceChildren(...out);
  }

  async function add(d, button) {
    button.disabled = true;
    button.lastChild.textContent = 'Adding…';
    try {
      const r = await api('add', { method: 'POST', body: { vnId: d.id, title: d.title } });
      remember(d.id, r);
      haptic('success');
      toast(r.saved ? 'Already saved in Want to read' : r.dup ? `Already queued as #${r.id}` : `Queued #${r.id} — syncs when VN Library opens`);
      renderActions();
      renderSearchStates();
      updateBadge();
    } catch (e) {
      haptic('error');
      toast(e.message);
      button.disabled = false;
      button.lastChild.textContent = 'Add to Want to read';
    }
  }

  // -- screenshots: thumbnails load when the section scrolls into view; full size only in the viewer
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
    shots.forEach((s, i) => {
      const cell = h('button', { class: 'shot', type: 'button', role: 'listitem', 'aria-label': `Screenshot ${i + 1} of ${shots.length}`, 'data-src': s.thumb, onclick: () => openViewer(shots, i) });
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
    cell.append(img(cell.dataset.src, {}, () => cell.append(h('div', { class: 'ph', text: 'Couldn’t load' }))));
  }

  function lazyStrip(block, strip) {
    if (!('IntersectionObserver' in window)) { strip.querySelectorAll('.shot').forEach(loadThumb); return; }
    const inner = new IntersectionObserver((es) => es.forEach((e) => { if (e.isIntersecting) { loadThumb(e.target); inner.unobserve(e.target); } }),
      { root: strip, rootMargin: '0px 60% 0px 60%' });
    const outer = new IntersectionObserver((es) => {
      if (es.some((e) => e.isIntersecting)) { outer.disconnect(); strip.querySelectorAll('.shot').forEach((c) => inner.observe(c)); }
    }, { root: $('details-scroll'), rootMargin: '0px 0px 240px 0px' });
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
    track.replaceChildren(...shots.map((s, i) => h('div', { class: 'v-slide', 'data-i': i, 'data-src': s.url, 'data-thumb': s.thumb })));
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
    const big = img(slide.dataset.src, { alt: `Screenshot ${i + 1}` }, () => { note.textContent = 'This screenshot couldn’t be loaded.'; });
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
    const v = $('viewer');
    v.hidden = true;
    $('v-track').replaceChildren();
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
    if (!S.want) $('want-body').replaceChildren(skeletonRows(4));
    try {
      const w = await api('want');
      S.want = w;
      w.items.forEach((i) => { const cur = stateOf(i.id); remember(i.id, { queue: i.queue || cur.queue, saved: true }); });
      renderWant();
    } catch (e) {
      if (!S.want) $('want-body').replaceChildren(errorBox(e.message, loadWant));
      else toast(e.message);
    }
  }

  function renderWant() {
    const w = S.want;
    const sub = $('want-sub');
    if (!w.synced) {
      sub.textContent = '';
      $('want-body').replaceChildren(h('div', { class: 'hint' },
        h('h2', { text: 'Not synced yet' }),
        h('p', { text: 'Your Want to read list appears here after VN Library syncs with Add from phone.' }),
        h('p', { text: 'Open VN Library 1.41 or newer on your PC with Add from phone connected. After that, the last synced list is here even while the PC is off.' })));
      return;
    }
    sub.textContent = `${w.items.length} title${w.items.length === 1 ? '' : 's'} · Last synced ${ago(w.receivedUtc)}`;
    if (!w.items.length) {
      $('want-body').replaceChildren(h('div', { class: 'hint' }, h('h2', { text: 'Nothing saved yet' }), h('p', { text: 'Search for a novel and add it to Want to read.' }),
        h('button', { class: 'btn', type: 'button', text: 'Search VNDB', onclick: () => go('search') })));
      return;
    }
    const f = S.wantFilter.trim().toLowerCase();
    const items = [...w.items].sort((a, b) => String(b.addedUtc || '').localeCompare(String(a.addedUtc || '')))
      .filter((i) => !f || i.title.toLowerCase().includes(f));
    const kids = [];
    if (w.items.length > 9) {
      const input = h('input', { type: 'search', placeholder: 'Filter saved titles', 'aria-label': 'Filter saved titles', value: S.wantFilter, enterkeyhint: 'done' });
      input.addEventListener('input', () => { S.wantFilter = input.value; renderWantGrid(); });
      kids.push(h('div', { class: 'filter' }, input));
    }
    kids.push(h('div', { id: 'want-grid' }));
    $('want-body').replaceChildren(...kids);
    renderWantGrid(items);
  }

  function renderWantGrid(pre) {
    const w = S.want;
    const f = S.wantFilter.trim().toLowerCase();
    const items = pre || [...w.items].sort((a, b) => String(b.addedUtc || '').localeCompare(String(a.addedUtc || ''))).filter((i) => !f || i.title.toLowerCase().includes(f));
    const grid = $('want-grid');
    if (!grid) return;
    grid.replaceChildren(items.length
      ? h('div', { class: 'grid' }, items.map((i) => h('button', { class: 'tile', type: 'button', onclick: () => openDetails(i.id, 'want', i) },
        posterInner('poster', i), h('div', { class: 't', text: i.title }), i.year ? h('div', { class: 'm', text: i.year }) : null)))
      : h('p', { class: 'hint', text: `No saved title matches “${S.wantFilter}”.` }));
  }

  // ---------------------------------------------------------------- Queue
  async function loadQueue() {
    if (!S.queue) $('queue-body').replaceChildren(skeletonRows(4));
    try {
      const q = await api('queue');
      S.queue = q;
      renderQueue();
    } catch (e) {
      if (!S.queue) $('queue-body').replaceChildren(errorBox(e.message, loadQueue));
      else toast(e.message);
    }
  }

  const Q_WORD = { open: ['Queued', 'queued'], attention: ['Needs attention', 'attention'], imported: ['Imported', 'saved'], present: ['Already saved', 'saved'], dismissed: ['Dismissed', 'dismissed'] };

  function queueRow(i) {
    const [word, cls] = Q_WORD[i.state] || [i.state, 'dismissed'];
    const when = i.state === 'open' || i.state === 'attention' ? `added ${ago(i.receivedUtc)}` : ago(i.doneUtc);
    const inner = [
      posterInner('thumb', { title: i.title, cover: i.cover }),
      h('div', { class: 'txt' },
        h('div', { class: 't', text: i.title }),
        h('div', { class: 'm', text: `#${i.id}${when ? ' · ' + when : ''}` }),
        i.state === 'attention' && i.note ? h('div', { class: 'note', text: i.note }) : null,
        h('div', { class: 'pills' }, h('span', { class: `pill ${cls}`, text: word }))),
    ];
    if (i.vnId) return h('button', { class: 'row qrow', type: 'button', onclick: () => openDetails(i.vnId, 'queue', { id: i.vnId, title: i.title, cover: i.cover }) }, ...inner, IC.chev());
    return h('div', { class: 'row qrow' }, ...inner);
  }

  function renderQueue() {
    const items = S.queue.items;
    for (const i of items) if (i.vnId) {
      const cur = stateOf(i.vnId);
      if (i.state !== 'dismissed') remember(i.vnId, { queue: { id: i.id, state: i.state === 'attention' ? 'open' : i.state, note: i.note }, saved: cur.saved || i.state === 'imported' || i.state === 'present' });
    }
    const attention = items.filter((i) => i.state === 'attention');
    const open = items.filter((i) => i.state === 'open');
    const done = items.filter((i) => !['open', 'attention'].includes(i.state));
    const kids = [];
    if (!items.length) {
      kids.push(h('div', { class: 'hint' }, h('h2', { text: 'Queue is empty' }), h('p', { text: 'Titles you add from your phone wait here until VN Library opens on your PC.' })));
    }
    if (attention.length) kids.push(h('div', { class: 'section-label', text: `Needs attention · ${attention.length}` }), h('div', { class: 'list' }, attention.map(queueRow)));
    if (open.length) kids.push(h('div', { class: 'section-label', text: `Queued · ${open.length}` }), h('div', { class: 'list' }, open.map(queueRow)));
    if (done.length) kids.push(h('div', { class: 'section-label', text: 'Done' }), h('div', { class: 'list' }, done.map(queueRow)));
    if (items.length) kids.push(h('p', { class: 'foot', text: 'New requests are accepted while your PC is off. VN Library imports them the next time it opens.' }));
    $('queue-sub').textContent = open.length || attention.length
      ? [open.length ? `${open.length} waiting for VN Library` : null, attention.length ? `${attention.length} need${attention.length === 1 ? 's' : ''} attention` : null].filter(Boolean).join(' · ')
      : 'Nothing waiting for VN Library.';
    $('queue-body').replaceChildren(...kids);
    setBadge(open.length + attention.length);
  }

  function setBadge(n) { const b = $('queue-badge'); b.hidden = !n; b.textContent = n > 99 ? '99+' : String(n); }
  async function updateBadge() {
    try { const q = await api('queue'); S.queue = q; if (S.tab === 'queue' && !S.detailsId) renderQueue(); else setBadge(q.items.filter((i) => i.state === 'open' || i.state === 'attention').length); } catch (_) { }
  }

  // ---------------------------------------------------------------- refresh when the app comes back
  function refreshVisible() {
    if (S.detailsId) loadDetails(S.detailsId, true);
    else if (S.tab === 'want') loadWant();
    else if (S.tab === 'queue') loadQueue();
    updateBadge();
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
    document.addEventListener('visibilitychange', () => { if (document.visibilityState === 'visible') refreshVisible(); });
    setupViewer();
    renderSearchHome();
    updateBadge();
  }

  start();
})();
