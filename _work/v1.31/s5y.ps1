param([string]$Tag = "y", [string]$Seq = "search")
. "C:\Claude Projects\VN\_work\v1.31\h.ps1"
$D = Prof "p-s5-$Tag" "--recent 5"
$p = Start-VND -Data $D -Tv -DryRun -Window "4080,1130,1440,880"
Start-Sleep 3
Send-DNav $p PrevTab 1200; Send-DNav $p PrevTab 1500
Send-DText $p 4 "focus:Library view*" 600; Send-DNav $p Accept 1200; Send-DNav $p Down 800
if ($Seq -eq "menu") { Send-DNav $p Menu 1200; Send-DNav $p Back 1200 }
if ($Seq -eq "details2") { Send-DNav $p Details 2500; Shot $p "s5-$Tag-open"; Send-DNav $p Back 1500; Send-DNav $p Menu 1200; Send-DNav $p Back 900 }
if ($Seq -eq "details3") { Send-DNav $p Details 2500; Send-DNav $p Back 1500; Send-DNav $p Menu 1200; Send-DNav $p Back 900 }
if ($Seq -eq "details") { Send-DNav $p Details 2500; Send-DNav $p Back 2000 }
Shot $p "s5-$Tag-a"
Send-DText $p 1 "Tsui" 1500; Shot $p "s5-$Tag-b"
Stop-VND $p
