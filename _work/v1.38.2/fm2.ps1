param([string]$Exe = "C:\Claude Projects\VN\publish\VNLibrary-win-x64-v1.38.1-preview\VNLibrary.exe", [string]$Tag = "g", [string]$Disp = "LG", [string]$Motion = "Full", [int]$Rounds = 3, [string]$Env = "", [string]$Pre = "")
# fm.ps1 + GPU engine utilisation of the app process and its busiest threads' CPU time during the run.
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
$pid0 = $pr.Id
$job = Start-Job -ArgumentList $pid0, ([int]($t / 1000)) -ScriptBlock {
    param($procId, $secs)
    $paths = (Get-Counter -ListSet "GPU Engine").PathsWithInstances | Where-Object { $_ -like "*pid_$($procId)_*Utilization*" }
    if (-not $paths) { return "no GPU counters for pid $procId" }
    $s = Get-Counter -Counter $paths -SampleInterval 1 -MaxSamples $secs -ErrorAction SilentlyContinue
    $s.CounterSamples | Group-Object { ($_.Path -replace '.*engtype_', '') -replace '\)\\.*', '' } | ForEach-Object { "{0,-14} avg {1,5:0.0}% max {2,5:0.0}%" -f $_.Name, (($_.Group | Measure-Object CookedValue -Average).Average), (($_.Group | Measure-Object CookedValue -Maximum).Maximum) }
}
$th0 = @{}; (Get-Process -Id $pid0).Threads | ForEach-Object { $th0[$_.Id] = $_.TotalProcessorTime.TotalMilliseconds }
& $Probe $dd.Dev $h $csv ($steps -join ',')
$th1 = (Get-Process -Id $pid0).Threads | ForEach-Object { [pscustomobject]@{ Id = $_.Id; Ms = $_.TotalProcessorTime.TotalMilliseconds - ($th0[$_.Id] ?? 0) } } | Sort-Object Ms -Descending | Select-Object -First 4
Start-Sleep 1
$log = Get-Content "$D\logs\vnlibrary.log"
Stop-Visible $pr
foreach ($kv in ($Env -split ';' | Where-Object { $_ })) { $k, $v = $kv -split '=', 2; Remove-Item "Env:$k" -ErrorAction SilentlyContinue }
python "$S\fa.py" $csv $dd.Hz | Select-String "avg"
$log | Select-String "Timing: details|TV Mode: (scale|debug display)" | ForEach-Object { ($_.Line -replace '^\S+ (\S+) \[INFO\] ', '$1 ' -replace 'UI work.*?first frame after \d+ ms, ', '') -replace ', GCs.*', '' }
"threads (CPU ms over $([int]($t/1000)) s): " + (($th1 | ForEach-Object { "$($_.Id):$([int]$_.Ms)" }) -join ' ')
"GPU:"; Receive-Job $job -Wait; Remove-Job $job
