namespace VNLibrary.Core.Models;

/// <summary>
/// v1.40 which mode VN Library opens in. A launch argument wins (--tv / --desktop), then the saved "Start in" setting, and with
/// neither TV Mode (the primary interface) is the default.
/// </summary>
public static class StartupMode
{
    public const string Tv = "Tv", Desktop = "Desktop";

    /// <summary>The saved choice, normalised: "Tv", "Desktop", or null when nothing was chosen.</summary>
    public static string? Normalize(string? saved) =>
        string.Equals(saved?.Trim(), Tv, StringComparison.OrdinalIgnoreCase) ? Tv
        : string.Equals(saved?.Trim(), Desktop, StringComparison.OrdinalIgnoreCase) ? Desktop : null;

    /// <summary>True when this launch should open TV Mode, and where that came from (for the log).</summary>
    public static (bool Tv, string Origin) Resolve(IEnumerable<string> args, string? saved)
    {
        bool tvArg = false, deskArg = false;
        foreach (var a in args)
        {
            if (string.Equals(a, "--tv", StringComparison.OrdinalIgnoreCase)) tvArg = true;
            else if (string.Equals(a, "--desktop", StringComparison.OrdinalIgnoreCase)) deskArg = true;
        }
        if (tvArg) return (true, "--tv shortcut");
        if (deskArg) return (false, "--desktop argument");
        return Normalize(saved) switch
        {
            Desktop => (false, "Start in: Desktop Mode"),
            Tv => (true, "Start in: TV Mode"),
            _ => (true, "default start mode (TV Mode)"),
        };
    }
}
