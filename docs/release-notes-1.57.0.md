# VN Library 1.57.0

## Wallpaper view
- The selected title and its status now sit directly under the selected poster, with room for two title lines, so the strip never
  moves when you browse. At either end of the strip the caption stays on screen.
- The bottom of the screen is one smooth fade behind the posters (no band or seam), and the button hints sit on a compact backing
  sized to the hints, so the wallpaper stays visible across the rest of the bottom.
- Continue: View (Rail / Wallpaper) is now beside the Play Next entry, so it is there while Play Next is closed too (and on an empty
  Continue page). Controller and mouse.

## Faster and lighter with large libraries
With 400 titles, VN Library opens about three times sooner and uses about a third of the memory (4.2 GB → 1.3 GB). Browsing the
whole library and opening Details or the viewer over and over no longer adds memory. Artwork quality, crops, Copy/Save of originals,
crossfades and rotation are unchanged.

## Friends on the phone app
- One phone inbox service can now hold several people's libraries. The owner creates an invitation in the Mini App (Account › Create
  invitation); the friend opens the link in Telegram and gets an account of their own.
- Pair a PC with a one-time code from the Mini App: TV Settings › Add from phone › Pair with code.
- New Library page in the Mini App: your synced titles (both shelves), statuses, play time and collections.
- Titles added while your PC is off wait on the service and show as waiting until your own PC has saved them.

## Updates
- TV Settings › About & updates › Check for updates: installed and available version, release notes, Download and install. Stable by
  default; Preview is opt-in. Downloads are checked against the release's SHA-256 before anything is installed; your library,
  settings, artwork and phone pairing are kept, and the previous version stays beside the installation.

## Assets
- `VNLibrary-win-x64-1.57.0.zip`: self-contained (no .NET install needed). Extract and run VNLibrary.exe.
- `SHA256SUMS.txt`: the ZIP's SHA-256 (the in-app updater checks it).
