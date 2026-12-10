param([string]$Size = "Default", [string]$Win = "4080,1130,1440,880", [string]$Exe = "", [string]$Tag = "a", [string]$Unsave = "v2153", [int]$NoCache = 1)
# Bug 2 (live VNDB): Want to read › Umineko no Naku Koro ni › Details › Sequel (Chiru) › Previous work (Umineko), uncached covers,
# fast open/close, B back to the original Details and its rail position.
. "C:\Claude Projects\VN\_work\v1.33\h.ps1"
$D = Prof "p-r1-$Tag" "--size $Size --recent 5 --unsave $Unsave --nocache $NoCache"
$a = @{ Data = $D; Tv = $true; DryRun = $true; Window = $Win }; if ($Exe) { $a.Exe = $Exe }
$p = Start-VND @a
Start-Sleep 3
$out = New-Object System.Collections.Generic.List[string]
function L2($what) { $out.Add($what.PadRight(30) + " " + (F $p)) }
function Logs($pat, $n = 1) { (Log-DTail $p $n $pat) | ForEach-Object { $out.Add("   " + ($_ -replace '^.*\[(INFO|WARN)\] ', '')) } }
Send-DNav $p NextTab 2500; L2 "Want to read"
Send-DText $p 4 "focus:Umineko no Naku Koro ni. *" 900; L2 "focus Umineko"
Send-DNav $p Right 600; Send-DNav $p Left 600; L2 "Right/Left (rail position)"
Send-DNav $p Details 4500; L2 "Y Details"; Logs "relations" 1
Send-DText $p 4 "focus:Sequel:*" 700; L2 "focus Sequel link"
# fast: open the sequel and go back at once (its cover must not land on Umineko)
Send-DNav $p Accept 150; Send-DNav $p Back 2500; L2 "A then B at once"; Logs "cover|back to" 3
Shot $p "r1-$Tag-01-fast-back"
Send-DText $p 4 "focus:Sequel:*" 700
Send-DNav $p Accept 6000; L2 "A Sequel"; Logs "opened from|cover|relations" 3
Shot $p "r1-$Tag-02-sequel"
Send-DText $p 4 "focus:Previous work:*" 700; L2 "focus Previous work"
Send-DNav $p Accept 6000; L2 "A Previous work"; Logs "opened from|cover" 2
Shot $p "r1-$Tag-03-prev"
Send-DNav $p Back 2000; L2 "B (Chiru)"
Send-DNav $p Back 2500; L2 "B (Umineko)"; Logs "back to" 1
Shot $p "r1-$Tag-04-back"
Send-DNav $p Back 2000; L2 "B (focus link → rail?)"
Send-DNav $p Back 2000; L2 "B (Details closed)"; Logs "Details closed" 1
Stop-VND $p
$out; "errors: " + (Errs $p)
