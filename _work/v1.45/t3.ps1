param([string]$Exe = "C:\Claude Projects\VN\src\VNLibrary\bin\Debug\net10.0-windows\win-x64\VNLibrary.exe", [string]$Name = "t3", [string]$Tag = "dbg")
# v1.45 Silent Hill acceptance (isolated profile, NO_LAUNCH): add the REAL executables as local games (never started), match them.
#  SH2 Enhanced Edition → the original Silent Hill 2 (wd:Q752835), edition label and executable kept; the 2024 remake stays a separate result.
#  SH3 → wd:Q837338 (no store has it); executable kept.
. "C:\Claude Projects\VN\_work\v1.45\h.ps1"
$D = New-Prof "$Name" "--set 'tvIdleScreen=false;activeShelf=games;gameTvLastPage=Library'"
function AddGame([string]$exePath, [string]$title, [string]$label, [switch]$first) {
    C "pickexe:$exePath" 300
    $target = if ($first) { "TvAddButton" } else { "gsadd" }
    C "click:$target" 1500
    C "click:Add a local game" 2500
    C "settext:TitleBox=$title" 400
    [void](Shot "$Name-$Tag-$label-1-dialog")
    C "click:SaveButton" 3000
    "  added: " + ((L "local game '" 1) -join '')
    "  details: " + ((L "Game Details:" 1) -join '')
}
function MatchTo([string]$label, [string]$pick) {
    C "click:gda-match" 1500
    "  osk: " + ((L "On-screen keyboard|OSK" 1) -join '')
    N Window 9000   # ≡ Done on the on-screen keyboard: searches
    "  results: " + ((L "Game Shelf: match" 1) -join '')
    [void](Shot "$Name-$Tag-$label-2-results")
    C "click:Use $pick" 9000
    "  matched: " + ((L "matched to" 1) -join '')
    [void](Shot "$Name-$Tag-$label-3-details")
}
Start-I $D -Tv -Exe $Exe
try {
    "start: " + ((L "Start mode|Shelf:|TV Mode opened" 3) -join ' | ')
    "== SH2 Enhanced Edition"
    AddGame "C:\Games\SH_2_DC\sh2pc.exe" "Silent Hill 2: Enhanced Edition" "sh2" -first
    MatchTo "sh2" "Silent Hill 2 (2001)"
    C "click:gda-play" 2500
    "  play: " + ((L "Play|launch|NO_LAUNCH|dry run" 2) -join ' | ')
    N Back 1500
    "== SH3"
    AddGame "C:\Games\SH3\sh3.exe" "Silent Hill 3" "sh3"
    MatchTo "sh3" "Silent Hill 3 (2003)"
    N Back 1500
    [void](Shot "$Name-$Tag-library")
} finally { Stop-V }
"games.json:"
$g = Get-Content "$D\games.json" -Raw | ConvertFrom-Json
foreach ($e in $g.entries) { $m = $g.meta | ? { $_.entryId -eq $e.id }; "  {0} [{1}] exe={2} args='{3}' dir='{4}' cat={5} year={6} cover={7}" -f $e.title, $e.edition, $e.exePath, $e.arguments, $e.workingDirectory, $m.catalogId, $m.year, $e.coverFile }
"library.json has games? " + [bool]((Get-Content "$D\library.json" -Raw) -match 'sh2pc|sh3\.exe')
"errors: " + ((Get-Content "$D\logs\vnlibrary.log" | Select-String "\[ERROR\]|Exception" | Select-Object -First 5) -join ' / ')
