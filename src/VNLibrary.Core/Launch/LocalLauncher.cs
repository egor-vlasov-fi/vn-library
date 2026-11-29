using System.ComponentModel;
using System.Diagnostics;
using VNLibrary.Core.Models;

namespace VNLibrary.Core.Launch;

public sealed class LaunchException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Starts a standalone edition directly. Independent of Steam: no shortcuts, no Steam overlay or presence,
/// and the game folder is never modified.
/// </summary>
public static class LocalLauncher
{
    public const int ERROR_ELEVATION_REQUIRED = 740;

    public static Process Launch(LibraryEntry entry, out bool elevated)
    {
        elevated = false;
        var exe = entry.ExePath;
        if (string.IsNullOrWhiteSpace(exe)) throw new LaunchException("No executable is set for this edition. Use Edit to choose one.");
        if (!File.Exists(exe)) throw new LaunchException($"The executable wasn't found:\n{exe}\n\nIs the drive connected? Use Edit to update the path.");

        var workDir = entry.EffectiveWorkingDirectory;
        if (string.IsNullOrWhiteSpace(workDir) || !Directory.Exists(workDir))
            throw new LaunchException($"The working directory doesn't exist:\n{workDir}");

        var psi = new ProcessStartInfo(exe)
        {
            WorkingDirectory = workDir,
            Arguments = entry.Arguments ?? "",
            UseShellExecute = false,
        };
        try
        {
            var p = Process.Start(psi) ?? throw new LaunchException("Windows did not start the process.");
            Log.Info($"Launched local '{entry.Title}' pid {p.Id}: \"{exe}\" {psi.Arguments} (cwd {workDir})");
            return p;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ERROR_ELEVATION_REQUIRED)
        {
            // The game's manifest asks for administrator rights: let Windows show the UAC prompt.
            psi.UseShellExecute = true;
            try
            {
                var p = Process.Start(psi) ?? throw new LaunchException("Windows did not start the process.");
                elevated = true;
                Log.Warn($"'{entry.Title}' requires elevation; launched via UAC, pid {p.Id}");
                return p;
            }
            catch (Win32Exception ex2) when (ex2.NativeErrorCode == 1223)
            {
                throw new LaunchException("The game needs administrator rights and the UAC prompt was cancelled.", ex2);
            }
        }
        catch (Win32Exception ex)
        {
            throw new LaunchException($"Windows couldn't start the game: {ex.Message}", ex);
        }
    }
}
