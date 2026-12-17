using System.Windows;
using VNLibrary.Core;
using VNLibrary.Services;

namespace VNLibrary;

/// <summary>
/// v1.57 TV Settings › About &amp; updates. v1.59: the rows show <see cref="UpdateService"/> (shared with Desktop Settings): installed and
/// available version, What's new, Update (download with progress, Cancel), then Restart now, which says before anything closes that
/// VN Library closes, installs and opens again. Errors stay on the row with what to do next (Update again retries).
/// </summary>
public partial class MainWindow
{
    private static UpdateService Upd => UpdateService.Instance;

    private List<SetRow> AboutRows() =>
    [
        new SetRow { Key = "version", Label = "Installed version", Kind = SetKind.Note, Value = () => $"VN Library {UpdateService.InstalledText}",
            Help = () => $"VN Library {UpdateService.InstalledText} · .NET {Environment.Version} · x64 · installed in {UpdateService.InstallDir}" +
                         (UpdateService.Feed is { Repo: { } r } f ? $"\nUpdates come from the Releases of github.com/{r} ({f.Source})." : $"\nNo update source ({UpdateService.Feed.Source}).") },
        new SetRow { Key = "whatsnew", Label = "What's new in this version", Kind = SetKind.Action, Verb = "Open", Run = () => ShowWhatsNew("Settings › About"),
            Value = () => UpdateService.InstalledText, Help = () => "The release notes of the installed version (they come with the app, so they open offline too)." }, // v1.61.2
        new SetRow { Key = "updchannel", Label = "Update channel", Kind = SetKind.Choice, Options = () => ["Stable", "Preview"], Index = () => UpdateService.Preview ? 1 : 0,
            Enabled = () => !Upd.Busy && Upd.State != UpdateService.Phase.Ready,
            Choose = i => { Upd.SetChannel(i == 1); RefreshSetRows(); },
            Help = () => "Stable: finished releases only (recommended). Preview: also test builds, which can have rough edges. VN Library never installs an older version." },
        // v1.61 stays focusable while a check runs (a disabled row dropped controller focus, so the side panel kept "Checking…"
        // after the result came in); a press while checking does nothing (UpdateService.CheckAsync ignores it)
        new SetRow { Key = "updcheck", Label = "Check for updates", Kind = SetKind.Action, Verb = "Check",
            Enabled = () => Upd.State is not (UpdateService.Phase.Ready or UpdateService.Phase.Downloading),
            Visible = () => Upd.State is not (UpdateService.Phase.Downloading or UpdateService.Phase.Ready),
            Run = () => _ = Upd.CheckAsync("TV Settings"),
            Value = () => Upd.State switch
            {
                UpdateService.Phase.Checking => "Checking…",
                UpdateService.Phase.Available => $"{Upd.Available!.Version.ToString(3)} available",
                UpdateService.Phase.Current => "Up to date",
                UpdateService.Phase.Failed => Upd.Message?.StartsWith("The update couldn't", StringComparison.Ordinal) == true ? "Last update failed" : "Couldn't check",
                _ => UpdateService.Feed.Repo is null ? "No update source" : null,
            },
            Help = () => Upd.State is UpdateService.Phase.Idle ? (UpdateService.Feed.Repo is null ? "No update source is set for this copy of VN Library." : "Asks GitHub for a newer version. Nothing is downloaded until you press Update.")
                         : Upd.Message ?? "" },
        new SetRow { Key = "updnotes", Label = "What's new", Kind = SetKind.Note, Visible = () => Upd.Available is not null,
            Value = () => Upd.Available is { } a ? $"{a.Version.ToString(3)}{(a.Prerelease ? " preview" : "")}{(a.Published is { } p ? $" · {p.ToLocalTime():d MMM yyyy}" : "")}" : null,
            Help = () => Upd.Available is { } a ? $"{a.Name}\n{(a.Notes is { Length: > 0 } n ? (n.Length > 1800 ? n[..1800].TrimEnd() + "…" : n) : "No release notes.")}" : "" },
        new SetRow { Key = "updinstall", Label = "Update", Kind = SetKind.Action, Verb = "Update",
            Visible = () => Upd.Available is not null && Upd.State is not UpdateService.Phase.Ready, Enabled = () => !Upd.Busy,
            Value = () => Upd.State == UpdateService.Phase.Downloading ? Upd.Message
                          : Upd.LastWasError && Upd.Message is { } m ? m
                          : $"{UpdateService.InstalledText} → {Upd.Available!.Version.ToString(3)}",
            Run = () => _ = Upd.DownloadAsync("TV Settings"),
            Help = () => Upd.LastWasError && Upd.Message is { } m ? m
                         : $"Downloads VN Library {Upd.Available?.Version.ToString(3)} for Windows x64 and checks it against the release's SHA-256. Nothing changes until you choose Restart now." },
        new SetRow { Key = "updcancel", Label = "Cancel download", Kind = SetKind.Action, Verb = "Cancel", Visible = () => Upd.State == UpdateService.Phase.Downloading,
            Run = Upd.Cancel, Help = () => "Stops the download. Nothing is installed." },
        new SetRow { Key = "updrestart", Label = "Restart to install", Kind = SetKind.Action, Verb = "Restart now", Visible = () => Upd.State == UpdateService.Phase.Ready,
            Value = () => $"{Upd.Available?.Version.ToString(3)} downloaded and verified",
            Run = () => Upd.InstallAndRestart("TV Settings"),
            Help = () => $"VN Library closes, replaces its program files with version {Upd.Available?.Version.ToString(3)} and opens again by itself in a few seconds. " +
                         "Your library, settings, artwork and phone pairing are kept. If the new version doesn't open, the current one is put back." },
    ];

    private void RefreshAboutRows() { if (TvSettingsOpen) RefreshSetRows(); }

    /// <summary>v1.59 where focus goes when the update rows change under it (the row it was on is hidden).</summary>
    private static string UpdateRowFocus(string key, List<string> shown)
    {
        if (key is not ("updcheck" or "updinstall" or "updcancel" or "updrestart") || shown.Contains(key) && key != "updinstall") return key;
        string? to = Upd.State switch
        {
            UpdateService.Phase.Downloading => "updcancel",
            UpdateService.Phase.Ready => "updrestart",
            UpdateService.Phase.Available => "updinstall",
            _ => "updcheck",
        };
        return to is not null && shown.Contains(to) ? to : key;
    }

    /// <summary>At start: wire the update flow to the status line and Settings, and say how the last update went.</summary>
    private void AfterUpdateStart()
    {
        Upd.TvMode = () => _tv;
        Upd.Status += (text, error) => _vm.SetStatus(text, error);
        Upd.Changed += RefreshAboutRows;
        Upd.AfterStart();
    }
}
