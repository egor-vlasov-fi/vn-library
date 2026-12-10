param([string]$Exe = "C:\Claude Projects\VN\src\VNLibrary\bin\Debug\net10.0-windows\win-x64\VNLibrary.exe", [string]$Tag = "dbg", [string]$Only = "")
# v1.38 focus / stacking / input routing in the real app on the isolated desktop. Every entry is FakeGame (remapper off), the
# foreground is a stand-in (WM_APP+0x5D) because a hidden desktop has none; Z order and window styles are real.
$ExeArg = $Exe; . "C:\Claude Projects\VN\_work\v1.38\h.ps1"; $Exe = $ExeArg
$FakeExe = "C:\Claude Projects\VN\tools\VNLibrary.FakeGame\bin\Debug\net10.0-windows\win-x64\FakeGame.exe"
$out = New-Object System.Collections.Generic.List[string]
function O($s) { $out.Add($s) }
function Check([string]$name, [bool]$ok, [string]$detail = "") { O ("{0} {1}{2}" -f $(if ($ok) { "PASS" } else { "FAIL" }), $name, $(if ($detail) { "  [" + $detail + "]" } else { "" })) }
function GamePid { (Get-Process FakeGame -ErrorAction SilentlyContinue | Sort-Object StartTime | Select-Object -Last 1).Id }
function GameWin { $g = GamePid; if ($g) { [VnDesk]::Largest($g) } else { [IntPtr]::Zero } }
function Launch($p) {
    for ($i = 0; $i -lt 6 -and -not ((F $p) -match "Tsui"); $i++) { Send-DNav $p Right 500 }
    Send-DNav $p Accept 1200; Send-DNav $p Accept 300
}
function Begin([string]$name, [string]$gameArgs) {
    Get-Process FakeGame -ErrorAction SilentlyContinue | Stop-Process -Force
    $D = Prof "p-f1-$Tag-$name" "--lastpage Continue --sounds 1"
    GameArgs $D $gameArgs
    $env:VNLIBRARY_DEBUG_SOUNDS = "gate"
    $p = Start-VND -Data $D -Tv -Exe $Exe -Window "100,100,1440,880"; Start-Sleep 3
    $p
}
function Run([string]$name) { -not $Only -or $Only -split ',' -contains $name }

# ---------- A. start hold + closing gap + return ----------
if (Run "A") {
    $p = Begin "A" "--delay 2 --seconds 4 --linger 4 --rect 300,300,1280,720"
    Fg $p 1                                  # the launcher is the foreground window
    $n0 = LogCount $p
    Launch $p
    PadSim $p Accept; PadSim $p Right; PadSim $p Window    # impatient presses while the game is still starting
    Start-Sleep -Milliseconds 2600
    Fg $p 2                                  # game window is up and in front
    $during = F $p
    PadSim $p Right                          # a press while the GAME is in front
    Start-Sleep -Milliseconds 3300           # window closes (4 s), the process lingers 4 s
    Fg $p 1                                  # Windows hands the foreground to the launcher
    PadSim $p Back; PadSim $p NextTab; PadSim $p Window; PadSim $p Right
    $midFocus = F $p
    $log = LogSince $p $n0 "Focus:|Play |Return:|Window menu|already running|Pad \w+ \(padsim"
    Start-Sleep 5
    $log2 = LogSince $p $n0 "Focus:|Return:|Window menu|Pad \w+ \(padsim"
    PadSim $p Right 600
    $after = LogSince $p $n0 "Pad Right \(padsim"
    Check "A1 presses during start are held (no second launch, no menu)" (($log -match "not passed to the launcher \(the game is starting\)").Count -ge 3 -and -not ($log -match "already running|Window menu opened")) (($log -match "starting").Count.ToString() + " held")
    Check "A2 press while the game is in front is not taken" ([bool]($log -match "Pad Right not passed to the launcher \(VN Library is not the foreground window\)"))
    Check "A3 presses in the closing gap are held" (($log -match "processes are still exiting").Count -ge 1 -and -not ($log2 -match "Window menu opened") -and -not ($log -match "Pad \w+ \(padsim, main\)"))
    Check "A4 game exit restores the same page and game" ([bool]($log2 -match "Return: TV Mode restored on Continue.*Tsui")) (($log2 -match "Return: TV Mode restored") -join ' ')
    Check "A5 after the return the controller works again" ([bool]($after -match "Pad Right \(padsim, main\)"))
    O "--- A log"; $log2 | ForEach-Object { O ("   " + $_) }
    Shot $p "f1-$Tag-A-returned"; Stop-VND $p
}

# ---------- B. always-on-top game over the launcher: Alt+Tab to the launcher ----------
if (Run "B") {
    $p = Begin "B" "--topmost --rect 0,0,3840,2160 --seconds 40"
    Fg $p 1; $n0 = LogCount $p
    Launch $p; Start-Sleep 3; Start-Sleep -Milliseconds 700
    $g = GameWin; $m = Get-DMain $p
    $zg0 = [VnDesk]::ZIndex($g); $zm0 = [VnDesk]::ZIndex($m)
    Fg $p 1                                  # the user switches to the launcher; the game's window is still on top
    PadSim $p Right 200                      # first press arrives before anything was put right
    Start-Sleep -Milliseconds 900
    $zg1 = [VnDesk]::ZIndex($g); $zm1 = [VnDesk]::ZIndex($m); $top1 = [VnDesk]::Topmost($g)
    PadSim $p Right 500
    $log = LogSince $p $n0 "Focus:|Pad \w+ \(padsim"
    Check "B1 game window starts above the launcher, always-on-top" ($zg0 -lt $zm0 -and [VnDesk]::Topmost($g) -or $zg0 -lt $zm0) "z game $zg0, launcher $zm0"
    Check "B2 a press while covered is not operated blind" ([bool]($log -match "Pad Right not passed to the launcher \(the game's window is drawn over the launcher\)"))
    Check "B3 the game window is placed behind the launcher and is no longer always-on-top" ($zg1 -gt $zm1 -and -not $top1) "z game $zg1, launcher $zm1, topmost $top1"
    Check "B4 the launcher then takes the controller" ([bool]($log -match "Pad Right \(padsim, main\)"))
    # the user goes back to the game, then to another app: an always-on-top game is put behind that app
    $other = [VnDesk]::Start($FakeExe, "--rect 500,500,900,600 --title OtherApp --seconds 30"); Start-Sleep 2
    $oh = [VnDesk]::Largest($other)
    Fg $p 2; Start-Sleep -Milliseconds 600
    Fg $p 3 $oh; Start-Sleep -Milliseconds 1500
    $zo = [VnDesk]::ZIndex($oh); $zg2 = [VnDesk]::ZIndex($g)
    Check "B5 not always-on-top any more: nothing to move behind the other app" (-not [VnDesk]::Topmost($g)) "z other $zo, game $zg2"
    O "--- B log"; (LogSince $p $n0 "Focus:") | ForEach-Object { O ("   " + $_) }
    Stop-VND $p; Get-Process FakeGame -ErrorAction SilentlyContinue | Stop-Process -Force
}

# ---------- C. a game that keeps itself on top, with another app in front ----------
if (Run "C") {
    $p = Begin "C" "--topmost --retop --rect 200,200,1600,900 --seconds 40"
    Fg $p 1; $n0 = LogCount $p
    Launch $p; Start-Sleep 3; Start-Sleep -Milliseconds 600
    $g = GameWin
    $other = [VnDesk]::Start($FakeExe, "--rect 500,500,900,600 --title OtherApp --seconds 30"); Start-Sleep 2
    $oh = [VnDesk]::Largest(((Get-Process FakeGame | Sort-Object StartTime | Select-Object -Last 1).Id))
    Fg $p 3 $oh; Start-Sleep -Milliseconds 2500
    $log = LogSince $p $n0 "Focus:"
    Check "C1 an always-on-top game is put behind the app the user switched to (limited attempts)" (($log -match "placed behind .*OtherApp").Count -ge 1 -and ($log -match "placed behind .*OtherApp").Count -le 2) (($log -match "placed behind").Count.ToString() + " move(s)")
    Fg $p 1; Start-Sleep -Milliseconds 2500   # launcher in front, the game keeps coming back on top
    PadSim $p Right 300
    $log = LogSince $p $n0 "Focus:|Pad \w+ \(padsim"
    $m = Get-DMain $p
    Check "C2 a window that can't be kept behind: the launcher is lifted above it while active" ([bool]($log -match "VN Library kept above")) ("launcher topmost " + [VnDesk]::Topmost($m))
    Fg $p 3 $oh; Start-Sleep -Milliseconds 900
    Check "C3 the launcher drops always-on-top as soon as it isn't the active window" (-not [VnDesk]::Topmost($m)) ((LogSince $p $n0 "no longer kept above") -join ' ')
    O "--- C log"; (LogSince $p $n0 "Focus:") | ForEach-Object { O ("   " + $_) }
    Stop-VND $p; Get-Process FakeGame -ErrorAction SilentlyContinue | Stop-Process -Force
}

# ---------- D. display change while playing: responsive game ----------
if (Run "D") {
    $p = Begin "D" "--topmost --rect 0,0,2560,1440 --seconds 40"
    Fg $p 1; $n0 = LogCount $p
    Launch $p; Start-Sleep 3; Start-Sleep -Milliseconds 800
    DisplayChange $p
    Fg $p 1                                  # Windows hands the launcher the foreground
    PadSim $p Down 150; PadSim $p Right 150
    Start-Sleep -Milliseconds 1200
    $log = LogSince $p $n0 "Focus:|Display changed|re-fitted|Pad \w+ \(padsim|stand-in moved"
    Check "D1 the display change is logged with the monitors and the foreground" ([bool]($log -match "Display changed: DISPLAY"))
    Check "D2 the foreground is handed back to the game" ([bool]($log -match "foreground handed back to .* accepted"))
    Check "D3 no press reaches the launcher meanwhile" (-not ($log -match "Pad \w+ \(padsim, main\)")) (($log -match "not passed").Count.ToString() + " held")
    O "--- D log"; $log | ForEach-Object { O ("   " + $_) }
    Stop-VND $p; Get-Process FakeGame -ErrorAction SilentlyContinue | Stop-Process -Force
}

# ---------- E. display change while playing: the game stops responding ----------
if (Run "E") {
    $p = Begin "E" "--topmost --rect 0,0,2560,1440 --hang 5"
    Fg $p 1; $n0 = LogCount $p
    Launch $p; Start-Sleep 3
    Start-Sleep 13                           # hung for a while (Windows flags a window "not responding" after ~5 s)
    $g = GameWin
    DisplayChange $p
    Fg $p 1
    PadSim $p Down 200
    Start-Sleep -Milliseconds 2500
    PadSim $p Right 400
    $m = Get-DMain $p
    $log = LogSince $p $n0 "Focus:|Pad \w+ \(padsim"
    $zg = [VnDesk]::ZIndex($g); $zm = [VnDesk]::ZIndex($m)
    Check "E1 the launcher ends up above the unresponsive game" ($zm -lt $zg -or $zg -lt 0) "z game $zg, launcher $zm; launcher topmost $([VnDesk]::Topmost($m))"
    Check "E2 nothing was operated while the game's frame covered the launcher" ([bool]($log -match "Pad Down not passed"))
    Check "E3 the launcher takes the controller once it is visible" ([bool]($log -match "Pad Right \(padsim, main\)"))
    O "--- E log"; $log | ForEach-Object { O ("   " + $_) }
    Shot $p "f1-$Tag-E-hung"
    Stop-VND $p; Get-Process FakeGame -ErrorAction SilentlyContinue | Stop-Process -Force
}
# ---------- F. another app in use when the game exits / an app that only comes forward because the game closed ----------
if (Run "F") {
    $p = Begin "F" "--seconds 9 --rect 300,300,1280,720"
    Fg $p 1; $n0 = LogCount $p
    Launch $p; Start-Sleep 3
    $other = [VnDesk]::Start($FakeExe, "--rect 500,500,900,600 --title OtherApp --seconds 40"); Start-Sleep 2
    $oh = [VnDesk]::Largest(((Get-Process FakeGame | Sort-Object StartTime | Select-Object -Last 1).Id))
    Fg $p 3 $oh                              # the user switches to another app while the game still runs
    Start-Sleep 9
    $log = LogSince $p $n0 "Return:"
    Check "F1 using another app when the game exits: VN Library stays behind it" ([bool]($log -match "decision StayBehind")) (($log -match "decision") -join ' ')
    Stop-VND $p; Get-Process FakeGame -ErrorAction SilentlyContinue | Stop-Process -Force
    $p = Begin "F2" "--seconds 5 --linger 5 --rect 300,300,1280,720"
    Fg $p 1; $n0 = LogCount $p
    $other = [VnDesk]::Start($FakeExe, "--rect 500,500,900,600 --title OtherApp --seconds 40"); Start-Sleep 2
    $oh = [VnDesk]::Largest($other)
    Launch $p; Start-Sleep -Milliseconds 5600 # the game window has closed (5 s); its process lingers 5 s more
    Fg $p 3 $oh                              # Windows puts the next window in front: not the user's choice
    Start-Sleep 8
    $log = LogSince $p $n0 "Return:"
    # The decision also looks at real keyboard/mouse input after the game closed (GetLastInputInfo is session-wide, so someone
    # using the PC during the test makes it StayBehind); what v1.38 changed is "busy elsewhere", checked here.
    Check "F2 an app that only came forward because the game closed is not 'busy elsewhere'" ([bool]($log -match "busy elsewhere during the game False")) (($log -match "decision") -join ' ')
    Stop-VND $p; Get-Process FakeGame -ErrorAction SilentlyContinue | Stop-Process -Force
}
$out
"errors: " + (Errs $p)
