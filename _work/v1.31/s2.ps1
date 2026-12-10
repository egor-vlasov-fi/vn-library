param([string]$Size = "Default", [string]$Win = "4080,1130,1440,880", [string]$Exe = "", [string]$Tag = "a")
# Section 2: Refine tag cards keep their bounds when toggled; focus vs selected; several tags, clear, fast moves, catalog search, return after search.
. "C:\Claude Projects\VN\_work\v1.31\h.ps1"
$D = Prof "p-s2-$Tag" "--size $Size --recent 5"
$env:VNLIBRARY_DEBUG_DISCOVER_FAKE = "24"
$a = @{ Data = $D; Tv = $true; DryRun = $true; Window = $Win }; if ($Exe) { $a.Exe = $Exe }
$p = Start-VND @a
Start-Sleep 3
$out = New-Object System.Collections.Generic.List[string]
function L2($what) { $out.Add($what.PadRight(28) + " " + (F $p)) }
Send-DNav $p NextTab 1200; Send-DNav $p NextTab 1800
Send-DNav $p Up 600; Send-DNav $p Accept 1300; L2 "Refine"
Shot $p "s2-$Tag-01-before"
Send-DNav $p Accept 900; L2 "A Mystery (on)"
Shot $p "s2-$Tag-02-after"
Send-DNav $p Right 500; Shot $p "s2-$Tag-03-focus-next"
Send-DNav $p Accept 600; Send-DNav $p Right 300; Send-DNav $p Accept 600; L2 "Romance + Comedy on"
for ($i = 0; $i -lt 6; $i++) { Send-DNav $p Right 120 }; L2 "fast Right x6"
for ($i = 0; $i -lt 8; $i++) { Send-DNav $p Left 120 }; L2 "fast Left x8"
Send-DNav $p Right 300; Send-DNav $p Accept 600; L2 "Romance off"
Shot $p "s2-$Tag-04-multi"
Send-DNav $p Details 700; L2 "Y clear"
Send-DNav $p Accept 600; L2 "A again"
Send-DNav $p Down 500; L2 "Down (search)"
Send-DText $p 1 "time loop" 2500; L2 "typed 'time loop'"
Send-DNav $p Right 400; Send-DNav $p Right 400; Send-DNav $p Right 600; L2 "Right x3 (first match)"
Send-DNav $p Accept 900; L2 "A add match"
Shot $p "s2-$Tag-05-extra"
Send-DNav $p Up 600; L2 "Up (cards)"
Send-DNav $p Menu 1500; L2 "X Find (fake rail)"
Send-DNav $p Up 600; Send-DNav $p Accept 1300; L2 "Refine again"
Shot $p "s2-$Tag-06-return"
(Get-Content "$D\logs\vnlibrary.log" | Select-String "card '|cards sized") | ForEach-Object { $out.Add("   " + ($_ -replace '^.*\[INFO\] ', '')) }
Stop-VND $p
Remove-Item Env:VNLIBRARY_DEBUG_DISCOVER_FAKE -ErrorAction SilentlyContinue
$out; "errors: " + (Errs $p)
