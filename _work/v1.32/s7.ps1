param([string]$Size = "Large", [string]$Win = "100,100,1440,880", [string]$Exe = "", [string]$Tag = "a", [string]$Motion = "Full")
# Section 7 + 6: Settings footer inside the surface; Details layout Legacy → Gallery with the pad; persists across a restart.
. "C:\Claude Projects\VN\_work\v1.32\h.ps1"
$D = Prof "p-s7-$Tag" "--size $Size --motion $Motion --recent 5"
$a = @{ Data = $D; Tv = $true; DryRun = $true; Window = $Win }; if ($Exe) { $a.Exe = $Exe }
$out = New-Object System.Collections.Generic.List[string]
$p = Start-VND @a
Start-Sleep 3
function L2($what) { $out.Add($what.PadRight(30) + " " + (F $p)) }
function Logs($pat, $n = 1) { (Log-DTail $p $n $pat) | ForEach-Object { $out.Add("   " + ($_ -replace '^.*\[(INFO|WARN)\] ', '')) } }
function Hn($what) { $out.Add(("  hints @ " + $what).PadRight(30) + " " + ((Log-DTail $p 1 "Hints") -replace '^.*Hints', '')) }
Send-DHook $p 0x8056 4 2000; L2 "Settings (hook)"; Hn "sections"
Shot $p "s7-$Tag-01-settings-cats"
Hn "rows"
for ($i = 0; $i -lt 12 -and (F $p) -notmatch "Details layout"; $i++) { Send-DNav $p Down 300 }
L2 "on Details layout"; Hn "layout row"
Send-DNav $p Right 900; L2 "Right (Gallery)"; Logs "Details layout" 1
Shot $p "s7-$Tag-02-settings-row"
Send-DNav $p Back 900; L2 "B (sections)"; Hn "after B"
Send-DNav $p Back 1500; L2 "B (Settings closed)"; Hn "page"
Send-DNav $p Details 3000; L2 "Y Details"; Logs "details filmstrip" 1
Stop-VND $p
$out.Add("restart (same profile)")
$p = Start-VND @a
Start-Sleep 3
Send-DNav $p Details 3000; L2 "Y Details after restart"; Hn "details"
Shot $p "s7-$Tag-03-gallery-after-restart"
Send-DNav $p Details 1500; L2 "Y synopsis"; Shot $p "s7-$Tag-04-gallery-synopsis"; Send-DNav $p Back 1200; L2 "B"
Stop-VND $p
python -c "import json;print('settings.json tvDetailsLayout =', json.load(open(r'$D\settings.json',encoding='utf-8-sig')).get('tvDetailsLayout'), '| sidecar =', json.load(open(r'$D\preview-data.json',encoding='utf-8-sig'))['settings']['app']['values'].get('tvDetailsLayout'))"
$out; "errors: " + (Errs $p)
