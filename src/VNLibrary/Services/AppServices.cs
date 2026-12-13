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
    public VndbClient Vndb => _vndb ??= new VndbClient(OfflineHandler.When());

    /// <summary>v1.25 verification (debug window only): VNLIBRARY_DEBUG_OFFLINE=1 makes every VNDB request fail like a dead network.</summary>
    private sealed class OfflineHandler : System.Net.Http.HttpMessageHandler
    {
        public static System.Net.Http.HttpMessageHandler? When() =>
            Environment.GetEnvironmentVariable("VNLIBRARY_DEBUG_OFFLINE") == "1" && Environment.GetEnvironmentVariable("VNLIBRARY_DEBUG_WINDOW") is { Length: > 0 } ? new OfflineHandler() : null;
        protected override Task<System.Net.Http.HttpResponseMessage> SendAsync(System.Net.Http.HttpRequestMessage request, CancellationToken ct)
            => Task.FromException<System.Net.Http.HttpResponseMessage>(new System.Net.Http.HttpRequestException("No connection (VNLIBRARY_DEBUG_OFFLINE)"));
    }
    private VndbClient? _vndb;
    /// <summary>v1.45 Game Shelf's own file (games.json) and catalog cache.</summary>
    public Core.Games.GameShelfStore Games => _games ??= new Core.Games.GameShelfStore(Paths);
    private Core.Games.GameShelfStore? _games;
    /// <summary>v1.45 Game Shelf's catalog (Steam, GOG, Wikidata / Wikipedia); created on first use (no network at startup).</summary>
    public Core.Games.GameCatalog Catalog => _catalog ??= new Core.Games.GameCatalog(OfflineHandler.When());
    private Core.Games.GameCatalog? _catalog;
    /// <summary>v1.52 wallpaper rotations (wallpaper-sets.json, pictures in art/rotations); loaded on first use.</summary>
    public WallpaperSetStore Rotations { get { if (_rotations is null) { _rotations = new WallpaperSetStore(Paths); _rotations.Load(); } return _rotations; } }
    private WallpaperSetStore? _rotations;
    /// <summary>Downloaded VNDB screenshots, kept between sessions.</summary>
    public ScreenshotCache Screenshots => _screenshots ??= new ScreenshotCache(Paths.Root);
    private ScreenshotCache? _screenshots;
    /// <summary>v1.58.1 Steam store details (appdetails, the full game of a demo, news) for entries VNDB has nothing for; cached in
    /// cache\steam-store. VNLIBRARY_DEBUG_STEAM_STORE (verification only) points both Steam APIs at a local stand-in.</summary>
    public Core.Steam.SteamStoreReader SteamStore => _steamStore ??= Environment.GetEnvironmentVariable("VNLIBRARY_DEBUG_STEAM_STORE") is { Length: > 0 } fake
        ? new Core.Steam.SteamStoreReader(System.IO.Path.Combine(Paths.Root, "cache", "steam-store"), OfflineHandler.When()) { StoreApi = fake.TrimEnd('/'), WebApi = fake.TrimEnd('/') }
        : new Core.Steam.SteamStoreReader(System.IO.Path.Combine(Paths.Root, "cache", "steam-store"), OfflineHandler.When());
    private Core.Steam.SteamStoreReader? _steamStore;

    private GameSession? _session;
    public GameSession? ActiveSession => _session;
    public event Action? SessionChanged;

    public AppServices(AppPaths paths)
    {
        Paths = paths;
        Store = new LibraryStore(paths);
        Settings = Store.LoadSettings();
        Core.Vndb.ArtFilter.HideNsfw = Settings.HideNsfwArtwork; // v1.39 opt-in artwork filter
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
