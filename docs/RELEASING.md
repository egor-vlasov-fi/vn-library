# Releasing VN Library

## Build the assets

```powershell
# version in Directory.Build.props (<Version>) and the tag must match
.\tools\release\Package-VNLibrary.ps1 -Version 1.57.0 -NotesFile docs\release-notes-1.57.0.md
#   optional: -UpdateRepo owner/name   (the feed the in-app updater checks; written to VNLibrary.defaults.json in the ZIP)
#             -PhoneInboxUrl https://… (lets a friend type a short pairing code without the address)
```

Output in `_release\<version>\` (git-ignored):

| File | Upload to the GitHub Release? |
|---|---|
| `VNLibrary-win-x64-<version>.zip` | **yes** (exact name: the updater looks for it) |
| `SHA256SUMS.txt` | **yes** (the updater refuses a download without a matching SHA-256) |
| `release-notes.md` | paste into the release description (the app shows it as "What's new") |

## Checklist

1. `<Version>` in `Directory.Build.props` bumped; `dotnet test tests/VNLibrary.Tests` and the inbox tests pass.
2. `python tools/release/scan_secrets.py tree .` reports no findings (and no risky file names) for what you are about to push.
3. Package; extract the ZIP into an empty folder and start it once with a new profile (`VNLibrary.exe --data-dir <empty folder>`).
4. Commit, tag `v<version>` (`v<version>-preview.N` for a preview), push the tag.
5. GitHub › Releases › Draft a new release from the tag: title `VN Library <version>`, notes from `release-notes.md`, attach the ZIP and
   `SHA256SUMS.txt`. Tick **Set as a pre-release** for previews (Stable installations ignore them; the Preview channel takes them).
6. Publish. Check from an installed copy: TV Settings › About & updates › Check for updates.

## Public or private repository

The updater reads `https://api.github.com/repos/<owner>/<name>/releases` without signing in, and the launcher never carries a GitHub
token. So:

* **Public repository**: works as is (60 unauthenticated API requests per hour per IP; a check uses one).
* **Private repository**: its releases are invisible to the updater ("The update source wasn't found"). Either make the source
  repository public, or create a small **public releases-only repository** (no source; only Releases with the ZIP and SHA256SUMS.txt)
  and point `-UpdateRepo` / Settings at that one.

## Before the first public push

* Don't make the existing private repository public: its history contains machine-specific paths (Windows user name) in `_work/`
  kits and old handoff notes, and the production inbox hostname in an old test. No credentials were found in it (see the v1.57
  handoff). Start the public repository from the clean export (`_release\source-1.57.0`) as a new repository instead.
* Choose a licence (none is set; without one others may read but not reuse the code).
* Third-party: SDL3 (zlib; the licence text ships in the ZIP), Microsoft Edge WebView2 SDK (Microsoft's licence; redistributable),
  the app icon and tag illustrations are the project's own. VNDB / Steam / IGDB / SteamGridDB images are fetched at runtime and are
  not in the repository or the ZIP.

## The update feed (1.59 and later)

* The feed is built in: `VNLibraryUpdateRepo` in `Directory.Build.props` (default `propaganda-lubvi/vn-library`) becomes assembly
  metadata. `VNLibrary.defaults.json` (`updateRepo`) or `settings.json` (`updateRepo`) override it; `"none"` turns updates off.
* The updater takes only published releases whose tag is a version (`vX.Y.Z`, `vX.Y.Z-preview.N`) and that carry
  `VNLibrary-win-x64-X.Y.Z.zip` from that same repository and tag, with a SHA-256 (GitHub's asset digest or `SHA256SUMS.txt`).
  Drafts, the auto-generated source archives, malformed entries and older or equal versions are skipped. Stable installations
  ignore pre-releases.
* The ZIP must hold the program files at its root (Package-VNLibrary.ps1 does this and checks it).
* Copies of 1.58.1 or older have no built-in feed: tell their users to extract the new ZIP over the old folder once, or to put
  `VNLibrary.defaults.json` with `{"updateRepo": "propaganda-lubvi/vn-library"}` beside `VNLibrary.exe`. Their updater can then
  install 1.59+ (the new version performs the swap).
