param([string]$Exe = "C:\Claude Projects\VN\src\VNLibrary\bin\Debug\net10.0-windows\win-x64\VNLibrary.exe", [string]$Igdb = "real", [string]$Tag = "live")
# v1.47 Windows smoke (isolated desktop, isolated copy of the user's Game Shelf cards, inert executables, NO_LAUNCH): IGDB search through
# the local service, remake Details, rematch SH2 Enhanced Edition → Silent Hill 2 (2001), Refresh, SH3 → Silent Hill 3 (2003), phone
# sync with no duplicates. Everything a match must keep is printed before and after.
. "C:\Claude Projects\VN\_work\v1.47\h.ps1"
. "C:\Claude Projects\VN\_work\v1.47\srv.ps1"
$D = "$W\p-sh-$Tag"
python -I "$W\mk.py" $D --set "tvIdleScreen=false;activeShelf=games;gameTvLastPage=Discover" | Out-Host
python -I "$W\mkigdb.py" $D 2>$null | Out-Host
function Cards([string]$when) {
    $g = Get-Content "$D\games.json" -Raw | ConvertFrom-Json
    foreach ($e in $g.entries) { $m = $g.meta | ? { $_.entryId -eq $e.id }
        "  [$when] {0} [{1}] exe={2} args='{3}' dir={4} ctrl={5}/{6} remap={7} played={8}s last={9} fav={10} cover={11} coverManual={12} cat={13} also={14} year={15}" -f $e.title, $e.edition, (Split-Path $e.exePath -Leaf), $e.arguments, (Split-Path $e.workingDirectory -Leaf), $e.steamControllerMode, $e.steamInputDisabledConfirmed, $e.remapperEnabled, $e.playTimeSeconds, $e.lastPlayedUtc, $e.favorite, $e.coverFile, $m.coverManual, $m.catalogId, ($m.alsoIds -join ','), $m.year }
    "  [$when] want: " + (($g.want | % { "$($_.id) $($_.title) ($($_.year))" }) -join '; ')
}
Start-Srv -Fresh -Igdb $Igdb
(P code | ConvertFrom-Json) | Set-Content "$W\code.txt" -NoNewline
& "C:\Claude Projects\VN\_work\v1.42\setkey.ps1" -Profile $D -CodeFile "$W\code.txt" | Out-Null
Cards "before"
Start-I $D -Tv -Exe $Exe
try {
    Start-Sleep 4
    "== Search: Silent Hill 2 Enhanced Edition"
    C "settext:Search the game catalog=Silent Hill 2 Enhanced Edition" 300
    C "click:gsgo" 9000
    "  " + ((L "Game catalog: '|Game Shelf: 'Silent" 2) -join "`n  ")
    [void](Shot "$Tag-1-search-sh2")
    "== Remake Details"
    C "click:Silent Hill 2, 2024" 9000
    "  " + ((L "Game Details:|cached from|screenshot" 3) -join "`n  ")
    [void](Shot "$Tag-2-remake-details")
    N Back 1500
    "== Rematch SH2 Enhanced Edition"
    C "gdentry:Silent Hill 2" 2500
    [void](Shot "$Tag-3-sh2-before")
    C "click:gda-match" 1500
    N Window 10000
    "  " + ((L "Game Shelf: match" 1) -join '')
    [void](Shot "$Tag-4-sh2-results")
    C "click:Use Silent Hill 2 (2001)" 10000
    "  " + ((L "matched to|cached from" 2) -join "`n  ")
    [void](Shot "$Tag-5-sh2-matched")
    "== Refresh SH2"
    C "click:gda-refresh" 8000
    "  " + ((L "matched to|refresh refused" 1) -join '')
    N Back 1500
    "== Match SH3"
    C "gdentry:Silent Hill 3" 2500
    C "click:gda-match" 1500
    N Window 10000
    "  " + ((L "Game Shelf: match" 1) -join '')
    C "click:Use Silent Hill 3 (2003)" 10000
    "  " + ((L "matched to|cached from" 2) -join "`n  ")
    [void](Shot "$Tag-6-sh3-matched")
    N Back 1500
    "== Reopen SH2 Details 3x (cache)"
    $before = (P health | ConvertFrom-Json).catalog
    1..3 | % { C "gdentry:Silent Hill 2" 2500; N Back 1200 }
    $after = (P health | ConvertFrom-Json).catalog
    "  service IGDB requests before/after: $($before.igdbRequests) / $($after.igdbRequests) (state $($after.igdb)); launcher fetches: " + ((Get-Content "$D\logs\vnlibrary.log" | Select-String "igdb:481 .*cached from").Count)
    "== Phone: sync, then the Mini App adds"
    C "click:TvPhoneSyncButton" 5000
    "  " + ((L "Want to play shared|Game Shelf phone: sync" 2) -join "`n  ")
    "  phone search SH2: " + (P search "Silent Hill 2")
    "  phone add SH2 (2001): " + (P add igdb:481 "Silent Hill 2")
    "  phone add SH3 (2003): " + (P add igdb:482 "Silent Hill 3")
    "  phone add SH2 remake: " + (P add igdb:222341 "Silent Hill 2")
    C "click:TvPhoneSyncButton" 6000
    "  " + ((L "Game Shelf phone: #" 3) -join "`n  ")
    "  phone queue: " + (P queue)
    [void](Shot "$Tag-7-library")
} finally { Stop-V; Stop-Srv | Out-Null }
Cards "after"
"errors: " + ((Get-Content "$D\logs\vnlibrary.log" | Select-String "\[ERROR\]|Exception" | Select-Object -First 5) -join ' / ')
"secret in launcher files? " + [bool](Select-String -Path "$D\logs\*", "$D\*.json" -Pattern "IGDB_CLIENT_SECRET|client_secret" -Quiet)
