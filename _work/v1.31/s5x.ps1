param([string]$Exe = "", [string]$Tag = "x")
. "C:\Claude Projects\VN\_work\v1.31\h.ps1"
$D = Prof "p-s5-$Tag" "--recent 5"
$a = @{ Data = $D; Tv = $true; DryRun = $true; Window = "4080,1130,1440,880" }; if ($Exe) { $a.Exe = $Exe }
$p = Start-VND @a
Start-Sleep 3
Send-DNav $p PrevTab 1200; Send-DNav $p PrevTab 1500; Send-DNav $p Right 500
Send-DNav $p Details 2500; Send-DNav $p Back 1500; Send-DNav $p Menu 1200; Send-DNav $p Back 900
Shot $p "s5-$Tag-gridXB"
Send-DText $p 1 "Tsui" 1500; Shot $p "s5-$Tag-gridsearch"
Stop-VND $p
