using System.Diagnostics;
using System.Runtime.InteropServices;
using VNLibrary.Core;
using VNLibrary.Core.Models;

namespace VNLibrary.Services;

/// <summary>
/// The screenshot shortcut (F12 by default). A low-level keyboard hook is installed only while a capture-enabled game
/// session runs. Key auto-repeat counts once per press (<see cref="PressEdge"/>). The key is taken away from the game only
/// for a press that triggers a capture (the game is in front); otherwise it passes through untouched, so other windows
/// and background typing are never affected.
/// </summary>
public sealed class CaptureHotkey : IDisposable
{
    private const int WH_KEYBOARD_LL = 13, WM_KEYDOWN = 0x0100, WM_KEYUP = 0x0101, WM_SYSKEYDOWN = 0x0104, WM_SYSKEYUP = 0x0105;

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT { public uint vkCode, scanCode, flags, time; public nint dwExtraInfo; }
    private delegate nint HookProc(int code, nint wParam, nint lParam);
    [DllImport("user32.dll", SetLastError = true)] private static extern nint SetWindowsHookExW(int id, HookProc proc, nint hmod, uint thread);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")] private static extern nint CallNextHookEx(nint hook, int code, nint wParam, nint lParam);
    [DllImport("kernel32.dll")] private static extern nint GetModuleHandleW(string? name);

    private readonly HookProc _proc;
    private nint _hook;
    private readonly PressEdge _edge = new();
    private bool _swallowing;

    /// <summary>Virtual-key code; 0 = disabled.</summary>
    public int VirtualKey { get; set; }
    /// <summary>Asked on the first down of a press: is a capture-enabled game in front?</summary>
    public Func<bool> GameInFront { get; set; } = () => false;
    /// <summary>A press that should capture (raised on the UI thread inside the hook; keep it short).</summary>
    public event Action<bool>? Pressed;

    public CaptureHotkey() => _proc = Callback;

    public bool IsInstalled => _hook != 0;

    public void Install()
    {
        if (_hook != 0 || VirtualKey == 0) return;
        _hook = SetWindowsHookExW(WH_KEYBOARD_LL, _proc, GetModuleHandleW(null), 0);
        if (_hook == 0) Log.Warn($"Screenshot shortcut hook failed (error {Marshal.GetLastWin32Error()})");
        else Log.Info($"Screenshot shortcut active: {KeyName(VirtualKey)}");
    }

    public void Uninstall()
    {
        if (_hook == 0) return;
        UnhookWindowsHookEx(_hook);
        _hook = 0;
        _edge.Up();
        _swallowing = false;
        Log.Info("Screenshot shortcut inactive");
    }

    /// <summary>
    /// One key event for the shortcut key. Returns true when the event is consumed (not passed to the game).
    /// <paramref name="ignoreForeground"/> is only used by the verification hook.
    /// </summary>
    public bool OnKey(bool down, bool ignoreForeground = false)
    {
        if (down)
        {
            if (!_edge.Down()) return _swallowing; // auto-repeat: never a second capture
            _swallowing = ignoreForeground || GameInFront();
            if (_swallowing) Pressed?.Invoke(ignoreForeground);
            return _swallowing;
        }
        _edge.Up();
        bool was = _swallowing;
        _swallowing = false;
        return was;
    }

    private nint Callback(int code, nint wParam, nint lParam)
    {
        if (code >= 0 && VirtualKey != 0)
        {
            var k = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
            if (k.vkCode == (uint)VirtualKey)
            {
                int msg = (int)wParam;
                bool consumed = false;
                try
                {
                    if (msg is WM_KEYDOWN or WM_SYSKEYDOWN) consumed = OnKey(true);
                    else if (msg is WM_KEYUP or WM_SYSKEYUP) consumed = OnKey(false);
                }
                catch (Exception ex) { Debug.WriteLine(ex); }
                if (consumed) return 1;
            }
        }
        return CallNextHookEx(_hook, code, wParam, lParam);
    }

    public void Dispose() => Uninstall();

    /// <summary>Keys offered for the shortcut.</summary>
    public static readonly IReadOnlyList<(int Vk, string Name)> Choices =
    [
        (0, "Disabled"), (0x7B, "F12"), (0x7A, "F11"), (0x79, "F10"), (0x78, "F9"), (0x77, "F8"), (0x76, "F7"), (0x75, "F6"), (0x74, "F5"),
        (0x2C, "Print Screen"), (0x13, "Pause"), (0x91, "Scroll Lock"), (0x2D, "Insert"),
    ];

    public static string KeyName(int vk) => Choices.FirstOrDefault(c => c.Vk == vk).Name ?? $"key 0x{vk:X2}";
}
