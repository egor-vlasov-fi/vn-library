# VN Library

A Windows launcher for visual novels and games, built for the couch: a TV Mode you drive with an Xbox controller, artwork-first
pages and your own wallpapers. Your library, artwork, settings and saves stay on your PC.

**[Download the latest release](https://github.com/propaganda-lubvi/vn-library/releases/latest)** (Windows 10/11 x64) ·
[All releases, including previews](https://github.com/propaganda-lubvi/vn-library/releases)

![Library home in TV Mode](docs/screenshots/readme/library-home.png)

## Install

1. Download `VNLibrary-win-x64-<version>.zip` from the release's **Assets**.
2. Extract it into a folder of its own, for example `C:\Games\VN Library` (not Program Files, the Desktop or Downloads).
3. Run `VNLibrary.exe`. No .NET install is needed. If Windows SmartScreen warns, choose More info › Run anyway (the build isn't
   code-signed).

## Update

Settings › **About & updates** › **Check for updates** › **Update** › **Restart now**. VN Library downloads the new ZIP from this
repository, checks its SHA-256 and replaces its own files; your data in `%LOCALAPPDATA%\VNLibrary` is kept, and the previous version
is put back automatically if the new one doesn't start. Choose **Update channel › Preview** there to get test builds too.

Copies of 1.58.1 or older: extract the new ZIP over the old folder once. Details: [docs/GUIDE.md](docs/GUIDE.md#update).

## What it does

- **TV Mode** (the default): Library, My Collections, Continue, Want to read and Discover, all reachable with a controller
  (A open, B back, X game menu, Y details, LB / RB pages).
- **Your games, any source:** local executables and Steam games side by side, with play time, reading status, notes and collections.
- **Artwork first:** VNDB covers and screenshots, wallpapers with framing and rotation, SteamGridDB search.
- **Want to read and Discover:** save titles from VNDB, see length, languages and platforms, and add them to the Library later.
- **Game Shelf:** the same experience for non-VN games.
- **Optional phone app:** a Telegram Mini App adds titles to your PC while it's off, and shares titles and collections with friends.

| Want to read | Details |
|---|---|
| ![Want to read](docs/screenshots/readme/want-to-read.png) | ![Library Details](docs/screenshots/readme/details.png) |

## More

- [Guide](docs/GUIDE.md): install and update in detail, integrations (Steam, SteamGridDB, phone app, sharing), building from source
- [Features](docs/FEATURES.md): every page and setting
- [Releasing](docs/RELEASING.md): how releases and the update feed are made

## Licence and third-party components

No licence has been chosen for this repository yet (see docs/RELEASING.md). Bundled components: **SDL3** (zlib licence,
`third_party/SDL3/LICENSE.txt`) and the **Microsoft Edge WebView2** SDK (Microsoft's licence; the runtime ships with Windows). The tag
card illustrations are drawn by `tools/VNLibrary.TagArt` (original). VNDB, Steam, IGDB and SteamGridDB content is shown from their
services and isn't part of this repository.
