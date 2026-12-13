# VN Library 1.59.0

## Update from inside the app
- Settings › **About & updates** (TV Mode and Desktop Mode): installed and available version, release notes, **Update** with
  download progress and Cancel, then **Restart now**, which says before anything closes that VN Library will close, install and
  open again by itself. Controller and mouse.
- The download is checked against this release's SHA-256 and identity (this repository's own release, the expected version) and
  unpacked outside the program folder; anything that isn't right is refused and nothing is installed.
- Your library, settings, artwork and phone pairing are kept. The previous version stays beside the program folder; if the new
  one doesn't open, it is put back by itself. A locked file, a cut download or a bad checksum leaves the current version as it was
  and **Update** tries again.
- The update source is built in (this repository's GitHub Releases); no GitHub account, token or .NET install is needed.
- **Coming from 1.58.1 or older:** that version has no update source of its own. Extract this ZIP over the old folder once, or put
  `VNLibrary.defaults.json` with `{"updateRepo": "propaganda-lubvi/vn-library"}` next to `VNLibrary.exe` and use
  TV Settings › About & updates › Download and install.

## Want to read › Add to Library
- A saved title becomes a real Library card without installing anything: its VNDB data, cover, description, screenshots and your
  own poster and background come along. It says **Not installed** and offers **Link a copy…** (a local executable or a Steam import)
  where Play would be; linking fills the same card (status, collections and artwork stay). A later import of the same work fills
  it too instead of adding a second card. Titles already in Library show **Open in Library** instead.

## Trailer & news
- The trailer as a picture with its name ("From the full game" for a demo), then the news as a short list of titles and dates,
  then **Open in Steam**.
- The trailer **plays in the launcher**: Play / Pause, −10 s / +10 s, a timeline you can seek, Fullscreen, Watch on Steam. B / Esc
  closes it and returns to the trailer; leaving stops playback; nothing plays until you press Play. If it can't play here,
  **Watch on Steam** opens the store page.
- News open in a reader inside the launcher (text and pictures), with **Open in Steam** for the full post.

## Screenshot viewer
- **Set as banner** moved from the corner into the row under the picture, beside a new **Artwork actions…** (≡ / X on a
  controller): **Save to My Artwork** (the same picture is never kept twice), **Add to wallpaper set…**, **Crop / Adjust framing…**
  and **Set as banner…**. The screenshot itself is never changed; cancel, save or apply return to the same screenshot.

## Share and friends (with the phone app)
- **Share** a title or a collection from the launcher (Game menu, a collection's menu, the cover menu) or the Mini App. You get a
  Telegram link carrying only public catalog details (a collection as a snapshot, in order); you choose where to send it, and you
  can turn it off.
- Whoever opens it can save a title to Want to read / Want to play or import the collection as a new collection of their own
  (made on their PC at the next sync; nothing of theirs is replaced). Saving needs their own account on that VN Inbox.
- **Friends** in the Mini App: a single-use friend link, accept or decline, remove. Friends see your name and photo; your
  statistics only if you turn them on (private by default).
- Needs the VN Inbox service from this release (older services keep working with this launcher; sharing then says so).

## Assets
- `VNLibrary-win-x64-1.59.0.zip`: self-contained Windows x64 build. Extract the whole ZIP into a folder of its own and run
  `VNLibrary.exe`.
- `SHA256SUMS.txt`: the ZIP's SHA-256 (the in-app updater checks it).
