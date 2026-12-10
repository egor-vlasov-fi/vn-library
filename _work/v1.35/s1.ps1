param([string]$Size = "Default", [string]$Win = "100,100,1440,880", [string]$Exe = "", [string]$Tag = "a", [string]$Extra = "")
# v1.35 left stick on Discover: browse (focus on the rail), D-pad unchanged, frame carried into Details and back, the stick in Details' rail,
# and normal navigation where it must stay (header tabs, the actions sheet, Refine).
. "C:\Claude Projects\VN\_work\v1.35\h.ps1"
$D = Prof "p-s1-$Tag" "--size $Size --recent 5 --addvn v3112:Kyokugen_Dasshutsu_9-Jikan $Extra"
$a = @{ Data = $D; Tv = $true; DryRun = $true; Window = $Win }; if ($Exe) { $a.Exe = $Exe }
$p = Start-VND @a
Start-Sleep 3
$out = New-Object System.Collections.Generic.List[string]
function L2($what) { $out.Add($what.PadRight(34) + " " + ((F $p) -replace '\. (Sequel|Shares|Available).*$', '')) }
function Logs($pat, $n = 1) { (Log-DTail $p $n $pat) | ForEach-Object { $out.Add("   " + ($_ -replace '^.*\[(INFO|WARN)\] ', '')) } }
function LStick($x, $ms = 250) { [void][VnDesk]::PostMessage((Get-DMain $p), 0x805C, [IntPtr]$x, [IntPtr]$ms); Start-Sleep -Milliseconds ($ms + 600) }
Send-DHook $p 0x8056 9 300
for ($i = 0; $i -lt 40 -and -not (Log-DTail $p 1 "Discover #\d+: \d+ result"); $i++) { Start-Sleep -Milliseconds 400 }
Start-Sleep 3; Send-DNav $p Down 500; L2 "rail (first card)"
LStick 900; L2 "LS right on the rail"; Logs "TV Discover preview: v7809" 1
LStick 900; L2 "LS right again"; Logs "TV Discover preview: v7809" 1
LStick -900; L2 "LS left"; Logs "TV Discover preview: v7809" 1
LStick 900 1500; L2 "LS held 1.5 s"; Logs "TV Discover preview: v7809|released" 2
Shot $p "s1-$Tag-01-browse-frame3"
Send-DNav $p Right 1200; L2 "D-pad Right (next title)"
Send-DNav $p Left 1500; L2 "D-pad Left (back)"; Logs "TV Discover preview: v7809" 1
Send-DNav $p Details 3500; L2 "Y Details"; Logs "TV Discover details: v7809 picture" 1; Shot $p "s1-$Tag-02-details-frame3"
LStick 900; L2 "LS in Details (rail focus)"; Logs "left stick" 1
Send-DNav $p Back 2500; L2 "B back to browse"; Logs "TV Discover preview: v7809|Details closed" 2; Shot $p "s1-$Tag-03-back"
Send-DNav $p Up 400; Send-DNav $p Up 400; Send-DNav $p Up 400; L2 "Up x3 (Refine row)"
LStick 900; L2 "LS right on Refine row"
Send-DNav $p Up 500; L2 "Up (header tab)"; LStick -900; L2 "LS left in header"
Send-DNav $p Right 400; Send-DNav $p Down 600; Send-DNav $p Down 400; Send-DNav $p Down 400; Send-DNav $p Down 400; L2 "back down to the rail"
Send-DNav $p Accept 1500; L2 "A (actions sheet)"; LStick 0 1; LStick 0 1
[void][VnDesk]::PostMessage((Get-DMain $p), 0x805C, [IntPtr]0, [IntPtr]16); Start-Sleep -Milliseconds 300
[void][VnDesk]::PostMessage((Get-DMain $p), 0x805C, [IntPtr](-900), [IntPtr]250); Start-Sleep -Milliseconds 900; L2 "LS in the sheet"
Send-DNav $p Back 900; L2 "B closes sheet"
Send-DText $p 4 "click:Refine: start from, tags and filters" 2500; L2 "Refine opened"; LStick 900; L2 "LS right in Refine"; Send-DNav $p Back 1500; L2 "B leaves Refine"
Stop-VND $p
$out; "errors: " + (Errs $p)
