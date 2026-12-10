param([string]$Exe = "C:\Claude Projects\VN\publish\VNLibrary-win-x64-v1.38.1-preview\VNLibrary.exe", [string]$Tag = "before", [string]$Disp = "LG", [string]$Motion = "Full", [int]$Rounds = 5, [string]$Env = "", [string]$Pre = "")
# Issue 3: Continue → SubaHibi Details → B, repeated, in a VISIBLE fullscreen TV window on one display; the probe records every
# frame that display showed and posts Y / B itself. $Pre: CopyData kind-4 commands (";"-separated) sent before the run.
$ExeArg = $Exe; . "C:\Claude Projects\VN\_work\v1.38.2\h.ps1"; $Exe = $ExeArg
$dd = $Displays[$Disp]
$D = Prof "p-fm-$Tag-$Disp-$Motion" "--lastpage Continue --motion $Motion"
foreach ($kv in ($Env -split ';' | Where-Object { $_ })) { $k, $v = $kv -split '=', 2; Set-Item "Env:$k" $v }
$pr = Start-Visible $Exe $D $dd.Win
$h = $pr.MainWindowHandle; Start-Sleep 8
foreach ($c1 in ($Pre -split ';' | Where-Object { $_ })) { [void][VnDesk]::CopyData($h, 4, $c1); Start-Sleep -Milliseconds 700 }
[void][VnDesk]::CopyData($h, 4, "focus:Subarashiki*"); Start-Sleep 3
$steps = @(); $t = 500
for ($k = 1; $k -le $Rounds; $k++) { $steps += "9@$t"; $t += 2200; $steps += "5@$t"; $t += 2000 }
$steps += "end@$t"
$csv = "$S\results\fm-$Tag-$Disp-$Motion.csv"
& $Probe $dd.Dev $h $csv ($steps -join ',')
Start-Sleep 1
$log = Get-Content "$D\logs\vnlibrary.log"
Stop-Visible $pr
foreach ($kv in ($Env -split ';' | Where-Object { $_ })) { $k, $v = $kv -split '=', 2; Remove-Item "Env:$k" -ErrorAction SilentlyContinue }
($log | Select-String "TV Mode: scale|re-fitted|Timing: details|Perf: Library Details|Debug fx" | ForEach-Object { ($_.Line -replace '^\S+ (\S+) \[INFO\] ', '$1 ') -replace 'gaps .*', '' }) | Set-Content "$S\results\fm-$Tag-$Disp-$Motion.log.txt"
python "$S\fa.py" $csv $dd.Hz ($Disp -eq "G8" ? 0.25 : 0)
"errors: " + (($log | Select-String "\[ERROR\]|Exception" | Select-Object -First 3) -join ' / ')

