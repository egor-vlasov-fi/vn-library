param([string]$Win = "4080,1130,1440,880", [string]$Tag = "c", [string]$Size = "Default", [string]$Motion = "Full", [string]$Exe = "")
. "C:\Claude Projects\VN\_work\v1.29\h.ps1"
$D = Prof "p-t3-$Tag" "--queue 6 --size $Size --motion $Motion --recent 5"
$a = @{ Data = $D; Tv = $true; DryRun = $true; Window = $Win }; if ($Exe) { $a.Exe = $Exe }
$p = Start-VND @a
Start-Sleep 3
Shot $p "$Tag-01-continue"; "start: " + (F $p)
Send-DNav $p Details 1500; "Y: " + (F $p)
Send-DNav $p Right 500; "Right: " + (F $p)
Send-DText $p 3 "$S\shots\$Tag-tr-more.png|8|70|Accept" 1800; Shot $p "$Tag-02-readmore"; "A: " + (F $p)
Send-DNav $p Down 500; Send-DNav $p Down 800; Shot $p "$Tag-03-readmore-down2"
Send-DText $p 3 "$S\shots\$Tag-tr-less.png|8|70|Back" 1800; "B: " + (F $p)
Send-DText $p 3 "$S\shots\$Tag-tr-close.png|8|70|Back" 1800; "B: " + (F $p); Shot $p "$Tag-04-closed"
"--- rail position"
Send-DNav $p Right 500; Send-DNav $p Right 500; Send-DNav $p Right 900; "Right x3: " + (F $p); Shot $p "$Tag-05-rail3"
Send-DNav $p Details 1400; Send-DNav $p Back 1400; "Y,B: " + (F $p); Shot $p "$Tag-06-rail3-back"
"--- X menu Details"
Send-DNav $p Menu 900; "X: " + (F $p); Send-DNav $p Down 500; "Down: " + (F $p); Send-DNav $p Accept 1400; "A: " + (F $p)
Send-DNav $p Back 1400; "B: " + (F $p); Send-DNav $p Back 900; "B: " + (F $p)
"--- Play Next poster"
Send-DNav $p Down 600; Send-DNav $p Accept 1000; Send-DNav $p Right 400; Send-DNav $p Right 800; "queue: " + (F $p)
Send-DNav $p Details 1400; "Y: " + (F $p); Shot $p "$Tag-07-details-from-queue"; Send-DNav $p Back 1400; "B: " + (F $p)
Send-DNav $p Back 900; "B: " + (F $p)
"--- Library"
Send-DNav $p PrevTab 800; Send-DNav $p PrevTab 1000; "LB x2: " + (F $p); Send-DNav $p Right 500; Send-DNav $p Right 800; "Right x2: " + (F $p)
Send-DNav $p Details 1400; Shot $p "$Tag-08-details-from-library"; Send-DNav $p Back 1400; "Y,B: " + (F $p); Shot $p "$Tag-09-library-back"
Stop-VND $p
"errors: " + (Errs $p)
Sheet "$Tag-tr-more"; Sheet "$Tag-tr-less"; Sheet "$Tag-tr-close"
