# VN Library

A personal, offline-first Windows launcher for installed visual novels. C# / WPF on .NET 10 (LTS).

## Run

`publish\VNLibrary-win-x64\VNLibrary.exe` is a self-contained x64 build, so it doesn't need a .NET install. Keep the whole folder together, because `SDL3.dll` must sit next to the exe.

## Data

Everything lives in `%LOCALAPPDATA%\VNLibrary` (open it from Settings → Open data folder):

| Path | Contents |
|---|---|
| `library.json` (+ `.bak`) | entries: title, edition, description, source, AppID / exe, working dir, args, tracked exe, remapper on/off, Steam controller mode, VNDB ids + cached VNDB details, language override/note, banner/background framing (Fit/Fill, focus point), last played, play time (`playTimeSeconds`, v1.4+), favorite, reading status, aliases, imported title, VN Library screenshot choice (v1.5+) |
| `art\<entry-id>\cover-*`, `banner-*`, `background-*`, `vndbcover-*` | imported artwork and cached VNDB cover (copies; originals untouched) |
| `profiles\<entry-id>.json` | per-entry controller profile |
| `settings.json` | tilt animation, shelf glow toggle, Continue Playing banner toggle, screenshot shortcut, window transparency and blur, poster size, Steam folder override, window state |
| `cache\downloads` | temporary VNDB downloads before Save (cleared at startup) |
| `cache\screenshots` | VNDB screenshots and thumbnails, kept between sessions (at most 400 files) |
| `screenshots\<entry-id>\*.png` | your VN Library captures, one folder per edition (kept when an edition is removed) |
| `logs\vnlibrary.log` | diagnostics |

Entries are keyed by ID, not title, so two editions of the same novel stay independent. Pass `--data-dir <path>` (or set `VNLIBRARY_DATA_DIR`) to use another folder.

## Launch modes

* **Steam editions** always run through `steam://run/<appid>`, so Steam owns account checks, playtime and presence. Each Steam edition has a **controller mode** (Controller dialog, shown on the detail card):
  * **Steam Input** (default, v1 behavior): Steam manages the controller; VN Library never opens it for the session.
  * **VN Library**: VN Library's remapper runs for the session. Disable Steam Input for that one game in Steam (Library → right-click → Properties → Controller → "Disable Steam Input"); VN Library asks you to confirm this before the first launch and never changes Steam settings. The game is identified by its install folder and the launch time (or an exact `.exe` path set in Edit, for titles with a separate launcher). The remapper stays idle until the game window appears; Steam, its overlay and unrelated windows never receive mapped input. The Xbox/Guide button is never mapped in Steam sessions: pressing it pauses mapping (the Steam overlay draws inside the game window, so it can't be detected otherwise) until pressed again. Mode changes apply on the next launch.
* **Local editions** start the `.exe` directly, with an optional working directory and arguments. There are no Steam shortcuts and no game-file edits. The optional remapper (SDL3 → SendInput) applies only while the game's window is in front. Child processes are followed automatically, and you can name an extra executable to track. Held inputs are released on focus loss, disconnect, exit or Stop, and buttons must be pressed again after any interruption.

Default profile (v3, v1.6): A = left click, B = Esc tap, Menu (three lines, SDL Start) = Esc tap, View (two rectangles, SDL Back) = **Take screenshot (VN Library)** (the app action, not a synthetic F12), D-pad = arrow keys (hold), LB/RB = wheel up/down, both sticks = mouse cursor (dead zone 18 %, 1400 px/s; the stick pushed further wins, they never add up). X, Y and Share are unbound. Each stick can be turned off per edition. New editions get these defaults; saved profiles are never changed until you use **Reset controller profile to defaults** (Controller dialog, asks for confirmation; Save keeps the defaults, Cancel discards them). The defaults apply whenever an edition uses VN Library's remapper (standalone editions, Steam editions in VN Library mode); Steam Input mode keeps Steam's layout (the Controller dialog explains how to bind View to Steam's own Screenshot command). View captures only while VN Library screenshots are on for the edition (default for standalone editions).

**Key taps (v1.6)**: a "Key (tap)" binding holds the key for 80 ms instead of sending down and up back to back. Engines that poll the keyboard once per frame (GetAsyncKeyState / DirectInput, e.g. Artemis, which Tsui no Sora Remake uses) never saw the instant tap, so Menu → Esc appeared to do nothing while B worked through the game's own controller support. One tap per press, released on focus loss as before. Controller diagnostics show the last button with its Xbox description (Menu: three lines, View: two rectangles, Share: below the Xbox button), what it's bound to, and SDL's name for it. Button names follow the connected controller (A/B/X/Y/Menu on Xbox, ✕/○/□/△ on PlayStation, positional names when unknown); stored ids are positional and never change.

## VNDB, languages and artwork

* **Find on VNDB** (Kana API): the poster menu, the featured area's ⋯ button, or **Find on VNDB** when an edition isn't linked. The default is the visual novel itself: search, select the work, **Link this visual novel**; it's saved at once. The preview lists the languages available for the work (deduplicated, English and Russian first). Steam editions are found by the release's Steam link first. **Choose a specific release (advanced)** lists releases with platform, languages, date and flags (patch, unofficial, 18+), Windows releases in English or Russian first. An edition linked to one release shows **Link the work itself instead**, which keeps the same visual novel and changes nothing else. Edit → Find on VNDB uses the same dialog.
* Linking changes only VNDB fields: your title, description, cover, banner, background, framing, language override, launch and controller settings and play history are kept (unless you tick "Use VNDB's title" or "Use the VNDB cover").
* Cached locally per edition: description (spoilers stripped), original title, cover, release date, languages, screenshot list, source link. Works offline. Refresh (Edit) updates only the cache.
* Languages (v1.6): the work's VNDB availability ("Available for this work", or "Linked release") shows English and Russian first, then a **+N** button (keyboard-focusable; Enter/Space) that reveals the rest inline; without English or Russian, the first two available languages lead. Your installed edition's languages (Edit → language override), when set, get their own line ("Installed edition"), so the two are never confused. Optional note (e.g. "Russian fan patch") in Edit.
* **Layout (v1.6)**: at normal desktop widths the details column takes about 40 % of the upper area and the title, Play, Controller and play time about 30 %; body text is 16 px. Wide artwork places its focus point in the open middle between the two columns (zooming in by at most 12 %), so the details don't cover the subject. Two screenshot thumbnails show when each is at least 210 px wide; otherwise one larger preview with **View all (N)**.
* **Portrait fallback (v1.6)**: with no suitable wide artwork, the cover is shown once, sharp and whole at its own proportions, with a soft shadow, centred in the open middle over a clean gradient from its colours. No blurred, enlarged copy of the cover is used (the shelf glow is for wide art only). No artwork: a neutral dark gradient.
* **Colours (v1.6)**: Settings → Appearance → **Warm sunset (fixed)** or **Follow novel artwork**. The latter takes a restrained palette (accent hue and a light tint for surfaces) from the selected backdrop or cover and applies it to VN Library's window, dialogs, menus, selection states and primary buttons; each colour keeps its luminance, so text contrast matches the warm theme. Warnings, errors, destructive actions and Steam blue keep their colours; no artwork gives a neutral palette. Palettes are extracted once per picture and cross-fade (about 0.4 s); a newer selection always wins. Windows' colours and other apps are untouched. Known limitation: the standard check boxes and radio buttons still use the Windows accent colour, as before.
* **Featured artwork**: the selected novel fills the upper area. Order: your custom background (Edit → Featured background), a wide banner (at least 1200 px wide and 16:10 or wider), a suitable VNDB screenshot (16:10 or wider, not flagged, near-safe ratings), then the cover at its own shape on a gradient made from its colours, then a neutral dark gradient. The area takes the artwork's proportions when there's room (a 1920×620 banner shows whole), otherwise it's cropped around the focus point; nothing is stretched and there are no blurred letterbox strips. Fit art that's shorter than the area is shown whole with its sides feathered into its own colours.
* **Framing**: Edit → Artwork shows banner and background crop previews in the featured area's current shape. Drag to reframe (arrow keys also work), **Reset to center**, and **Fit / Fill**. Saved per edition.
* **Screenshots gallery** (beside the description): a **Screenshots** heading with two tabs, **VNDB** and **My screenshots**, and **View all**. Two equal tiles use the column's full width; every picture keeps its proportions inside its tile (4:3 and 16:9 alike). Click a tile to open the viewer at that picture, View all to open it at the first (← → or the arrows, Esc or click outside to close; the caption names the source). In small windows the tiles get smaller and the heading gives way to the tabs. Hidden when an edition has neither kind.
  * VNDB: only screenshots VNDB doesn't flag as suggestive/explicit or brutal, safest first (VNDB has no spoiler rating for screenshots, so its own order is kept otherwise). Downloaded in the background into `cache\screenshots`.
  * My screenshots: your VN Library captures (labelled VN Library) and, for Steam editions, Steam's own screenshots for that AppID (labelled Steam, read only: VN Library never changes Steam's files or settings). Steam's folder is used only when it can be identified reliably (the most recent Steam login, or the only account with screenshots for the game). The folder button opens the edition's capture folder (or Steam's when there are no VN Library captures); the poster menu has **Open screenshot folder** too.
* **Window transparency**: Settings → Appearance, 0–80 % with live preview. The backdrop and artwork become see-through; text, controls and covers stay opaque. Optional acrylic blur (Windows 11 22H2+). Solid fallback when Windows transparency effects are off.

## Screenshots (VN Library capture)

* **Standalone editions**: press **F12** (Settings → Screenshots: another key, or Disabled) while the game is in front. A controller button can be set to **Take screenshot (VN Library)** under Controller; it's unassigned until you pick one and works independently of the keyboard shortcut.
* Captures only the game's client area at its own resolution: no title bar, borders, launcher, other windows or desktop. The window is asked to render itself, so windows covering it don't appear; if that comes back empty and the game is in front, its client rectangle is copied from the screen. If both are empty (typically exclusive fullscreen or protected content), you get a clear message instead of a black file.
* One capture per press: key auto-repeat and held buttons count once. Presses while the game isn't in front are ignored and the key reaches other windows as usual; the key is kept from the game only for a press that captures.
* Saved as `screenshots\<entry-id>\yyyy-MM-dd_HH-mm-ss-fff.png`, so editions with the same title never mix. A brief note appears over the game (it never takes focus) and the picture shows under My screenshots.
* **Steam editions** use Steam's screenshot key and controller layout by default; their screenshots show under My screenshots. Controller → **VN Library screenshots for this edition** turns on VN Library capture too (the Steam Input or VN Library controller mode is kept). If Steam and VN Library use the same key you may get two screenshots: change Steam's (Steam → Settings → In Game → Screenshot shortcut keys) or VN Library's.

## Library

* **Top bar**: Library (every edition, A–Z), Continue (launched editions, most recent first), Search (Ctrl+F), **Add** (Import from Steam, Add local novel) and Settings. The bar is also the window's title bar (drag to move, double-click to maximize; Windows 11 snap layouts on the maximize button).
* **Featured area**: title, edition (when it isn't just "Steam"), **Play**, **Controller**, ⋯ (Edit details, Find on VNDB, Change artwork, Technical details), and a plain line such as "2 h 15 min played · Last played 4 hours ago" (hover Last played for the exact date and time). On the right: about 3–4 lines of description with **Read more** (full text in a scrollable panel), languages, the VNDB link or lookup, and screenshots. In smaller windows the excerpt gets shorter before anything shrinks.
* **Play time**: counted from v1.4 for confirmed sessions only: standalone editions from process start to the exit of the game's processes, Steam editions from Steam reporting the AppID running until it stops. Failed launches, sessions under 30 seconds, dry runs and overlapping relaunches aren't counted; one session adds at most 24 hours. Older launches weren't timed, so play time is shown only once something has been measured. If VN Library is closed while a game runs, the time up to then is counted.
* **Continue Playing banner** (saved toggle next to the shelf heading, and in Settings): a slim strip with the most recently launched edition. Off gives its space back to the artwork and shelf; it also steps aside on its own when the window is too short. Play launches normally; it doesn't load a save.
* **Shelf**: one row of portrait covers that scrolls sideways (mouse wheel, arrow keys, scroll bar), with the saved poster-size slider. Titles use up to two lines; hover shows the full title. Hover tilts, click selects, double-click plays.
* **Favorites and reading status** (v1.5): right-click a poster → **Add to favorites** / **Remove from favorites**, and **Not started**, **Reading**, **On hold**, **Completed** or **No status**. A small star marks favorites; the status shows under the title. Statuses are manual and independent of launch history.
* **Filter** (next to the Library heading): one menu with **Favorites only** and the reading statuses (any ticked status matches). The button shows the active filter, and **Clear** next to it shows everything again. If a filter hides the selected edition, the first one still on the shelf is shown.
* **Search** matches the display title, the title the edition was added with, your **Also known as** names (Edit), cached VNDB titles (including the original script), edition, AppID and VNDB id, ignoring case, spaces, punctuation and accents. So Wonderful Everyday, Subarashiki Hibi and an alias like SubaHibi all find the same edition, even after renaming it.
* Right-click any poster for **Play**, **Edit details**, **Controller**, **Find on VNDB**, **Change artwork**, favorites and status, **Open screenshot folder** and **Technical details** (AppID, install folder, executable, VNDB ids). Actions target that exact edition (by ID), even when another poster is selected. The menu key / Shift+F10 opens it beside the focused poster.

**Steam Desktop Layout:** if Steam is running with a Desktop Layout enabled for your pad, Steam also turns the pad into mouse/keyboard input outside Steam games. Disable it while playing standalone editions, or you'll get double input.

If a game runs as administrator, Windows blocks input from a non-elevated VN Library. The app tells you when that happens.

## Build

```
dotnet test tests/VNLibrary.Tests
dotnet publish src/VNLibrary -c Release -r win-x64 --self-contained true -o publish/VNLibrary-win-x64
```

`tools/VNLibrary.Diag` is a verification harness and isn't shipped. Commands: `scan`, `steam-verify <appid>`, `steam-remap-e2e <appid>`, `remap-e2e --exe <path>`, `probe`, `quit-test --exe <path>`, `gamepads`, `labels [seconds]`. Set `VNLIBRARY_DEBUG_ART_DELAY_MS` to simulate slow artwork loads, `VNLIBRARY_DEBUG_NO_LAUNCH=1` to make Play log and record a launch without starting Steam or the game (no play time is counted), and `VNLIBRARY_DEBUG_WINDOW=left,top,width,height` to open the window there without activating it or its dialogs (for UI checks on a second monitor against a copied library). With that variable set, `WM_APP+0x51` (wParam 1/0 = key down/up, lParam 1 = skip the foreground check) and `WM_APP+0x52` (controller press) posted to the main window drive the screenshot pipeline for verification.

Third-party: SDL 3.4.20 (zlib licence, `licenses/SDL3-LICENSE.txt`).
