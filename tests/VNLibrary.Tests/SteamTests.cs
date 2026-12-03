using VNLibrary.Core.Steam;

namespace VNLibrary.Tests;

public sealed class TempDir : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "vnlib-tests", Guid.NewGuid().ToString("N"));
    public TempDir() => Directory.CreateDirectory(Path);
    public string Sub(params string[] parts) { var p = System.IO.Path.Combine([Path, .. parts]); Directory.CreateDirectory(p); return p; }
    public void Dispose() { try { Directory.Delete(Path, true); } catch { } }
}

public class VdfTests
{
    [Fact]
    public void Parses_nested_objects_escapes_comments_and_conditionals()
    {
        var doc = VdfParser.Parse("""
            // comment
            "libraryfolders"
            {
                "0" { "path" "C:\\Program Files (x86)\\Steam" "apps" { "658620" "123" } }
                "1"
                {
                    "path"  "E:\\Games\\SteamLibrary" [$WIN32]
                    "label" "quote \" inside"
                }
                bare value
            }
            """);
        var lf = doc["LIBRARYFOLDERS"]!;
        Assert.Equal(@"C:\Program Files (x86)\Steam", lf["0"]!.GetString("path"));
        Assert.Equal("123", lf["0"]!["apps"]!.GetString("658620"));
        Assert.Equal(@"E:\Games\SteamLibrary", lf["1"]!.GetString("path"));
        Assert.Equal("quote \" inside", lf["1"]!.GetString("label"));
        Assert.Equal("value", lf.GetString("bare"));
    }

    [Theory]
    [InlineData("\"a\" { \"b\" \"c\"")]       // missing close
    [InlineData("\"a\" { \"b\" \"c\" } }")]   // extra close
    [InlineData("\"a\" \"unterminated")]
    [InlineData("\"a\"")]
    public void Malformed_input_throws_VdfException(string text) =>
        Assert.Throws<VdfException>(() => VdfParser.Parse(text));
}

public class SteamScannerTests
{
    private static void WriteManifest(string lib, int appId, string name, string installDir, int flags = 4, bool createFolder = true)
    {
        var steamapps = Path.Combine(lib, "steamapps");
        Directory.CreateDirectory(steamapps);
        File.WriteAllText(Path.Combine(steamapps, $"appmanifest_{appId}.acf"), $$"""
            "AppState"
            {
                "appid"     "{{appId}}"
                "name"      "{{name}}"
                "StateFlags" "{{flags}}"
                "installdir" "{{installDir}}"
                "SizeOnDisk" "1000"
            }
            """);
        if (createFolder) Directory.CreateDirectory(Path.Combine(steamapps, "common", installDir));
    }

    private static string Esc(string p) => p.Replace("\\", "\\\\");

    [Fact]
    public void Scans_primary_and_secondary_libraries_and_reports_problems_gracefully()
    {
        using var t = new TempDir();
        var root = t.Sub("Steam");
        var second = t.Sub("SecondDrive", "SteamLibrary");
        File.WriteAllText(Path.Combine(root, "steam.exe"), "");
        WriteManifest(root, 658620, "Wonderful Everyday Down the Rabbit-Hole", "Wonderful Everyday Down the Rabbit-Hole");
        WriteManifest(root, 228980, "Steamworks Common Redistributables", "Steamworks Shared");
        WriteManifest(second, 324160, "CLANNAD", "CLANNAD");
        WriteManifest(second, 1388880, "Doki Doki Literature Club Plus!", "Doki Doki Literature Club Plus", flags: 6);
        // Malformed manifest and one missing required keys
        File.WriteAllText(Path.Combine(second, "steamapps", "appmanifest_999.acf"), "\"AppState\" { \"appid\" \"999\" ");
        File.WriteAllText(Path.Combine(second, "steamapps", "appmanifest_998.acf"), "\"AppState\" { \"appid\" \"998\" }");
        Directory.CreateDirectory(Path.Combine(root, "steamapps"));
        File.WriteAllText(Path.Combine(root, "steamapps", "libraryfolders.vdf"), $$"""
            "libraryfolders"
            {
                "0" { "path" "{{Esc(root)}}" "apps" { "658620" "1" } }
                "1" { "path" "{{Esc(second)}}" }
                "2" { "path" "Q:\\NoSuchDrive\\SteamLibrary" }
            }
            """);

        var result = SteamLibraryScanner.Scan(root);

        Assert.Equal(3, result.Libraries.Count);
        var suba = Assert.Single(result.Apps, a => a.AppId == 658620);
        Assert.Equal(Path.Combine(root, "steamapps", "common", "Wonderful Everyday Down the Rabbit-Hole"), suba.InstallPath);
        Assert.True(suba.FullyInstalled && suba.InstallFolderExists && !suba.IsTool);
        var clannad = Assert.Single(result.Apps, a => a.AppId == 324160);
        Assert.Equal(SteamLocator.Normalize(second), clannad.LibraryPath);
        Assert.True(result.Apps.Single(a => a.AppId == 228980).IsTool);
        Assert.Contains(result.Apps, a => a.AppId == 1388880 && a.FullyInstalled);
        Assert.DoesNotContain(result.Apps, a => a.AppId is 999 or 998);
        Assert.Contains(result.Warnings, w => w.Contains("Q:\\") );
        Assert.Contains(result.Warnings, w => w.Contains("appmanifest_999.acf"));
        Assert.Contains(result.Warnings, w => w.Contains("appmanifest_998.acf"));
    }

    [Fact]
    public void Legacy_libraryfolders_format_is_supported()
    {
        using var t = new TempDir();
        var root = t.Sub("Steam");
        var second = t.Sub("Lib2");
        WriteManifest(second, 452440, "Flowers -Le volume sur printemps-", "Flowers");
        Directory.CreateDirectory(Path.Combine(root, "steamapps"));
        File.WriteAllText(Path.Combine(root, "steamapps", "libraryfolders.vdf"),
            $"\"LibraryFolders\"\n{{\n \"TimeNextStatsReport\" \"1\"\n \"ContentStatsID\" \"2\"\n \"1\" \"{Esc(second)}\"\n}}\n");
        var result = SteamLibraryScanner.Scan(root);
        Assert.Contains(result.Apps, a => a.AppId == 452440);
    }

    [Fact]
    public void Malformed_libraryfolders_still_scans_main_library()
    {
        using var t = new TempDir();
        var root = t.Sub("Steam");
        WriteManifest(root, 324160, "CLANNAD", "CLANNAD");
        File.WriteAllText(Path.Combine(root, "steamapps", "libraryfolders.vdf"), "\"libraryfolders\" { \"0\" { ");
        var result = SteamLibraryScanner.Scan(root);
        Assert.Single(result.Apps);
        Assert.Contains(result.Warnings, w => w.Contains("libraryfolders.vdf"));
    }

    [Fact]
    public void Scanner_does_not_modify_steam_files()
    {
        using var t = new TempDir();
        var root = t.Sub("Steam");
        WriteManifest(root, 324160, "CLANNAD", "CLANNAD");
        var f = Path.Combine(root, "steamapps", "appmanifest_324160.acf");
        var before = (File.GetLastWriteTimeUtc(f), File.ReadAllBytes(f));
        // Steam may hold the file open for writing; we must still be able to read it.
        using (new FileStream(f, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
            SteamLibraryScanner.Scan(root);
        Assert.Equal(before.Item1, File.GetLastWriteTimeUtc(f));
        Assert.Equal(before.Item2, File.ReadAllBytes(f));
    }
}
