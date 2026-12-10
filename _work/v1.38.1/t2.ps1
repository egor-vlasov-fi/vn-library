param([string]$Exe = "C:\Claude Projects\VN\src\VNLibrary\bin\Debug\net10.0-windows\win-x64\VNLibrary.exe", [string]$Tag = "dbg", [string]$Motion = "Full", [string]$Size = "Default", [int]$N = 24, [int]$Every = 33, [int]$Rounds = 2)
# Issue 2: Continue carousel → Subarashiki Hibi Details → B → Details again; frame sequences of what is drawn (open, back, reopen).
$ExeArg = $Exe; . "C:\Claude Projects\VN\_work\v1.38.1\h.ps1"; $Exe = $ExeArg
$D = Prof "p-t2-$Tag-$Motion" "--lastpage Continue --motion $Motion --size $Size"
$p = Start-VND -Data $D -Tv -DryRun -Exe $Exe -Window "100,100,1440,880"; Start-Sleep 4
Send-DText $p 4 'focus:Subarashiki*' 900
"on: " + (F $p)
Get-ChildItem "$S\shots\t2-$Tag-$Motion-*" -ErrorAction SilentlyContinue | Remove-Item
for ($r = 1; $r -le $Rounds; $r++) {
    $from = LogCount $p
    Frames $p "t2-$Tag-$Motion-open$r" $N $Every "Details"; Start-Sleep -Milliseconds ($N * $Every + 2500)
    "open$r → " + (F $p); LogSince $p $from "Perf:|details for|frame (0|5|10|15|20) at|ready|TV Mode: .*transition" | Select-Object -First 12
    $from = LogCount $p
    Frames $p "t2-$Tag-$Motion-back$r" $N $Every "Back"; Start-Sleep -Milliseconds ($N * $Every + 2500)
    "back$r → " + (F $p); LogSince $p $from "Perf:|details closed|frame (0|5|10|15|20) at|transition" | Select-Object -First 12
}
"errors: " + (Errs $p)
Stop-VND $p

