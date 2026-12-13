using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using VNLibrary.Core.Updates;

namespace VNLibrary.Tests;

/// <summary>v1.57 updates from GitHub Releases: the feed, the verified download into a staging folder, and the installation swap.</summary>
public class V157UpdaterTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "vnl-upd-" + Guid.NewGuid().ToString("N")[..8]);
    public V157UpdaterTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private static JsonObject Rel(string tag, bool pre = false, bool draft = false, string? digest = null, bool sums = true, long size = 0) => new()
    {
        ["tag_name"] = tag, ["name"] = $"VN Library {tag}", ["prerelease"] = pre, ["draft"] = draft, ["body"] = $"Notes for {tag}",
        ["published_at"] = "2026-12-13T00:00:00Z", ["html_url"] = $"https://github.com/o/r/releases/tag/{tag}",
        ["assets"] = new JsonArray(new JsonObject[]
        {
            new() { ["name"] = $"VNLibrary-win-x64-{tag.TrimStart('v').Split('-')[0]}.zip", ["size"] = size, ["browser_download_url"] = $"https://api.example/o/r/releases/download/{tag}/VNLibrary-win-x64-{tag.TrimStart('v').Split('-')[0]}.zip", ["digest"] = digest },
            new() { ["name"] = "notes.txt", ["browser_download_url"] = "https://dl.example/notes.txt" },
        }.Concat(sums ? [new JsonObject { ["name"] = "SHA256SUMS.txt", ["browser_download_url"] = $"https://api.example/o/r/releases/download/{tag}/SHA256SUMS.txt" }] : []).ToArray<JsonNode?>()),
    };

    [Fact]
    public void Feed_picks_the_newest_stable_release_unless_preview_is_chosen()
    {
        var json = new JsonArray(Rel("v1.58.0-preview.1", pre: true), Rel("v1.57.2"), Rel("v1.57.1"), Rel("v1.59.0", draft: true), Rel("nightly")).ToJsonString();
        var all = Updater.Parse(json);
        Assert.Equal(["1.58.0", "1.57.2", "1.57.1"], all.Select(r => r.Version.ToString(3)));
        Assert.Equal("1.57.2", Updater.Pick(all, new Version(1, 57, 0, 0), preview: false)!.Version.ToString(3));
        Assert.Equal("1.58.0", Updater.Pick(all, new Version(1, 57, 0, 0), preview: true)!.Version.ToString(3));
        Assert.Null(Updater.Pick(all, new Version(1, 57, 2), preview: false)); // already current
        Assert.Null(Updater.Pick(all, new Version(1, 60, 0), preview: true));
    }

    [Fact]
    public void A_release_without_the_windows_asset_is_ignored()
    {
        var r = Rel("v1.58.0"); ((JsonArray)r["assets"]!).RemoveAt(0);
        Assert.Empty(Updater.Parse(new JsonArray(r).ToJsonString()));
    }

    private sealed class Server : HttpMessageHandler
    {
        public readonly Dictionary<string, (HttpStatusCode Code, byte[] Body)> Routes = new();
        public Func<string, Task>? Delay;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var u = request.RequestUri!.ToString();
            if (Delay is not null) await Delay(u);
            ct.ThrowIfCancellationRequested();
            var (code, body) = Routes.TryGetValue(u, out var r) ? r : (HttpStatusCode.NotFound, Encoding.UTF8.GetBytes("{}"));
            return new HttpResponseMessage(code) { Content = new ByteArrayContent(body) };
        }
    }

    private byte[] Zip(Dictionary<string, string> files)
    {
        using var ms = new MemoryStream();
        using (var z = new ZipArchive(ms, ZipArchiveMode.Create, true))
            foreach (var (name, text) in files) { using var w = new StreamWriter(z.CreateEntry(name).Open()); w.Write(text); }
        return ms.ToArray();
    }

    private static string Sha(byte[] b) => Convert.ToHexStringLower(SHA256.HashData(b));

    [Fact]
    public async Task Check_reports_available_current_and_missing_feeds()
    {
        var s = new Server();
        s.Routes["https://api.example/repos/o/r/releases?per_page=30"] = (HttpStatusCode.OK, Encoding.UTF8.GetBytes(new JsonArray(Rel("v1.58.0-preview.1", pre: true), Rel("v1.57.1")).ToJsonString()));
        var a = await Updater.CheckAsync("o/r", new Version(1, 57, 0), false, "https://api.example", s, CancellationToken.None);
        Assert.Equal("1.57.1", a.Available!.Version.ToString(3));
        var c = await Updater.CheckAsync("o/r", new Version(1, 57, 1), false, "https://api.example", s, CancellationToken.None);
        Assert.True(c.Current); Assert.Null(c.Available);
        Assert.Contains("Preview channel", c.Message);
        var p = await Updater.CheckAsync("o/r", new Version(1, 57, 1), true, "https://api.example", s, CancellationToken.None);
        Assert.True(p.Available!.Prerelease);
        var missing = await Updater.CheckAsync("o/private", new Version(1, 57, 0), false, "https://api.example", s, CancellationToken.None);
        Assert.Null(missing.Available); Assert.Contains("private repository", missing.Message);
        Assert.Contains("No update source", (await Updater.CheckAsync("", new Version(1, 0, 0), false, "https://api.example", s, CancellationToken.None)).Message);
    }

    private (Server S, Updater.Release R, byte[] Zip) Release(string? badSum = null, bool sums = true, bool digest = false, long? size = null)
    {
        var zip = Zip(new() { ["VNLibrary.exe"] = "fake exe", ["SDL3.dll"] = "dll" });
        var s = new Server();
        var parsed = Updater.Parse(new JsonArray(Rel("v1.58.0", sums: sums, digest: digest ? "sha256:" + Sha(zip) : null, size: size ?? zip.Length)).ToJsonString());
        if (!sums && !digest) Assert.Empty(parsed); // v1.59: a release without any SHA-256 isn't even offered
        var rel = parsed.Count > 0 ? parsed[0]
            : new Updater.Release(new Version(1, 58, 0), "v1.58.0", "x", false, "", null, "", "VNLibrary-win-x64-1.58.0.zip", "https://dl.example/v1.58.0.zip", zip.Length, null, null);
        s.Routes[rel.AssetUrl] = (HttpStatusCode.OK, zip);
        s.Routes["https://api.example/o/r/releases/download/v1.58.0/SHA256SUMS.txt"] = (HttpStatusCode.OK, Encoding.UTF8.GetBytes($"{badSum ?? Sha(zip)}  VNLibrary-win-x64-1.58.0.zip\n0000  other.zip\n"));
        return (s, rel, zip);
    }

    [Fact]
    public async Task Stage_verifies_and_extracts_outside_the_installation()
    {
        var (s, rel, _) = Release();
        var staged = await Updater.StageAsync(rel, Path.Combine(_dir, "updates"), s, null, CancellationToken.None);
        Assert.True(File.Exists(Path.Combine(staged, "VNLibrary.exe")));
        Assert.StartsWith(Path.Combine(_dir, "updates", "1.58.0"), staged);
        Assert.False(File.Exists(Path.Combine(_dir, "updates", rel.AssetName + ".part")));
        var (s2, rel2, _) = Release(sums: false, digest: true); // GitHub's own asset digest is enough
        Assert.True(File.Exists(Path.Combine(await Updater.StageAsync(rel2, Path.Combine(_dir, "u2"), s2, null, CancellationToken.None), "VNLibrary.exe")));
    }

    [Theory]
    [InlineData("hash")]
    [InlineData("size")]
    [InlineData("nohash")]
    [InlineData("broken")]
    public async Task A_bad_download_installs_nothing_and_leaves_nothing(string what)
    {
        var (s, rel, zip) = what switch
        {
            "hash" => Release(badSum: new string('a', 64)),
            "size" => Release(size: 123),
            "nohash" => Release(sums: false),
            _ => Release(),
        };
        if (what == "broken") s.Routes[rel.AssetUrl] = (HttpStatusCode.InternalServerError, []);
        var root = Path.Combine(_dir, "updates");
        await Assert.ThrowsAnyAsync<Exception>(() => Updater.StageAsync(rel, root, s, null, CancellationToken.None));
        Assert.False(Directory.Exists(Path.Combine(root, "1.58.0")));
        Assert.Empty(Directory.GetFiles(root));
    }

    [Fact]
    public async Task A_cancelled_download_leaves_nothing()
    {
        var (s, rel, _) = Release();
        using var cts = new CancellationTokenSource();
        s.Delay = u => { if (u == rel.AssetUrl) cts.Cancel(); return Task.CompletedTask; };
        var root = Path.Combine(_dir, "updates");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Updater.StageAsync(rel, root, s, null, cts.Token));
        Assert.False(Directory.Exists(Path.Combine(root, "1.58.0")));
        Assert.Empty(Directory.GetFiles(root));
    }

    private string Install(string version)
    {
        var d = Path.Combine(_dir, "VNLibrary-win-x64");
        Directory.CreateDirectory(d);
        File.WriteAllText(Path.Combine(d, "VNLibrary.exe"), version);
        File.WriteAllText(Path.Combine(d, "old-only.dll"), "old");
        File.WriteAllText(Path.Combine(d, "VNLibrary.defaults.json"), """{"updateRepo":"o/r"}""");
        return d;
    }

    private string Staged()
    {
        var d = Path.Combine(_dir, "staged");
        Directory.CreateDirectory(d);
        File.WriteAllText(Path.Combine(d, "VNLibrary.exe"), "new");
        File.WriteAllText(Path.Combine(d, "SDL3.dll"), "new dll");
        return d;
    }

    [Fact]
    public void Apply_swaps_the_installation_and_keeps_the_previous_version()
    {
        var install = Install("old");
        Updater.Apply(Staged(), install);
        Assert.Equal("new", File.ReadAllText(Path.Combine(install, "VNLibrary.exe")));
        Assert.False(File.Exists(Path.Combine(install, "old-only.dll"))); // the old program files don't linger
        Assert.Equal("""{"updateRepo":"o/r"}""", File.ReadAllText(Path.Combine(install, "VNLibrary.defaults.json"))); // carried over
        Assert.Equal("old", File.ReadAllText(Path.Combine(install + ".previous", "VNLibrary.exe")));
    }

    [Fact]
    public void Apply_fails_cleanly_when_the_installation_is_in_use()
    {
        var install = Install("old");
        using (File.Open(Path.Combine(install, "old-only.dll"), FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.ThrowsAny<Exception>(() => Updater.Apply(Staged(), install));
        Assert.Equal("old", File.ReadAllText(Path.Combine(install, "VNLibrary.exe"))); // still runnable, unchanged
        Assert.True(File.Exists(Path.Combine(install, "old-only.dll")));
    }
}
