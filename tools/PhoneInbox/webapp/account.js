/* v1.57 VN Library Mini App: Library (what your PC shared) and Account (pair a PC; the owner's invitations). Plain JS, text only. */
(() => {
  'use strict';
  const V = () => window.VNL;
  const L = { lib: null, filter: '', col: '', loading: false, me: null, pairing: null, pairTimer: 0, invite: null, admin: null };

  function fmtPlay(min) {
    if (!min) return null;
    if (min < 60) return `${min} min`;
    const hrs = Math.floor(min / 60), m = min % 60;
    return m ? `${hrs} h ${m} min` : `${hrs} h`;
  }

  // ---------------------------------------------------------------- Library
  async function loadLibrary(shelf) {
    const { api, fill, $, skeletonRows, errorBox } = V();
    if (!L.lib) fill($('lib-body'), skeletonRows(6));
    try {
      L.lib = await api('library');
      renderLibrary(shelf);
    } catch (e) {
      if (!L.lib) fill($('lib-body'), errorBox(e.message, () => loadLibrary(shelf)));
    }
  }

  function renderLibrary(shelf) {
    const { h, fill, $, ago } = V();
    const lib = L.lib;
    $('lib-title').textContent = shelf === 'games' ? 'Game Shelf' : 'Library';
    if (!lib || !lib.synced) {
      $('lib-sub').textContent = '';
      fill($('lib-body'), h('div', { class: 'hint' }, h('h2', { text: 'Not shared yet' }),
        h('p', { text: 'Your library appears here after VN Library 1.57 or newer syncs on your PC with Add from phone connected.' }),
        h('p', { text: 'Connect a PC under Account (the person icon at the top).' })));
      return;
    }
    const items = lib.items.filter((i) => (i.shelf || 'vn') === shelf);
    const cols = (lib.collections || []).filter((c) => (c.shelf || 'vn') === shelf && c.ids.length);
    if (L.col && !cols.some((c) => c.id === L.col)) L.col = '';
    const inCol = L.col ? new Set((cols.find((c) => c.id === L.col) || { ids: [] }).ids) : null;
    const q = L.filter.trim().toLowerCase();
    const shown = items.filter((i) => (!inCol || inCol.has(i.id)) && (!q || i.title.toLowerCase().includes(q)));
    $('lib-sub').textContent = `${items.length} ${items.length === 1 ? 'title' : 'titles'} · synced from your PC ${ago(lib.receivedUtc)}`;
    const search = h('input', { type: 'search', class: 'lib-filter', placeholder: 'Filter titles…', value: L.filter, 'aria-label': 'Filter titles', maxlength: '80' });
    search.addEventListener('input', () => { L.filter = search.value; drawGrid(); });
    const chips = cols.length ? h('div', { class: 'lib-chips', role: 'tablist', 'aria-label': 'Collections' },
      [{ id: '', name: 'All' }, ...cols].map((c) => h('button', {
        type: 'button', class: 'chip-btn' + (L.col === c.id ? ' on' : ''), 'aria-selected': String(L.col === c.id), text: c.name,
        onclick: () => { L.col = c.id; renderLibrary(shelf); },
      }))) : null;
    const grid = h('div', { class: 'lib-grid' });
    function drawGrid() {
      const qq = L.filter.trim().toLowerCase();
      const list = items.filter((i) => (!inCol || inCol.has(i.id)) && (!qq || i.title.toLowerCase().includes(qq)));
      fill(grid, list.length ? list.map(card) : h('p', { class: 'foot', text: 'No titles match.' }));
    }
    function card(i) {
      const meta = [i.status, fmtPlay(i.playMinutes)].filter(Boolean).join(' · ') || (i.year ? String(i.year) : '');
      const img = i.cover ? h('img', { src: i.cover, alt: '', loading: 'lazy', referrerpolicy: 'no-referrer' })
        : h('div', { class: 'lib-ph', text: i.coverHidden ? 'Cover hidden' : i.title });
      const open = () => {
        if (i.shelf !== 'games' && i.vnId) V().openDetails(i.vnId, 'library', { id: i.vnId, title: i.title, cover: i.cover });
        else if (i.shelf === 'games' && i.gameId && V().gOpenDetails) { V().go('search'); V().gOpenDetails(i.gameId, 'search', { id: i.gameId, title: i.title, cover: i.cover }); }
      };
      return h('button', { type: 'button', class: 'lib-card', onclick: open, 'aria-label': i.title },
        h('div', { class: 'lib-cover' }, img, i.favorite ? h('span', { class: 'lib-fav', text: '★', 'aria-label': 'Favourite' }) : null),
        h('div', { class: 'lib-t', text: i.title }), meta ? h('div', { class: 'lib-m', text: meta }) : null);
    }
    fill($('lib-body'), h('div', { class: 'lib-tools' }, search, chips), grid,
      h('p', { class: 'foot', text: 'Titles, statuses and play time as VN Library on your PC shared them. Files, paths and saves stay on the PC.' }));
    drawGrid();
    void shown;
  }

  // ---------------------------------------------------------------- Account
  async function loadAccount() {
    const { api, fill, $, skeletonRows, errorBox } = V();
    if (!L.me) fill($('acct-body'), skeletonRows(3));
    try {
      L.me = await api('me');
      if (L.me.owner) { try { L.admin = await api('invites'); } catch (_) { L.admin = null; } }
      renderAccount();
    } catch (e) {
      fill($('acct-body'), errorBox(e.message, loadAccount));
    }
  }

  function copy(text, what) {
    const done = () => V().toast(`${what} copied`);
    try {
      if (navigator.clipboard && navigator.clipboard.writeText) { navigator.clipboard.writeText(text).then(done, () => prompt(what, text)); return; }
    } catch (_) { }
    prompt(what, text);
  }

  function section(title, ...kids) {
    const { h } = V();
    return h('section', { class: 'acct-sec' }, h('h2', { text: title }), kids);
  }

  function renderAccount() {
    const { h, fill, $, ago } = V();
    const me = L.me;
    $('acct-sub').textContent = `${me.name} · ${me.owner ? 'owner' : 'invited'}`;
    const kids = [];
    // pairing a PC
    const pairBox = h('div', { class: 'pair' });
    function drawPair() {
      const p = L.pairing;
      if (!p) {
        fill(pairBox, h('p', { text: 'Link VN Library on your Windows PC to this account. Titles you add here then go to that PC (it picks them up the next time it syncs, even if it was off).' }),
          h('button', { type: 'button', class: 'btn primary', text: 'Make a pairing code', onclick: makeCode }));
        return;
      }
      const left = Math.max(0, Math.round((Date.parse(p.expiresUtc) - Date.now()) / 1000));
      if (!left) { L.pairing = null; drawPair(); return; }
      fill(pairBox,
        h('div', { class: 'pair-code', text: p.display, 'aria-label': `Pairing code ${p.display.split('').join(' ')}` }),
        h('p', { class: 'pair-exp', text: `Works once · expires in ${Math.floor(left / 60)}:${String(left % 60).padStart(2, '0')}` }),
        h('ol', { class: 'pair-steps' },
          h('li', { text: 'On your PC open VN Library, then TV Mode › Settings › Add from phone.' }),
          h('li', { text: 'Choose Pair with code and type the code above' + (p.url ? ` (service address ${p.url.replace(/^https:\/\//, '')}, if it asks).` : '.') }),
          p.bundle ? h('li', { text: 'Or copy the full code below and use Paste connection code on the PC.' }) : null),
        p.bundle ? h('button', { type: 'button', class: 'btn quiet', text: 'Copy full code for the PC', onclick: () => copy(p.bundle, 'Pairing code') }) : null,
        h('button', { type: 'button', class: 'btn quiet', text: 'New code', onclick: makeCode }));
    }
    async function makeCode() {
      try {
        V().tap();
        L.pairing = await V().api('pairing', { method: 'POST', body: {} });
        drawPair();
        clearInterval(L.pairTimer);
        L.pairTimer = setInterval(() => { if (!document.body.contains(pairBox)) { clearInterval(L.pairTimer); return; } drawPair(); if (!L.pairing) { clearInterval(L.pairTimer); loadAccount(); } }, 1000);
      } catch (e) { V().toast(e.message); }
    }
    drawPair();
    kids.push(section('Connect a PC', pairBox));
    // paired PCs
    const devs = me.devices || [];
    kids.push(section('Your PCs', devs.length ? h('div', { class: 'list' }, devs.map((d) => h('div', { class: 'row' },
      h('div', { class: 'txt' }, h('div', { class: 't', text: d.device || 'PC' }), h('div', { class: 'm', text: `Paired ${ago(d.createdUtc)}${d.lastUsedUtc ? ` · last sync ${ago(d.lastUsedUtc)}` : ''}` })),
      h('button', { type: 'button', class: 'btn quiet small', text: 'Remove', onclick: () => confirmThen(`Remove “${d.device}”? That PC stops syncing until it is paired again.`, async () => { await V().api(`devices/${d.id}/revoke`, { method: 'POST', body: {} }); loadAccount(); }) })))) :
      h('p', { class: 'muted', text: me.owner ? 'Your main PC uses the connection code from the service setup (not listed here). PCs paired with a code appear here.' : 'No PC paired yet.' })));
    kids.push(section('Library', h('p', { class: 'muted', text: me.librarySynced ? `Shared by your PC ${ago(me.libraryReceivedUtc)}.` : 'Not shared by a PC yet.' })));
    if (me.owner) kids.push(ownerSection());
    fill($('acct-body'), kids);
  }

  function confirmThen(text, run) {
    const tg = V().tg;
    const go = async () => { try { await run(); } catch (e) { V().toast(e.message); } };
    try { if (tg && tg.showConfirm && tg.isVersionAtLeast && tg.isVersionAtLeast('6.2')) { tg.showConfirm(text, (ok) => { if (ok) go(); }); return; } } catch (_) { }
    if (window.confirm(text)) go();
  }

  function ownerSection() {
    const { h, ago } = V();
    const box = h('div', {});
    const inv = L.invite;
    const out = [h('p', { text: 'A friend opens the invitation link in Telegram and gets a VN Library of their own (their titles, their PC). The link works once and expires; you can cancel it until it is used.' })];
    if (inv) {
      out.push(h('div', { class: 'invite' },
        h('div', { class: 'invite-link', text: inv.link || inv.code }),
        h('p', { class: 'pair-exp', text: `Single use · expires ${new Date(inv.expiresUtc).toLocaleString(undefined, { day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit' })}` }),
        inv.link ? h('button', { type: 'button', class: 'btn primary', text: 'Share in Telegram', onclick: () => share(inv.link) }) : null,
        h('button', { type: 'button', class: 'btn quiet', text: 'Copy link', onclick: () => copy(inv.link || inv.code, 'Invitation link') })));
    } else {
      out.push(h('button', { type: 'button', class: 'btn primary', text: 'Create invitation', onclick: createInvite }));
    }
    const a = L.admin;
    if (a && a.invites && a.invites.length) {
      out.push(h('h3', { text: 'Invitations' }), h('div', { class: 'list' }, a.invites.slice(0, 12).map((i) => h('div', { class: 'row' },
        h('div', { class: 'txt' }, h('div', { class: 't', text: `#${i.id} · ${({ open: 'Waiting', used: 'Used', expired: 'Expired', revoked: 'Cancelled' })[i.state]}` }),
          h('div', { class: 'm', text: i.state === 'used' ? `Accepted by ${i.usedBy || 'a friend'} ${ago(i.usedUtc)}` : `Created ${ago(i.createdUtc)}` })),
        i.state === 'open' ? h('button', { type: 'button', class: 'btn quiet small', text: 'Cancel', onclick: async () => { await V().api(`invites/${i.id}/revoke`, { method: 'POST', body: {} }); if (L.invite && L.invite.id === i.id) L.invite = null; loadAccount(); } }) : null))));
    }
    if (a && a.members && a.members.length > 1) {
      out.push(h('h3', { text: 'People' }), h('div', { class: 'list' }, a.members.map((m) => h('div', { class: 'row' },
        h('div', { class: 't txt', text: `${m.name}${m.role === 'owner' ? ' (you)' : ''}${m.disabled ? ' · access removed' : ''}` }),
        m.role !== 'owner' && !m.disabled ? h('button', { type: 'button', class: 'btn quiet small', text: 'Remove access', onclick: () => confirmThen(`Remove ${m.name}'s access? Their data stays on the service; their PCs stop syncing.`, async () => { await V().api(`members/${m.id}/disable`, { method: 'POST', body: {} }); loadAccount(); }) }) : null))));
    }
    box.append(...out.filter(Boolean));
    return section('Invite a friend', box);
  }

  async function createInvite() {
    try { V().tap(); L.invite = await V().api('invites', { method: 'POST', body: {} }); V().haptic('success'); loadAccount(); }
    catch (e) { V().toast(e.message); }
  }

  function share(link) {
    const tg = V().tg;
    const url = 'https://t.me/share/url?url=' + encodeURIComponent(link) + '&text=' + encodeURIComponent('Join my VN Library (your own list and PC sync)');
    try { if (tg && tg.openTelegramLink) { tg.openTelegramLink(url); return; } } catch (_) { }
    V().openLink(url);
  }

  window.VNLX = {
    show(tab, shelf) {
      if (tab === 'library') { if (L.lib) renderLibrary(shelf); loadLibrary(shelf); }
      if (tab === 'account') loadAccount();
    },
  };
})();
