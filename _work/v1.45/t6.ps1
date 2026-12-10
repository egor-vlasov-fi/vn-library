param([string]$Exe = "C:\Claude Projects\VN\src\VNLibrary\bin\Debug\net10.0-windows\win-x64\VNLibrary.exe", [string]$Name = "t6", [string]$Tag = "dbg")
# v1.45 offline (VNLIBRARY_DEBUG_OFFLINE: every catalog/VNDB request fails): cached Details, search fails softly, a game added by hand,
# then linked to the existing library game (no duplicate). Isolated desktop, FakeGame only.
. "C:\Claude Projects\VN\_work\v1.45\h.ps1"
$D = New-Prof "$Name" "--set 'tvIdleScreen=false;activeShelf=games;gameTvLastPage=Library'"
python "$W\mkgames.py" $D "$W\p-t3"
Start-I $D -Tv -Exe $Exe -Launch -Env @{ VNLIBRARY_DEBUG_OFFLINE = "1" }
function WhereF([string]$t) { C "where:$t" 300; ((L "Debug where" 1) -join '') }
try {
    C "focus:Silent Hill 3*" 500; WhereF "cover"
    N Details 3000
    "details: " + ((L "Game Details:" 2) -join ' | ')
    [void](Shot "$Name-$Tag-1-offline-details")
    N Back 1500
    N NextTab 500; N NextTab 500; N NextTab 500; N NextTab 1500
    C "settext:Search the game catalog=silent hill 4" 300
    C "click:gsgo" 6000
    "search: " + ((L "Game catalog:|Game Shelf: 'silent" 4) -join ' | ')
    [void](Shot "$Name-$Tag-2-offline-search")
    C "click:gsmanual" 1500
    N Window 2500    # keep the prefilled title (≡ Done)
    "manual: " + ((L "saved to Want to play" 1) -join '')
    WhereF "want page"
    N Accept 2500
    "manual details: " + ((L "Game Details:" 1) -join '')
    C "click:gda-linkentry" 1500
    C "click:Link to Silent Hill 3" 2500
    "linked: " + ((L "linked to the existing|no new entry" 1) -join '')
    [void](Shot "$Name-$Tag-3-linked")
    N Back 1500
    [void](Shot "$Name-$Tag-4-want")
} finally { Stop-V }
$g = Get-Content "$D\games.json" -Raw | ConvertFrom-Json
"entries: $($g.entries.Count) (" + (($g.entries | % title) -join ', ') + ")"
foreach ($w in $g.want) { "  want {0} '{1}' entry={2}" -f $w.id, $w.title, $w.entryId }
"errors: " + ((Get-Content "$D\logs\vnlibrary.log" | Select-String "\[ERROR\]|Exception" | Select-Object -First 5) -join ' / ')
