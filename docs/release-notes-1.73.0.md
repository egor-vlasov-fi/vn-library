# VN Library 1.73.0 Preview

A test build for the Preview channel. Changes since the last public release, 1.60.2.

## New in this build
- **Show original titles** (Settings › Appearance). Turn off the small original-language line above a title (for example
  終ノ空 remake above Tsui no Sora Remake) on Library, Details, Discover, Want to read and Series. The main title always shows,
  and Search still finds titles by their original names.
- **My Collections, refreshed.** Automatic collections (On this PC, Favorites, Reading and the others) have their own icons. A
  collection with one title shows its cover, larger ones a mosaic without repeats, an empty one a plain tile. Names and counts sit
  under the tiles, and a row of the selected collection's covers sits underneath: Down to reach it, Up to go back.
- **Continue** in the Wallpaper view now shows your recently played titles first, newest first and whatever their reading status,
  followed by Play Next. Before, it showed only Play Next, so a game you had just played could be missing. Launching a game never
  changes its status.
- **Library home:** Play (or Resume) comes first, Details second, and the buttons line up with the bottom of the poster row.
  Covers beside the selected one keep their colour under a light shade instead of turning see-through.

## TV Mode look
- **Muted** is the default theme: calm dusk-blue surfaces and one quiet header on every tab, with Sort and View in Filters.
  OLED Black stays available and keeps your choice.
- **Library home** shows the selected title, its status and Play / Details at the lower left, your covers at the lower right and the
  wallpaper in between. Carousel or Single Poster, per page, from Quick actions (⋯).
- **Wallpapers fill the screen** at any aspect ratio, with your saved framing. **Wallpaper Only** (F8, or hold View) shows just the
  picture. **Edit current wallpaper** (Game menu › Artwork) lets you move and zoom the picture a title shows without changing the file.
- **Library Details** puts the information on the left and a large screenshot with thumbnails on the right. Focus outlines are no
  longer cut off.

## Want to read
- A redesigned page: a flat surface in the theme's colour, an evenly spaced grid of covers with the title underneath, and a fixed
  panel for the selected title with its description, length, release date, languages and platforms.
- One main action per title: View on Steam when it is on Steam, otherwise Open on VNDB. Screenshots, Update from VNDB, Add to
  Library and Remove sit beside it. **Add from phone** is in the toolbar above the covers.

## Discover and Series
- Discover opens with start cards and quick moods. Results show the screenshot whole on the right.
- **Series** works for games added from Steam when VNDB links them to one work. Parts split on Steam (ef - the first tale., ef - the
  latter tale.) show in release order.
- **Link to VNDB / Change VNDB link** in every game's menu: search by title, VNDB id or link, and fix a wrong match.

## Library and Steam
- **Add from Steam** loads large libraries in batches, has a Visual Novels filter, and lets you choose the shelf.
- **Move to other shelf** moves an entry between VN Library and Game Shelf with its artwork, notes and play time.
- **Remove from Library** (Game menu › Game settings) removes only VN Library's entry; game files, Steam and saves are untouched.
- Steam news: a game card opens inside VN Library, as its own Details or as a preview with a single Save action.
- Game Shelf uses game wording (Playing, Plan to play) and has its own Game status.

## Fixes
- Carousels follow the mouse, wrap around, and no longer hitch at the start of a flick.
- The first mouse click and the first drag after using the controller work again.
- The pointer stays hidden while a trailer plays with the controller.
- The on-screen keyboard matches the TV theme. Windows tooltips no longer pop up on hover or focus.
- Less memory for very tall or wide wallpapers.

## Install or update
- **Update from 1.59 or later:** Settings › About & updates › Update channel › **Preview**, then **Check for updates** ›
  **Update** › **Restart now**. Your library, settings, artwork and phone pairing are kept. Stable installations do not see this
  build.
- **New install:** extract `VNLibrary-win-x64-1.73.0.zip` into a folder of its own (for example `C:\Games\VN Library`) and run
  `VNLibrary.exe`. No .NET install is needed. `SHA256SUMS.txt` has the ZIP's checksum. Windows SmartScreen may warn the first time
  because the build is not code-signed: More info › Run anyway.
