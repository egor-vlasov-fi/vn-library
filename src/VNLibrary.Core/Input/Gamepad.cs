using VNLibrary.Core.Models;
using VNLibrary.Core.Native;

namespace VNLibrary.Core.Input;

/// <summary>One polled controller state. <see cref="Buttons"/> is a bit mask indexed by <see cref="PadButton"/> (triggers excluded).</summary>
public readonly record struct GamepadSnapshot(
    bool Connected,
    ulong Buttons,
    float LeftX, float LeftY,
    float RightX, float RightY,
    float LeftTrigger, float RightTrigger)
{
    public static readonly GamepadSnapshot Disconnected = default;

    public bool IsDown(PadButton b) => (Buttons & Bit(b)) != 0;
    public static ulong Bit(PadButton b) => 1UL << (int)b;

    /// <summary>Button mask including the virtual trigger buttons for a given threshold.</summary>
    public ulong ButtonsWithTriggers(double threshold)
    {
        var m = Buttons;
        if (LeftTrigger >= threshold) m |= Bit(PadButton.LeftTrigger);
        if (RightTrigger >= threshold) m |= Bit(PadButton.RightTrigger);
        return m;
    }
}

public interface IGamepadSource : IDisposable
{
    /// <summary>Called repeatedly from the input thread only.</summary>
    GamepadSnapshot Poll();
    string? DeviceName { get; }
    string BackendName { get; }
    /// <summary>Button-label family of the connected controller; <see cref="PadLayout.Generic"/> when unknown.</summary>
    PadLayout Layout => PadLayout.Generic;
    /// <summary>Raised on the input thread for every button-down event (including very short taps).</summary>
    event Action<PadButton>? ButtonPressed;
}

/// <summary>Which printed labels a controller has. Only affects display; stored bindings always use <see cref="PadButton"/>.</summary>
public enum PadLayout { Generic, Xbox, PlayStation, Nintendo }

public static class PadNames
{
    /// <summary>Map SDL_GamepadType (and the label SDL reports for the south button) to a label family.</summary>
    public static PadLayout LayoutFor(int sdlType, int southLabel = 0) => sdlType switch
    {
        2 or 3 => PadLayout.Xbox,                       // XBOX360, XBOXONE (includes Series X|S)
        4 or 5 or 6 => PadLayout.PlayStation,           // PS3, PS4, PS5
        >= 7 and <= 11 => PadLayout.Nintendo,           // Switch Pro, Joy-Cons, GameCube
        _ => southLabel switch                          // STANDARD / UNKNOWN: trust SDL's face labels if any
        {
            1 => PadLayout.Xbox,                        // SDL_GAMEPAD_BUTTON_LABEL_A on the south button
            2 => PadLayout.Nintendo,                    // B on the south button
            5 => PadLayout.PlayStation,                 // CROSS
            _ => PadLayout.Generic,
        },
    };

    /// <summary>Short label printed on the controller, e.g. "A" or "Menu" on Xbox; positional names when unknown.</summary>
    public static string Label(PadButton b, PadLayout layout = PadLayout.Generic) => layout switch
    {
        PadLayout.Xbox => b switch
        {
            PadButton.South => "A", PadButton.East => "B", PadButton.West => "X", PadButton.North => "Y",
            PadButton.Start => "Menu", PadButton.Back => "View", PadButton.Guide => "Xbox button",
            PadButton.LeftShoulder => "LB", PadButton.RightShoulder => "RB",
            PadButton.LeftTrigger => "LT", PadButton.RightTrigger => "RT",
            PadButton.LeftStick => "Left stick click (LS)", PadButton.RightStick => "Right stick click (RS)",
            PadButton.Misc1 => "Share",
            _ => Common(b),
        },
        PadLayout.PlayStation => b switch
        {
            PadButton.South => "Cross ✕", PadButton.East => "Circle ○", PadButton.West => "Square □", PadButton.North => "Triangle △",
            PadButton.Start => "Options", PadButton.Back => "Create / Share", PadButton.Guide => "PS button",
            PadButton.LeftShoulder => "L1", PadButton.RightShoulder => "R1",
            PadButton.LeftTrigger => "L2", PadButton.RightTrigger => "R2",
            PadButton.LeftStick => "Left stick click (L3)", PadButton.RightStick => "Right stick click (R3)",
            PadButton.Misc1 => "Mic",
            _ => Common(b),
        },
        PadLayout.Nintendo => b switch
        {
            // SDL reports buttons by position; Nintendo prints B at the bottom and A on the right.
            PadButton.South => "B", PadButton.East => "A", PadButton.West => "Y", PadButton.North => "X",
            PadButton.Start => "Plus +", PadButton.Back => "Minus −", PadButton.Guide => "Home",
            PadButton.LeftShoulder => "L", PadButton.RightShoulder => "R",
            PadButton.LeftTrigger => "ZL", PadButton.RightTrigger => "ZR",
            PadButton.Misc1 => "Capture",
            _ => Common(b),
        },
        _ => Generic(b),
    };

    /// <summary>Position-based name, independent of the controller's printed labels.</summary>
    public static string Generic(PadButton b) => b switch
    {
        PadButton.South => "South (bottom face button)",
        PadButton.East => "East (right face button)",
        PadButton.West => "West (left face button)",
        PadButton.North => "North (top face button)",
        PadButton.Back => "Back (left center button)",
        PadButton.Guide => "Guide (center logo button)",
        PadButton.Start => "Start (right center button)",
        PadButton.LeftShoulder => "Left bumper",
        PadButton.RightShoulder => "Right bumper",
        PadButton.LeftTrigger => "Left trigger",
        PadButton.RightTrigger => "Right trigger",
        PadButton.Misc1 => "Misc (Share / Mic / Capture)",
        _ => Common(b),
    };

    /// <summary>Secondary text for the bindings list, so the position is visible next to a printed label.</summary>
    public static string Position(PadButton b, PadLayout layout = PadLayout.Generic) => (layout, b) switch
    {
        // Xbox: the three center buttons look alike in photos, so describe their icons as well.
        (PadLayout.Xbox, PadButton.Start) => "three lines · right of the Xbox button",
        (PadLayout.Xbox, PadButton.Back) => "two rectangles · left of the Xbox button",
        (PadLayout.Xbox, PadButton.Misc1) => "arrow · below the Xbox button",
        (_, PadButton.South) => "South face button", (_, PadButton.East) => "East face button",
        (_, PadButton.West) => "West face button", (_, PadButton.North) => "North face button",
        (_, PadButton.Back) => "Left center button", (_, PadButton.Start) => "Right center button", (_, PadButton.Guide) => "Center button",
        _ => "",
    };

    private static string Common(PadButton b) => b switch
    {
        PadButton.LeftStick => "Left stick click",
        PadButton.RightStick => "Right stick click",
        PadButton.DpadUp => "D-pad up",
        PadButton.DpadDown => "D-pad down",
        PadButton.DpadLeft => "D-pad left",
        PadButton.DpadRight => "D-pad right",
        PadButton.Touchpad => "Touchpad click",
        PadButton.RightPaddle1 => "Paddle P1",
        PadButton.LeftPaddle1 => "Paddle P3",
        PadButton.RightPaddle2 => "Paddle P2",
        PadButton.LeftPaddle2 => "Paddle P4",
        _ => b.ToString(),
    };

    /// <summary>Buttons shown in the binding editor, in display order.</summary>
    public static readonly PadButton[] Bindable =
    [
        PadButton.South, PadButton.East, PadButton.West, PadButton.North,
        PadButton.DpadUp, PadButton.DpadDown, PadButton.DpadLeft, PadButton.DpadRight,
        PadButton.LeftShoulder, PadButton.RightShoulder, PadButton.LeftTrigger, PadButton.RightTrigger,
        PadButton.Start, PadButton.Back, PadButton.LeftStick, PadButton.RightStick,
        PadButton.Touchpad, PadButton.Misc1, PadButton.Guide,
    ];
}

/// <summary>SDL3-backed gamepad source: Xbox, PlayStation, Switch Pro and most other common pads via SDL's mappings.</summary>
public sealed unsafe class SdlGamepadSource : IGamepadSource
{
    private nint _pad;
    private uint _padId;
    private bool _initialized;
    private bool _rescan = true;
    private ulong _tapped;

    public string? DeviceName { get; private set; }
    public PadLayout Layout { get; private set; }
    public string BackendName { get; }
    public event Action<PadButton>? ButtonPressed;

    public SdlGamepadSource()
    {
        // Our window is never focused while a game is, so SDL must keep delivering events in the background.
        Sdl3.SDL_SetHint("SDL_JOYSTICK_ALLOW_BACKGROUND_EVENTS", "1");
        // Don't change controller lights/modes; we only read input.
        Sdl3.SDL_SetHint("SDL_JOYSTICK_HIDAPI_PS4_RUMBLE", "0");
        Sdl3.SDL_SetHint("SDL_JOYSTICK_HIDAPI_PS5_PLAYER_LED", "0");
        Sdl3.SDL_SetHint("SDL_JOYSTICK_HIDAPI_PS5_RUMBLE", "0");
        if (!Sdl3.SDL_Init(Sdl3.SDL_INIT_GAMEPAD | Sdl3.SDL_INIT_EVENTS))
            throw new InvalidOperationException("SDL3 gamepad init failed: " + Sdl3.GetError());
        _initialized = true;
        BackendName = "SDL " + Sdl3.VersionString();
        Log.Info($"Gamepad backend started: {BackendName}");
    }

    public GamepadSnapshot Poll()
    {
        while (Sdl3.SDL_PollEvent(out var e))
        {
            switch (e.type)
            {
                case Sdl3.SDL_EVENT_GAMEPAD_ADDED:
                    if (_pad == 0) _rescan = true;
                    break;
                case Sdl3.SDL_EVENT_GAMEPAD_REMOVED:
                    if (_pad != 0 && e.which == _padId) ClosePad("removed");
                    _rescan = true;
                    break;
                case Sdl3.SDL_EVENT_GAMEPAD_BUTTON_DOWN:
                    if (_pad != 0 && e.which == _padId && e.button < 64)
                    {
                        _tapped |= 1UL << e.button;
                        ButtonPressed?.Invoke((PadButton)e.button);
                    }
                    break;
            }
        }

        if (_pad != 0 && !Sdl3.SDL_GamepadConnected(_pad)) { ClosePad("disconnected"); _rescan = true; }
        if (_pad == 0 && _rescan) { _rescan = false; TryOpenFirst(); }
        if (_pad == 0) return GamepadSnapshot.Disconnected;

        ulong buttons = 0;
        for (int i = 0; i < Sdl3.BUTTON_COUNT; i++)
            if (Sdl3.SDL_GetGamepadButton(_pad, i)) buttons |= 1UL << i;
        // A press shorter than one poll still registers for one tick.
        buttons |= _tapped;
        _tapped = 0;

        return new GamepadSnapshot(true, buttons,
            Axis(Sdl3.AXIS_LEFTX), Axis(Sdl3.AXIS_LEFTY), Axis(Sdl3.AXIS_RIGHTX), Axis(Sdl3.AXIS_RIGHTY),
            Trigger(Sdl3.AXIS_LEFT_TRIGGER), Trigger(Sdl3.AXIS_RIGHT_TRIGGER));
    }

    private float Axis(int a) => Math.Clamp(Sdl3.SDL_GetGamepadAxis(_pad, a) / 32767f, -1f, 1f);
    private float Trigger(int a) => Math.Clamp(Sdl3.SDL_GetGamepadAxis(_pad, a) / 32767f, 0f, 1f);

    private void TryOpenFirst()
    {
        var ids = Sdl3.SDL_GetGamepads(out int count);
        if (ids == null) return;
        try
        {
            for (int i = 0; i < count && _pad == 0; i++)
            {
                var pad = Sdl3.SDL_OpenGamepad(ids[i]);
                if (pad == 0) { Log.Warn("SDL_OpenGamepad failed: " + Sdl3.GetError()); continue; }
                _pad = pad;
                _padId = ids[i];
                DeviceName = System.Runtime.InteropServices.Marshal.PtrToStringUTF8(Sdl3.SDL_GetGamepadName(pad)) ?? "Gamepad";
                int type = Sdl3.SDL_GetGamepadType(pad);
                int southLabel = 0;
                try { southLabel = Sdl3.SDL_GetGamepadButtonLabel(pad, (int)PadButton.South); } catch (EntryPointNotFoundException) { }
                Layout = PadNames.LayoutFor(type, southLabel);
                Log.Info($"Gamepad connected: {DeviceName} (type {type}, south label {southLabel}, layout {Layout})");
            }
        }
        finally { Sdl3.SDL_free(ids); }
    }

    private void ClosePad(string why)
    {
        Log.Info($"Gamepad {why}: {DeviceName}");
        Sdl3.SDL_CloseGamepad(_pad);
        _pad = 0; _padId = 0; DeviceName = null; Layout = PadLayout.Generic; _tapped = 0;
    }

    public void Dispose()
    {
        if (_pad != 0) ClosePad("closed");
        if (_initialized) { Sdl3.SDL_Quit(); _initialized = false; }
    }
}
