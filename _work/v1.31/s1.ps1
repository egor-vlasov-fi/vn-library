param([string]$Size = "Default", [string]$Win = "4080,1130,1440,880", [string]$Exe = "", [string]$Tag = "a", [string]$Plan = "")
# Section 1: Discover search on live VNDB. Refine -> Mystery -> Find; + Romance (any) ; Match all ; Hide Want to read ; Filters only; Reset; B cancels.
. "C:\Claude Projects\VN\_work\v1.31\h.ps1"
$D = Prof "p-s1-$Tag" "--size $Size --recent 5"
if ($Plan) { $env:VNLIBRARY_DEBUG_DISCOVER_PLAN = $Plan } else { Remove-Item Env:VNLIBRARY_DEBUG_DISCOVER_PLAN -ErrorAction SilentlyContinue }
$a = @{ Data = $D; Tv = $true; DryRun = $true; Window = $Win }; if ($Exe) { $a.Exe = $Exe }
$p = Start-VND @a
Start-Sleep 3
$out = New-Object System.Collections.Generic.List[string]
function L2($what) { $out.Add($what.PadRight(26) + " " + (F $p)) }
function WaitSearch([int]$n) {
  for ($i = 0; $i -lt 60; $i++) { $c = @(Get-Content "$D\logs\vnlibrary.log" | Select-String "Discover #\d+: \d+ result|Discover #\d+ failed").Count; if ($c -ge $n) { break }; Start-Sleep -Milliseconds 500 }
  Start-Sleep 1.5
  (Log-DTail $p 1 "Discover #\d+: \d+ result|Discover #\d+ failed") | ForEach-Object { $out.Add("   " + ($_ -replace '^.*?(Discover #)', '$1')) }
}
$script:searches = 0
function Find([string]$label, [string]$shot) { Send-DNav $p Menu 700; L2 "X $label"; $script:searches++; WaitSearch $script:searches; if ($shot) { Shot $p "s1-$Tag-$shot" } }

Send-DNav $p NextTab 1200; Send-DNav $p NextTab 1800; L2 "Discover"
Shot $p "s1-$Tag-00-empty"
Send-DNav $p Accept 1200; L2 "A (Refine from empty strip)"
Send-DNav $p Menu 700; L2 "X with defaults (game 1)"; $script:searches++; WaitSearch 1
Shot $p "s1-$Tag-01-notags"
Send-DNav $p Up 500; L2 "Up (Refine button)"
Send-DNav $p Accept 1200; L2 "A Refine"
Send-DNav $p Accept 600; L2 "A Mystery"
Shot $p "s1-$Tag-02-refine-pending"
Find "Mystery" "03-mystery"
Send-DNav $p Right 400; Send-DNav $p Right 400; Send-DNav $p Right 400; L2 "Right x3 (position cue)"
(Log-DTail $p 0 "") | Out-Null
Shot $p "s1-$Tag-04-position"
Send-DNav $p Up 500; Send-DNav $p Accept 1200; L2 "Refine again"
Send-DNav $p Right 400; Send-DNav $p Accept 600; L2 "A Romance"
Find "Mystery+Romance any" "05-any"
Send-DNav $p Up 500; Send-DNav $p Accept 1200
Send-DNav $p Down 500; L2 "Down (search box)"; Send-DNav $p Right 400; L2 "Right (Match)"; Send-DNav $p Accept 500; L2 "A (Match all)"
Shot $p "s1-$Tag-06-matchall"
Find "Mystery+Romance all" "07-all"
# Hide titles in Want to read (Little Busters! v5 is saved in this profile)
Send-DNav $p Up 500; Send-DNav $p Accept 1200
Send-DNav $p Accept 600; L2 "A Mystery off (Romance only)"
Send-DNav $p Down 500; Send-DNav $p Right 400; Send-DNav $p Accept 500; L2 "Match back to any"
Send-DNav $p NextTab 900; L2 "RB Options"
Send-DNav $p Down 300; Send-DNav $p Down 300; Send-DNav $p Down 300; L2 "Down x3"; Send-DNav $p Right 500; L2 "Right (hide saved on)"
Shot $p "s1-$Tag-08-options"
Find "Romance hide saved" "09-hidesaved"
# B cancels pending edits
Send-DNav $p Up 500; Send-DNav $p Accept 1200; Send-DNav $p NextTab 900; Send-DNav $p NextTab 900; L2 "Options"
Send-DNav $p Right 500; L2 "Right (language changed, pending)"
Shot $p "s1-$Tag-10-pending-options"
Send-DNav $p Back 1000; L2 "B (cancel)"
(Log-DTail $p 1 "Refine closed") | ForEach-Object { $out.Add("   $_") }
Shot $p "s1-$Tag-11-after-cancel"
# Reset filters then the empty-query guard (Filters only, nothing chosen)
Send-DNav $p Up 500; Send-DNav $p Accept 1200; Send-DNav $p NextTab 900
for ($i = 0; $i -lt 6; $i++) { Send-DNav $p Down 300 }; L2 "Down to Reset"
Send-DNav $p Accept 700; L2 "A Reset"
(Log-DTail $p 1 "filters reset") | ForEach-Object { $out.Add("   $_") }
Shot $p "s1-$Tag-12-reset"
Send-DNav $p PrevTab 900; Send-DNav $p PrevTab 900; L2 "LB LB Source"; Send-DNav $p Right 500; Send-DNav $p Right 500; L2 "Right x2 (Filters only)"
Send-DNav $p Menu 700; L2 "X (blocked?)"; (Log-DTail $p 1 "not run") | ForEach-Object { $out.Add("   $_") }
Shot $p "s1-$Tag-13-blocked"
Send-DNav $p NextTab 900; Send-DNav $p Accept 600; L2 "Tags: A Mystery"
Find "Filters only Mystery" "14-filtersonly"
Stop-VND $p
Remove-Item Env:VNLIBRARY_DEBUG_DISCOVER_PLAN -ErrorAction SilentlyContinue
$out
"errors: " + (Errs $p)
