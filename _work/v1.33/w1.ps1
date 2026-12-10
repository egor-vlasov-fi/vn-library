param([string]$Size = "Default", [string]$Win = "4080,1130,1440,880", [string]$Exe = "", [string]$Tag = "a", [int]$Fill = 30, [int]$Downs = 5)
# Bug 1: Want to read grid — Down several rows, Up one row at a time (offscreen rows), first row → header, Down → grid.
. "C:\Claude Projects\VN\_work\v1.33\h.ps1"
$D = Prof "p-w1-$Tag" "--size $Size --recent 5 --wantfill $Fill"
$a = @{ Data = $D; Tv = $true; DryRun = $true; Window = $Win }; if ($Exe) { $a.Exe = $Exe }
$p = Start-VND @a
Start-Sleep 3
$out = New-Object System.Collections.Generic.List[string]
function L2($what) { $out.Add($what.PadRight(26) + " " + (F $p) + "   " + ((Log-DTail $p 1 "TV Want to read: (Up|Down)") -replace '^.*TV Want to read: ', '| ')) }
Send-DNav $p NextTab 2500; L2 "RB (Want to read)"
Send-DNav $p Down 800; L2 "Down (into grid?)"
for ($i = 1; $i -le $Downs; $i++) { Send-DNav $p Down 700; L2 "Down $i" }
Shot $p "w1-$Tag-01-down"
for ($i = 1; $i -le $Downs + 2; $i++) { Send-DNav $p Up 700; L2 "Up $i"; if ($i -eq 1) { Shot $p "w1-$Tag-02-up1" } }
Shot $p "w1-$Tag-03-header"
Send-DNav $p Down 800; L2 "Down (back to grid)"
Send-DNav $p Right 500; Send-DNav $p Right 500; L2 "Right x2"
for ($i = 1; $i -le 3; $i++) { Send-DNav $p Down 600 }; L2 "Down x3 (col 3)"
Send-DNav $p Up 600; L2 "Up (col 3)"
# Last row (shorter): go to the end, then Down/Up
for ($i = 1; $i -le 12; $i++) { Send-DNav $p Down 350 }; L2 "Down to last row"
Send-DNav $p Up 600; L2 "Up from last row"
Shot $p "w1-$Tag-04-end"
Stop-VND $p
$out; "errors: " + (Errs $p)

