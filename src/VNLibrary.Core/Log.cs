namespace VNLibrary.Core;

/// <summary>Tiny append-only diagnostic log (data\logs\vnlibrary.log).</summary>
public static class Log
{
    private static readonly object Gate = new();
    private static string? _path;

    public static string? FilePath => _path;

    public static void Init(string logsDir)
    {
        try
        {
            Directory.CreateDirectory(logsDir);
            _path = Path.Combine(logsDir, "vnlibrary.log");
            var fi = new FileInfo(_path);
            if (fi.Exists && fi.Length > 1_000_000)
                File.Move(_path, _path + ".old", overwrite: true);
        }
        catch { _path = null; }
    }

    public static void Info(string message) => Write("INFO", message);
    public static void Warn(string message) => Write("WARN", message);
    public static void Error(string message, Exception? ex = null) => Write("ERROR", ex is null ? message : $"{message}: {ex}");

    private static void Write(string level, string message)
    {
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}";
        System.Diagnostics.Debug.WriteLine(line);
        if (_path is null) return;
        lock (Gate)
        {
            try { File.AppendAllText(_path, line + Environment.NewLine); } catch { }
        }
    }
}
