param([string]$Exe = "C:\Claude Projects\VN\src\VNLibrary\bin\Debug\net10.0-windows\win-x64\VNLibrary.exe", [string]$Name = "t5", [string]$Tag = "dbg")
# v1.45 My Profile per shelf + return routes + shelf switching with games and artwork (isolated desktop, every exe FakeGame).
. "C:\Claude Projects\VN\_work\v1.45\h.ps1"
$fav = "entry:c20221ea-7822-4116-a5e4-dde63b5355a4"
$D = New-Prof "$Name" "--set 'tvIdleScreen=false;activeShelf=games;gameTvLastPage=Library;profileFavoriteGame=$fav'"
python "$W\mkgames.py" $D "$W\p-t3" --fav
Start-I $D -Tv -Exe $Exe -Launch
function WhereF([string]$t) { C "where:$t" 300; ((L "Debug where" 1) -join '') }
try {
    "start: " + ((L "Shelf:|TV Mode opened" 2) -join ' | ')
    C "click:TvProfileButton" 2500
    "profile: " + ((L "My Profile \(" 1) -join '')
    [void](Shot "$Name-$Tag-1-profile-games")
    # Favorites tile → collection → Details → B → collection → B → profile
    C "click:proffavorites" 2500
    WhereF "favorites opened"
    N Details 2500
    "details: " + ((L "Game Details:" 1) -join '')
    N Back 1500; WhereF "B from Details"
    N Back 2500; WhereF "B from collection"
    # Favorite Game poster → Details → B → profile on that tile
    C "click:proffav" 2500; "fav details: " + ((L "Game Details:" 1) -join '')
    N Back 2500; WhereF "B from favorite Details"
    # Want to play tile → page → B → profile
    C "click:profgwant" 2500; WhereF "want opened"
    N Back 2500; WhereF "B from Want to play"
    N Back 2000
    # switch shelves with artwork shown; VN profile keeps its own favorite
    K 0x71 2500
    "switch 1: " + ((L "Shelf:|Frames: shelf" 3) -join ' | ')
    C "click:TvProfileButton" 2500
    [void](Shot "$Name-$Tag-2-profile-vn")
    "vn profile: " + ((L "My Profile \(" 1) -join '')
    N Back 1500
    for ($i = 0; $i -lt 4; $i++) { K 0x71 1500 }
    "switch x4: " + ((L "Frames: shelf" 4) -join ' | ')
    "slow ops: " + ((L "Slow UI|slow op" 3) -join ' | ')
} finally { Stop-V }
"errors: " + ((Get-Content "$D\logs\vnlibrary.log" | Select-String "\[ERROR\]|Exception" | Select-Object -First 5) -join ' / ')


