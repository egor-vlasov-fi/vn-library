param([string]$Size = "Default", [string]$Win = "4080,1130,1440,880", [string]$Exe = "", [string]$Tag = "a", [switch]$Fail)
# Section 3: Discover Details (live VNDB): WA2 save toggle vs Tomoyo After, stable action widths, synopsis fit, backing, screenshots states, viewer B.
. "C:\Claude Projects\VN\_work\v1.31\h.ps1"
$D = Prof "p-s3-$Tag" "--size $Size --recent 5"
if ($Fail) { $env:VNLIBRARY_DEBUG_DD_FAIL = "1" } else { Remove-Item Env:VNLIBRARY_DEBUG_DD_FAIL -ErrorAction SilentlyContinue }
$a = @{ Data = $D; Tv = $true; DryRun = $true; Window = $Win }; if ($Exe) { $a.Exe = $Exe }
$p = Start-VND @a
Start-Sleep 3
$out = New-Object System.Collections.Generic.List[string]
function L2($what) { $out.Add($what.PadRight(28) + " " + (F $p)) }
function Logs($pat, $n = 1) { (Log-DTail $p $n $pat) | ForEach-Object { $out.Add("   " + ($_ -replace '^.*\[INFO\] ', '')) } }
Send-DNav $p NextTab 1200; Send-DNav $p NextTab 1800
Send-DNav $p Accept 1300; Send-DNav $p Menu 700
for ($i = 0; $i -lt 40 -and -not (Log-DTail $p 1 "Discover #1: \d+ result"); $i++) { Start-Sleep -Milliseconds 500 }; Start-Sleep 2.5
L2 "results"
Send-DNav $p Right 400; Send-DNav $p Right 400; Send-DNav $p Right 500; L2 "4th poster"
Send-DNav $p Details 4000; L2 "Y Details"
Logs "synopsis|screenshots" 2
Shot $p "s3-$Tag-01-details"
Send-DNav $p Up 600; L2 "Up (actions)"; Logs "actions" 1
Send-DNav $p Accept 1500; L2 "A save/remove"; Logs "actions" 1
Shot $p "s3-$Tag-02-toggled"
Send-DNav $p Down 500; Send-DNav $p Right 4000; L2 "Right (next title)"; Logs "synopsis|actions|screenshots" 3
Shot $p "s3-$Tag-03-next"
Send-DNav $p Left 4000; L2 "Left (back)"; Logs "actions" 1
for ($i = 0; $i -lt 5; $i++) { Send-DNav $p Right 90 }; for ($i = 0; $i -lt 3; $i++) { Send-DNav $p Left 90 }; Start-Sleep 4; L2 "fast R5 L3"
Logs "screenshots|Details for" 3
Shot $p "s3-$Tag-04-fast"
Send-DNav $p Up 600
for ($i = 0; $i -lt 6 -and (F $p) -notmatch "Read more"; $i++) { Send-DNav $p Right 300 }
L2 "on Read more?"
if ((F $p) -match "Read more") { Send-DNav $p Accept 900; L2 "A Read more"; Shot $p "s3-$Tag-05-readmore"; Send-DNav $p Back 800; L2 "B (show less)" }
for ($i = 0; $i -lt 8 -and (F $p) -notmatch "Screenshot"; $i++) { Send-DNav $p Right 300 }
L2 "on screenshot?"
if ((F $p) -match "Screenshot") { Send-DNav $p Right 400; L2 "shot 2"; Send-DNav $p Accept 1500; L2 "A viewer"; Send-DNav $p Right 900; Send-DNav $p Back 900; L2 "B (viewer)" }
Send-DNav $p Back 1200; L2 "B (Details closed)"
Logs "Details closed" 1
Stop-VND $p
Remove-Item Env:VNLIBRARY_DEBUG_DD_FAIL -ErrorAction SilentlyContinue
$out; "errors: " + (Errs $p)
