param([string]$Win = "4080,1130,1440,880", [string]$Exe = "", [string]$Tag = "a", [string]$Extra = "")
# Per-tab artwork before and after a Discover visit with results (general recommendations via Refine). Counts the wide-art
# backdrops logged per tab (no new line = the colour gradient) and captures each tab.
. "C:\Claude Projects\VN\_work\v1.34\h.ps1"
$D = Prof "p-g3-$Tag" "--recent 5 $Extra"
$a = @{ Data = $D; Tv = $true; DryRun = $true; Window = $Win }; if ($Exe) { $a.Exe = $Exe }
$p = Start-VND @a
Start-Sleep 4
$out = New-Object System.Collections.Generic.List[string]
function Bk { @(Get-Content "$($p.Data)\logs\vnlibrary.log" | Select-String "TV Mode: backdrop \d+x\d+").Count }
function Step($label, $shot, [scriptblock]$go) { $n = Bk; & $go; Start-Sleep -Milliseconds 2200; Shot $p "g3-$Tag-$shot"; $out.Add($label.PadRight(24) + " wide art: " + $(if ((Bk) -gt $n) { "yes" } else { "no (gradient)" }) + "   focus " + (F $p)) }
$out.Add("Continue (start)         wide art: " + $(if ((Bk) -gt 0) { "yes" } else { "no" })); Shot $p "g3-$Tag-01-continue"
Step "Collections" "02-collections" { Send-DNav $p PrevTab 300 }
Step "Library" "03-library" { Send-DNav $p PrevTab 300 }
Step "Want to read" "04-want" { Send-DNav $p NextTab 300; Send-DNav $p NextTab 300; Send-DNav $p NextTab 300 }
Send-DNav $p NextTab 1200; Send-DNav $p Accept 1500; Send-DNav $p Menu 600
for ($i = 0; $i -lt 60 -and -not (Log-DTail $p 1 "Discover #\d+: \d+ result"); $i++) { Start-Sleep -Milliseconds 400 }
Start-Sleep 4; Shot $p "g3-$Tag-05-discover"; $out.Add("Discover: " + (Log-DTail $p 1 "applied:" | ForEach-Object { $_ -replace '^.*applied: ', '' }))
Step "Want to read (after)" "06-want" { Send-DNav $p PrevTab 300 }
Step "Continue (after)" "07-continue" { Send-DNav $p PrevTab 300 }
Step "Collections (after)" "08-collections" { Send-DNav $p PrevTab 300 }
Step "Library (after)" "09-library" { Send-DNav $p PrevTab 300 }
Stop-VND $p
$out; "errors: " + (Errs $p)
