param([string]$Size = "Default", [string]$Win = "4080,1130,1440,880", [string]$Exe = "", [string]$Tag = "b", [string]$Plan = "", [switch]$Deterministic)
# Section 1 part 2. Live: Hide titles in Want to read (v5 Little Busters!, v562 Sakura no Uta are saved), B cancels, Reset, guard.
# -Deterministic with -Plan "fail,ok,fail,ok,delay5000,ok,empty": failed first search, success, failed refresh (kept + Retry), Retry,
# competing (slow then fast: the slow answer must be dropped), empty.
. "C:\Claude Projects\VN\_work\v1.31\h.ps1"
$D = Prof "p-s1-$Tag" "--size $Size --recent 5"
if ($Plan) { $env:VNLIBRARY_DEBUG_DISCOVER_PLAN = $Plan } else { Remove-Item Env:VNLIBRARY_DEBUG_DISCOVER_PLAN -ErrorAction SilentlyContinue }
$a = @{ Data = $D; Tv = $true; DryRun = $true; Window = $Win }; if ($Exe) { $a.Exe = $Exe }
$p = Start-VND @a
Start-Sleep 3
$out = New-Object System.Collections.Generic.List[string]
function L2($what) { $out.Add($what.PadRight(30) + " " + (F $p)) }
function Ended() { @(Get-Content "$D\logs\vnlibrary.log" | Select-String "Discover #\d+: \d+ result|Discover #\d+ failed|were dropped").Count }
function WaitSearch([int]$n) {
  for ($i = 0; $i -lt 60; $i++) { if ((Ended) -ge $n) { break }; Start-Sleep -Milliseconds 500 }
  Start-Sleep 1.5
  (Log-DTail $p 1 "Discover #\d+: \d+ result|Discover #\d+ failed|were dropped") | ForEach-Object { $out.Add("   " + ($_ -replace '^.*?(Discover #)', '$1')) }
}
function OpenRefine([switch]$OnButton) { if (-not $OnButton) { Send-DNav $p Up 800 }; Send-DNav $p Accept 1300; L2 "Refine opened" }
function Find([string]$label, [string]$shot) { $n = (Ended) + 1; Send-DNav $p Menu 700; L2 "X $label"; WaitSearch $n; if ($shot) { Shot $p "s1-$Tag-$shot" } }
function Status() { (Log-DTail $p 1 "TV Discover strip") | ForEach-Object { $out.Add("   $_") } }

Send-DNav $p NextTab 1200; Send-DNav $p NextTab 1800; L2 "Discover"
Send-DNav $p Accept 1200; L2 "Refine (empty strip)"
if ($Deterministic) {
  Find "plan: fail (no rows yet)" "d1-fail-empty"
  Send-DNav $p Down 500; L2 "Down"
  OpenRefine; Find "plan: ok" "d2-ok"
  OpenRefine; Send-DNav $p Accept 600; L2 "A tag"; Find "plan: fail (refresh)" "d3-fail-kept"
  Send-DNav $p Down 500; L2 "Down (Retry?)"; if ((F $p) -match "Retry") { $n = (Ended) + 1; Send-DNav $p Accept 600; L2 "A Retry"; WaitSearch $n }
  Shot $p "s1-$Tag-d4-retried"
  # competing: slow (delay5000) then a fast one right away; the slow one must not replace the newer results
  OpenRefine; Send-DNav $p Right 400; Send-DNav $p Accept 500; L2 "A next tag"; Send-DNav $p Menu 300; L2 "X slow"
  OpenRefine; Send-DNav $p Accept 500; L2 "A toggle"; $n = (Ended) + 2; Send-DNav $p Menu 300; L2 "X fast"
  for ($i = 0; $i -lt 40 -and (Ended) -lt $n; $i++) { Start-Sleep -Milliseconds 500 }; Start-Sleep 2
  (Log-DTail $p 4 "Discover #\d+") | ForEach-Object { $out.Add("   " + ($_ -replace '^.*?(Discover #)', '$1')) }
  Shot $p "s1-$Tag-d5-competing"
  OpenRefine; Send-DNav $p Accept 500; Find "plan: empty" "d6-empty"
} else {
  Send-DNav $p NextTab 900; L2 "RB Options"
  Send-DNav $p Down 300; Send-DNav $p Down 300; Send-DNav $p Down 300; Send-DNav $p Right 500; L2 "hide saved on"
  Find "no tags + hide saved" "20-hidesaved"
  OpenRefine; Send-DNav $p NextTab 900; Send-DNav $p Down 300; Send-DNav $p Down 300; Send-DNav $p Down 300; Send-DNav $p Right 500; L2 "hide saved off"
  Find "no tags, saved shown" "21-savedshown"
  # B cancels pending edits
  OpenRefine; Send-DNav $p NextTab 900; Send-DNav $p Right 500; L2 "language changed (pending)"
  Shot $p "s1-$Tag-22-pending"
  Send-DNav $p Back 1000; L2 "B (cancel)"
  (Log-DTail $p 1 "Refine closed") | ForEach-Object { $out.Add("   $_") }
  Shot $p "s1-$Tag-23-after-cancel"
  # Reset, then Filters only with nothing chosen = guard
  OpenRefine -OnButton; Send-DNav $p NextTab 900; for ($i = 0; $i -lt 5; $i++) { Send-DNav $p Down 300 }; L2 "Down to Reset"
  Send-DNav $p Accept 700; L2 "A Reset"; (Log-DTail $p 1 "filters reset") | ForEach-Object { $out.Add("   $_") }
  Shot $p "s1-$Tag-24-reset"
  Send-DNav $p PrevTab 900; Send-DNav $p PrevTab 900; L2 "Source"; Send-DNav $p Right 500; Send-DNav $p Right 500; L2 "Filters only"
  Send-DNav $p Menu 700; L2 "X (guard)"; (Log-DTail $p 1 "not run") | ForEach-Object { $out.Add("   $_") }
  Shot $p "s1-$Tag-25-guard"
  Send-DNav $p NextTab 900; for ($i = 0; $i -lt 12; $i++) { Send-DNav $p Left 150 }; Send-DNav $p Accept 600; L2 "Tags: first card"
  Find "Filters only Mystery" "26-filtersonly"
}
Stop-VND $p
Remove-Item Env:VNLIBRARY_DEBUG_DISCOVER_PLAN -ErrorAction SilentlyContinue
$out
"errors: " + (Errs $p)
