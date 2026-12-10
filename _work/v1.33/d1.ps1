param([string]$Size = "Default", [string]$Win = "4080,1130,1440,880", [string]$Exe = "", [string]$Tag = "a", [string]$Bg = "Artwork", [int]$Refine = 1)
# Bug 3 + item 4 (live VNDB): Discover posters opaque, focused title's own backdrop (initial load, rapid browsing, dwell), Refine › Tags row.
. "C:\Claude Projects\VN\_work\v1.33\h.ps1"
$D = Prof "p-d1-$Tag" "--size $Size --recent 5 --addvn v24:Umineko_no_Naku_Koro_ni --bg $Bg"
$a = @{ Data = $D; Tv = $true; DryRun = $true; Window = $Win }; if ($Exe) { $a.Exe = $Exe }
$p = Start-VND @a
Start-Sleep 3
$out = New-Object System.Collections.Generic.List[string]
function L2($what) { $out.Add($what.PadRight(30) + " " + (F $p)) }
function Logs($pat, $n = 1) { (Log-DTail $p $n $pat) | ForEach-Object { $out.Add("   " + ($_ -replace '^.*\[(INFO|WARN)\] ', '')) } }
Send-DHook $p 0x8056 9 300
Shot $p "d1-$Tag-01-loading"
for ($i = 0; $i -lt 40 -and -not (Log-DTail $p 1 "Discover #\d+: \d+ result"); $i++) { Start-Sleep -Milliseconds 400 }
Start-Sleep -Milliseconds 400; Shot $p "d1-$Tag-02-arrived"; L2 "results"; Logs "TV Discover backdrop" 2
Start-Sleep 3; Shot $p "d1-$Tag-03-rest"; Logs "TV Discover backdrop" 1
for ($i = 0; $i -lt 6; $i++) { Send-DNav $p Right 90 }
Shot $p "d1-$Tag-04-rapid" 300; L2 "rapid Right x6"; Logs "TV Discover backdrop" 3
Start-Sleep 4; Shot $p "d1-$Tag-05-rest2"; Logs "TV Discover backdrop" 2
Send-DNav $p Right 3500; Logs "TV Discover backdrop" 2; Shot $p "d1-$Tag-06-next"
if ($Refine) {
  Send-DText $p 4 "focus:Refine*" 600; Send-DNav $p Accept 1500; L2 "Refine"
  for ($i = 0; $i -lt 3 -and (F $p) -notmatch "Tags|tag"; $i++) { Send-DNav $p NextTab 800 }
  L2 "Tags section?"; Shot $p "d1-$Tag-07-tags"
  Send-DText $p 4 "focus:Search all VNDB tags" 600; L2 "search box"; Shot $p "d1-$Tag-08-search"
  Send-DNav $p Up 600; Send-DNav $p Accept 900; L2 "A on a card (add tag)"; Shot $p "d1-$Tag-09-added"
  Send-DNav $p Details 900; L2 "Y (clear tags)"; Shot $p "d1-$Tag-10-cleared"
}
Stop-VND $p
$out; "errors: " + (Errs $p)
