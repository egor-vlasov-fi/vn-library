param([switch]$WithDetails, [string]$Tag = "a", [string]$Motion = "Full")
. "C:\Claude Projects\VN\_work\v1.32\h.ps1"
$D = Prof "p-s5c-$Tag" "--motion $Motion --recent 5 --libview Carousel"
$p = Start-VND -Data $D -Tv -DryRun -Window $W1080
Start-Sleep 3
Send-DNav $p PrevTab 1200; Send-DNav $p PrevTab 1800
if ($WithDetails) { Send-DNav $p Details 2500; Send-DNav $p Back 1500 }
Send-DNav $p NextTab 2000
Send-DText $p 4 "focus:New collection,*" 800
Send-DNav $p Accept 3000
Log-DTail $p 3 "Debug layout|collection opened|Library carousel: covers"
Shot $p "s5c-$Tag"
Stop-VND $p
