param([string]$Tag = "a", [string]$Win = "4080,1130,1440,880")
. "C:\Claude Projects\VN\_work\v1.32\h.ps1"
$D = Prof "p-s4-$Tag" "--recent 5"
$p = Start-VND -Data $D -Tv -DryRun -Window $Win
Start-Sleep 3
$out = New-Object System.Collections.Generic.List[string]
function L2($what) { $out.Add($what.PadRight(30) + " " + (F $p)) }
function Hn($what) { $out.Add(("  hints @ " + $what).PadRight(30) + " " + ((Log-DTail $p 1 "Hints") -replace '^.*Hints: ', '')) }
Send-DNav $p NextTab 2500; L2 "Want to read"
Send-DNav $p Details 3000; L2 "Y Details"; Hn "want details"
Send-DNav $p Details 1200; L2 "Y synopsis"; Send-DNav $p Back 1000; L2 "B"
Send-DNav $p Right 2500; L2 "Right (next saved)"; Hn "next"
Send-DNav $p Menu 1500; L2 "X (Manage)"; Send-DNav $p Back 1000; L2 "B (sheet)"
Send-DNav $p Back 1500; L2 "B (closed)"
Shot $p "s4-$Tag-01"
Stop-VND $p
$out; "errors: " + (Errs $p)
