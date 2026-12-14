using VNLibrary.Core.Models;

namespace VNLibrary.Core.Input;

/// <summary>
/// v1.60.1 the optional controller shortcut for the in-game Friends overlay. Fires once when every button of the chord is down
/// (the last one pressed completes it); holding the chord never repeats, and it is armed again only after the chord has been let
/// go. A chord already held when watching starts (or when a controller connects) must be released first. Pure logic: the caller
/// feeds controller snapshots from its input thread.
/// </summary>
public sealed class OverlayChord
{
    /// <summary>The choices offered in Settings: stored value and label. "" = none (the default).</summary>
    public static readonly (string Value, string Label)[] Choices =
    [
        ("", "None"),
        ("Back+Start", "View + Menu"),
        ("LeftShoulder+RightShoulder+Back", "LB + RB + View"),
        ("Guide", "Xbox button (Steam / Game Bar may also open)"),
    ];

    public ulong Mask { get; }
    public string Text { get; }
    private bool _armed;

    private OverlayChord(ulong mask, string text) { Mask = mask; Text = text; }

    /// <summary>Null for "" (no controller shortcut) or an unknown value.</summary>
    public static OverlayChord? Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        ulong mask = 0;
        foreach (var part in value.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!Enum.TryParse<PadButton>(part, ignoreCase: true, out var b) || b is PadButton.LeftTrigger or PadButton.RightTrigger) return null;
            mask |= GamepadSnapshot.Bit(b);
        }
        if (mask == 0) return null;
        return new OverlayChord(mask, Label(value));
    }

    public static string Label(string? value) =>
        Choices.FirstOrDefault(c => string.Equals(c.Value, value ?? "", StringComparison.OrdinalIgnoreCase)).Label ?? value ?? "";

    /// <summary>One controller sample. True exactly once per press of the whole chord.</summary>
    public bool Update(bool connected, ulong buttons)
    {
        bool all = connected && (buttons & Mask) == Mask;
        if (!all)
        {
            // released (any of its buttons up): ready for the next press
            _armed = true;
            return false;
        }
        if (!_armed) return false;
        _armed = false;
        return true;
    }
}
