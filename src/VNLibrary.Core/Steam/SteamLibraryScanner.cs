namespace VNLibrary.Core.Steam;

public sealed record SteamApp(
    int AppId,
    string Name,
    string InstallDirName,
    string InstallPath,
    string LibraryPath,
    bool FullyInstalled,
    bool InstallFolderExists,
    bool IsTool,
    long SizeOnDisk);

public sealed class SteamScanResult
{
    public string SteamRoot { get; init; } = "";
    public List<string> Libraries { get; } = new();
    public List<SteamApp> Apps { get; } = new();
    public List<string> Warnings { get; } = new();
}

/// <summary>
/// Reads steamapps/libraryfolders.vdf and every appmanifest_*.acf across all libraries. Files are only ever
/// opened for reading. Missing drives and malformed files become warnings instead of failures.
/// </summary>
public static class SteamLibraryScanner
{
    private static readonly HashSet<int> ToolAppIds = [228980 /* Steamworks Common Redistributables */, 1070560, 1391110, 1628350 /* Steam Linux Runtime */];

    public static SteamScanResult Scan(string steamRoot)
    {
        var result = new SteamScanResult { SteamRoot = steamRoot };
        foreach (var lib in DiscoverLibraries(steamRoot, result.Warnings))
        {
            result.Libraries.Add(lib);
            ScanLibrary(lib, result);
        }

        // The same AppID can appear in two libraries after an interrupted move; keep the best copy.
        var deduped = result.Apps
            .GroupBy(a => a.AppId)
            .Select(g => g.OrderByDescending(a => a.FullyInstalled).ThenByDescending(a => a.InstallFolderExists).First())
            .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        result.Apps.Clear();
        result.Apps.AddRange(deduped);
        return result;
    }

    public static List<string> DiscoverLibraries(string steamRoot, List<string> warnings)
    {
        var libs = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string p)
        {
            var n = SteamLocator.Normalize(p);
            if (seen.Add(n)) libs.Add(n);
        }

        Add(steamRoot);

        var vdfPath = Path.Combine(steamRoot, "steamapps", "libraryfolders.vdf");
        if (!File.Exists(vdfPath))
        {
            var legacy = Path.Combine(steamRoot, "config", "libraryfolders.vdf");
            if (File.Exists(legacy)) vdfPath = legacy;
            else { warnings.Add($"libraryfolders.vdf was not found under {steamRoot}; only the main library was scanned."); return libs; }
        }

        VdfNode doc;
        try { doc = VdfParser.ParseFile(vdfPath); }
        catch (Exception ex) when (ex is VdfException or IOException or UnauthorizedAccessException)
        {
            warnings.Add($"Could not read {vdfPath}: {ex.Message}. Only the main library was scanned.");
            return libs;
        }

        var folders = doc["libraryfolders"] ?? doc["LibraryFolders"];
        if (folders is null || !folders.IsObject)
        {
            warnings.Add($"{vdfPath} has no \"libraryfolders\" section. Only the main library was scanned.");
            return libs;
        }

        foreach (var child in folders.Children)
        {
            if (!int.TryParse(child.Key, out _)) continue; // e.g. "contentstatsid"
            // New format: "0" { "path" "..." }. Old format: "1" "D:\\SteamLibrary".
            var path = child.IsObject ? child.GetString("path") : child.Value;
            if (string.IsNullOrWhiteSpace(path)) { warnings.Add($"Library entry \"{child.Key}\" has no path."); continue; }
            Add(path);
        }
        return libs;
    }

    private static void ScanLibrary(string lib, SteamScanResult result)
    {
        var steamapps = Path.Combine(lib, "steamapps");
        bool available;
        try { available = Directory.Exists(steamapps); } catch { available = false; }
        if (!available)
        {
            var root = Path.GetPathRoot(lib);
            bool driveMissing = !string.IsNullOrEmpty(root) && !Directory.Exists(root);
            result.Warnings.Add(driveMissing
                ? $"Library {lib} is on a drive that isn't connected ({root}). Skipped."
                : $"Library {lib} has no steamapps folder. Skipped.");
            return;
        }

        IEnumerable<string> manifests;
        try { manifests = Directory.EnumerateFiles(steamapps, "appmanifest_*.acf").ToList(); }
        catch (Exception ex) { result.Warnings.Add($"Could not list {steamapps}: {ex.Message}"); return; }

        foreach (var file in manifests)
        {
            try
            {
                var app = ParseManifest(file, lib);
                if (app is null) result.Warnings.Add($"{Path.GetFileName(file)} in {lib} is missing appid, name or installdir. Skipped.");
                else result.Apps.Add(app);
            }
            catch (Exception ex) when (ex is VdfException or IOException or UnauthorizedAccessException)
            {
                result.Warnings.Add($"{Path.GetFileName(file)} in {lib} could not be read ({ex.Message}). Skipped.");
            }
        }
    }

    public static SteamApp? ParseManifest(string file, string libraryPath)
    {
        var doc = VdfParser.ParseFile(file);
        var state = doc["AppState"];
        if (state is null || !state.IsObject) return null;
        if (!int.TryParse(state.GetString("appid"), out var appId) || appId <= 0) return null;
        var name = state.GetString("name")?.Trim();
        var installDir = state.GetString("installdir")?.Trim();
        if (string.IsNullOrEmpty(installDir)) return null;
        if (string.IsNullOrEmpty(name)) name = installDir;

        int.TryParse(state.GetString("StateFlags"), out var flags);
        long.TryParse(state.GetString("SizeOnDisk"), out var size);
        var installPath = Path.Combine(libraryPath, "steamapps", "common", installDir);
        bool exists;
        try { exists = Directory.Exists(installPath); } catch { exists = false; }

        bool isTool = ToolAppIds.Contains(appId)
            || name.StartsWith("Proton", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("Steam Linux Runtime", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("Steamworks Common", StringComparison.OrdinalIgnoreCase);

        return new SteamApp(appId, name!, installDir!, installPath, libraryPath,
            FullyInstalled: (flags & 4) != 0, InstallFolderExists: exists, IsTool: isTool, SizeOnDisk: size);
    }
}
