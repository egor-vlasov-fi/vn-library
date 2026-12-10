param([string]$Win = "4080,1130,1440,880", [string]$Tag = "a")
# v1.34 failed refresh: the first search succeeds, the second (from Refine, a new tag) fails: the previous suggestions and their
# summary stay, the status says so with Retry; the draft isn't shown as applied.
. "C:\Claude Projects\VN\_work\v1.34\h.ps1"
$D = Prof "p-x1-$Tag" "--recent 5"
$env:VNLIBRARY_DEBUG_DISCOVER_PLAN = "ok,fail"
$p = Start-VND -Data $D -Tv -DryRun -Window $Win
Remove-Item Env:VNLIBRARY_DEBUG_DISCOVER_PLAN
Start-Sleep 3
$out = New-Object System.Collections.Generic.List[string]
function L2($what) { $out.Add($what.PadRight(30) + " " + (F $p)) }
function Logs($pat, $n = 1) { (Log-DTail $p $n $pat) | ForEach-Object { $out.Add("   " + ($_ -replace '^.*\[(INFO|WARN)\] ', '')) } }
Send-DNav $p NextTab 900; Send-DNav $p NextTab 1500; Send-DNav $p Accept 1500; Send-DNav $p Menu 600
for ($i = 0; $i -lt 60 -and -not (Log-DTail $p 1 "Discover #\d+: \d+ result"); $i++) { Start-Sleep -Milliseconds 400 }
Start-Sleep 3; L2 "first search"; Logs "applied:" 1
Send-DText $p 4 "focus:Refine*" 600; Send-DNav $p Accept 1500; Send-DNav $p Accept 800; Send-DNav $p Menu 3000
Shot $p "x1-$Tag-01-failed"; L2 "second search (fails)"; Logs "failed" 1
Send-DNav $p Up 600; Send-DNav $p Up 600; L2 "Up Up"; Send-DNav $p Down 600; L2 "Down (Retry?)"
Stop-VND $p
$out; "errors: " + (Errs $p)
