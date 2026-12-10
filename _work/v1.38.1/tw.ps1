param([string]$Exe = "C:\Claude Projects\VN\src\VNLibrary\bin\Release\net10.0-windows\win-x64\VNLibrary.exe", [string]$Tag = "after", [string]$Motion = "Full", [string]$Window = "4080,1130,1440,880", [int]$Rounds = 5, [string]$Second = "")
# Issue 2 timing: Continue → Subarashiki Hibi Details → B, repeated, in a NORMAL window on the 1080p monitor (real refresh; never
# activated: VNLIBRARY_DEBUG_WINDOW turns on the activation guard). PostMessage to its own window only; no captures.
$ExeArg = $Exe; . "C:\Claude Projects\VN\_work\v1.38.1\h.ps1"; $Exe = $ExeArg
$D = Prof "p-tw-$Tag-$Motion" "--lastpage Continue --motion $Motion"
$env:DOTNET_ROOT = "$env:USERPROFILE\.dotnet"; $env:VNLIBRARY_DEBUG_WINDOW = $Window; $env:VNLIBRARY_DEBUG_NO_LAUNCH = "1"
$pr = Start-Process $Exe -ArgumentList "--data-dir `"$D`" --tv" -PassThru
for ($i = 0; $i -lt 60 -and $pr.MainWindowHandle -eq 0; $i++) { Start-Sleep -Milliseconds 250; $pr.Refresh() }
$h = $pr.MainWindowHandle; Start-Sleep 6
function Nav([int]$c, [int]$w) { [void][VnDesk]::PostMessage($h, 0x8054, [IntPtr]$c, [IntPtr]::Zero); Start-Sleep -Milliseconds $w }
[void][VnDesk]::CopyData($h, 4, "focus:Subarashiki*"); Start-Sleep 2
for ($k = 1; $k -le $Rounds; $k++) { Nav 9 2000; Nav 5 1800 }
if ($Second) { [void][VnDesk]::CopyData($h, 4, "focus:$Second*"); Start-Sleep 2; Nav 9 2000; Nav 5 1800; Nav 9 2000; Nav 5 1800 }
Remove-Item Env:VNLIBRARY_DEBUG_WINDOW, Env:VNLIBRARY_DEBUG_NO_LAUNCH
[void][VnDesk]::PostMessage($h, 0x10, [IntPtr]::Zero, [IntPtr]::Zero); if (-not $pr.WaitForExit(8000)) { $pr.Kill() }
$log = Get-Content "$D\logs\vnlibrary.log"
"== $Tag $Motion"
$log | Select-String "Timing: details|Perf: Library Details|details filmstrip|ready ahead" | ForEach-Object { ($_.Line -replace '^\S+ (\S+) \[INFO\] ', '$1 ') -replace 'GCs .*?(;|$)', '' }
"errors: " + (($log | Select-String "\[ERROR\]|Exception" | Select-Object -First 3) -join ' / ')

