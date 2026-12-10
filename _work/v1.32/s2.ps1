param([string]$Size = "Default", [string]$Win = "4080,1130,1440,880", [string]$Exe = "", [string]$Tag = "a")
# Sections 2 + 3 (live VNDB; failure simulated by the plan hook): Hide titles in Want to read; Previous work link.
. "C:\Claude Projects\VN\_work\v1.32\h.ps1"
$D = Prof "p-s2-$Tag" "--size $Size --recent 5"
$env:VNLIBRARY_DEBUG_DISCOVER_PLAN = "ok,ok,ok,fail"
$a = @{ Data = $D; Tv = $true; DryRun = $true; Window = $Win }; if ($Exe) { $a.Exe = $Exe }
$p = Start-VND @a
Start-Sleep 3
$out = New-Object System.Collections.Generic.List[string]
function L2($what) { $out.Add($what.PadRight(30) + " " + (F $p)) }
function Logs($pat, $n = 1) { (Log-DTail $p $n $pat) | ForEach-Object { $out.Add("   " + ($_ -replace '^.*\[(INFO|WARN)\] ', '')) } }
function Hn($what) { $out.Add(("  hints @ " + $what).PadRight(30) + " " + ((Log-DTail $p 1 "Hints") -replace '^.*Hints: ', '')) }
function Focus($name, $wait = 700) { Send-DText $p 4 "focus:$name" $wait; L2 "focus $name" }
function WaitSearch($n) { for ($i = 0; $i -lt 40 -and -not (Log-DTail $p 1 "Discover #$($n): (\d+ result|.*failed)"); $i++) { Start-Sleep -Milliseconds 500 }; Start-Sleep 2.5 }
Send-DNav $p NextTab 1200; Send-DNav $p NextTab 1800
Send-DNav $p Accept 1300; Send-DNav $p Menu 700; WaitSearch 1
L2 "#1 (hide off)"; Logs "Discover #1: \d+ result|already in Want" 2
Shot $p "s2-$Tag-01-off"
# Refine → the button beside Find suggestions
Focus "Refine*" ; Send-DNav $p Accept 1500; L2 "Refine open"
Focus "Find suggestions"; Send-DNav $p Left 500; L2 "Left (toggle)"; Hn "toggle"
Send-DNav $p Accept 700; L2 "A toggle"; Logs "Hide titles" 1; Hn "toggled"
Shot $p "s2-$Tag-02-refine-pending"
Send-DNav $p NextTab 700; Send-DNav $p NextTab 900; L2 "Options section"; Shot $p "s2-$Tag-03-options"
Send-DNav $p Menu 700; WaitSearch 2
L2 "#2 (hide on)"; Logs "Discover #2: .*hide saved|Discover #2: \d+ result|already in Want" 3
Shot $p "s2-$Tag-04-on"
# Save the focused poster from its actions sheet: it leaves the rail, a nearby one takes focus
Send-DNav $p Right 500; L2 "poster 2"
Send-DNav $p Accept 1000; L2 "A actions"; Send-DNav $p Accept 1200; L2 "A Save"; Send-DNav $p Back 1500; L2 "B (sheet closed)"
Logs "Hide titles in Want to read \(" 1
# Save from inside Details: Details stays stable; B returns to a nearby result
Send-DNav $p Details 3500; L2 "Y Details"; Send-DNav $p Up 600; L2 "Up (Save)"; Send-DNav $p Accept 1200; L2 "A Save"; Logs "TV Discover details: saved" 1
Shot $p "s2-$Tag-05-saved-in-details"
Send-DNav $p Back 1800; L2 "B (Details closed)"; Logs "Hide titles in Want to read \(|Details closed" 2
Shot $p "s2-$Tag-06-after"
# Previous work: Tomoyo After → CLANNAD
Focus "Tomoyo After*"
if ((F $p) -notmatch "Tomoyo") { Focus "Refine*"; Send-DNav $p Accept 1500; Focus "Find suggestions"; Send-DNav $p Left 500; Send-DNav $p Accept 600; Send-DNav $p Menu 700; WaitSearch 3; L2 "#3 (hide off)"; Logs "Discover #3: .*hide saved" 1; Focus "Tomoyo After*" }
Send-DNav $p Details 4000; L2 "Y Details (Tomoyo After)"; Logs "relations" 1
Send-DNav $p Up 600; Send-DNav $p Up 600; L2 "Up Up (link?)"; Hn "link"
Shot $p "s2-$Tag-07-link"
Send-DNav $p Accept 4500; L2 "A (Previous work)"; Logs "Previous work|screenshots|actions" 3; Hn "linked"
Shot $p "s2-$Tag-08-clannad"
Send-DNav $p Back 3000; L2 "B (back to Tomoyo After)"; Logs "back to" 1
Send-DNav $p Back 1800; L2 "B (Details closed)"; Logs "Details closed" 1
# Failed refresh keeps the previous results (and their hidden titles)
Focus "Refine*"; Send-DNav $p Accept 1500; Send-DNav $p Menu 700; WaitSearch 4
L2 "#4 (fail)"; Logs "Discover #4|Couldn" 2
Shot $p "s2-$Tag-09-fail"
Stop-VND $p
Remove-Item Env:VNLIBRARY_DEBUG_DISCOVER_PLAN -ErrorAction SilentlyContinue
$out; "errors: " + (Errs $p)
