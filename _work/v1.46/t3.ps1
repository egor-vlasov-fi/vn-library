param([string]$Exe = "C:\Claude Projects\VN\src\VNLibrary\bin\Debug\net10.0-windows\win-x64\VNLibrary.exe", [string]$Tag = "new", [string]$Size = "Compact", [string]$Rect = "")
# v1.46 long titles in the game sheets / dialogs: Favorite Game picker, Link a game in your library, Add a local game dialog.
. "C:\Claude Projects\VN\_work\v1.46\h.ps1"
$Long = "Silent Hill 2: Enhanced Edition - Born from a Wish, Director's Cut Restoration with Every Community Patch and Widescreen Fix Applied"
$Mid = "Silent Hill 3: Restored Edition with Enhanced Audio"
$D = New-Prof "long-$Tag-$Size" "--set 'tvIdleScreen=false;activeShelf=games;gameTvLastPage=WantToRead;tvUiSize=$Size'"
python "$W\mkgames.py" $D "C:\Claude Projects\VN\_work\v1.45\p-t3" | Out-Null
python -c "import json,sys;p=sys.argv[1]+'/games.json';g=json.load(open(p,encoding='utf-8'));g['entries'][0]['title']=sys.argv[2];g['entries'][1]['title']=sys.argv[3];g['want']=[{'id':'gog:1141086411','title':'Silent Hill 4: The Room','year':2004,'addedUtc':'2026-12-10T10:00:00Z','origin':'phone'}];json.dump(g,open(p,'w',encoding='utf-8'),indent=1)" $D $Long $Mid
$envs = @{}; if ($Rect) { $envs["VNLIBRARY_DEBUG_TV_RECT"] = $Rect }
Start-I $D -Tv -Exe $Exe -Env $envs
$k = "$Tag-$Size$(if ($Rect) {'-1080'})"
try {
    "== Favorite Game picker"
    C "click:TvProfileButton" 2500
    C "click:Edit profile" 1800
    C "click:Choose Favorite Game" 1800
    C "where:fav" 300; "  focus: " + ((L "Debug where \(fav\)" 1) -join '' -replace '.*focus ', '')
    N Down 500; N Down 700
    C "where:fav2" 300; "  focus: " + ((L "Debug where \(fav2\)" 1) -join '' -replace '.*focus ', '')
    [void](Shot "long-$k-1-favorite")
    N Back 800; N Back 800; N Back 1500
    "== Want to play › Details › Link a game in your library"
    C "click:TV Want to play" 2000
    C "click:Silent Hill 4: The Room*" 3000
    C "click:gda-linkentry" 1800
    [void](Shot "long-$k-2-link")
    N Down 500
    [void](Shot "long-$k-3-link-moved")
    N Back 800; N Back 1500
    "== Library › Add a game › Add a local game (long title typed)"
    C "click:TV Library" 2000
    C "pickexe:C:\Claude Projects\VN\tools\VNLibrary.FakeGame\bin\Debug\net10.0-windows\win-x64\FakeGame.exe" 300
    C "click:gsadd" 1500
    [void](Shot "long-$k-4-addsheet")
    C "click:Add a local game*" 2500
    C "settext:TitleBox=$Long" 400
    C "focus:SaveButton" 400
    N Left 400; N Right 600
    C "where:dialog" 300; "  dialog focus: " + ((L "Debug where \(dialog\)" 1) -join '' -replace '.*focus ', '')
    [void](Shot "long-$k-5-dialog")
    C "click:Cancel" 1200
    [void](Shot "long-$k-6-header")
    "sheets: " + ((L "TV sheet '" 4) -join "`n   ")
    "errors: " + ((Get-Content "$D\logs\vnlibrary.log" | Select-String "\[ERROR\]|Exception" | Select-Object -First 3) -join ' / ')
} finally { Stop-V }
