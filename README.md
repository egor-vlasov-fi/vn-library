# VN Library

A personal, offline-first Windows launcher for installed visual novels. C# / WPF on .NET 10 (LTS).

## Run

`publish\VNLibrary-win-x64\VNLibrary.exe` is a self-contained x64 build, so it doesn't need a .NET install. Keep the whole folder together, because `SDL3.dll` must sit next to the exe.

## Data

Everything lives in `%LOCALAPPDATA%\VNLibrary` (open it from Settings → Open data folder):

| Path | Contents |
|---|---|
| `library.json` (+ `.bak`) | entries: title, edition, description, source, AppID / exe, working dir, args, tracked exe, remapper on/off, Steam controller mode, VNDB ids + cached VNDB details, language override/note, banner/background framing (Fit/Fill, focus point) |
| `art\<entry-id>\cover-*`, `banner-*`, `background-*`, `vndbcover-*` | imported artwork and cached VNDB cover (copies; originals untouched) |
| `profiles\<entry-id>.json` | per-entry controller profile |
| `settings.json` | tilt animation, background toggle, window transparency and blur, poster size, Steam folder override, window state |
| `cache\downloads` | temporary VNDB downloads before Save (cleared at startup) |
| `logs\vnlibrary.log` | diagnostics |

Entries are keyed by ID, not title, so two editions of the same novel stay independent. Pass `--data-dir <path>` (or set `VNLIBRARY_DATA_DIR`) to use another folder.

## Launch modes

* **Steam editions** always run through `steam://run/<appid>`, so Steam owns account checks, playtime and presence. Each Steam edition has a **controller mode** (Controller dialog, shown on the detail card):
  * **Steam Input** (default, v1 behavior): Steam manages the controller; VN Library never opens it for the session.
  * **VN Library**: VN Library's remapper runs for the session. Disable Steam Input for that one game in Steam (Library → right-click → Properties → Controller → "Disable Steam Input"); VN Library asks you to confirm this before the first launch and never changes Steam settings. The game is identified by its install folder and the launch time (or an exact `.exe` path set in Edit, for titles with a separate launcher). The remapper stays idle until the game window appears; Steam, its overlay and unrelated windows never receive mapped input. The Xbox/Guide button is never mapped in Steam sessions: pressing it pauses mapping (the Steam overlay draws inside the game window, so it can't be detected otherwise) until pressed again. Mode changes apply on the next launch.
* **Local editions** start the `.exe` directly, with an optional working directory and arguments. There are no Steam shortcuts and no game-file edits. The optional remapper (SDL3 → SendInput) applies only while the game's window is in front. Child processes are followed automatically, and you can name an extra executable to track. Held inputs are released on focus loss, disconnect, exit or Stop, and buttons must be pressed again after any interruption.

Starter profile (v2): A (South) = left click, B (East) = Esc, Menu (Start) = Esc, D-pad = arrow keys (hold), LB/RB = wheel up/down, both sticks = mouse cursor (dead zone 18 %, 1400 px/s; the stick pushed further wins, they never add up). Each stick can be turned off per edition. Profiles saved by v1 keep their exact behavior; use **Reset controller profile to defaults** (Controller dialog, asks for confirmation; Save keeps the defaults, Cancel discards them) to get the v2 defaults. Button names follow the connected controller (A/B/X/Y/Menu on Xbox, ✕/○/□/△ on PlayStation, positional names when unknown); stored ids are positional and never change.

## VNDB, languages and backgrounds

* **Edit → Find on VNDB** (Kana API). Steam editions are matched by the release's Steam link first; ambiguous or missing matches and local editions use a title search with work + release selection and a preview. The work id and the optional release id are stored separately.
* Cached locally per edition: description (spoilers stripped), original title, cover, release date, languages, screenshot list, source link. Works offline. Refresh updates only the cache; your own title, description, cover, banner and background always win.
* Languages come from the linked release; with only the work linked they are labelled as work-level availability. Per-edition override and note (e.g. "Russian fan patch") in Edit.
* **Background**: Edit → Library background → Choose… (VNDB screenshot or local image, with preview; at least 1280×720, 1920×1080+ preferred). Without one, a landscape banner of at least 1280×720 is used. Smaller artwork (the chosen image, the banner, then the cover) becomes a soft blurred wash (blurred once, not per frame); the dark gradient stays only when an edition has no artwork. Follows the selected edition, fades between editions, darkened for readability. Toggle in Settings.
* **Framing**: Edit → Artwork shows banner and background crop previews with the exact shape used in the app. Drag to reframe (arrow keys also work), **Reset to center**, and **Fit / Fill** for the detail banner (Fit shows the whole image, even very wide Steam banners). Saved per edition; the chosen point stays centred at every window size.
* **Window transparency**: Settings → Appearance, 0–80 % with live preview. The backdrop and detail panel become see-through; text, controls and covers stay opaque. Optional acrylic blur (Windows 11 22H2+). Solid fallback when Windows transparency effects are off.

## Library

* **Rail**: Library (every edition, A–Z), Continue Playing (launched editions, most recent first) and Settings. **Add** (header, or the Add tile at the end of the grid) holds Import from Steam and Add local novel. Ctrl+F searches.
* **Continue Playing** feature: the edition launched most recently (from the launch history, `lastPlayedUtc`, which is written only after Steam accepted `steam://run` or the standalone process started). Play launches it normally; it doesn't load a save. Selecting a poster doesn't change it. Hidden when nothing has been launched, and while searching.
* Poster grid with a saved poster-size slider (next to the section title); posters keep a fixed portrait ratio. Hover tilts, click selects (detail panel and backdrop follow), double-click plays.
* Right-click any poster for **Play**, **Edit details**, **Controller**, **Find on VNDB** and **Change artwork**. Actions target that exact edition (by ID), even when another poster is selected. The menu key / Shift+F10 opens it beside the focused poster.
* **Detail panel**: banner (Fit/Fill and crop from Edit; hover for **Artwork**), cover, title, Play, Controller, Edit, languages, description and VNDB link or **Find on VNDB**. AppID, paths and other technical fields are under **Details**. A missing banner falls back to the blurred cover.

**Steam Desktop Layout:** if Steam is running with a Desktop Layout enabled for your pad, Steam also turns the pad into mouse/keyboard input outside Steam games. Disable it while playing standalone editions, or you'll get double input.

If a game runs as administrator, Windows blocks input from a non-elevated VN Library. The app tells you when that happens.

## Build

```
dotnet test tests/VNLibrary.Tests
dotnet publish src/VNLibrary -c Release -r win-x64 --self-contained true -o publish/VNLibrary-win-x64
```

`tools/VNLibrary.Diag` is a verification harness and isn't shipped. Commands: `scan`, `steam-verify <appid>`, `steam-remap-e2e <appid>`, `remap-e2e --exe <path>`, `probe`, `quit-test --exe <path>`, `gamepads`, `labels [seconds]`. Set `VNLIBRARY_DEBUG_ART_DELAY_MS` to simulate slow background loads, and `VNLIBRARY_DEBUG_NO_LAUNCH=1` to make Play log and record a launch without starting Steam or the game (for UI checks against a copied library).

Third-party: SDL 3.4.20 (zlib licence, `licenses/SDL3-LICENSE.txt`).
