param([string]$Tag = "e", [string]$Win = "4080,1130,1440,880")
# Deterministic: plan ok, delay5000 (slow, older), ok (fast, newer), empty. The slow answer must be dropped.
. "C:\Claude Projects\VN\_work\v1.31\h.ps1"
$D = Prof "p-s1-$Tag" "--recent 5"
$env:VNLIBRARY_DEBUG_DISCOVER_PLAN = "ok,delay5000,ok,empty"
$p = Start-VND -Data $D -Tv -DryRun -Window $Win
Start-Sleep 3
$out = New-Object System.Collections.Generic.List[string]
function L2($what) { $out.Add($what.PadRight(30) + " " + (F $p)) }
function Ended() { @(Get-Content "$D\logs\vnlibrary.log" | Select-String "Discover #\d+: \d+ result|Discover #\d+ failed|were dropped").Count }
function WaitN([int]$n) { for ($i = 0; $i -lt 60 -and (Ended) -lt $n; $i++) { Start-Sleep -Milliseconds 500 }; Start-Sleep 1.5 }
Send-DNav $p NextTab 1200; Send-DNav $p NextTab 1800
Send-DNav $p Accept 1200; Send-DNav $p Menu 700; WaitN 1; L2 "#1 ok"
Send-DNav $p Up 800; Send-DNav $p Accept 1300; Send-DNav $p Accept 500; L2 "toggle Mystery"; Send-DNav $p Menu 400; L2 "X #2 (slow)"
Send-DNav $p Accept 1300; Send-DNav $p Right 400; Send-DNav $p Accept 500; L2 "toggle Romance"; Send-DNav $p Menu 400; L2 "X #3 (fast)"
WaitN 3; Shot $p "s1-$Tag-competing"
(Log-DTail $p 3 "Discover #\d+: \d+ result|were dropped") | ForEach-Object { $out.Add("   " + ($_ -replace '^.*?(Discover #)', '$1')) }
(Log-DTail $p 1 "TV Discover strip") | ForEach-Object { $out.Add("   $_") }
Send-DNav $p Up 800; Send-DNav $p Accept 1300; Send-DNav $p Menu 400; WaitN 4; L2 "X #4 (empty)"
Shot $p "s1-$Tag-empty"
(Log-DTail $p 1 "Discover #4") | ForEach-Object { $out.Add("   " + ($_ -replace '^.*?(Discover #)', '$1')) }
Stop-VND $p
Remove-Item Env:VNLIBRARY_DEBUG_DISCOVER_PLAN
$out; "errors: " + (Errs $p)
