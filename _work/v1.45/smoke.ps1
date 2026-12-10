param([string]$Exe = "C:\Claude Projects\VN\publish\VNLibrary-win-x64-v1.45.0-preview\VNLibrary.exe", [string]$Where = "1080", [string]$Size = "Default")
# v1.45 published-build smoke. 1080 = visible never-activated window on DISPLAY3 (no dialogs); g8 / lg = isolated desktop on that 4K display.
. "C:\Claude Projects\VN\_work\v1.45\h.ps1"
$tag = "$Where-$Size"
$D = New-Prof "s-$tag" "--set 'tvIdleScreen=false;activeShelf=vn;tvUiSize=$Size;gameTvLastPage=Library'"
python "$W\mkgames.py" $D "$W\p-t3" --fav | Out-Null
switch ($Where) {
    "1080" { Start-V $D -Tv -Exe $Exe | Out-Host }
    "g8"   { Start-I $D -Tv -Exe $Exe -Win "200,200,1440,880" | Out-Host }
    "lg"   { Start-I $D -Tv -Exe $Exe -Win "-5600,200,1440,880" | Out-Host }
}
try {
    "start: " + ((L "TV Mode on|scale" 2) -join ' | ')
    [void](Shot "s-$tag-1-vn")
    for ($i = 0; $i -lt 6; $i++) { C "key:F2" 1400 }
    "switches: " + ((L "Frames: shelf" 6) -join "`n  ")
    "swaps: " + ((L "Shelf: .* swap" 6 | % { ($_ -split 'swap ')[1] }) -join ', ')
    C "key:F2" 1800
    [void](Shot "s-$tag-2-games-library")
    N NextTab 700; N NextTab 700; N NextTab 1500
    [void](Shot "s-$tag-3-want")
    N NextTab 1500
    C "focus:gssearch" 300; C "settext:Search the game catalog=silent hill 3" 300; C "click:gsgo" 7000
    [void](Shot "s-$tag-4-discover")
    N Accept 4000
    [void](Shot "s-$tag-5-details")
    N Back 1200
    C "click:TvProfileButton" 2500
    [void](Shot "s-$tag-6-profile")
    "header: " + ((L "TV header" 2) -join ' | ')
} finally { Stop-V | Out-Host }
"errors: " + ((Get-Content "$D\logs\vnlibrary.log" | Select-String "\[ERROR\]|Exception" | Select-Object -First 3) -join ' / ')
"version: " + ((Get-Content "$D\logs\vnlibrary.log" | Select-String "starting" | Select-Object -First 1).Line)

