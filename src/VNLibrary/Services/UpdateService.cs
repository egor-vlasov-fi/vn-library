using System.IO;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Windows;
using VNLibrary.Core;
using VNLibrary.Core.Updates;

namespace VNLibrary.Services;

/// <summary>
/// v1.59 one update flow for TV Settings › About &amp; updates and Desktop Settings › About &amp; updates: Check (GitHub Releases of the
/// configured repository; Stable by default, Preview opt-in), Update (download + SHA-256 check into the profile's "updates" folder,
/// with progress and Cancel), then Restart now (said before anything closes): the new version, started from the staging folder, waits
/// for this one to exit, swaps the installation, starts it and checks that it opens; if it doesn't, the previous version comes back.
/// The feed: Settings' updateRepo, else VNLibrary.defaults.json beside the exe, else the repository built into this build
/// (AssemblyMetadata "VNLibrary.UpdateRepo"); "none" turns updates off. Independent of the phone pairing.
/// </summary>
public sealed class UpdateService
{
    public enum Phase { Idle, Checking, Current, Available, Downloading, Ready, Failed }

    public static UpdateService Instance { get; } = new();

    public Phase State { get; private set; } = Phase.Idle;
    public Updater.Release? Available { get; private set; }
    public string? StagedDir { get; private set; }
    /// <summary>The last result in words (check result, progress, error).</summary>
    public string? Message { get; private set; }
    public bool LastWasError { get; private set; }
    public double Progress { get; private set; }
    public long Downloaded { get; private set; }

    /// <summary>Raised on the UI thread whenever anything above changes.</summary>
    public event Action? Changed;
    /// <summary>Things to say in the status line (text, error).</summary>
    public event Action<string, bool>? Status;
    /// <summary>Set by the main window: whether VN Library is in TV Mode (the restart keeps it).</summary>
    public Func<bool> TvMode { get; set; } = () => false;

    private CancellationTokenSource? _cts;

    public static Version Installed => typeof(UpdateService).Assembly.GetName().Version ?? new Version(0, 0, 0);
    public static string InstalledText => Updater.Normalize(Installed).ToString(3);
    public static string InstallDir => AppContext.BaseDirectory.TrimEnd('\\');

    /// <summary>The update feed and where it came from.</summary>
    public static (string? Repo, string Source) Feed
    {
        get
        {
            var s = App.Services.Settings.UpdateRepo?.Trim();
            if (string.Equals(s, "none", StringComparison.OrdinalIgnoreCase)) return (null, "turned off in settings.json");
            if (Updater.ValidRepo(s)) return (s, "settings.json");
            if (Defaults("updateRepo") is { } d)
            {
                if (string.Equals(d, "none", StringComparison.OrdinalIgnoreCase)) return (null, "turned off in VNLibrary.defaults.json");
                if (Updater.ValidRepo(d)) return (d, "VNLibrary.defaults.json");
            }
            var built = typeof(UpdateService).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "VNLibrary.UpdateRepo")?.Value;
            return Updater.ValidRepo(built) ? (built, "built in") : (null, "not set");
        }
    }

    public static string ApiBase =>
        Environment.GetEnvironmentVariable("VNLIBRARY_UPDATE_API") is { } t && (t.StartsWith("http://127.0.0.1:", StringComparison.Ordinal) || t.StartsWith("https://", StringComparison.Ordinal)) ? t : Updater.GitHubApi;

    public static string? Defaults(string key)
    {
        try
        {
            var f = Path.Combine(AppContext.BaseDirectory, "VNLibrary.defaults.json");
            return File.Exists(f) ? JsonNode.Parse(File.ReadAllText(f))?[key]?.GetValue<string>()?.Trim() is { Length: > 0 } v ? v : null : null;
        }
        catch (Exception ex) { Log.Warn($"VNLibrary.defaults.json not read ({ex.GetType().Name})"); return null; }
    }

    public static bool Preview => string.Equals(App.Services.Settings.UpdateChannel, "Preview", StringComparison.OrdinalIgnoreCase);

    public bool Busy => State is Phase.Checking or Phase.Downloading;

    public void SetChannel(bool preview)
    {
        App.Services.Settings.UpdateChannel = preview ? "Preview" : "Stable";
        App.Services.SaveSettings();
        Log.Info($"Updates: channel {App.Services.Settings.UpdateChannel}");
        if (State is not (Phase.Downloading or Phase.Ready)) { Available = null; State = Phase.Idle; Message = null; LastWasError = false; _checkGen++; } // v1.61 a running check's result is for the old channel
        Raise();
    }

    private void Raise()
    {
        var d = Application.Current?.Dispatcher;
        if (d is null || d.CheckAccess()) Changed?.Invoke(); else d.BeginInvoke(() => Changed?.Invoke());
    }

    private void Say(string text, bool error)
    {
        Message = text; LastWasError = error;
        Status?.Invoke(text, error);
    }

    public async Task CheckAsync(string how)
    {
        if (Busy || State == Phase.Ready) return;
        var (repo, source) = Feed;
        if (repo is null)
        {
            State = Phase.Failed; Say($"No update source is set for this copy of VN Library ({source}).", true); Raise();
            Log.Info($"Updates: check ({how}) without an update source ({source})");
            return;
        }
        int gen = ++_checkGen;
        State = Phase.Checking; Message = "Checking…"; LastWasError = false; Raise();
        Updater.CheckResult? r = null;
        string? crash = null;
        try { r = await Updater.CheckAsync(repo, Installed, Preview, ApiBase, null, CancellationToken.None); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { crash = ex.GetType().Name; } // v1.61 never left in "Checking…"
        finally
        {
            // v1.61 one terminal state per check; a result that is no longer the newest check (the channel changed meanwhile) is dropped
            if (gen != _checkGen) Log.Info($"Updates: an older check ({how}) finished after a newer one; its result is ignored");
            else if (r is null)
            {
                Log.Warn($"Updates: check ({how}) failed unexpectedly ({crash})");
                Available = null; State = Phase.Failed; Say("Couldn't check for updates. Press Check to try again.", true);
            }
            else
            {
                Log.Info($"Updates: checked {repo} ({how}, {(Preview ? "Preview" : "Stable")}, feed {source}): {r.Message}");
                Available = r.Available;
                State = r.Available is not null ? Phase.Available : r.Current ? Phase.Current : Phase.Failed;
                Say(State == Phase.Failed && !r.Message.Contains("try again", StringComparison.OrdinalIgnoreCase) ? $"{r.Message} Press Check to try again." : r.Message,
                    r.Error is not null || State == Phase.Failed);
            }
            Raise();
        }
    }
    private int _checkGen;

    /// <summary>Update: download and verify the available version (the installation is untouched); then Restart now installs it.</summary>
    public async Task DownloadAsync(string how)
    {
        if (Busy || Available is not { } rel) return;
        if (Updater.Preflight(InstallDir) is { } problem)
        {
            Log.Warn($"Updates: {rel.Version.ToString(3)} not downloaded ({how}): {problem}");
            State = Phase.Failed; Say(problem, true); Raise();
            return;
        }
        bool retry = LastWasError;
        State = Phase.Downloading; Progress = 0; Downloaded = 0; Message = retry ? "Checking the release again…" : "Downloading…"; LastWasError = false;
        _cts = new CancellationTokenSource();
        Raise();
        if (retry && Feed.Repo is { } repo)
        {
            // a retry asks the feed again first: a release that was fixed (re-uploaded ZIP, new SHA256SUMS.txt) is what gets downloaded
            var again = await Updater.CheckAsync(repo, Installed, Preview, ApiBase, null, _cts.Token);
            if (again.Available is { } fresh && fresh.Version == rel.Version) { Available = rel = fresh; Log.Info($"Updates: retry of {rel.Version.ToString(3)} with the release as the feed has it now"); }
            else if (again.Available is { } newer && newer.Version > rel.Version) { Available = rel = newer; Log.Info($"Updates: retry finds {newer.Version.ToString(3)}; that is downloaded"); }
        }
        Log.Info($"Updates: downloading {rel.Version.ToString(3)} ({rel.AssetName}, {rel.AssetSize:N0} bytes) ({how})");
        try
        {
            var last = DateTime.MinValue;
            var progress = new Progress<double>(p =>
            {
                Progress = p; Downloaded = (long)(p * rel.AssetSize);
                if ((DateTime.UtcNow - last).TotalMilliseconds < 200 && p < 1) return; // the row text, a few times a second
                last = DateTime.UtcNow;
                Message = rel.AssetSize > 0 ? $"Downloading… {p:P0} ({Downloaded / 1048576.0:0} of {rel.AssetSize / 1048576.0:0} MB)" : $"Downloading… {p:P0}";
                Raise();
            });
            var token = _cts.Token;
            StagedDir = await Task.Run(() => Updater.StageAsync(rel, Path.Combine(App.Services.Paths.Root, "updates"), null, progress, token, InstallDir));
            State = Phase.Ready;
            Say($"VN Library {rel.Version.ToString(3)} is downloaded and verified. Restart now to install it.", false);
            Log.Info($"Updates: {rel.Version.ToString(3)} ready in {StagedDir}");
        }
        catch (OperationCanceledException)
        {
            Log.Info("Updates: download cancelled; nothing installed");
            State = Phase.Available; Say("Download cancelled. Nothing was installed.", false);
        }
        catch (Updater.BusyException ex)
        {
            Log.Info($"Updates: {ex.Message}");
            State = Phase.Available; Say(ex.Message, true);
        }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or IOException or InvalidDataException or UnauthorizedAccessException
                                       or InvalidOperationException or System.Text.Json.JsonException)
        {
            Log.Warn($"Updates: {rel.Version.ToString(3)} not installed: {ex.Message}");
            State = Phase.Available; // Update again retries
            var msg = ex is System.Net.Http.HttpRequestException && !ex.Message.StartsWith("The download", StringComparison.Ordinal)
                ? "The download stopped (no connection to GitHub?). Nothing was installed."
                : ex.Message;
            Say($"{msg} Press Update to try again.", true);
        }
        finally { _cts?.Dispose(); _cts = null; Raise(); }
    }

    public void Cancel() => _cts?.Cancel();

    /// <summary>
    /// Restart now: hands over to the staged new version (it waits for this one to exit, swaps the installation, starts VN Library again
    /// with the same arguments, and restores the previous version if the new one doesn't open), then closes this one.
    /// </summary>
    public void InstallAndRestart(string how)
    {
        if (State != Phase.Ready || StagedDir is not { } staged || Available is not { } rel) return;
        if (!File.Exists(Path.Combine(staged, "VNLibrary.exe")))
        {
            State = Phase.Available; StagedDir = null; Say("The downloaded update is gone. Press Update to download it again.", true); Raise();
            return;
        }
        var args = new List<string> { "--apply-update", staged, InstallDir, Environment.ProcessId.ToString() };
        args.AddRange(App.StartArgs.Where(a => a is not ("--updated" or "--update-failed")));
        if (TvMode() && !args.Contains("--tv")) args.Add("--tv");
        Log.Info($"Updates: installing {rel.Version.ToString(3)} over {InstallDir} ({how}); VN Library restarts");
        App.Services.SaveSettings();
        VNLibrary.Core.Storage.PreviewSidecar.FlushAll();
        var psi = new System.Diagnostics.ProcessStartInfo(Path.Combine(staged, "VNLibrary.exe")) { UseShellExecute = false, WorkingDirectory = staged };
        foreach (var a in args) psi.ArgumentList.Add(a);
        try { System.Diagnostics.Process.Start(psi)?.Dispose(); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException)
        {
            Log.Warn($"Updates: the installer didn't start: {ex.Message}");
            Say($"The update couldn't start ({ex.Message}). Nothing was changed. Press Restart now to try again.", true); Raise();
            return;
        }
        Application.Current.Shutdown();
    }

    /// <summary>At start: say how the last update went, and remove staged downloads that are no longer needed.</summary>
    public void AfterStart()
    {
        if (App.StartArgs.Contains("--updated")) { Say($"Updated to VN Library {InstalledText}.", false); Log.Info($"Updates: now running {InstalledText} (just updated)"); }
        if (App.StartArgs.Contains("--update-failed"))
        {
            var why = LastUpdateFailure();
            State = Phase.Failed;
            Say($"The update couldn't be installed; VN Library {InstalledText} is unchanged.{(why is null ? "" : $" {why}")} You can try again from Settings › About & updates.", true);
            Log.Info($"Updates: started after a failed update ({why ?? "no reason recorded"})");
        }
        var root = Path.Combine(App.Services.Paths.Root, "updates");
        _ = Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(20)); // the installer process from the staging folder has exited by then
            try
            {
                if (!Directory.Exists(root)) return;
                foreach (var d in Directory.GetDirectories(root))
                    if (Updater.TagVersion(Path.GetFileName(d)) is { } v && v <= Updater.Normalize(Installed)) Directory.Delete(d, true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn($"Updates: staged files not removed yet ({ex.Message})"); }
        });
    }

    /// <summary>The reason the last update failed, from logs\update.log (written by the installer half).</summary>
    private static string? LastUpdateFailure()
    {
        try
        {
            var log = Path.Combine(App.Services.Paths.LogsDir, "update.log");
            if (!File.Exists(log)) return null;
            var line = File.ReadLines(log).LastOrDefault(l => l.Contains("REASON: ", StringComparison.Ordinal));
            return line is null ? null : line[(line.IndexOf("REASON: ", StringComparison.Ordinal) + 8)..].Trim();
        }
        catch (IOException) { return null; }
    }
}
