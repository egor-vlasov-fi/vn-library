param([string]$Exe = "C:\Claude Projects\VN\publish\VNLibrary-win-x64-v1.44.1-preview\VNLibrary.exe", [string]$Name = "t8", [string]$Tag = "v1441", [string]$Screen = "\\.\DISPLAY2", [string]$Win = "-5600,200,1440,880", [string]$Size = "Default")
# v1.44.2 item 4: the Higurashi part menu (Want to read › Umineko › Details › Series › Higurashi part › A) in a VISIBLE TV window on the LG
# (user allowed), never activated; captured from the display output itself (DXGI duplication, 3840x2160): settled, and while it opens.
. "C:\Claude Projects\VN\_work\v1.44.2\h.ps1"
$Dx = "$W\dxshot\bin\Release\net10.0\win-x64\dxshot.exe"
$D = New-Prof "$Name" "--keepapps --set 'tvIdleScreen=false;tvLastPage=WantToRead;tvUiSize=$Size'"
Start-V $D -Tv -Exe $Exe -Win $Win
try {
    "screen: $Screen"
    "scale: " + ((L "TV Mode: scale|re-fitted" 2) -join ' | ')
    C "click:TV Want to read" 2500
    Q "Umineko" 1500
    C "focus:Umineko no Naku Koro ni. Saved" 600
    "want focus: " + ((L "Debug focus|not found" 1) -join '')
    N Accept 3500
    "details: " + ((L "Discover details|Details" 1) -join '')
    C "click:Series" 4000
    "series: " + ((L "Series: shelf opened|Series" 2) -join ' | ')
    # walk the shelf to Higurashi no Naku Koro ni (2002)
    for ($i = 0; $i -lt 30; $i++) {
        $f = (L "settled → focus|Debug focus" 1) -join ''
        if ($f -match "part \d+ of \d+: Higurashi no Naku Koro ni") { break }
        N Right 350
    }
    "focus: " + ((L "settled → focus" 1) -join '')
    Start-Sleep 2
    & $Dx $Screen "$W\shots\$Name-$Tag-shelf.png"
    # the menu opening, 10 frames ~40 ms apart, A posted by the capture tool itself at 300 ms
    & $Dx $Screen "$W\shots\$Name-$Tag-open.png" 10 40 $script:VH 4 300
    Start-Sleep 2
    & $Dx $Screen "$W\shots\$Name-$Tag-menu.png"
    "sheet: " + ((L "TV sheet" 1) -join '')
    [void](Shot "$Name-$Tag-inapp")
    N Back 800
} finally { Stop-V }
"errors: " + ((Get-Content "$D\logs\vnlibrary.log" | Select-String "\[ERROR\]|Exception" | Select-Object -First 3) -join ' / ')
