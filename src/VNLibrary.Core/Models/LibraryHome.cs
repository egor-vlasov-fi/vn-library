namespace VNLibrary.Core.Models;

/// <summary>v1.3 library home: which edition is featured under Continue Playing.</summary>
public static class ContinuePlaying
{
    /// <summary>
    /// The edition launched most recently. <see cref="LibraryEntry.LastPlayedUtc"/> is written only once a launched game is
    /// evidently running (v1.14: Steam reports the AppID or the game window appears; a standalone game shows a window or runs for
    /// 10 s), so it is the play history, not a record of launch requests.
    /// Null when nothing has been launched yet.
    /// </summary>
    public static LibraryEntry? Pick(IEnumerable<LibraryEntry> entries) =>
        entries.Where(e => e.LastPlayedUtc is not null).MaxBy(e => e.LastPlayedUtc);
}

/// <summary>Short "time ago" labels for the library.</summary>
public static class RelativeTime
{
    public static string Format(DateTime utc, DateTime nowUtc)
    {
        var d = nowUtc - utc;
        if (d < TimeSpan.FromMinutes(1)) return "just now";
        if (d < TimeSpan.FromHours(1)) return $"{(int)d.TotalMinutes} min ago";
        if (d < TimeSpan.FromHours(24)) return $"{(int)d.TotalHours} h ago";
        var then = utc.ToLocalTime();
        int days = (nowUtc.ToLocalTime().Date - then.Date).Days;
        if (days <= 1) return "yesterday";
        if (days < 7) return $"{days} days ago";
        return then.Year == nowUtc.ToLocalTime().Year ? then.ToString("d MMM") : then.ToString("d MMM yyyy");
    }

    /// <summary>Spelled-out form for sentences: "4 hours ago", "1 minute ago", "yesterday", "on 3 Mar".</summary>
    public static string FormatLong(DateTime utc, DateTime nowUtc)
    {
        var d = nowUtc - utc;
        if (d < TimeSpan.FromMinutes(1)) return "just now";
        if (d < TimeSpan.FromHours(1)) { int m = (int)d.TotalMinutes; return m == 1 ? "1 minute ago" : $"{m} minutes ago"; }
        if (d < TimeSpan.FromHours(24)) { int h = (int)d.TotalHours; return h == 1 ? "1 hour ago" : $"{h} hours ago"; }
        var then = utc.ToLocalTime();
        int days = (nowUtc.ToLocalTime().Date - then.Date).Days;
        if (days <= 1) return "yesterday";
        if (days < 7) return $"{days} days ago";
        return "on " + (then.Year == nowUtc.ToLocalTime().Year ? then.ToString("d MMM") : then.ToString("d MMM yyyy"));
    }
}

/// <summary>Separable box blur on 32-bit pixels; three passes approximate a Gaussian. Used for the soft library backdrop.</summary>
public static class BoxBlur
{
    public static void Apply(byte[] bgra, int width, int height, int radius, int passes = 3)
    {
        if (radius < 1 || width < 1 || height < 1) return;
        if (bgra.Length < width * height * 4) throw new ArgumentException("Pixel buffer is smaller than width × height × 4.", nameof(bgra));
        var tmp = new byte[bgra.Length];
        for (int p = 0; p < passes; p++)
        {
            Pass(bgra, tmp, width, height, radius, horizontal: true);
            Pass(tmp, bgra, width, height, radius, horizontal: false);
        }
    }

    private static void Pass(byte[] src, byte[] dst, int w, int h, int r, bool horizontal)
    {
        int lines = horizontal ? h : w, len = horizontal ? w : h;
        int step = horizontal ? 4 : w * 4;
        int window = 2 * r + 1;
        for (int line = 0; line < lines; line++)
        {
            int start = horizontal ? line * w * 4 : line * 4;
            for (int c = 0; c < 4; c++)
            {
                // Running sum with edge clamping.
                int sum = 0;
                for (int k = -r; k <= r; k++) sum += src[start + Math.Clamp(k, 0, len - 1) * step + c];
                for (int i = 0; i < len; i++)
                {
                    dst[start + i * step + c] = (byte)((sum + window / 2) / window);
                    int add = Math.Min(i + r + 1, len - 1), remove = Math.Max(i - r, 0);
                    sum += src[start + add * step + c] - src[start + remove * step + c];
                }
            }
        }
    }
}
