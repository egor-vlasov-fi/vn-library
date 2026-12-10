param([string]$Size = "Default", [string]$Win = "4080,1130,1440,880", [string]$Exe = "", [string]$Tag = "a", [string]$Unsave = "v2153", [int]$NoCache = 1, [string]$Pick = "Umineko no Naku Koro ni Chiru")
# Bug 2 (live VNDB): Discover "Like Umineko" › Chiru › Details › Previous work (Umineko) › Sequel (Chiru); uncached covers,
# fast open/close, B back to the original Details with its rail selection and position.
. "C:\Claude Projects\VN\_work\v1.33\h.ps1"
$D = Prof "p-r2-$Tag" "--size $Size --recent 5 --unsave $Unsave --nocache $NoCache --addvn v24:Umineko_no_Naku_Koro_ni"
$a = @{ Data = $D; Tv = $true; DryRun = $true; Window = $Win }; if ($Exe) { $a.Exe = $Exe }
$p = Start-VND @a
Start-Sleep 3
$out = New-Object System.Collections.Generic.List[string]
function L2($what) { $out.Add($what.PadRight(30) + " " + (F $p)) }
function Logs($pat, $n = 1) { (Log-DTail $p $n $pat) | ForEach-Object { $out.Add("   " + ($_ -replace '^.*\[(INFO|WARN)\] ', '')) } }
L2 "start (Continue: Umineko first)"
Send-DHook $p 0x8056 9 2500; L2 "Discover for selected"
for ($i = 0; $i -lt 40 -and -not (Log-DTail $p 1 "Discover #\d+: \d+ result"); $i++) { Start-Sleep -Milliseconds 500 }
if (-not (Log-DTail $p 1 "Discover #\d+: \d+ result")) { Send-DNav $p Accept 1000; for ($i = 0; $i -lt 40 -and -not (Log-DTail $p 1 "Discover #\d+: \d+ result"); $i++) { Start-Sleep -Milliseconds 500 } }
Start-Sleep 2.5; Logs "Discover #\d+: (\d+ result|1 ref)" 2; L2 "results"
for ($i = 0; $i -lt 30 -and (F $p) -notmatch [regex]::Escape($Pick); $i++) { Send-DNav $p Right 450 }
L2 "on $Pick"; $rail = (Log-DTail $p 1 "Hints")
Send-DNav $p Details 4500; L2 "Y Details"; Logs "relations" 1
Shot $p "r2-$Tag-01-details"
Send-DText $p 4 "focus:Previous work:*" 700; L2 "focus Previous work"
# fast: open and go back at once (a late cover must not land on the shown title)
Send-DNav $p Accept 120; Send-DNav $p Back 3000; L2 "A then B at once"; Logs "cover|back to" 3
Shot $p "r2-$Tag-02-fast-back"
Send-DText $p 4 "focus:Previous work:*" 700
Send-DNav $p Accept 6000; L2 "A Previous work"; Logs "opened from|cover" 2
Shot $p "r2-$Tag-03-prev"
Send-DText $p 4 "focus:Sequel:*" 700; L2 "focus Sequel"
Send-DNav $p Accept 6000; L2 "A Sequel"; Logs "opened from|cover" 2
Shot $p "r2-$Tag-04-seq"
Send-DNav $p Back 2500; L2 "B (Previous work)"
Send-DNav $p Back 2500; L2 "B (original)"; Logs "back to" 1
Shot $p "r2-$Tag-05-back"
Send-DNav $p Back 1500; L2 "B"
Send-DNav $p Back 2000; L2 "B (Details closed)"; Logs "Details closed" 1
Shot $p "r2-$Tag-06-rail"
Stop-VND $p
$out; "errors: " + (Errs $p)
