/* v1.59 VN Library Mini App: sharing (a title or a collection as a link), opening someone's share, friends and profile privacy.
   Plain JS, text only (never innerHTML); uses the helpers app.js puts on window.VNL. */
(() => {
  'use strict';
  const V = () => window.VNL;
  const PENDING = 'vnl.pendingLink';
  let root = null, body = null, title = null, backFn = null;

  function panel() {
    if (root) return;
    const { h } = V();
    title = h('h1', { text: '' });
    body = h('div', { class: 'social-body' });
    root = h('section', { class: 'social', id: 'social', role: 'dialog', 'aria-modal': 'true', hidden: true },
      h('div', { class: 'social-head' },
        h('button', { type: 'button', class: 'back', 'aria-label': 'Back', onclick: () => close() }, '← Back'), title),
      h('div', { class: 'scroll' }, body));
    document.body.append(root);
    document.addEventListener('keydown', (e) => { if (e.key === 'Escape' && !root.hidden) { e.stopPropagation(); close(); } }, true);
  }

  function show(t, kids, onBack) {
    panel();
    const { fill } = V();
    title.textContent = t;
    fill(body, kids);
    backFn = onBack || null;
    root.hidden = false;
    try { const tg = V().tg; if (tg && tg.BackButton) tg.BackButton.show(); } catch (_) { }
  }

  function close() {
    if (!root || root.hidden) return;
    if (backFn) { const b = backFn; backFn = null; b(); return; }
    root.hidden = true;
  }

  function busy(t) { const { h } = V(); return h('p', { class: 'muted-line', text: t || 'Loading…' }); }

  function telegramShare(link, text) {
    const { tg, openLink } = V();
    const url = 'https://t.me/share/url?url=' + encodeURIComponent(link) + (text ? '&text=' + encodeURIComponent(text) : '');
    try { if (tg && tg.openTelegramLink) { tg.openTelegramLink(url); return; } } catch (_) { }
    openLink(url);
  }

  async function copy(text) {
    try { await navigator.clipboard.writeText(text); V().toast('Link copied.'); return true; } catch (_) { V().toast('Copy didn’t work here; hold the link to copy it.'); return false; }
  }

  // ---------------------------------------------------------------- creating a share (Library title, collection)

  async function create(bodyReq, what) {
    const { api, h, toast, haptic } = V();
    show('Share', [busy('Making a link…')]);
    let r;
    try { r = await api('shares', { method: 'POST', body: bodyReq }); } catch (e) { show('Share', [h('p', { class: 'lib-err', text: e.message })]); return; }
    haptic('success');
    showShare(r, what);
  }

  /** v1.60 the link sheet for a share that was just made (also Share selection). */
  function showShare(r, what) {
    const { api, h, toast } = V();
    const link = r.link || r.appLink || r.webLink;
    const text = r.kind === 'collection' ? `My VN Library collection “${r.title}” (${r.count} titles)` : r.kind === 'selection' ? `${r.count} titles from my VN Library` : `“${r.title}” — from my VN Library`;
    const friends = (r.friends || []);
    show('Share', [
      h('p', { class: 'share-what', text: what }),
      h('div', { class: 'invite' }, h('div', { class: 'invite-link', text: link })),
      h('div', { class: 'actions' },
        h('button', { type: 'button', class: 'btn', text: 'Send in Telegram…', onclick: () => telegramShare(link, text) }),
        h('button', { type: 'button', class: 'btn quiet', text: 'Copy link', onclick: () => copy(link) })),
      friends.length ? h('h3', { text: 'Friends' }) : null,
      friends.length ? h('div', { class: 'list' }, friends.map((f) => h('div', { class: 'row' },
        h('div', { class: 'grow', text: f.name }),
        h('button', { type: 'button', class: 'btn quiet small', text: f.username ? `Send to ${f.name}` : 'Send…',
          onclick: async () => { if (f.username) { await copy(link); V().openLink('https://t.me/' + f.username); } else telegramShare(link, text); } })))) : null,
      h('p', { class: 'foot', text: 'The link shows the title, cover and catalog details only: no notes, statuses, play time, files or devices. Anyone with the link can look; saving needs their own VN Library. You choose where to send it.' }),
      h('button', { type: 'button', class: 'btn quiet small danger', text: 'Turn this link off',
        onclick: async () => { await api(`shares/${r.id}/revoke`, { method: 'POST', body: {} }); toast('Link turned off. Opening it now says it’s no longer available.'); close(); } }),
    ]);
  }

  function shareItem(item) { create({ kind: 'title', itemId: item.id }, item.title); }
  function shareCollection(col) { create({ kind: 'collection', collectionId: col.id }, `${col.name} · ${col.ids.length} title${col.ids.length === 1 ? '' : 's'} (a snapshot: later changes aren't sent)`); }

  // ---------------------------------------------------------------- opening someone's share

  const STATE = { library: 'In your Library', want: 'Saved' };

  async function openShare(code) {
    const { api, h, toast, haptic } = V();
    show('Shared with you', [busy()]);
    let d;
    try { d = await api('share/' + code); } catch (e) {
      try { localStorage.removeItem(PENDING); } catch (_) { }
      show('Shared with you', [h('div', { class: 'hint' }, h('h2', { text: e.status === 410 ? 'No longer available' : 'Link not found' }), h('p', { text: e.message }))]);
      return;
    }
    if (!d.joined) { try { localStorage.setItem(PENDING, 'sh_' + code); } catch (_) { } } else { try { localStorage.removeItem(PENDING); } catch (_) { } }
    const listName = (shelf) => shelf === 'games' ? 'Want to play' : 'Want to read';
    function row(it) {
      const st = h('span', { class: 'share-state', text: STATE[it.state] || '' });
      const btn = h('button', { type: 'button', class: 'btn small', text: `Save to ${listName(it.vnId ? 'vn' : 'games')}`, hidden: !d.joined || !!it.state || d.mine,
        onclick: async () => {
          btn.disabled = true;
          try { const r = await api(`share/${code}/save`, { method: 'POST', body: { index: it.index } }); st.textContent = STATE[r.state] || STATE.want; btn.hidden = true; haptic('success'); }
          catch (e) { toast(e.message); btn.disabled = false; }
        } });
      const cov = it.cover ? h('img', { class: 'share-cover', src: it.cover, alt: '', loading: 'lazy', referrerpolicy: 'no-referrer' }) : h('div', { class: 'share-cover ph', text: it.coverHidden ? 'Cover hidden' : '' });
      return h('div', { class: 'row share-row' }, cov, h('div', { class: 'grow' }, h('div', { class: 's1', text: it.title }), h('div', { class: 's2', text: [it.year, it.vnId ? 'Visual novel' : 'Game'].filter(Boolean).join(' · ') })), st, btn);
    }
    const head = d.kind === 'collection' || d.kind === 'selection'
      ? h('div', { class: 'dhead' }, h('h1', { text: d.name }), h('div', { class: 'meta' }, h('span', { text: `${d.items.length} titles` }), h('span', { text: `from ${d.from}` })))
      : h('div', { class: 'dhead' }, h('h1', { text: d.items[0].title }), h('div', { class: 'meta' }, h('span', { text: `Shared by ${d.from}` })));
    const kids = [head];
    if (d.mine) kids.push(h('p', { class: 'muted-line', text: 'This is your own link (what others see when they open it).' }));
    if (!d.joined) kids.push(h('div', { class: 'hint' }, h('h2', { text: 'Join VN Library to save this' }),
      h('p', { text: `This VN Library is private. Ask ${d.from} for an invitation link. After you join, this shared ${d.kind} opens here again.` })));
    if ((d.kind === 'collection' || d.kind === 'selection') && d.joined && !d.mine) {
      const imp = h('button', { type: 'button', class: 'btn', text: d.imported ? 'Imported' : 'Import as a new collection', disabled: d.imported,
        onclick: async () => {
          imp.disabled = true;
          try {
            const r = await api(`share/${code}/import`, { method: 'POST', body: {} });
            toast(r.result === 'already' ? r.message : `Saved ${r.saved} of ${r.count} titles. Your PC makes the collection “${d.name}” the next time it syncs (nothing of yours is replaced).`);
            imp.textContent = 'Imported'; haptic('success'); openShare(code);
          } catch (e) { toast(e.message); imp.disabled = false; }
        } });
      kids.push(h('div', { class: 'actions' }, imp));
    }
    kids.push(h('div', { class: 'list' }, d.items.map(row)));
    kids.push(h('p', { class: 'foot', text: 'A snapshot of public catalog details. Opening or saving never gives access to the sender’s library.' }));
    show(d.kind === 'collection' ? 'Shared collection' : d.kind === 'selection' ? 'Shared titles' : 'Shared title', kids);
  }

  // ---------------------------------------------------------------- friends

  async function openFriendLink(code) {
    const { api, h, toast, haptic } = V();
    show('Friend request', [busy()]);
    let d;
    try { d = await api('friend/' + code); } catch (e) { show('Friend request', [h('div', { class: 'hint' }, h('h2', { text: 'Link not found' }), h('p', { text: e.message }))]); return; }
    if (!d.joined) { try { localStorage.setItem(PENDING, 'fr_' + code); } catch (_) { } }
    const words = { self: 'This is your own friend link. Send it to someone you want to add.', friends: `You and ${d.from} are already friends.`,
      accepted: 'This friend link was already used.', declined: 'This friend link was declined.', cancelled: 'This friend link was cancelled.', expired: 'This friend link has expired.' };
    if (d.state !== 'open' || !d.joined) {
      show('Friend request', [h('div', { class: 'hint' }, h('h2', { text: d.from }),
        h('p', { text: !d.joined ? `${d.from} wants to be friends in VN Library. You need your own VN Library first: ask ${d.from} for an invitation, then open this link again.` : words[d.state] || '' }))]);
      return;
    }
    const answer = async (accept) => {
      try {
        const r = await api(`friend/${code}/${accept ? 'accept' : 'decline'}`, { method: 'POST', body: {} });
        haptic('success');
        toast(accept ? `You and ${r.name || d.from} are friends.` : 'Declined.');
        try { localStorage.removeItem(PENDING); } catch (_) { }
        if (accept && r.id) openProfile(r.id); else close();
      } catch (e) { toast(e.message); }
    };
    show('Friend request', [h('div', { class: 'hint' }, h('h2', { text: `${d.from} wants to be friends` }),
      h('p', { text: 'Friends see your name and photo. Your statistics stay private unless you turn them on (Account › Friends). This doesn’t share your library, queue or PCs.' })),
      h('div', { class: 'actions' }, h('button', { type: 'button', class: 'btn', text: 'Accept', onclick: () => answer(true) }),
        h('button', { type: 'button', class: 'btn quiet', text: 'Decline', onclick: () => answer(false) }))]);
  }

  function fmtPlay(min) { if (!min) return '0 h'; const hrs = Math.floor(min / 60); return hrs ? `${hrs.toLocaleString()} h` : `${min} min`; }

  // ---------------------------------------------------------------- v1.60 people: photo or initials

  function initials(name) { return String(name || '?').split(/\s+/).filter(Boolean).slice(0, 2).map((w) => w[0].toUpperCase()).join('') || '?'; }
  function hue(name) { let x = 0; for (const ch of String(name || '')) x = (x * 31 + ch.codePointAt(0)) % 360; return x; }
  /** A round photo, or the person's initials on a colour of their own when there is none (or it doesn't load). */
  function face(p, size) {
    const { h } = V();
    const box = h('div', { class: 'face', 'aria-hidden': 'true', style: `--sz:${size || 44}px;--hue:${hue(p.name)}` }, h('span', { text: initials(p.name) }));
    if (p.avatar && /^(\/app\/avatar\/[0-9a-f]{32}\.jpg|https:\/\/t\.me\/i\/userpic\/)/.test(p.avatar)) {
      const im = h('img', { src: p.avatar, alt: '', loading: 'lazy', referrerpolicy: 'no-referrer' });
      im.addEventListener('load', () => box.classList.add('has-photo'));
      im.addEventListener('error', () => { im.remove(); box.classList.remove('has-photo'); });
      box.append(im);
    }
    return box;
  }
  function who(p) {
    const { h } = V();
    return h('div', { class: 'who' }, h('div', { class: 'who-n', text: p.name }), p.handle ? h('div', { class: 'who-h', text: '@' + p.handle }) : null);
  }

  // ---------------------------------------------------------------- v1.60 a title card opens the app's own Details

  let returnTo = null; // the social page to show again when Details closes
  /** Opens VN / game Details for a card (a friend's activity, a PC's running game); Back comes back to the same page. */
  function openTitle(card, back) {
    const { openDetails, gOpenDetails, toast } = V();
    const seed = { title: card.title, cover: card.cover, year: card.year };
    if (!card.vnId && !card.gameId) { toast('No catalog page for this title.'); return; }
    const wasOpen = !!root && !root.hidden;
    returnTo = wasOpen ? (back || (() => { })) : null; // from a social page: that page comes back; from Account itself: nothing to restore
    if (root) root.hidden = true;
    if (card.vnId) openDetails(card.vnId, 'account', { id: card.vnId, ...seed });
    else gOpenDetails(card.gameId, 'account', { id: card.gameId, ...seed });
  }
  /** Called by app.js when a Details page closes. */
  function detailsClosed() {
    if (!returnTo) return false;
    const r = returnTo; returnTo = null;
    if (root) { root.hidden = false; try { const tg = V().tg; if (tg && tg.BackButton) tg.BackButton.show(); } catch (_) { } }
    if (typeof r === 'function') r();
    return true;
  }

  // ---------------------------------------------------------------- v1.60 a friend's profile (and the preview of my own)

  function statCard(label, st) {
    const { h } = V();
    if (!st || !st.titles) return h('div', { class: 'stat-card empty' }, h('div', { class: 'stat-l', text: label }), h('div', { class: 'stat-none', text: 'Nothing here yet' }));
    const cell = (n, k) => h('div', { class: 'stat' }, h('div', { class: 'stat-n', text: n }), h('div', { class: 'stat-k', text: k }));
    return h('div', { class: 'stat-card' }, h('div', { class: 'stat-l', text: label }),
      h('div', { class: 'stat-row' }, cell(String(st.titles), 'titles'), cell(String(st.finished), 'finished'), cell(fmtPlay(st.playMinutes), 'played')));
  }

  /** v1.61 VN Library | Game Shelf: one shelf's numbers at a time (the switch remembers nothing; VN Library first). */
  function statSwitch(stats) {
    const { h } = V();
    const shelves = [['vn', 'VN Library'], ['games', 'Game Shelf']];
    const body = h('div', { class: 'pf-stats-body' });
    const tabs = h('div', { class: 'pf-shelves', role: 'tablist', 'aria-label': 'Statistics for' });
    const pick = (k) => {
      for (const b of tabs.children) b.setAttribute('aria-selected', b.dataset.k === k ? 'true' : 'false');
      const label = shelves.find((x) => x[0] === k)[1];
      V().fill(body, statCard(label, stats[k]));
    };
    for (const [k, label] of shelves) tabs.append(h('button', { type: 'button', class: 'shelf', role: 'tab', 'data-k': k, text: label, onclick: () => pick(k) }));
    pick('vn');
    return h('div', { class: 'pf-stats' }, tabs, body);
  }

  /** v1.61 the running title as one tappable card (cover + title); Details opens, Back comes back to this profile. */
  function liveCard(t, back) {
    const { h } = V();
    const can = !!(t.vnId || t.gameId);
    return h('button', { type: 'button', class: 'pf-now', 'aria-label': `${t.shelf === 'games' ? 'Playing' : 'Reading'} now: ${t.title}${can ? '. Details' : ''}`, disabled: can ? null : true,
      onclick: () => openTitle(t, back) },
      t.cover ? h('img', { src: t.cover, alt: '', loading: 'lazy', referrerpolicy: 'no-referrer' }) : h('div', { class: 'pf-now-ph', 'aria-hidden': 'true', text: '▶' }),
      h('div', { class: 'pf-now-t' }, h('div', { class: 'pf-now-k', text: t.shelf === 'games' ? 'Playing now' : 'Reading now' }), h('div', { class: 'pf-now-n', text: t.title }),
        can ? h('div', { class: 'pf-now-m', text: 'Details · Save to Want to ' + (t.shelf === 'games' ? 'play' : 'read') }) : null),
      can ? h('span', { class: 'fr-chev', 'aria-hidden': 'true', text: '›' }) : null);
  }

  function profileNodes(p, opts) {
    const { h } = V();
    const kids = [h('div', { class: 'pf-head' }, face(p, 64), who(p))];
    if (opts.preview) kids.unshift(h('p', { class: 'pf-preview', text: 'This is what your friends see, with your current privacy settings.' }));
    // what runs now: only with "what I'm playing" shared and a game actually running; otherwise nothing (no empty box)
    if (p.statusShared && (p.live || []).length) kids.push(h('div', { class: 'pf-nows' }, p.live.map((t) => liveCard(t, opts.back))));
    if (!p.statsShared) kids.push(h('p', { class: 'muted-line pf-private', text: opts.preview ? 'Your statistics are private: friends see only your name and photo.' : `${p.name} keeps their statistics private.` }));
    else if (!p.synced) kids.push(h('p', { class: 'muted-line', text: opts.preview ? 'No statistics yet: your PC hasn’t shared a library.' : 'No statistics yet: their PC hasn’t shared a library.' }));
    else kids.push(h('h3', { class: 'pf-sec', text: 'Statistics' }), statSwitch(p.stats));
    return kids;
  }

  async function openProfile(id, onBack) {
    const { api, h, toast } = V();
    show('Friend', [busy()], onBack);
    let p;
    try { p = await api(`friends/${id}/profile`); } catch (e) { show('Friend', [h('div', { class: 'hint' }, h('p', { text: e.message }))], onBack); return; }
    const kids = profileNodes(p, { back: () => { } }); // Details' Back shows this same page again
    kids.push(h('div', { class: 'pf-foot' }, h('button', { type: 'button', class: 'btn quiet small danger', text: 'Remove friend', onclick: () => confirmThen(`Remove ${p.name} from your friends?`, async () => {
      await api(`friends/${id}/remove`, { method: 'POST', body: {} }); toast(`${p.name} removed.`); if (onBack) onBack(); else close();
    }) })));
    show('Friend', kids, onBack);
  }

  async function openPreview(onBack) {
    const { api, h } = V();
    show('Preview', [busy()], onBack);
    try { const p = await api('friends/preview'); show('What friends see', profileNodes(p, { preview: true }), onBack); }
    catch (e) { show('Preview', [h('div', { class: 'hint' }, h('p', { text: e.message }))], onBack); }
  }

  function confirmThen(text, run) {
    const tg = V().tg;
    const go = async () => { try { await run(); } catch (e) { V().toast(e.message); } };
    try { if (tg && tg.showConfirm && tg.isVersionAtLeast && tg.isVersionAtLeast('6.2')) { tg.showConfirm(text, (ok) => { if (ok) go(); }); return; } } catch (_) { }
    if (window.confirm(text)) go();
  }

  // ---------------------------------------------------------------- v1.60 the Friends screen

  async function openFriends() {
    const { api, h, toast, haptic } = V();
    const back = () => { root.hidden = true; returnTo = null; reloadAccount(); };
    const again = () => openFriends();
    show('Friends', [busy()], back);
    let f;
    try { f = await api('friends'); } catch (e) { show('Friends', [h('div', { class: 'hint' }, h('p', { text: e.message }))], back); return; }
    const kids = [];
    // v1.61 heading row: Add friend opens the lookup and the link (no empty form on the page)
    const addBox = h('div', { class: 'fr-add', hidden: true });
    const addBtn = h('button', { type: 'button', class: 'btn small fr-addbtn', 'aria-expanded': 'false', onclick: () => {
      const open = addBox.hidden; addBox.hidden = !open; addBtn.setAttribute('aria-expanded', open ? 'true' : 'false');
      if (open) { q.value = ''; V().fill(found); setTimeout(() => q.focus(), 30); }
    } }, h('span', { 'aria-hidden': 'true', text: '＋' }), ' Add friend');
    kids.push(h('div', { class: 'fr-top' }, h('div', { class: 'fr-h', text: f.friends.length ? `${f.friends.length} friend${f.friends.length === 1 ? '' : 's'}` : 'Find people by username or link' }), addBtn));
    const found = h('div', { class: 'fr-found' });
    const q = h('input', { type: 'search', class: 'fr-input', placeholder: 'username', autocapitalize: 'off', autocomplete: 'off', spellcheck: 'false', 'aria-label': 'Friend’s username' });
    const find = async () => {
      const handle = q.value.trim().replace(/^@/, '');
      if (!handle) return;
      V().fill(found, busy('Looking…'));
      let r;
      try { r = await api('users/lookup?handle=' + encodeURIComponent(handle)); } catch (e) { V().fill(found, h('p', { class: 'fr-err', text: e.message })); return; }
      if (!r.found) { V().fill(found, h('p', { class: 'muted-line', text: `No one has the username @${handle.toLowerCase()}. Check the spelling, or send a link instead.` })); return; }
      const p = r.person;
      const words = { self: 'That’s you.', friends: 'Already friends.', outgoing: 'Request sent · waiting', incoming: 'They asked you: accept it below.' };
      const act = r.relation === 'none' ? h('button', { type: 'button', class: 'btn small', text: 'Send request', onclick: async () => {
        try { const x = await api('friends/request', { method: 'POST', body: { handle: p.handle } }); haptic('success'); toast(x.result === 'accepted' ? `You and ${p.name} are friends.` : `Request sent to ${p.name}.`); again(); }
        catch (e) { toast(e.message); }
      } }) : h('span', { class: 'fr-state', text: words[r.relation] || '' });
      V().fill(found, h('div', { class: 'fr-row' }, face(p, 44), who(p), act));
    };
    V().fill(addBox,
      h('form', { class: 'fr-form', onsubmit: (e) => { e.preventDefault(); q.blur(); find(); } }, h('span', { class: 'fr-at', text: '@' }), q, h('button', { type: 'submit', class: 'btn small', text: 'Find' })),
      found,
      h('button', { type: 'button', class: 'linkrow', text: 'Or send a friend link…', onclick: () => friendLink(again) }));
    kids.push(addBox);
    // requests first: to answer (Accept / Decline), then mine and my links (Cancel)
    const inc = f.requests ? f.requests.incoming : [], out = f.requests ? f.requests.outgoing : [];
    const links = f.links.filter((l) => l.state === 'pending');
    const answer = async (id, action, name) => {
      try { const r = await api(`friends/requests/${id}/${action}`, { method: 'POST', body: {} }); haptic('success');
        toast(r.result === 'accepted' ? `You and ${name} are friends.` : r.result === 'declined' ? 'Declined.' : 'Request cancelled.'); }
      catch (e) { toast(e.message); }
      again();
    };
    if (inc.length || out.length || links.length) {
      kids.push(h('h3', { class: 'fr-sec', text: 'Requests' }));
      const list = h('div', { class: 'fr-list' });
      for (const r of inc) list.append(h('div', { class: 'fr-row fr-req' }, face(r.person, 40),
        h('div', { class: 'who' }, h('div', { class: 'who-n', text: r.person.name }), h('div', { class: 'who-h', text: r.person.handle ? '@' + r.person.handle + ' · wants to be friends' : 'Wants to be friends' })),
        h('div', { class: 'fr-acts' }, h('button', { type: 'button', class: 'btn small', text: 'Accept', onclick: () => answer(r.id, 'accept', r.person.name) }),
          h('button', { type: 'button', class: 'btn quiet small', text: 'Decline', onclick: () => answer(r.id, 'decline', r.person.name) }))));
      for (const r of out) list.append(h('div', { class: 'fr-row' }, face(r.person, 40),
        h('div', { class: 'who' }, h('div', { class: 'who-n', text: r.person.name }), h('div', { class: 'who-h', text: 'Request sent · waiting' })),
        h('div', { class: 'fr-acts' }, h('button', { type: 'button', class: 'btn quiet small', text: 'Cancel', onclick: () => answer(r.id, 'cancel', r.person.name) }))));
      for (const l of links) list.append(h('div', { class: 'fr-row' }, h('div', { class: 'face link', 'aria-hidden': 'true', style: '--sz:40px' }, h('span', { text: '🔗' })),
        h('div', { class: 'who' }, h('div', { class: 'who-n', text: 'Friend link' }), h('div', { class: 'who-h', text: `Waiting · expires ${new Date(l.expiresUtc).toLocaleDateString(undefined, { day: 'numeric', month: 'short' })}` })),
        h('div', { class: 'fr-acts' }, h('button', { type: 'button', class: 'btn quiet small', text: 'Cancel', onclick: async () => { await api(`friends/links/${l.id}/cancel`, { method: 'POST', body: {} }); again(); } }))));
      kids.push(list);
    }
    // friends: avatar, name, username; the running title and a small cover only when they share it and something runs
    kids.push(h('h3', { class: 'fr-sec', text: f.friends.length ? `Friends · ${f.friends.length}` : 'Friends' }));
    if (!f.friends.length) kids.push(h('p', { class: 'muted-line', text: 'No friends yet. Use Add friend, or share a title: that works without being friends.' }));
    else kids.push(h('div', { class: 'fr-list' }, f.friends.map((x) => {
      const t = (x.live || [])[0];
      return h('button', { type: 'button', class: 'fr-row fr-link', onclick: () => openProfile(x.id, again), 'aria-label': `${x.name}${t ? `, ${t.shelf === 'games' ? 'playing' : 'reading'} ${t.title}` : ''}: profile` },
        face(x, 44),
        h('div', { class: 'who' }, h('div', { class: 'who-n' }, x.name, x.handle ? h('span', { class: 'who-hi', text: ' @' + x.handle }) : null),
          t ? h('div', { class: 'who-live', text: `${t.shelf === 'games' ? 'Playing' : 'Reading'} ${t.title}` }) : null),
        t && t.cover ? h('img', { class: 'fr-cover', src: t.cover, alt: '', loading: 'lazy', referrerpolicy: 'no-referrer' }) : null,
        h('span', { class: 'fr-chev', 'aria-hidden': 'true', text: '›' }));
    })));
    // me: my username (how people find me) and the preview
    const meCard = h('div', { class: 'fr-me' });
    const drawMe = () => V().fill(meCard,
      h('div', { class: 'fr-me-row' }, h('div', { class: 'fr-me-txt' }, h('div', { class: 'fr-k', text: 'Your username' }),
        h('div', { class: 'fr-v', text: f.handle ? '@' + f.handle : 'Not set: people can add you with a link only' })),
        h('button', { type: 'button', class: 'btn quiet small', text: f.handle ? 'Change' : 'Choose', onclick: () => editHandle() })));
    const editHandle = () => {
      const inp = h('input', { type: 'text', class: 'fr-input', value: f.handle || '', maxlength: '21', autocapitalize: 'off', autocomplete: 'off', spellcheck: 'false', placeholder: 'username', 'aria-label': 'Username' });
      const err = h('p', { class: 'fr-err', hidden: true });
      const save = async () => {
        try { const r = await api('handle', { method: 'POST', body: { handle: inp.value } }); f.handle = r.handle; haptic('success'); drawMe(); }
        catch (e) { err.textContent = e.message; err.hidden = false; }
      };
      V().fill(meCard, h('div', { class: 'fr-k', text: 'Your username' }),
        h('form', { class: 'fr-form', onsubmit: (e) => { e.preventDefault(); save(); } }, h('span', { class: 'fr-at', text: '@' }), inp,
          h('button', { type: 'submit', class: 'btn small', text: 'Save' })),
        err, h('p', { class: 'foot', text: '3–20 letters, digits or _. Anyone who types it exactly can send you a request; leave it empty to be found by link only.' }));
      inp.focus();
    };
    drawMe();
    kids.push(h('h3', { class: 'fr-sec', text: 'You' }), meCard);
    // privacy
    const toggle = (label, key, help) => {
      const cb = h('input', { type: 'checkbox', checked: !!f.privacy[key] || null });
      cb.addEventListener('change', async () => {
        try { f.privacy = await api('privacy', { method: 'POST', body: { [key]: cb.checked } }); toast(cb.checked ? 'Shared with friends.' : 'Private.'); }
        catch (e) { cb.checked = !cb.checked; toast(e.message); }
      });
      return h('label', { class: 'toggle-row' }, cb, h('span', {}, label, h('small', { text: help })));
    };
    kids.push(h('h3', { class: 'fr-sec', text: 'Privacy' }), h('div', { class: 'fr-privacy' },
      toggle('Friends can see my statistics', 'shareStats', 'Titles, finished and play time for VN Library and Game Shelf. Off: private.'),
      toggle('…and what I’m playing right now', 'shareStatus', 'The game running on your PC now (title and cover only, never the PC). Only with statistics on.')),
      h('button', { type: 'button', class: 'linkrow', text: 'Preview what friends see ›', onclick: () => openPreview(again) }));
    show('Friends', kids, back);
  }

  async function friendLink(onBack) {
    const { api, h, toast } = V();
    try {
      const r = await api('friends/link', { method: 'POST', body: {} });
      const link = r.link || r.appLink || r.webLink;
      show('Friend link', [h('p', { text: 'Send this link to the person you want to add. It works once and expires in 14 days; they accept or decline it. Friends never get your library, queue or PCs.' }),
        h('div', { class: 'invite' }, h('div', { class: 'invite-link', text: link })),
        h('div', { class: 'actions' }, h('button', { type: 'button', class: 'btn', text: 'Send in Telegram…', onclick: () => telegramShare(link, 'Be my friend in VN Library') }),
          h('button', { type: 'button', class: 'btn quiet', text: 'Copy link', onclick: () => copy(link) }))], onBack);
    } catch (e) { toast(e.message); }
  }

  async function openShares() {
    const { api, h, toast } = V();
    const back = () => { root.hidden = true; reloadAccount(); };
    show('Shared links', [busy()], back);
    let s;
    try { s = await api('shares'); } catch (e) { show('Shared links', [h('div', { class: 'hint' }, h('p', { text: e.message }))], back); return; }
    const active = s.shares.filter((x) => !x.revoked);
    show('Shared links', [active.length ? h('div', { class: 'fr-list' }, active.slice(0, 50).map((x) => h('div', { class: 'fr-row' },
      h('div', { class: 'who' }, h('div', { class: 'who-n', text: x.title }), h('div', { class: 'who-h', text: `${x.kind === 'collection' ? 'Collection' : x.kind === 'selection' ? 'Selection' : 'Title'} · opened ${x.opens}×${x.imports ? ` · imported ${x.imports}×` : ''}` })),
      h('div', { class: 'fr-acts' }, h('button', { type: 'button', class: 'btn quiet small', text: 'Turn off', onclick: async () => { await api(`shares/${x.id}/revoke`, { method: 'POST', body: {} }); toast('Link turned off.'); openShares(); } })))))
      : h('p', { class: 'muted-line', text: 'Nothing shared. Share a title or a collection from Library.' })], back);
  }

  function reloadAccount() { if (window.VNLX && window.VNLX.reloadAccount) window.VNLX.reloadAccount(); }

  /** Account page: entry rows for Friends (with waiting requests) and Shared links. Returns nodes to append. */
  async function accountSections() {
    const { api, h } = V();
    let f = null;
    try { f = await api('friends'); } catch (e) { return [h('p', { class: 'muted-line', text: `Friends couldn’t be loaded. ${e.message}` })]; }
    const waiting = f.requests ? f.requests.incoming.length : 0;
    const faces = h('div', { class: 'acct-faces', 'aria-hidden': 'true' }, f.friends.slice(0, 3).map((x) => face(x, 28)));
    return [h('section', { class: 'acct-sec acct-links' },
      h('button', { type: 'button', class: 'acct-link', onclick: () => openFriends() },
        h('div', { class: 'acct-link-txt' }, h('div', { class: 't', text: 'Friends' }),
          h('div', { class: 'm', text: [f.friends.length ? `${f.friends.length} friend${f.friends.length === 1 ? '' : 's'}` : 'Add friends by username or link', f.handle ? '@' + f.handle : null].filter(Boolean).join(' · ') })),
        f.friends.length ? faces : null,
        waiting ? h('span', { class: 'acct-badge', text: String(waiting), 'aria-label': `${waiting} request${waiting === 1 ? '' : 's'} waiting` }) : null,
        h('span', { class: 'fr-chev', 'aria-hidden': 'true', text: '›' })),
      h('button', { type: 'button', class: 'acct-link', onclick: () => openShares() },
        h('div', { class: 'acct-link-txt' }, h('div', { class: 't', text: 'Shared links' }), h('div', { class: 'm', text: 'Links you sent: turn them off any time' })),
        h('span', { class: 'fr-chev', 'aria-hidden': 'true', text: '›' })))];
  }

  /** A share or friend link the app was opened with (?share= / ?friend=, the bot's start parameter), or one remembered from before joining. */
  function boot() {
    const tg = V().tg;
    let link = null;
    try { const q = new URLSearchParams(location.search); if (q.get('share')) link = 'sh_' + q.get('share'); else if (q.get('friend')) link = 'fr_' + q.get('friend'); } catch (_) { }
    try { const sp = tg && tg.initDataUnsafe && tg.initDataUnsafe.start_param; if (!link && sp && /^(sh|fr)_[A-Za-z0-9_-]{16,40}$/.test(sp)) link = sp; } catch (_) { }
    try { if (!link) link = localStorage.getItem(PENDING); } catch (_) { }
    if (!link || !/^(sh|fr)_[A-Za-z0-9_-]{16,40}$/.test(link)) return false;
    try { history.replaceState(null, '', location.pathname + location.hash); } catch (_) { }
    if (link.startsWith('sh_')) openShare(link.slice(3)); else openFriendLink(link.slice(3));
    return true;
  }

  window.VNLSocial = { boot, showShare, shareItem, shareCollection, openShare, openFriendLink, openProfile, openFriends, openPreview, openTitle, detailsClosed, face, accountSections, close, isOpen: () => !!root && !root.hidden };
})();
