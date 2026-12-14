/* v1.57 VN Library Mini App: Library (what your PC shared) and Account (pair a PC; the owner's invitations). Plain JS, text only. */
(() => {
  'use strict';
  const V = () => window.VNL;
  const L = { lib: null, filter: '', col: '', loading: false, me: null, pairing: null, pairTimer: 0, invite: null, admin: null, shelf: 'vn', photo: undefined };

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
      if (window.VNLCol) await window.VNLCol.loadOps(); // v1.60 phone edits waiting for the PC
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
    // v1.60 the PC's collections plus phone edits it hasn't applied yet (empty manual collections too: they can be filled here)
    const XC = window.VNLCol;
    const cols = XC ? XC.merged(lib, shelf).filter((c) => c.ids.length || !c.smart) : (lib.collections || []).filter((c) => (c.shelf || 'vn') === shelf && c.ids.length);
    const rerender = () => renderLibrary(shelf);
    if (L.col && !cols.some((c) => c.id === L.col)) L.col = '';
    const inCol = L.col ? new Set((cols.find((c) => c.id === L.col) || { ids: [] }).ids) : null;
    const q = L.filter.trim().toLowerCase();
    const shown = items.filter((i) => (!inCol || inCol.has(i.id)) && (!q || i.title.toLowerCase().includes(q)));
    $('lib-sub').textContent = `${items.length} ${items.length === 1 ? 'title' : 'titles'} · synced from your PC ${ago(lib.receivedUtc)}`;
    const search = h('input', { type: 'search', class: 'lib-filter', placeholder: 'Filter titles…', value: L.filter, 'aria-label': 'Filter titles', maxlength: '80' });
    search.addEventListener('input', () => { L.filter = search.value; drawGrid(); });
    const chips = cols.length ? h('div', { class: 'lib-chips', role: 'tablist', 'aria-label': 'Collections' },
      [{ id: '', name: 'All' }, ...cols].map((c) => h('button', {
        type: 'button', class: 'chip-btn' + (L.col === c.id ? ' on' : '') + (c.waiting ? ' waiting' : ''), 'aria-selected': String(L.col === c.id),
        text: c.waiting === 'delete' ? `${c.name} · deleting` : c.waiting ? `${c.name} · waiting for PC` : c.name,
        onclick: () => { L.col = c.id; renderLibrary(shelf); },
      }))) : null;
    const grid = h('div', { class: 'lib-grid' });
    function drawGrid() {
      const qq = L.filter.trim().toLowerCase();
      const list = items.filter((i) => (!inCol || inCol.has(i.id)) && (!qq || i.title.toLowerCase().includes(qq)));
      fill(grid, list.length ? list.map(card) : h('p', { class: 'foot', text: 'No titles match.' }));
    }
    function card(i) {
      const meta = [i.notInstalled ? 'Not installed' : null, i.status, fmtPlay(i.playMinutes)].filter(Boolean).join(' · ') || (i.year ? String(i.year) : '');
      // v1.58 a cover that can't load (a guessed store address, an expired link) becomes the same clean title tile as a missing one
      const ph = () => h('div', { class: 'lib-ph' }, h('span', { text: i.title }), i.coverHidden ? h('small', { text: 'Cover hidden' }) : null);
      let img;
      if (i.cover) {
        img = h('img', { src: i.cover, alt: '', loading: 'lazy', referrerpolicy: 'no-referrer', decoding: 'async' });
        img.addEventListener('load', () => img.classList.add('ok'));
        img.addEventListener('error', () => { const box = img.parentNode; img.remove(); if (box) box.prepend(ph()); });
      } else img = ph();
      // v1.58.1 every tile opens Details at once (a title without a VNDB id too); Game Shelf titles with a catalog id keep their game page
      const open = () => {
        if (i.shelf === 'games' && i.gameId && V().gOpenDetails) { V().go('search'); V().gOpenDetails(i.gameId, 'search', { id: i.gameId, title: i.title, cover: i.cover }); }
        else V().openLibDetails(i);
      };
      if (XC && XC.selecting()) { // v1.60 Share selection: a tap picks the title (in the order picked)
        const on = XC.picked(i.id);
        const b = h('button', { type: 'button', class: 'lib-card pick' + (on ? ' on' : ''), 'aria-pressed': String(on), 'aria-label': i.title,
          onclick: () => { XC.toggle(i); rerender(); } },
          h('div', { class: 'lib-cover' }, img, h('span', { class: 'lib-check', 'aria-hidden': 'true', text: on ? '✓' : '' })),
          h('div', { class: 'lib-t', text: i.title }));
        return b;
      }
      return h('button', { type: 'button', class: 'lib-card', onclick: open, 'aria-label': i.title },
        h('div', { class: 'lib-cover' }, img, i.favorite ? h('span', { class: 'lib-fav', text: '★', 'aria-label': 'Favourite' }) : null),
        h('div', { class: 'lib-t', text: i.title }), meta ? h('div', { class: 'lib-m', text: meta }) : null);
    }
    const colNow = L.col ? cols.find((c) => c.id === L.col) : null; // v1.59 share the shown collection (a snapshot)
    const shareCol = colNow && window.VNLSocial ? h('button', { type: 'button', class: 'btn quiet small', text: `Share “${colNow.name}”`, onclick: () => window.VNLSocial.shareCollection(colNow) }) : null;
    const colTools = XC ? h('div', { class: 'col-tools' }, XC.tools(shelf, lib, colNow, rerender)) : null;
    fill($('lib-body'), ...(XC ? XC.notices(shelf, lib) : []), h('div', { class: 'lib-tools' }, search, chips, colTools, (XC && XC.selecting()) ? null : shareCol), XC ? XC.selectionBar(shelf, rerender) : null, grid,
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
      watchActivity();
    } catch (e) {
      fill($('acct-body'), errorBox(e.message, loadAccount));
    }
  }

  // v1.60 while Account is on screen, Your PCs follows what each PC is running (every 30 s; redrawn only when that changed)
  const actSig = (me) => JSON.stringify([(me.devices || []).map((d) => [d.id, d.activity, d.playing && d.playing.title]), me.mainPc && [me.mainPc.activity, me.mainPc.playing && me.mainPc.playing.title]]);
  function watchActivity() {
    if (L.actTimer) return;
    L.actTimer = setInterval(async () => {
      const body = V().$('acct-body');
      if (!body || !body.offsetParent || document.hidden || L.pairing || !L.me) return;
      try { const me = await V().api('me'); if (actSig(me) !== actSig(L.me)) { L.me = me; renderAccount(); } } catch (_) { }
    }, 30000);
  }

  function copy(text, what) {
    const done = () => V().toast(`${what} copied`);
    try {
      if (navigator.clipboard && navigator.clipboard.writeText) { navigator.clipboard.writeText(text).then(done, () => prompt(what, text)); return; }
    } catch (_) { }
    prompt(what, text);
  }

  async function copyCode(text, btn) {
    const label = btn.querySelector('.pair-copied');
    let ok = false;
    try { if (navigator.clipboard && navigator.clipboard.writeText) { await navigator.clipboard.writeText(text); ok = true; } } catch (_) { ok = false; }
    if (!ok) {
      // older Telegram clients: a selected hidden field and the legacy copy command
      try { const t = document.createElement('textarea'); t.value = text; t.setAttribute('readonly', ''); t.style.position = 'fixed'; t.style.opacity = '0'; document.body.append(t); t.select(); ok = document.execCommand('copy'); t.remove(); } catch (_) { ok = false; }
    }
    if (ok) { L.copied = text; if (label) label.textContent = 'Copied'; btn.classList.add('copied'); V().haptic('success'); V().toast('Pairing code copied'); }
    else { L.copyFail = text; if (label) label.textContent = 'Couldn\'t copy · select the code'; V().toast('Copying isn\'t allowed here. Select the code and copy it.'); }
  }

  function section(title, ...kids) {
    const { h } = V();
    return h('section', { class: 'acct-sec' }, h('h2', { text: title }), kids);
  }

  /** v1.58 the Telegram user (name, photo) when the client shares it; the account's name otherwise. */
  function tgUser() {
    try { const u = V().tg && V().tg.initDataUnsafe && V().tg.initDataUnsafe.user; return u || null; } catch (_) { return null; }
  }

  /** v1.58.1 the photo: Telegram's photo_url when the client sends one (only attachment-menu launches do), else the service asks the
   *  bot for this user's profile photo (/app/api/avatar; the bot token never reaches the phone). Initials stay underneath until it loads. */
  function photoUrl() {
    const u = tgUser();
    if (u && typeof u.photo_url === 'string' && /^https:\/\//.test(u.photo_url)) return u.photo_url;
    return L.photo || null;
  }

  function loadPhoto() {
    if (L.photo !== undefined || photoUrl()) return;
    L.photo = null; // asked once per session
    V().api('avatar').then((r) => {
      if (!r || !r.url || !/^\/app\/avatar\/[0-9a-f]{32}\.jpg$/.test(r.url)) return;
      L.photo = r.url;
      const box = document.querySelector('#acct-body .acct-avatar');
      if (box && !box.querySelector('img')) addPhoto(box, r.url);
    }, () => { });
  }

  function addPhoto(box, src) {
    const im = V().h('img', { src, alt: '', referrerpolicy: 'no-referrer' });
    im.addEventListener('load', () => box.classList.add('has-photo'));
    im.addEventListener('error', () => { im.remove(); box.classList.remove('has-photo'); });
    box.append(im);
  }

  function avatar(name) {
    const { h } = V();
    const letters = String(name || '?').split(/\s+/).filter(Boolean).slice(0, 2).map((w) => w[0].toUpperCase()).join('') || '?';
    const box = h('div', { class: 'acct-avatar', 'aria-hidden': 'true' }, h('span', { text: letters }));
    const src = photoUrl();
    if (src) addPhoto(box, src); else loadPhoto();
    return box;
  }

  /** v1.58 compact numbers from the library the PC already shared (nothing new is asked of the PC); v1.58.1 for the shelf chosen at
   *  the top (VN Library / Game Shelf), like the Library page. */
  function stats() {
    const lib = L.lib;
    if (!lib || !lib.synced) return null;
    const games = L.shelf === 'games';
    const items = lib.items.filter((i) => (i.shelf || 'vn') === (games ? 'games' : 'vn'));
    const n = items.length, min = items.reduce((s, i) => s + (i.playMinutes || 0), 0);
    const count = games ? `${n} game${n === 1 ? '' : 's'}` : `${n} visual novel${n === 1 ? '' : 's'}`;
    return [count, min >= 60 ? `${Math.round(min / 60)} h played` : min > 0 ? `${min} min played` : 'Not played yet'].join(' · ');
  }

  /** v1.58.1 "Owner", plus the account's own name only when it says something else ("Owner · Owner" before). */
  function roleLine(me, display) {
    const role = me.owner ? 'Owner' : 'Member';
    const n = String(me.name || '').trim();
    const generic = !n || /^(owner|member|friend)$/i.test(n) || n.toLowerCase() === role.toLowerCase() || n === display;
    return generic ? role : `${role} · ${n}`;
  }

  function renderAccount() {
    const { h, fill, $, ago } = V();
    const me = L.me;
    const u = tgUser();
    const display = (u && [u.first_name, u.last_name].filter(Boolean).join(' ')) || me.name;
    $('acct-sub').textContent = me.owner ? 'Owner of this VN Library' : 'Invited member';
    if (!L.lib) { V().api('library').then((lib) => { L.lib = lib; if (document.body.contains($('acct-body'))) renderAccount(); }, () => { }); }
    const kids = [];
    const devs = me.devices || [];
    // the owner's main PC uses the service's connection code (not a paired device): its shared library shows that it is connected
    const paired = devs.length > 0 || !!me.librarySynced;
    const st = stats();
    kids.push(h('section', { class: 'acct-head' }, avatar(display),
      h('div', { class: 'acct-who' }, h('div', { class: 'acct-name', text: display }),
        h('div', { class: 'acct-role', text: roleLine(me, display) }),
        st ? h('div', { class: 'acct-stats', 'data-shelf': L.shelf, text: st }) : null)));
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
      // v1.58 tap the code itself to copy it ("Copied" only after the clipboard accepted it)
      const codeBtn = h('button', { type: 'button', class: 'pair-code', 'aria-label': `Pairing code ${p.display.split('').join(' ')}. Tap to copy` }, h('span', { text: p.display }),
        h('small', { class: 'pair-copied', text: L.copied === p.display ? 'Copied' : L.copyFail === p.display ? 'Couldn\'t copy · select the code' : 'Tap to copy' }));
      if (L.copied === p.display) codeBtn.classList.add('copied');
      codeBtn.addEventListener('click', () => copyCode(p.display, codeBtn));
      fill(pairBox,
        codeBtn,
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
    // v1.58 paired: the PCs and their last sync first, a smaller "Add another PC"; not paired: connecting a PC is the main action
    // v1.60 the game the launcher on that PC is tracking as running right now (poster + title); nothing when idle, stale or unknown
    const nowCard = (d) => {
      const p = d && d.playing;
      if (!p) return null;
      return h('button', { type: 'button', class: 'pc-now', 'aria-label': `Running now: ${p.title}`, onclick: () => { if (window.VNLSocial && window.VNLSocial.openTitle) window.VNLSocial.openTitle(p, () => window.VNLSocial.close()); } },
        p.cover ? h('img', { class: 'pc-now-cover', src: p.cover, alt: '', loading: 'lazy', referrerpolicy: 'no-referrer' }) : h('div', { class: 'pc-now-cover ph', 'aria-hidden': 'true', text: (p.title || '?').slice(0, 1) }),
        h('div', { class: 'pc-now-txt' }, h('div', { class: 'pc-now-k', text: p.shelf === 'games' ? 'Playing now' : 'Reading now' }), h('div', { class: 'pc-now-t', text: p.title })));
    };
    const pcRows = devs.map((d) => h('div', { class: 'pc-item' }, h('div', { class: 'row pc-row' },
      h('div', { class: 'pc-dot ok', 'aria-hidden': 'true' }),
      h('div', { class: 'txt' }, h('div', { class: 't', text: d.device || 'PC' }),
        h('div', { class: 'm', text: `Paired${d.lastUsedUtc ? ` · last sync ${ago(d.lastUsedUtc)}` : ` ${ago(d.createdUtc)} · not synced yet`}` })),
      h('button', { type: 'button', class: 'btn quiet small', text: 'Remove', onclick: () => confirmThen(`Remove “${d.device}”? That PC stops syncing until it is paired again.`, async () => { await V().api(`devices/${d.id}/revoke`, { method: 'POST', body: {} }); loadAccount(); }) })),
      nowCard(d)));
    if (me.librarySynced && (!devs.length || (me.mainPc && me.mainPc.activity !== 'unknown'))) pcRows.push(h('div', { class: 'pc-item' }, h('div', { class: 'row pc-row' }, h('div', { class: 'pc-dot ok', 'aria-hidden': 'true' }),
      h('div', { class: 'txt' }, h('div', { class: 't', text: 'Main PC' }), h('div', { class: 'm', text: `Connected with the service code · last shared ${ago(me.libraryReceivedUtc)}` }))),
      nowCard(me.mainPc)));
    if (paired) {
      kids.push(section('Your PCs', h('div', { class: 'list' }, pcRows),
        me.librarySynced ? h('p', { class: 'muted small', text: `Library shared ${ago(me.libraryReceivedUtc)}.` }) : null));
      const addBox = h('div', { class: 'add-pc' });
      const open = () => { fill(addBox, h('h2', { text: 'Add another PC' }), pairBox); };
      if (L.pairing) open();
      else fill(addBox, h('button', { type: 'button', class: 'btn quiet add-pc-btn', text: '＋ Add another PC', onclick: () => { open(); } }));
      kids.push(h('section', { class: 'acct-sec compact' }, addBox));
    } else {
      kids.push(section('Connect a PC', pairBox));
    }
    if (me.owner) kids.push(ownerSection());
    const social = h('div', { class: 'social-sec' }); // v1.59 Friends, privacy, shared links
    kids.push(social);
    fill($('acct-body'), kids);
    if (window.VNLSocial) window.VNLSocial.accountSections().then((n) => fill(social, n), () => { });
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
    reloadAccount: () => loadAccount(), // v1.59
    show(tab, shelf) {
      if (tab === 'library') { if (L.lib) renderLibrary(shelf); loadLibrary(shelf); }
      if (tab === 'account') { L.shelf = shelf === 'games' ? 'games' : 'vn'; if (L.me) renderAccount(); loadAccount(); } // v1.58.1 the stats follow the shelf
    },
  };
})();
