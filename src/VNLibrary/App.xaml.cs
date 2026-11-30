using System.Windows;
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
        Services = new AppServices(paths);

        // Whatever happens, never leave an injected key held down.
        DispatcherUnhandledException += OnDispatcherException;
        AppDomain.CurrentDomain.UnhandledException += (_, a) => { Log.Error("Unhandled exception", a.ExceptionObject as Exception); SafeShutdownInput(); };
        AppDomain.CurrentDomain.ProcessExit += (_, _) => SafeShutdownInput();
        SessionEnding += (_, _) => SafeShutdownInput();

        ThemeService.Init(this);
        var w = new MainWindow();
        MainWindow = w;
        w.Show();
    }

    private void OnDispatcherException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Error("UI exception", e.Exception);
        MessageBox.Show($"Something went wrong:\n{e.Exception.Message}\n\nDetails were written to the log.", "VN Library", MessageBoxButton.OK, MessageBoxImage.Warning);
        e.Handled = true;
    }

    private static void SafeShutdownInput()
    {
        try { Services?.Shutdown(); } catch { }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        SafeShutdownInput();
        Log.Info("VN Library exiting");
        base.OnExit(e);
    }
}
