# VN Library

A Windows launcher for visual novels and games, built for a couch: a TV Mode you drive with an Xbox controller, artwork-first pages
(Library, My Collections, Continue, Want to read / Want to play, Discover), wallpapers and wallpaper rotation, and an optional
Telegram Mini App that adds titles to your PC while it is off. C# / WPF on .NET 10. Everything you keep (library, artwork, settings,
saves) stays on your PC in `%LOCALAPPDATA%\VNLibrary`.

Feature reference: [docs/FEATURES.md](docs/FEATURES.md) · Releasing: [docs/RELEASING.md](docs/RELEASING.md) ·
Phone inbox service: [tools/PhoneInbox/README.md](tools/PhoneInbox/README.md)

## Run it

Download `VNLibrary-win-x64-<version>.zip` from Releases, extract it anywhere (keep the folder together) and run `VNLibrary.exe`.
It is self-contained: no .NET install is needed. Windows SmartScreen may ask the first time ("More info › Run anyway") because the
build isn't code-signed.

* **TV Mode** is where VN Library opens by default (`--tv` always opens it; `--desktop` starts in Desktop Mode). From Desktop Mode
  the TV Mode button in the title bar enters it; Desktop Mode in TV Mode's header (or `F11`) leaves it. Controller: D-pad / left stick
  move, A open, B back, X game menu, Y details, LB / RB switch pages.
* **Add games**: Desktop Mode › Add (an executable), or Import from Steam for installed Steam games.
* **Your data**: `%LOCALAPPDATA%\VNLibrary` (Settings › Data › Open data folder). `--data-dir <folder>` uses another folder.

## Optional integrations

All optional; the launcher works offline without any of them.

| What | Where | Notes |
|---|---|---|
| VNDB (titles, covers, screenshots) | built in | public API, no key |
| Steam library and play time | TV Settings › Steam | reads the local Steam install; a Steam Web API key (optional) adds owned-but-uninstalled games |
| SteamGridDB artwork search | TV Settings › Integrations | your own API key, stored encrypted for your Windows account |
| Phone app (Telegram Mini App) | TV Settings › Add from phone | needs a running VN Inbox service, see below |
| Updates | TV Settings › About & updates | GitHub Releases of the repository in `VNLibrary.defaults.json` |

### Pair the phone app

The phone app is a Telegram Mini App served by **VN Inbox** (`tools/PhoneInbox`, one Python file, e.g. on Railway). One service can
hold several people's libraries:

* **The owner** (the Telegram account in `TELEGRAM_ALLOWED_USER_ID`) connects their PC once with the connection code the service
  prints (`vnl_inbox.py new-connect-code`): TV Settings › Add from phone › Paste connection code.
* **A friend**: the owner opens the Mini App › Account (person icon) › **Create invitation** and sends the link. The friend opens it in
  Telegram and gets an account of their own. Then, in the friend's Mini App › Account › **Make a pairing code**, and on the friend's
  PC: TV Settings › Add from phone › **Pair with code** (type the 8 characters; add the service address if VN Library asks for it).
  The code works once, for 10 minutes.

Titles added on the phone wait on the service until that account's PC syncs; nothing is lost while the PC is off. Executables, saves,
paths and your own artwork files never leave the PC.

## Build

Requirements: Windows 10/11 x64, .NET 10 SDK, PowerShell 7 (for the scripts), Python 3.10+ (only for the inbox service and its tests).

```powershell
dotnet build VNLibrary.slnx -c Debug                     # framework-dependent debug build
dotnet test tests/VNLibrary.Tests                         # launcher tests
python -m unittest discover -s tools/PhoneInbox -p "test_*.py"   # inbox service tests
.\tools\release\Package-VNLibrary.ps1 -Version 1.57.0     # self-contained ZIP + SHA256SUMS.txt in _release\1.57.0
```

`Package-VNLibrary.ps1 -UpdateRepo owner/name -PhoneInboxUrl https://…` writes `VNLibrary.defaults.json` into the ZIP, so a friend's copy
checks your releases for updates and already knows your inbox address when pairing.

## Licence and third-party components

No licence has been chosen for this repository yet (see docs/RELEASING.md). Bundled components: **SDL3** (zlib licence,
`third_party/SDL3/LICENSE.txt`) and the **Microsoft Edge WebView2** SDK (Microsoft's licence; the runtime ships with Windows). The tag
card illustrations are drawn by `tools/VNLibrary.TagArt` (original). VNDB, Steam, IGDB and SteamGridDB content is shown from their
services and isn't part of this repository.
