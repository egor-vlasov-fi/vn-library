param([string]$Exe = "C:\Claude Projects\VN\publish\VNLibrary-win-x64-v1.36.0-preview\VNLibrary.exe", [string]$Tag = "a")
# v1.37 Discover refresh: #1 ok, #2 fails (results + applied filters stay), #3 held 6 s and superseded by #4 (its late answer is
# dropped). Then fast title changes with slow artwork (VNLIBRARY_DEBUG_ART_DELAY_MS): the shown backdrop must be the selected title's.
. "C:\Claude Projects\VN\_work\v1.37\h.ps1"
$D = Prof "p-r1-$Tag" "--recent 5"
$env:VNLIBRARY_DEBUG_DISCOVER_PLAN = "ok,fail,delay6000"
$env:VNLIBRARY_DEBUG_ART_DELAY_MS = "700"
$p = Start-VND -Data $D -Tv -DryRun -Exe $Exe -Window "100,100,1440,880"
Remove-Item Env:VNLIBRARY_DEBUG_DISCOVER_PLAN, Env:VNLIBRARY_DEBUG_ART_DELAY_MS
Start-Sleep 3
$out = New-Object System.Collections.Generic.List[string]
function L2($what) { $out.Add($what.PadRight(30) + " " + (F $p)) }
function Logs($pat, $n = 1) { (Log-DTail $p $n $pat) | ForEach-Object { $out.Add("   " + ($_ -replace '^.*\[(INFO|WARN)\] ', '').Substring(0, [math]::Min(200, ($_ -replace '^.*\[(INFO|WARN)\] ', '').Length))) } }
function Apply { Send-DText $p 4 "focus:Refine*" 600; Send-DNav $p Accept 1500; Send-DNav $p Accept 800; Send-DNav $p Menu 300 }
Send-DNav $p NextTab 900; Send-DNav $p NextTab 1500; Send-DNav $p Accept 1500; Send-DNav $p Menu 600
for ($i = 0; $i -lt 60 -and -not (Log-DTail $p 1 "Discover #\d+: \d+ result"); $i++) { Start-Sleep -Milliseconds 400 }
Start-Sleep 3; L2 "#1"; Logs "applied:" 1
$first = (Log-DTail $p 1 "Discover #\d+: \d+ result") -replace '^.*result\(s\)[^:]*: ', '' -replace ';.*$', ''
Apply; Start-Sleep 3; Shot $p "r1-$Tag-01-failed"; L2 "#2 (fails)"; Logs "failed|still here" 2
$out.Add("   status after fail: " + ((Log-DTail $p 1 "Discover #\d+: \d+ result") -replace '^.*result\(s\)[^:]*: ', '' -replace ';.*$', '' | ForEach-Object { if ($_ -eq $first) { "same results as #1 (kept)" } else { "CHANGED" } }))
Apply; L2 "#3 (held 6 s)"; Start-Sleep 1
Apply; L2 "#4 (normal)"; Start-Sleep 9
Logs "Discover #\d+: (\d+ result|finished after|superseded|debug delay)" 5
Shot $p "r1-$Tag-02-after"
# fast title changes in the rail, artwork slowed to 700 ms per load
Send-DText $p 4 "focus:Refine*" 500; Send-DNav $p Down 600; Send-DNav $p Down 600; Send-DNav $p Down 600; L2 "rail"
for ($k = 0; $k -lt 7; $k++) { Send-DNav $p Right 90 }
Start-Sleep 4
L2 "after 7 fast Rights"; Logs "TV Discover (backdrop|preview)|late|dropped" 8
Shot $p "r1-$Tag-03-fast"
Stop-VND $p
$out; "errors: " + (Errs $p)
