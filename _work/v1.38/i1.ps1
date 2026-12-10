param([string]$Exe = "C:\Claude Projects\VN\src\VNLibrary\bin\Debug\net10.0-windows\win-x64\VNLibrary.exe", [string]$Tag = "dbg", [int]$Oled = 0)
# v1.38 TV idle screen: comes up after the (shortened) delay, the clock moves, the first press only wakes it, controller-only
# activity keeps it away, and the keep-awake request follows the foreground. The foreground is a stand-in (test desktop).
$ExeArg = $Exe; . "C:\Claude Projects\VN\_work\v1.38\h.ps1"; $Exe = $ExeArg
$out = New-Object System.Collections.Generic.List[string]
function Check([string]$name, [bool]$ok, [string]$detail = "") { $out.Add(("{0} {1}{2}" -f $(if ($ok) { "PASS" } else { "FAIL" }), $name, $(if ($detail) { "  [" + $detail + "]" } else { "" }))) }
$D = Prof "p-i1-$Tag" "--lastpage Continue"
SetSettings $D ('{"tvIdleScreen": true, "tvIdleMinutes": 1, "tvOledBlack": ' + $(if ($Oled) { 'true' } else { 'false' }) + '}')
$env:VNLIBRARY_DEBUG_IDLE_SECONDS = "6"
$p = Start-VND -Data $D -Tv -Exe $Exe -Window "100,100,1440,880"; Start-Sleep 3
Fg $p 1; $n0 = LogCount $p
PadSim $p Right 500; $f0 = F $p
# controller-only activity: a press every 3 s for 13 s keeps the idle screen away
for ($i = 0; $i -lt 4; $i++) { Start-Sleep 3; PadSim $p Left 200; PadSim $p Right 200 }
$log = LogSince $p $n0 "Idle screen:"
Check "I1 controller-only activity keeps the idle screen away" (-not ($log -match "shown")) ((F $p))
Check "I2 the display is kept awake while the fullscreen launcher is in front" ([bool]($log -match "keep-awake requested \(fullscreen launcher in front\)"))
$f1 = F $p
Start-Sleep 9
$log = LogSince $p $n0 "Idle screen:"
Check "I3 the idle screen comes up after the delay without input" ([bool]($log -match "Idle screen: shown")) (($log -match "shown") -join ' ')
Shot $p "i1-$Tag-01-idle"
Start-Sleep 17
$log = LogSince $p $n0 "Idle screen: clock"
Check "I4 the clock moves to another place about every 15 s" (@($log).Count -ge 2 -and (@($log)[0] -replace '^\S+ ', '') -ne (@($log)[-1] -replace '^\S+ ', '')) ((@($log) | ForEach-Object { $_ -replace '^.*clock at ', '' }) -join ' | ')
Shot $p "i1-$Tag-02-idle-moved"
$n1 = LogCount $p
PadSim $p Accept 700
$log = LogSince $p $n1 "Idle screen:|Focus:|Play |launch menu|sheet|Pad Accept"
Check "I5 the first press only wakes the screen (nothing is started or opened)" ([bool]($log -match "woken by the controller") -and -not ($log -match "Play |sheet 'launch|Pad Accept \(padsim, main\)")) (($log | Select-Object -First 3) -join ' / ')
Check "I6 the page and focus are exactly as before" ((F $p) -eq $f1 -or [bool]($log -match "page and focus unchanged")) ("before: $f1; after: " + (F $p))
PadSim $p Right 600
$log = LogSince $p $n1 "Pad Right \(padsim, main\)"
Check "I7 the next press works normally" ([bool]$log)
Fg $p 3 ([VnDesk]::Start("C:\Claude Projects\VN\tools\VNLibrary.FakeGame\bin\Debug\net10.0-windows\win-x64\FakeGame.exe", "--rect 500,500,900,600 --title OtherApp --seconds 20")); Start-Sleep 3
$log = LogSince $p $n1 "Idle screen:"
Check "I8 the keep-awake request is released when the launcher is not in front" ([bool]($log -match "keep-awake released \(VN Library is not in front\)"))
Start-Sleep 9
Check "I9 the idle screen never comes up behind another app" (-not ((LogSince $p $n1 "Idle screen:") -match "shown"))
$out; "errors: " + (Errs $p)
Stop-VND $p; Get-Process FakeGame -ErrorAction SilentlyContinue | Stop-Process -Force; Remove-Item Env:VNLIBRARY_DEBUG_IDLE_SECONDS
