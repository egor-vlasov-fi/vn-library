# v1.45 harness (copy of v1.44.2) (copy of v1.44.2) (copy of v1.43) (from v1.40) (dot-source). A visible test window on the 1080p monitor (DISPLAY3, -1920,1080), never activated; driven only by
# PostMessage / WM_COPYDATA to its own window; captures are the app's own render (CopyData 2). Profiles: copies made by mk.py.
# NO_LAUNCH is always on (no game, no browser page opens).
Import-Module "C:\Claude Projects\VN\tools\harness\vndesk.psm1" -Force -WarningAction SilentlyContinue
$W = "C:\Claude Projects\VN\_work\v1.48"
$DebugExe = "C:\Claude Projects\VN\src\VNLibrary\bin\Debug\net10.0-windows\win-x64\VNLibrary.exe"
$NavCodes = @{ Up = 0; Down = 1; Left = 2; Right = 3; Accept = 4; Back = 5; Menu = 6; PrevTab = 7; NextTab = 8; Details = 9; Window = 10 }

function New-Prof([string]$Name, [string]$MkArgs = "") {
    $D = "$W\p-$Name"
    $r = Invoke-Expression "python `"$W\mk.py`" `"$D`" $MkArgs"
    if ("$r" -notlike 'ok*') { throw "profile: $r" }
    "$r" | Out-Host
    $D
}

function Start-V([string]$D, [switch]$Tv, [string]$Exe = $DebugExe, [string]$Win = "-1800,1200,1440,880", [hashtable]$Env = @{}) {
    $env:DOTNET_ROOT = "$env:USERPROFILE\.dotnet"; $env:VNLIBRARY_DEBUG_WINDOW = $Win; $env:VNLIBRARY_DEBUG_NO_LAUNCH = "1"
    foreach ($k in $Env.Keys) { Set-Item "Env:$k" $Env[$k] }
    $a = "--data-dir `"$D`"" + $(if ($Tv) { " --tv" } else { "" })
    $pr = Start-Process $Exe -ArgumentList $a -PassThru
    for ($i = 0; $i -lt 120 -and $pr.MainWindowHandle -eq 0; $i++) { Start-Sleep -Milliseconds 250; $pr.Refresh() }
    Remove-Item Env:VNLIBRARY_DEBUG_WINDOW, Env:VNLIBRARY_DEBUG_NO_LAUNCH
    foreach ($k in $Env.Keys) { Remove-Item "Env:$k" -ErrorAction SilentlyContinue }
    $script:VP = $pr; $script:VH = $pr.MainWindowHandle; $script:VD = $D
    Start-Sleep 6
    "started pid $($pr.Id) hwnd $($pr.MainWindowHandle)"
}
function N([string]$c, [int]$ms = 500) { [void][VnDesk]::PostMessage($script:VH, 0x8054, [IntPtr]$NavCodes[$c], [IntPtr]::Zero); Start-Sleep -Milliseconds $ms }
function C([string]$t, [int]$ms = 900) { [void][VnDesk]::CopyData($script:VH, 4, $t); Start-Sleep -Milliseconds $ms }
function Q([string]$t, [int]$ms = 700) { [void][VnDesk]::CopyData($script:VH, 1, $t); Start-Sleep -Milliseconds $ms }
function Hook([int]$msg, [long]$wp = 0, [int]$ms = 800) { [void][VnDesk]::PostMessage($script:VH, $msg, [IntPtr]$wp, [IntPtr]::Zero); Start-Sleep -Milliseconds $ms }
function Shot([string]$name, [int]$ms = 1200) { $p = "$W\shots\$name.png"; [void][VnDesk]::CopyData($script:VH, 2, $p); Start-Sleep -Milliseconds $ms; (Get-ChildItem ($p -replace '\.png$', '*.png') -ErrorAction SilentlyContinue | ForEach-Object Name) -join ' ' }
function L([string]$pat = '.', [int]$n = 12) { Get-Content "$script:VD\logs\vnlibrary.log" | Select-String $pat | Select-Object -Last $n | ForEach-Object { $_.Line -replace '^\S+ (\S+) \[\w+\] ', '$1 ' } }
function Stop-V { if ($script:VP -and -not $script:VP.HasExited) { [void][VnDesk]::PostMessage($script:VH, 0x10, [IntPtr]::Zero, [IntPtr]::Zero); if (-not $script:VP.WaitForExit(8000)) { $script:VP.Kill() } }; "stopped" }

function Attach-V([string]$Name) {
    $p = Get-Process VNLibrary -EA 0 | ? { $_.Path -like '*src\VNLibrary\bin*' -or $_.Path -like '*v1.4[34]**' } | select -First 1
    $script:VP = $p; $script:VH = $p.MainWindowHandle; $script:VD = "$W\p-$Name"
    "attached pid $($p.Id) hwnd $($p.MainWindowHandle)"
}

# v1.43 a key to the test window only (WM_KEYDOWN / WM_KEYUP posted to its HWND)
function K([int]$vk, [int]$ms = 600) { [void][VnDesk]::PostMessage($script:VH, 0x100, [IntPtr]$vk, [IntPtr]1); [void][VnDesk]::PostMessage($script:VH, 0x101, [IntPtr]$vk, [IntPtr]0xC0000001); Start-Sleep -Milliseconds $ms }
# v1.43 text typed into the test window only (WM_CHAR posted to its HWND)
function T([string]$s, [int]$ms = 400) { foreach ($ch in $s.ToCharArray()) { [void][VnDesk]::PostMessage($script:VH, 0x102, [IntPtr][int]$ch, [IntPtr]1); Start-Sleep -Milliseconds 40 }; Start-Sleep -Milliseconds $ms }

# v1.45 isolated desktop ("VNLibraryTest"): dialogs and activation never reach the user's desktop. NO_LAUNCH unless -Launch
# (only for profiles whose every entry is FakeGame).
function Start-I([string]$D, [switch]$Tv, [string]$Exe = $DebugExe, [switch]$Launch, [hashtable]$Env = @{}, [string]$Win = "100,100,1440,880") {
    foreach ($k in $Env.Keys) { Set-Item "Env:$k" $Env[$k] }
    $p = Start-VND -Data $D -Tv:$Tv -DryRun:(-not $Launch) -Exe $Exe -Window $Win
    foreach ($k in $Env.Keys) { Remove-Item "Env:$k" -ErrorAction SilentlyContinue }
    Remove-Item Env:VNLIBRARY_DEBUG_WINDOW, Env:VNLIBRARY_DEBUG_NO_LAUNCH -ErrorAction SilentlyContinue
    $script:VI = $p; $script:VH = [VnDesk]::Main($p.Id); $script:VD = $D
    $script:VP = Get-Process -Id $p.Id
    Start-Sleep 5
    "started (isolated desktop) pid $($p.Id) hwnd $script:VH"
}
