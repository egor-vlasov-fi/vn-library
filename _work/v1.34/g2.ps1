param([string]$Win = "4080,1130,1440,880", [string]$Exe = "", [string]$Tag = "a", [string]$Extra = "", [switch]$NoVn)
# Per-tab artwork after visiting Discover (the report: backgrounds appear as gradients elsewhere). Continue → Discover (with results)
# → back to Continue, Library; the backdrop log and captures before / after.
. "C:\Claude Projects\VN\_work\v1.34\h.ps1"
$vn = if ($NoVn) { "" } else { "--addvn v24:Umineko_no_Naku_Koro_ni" }
$D = Prof "p-g2-$Tag" "--recent 5 $vn $Extra"
$a = @{ Data = $D; Tv = $true; DryRun = $true; Window = $Win }; if ($Exe) { $a.Exe = $Exe }
$p = Start-VND @a
Start-Sleep 4
$out = New-Object System.Collections.Generic.List[string]
function L2($what) { $out.Add($what.PadRight(30) + " " + (F $p)) }
function Logs($pat, $n = 1) { (Log-DTail $p $n $pat) | ForEach-Object { $out.Add("   " + ($_ -replace '^.*\[(INFO|WARN)\] ', '')) } }
Shot $p "g2-$Tag-01-continue"; L2 "Continue"; Logs "TV Mode: backdrop" 1
if ($NoVn) { Send-DNav $p NextTab 900; Send-DNav $p NextTab 900 } else { Send-DHook $p 0x8056 9 300 }
for ($i = 0; $i -lt $(if ($NoVn) { 3 } else { 40 }) -and -not (Log-DTail $p 1 "Discover #\d+: \d+ result"); $i++) { Start-Sleep -Milliseconds 400 }
Start-Sleep 3; Shot $p "g2-$Tag-02-discover"; L2 "Discover"; Logs "TV Discover backdrop" 1
Send-DNav $p PrevTab 900; Send-DNav $p PrevTab 2500; Shot $p "g2-$Tag-03-continue2"; L2 "LB LB → Continue"; Logs "TV Mode: backdrop" 1
Send-DNav $p PrevTab 900; Send-DNav $p PrevTab 2500; Shot $p "g2-$Tag-04-library"; L2 "LB LB → Library"; Logs "TV Mode: backdrop" 1
Stop-VND $p
$out; "errors: " + (Errs $p)
