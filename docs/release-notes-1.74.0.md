# VN Library 1.74.0 Preview

A test build for the Preview channel. Changes since 1.73.0.

## My Collections
- **A new layout.** The artwork stays open at the top. Below it is one row of large collection tiles with each name and count
  underneath, then the selected collection's name, its actions and a row of its titles. A soft fade behind both rows keeps the
  labels readable on bright wallpapers.
- **Tiles show their games.** A collection with one title shows its cover, two titles sit side by side, and three or more make a
  2×2 mosaic. Empty collections show a plain tile. Built-in collections have a small icon in the corner.
- **+ New** at the end of the row creates a collection and asks for its name. **Open**, **Rename** (your own collections) and **⋯**
  sit to the right of the collection's name.
- **Controller:** Left / Right move along the collections, Down goes to the titles and Up comes back to the same collection. A, Y and
  X work on the titles as everywhere else, and focus returns to the same title after Details or the game menu.

## Continue
- The focus outline of the poster at either end of the Continue row is no longer cut off.

## Want to read
- The covers show only the title by default. **Filters › Show card metadata** adds a second line (In library, Steam, length).
  The setting is remembered. The card shows the same length as the panel on the right.

## Synopsis
- A description that fits is shown in full, ending with its own punctuation. A source note such as "[From Steam]" no longer counts
  as more text, so **Read more** and **Y** appear only when part of the description itself is hidden.
- The full synopsis now glides with Up / Down (held, it scrolls continuously) instead of jumping a step at a time.

## Install or update
- **Update from 1.59 or later:** Settings › About & updates › Update channel › **Preview**, then **Check for updates** ›
  **Update** › **Restart now**. Your library, settings, artwork and phone pairing are kept. Stable installations do not see this
  build.
- **New install:** extract `VNLibrary-win-x64-1.74.0.zip` into a folder of its own (for example `C:\Games\VN Library`) and run
  `VNLibrary.exe`. No .NET install is needed. `SHA256SUMS.txt` has the ZIP's checksum. Windows SmartScreen may warn the first time
  because the build is not code-signed: More info › Run anyway.
