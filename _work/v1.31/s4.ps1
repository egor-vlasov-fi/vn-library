param([string]$Win = "4080,1130,1440,880", [string]$Exe = "", [string]$Tag = "a", [switch]$Reuse)
# Section 4 (live VNDB): Discover (from Subahibi) -> BST Details -> Save -> media without Update -> Want to read -> Details ->
# Choose background (frame: pan, zoom, apply) -> Choose poster (wide image) -> cancel case -> restart -> Update -> still there -> reset.
. "C:\Claude Projects\VN\_work\v1.31\h.ps1"
$D = "$S\p-s4-$Tag"
if (-not $Reuse) { $D = Prof "p-s4-$Tag" "--recent 5 --unsave v21069 --nocache 1" }
$a = @{ Data = $D; Tv = $true; DryRun = $true; Window = $Win }; if ($Exe) { $a.Exe = $Exe }
$out = New-Object System.Collections.Generic.List[string]
function L2($what) { $out.Add($what.PadRight(30) + " " + (F $p)) }
function Logs($pat, $n = 1) { (Log-DTail $p $n $pat) | ForEach-Object { $out.Add("   " + ($_ -replace '^.*\[(INFO|WARN)\] ', '')) } }
function Click($name, $wait = 900) { Send-DText $p 4 "click:$name" $wait; L2 "click $name" }
function Focus($name, $wait = 500) { Send-DText $p 4 "focus:$name" $wait; L2 "focus $name" }
$p = Start-VND @a
Start-Sleep 3
if (-not $Reuse) {
  Send-DNav $p NextTab 1200; Send-DNav $p NextTab 1800; L2 "Discover"
  Send-DNav $p Accept 1300; Send-DNav $p PrevTab 900; L2 "Refine Source"
  Send-DNav $p Down 400; Send-DNav $p Accept 1000; L2 "game picker"
  Focus "Starting game: Subarashiki Hibi ~Furenzoku Sonzai~"; Send-DNav $p Accept 900; L2 "Subahibi chosen"
  Send-DNav $p Menu 700
  for ($i = 0; $i -lt 40 -and -not (Log-DTail $p 1 "Discover #1: \d+ result"); $i++) { Start-Sleep -Milliseconds 500 }; Start-Sleep 2
  Logs "Discover #1: \d+ result" 1
  Start-Sleep 1; Focus "BLACK SHEEP TOWN.*" 800
  Send-DNav $p Details 3500; L2 "Y Details"
  Send-DNav $p Up 600; L2 "actions"; Send-DNav $p Accept 1200; L2 "A Save"
  Start-Sleep 9
  Logs "Want to read: (saved|details for v21069|cover for v21069|media for v21069)|Image downloaded|Image download failed" 30
  Shot $p "s4-$Tag-01-saved"
  Send-DNav $p Back 1000; Send-DNav $p PrevTab 2500; L2 "LB → Want to read"; Focus "BLACK SHEEP TOWN.*" 1500
  Shot $p "s4-$Tag-02-want"
  Send-DNav $p Details 2500; L2 "Y Want Details"
  Logs "Want to read details" 1
  Shot $p "s4-$Tag-03-wantdetails"
  # background: Manage saved title -> Choose background -> viewer -> Use as background -> framing
  Send-DNav $p Up 500; Click "Manage saved title" 1200; Shot $p "s4-$Tag-04-manage"
  Click "Choose background…" 2500; Shot $p "s4-$Tag-05-viewer"
  Send-DNav $p Accept 2500; L2 "A Use as background"; Shot $p "s4-$Tag-06-frame"
  for ($i = 0; $i -lt 4; $i++) { Send-DNav $p Right 150 }; Send-DNav $p NextTab 300; Send-DNav $p NextTab 300; Send-DNav $p NextTab 600; L2 "pan + zoom"
  Shot $p "s4-$Tag-07-framed"
  Send-DNav $p Accept 1500; L2 "A Apply"; Logs "Frame editor|background for v21069" 3
  Send-DNav $p Back 1200; L2 "B (viewer closed)"
  Shot $p "s4-$Tag-08-own-bg"
  # poster: a wide picture in the poster slot
  Click "Manage saved title" 1200; Click "Choose poster…" 2500; Send-DNav $p Up 500; Send-DNav $p Right 1500; L2 "next shot"
  Focus "Use as poster" 600; Send-DNav $p Accept 2500; L2 "A Use as poster"
  for ($i = 0; $i -lt 6; $i++) { Send-DNav $p Left 150 }; Send-DNav $p Details 600; Send-DNav $p Details 600; L2 "pan, Fit, Fill"
  Shot $p "s4-$Tag-09-poster-frame"
  Send-DNav $p Accept 1500; L2 "A Apply poster"; Send-DNav $p Back 1200
  Logs "Frame editor|Poster for v21069" 2
  # cancel: change background, move, B -> unchanged
  Click "Manage saved title" 1200; Click "Change background…" 2500; Send-DNav $p Accept 2500; Send-DNav $p Down 300; Send-DNav $p Down 300; Send-DNav $p Back 1200; L2 "frame cancelled"
  Logs "Frame editor" 1; Send-DNav $p Back 1200; L2 "viewer closed"
  Shot $p "s4-$Tag-10-after-cancel"
  Send-DNav $p Back 1500; L2 "B Details closed"
  Shot $p "s4-$Tag-11-shelf"
}
else {
  # restart: the art is still there; Update from VNDB keeps it; reset each slot
  Send-DNav $p NextTab 1200; Send-DNav $p NextTab 1800; Send-DNav $p PrevTab 2500; L2 "Want to read (restart)"; Focus "BLACK SHEEP TOWN.*" 1500
  Shot $p "s4-$Tag-20-restart"
  Click "TV Update details from VNDB" 8000; Logs "Want to read: (update for|details for) v21069" 2
  Shot $p "s4-$Tag-21-after-update"
  Send-DNav $p Details 2500; L2 "Y Want Details"; Shot $p "s4-$Tag-21b-details"
  Send-DNav $p Up 500; Click "Manage saved title" 1200; Click "Choose background…" 2500; Send-DNav $p Accept 2500; L2 "editor"
  Send-DNav $p NextTab 400; Send-DNav $p Right 300; Send-DNav $p Right 300; Send-DNav $p Accept 1500; L2 "A Apply (focus back in viewer?)"
  Send-DNav $p Back 1200; L2 "B (viewer closed → Manage?)"
  Click "Manage saved title" 1300; Shot $p "s4-$Tag-22-manage"; Click "Reset background to automatic" 1500; Logs "reset to automatic" 1
  Shot $p "s4-$Tag-23-reset"
}
(Get-Content "$D\preview-data.json" -Raw | ConvertFrom-Json).wantToRead.items | Where-Object vnId -eq 'v21069' | ForEach-Object { $out.Add("   saved BST: background=" + ($_.backgroundArt | ConvertTo-Json -Compress) + " poster=" + ($_.posterArt | ConvertTo-Json -Compress)) }
Stop-VND $p
$out; "errors: " + (Errs $p)

