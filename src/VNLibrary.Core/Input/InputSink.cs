using System.Runtime.InteropServices;
using VNLibrary.Core.Native;

namespace VNLibrary.Core.Input;

public enum MouseButton { Left, Right, Middle }

/// <summary>Keyboard/mouse output. The remap engine only talks to this interface (tests use a fake).</summary>
public interface IInputSink
{
    void Key(ushort vk, bool down);
    void Mouse(MouseButton button, bool down);
    void Wheel(int delta);
    void MoveCursor(int dx, int dy);
    /// <summary>Win32 error of the last failed injection, 0 if none (e.g. 5 when the game runs elevated).</summary>
    int LastError { get; }
}

/// <summary>Windows SendInput implementation.</summary>
public sealed class SendInputSink : IInputSink
{
    private static readonly int InputSize = Marshal.SizeOf<Win32.INPUT>();
    private readonly Win32.INPUT[] _one = new Win32.INPUT[1];
    public int LastError { get; private set; }

    // Keys that need KEYEVENTF_EXTENDEDKEY when sent as scan codes (otherwise arrows become numpad keys).
    private static bool IsExtended(ushort vk) => vk is
        0x21 or 0x22 or 0x23 or 0x24 or // PageUp, PageDown, End, Home
        0x25 or 0x26 or 0x27 or 0x28 or // arrows
        0x2D or 0x2E or                 // Insert, Delete
        0x5B or 0x5C or 0x5D or         // Win keys, Apps
        0x6F or 0x90 or                 // Numpad divide, NumLock
        0xA3 or 0xA5;                   // RControl, RMenu

    public void Key(ushort vk, bool down)
    {
        uint scan = Win32.MapVirtualKeyW(vk, Win32.MAPVK_VK_TO_VSC);
        var ki = new Win32.KEYBDINPUT { wVk = vk, dwExtraInfo = Win32.InjectedTag };
        // Send both the VK and the scan code; scan codes keep DirectInput-based engines happy.
        if (scan != 0) { ki.wScan = (ushort)scan; ki.dwFlags |= Win32.KEYEVENTF_SCANCODE; }
        if (IsExtended(vk)) ki.dwFlags |= Win32.KEYEVENTF_EXTENDEDKEY;
        if (!down) ki.dwFlags |= Win32.KEYEVENTF_KEYUP;
        Send(new Win32.INPUT { type = Win32.INPUT_KEYBOARD, U = new Win32.InputUnion { ki = ki } });
    }

    public void Mouse(MouseButton button, bool down)
    {
        uint flags = (button, down) switch
        {
            (MouseButton.Left, true) => Win32.MOUSEEVENTF_LEFTDOWN,
            (MouseButton.Left, false) => Win32.MOUSEEVENTF_LEFTUP,
            (MouseButton.Right, true) => Win32.MOUSEEVENTF_RIGHTDOWN,
            (MouseButton.Right, false) => Win32.MOUSEEVENTF_RIGHTUP,
            (MouseButton.Middle, true) => Win32.MOUSEEVENTF_MIDDLEDOWN,
            _ => Win32.MOUSEEVENTF_MIDDLEUP,
        };
        SendMouse(new Win32.MOUSEINPUT { dwFlags = flags, dwExtraInfo = Win32.InjectedTag });
    }

    public void Wheel(int delta) =>
        SendMouse(new Win32.MOUSEINPUT { dwFlags = Win32.MOUSEEVENTF_WHEEL, mouseData = unchecked((uint)delta), dwExtraInfo = Win32.InjectedTag });

    /// <summary>
    /// Moves the cursor by a pixel delta using an absolute virtual-desktop position, which is exact and
    /// unaffected by "Enhance pointer precision" acceleration.
    /// </summary>
    public void MoveCursor(int dx, int dy)
    {
        if (dx == 0 && dy == 0) return;
        if (!Win32.GetCursorPos(out var p)) return;
        int vx = Win32.GetSystemMetrics(Win32.SM_XVIRTUALSCREEN), vy = Win32.GetSystemMetrics(Win32.SM_YVIRTUALSCREEN);
        int vw = Math.Max(2, Win32.GetSystemMetrics(Win32.SM_CXVIRTUALSCREEN)), vh = Math.Max(2, Win32.GetSystemMetrics(Win32.SM_CYVIRTUALSCREEN));
        int x = Math.Clamp(p.X + dx, vx, vx + vw - 1), y = Math.Clamp(p.Y + dy, vy, vy + vh - 1);
        // Map pixel centres onto 0..65535 so rounding never drifts the cursor.
        int nx = (int)Math.Round(((x - vx) + 0.5) * 65536.0 / vw);
        int ny = (int)Math.Round(((y - vy) + 0.5) * 65536.0 / vh);
        SendMouse(new Win32.MOUSEINPUT
        {
            dx = Math.Clamp(nx, 0, 65535), dy = Math.Clamp(ny, 0, 65535),
            dwFlags = Win32.MOUSEEVENTF_MOVE | Win32.MOUSEEVENTF_ABSOLUTE | Win32.MOUSEEVENTF_VIRTUALDESK,
            dwExtraInfo = Win32.InjectedTag,
        });
    }

    private void SendMouse(Win32.MOUSEINPUT mi) =>
        Send(new Win32.INPUT { type = Win32.INPUT_MOUSE, U = new Win32.InputUnion { mi = mi } });

    private void Send(Win32.INPUT input)
    {
        _one[0] = input;
        if (Win32.SendInput(1, _one, InputSize) == 1) { LastError = 0; return; }
        int err = Marshal.GetLastWin32Error();
        if (err != LastError) Log.Warn($"SendInput failed with Win32 error {err}" + (err == 5 ? " (the game may be running as administrator)" : ""));
        LastError = err == 0 ? -1 : err;
    }
}
