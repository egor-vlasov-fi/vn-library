param([string]$Exe = "C:\Claude Projects\VN\src\VNLibrary\bin\Debug\net10.0-windows\win-x64\VNLibrary.exe", [string]$Tag = "new")
# v1.46 on-screen keyboard: Game Shelf "Search games" (fresh open, moving, B, reopen with a query while results arrive, Done)
# and VN Library's search keyboard (typing with live results). Isolated desktop, NO_LAUNCH, FakeGame profile.
. "C:\Claude Projects\VN\_work\v1.46\h.ps1"
$D = New-Prof "osk-$Tag" "--set 'tvIdleScreen=false;activeShelf=games;gameTvLastPage=Discover'"
python "$W\mkgames.py" $D "C:\Claude Projects\VN\_work\v1.45\p-t3" | Out-Null
Start-I $D -Tv -Exe $Exe
function Wh([string]$w) { C "where:$w" 400; ((L "Debug where \($([regex]::Escape($w))\)" 1) -join '') -replace '.*: focus ', "  $w -> " }
try {
    "== Game Shelf: fresh open"
    C "focus:gssearch" 600
    N Accept 1500
    Wh "fresh open"
    [void](Shot "osk-$Tag-1-open")
    N Right 400; N Down 400
    Wh "Right, Down"
    [void](Shot "osk-$Tag-2-moved")
    N Back 900
    Wh "closed with B"
    "== search 'half life', Done, reopen at once while the results arrive"
    C "settext:Search the game catalog=half life" 300
    N Accept 900
    N Window 250
    Wh "after Done"
    N Accept 900
    Wh "reopened (query kept)"
    Start-Sleep 8
    Wh "after results arrived"
    N Right 400
    Wh "Right after results"
    [void](Shot "osk-$Tag-3-reopened")
    N Back 900
    Wh "closed with B (2)"
    "== Done path"
    N Accept 900
    N Window 9000
    Wh "Done, results shown"
    "== VN Library search keyboard (live results)"
    C "key:F2" 3000
    C "click:TV Library" 1800
    C "focus:TV search library" 600
    N Accept 1200
    Wh "VN open"
    N Accept 1500
    N Right 400
    N Accept 1500
    Wh "VN typed q,w"
    [void](Shot "osk-$Tag-4-vn")
    N Window 900
    Wh "VN Done"
    "log: " + ((L "On-screen keyboard" 12) -join "`n     ")
    "errors: " + ((Get-Content "$D\logs\vnlibrary.log" | Select-String "\[ERROR\]|Exception" | Select-Object -First 3) -join ' / ')
} finally { Stop-V }
