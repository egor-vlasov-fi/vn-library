param([string]$Size = "Default", [string]$Motion = "Full", [string]$Win = "4080,1130,1440,880", [string]$Exe = "", [string]$Tag = "a", [string]$Layout = "Legacy")
# One-title collection in Carousel view (counters, axis), SubaHibi's Steam total vs last session, Legacy Details + Y synopsis.
. "C:\Claude Projects\VN\_work\v1.32\h.ps1"
$D = Prof "p-s5b-$Tag" "--size $Size --motion $Motion --recent 5 --keepsteam 658620 --layout $Layout --libview Carousel --lastpage Library"
$a = @{ Data = $D; Tv = $true; DryRun = $true; Window = $Win }; if ($Exe) { $a.Exe = $Exe }
$p = Start-VND @a
Start-Sleep 3
$out = New-Object System.Collections.Generic.List[string]
function L2($what) { $out.Add($what.PadRight(30) + " " + (F $p)) }
function Logs($pat, $n = 1) { (Log-DTail $p $n $pat) | ForEach-Object { $out.Add("   " + ($_ -replace '^.*\[(INFO|WARN)\] ', '')) } }
function Hn($what) { $out.Add(("  hints @ " + $what).PadRight(30) + " " + ((Log-DTail $p 1 "Hints") -replace '^.*Hints: ', '')) }
L2 "start"
Send-DNav $p PrevTab 1200; Send-DNav $p PrevTab 1800; L2 "Library"
for ($i = 0; $i -lt 8 -and (F $p) -notmatch "Subarashiki"; $i++) { Send-DNav $p Left 500 }
for ($i = 0; $i -lt 8 -and (F $p) -notmatch "Subarashiki"; $i++) { Send-DNav $p Right 500 }
L2 "SubaHibi"; Shot $p "s5b-$Tag-01-subahibi"
Send-DNav $p Details 2500; L2 "Y Details (SubaHibi)"; Hn "legacy details"; Shot $p "s5b-$Tag-02-details"
Send-DNav $p Details 1500; L2 "Y synopsis"; Shot $p "s5b-$Tag-03-synopsis"; Send-DNav $p Back 1300; L2 "B (opener?)"
Send-DNav $p Back 1500; L2 "B (closed)"
for ($i = 0; $i -lt 6 -and (F $p) -notmatch "Extraordinarily"; $i++) { Send-DNav $p Right 500 }
L2 "long title"; Shot $p "s5b-$Tag-04-long"
Send-DNav $p NextTab 2000; L2 "My Collections"
Send-DText $p 4 "focus:New collection,*" 800; L2 "focus tile"
Send-DNav $p Accept 2500; L2 "A (open)"; Send-DNav $p Down 900; L2 "Down"
Shot $p "s5b-$Tag-05-collection"
Send-DNav $p Details 2500; L2 "Y Details"; Send-DNav $p Back 1800; L2 "B (same cover?)"
Stop-VND $p
$out; "errors: " + (Errs $p)
