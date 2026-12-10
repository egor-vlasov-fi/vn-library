param([string]$Exe = "C:\Claude Projects\VN\src\VNLibrary\bin\Release\net10.0-windows\win-x64\VNLibrary.exe", [string]$Tag = "before", [string]$Window = "4080,1130,1440,880", [string]$Layout = "Single", [int]$Runs = 3, [int]$Warm = 5, [string]$Extra = "")
# v1.38 Want to read → Details timing in a NORMAL window on the real desktop (visible, real refresh rate; never activated:
# VNLIBRARY_DEBUG_WINDOW turns on the activation guard). Driven with PostMessage to its own window only. No captures.
$ExeArg = $Exe; . "C:\Claude Projects\VN\_work\v1.38\h.ps1"; $Exe = $ExeArg
Add-Type -Namespace Pm -Name W -MemberDefinition '[DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, int m, IntPtr w, IntPtr l);' -ErrorAction SilentlyContinue
$res = @()
for ($r = 1; $r -le $Runs; $r++) {
    $D = Prof "p-w1-$Tag" "--lastpage WantToRead --wantlayout $Layout --wantfill 20 $Extra"
    $env:DOTNET_ROOT = "$env:USERPROFILE\.dotnet"; $env:VNLIBRARY_DEBUG_WINDOW = $Window; $env:VNLIBRARY_DEBUG_NO_LAUNCH = "1"
    $pr = Start-Process $Exe -ArgumentList "--data-dir `"$D`" --tv" -PassThru
    for ($i = 0; $i -lt 60 -and $pr.MainWindowHandle -eq 0; $i++) { Start-Sleep -Milliseconds 250; $pr.Refresh() }
    $h = $pr.MainWindowHandle; Start-Sleep 6
    function Nav([int]$c, [int]$w) { [void][Pm.W]::PostMessage($h, 0x8054, [IntPtr]$c, [IntPtr]::Zero); Start-Sleep -Milliseconds $w }
    Nav 8 2000   # RB: Continue -> Want to read
    $tab = ((Get-Content (Join-Path $D 'logs/vnlibrary.log') | Select-String "Pad NextTab settled" | Select-Object -Last 1).Line) -replace '^.*focus ', ''
    Start-Sleep 2
    for ($k = 0; $k -le $Warm; $k++) { Nav 9 1800; Nav 5 1200 }   # Y = Details, B = back
    $lines = Get-Content "$D\logs\vnlibrary.log" | Select-String "Perf: Want to read Details"
    $i = 0
    foreach ($l in $lines) {
        if ($l.Line -match "synchronous work (\d+) ms; page built at (\d+) ms; ready for input at (\d+) ms; longest wait for the UI thread (\d+) ms(.*)$") {
            $res += [pscustomobject]@{ Run = $r; Open = $(if ($i -eq 0) { "cold" } else { "warm" }); Sync = [int]$Matches[1]; Frame = [int]$Matches[2]; Ready = [int]$Matches[3]; Gap = [int]$Matches[4]; Slow = $Matches[5] }
        }
        $i++
    }
    $focus = (Get-Content "$D\logs\vnlibrary.log" | Select-String "Pad Details \(debug" | Select-Object -First 1).Line -replace '^.*→ ', ''
    [void][Pm.W]::PostMessage($h, 0x10, [IntPtr]::Zero, [IntPtr]::Zero); if (-not $pr.WaitForExit(8000)) { $pr.Kill() }
}
"== $Tag ($Layout, window $Window): tab focus '$tab'; first Details press landed on: $focus"
$res | Group-Object Open | ForEach-Object { $g = $_.Group; "{0}: n={1}  sync {2}-{3}  built {4}-{5} (median {6})  ready {7}-{8} (median {9})  longest wait {10}-{11} ms" -f $_.Name, $g.Count, ($g.Sync | Measure-Object -Min).Minimum, ($g.Sync | Measure-Object -Max).Maximum, ($g.Frame | Measure-Object -Min).Minimum, ($g.Frame | Measure-Object -Max).Maximum, ($g.Frame | Sort-Object)[[int]($g.Count / 2)], ($g.Ready | Measure-Object -Min).Minimum, ($g.Ready | Measure-Object -Max).Maximum, ($g.Ready | Sort-Object)[[int]($g.Count / 2)], ($g.Gap | Measure-Object -Min).Minimum, ($g.Gap | Measure-Object -Max).Maximum }
"slow ops (first cold, first warm):"; ($res | Where-Object Open -eq cold | Select-Object -First 1).Slow; ($res | Where-Object Open -eq warm | Select-Object -First 1).Slow
