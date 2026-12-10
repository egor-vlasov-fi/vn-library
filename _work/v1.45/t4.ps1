param([string]$Exe = "C:\Claude Projects\VN\src\VNLibrary\bin\Debug\net10.0-windows\win-x64\VNLibrary.exe", [string]$Name = "t4", [string]$Tag = "dbg")
# v1.45 first usable flow: Search → Want to play → link a local executable → Play (FakeGame, really launched, isolated desktop).
# Every VN entry in the profile is FakeGame too (mk.py), so -Launch can't start a real game.
. "C:\Claude Projects\VN\_work\v1.45\h.ps1"
$Fake = "C:\Claude Projects\VN\tools\VNLibrary.FakeGame\bin\Debug\net10.0-windows\win-x64\FakeGame.exe"
$D = New-Prof "$Name" "--set 'tvIdleScreen=false;activeShelf=games;gameTvLastPage=Discover'"
Start-I $D -Tv -Exe $Exe -Launch
try {
    "start: " + ((L "TV Mode opened|Shelf:" 2) -join ' | ')
    C "focus:gssearch" 400
    C "settext:Search the game catalog=silent hill 2" 300
    C "click:gsgo" 8000
    "search: " + ((L "Game Shelf: 'silent" 1) -join '')
    C "focus:Silent Hill 2, 2024" 500
    N Accept 5000
    "details: " + ((L "Game Details:|cached from" 2) -join ' | ')
    C "click:gda-save" 1500
    "saved: " + ((L "saved to Want to play" 1) -join '')
    C "pickexe:$Fake" 300
    C "click:gda-link" 3000
    C "settext:ArgsBox=--seconds 4" 300
    [void](Shot "$Name-$Tag-1-dialog")
    C "click:SaveButton" 4000
    "linked: " + ((L "local game '|matched to" 2) -join ' | ')
    C "where:after link" 300; (L "Debug where" 1)
    [void](Shot "$Name-$Tag-2-details-installed")
    C "click:gda-play" 1000
    "play: " + ((L "^.{24}Play |Launch|session|started" 3) -join ' | ')
    Start-Sleep 9
    "after game: " + ((L "ended|returned|exited|focus back|Session" 4) -join ' | ')
    C "where:after game" 300; (L "Debug where" 1)
    N Down 600; N Down 600
    C "where:shots" 300; (L "Debug where" 1)
    [void](Shot "$Name-$Tag-3-shots-focus")
    N Accept 1500; [void](Shot "$Name-$Tag-4-big"); N Back 800
    N Back 1500
    C "where:after B" 300; (L "Debug where" 1)
    N PrevTab 1500
    [void](Shot "$Name-$Tag-5-want")
    "want: " + ((L "TV Mode: Game Shelf" 1) -join '')
    N NextTab 800; N PrevTab 800; N PrevTab 1200   # Continue
    [void](Shot "$Name-$Tag-6-continue")
} finally { Stop-V }
$g = Get-Content "$D\games.json" -Raw | ConvertFrom-Json
foreach ($e in $g.entries) { $m = $g.meta | ? { $_.entryId -eq $e.id }; "  {0} [{1}] exe={2} args='{3}' cat={4} year={5} played={6} secs={7}" -f $e.title, $e.edition, $e.exePath, $e.arguments, $m.catalogId, $m.year, $e.lastPlayedUtc, $e.playTimeSeconds }
foreach ($w in $g.want) { "  want {0} {1} entry={2}" -f $w.id, $w.title, $w.entryId }
"errors: " + ((Get-Content "$D\logs\vnlibrary.log" | Select-String "\[ERROR\]|Exception" | Select-Object -First 5) -join ' / ')
