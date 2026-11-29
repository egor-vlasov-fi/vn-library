namespace VNLibrary.Core.Vndb;

public enum SteamMatchStatus { None, Unique, Ambiguous }

/// <summary>One candidate (VN + release) for a Steam AppID.</summary>
public sealed record SteamCandidate(string VnId, string VnTitle, VndbRelease Release);

public sealed record SteamMatch(SteamMatchStatus Status, IReadOnlyList<SteamCandidate> Candidates);

public static class VndbMatcher
{
    /// <summary>
    /// Classify releases found by Steam AppID. One release for one VN is a unique match; several releases, or a
    /// release covering several VNs (a bundle), is ambiguous and the user chooses; nothing found means manual search.
    /// </summary>
    public static SteamMatch ClassifySteam(int appId, IReadOnlyList<VndbRelease> releases)
    {
        var candidates = releases
            .Where(r => r.SteamAppIds.Count == 0 || r.SteamAppIds.Contains(appId))
            .SelectMany(r => r.Vns.Select(v => new SteamCandidate(v.Id, v.Title, r)))
            .ToList();
        var status = candidates.Count switch
        {
            0 => SteamMatchStatus.None,
            1 => SteamMatchStatus.Unique,
            _ => SteamMatchStatus.Ambiguous,
        };
        return new SteamMatch(status, candidates);
    }

    /// <summary>Build the cache stored with an edition. Languages come from the release when one is linked.</summary>
    public static VndbDetails BuildDetails(VndbVn vn, VndbRelease? release, string? coverFile, DateTime fetchedUtc) => new()
    {
        Title = vn.Title,
        OriginalTitle = string.IsNullOrWhiteSpace(vn.AltTitle) || vn.AltTitle == vn.Title ? null : vn.AltTitle,
        Description = VndbText.Clean(vn.Description),
        Released = ValidDate(release?.Released) ?? ValidDate(vn.Released),
        ReleaseTitle = release?.Title,
        Languages = release is not null ? release.Languages.ToList() : vn.Languages.Select(l => new VndbLanguage(l)).ToList(),
        LanguagesFromRelease = release is not null,
        CoverFile = coverFile,
        CoverUrl = vn.Image?.Url,
        CoverSensitive = vn.Image?.IsSensitive ?? false,
        Screenshots = vn.Screenshots.ToList(),
        FetchedUtc = fetchedUtc,
    };

    /// <summary>VNDB uses "tba" and partial dates ("2017", "2017-08"); keep those that are real dates or years.</summary>
    private static string? ValidDate(string? d) => string.IsNullOrWhiteSpace(d) || d == "tba" ? null : d;
}
