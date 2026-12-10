param([string]$Exe = "C:\Claude Projects\VN\publish\VNLibrary-win-x64-v1.43.0-preview\VNLibrary.exe", [string]$Tag = "base", [string]$Flow = "cont",
      [string]$Set = "", [string]$Env = "", [switch]$KeepOpen, [int]$PhonePort = 0)
# v1.44 perf run: a VISIBLE fullscreen TV window on the 1080p DISPLAY3 (topmost, never activated), a fresh live-profile copy (real
# appearance: Compact 0.88, FollowArtwork, Cinematic Lighting, Motion Full), every game → FakeGame, no phone-inbox copied, idle
# screen off. fprobe3 records every presented frame (+ content) on DISPLAY3 and a UI-thread ping; presses are posted by the probe.
# The first press of each kind after launch = cold; later ones = warm (same session).
$ErrorActionPreference = "Stop"; $ExeArg = $Exe
Import-Module "C:\Claude Projects\VN\tools\harness\vndesk.psm1" -Force -WarningAction SilentlyContinue
$S = "C:\Claude Projects\VN\_work\v1.44"
Add-Type -Namespace W -Name U -MemberDefinition @'
[DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint f);
[DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
public struct RECT { public int L, T, R, B; }
'@ -ErrorAction SilentlyContinue
$Probe = "$S\fprobe3\bin\Release\net10.0\win-x64\fprobe3.exe"
$dd = @{ Dev = '\\.\DISPLAY3'; Win = '-1800,1200,1440,880'; Hz = 144; X = -1920; Y = 1080 }
$D = "$S\p-$Tag-$Flow"
$sets = "tvIdleScreen=false;tvLastPage=Continue" + $(if ($Set) { ";$Set" } else { "" })
$r = python "$S\mk.py" $D --keepapps --set $sets
if ("$r" -notlike 'ok*') { throw "profile: $r" }
if ($PhonePort -gt 0) { $k = python "$S\phone.py" key $D $PhonePort; if ("$k" -ne 'key written') { throw "phone key: $k" } } # test inbox only
foreach ($kv in ($Env -split ';' | Where-Object { $_ })) { $k, $v = $kv -split '=', 2; Set-Item "Env:$k" $v }
$env:DOTNET_ROOT = "$env:USERPROFILE\.dotnet"; $env:VNLIBRARY_DEBUG_WINDOW = $dd.Win; $env:VNLIBRARY_DEBUG_NO_LAUNCH = "1"
$pr = Start-Process $ExeArg -ArgumentList "--data-dir `"$D`" --tv" -PassThru
for ($i = 0; $i -lt 80 -and $pr.MainWindowHandle -eq 0; $i++) { Start-Sleep -Milliseconds 250; $pr.Refresh() }
Remove-Item Env:VNLIBRARY_DEBUG_WINDOW, Env:VNLIBRARY_DEBUG_NO_LAUNCH
foreach ($kv in ($Env -split ';' | Where-Object { $_ })) { $k, $v = $kv -split '=', 2; Remove-Item "Env:$k" -ErrorAction SilentlyContinue }
$h = $pr.MainWindowHandle; Start-Sleep 8
[void][W.U]::SetWindowPos($h, [IntPtr](-1), 0, 0, 0, 0, 0x13)
$rc = New-Object W.U+RECT; [void][W.U]::GetWindowRect($h, [ref]$rc)
$rect = "{0},{1},{2},{3}" -f ($rc.L - $dd.X), ($rc.T - $dd.Y), ($rc.R - $rc.L), ($rc.B - $rc.T)
function C([string]$c, [int]$w = 900) { [void][VnDesk]::CopyData($h, 4, $c); Start-Sleep -Milliseconds $w }
$st = [System.Collections.Generic.List[string]]::new(); $lab = [System.Collections.Generic.List[string]]::new(); $t = 600
function P([string]$cmd, [string]$label, [int]$after) { $st.Add("$cmd@$script:t"); if (-not $cmd.StartsWith("c:")) { $lab.Add($label) }; $script:t += $after }
switch ($Flow) {
    'cont' {   # Continue → Details (Y) → Back, ×6
        C "focus:Subarashiki*" 2500
        for ($k = 1; $k -le 6; $k++) { P 9 "open$(if ($k -eq 1) {'1'} else {''})" 2400; P 5 "back" 2000 }
    }
    'want' {   # Want to read → A on a poster (Details) → Next ×5, Previous ×3 → B → A again → Next ×3
        C "click:TV Want to read" 2500
        P 4 "open1" 2600
        P "c:focus:Next saved title" "-" 900
        for ($k = 1; $k -le 5; $k++) { P 4 "next" 1700 }
        P "c:focus:Previous saved title" "-" 900
        for ($k = 1; $k -le 3; $k++) { P 4 "prev" 1700 }
        P 5 "back" 2000
        P 4 "open" 2600
        P "c:focus:Next saved title" "-" 900
        for ($k = 1; $k -le 3; $k++) { P 4 "next" 1700 }
        P 5 "back" 1500
    }
    'refine' { # Discover → Refine → Like a game… → picker: quick moves (120 ms) with rests; close; again
        C "click:TV Discover tab" 3500
        for ($round = 1; $round -le 2; $round++) {
            P "c:focus:Refine: start from, tags and filters" "-" 500
            P 4 "refine$round" 2200
            P "c:focus:Start from: Like*" "-" 500
            P 4 "picker$round" 2200
            # the list has the library's 5 works, focus starts on the current one (4th): Up ×3, Down ×4, Up ×4, Down ×4 at 120 ms, rests
            foreach ($seg in @(@(0, 3), @(1, 4), @(0, 4), @(1, 4))) { for ($k = 1; $k -le $seg[1]; $k++) { P $seg[0] "move" 120 }; $script:t += 900 }
            P 5 "pback" 1500
            P 5 "rback" 2000
        }
    }
    'phone' {  # 75 s of Continue → Details → Back every 5 s (the start-up sync and at least one 45 s check fall inside); the
               # phone adds a title at ~20 s, so a check imports it while the user keeps moving
        C "focus:Subarashiki*" 2500
        for ($k = 1; $k -le 15; $k++) { P 9 "open" 2500; P 5 "back" 2500 }
    }
    'profile' { # My Profile (header avatar) A → B, ×6, then quick moves inside
        for ($k = 1; $k -le 6; $k++) { P "c:focus:My Profile*" "-" 500; P 4 "open$(if ($k -eq 1) {'1'} else {''})" 2200; P 5 "back" 2000 }
        P "c:focus:My Profile*" "-" 500; P 4 "open" 2200
        for ($k = 1; $k -le 6; $k++) { P 1 "move" 250 }; for ($k = 1; $k -le 6; $k++) { P 0 "move" 250 }
        for ($k = 1; $k -le 4; $k++) { P 3 "move" 250 }; for ($k = 1; $k -le 4; $k++) { P 2 "move" 250 }
        $script:t += 800; P 5 "back" 1500
    }
}
$st.Add("end@$t")
$csv = "$S\results\$Tag-$Flow.csv"
if ($Flow -eq 'phone' -and $PhonePort -gt 0) { Start-Job -ScriptBlock { param($s, $p) Start-Sleep 20; python "$s\phone.py" add $p v4694 "Iriya no Sora, UFO no Natsu" } -ArgumentList $S, $PhonePort | Out-Null }
"probe: $($dd.Dev) $h $csv"; & $Probe $dd.Dev $h $csv ($st -join "|")
Start-Sleep 1
if (-not $KeepOpen) { [void][VnDesk]::PostMessage($h, 0x10, [IntPtr]::Zero, [IntPtr]::Zero); if (-not $pr.WaitForExit(8000)) { $pr.Kill() } }
"rect $rect on DISPLAY3 ($($dd.Hz) Hz)"
& $Probe analyze $csv $dd.Hz $rect ("seq:" + ($lab -join ',')) 1500 | Tee-Object "$S\results\$Tag-$Flow.txt"
$log = Get-Content "$D\logs\vnlibrary.log"
$log | Select-String "TV Mode: scale|Timing:|Perf:|My Profile|Refine|Want to read details|phone|Phone|inbox|Debug (focus|click)" | ForEach-Object { $_.Line -replace '^\S+ (\S+) \[INFO\] ', '$1 ' } | Set-Content "$S\results\$Tag-$Flow.log.txt"
"errors: " + (($log | Select-String "\[ERROR\]|Exception" | Select-Object -First 3) -join ' / ')
