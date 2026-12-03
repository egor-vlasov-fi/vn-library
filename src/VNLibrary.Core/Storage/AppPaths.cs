namespace VNLibrary.Core.Storage;

/// <summary>Where VN Library keeps its data. Default: %LOCALAPPDATA%\VNLibrary.</summary>
public sealed class AppPaths
{
    public string Root { get; }
    public string LibraryFile => Path.Combine(Root, "library.json");
    public string SettingsFile => Path.Combine(Root, "settings.json");
    public string ProfilesDir => Path.Combine(Root, "profiles");
    public string ArtDir => Path.Combine(Root, "art");
    public string LogsDir => Path.Combine(Root, "logs");
    /// <summary>VN Library captures for one edition (by id, so editions with the same title never mix).</summary>
    public string ScreenshotsDir(Guid entryId) => Path.Combine(Root, "screenshots", entryId.ToString("N"));

    public AppPaths(string root)
    {
        Root = Path.GetFullPath(root);
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(ProfilesDir);
        Directory.CreateDirectory(ArtDir);
    }

    public static string DefaultRoot =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VNLibrary");

    /// <summary>Resolve from "--data-dir PATH", then the VNLIBRARY_DATA_DIR variable, then the default.</summary>
    public static AppPaths Resolve(string[] args)
    {
        for (int i = 0; i < args.Length - 1; i++)
            if (string.Equals(args[i], "--data-dir", StringComparison.OrdinalIgnoreCase))
                return new AppPaths(args[i + 1]);
        var env = Environment.GetEnvironmentVariable("VNLIBRARY_DATA_DIR");
        return new AppPaths(string.IsNullOrWhiteSpace(env) ? DefaultRoot : env);
    }

    public string? ResolveArt(string? relative) =>
        string.IsNullOrWhiteSpace(relative) ? null : Path.Combine(Root, relative);
}
