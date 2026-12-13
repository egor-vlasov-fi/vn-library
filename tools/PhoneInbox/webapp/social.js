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
    const link = r.link || r.appLink || r.webLink;
    const text = r.kind === 'collection' ? `My VN Library collection “${r.title}” (${r.count} titles)` : `“${r.title}” — from my VN Library`;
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
    const head = d.kind === 'collection'
      ? h('div', { class: 'dhead' }, h('h1', { text: d.name }), h('div', { class: 'meta' }, h('span', { text: `${d.items.length} titles` }), h('span', { text: `from ${d.from}` })))
      : h('div', { class: 'dhead' }, h('h1', { text: d.items[0].title }), h('div', { class: 'meta' }, h('span', { text: `Shared by ${d.from}` })));
    const kids = [head];
    if (d.mine) kids.push(h('p', { class: 'muted-line', text: 'This is your own link (what others see when they open it).' }));
    if (!d.joined) kids.push(h('div', { class: 'hint' }, h('h2', { text: 'Join VN Library to save this' }),
      h('p', { text: `This VN Library is private. Ask ${d.from} for an invitation link. After you join, this shared ${d.kind} opens here again.` })));
    if (d.kind === 'collection' && d.joined && !d.mine) {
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
    show(d.kind === 'collection' ? 'Shared collection' : 'Shared title', kids);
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

  function fmtPlay(min) { if (!min) return '0 h'; const hrs = Math.floor(min / 60); return hrs ? `${hrs} h` : `${min} min`; }

  async function openProfile(id, onBack) {
    const { api, h } = V();
    show('Friend', [busy()], onBack);
    let p;
    try { p = await api(`friends/${id}/profile`); } catch (e) { show('Friend', [h('div', { class: 'hint' }, h('p', { text: e.message }))], onBack); return; }
    const kids = [h('div', { class: 'profile-head' },
      p.avatar ? h('img', { class: 'avatar', src: p.avatar, alt: '' }) : h('div', { class: 'avatar ph', text: (p.name || '?').slice(0, 1) }),
      h('div', {}, h('h1', { text: p.name }), p.username ? h('div', { class: 'meta', text: '@' + p.username }) : null))];
    if (!p.statsShared) kids.push(h('p', { class: 'muted-line', text: `${p.name} keeps their statistics private.` }));
    else if (!p.synced) kids.push(h('p', { class: 'muted-line', text: 'No statistics yet: their PC hasn’t shared a library.' }));
    else {
      for (const [k, label] of [['vn', 'VN Library'], ['games', 'Game Shelf']]) {
        const s = p.stats[k];
        kids.push(h('section', { class: 'block' }, h('h2', { text: label }),
          s.titles ? h('div', { class: 'facts' },
            h('div', { class: 'fact' }, h('div', { class: 'k', text: 'Titles' }), h('div', { class: 'v', text: String(s.titles) })),
            h('div', { class: 'fact' }, h('div', { class: 'k', text: 'Finished' }), h('div', { class: 'v', text: String(s.finished) })),
            h('div', { class: 'fact' }, h('div', { class: 'k', text: 'Play time' }), h('div', { class: 'v', text: fmtPlay(s.playMinutes) })),
            s.now && s.now.length ? h('div', { class: 'fact' }, h('div', { class: 'k', text: k === 'vn' ? 'Reading now' : 'Playing now' }), h('div', { class: 'v', text: s.now.join(', ') })) : null)
            : h('p', { class: 'muted-line', text: 'Nothing here yet.' })));
      }
    }
    show(p.name, kids, onBack);
  }

  /** Account page: Friends (add, accept via links, remove), privacy, and my share links. Returns nodes to append. */
  async function accountSections() {
    const { api, h, toast } = V();
    let f, s;
    try { [f, s] = await Promise.all([api('friends'), api('shares')]); } catch (e) { return [h('p', { class: 'muted-line', text: `Friends couldn’t be loaded. ${e.message}` })]; }
    const out = [h('h3', { text: 'Friends' })];
    const reload = () => { if (window.VNLX && window.VNLX.reloadAccount) window.VNLX.reloadAccount(); };
    out.push(h('div', { class: 'actions' }, h('button', { type: 'button', class: 'btn small', text: 'Add friend…', onclick: async () => {
      try {
        const r = await api('friends/link', { method: 'POST', body: {} });
        const link = r.link || r.appLink || r.webLink;
        show('Add friend', [h('p', { text: 'Send this link to the person you want to add. It works once and expires in 14 days; they accept or decline it. Friends never get your library, queue or PCs.' }),
          h('div', { class: 'invite' }, h('div', { class: 'invite-link', text: link })),
          h('div', { class: 'actions' }, h('button', { type: 'button', class: 'btn', text: 'Send in Telegram…', onclick: () => telegramShare(link, 'Be my friend in VN Library') }),
            h('button', { type: 'button', class: 'btn quiet', text: 'Copy link', onclick: () => copy(link) }))], () => { root.hidden = true; reload(); });
      } catch (e) { toast(e.message); }
    } })));
    if (f.friends.length) out.push(h('div', { class: 'list' }, f.friends.map((x) => h('div', { class: 'row' },
      h('button', { type: 'button', class: 'linkrow grow', text: x.name, onclick: () => openProfile(x.id, () => { root.hidden = true; }) }),
      h('button', { type: 'button', class: 'btn quiet small', text: 'Remove', onclick: async () => {
        const go = async () => { await api(`friends/${x.id}/remove`, { method: 'POST', body: {} }); toast(`${x.name} removed.`); reload(); };
        const tg = V().tg;
        if (tg && tg.showConfirm && tg.isVersionAtLeast && tg.isVersionAtLeast('6.2')) tg.showConfirm(`Remove ${x.name} from your friends?`, (ok) => { if (ok) go(); });
        else if (window.confirm(`Remove ${x.name} from your friends?`)) go();
      } })))));
    else out.push(h('p', { class: 'muted-line', text: 'No friends yet. Sharing a title works without being friends.' }));
    const pending = f.links.filter((l) => l.state === 'pending');
    if (pending.length) out.push(h('div', { class: 'list' }, pending.map((l) => h('div', { class: 'row' },
      h('div', { class: 'grow', text: `Friend link · waiting · expires ${new Date(l.expiresUtc).toLocaleDateString()}` }),
      h('button', { type: 'button', class: 'btn quiet small', text: 'Cancel', onclick: async () => { await api(`friends/links/${l.id}/cancel`, { method: 'POST', body: {} }); reload(); } })))));
    const toggle = (label, key, help) => {
      const cb = h('input', { type: 'checkbox', checked: !!f.privacy[key] || null });
      cb.addEventListener('change', async () => {
        try { f.privacy = await api('privacy', { method: 'POST', body: { [key]: cb.checked } }); toast(cb.checked ? 'Shared with friends.' : 'Private.'); }
        catch (e) { cb.checked = !cb.checked; toast(e.message); }
      });
      return h('label', { class: 'toggle-row' }, cb, h('span', {}, label, h('small', { text: help })));
    };
    out.push(toggle('Friends can see my statistics', 'shareStats', 'Titles, finished and play time for VN Library and Game Shelf. Off: private.'),
      toggle('…and what I’m reading or playing now', 'shareStatus', 'Only with statistics on.'));
    const active = s.shares.filter((x) => !x.revoked);
    out.push(h('h3', { text: 'Shared links' }));
    if (!active.length) out.push(h('p', { class: 'muted-line', text: 'Nothing shared. Share a title or a collection from Library.' }));
    else out.push(h('div', { class: 'list' }, active.slice(0, 20).map((x) => h('div', { class: 'row' },
      h('div', { class: 'grow' }, h('div', { class: 's1', text: x.title }), h('div', { class: 's2', text: `${x.kind === 'collection' ? 'Collection' : 'Title'} · opened ${x.opens}×${x.imports ? ` · imported ${x.imports}×` : ''}` })),
      h('button', { type: 'button', class: 'btn quiet small', text: 'Turn off', onclick: async () => { await api(`shares/${x.id}/revoke`, { method: 'POST', body: {} }); toast('Link turned off.'); reload(); } })))));
    return out;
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

  window.VNLSocial = { boot, shareItem, shareCollection, openShare, openFriendLink, openProfile, accountSections, close, isOpen: () => !!root && !root.hidden };
})();
