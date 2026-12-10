param([string]$Exe = "C:\Claude Projects\VN\src\VNLibrary\bin\Debug\net10.0-windows\win-x64\VNLibrary.exe", [string]$Tag = "dbg", [int]$Rounds = 4, [string]$Game = "Tsui", [string]$Motion = "Full")
# Issue 1: library Details → Series → a part's Details → B → Details again (Y and A → Details), several round trips.
$ExeArg = $Exe; . "C:\Claude Projects\VN\_work\v1.38.1\h.ps1"; $Exe = $ExeArg
$out = New-Object System.Collections.Generic.List[string]
function O($s) { $out.Add($s); Write-Host $s }
function L2($what) { Start-Sleep -Milliseconds 150; O ($what.PadRight(34) + " | " + (F $p) + "  || " + (Hint $p)) }
$D = Prof "p-r1-$Tag-$Game" "--lastpage Continue --motion $Motion"
$p = Start-VND -Data $D -Tv -DryRun -Exe $Exe -Window "100,100,1440,880"; Start-Sleep 3
Send-DNav $p PrevTab 1500; Send-DNav $p Accept 1500; L2 "All games"
for ($i = 0; $i -lt 12 -and -not ((F $p) -match $Game); $i++) { Send-DNav $p Right 450 }
L2 "on $Game"
Send-DNav $p Details 2500; L2 "Y → Details"; Start-Sleep 3
Send-DText $p 4 "focus:Series" 700; L2 "focus Series"
Send-DNav $p Accept 1200; Start-Sleep 5; L2 "A → shelf"
if ($Game -eq 'Tsui') { Send-DNav $p Down 600; L2 "Down (alternative versions)" } else { Send-DNav $p Right 600; L2 "Right" }
Shot $p "r1-$Tag-$Game-shelf"
for ($r = 1; $r -le $Rounds; $r++) {
    if ($r % 2 -eq 1) { Send-DNav $p Details 2500; L2 "[$r] Y → part Details" }
    else { Send-DNav $p Accept 900; L2 "[$r] A → choices"; if ($r -eq 2) { Shot $p "r1-$Tag-$Game-sheet" };Send-DText $p 4 "focus:Series: Details*" 500; Send-DNav $p Accept 2500; L2 "[$r] A Details" }
    if ($r -le 2) { Shot $p "r1-$Tag-$Game-details-$r" }
    Send-DNav $p Back 1500; L2 "[$r] B → shelf"
    if ($r -le 2) { Shot $p "r1-$Tag-$Game-back-$r" }
}
Send-DNav $p Back 1200; L2 "B → library Details"
Send-DNav $p Back 1000; L2 "B → library"
O ("series log: "); (LogSince $p 0 "Series:") | Select-Object -Last 30 | ForEach-Object { O "   $_" }
O ("errors: " + (Errs $p))
Stop-VND $p
$out | Set-Content "$S\results\r1-$Tag-$Game.txt"
