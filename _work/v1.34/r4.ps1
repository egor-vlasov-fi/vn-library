param([string]$Win = "4080,1130,1440,880", [string]$Exe = "", [string]$Tag = "a")
# v1.34 linked works in the shared Details with an empty image cache: Previous work / Sequel get their own covers; B steps back.
. "C:\Claude Projects\VN\_work\v1.34\h.ps1"
$D = Prof "p-r4-$Tag" "--recent 5 --nocache 1 --addvn v24:Umineko_no_Naku_Koro_ni"
$a = @{ Data = $D; Tv = $true; DryRun = $true; Window = $Win }; if ($Exe) { $a.Exe = $Exe }
$p = Start-VND @a
Start-Sleep 3
$out = New-Object System.Collections.Generic.List[string]
function L2($what) { $out.Add($what.PadRight(30) + " " + (F $p)) }
function Logs($pat, $n = 1) { (Log-DTail $p $n $pat) | ForEach-Object { $out.Add("   " + ($_ -replace '^.*\[(INFO|WARN)\] ', '')) } }
Send-DHook $p 0x8056 9 300
for ($i = 0; $i -lt 40 -and -not (Log-DTail $p 1 "Discover #\d+: \d+ result"); $i++) { Start-Sleep -Milliseconds 400 }
Start-Sleep 3
Send-DNav $p Details 3500; L2 "Y → Details (Chiru)"; Logs "links" 1
Send-DText $p 4 "focus:Previous work*" 600; L2 "focus Previous work"; Send-DNav $p Accept 4500; Shot $p "r4-$Tag-01-prev"; L2 "A"; Logs "cover" 2
Send-DText $p 4 "focus:Sequel*" 600; L2 "focus Sequel"; Send-DNav $p Accept 4500; Shot $p "r4-$Tag-02-seq"; L2 "A"; Logs "cover" 2
Send-DNav $p Back 2000; L2 "B (back to Previous work)"; Send-DNav $p Back 2000; L2 "B (back to Chiru)"; Send-DNav $p Back 2000; L2 "B (browse)"
Stop-VND $p
$out; "errors: " + (Errs $p)
