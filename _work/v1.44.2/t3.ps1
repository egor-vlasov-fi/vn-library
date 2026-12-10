param([string]$Exe = "", [string]$Name = "t3", [string]$Size = "Compact")
# v1.44.2 Choose avatar (order, thumbnails, round-crop confirm / back / use, Browse, missing file) and Background (Automatic two lines,
# Favorite VN screenshots, other titles, preview / back / use, Google Images, a picture on this PC, reset). Controller (focus + A, B)
# and mouse (click hook) paths. NO_LAUNCH: the browser is never opened (the URL is logged).
. "C:\Claude Projects\VN\_work\v1.44.2\h.ps1"
$D = New-Prof "$Name-$Size" "--keepapps --set 'tvIdleScreen=false;tvLastPage=Continue;tvUiSize=$Size'"
python "$W\played.py" $D | Out-Null
$pick = "$W\pick.jpg"
if (-not (Test-Path $pick)) { Copy-Item (Get-ChildItem "$D\cache\screenshots" -File | Where-Object Length -gt 100000 | Select-Object -First 1).FullName $pick }
$a2 = @{ Tv = $true; Env = @{ VNLIBRARY_DEBUG_PICK_IMAGE = $pick; VNLIBRARY_DEBUG_SLOWOPS = "1" } }; if ($Exe) { $a2.Exe = $Exe }
Start-V $D @a2
function Step([string]$what) { "--- $what" }
try {
    C "focus:My Profile*" 500; N Accept 2000
    # ----- avatar
    Step "avatar sheet"
    C "focus:Edit profile" 400; N Accept 900; C "focus:Choose avatar" 400; N Accept 1500
    L "TV sheet 'profile avatar' opened|library screenshot" 3
    [void](Shot "$Name-$Size-avatar-sheet")
    Step "screenshot → confirm → B back to the list"
    C "focus:Use a screenshot of*" 400; N Accept 1500
    L "avatar preview|sheet 'profile avatar confirm'" 2
    [void](Shot "$Name-$Size-avatar-confirm")
    N Back 1200; L "TV sheet 'profile avatar' opened" 1
    Step "confirm → Use (mouse click)"
    C "focus:Use a screenshot of*" 400; N Accept 1500; C "click:Use this picture as your avatar" 1500
    L "avatar set from" 1
    Step "poster → confirm → Esc back → Esc back → Esc"
    C "focus:My Profile*" 300; C "focus:Edit profile" 400; N Accept 900; C "focus:Choose avatar" 400; N Accept 1200
    C "focus:Use a game's poster" 400; N Accept 1200
    [void](Shot "$Name-$Size-avatar-posters")
    C "focus:Use the poster of Subarashiki*" 400; N Accept 1500
    [void](Shot "$Name-$Size-avatar-poster-confirm")
    C "key:Escape" 1000; L "TV sheet 'profile avatar games' opened" 1
    C "key:Escape" 1000; C "key:Escape" 1000; C "key:Escape" 1000
    L "TV sheet .* closed|avatar" 3
    Step "Browse (debug pick) → confirm → Use"
    C "focus:Edit profile" 400; N Accept 900; C "focus:Choose avatar" 400; N Accept 1200
    C "focus:Browse for a picture" 400; N Accept 1800; L "debug pick|avatar preview" 2
    C "focus:Use this picture as your avatar" 400; N Accept 1500; L "avatar set from browsed" 1
    Step "missing screenshot"
    C "focus:Edit profile" 400; N Accept 900; C "focus:Choose avatar" 400; N Accept 1200
    $victim = (Get-ChildItem "$D\screenshots" -Recurse -File | Sort-Object LastWriteTime -Descending | Select-Object -First 1).FullName
    Move-Item $victim "$W\gone.png" -Force
    C "focus:Use a screenshot of*" 400; N Accept 1500; L "not shown|isn't on this PC" 2
    Move-Item "$W\gone.png" $victim -Force
    C "key:Escape" 800; C "key:Escape" 800
    [void](Shot "$Name-$Size-avatar-done")
    # ----- background
    Step "background sheet"
    C "focus:Edit profile" 400; N Accept 900; C "focus:Choose background" 400; N Accept 1600
    [void](Shot "$Name-$Size-bg-sheet")
    Step "Google Images (Favorite VN)"
    C "focus:Search Google Images" 400; N Accept 800; L "Google Images|browser not opened" 2
    Step "Favorite VN screenshots → VNDB 2 → preview → B → VNDB 1 → preview → Use"
    C "focus:Screenshots from your Favorite VN*" 400; N Accept 2500
    [void](Shot "$Name-$Size-bg-favshots")
    C "focus:VNDB screenshot 2 of*" 400; N Accept 3000
    L "background preview" 1
    [void](Shot "$Name-$Size-bg-preview")
    N Back 1500; L "preview closed" 1
    [void](Shot "$Name-$Size-bg-afterback")
    C "focus:VNDB screenshot 1 of*" 400; N Accept 3000
    C "focus:Use this background" 400; N Accept 2000
    L "background →" 1
    [void](Shot "$Name-$Size-bg-applied")
    Step "other titles → Tsui → my screenshot → preview → Google (title) → Esc"
    C "focus:Edit profile" 400; N Accept 900; C "focus:Choose background" 400; N Accept 1200
    C "focus:Screenshots from other titles" 400; N Accept 1500
    [void](Shot "$Name-$Size-bg-titles")
    C "focus:Screenshots from Tsui*" 400; N Accept 1500
    C "focus:Search Google Images for*" 400; N Accept 800; L "Google Images|browser not opened" 2
    C "focus:My screenshot of*" 400; N Accept 2500
    C "key:Escape" 1500; L "preview closed" 1
    C "key:Escape" 800; C "key:Escape" 800; C "key:Escape" 800; C "key:Escape" 800
    Step "a picture on this PC (debug pick) → preview → Use (click)"
    C "focus:Edit profile" 400; N Accept 900; C "focus:Choose background" 400; N Accept 1200
    C "click:A picture on this PC" 2500; C "click:Use this background" 2000; L "background →" 1
    Step "reset to automatic"
    C "focus:Edit profile" 400; N Accept 900; C "focus:Choose background" 400; N Accept 1200
    C "focus:Reset background" 400; N Accept 2000; L "background →|Favorite VN" 2
    [void](Shot "$Name-$Size-bg-reset")
    N Back 1500
} finally { Stop-V }
"errors: " + ((Get-Content "$D\logs\vnlibrary.log" | Select-String "\[ERROR\]|Exception" | Select-Object -First 3) -join ' / ')
"slow UI ops: " + ((Get-Content "$D\logs\vnlibrary.log" | Select-String "slow|Slow" | Select-Object -Last 12 | % { $_.Line -replace '^\S+ (\S+) \[\w+\] ', '$1 ' }) -join "`n  ")
"favorite after: " + ((Get-Content "$D\settings.json" -Raw | ConvertFrom-Json).profileFavorite)
