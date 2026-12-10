param([string]$Win = "4080,1130,1440,880", [string]$Tag = "n")
. "C:\Claude Projects\VN\_work\v1.29\h.ps1"
$D = Prof "p-t10" "--queue 2 --motion Full --recent 5"
$p = Start-VND -Data $D -Tv -DryRun -Window $Win
Start-Sleep 3
Send-DText $p 4 "focus:TV Settings" 400; Send-DNav $p Accept 1500
Send-DNav $p Right 500; "Right: " + (F $p)
for ($i = 1; $i -le 16; $i++) { Send-DNav $p Down 450; "Down $i : " + (F $p); if ($i -eq 10 -or $i -eq 13) { Shot $p "$Tag-down$i" } }
Send-DText $p 3 "$S\shots\$Tag-glide.png|6|40|Up" 1200
Stick $p 1600 1200; Shot $p "$Tag-stick-down"
Stop-VND $p
Sheet "$Tag-glide" 3 6
