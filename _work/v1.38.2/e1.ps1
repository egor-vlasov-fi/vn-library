param([string]$Exe = "C:\Claude Projects\VN\publish\VNLibrary-win-x64-v1.38.2-preview\VNLibrary.exe", [string]$Tag = "after")
# Issue 1 end to end (published build, visible TV window on the LG, copied FakeGame profile, no game can start):
# TV Mode → Tsui no Sora Remake → Details → Series → Alternative versions → Tsui no Sora (1999) → Details → Save.
. "C:\Claude Projects\VN\_work\v1.38.2\h.ps1"
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$out = New-Object System.Collections.Generic.List[string]
function O($s) { $out.Add($s); Write-Host $s }
$D = Prof "p-e1-$Tag" "--lastpage Continue --motion Full"
function WantIds { python -c "import json,sys;d=json.load(open(sys.argv[1],encoding='utf-8-sig'));print(' '.join(i['vnId'] for i in d['wantToRead']['items']))" "$D\preview-data.json" }
function Count([string]$id) { @((WantIds) -split ' ' | Where-Object { $_ -eq $id }).Count }
function State($what) { Start-Sleep -Milliseconds 300; O ("{0,-38} v3246 x{1}  v28806 x{2} | focus {3}" -f $what, (Count 'v3246'), (Count 'v28806'), (Fv)) }
function LogTail([string]$pat, [int]$n = 1) { (Get-Content "$D\logs\vnlibrary.log" | Select-String $pat | Select-Object -Last $n | ForEach-Object { $_.Line -replace '^\S+ (\S+) \[\w+\] ', '$1 ' }) -join ' / ' }
function Fv { (Get-Content "$D\logs\vnlibrary.log" -Tail 400 | Select-String "settled|Debug focus|Debug click|→ focus" | Select-Object -Last 1).Line -replace '^.*focus ', '' }
function Nav([string]$c, [int]$w = 600) { [void][VnDesk]::PostMessage($script:h, 0x8054, [IntPtr]$Nav[$c], [IntPtr]::Zero); Start-Sleep -Milliseconds $w }
function Txt([string]$t, [int]$w = 600) { [void][VnDesk]::CopyData($script:h, 4, $t); Start-Sleep -Milliseconds $w }
function Uia([string]$prefix) {
    $root = [System.Windows.Automation.AutomationElement]::FromHandle($script:h)
    $all = $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
    foreach ($e in $all) { try { if ($e.Current.Name -like "$prefix*" -and -not $e.Current.IsOffscreen) { return $e } } catch {} }
    $null
}
function MouseClick($el) {
    $r = $el.Current.BoundingRectangle; $win = [System.Windows.Automation.AutomationElement]::FromHandle($script:h).Current.BoundingRectangle
    $x = [int]($r.X + $r.Width / 2 - $win.X); $y = [int]($r.Y + $r.Height / 2 - $win.Y); $lp = [IntPtr](($y -shl 16) -bor ($x -band 0xFFFF))
    [void][VnDesk]::PostMessage($script:h, 0x200, [IntPtr]0, $lp); Start-Sleep -Milliseconds 120
    [void][VnDesk]::PostMessage($script:h, 0x201, [IntPtr]1, $lp); Start-Sleep -Milliseconds 90
    [void][VnDesk]::PostMessage($script:h, 0x202, [IntPtr]0, $lp); Start-Sleep -Milliseconds 700
    "client ($x,$y) of '$($el.Current.Name)'"
}
function SaveButtonName { $b = Uia "Save Tsui no Sora"; if ($b) { $b.Current.Name } else { $b = Uia "Remove Tsui no Sora"; if ($b) { $b.Current.Name } else { "(no save button)" } } }
function Shot([string]$n) {
    Add-Type -AssemblyName System.Drawing; Add-Type -Namespace Pw -Name W -MemberDefinition '[DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint f);' -ErrorAction SilentlyContinue
    $bmp = New-Object System.Drawing.Bitmap 3840, 2160; $g = [System.Drawing.Graphics]::FromImage($bmp); $dc = $g.GetHdc(); [void][Pw.W]::PrintWindow($script:h, $dc, 2); $g.ReleaseHdc($dc); $g.Dispose()
    $sm = New-Object System.Drawing.Bitmap $bmp, 1280, 720; $sm.Save("$S\shots\e1-$Tag-$n.png"); $sm.Dispose(); $bmp.Dispose()
}
function ToPartDetails([string]$how) {
    if ($how -eq 'Y') { Nav Details 2500 } else { Nav Accept 900; Txt "focus:Series: Details*" 500; Nav Accept 2500 }
}

# ---- run 1 ----
$pr = Start-Visible $Exe $D $Displays.LG.Win; $script:h = $pr.MainWindowHandle; Start-Sleep 8
O "== run 1 (fresh profile; saved before: v3246 x$(Count 'v3246'), v28806 x$(Count 'v28806'))"
Nav PrevTab 1500; Nav Accept 1500
for ($i = 0; $i -lt 14 -and -not ((Fv) -match 'Tsui no Sora Remake'); $i++) { Nav Right 450 }
State "Library: on Tsui no Sora Remake"
Nav Details 2500; State "Y → library Details"
Shot "1-library-details"
Txt "focus:Series" 700; State "focus Series (action row)"
Nav Accept 1200; Start-Sleep 5; State "A → Series shelf"
Nav Down 700; State "Down → Alternative versions"
Shot "2-shelf"
ToPartDetails 'Y'; State "Y → Tsui no Sora (1999) Details"
O ("   save button: " + (SaveButtonName))
Shot "3-part-details-before"
Nav Accept 1200; State "A on Save"
O ("   log: " + (LogTail "Details save:")); O ("   save button: " + (SaveButtonName))
Shot "4-part-details-saved"
Nav Accept 1200; State "A again (toggle: remove)"
O ("   save button: " + (SaveButtonName))
Nav Accept 1200; State "A again (save)"
Nav Accept 150; Nav Accept 1200; State "A A quickly (remove, save)"
O ("   save button: " + (SaveButtonName))
# mouse: the first button press after controller input only shows the pointer again (v1.20 design); then remove, then save
$b = Uia "Remove Tsui no Sora"; O ("   mouse " + (MouseClick $b)); State "mouse click (reveals the pointer)"; O ("   " + (LogTail "pointer (shown|hidden)"))
# a posted click cannot hit-test without the real cursor (WPF tracks it); the click path is exercised with UIA Invoke instead
$b = Uia "Remove Tsui no Sora"; $b.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep -Milliseconds 900; State "click (UIA Invoke): remove"
O ("   save button: " + (SaveButtonName))
$b = Uia "Save Tsui no Sora"; $b.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep -Milliseconds 900; State "click (UIA Invoke): save"
$b = Uia "Remove Tsui no Sora"; $b.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); $b2 = $null; Start-Sleep -Milliseconds 120; $b2 = Uia "Save Tsui no Sora"; $b2.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep -Milliseconds 900; State "click click quickly (remove, save)"
O ("   save button: " + (SaveButtonName)); O ("   log: " + (LogTail "Details save:" 4))
Nav Back 1500; State "B → shelf"
Shot "5-shelf-after"
O ("   card: " + ((Uia "Alternative versions part 1")?.Current.Name))
# v1.38.1 fix kept: Details from the shelf several more times (Y and A → Details)
foreach ($r in 1..4) { ToPartDetails ($(if ($r % 2) { 'A' } else { 'Y' })); State "[$r] $(if ($r % 2) { 'A → Details' } else { 'Y → Details' })"; Nav Back 1500; State "[$r] B → shelf" }
Nav Back 1200; State "B → library Details"
Nav Back 1000; State "B → library"
Nav NextTab 1200; Nav NextTab 1500; State "RB RB → Want to read"
Txt "focus:Tsui no Sora*" 900; State "focus a Tsui no Sora poster on Want to read"
Shot "6-want"
O ("   errors: " + (LogTail "\[ERROR\]|Exception" 3))
Stop-Visible $pr
O ("after exit: preview-data has v3246 x$(Count 'v3246'), v28806 x$(Count 'v28806'); settings/want files: " + ((Get-ChildItem $D -Filter *.json | ForEach-Object Name) -join ','))
# ---- run 2: restart ----
$pr = Start-Visible $Exe $D $Displays.LG.Win; $script:h = $pr.MainWindowHandle; Start-Sleep 8
O "== run 2 (restart, same profile)"
Nav NextTab 1500; State "RB → Want to read"
Txt "focus:Tsui no Sora*" 900; State "focus a Tsui no Sora poster on Want to read"
O ("   want log: " + (LogTail "Want to read.*(loaded|items|page)" 1))
Shot "7-want-after-restart"
Stop-Visible $pr
O ("final: v3246 x$(Count 'v3246'), v28806 x$(Count 'v28806'); total saved $(((WantIds) -split ' ').Count)")
$out | Set-Content "$S\results\e1-$Tag.txt"



