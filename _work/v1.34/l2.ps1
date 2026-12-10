param([string]$Size = "Default", [string]$Win = "4080,1130,1440,880", [string]$Exe = "", [string]$Tag = "a")
# v1.34 Library Carousel: the user's tags under the title, the Grid's favourite star on carousel covers (neighbours too), live
# update after Add to favorites, Grid and Carousel agree, and after a restart.
. "C:\Claude Projects\VN\_work\v1.34\h.ps1"
$D = Prof "p-l2-$Tag" "--size $Size --recent 5 --tagdemo 1 --libview Carousel"
$a = @{ Data = $D; Tv = $true; DryRun = $true; Window = $Win }; if ($Exe) { $a.Exe = $Exe }
$out = New-Object System.Collections.Generic.List[string]
function L2($what) { $out.Add($what.PadRight(34) + " " + (F $p)) }
function Logs($pat, $n = 1) { (Log-DTail $p $n $pat) | ForEach-Object { $out.Add("   " + ($_ -replace '^.*\[(INFO|WARN)\] ', '')) } }
$p = Start-VND @a
Start-Sleep 3
Send-DNav $p PrevTab 900; Send-DNav $p PrevTab 1500; L2 "Library (carousel)"
Send-DText $p 4 "focus:Doki Doki*" 900; L2 "DDLC selected"; Shot $p "l2-$Tag-01-tags"
Send-DNav $p Left 1200; L2 "Left"; Shot $p "l2-$Tag-02-left"
Send-DNav $p Right 1200; Send-DNav $p Menu 1200; L2 "X → game menu"
Send-DText $p 4 "focus:Artwork*" 600; L2 "focus Artwork & more"; Send-DNav $p Accept 1200; Send-DText $p 4 "focus:Add to favorites*" 600; L2 "focus Add to favorites"; Send-DNav $p Accept 1500; L2 "A"
Send-DNav $p Back 1200; Shot $p "l2-$Tag-03-fav"; L2 "after favorite"
Send-DText $p 4 "focus:Library view*" 600; Send-DNav $p Accept 1800; Shot $p "l2-$Tag-04-grid"; L2 "View → Grid"
Send-DNav $p Accept 1800; L2 "View → Carousel"
Stop-VND $p
$out.Add("errors: " + (Errs $p))
$p = Start-VND @a
Start-Sleep 3
Send-DNav $p PrevTab 900; Send-DNav $p PrevTab 1500; Send-DText $p 4 "focus:Doki Doki*" 900; Shot $p "l2-$Tag-05-restart"; L2 "after restart"
Stop-VND $p
$out; "errors: " + (Errs $p)
