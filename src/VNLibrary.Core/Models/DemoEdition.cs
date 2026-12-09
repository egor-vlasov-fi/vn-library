using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace VNLibrary.Core.Models;

/// <summary>Where an edition's demo / full-game classification came from.</summary>
public enum DemoSource { Steam, Vndb, Title }

/// <summary>
/// v1.39 whether one library edition is a demo (a trial of a work) rather than the full game. Kept per edition in
/// preview-data.json (the stable build never sees it). <see cref="Manual"/> is the user's correction and always wins;
/// <see cref="Detected"/> comes from metadata about that exact app or release (Steam's app type for its AppID, else VNDB's
/// release type), and only when neither is available from a title hint such as "Demo".
/// </summary>
public sealed record DemoInfo
{
    /// <summary>Mark as demo (true) / Mark as full game (false); null = follow <see cref="Detected"/>.</summary>
    public bool? Manual { get; init; }
    public bool? Detected { get; init; }
    public DemoSource? Source { get; init; }
    /// <summary>Steam's full game for a Steam demo (the app's "parent"): the store page of the full work.</summary>
    public int? FullSteamAppId { get; init; }
    /// <summary>What was checked: "steam:5167480" or "vndb:r167628" (a changed link is checked again).</summary>
    public string? CheckedKey { get; init; }
    public DateTime CheckedUtc { get; init; }

    [JsonIgnore] public bool IsDemo => Manual ?? Detected ?? false;
}

/// <summary>v1.39 demo classification rules. No UI, no I/O.</summary>
public static class DemoRules
{
    private static readonly Regex Hint = new(@"(?:\b(?:demo|trial(?:\s+(?:edition|version))?)\b|体験版)\s*[\)\]）】]?\s*$|[\(\[（【]\s*(?:demo|trial|体験版)\s*[\)\]）】]",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>A title that says it is a demo ("… Demo", "… Trial Edition", "(体験版)"). Only a hint: metadata decides when known.</summary>
    public static bool TitleHint(string? title) => !string.IsNullOrWhiteSpace(title) && Hint.IsMatch(title.Trim());

    /// <summary>The key of what metadata would be asked for this edition (Steam AppID first, else its VNDB release).</summary>
    public static string? KeyFor(LibraryEntry e) =>
        e.SteamAppId is int app && app > 0 ? $"steam:{app}" : e.VndbReleaseId is { Length: > 0 } r ? $"vndb:{r.ToLowerInvariant()}" : null;

    /// <summary>
    /// Classify from what is known (each null when unknown): Steam's app type (and parent) for the edition's AppID, VNDB's release
    /// type for its linked release and work, then the title hint. The user's correction is kept.
    /// </summary>
    public static DemoInfo Classify(DemoInfo? old, string? steamType, int? steamParent, string? vndbRType, string? title, string? key, DateTime nowUtc)
    {
        bool? detected; DemoSource? source; int? parent = null;
        if (!string.IsNullOrWhiteSpace(steamType))
        {
            detected = string.Equals(steamType, "demo", StringComparison.OrdinalIgnoreCase);
            source = DemoSource.Steam;
            if (detected == true) parent = steamParent;
        }
        else if (!string.IsNullOrWhiteSpace(vndbRType))
        {
            detected = string.Equals(vndbRType, "trial", StringComparison.OrdinalIgnoreCase);
            source = DemoSource.Vndb;
        }
        else if (TitleHint(title)) { detected = true; source = DemoSource.Title; }
        else { detected = null; source = null; }
        return new DemoInfo
        {
            Manual = old?.Manual,
            Detected = detected,
            Source = source,
            FullSteamAppId = parent ?? (detected == true && old?.Source == source ? old?.FullSteamAppId : null),
            CheckedKey = key,
            CheckedUtc = nowUtc,
        };
    }

    /// <summary>The user's correction: true = demo, false = full game; null clears it (back to what metadata says).</summary>
    public static DemoInfo WithManual(DemoInfo? old, bool? manual) => (old ?? new DemoInfo()) with { Manual = manual };

    /// <summary>Short text for menus and logs ("Demo (Steam)", "Full game (your choice)").</summary>
    public static string Describe(DemoInfo? d)
    {
        if (d is null) return "not checked";
        string what = d.IsDemo ? "Demo" : "Full game";
        if (d.Manual is not null) return $"{what} (your choice)";
        return d.Source switch
        {
            DemoSource.Steam => $"{what} (Steam app type)",
            DemoSource.Vndb => $"{what} (VNDB release type)",
            DemoSource.Title => $"{what} (from its title)",
            _ => $"{what} (no metadata)",
        };
    }
}
