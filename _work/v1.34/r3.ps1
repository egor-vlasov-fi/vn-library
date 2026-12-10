param([string]$Size = "Default", [string]$Win = "4080,1130,1440,880", [string]$Exe = "", [string]$Tag = "a", [string]$Extra = "")
# v1.34 Refine: Start from at the top of Tags. (1) no saved choice → No starting game, no tags → general recommendations;
# (2) a tag → tags only; (3) Like [first game] → like a game; draft not shown as applied; restart → the saved choice is shown.
. "C:\Claude Projects\VN\_work\v1.34\h.ps1"
$D = Prof "p-r3-$Tag" "--size $Size --recent 5 $Extra"
$a = @{ Data = $D; Tv = $true; DryRun = $true; Window = $Win }; if ($Exe) { $a.Exe = $Exe }
$out = New-Object System.Collections.Generic.List[string]
function L2($what) { $out.Add($what.PadRight(36) + " " + (F $p)) }
function Logs($pat, $n = 1) { (Log-DTail $p $n $pat) | ForEach-Object { $out.Add("   " + ($_ -replace '^.*\[(INFO|WARN)\] ', '')) } }
function WaitResults([int]$k) { for ($i = 0; $i -lt 60 -and @(Get-Content "$($p.Data)\logs\vnlibrary.log" | Select-String "Discover #\d+: \d+ result").Count -lt $k; $i++) { Start-Sleep -Milliseconds 400 }; Start-Sleep 3 }
$p = Start-VND @a
Start-Sleep 3
Logs "Discover: start from" 1
Send-DNav $p NextTab 900; Send-DNav $p NextTab 1500; L2 "Discover tab (empty)"; Shot $p "r3-$Tag-01-empty"
Send-DNav $p Accept 1500; L2 "A → Refine"; Shot $p "r3-$Tag-02-refine"
Send-DNav $p Up 600; L2 "Up → Start from"
Send-DNav $p Menu 600; L2 "X → Find (no tags)"; WaitResults 1; Shot $p "r3-$Tag-03-general"; Logs "Discover #\d+: (filters|\d+ ref|\d+ result)" 2; Logs "start from saved" 1
$out.Add("   summary: " + (Log-DTail $p 1 "applied:" | ForEach-Object { $_ -replace '^.*applied: ', '' }))
# (2) tags only
Send-DText $p 4 "focus:Refine*" 600; Send-DNav $p Accept 1500; L2 "Refine again"
Send-DNav $p Accept 800; L2 "A on a card (tag added)"; Shot $p "r3-$Tag-04-tag"
Send-DNav $p Menu 600; WaitResults 2; Shot $p "r3-$Tag-05-tagsonly"; Logs "Discover #\d+: (filters|\d+ result)" 2
$out.Add("   summary: " + (Log-DTail $p 1 "applied:" | ForEach-Object { $_ -replace '^.*applied: ', '' }))
# draft not applied: change the source, then B
Send-DText $p 4 "focus:Refine*" 600; Send-DNav $p Accept 1500; Send-DNav $p Up 600; Send-DNav $p Right 600; L2 "Start from: Like…"
Send-DNav $p Accept 1200; L2 "A → game list"; Shot $p "r3-$Tag-06-picker"
Send-DNav $p Accept 1200; L2 "A → game chosen"; Shot $p "r3-$Tag-07-chosen"
Send-DNav $p Back 1200; L2 "B (draft dropped)"; Shot $p "r3-$Tag-08-draftdropped"
$out.Add("   summary after B: " + (Log-DTail $p 1 "Refine closed" | ForEach-Object { $_ -replace '^.*filters unchanged: ', '' }))
# (3) like a game, applied
Send-DText $p 4 "focus:Refine*" 600; Send-DNav $p Accept 1500; Send-DNav $p Up 600; Send-DNav $p Right 600; Send-DNav $p Accept 1200; Send-DNav $p Accept 1200
Send-DNav $p Menu 600; WaitResults 3; Shot $p "r3-$Tag-09-likegame"; Logs "Discover #\d+: (\d+ ref|\d+ result)" 2; Logs "start from saved" 1
$out.Add("   summary: " + (Log-DTail $p 1 "applied:" | ForEach-Object { $_ -replace '^.*applied: ', '' }))
Stop-VND $p
$out.Add("errors: " + (Errs $p))
# restart: the saved choice is shown in Refine
$p = Start-VND @a
Start-Sleep 3
Logs "Discover: start from" 1
Send-DNav $p NextTab 900; Send-DNav $p NextTab 1500; Send-DNav $p Accept 1500; Shot $p "r3-$Tag-10-restart-refine"; L2 "after restart: Refine"
Stop-VND $p
$out; "errors: " + (Errs $p)
