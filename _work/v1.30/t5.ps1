param([string]$Size = "Default", [string]$Win = "4080,1130,1440,880", [string]$Exe = "", [string]$Tag = "a", [switch]$NoFind)
# Discover Refine: header Refine -> Tags cards -> Options -> Source picker -> B (restored) -> again -> X Find (live VNDB) -> posters.
. "C:\Claude Projects\VN\_work\v1.30\h.ps1"
$D = Prof "p-t5-$Tag" "--size $Size --recent 5"
$env:VNLIBRARY_DEBUG_DISCOVER_FAKE = "24"
$a = @{ Data = $D; Tv = $true; DryRun = $true; Window = $Win }; if ($Exe) { $a.Exe = $Exe }
$p = Start-VND @a
Start-Sleep 3
$out = New-Object System.Collections.Generic.List[string]
function L2($what) { $out.Add($what.PadRight(24) + " " + (F $p)) }
Send-DNav $p NextTab 1200; Send-DNav $p NextTab 1800; L2 "Discover"
Shot $p "t5-$Tag-01-rail"
Send-DNav $p Up 500; L2 "Up"
for ($i = 0; $i -lt 4 -and (F $p) -notmatch "Refine"; $i++) { Send-DNav $p Right 350 }
L2 "on Refine"
Send-DNav $p Accept 1200; L2 "A (Refine opened)"
Send-DNav $p Accept 600; L2 "A toggle card 1"
Send-DNav $p Right 400; Send-DNav $p Right 400; L2 "Right x2"
Send-DNav $p Accept 600; L2 "A toggle card 3"
Send-DNav $p Right 600; L2 "Right (focus card 4)"
Shot $p "t5-$Tag-02-tags"
Send-DNav $p Down 500; L2 "Down (search)"; Send-DNav $p Right 400; L2 "Right (clear?)"; Send-DNav $p Down 400; L2 "Down (Find)"
Send-DNav $p NextTab 900; L2 "RB (Options)"; Send-DNav $p Right 500; L2 "Right (language)"; Send-DNav $p Down 300; Send-DNav $p Right 500; L2 "length"
Shot $p "t5-$Tag-03-options"
Send-DNav $p PrevTab 600; Send-DNav $p PrevTab 900; L2 "LB LB (Source)"
Send-DNav $p Down 400; L2 "Down (game)"; Send-DNav $p Accept 900; L2 "A (game picker)"; Shot $p "t5-$Tag-04-picker"
Send-DNav $p Down 300; L2 "Down"; Send-DNav $p Back 700; L2 "B (picker closed)"
(Log-DTail $p 1 "Refine opened") | ForEach-Object { $out.Add("   $_") }
Send-DNav $p Back 1000; L2 "B (Refine closed)"
(Log-DTail $p 1 "Refine closed") | ForEach-Object { $out.Add("   $_") }
if (-not $NoFind) {
  Send-DNav $p Accept 1200; L2 "A (Refine again)"
  Send-DNav $p Right 400; L2 "Right (filters only)"; Send-DNav $p Menu 600; L2 "X (blocked)"; (Log-DTail $p 1 "not run") | ForEach-Object { $out.Add("   $_") }; Send-DNav $p NextTab 900; Send-DNav $p Accept 600; L2 "RB, A toggle"
  Send-DNav $p Menu 600; L2 "X (Find)"
  for ($i = 0; $i -lt 30 -and -not ((Log-DTail $p 1 "Discover: \d+ result|Discover failed")); $i++) { Start-Sleep -Milliseconds 500 }
  Start-Sleep 2.5; L2 "after search"
  (Log-DTail $p 3 "Discover: |TV Discover strip") | ForEach-Object { $out.Add("   $_") }
  Shot $p "t5-$Tag-05-after-find"
}
Stop-VND $p
Remove-Item Env:VNLIBRARY_DEBUG_DISCOVER_FAKE -ErrorAction SilentlyContinue
$out
"errors: " + (Errs $p)

