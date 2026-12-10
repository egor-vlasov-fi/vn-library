param([string]$Size = "Default", [string]$Win = "4080,1130,1440,880", [string]$Exe = "", [string]$Tag = "a", [string]$Title = "Katawa Shoujo")
# Section 1 (live VNDB): Discover Details — Read more / Y full Synopsis, title change via the lower rail, hints, focus, rapid Y/B.
. "C:\Claude Projects\VN\_work\v1.32\h.ps1"
$D = Prof "p-s1-$Tag" "--size $Size --recent 5"
$a = @{ Data = $D; Tv = $true; DryRun = $true; Window = $Win }; if ($Exe) { $a.Exe = $Exe }
$p = Start-VND @a
Start-Sleep 3
$out = New-Object System.Collections.Generic.List[string]
function L2($what) { $out.Add($what.PadRight(30) + " " + (F $p)) }
function Logs($pat, $n = 1) { (Log-DTail $p $n $pat) | ForEach-Object { $out.Add("   " + ($_ -replace '^.*\[(INFO|WARN)\] ', '')) } }
function Hn($what) { $out.Add(("  hints @ " + $what).PadRight(30) + " " + ((Log-DTail $p 1 "Hints") -replace '^.*Hints: ', '')) }
Send-DNav $p NextTab 1200; Send-DNav $p NextTab 1800
Send-DNav $p Accept 1300; Send-DNav $p Menu 700
for ($i = 0; $i -lt 40 -and -not (Log-DTail $p 1 "Discover #1: \d+ result"); $i++) { Start-Sleep -Milliseconds 500 }; Start-Sleep 2.5
L2 "results"; Logs "Discover #1: \d+ result" 1
Send-DText $p 4 "focus:$Title*" 900; L2 "focus $Title"
Send-DNav $p Details 4000; L2 "Y Details"; Logs "synopsis|screenshots" 2; Hn "Details (rail)"
Shot $p "s1-$Tag-01-details"
# Y from the rail: the full Synopsis, then B back to the rail
Send-DNav $p Details 1200; L2 "Y (synopsis from rail)"; Logs "synopsis opened" 1; Hn "synopsis"
Shot $p "s1-$Tag-02-synopsis"
Send-DNav $p Down 300; Send-DNav $p Down 300; Send-DNav $p Down 600; Logs "synopsis" 1
Send-DNav $p Back 1000; L2 "B (synopsis closed)"; Logs "synopsis closed" 1; Hn "after B"
# Read more button: Up → actions, find Read more, A, then B → focus on Read more
Send-DNav $p Up 600
for ($i = 0; $i -lt 6 -and (F $p) -notmatch "Read more"; $i++) { Send-DNav $p Right 300 }
L2 "on Read more?"; Hn "Read more button"
Send-DNav $p Accept 1200; L2 "A Read more"
Send-DNav $p Back 1000; L2 "B (back on Read more?)"; Hn "after B"
# The owner's sequence: then change title from the lower rail — the new title must be in its normal state
Send-DNav $p Down 600; L2 "Down (rail)"
Send-DNav $p Right 4000; L2 "Right (next title)"; Logs "synopsis|screenshots" 2; Hn "next title rail"
Shot $p "s1-$Tag-03-next"
# Open Read more on this one, close with Y, change title back and forth quickly
Send-DNav $p Details 1200; L2 "Y synopsis"; Send-DNav $p Details 1200; L2 "Y again (closed)"
Send-DNav $p Details 900; Send-DNav $p Back 100; Send-DNav $p Details 100; Send-DNav $p Back 100; Send-DNav $p Details 100; Send-DNav $p Back 1200; L2 "rapid Y/B x3"; Logs "synopsis (opened|closed)" 2
Send-DNav $p Left 3500; L2 "Left (first title)"; Logs "screenshots" 1
Shot $p "s1-$Tag-04-back"
for ($i = 0; $i -lt 5; $i++) { Send-DNav $p Right 90 }; for ($i = 0; $i -lt 3; $i++) { Send-DNav $p Left 90 }; Start-Sleep 4; L2 "fast R5 L3"
Logs "screenshots|thumb .* dropped" 3
Shot $p "s1-$Tag-05-fast"
# Y from a screenshot: B returns to the same screenshot
Send-DNav $p Up 600
for ($i = 0; $i -lt 8 -and (F $p) -notmatch "Screenshot"; $i++) { Send-DNav $p Right 300 }
Send-DNav $p Right 400; L2 "screenshot 2"
Send-DNav $p Details 1200; L2 "Y (from screenshot)"; Send-DNav $p Back 1000; L2 "B (same screenshot?)"
Send-DNav $p Back 1200; L2 "B (Details closed)"; Logs "Details closed" 1
Stop-VND $p
$out; "errors: " + (Errs $p)
