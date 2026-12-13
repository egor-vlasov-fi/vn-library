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
/// </summary>
public static class Updater
{
    public const string AssetPrefix = "VNLibrary-win-x64-", AssetSuffix = ".zip", SumsAsset = "SHA256SUMS.txt";

    public sealed record Release(Version Version, string Tag, string Name, bool Prerelease, string Notes, DateTime? Published, string HtmlUrl,
                                 string AssetName, string AssetUrl, long AssetSize, string? AssetSha256, string? SumsUrl);

    public sealed record CheckResult(Release? Available, string Message, bool Current, Exception? Error = null);

    /// <summary>"v1.58.0", "1.58.0", "v1.58.0-preview.2" → 1.58.0 (null when the tag isn't a version).</summary>
    public static Version? TagVersion(string? tag)
    {
        var m = Regex.Match(tag ?? "", @"^v?(\d+)\.(\d+)\.(\d+)(?:[-+].*)?$");
        return m.Success ? new Version(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value)) : null;
    }

    /// <summary>The releases of a GitHub repository's API answer that this installation can take, newest first.</summary>
    public static List<Release> Parse(string json)
    {
        var list = new List<Release>();
        if (JsonNode.Parse(json) is not JsonArray arr) return list;
        foreach (var r in arr.OfType<JsonObject>())
        {
            if (r["draft"]?.GetValue<bool>() == true) continue;
            var tag = r["tag_name"]?.GetValue<string>() ?? "";
            if (TagVersion(tag) is not { } v) continue;
            var assets = (r["assets"] as JsonArray ?? []).OfType<JsonObject>().ToList();
            var zip = assets.FirstOrDefault(a => string.Equals(a["name"]?.GetValue<string>(), $"{AssetPrefix}{v.ToString(3)}{AssetSuffix}", StringComparison.OrdinalIgnoreCase));
            if (zip is null) continue;
            var sums = assets.FirstOrDefault(a => string.Equals(a["name"]?.GetValue<string>(), SumsAsset, StringComparison.OrdinalIgnoreCase));
            string? digest = zip["digest"]?.GetValue<string>() is { } d && d.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ? d[7..].ToLowerInvariant() : null;
            list.Add(new Release(v, tag, r["name"]?.GetValue<string>() is { Length: > 0 } n ? n : tag, r["prerelease"]?.GetValue<bool>() == true,
                r["body"]?.GetValue<string>() ?? "", DateTime.TryParse(r["published_at"]?.GetValue<string>(), null, System.Globalization.DateTimeStyles.AdjustToUniversal, out var p) ? p : null,
                r["html_url"]?.GetValue<string>() ?? "", zip["name"]!.GetValue<string>(), zip["browser_download_url"]?.GetValue<string>() ?? "",
                zip["size"]?.GetValue<long>() ?? 0, digest, sums?["browser_download_url"]?.GetValue<string>()));
        }
        return list.OrderByDescending(x => x.Version).ThenBy(x => x.Prerelease).ToList();
    }

    /// <summary>The newest release newer than <paramref name="installed"/> (prereleases only on the Preview channel).</summary>
    public static Release? Pick(IEnumerable<Release> releases, Version installed, bool preview) =>
        releases.Where(r => (preview || !r.Prerelease) && r.Version > Normalize(installed)).OrderByDescending(r => r.Version).ThenBy(r => r.Prerelease).FirstOrDefault();

    private static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));

    public static HttpClient Client(HttpMessageHandler? handler = null)
    {
        var http = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("VNLibrary-Updater", "1"));
        http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        http.Timeout = TimeSpan.FromMinutes(10);
        return http;
    }

    /// <summary>Asks the feed. <paramref name="apiBase"/> is https://api.github.com (tests: a local fixture server).</summary>
    public static async Task<CheckResult> CheckAsync(string repo, Version installed, bool preview, string apiBase, HttpMessageHandler? handler, CancellationToken ct)
    {
        if (!Regex.IsMatch(repo ?? "", @"^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$")) return new(null, "No update source is set.", false);
        try
        {
            using var http = Client(handler);
            http.Timeout = TimeSpan.FromSeconds(25);
            using var r = await http.GetAsync($"{apiBase.TrimEnd('/')}/repos/{repo}/releases?per_page=30", ct);
            if (r.StatusCode == System.Net.HttpStatusCode.NotFound)
                return new(null, "The update source wasn't found (a private repository's releases can't be read without signing in).", false);
            if ((int)r.StatusCode is 403 or 429) return new(null, "GitHub is limiting requests right now. Try again in a while.", false);
            r.EnsureSuccessStatusCode();
            var all = Parse(await r.Content.ReadAsStringAsync(ct));
            var pick = Pick(all, installed, preview);
            if (pick is not null) return new(pick, $"Version {pick.Version.ToString(3)}{(pick.Prerelease ? " (preview)" : "")} is available.", false);
            var skipped = all.FirstOrDefault(x => x.Prerelease && x.Version > Normalize(installed));
            return new(null, $"VN Library {Normalize(installed).ToString(3)} is the latest{(skipped is not null && !preview ? $" stable version (preview {skipped.Version.ToString(3)} is available on the Preview channel)" : "")}.", true);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            return new(null, ct.IsCancellationRequested ? "Check cancelled." : $"Couldn't check for updates ({ex.Message}).", false, ex);
        }
    }

    /// <summary>
    /// Downloads the release's asset into <paramref name="stagingRoot"/>\&lt;version&gt;, verifies size and SHA-256 and extracts it.
    /// Returns the folder with VNLibrary.exe. A cancelled or broken download leaves no partial folder behind (the installation is untouched).
    /// </summary>
    public static async Task<string> StageAsync(Release rel, string stagingRoot, HttpMessageHandler? handler, IProgress<double>? progress, CancellationToken ct)
    {
        string dir = Path.Combine(stagingRoot, rel.Version.ToString(3)), zip = Path.Combine(stagingRoot, rel.AssetName + ".part"), app = Path.Combine(dir, "app");
        Directory.CreateDirectory(stagingRoot);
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
                r.EnsureSuccessStatusCode();
                long total = r.Content.Headers.ContentLength ?? rel.AssetSize, done = 0;
                await using var src = await r.Content.ReadAsStreamAsync(ct);
                await using var dst = File.Create(zip);
                var buf = new byte[1 << 16];
                int n;
                while ((n = await src.ReadAsync(buf, ct)) > 0)
                {
                    await dst.WriteAsync(buf.AsMemory(0, n), ct);
                    done += n;
                    if (total > 0) progress?.Report(Math.Min(1, (double)done / total));
                }
            }
            var len = new FileInfo(zip).Length;
            if (rel.AssetSize > 0 && len != rel.AssetSize) throw new InvalidDataException($"The download is {len:N0} bytes; the release says {rel.AssetSize:N0}.");
            string actual;
            await using (var fs = File.OpenRead(zip)) actual = Convert.ToHexStringLower(await SHA256.HashDataAsync(fs, ct));
            if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("The download doesn't match the release's SHA-256 (damaged or changed). Nothing was installed.");
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            ZipFile.ExtractToDirectory(zip, app);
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
        if (Directory.Exists(incoming)) Directory.Delete(incoming, true);
        CopyTree(stagedApp, incoming, overwrite: true);
        // what the old installation had that the release doesn't ship (never the old program files)
        foreach (var f in Directory.EnumerateFiles(installDir, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(installDir, f);
            var to = Path.Combine(incoming, rel);
            if (!File.Exists(to) && (rel.Equals("VNLibrary.defaults.json", StringComparison.OrdinalIgnoreCase) || rel.StartsWith("data" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Copy(f, to);
            }
        }
        if (Directory.Exists(prev)) Directory.Delete(prev, true);
        Directory.Move(installDir, prev); // fails (nothing changed) when a file in the installation is still open
        try
        {
            Directory.Move(incoming, installDir);
        }
        catch
        {
            if (!Directory.Exists(installDir)) Directory.Move(prev, installDir); // the previous version comes back
            throw;
        }
        Log.Info($"Update applied to {installDir} (previous version kept in {Path.GetFileName(prev)})");
    }

    public static void CopyTree(string from, string to, bool overwrite)
    {
        Directory.CreateDirectory(to);
        foreach (var d in Directory.EnumerateDirectories(from, "*", SearchOption.AllDirectories)) Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, d)));
        foreach (var f in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories)) File.Copy(f, Path.Combine(to, Path.GetRelativePath(from, f)), overwrite);
    }
}
