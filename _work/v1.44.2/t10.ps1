param([string]$Exe = "C:\Claude Projects\VN\publish\VNLibrary-win-x64-v1.44.1-preview\VNLibrary.exe", [string]$Tag = "v1441", [string]$Win = "-5600,200,1440,880", [string]$Size = "Default")
# v1.44.2 item 3: My Profile's Recently played on the LG at 4K, from the display output: top, after scrolling, at the end.
. "C:\Claude Projects\VN\_work\v1.44.2\h.ps1"
$Screen = (Get-Content "$W\screen.txt" -Raw).Trim()
$Dx = "$W\dxshot\bin\Release\net10.0\win-x64\dxshot.exe"
$D = New-Prof "t10" "--keepapps --set 'tvIdleScreen=false;tvLastPage=Continue;tvUiSize=$Size'"
python "$W\played.py" $D | Out-Null
Start-V $D -Tv -Exe $Exe -Win $Win
try {
    function Grab([string]$n, [int]$code) { & $Dx settle $Screen "$W\shots\t10-$Tag-$n.png" $script:VH $code 1500 }
    C "focus:My Profile*" 500
    Grab "top" 4
    "rows: " + ((L "Recently played shows" 1) -join '')
    C "focus:Recently played:*" 600
    Grab "top-row2" 1
    N Down 500; N Down 500
    Grab "mid" 1
    N Down 500; N Down 500; N Down 500
    Grab "end" 1
    "focus: " + ((L "settled → focus" 1) -join '')
} finally { Stop-V }
