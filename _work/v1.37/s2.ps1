param([string]$Size = "Default", [string]$Res = "4K", [string]$Exe = "", [string]$Tag = "a")
# v1.36 Sort (TV Library Grid + Carousel, Want to read) with the pad, selection kept, Details order, persistence across a restart;
# Play Next in the launch menu (add / remove / reachability).
. "C:\Claude Projects\VN\_work\v1.37\h.ps1"
$D = Prof "p-s2-$Tag" "--size $Size --recent 3 --lastpage Library --libview Grid --wantlayout Single --nodate v7 --queue 0"
if ($Res -eq "1080") { $env:VNLIBRARY_DEBUG_TV_RECT = "100,100,1920,1080" } else { Remove-Item Env:VNLIBRARY_DEBUG_TV_RECT -ErrorAction SilentlyContinue }
$a = @{ Data = $D; Tv = $true; DryRun = $true; Window = "100,100,1440,880" }; if ($Exe) { $a.Exe = $Exe }
$out = New-Object System.Collections.Generic.List[string]
function L2($what) { $out.Add($what.PadRight(34) + " " + (F $p)) }
function Logs($pat, $n = 1) { (Log-DTail $p $n $pat) | ForEach-Object { $out.Add("   " + ($_ -replace '^.*\[(INFO|WARN)\] ', '')) } }
function Walk([string]$cmd, [string]$want, [int]$max = 8) { for ($i = 0; $i -lt $max -and -not ((F $p) -match $want); $i++) { Send-DNav $p $cmd 350 }; L2 "$cmd → /$want/" }
function Need([string]$want) { if (-not ((F $p) -match $want)) { $out.Add("   !! expected /$want/, focus " + (F $p)); Stop-VND $p; $out; "errors: " + (Errs $p); exit 1 } }
function PickSort([string]$label) { Need "Sort (library|saved)"; Send-DNav $p Accept 900; L2 "A → sort sheet"; Walk Up "Sort by (Recently played|Recently saved)" 5; Walk Down ([regex]::Escape("Sort by $label")) 5; Need ([regex]::Escape("Sort by $label")); Send-DNav $p Accept 1500; L2 "A on $label" }
$p = Start-VND @a; Start-Sleep 3
L2 "start"
Send-DNav $p PrevTab 900; Send-DNav $p PrevTab 1500; L2 "LB x2 → Library"
Send-DNav $p Down 600; Send-DNav $p Right 400; Send-DNav $p Right 400; L2 "Right x2 (select a game)"; Need "^(cover|Button) '(?!Desktop Mode|Settings|Window|TV |Sort|Status|Library view|Play)"
Walk Up "Sort library|Status filter|search|collection|Library view" 3; Need "Sort library|Status filter|search|collection|Library view"
Walk Right "Sort library" 6; Shot $p "s2-$Tag-01-bar"
PickSort "Title Z–A"; Logs "TV Library sort" 1; Shot $p "s2-$Tag-02-za"
Send-DNav $p Down 800; L2 "Down → cover"
Send-DNav $p Right 300; Send-DNav $p Right 300; Send-DNav $p Right 300; Walk Up "Sort library|Library view|Status|collection" 3; Walk Right "Sort library" 3; PickSort "Recently played"; Logs "TV Library sort" 1
Walk Left "Library view" 3; Need "Library view"; Send-DNav $p Accept 1500; L2 "A → Carousel"; Logs "TV Library carousel: \d+ cover|Library view" 2
Walk Right "Sort library" 3; PickSort "Recently added"; Logs "TV Library sort|carousel: \d+ cover" 2; Shot $p "s2-$Tag-03-car-added"
Send-DNav $p Down 800; L2 "Down → carousel cover"; Send-DNav $p Right 600; L2 "Right in carousel"
Send-DNav $p Up 500; L2 "Up from carousel"; Walk Right "Sort library" 3; PickSort "Title A–Z"; Logs "TV Library sort|carousel: \d+ cover" 2; Shot $p "s2-$Tag-04-car-az"
Send-DNav $p Back 900; L2 "B on Sort"
# Want to read
Send-DNav $p NextTab 900; Send-DNav $p NextTab 900; Send-DNav $p NextTab 1500; L2 "→ Want to read"
Send-DNav $p Down 600; L2 "Down"; Need "On Steam|Saved|In your library|Details not|Sort saved"; if ((F $p) -match "Sort saved") { Send-DNav $p Down 600 }; Send-DNav $p Right 400; Send-DNav $p Right 400; L2 "Right x2"
Walk Up "Sort saved" 4; Shot $p "s2-$Tag-05-want"
PickSort "Title A–Z"; Logs "TV Want to read sort" 1; Shot $p "s2-$Tag-06-want-az"
PickSort "Oldest saved"; Logs "TV Want to read sort" 1
Send-DNav $p Down 600; L2 "Down → card"; Need "^cover|On Steam|Saved"; Send-DNav $p Details 3000; L2 "Y → Details"; Logs "TV Want to read: Details for" 1
Send-DNav $p Down 300; Send-DNav $p Down 300; Send-DNav $p Accept 1500; L2 "A Next"; Logs "Want to read details: (Next|A on)" 1
Shot $p "s2-$Tag-07-details"
Send-DNav $p Back 1500; L2 "B → shelf"
Stop-VND $p; Start-Sleep 1
$p = Start-VND @a; Start-Sleep 3
L2 "restart"
Send-DNav $p PrevTab 900; Send-DNav $p PrevTab 1500; L2 "LB x2 → Library"
Send-DText $p 4 "focus:TvLibSortButton" 500; L2 "Library sort after restart"
Send-DNav $p NextTab 900; Send-DNav $p NextTab 900; Send-DNav $p NextTab 1500; Send-DText $p 4 "focus:TvWantSortButton" 500; L2 "Want sort after restart"
Send-DNav $p PrevTab 900; Send-DNav $p PrevTab 900; Send-DNav $p PrevTab 1500; L2 "back to Library"
$out.Add("   settings: " + ((Get-Content "$D\settings.json" -Raw | ConvertFrom-Json) | Select-Object tvLibrarySort, tvWantSort | ConvertTo-Json -Compress))
$out.Add("   sidecar: " + ((Get-Content "$D\preview-data.json" -Raw | ConvertFrom-Json).settings.app.values | Select-Object tvLibrarySort, tvWantSort | ConvertTo-Json -Compress))
# Play Next in the launch menu
Send-DNav $p Down 800; L2 "Down → cover"; Need "^(cover|Button) '(?!Desktop Mode|Settings|Window|TV |Sort|Status|Library view|Play)"
Send-DNav $p Accept 1200; L2 "A → launch menu"; Need "'Play'"; Shot $p "s2-$Tag-08-menu"
Send-DNav $p Down 500; L2 "Down"; Need "Play Next"
Send-DNav $p Accept 1200; L2 "A (add)"; Logs "Play Next: (added|removed|not added)" 1; Shot $p "s2-$Tag-09-added"
Send-DNav $p Accept 1200; L2 "A (remove)"; Logs "Play Next: (added|removed|not added)" 1
Send-DNav $p Accept 1200; L2 "A (add again)"; Logs "Play Next: (added|removed|not added)" 1
Walk Down "More actions" 8; Shot $p "s2-$Tag-10-last-row"
Need "More actions"; Send-DNav $p Accept 1200; L2 "A → full game menu"; Walk Down "Play Next" 10; Need "Play Next"; Send-DNav $p Accept 1200; L2 "A in game menu"; Logs "Play Next: " 1
Send-DNav $p Back 900; Send-DNav $p Back 900; L2 "B B"
$out.Add("   queue: " + ((Get-Content "$D\preview-data.json" -Raw | ConvertFrom-Json).playNext.items | ForEach-Object title) -join ', ')
Stop-VND $p
Remove-Item Env:VNLIBRARY_DEBUG_TV_RECT -ErrorAction SilentlyContinue
$out; "errors: " + (Errs $p)

