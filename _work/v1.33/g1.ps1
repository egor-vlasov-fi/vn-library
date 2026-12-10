param([string]$Size = "Default", [string]$Win = "4080,1130,1440,880", [string]$Exe = "", [string]$Tag = "a", [string]$From = "Continue", [string]$Title = "", [int]$Steps = 0, [int]$Recent = 5, [int]$Lb = 0, [string]$Seek = "", [string]$Layout = "Gallery")
# Item 5: Gallery View — synopsis preview, LB/RB source switch inside Details, per-source position, LB/RB outside Details.
. "C:\Claude Projects\VN\_work\v1.33\h.ps1"
$D = Prof "p-g1-$Tag" "--size $Size --recent $Recent --layout $Layout --lastpage $From --dupshots 4"
$a = @{ Data = $D; Tv = $true; DryRun = $true; Window = $Win }; if ($Exe) { $a.Exe = $Exe }
$p = Start-VND @a
Start-Sleep 3
$out = New-Object System.Collections.Generic.List[string]
function L2($what) { $out.Add($what.PadRight(28) + " " + (F $p)) }
function Logs($pat, $n = 1) { (Log-DTail $p $n $pat) | ForEach-Object { $out.Add("   " + ($_ -replace '^.*\[(INFO|WARN)\] ', '')) } }
function Hn($what) { $out.Add(("  hints @ " + $what).PadRight(28) + " " + ((Log-DTail $p 1 "Hints") -replace '^.*Hints: ', '')) }
L2 "start ($From)"
for ($i = 0; $i -lt $Lb; $i++) { Send-DNav $p PrevTab 2000 }; if ($Lb) { L2 "LB x$Lb" }
if ($Seek) { for ($i = 0; $i -lt 10 -and (F $p) -notmatch $Seek; $i++) { Send-DNav $p Right 700 }; for ($i = 0; $i -lt 10 -and (F $p) -notmatch $Seek; $i++) { Send-DNav $p Left 700 }; L2 "seek $Seek" }
for ($i = 0; $i -lt $Steps; $i++) { Send-DNav $p Right 700 }; if ($Steps) { L2 "Right x$Steps" }
if ($Title) { Send-DText $p 4 "focus:$Title*" 900; L2 "focus $Title" }
Send-DNav $p Details 3000; L2 "Y Details"; Logs "synopsis shows|details filmstrip|Gallery" 3; Hn "details"
Shot $p "g1-$Tag-01-details"
Send-DNav $p Right 500; Send-DNav $p Right 500; Send-DNav $p Right 500; L2 "Right x3 (strip)"
Send-DNav $p Right 500; Send-DNav $p Right 500; L2 "Right x2 (shot 3?)"; Hn "strip"
Send-DNav $p PrevTab 1500; L2 "LB"; Logs "TV Gallery|details screenshots" 2; Hn "after LB"
Shot $p "g1-$Tag-02-lb"
Send-DNav $p Right 500; L2 "Right (mine 2)"
Send-DNav $p NextTab 1500; L2 "RB"; Logs "TV Gallery|details screenshots" 2; Hn "after RB"
Shot $p "g1-$Tag-03-rb"
Send-DNav $p PrevTab 1500; L2 "LB again"; Logs "TV Gallery" 1; Shot $p "g1-$Tag-04-lb2"
Send-DNav $p NextTab 1500; L2 "RB again"
Send-DNav $p Details 1200; L2 "Y (synopsis)"; Send-DNav $p Details 1200; L2 "Y (closed)"
Send-DNav $p Back 1500; L2 "B (Details closed)"
Send-DNav $p NextTab 2000; L2 "RB outside Details"; Send-DNav $p PrevTab 2000; L2 "LB outside Details"
Stop-VND $p
$out; "errors: " + (Errs $p)


