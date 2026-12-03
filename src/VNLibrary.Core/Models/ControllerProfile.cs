namespace VNLibrary.Core.Models;

/// <summary>Gamepad buttons. Values 0..20 equal SDL_GamepadButton; triggers are virtual buttons derived from axes.</summary>
public enum PadButton
{
    South = 0, East = 1, West = 2, North = 3,
    Back = 4, Guide = 5, Start = 6,
    LeftStick = 7, RightStick = 8,
    LeftShoulder = 9, RightShoulder = 10,
    DpadUp = 11, DpadDown = 12, DpadLeft = 13, DpadRight = 14,
    Misc1 = 15,
    RightPaddle1 = 16, LeftPaddle1 = 17, RightPaddle2 = 18, LeftPaddle2 = 19,
    Touchpad = 20,
    LeftTrigger = 32, RightTrigger = 33,
}

public enum BindingAction
{
    None,
    /// <summary>Key down + up when the button is pressed.</summary>
    KeyTap,
    /// <summary>Key held for as long as the button is held.</summary>
    KeyHold,
    MouseLeft,
    MouseRight,
    MouseMiddle,
    WheelUp,
    WheelDown,
    /// <summary>App action (v1.5): VN Library takes a screenshot of the game. Not a key, so it's independent of the keyboard shortcut.</summary>
    TakeScreenshot,
}

public sealed class ButtonBinding
{
    public PadButton Button { get; set; }
    public BindingAction Action { get; set; }
    /// <summary>Windows virtual-key code for key actions.</summary>
    public ushort VirtualKey { get; set; }

    public ButtonBinding() { }
    public ButtonBinding(PadButton button, BindingAction action, ushort vk = 0)
    { Button = button; Action = action; VirtualKey = vk; }
}

public sealed class ControllerProfile
{
    /// <summary>
    /// 1 = v1 (right stick only). 2 = adds <see cref="LeftStickMouse"/> and the Menu = Esc starter binding.
    /// 3 (v1.6) = the starter adds View = Take screenshot. Saved profiles are never upgraded silently; only
    /// "Reset controller profile to defaults" + Save replaces them.
    /// </summary>
    public int Version { get; set; } = CurrentVersion;
    public const int CurrentVersion = 3;
    public List<ButtonBinding> Bindings { get; set; } = new();
    public bool RightStickMouse { get; set; } = true;
    /// <summary>
    /// Missing in v1 files, so it deserializes as false: an upgraded v1 profile keeps its exact behavior.
    /// The v2 starter profile turns it on.
    /// </summary>
    public bool LeftStickMouse { get; set; }
    /// <summary>Radial dead zone, 0..0.9 of full deflection.</summary>
    public double StickDeadZone { get; set; } = 0.18;
    /// <summary>Cursor speed in physical pixels per second at full deflection.</summary>
    public double StickSpeed { get; set; } = 1400;
    /// <summary>Trigger travel (0..1) at which a trigger counts as pressed.</summary>
    public double TriggerThreshold { get; set; } = 0.5;

    public const ushort VK_ESCAPE = 0x1B, VK_LEFT = 0x25, VK_UP = 0x26, VK_RIGHT = 0x27, VK_DOWN = 0x28;

    /// <summary>
    /// Default profile for new editions and for "Reset to defaults" (v1.7): A = left click, B = right click, Menu (three lines,
    /// SDL Start) = Esc tap, View (two rectangles, SDL Back) = VN Library's Take screenshot, D-pad = arrow keys (hold),
    /// LB/RB = wheel, both sticks = cursor. X, Y and Share stay unbound.
    /// </summary>
    public static ControllerProfile CreateStarter() => new()
    {
        Version = CurrentVersion,
        LeftStickMouse = true,
        RightStickMouse = true,
        Bindings =
        {
            new(PadButton.South, BindingAction.MouseLeft),
            new(PadButton.East, BindingAction.MouseRight),          // v1.7: B = one right click per press
            new(PadButton.DpadUp, BindingAction.KeyHold, VK_UP),
            new(PadButton.DpadDown, BindingAction.KeyHold, VK_DOWN),
            new(PadButton.DpadLeft, BindingAction.KeyHold, VK_LEFT),
            new(PadButton.DpadRight, BindingAction.KeyHold, VK_RIGHT),
            new(PadButton.LeftShoulder, BindingAction.WheelUp),
            new(PadButton.RightShoulder, BindingAction.WheelDown),
            new(PadButton.Start, BindingAction.KeyTap, VK_ESCAPE),   // Xbox Menu (three lines)
            new(PadButton.Back, BindingAction.TakeScreenshot),       // Xbox View (two rectangles); the app action, never a synthetic F12
        },
    };

    public ControllerProfile Clone() => new()
    {
        Version = Version,
        Bindings = Bindings.Select(b => new ButtonBinding(b.Button, b.Action, b.VirtualKey)).ToList(),
        RightStickMouse = RightStickMouse,
        LeftStickMouse = LeftStickMouse,
        StickDeadZone = StickDeadZone,
        StickSpeed = StickSpeed,
        TriggerThreshold = TriggerThreshold,
    };

    /// <summary>Clamp values loaded from disk into safe ranges.</summary>
    public ControllerProfile Normalize()
    {
        Bindings ??= new();
        Bindings.RemoveAll(b => b is null);
        StickDeadZone = double.IsFinite(StickDeadZone) ? Math.Clamp(StickDeadZone, 0, 0.9) : 0.18;
        StickSpeed = double.IsFinite(StickSpeed) ? Math.Clamp(StickSpeed, 50, 10000) : 1400;
        TriggerThreshold = double.IsFinite(TriggerThreshold) ? Math.Clamp(TriggerThreshold, 0.05, 0.95) : 0.5;
        return this;
    }
}
