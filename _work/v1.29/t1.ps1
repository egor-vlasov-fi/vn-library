param([string]$Win = "4080,1130,1440,880", [string]$Tag = "a", [string]$Size = "Default", [string]$Motion = "Full", [string]$Exe = "")
. "C:\Claude Projects\VN\_work\v1.29\h.ps1"
$D = Prof "p-t1-$Tag" "--queue 6 --size $Size --motion $Motion"
$a = @{ Data = $D; Tv = $true; DryRun = $true; Window = $Win }; if ($Exe) { $a.Exe = $Exe }
$p = Start-VND @a
Start-Sleep 3
Shot $p "$Tag-01-continue"; "start: " + (F $p)
Send-DNav $p Right 700; Send-DNav $p Right 900; Shot $p "$Tag-02-rail-right2"; "Right x2: " + (F $p)
Send-DNav $p Details 1400; Shot $p "$Tag-03-details"; "Y: " + (F $p)
Send-DNav $p Right 500; "Right: " + (F $p)
Send-DNav $p Accept 1200; Shot $p "$Tag-04-readmore"; "A: " + (F $p)
[void][VnDesk]::PostMessage((Get-DMain $p), 0x8057, [IntPtr]900, [IntPtr]700); Start-Sleep -Milliseconds 1200; Shot $p "$Tag-05-readmore-scrolled"
Send-DNav $p Back 900; Shot $p "$Tag-06-readmore-closed"; "B: " + (F $p)
Send-DNav $p Down 400; Send-DNav $p Down 400; "Down x2: " + (F $p); Send-DNav $p Down 600; "Down: " + (F $p); Shot $p "$Tag-07-strip"
Send-DNav $p Right 400; Send-DNav $p Right 400; Send-DNav $p Right 400; Send-DNav $p Right 700; "Right x4: " + (F $p); Shot $p "$Tag-08-strip-right4"
Send-DNav $p Back 1200; Shot $p "$Tag-09-closed"; "B: " + (F $p)
Send-DNav $p Down 600; "Down: " + (F $p); Send-DNav $p Accept 1000; "A entry: " + (F $p); Shot $p "$Tag-10-queue-open"
Send-DNav $p Right 400; Send-DNav $p Right 400; Send-DNav $p Right 400; Send-DNav $p Right 400; Send-DNav $p Right 800; "Right x5: " + (F $p); Shot $p "$Tag-11-queue-6th"
Send-DNav $p Menu 1000; Shot $p "$Tag-12-queue-x"; "X: " + (F $p)
Send-DNav $p Back 700; "B: " + (F $p)
Send-DNav $p Back 900; "B: " + (F $p); Shot $p "$Tag-13-queue-closed"
Stop-VND $p
"errors: " + (Errs $p)
