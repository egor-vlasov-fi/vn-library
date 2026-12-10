param([string]$Exe = "C:\Claude Projects\VN\src\VNLibrary\bin\Debug\net10.0-windows\win-x64\VNLibrary.exe", [string]$Tag = "dbg", [string]$Size = "Default", [string]$Window = "100,100,1440,880")
# Issue 4: Tsui no Sora Remake's shelf, This work ↔ Alternative versions; scroll numbers + captures.
$ExeArg = $Exe; . "C:\Claude Projects\VN\_work\v1.38.1\h.ps1"; $Exe = $ExeArg
$D = Prof "p-s4-$Tag-$Size" "--lastpage Continue --size $Size"
$p = Start-VND -Data $D -Tv -DryRun -Exe $Exe -Window $Window; Start-Sleep 3
Send-DNav $p PrevTab 1500; Send-DNav $p Accept 1500
for ($i = 0; $i -lt 12 -and -not ((F $p) -match 'Tsui'); $i++) { Send-DNav $p Right 450 }
Send-DNav $p Details 2500; Start-Sleep 2
Send-DText $p 4 "focus:Series" 700; Send-DNav $p Accept 1200; Start-Sleep 5
"open: " + (F $p)
Send-DNav $p Down 700; "down: " + (F $p); Shot $p "s4-$Tag-$Size-down"
Send-DNav $p Up 700; "up: " + (F $p); Shot $p "s4-$Tag-$Size-up"
Send-DNav $p Down 700; "down again: " + (F $p)
LogSince $p 0 "Series: scroll"
"errors: " + (Errs $p)
Stop-VND $p
