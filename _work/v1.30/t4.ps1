param([string]$Size = "Default", [string]$Win = "4080,1130,1440,880", [string]$Exe = "", [string]$Tag = "a", [switch]$Menu)
# TV Settings: header (or Window menu) -> Settings -> rows, slider steps and held stick, a choice, a picker, B chain back to the opener.
. "C:\Claude Projects\VN\_work\v1.30\h.ps1"
$D = Prof "p-t4-$Tag" "--size $Size --sounds 1 --recent 5 --queue 2"
$a = @{ Data = $D; Tv = $true; DryRun = $true; Window = $Win }; if ($Exe) { $a.Exe = $Exe }
$p = Start-VND @a
Start-Sleep 3
$out = New-Object System.Collections.Generic.List[string]
function L2($what) { $out.Add($what.PadRight(22) + " " + (F $p)) }
L2 "start"
if ($Menu) { Send-DNav $p Window 900; L2 "window menu"; Send-DNav $p Down 400; L2 "menu down"; Send-DNav $p Accept 1500 }
else {
  Send-DNav $p Up 500; L2 "Up"
  for ($i = 0; $i -lt 8 -and (F $p) -notmatch "Settings"; $i++) { Send-DNav $p Right 350 }
  L2 "header settings"
  Send-DNav $p Accept 1500
}
L2 "opened"
Shot $p "t4-$Tag-01-open"
Send-DNav $p Down 350; L2 "Down"; Send-DNav $p Down 350; L2 "Down"; Send-DNav $p Down 350; L2 "Down (volume)"
Shot $p "t4-$Tag-02-volume"
Send-DNav $p Left 350; L2 "Left (vol-5)"; Send-DNav $p Right 350; Send-DNav $p Right 350; L2 "Right x2 (vol+5)"
[void][VnDesk]::PostMessage((Get-DMain $p), 0x805C, [IntPtr](-900), [IntPtr]1400); Start-Sleep -Milliseconds 1900; L2 "held L-stick left 1.4s"
(Log-DTail $p 14 "TV Settings: Sound volume|Left stick") | ForEach-Object { $out.Add("   $_") }
Shot $p "t4-$Tag-03-after-stick"
Send-DNav $p Up 350; Send-DNav $p Up 350; L2 "Up x2 (motion)"; Send-DNav $p Right 500; L2 "Right (motion)"
(Log-DTail $p 1 "TV Settings: Motion") | ForEach-Object { $out.Add("   $_") }
Send-DNav $p Left 500
foreach ($i in 1..12) { Send-DNav $p Down 220 }; L2 "Down x12 (bottom)"; Shot $p "t4-$Tag-04-bottom"
foreach ($i in 1..12) { Send-DNav $p Up 220 }; L2 "Up x12 (top)"
foreach ($i in 1..7) { Send-DNav $p Down 220 }; L2 "Down x7"
Send-DNav $p Accept 800; L2 "A (picker?)"; Shot $p "t4-$Tag-05-picker"
Send-DNav $p Back 600; L2 "B (close picker)"
Send-DNav $p Back 600; L2 "B (to categories)"; Shot $p "t4-$Tag-06-cats"
Send-DNav $p Down 300; Send-DNav $p Down 300; L2 "cats Down x2"; Send-DNav $p Up 200; Send-DNav $p Down 200; Send-DNav $p Down 200; Send-DNav $p Down 200; L2 "cats fast"
Send-DNav $p Accept 600; L2 "A (enter section)"; Shot $p "t4-$Tag-07-section"
Send-DNav $p NextTab 600; L2 "RB"; Send-DNav $p PrevTab 600; L2 "LB"
Send-DNav $p Back 500; L2 "B"; Send-DNav $p Back 1500; L2 "B (closed)"
Shot $p "t4-$Tag-08-closed"
Send-DNav $p Back 700; L2 "B again"
Stop-VND $p
$out
"settings: " + ((Get-Content "$D\settings.json" -Raw | ConvertFrom-Json) | Select-Object tvSoundVolume, tvMotion | ConvertTo-Json -Compress)
"errors: " + (Errs $p)

