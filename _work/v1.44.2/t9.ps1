param([string]$Exe = "C:\Claude Projects\VN\publish\VNLibrary-win-x64-v1.44.1-preview\VNLibrary.exe", [string]$Tag = "v1441", [string]$Win = "-5600,200,1440,880")
# v1.44.2 item 4: a tab change (RB, Library → My Collections) captured from the LG's output frame by frame (the page entrance fade).
. "C:\Claude Projects\VN\_work\v1.44.2\h.ps1"
$Screen = (Get-Content "$W\screen.txt" -Raw).Trim()
$Dx = "$W\dxshot\bin\Release\net10.0\win-x64\dxshot.exe"
$D = New-Prof "t9" "--keepapps --set 'tvIdleScreen=false;tvLastPage=Library;tvUiSize=Default'"
Start-V $D -Tv -Exe $Exe -Win $Win
try {
    C "click:TV Library" 2500; N Down 1200
    & $Dx $Screen "$W\shots\t9-$Tag-tab.png" 14 0 $script:VH 8 400
    Start-Sleep 1
    "entrance: " + ((L "TV Mode: My Collections|Timing|PageEntrance" 2) -join ' | ')
} finally { Stop-V }
