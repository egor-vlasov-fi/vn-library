param([string]$Exe = "", [string]$Tag = "a", [string]$Layout = "Single")
# v1.35 removing the shown title from Details (Manage saved title › Remove): back on the nearest remaining title.
. "C:\Claude Projects\VN\_work\v1.35\h.ps1"
$D = Prof "p-r1-$Tag" "--recent 5 --wantlayout $Layout"
$a = @{ Data = $D; Tv = $true; DryRun = $true; Window = "100,100,1440,880" }; if ($Exe) { $a.Exe = $Exe }
$p = Start-VND @a
Start-Sleep 3
$out = New-Object System.Collections.Generic.List[string]
function L2($what) { $out.Add($what.PadRight(30) + " " + (F $p)) }
Send-DNav $p NextTab 1500; Send-DNav $p Down 600; Send-DNav $p Details 3000; L2 "Details"
Send-DText $p 4 "click:Next saved title" 1500; L2 "Next"
Send-DText $p 4 "click:Manage saved title" 1500; L2 "Manage"
Send-DText $p 4 "click:Remove from Want to read" 2500; L2 "Remove"
(Log-DTail $p 6 "Want to read: Details|Details for|removed|Removed|Want to read details") | ForEach-Object { $out.Add("   " + ($_ -replace '^.*\[(INFO|WARN)\] ', '')) }
Stop-VND $p
$out; "errors: " + (Errs $p)
