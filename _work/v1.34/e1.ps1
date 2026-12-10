param([string]$Win = "4080,1130,1440,880", [string]$Exe = "", [string]$Tag = "a")
# v1.34 Discover with an empty library: Refine offers only No starting game (no game is picked), Find → general recommendations.
. "C:\Claude Projects\VN\_work\v1.34\h.ps1"
$D = Prof "p-e1-$Tag" "--empty 1"
$a = @{ Data = $D; Tv = $true; DryRun = $true; Window = $Win }; if ($Exe) { $a.Exe = $Exe }
$p = Start-VND @a
Start-Sleep 3
$out = New-Object System.Collections.Generic.List[string]
function L2($what) { $out.Add($what.PadRight(30) + " " + (F $p)) }
function Logs($pat, $n = 1) { (Log-DTail $p $n $pat) | ForEach-Object { $out.Add("   " + ($_ -replace '^.*\[(INFO|WARN)\] ', '')) } }
Send-DText $p 4 "focus:TV Discover tab*" 600; Send-DNav $p Accept 1500; L2 "Discover tab"; Logs "start from" 1
Send-DNav $p Accept 1500; Send-DNav $p Up 600; L2 "Refine, Start from"; Shot $p "e1-$Tag-01-refine"
Send-DNav $p Right 500; L2 "Right (only one choice?)"
Send-DNav $p Menu 600
for ($i = 0; $i -lt 60 -and -not (Log-DTail $p 1 "Discover #\d+: \d+ result"); $i++) { Start-Sleep -Milliseconds 400 }
Start-Sleep 4; Shot $p "e1-$Tag-02-results"; Logs "Discover #\d+: (filters|\d+ result)" 2
Stop-VND $p
$out; "errors: " + (Errs $p)
