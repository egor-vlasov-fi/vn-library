. "C:\Claude Projects\VN\_work\v1.29\h.ps1"
$D = Prof "p-t14" "--queue 2 --motion Subtle --recent 5 --welcome 1 --lastpage WantToRead"
$p = Start-VND -Data $D -Tv -DryRun -Window $W1080 -Exe "C:\Claude Projects\VN\publish\VNLibrary-win-x64-v1.28.0-preview\VNLibrary.exe"
Start-Sleep 3
Log-DTail $p 1 "welcome screen shown"; Shot $p "x-welcome"
Send-DNav $p Accept 1200; Log-DTail $p 1 "TV welcome:"; "focus: " + (F $p)
Stop-VND $p

