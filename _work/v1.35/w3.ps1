param([string]$Size = "Default", [string]$Win = "4080,1130,1440,880", [string]$Exe = "", [string]$Tag = "a", [string]$Layout = "Single", [string]$Extra = "")
# v1.35 Want to read Details (Single title / With title rail): open, Next to the last, Previous to the first, the gallery, the left stick,
# Read more (Y) and back, Manage (X), B to the shelf.
. "C:\Claude Projects\VN\_work\v1.35\h.ps1"
$D = Prof "p-w3-$Tag" "--size $Size --recent 5 --wantlayout $Layout $Extra"
$a = @{ Data = $D; Tv = $true; DryRun = $true; Window = $Win }; if ($Exe) { $a.Exe = $Exe }
$p = Start-VND @a
Start-Sleep 3
$out = New-Object System.Collections.Generic.List[string]
function L2($what) { $out.Add($what.PadRight(30) + " " + (F $p)) }
function Logs($pat, $n = 1) { (Log-DTail $p $n $pat) | ForEach-Object { $out.Add("   " + ($_ -replace '^.*\[(INFO|WARN)\] ', '')) } }
function LStick($x, $ms = 250) { [void][VnDesk]::PostMessage((Get-DMain $p), 0x805C, [IntPtr]$x, [IntPtr]$ms); Start-Sleep -Milliseconds ($ms + 500) }
Send-DNav $p NextTab 1500; Send-DNav $p Down 600; L2 "Want to read, a card"
Send-DNav $p Details 3500; Shot $p "w3-$Tag-01-details"; L2 "Y → Details"; Logs "TV Want to read: Details for|single title|picture 1" 3
Send-DNav $p Details 1600; Shot $p "w3-$Tag-01b-readmore"; L2 "Y read more (first)"; Logs "synopsis opened" 1
LStick 900; L2 "LS in read more"; Send-DNav $p Down 400; L2 "Down (scroll)"; Send-DNav $p Back 900; L2 "B closes synopsis"
LStick 900; L2 "LS right (one tilt)"; Logs "left stick|Left stick" 2
LStick 900 1200; L2 "LS right held 1.2 s"; Logs "left stick|Left stick" 2
LStick -900; L2 "LS left"; Logs "left stick" 1
Send-DNav $p Down 500; L2 "Down → bar"
for ($i = 0; $i -lt 16; $i++) { Send-DNav $p Accept 450 }
Start-Sleep 2; Shot $p "w3-$Tag-02-last"; L2 "A x16 (last)"; Logs "Want to read details: (Next|A on)" 2
Send-DNav $p Accept 600; L2 "A at the last"
Send-DNav $p Left 400; L2 "Left → Previous"
for ($i = 0; $i -lt 16; $i++) { Send-DNav $p Accept 450 }
Start-Sleep 2; Shot $p "w3-$Tag-03-first"; L2 "A x16 Previous (first)"; Logs "Want to read details: (Previous|A on)" 2
Send-DNav $p Up 600; L2 "Up (gallery)"; Send-DNav $p Right 1200; L2 "Right in gallery"; Logs "picture" 1
LStick 900; L2 "LS right in strip"; Logs "left stick" 1
Send-DNav $p Up 400; Send-DNav $p Left 400; L2 "Up, Left"
Send-DNav $p Details 1500; Shot $p "w3-$Tag-04-readmore"; L2 "Y read more"; Logs "synopsis opened" 1
LStick 900; L2 "LS in read more"
Send-DNav $p Details 900; L2 "Y back"
Send-DNav $p Back 2000; Shot $p "w3-$Tag-05-back"; L2 "B → shelf"; Logs "Details closed" 1
Stop-VND $p
$out; "errors: " + (Errs $p)
