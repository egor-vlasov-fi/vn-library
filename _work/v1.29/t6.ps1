. "C:\Claude Projects\VN\_work\v1.29\h.ps1"
$D = Prof "p-t6" "--queue 6 --motion Full --recent 5"
$p = Start-VND -Data $D -Tv -DryRun -Window $W1080
Start-Sleep 3
$h = Get-DMain $p
Send-DNav $p Down 500; Send-DNav $p Accept 900; Send-DNav $p Right 400; Send-DNav $p Right 600; "queue: " + (F $p)
Send-DNav $p Accept 900; "A: " + (F $p); Send-DNav $p Accept 1500; "Play: " + (F $p)
Log-DTail $p 3 "lists updated|Dry run"
Send-DNav $p Back 900; "B: " + (F $p); Send-DNav $p Up 900; "Up: " + (F $p)
Shot $p "g-after-rebuild"
for ($i = 0; $i -lt 8; $i++) { [void][VnDesk]::PostMessage($h, 0x8054, [IntPtr]3, [IntPtr]::Zero); Start-Sleep -Milliseconds 40 }
Start-Sleep -Milliseconds 1500
for ($i = 0; $i -lt 8; $i++) { [void][VnDesk]::PostMessage($h, 0x8054, [IntPtr]2, [IntPtr]::Zero); Start-Sleep -Milliseconds 40 }
Start-Sleep -Milliseconds 1500
Shot $p "g-rapid"
Log-DTail $p 4 "rail settled"
Stop-VND $p
