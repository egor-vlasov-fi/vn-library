using Microsoft.Win32;

namespace VNLibrary.Core.Steam;

/// <summary>Finds the Windows Steam installation.</summary>
public static class SteamLocator
{
    /// <summary>Returns the Steam root folder, or null when detection fails.</summary>
    public static string? Detect(string? overridePath = null)
    {
        foreach (var candidate in Candidates(overridePath))
        {
            if (IsSteamRoot(candidate)) return Normalize(candidate);
        }
        return null;
    }

    public static IEnumerable<string> Candidates(string? overridePath)
    {
        if (!string.IsNullOrWhiteSpace(overridePath)) yield return overridePath!;
        var reg = new List<string?>
        {
            ReadReg(RegistryHive.CurrentUser, RegistryView.Default, @"Software\Valve\Steam", "SteamPath"),
            ReadReg(RegistryHive.LocalMachine, RegistryView.Registry32, @"SOFTWARE\Valve\Steam", "InstallPath"),
            ReadReg(RegistryHive.LocalMachine, RegistryView.Registry64, @"SOFTWARE\Valve\Steam", "InstallPath"),
        };
        foreach (var r in reg) if (!string.IsNullOrWhiteSpace(r)) yield return r!;
        var pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        if (!string.IsNullOrEmpty(pf86)) yield return Path.Combine(pf86, "Steam");
        if (!string.IsNullOrEmpty(pf)) yield return Path.Combine(pf, "Steam");
    }

    /// <summary>A Steam root has steam.exe or a steamapps folder with libraryfolders.vdf.</summary>
    public static bool IsSteamRoot(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        try
        {
            return File.Exists(Path.Combine(path, "steam.exe"))
                || File.Exists(Path.Combine(path, "steamapps", "libraryfolders.vdf"));
        }
        catch { return false; }
    }

    public static string Normalize(string path)
    {
        try { return FixCase(Path.GetFullPath(path.Replace('/', '\\')).TrimEnd('\\')); }
        catch { return path; }
    }

    /// <summary>Steam stores its path lower-cased in the registry; restore the on-disk casing for display.</summary>
    private static string FixCase(string path)
    {
        var di = new DirectoryInfo(path);
        if (!di.Exists) return path;
        var parts = new Stack<string>();
        while (di.Parent is not null)
        {
            var actual = di.Parent.EnumerateDirectories(di.Name).FirstOrDefault();
            parts.Push(actual?.Name ?? di.Name);
            di = di.Parent;
        }
        return Path.Combine([di.FullName.ToUpperInvariant(), .. parts]);
    }

    internal static string? ReadReg(RegistryHive hive, RegistryView view, string subKey, string name)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, view);
            using var key = baseKey.OpenSubKey(subKey);
            return key?.GetValue(name) as string;
        }
        catch { return null; }
    }
}
