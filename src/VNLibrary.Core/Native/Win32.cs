using System.Runtime.InteropServices;
using System.Text;

namespace VNLibrary.Core.Native;

internal static class Win32
{
    // ---- SendInput ----
    public const uint INPUT_MOUSE = 0, INPUT_KEYBOARD = 1;
    public const uint KEYEVENTF_EXTENDEDKEY = 0x0001, KEYEVENTF_KEYUP = 0x0002, KEYEVENTF_SCANCODE = 0x0008;
    public const uint MOUSEEVENTF_MOVE = 0x0001, MOUSEEVENTF_LEFTDOWN = 0x0002, MOUSEEVENTF_LEFTUP = 0x0004,
        MOUSEEVENTF_RIGHTDOWN = 0x0008, MOUSEEVENTF_RIGHTUP = 0x0010, MOUSEEVENTF_MIDDLEDOWN = 0x0020,
        MOUSEEVENTF_MIDDLEUP = 0x0040, MOUSEEVENTF_WHEEL = 0x0800, MOUSEEVENTF_VIRTUALDESK = 0x4000,
        MOUSEEVENTF_ABSOLUTE = 0x8000;

    /// <summary>Marks every event VN Library injects, for diagnostics.</summary>
    public static readonly nint InjectedTag = 0x564E4C42; // "VNLB"

    [StructLayout(LayoutKind.Sequential)]
    public struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public nint dwExtraInfo; }

    [StructLayout(LayoutKind.Sequential)]
    public struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public nint dwExtraInfo; }

    [StructLayout(LayoutKind.Sequential)]
    public struct HARDWAREINPUT { public uint uMsg; public ushort wParamL, wParamH; }

    [StructLayout(LayoutKind.Explicit)]
    public struct InputUnion
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
        [FieldOffset(0)] public HARDWAREINPUT hi;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct INPUT { public uint type; public InputUnion U; }

    [DllImport("user32.dll", SetLastError = true)]
    public static extern uint SendInput(uint nInputs, [In] INPUT[] pInputs, int cbSize);

    [DllImport("user32.dll")]
    public static extern uint MapVirtualKeyW(uint uCode, uint uMapType);
    public const uint MAPVK_VK_TO_VSC = 0;

    [DllImport("user32.dll")]
    public static extern short GetAsyncKeyState(int vKey);

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT { public int X, Y; }

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    public static extern int GetSystemMetrics(int nIndex);
    public const int SM_XVIRTUALSCREEN = 76, SM_YVIRTUALSCREEN = 77, SM_CXVIRTUALSCREEN = 78, SM_CYVIRTUALSCREEN = 79;

    // ---- Windows / processes ----
    [DllImport("user32.dll", EntryPoint = "GetForegroundWindow")]
    public static extern nint GetForegroundWindowRaw();

    /// <summary>
    /// The foreground window as the launcher's own focus logic sees it. v1.38 verification launches may stand in a window
    /// (<see cref="Launch.ForegroundDebug"/>), because a test desktop never has a real foreground. Input injection never uses
    /// this (see <see cref="Launch.GameProcessTracker.IsForeground"/>).
    /// </summary>
    public static nint GetForegroundWindow() => Launch.ForegroundDebug.Override is { } f ? f() : GetForegroundWindowRaw();

    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(nint hWnd, out uint lpdwProcessId);

    public const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern nint OpenProcess(uint access, bool inherit, uint pid);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool CloseHandle(nint h);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    public static extern bool QueryFullProcessImageNameW(nint hProcess, uint flags, StringBuilder buffer, ref uint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool GetProcessTimes(nint h, out long creation, out long exit, out long kernel, out long user);

    public const uint TH32CS_SNAPPROCESS = 0x2;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct PROCESSENTRY32W
    {
        public uint dwSize, cntUsage, th32ProcessID;
        public nint th32DefaultHeapID;
        public uint th32ModuleID, cntThreads, th32ParentProcessID;
        public int pcPriClassBase;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szExeFile;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern nint CreateToolhelp32Snapshot(uint flags, uint pid);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    public static extern bool Process32FirstW(nint snap, ref PROCESSENTRY32W entry);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    public static extern bool Process32NextW(nint snap, ref PROCESSENTRY32W entry);

    public static readonly nint INVALID_HANDLE_VALUE = -1;

    // ---- High resolution waitable timer ----
    public const uint CREATE_WAITABLE_TIMER_HIGH_RESOLUTION = 0x2;
    public const uint TIMER_ALL_ACCESS = 0x1F0003;

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    public static extern nint CreateWaitableTimerExW(nint attrs, string? name, uint flags, uint access);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool SetWaitableTimer(nint timer, ref long dueTime, int period, nint completion, nint arg, bool resume);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern uint WaitForSingleObject(nint handle, uint ms);

    public static string? GetProcessImagePath(uint pid)
    {
        var h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (h == 0) return null;
        try
        {
            var sb = new StringBuilder(1024);
            uint size = (uint)sb.Capacity;
            return QueryFullProcessImageNameW(h, 0, sb, ref size) ? sb.ToString(0, (int)size) : null;
        }
        finally { CloseHandle(h); }
    }

    /// <summary>Process creation time (FILETIME ticks), used to defend against PID reuse.</summary>
    public static long GetProcessCreationTime(uint pid)
    {
        var h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (h == 0) return 0;
        try { return GetProcessTimes(h, out var c, out _, out _, out _) ? c : 0; }
        finally { CloseHandle(h); }
    }

    public readonly record struct ProcInfo(uint Pid, uint ParentPid, string ExeName);

    public static List<ProcInfo> SnapshotProcesses()
    {
        var list = new List<ProcInfo>(256);
        var snap = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
        if (snap == INVALID_HANDLE_VALUE || snap == 0) return list;
        try
        {
            var e = new PROCESSENTRY32W { dwSize = (uint)Marshal.SizeOf<PROCESSENTRY32W>() };
            if (!Process32FirstW(snap, ref e)) return list;
            do { list.Add(new ProcInfo(e.th32ProcessID, e.th32ParentProcessID, e.szExeFile ?? "")); }
            while (Process32NextW(snap, ref e));
        }
        finally { CloseHandle(snap); }
        return list;
    }

    [DllImport("user32.dll")]
    public static extern bool IsWindowVisible(nint hWnd);

    [DllImport("user32.dll")]
    public static extern nint GetWindow(nint hWnd, uint cmd);
    public const uint GW_OWNER = 4;

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    public static extern nint GetWindowLongPtr(nint hWnd, int index);
    public const int GWL_EXSTYLE = -20;
    public const long WS_EX_TOOLWINDOW = 0x80;

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")]
    public static extern bool GetWindowRect(nint hWnd, out RECT rect);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int GetWindowTextW(nint hWnd, StringBuilder sb, int max);

    public delegate bool EnumWindowsProc(nint hWnd, nint lParam);

    [DllImport("user32.dll")]
    public static extern bool EnumWindows(EnumWindowsProc cb, nint lParam);

    public const long WS_EX_TOPMOST = 0x8;
    public const uint GW_HWNDNEXT = 2;
    public const uint SWP_NOSIZE = 0x0001, SWP_NOMOVE = 0x0002, SWP_NOACTIVATE = 0x0010, SWP_NOOWNERZORDER = 0x0200, SWP_ASYNCWINDOWPOS = 0x4000;

    [DllImport("user32.dll")] public static extern bool IsIconic(nint hWnd);
    [DllImport("user32.dll")] public static extern bool IsWindow(nint hWnd);
    [DllImport("user32.dll")] public static extern bool IsHungAppWindow(nint hWnd);
    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool SetWindowPos(nint hWnd, nint insertAfter, int x, int y, int cx, int cy, uint flags);

    public static bool IsTopmost(nint hwnd) => (GetWindowLongPtr(hwnd, GWL_EXSTYLE) & WS_EX_TOPMOST) != 0;

    /// <summary>A game's main window right now: the largest visible, unowned, non-tool one that isn't minimized; failing that a
    /// minimized one (<paramref name="minimized"/>). 0 when the processes show no window at all.</summary>
    public static nint FindGameWindow(IReadOnlyCollection<uint> pids, out bool minimized)
    {
        nint best = 0, iconic = 0; long bestArea = 0;
        if (pids.Count > 0)
            EnumWindows((h, _) =>
            {
                GetWindowThreadProcessId(h, out var pid);
                if (!pids.Contains(pid) || !IsWindowVisible(h) || GetWindow(h, GW_OWNER) != 0 || IsToolWindow(h)) return true;
                if (IsIconic(h)) { if (iconic == 0) iconic = h; return true; }
                if (!GetWindowRect(h, out var r)) return true;
                long w = r.Right - r.Left, ht = r.Bottom - r.Top;
                if (w >= 64 && ht >= 64 && w * ht > bestArea) { bestArea = w * ht; best = h; }
                return true;
            }, 0);
        minimized = best == 0 && iconic != 0;
        return best != 0 ? best : iconic;
    }

    /// <summary>Whether <paramref name="a"/> is above <paramref name="b"/> in the Z order (both top-level, same desktop).</summary>
    public static bool IsAbove(nint a, nint b)
    {
        bool? result = null;
        EnumWindows((h, _) =>
        {
            if (h == a) { result = true; return false; }
            if (h == b) { result = false; return false; }
            return true;
        }, 0);
        return result ?? false;
    }

    /// <summary>The share of <paramref name="of"/>'s area that <paramref name="by"/> overlaps (0..1).</summary>
    public static double Overlap(nint by, nint of)
    {
        if (!GetWindowRect(by, out var a) || !GetWindowRect(of, out var b)) return 0;
        long w = Math.Min(a.Right, b.Right) - Math.Max(a.Left, b.Left), h = Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Top, b.Top);
        long area = (long)(b.Right - b.Left) * (b.Bottom - b.Top);
        return w <= 0 || h <= 0 || area <= 0 ? 0 : (double)(w * h) / area;
    }

    public static bool IsToolWindow(nint hwnd) => (GetWindowLongPtr(hwnd, GWL_EXSTYLE) & WS_EX_TOOLWINDOW) != 0;

    public static string GetWindowTitle(nint hwnd)
    {
        var sb = new StringBuilder(256);
        GetWindowTextW(hwnd, sb, sb.Capacity);
        return sb.ToString();
    }

    /// <summary>Largest visible, unowned, non-tool top-level window (at least 64×64) owned by one of <paramref name="pids"/>.</summary>
    public static nint FindVisibleTopLevelWindow(IReadOnlyCollection<uint> pids)
    {
        nint best = 0; long bestArea = 0;
        EnumWindows((h, _) =>
        {
            GetWindowThreadProcessId(h, out var pid);
            if (!pids.Contains(pid) || !IsWindowVisible(h) || GetWindow(h, GW_OWNER) != 0 || IsToolWindow(h)) return true;
            if (!GetWindowRect(h, out var r)) return true;
            long w = r.Right - r.Left, ht = r.Bottom - r.Top;
            if (w >= 64 && ht >= 64 && w * ht > bestArea) { bestArea = w * ht; best = h; }
            return true;
        }, 0);
        return best;
    }

    public static uint GetForegroundProcessId()
    {
        var hwnd = GetForegroundWindow();
        if (hwnd == 0) return 0;
        GetWindowThreadProcessId(hwnd, out var pid);
        return pid;
    }
}
