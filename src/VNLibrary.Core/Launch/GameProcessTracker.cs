using System.Collections.Frozen;
using VNLibrary.Core.Native;

namespace VNLibrary.Core.Launch;

/// <summary>
/// Tracks the processes that make up a running game.
/// <list type="bullet">
/// <item><b>Process-tree scope</b> (standalone editions): the launched process, all of its descendants, and
/// optionally any process matching an override executable (for launchers that hand off to another exe).</item>
/// <item><b>Install-folder scope</b> (Steam editions using VN Library's remapper): Steam starts the game, so there is
/// no root process. Only processes whose image lives in the title's install folder (or exactly matches an override
/// path) and that were created after the launch are tracked. Steam's own processes are never tracked, and
/// descendants outside the install folder (a browser opened from the game, for example) are not followed.</item>
/// </list>
/// </summary>
public sealed class GameProcessTracker : IDisposable
{
    /// <summary>Steam client, web helper and overlay processes. They are never part of a game, wherever they live.</summary>
    public static readonly FrozenSet<string> SteamProcessNames = new[]
    {
        "steam.exe", "steamwebhelper.exe", "steamservice.exe", "gameoverlayui.exe", "gameoverlayui64.exe",
        "steamerrorreporter.exe", "steamerrorreporter64.exe", "steamsysinfo.exe", "streaming_client.exe",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private readonly uint _rootPid;
    private readonly string? _overrideName;   // file name, e.g. "pythonw.exe"
    private readonly string? _overridePath;   // full path when the override contains a directory
    private readonly TimeSpan _overrideWait;

    // Install-folder scope
    private readonly bool _folderScope;
    private readonly string? _installDir;     // normalized, with trailing separator
    private readonly long _notBeforeFileTime;
    private readonly Func<bool>? _keepAlive;
    private readonly TimeSpan _exitGrace, _giveUpAfter;
    private readonly Dictionary<(uint Pid, string Exe), bool> _decisions = new();
    private bool _everAlive;
    private volatile bool _hasWindow;
    private volatile bool _everWindow;
    private DateTime? _aliveSince;
    private int _confirmed;
    private bool _gaveUp;
    private DateTime _exitedUtc;
    /// <summary>Every process ever tracked (tree scope): creation time, and when it was seen gone (file time, 0 = alive).</summary>
    private readonly Dictionary<uint, (long Created, long GoneAt)> _known = new();
    private volatile string? _windowDescription;

    private readonly Dictionary<uint, long> _tracked = new(); // pid -> creation time
    private readonly Timer _timer;
    private readonly object _gate = new();
    private readonly DateTime _started = DateTime.UtcNow;
    private DateTime? _emptySince;
    private volatile FrozenSet<uint> _pids = FrozenSet<uint>.Empty;
    private int _exited;

    public event Action? Exited;
    /// <summary>
    /// Raised once (thread pool) when the game is evidently running: a visible window of a tracked process appeared, or tracked
    /// processes have been alive for <see cref="GameExit.ShortLived"/>. Launch history is recorded from this, not from the request.
    /// </summary>
    public event Action? Confirmed;

    /// <summary>Process-tree scope: the launched process and its descendants (standalone editions).</summary>
    public GameProcessTracker(int rootPid, string? overrideExe, TimeSpan? overrideWait = null)
    {
        _rootPid = (uint)rootPid;
        (_overrideName, _overridePath) = ParseOverride(overrideExe);
        _overrideWait = overrideWait ?? TimeSpan.FromSeconds(60);
        var ct = Win32.GetProcessCreationTime(_rootPid);
        _tracked[_rootPid] = ct;
        _known[_rootPid] = (ct, 0);
        _pids = new[] { _rootPid }.ToFrozenSet();
        Refresh();
        _timer = new Timer(_ => Refresh(), null, 500, 500);
    }

    private GameProcessTracker(string installDir, string? exactExe, DateTime launchedUtc, Func<bool>? keepAlive, TimeSpan exitGrace, TimeSpan giveUpAfter)
    {
        _folderScope = true;
        _installDir = NormalizeDir(installDir);
        (_overrideName, _overridePath) = ParseOverride(exactExe);
        _notBeforeFileTime = launchedUtc.AddSeconds(-1).ToFileTimeUtc();
        _keepAlive = keepAlive;
        _exitGrace = exitGrace;
        _giveUpAfter = giveUpAfter;
        Refresh();
        _timer = new Timer(_ => Refresh(), null, 500, 500);
    }

    /// <summary>
    /// Install-folder scope for a game Steam starts. <paramref name="exactExe"/> (a full path) narrows tracking to
    /// that one executable, for titles whose launcher lives next to the game. <paramref name="keepAlive"/> reports
    /// whether Steam still considers the title running (RunningAppID), so a launcher hand-off isn't taken as exit.
    /// </summary>
    public static GameProcessTracker ForInstallFolder(string installDir, string? exactExe, DateTime launchedUtc,
        Func<bool>? keepAlive = null, TimeSpan? exitGrace = null, TimeSpan? giveUpAfter = null) =>
        new(installDir, exactExe, launchedUtc, keepAlive, exitGrace ?? TimeSpan.FromSeconds(3), giveUpAfter ?? TimeSpan.FromMinutes(3));

    public IReadOnlyCollection<uint> TrackedPids => _pids;
    public bool HasExited => _exited != 0;
    public bool IsInstallFolderScope => _folderScope;
    /// <summary>Install-folder scope: a visible top-level window of a tracked process has been seen.</summary>
    public bool HasGameWindow => !_folderScope || _hasWindow;
    public string? GameWindowDescription => _windowDescription;
    /// <summary>A visible top-level window of a tracked process was seen at some point in the session.</summary>
    public bool EverHadWindow => _everWindow;
    public bool IsConfirmed => _confirmed != 0;
    public DateTime StartedUtc => _started;
    /// <summary>How the session ended; meaningful once <see cref="HasExited"/> is true (after <see cref="Exited"/>).</summary>
    public GameExitKind ExitKind => GameExit.Classify(_gaveUp, _everWindow, _exitedUtc - _started);
    public TimeSpan Lifetime => (_exited != 0 && _exitedUtc != default ? _exitedUtc : DateTime.UtcNow) - _started;

    /// <summary>Cheap check suitable for every input tick.</summary>
    /// <remarks>v1.38: always the real foreground window, never a verification stand-in: controller input is injected on
    /// this answer.</remarks>
    public bool IsForeground()
    {
        var hwnd = Win32.GetForegroundWindowRaw();
        if (hwnd == 0) return false;
        Win32.GetWindowThreadProcessId(hwnd, out var fg);
        if (fg == 0 || !_pids.Contains(fg)) return false;
        if (!_folderScope) return true;
        // Steam scope: the remapper stays idle until the game window has been identified, and only a visible
        // game window counts (not a hidden helper or tool window that happens to hold focus).
        return _hasWindow && Win32.IsWindowVisible(hwnd) && !Win32.IsToolWindow(hwnd);
    }

    /// <summary>v1.38 the game's main window right now (0 = none shown; <paramref name="minimized"/> when only a minimized one
    /// exists). Enumerates top-level windows: for the focus watch (4 Hz) and single commands, not for every input tick.</summary>
    public nint CurrentWindow(out bool minimized) => Win32.FindGameWindow(_pids, out minimized);

    public void Refresh()
    {
        if (_exited != 0) return;
        lock (_gate)
        {
            var procs = Win32.SnapshotProcesses();
            var alive = procs.ToDictionary(p => p.Pid, p => p);

            // Drop dead processes, and PIDs that were reused by an unrelated process. Tree scope remembers when each was
            // seen gone, so a child started by a launcher that has already exited is still followed (v1.14).
            long nowFt = DateTime.UtcNow.ToFileTimeUtc();
            foreach (var pid in _tracked.Keys.ToList())
            {
                bool gone = !alive.ContainsKey(pid);
                if (!gone)
                {
                    var ct = Win32.GetProcessCreationTime(pid);
                    gone = ct != 0 && _tracked[pid] != 0 && ct != _tracked[pid];
                }
                if (!gone) continue;
                if (_known.TryGetValue(pid, out var k) && k.GoneAt == 0) _known[pid] = (k.Created, nowFt);
                _tracked.Remove(pid);
            }

            if (_folderScope) AddFolderScoped(procs);
            else AddTreeScoped(procs);

            _pids = _tracked.Keys.ToFrozenSet();
            UpdateWindow();
            CheckConfirmed();
            CheckExit();
        }
    }

    private void AddTreeScoped(List<Win32.ProcInfo> procs)
    {
        // Add descendants (children created after their tracked parent), including children of a tracked process that has
        // already exited (a launcher stub that starts the game and quits within one poll).
        bool added;
        do
        {
            added = false;
            foreach (var p in procs)
            {
                if (_tracked.ContainsKey(p.Pid) || p.Pid == p.ParentPid || !_known.TryGetValue(p.ParentPid, out var parent)) continue;
                if (_known.TryGetValue(p.Pid, out var self) && self.GoneAt != 0) continue; // a gone process' reused pid
                var ct = Win32.GetProcessCreationTime(p.Pid);
                if (!IsChildOf(ct, parent.Created, parent.GoneAt)) continue;
                _tracked[p.Pid] = ct;
                _known[p.Pid] = (ct, 0);
                added = true;
            }
        } while (added);

        // Override executable, if configured.
        if (_overrideName is not null)
        {
            foreach (var p in procs)
            {
                if (_tracked.ContainsKey(p.Pid) || !string.Equals(p.ExeName, _overrideName, StringComparison.OrdinalIgnoreCase)) continue;
                if (_overridePath is not null)
                {
                    var full = Win32.GetProcessImagePath(p.Pid);
                    if (full is null || !string.Equals(Path.GetFullPath(full), _overridePath, StringComparison.OrdinalIgnoreCase)) continue;
                }
                var oct = Win32.GetProcessCreationTime(p.Pid);
                _tracked[p.Pid] = oct;
                _known[p.Pid] = (oct, 0);
            }
        }
    }

    /// <summary>
    /// Tree scope: a process whose parent pid is a known (possibly exited) game process is its child only if it was created after
    /// that parent and, for an exited parent, no later than shortly after it was seen gone (so a reused pid's children aren't adopted).
    /// </summary>
    internal static bool IsChildOf(long childCreated, long parentCreated, long parentGoneAt)
    {
        if (childCreated != 0 && parentCreated != 0 && childCreated < parentCreated) return false; // parent PID was reused
        if (parentGoneAt != 0 && (childCreated == 0 || childCreated > parentGoneAt + TimeSpan.FromSeconds(1).Ticks)) return false;
        return true;
    }

    private void AddFolderScoped(List<Win32.ProcInfo> procs)
    {
        // Forget decisions for PIDs that no longer exist so a reused PID is evaluated afresh.
        var live = procs.Select(p => (p.Pid, p.ExeName)).ToHashSet();
        foreach (var k in _decisions.Keys.Where(k => !live.Contains(k)).ToList()) _decisions.Remove(k);

        foreach (var p in procs)
        {
            if (_tracked.ContainsKey(p.Pid)) continue;
            var key = (p.Pid, p.ExeName);
            if (_decisions.TryGetValue(key, out var known) && !known) continue;
            var ct = Win32.GetProcessCreationTime(p.Pid);
            bool match = InFolderScope(p.ExeName, () => Win32.GetProcessImagePath(p.Pid), ct);
            _decisions[key] = match;
            if (match) _tracked[p.Pid] = ct;
        }
    }

    /// <summary>The install-folder scope rule, shared with tests.</summary>
    internal bool InFolderScope(string exeName, Func<string?> imagePath, long creationFileTime)
    {
        if (SteamProcessNames.Contains(exeName)) return false;
        if (_overrideName is not null && !string.Equals(exeName, _overrideName, StringComparison.OrdinalIgnoreCase)) return false;
        if (creationFileTime == 0 || creationFileTime < _notBeforeFileTime) return false; // started before this launch, or unreadable
        string? full;
        try { full = imagePath() is string s ? Path.GetFullPath(s) : null; } catch { full = null; }
        if (full is null) return false;
        if (_overridePath is not null) return string.Equals(full, _overridePath, StringComparison.OrdinalIgnoreCase);
        return _installDir is not null && full.StartsWith(_installDir, StringComparison.OrdinalIgnoreCase);
    }

    private void UpdateWindow()
    {
        if (_pids.Count == 0) { _hasWindow = false; return; }
        if (!_folderScope && _everWindow) return; // tree scope only needs to know a window appeared once
        var w = Win32.FindVisibleTopLevelWindow(_pids);
        _hasWindow = w != 0;
        if (w != 0) _everWindow = true;
        if (w != 0 && _windowDescription is null)
        {
            Win32.GetWindowThreadProcessId(w, out var pid);
            var path = Win32.GetProcessImagePath(pid);
            _windowDescription = $"\"{Win32.GetWindowTitle(w)}\" ({(path is null ? "?" : Path.GetFileName(path))}, pid {pid})";
            Log.Info($"Game window identified: {_windowDescription}");
        }
    }

    private void CheckConfirmed()
    {
        if (_confirmed != 0) return;
        if (_tracked.Count > 0) _aliveSince ??= DateTime.UtcNow; else _aliveSince = null;
        bool running = _everWindow || (_aliveSince is { } since && DateTime.UtcNow - since >= GameExit.ShortLived);
        if (!running || Interlocked.Exchange(ref _confirmed, 1) != 0) return;
        Log.Info(_everWindow ? $"Game confirmed running: window {_windowDescription ?? "seen"}" : $"Game confirmed running: processes alive for {GameExit.ShortLived.TotalSeconds:0} s");
        ThreadPool.QueueUserWorkItem(_ => Confirmed?.Invoke());
    }

    private void CheckExit()
    {
        if (_folderScope)
        {
            bool steamSaysRunning = false;
            try { steamSaysRunning = _keepAlive?.Invoke() ?? false; } catch { }
            bool alive = _tracked.Count > 0 || steamSaysRunning;
            if (alive) { _everAlive = true; _emptySince = null; return; }
            _emptySince ??= DateTime.UtcNow;
            bool ended = _everAlive ? DateTime.UtcNow - _emptySince.Value >= _exitGrace : DateTime.UtcNow - _started >= _giveUpAfter;
            if (ended)
            {
                _gaveUp = !_everAlive;
                SignalExit(_everAlive ? "Steam game has exited" : "Steam game never appeared; giving up");
            }
            return;
        }

        if (_tracked.Count == 0)
        {
            _emptySince ??= DateTime.UtcNow;
            // With an override, give a launcher stub time to hand off to the real game.
            var wait = _overrideName is not null ? _overrideWait : TimeSpan.FromSeconds(1.5);
            if (DateTime.UtcNow - _emptySince.Value >= wait && DateTime.UtcNow - _started > TimeSpan.FromSeconds(1))
                SignalExit($"Game process tree for pid {_rootPid} has exited");
        }
        else _emptySince = null;
    }

    private void SignalExit(string why)
    {
        if (Interlocked.Exchange(ref _exited, 1) != 0) return;
        _exitedUtc = DateTime.UtcNow;
        _timer?.Change(Timeout.Infinite, Timeout.Infinite);
        _hasWindow = false;
        Log.Info($"{why} ({ExitKind}; ran {(_exitedUtc - _started).TotalSeconds:0} s, window {(_everWindow ? "seen" : "never seen")})");
        ThreadPool.QueueUserWorkItem(_ => Exited?.Invoke());
    }

    public string Describe()
    {
        lock (_gate)
            return string.Join(", ", _tracked.Keys.Select(pid =>
            {
                var path = Win32.GetProcessImagePath(pid);
                return $"{(path is null ? "?" : Path.GetFileName(path))} ({pid})";
            }));
    }

    public void Dispose()
    {
        Interlocked.Exchange(ref _exited, 1);
        _timer.Dispose();
    }

    private static (string? Name, string? Path) ParseOverride(string? overrideExe)
    {
        if (string.IsNullOrWhiteSpace(overrideExe)) return (null, null);
        var o = overrideExe.Trim().Trim('"');
        var name = System.IO.Path.GetFileName(o);
        string? path = null;
        if (!string.IsNullOrEmpty(System.IO.Path.GetDirectoryName(o)))
        {
            try { path = System.IO.Path.GetFullPath(o); } catch { }
        }
        return (name, path);
    }

    public static string NormalizeDir(string dir)
    {
        var full = Path.GetFullPath(dir.Trim().Trim('"'));
        return full.EndsWith(Path.DirectorySeparatorChar) ? full : full + Path.DirectorySeparatorChar;
    }
}
