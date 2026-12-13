using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace VNLibrary.Core.Updates;

/// <summary>
/// v1.57 updates from GitHub Releases. The feed is a repository's public releases list (no token: a private repository's releases are not
/// visible to the launcher, see README). Stable installations take only full releases; the Preview channel (opt-in) also takes
/// prereleases. A release is used only when it has the Windows x64 asset (<c>VNLibrary-win-x64-&lt;version&gt;.zip</c>) and a SHA-256 for it:
/// GitHub's own asset digest, or a <c>SHA256SUMS.txt</c> asset of the same release. The download goes to a staging folder in the profile
/// (never into the running installation), is checked against the size and hash, extracted, and checked again (the exe's version). Only
/// then, after the user chose Install, the new version (started from the staging folder) swaps the installation folder: the old one is
/// kept beside it as <c>&lt;folder&gt;.previous</c> and is put back if anything fails, so a runnable copy always remains.
/// v1.59: malformed releases are skipped one by one; on github.com the asset must be this repository's own release download (release
/// identity); one update at a time (a lock in the staging folder, a mutex for the swap); the archive is extracted entry by entry and
/// nothing may land outside the staging folder; the installation folder is checked before anything is downloaded (a folder of its own,
/// writable without administrator rights); <see cref="RollBack"/> puts the previous version back when the new one doesn't start.
/// </summary>
public static class Updater
{
    public const string AssetPrefix = "VNLibrary-win-x64-", AssetSuffix = ".zip", SumsAsset = "SHA256SUMS.txt";
    public const string GitHubApi = "https://api.github.com";

    public sealed record Release(Version Version, string Tag, string Name, bool Prerelease, string Notes, DateTime? Published, string HtmlUrl,
                                 string AssetName, string AssetUrl, long AssetSize, string? AssetSha256, string? SumsUrl);

    public sealed record CheckResult(Release? Available, string Message, bool Current, Exception? Error = null);

    /// <summary>"v1.58.0", "1.58.0", "v1.58.0-preview.2" → 1.58.0 (null when the tag isn't a version).</summary>
    public static Version? TagVersion(string? tag)
    {
        var m = Regex.Match(tag ?? "", @"^v?(\d{1,4})\.(\d{1,4})\.(\d{1,6})(?:[-+].*)?$");
        return m.Success ? new Version(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value)) : null;
    }

    private static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    private static long Long(JsonNode? n) => n is JsonValue v && v.TryGetValue<long>(out var l) ? Math.Max(0, l) : 0;
    /// <summary>A flag that is present but not a plain false (missing = false; "yes", 1 or a broken value count as set: the safe side).</summary>
    private static bool FlagSet(JsonNode? n) => n is not null && !(n is JsonValue v && v.TryGetValue<bool>(out var b) && !b);

    /// <summary>
    /// The releases of a GitHub repository's API answer that this installation can take, newest first. A draft, a tag that isn't a
    /// version, a release without the Windows x64 ZIP, or one whose fields have the wrong types is skipped (never the whole feed).
    /// With <paramref name="repo"/>, the ZIP must be that repository's own release download for the same tag.
    /// </summary>
    public static List<Release> Parse(string json, string? repo = null, string? apiBase = null, List<string>? skipped = null)
    {
        var list = new List<Release>();
        if (JsonNode.Parse(json) is not JsonArray arr) throw new System.Text.Json.JsonException("The feed isn't a list of releases.");
        // release identity: the ZIP (and SHA256SUMS.txt) must be this repository's own release download, for the same tag. On the real
        // API that is https://github.com/<repo>/releases/download/<tag>/…; a test feed serves the same path from its own origin.
        string? dlBase = repo is null ? null
            : string.Equals((apiBase ?? GitHubApi).TrimEnd('/'), GitHubApi, StringComparison.OrdinalIgnoreCase) ? $"https://github.com/{repo}/releases/download/"
            : $"{(apiBase ?? "").TrimEnd('/')}/{repo}/releases/download/";
        bool github = dlBase is not null;
        foreach (var r in arr.OfType<JsonObject>())
        {
            try
            {
                var tag = Str(r["tag_name"]) ?? "";
                if (FlagSet(r["draft"])) { skipped?.Add($"{tag}: draft"); continue; }
                if (TagVersion(tag) is not { } v) { skipped?.Add($"{tag}: not a version"); continue; }
                var assets = (r["assets"] as JsonArray ?? []).OfType<JsonObject>().ToList();
                var want = $"{AssetPrefix}{v.ToString(3)}{AssetSuffix}";
                var zip = assets.FirstOrDefault(a => string.Equals(Str(a["name"]), want, StringComparison.OrdinalIgnoreCase));
                if (zip is null) { skipped?.Add($"{tag}: no {want}"); continue; }
                var url = Str(zip["browser_download_url"]) ?? "";
                if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || !(u.Scheme == Uri.UriSchemeHttps || (u.Scheme == Uri.UriSchemeHttp && u.IsLoopback)))
                { skipped?.Add($"{tag}: download address isn't https"); continue; }
                if (github && !url.StartsWith($"{dlBase}{Uri.EscapeDataString(tag)}/", StringComparison.OrdinalIgnoreCase))
                { skipped?.Add($"{tag}: the ZIP isn't this repository's own release download"); continue; }
                var sums = assets.FirstOrDefault(a => string.Equals(Str(a["name"]), SumsAsset, StringComparison.OrdinalIgnoreCase));
                var sumsUrl = Str(sums?["browser_download_url"]);
                if (sumsUrl is not null && github && !sumsUrl.StartsWith($"{dlBase}{Uri.EscapeDataString(tag)}/", StringComparison.OrdinalIgnoreCase)) sumsUrl = null;
                string? digest = Str(zip["digest"]) is { } d && Regex.IsMatch(d, "^sha256:[0-9a-fA-F]{64}$") ? d[7..].ToLowerInvariant() : null;
                if (digest is null && sumsUrl is null) { skipped?.Add($"{tag}: no SHA-256 for the ZIP"); continue; }
                list.Add(new Release(v, tag, Str(r["name"]) is { Length: > 0 } n ? n.Trim() : tag, FlagSet(r["prerelease"]),
                    Str(r["body"]) ?? "", DateTime.TryParse(Str(r["published_at"]), null, System.Globalization.DateTimeStyles.AdjustToUniversal, out var p) ? p : null,
                    Str(r["html_url"]) ?? "", Str(zip["name"])!, url, Long(zip["size"]), digest, sumsUrl));
            }
            catch (Exception ex) when (ex is InvalidOperationException or FormatException or OverflowException or ArgumentException)
            {
                skipped?.Add($"a release with unreadable fields ({ex.GetType().Name})");
            }
        }
        return list.OrderByDescending(x => x.Version).ThenBy(x => x.Prerelease).ToList();
    }

    /// <summary>The newest release newer than <paramref name="installed"/> (prereleases only on the Preview channel). Never an older build.</summary>
    public static Release? Pick(IEnumerable<Release> releases, Version installed, bool preview) =>
        releases.Where(r => (preview || !r.Prerelease) && r.Version > Normalize(installed)).OrderByDescending(r => r.Version).ThenBy(r => r.Prerelease).FirstOrDefault();

    public static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));

    public static HttpClient Client(HttpMessageHandler? handler = null)
    {
        var http = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("VNLibrary-Updater", "1"));
        http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        http.Timeout = TimeSpan.FromMinutes(10);
        return http;
    }

    public static bool ValidRepo(string? repo) => Regex.IsMatch(repo ?? "", @"^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$");

    /// <summary>Asks the feed. <paramref name="apiBase"/> is https://api.github.com (tests: a local fixture server).</summary>
    public static async Task<CheckResult> CheckAsync(string repo, Version installed, bool preview, string apiBase, HttpMessageHandler? handler, CancellationToken ct)
    {
        if (!ValidRepo(repo)) return new(null, "No update source is set.", false);
        try
        {
            using var http = Client(handler);
            http.Timeout = TimeSpan.FromSeconds(25);
            using var r = await http.GetAsync($"{apiBase.TrimEnd('/')}/repos/{repo}/releases?per_page=30", ct);
            if (r.StatusCode == System.Net.HttpStatusCode.NotFound)
                return new(null, "The update source wasn't found (a private repository's releases can't be read without signing in).", false);
            if ((int)r.StatusCode is 403 or 429) return new(null, "GitHub is limiting requests right now. Try again in a while.", false, new HttpRequestException($"HTTP {(int)r.StatusCode}"));
            if ((int)r.StatusCode >= 500) return new(null, $"GitHub isn't answering right now (HTTP {(int)r.StatusCode}). Try again in a while.", false, new HttpRequestException($"HTTP {(int)r.StatusCode}"));
            r.EnsureSuccessStatusCode();
            var skipped = new List<string>();
            var json = await r.Content.ReadAsStringAsync(ct);
            // v1.59 a renamed account or repository: GitHub answers the old name with a redirect to the repository's id. The release
            // identity then follows the name GitHub gives the releases now (one name, from the releases' own pages).
            string expect = repo;
            if (string.Equals(apiBase.TrimEnd('/'), GitHubApi, StringComparison.OrdinalIgnoreCase)
                && r.RequestMessage?.RequestUri?.AbsolutePath.StartsWith("/repositories/", StringComparison.Ordinal) == true
                && JsonNode.Parse(json) is JsonArray moved)
            {
                var names = moved.OfType<JsonObject>().Select(x => Str(x["html_url"]) is { } h && Regex.Match(h, @"^https://github\.com/([A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+)/releases/tag/") is { Success: true } m ? m.Groups[1].Value : null)
                    .Where(n => n is not null).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (names.Count == 1) { expect = names[0]!; Log.Info($"Updates: github.com/{repo} has moved to github.com/{expect}; releases are checked against the new name"); }
            }
            var all = Parse(json, expect, apiBase, skipped);
            if (skipped.Count > 0) Log.Info($"Updates: skipped in the feed: {string.Join("; ", skipped.Take(8))}");
            var pick = Pick(all, installed, preview);
            if (pick is not null) return new(pick, $"Version {pick.Version.ToString(3)}{(pick.Prerelease ? " (preview)" : "")} is available.", false);
            var skippedPre = all.FirstOrDefault(x => x.Prerelease && x.Version > Normalize(installed));
            return new(null, $"VN Library {Normalize(installed).ToString(3)} is the latest{(skippedPre is not null && !preview ? $" stable version (preview {skippedPre.Version.ToString(3)} is available on the Preview channel)" : "")}.", true);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            return new(null, ct.IsCancellationRequested ? "Check cancelled." : ex is System.Text.Json.JsonException ? "The update source answered with something that isn't a list of releases. Try again later."
                : $"Couldn't reach the update source. Check the internet connection and try again ({ex.Message}).", false, ex);
        }
    }

    /// <summary>Thrown when another update is already being downloaded or installed (another press of Update, another window).</summary>
    public sealed class BusyException(string message) : IOException(message);

    /// <summary>
    /// Downloads the release's asset into <paramref name="stagingRoot"/>\&lt;version&gt;, verifies size and SHA-256 and extracts it.
    /// Returns the folder with VNLibrary.exe. A cancelled or broken download leaves no partial folder behind (the installation is untouched).
    /// <paramref name="installDir"/> (v1.59): the running installation; the staging folder may not be inside it.
    /// </summary>
    public static async Task<string> StageAsync(Release rel, string stagingRoot, HttpMessageHandler? handler, IProgress<double>? progress, CancellationToken ct, string? installDir = null)
    {
        stagingRoot = Path.GetFullPath(stagingRoot);
        if (installDir is not null && IsInside(stagingRoot, installDir))
            throw new InvalidOperationException("The update would be downloaded into the installation itself; choose a data folder outside VN Library's folder.");
        string dir = Path.Combine(stagingRoot, rel.Version.ToString(3)), zip = Path.Combine(stagingRoot, rel.AssetName + ".part"), app = Path.Combine(dir, "app");
        Directory.CreateDirectory(stagingRoot);
        FileStream lockFile;
        try { lockFile = new FileStream(Path.Combine(stagingRoot, "update.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose); }
        catch (IOException) { throw new BusyException("An update is already being downloaded. Wait for it to finish."); }
        using (lockFile)
        try
        {
            using var http = Client(handler);
            string? expected = rel.AssetSha256;
            if (expected is null && rel.SumsUrl is { Length: > 0 } su)
            {
                var sums = await http.GetStringAsync(su, ct);
                expected = Regex.Match(sums, @"(?im)^([0-9a-f]{64})\s+\*?" + Regex.Escape(rel.AssetName) + @"\s*$") is { Success: true } m ? m.Groups[1].Value.ToLowerInvariant() : null;
            }
            if (expected is null) throw new InvalidDataException("The release has no SHA-256 for the download (SHA256SUMS.txt or an asset digest), so it isn't installed.");
            using (var r = await http.GetAsync(rel.AssetUrl, HttpCompletionOption.ResponseHeadersRead, ct))
            {
                if (!r.IsSuccessStatusCode) throw new HttpRequestException($"The download failed (HTTP {(int)r.StatusCode}). Nothing was installed; try again later.");
                long total = r.Content.Headers.ContentLength ?? rel.AssetSize, done = 0;
                await using var src = await r.Content.ReadAsStreamAsync(ct);
                await using var dst = File.Create(zip);
                var buf = new byte[1 << 16];
                int n;
                while ((n = await src.ReadAsync(buf, ct)) > 0)
                {
                    await dst.WriteAsync(buf.AsMemory(0, n), ct);
                    done += n;
                    if (rel.AssetSize > 0 && done > rel.AssetSize) throw new InvalidDataException($"The download is larger than the release says ({rel.AssetSize:N0} bytes). Nothing was installed.");
                    if (total > 0) progress?.Report(Math.Min(1, (double)done / total));
                }
            }
            var len = new FileInfo(zip).Length;
            if (rel.AssetSize > 0 && len != rel.AssetSize) throw new InvalidDataException($"The download is {len:N0} bytes; the release says {rel.AssetSize:N0} (interrupted?). Nothing was installed.");
            string actual;
            await using (var fs = File.OpenRead(zip)) actual = Convert.ToHexStringLower(await SHA256.HashDataAsync(fs, ct));
            if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("The download doesn't match the release's SHA-256 (damaged or changed). Nothing was installed.");
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            ExtractSafely(zip, app);
            // the archive may hold the files at its root or in one folder
            var exe = Directory.GetFiles(app, "VNLibrary.exe", SearchOption.AllDirectories).OrderBy(p => p.Length).FirstOrDefault()
                      ?? throw new InvalidDataException("The download has no VNLibrary.exe.");
            var fv = FileVersionInfo.GetVersionInfo(exe);
            if (TagVersion(fv.ProductVersion?.Split('+')[0]) is { } pv && pv != rel.Version)
                throw new InvalidDataException($"The downloaded VNLibrary.exe is version {pv.ToString(3)}, not {rel.Version.ToString(3)}.");
            File.WriteAllText(Path.Combine(dir, "release.json"), new JsonObject { ["version"] = rel.Version.ToString(3), ["sha256"] = actual, ["tag"] = rel.Tag }.ToJsonString());
            Log.Info($"Update {rel.Version.ToString(3)} staged and verified (SHA-256 {actual[..12]}…, {len:N0} bytes)");
            return Path.GetDirectoryName(exe)!;
        }
        catch
        {
            try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch (IOException) { }
            throw;
        }
        finally
        {
            try { if (File.Exists(zip)) File.Delete(zip); } catch (IOException) { }
        }
    }

    /// <summary>
    /// v1.59 extracts entry by entry: an absolute name, a drive or stream name (':'), "..", or anything that would land outside
    /// <paramref name="dest"/> rejects the whole archive, as do more than 20,000 entries or more than 4 GB unpacked.
    /// </summary>
    public static void ExtractSafely(string zipFile, string dest)
    {
        dest = Path.GetFullPath(dest);
        var root = dest.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        try
        {
            using var z = ZipFile.OpenRead(zipFile);
            if (z.Entries.Count > 20000) throw new InvalidDataException("The download has too many files to be VN Library.");
            long total = 0;
            var plan = new List<(ZipArchiveEntry E, string To)>();
            foreach (var e in z.Entries)
            {
                var name = e.FullName.Replace('\\', '/');
                if (name.Length == 0 || name.StartsWith('/') || name.Contains(':') || name.Split('/').Any(p => p == ".."))
                    throw new InvalidDataException($"The download contains a file path that isn't allowed ({e.FullName}). Nothing was installed.");
                var to = Path.GetFullPath(Path.Combine(dest, name.Replace('/', Path.DirectorySeparatorChar)));
                if (!to.StartsWith(root, StringComparison.OrdinalIgnoreCase) && !string.Equals(to.TrimEnd(Path.DirectorySeparatorChar), dest, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"The download contains a file that would be written outside its folder ({e.FullName}). Nothing was installed.");
                total += Math.Max(0, e.Length);
                if (total > 4L << 30) throw new InvalidDataException("The download unpacks to more than 4 GB; that isn't VN Library.");
                plan.Add((e, to));
            }
            Directory.CreateDirectory(dest);
            foreach (var (e, to) in plan)
            {
                if (e.FullName.EndsWith('/') || e.FullName.EndsWith('\\')) { Directory.CreateDirectory(to); continue; }
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                e.ExtractToFile(to, overwrite: false);
            }
        }
        catch
        {
            try { if (Directory.Exists(dest)) Directory.Delete(dest, true); } catch (IOException) { }
            throw;
        }
    }

    private static bool IsInside(string path, string folder)
    {
        var p = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var f = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return p.StartsWith(f, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// What the installation folder may hold besides the release's own files: program and runtime files of any VN Library version
    /// (dll, exe, json, xml docs, pdb, config, resources…), its folders (runtimes, licenses, a portable "data" profile, satellite
    /// language folders) and shortcuts. Anything else (pictures, documents, archives, other programs' folders) means the folder is
    /// shared, and replacing it as a whole would move those things too.
    /// </summary>
    private static readonly Regex AppLike = new(@"^(VNLibrary\.defaults\.json|data|licenses|runtimes|[a-z]{2}(-[A-Za-z]{2,4})?|.*\.(dll|exe|json|xml|pdb|txt|md|config|ico|winmd|lnk|url))$", RegexOptions.IgnoreCase);

    /// <summary>Top-level files carried from the old installation into the new one when the release doesn't have them.</summary>
    private static bool CarryOver(string rel) =>
        rel.Equals("VNLibrary.defaults.json", StringComparison.OrdinalIgnoreCase)
        || rel.StartsWith("data" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
        || (!rel.Contains(Path.DirectorySeparatorChar) && (rel.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) || rel.EndsWith(".url", StringComparison.OrdinalIgnoreCase)));

    /// <summary>
    /// v1.59 checks that <paramref name="installDir"/> can be replaced as a whole, before anything is downloaded and again before the swap:
    /// it holds VNLibrary.exe, it is a folder of its own (not a drive, the Desktop, Downloads, Documents or the user folder, and nothing in
    /// it that isn't VN Library's), and its parent is writable without administrator rights. Null = fine; else the reason, for the user.
    /// <paramref name="stagedApp"/>: the new release's files (also allowed in the folder).
    /// </summary>
    public static string? Preflight(string installDir, string? stagedApp = null)
    {
        try
        {
            var full = Path.GetFullPath(installDir.Length > 0 ? installDir : ".");
            var parent = Path.GetDirectoryName(full);
            installDir = parent is null ? full : full.TrimEnd('\\', '/');
            if (parent is null) return $"VN Library is at the top of a drive ({installDir}). Put its files in a folder of their own, for example C:\\Games\\VN Library, and update from there.";
            if (!File.Exists(Path.Combine(installDir, "VNLibrary.exe"))) return $"{installDir} doesn't look like a VN Library installation (no VNLibrary.exe).";
            var special = new[] { Environment.SpecialFolder.Desktop, Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.UserProfile,
                                  Environment.SpecialFolder.Windows, Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 }
                .Select(Environment.GetFolderPath).Where(p => p.Length > 0).Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"));
            if (special.Any(s => string.Equals(Path.GetFullPath(s).TrimEnd('\\'), installDir, StringComparison.OrdinalIgnoreCase)))
                return $"VN Library's files are directly in {installDir}. Move them into a folder of their own (for example {Path.Combine(installDir, "VN Library")}) and update from there.";
            var own = stagedApp is null ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                : Directory.EnumerateFileSystemEntries(stagedApp).Select(Path.GetFileName).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
            var foreign = Directory.EnumerateFileSystemEntries(installDir).Select(Path.GetFileName).OfType<string>()
                .Where(n => !own.Contains(n) && !AppLike.IsMatch(n)).Take(4).ToList();
            if (foreign.Count > 0)
                return $"VN Library's folder also holds other things ({string.Join(", ", foreign.Take(3))}{(foreign.Count > 3 ? ", …" : "")}), so it can't be replaced safely. Move VN Library's files into a folder of their own and update from there.";
            var probe = Path.Combine(parent, $".vnl-update-check-{Guid.NewGuid():N}");
            try { Directory.CreateDirectory(probe); Directory.Delete(probe); }
            catch (UnauthorizedAccessException)
            {
                return $"Windows doesn't let VN Library change {parent} without administrator rights. Move the VN Library folder somewhere of your own (for example C:\\Games\\VN Library), start it from there and update again.";
            }
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return $"The installation folder couldn't be checked ({ex.Message}).";
        }
    }

    /// <summary>
    /// The installation swap, run by the NEW version from its staging folder after the old one exited: the installation folder becomes
    /// "&lt;folder&gt;.previous", the staged files become the installation, and files the old installation had that the release doesn't
    /// (VNLibrary.defaults.json, a portable profile) are carried over. Any failure puts the previous folder back. Profile data lives in
    /// %LOCALAPPDATA%\VNLibrary (library, settings, art, the phone pairing key) and is never touched.
    /// </summary>
    public static void Apply(string stagedApp, string installDir)
    {
        installDir = Path.GetFullPath(installDir.TrimEnd('\\', '/'));
        var prev = installDir + ".previous";
        var incoming = installDir + ".incoming";
        if (!File.Exists(Path.Combine(stagedApp, "VNLibrary.exe"))) throw new InvalidDataException("The staged update has no VNLibrary.exe.");
        if (IsInside(stagedApp, installDir)) throw new InvalidOperationException("The staged update is inside the installation.");
        if (Directory.Exists(incoming)) Directory.Delete(incoming, true);
        CopyTree(stagedApp, incoming, overwrite: true);
        // what the old installation had that the release doesn't ship (never the old program files)
        foreach (var f in Directory.EnumerateFiles(installDir, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(installDir, f);
            var to = Path.Combine(incoming, rel);
            if (!File.Exists(to) && CarryOver(rel))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Copy(f, to);
            }
        }
        if (Directory.Exists(prev)) Directory.Delete(prev, true);
        try { Directory.Move(installDir, prev); } // fails (nothing changed) when a file in the installation is still open
        catch { TryDelete(incoming); throw; }
        try
        {
            Directory.Move(incoming, installDir);
        }
        catch
        {
            if (!Directory.Exists(installDir)) Directory.Move(prev, installDir); // the previous version comes back
            TryDelete(incoming);
            throw;
        }
        Log.Info($"Update applied to {installDir} (previous version kept in {Path.GetFileName(prev)})");
    }

    /// <summary>
    /// v1.59 puts "&lt;folder&gt;.previous" back as the installation (the new version didn't start). The failed copy is kept as
    /// "&lt;folder&gt;.failed" for inspection (replaced by the next failure). False when there is no previous version to restore.
    /// </summary>
    public static bool RollBack(string installDir)
    {
        installDir = Path.GetFullPath(installDir.TrimEnd('\\', '/'));
        var prev = installDir + ".previous";
        var failed = installDir + ".failed";
        if (!File.Exists(Path.Combine(prev, "VNLibrary.exe"))) return false;
        if (Directory.Exists(failed)) Directory.Delete(failed, true);
        if (Directory.Exists(installDir)) Directory.Move(installDir, failed);
        Directory.Move(prev, installDir);
        Log.Info($"Update rolled back: {installDir} is the previous version again (the failed one is in {Path.GetFileName(failed)})");
        return true;
    }

    /// <summary>v1.59 the name of the system-wide lock held while one installation is being replaced.</summary>
    public static string MutexName(string installDir) =>
        "Local\\VNLibrary-Update-" + Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Path.GetFullPath(installDir.TrimEnd('\\', '/')).ToUpperInvariant())))[..24];

    private static void TryDelete(string dir) { try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } }

    public static void CopyTree(string from, string to, bool overwrite)
    {
        Directory.CreateDirectory(to);
        foreach (var d in Directory.EnumerateDirectories(from, "*", SearchOption.AllDirectories)) Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, d)));
        foreach (var f in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories)) File.Copy(f, Path.Combine(to, Path.GetRelativePath(from, f)), overwrite);
    }
}
