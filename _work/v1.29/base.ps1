. "C:\Claude Projects\VN\_work\v1.29\h.ps1"
$D = Prof "p-base" "--queue 6"
$p = Start-VND -Data $D -Tv -DryRun -Window $W1080 -Exe "C:\Claude Projects\VN\publish\VNLibrary-win-x64-v1.28.0-preview\VNLibrary.exe"
Start-Sleep 3
Shot $p "base-continue"; "focus: " + (F $p)
Send-DNav $p Details 1200; Shot $p "base-details"; "Y: " + (F $p)
Send-DNav $p Back 800
Send-DNav $p NextTab 900; Send-DNav $p NextTab 1500; Shot $p "base-discover"
Send-DNav $p PrevTab 600; Send-DNav $p PrevTab 600; Send-DNav $p PrevTab 1200; Shot $p "base-collections"
Stop-VND $p
"errors: " + (Errs $p)
