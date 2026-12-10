param([string]$Exe = "C:\Claude Projects\VN\publish\VNLibrary-win-x64-v1.38.1-preview\VNLibrary.exe", [string]$Disp = "LG", [string]$Env = "", [int]$IdleSecs = 6)
# Which threads burn CPU while TV Mode sits idle on Continue, and while Details opens/closes (thread start module).
$ExeArg = $Exe; . "C:\Claude Projects\VN\_work\v1.38.2\h.ps1"; $Exe = $ExeArg
Add-Type -Namespace Th -Name N -MemberDefinition @'
[DllImport("kernel32.dll")] public static extern IntPtr OpenThread(int a, bool i, int id);
[DllImport("ntdll.dll")] public static extern int NtQueryInformationThread(IntPtr h, int c, out IntPtr v, int l, IntPtr r);
[DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr h);
'@
$dd = $Displays[$Disp]
$D = Prof "p-th-$Disp" "--lastpage Continue --motion Full"
foreach ($kv in ($Env -split ';' | Where-Object { $_ })) { $k, $v = $kv -split '=', 2; Set-Item "Env:$k" $v }
$pr = Start-Visible $Exe $D $dd.Win
$h = $pr.MainWindowHandle; Start-Sleep 8
[void][VnDesk]::CopyData($h, 4, "focus:Subarashiki*"); Start-Sleep 3
$p = Get-Process -Id $pr.Id
$mods = $p.Modules | ForEach-Object { [pscustomobject]@{ N = $_.ModuleName; B = [int64]$_.BaseAddress; E = [int64]$_.BaseAddress + $_.ModuleMemorySize } }
function Get-ThMod([int]$tid) {
    $th = [Th.N]::OpenThread(0x40, $false, $tid); $a = [IntPtr]::Zero
    [void][Th.N]::NtQueryInformationThread($th, 9, [ref]$a, [IntPtr]::Size, [IntPtr]::Zero); [void][Th.N]::CloseHandle($th)
    $m = $mods | Where-Object { [int64]$a -ge $_.B -and [int64]$a -lt $_.E } | Select-Object -First 1; if ($m) { $m.N } else { "?" }
}
function Get-ThSnap { $s = @{}; (Get-Process -Id $pr.Id).Threads | ForEach-Object { $s[$_.Id] = $_.TotalProcessorTime.TotalMilliseconds }; $s }
function Get-ThDiff($a, $b, $secs) { $b.Keys | ForEach-Object { [pscustomobject]@{ T = $_; Ms = $b[$_] - ($a[$_] ?? 0) } } | Sort-Object Ms -Descending | Select-Object -First 3 | ForEach-Object { "{0}({1}) {2:0} ms/s" -f $_.T, (Get-ThMod $_.T), ($_.Ms / $secs) } }
$main = (Get-Process -Id $pr.Id).Threads[0].Id
$a = Get-ThSnap; Start-Sleep $IdleSecs; $b = Get-ThSnap
"$Disp idle  : " + ((Get-ThDiff $a $b $IdleSecs) -join ' | ') + "   (main thread $main)"
$a = Get-ThSnap
for ($k = 0; $k -lt 3; $k++) { [void][VnDesk]::PostMessage($h, 0x8054, [IntPtr]9, [IntPtr]::Zero); Start-Sleep -Milliseconds 1500; [void][VnDesk]::PostMessage($h, 0x8054, [IntPtr]5, [IntPtr]::Zero); Start-Sleep -Milliseconds 1500 }
$b = Get-ThSnap
"$Disp moving: " + ((Get-ThDiff $a $b 9) -join ' | ')
Stop-Visible $pr
foreach ($kv in ($Env -split ';' | Where-Object { $_ })) { $k, $v = $kv -split '=', 2; Remove-Item "Env:$k" -ErrorAction SilentlyContinue }

