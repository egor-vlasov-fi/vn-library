param([string]$Size = "Default", [string]$Win = "4080,1130,1440,880", [string]$Exe = "", [string]$Tag = "a", [string]$Extra = "")
# v1.34 Want to read Details: Y on a saved title, rail position "n / N", Right through the rail to the last title (no wraparound),
# gallery, Manage saved title (X on the rail), B back to the shelf on the title shown last.
. "C:\Claude Projects\VN\_work\v1.34\h.ps1"
$D = Prof "p-w2-$Tag" "--size $Size --recent 5 $Extra"
$a = @{ Data = $D; Tv = $true; DryRun = $true; Window = $Win }; if ($Exe) { $a.Exe = $Exe }
$p = Start-VND @a
Start-Sleep 3
$out = New-Object System.Collections.Generic.List[string]
function L2($what) { $out.Add($what.PadRight(34) + " " + (F $p)) }
function Logs($pat, $n = 1) { (Log-DTail $p $n $pat) | ForEach-Object { $out.Add("   " + ($_ -replace '^.*\[(INFO|WARN)\] ', '')) } }
Send-DNav $p NextTab 1500; Send-DNav $p Down 600; L2 "Want to read, a card"
Send-DNav $p Details 3000; Shot $p "w2-$Tag-01-details"; L2 "Y → Details"; Logs "TV Want to read: Details for|TV Want to read details:|my screenshots" 3
for ($i = 0; $i -lt 20; $i++) { Send-DNav $p Right 250 }
Start-Sleep 2; Shot $p "w2-$Tag-02-last"; L2 "Right x20 (last)"; Logs "no wraparound" 1
Send-DNav $p Right 700; L2 "Right at the last"
Send-DNav $p Up 800; L2 "Up (gallery)"; Send-DNav $p Right 1200; Shot $p "w2-$Tag-03-gallery"; L2 "Right in gallery"
Send-DNav $p Down 600; Send-DNav $p Menu 1500; Shot $p "w2-$Tag-04-manage"; L2 "X → Manage saved title"
Send-DNav $p Back 900; L2 "B (close sheet)"
Send-DNav $p Back 2000; Shot $p "w2-$Tag-05-back"; L2 "B → shelf"; Logs "Details closed" 1
Stop-VND $p
$out; "errors: " + (Errs $p)
