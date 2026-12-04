param([string]$Exe = "C:\Claude Projects\VN\publish\VNLibrary-win-x64-v1.36.0-preview\VNLibrary.exe", [string]$Tag = "base", [int]$Runs = 4, [int]$Cycles = 5)
# v1.37 performance baseline (isolated desktop, TV Mode on the simulated 4K primary rect, copied live profile, FakeGame + DryRun).
# No captures. UI responsiveness = WM_NULL round trips (SendMessageTimeout, every 25 ms) to the main window during each phase:
# a stalled UI thread shows as a long ping whatever the (isolated, ~10 fps) render rate is. Network time is read from the app log.
. "C:\Claude Projects\VN\_work\v1.37\h.ps1"
Add-Type -TypeDefinition @'
using System; using System.Collections.Generic; using System.Diagnostics; using System.Runtime.InteropServices; using System.Threading;
public static class UiPing {
    [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr h, uint m, IntPtr w, IntPtr l, uint f, uint t, out IntPtr r);
    static Thread _t; static volatile bool _run; static List<double> _l = new List<double>();
    public static void Start(IntPtr h) { _l = new List<double>(); _run = true; _t = new Thread(() => { var sw = new Stopwatch(); IntPtr r;
        while (_run) { sw.Restart(); SendMessageTimeout(h, 0, IntPtr.Zero, IntPtr.Zero, 2, 5000, out r); lock (_l) _l.Add(sw.Elapsed.TotalMilliseconds); Thread.Sleep(25); } }); _t.IsBackground = true; _t.Start(); }
    public static double[] Stop() { _run = false; _t.Join(); lock (_l) return _l.ToArray(); }
}
'@
$R = "$S\results"; New-Item -ItemType Directory -Force $R | Out-Null
$rows = New-Object System.Collections.Generic.List[object]
function Pct($a, $q) { if (-not $a -or $a.Count -eq 0) { return 0 }; $s = $a | Sort-Object; $s[[math]::Min($s.Count - 1, [math]::Floor($q * $s.Count))] }
function Phase([string]$name, [scriptblock]$body) {
    [UiPing]::Start((Get-DMain $p)); & $body; $l = [UiPing]::Stop()
    $script:row["$name.max"] = [math]::Round(($l | Measure-Object -Maximum).Maximum, 1)
    $script:row["$name.p95"] = [math]::Round((Pct $l 0.95), 1)
    $script:row["$name.over50"] = @($l | Where-Object { $_ -gt 50 }).Count
}
function Mem([string]$name) { $pr = Get-Process -Id $p.Id; $pr.Refresh(); $script:row["$name.ws"] = [math]::Round($pr.WorkingSet64 / 1MB); $script:row["$name.priv"] = [math]::Round($pr.PrivateMemorySize64 / 1MB) }
function Ts([string]$line) { if ($line -match '^\S+ (\d\d:\d\d:\d\d\.\d+)') { [datetime]::ParseExact($Matches[1], 'HH:mm:ss.fff', $null) } }
function LogLines([string]$pat) { Get-Content "$($p.Data)\logs\vnlibrary.log" | Select-String $pat | ForEach-Object { $_.Line } }
function Right([int]$n, [int]$ms) { for ($i = 0; $i -lt $n; $i++) { Send-DNav $p Right $ms } }

for ($run = 1; $run -le $Runs; $run++) {
    $script:row = [ordered]@{ tag = $Tag; run = $run }
    $D = Prof "p-perf-$Tag" "--size Default --recent 5 --lastpage Continue --libview Grid"  # identical start state every run (OS file cache warm after run 1)
    $p = Start-VND -Data $D -Tv -DryRun -Exe $Exe -Window "100,100,1440,880"
    $start = (Get-Process -Id $p.Id).StartTime
    for ($i = 0; $i -lt 60 -and -not (LogLines "Continue rail settled"); $i++) { Start-Sleep -Milliseconds 250 }
    $row["startup.toLog"] = [math]::Round(((Ts (LogLines " starting; data at" | Select-Object -First 1)) - $start.AddTicks(-($start.Ticks % 10000))).TotalMilliseconds)
    $row["startup.usable"] = [math]::Round(((Ts (LogLines "Continue rail settled" | Select-Object -First 1)) - $start.AddTicks(-($start.Ticks % 10000))).TotalMilliseconds)
    Start-Sleep 5; Mem "idle"
    # Library (Grid): 4K covers, fast browsing
    Send-DNav $p PrevTab 600; Send-DNav $p PrevTab 1500; Send-DNav $p Down 600
    Phase "browseCovers" { Right 3 120; Send-DNav $p Down 120; Right 3 120; Send-DNav $p Up 120; Send-DNav $p Left 120; Send-DNav $p Left 120; Start-Sleep -Milliseconds 800 }
    # Discover (cached results on later runs; the first may fetch): RB x4 from Library
    Phase "openDiscover" { for ($k = 0; $k -lt 4; $k++) { Send-DNav $p NextTab 150 }; Start-Sleep 3 }
    $dl = LogLines "Discover #\d+: \d+ result|Discover page shown" | Select-Object -Last 1; $row["discover.log"] = ($dl -replace '^.*\[INFO\] ', '').Substring(0, [math]::Min(90, ($dl -replace '^.*\[INFO\] ', '').Length))
    Phase "browseDiscover" { Right 8 150; Start-Sleep -Milliseconds 1500 }
    Phase "openDetails" { Send-DNav $p Details 120; Start-Sleep 2 }
    Phase "detailsShots" { for ($k = 0; $k -lt 6; $k++) { [void][VnDesk]::PostMessage((Get-DMain $p), 0x805C, [IntPtr]900, [IntPtr]150); Start-Sleep -Milliseconds 300 }; Start-Sleep 1 }
    Send-DNav $p Back 1200
    # Want to read Details gallery
    Send-DNav $p PrevTab 1500; Send-DNav $p Down 600
    Phase "openWantDetails" { Send-DNav $p Details 120; Start-Sleep 2.5 }
    Phase "wantGallery" { Send-DNav $p Up 300; Right 8 150; Start-Sleep 1 }
    Send-DNav $p Back 1200
    # browse / open / back cycles, then memory
    $ws = @()
    for ($c = 0; $c -lt $Cycles; $c++) {
        Send-DNav $p NextTab 900; Right 4 150; Send-DNav $p Details 1800; Send-DNav $p Back 900
        Send-DNav $p PrevTab 900; Send-DNav $p Down 300; Send-DNav $p Details 1800; Send-DNav $p Back 900
        $pr = Get-Process -Id $p.Id; $pr.Refresh(); $ws += [math]::Round($pr.PrivateMemorySize64 / 1MB)
    }
    $row["privPerCycle"] = ($ws -join " ")
    Start-Sleep 4; Mem "afterCycles"
    Phase "reopenWantDetails" { Send-DNav $p Details 120; Start-Sleep 2.5 }
    Send-DNav $p Back 1200
    $row["errors"] = (Errs $p)
    Stop-VND $p; Start-Sleep 2
    $rows.Add([pscustomobject]$row)
    ($row | ConvertTo-Json -Compress) | Out-File -Append "$R\perf-$Tag.jsonl"
}
$rows | Format-Table -AutoSize | Out-String -Width 400
