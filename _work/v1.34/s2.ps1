param([string]$Size = "Default", [string]$Win = "4080,1130,1440,880", [string]$Exe = "", [string]$Tag = "a")
# v1.34 two gallery sources in the shared Details: a saved title with a library edition that has its own screenshots.
# LB = My screenshots, RB = VNDB, each at its own position; the LB / RB prompts; then a one-source title (no prompts, LB ignored).
. "C:\Claude Projects\VN\_work\v1.34\h.ps1"
$D = Prof "p-s2-$Tag" "--size $Size --recent 5 --addvn v7738:Kimi_to_Kanojo_to_Kanojo_no_Koi. --mineshots 3"
$a = @{ Data = $D; Tv = $true; DryRun = $true; Window = $Win }; if ($Exe) { $a.Exe = $Exe }
$p = Start-VND @a
Start-Sleep 3
$out = New-Object System.Collections.Generic.List[string]
function L2($what) { $out.Add($what.PadRight(34) + " " + (F $p)) }
function Logs($pat, $n = 1) { (Log-DTail $p $n $pat) | ForEach-Object { $out.Add("   " + ($_ -replace '^.*\[(INFO|WARN)\] ', '')) } }
Send-DNav $p NextTab 1500; Send-DText $p 4 "focus:Kimi to Kanojo*" 800; L2 "Want: Kimi"
Send-DNav $p Details 3000; Shot $p "s2-$Tag-01-vndb"; L2 "Y → Details"; Logs "my screenshots" 1
Send-DNav $p Up 600; L2 "Up (strip)"; Send-DNav $p Right 900; Send-DNav $p Right 900; L2 "Right x2 (VNDB 3)"
Send-DNav $p PrevTab 1500; Shot $p "s2-$Tag-02-mine"; L2 "LB → mine"; Logs "LB →" 1
Send-DNav $p Right 900; L2 "Right (mine 2)"
Send-DNav $p NextTab 1200; L2 "RB → VNDB"; Logs "RB →" 1
Send-DNav $p PrevTab 1200; L2 "LB → mine"; Logs "LB →" 1; Shot $p "s2-$Tag-03-mine2"
Send-DNav $p Up 600; L2 "Up (source tabs)"; Shot $p "s2-$Tag-04-tabs"
Send-DNav $p Down 600; Send-DNav $p Down 900; L2 "Down Down (rail)"
Send-DNav $p Right 3000; L2 "Right (next saved title)"; Send-DNav $p PrevTab 900; Logs "ignored" 1; Shot $p "s2-$Tag-05-onesource"
Stop-VND $p
$out; "errors: " + (Errs $p)
