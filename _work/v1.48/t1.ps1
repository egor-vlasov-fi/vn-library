param([string]$Exe = "C:\Claude Projects\VN\src\VNLibrary\bin\Debug\net10.0-windows\win-x64\VNLibrary.exe", [string]$Tag = "new", [string]$Size = "Compact", [string]$Rect = "")
# v1.48 Game Shelf smoke on the isolated desktop (copy of the live profile, every game a FakeGame, NO_LAUNCH): typing in the catalog search,
# I outside a field, Add to Game Shelf, poster fit, Details (gallery, counter, last screenshot, viewer, Read more, More actions), Remove.
. "C:\Claude Projects\VN\_work\v1.48\h.ps1"
$D = New-Prof "gs-$Tag-$Size" "--set 'tvIdleScreen=false;activeShelf=games;gameTvLastPage=Discover;tvUiSize=$Size'"
python -I "$W\mkgs.py" $D | Out-Host
$envs = @{}; if ($Rect) { $envs["VNLIBRARY_DEBUG_TV_RECT"] = $Rect }
Start-I $D -Tv -Exe $Exe -Env $envs
$k = "$Tag-$Size$(if ($Rect) {'-1080'})"
function Lg([string]$p, [int]$n = 1) { "  " + ((L $p $n) -join "`n  ") }
try {
    Start-Sleep 3
    "== 1. Typing in Game Shelf's catalog search (Discover)"
    C "focus:gssearch" 600
    foreach ($vk in 0x53,0x49,0x4C,0x45,0x4E,0x54,0x20,0x48,0x49,0x4C,0x4C) { K $vk 120 }   # posted WM_KEYDOWN: s i l e n t ␠ h i l l
    C "where:posted" 300; Lg "Debug where \(posted\)"
    C "settext:Search the game catalog=" 300
    C "type:Silent Hill" 600; Lg "Debug type"
    C "type: II ii" 400; Lg "Debug type"
    C "key:Back" 300; C "key:Left" 300; C "key:Home" 300; C "key:Delete" 300
    C "type:X" 300; Lg "Debug type"
    [void](Shot "gs-$k-1-search-typed")
    "== 2. I outside a field opens Details (Want to play poster)"
    C "click:TV Want to play" 2000
    C "focus:Cyberpunk 2077, 2020*" 600
    C "key:I" 2500; Lg "Game Details: |Debug key: I"
    N Back 1500
    "== 3. Want to play posters (portrait fills, wide art contained)"
    [void](Shot "gs-$k-3-want-posters")
    "== 4. Details: Cyberpunk 2077"
    C "click:Cyberpunk 2077, 2020*" 3500
    [void](Shot "gs-$k-4-details")
    Lg "Game Details: (backdrop|\d+ screenshot)" 2
    C "where:d0" 300; Lg "Debug where \(d0\)"
    N Right 700; C "where:d1" 300; Lg "Debug where \(d1\)"
    1..12 | % { N Right 250 }
    C "where:last" 300; Lg "Debug where \(last\)"
    [void](Shot "gs-$k-5-last-thumb")
    N Accept 1500; Lg "Game Details: (screenshot viewer|viewer shows)" 2
    [void](Shot "gs-$k-6-viewer-last")
    N Right 600; Lg "viewer Right at the|viewer shows" 1
    N Left 1200; Lg "viewer shows" 1
    N Back 900
    "   mouse path: click the 10th thumbnail, then the viewer's Previous / Next arrows"
    C "click:Screenshot 10 of 10" 1500; Lg "screenshot viewer" 1
    C "click:Previous screenshot" 1000; C "click:Next screenshot" 1200; C "click:Next screenshot" 800; Lg "viewer (shows|mouse at)" 3
    [void](Shot "gs-$k-7-viewer-mouse")
    N Back 900
    N Details 1500; Lg "Read more" 1
    [void](Shot "gs-$k-8-readmore")
    N Back 900
    N Menu 1500; Lg "More actions \(X\)" 1
    [void](Shot "gs-$k-9-more")
    N Back 900
    N Back 1500
    "== 5. Add to Game Shelf"
    C "click:TvTabLibrary" 2000
    C "click:gsadd" 1500; Lg "TV sheet columns" 1
    [void](Shot "gs-$k-10-add")
    N Down 400
    [void](Shot "gs-$k-11-add-row2")
    N Back 1000
    "== 6. Silent Hill 2 (local card): Details, More actions, Remove from Game Shelf"
    C "gdentry:Silent Hill 2" 2500
    [void](Shot "gs-$k-12-sh2-details")
    C "click:gda-more" 1500
    [void](Shot "gs-$k-13-sh2-more")
    C "click:Remove from Game Shelf…" 1500
    [void](Shot "gs-$k-14-sh2-confirm")
    C "where:confirm" 300; Lg "Debug where \(confirm\)"
    C "click:Remove Silent Hill 2 from Game Shelf" 2500
    Lg "Game Shelf: 'Silent Hill 2' removed|after removing" 2
    [void](Shot "gs-$k-15-after-remove")
} finally { Stop-V }
$g = Get-Content "$D\games.json" -Raw | ConvertFrom-Json
"games.json after: entries [" + (($g.entries | % title) -join ', ') + "], want " + $g.want.Count + " [" + (($g.want | % title) -join ', ') + "]"
"FakeGame still there: " + (Test-Path "C:\Claude Projects\VN\tools\VNLibrary.FakeGame\bin\Debug\net10.0-windows\win-x64\FakeGame.exe")
"errors: " + ((Get-Content "$D\logs\vnlibrary.log" | Select-String "\[ERROR\]|Exception" | Select-Object -First 5) -join ' / ')
