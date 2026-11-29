using System.Diagnostics;
using Microsoft.Win32;

namespace VNLibrary.Core.Steam;

public sealed class SteamUnavailableException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Hands Steam editions to the Steam client by AppID. Steam owns the session: account checks, playtime,
/// presence (subject to the user's privacy settings) and Steam Input. VN Library never injects input for these.
/// </summary>
public static class SteamLauncher
{
    public static string RunUri(int appId) => $"steam://run/{appId}";

    public static bool IsProtocolRegistered()
    {
        foreach (var (hive, path) in new[] { (RegistryHive.CurrentUser, @"Software\Classes\steam\Shell\Open\Command"), (RegistryHive.LocalMachine, @"SOFTWARE\Classes\steam\Shell\Open\Command") })
        {
            if (!string.IsNullOrWhiteSpace(SteamLocator.ReadReg(hive, RegistryView.Default, path, ""))) return true;
        }
        return false;
    }

    public static bool IsClientRunning()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam\ActiveProcess");
            if (key?.GetValue("pid") is int pid && pid != 0)
            {
                try { using var p = Process.GetProcessById(pid); if (!p.HasExited) return true; } catch { }
            }
        }
        catch { }
        return Process.GetProcessesByName("steam").Length > 0;
    }

    /// <summary>The AppID the Steam client reports as running (HKCU\Software\Valve\Steam\RunningAppID), or 0.</summary>
    public static int GetRunningAppId()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            return key?.GetValue("RunningAppID") is int id ? id : 0;
        }
        catch { return 0; }
    }

    /// <summary>Starts the game through Steam. Throws <see cref="SteamUnavailableException"/> with a user-facing message.</summary>
    public static void Launch(int appId, string? steamRoot)
    {
        if (appId <= 0) throw new SteamUnavailableException("This Steam entry has no valid AppID.");
        bool protocol = IsProtocolRegistered();
        bool installed = SteamLocator.IsSteamRoot(steamRoot);
        if (!protocol && !installed)
            throw new SteamUnavailableException(
                "Steam isn't available: no Steam installation was found and the steam:// link handler isn't registered. " +
                "Install or repair Steam, then try again.");
        try
        {
            if (protocol)
            {
                Process.Start(new ProcessStartInfo(RunUri(appId)) { UseShellExecute = true })?.Dispose();
            }
            else
            {
                // Handler missing but steam.exe exists: ask the client directly.
                var exe = Path.Combine(steamRoot!, "steam.exe");
                Process.Start(new ProcessStartInfo(exe, RunUri(appId)) { UseShellExecute = false, WorkingDirectory = steamRoot! })?.Dispose();
            }
            Log.Info($"Handed AppID {appId} to Steam ({RunUri(appId)}), client running: {IsClientRunning()}");
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            throw new SteamUnavailableException($"Steam couldn't be started for AppID {appId}: {ex.Message}", ex);
        }
    }
}
