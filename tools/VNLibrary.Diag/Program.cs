using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using VNLibrary.Core.Input;
using VNLibrary.Core.Launch;
using VNLibrary.Core.Models;
using VNLibrary.Core.Steam;

// Verification harness for VN Library. Not shipped with the app.
//   scan [steamRoot]                       read-only scan of the real Steam install
//   steam-verify <appid> [--close-after s] hand AppID to Steam and confirm what Steam reports
//   remap-e2e --exe <path> [--track exe] [--out dir]
//                                          launch a local game directly and drive the real remapper +
//                                          SendInput with a scripted gamepad, checking key state.
//   gamepads [seconds]                     list controllers SDL sees

return args.FirstOrDefault() switch
{
    "scan" => Scan(args.Skip(1).FirstOrDefault()),
    "steam-verify" => SteamVerify(int.Parse(args[1]), Opt(args, "--close-after") is string s ? int.Parse(s) : 0),
    "remap-e2e" => await RemapE2E(Opt(args, "--exe")!, Opt(args, "--track"), Opt(args, "--out") ?? Path.Combine(Path.GetTempPath(), "vnlib-e2e")),
    "gamepads" => Gamepads(args.Length > 1 ? int.Parse(args[1]) : 3),
    "labels" => Labels(args.Length > 1 ? int.Parse(args[1]) : 3),
    "steam-remap-e2e" => await SteamRemapE2E(int.Parse(args[1]), Opt(args, "--out") ?? Path.Combine(Path.GetTempPath(), "vnlib-e2e")),
    "probe" => await Probe(),
    "ui-check" => UiCheck(args.Skip(1).ToArray()),
    "quit-test" => await QuitTest(Opt(args, "--exe")!, Opt(args, "--mode") ?? "dpad", int.Parse(Opt(args, "--downs") ?? "6")),
    "discover-compare" => await DiscoverCompare(args.Skip(1).ToArray()),
    "dl" => await Dl(args[1]),
    "games-search" => await GamesSearch(string.Join(' ', args.Skip(1))),
    "games-fetch" => await GamesFetch(args[1], args.Length > 2 ? args[2] : null),
    _ => Usage(),
};

// v1.45 Game Shelf catalog, live
static async Task<int> GamesSearch(string q)
{
    using var c = new VNLibrary.Core.Games.GameCatalog();
    foreach (var h in await c.SearchAsync(q)) Console.WriteLine($"{h.Id,-22} {h.Label,-50} pc={h.OnPc} also=[{string.Join(",", h.AlsoIds)}] {h.Note}");
    return 0;
}

static async Task<int> GamesFetch(string id, string? dir)
{
    using var c = new VNLibrary.Core.Games.GameCatalog();
    var i = await c.FetchAsync(id);
    if (i is null) { Console.WriteLine("no info"); return 1; }
    Console.WriteLine($"{i.Id} | {i.Title} | {i.Year} | {i.Kind} | dev {i.Developer} | steam {i.SteamAppId} | wp {i.WikipediaTitle} | pc {i.OnPc}");
    Console.WriteLine($"cover {i.CoverUrl}");
    Console.WriteLine($"shots {i.Shots.Count}: {string.Join(" ", i.Shots.Take(3).Select(s => s.Url))}");
    Console.WriteLine((i.Description ?? "").Length + " chars: " + (i.Description ?? "")[..Math.Min(220, (i.Description ?? "").Length)].Replace('\n', '/'));
    if (dir is not null) { int n = await c.DownloadPicturesAsync(i, dir, Path.Combine(dir, VNLibrary.Core.Games.GameIds.Folder(i.Id))); Console.WriteLine($"downloaded {n}: cover {i.CoverFile}"); }
    return 0;
}

static async Task<int> Dl(string url)
{
    using var client = new VNLibrary.Core.Vndb.VndbClient();
    if (Environment.GetEnvironmentVariable("DL_API_FIRST") == "1") { var v = await client.GetVnAsync("v4"); Console.WriteLine($"api first: {v?.Title}"); }
    var sw = Stopwatch.StartNew();
    var path = Path.Combine(Path.GetTempPath(), "vnl-dl-" + Guid.NewGuid().ToString("N") + ".jpg");
    try { await client.DownloadAsync(url, path); Console.WriteLine($"ok {new FileInfo(path).Length} bytes in {sw.ElapsedMilliseconds} ms"); File.Delete(path); return 0; }
    catch (Exception ex) { Console.WriteLine($"failed after {sw.ElapsedMilliseconds} ms: {ex.GetType().Name} {ex.Message} {ex.InnerException?.Message}"); return 1; }
}

// v1.31: live VNDB comparison of Discover searches (no tags / Mystery / Romance / both; From library and Filters only).
//   discover-compare <refVnId|-> [--owned v4,v3144] [--all] [--out file]
static async Task<int> DiscoverCompare(string[] a)
{
    using var client = new VNLibrary.Core.Vndb.VndbClient();
    var svc = new VNLibrary.Core.Vndb.VndbDiscoveryService(client);
    string? refId = a.FirstOrDefault() is { } r && r != "-" ? r : null;
    var owned = (Opt(a, "--owned") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
    var mystery = VNLibrary.Core.Vndb.DiscoverTagCatalog.Suggested[0];
    var romance = VNLibrary.Core.Vndb.DiscoverTagCatalog.Suggested[1];
    var sets = new (string Name, VNLibrary.Core.Vndb.DiscoverTag[] Tags)[] { ("none", []), ("Mystery", [mystery]), ("Romance", [romance]), ("Mystery+Romance", [mystery, romance]) };
    var modes = Array.IndexOf(a, "--all") >= 0 ? new[] { VNLibrary.Core.Vndb.TagMatch.Any, VNLibrary.Core.Vndb.TagMatch.All } : new[] { VNLibrary.Core.Vndb.TagMatch.Any };
    var sb = new StringBuilder();
    var lists = new Dictionary<string, List<string>>();
    foreach (var src in refId is null ? new string?[] { null } : new string?[] { refId, null })
    foreach (var mode in modes)
    foreach (var (name, tags) in sets)
    {
        if (src is null && tags.Length == 0) continue; // filters only needs something to go on
        if (tags.Length < 2 && mode == VNLibrary.Core.Vndb.TagMatch.All) continue;
        var req = new VNLibrary.Core.Vndb.DiscoverRequest { ReferenceIds = src is null ? [] : [src], Tags = tags, TagMode = mode, OwnedIds = owned };
        var trace = new List<string>();
        var (refs, res, cached) = await svc.RunAsync(req, CancellationToken.None, null, trace.Add);
        string label = $"{(src is null ? "Filters only" : $"From {src}")} | {name} | {mode}";
        sb.AppendLine($"=== {label}  key={req.Key} cached={cached} results={res.Count}");
        foreach (var t in trace) sb.AppendLine("  query: " + t);
        int i = 0;
        foreach (var x in res)
        {
            var direct = tags.Where(t => x.Vn.Tags.Any(vt => vt.Id == t.Id && vt.Spoiler == 0 && !vt.Lie)).Select(t => $"{t.Name}:{x.Vn.Tags.First(vt => vt.Id == t.Id).Rating:0.0}");
            sb.AppendLine($"  {++i,2}. {x.Vn.Id,-7} {x.Score,6:0.00}  {Trunc(x.Vn.Title, 38),-38} direct[{string.Join(" ", direct)}]  {x.Reason}");
        }
        if (VNLibrary.Core.Vndb.VndbDiscovery.TagConstraint(tags, mode) is { } need && res.Count > 0)
        {
            var ids = new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonNode[] { "or" }.Concat(res.Select(x => (System.Text.Json.Nodes.JsonNode)new System.Text.Json.Nodes.JsonArray("id", "=", x.Vn.Id))).ToArray());
            var ok = await client.DiscoverAsync(VNLibrary.Core.Vndb.VndbDiscovery.Require(ids, need), "id,title", 100, CancellationToken.None);
            var bad = res.Select(x => x.Vn.Id).Except(ok.Select(o => o.Id)).ToList();
            sb.AppendLine($"  VERIFY server-side tag {mode}: {ok.Count}/{res.Count} satisfy{(bad.Count > 0 ? "; NOT: " + string.Join(",", bad) : "")}");
        }
        lists[label] = res.Select(x => x.Vn.Id).ToList();
    }
    sb.AppendLine("=== Overlap (shared ids, same order prefix) ===");
    var keys = lists.Keys.ToList();
    for (int p = 0; p < keys.Count; p++)
        for (int q = p + 1; q < keys.Count; q++)
        {
            var A = lists[keys[p]]; var B = lists[keys[q]];
            int shared = A.Intersect(B).Count(), prefix = A.Zip(B).TakeWhile(z => z.First == z.Second).Count();
            sb.AppendLine($"  {keys[p]}  vs  {keys[q]}: {shared}/{Math.Max(A.Count, B.Count)} shared, identical first {prefix}");
        }
    Console.Write(sb.ToString());
    if (Opt(a, "--out") is string o) File.WriteAllText(o, sb.ToString());
    return 0;
    static string Trunc(string s, int n) => s.Length <= n ? s : s[..(n - 1)] + "…";
}

// v1.21: run the game-UI detector on image files (same small greyscale analysis as the app; System.Drawing decode here).
static int UiCheck(string[] files)
{
    foreach (var f in files)
    {
        using var src = new System.Drawing.Bitmap(f);
        int w = 320, h = Math.Max(1, src.Height * 320 / src.Width);
        using var small = new System.Drawing.Bitmap(src, new System.Drawing.Size(w, h));
        var data = small.LockBits(new System.Drawing.Rectangle(0, 0, w, h), System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        var px = new byte[w * h * 4];
        for (int y = 0; y < h; y++) System.Runtime.InteropServices.Marshal.Copy(data.Scan0 + y * data.Stride, px, y * w * 4, w * 4);
        small.UnlockBits(data);
        var r = VNLibrary.Core.Models.GameUiDetector.Analyze(px, w, h);
        Console.WriteLine($"{(r.HasUi ? "UI   " : "clean")} top {r.UiTop:0.000} score {r.Score,6:0.00}  {Path.GetFileName(f)} ({src.Width}x{src.Height})");
        var busy = VNLibrary.Core.Models.GameUiDetector.RowDetail(VNLibrary.Core.Models.GameUiDetector.Luminance(px, w, h), w, h);
        Console.WriteLine("   " + string.Join(" ", Enumerable.Range(0, 20).Select(i => { int a = h * i / 20, b = h * (i + 1) / 20; return busy[a..b].Average().ToString("0.000"); })));
    }
    return 0;
}


static string? Opt(string[] a, string name) { int i = Array.IndexOf(a, name); return i >= 0 && i + 1 < a.Length ? a[i + 1] : null; }
static int Usage() { Console.WriteLine("usage: scan | steam-verify <appid> | steam-remap-e2e <appid> | remap-e2e --exe <path> | probe | gamepads | labels [s]"); return 2; }

static int Scan(string? root)
{
    root ??= SteamLocator.Detect();
    Console.WriteLine($"Steam root: {root ?? "(not found)"}");
    if (root is null) return 1;
    var r = SteamLibraryScanner.Scan(root);
    Console.WriteLine($"Libraries ({r.Libraries.Count}):"); r.Libraries.ForEach(l => Console.WriteLine($"  {l}"));
    Console.WriteLine($"Apps ({r.Apps.Count}):");
    foreach (var a in r.Apps)
        Console.WriteLine($"  {a.AppId,8}  {a.Name}  [{(a.FullyInstalled ? "installed" : "not fully installed")}{(a.IsTool ? ", tool" : "")}{(a.InstallFolderExists ? "" : ", folder missing")}]  {a.InstallPath}");
    Console.WriteLine($"Warnings ({r.Warnings.Count}):"); r.Warnings.ForEach(w => Console.WriteLine($"  {w}"));
    return 0;
}

static int Gamepads(int seconds)
{
    var svc = GamepadService.Shared;
    using var lease = svc.Acquire();
    var end = DateTime.Now.AddSeconds(seconds);
    while (DateTime.Now < end) Thread.Sleep(200);
    var st = svc.Status;
    Console.WriteLine($"Backend: {st.Backend}  running={st.Running}  connected={st.Connected}  device={st.DeviceName ?? "-"}  error={st.Error ?? "-"}");
    return 0;
}

static int SteamVerify(int appId, int closeAfter)
{
    var root = SteamLocator.Detect();
    Console.WriteLine($"Steam root: {root}; protocol registered: {SteamLauncher.IsProtocolRegistered()}; client running: {SteamLauncher.IsClientRunning()}");
    Console.WriteLine($"RunningAppID before: {SteamLauncher.GetRunningAppId()}");
    var app = root is null ? null : SteamLibraryScanner.Scan(root).Apps.FirstOrDefault(a => a.AppId == appId);
    Console.WriteLine($"Manifest: {app?.Name} -> {app?.InstallPath}");
    var sw = Stopwatch.StartNew();
    SteamLauncher.Launch(appId, root);
    Console.WriteLine($"Launched {SteamLauncher.RunUri(appId)}");

    int seen = 0;
    while (sw.Elapsed < TimeSpan.FromSeconds(120))
    {
        seen = SteamLauncher.GetRunningAppId();
        if (seen == appId) break;
        Thread.Sleep(500);
    }
    Console.WriteLine(seen == appId
        ? $"PASS Steam reports RunningAppID={seen} after {sw.Elapsed.TotalSeconds:0.0}s"
        : $"FAIL Steam RunningAppID={seen} (expected {appId})");

    // Find the game's processes: anything running from the install folder.
    Thread.Sleep(3000);
    var steamPids = Process.GetProcessesByName("steam").Select(p => p.Id).ToHashSet();
    var gameProcs = new List<(Process P, string Path, int Parent)>();
    if (app is not null)
        foreach (var p in Process.GetProcesses())
        {
            string? path = null;
            try { path = p.MainModule?.FileName; } catch { }
            if (path is not null && path.StartsWith(app.InstallPath, StringComparison.OrdinalIgnoreCase))
                gameProcs.Add((p, path, ParentPid(p.Id)));
        }
    foreach (var (p, path, parent) in gameProcs)
    {
        Console.WriteLine($"  game process {p.Id} {Path.GetFileName(path)} parent={parent}{(steamPids.Contains(parent) ? " (steam.exe)" : "")}  window=\"{p.MainWindowTitle}\"");
    }
    Console.WriteLine($"Steam overlay/game-session helpers: {string.Join(", ", Process.GetProcesses().Where(p => p.ProcessName.StartsWith("GameOverlayUI", StringComparison.OrdinalIgnoreCase)).Select(p => $"{p.ProcessName}({p.Id})"))}");

    if (closeAfter > 0)
    {
        Thread.Sleep(closeAfter * 1000);
        foreach (var (p, _, _) in gameProcs) { try { p.CloseMainWindow(); } catch { } }
        Thread.Sleep(3000);
        foreach (var (p, _, _) in gameProcs) { try { if (!p.HasExited) p.Kill(true); } catch { } }
        Thread.Sleep(3000);
        Console.WriteLine($"Closed game; RunningAppID now {SteamLauncher.GetRunningAppId()}");
    }
    return seen == appId ? 0 : 1;
}


// Real controller: what SDL reports and which labels VN Library shows. Press buttons within the window to see them.
static int Labels(int seconds)
{
    var svc = GamepadService.Shared;
    using var lease = svc.Acquire();
    var end = DateTime.Now.AddSeconds(seconds);
    PadButton? last = null;
    while (DateTime.Now < end)
    {
        Thread.Sleep(50);
        var st = svc.Status;
        if (st.LastButton != last && st.LastButton is PadButton b) { last = b; Console.WriteLine($"  pressed {b} -> \"{PadNames.Label(b, st.Layout)}\""); }
    }
    var s = svc.Status;
    Console.WriteLine($"device={s.DeviceName ?? "-"} connected={s.Connected} layout={s.Layout}");
    foreach (var b in new[] { PadButton.South, PadButton.East, PadButton.West, PadButton.North, PadButton.Start, PadButton.Back, PadButton.Guide })
        Console.WriteLine($"  {b,-8} stored id \"{b}\"  shown \"{PadNames.Label(b, s.Layout)}\"  generic \"{PadNames.Label(b)}\"");
    return s.Connected && s.Layout != PadLayout.Generic ? 0 : 1;
}

// Steam edition in VN Library mode: Steam starts the game by AppID; the remapper finds it by install folder.
static async Task<int> SteamRemapE2E(int appId, string outDir)
{
    Directory.CreateDirectory(outDir);
    Native.SetProcessDpiAwarenessContext(-4);
    int failures = 0;
    void Check(bool ok, string what) { Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {what}"); if (!ok) failures++; }

    var root = SteamLocator.Detect();
    var app = root is null ? null : SteamLibraryScanner.Scan(root).Apps.FirstOrDefault(a => a.AppId == appId);
    if (app is null) { Console.WriteLine($"AppID {appId} is not installed"); return 2; }
    Check(SteamLauncher.GetRunningAppId() == 0, $"no Steam game running before the test (RunningAppID {SteamLauncher.GetRunningAppId()})");

    var pad = new ScriptedPad();
    var svc = new GamepadService(() => pad);
    var sink = new RecordingSink(new SendInputSink());
    var entry = new LibraryEntry { Title = app.Name, Source = EntrySource.Steam, SteamAppId = appId, SteamInstallDir = app.InstallPath, SteamControllerMode = SteamControllerMode.VnLibrary };

    var launched = DateTime.UtcNow;
    SteamLauncher.Launch(appId, root);
    Console.WriteLine($"Handed {SteamLauncher.RunUri(appId)} to Steam; install folder {app.InstallPath}");
    using var session = GameSession.AttachSteam(entry, ControllerProfile.CreateStarter(), launched, () => SteamLauncher.GetRunningAppId() == appId, sink, svc);

    // Hold a button while the game is still starting: nothing may be injected before the window is identified.
    pad.Hold(PadButton.DpadDown);
    var sw = Stopwatch.StartNew();
    bool sawRunningId = false;
    while (sw.Elapsed < TimeSpan.FromSeconds(90) && !session.GameWindowFound)
    {
        sawRunningId |= SteamLauncher.GetRunningAppId() == appId;
        await Task.Delay(100);
    }
    sawRunningId |= SteamLauncher.GetRunningAppId() == appId;
    Check(session.GameWindowFound, $"game window identified after {sw.Elapsed.TotalSeconds:0.0}s: {session.Tracker.GameWindowDescription}");
    Check(sawRunningId, $"Steam reports RunningAppID={appId} (Steam recognizes the game: playtime/presence)");
    Check(sink.Events.Count == 0, $"nothing was injected while Steam was starting the game ({sink.Events.Count} events)");
    pad.Set();
    if (!session.GameWindowFound) return 1;

    var pids = session.Tracker.TrackedPids.ToList();
    var steamPids = Process.GetProcesses().Where(p => GameProcessTracker.SteamProcessNames.Contains(p.ProcessName + ".exe")).Select(p => (uint)p.Id).ToHashSet();
    Console.WriteLine($"INFO tracked: {session.Tracker.Describe()}");
    Check(pids.All(pid => !steamPids.Contains(pid)), "no Steam process (steam.exe, steamwebhelper, overlay) is tracked");
    Check(pids.All(pid => (Native.ImagePath(pid) ?? "").StartsWith(GameProcessTracker.NormalizeDir(app.InstallPath), StringComparison.OrdinalIgnoreCase)),
        "every tracked process runs from the title's install folder");
    var gamePid = pids.First();
    Console.WriteLine($"INFO game pid {gamePid}, parent pid {ParentPid((int)gamePid)} ({(steamPids.Contains((uint)ParentPid((int)gamePid)) ? "a Steam process: started by Steam" : "not Steam")})");

    await Task.Delay(6000); // let the engine finish its logo screens
    nint hwnd = Native.FindMainWindow(session.Tracker.TrackedPids);
    for (int i = 0; i < 10 && !session.GameInForeground; i++) { Native.Focus(hwnd); await Task.Delay(500); hwnd = Native.FindMainWindow(session.Tracker.TrackedPids); }
    Check(session.GameInForeground, "game window is in front and recognised");
    Native.CenterCursor(hwnd);
    Shot(hwnd, outDir, "steam-01-running.png")?.Dispose();

    // Both sticks move the cursor, not twice as fast.
    Native.GetCursorPos(out var c0);
    pad.Set(lx: 1f); await Task.Delay(300); pad.Set();
    Native.GetCursorPos(out var c1);
    pad.Set(lx: 1f, rx: 1f); await Task.Delay(300); pad.Set();
    Native.GetCursorPos(out var c2);
    int leftOnly = c1.X - c0.X, both = c2.X - c1.X;
    Check(leftOnly > 100, $"left stick moved the cursor {leftOnly}px in 0.3 s");
    Check(both > 100 && both < leftOnly * 1.4, $"both sticks together moved {both}px (not doubled)");
    Native.CenterCursor(hwnd);

    pad.Hold(PadButton.DpadDown); await Task.Delay(250);
    Check(Native.IsDown(0x28), "D-pad Down held -> Down arrow held in the game");

    // Alt+Tab away while holding.
    Native.AltTab(); await Task.Delay(900);
    if (session.GameInForeground) { Native.FocusOther(hwnd); await Task.Delay(900); }
    Check(!session.GameInForeground, $"focus left the game (foreground: {Native.ForegroundName()})");
    Check(!Native.IsDown(0x28), "after Alt+Tab the Down arrow is released");

    // The Steam client window in front: no mapped input reaches Steam.
    var steamWin = Native.FindMainWindow(steamPids);
    if (steamWin == 0)
    {
        // Show the Steam client window (read-only navigation) so the check below can run.
        Process.Start(new ProcessStartInfo("steam://open/games") { UseShellExecute = true })?.Dispose();
        for (int i = 0; i < 20 && steamWin == 0; i++) { await Task.Delay(500); steamWin = Native.FindMainWindow(steamPids); }
    }
    if (steamWin != 0)
    {
        Native.Focus(steamWin); await Task.Delay(700);
        int before = sink.Events.Count;
        pad.Set(); await Task.Delay(100);
        pad.Hold(PadButton.South); await Task.Delay(150); pad.Set(); await Task.Delay(100);
        pad.Hold(PadButton.DpadUp); await Task.Delay(150); pad.Set(); await Task.Delay(100);
        Check(Native.ForegroundIsSteam(steamPids) && sink.Events.Count == before, $"Steam client in front ({Native.ForegroundName()}): no mapped input ({sink.Events.Count - before} events)");
    }
    else Console.WriteLine("INFO Steam client window not visible; skipped the Steam-window check");

    // Back to the game, still holding: a fresh press is required.
    pad.Hold(PadButton.DpadDown);
    for (int i = 0; i < 10 && !session.GameInForeground; i++) { Native.Focus(hwnd); await Task.Delay(400); }
    await Task.Delay(300);
    Check(session.GameInForeground && !Native.IsDown(0x28), "refocused with D-pad still held: nothing pressed until released");
    pad.Set(); await Task.Delay(100); pad.Hold(PadButton.DpadDown); await Task.Delay(200);
    Check(Native.IsDown(0x28), "fresh D-pad press works again");
    pad.Set(); await Task.Delay(150);

    // Guide pauses mapping (Steam overlay), pressing it again resumes.
    pad.Hold(PadButton.Guide); await Task.Delay(100); pad.Set(); await Task.Delay(100);
    Check(session.PausedForOverlay, "Guide press pauses mapping in Steam sessions");
    pad.Hold(PadButton.DpadDown); await Task.Delay(200);
    Check(!Native.IsDown(0x28), "while paused, D-pad does nothing");
    pad.Set(); await Task.Delay(100);
    pad.Hold(PadButton.Guide); await Task.Delay(100); pad.Set(); await Task.Delay(100);
    Check(!session.PausedForOverlay, "second Guide press resumes mapping");
    Check(sink.Events.All(e => !e.Contains("Guide")), "Guide itself is never mapped");

    // Disconnect while holding.
    pad.Hold(PadButton.DpadLeft); await Task.Delay(200);
    bool leftHeld = Native.IsDown(0x25);
    pad.Connected = false; await Task.Delay(200);
    Check(leftHeld && !Native.IsDown(0x25), $"Left arrow held ({leftHeld}) then released on disconnect");
    pad.Connected = true; await Task.Delay(200);
    Check(!Native.IsDown(0x25), "reconnect with D-pad still held: nothing pressed");
    pad.Set(); await Task.Delay(200);

    // Menu = Esc tap reaches the game.
    pad.Hold(PadButton.Start); await Task.Delay(100); pad.Set(); await Task.Delay(600);
    Check(sink.Count("key 1B down") >= 1, "Menu produced an Esc tap in the game");
    pad.Hold(PadButton.East); await Task.Delay(100); pad.Set(); await Task.Delay(600); // close whatever Esc opened

    // Steam overlay probe: does Shift+Tab move the foreground away from the game?
    var fgBefore = Native.ForegroundName();
    Native.ShiftTab(); await Task.Delay(2000);
    var fgOverlay = Native.ForegroundName();
    Shot(hwnd, outDir, "steam-02-overlay.png")?.Dispose();
    Console.WriteLine($"INFO overlay probe: foreground before Shift+Tab = {fgBefore}; after = {fgOverlay}; game-in-front per tracker = {session.GameInForeground}");
    Native.ShiftTab(); await Task.Delay(1200);

    // Exit: close the game and let Steam report it.
    pad.Hold(PadButton.DpadUp); await Task.Delay(200);
    foreach (var pid in session.Tracker.TrackedPids.ToList()) { try { Process.GetProcessById((int)pid).CloseMainWindow(); } catch { } }
    await Task.Delay(2500);
    foreach (var pid in session.Tracker.TrackedPids.ToList()) { try { Process.GetProcessById((int)pid).Kill(true); } catch { } }
    sw.Restart();
    while (sw.Elapsed < TimeSpan.FromSeconds(30) && !session.HasEnded) await Task.Delay(250);
    Check(session.HasEnded, $"session ended after the game exited ({sw.Elapsed.TotalSeconds:0.0}s; RunningAppID now {SteamLauncher.GetRunningAppId()})");
    Check(!Native.IsDown(0x26), "held Up arrow released at exit");
    Check(!svc.Status.Running, "controller released after the session");
    File.WriteAllLines(Path.Combine(outDir, "steam-events.txt"), sink.Events);
    Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : $"{failures} CHECK(S) FAILED");
    return failures == 0 ? 0 : 1;
}

static int ParentPid(int pid)
{
    foreach (var e in Native.Snapshot()) if (e.pid == pid) return e.ppid;
    return 0;
}


static async Task<int> RemapE2E(string exe, string? track, string outDir)
{
    Directory.CreateDirectory(outDir);
    Native.SetProcessDpiAwarenessContext(-4);
    int failures = 0;
    void Check(bool ok, string what) { Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {what}"); if (!ok) failures++; }

    var pad = new ScriptedPad();
    var svc = new GamepadService(() => pad);
    var sink = new RecordingSink(new SendInputSink());
    var entry = new LibraryEntry { Title = Path.GetFileNameWithoutExtension(exe), Source = EntrySource.Local, ExePath = exe, TrackedExeOverride = track };

    Console.WriteLine($"Launching directly: {exe} (cwd {entry.EffectiveWorkingDirectory})");
    using var session = GameSession.Start(entry, ControllerProfile.CreateStarter(), sink, svc);
    Console.WriteLine($"Root pid {session.RootPid}");

    // Wait for a game window.
    nint hwnd = 0;
    for (int i = 0; i < 120 && hwnd == 0; i++) { await Task.Delay(500); hwnd = Native.FindMainWindow(session.Tracker.TrackedPids); }
    Check(hwnd != 0, $"game window appeared (tracked: {session.Tracker.Describe()})");
    if (hwnd == 0) return 1;
    Native.GetWindowThreadProcessId(hwnd, out uint winPid);
    Console.WriteLine($"INFO window belongs to pid {winPid} ({(winPid == (uint)session.RootPid ? "the launched process" : "a child process, followed automatically")})");
    var steam = Process.GetProcessesByName("steam").Select(p => (uint)p.Id).ToHashSet();
    Check(!steam.Contains((uint)ParentPid((int)winPid)), "game is not a child of steam.exe (launched directly)");

    await Task.Delay(8000); // let the engine finish its splash (Ren'Py replaces its pre-splash window)
    hwnd = Native.FindMainWindow(session.Tracker.TrackedPids);
    for (int i = 0; i < 10 && !session.GameInForeground; i++) { Native.Focus(hwnd); await Task.Delay(500); hwnd = Native.FindMainWindow(session.Tracker.TrackedPids); }
    Check(session.GameInForeground, "game window is foreground and recognised by the tracker");
    Native.CenterCursor(hwnd);
    Shot(hwnd, outDir, "01-start.png")?.Dispose();

    // Right stick → cursor
    Native.GetCursorPos(out var c0);
    pad.Set(rx: 1f);
    await Task.Delay(300);
    pad.Set();
    Native.GetCursorPos(out var c1);
    Check(c1.X - c0.X > 100 && Math.Abs(c1.Y - c0.Y) < 5, $"right stick moved cursor by ({c1.X - c0.X},{c1.Y - c0.Y}) px in 0.3 s");
    Native.CenterCursor(hwnd);
    await Task.Delay(100);

    // South = left click: advance text
    for (int i = 0; i < 4; i++)
    {
        pad.Tap(PadButton.South); await Task.Delay(120); pad.Set();
        await Task.Delay(1500);
        Shot(hwnd, outDir, $"02-after-click-{i + 1}.png")?.Dispose();
    }
    Check(sink.Count("mouse Left down") >= 4 && sink.Count("mouse Left up") >= 4, $"South produced {sink.Count("mouse Left down")} left clicks");

    // D-pad held while focused
    pad.Hold(PadButton.DpadDown);
    await Task.Delay(300);
    Check(Native.IsDown(0x28), "D-pad Down held → Down arrow held (GetAsyncKeyState)");

    // Alt+Tab away while still holding
    Native.AltTab();
    await Task.Delay(900);
    bool stillFg = session.GameInForeground;
    if (stillFg) { Native.FocusOther(hwnd); await Task.Delay(900); stillFg = session.GameInForeground; }
    Check(!stillFg, $"focus left the game (foreground pid {Native.ForegroundPid()})");
    Check(!Native.IsDown(0x28), "after Alt+Tab the injected Down arrow is released");
    Check(sink.Last("key 28") == "key 28 up", "remapper sent key-up for Down on focus loss");

    // Back to the game with the button still held: nothing until a fresh press
    for (int i = 0; i < 10 && !session.GameInForeground; i++) { Native.Focus(hwnd); await Task.Delay(400); }
    await Task.Delay(300);
    Check(session.GameInForeground, "focus returned to the game");
    Check(!Native.IsDown(0x28), "held D-pad is ignored after refocus (fresh press required)");
    pad.Set();
    await Task.Delay(100);
    pad.Hold(PadButton.DpadDown);
    await Task.Delay(200);
    Check(Native.IsDown(0x28), "fresh D-pad press works again");
    pad.Set();
    await Task.Delay(150);
    Check(!Native.IsDown(0x28), "releasing D-pad releases Down arrow");

    // Disconnect while holding left click
    Native.CenterCursor(hwnd);
    pad.Hold(PadButton.South);
    await Task.Delay(200);
    bool lDown = Native.IsDown(0x01);
    pad.Connected = false;
    await Task.Delay(200);
    Check(lDown && !Native.IsDown(0x01), $"left button held ({lDown}) then released on controller disconnect");
    pad.Connected = true;
    await Task.Delay(200);
    Check(!Native.IsDown(0x01), "after reconnect with South still held, nothing is pressed");
    pad.Set();
    await Task.Delay(1500);

    // Esc (East) reaches the game: game reaction is verified by "quit-test" (capture-independent),
    // because screen capture returns stale frames for some fullscreen DirectX games.
    pad.Tap(PadButton.East); await Task.Delay(100); pad.Set();
    await Task.Delay(1000);
    Check(sink.Count("key 1B down") >= 1, "East produced an Esc tap while the game was in front");

    // Session exit while holding
    pad.Hold(PadButton.DpadUp);
    await Task.Delay(200);
    bool upHeld = Native.IsDown(0x26);
    session.StopRemapper();
    await Task.Delay(100);
    Check(upHeld && !Native.IsDown(0x26), "stopping the session releases a held key");

    Console.WriteLine($"Injected events: {sink.Events.Count}; last SendInput error: {sink.LastError}");
    File.WriteAllLines(Path.Combine(outDir, "events.txt"), sink.Events);

    // Close the game.
    foreach (var pid in session.Tracker.TrackedPids.ToList()) { try { Process.GetProcessById((int)pid).CloseMainWindow(); } catch { } }
    await Task.Delay(2500);
    foreach (var pid in session.Tracker.TrackedPids.ToList()) { try { Process.GetProcessById((int)pid).Kill(true); } catch { } }
    Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : $"{failures} CHECK(S) FAILED");
    Console.WriteLine($"Screenshots: {outDir}");
    return failures == 0 ? 0 : 1;
}

// Our own window stands in for the game: proves which Windows messages the remapper actually delivers.
static async Task<int> Probe()
{
    Native.SetProcessDpiAwarenessContext(-4);
    int failures = 0;
    void Check(bool ok, string what) { Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {what}"); if (!ok) failures++; }
    ProbeForm? form = null;
    var ready = new ManualResetEventSlim();
    var ui = new Thread(() => { form = new ProbeForm(); form.Shown += (_, _) => ready.Set(); System.Windows.Forms.Application.Run(form); });
    ui.SetApartmentState(ApartmentState.STA);
    ui.Start();
    ready.Wait(10000);
    var hwnd = (nint)form!.Invoke(() => form.Handle);

    var pad = new ScriptedPad();
    var svc = new GamepadService(() => pad);
    var entry = new LibraryEntry { Title = "probe", Source = EntrySource.Local };
    using var session = GameSession.Attach(entry, Process.GetCurrentProcess(), false, ControllerProfile.CreateStarter(), new SendInputSink(), svc);
    for (int i = 0; i < 10 && !session.GameInForeground; i++) { Native.Focus(hwnd); await Task.Delay(300); }
    Check(session.GameInForeground, "probe window is foreground");
    Native.CenterCursor(hwnd);
    await Task.Delay(200);

    async Task Press(PadButton b) { pad.Hold(b); await Task.Delay(80); pad.Set(); await Task.Delay(150); }
    form.Clear();
    await Press(PadButton.South);
    await Press(PadButton.East);
    await Press(PadButton.DpadUp); await Press(PadButton.DpadDown); await Press(PadButton.DpadLeft); await Press(PadButton.DpadRight);
    await Press(PadButton.LeftShoulder); await Press(PadButton.RightShoulder);
    pad.Set(rx: 0.8f, ry: 0.8f); await Task.Delay(250); pad.Set(); await Task.Delay(100);
    await Press(PadButton.Start);
    Native.GetCursorPos(out var lp0);
    pad.Set(lx: -1f); await Task.Delay(250); pad.Set(); await Task.Delay(100);
    Native.GetCursorPos(out var lp1);

    var log = form.Snapshot();
    log.ForEach(l => Console.WriteLine("  " + l));
    Check(log.Contains("WM_LBUTTONDOWN") && log.Contains("WM_LBUTTONUP"), "South → left button down/up");
    Check(log.Any(l => l.StartsWith("WM_KEYDOWN vk=1B")) && log.Any(l => l.StartsWith("WM_KEYUP vk=1B")), "East → Esc down/up");
    foreach (var (name, vk, sc) in new[] { ("Up", "26", "48"), ("Down", "28", "50"), ("Left", "25", "4B"), ("Right", "27", "4D") })
        Check(log.Any(l => l == $"WM_KEYDOWN vk={vk} scan={sc} ext=1"), $"D-pad {name} → VK {vk}, scan {sc}, extended (a real arrow key, not numpad)");
    Check(log.Contains("WM_MOUSEWHEEL +120") && log.Contains("WM_MOUSEWHEEL -120"), "bumpers → wheel up/down");
    Check(log.Any(l => l.StartsWith("WM_MOUSEMOVE")), "right stick → mouse movement");
    Check(log.Count(l => l.StartsWith("WM_KEYDOWN vk=1B")) >= 2, "Menu (Start) → Esc down/up (second Esc after East)");
    Check(lp0.X - lp1.X > 50, $"left stick → cursor moved left {lp0.X - lp1.X}px");
    form.Invoke(() => form.Close());
    Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : $"{failures} CHECK(S) FAILED");
    return failures == 0 ? 0 : 1;
}

// Drive a real game to an action with an observable, capture-independent result: the game quitting.
static async Task<int> QuitTest(string exe, string mode, int downs)
{
    Native.SetProcessDpiAwarenessContext(-4);
    var pad = new ScriptedPad();
    var svc = new GamepadService(() => pad);
    var sink = new RecordingSink(new SendInputSink());
    var profile = ControllerProfile.CreateStarter();
    profile.Bindings.Add(new ButtonBinding(PadButton.North, BindingAction.KeyTap, 0x0D)); // user-edited binding: North = Enter
    var entry = new LibraryEntry { Title = "quit-test", Source = EntrySource.Local, ExePath = exe };
    using var session = GameSession.Start(entry, profile, sink, svc);
    nint hwnd = 0;
    for (int i = 0; i < 60 && hwnd == 0; i++) { await Task.Delay(500); hwnd = Native.FindMainWindow(session.Tracker.TrackedPids); }
    await Task.Delay(9000);
    hwnd = Native.FindMainWindow(session.Tracker.TrackedPids);
    for (int i = 0; i < 10 && !session.GameInForeground; i++) { Native.Focus(hwnd); await Task.Delay(500); hwnd = Native.FindMainWindow(session.Tracker.TrackedPids); }
    Console.WriteLine($"foreground: {session.GameInForeground}");
    async Task Press(PadButton b, int wait = 500) { pad.Hold(b); await Task.Delay(100); pad.Set(); await Task.Delay(wait); }

    await Press(PadButton.East, 3000); // skip intro movie → main menu
    Native.GetWindowRect(hwnd, out var r);
    int w = r.Right - r.Left, h = r.Bottom - r.Top;
    if (mode == "dpad")
    {
        Native.SetCursorPos(r.Left + w * 45 / 100, r.Top + h * 30 / 100); // park cursor away from buttons
        await Task.Delay(300);
        for (int i = 0; i < downs; i++) await Press(PadButton.DpadDown, 350);
        await Press(PadButton.North, 500); // Enter
    }
    else
    {
        // "Quit" is the last main-menu item (≈ x 0.23, y 0.86 of the window)
        Native.SetCursorPos(r.Left + w * 230 / 1000, r.Top + h * 862 / 1000);
        await Task.Delay(400);
        await Press(PadButton.South, 500);
    }
    var sw = Stopwatch.StartNew();
    while (sw.Elapsed < TimeSpan.FromSeconds(10) && !session.HasEnded) await Task.Delay(250);
    if (!session.HasEnded)
    {
        // A confirmation prompt may be showing: press Enter / click again once.
        if (mode == "dpad") await Press(PadButton.North, 500); else await Press(PadButton.South, 500);
        sw.Restart();
        while (sw.Elapsed < TimeSpan.FromSeconds(8) && !session.HasEnded) await Task.Delay(250);
    }
    bool quit = session.HasEnded;
    Console.WriteLine($"{(quit ? "PASS" : "FAIL")} game quit after {(mode == "dpad" ? $"D-pad Down x{downs} + Enter" : "South click on Quit")} (events: {string.Join(", ", sink.Events.Select(e => e[13..]).Where(e => !e.StartsWith("mouse") || mode != "dpad"))})");
    if (!quit) foreach (var pid in session.Tracker.TrackedPids.ToList()) { try { Process.GetProcessById((int)pid).Kill(true); } catch { } }
    return quit ? 0 : 1;
}

static Bitmap? Shot(nint hwnd, string dir, string name)
{
    Native.GetWindowRect(hwnd, out var r);
    int w = r.Right - r.Left, h = r.Bottom - r.Top;
    if (w <= 0 || h <= 0) return null;
    var bmp = new Bitmap(w, h, PixelFormat.Format24bppRgb);
    using (var g = Graphics.FromImage(bmp))
    {
        // PrintWindow + PW_RENDERFULLCONTENT reads DirectX/flip-model content that CopyFromScreen can miss.
        var hdc = g.GetHdc();
        bool ok = Native.PrintWindow(hwnd, hdc, 2);
        g.ReleaseHdc(hdc);
        if (!ok) g.CopyFromScreen(r.Left, r.Top, 0, 0, new Size(w, h));
    }
    bmp.Save(Path.Combine(dir, name), ImageFormat.Png);
    var small = new Bitmap(bmp, new Size(480, Math.Max(1, 480 * h / w)));
    bmp.Dispose();
    return small;
}

/// <summary>Fraction of pixels whose colour changed noticeably between two downscaled screenshots.</summary>
static double Diff(Bitmap? a, Bitmap? b)
{
    if (a is null || b is null || a.Size != b.Size) return 0;
    int changed = 0;
    for (int y = 0; y < a.Height; y++)
        for (int x = 0; x < a.Width; x++)
        {
            var p = a.GetPixel(x, y); var q = b.GetPixel(x, y);
            if (Math.Abs(p.R - q.R) + Math.Abs(p.G - q.G) + Math.Abs(p.B - q.B) > 40) changed++;
        }
    return (double)changed / (a.Width * a.Height);
}

sealed class ProbeForm : System.Windows.Forms.Form
{
    private readonly List<string> _log = new();
    private bool _moved;
    public ProbeForm() { Text = "VN Library input probe"; Width = 900; Height = 600; StartPosition = System.Windows.Forms.FormStartPosition.CenterScreen; }
    public void Clear() { lock (_log) { _log.Clear(); _moved = false; } }
    public List<string> Snapshot() { lock (_log) return _log.ToList(); }
    protected override void WndProc(ref System.Windows.Forms.Message m)
    {
        string? e = m.Msg switch
        {
            0x100 => $"WM_KEYDOWN vk={(int)m.WParam:X2} scan={((long)m.LParam >> 16) & 0xFF:X2} ext={((long)m.LParam >> 24) & 1}",
            0x101 => $"WM_KEYUP vk={(int)m.WParam:X2}",
            0x201 => "WM_LBUTTONDOWN", 0x202 => "WM_LBUTTONUP",
            0x204 => "WM_RBUTTONDOWN", 0x205 => "WM_RBUTTONUP",
            0x20A => $"WM_MOUSEWHEEL {((short)((long)m.WParam >> 16)):+0;-0}",
            0x200 when !_moved => "WM_MOUSEMOVE",
            _ => null,
        };
        if (e is not null) lock (_log) { _log.Add(e); if (m.Msg == 0x200) _moved = true; }
        base.WndProc(ref m);
    }
    // Arrow/Esc key-downs are routed here before WndProc; log them and stop them acting on the form.
    protected override bool ProcessCmdKey(ref System.Windows.Forms.Message m, System.Windows.Forms.Keys keyData)
    {
        if (m.Msg == 0x100) lock (_log) _log.Add($"WM_KEYDOWN vk={(int)m.WParam:X2} scan={((long)m.LParam >> 16) & 0xFF:X2} ext={((long)m.LParam >> 24) & 1}");
        return true;
    }
}

sealed class ScriptedPad : IGamepadSource
{
    private readonly object _g = new();
    private ulong _buttons; private float _lx, _ly, _rx, _ry;
    public volatile bool Connected = true;
    public string? DeviceName => "Scripted test pad";
    public string BackendName => "scripted";
#pragma warning disable CS0067
    public event Action<PadButton>? ButtonPressed;
#pragma warning restore CS0067
    public void Set(float rx = 0, float ry = 0, float lx = 0, float ly = 0) { lock (_g) { _buttons = 0; _lx = lx; _ly = ly; _rx = rx; _ry = ry; } }
    public void Hold(PadButton b) { lock (_g) _buttons |= GamepadSnapshot.Bit(b); }
    public void Tap(PadButton b) => Hold(b);
    public GamepadSnapshot Poll() { lock (_g) return Connected ? new GamepadSnapshot(true, _buttons, _lx, _ly, _rx, _ry, 0, 0) : GamepadSnapshot.Disconnected; }
    public void Dispose() { }
}

sealed class RecordingSink(IInputSink inner) : IInputSink
{
    public List<string> Events { get; } = new();
    private void Rec(string s) { lock (Events) Events.Add($"{DateTime.Now:HH:mm:ss.fff} {s}"); }
    public int Count(string s) { lock (Events) return Events.Count(e => e.EndsWith(s)); }
    public string? Last(string prefix) { lock (Events) return Events.Select(e => e[13..]).LastOrDefault(e => e.StartsWith(prefix)); }
    public void Key(ushort vk, bool down) { Rec($"key {vk:X2} {(down ? "down" : "up")}"); inner.Key(vk, down); }
    public void Mouse(MouseButton b, bool down) { Rec($"mouse {b} {(down ? "down" : "up")}"); inner.Mouse(b, down); }
    public void Wheel(int d) { Rec($"wheel {d}"); inner.Wheel(d); }
    public void MoveCursor(int dx, int dy) => inner.MoveCursor(dx, dy);
    public int LastError => inner.LastError;
}

static class Native
{
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    public delegate bool EnumProc(nint hwnd, nint l);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc f, nint l);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(nint h);
    [DllImport("user32.dll")] public static extern nint GetWindow(nint h, uint cmd);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(nint h, out uint pid);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(nint h, out RECT r);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(nint h);
    [DllImport("user32.dll")] public static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool ShowWindow(nint h, int cmd);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, nint extra);
    [DllImport("user32.dll")] public static extern nint SetProcessDpiAwarenessContext(nint ctx);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowTextW(nint h, StringBuilder sb, int max);
    [DllImport("user32.dll")] public static extern nint GetShellWindow();
    [DllImport("user32.dll")] public static extern bool PrintWindow(nint h, nint hdc, uint flags);

    public static bool IsDown(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;
    public static string? ImagePath(uint pid) { try { return Process.GetProcessById((int)pid).MainModule?.FileName; } catch { return null; } }
    public static bool ForegroundIsSteam(HashSet<uint> steamPids) => steamPids.Contains(ForegroundPid());
    public static string ForegroundName()
    {
        var h = GetForegroundWindow();
        GetWindowThreadProcessId(h, out var pid);
        var sb = new StringBuilder(256); GetWindowTextW(h, sb, 256);
        string name; try { name = Process.GetProcessById((int)pid).ProcessName; } catch { name = "?"; }
        return $"{name}({pid}) \"{sb}\"";
    }
    public static void ShiftTab()
    {
        keybd_event(0x10, 0x2A, 0, 0);
        keybd_event(0x09, 0x0F, 0, 0); keybd_event(0x09, 0x0F, 2, 0);
        Thread.Sleep(60);
        keybd_event(0x10, 0x2A, 2, 0);
    }
    public static uint ForegroundPid() { GetWindowThreadProcessId(GetForegroundWindow(), out var p); return p; }

    public static nint FindMainWindow(IReadOnlyCollection<uint> pids)
    {
        nint found = 0; int bestArea = 0;
        EnumWindows((h, _) =>
        {
            GetWindowThreadProcessId(h, out var pid);
            if (!pids.Contains(pid) || !IsWindowVisible(h) || GetWindow(h, 4 /*GW_OWNER*/) != 0) return true;
            GetWindowRect(h, out var r);
            int area = (r.Right - r.Left) * (r.Bottom - r.Top);
            if (area > bestArea && r.Right - r.Left > 200) { bestArea = area; found = h; }
            return true;
        }, 0);
        return found;
    }

    /// <summary>A synthetic Alt tap lifts the foreground lock so SetForegroundWindow succeeds.</summary>
    public static void Focus(nint h)
    {
        keybd_event(0x12, 0, 0, 0); keybd_event(0x12, 0, 2, 0);
        var fg = GetForegroundWindow();
        uint fgThread = GetWindowThreadProcessId(fg, out _), me = GetCurrentThreadId();
        bool attached = fgThread != 0 && fgThread != me && AttachThreadInput(me, fgThread, true);
        ShowWindow(h, 9); BringWindowToTop(h); SetForegroundWindow(h);
        if (attached) AttachThreadInput(me, fgThread, false);
    }
    [DllImport("user32.dll")] public static extern bool AttachThreadInput(uint a, uint b, bool attach);
    [DllImport("user32.dll")] public static extern bool BringWindowToTop(nint h);
    [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();

    public static void FocusOther(nint game)
    {
        var shell = GetShellWindow();
        keybd_event(0x12, 0, 0, 0); keybd_event(0x12, 0, 2, 0);
        SetForegroundWindow(shell);
    }

    /// <summary>Real Alt+Tab keystrokes.</summary>
    public static void AltTab()
    {
        keybd_event(0x12, 0x38, 0, 0);
        keybd_event(0x09, 0x0F, 0, 0); keybd_event(0x09, 0x0F, 2, 0);
        Thread.Sleep(150);
        keybd_event(0x12, 0x38, 2, 0);
    }

    public static void CenterCursor(nint h)
    {
        GetWindowRect(h, out var r);
        SetCursorPos((r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2 + 40);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct PE32 { public uint dwSize, cntUsage, pid; public nint heap; public uint mod, threads, ppid; public int pri; public uint flags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string exe; }
    [DllImport("kernel32.dll")] static extern nint CreateToolhelp32Snapshot(uint f, uint p);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32FirstW(nint s, ref PE32 e);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32NextW(nint s, ref PE32 e);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(nint h);
    public static IEnumerable<(int pid, int ppid, string exe)> Snapshot()
    {
        var s = CreateToolhelp32Snapshot(2, 0);
        var list = new List<(int, int, string)>();
        var e = new PE32 { dwSize = (uint)Marshal.SizeOf<PE32>() };
        if (Process32FirstW(s, ref e)) do list.Add(((int)e.pid, (int)e.ppid, e.exe)); while (Process32NextW(s, ref e));
        CloseHandle(s);
        return list;
    }
}
