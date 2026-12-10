param([string]$Exe = "C:\Claude Projects\VN\src\VNLibrary\bin\Debug\net10.0-windows\win-x64\VNLibrary.exe", [string]$Name = "t2", [string]$Tag = "dbg", [switch]$Keep)
# v1.45 stage 2 smoke: header switch (click, A, F2), Game Shelf Library / Discover search / Want to play, switch back keeps VN state.
. "C:\Claude Projects\VN\_work\v1.45\h.ps1"
$D = New-Prof "$Name" "--set 'tvIdleScreen=false;tvLastPage=Library'"
Start-I $D -Tv -Exe $Exe
try {
    "start: " + ((L "Start mode|Game Shelf:" 2) -join ' | ')
    [void](Shot "$Name-$Tag-01-vn")
    C "click:TvShelfSwitch" 1800
    "switch: " + ((L "Shelf:" 2) -join ' | ')
    [void](Shot "$Name-$Tag-02-games-library")
    N NextTab 600; N NextTab 600; N NextTab 900; N NextTab 1200
    "tab: " + ((L "TV Mode: Game Shelf" 1) -join '')
    C "focus:gssearch" 400
    C "settext:Search the game catalog=silent hill 2" 300
    C "click:Search" 9000
    "search: " + ((L "Game Shelf: 'silent" 1) -join '')
    [void](Shot "$Name-$Tag-03-discover")
    C "where:after search" 300; (L "Debug where" 1)
    N Accept 3500
    "details: " + ((L "Game Details:|Game Shelf: wd" 3) -join ' | ')
    [void](Shot "$Name-$Tag-04-details")
    C "where:details" 300; (L "Debug where" 1)
    N Accept 1500
    "save: " + ((L "Want to play" 2) -join ' | ')
    N Back 1200
    C "where:after B" 300; (L "Debug where" 1)
    N PrevTab 1500
    [void](Shot "$Name-$Tag-05-want")
    "want: " + ((L "TV Mode: Game Shelf" 1) -join '')
    K 0x71 2000   # F2 back to VN Library
    "F2: " + ((L "Shelf:" 2) -join ' | ')
    C "where:after F2" 300; (L "Debug where" 1)
    [void](Shot "$Name-$Tag-06-vn-again")
} finally { if (-not $Keep) { Stop-V } }
"errors: " + ((Get-Content "$D\logs\vnlibrary.log" | Select-String "\[ERROR\]|Exception" | Select-Object -First 5) -join ' / ')
