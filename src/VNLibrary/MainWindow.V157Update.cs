using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using VNLibrary.Core;
using VNLibrary.Core.Updates;

namespace VNLibrary;

/// <summary>
/// v1.57 TV Settings › About &amp; updates: the installed version, Check for updates (GitHub Releases of the configured repository;
/// Stable by default, Preview opt-in), the release notes, and Download and install. Downloading verifies the release's SHA-256 and
/// stages the files in the profile's "updates" folder; installing hands over to the new version (started from that folder), which
/// swaps the installation and starts VN Library again. Library, settings, artwork and the phone pairing live in the profile and are
/// never touched; the previous version stays beside the installation as "&lt;folder&gt;.previous".
/// </summary>
public partial class MainWindow
{
    private Updater.CheckResult? _updCheck;
    private bool _updBusy;
    private string? _updProgress;
    private CancellationTokenSource? _updCts;

    private static Version InstalledVersion => typeof(MainWindow).Assembly.GetName().Version ?? new Version(0, 0, 0);

    /// <summary>The feed: the setting, else VNLibrary.defaults.json beside the exe ({"updateRepo": "owner/name"}).</summary>
    private string? UpdateRepo => S.Settings.UpdateRepo is { Length: > 0 } r ? r : Defaults("updateRepo");

    private static string UpdateApiBase =>
        Environment.GetEnvironmentVariable("VNLIBRARY_UPDATE_API") is { } t && (t.StartsWith("http://127.0.0.1:", StringComparison.Ordinal) || t.StartsWith("https://", StringComparison.Ordinal)) ? t : "https://api.github.com";

    private static string? Defaults(string key)
    {
        try
        {
            var f = Path.Combine(AppContext.BaseDirectory, "VNLibrary.defaults.json");
            return File.Exists(f) ? JsonNode.Parse(File.ReadAllText(f))?[key]?.GetValue<string>()?.Trim() is { Length: > 0 } v ? v : null : null;
        }
        catch (Exception ex) { Log.Warn($"VNLibrary.defaults.json not read ({ex.GetType().Name})"); return null; }
    }

    private bool PreviewChannel => string.Equals(S.Settings.UpdateChannel, "Preview", StringComparison.OrdinalIgnoreCase);

    private List<SetRow> AboutRows() =>
    [
        new SetRow { Key = "version", Label = "Installed version", Kind = SetKind.Note, Value = () => $"VN Library {InstalledVersion.ToString(3)}",
            Help = () => $"VN Library {InstalledVersion.ToString(3)} · .NET {Environment.Version} · x64 · installed in {AppContext.BaseDirectory.TrimEnd('\\')}" +
                         (UpdateRepo is { } r ? $"\nUpdates come from the Releases of github.com/{r}." : "\nNo update source is set (VNLibrary.defaults.json › updateRepo).") },
        new SetRow { Key = "updchannel", Label = "Update channel", Kind = SetKind.Choice, Options = () => ["Stable", "Preview"], Index = () => PreviewChannel ? 1 : 0,
            Choose = i => { S.Settings.UpdateChannel = i == 1 ? "Preview" : "Stable"; S.SaveSettings(); _updCheck = null; Log.Info($"Updates: channel {S.Settings.UpdateChannel}"); RefreshSetRows(); },
            Help = () => "Stable: finished releases only (recommended). Preview: also test builds, which can have rough edges." },
        new SetRow { Key = "updcheck", Label = "Check for updates", Kind = SetKind.Action, Verb = "Check", Enabled = () => !_updBusy,
            Run = () => _ = CheckUpdatesAsync("TV Settings"),
            Value = () => _updBusy && _updProgress is null ? "Checking…" : _updCheck?.Message ?? (UpdateRepo is null ? "No update source set" : null),
            Help = () => UpdateRepo is null ? "No update source is set for this copy of VN Library." : _updCheck?.Message ?? "Asks GitHub for a newer version. Nothing is downloaded until you choose to." },
        new SetRow { Key = "updnotes", Label = "What's new", Kind = SetKind.Note, Visible = () => _updCheck?.Available is not null,
            Value = () => _updCheck?.Available is { } a ? $"{a.Name}{(a.Published is { } p ? $" · {p.ToLocalTime():d MMM yyyy}" : "")}" : null,
            Help = () => _updCheck?.Available is { } a ? (a.Notes.Length > 1800 ? a.Notes[..1800].TrimEnd() + "…" : a.Notes is { Length: > 0 } n ? n : "No release notes.") : "" },
        new SetRow { Key = "updinstall", Label = "Download and install", Kind = SetKind.Action, Verb = "Install",
            Visible = () => _updCheck?.Available is not null, Enabled = () => !_updBusy,
            Value = () => _updProgress ?? (_updCheck?.Available is { } a ? $"Version {a.Version.ToString(3)}" : null),
            Run = () => _ = InstallUpdateAsync(),
            Help = () => "Downloads the update, checks it against the release's SHA-256, then closes VN Library, installs it and starts it again. Your library, settings, artwork and phone pairing are kept; the current version stays as a backup next to the installation." },
        new SetRow { Key = "updcancel", Label = "Cancel download", Kind = SetKind.Action, Verb = "Cancel", Visible = () => _updBusy && _updCts is not null,
            Run = () => _updCts?.Cancel(), Help = () => "Stops the download. Nothing is installed." },
    ];

    private async Task CheckUpdatesAsync(string how)
    {
        if (_updBusy) return;
        if (UpdateRepo is not { } repo)
        {
            _vm.SetStatus("No update source is set for this copy of VN Library (VNLibrary.defaults.json › updateRepo).");
            Log.Info($"Updates: check ({how}) without an update source");
            return;
        }
        _updBusy = true; _updProgress = null; RefreshAboutRows();
        try
        {
            _updCheck = await Updater.CheckAsync(repo, InstalledVersion, PreviewChannel, UpdateApiBase, null, CancellationToken.None);
            Log.Info($"Updates: checked {repo} ({how}, {(PreviewChannel ? "Preview" : "Stable")}): {_updCheck.Message}");
            _vm.SetStatus(_updCheck.Message, error: _updCheck.Error is not null);
        }
        finally { _updBusy = false; RefreshAboutRows(); }
    }

    private async Task InstallUpdateAsync()
    {
        if (_updBusy || _updCheck?.Available is not { } rel) return;
        _updBusy = true; _updCts = new CancellationTokenSource(); _updProgress = "Downloading…"; RefreshAboutRows();
        string? staged = null;
        try
        {
            var progress = new Progress<double>(p => { _updProgress = $"Downloading… {p:P0}"; RefreshAboutRows(); });
            staged = await Task.Run(() => Updater.StageAsync(rel, Path.Combine(S.Paths.Root, "updates"), null, progress, _updCts.Token));
            _updProgress = "Verified · installing…"; RefreshAboutRows();
        }
        catch (Exception ex) when (ex is OperationCanceledException)
        {
            Log.Info("Updates: download cancelled; nothing installed");
            _updProgress = null; _vm.SetStatus("Update cancelled. Nothing was installed.");
        }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            Log.Warn($"Updates: {rel.Version.ToString(3)} not installed: {ex.Message}");
            _updProgress = null; _vm.SetStatus($"The update wasn't installed: {ex.Message}", error: true);
        }
        finally { _updBusy = staged is not null; _updCts?.Dispose(); _updCts = null; RefreshAboutRows(); }
        if (staged is null) return;
        // hand over: the new version (from the staging folder) waits for this one to close, swaps the installation and starts again
        var install = AppContext.BaseDirectory.TrimEnd('\\');
        var args = new List<string> { "--apply-update", staged, install, Environment.ProcessId.ToString() };
        args.AddRange(App.StartArgs.Where(a => a is not ("--updated" or "--update-failed")));
        if (_tv && !args.Contains("--tv")) args.Add("--tv");
        static string Q(string x) => x.Contains(' ') || x.Length == 0 ? $"\"{x}\"" : x;
        Log.Info($"Updates: installing {rel.Version.ToString(3)} over {install}; VN Library restarts");
        S.SaveSettings();
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.Combine(staged, "VNLibrary.exe"), string.Join(' ', args.Select(Q))) { UseShellExecute = false, WorkingDirectory = staged });
        Application.Current.Shutdown();
    }

    private void RefreshAboutRows() { if (TvSettingsOpen) RefreshSetRows(); }

    /// <summary>At start: say how the last update went, and remove staged downloads that are no longer needed.</summary>
    private void AfterUpdateStart()
    {
        if (App.StartArgs.Contains("--updated")) { _vm.SetStatus($"Updated to VN Library {InstalledVersion.ToString(3)}."); Log.Info($"Updates: now running {InstalledVersion.ToString(3)} (just updated)"); }
        if (App.StartArgs.Contains("--update-failed")) _vm.SetStatus("The update couldn't be installed; this version is unchanged (details in logs\\update.log).", error: true);
        var root = Path.Combine(S.Paths.Root, "updates");
        _ = Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(20)); // the installer process from the staging folder has exited by then
            try
            {
                if (!Directory.Exists(root)) return;
                foreach (var d in Directory.GetDirectories(root))
                    if (Updater.TagVersion(Path.GetFileName(d)) is { } v && v <= InstalledVersion) Directory.Delete(d, true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn($"Updates: staged files not removed yet ({ex.Message})"); }
        });
    }
}
