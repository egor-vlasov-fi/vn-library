using System.Text.Json.Nodes;
using VNLibrary.Core;
using VNLibrary.Core.Inbox;
using VNLibrary.Services;
using VNLibrary.ViewModels;

namespace VNLibrary;

/// <summary>
/// v1.60 live activity: the game this PC is running right now, for Mini App › Account › Your PCs and (when the person's privacy
/// settings allow it) their friends. It follows the launcher's real sessions only: a launch counts once it is confirmed running
/// (the game's window, its processes alive for a while, or Steam's RunningAppID: the same confirmation as launch history, so a
/// launcher that hands off to a child process is followed by the process tracker) and ends when the play clock stops or the
/// session ends. A selected, recent or "Reading" / "Playing" title never counts. What leaves the PC is <see cref="ShareTitleNode"/>
/// (public catalog fields) plus the library id; never the executable, arguments, device name or process details.
/// </summary>
public partial class MainWindow
{
    private ActivityReporter? _activity;

    private void InitActivity()
    {
        _activity = new ActivityReporter(() => PhoneInbox.Connection is { } c ? new InboxHttpApi(c) : null);
        PhoneInbox.Changed += OnInboxChangedForActivity;
        Closed += (_, _) => { PhoneInbox.Changed -= OnInboxChangedForActivity; _activity?.Dispose(); };
        InitFriendsOverlay(); // v1.60 the in-game overlay's shortcut follows the running game
    }

    private void OnInboxChangedForActivity() { _activity?.Reset(); UpdateOverlayKey("Add from phone changed"); }

    /// <summary>Game Shelf card (true) or VN Library (false), whichever shelf is open.</summary>
    private bool IsGameShelfEntry(Guid id) => GamesActive ? _vm.Entries.Any(e => e.Id == id) : _shelfGames.Any(e => e.Id == id);

    /// <summary>A launch of <paramref name="vm"/> was confirmed running.</summary>
    private void ActivityStarted(EntryViewModel vm, string why)
    {
        if (_activity is null || DryRunLaunch) return;
        var node = ShareTitleNode(vm, IsGameShelfEntry(vm.Id));
        node["libId"] = vm.Id.ToString("N");
        Log.Info($"Activity: '{vm.Title}' running ({why})");
        _ = _activity.Started(vm.Id, node);
        UpdateOverlayKey($"'{vm.Title}' running");
    }

    /// <summary>That game's session ended (exit confirmed, never started, or the clock stopped).</summary>
    private void ActivityEnded(Guid id, string why)
    {
        if (_activity?.Current is { } cur && (string?)cur["libId"] == id.ToString("N")) Log.Info($"Activity: running game ended ({why})");
        _ = _activity?.Ended(id);
        UpdateOverlayKey("game ended");
        if (_activity?.Current is null) CloseOverlayForExit("the game ended"); // v1.60.1 no focus hand-back: the return path decides
    }
}
