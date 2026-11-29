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
    private volatile string? _windowDescription;

    private readonly Dictionary<uint, long> _tracked = new(); // pid -> creation time
    private readonly Timer _timer;
    private readonly object _gate = new();
    private readonly DateTime _started = DateTime.UtcNow;
    private DateTime? _emptySince;
    private volatile FrozenSet<uint> _pids = FrozenSet<uint>.Empty;
    private int _exited;

    public event Action? Exited;

    /// <summary>Process-tree scope: the launched process and its descendants (standalone editions).</summary>
    public GameProcessTracker(int rootPid, string? overrideExe, TimeSpan? overrideWait = null)
    {
        _rootPid = (uint)rootPid;
        (_overrideName, _overridePath) = ParseOverride(overrideExe);
        _overrideWait = overrideWait ?? TimeSpan.FromSeconds(60);
        var ct = Win32.GetProcessCreationTime(_rootPid);
        _tracked[_rootPid] = ct;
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

    /// <summary>Cheap check suitable for every input tick.</summary>
    public bool IsForeground()
    {
        var hwnd = Win32.GetForegroundWindow();
        if (hwnd == 0) return false;
        Win32.GetWindowThreadProcessId(hwnd, out var fg);
        if (fg == 0 || !_pids.Contains(fg)) return false;
        if (!_folderScope) return true;
        // Steam scope: the remapper stays idle until the game window has been identified, and only a visible
        // game window counts (not a hidden helper or tool window that happens to hold focus).
        return _hasWindow && Win32.IsWindowVisible(hwnd) && !Win32.IsToolWindow(hwnd);
    }

    public void Refresh()
    {
        if (_exited != 0) return;
        lock (_gate)
        {
            var procs = Win32.SnapshotProcesses();
            var alive = procs.ToDictionary(p => p.Pid, p => p);

            // Drop dead processes, and PIDs that were reused by an unrelated process.
            foreach (var pid in _tracked.Keys.ToList())
            {
                if (!alive.ContainsKey(pid)) { _tracked.Remove(pid); continue; }
                var ct = Win32.GetProcessCreationTime(pid);
                if (ct != 0 && _tracked[pid] != 0 && ct != _tracked[pid]) _tracked.Remove(pid);
            }

            if (_folderScope) AddFolderScoped(procs);
            else AddTreeScoped(procs);

            _pids = _tracked.Keys.ToFrozenSet();
            if (_folderScope) UpdateWindow();
            CheckExit();
        }
    }

    private void AddTreeScoped(List<Win32.ProcInfo> procs)
    {
        // Add descendants (children created after their tracked parent).
        bool added;
        do
        {
            added = false;
            foreach (var p in procs)
            {
                if (_tracked.ContainsKey(p.Pid) || !_tracked.TryGetValue(p.ParentPid, out var parentCt)) continue;
                var ct = Win32.GetProcessCreationTime(p.Pid);
                if (ct != 0 && parentCt != 0 && ct < parentCt) continue; // parent PID was reused
                _tracked[p.Pid] = ct;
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
                _tracked[p.Pid] = Win32.GetProcessCreationTime(p.Pid);
            }
        }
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
        var w = Win32.FindVisibleTopLevelWindow(_pids);
        _hasWindow = w != 0;
        if (w != 0 && _windowDescription is null)
        {
            Win32.GetWindowThreadProcessId(w, out var pid);
            var path = Win32.GetProcessImagePath(pid);
            _windowDescription = $"\"{Win32.GetWindowTitle(w)}\" ({(path is null ? "?" : Path.GetFileName(path))}, pid {pid})";
            Log.Info($"Game window identified: {_windowDescription}");
        }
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
            if (ended) SignalExit(_everAlive ? "Steam game has exited" : "Steam game never appeared; giving up");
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
        _timer?.Change(Timeout.Infinite, Timeout.Infinite);
        _hasWindow = false;
        Log.Info(why);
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
