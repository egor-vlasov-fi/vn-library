# v1.38.2 helpers: dot-source the v1.38.1 ones, then work in _work\v1.38.2
$ExeKeep2 = $Exe; . "C:\Claude Projects\VN\_work\v1.38.1\h.ps1"; $Exe = $ExeKeep2
$S = "C:\Claude Projects\VN\_work\v1.38.2"
New-Item -ItemType Directory -Force "$S\shots", "$S\results" | Out-Null
function Prof([string]$name, [string]$args2 = "") { $d = "$S\$name"; $r = python "C:\Claude Projects\VN\_work\v1.37\mkprof.py" $d @($args2 -split ' ' | Where-Object { $_ }); if ($LASTEXITCODE -ne 0 -or "$r" -notlike 'ok*') { throw "profile: $r" }; $d }
$Probe = "$S\fprobe\bin\Release\net10.0\win-x64\fprobe.exe"
$Displays = @{ LG = @{ Dev = '\\.\DISPLAY2'; Win = '-5600,200,1440,880'; Hz = 120 }; G8 = @{ Dev = '\\.\DISPLAY1'; Win = '200,200,1440,880'; Hz = 240 }; M1080 = @{ Dev = '\\.\DISPLAY3'; Win = '-1800,1200,1440,880'; Hz = 144 } }
# A VISIBLE instance on the user's real desktop (the user allowed it for this hotfix), never activated (activation guard).
function Start-Visible([string]$Exe, [string]$D, [string]$Win) {
    $env:DOTNET_ROOT = "$env:USERPROFILE\.dotnet"; $env:VNLIBRARY_DEBUG_WINDOW = $Win; $env:VNLIBRARY_DEBUG_NO_LAUNCH = "1"
    $pr = Start-Process $Exe -ArgumentList "--data-dir `"$D`" --tv" -PassThru
    for ($i = 0; $i -lt 80 -and $pr.MainWindowHandle -eq 0; $i++) { Start-Sleep -Milliseconds 250; $pr.Refresh() }
    Remove-Item Env:VNLIBRARY_DEBUG_WINDOW, Env:VNLIBRARY_DEBUG_NO_LAUNCH
    $pr
}
function Stop-Visible($pr) { [void][VnDesk]::PostMessage($pr.MainWindowHandle, 0x10, [IntPtr]::Zero, [IntPtr]::Zero); if (-not $pr.WaitForExit(8000)) { $pr.Kill() } }
