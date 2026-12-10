param([string]$Size = "Default", [string]$Win = "4080,1130,1440,880", [string]$Exe = "", [string]$Tag = "a")
# v1.34 mouse paths (simulated Click events via the debug by-name hook): chevrons, a dot, a rail card (select, then actions),
# Info → Details, a Details rail card, a Details thumbnail (select, then the viewer).
. "C:\Claude Projects\VN\_work\v1.34\h.ps1"
$D = Prof "p-m1-$Tag" "--size $Size --recent 5 --addvn v24:Umineko_no_Naku_Koro_ni"
$a = @{ Data = $D; Tv = $true; DryRun = $true; Window = $Win }; if ($Exe) { $a.Exe = $Exe }
$p = Start-VND @a
Start-Sleep 3
$out = New-Object System.Collections.Generic.List[string]
function L2($what) { $out.Add($what.PadRight(34) + " " + (F $p)) }
function Logs($pat, $n = 1) { (Log-DTail $p $n $pat) | ForEach-Object { $out.Add("   " + ($_ -replace '^.*\[(INFO|WARN)\] ', '')) } }
Send-DHook $p 0x8056 9 300
for ($i = 0; $i -lt 40 -and -not (Log-DTail $p 1 "Discover #\d+: \d+ result"); $i++) { Start-Sleep -Milliseconds 400 }
Start-Sleep 4
Send-DText $p 4 "click:Next screenshot" 1500; Logs "TV Discover preview" 1
Send-DText $p 4 "click:Next screenshot" 1500; Logs "TV Discover preview" 1
Send-DText $p 4 "click:Screenshot 6 of*" 1500; Logs "TV Discover preview" 1; Shot $p "m1-$Tag-01-dot"
Send-DText $p 4 "click:Previous screenshot" 1500; Logs "TV Discover preview" 1
Send-DText $p 4 "click:Hentai Prison*" 2000; L2 "click a card (select)"; Logs "TV Discover preview" 1
Send-DText $p 4 "click:Hentai Prison*" 1500; L2 "click it again (actions)"; Send-DNav $p Back 1000; L2 "B"
Send-DText $p 4 "click:TvDiscoverInfoButton" 3000; L2 "click Info"; Shot $p "m1-$Tag-02-details"
Send-DText $p 4 "click:Suggestion: Fate*" 3000; L2 "click a Details rail card"
Send-DText $p 4 "click:VNDB screenshot 6 of 8" 1500; L2 "click thumbnail 3 (select)"; Shot $p "m1-$Tag-03-thumb"
Send-DText $p 4 "click:VNDB screenshot 6 of 8" 1500; L2 "click it again (viewer)"; Logs "Viewer:" 1
Send-DNav $p Back 1200; L2 "B (viewer)"; Send-DNav $p Back 1500; L2 "B (Details)"
Stop-VND $p
$out; "errors: " + (Errs $p)
