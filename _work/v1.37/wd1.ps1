param([string]$Exe = "C:\Claude Projects\VN\src\VNLibrary\bin\Debug\net10.0-windows\win-x64\VNLibrary.exe", [string]$Tag = "a", [int]$Opens = 4)
# v1.37 Want to read Details open cost: Y / B several times on the shelf; the app's own timing line + UI ping
. "C:\Claude Projects\VN\_work\v1.37\h.ps1"
$D = Prof "p-wd1-$Tag" "--size Default --recent 5 --lastpage Continue"
$env:VNLIBRARY_TEMP_SLOWOPS = "1"
$p = Start-VND -Data $D -Tv -DryRun -Exe $Exe -Window "100,100,1440,880"; Start-Sleep 4
Send-DNav $p NextTab 1500; Send-DNav $p Down 800
for ($k = 0; $k -lt $Opens; $k++) { Send-DNav $p Details 2500; Send-DNav $p Back 1500; Send-DNav $p Right 500 }
Send-DNav $p NextTab 3000; Send-DNav $p PrevTab 2000; Send-DNav $p PrevTab 2000; Send-DNav $p PrevTab 2000; Send-DNav $p Down 800; for ($k = 0; $k -lt 6; $k++) { Send-DNav $p Right 300 }
Remove-Item Env:VNLIBRARY_TEMP_SLOWOPS
Log-DTail $p 60 "Details for v|UI work|TEMP slow|TV Mode: |Pad (Right|NextTab|PrevTab|Details|Back) \(debug"
Stop-VND $p
"errors: " + (Errs $p)
