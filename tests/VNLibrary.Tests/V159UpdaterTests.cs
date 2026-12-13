using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using VNLibrary.Core.Updates;

namespace VNLibrary.Tests;

/// <summary>v1.59 updater hardening: malformed feeds, release identity, safe extraction, one update at a time, folder checks, rollback.</summary>
public class V159UpdaterTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "vnl-upd159-" + Guid.NewGuid().ToString("N")[..8]);
    public V159UpdaterTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private static JsonObject Rel(string tag, string repo = "egor-vlasov-fi/vn-library", string? url = null, bool pre = false, string? digest = "sha256:" + "ab12", bool sums = true) => new()
    {
        ["tag_name"] = tag, ["name"] = $"VN Library {tag}", ["prerelease"] = pre, ["draft"] = false, ["body"] = "notes",
        ["assets"] = new JsonArray(new JsonObject[]
        {
            new() { ["name"] = $"VNLibrary-win-x64-{tag.TrimStart('v').Split('-')[0]}.zip", ["size"] = 10,
                    ["browser_download_url"] = url ?? $"https://github.com/{repo}/releases/download/{tag}/VNLibrary-win-x64-{tag.TrimStart('v').Split('-')[0]}.zip",
                    ["digest"] = digest },
        }.Concat(sums ? [new JsonObject { ["name"] = "SHA256SUMS.txt", ["browser_download_url"] = $"https://github.com/{repo}/releases/download/{tag}/SHA256SUMS.txt" }] : []).ToArray<JsonNode?>()),
    };

    [Fact]
    public void Malformed_releases_are_skipped_one_by_one()
    {
        var broken = Rel("v1.60.0"); broken["assets"]![0]!["size"] = "huge"; // wrong type: size ignored, release still usable
        var badDraft = Rel("v1.61.0"); badDraft["draft"] = "yes";           // not a plain false: treated as a draft
        var badPre = Rel("v1.62.0"); badPre["prerelease"] = 1;             // not a plain false: treated as a preview (never offered on Stable)
        var noName = Rel("v1.63.0"); noName["assets"]![0]!["name"] = 42;
        var json = new JsonArray(broken, badDraft, badPre, noName, JsonValue.Create("junk"), Rel("v1.59.0")).ToJsonString();
        var skipped = new List<string>();
        var all = Updater.Parse(json, "egor-vlasov-fi/vn-library", Updater.GitHubApi, skipped);
        Assert.Equal(["1.62.0", "1.60.0", "1.59.0"], all.Select(r => r.Version.ToString(3)));
        Assert.True(all[0].Prerelease);
        Assert.Equal(0, all[1].AssetSize);
        Assert.Equal("1.60.0", Updater.Pick(all, new Version(1, 58, 1), preview: false)!.Version.ToString(3));
        Assert.Contains(skipped, s => s.StartsWith("v1.61.0: draft"));
        Assert.Throws<System.Text.Json.JsonException>(() => Updater.Parse("""{"message":"Bad credentials"}"""));
    }

    [Fact]
    public void On_github_the_zip_must_be_this_repositorys_own_release_download()
    {
        var json = new JsonArray(
            Rel("v1.60.0", url: "https://evil.example/VNLibrary-win-x64-1.60.0.zip"),
            Rel("v1.61.0", url: "https://github.com/someone-else/vn-library/releases/download/v1.61.0/VNLibrary-win-x64-1.61.0.zip"),
            Rel("v1.62.0", url: "https://github.com/egor-vlasov-fi/vn-library/releases/download/v1.99.0/VNLibrary-win-x64-1.62.0.zip"),
            Rel("v1.63.0", url: "http://github.com/egor-vlasov-fi/vn-library/releases/download/v1.63.0/VNLibrary-win-x64-1.63.0.zip"),
            Rel("v1.64.0", digest: null, sums: false),
            Rel("v1.59.0")).ToJsonString();
        var skipped = new List<string>();
        var all = Updater.Parse(json, "egor-vlasov-fi/vn-library", Updater.GitHubApi, skipped);
        Assert.Equal(["1.59.0"], all.Select(r => r.Version.ToString(3)));
        Assert.Equal(5, skipped.Count);
        // the auto-generated source archive is never an update
        var src = Rel("v1.65.0"); ((JsonArray)src["assets"]!).Clear();
        Assert.Empty(Updater.Parse(new JsonArray(src).ToJsonString(), "egor-vlasov-fi/vn-library", Updater.GitHubApi));
    }

    [Fact]
    public void Pick_never_offers_an_older_or_equal_build()
    {
        var all = Updater.Parse(new JsonArray(Rel("v1.58.1"), Rel("v1.57.0"), Rel("v1.59.0", pre: true)).ToJsonString());
        Assert.Null(Updater.Pick(all, new Version(1, 59, 0), preview: true));
        Assert.Null(Updater.Pick(all, new Version(1, 58, 1), preview: false)); // the preview isn't offered on Stable
        Assert.Equal("1.59.0", Updater.Pick(all, new Version(1, 58, 1), preview: true)!.Version.ToString(3));
    }

    private static byte[] Zip(params string[] names)
    {
        using var ms = new MemoryStream();
        using (var z = new ZipArchive(ms, ZipArchiveMode.Create, true))
            foreach (var n in names) { using var w = new StreamWriter(z.CreateEntry(n).Open()); w.Write("x"); }
        return ms.ToArray();
    }

    [Theory]
    [InlineData("../evil.dll")]
    [InlineData("app/../../evil.dll")]
    [InlineData("C:/Windows/evil.dll")]
    [InlineData("/abs/evil.dll")]
    [InlineData("VNLibrary.exe:stream")]
    public void An_archive_path_that_escapes_the_staging_folder_rejects_the_package(string bad)
    {
        var zip = Path.Combine(_dir, "p.zip");
        File.WriteAllBytes(zip, Zip("VNLibrary.exe", bad));
        var dest = Path.Combine(_dir, "stage", "app");
        Assert.Throws<InvalidDataException>(() => Updater.ExtractSafely(zip, dest));
        Assert.False(Directory.Exists(dest));
        Assert.False(File.Exists(Path.Combine(_dir, "evil.dll")));
        Assert.False(File.Exists(Path.Combine(_dir, "stage", "evil.dll")));
    }

    [Fact]
    public void A_normal_archive_extracts_with_folders()
    {
        var zip = Path.Combine(_dir, "ok.zip");
        File.WriteAllBytes(zip, Zip("VNLibrary.exe", "runtimes/win-x64/native/a.dll", "licenses/SDL3-LICENSE.txt"));
        Updater.ExtractSafely(zip, Path.Combine(_dir, "ok"));
        Assert.True(File.Exists(Path.Combine(_dir, "ok", "runtimes", "win-x64", "native", "a.dll")));
    }

    private sealed class Slow : HttpMessageHandler
    {
        public readonly TaskCompletionSource Gate = new();
        public byte[] Body = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.RequestUri!.ToString().EndsWith(".zip")) await Gate.Task.WaitAsync(ct);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Body) };
        }
    }

    [Fact]
    public async Task A_second_update_while_one_is_downloading_is_refused()
    {
        var zip = Zip("VNLibrary.exe");
        var rel = new Updater.Release(new Version(1, 60, 0), "v1.60.0", "x", false, "", null, "", "VNLibrary-win-x64-1.60.0.zip",
                                      "https://dl.example/VNLibrary-win-x64-1.60.0.zip", zip.Length, Convert.ToHexStringLower(SHA256.HashData(zip)), null);
        var h = new Slow { Body = zip };
        var root = Path.Combine(_dir, "updates");
        var first = Updater.StageAsync(rel, root, h, null, CancellationToken.None);
        await Task.Delay(200);
        await Assert.ThrowsAsync<Updater.BusyException>(() => Updater.StageAsync(rel, root, h, null, CancellationToken.None));
        h.Gate.SetResult();
        Assert.True(File.Exists(Path.Combine(await first, "VNLibrary.exe")));
        Assert.False(File.Exists(Path.Combine(root, "update.lock"))); // released
    }

    [Fact]
    public async Task Staging_inside_the_installation_is_refused()
    {
        var install = Path.Combine(_dir, "VN Library");
        Directory.CreateDirectory(install);
        var rel = new Updater.Release(new Version(1, 60, 0), "v1.60.0", "x", false, "", null, "", "a.zip", "https://dl.example/a.zip", 1, new string('0', 64), null);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Updater.StageAsync(rel, Path.Combine(install, "updates"), null, null, CancellationToken.None, install));
    }

    private string Install(params string[] extra)
    {
        var d = Path.Combine(_dir, "games", "VN Library");
        Directory.CreateDirectory(d);
        File.WriteAllText(Path.Combine(d, "VNLibrary.exe"), "old");
        File.WriteAllText(Path.Combine(d, "VNLibrary.dll"), "old");
        Directory.CreateDirectory(Path.Combine(d, "runtimes"));
        foreach (var e in extra) File.WriteAllText(Path.Combine(d, e), "user file");
        return d;
    }

    [Fact]
    public void Preflight_accepts_a_folder_of_its_own_and_refuses_shared_ones()
    {
        Assert.Null(Updater.Preflight(Install()));
        Assert.Null(Updater.Preflight(Install("VNLibrary.defaults.json", "START-HERE.txt")));
        // the release's own doc files (WebView2 ships *.xml), a shortcut, a satellite language folder: still VN Library's own
        Assert.Null(Updater.Preflight(Install("Microsoft.Web.WebView2.Core.xml", "VN Library.lnk")));
        Directory.CreateDirectory(Path.Combine(_dir, "games", "VN Library", "de"));
        Assert.Null(Updater.Preflight(Path.Combine(_dir, "games", "VN Library")));
        Directory.CreateDirectory(Path.Combine(_dir, "games", "VN Library", "My Saves"));
        Assert.Contains("My Saves", Updater.Preflight(Path.Combine(_dir, "games", "VN Library"))!);
        Directory.Delete(Path.Combine(_dir, "games", "VN Library", "My Saves"));
        var shared = Updater.Preflight(Install("holiday.jpg", "taxes.xlsx"));
        Assert.NotNull(shared); Assert.Contains("holiday.jpg", shared);
        Assert.Contains("top of a drive", Updater.Preflight(Path.GetPathRoot(_dir)!)!);
        Assert.Contains("doesn't look like", Updater.Preflight(Path.Combine(_dir, "nothing-here"))!);
        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        if (File.Exists(Path.Combine(desktop, "VNLibrary.exe")) is false && Directory.Exists(desktop))
            Assert.NotNull(Updater.Preflight(desktop)); // never "replace" the Desktop
    }

    [Fact]
    public void RollBack_puts_the_previous_version_back_and_keeps_the_failed_one()
    {
        var install = Install();
        var staged = Path.Combine(_dir, "staged");
        Directory.CreateDirectory(staged);
        File.WriteAllText(Path.Combine(staged, "VNLibrary.exe"), "new");
        Updater.Apply(staged, install);
        Assert.Equal("new", File.ReadAllText(Path.Combine(install, "VNLibrary.exe")));
        Assert.True(Updater.RollBack(install));
        Assert.Equal("old", File.ReadAllText(Path.Combine(install, "VNLibrary.exe")));
        Assert.Equal("new", File.ReadAllText(Path.Combine(install + ".failed", "VNLibrary.exe")));
        Assert.False(Directory.Exists(install + ".previous"));
        Assert.False(Updater.RollBack(install)); // nothing more to restore
    }

    [Fact]
    public void A_locked_installation_leaves_no_incoming_folder()
    {
        var install = Install();
        var staged = Path.Combine(_dir, "staged2");
        Directory.CreateDirectory(staged);
        File.WriteAllText(Path.Combine(staged, "VNLibrary.exe"), "new");
        using (File.Open(Path.Combine(install, "VNLibrary.dll"), FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.ThrowsAny<IOException>(() => Updater.Apply(staged, install));
        Assert.Equal("old", File.ReadAllText(Path.Combine(install, "VNLibrary.exe")));
        Assert.False(Directory.Exists(install + ".incoming"));
    }

    /// <summary>GitHub answers a renamed account's old path with a redirect to the repository id (HttpClient follows it).</summary>
    private sealed class Moved(string json) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var landed = new HttpRequestMessage(HttpMethod.Get, "https://api.github.com/repositories/1482731363/releases?per_page=30");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json), RequestMessage = landed });
        }
    }

    [Fact]
    public async Task A_renamed_repository_is_followed_but_only_to_one_new_name()
    {
        static JsonObject R(string owner, string tag) => Rel(tag, repo: owner + "/vn-library").Also(o => o["html_url"] = $"https://github.com/{owner}/vn-library/releases/tag/{tag}");
        var json = new JsonArray(R("propaganda-lubvi", "v1.60.0")).ToJsonString();
        var r = await Updater.CheckAsync("egor-vlasov-fi/vn-library", new Version(1, 59, 0), false, Updater.GitHubApi, new Moved(json), CancellationToken.None);
        Assert.Equal("1.60.0", r.Available?.Version.ToString(3));
        // two different names in one answer: no new name is trusted, so the old one's identity check refuses both
        var mixed = new JsonArray(R("propaganda-lubvi", "v1.60.0"), R("someone-else", "v1.61.0")).ToJsonString();
        var m = await Updater.CheckAsync("egor-vlasov-fi/vn-library", new Version(1, 59, 0), false, Updater.GitHubApi, new Moved(mixed), CancellationToken.None);
        Assert.Null(m.Available);
    }

    [Fact]
    public void Mutex_name_is_per_installation_and_case_insensitive()
    {
        Assert.Equal(Updater.MutexName(@"C:\Games\VN Library"), Updater.MutexName(@"c:\games\vn library\"));
        Assert.NotEqual(Updater.MutexName(@"C:\Games\VN Library"), Updater.MutexName(@"D:\VN Library"));
    }
}

internal static class JsonTestExtensions
{
    public static JsonObject Also(this JsonObject o, Action<JsonObject> a) { a(o); return o; }
}
