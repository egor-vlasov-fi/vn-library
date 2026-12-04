param([string]$Exe = "C:\Claude Projects\VN\publish\VNLibrary-win-x64-v1.36.0-preview\VNLibrary.exe", [string]$Tag = "a", [string]$Size = "Default", [string]$Res = "4K")
# v1.37 TV Library: Up from each column of the Grid's first row (and from row 2), compared with the Carousel. Focus path logged.
. "C:\Claude Projects\VN\_work\v1.37\h.ps1"
$D = Prof "p-l1-$Tag" "--size $Size --recent 3 --lastpage Library --libview Grid --libfill 16"
if ($Res -eq "1080") { $env:VNLIBRARY_DEBUG_TV_RECT = "100,100,1920,1080" } else { Remove-Item Env:VNLIBRARY_DEBUG_TV_RECT -ErrorAction SilentlyContinue }
$p = Start-VND -Data $D -Tv -DryRun -Exe $Exe -Window "100,100,1440,880"; Start-Sleep 3
$out = New-Object System.Collections.Generic.List[string]
function L2($what) { $out.Add($what.PadRight(34) + " " + (F $p)) }
function ToCover([int]$col) {
    Send-DText $p 4 "focus:CLANNAD" 600
    for ($i = 1; $i -lt $col; $i++) { Send-DNav $p Right 400 }
}
Send-DNav $p PrevTab 900; Send-DNav $p PrevTab 1500; L2 "LB x2 → Library"
Shot $p "l1-$Tag-01-grid"
foreach ($col in 1..5) {
    ToCover $col; L2 "row 1 col $col"
    Send-DNav $p Up 600; L2 "   Up"
    Send-DNav $p Up 600; L2 "   Up again"
}
ToCover 1; Send-DNav $p Down 600; L2 "row 2 col 1"; Send-DNav $p Up 600; L2 "   Up"; Send-DNav $p Up 600; L2 "   Up again"
ToCover 2; Send-DNav $p Down 600; L2 "row 2 col 2"; Send-DNav $p Up 600; L2 "   Up"; Send-DNav $p Up 600; L2 "   Up again"
ToCover 2; Send-DNav $p Down 500; Send-DNav $p Down 500; L2 "row 3 col 2"; Send-DNav $p Up 600; L2 "   Up"; Send-DNav $p Up 600; L2 "   Up"; Send-DNav $p Up 600; L2 "   Up"
ToCover 4; Send-DNav $p Down 500; Send-DNav $p Down 500; L2 "row 3 col 4"; Send-DNav $p Up 600; L2 "   Up"; Send-DNav $p Up 600; L2 "   Up"; Send-DNav $p Up 600; L2 "   Up"; Send-DNav $p Down 600; L2 "   Down"; Send-DNav $p Down 600; L2 "   Down"
Send-DText $p 4 "click:TvLibViewButton" 1500; L2 "→ Carousel"
Send-DText $p 4 "focus:TV search library" 500; Send-DNav $p Down 700; L2 "carousel cover"; Send-DNav $p Up 600; L2 "   Up"; Send-DNav $p Up 600; L2 "   Up again"
Send-DText $p 4 "click:TvLibViewButton" 1500; L2 "→ Grid"
Stop-VND $p
Remove-Item Env:VNLIBRARY_DEBUG_TV_RECT -ErrorAction SilentlyContinue
$out; "errors: " + (Errs $p)
