namespace VNLibrary.Core.Steam;

/// <summary>One Steam app's play figures as the local Steam client records them for the signed-in account.</summary>
public sealed record SteamAppPlay(int AppId, long? Minutes, DateTime? LastPlayedUtc);

/// <summary>A read of the Steam client's local play records (one account), with where and when it came from.</summary>
public sealed record SteamPlaySnapshot(uint AccountId, string File, DateTime FileWrittenUtc, IReadOnlyDictionary<int, SteamAppPlay> Apps)
{
    public SteamAppPlay? For(int appId) => Apps.TryGetValue(appId, out var a) ? a : null;
}

/// <summary>
/// v1.19: cumulative play time and last-played for Steam editions, read (never written) from the Steam client's own
/// <c>userdata/&lt;account&gt;/config/localconfig.vdf</c> (UserLocalConfigStore → Software → Valve → Steam → apps → AppID:
/// Playtime in minutes, LastPlayed as Unix time). The account is the one marked MostRecent in <c>config/loginusers.vdf</c>,
/// or the only account with a local config; with several accounts and none marked, nothing is used (it could be the wrong
/// person's figures). Steam's total already includes sessions VN Library started, so it replaces VN Library's own count for
/// that edition instead of being added to it.
/// </summary>
public static class SteamPlaytime
{
    /// <summary>Steam IDs are 64-bit; the userdata folder is named by the 32-bit account id.</summary>
    public const ulong SteamId64Base = 76561197960265728UL;

    /// <summary>The account whose local records to read, or null when it can't be told reliably.</summary>
    public static uint? ResolveAccount(string steamRoot)
    {
        var withConfig = AccountsWithConfig(steamRoot);
        try
        {
            var login = Path.Combine(steamRoot, "config", "loginusers.vdf");
            if (File.Exists(login))
            {
                var users = VdfParser.ParseFile(login)["users"] ?? new VdfNode("users");
                var recent = users.Children.Where(u => u.IsObject && u.GetString("MostRecent") == "1").ToList();
                if (recent.Count == 1 && ulong.TryParse(recent[0].Key, out var sid) && sid > SteamId64Base)
                {
                    uint acc = (uint)(sid - SteamId64Base);
                    if (withConfig.Contains(acc)) return acc;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or VdfException) { Log.Warn($"Steam play time: loginusers.vdf unreadable: {ex.Message}"); }
        return withConfig.Count == 1 ? withConfig[0] : null;
    }

    private static List<uint> AccountsWithConfig(string steamRoot)
    {
        var list = new List<uint>();
        try
        {
            var ud = Path.Combine(steamRoot, "userdata");
            if (!Directory.Exists(ud)) return list;
            foreach (var d in Directory.EnumerateDirectories(ud))
                if (uint.TryParse(Path.GetFileName(d), out var acc) && acc != 0 && File.Exists(Path.Combine(d, "config", "localconfig.vdf"))) list.Add(acc);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return list;
    }

    /// <summary>Read the local records, or null when Steam isn't found, the account is ambiguous or the file can't be read.</summary>
    public static SteamPlaySnapshot? Read(string? steamRoot)
    {
        if (string.IsNullOrWhiteSpace(steamRoot) || !Directory.Exists(steamRoot)) return null;
        if (ResolveAccount(steamRoot) is not uint acc) return null;
        var file = Path.Combine(steamRoot, "userdata", acc.ToString(), "config", "localconfig.vdf");
        try
        {
            string text;
            using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var sr = new StreamReader(fs)) text = sr.ReadToEnd();
            return new SteamPlaySnapshot(acc, file, File.GetLastWriteTimeUtc(file), Parse(text));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or VdfException)
        {
            Log.Warn($"Steam play time: couldn't read {file}: {ex.Message}");
            return null;
        }
    }

    /// <summary>The apps section of a localconfig.vdf.</summary>
    public static IReadOnlyDictionary<int, SteamAppPlay> Parse(string localConfigText)
    {
        var root = VdfParser.Parse(localConfigText);
        var store = root.Key.Equals("UserLocalConfigStore", StringComparison.OrdinalIgnoreCase) ? root : root["UserLocalConfigStore"] ?? root;
        var apps = store["Software"]?["Valve"]?["Steam"]?["apps"];
        var result = new Dictionary<int, SteamAppPlay>();
        if (apps is null) return result;
        foreach (var a in apps.Children)
        {
            if (!a.IsObject || !int.TryParse(a.Key, out var id) || id <= 0) continue;
            long? minutes = long.TryParse(a.GetString("Playtime"), out var m) && m >= 0 ? m : null;
            DateTime? last = long.TryParse(a.GetString("LastPlayed"), out var lp) && lp > 946684800 // after 2000: 0 / junk means never
                ? DateTimeOffset.FromUnixTimeSeconds(lp).UtcDateTime : null;
            if (minutes is null && last is null) continue;
            result[id] = new SteamAppPlay(id, minutes, last);
        }
        return result;
    }

    /// <summary>
    /// What to show for an edition: Steam's figures when it has them for this AppID (its total already contains VN Library's
    /// sessions), with the later of the two last-played times; otherwise VN Library's own tracked values.
    /// </summary>
    public static (long? Seconds, DateTime? LastPlayedUtc, bool FromSteam) Effective(long? trackedSeconds, DateTime? trackedLastUtc, SteamAppPlay? steam)
    {
        if (steam is null || (steam.Minutes is null && steam.LastPlayedUtc is null)) return (trackedSeconds, trackedLastUtc, false);
        long? seconds = steam.Minutes is long m ? m * 60 : trackedSeconds;
        // Steam rounds to minutes and may lag a session VN Library just timed: never show less than VN Library counted.
        if (seconds is long s && trackedSeconds is long t && t > s) seconds = t;
        DateTime? last = (steam.LastPlayedUtc, trackedLastUtc) switch
        {
            (DateTime a, DateTime b) => a > b ? a : b,
            (DateTime a, null) => a,
            (null, var b) => b,
        };
        return (seconds, last, true);
    }
}
