param([string]$Tag = "real", [string]$NoFx = "", [string]$Win = "4080,1130,1440,880", [string]$Size = "Default", [string]$Motion = "Full")
# Same as t2 -Quick, but on the normal desktop (secondary monitor, window not activated) to get valid frame timing.
. "C:\Claude Projects\VN\_work\v1.30\h.ps1"
$D = Prof "p-t3-$Tag" "--size $Size --motion $Motion --recent 10 --queue 3"
$env:VNLIBRARY_DEBUG_DISCOVER_FAKE = "24"; $env:DOTNET_ROOT = "$env:USERPROFILE\.dotnet"; $env:VNLIBRARY_DEBUG_WINDOW = $Win; $env:VNLIBRARY_DEBUG_NO_LAUNCH = "1"
if ($NoFx) { $env:VNLIBRARY_DEBUG_NOFX = $NoFx } else { Remove-Item Env:VNLIBRARY_DEBUG_NOFX -ErrorAction SilentlyContinue }
$proc = Start-Process "C:\Claude Projects\VN\src\VNLibrary\bin\Debug\net10.0-windows\win-x64\VNLibrary.exe" -ArgumentList "--data-dir `"$D`" --tv" -PassThru
for ($i = 0; $i -lt 80 -and $proc.MainWindowHandle -eq [IntPtr]::Zero; $i++) { Start-Sleep -Milliseconds 250; $proc.Refresh() }
$h = $proc.MainWindowHandle
function Nav($c, $w) { [void][VnDesk]::PostMessage($h, 0x8054, [IntPtr]$Nav[$c], [IntPtr]::Zero); Start-Sleep -Milliseconds $w }
Start-Sleep 5
[void][VnDesk]::CopyData($h, 4, "frames:Continue"); Start-Sleep -Milliseconds 1200
Nav PrevTab 1500; Nav PrevTab 1500; Nav NextTab 1100; Nav NextTab 1500
foreach ($i in 1..4) { Nav PrevTab 1100; Nav NextTab 1100 }
Nav NextTab 1100; Nav NextTab 1100; foreach ($i in 1..3) { Nav PrevTab 1100; Nav NextTab 1100 }; Nav PrevTab 1100; Nav PrevTab 1100
[void][VnDesk]::PostMessage($h, 0x10, [IntPtr]::Zero, [IntPtr]::Zero); if (-not $proc.WaitForExit(8000)) { $proc.Kill() }
Remove-Item Env:VNLIBRARY_DEBUG_NOFX, Env:VNLIBRARY_DEBUG_DISCOVER_FAKE -ErrorAction SilentlyContinue
Get-Content "$D\logs\vnlibrary.log" | Select-String "Frames:" | ForEach-Object { ($_.Line -replace '^\S+ (\S+) \[INFO\] Frames: ', '$1 ') -replace 'handler \d+ ms, first frame \d+ ms, ', '' }

