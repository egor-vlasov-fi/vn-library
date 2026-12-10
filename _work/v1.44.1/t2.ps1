param([string]$Exe = "", [string]$Name = "t2", [string]$Size = "Compact", [string]$Win = "-1800,1200,1440,880")
# v1.44.1 My Profile layout: Recently played whole rows + controller scrolling (focus outline inside), tiles; Compact / Large.
. "C:\Claude Projects\VN\_work\v1.44.1\h.ps1"
$D = New-Prof "$Name-$Size" "--keepapps --set 'tvIdleScreen=false;tvLastPage=Continue;tvUiSize=$Size'"
python "$W\played.py" $D
$args2 = @{ Tv = $true; Win = $Win }; if ($Exe) { $args2.Exe = $Exe }
Start-V $D @args2
try {
    C "focus:My Profile*" 500; N Accept 2200
    L "Recently played shows|tile art|My Profile:.*px tall" 6
    [void](Shot "$Name-$Size-open")
    C "focus:Recently played:*" 500
    [void](Shot "$Name-$Size-row1")
    foreach ($i in 2..6) { N Down 450 }
    [void](Shot "$Name-$Size-row6")
    foreach ($i in 1..3) { N Up 450 }
    [void](Shot "$Name-$Size-row3")
    L "Pad (Down|Up).*settled" 3
} finally { Stop-V }
"errors: " + ((Get-Content "$D\logs\vnlibrary.log" | Select-String "\[ERROR\]|Exception" | Select-Object -First 3) -join ' / ')
