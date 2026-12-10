param([string]$Exe = "C:\Claude Projects\VN\publish\VNLibrary-win-x64-v1.38.2-preview\VNLibrary.exe", [string]$Tag = "base", [string]$Disp = "G8",
      [string]$Flow = "cont", [int]$Rounds = 6, [string]$Motion = "keep", [string]$Env = "", [string]$Set = "", [string]$After = "", [switch]$NoTop)
# v1.38.3: the two flows in a VISIBLE fullscreen TV window on one display, live-profile copy (real settings), probe records
# every presented frame + its content. cont: Continue → SubaHibi → Y / B repeated. want: Want to read → Y on the first saved
# title → Next ×Rounds → Previous ×3.
$ErrorActionPreference = 'Stop'
Import-Module "C:\Claude Projects\VN\tools\harness\vndesk.psm1" -Force -WarningAction SilentlyContinue
$S = "C:\Claude Projects\VN\_work\v1.38.3"
Add-Type -Namespace W -Name U -MemberDefinition @'
[DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint f);
[DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
public struct RECT { public int L, T, R, B; }
'@ -ErrorAction SilentlyContinue
$Probe = "$S\fprobe2\bin\Release\net10.0\win-x64\fprobe2.exe"
$Displays = @{ LG = @{ Dev = '\\.\DISPLAY2'; Win = '-5600,200,1440,880'; Hz = 120; X = -5760; Y = 0 }; G8 = @{ Dev = '\\.\DISPLAY1'; Win = '200,200,1440,880'; Hz = 240; X = 0; Y = 0 }; M1080 = @{ Dev = '\\.\DISPLAY3'; Win = '-1800,1200,1440,880'; Hz = 144; X = -1920; Y = 1080 } }
$dd = $Displays[$Disp]
$D = "$S\p-$Tag-$Disp-$Flow"
$r = python "$S\mklive.py" $D --lastpage Continue --motion $Motion --set "$Set"
if ("$r" -notlike 'ok*') { throw "profile: $r" }
foreach ($kv in ($Env -split ';' | Where-Object { $_ })) { $k, $v = $kv -split '=', 2; Set-Item "Env:$k" $v }
$env:DOTNET_ROOT = "$env:USERPROFILE\.dotnet"; $env:VNLIBRARY_DEBUG_WINDOW = $dd.Win; $env:VNLIBRARY_DEBUG_NO_LAUNCH = "1"
$pr = Start-Process $Exe -ArgumentList "--data-dir `"$D`" --tv" -PassThru
for ($i = 0; $i -lt 80 -and $pr.MainWindowHandle -eq 0; $i++) { Start-Sleep -Milliseconds 250; $pr.Refresh() }
Remove-Item Env:VNLIBRARY_DEBUG_WINDOW, Env:VNLIBRARY_DEBUG_NO_LAUNCH
foreach ($kv in ($Env -split ';' | Where-Object { $_ })) { $k, $v = $kv -split '=', 2; Remove-Item "Env:$k" -ErrorAction SilentlyContinue }
$h = $pr.MainWindowHandle; Start-Sleep 7
if (-not $NoTop) { [void][W.U]::SetWindowPos($h, [IntPtr](-1), 0, 0, 0, 0, 0x13) } # topmost, no move/size/activate
$rc = New-Object W.U+RECT; [void][W.U]::GetWindowRect($h, [ref]$rc)
$rect = "{0},{1},{2},{3}" -f ($rc.L - $dd.X), ($rc.T - $dd.Y), ($rc.R - $rc.L), ($rc.B - $rc.T)
function Send-Vn([string]$c, [int]$w = 900) { [void][VnDesk]::CopyData($h, 4, $c); Start-Sleep -Milliseconds $w }
function Nav([int]$c, [int]$w = 500) { [void][VnDesk]::PostMessage($h, 0x8054, [IntPtr]$c, [IntPtr]::Zero); Start-Sleep -Milliseconds $w }
$steps = @(); $t = 500
if ($Flow -eq 'cont') {
    Send-Vn "focus:Subarashiki*" 2500
    for ($k = 1; $k -le $Rounds; $k++) { $steps += "9@$t"; $t += 2200; $steps += "5@$t"; $t += 2000 }
    $labels = "9=open,5=back"
} else {
    Nav 8 2500           # RB: Continue → Want to read
    Nav 9 3500           # Y on the focused saved title → its Details (Single title)
    foreach ($c1 in ($After -split ';' | Where-Object { $_ })) { Send-Vn $c1 800 }
    Send-Vn "focus:Next saved title" 1500
    for ($k = 1; $k -le $Rounds; $k++) { $steps += "4@$t"; $t += 1600 }
    $labels = "4=next"
}
$steps += "end@$t"
$csv = "$S\results\$Tag-$Disp-$Flow.csv"
& $Probe $dd.Dev $h $csv ($steps -join ',')
if ($Flow -eq 'want') {
    # Previous ×3 in the same session (a second probe file)
    Send-Vn "focus:Previous saved title" 1200
    $csv2 = "$S\results\$Tag-$Disp-$Flow-prev.csv"
    & $Probe $dd.Dev $h $csv2 "4@500,4@2100,4@3700,end@5300"
}
Start-Sleep 1
[void][VnDesk]::PostMessage($h, 0x10, [IntPtr]::Zero, [IntPtr]::Zero); if (-not $pr.WaitForExit(8000)) { $pr.Kill() }
$log = Get-Content "$D\logs\vnlibrary.log"
"rect $rect on $Disp ($($dd.Hz) Hz)"
& $Probe analyze $csv $dd.Hz $rect $labels 750
if ($Flow -eq 'want') { "-- previous"; & $Probe analyze $csv2 $dd.Hz $rect "4=prev" 750 }
$log | Select-String "TV Mode: scale|Timing: details|Perf: Library Details|Want to read details: (A on|single)|Debug focus" | ForEach-Object { ($_.Line -replace '^\S+ (\S+) \[INFO\] ', '$1 ') -replace 'gaps .*?;', ';' } | Set-Content "$S\results\$Tag-$Disp-$Flow.log.txt"
"errors: " + (($log | Select-String "\[ERROR\]|Exception" | Select-Object -First 3) -join ' / ')
