param([string]$Size = "Default", [string]$Win = "4080,1130,1440,880", [string]$Exe = "", [string]$Tag = "a")
# Discover Details: Y on a poster -> rail switch (fast) -> actions -> screenshots -> viewer -> B chain -> same poster in the rail.
. "C:\Claude Projects\VN\_work\v1.30\h.ps1"
$D = Prof "p-t6-$Tag" "--size $Size --recent 5"
$env:VNLIBRARY_DEBUG_DISCOVER_FAKE = "24"
$a = @{ Data = $D; Tv = $true; DryRun = $true; Window = $Win }; if ($Exe) { $a.Exe = $Exe }
$p = Start-VND @a
Start-Sleep 3
$out = New-Object System.Collections.Generic.List[string]
function L2($what) { $out.Add($what.PadRight(24) + " " + (F $p)) }
Send-DNav $p NextTab 1200; Send-DNav $p NextTab 1800; Send-DNav $p Right 500; L2 "Discover poster 2"
Send-DNav $p Details 4000; L2 "Y (details)"
Shot $p "t6-$Tag-01-details"
Send-DNav $p Right 120; Send-DNav $p Right 120; Send-DNav $p Left 3500; L2 "Right Right Left (fast)"
(Log-DTail $p 2 "Details for|Details closed") | ForEach-Object { $out.Add("   $_") }
Shot $p "t6-$Tag-02-after-switch"
Send-DNav $p Up 500; L2 "Up (actions)"
for ($i = 0; $i -lt 7 -and (F $p) -notmatch "Screenshot"; $i++) { Send-DNav $p Right 300 }
L2 "Right.. (screenshot)"; Send-DNav $p Right 400; L2 "Right (shot 2)"
Shot $p "t6-$Tag-03-shot"
Send-DNav $p Accept 2500; L2 "A (viewer)"; Shot $p "t6-$Tag-04-viewer"
Send-DNav $p Back 800; L2 "B (viewer closed)"
Send-DNav $p Down 500; L2 "Down (rail)"
Send-DNav $p Back 1500; L2 "B (details closed)"
Shot $p "t6-$Tag-05-back"
Stop-VND $p
Remove-Item Env:VNLIBRARY_DEBUG_DISCOVER_FAKE -ErrorAction SilentlyContinue
$out
"errors: " + (Errs $p)
