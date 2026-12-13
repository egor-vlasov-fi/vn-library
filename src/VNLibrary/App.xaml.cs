using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using VNLibrary.Core;
using VNLibrary.Core.Storage;
using VNLibrary.Services;

namespace VNLibrary;

public partial class App : Application
{
    public static AppServices Services { get; private set; } = null!;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args.Length > 0 && e.Args[0] == "--apply-update") { ApplyUpdateMode(e.Args); return; } // v1.57 the updater's second half
        AppPaths paths;
        try { paths = AppPaths.Resolve(e.Args); }
        catch (Exception ex)
        {
            MessageBox.Show($"VN Library couldn't open its data folder:\n{ex.Message}", "VN Library", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }
        Log.Init(paths.LogsDir);
        Log.Info($"VN Library {typeof(App).Assembly.GetName().Version} starting; data at {paths.Root}");
        StartArgs = e.Args.ToArray();
        // v1.26: after "Import and restart", wait for the previous instance to finish writing, then apply the staged import
        // before anything reads the data folder (so a running app never holds stale data while files change underneath it).
        WaitForPrevious(e.Args);
        ImportOutcome = PortableBackup.ApplyPending(paths);
        VNLibrary.Core.Storage.PreviewSidecar.WriteBehind = true; // v1.44 preview-data.json is written off the UI thread
        Services = new AppServices(paths);

        // Whatever happens, never leave an injected key held down.
        DispatcherUnhandledException += OnDispatcherException;
        AppDomain.CurrentDomain.UnhandledException += (_, a) => { Log.Error("Unhandled exception", a.ExceptionObject as Exception); SafeShutdownInput(); };
        AppDomain.CurrentDomain.ProcessExit += (_, _) => { SafeShutdownInput(); VNLibrary.Core.Storage.PreviewSidecar.FlushAll(); };
        SessionEnding += (_, _) => SafeShutdownInput();

        ActivationGuard.Start();
        ThemeService.Init(this);
        // v1.20: menu items show a white focus ring only while the controller is in use (set by the main window); added after
        // the theme registered its brushes, so it stays app-wide and changes reach open menus.
        Resources["MenuFocusRing"] = System.Windows.Media.Brushes.Transparent;
        TextScale.Init(Services.Settings.TextScale);
        var w = new MainWindow();
        MainWindow = w;
        w.Show();
        // Know when a move/resize drag is in progress, so an error during it never opens a modal dialog mid-drag.
        HwndSource.FromHwnd(new WindowInteropHelper(w).Handle)?.AddHook(SizeMoveHook);
    }

    /// <summary>
    /// v1.57 the updater's second half, run by the NEW version from its staging folder: wait for the old instance to exit, swap the
    /// installation folder (the old one is kept as "&lt;folder&gt;.previous" and restored on any failure), then start the installed
    /// VN Library again with the arguments it had. Arguments: --apply-update &lt;staged app&gt; &lt;installation&gt; &lt;old pid&gt; [args…].
    /// </summary>
    private void ApplyUpdateMode(string[] a)
    {
        // the profile this instance used (--data-dir / VNLIBRARY_DATA_DIR), else the default one
        string root = Environment.GetEnvironmentVariable("VNLIBRARY_DATA_DIR") is { Length: > 0 } ed ? ed
            : System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VNLibrary");
        int di = Array.IndexOf(a, "--data-dir");
        if (di >= 4 && di + 1 < a.Length) root = a[di + 1];
        string log = System.IO.Path.Combine(root, "logs", "update.log");
        void Note(string m) { try { System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(log)!); System.IO.File.AppendAllText(log, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {m}{Environment.NewLine}"); } catch (System.IO.IOException) { } }
        string staged = a.Length > 1 ? a[1] : "", install = a.Length > 2 ? a[2] : "";
        var rest = a.Skip(4).ToArray();
        string Quote(string x) => x.Contains(' ') || x.Length == 0 ? $"\"{x}\"" : x;
        try
        {
            if (a.Length > 3 && int.TryParse(a[3], out var pid))
                try { using var old = System.Diagnostics.Process.GetProcessById(pid); if (!old.WaitForExit(60000)) throw new TimeoutException("The running VN Library didn't close within a minute."); } catch (ArgumentException) { }
            Exception? last = null;
            for (int i = 0; i < 6; i++) // a file can stay open for a moment after the old process ends (antivirus, Explorer)
            {
                try { VNLibrary.Core.Updates.Updater.Apply(staged, install); last = null; break; }
                catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { last = ex; Thread.Sleep(1000); }
            }
            if (last is not null) throw last;
            Note($"Updated {install} from {staged}");
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(System.IO.Path.Combine(install, "VNLibrary.exe"), string.Join(' ', rest.Select(Quote).Append("--updated"))) { UseShellExecute = false, WorkingDirectory = install });
        }
        catch (Exception ex)
        {
            Note($"Update failed: {ex}");
            var exe = System.IO.Path.Combine(install, "VNLibrary.exe");
            bool runnable = System.IO.File.Exists(exe);
            if (Environment.GetEnvironmentVariable("VNLIBRARY_DEBUG_NO_DIALOGS") != "1")
                MessageBox.Show($"The update couldn't be installed:\n{ex.Message}\n\n{(runnable ? "Your current version is unchanged and opens again now." : "")}", "VN Library update", MessageBoxButton.OK, MessageBoxImage.Warning);
            if (runnable) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, string.Join(' ', rest.Select(Quote).Append("--update-failed"))) { UseShellExecute = false, WorkingDirectory = install });
        }
        Shutdown(0);
    }

    /// <summary>v1.26 the arguments this instance started with (a restart reuses them, e.g. --tv and --data-dir).</summary>
    public static string[] StartArgs { get; private set; } = [];
    /// <summary>v1.26 the result of an import applied at this start (null when none was pending).</summary>
    public static (ImportResult? Result, string? Error, string Source)? ImportOutcome { get; private set; }

    private static void WaitForPrevious(string[] args)
    {
        int i = Array.FindIndex(args, a => string.Equals(a, "--wait-pid", StringComparison.OrdinalIgnoreCase));
        if (i < 0 || i + 1 >= args.Length || !int.TryParse(args[i + 1], out var pid)) return;
        try
        {
            using var p = System.Diagnostics.Process.GetProcessById(pid);
            if (!p.WaitForExit(20000)) Log.Warn($"Previous instance {pid} still running after 20 s");
        }
        catch (ArgumentException) { } // already gone
        Log.Info($"Restarted after instance {pid}");
    }

    /// <summary>v1.26 starts a new instance with the same arguments (it waits for this one to exit), then closes this one.</summary>
    public static void Restart(string why)
    {
        var args = new List<string>();
        for (int i = 0; i < StartArgs.Length; i++)
        {
            if (string.Equals(StartArgs[i], "--wait-pid", StringComparison.OrdinalIgnoreCase)) { i++; continue; }
            args.Add(StartArgs[i]);
        }
        args.Add("--wait-pid"); args.Add(Environment.ProcessId.ToString());
        var psi = new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, WorkingDirectory = AppContext.BaseDirectory };
        foreach (var a in args) psi.ArgumentList.Add(a);
        Log.Info($"Restarting ({why}) with: {string.Join(' ', args)}");
        System.Diagnostics.Process.Start(psi)?.Dispose();
        Current.Shutdown();
    }

    private const int WM_ENTERSIZEMOVE = 0x0231, WM_EXITSIZEMOVE = 0x0232;
    private readonly UiErrorGate _errorGate = new();

    private IntPtr SizeMoveHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_ENTERSIZEMOVE) _errorGate.EnterSizeMove();
        else if (msg == WM_EXITSIZEMOVE && _errorGate.ExitSizeMove(DateTime.UtcNow) is string deferred)
            // Show it after the size-move loop has fully unwound.
            Dispatcher.BeginInvoke(() => ShowErrorDialog(deferred), DispatcherPriority.Background);
        return IntPtr.Zero;
    }

    private void OnDispatcherException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        // Always handled and logged; the app keeps running (layout simply retries on the next pass).
        e.Handled = true;
        var now = DateTime.UtcNow;
        if (!_errorGate.ShouldShow(UiErrorGate.KeyOf(e.Exception), e.Exception.Message, now))
        {
            // Full trace for the first few repeats, then one line each so a resize can't bloat the log either.
            if (_errorGate.Suppressed <= 3) Log.Error("UI exception (dialog suppressed)", e.Exception);
            else Log.Warn($"UI exception repeated (dialog suppressed, #{_errorGate.Suppressed}): {e.Exception.GetType().Name}: {e.Exception.Message}");
            return;
        }
        Log.Error("UI exception", e.Exception);
        ShowErrorDialog(e.Exception.Message);
    }

    private void ShowErrorDialog(string message)
    {
        try
        {
            MessageBox.Show($"Something went wrong:\n{message}\n\nDetails were written to the log.", "VN Library", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            if (_errorGate.Suppressed > 0) Log.Warn($"{_errorGate.Suppressed} more UI error(s) were logged while the dialog was open or the window was being resized");
            _errorGate.DialogClosed(DateTime.UtcNow);
        }
    }

    private static void SafeShutdownInput()
    {
        try { Services?.Shutdown(); } catch { }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        SafeShutdownInput();
        VNLibrary.Core.Storage.PreviewSidecar.FlushAll(); // v1.44 the last write-behind save is on disk before the process ends
        Log.Info("VN Library exiting");
        base.OnExit(e);
    }
}
