# VN Library 1.60.0

## What you're playing, for real
- "Reading now / Playing now" no longer comes from a saved Reading or Playing status. The launcher reports the game it is actually
  running (once the launch is confirmed: its window, its processes, or Steam's own report; launchers that hand off to another
  process are followed) and clears it when the game exits. If the PC or VN Library goes offline, it stops showing after a short while.
- Mini App › Account › **Your PCs** shows the running game's poster and title under each PC.
- Friends see it only when you share statistics **and** "what I'm playing right now". They never see the PC's name, files, launch
  options or anything about processes.

## Friends
- **My Profile › Friends** in the launcher: a compact panel that slides up from the lower right with your friends, requests,
  Add friend (by username), a friend's statistics and what they're playing (when they allow it), and Send a friend link.
  Keyboard, mouse and controller.
- **In-game overlay:** while a game runs, **Ctrl+Shift+F** (not Steam's Shift+Tab) opens the same panel over the game, showing the
  current game. Esc, B, the shortcut again or a click on the game closes it and gives the game its focus back. It works with games
  in a window or borderless full screen; games in exclusive full screen can't show another window on top, so it doesn't open there.
  Nothing is injected into games. Turn it off or change the key in settings.json (`friendsOverlay`, `friendsOverlayKey`).
- In the Mini App: a Friends screen, usernames, requests you accept or decline in the app, a new profile page with posters that open
  Details, and **Preview what friends see**. (Needs the VN Inbox 1.60 service.)

## Collections on the phone (with the VN Inbox 1.60 service)
- Make, rename, reorder and delete collections in the Mini App with titles from Library, Want to read / Want to play or Search.
  Your PC applies them at its next sync. If the same collection was changed on the PC in the meantime, the phone edit isn't applied
  and the phone says so (nothing is overwritten). Saving twice never makes two collections.
- **Share selection:** send a handful of titles as a one-off link that can expire (1, 7 or 30 days) or be turned off.

## TV Mode
- Dimmed pages (Settings, Details, the Wallpaper and Minimal views) now cover the screen down to the last pixel row: no thin bright
  strip of the wallpaper at the bottom, at any TV UI size or screen size.
- **Trailer player:** Volume − / + and Mute (controller and mouse), remembered by VN Library and independent of the Windows volume.
  The pointer hides while the trailer plays and comes back when you move the mouse, in normal and full-screen playback.
- **Trailer & news** is a page of its own: a large trailer preview with Play, Play fullscreen and Watch on Steam ↗, then the news as a
  compact list with room for long titles. In the article reader, Open in Steam and Close have their own area under the text, and
  links to Steam store pages appear as small title cards (with the game's banner when there is one).
- Screenshot viewer: **Set as game background** sits right under the picture. Frame it in the usual preview and Apply: it becomes
  the game's full-screen background in Wallpaper and Minimal. Set as banner and Add to wallpaper set are under Artwork actions.
  The screenshot itself isn't changed; its source is kept.

## Updating
- From 1.59.0: Settings › About & updates › **Update**. Your library, settings, artwork and phone pairing are kept.
