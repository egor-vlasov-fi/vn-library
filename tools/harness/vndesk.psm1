# VN Library isolated-desktop harness (v1.19): the test instance runs on its own Windows desktop, so it can never become the
# foreground window on the user's desktop. Driven with PostMessage/WM_COPYDATA only; pictures come from the app's own
# offscreen capture hook (WM_COPYDATA dwData=2). Never sends global input.
Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
public static class VnDesk {
    [DllImport("user32.dll", SetLastError=true, CharSet=CharSet.Unicode)] static extern IntPtr CreateDesktopW(string name, IntPtr dev, IntPtr mode, uint flags, uint access, IntPtr sa);
    [DllImport("user32.dll", SetLastError=true, CharSet=CharSet.Unicode)] static extern IntPtr OpenDesktopW(string name, uint flags, bool inherit, uint access);
    delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumDesktopWindows(IntPtr desk, EnumProc cb, IntPtr l);
    [DllImport("user32.dll")] public static extern int GetWindowThreadProcessId(IntPtr h, out int pid);
    [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr h, uint cmd);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetWindowTextW(IntPtr h, StringBuilder sb, int n);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, ref COPYDATASTRUCT l);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [StructLayout(LayoutKind.Sequential)] public struct COPYDATASTRUCT { public IntPtr dwData; public int cbData; public IntPtr lpData; }
    [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)] struct STARTUPINFO { public int cb; public string lpReserved; public string lpDesktop; public string lpTitle; public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags; public short wShowWindow, cbReserved2; public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError; }
    [StructLayout(LayoutKind.Sequential)] struct PROCESS_INFORMATION { public IntPtr hProcess, hThread; public int dwProcessId, dwThreadId; }
    [DllImport("kernel32.dll", SetLastError=true, CharSet=CharSet.Unicode)] static extern bool CreateProcessW(string app, StringBuilder cmd, IntPtr pa, IntPtr ta, bool inherit, uint flags, IntPtr env, string cwd, ref STARTUPINFO si, out PROCESS_INFORMATION pi);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    const uint GENERIC_ALL = 0x10000000;
    public static IntPtr Desk = IntPtr.Zero;
    public static string DeskName = "VNLibraryTest";
    public static void EnsureDesktop() {
        if (Desk != IntPtr.Zero) return;
        Desk = OpenDesktopW(DeskName, 0, false, GENERIC_ALL);
        if (Desk == IntPtr.Zero) Desk = CreateDesktopW(DeskName, IntPtr.Zero, IntPtr.Zero, 0, GENERIC_ALL, IntPtr.Zero);
        if (Desk == IntPtr.Zero) throw new Exception("CreateDesktop failed " + Marshal.GetLastWin32Error());
    }
    public static int Start(string exe, string args) {
        EnsureDesktop();
        var si = new STARTUPINFO(); si.cb = Marshal.SizeOf(typeof(STARTUPINFO)); si.lpDesktop = "WinSta0\\" + DeskName;
        PROCESS_INFORMATION pi;
        var cmd = new StringBuilder("\"" + exe + "\" " + args);
        if (!CreateProcessW(exe, cmd, IntPtr.Zero, IntPtr.Zero, false, 0, IntPtr.Zero, System.IO.Path.GetDirectoryName(exe), ref si, out pi))
            throw new Exception("CreateProcess failed " + Marshal.GetLastWin32Error());
        CloseHandle(pi.hThread); CloseHandle(pi.hProcess);
        return pi.dwProcessId;
    }
    public static List<IntPtr> Windows(int pid) {
        EnsureDesktop();
        var list = new List<IntPtr>();
        EnumDesktopWindows(Desk, (h, l) => { int p; GetWindowThreadProcessId(h, out p); if (p == pid) list.Add(h); return true; }, IntPtr.Zero);
        return list;
    }
    // v1.38: position in the test desktop's Z order (0 = topmost of all), -1 = not found.
    public static int ZIndex(IntPtr w) {
        EnsureDesktop();
        int i = 0, at = -1;
        EnumDesktopWindows(Desk, (h, l) => { if (h == w) { at = i; return false; } i++; return true; }, IntPtr.Zero);
        return at;
    }
    [DllImport("user32.dll")] static extern IntPtr GetWindowLongPtrW(IntPtr h, int idx);
    public static bool Topmost(IntPtr h) { return ((long)GetWindowLongPtrW(h, -20) & 0x8) != 0; }
    public static IntPtr Largest(int pid) {
        IntPtr best = IntPtr.Zero;
        foreach (var h in Windows(pid)) if (GetWindow(h, 4) == IntPtr.Zero && IsWindowVisible(h)) { best = h; break; }
        return best;
    }
    public static string Title(IntPtr h) { var sb = new StringBuilder(256); GetWindowTextW(h, sb, 256); return sb.ToString(); }
    public static IntPtr Main(int pid) {
        foreach (var h in Windows(pid)) if (GetWindow(h, 4) == IntPtr.Zero && Title(h) == "VN Library" && IsWindowVisible(h)) return h;
        return IntPtr.Zero;
    }
    public static IntPtr CopyData(IntPtr h, int kind, string text) {
        var cds = new COPYDATASTRUCT(); cds.dwData = (IntPtr)kind; cds.cbData = text.Length * 2; cds.lpData = Marshal.StringToHGlobalUni(text);
        try { return SendMessage(h, 0x4A, IntPtr.Zero, ref cds); } finally { Marshal.FreeHGlobal(cds.lpData); }
    }
}
'@

$script:Exe = "C:\Claude Projects\VN\src\VNLibrary\bin\Debug\net10.0-windows\win-x64\VNLibrary.exe"
$script:Nav = @{ Up = 0; Down = 1; Left = 2; Right = 3; Accept = 4; Back = 5; Menu = 6; PrevTab = 7; NextTab = 8; Details = 9; Window = 10 }

function Start-VND([string]$Data, [switch]$Tv, [switch]$DryRun, [string]$Exe = $script:Exe, [string]$Window = "0,0,1440,880", [string]$Extra = "") {
    $env:DOTNET_ROOT = "$env:USERPROFILE\.dotnet"
    $env:VNLIBRARY_DEBUG_WINDOW = $Window
    if ($DryRun) { $env:VNLIBRARY_DEBUG_NO_LAUNCH = "1" } else { Remove-Item Env:VNLIBRARY_DEBUG_NO_LAUNCH -ErrorAction SilentlyContinue }
    $a = "--data-dir `"$Data`""; if ($Tv) { $a += " --tv" }; if ($Extra) { $a += " $Extra" }
    $id = [VnDesk]::Start($Exe, $a)
    for ($i = 0; $i -lt 80 -and [VnDesk]::Main($id) -eq [IntPtr]::Zero; $i++) { Start-Sleep -Milliseconds 250 }
    Start-Sleep -Milliseconds 1500
    [pscustomobject]@{ Id = $id; Data = $Data }
}
function Get-DMain($p) { $h = [VnDesk]::Main($p.Id); if ($h -eq [IntPtr]::Zero) { throw "main window not found" }; $h }
function Send-DNav($p, [string]$cmd, [int]$wait = 350) { [void][VnDesk]::PostMessage((Get-DMain $p), 0x8054, [IntPtr]$script:Nav[$cmd], [IntPtr]::Zero); Start-Sleep -Milliseconds $wait }
function Send-DKey($p, [int]$vk, [int]$wait = 350) { $h = Get-DMain $p; [void][VnDesk]::PostMessage($h, 0x100, [IntPtr]$vk, [IntPtr]1); [void][VnDesk]::PostMessage($h, 0x101, [IntPtr]$vk, [IntPtr]0xC0000001); Start-Sleep -Milliseconds $wait }
function Send-DHook($p, [int]$msg, [long]$w = 0, [int]$wait = 600) { [void][VnDesk]::PostMessage((Get-DMain $p), $msg, [IntPtr]$w, [IntPtr]::Zero); Start-Sleep -Milliseconds $wait }
function Send-DText($p, [int]$kind, [string]$text, [int]$wait = 400) { [void][VnDesk]::CopyData((Get-DMain $p), $kind, $text); Start-Sleep -Milliseconds $wait }
function Save-DShot($p, [string]$path, [int]$wait = 900) { [void][VnDesk]::CopyData((Get-DMain $p), 2, $path); Start-Sleep -Milliseconds $wait; Get-ChildItem ($path -replace '\.png$', '*.png') | ForEach-Object Name }
function Log-DTail($p, [int]$n = 15, [string]$pattern = '') {
    $l = Get-Content "$($p.Data)\logs\vnlibrary.log" -Tail 500
    if ($pattern) { $l = $l | Select-String $pattern | ForEach-Object { $_.Line } }
    $l | Select-Object -Last $n | ForEach-Object { $_ -replace '^\S+ (\S+) ', '$1 ' }
}
function Stop-VND($p) {
    $h = [VnDesk]::Main($p.Id); if ($h -ne [IntPtr]::Zero) { [void][VnDesk]::PostMessage($h, 0x10, [IntPtr]::Zero, [IntPtr]::Zero) }
    $proc = Get-Process -Id $p.Id -ErrorAction SilentlyContinue; if ($proc -and -not $proc.WaitForExit(8000)) { $proc.Kill() }
}
function Get-Fg2 { Add-Type -Namespace Fg -Name W -MemberDefinition '[DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();' -ErrorAction SilentlyContinue; $f = [Fg.W]::GetForegroundWindow(); $fp = 0; [void][VnDesk]::GetWindowThreadProcessId($f, [ref]$fp); (Get-Process -Id $fp -ErrorAction SilentlyContinue).ProcessName }
Export-ModuleMember -Function * -Variable Nav, Exe
