namespace VNLibrary.Core.Models;

/// <summary>v1.73 the secondary original-language title line ("終ノ空 remake" above "Tsui no Sora Remake"). Empty when the setting is
/// off, when there is no original title, or when it only repeats the primary title (the line then collapses: no gap is reserved).
/// Display only: search keeps matching original names whatever the setting says.</summary>
public static class OriginalTitleLine
{
    public static string For(string? original, string? title, bool show) =>
        show && !string.IsNullOrWhiteSpace(original) && !string.Equals(original.Trim(), title?.Trim(), StringComparison.OrdinalIgnoreCase) ? original.Trim() : "";
}
