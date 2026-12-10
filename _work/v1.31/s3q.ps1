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
Start-Sleep 30; Logs "thumb|Screenshot down|VNDB connect" 14
Stop-VND $p
$out; "errors: " + (Errs $p)
