param([string]$Win = "4080,1130,1440,880", [string]$Tag = "b", [string]$Size = "Default", [string]$Motion = "Full", [string]$Exe = "")
. "C:\Claude Projects\VN\_work\v1.29\h.ps1"
$D = Prof "p-t2-$Tag" "--queue 6 --size $Size --motion $Motion"
$a = @{ Data = $D; Tv = $true; DryRun = $true; Window = $Win }; if ($Exe) { $a.Exe = $Exe }
$p = Start-VND @a
Start-Sleep 3
Shot $p "$Tag-01-continue"; Send-DNav $p Right 600; Send-DNav $p Left 900; "rail: " + (F $p)
Send-DText $p 3 "$S\shots\$Tag-tr-open.png|10|60|Details" 2500
Shot $p "$Tag-02-details"; "Y: " + (F $p)
Send-DNav $p Down 400; "Down: " + (F $p); Send-DNav $p Down 400; "Down: " + (F $p); Send-DNav $p Down 700; "Down: " + (F $p)
Send-DNav $p Right 350; Send-DNav $p Right 350; Send-DNav $p Right 350; Send-DNav $p Right 350; Send-DNav $p Right 900; "Right x5: " + (F $p); Shot $p "$Tag-03-strip"
Send-DNav $p Accept 1500; "A: " + (F $p); Shot $p "$Tag-04-viewer"
Send-DKey $p 0x27 900; "viewer Right key: " + (Log-DTail $p 1 "Viewer")
Send-DNav $p Back 700; "B1: " + (F $p); Send-DNav $p Back 1000; "B2: " + (F $p); Shot $p "$Tag-05-back-from-viewer"
Send-DNav $p Up 400; Send-DNav $p Up 400; Send-DNav $p Up 400; "Up x3: " + (F $p)
Send-DNav $p Right 400; "Right: " + (F $p)
Send-DText $p 3 "$S\shots\$Tag-tr-more.png|8|60|Accept" 2000
Shot $p "$Tag-06-readmore"; "A: " + (F $p)
Stick $p 1200 600; Shot $p "$Tag-07-readmore-stick"
Send-DNav $p Back 1000; "B: " + (F $p); Shot $p "$Tag-08-readmore-closed"
Send-DText $p 3 "$S\shots\$Tag-tr-close.png|8|60|Back" 2000
"B: " + (F $p); Shot $p "$Tag-09-closed"
Log-DTail $p 12 "details|Read more|filmstrip|rail|Timing"
Stop-VND $p
"errors: " + (Errs $p)
