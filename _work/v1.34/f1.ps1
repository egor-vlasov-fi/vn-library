param([string]$Size = "Default", [string]$Win = "4080,1130,1440,880", [string]$Exe = "", [string]$Tag = "a", [string]$Mode = "slow")
# v1.34 slow / missing media. slow: every preview picture waits 1.5 s; 8 fast Rights; only the last title's picture may show.
# fail: VNDB details fail (batch and per title): browse keeps title/tags/save, no pager; Details shows the failure and Retry.
. "C:\Claude Projects\VN\_work\v1.34\h.ps1"
$D = Prof "p-f1-$Tag" "--size $Size --recent 5 --addvn v24:Umineko_no_Naku_Koro_ni"
$a = @{ Data = $D; Tv = $true; DryRun = $true; Window = $Win }; if ($Exe) { $a.Exe = $Exe }
if ($Mode -eq "slow") { $env:VNLIBRARY_DEBUG_SHOT_DELAY = "1500" } else { $env:VNLIBRARY_DEBUG_DD_FAIL = "1" }
$p = Start-VND @a
Remove-Item Env:VNLIBRARY_DEBUG_SHOT_DELAY, Env:VNLIBRARY_DEBUG_DD_FAIL -ErrorAction SilentlyContinue
Start-Sleep 3
$out = New-Object System.Collections.Generic.List[string]
function L2($what) { $out.Add($what.PadRight(34) + " " + (F $p)) }
function Logs($pat, $n = 1) { (Log-DTail $p $n $pat) | ForEach-Object { $out.Add("   " + ($_ -replace '^.*\[(INFO|WARN)\] ', '')) } }
Send-DHook $p 0x8056 9 300
for ($i = 0; $i -lt 40 -and -not (Log-DTail $p 1 "Discover #\d+: \d+ result"); $i++) { Start-Sleep -Milliseconds 400 }
Start-Sleep 3
if ($Mode -eq "slow") {
  for ($i = 0; $i -lt 8; $i++) { Send-DNav $p Right 80 }
  Shot $p "f1-$Tag-01-during" 200; L2 "8 fast Rights"
  Start-Sleep 4; Shot $p "f1-$Tag-02-settled"; L2 "settled"
  Logs "TV Discover preview" 12
} else {
  Shot $p "f1-$Tag-01-browse"; L2 "browse (details fail)"; Logs "TV Discover preview|details request" 3
  Send-DNav $p Up 600; L2 "Up (no pager → actions)"
  Send-DNav $p Details 2500; Shot $p "f1-$Tag-02-details"; L2 "Y → Details"; Logs "TV Discover details:" 3
}
Stop-VND $p
$out; "errors: " + (Errs $p)
