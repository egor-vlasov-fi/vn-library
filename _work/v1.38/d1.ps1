param([string]$Exe = "C:\Claude Projects\VN\src\VNLibrary\bin\Debug\net10.0-windows\win-x64\VNLibrary.exe", [string]$Tag = "dbg")
# v1.38 smoke: Desktop → TV → Library / Want to read / Discover → Desktop, twice; left-stick screenshots in Details.
$ExeArg = $Exe; . "C:\Claude Projects\VN\_work\v1.38\h.ps1"; $Exe = $ExeArg
$D = Prof "p-d1-$Tag" "--lastpage Continue"
$p = Start-VND -Data $D -DryRun -Exe $Exe -Window "100,100,1440,880"; Start-Sleep 3
for ($r = 1; $r -le 2; $r++) {
    Send-DText $p 4 "click:TvModeButton" 2500; "round $r TV: " + (F $p); Fg $p 1   # the stick goes through the real foreground check
    Send-DNav $p NextTab 1200; "  want: " + (F $p)
    Send-DNav $p Details 2500; "  want details: " + (F $p)
    [void][VnDesk]::PostMessage((Get-DMain $p), 0x805C, [IntPtr]800, [IntPtr]250); Start-Sleep -Milliseconds 900
    "  LS right: " + ((Log-DTail $p 1 "picture \d+ / \d+") -replace '^.*picture', 'picture' -replace ' shown.*', '')
    Send-DNav $p Back 1000
    Send-DNav $p NextTab 2500; "  discover: " + (F $p)
    if ($r -eq 1) { Shot $p "d1-$Tag-discover" }
    Send-DNav $p PrevTab 900; Send-DNav $p PrevTab 900; Send-DNav $p PrevTab 1200; "  library: " + (F $p)
    Send-DText $p 4 "click:TvDesktopButton" 2500; "  desktop: " + (F $p)
}
"errors: " + (Errs $p)
Stop-VND $p
