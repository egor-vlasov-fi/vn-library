param([string]$Exe, [string]$Tag, [string]$Disp = "LG")
# Settled captures (in-app PrintWindow, CopyData kind 2): Continue → SubaHibi Details (glow), Back, then Want to read Details + Next.
$ErrorActionPreference = 'Stop'
Import-Module "C:\Claude Projects\VN\tools\harness\vndesk.psm1" -Force -WarningAction SilentlyContinue
$S = "C:\Claude Projects\VN\_work\v1.38.3"
$Win = @{ LG = '-5600,200,1440,880'; G8 = '200,200,1440,880' }[$Disp]
$D = "$S\p-cap-$Tag"; $r = python "$S\mklive.py" $D --lastpage Continue; if ("$r" -notlike 'ok*') { throw $r }
$env:DOTNET_ROOT = "$env:USERPROFILE\.dotnet"; $env:VNLIBRARY_DEBUG_WINDOW = $Win; $env:VNLIBRARY_DEBUG_NO_LAUNCH = "1"
$pr = Start-Process $Exe -ArgumentList "--data-dir `"$D`" --tv" -PassThru
for ($i = 0; $i -lt 80 -and $pr.MainWindowHandle -eq 0; $i++) { Start-Sleep -Milliseconds 250; $pr.Refresh() }
Remove-Item Env:VNLIBRARY_DEBUG_WINDOW, Env:VNLIBRARY_DEBUG_NO_LAUNCH
$h = $pr.MainWindowHandle; Start-Sleep 7
function Nav([int]$c, [int]$w = 600) { [void][VnDesk]::PostMessage($h, 0x8054, [IntPtr]$c, [IntPtr]::Zero); Start-Sleep -Milliseconds $w }
function Shot([string]$n) { [void][VnDesk]::CopyData($h, 2, "$S\shots\$Tag-$n.png"); Start-Sleep -Milliseconds 1500 }
[void][VnDesk]::CopyData($h, 4, "focus:Subarashiki*"); Start-Sleep 2
Shot "1-continue"
Nav 9 2000; Nav 5 2000; Nav 9 2500; Shot "2-details-repeat"
Nav 5 2000; Shot "3-back"
Nav 8 2500; Nav 9 3500; Shot "4-want"
[void][VnDesk]::CopyData($h, 4, "focus:Next saved title"); Start-Sleep 1
Nav 4 2500; Shot "5-want-next"
[void][VnDesk]::PostMessage($h, 0x10, [IntPtr]::Zero, [IntPtr]::Zero); if (-not $pr.WaitForExit(8000)) { $pr.Kill() }
Get-ChildItem "$S\shots\$Tag-*.png" | ForEach-Object Name
"errors: " + ((Get-Content "$D\logs\vnlibrary.log" | Select-String "\[ERROR\]|Exception" | Select-Object -First 3) -join ' / ')
