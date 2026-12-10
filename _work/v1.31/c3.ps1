param([string]$Size = "Default", [string]$Win = "4080,1130,1440,880", [string]$Exe = "", [string]$Tag = "a")
# TV Details on Subarashiki Hibi: layout, count, Read more; both screenshot sources.
. "C:\Claude Projects\VN\_work\v1.31\h.ps1"
$D = Prof "p-c3-$Tag" "--size $Size --recent 6"
$a = @{ Data = $D; Tv = $true; DryRun = $true; Window = $Win }; if ($Exe) { $a.Exe = $Exe }
$p = Start-VND @a
Start-Sleep 3
for ($i = 0; $i -lt 7 -and (F $p) -notmatch "Subarashiki"; $i++) { Send-DNav $p Right 400 }
"focus: " + (F $p)
Send-DNav $p Details 2500; "details: " + (F $p)
Shot $p "c3-$Tag-01-details"
(Log-DTail $p 1 "synopsis shows")
Send-DNav $p Up 400; for ($i = 0; $i -lt 3 -and (F $p) -notmatch "Read more"; $i++) { Send-DNav $p Right 300 }; "on: " + (F $p); Send-DNav $p Accept 1200; Shot $p "c3-$Tag-03-readmore"; Send-DNav $p Back 1000
for ($i = 0; $i -lt 6 -and (F $p) -notmatch "Screenshot|frame|dtab"; $i++) { Send-DNav $p Down 400 }
"down: " + (F $p)
Shot $p "c3-$Tag-02-strip"
Send-DNav $p Back 900; Send-DNav $p Back 900
Stop-VND $p
"errors: " + (Errs $p)
