/* v1.60 VN Library Mini App: permanent collections made and edited on the phone (applied by the paired PC at its next sync) and
   "Share selection" (a one-off group of titles as a link that can expire or be turned off). Plain JS, text only (never innerHTML).
   Each Save is an op with its own id, kept in localStorage until the service has it: a retry (offline, a lost answer) never makes a
   second collection. An edit carries the revision the phone saw; the PC applies it only when its collection still has it. */
(() => {
  'use strict';
  const V = () => window.VNL;
  const OUTBOX = 'vnl.colOutbox', SEEN = 'vnl.colSeen';
  let root = null, body = null, title = null, backFn = null;
  const C = { ops: [], selecting: false, picked: [] };

  // ---------------------------------------------------------------- the sheet (the same look as the social pages)
  function panel() {
    if (root) return;
    const { h } = V();
    title = h('h1', { text: '' });
    body = h('div', { class: 'social-body' });
    root = h('section', { class: 'social', id: 'colsheet', role: 'dialog', 'aria-modal': 'true', hidden: true },
      h('div', { class: 'social-head' }, h('button', { type: 'button', class: 'back', 'aria-label': 'Back', onclick: () => close() }, '← Back'), title),
      h('div', { class: 'scroll' }, body));
    document.body.append(root);
  }
  function show(t, kids, onBack) {
    panel(); title.textContent = t; V().fill(body, kids); backFn = onBack || null; root.hidden = false;
    try { const tg = V().tg; if (tg && tg.BackButton) tg.BackButton.show(); } catch (_) { }
  }
  function close() { if (!root || root.hidden) return; if (backFn) { const b = backFn; backFn = null; b(); return; } root.hidden = true; }
  const isOpen = () => !!root && !root.hidden;

  // ---------------------------------------------------------------- outbox: ops survive offline and retries
  const uuid = () => (crypto.randomUUID ? crypto.randomUUID() : String(Date.now()) + Math.random().toString(16).slice(2)).replace(/-/g, '');
  const read = (k, d) => { try { return JSON.parse(localStorage.getItem(k) || '') || d; } catch (_) { return d; } };
  const write = (k, v) => { try { localStorage.setItem(k, JSON.stringify(v)); } catch (_) { } };
  async function flush() {
    const box = read(OUTBOX, []);
    const left = [];
    for (const op of box) {
      try { await V().api('collections/ops', { method: 'POST', body: op }); }
      catch (e) { if (e.status && e.status >= 400 && e.status < 500) continue; left.push(op); } // a refused op is dropped; offline ones wait
    }
    write(OUTBOX, left);
    return left.length;
  }
  async function send(op) {
    const box = read(OUTBOX, []); box.push(op); write(OUTBOX, box);
    const left = await flush();
    return left === 0;
  }
  async function loadOps() { try { C.ops = (await V().api('collections/ops')).ops || []; } catch (_) { } return C.ops; }

  // ---------------------------------------------------------------- what the Library page shows
  /** Synced collections plus what the phone changed and the PC hasn't applied yet. */
  function merged(lib, shelf) {
    const cols = (lib.collections || []).filter((c) => (c.shelf || 'vn') === shelf).map((c) => ({ ...c, waiting: false }));
    const pend = [...C.ops.filter((o) => o.state === 'pending' && o.shelf === shelf).reverse(), ...read(OUTBOX, []).filter((o) => o.shelf === shelf)];
    for (const o of pend) {
      const i = cols.findIndex((c) => c.id === o.colId);
      if (o.kind === 'delete') { if (i >= 0) cols[i].waiting = 'delete'; continue; }
      const ids = (o.items || []).map((x) => x.libId || x.vnId || x.gameId);
      const extra = (o.items || []).filter((x) => !x.libId);
      const c = { id: o.colId, name: o.name, shelf, ids, extra, smart: false, rev: i >= 0 ? cols[i].rev : null, waiting: true };
      if (i >= 0) cols[i] = c; else cols.push(c);
    }
    return cols;
  }
  function notices(shelf, lib) {
    const { h } = V();
    const seen = new Set(read(SEEN, []));
    const bad = C.ops.filter((o) => (o.state === 'conflict' || o.state === 'failed' || o.state === 'gone') && o.shelf === shelf && !seen.has(o.id));
    return bad.slice(0, 3).map((o) => h('div', { class: 'col-notice' },
      h('span', { text: `“${(((lib && lib.collections) || []).find((c) => c.id === o.colId) || o).name || 'Collection'}”: your phone edit wasn’t applied. ${o.result || ''}` }),
      h('button', { type: 'button', class: 'btn quiet small', text: 'OK', onclick: (e) => { write(SEEN, [...seen, o.id]); e.target.closest('.col-notice').remove(); } })));
  }

  /** Buttons for the Library tools row: New, Edit (a manual collection), Select (Share selection). */
  function tools(shelf, lib, col, rerender) {
    const { h } = V();
    const out = [];
    out.push(h('button', { type: 'button', class: 'btn quiet small', text: '＋ New collection', onclick: () => edit(shelf, lib, null, rerender) }));
    if (col && !col.smart && col.id) out.push(h('button', { type: 'button', class: 'btn quiet small', text: `Edit “${col.name}”`, onclick: () => edit(shelf, lib, col, rerender) }));
    out.push(h('button', { type: 'button', class: 'btn quiet small' + (C.selecting ? ' on' : ''), text: C.selecting ? 'Cancel selection' : 'Select…',
      onclick: () => { C.selecting = !C.selecting; C.picked = []; rerender(); } }));
    return out;
  }

  // ---------------------------------------------------------------- the editor
  function edit(shelf, lib, col, rerender) {
    const { h, toast, haptic } = V();
    const byId = new Map(lib.items.map((i) => [i.id, i]));
    const extraBy = new Map((col && col.extra || []).map((x) => [x.vnId || x.gameId, x]));
    let name = col ? col.name : '';
    let list = col ? col.ids.map((id) => (byId.has(id) ? { libId: id, title: byId.get(id).title, cover: byId.get(id).cover } : extraBy.get(id) || null)).filter(Boolean) : [];
    const key = (x) => x.libId || x.vnId || x.gameId;
    const back = () => { root.hidden = true; rerender(); };
    function draw() {
      const inp = h('input', { type: 'text', class: 'fr-input col-name', value: name, maxlength: '60', placeholder: 'Collection name', 'aria-label': 'Collection name' });
      inp.addEventListener('input', () => { name = inp.value; });
      const rows = list.map((x, i) => h('div', { class: 'fr-row col-row' },
        x.cover ? h('img', { class: 'col-cover', src: x.cover, alt: '', loading: 'lazy', referrerpolicy: 'no-referrer' }) : h('div', { class: 'col-cover ph', text: (x.title || '?').slice(0, 1) }),
        h('div', { class: 'who' }, h('div', { class: 'who-n', text: x.title || 'Title' }), h('div', { class: 'who-h', text: x.libId ? 'In your Library' : 'Added on the phone' })),
        h('div', { class: 'fr-acts' },
          h('button', { type: 'button', class: 'btn quiet small icon', text: '↑', 'aria-label': `Move ${x.title} up`, disabled: i === 0 || null, onclick: () => { [list[i - 1], list[i]] = [list[i], list[i - 1]]; draw(); } }),
          h('button', { type: 'button', class: 'btn quiet small icon', text: '↓', 'aria-label': `Move ${x.title} down`, disabled: i === list.length - 1 || null, onclick: () => { [list[i + 1], list[i]] = [list[i], list[i + 1]]; draw(); } }),
          h('button', { type: 'button', class: 'btn quiet small icon', text: '✕', 'aria-label': `Remove ${x.title}`, onclick: () => { list.splice(i, 1); draw(); } }))));
      const save = async () => {
        if (!name.trim()) { toast('Give the collection a name.'); return; }
        const op = { opId: uuid(), colId: col ? col.id : uuid(), kind: col ? 'update' : 'create', shelf, name: name.trim(), baseRev: col ? col.rev || null : null,
          items: list.map((x) => (x.libId ? { libId: x.libId } : { title: x.title, vnId: x.vnId, gameId: x.gameId, cover: x.cover, shelf })) };
        const ok = await send(op);
        haptic('success');
        toast(ok ? 'Saved. Your PC applies it the next time it syncs.' : 'Saved on this phone; it is sent when you’re online again.');
        await loadOps(); back();
      };
      const kids = [h('div', { class: 'fr-k', text: 'Name' }), inp,
        h('h3', { class: 'fr-sec', text: list.length ? `Titles · ${list.length}` : 'Titles' }),
        list.length ? h('div', { class: 'fr-list' }, rows) : h('p', { class: 'muted-line', text: 'No titles yet.' }),
        h('div', { class: 'col-add' },
          h('button', { type: 'button', class: 'btn quiet small', text: '＋ From Library', onclick: () => pick('library') }),
          h('button', { type: 'button', class: 'btn quiet small', text: shelf === 'games' ? '＋ From Want to play' : '＋ From Want to read', onclick: () => pick('want') }),
          h('button', { type: 'button', class: 'btn quiet small', text: '＋ Search', onclick: () => pick('search') })),
        h('div', { class: 'actions' }, h('button', { type: 'button', class: 'btn primary', text: col ? 'Save changes' : 'Create collection', onclick: save })),
        col ? h('button', { type: 'button', class: 'btn quiet small danger col-del', text: 'Delete collection', onclick: async () => {
          const go = async () => { await send({ opId: uuid(), colId: col.id, kind: 'delete', shelf, baseRev: col.rev || null }); toast('Deleted on the phone; the PC removes it at its next sync (titles stay in your library).'); await loadOps(); back(); };
          const tg = V().tg;
          if (tg && tg.showConfirm && tg.isVersionAtLeast && tg.isVersionAtLeast('6.2')) tg.showConfirm(`Delete “${col.name}”? Its titles stay in your library.`, (y) => { if (y) go(); });
          else if (window.confirm(`Delete “${col.name}”? Its titles stay in your library.`)) go();
        } }) : null,
        h('p', { class: 'foot', text: 'Collections are kept by VN Library on your PC. If the same collection was changed on the PC in the meantime, your phone edit isn’t applied and you’re told so.' })];
      show(col ? 'Edit collection' : 'New collection', kids, back);
    }
    // picking titles to add
    async function pick(from) {
      const have = new Set(list.map(key));
      const add = (x) => { if (!have.has(key(x))) { list.push(x); have.add(key(x)); V().tap(); } };
      const grid = h('div', { class: 'col-pick' });
      const fillGrid = (cands) => V().fill(grid, cands.length ? cands.map((x) => {
        const b = h('button', { type: 'button', class: 'col-pick-item' + (have.has(key(x)) ? ' on' : ''), 'aria-pressed': String(have.has(key(x))), onclick: () => {
          if (have.has(key(x))) { list = list.filter((y) => key(y) !== key(x)); have.delete(key(x)); b.classList.remove('on'); b.setAttribute('aria-pressed', 'false'); }
          else { add(x); b.classList.add('on'); b.setAttribute('aria-pressed', 'true'); }
        } }, x.cover ? h('img', { src: x.cover, alt: '', loading: 'lazy', referrerpolicy: 'no-referrer' }) : h('div', { class: 'col-cover ph', text: x.title }), h('span', { text: x.title }));
        return b;
      }) : h('p', { class: 'muted-line', text: 'Nothing here.' }));
      const kids = [];
      if (from === 'library') fillGrid(lib.items.filter((i) => (i.shelf || 'vn') === shelf).map((i) => ({ libId: i.id, title: i.title, cover: i.cover })));
      else if (from === 'want') {
        V().fill(grid, h('p', { class: 'muted-line', text: 'Loading…' }));
        try {
          const w = await V().api(shelf === 'games' ? 'games/want' : 'want');
          // a saved title that is already a Library card is added as that card
          fillGrid((w.items || []).map((i) => { const card = lib.items.find((x) => (shelf === 'games' ? x.gameId === i.id : x.vnId === i.id)); return card ? { libId: card.id, title: card.title, cover: card.cover } : { title: i.title, cover: i.cover, [shelf === 'games' ? 'gameId' : 'vnId']: i.id }; }));
        } catch (e) { V().fill(grid, h('p', { class: 'fr-err', text: e.message })); }
      } else {
        const q = h('input', { type: 'search', class: 'fr-input', placeholder: shelf === 'games' ? 'Search games' : 'Search VNDB', 'aria-label': 'Search' });
        kids.push(h('form', { class: 'fr-form', onsubmit: async (e) => {
          e.preventDefault(); q.blur(); V().fill(grid, h('p', { class: 'muted-line', text: 'Searching…' }));
          try { const r = await V().api((shelf === 'games' ? 'games/search?q=' : 'search?q=') + encodeURIComponent(q.value)); fillGrid((r.results || []).map((x) => ({ title: x.title, cover: x.cover, [shelf === 'games' ? 'gameId' : 'vnId']: x.id }))); }
          catch (er) { V().fill(grid, h('p', { class: 'fr-err', text: er.message })); }
        } }, q, h('button', { type: 'submit', class: 'btn small', text: 'Search' })));
        setTimeout(() => q.focus(), 50);
      }
      kids.push(grid);
      show(from === 'library' ? 'Add from Library' : from === 'want' ? (shelf === 'games' ? 'Add from Want to play' : 'Add from Want to read') : 'Add from Search', kids, () => draw());
    }
    draw();
  }

  // ---------------------------------------------------------------- Share selection
  function toggle(item) {
    const i = C.picked.findIndex((x) => x.id === item.id);
    if (i >= 0) C.picked.splice(i, 1); else C.picked.push(item);
    return i < 0;
  }
  function picked(id) { return C.picked.some((x) => x.id === id); }
  function selectionBar(shelf, rerender) {
    const { h } = V();
    if (!C.selecting) return null;
    return h('div', { class: 'col-selbar' }, h('span', { text: C.picked.length ? `${C.picked.length} selected` : 'Tap titles to select' }),
      h('button', { type: 'button', class: 'btn small', text: 'Share selection', disabled: !C.picked.length || null, onclick: () => shareSelection(shelf, rerender) }));
  }
  function shareSelection(shelf, rerender) {
    const { h, api, toast, haptic } = V();
    const items = C.picked.map((i) => ({ libId: i.id }));
    let days = 7;
    const choice = h('div', { class: 'col-days', role: 'radiogroup', 'aria-label': 'Link expires' }, [[1, '1 day'], [7, '7 days'], [30, '30 days'], [0, 'Never']].map(([d, t]) => h('button', {
      type: 'button', class: 'chip-btn' + (d === days ? ' on' : ''), role: 'radio', 'aria-checked': String(d === days), text: t,
      onclick: (e) => { days = d; choice.querySelectorAll('.chip-btn').forEach((b) => { b.classList.remove('on'); b.setAttribute('aria-checked', 'false'); }); e.target.classList.add('on'); e.target.setAttribute('aria-checked', 'true'); } })));
    show('Share selection', [h('p', { class: 'share-what', text: `${C.picked.length} title${C.picked.length === 1 ? '' : 's'}, in this order:` }),
      h('div', { class: 'fr-list' }, C.picked.map((i) => h('div', { class: 'fr-row' }, h('div', { class: 'who' }, h('div', { class: 'who-n', text: i.title }))))),
      h('h3', { class: 'fr-sec', text: 'The link works for' }), choice,
      h('div', { class: 'actions' }, h('button', { type: 'button', class: 'btn primary', text: 'Make the link', onclick: async () => {
        try {
          const r = await api('shares', { method: 'POST', body: { kind: 'selection', shelf, items, days: days || null } });
          haptic('success'); C.selecting = false; C.picked = [];
          root.hidden = true;
          if (window.VNLSocial && window.VNLSocial.showShare) window.VNLSocial.showShare(r, `${r.count} titles · a one-off selection${r.expiresUtc ? ` · expires ${new Date(r.expiresUtc).toLocaleDateString(undefined, { day: 'numeric', month: 'short' })}` : ''}`);
          rerender();
        } catch (e) { toast(e.message); }
      } })),
      h('p', { class: 'foot', text: 'A snapshot of public catalog details (title, cover, year): no notes, statuses, play time, files or devices. Turning the link off (or its expiry) doesn’t take back what someone already saved or imported. It isn’t a collection on your PC.' })],
      () => { root.hidden = true; });
  }

  function boot() { flush().then(() => loadOps()); window.addEventListener('online', () => flush()); }

  window.VNLCol = { tools, merged, notices, edit, loadOps, flush, selectionBar, toggle, picked, selecting: () => C.selecting, isOpen, close, boot };
})();
