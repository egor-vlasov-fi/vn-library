using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using VNLibrary.Core;

namespace VNLibrary.Services;

/// <summary>
/// v1.26 the only way VN Library writes images to the clipboard. Normal runs use the Windows clipboard. Verification runs
/// (VNLIBRARY_DEBUG_WINDOW set) never touch it: the owner's clipboard is protected, and the "copied" picture is written to
/// VNLIBRARY_DEBUG_CLIPBOARD (or &lt;data folder&gt;\debug-clipboard) as clip-NNN.png plus clip-NNN.txt (source file and size),
/// so a test can check exactly what would have been pasted. VNLIBRARY_DEBUG_REAL_CLIPBOARD=1 opts a run back into the real one.
/// </summary>
public static class ClipboardSink
{
    private static int _n;

    /// <summary>Where test copies go, or null when the real clipboard is used.</summary>
    public static string? TestFolder(string dataRoot)
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("VNLIBRARY_DEBUG_WINDOW"))) return null;
        if (Environment.GetEnvironmentVariable("VNLIBRARY_DEBUG_REAL_CLIPBOARD") == "1") return null;
        return Environment.GetEnvironmentVariable("VNLIBRARY_DEBUG_CLIPBOARD") is { Length: > 0 } d ? d : Path.Combine(dataRoot, "debug-clipboard");
    }

    /// <summary>
    /// v1.50 text for an explicit Paste (Ctrl+V or the on-screen keyboard's Paste key); called only when the user asks to paste.
    /// Verification runs read <c>paste.txt</c> in the test folder instead of the owner's clipboard. Null when there is no text.
    /// </summary>
    public static string? GetText(string dataRoot)
    {
        if (TestFolder(dataRoot) is { } dir)
        {
            var f = Path.Combine(dir, "paste.txt");
            return File.Exists(f) ? File.ReadAllText(f) : null;
        }
        for (int attempt = 0; ; attempt++)
        {
            try { return Clipboard.ContainsText() ? Clipboard.GetText() : null; }
            catch (System.Runtime.InteropServices.COMException) when (attempt < 4) { Thread.Sleep(40); } // the clipboard is briefly busy
            catch (System.Runtime.InteropServices.COMException) { return null; }
        }
    }

    /// <summary>v1.59 text (a share link) on the clipboard; verification runs write link-NNN.txt in the test folder instead. Where it went.</summary>
    public static string SetText(string dataRoot, string text)
    {
        if (TestFolder(dataRoot) is { } dir)
        {
            Directory.CreateDirectory(dir);
            var f = Path.Combine(dir, $"link-{Directory.GetFiles(dir, "link-*.txt").Length + 1:000}.txt");
            File.WriteAllText(f, text);
            return f;
        }
        for (int attempt = 0; ; attempt++)
        {
            try { Clipboard.SetText(text); return "clipboard"; }
            catch (System.Runtime.InteropServices.COMException) when (attempt < 4) { Thread.Sleep(40); }
        }
    }

    /// <summary>Puts the picture (and its file, for apps that paste files) on the clipboard. Returns where it went, for the log.</summary>
    public static async Task<string> SetImageAsync(BitmapSource bmp, string sourceFile, string dataRoot)
    {
        if (TestFolder(dataRoot) is { } dir)
        {
            Directory.CreateDirectory(dir);
            int n = Interlocked.Increment(ref _n);
            string png = Path.Combine(dir, $"clip-{n:000}.png");
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using (var fs = File.Create(png)) enc.Save(fs);
            await File.WriteAllTextAsync(Path.ChangeExtension(png, ".txt"), $"{sourceFile}\n{bmp.PixelWidth}x{bmp.PixelHeight}\n");
            Log.Info($"Clipboard (test sink, real clipboard untouched): {Path.GetFileName(png)} ← {Path.GetFileName(sourceFile)}");
            return "test sink";
        }
        var data = new DataObject();
        data.SetImage(bmp);
        data.SetFileDropList(new System.Collections.Specialized.StringCollection { sourceFile });
        for (int attempt = 0; ; attempt++)
        {
            try { Clipboard.SetDataObject(data, copy: true); return "clipboard"; }
            catch (System.Runtime.InteropServices.COMException) when (attempt < 4) { await Task.Delay(60); } // the clipboard is briefly busy
        }
    }
}
