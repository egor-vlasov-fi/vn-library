. "C:\Claude Projects\VN\_work\v1.29\h.ps1"
$D = Prof "p-t5" "--queue 6 --motion Full --recent 5"
$p = Start-VND -Data $D -Tv -DryRun -Window $W1080
Start-Sleep 3
$h = Get-DMain $p
Send-DNav $p Right 1500
for ($i = 0; $i -lt 8; $i++) { [void][VnDesk]::PostMessage($h, 0x8054, [IntPtr]3, [IntPtr]::Zero); Start-Sleep -Milliseconds 40 }
Start-Sleep -Milliseconds 1500
for ($i = 0; $i -lt 8; $i++) { [void][VnDesk]::PostMessage($h, 0x8054, [IntPtr]2, [IntPtr]::Zero); Start-Sleep -Milliseconds 40 }
Start-Sleep -Milliseconds 1500
Shot $p "e-rapid"
Log-DTail $p 6 "rail"
Stop-VND $p
