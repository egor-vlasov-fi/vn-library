namespace VNLibrary.Core;

/// <summary>
/// Decides when an unhandled UI exception gets a dialog. Every exception is logged by the caller; this only keeps the
/// dialog from flooding the screen: a layout exception repeats on every WM_SIZE of a drag, and a modal MessageBox pumps
/// messages, so without a gate each new layout pass opened another nested dialog (v1.9 resize, 34 dialogs in 1 s).
/// Rules: never more than one dialog at a time; nothing modal while the window is being moved or resized (one dialog is
/// shown when the drag ends); the same error isn't shown again within <see cref="QuietPeriod"/> of the last one.
/// Pure logic (time is passed in) so it can be unit tested.
/// </summary>
public sealed class UiErrorGate
{
    public static readonly TimeSpan QuietPeriod = TimeSpan.FromSeconds(30);

    private readonly Dictionary<string, DateTime> _lastShown = new();
    private string? _pendingMessage, _pendingKey;

    public bool DialogOpen { get; private set; }
    public bool InSizeMove { get; private set; }
    /// <summary>Errors logged but not shown since the last dialog (reported in the log when the next dialog opens).</summary>
    public int Suppressed { get; private set; }

    public static string KeyOf(Exception ex)
    {
        var frame = ex.StackTrace?.Split('\n', 2)[0].Trim() ?? "";
        return $"{ex.GetType().FullName}|{ex.Message}|{frame}";
    }

    /// <summary>Returns true when the caller should show a dialog now (and must call <see cref="DialogClosed"/> after).</summary>
    public bool ShouldShow(string key, string message, DateTime now)
    {
        if (DialogOpen || RecentlyShown(key, now))
        {
            Suppressed++;
            return false;
        }
        if (InSizeMove)
        {
            Suppressed++;
            _pendingKey ??= key;
            _pendingMessage ??= message;
            return false;
        }
        DialogOpen = true;
        _lastShown[key] = now;
        return true;
    }

    public void DialogClosed(DateTime now)
    {
        DialogOpen = false;
        Suppressed = 0;
    }

    public void EnterSizeMove() => InSizeMove = true;

    /// <summary>Ends a move/resize. Returns the message to show for errors deferred during it, if any (then a dialog is open).</summary>
    public string? ExitSizeMove(DateTime now)
    {
        InSizeMove = false;
        var (key, msg) = (_pendingKey, _pendingMessage);
        _pendingKey = _pendingMessage = null;
        if (key is null || msg is null || DialogOpen || RecentlyShown(key, now)) return null;
        DialogOpen = true;
        _lastShown[key] = now;
        return msg;
    }

    private bool RecentlyShown(string key, DateTime now) => _lastShown.TryGetValue(key, out var t) && now - t < QuietPeriod;
}
