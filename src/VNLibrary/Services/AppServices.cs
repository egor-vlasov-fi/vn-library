using VNLibrary.Core;
using VNLibrary.Core.Launch;
using VNLibrary.Core.Models;
using VNLibrary.Core.Steam;
using VNLibrary.Core.Storage;
using VNLibrary.Core.Vndb;

namespace VNLibrary.Services;

/// <summary>Process-wide state: data store, settings and the current standalone game session.</summary>
public sealed class AppServices
{
    public AppPaths Paths { get; }
    public LibraryStore Store { get; }
    public AppSettings Settings { get; }
    /// <summary>Shared VNDB client; created on first use so the library opens without touching the network.</summary>
    public VndbClient Vndb => _vndb ??= new VndbClient();
    private VndbClient? _vndb;
    /// <summary>Downloaded VNDB screenshots, kept between sessions.</summary>
    public ScreenshotCache Screenshots => _screenshots ??= new ScreenshotCache(Paths.Root);
    private ScreenshotCache? _screenshots;

    private GameSession? _session;
    public GameSession? ActiveSession => _session;
    public event Action? SessionChanged;

    public AppServices(AppPaths paths)
    {
        Paths = paths;
        Store = new LibraryStore(paths);
        Settings = Store.LoadSettings();
        Store.ClearDownloads();
    }

    public string? DetectSteamRoot() => SteamLocator.Detect(Settings.SteamPathOverride);

    public void SaveSettings()
    {
        try { Store.SaveSettings(Settings); }
        catch (Exception ex) { Log.Error("Saving settings failed", ex); }
    }

    public void SetSession(GameSession? session)
    {
        var old = Interlocked.Exchange(ref _session, session);
        if (old is not null && !ReferenceEquals(old, session)) old.Dispose();
        if (session is not null)
            session.Ended += s =>
            {
                if (Interlocked.CompareExchange(ref _session, null, s) == s) s.Dispose();
                SessionChanged?.Invoke();
            };
        SessionChanged?.Invoke();
    }

    /// <summary>Stop the remapper and release injected input (game keeps running).</summary>
    public void Shutdown() => SetSession(null);
}
