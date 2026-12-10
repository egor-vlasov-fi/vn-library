param([string]$Exe = "C:\Claude Projects\VN\src\VNLibrary\bin\Debug\net10.0-windows\win-x64\VNLibrary.exe", [string]$Tag = "new", [switch]$NoKey)
# v1.48 Steam games: Off / Installed / All owned (isolated desktop, NO_LAUNCH). Installed = this PC's real Steam libraries (read-only scan);
# All owned = a local stand-in for IPlayerService/GetOwnedGames (fakesteam.py), because no Steam Web API key exists on this PC.
. "C:\Claude Projects\VN\_work\v1.48\h.ps1"
$D = New-Prof "st-$Tag$(if ($NoKey) {'-nokey'})" "--keepapps --set 'tvIdleScreen=false;activeShelf=games;gameTvLastPage=Library;tvUiSize=Compact'"
python -I "$W\mkgs.py" $D | Out-Null
if (-not $NoKey) {
    Add-Type -AssemblyName System.Security
    $bytes = [Text.Encoding]::UTF8.GetBytes("0123456789ABCDEF0123456789ABCDEF")   # a dummy key: only the stand-in ever sees it
    [IO.File]::WriteAllBytes("$D\steam-web.key", [Security.Cryptography.ProtectedData]::Protect($bytes, $null, 'CurrentUser'))
}
$mode = "$W\fakesteam-mode.txt"; "ok" | Set-Content $mode -NoNewline
$srv = Start-Process python -ArgumentList "-I `"$W\fakesteam.py`" 8873 `"$mode`"" -PassThru -WindowStyle Hidden -RedirectStandardError "$W\fakesteam-err.log"
function Lg([string]$p, [int]$n = 1) { "  " + ((L $p $n) -join "`n  ") }
function G { $g = Get-Content "$D\games.json" -Raw | ConvertFrom-Json; "  games.json: entries [" + (($g.entries | % title) -join ', ') + "], want " + $g.want.Count + ", meta " + $g.meta.Count }
G
Start-I $D -Tv -Exe $Exe -Env @{ VNLIBRARY_DEBUG_STEAM_API = "http://127.0.0.1:8873" }
try {
    Start-Sleep 3
    C "click:TvTabLibrary" 1500
    "== Installed"
    C "click:gssteam" 1500
    [void](Shot "st-$Tag-1-sheet")
    C "click:Installed Steam games" 6000; Lg "Steam games Installed|Steam view cards" 2
    C "click:TvLibraryViewButton" 300
    [void](Shot "st-$Tag-2-installed")
    "== All owned"
    C "click:gssteam" 1500; C "click:All owned Steam games" 8000; Lg "Steam games All owned|Steam view cards" 2
    [void](Shot "st-$Tag-3-owned")
    C "click:TV Want to play" 2500
    [void](Shot "st-$Tag-4-want-tf2")
    C "click:Team Fortress 2, 2007*" 4000; Lg "Game Details: wd:" 1
    [void](Shot "st-$Tag-5-tf2-details")
    C "where:tf2" 300; Lg "Debug where \(tf2\)"
    N Accept 1500; Lg "Install in Steam" 1
    N Back 1500
    "== refresh twice (no duplicates), then Steam unreachable (last list kept)"
    C "click:TvTabLibrary" 1500
    C "click:gssteam" 1200; C "click:Refresh Steam games" 6000; Lg "Steam view cards" 1
    "fail" | Set-Content $mode -NoNewline
    C "click:gssteam" 1200; C "click:Refresh Steam games" 6000; Lg "Steam games All owned|Steam view cards" 2
    [void](Shot "st-$Tag-6-unreachable")
    "== Off"
    "ok" | Set-Content $mode -NoNewline
    C "click:gssteam" 1200; C "click:Steam games off" 3000; Lg "Steam games Off|Steam view cards" 2
    [void](Shot "st-$Tag-7-off")
} finally { Stop-V; Stop-Process -Id $srv.Id -ErrorAction SilentlyContinue }
G
"stand-in requests:"; Get-Content "$W\fakesteam-err.log" | Select-Object -Last 6
"key in logs/json? " + [bool](Select-String -Path "$D\logs\*", "$D\*.json" -Pattern "0123456789ABCDEF" -Quiet)
"errors: " + ((Get-Content "$D\logs\vnlibrary.log" | Select-String "\[ERROR\]|Exception" | Select-Object -First 5) -join ' / ')
