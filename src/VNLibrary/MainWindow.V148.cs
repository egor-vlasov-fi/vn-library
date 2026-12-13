using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using VNLibrary.Core;
using VNLibrary.Core.Input;
using VNLibrary.Core.Games;
using VNLibrary.Services;

namespace VNLibrary;

/// <summary>
/// v1.48 text entry and the hint-column sheet. A focused, editable text field (Game Shelf's catalog search, Search saved / Search
/// VNDB, Refine's search, the library search, Desktop's fields) gets its typing keys before TV Mode's single-key shortcuts and
/// the controller-style arrows; see <see cref="TextEntryRules"/>. Outside a field every shortcut (I = Details…) works as before.
/// </summary>
public partial class MainWindow
{
    private bool TextFieldOwnsKey(KeyEventArgs e)
    {
        if (Keyboard.FocusedElement is not Control c || !c.IsEnabled) return false;
        bool atStart, atEnd, sel;
        switch (c)
        {
            case TextBox { IsReadOnly: false } tb: atStart = tb.CaretIndex == 0; atEnd = tb.CaretIndex >= tb.Text.Length; sel = tb.SelectionLength > 0; break;
            case PasswordBox: atStart = atEnd = false; sel = false; break;
            case TextBoxBase { IsReadOnly: false }: atStart = atEnd = false; sel = false; break;
            default: return false;
        }
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var mods = Keyboard.Modifiers;
        var tk = ToTextKey(key);
        char? letter = key is >= Key.A and <= Key.Z ? (char)('A' + (key - Key.A)) : null;
        bool owns = TextEntryRules.FieldOwns(tk, mods.HasFlag(ModifierKeys.Control), mods.HasFlag(ModifierKeys.Alt), mods.HasFlag(ModifierKeys.Shift), atStart, atEnd, sel, letter);
        if (owns && DebugHooks && tk == TextKey.Char && key == Key.I) Log.Info($"Text entry: I typed into '{(c as FrameworkElement)?.Tag ?? c.Name}' (no shortcut)");
        return owns;
    }

    private static TextKey ToTextKey(Key k) => k switch
    {
        Key.Space => TextKey.Space,
        Key.Back => TextKey.Backspace,
        Key.Delete => TextKey.Delete,
        Key.Home => TextKey.Home,
        Key.End => TextKey.End,
        Key.Left => TextKey.Left,
        Key.Right => TextKey.Right,
        Key.Up => TextKey.Up,
        Key.Down => TextKey.Down,
        Key.Enter => TextKey.Enter,
        Key.Escape => TextKey.Escape,
        Key.Tab => TextKey.Tab,
        >= Key.F1 and <= Key.F24 => TextKey.Function,
        >= Key.A and <= Key.Z or >= Key.D0 and <= Key.D9 or >= Key.NumPad0 and <= Key.Divide => TextKey.Char,
        >= Key.Oem1 and <= Key.Oem102 or Key.ImeProcessed or Key.DeadCharProcessed or Key.OemClear or Key.AbntC1 or Key.AbntC2 => TextKey.Char,
        _ => TextKey.Other,
    };

    /// <summary>
    /// v1.48 the hint-column sheet's columns: the title column as wide as the widest title (never cut: "Search the game catalog" on one
    /// line), the hints in the rest, right-aligned and wrapping. Stacked (each hint under its title) when the card can't hold a title
    /// and a readable hint side by side.
    /// </summary>
    private (bool Stacked, double TitleW) SheetHintLayout(IReadOnlyList<SheetRow> rows, double cardW)
    {
        double Measure(string text, double size, bool semi)
        {
            var ft = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface(FontFamily, FontStyles.Normal, semi ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal), size, Brushes.White, 1.0);
            return Math.Ceiling(ft.WidthIncludingTrailingWhitespace);
        }
        var real = rows.Where(r => !r.Heading).ToList();
        double title = real.Count == 0 ? 0 : real.Max(r => Measure(r.Label, 28, r.Primary || r.Saved));
        double hint = real.Where(r => r.Note is { Length: > 0 }).Select(r => Measure(r.Note!, 22, false)).DefaultIfEmpty(0).Max();
        // card padding 36+36, the row's border padding 26+20 and border 3, the icon 40; the title cell carries its margins 22 + 12
        double content = cardW - 72 - 49 - 40 - (real.Any(r => r.Saved) ? SheetMarkW : 0); // v1.50 the reserved Selected column
        double titleCell = title + 22 + 12;
        double hintRoom = content - titleCell - 18;
        bool stacked = hint > 0 && hintRoom < Math.Min(hint, 260);
        Log.Info($"TV sheet columns: card {cardW:0}, titles {title:0}, hints {hint:0} → {(stacked ? "hints under the titles (narrow)" : $"three columns (hint room {hintRoom:0})")}");
        return (stacked, titleCell);
    }

    /// <summary>v1.50 width of the hint-column sheet's reserved Selected column (a check mark, never over a hint).</summary>
    private const double SheetMarkW = 56;

    /// <summary>The TV layout's own width (logical units), for sheets that size to the screen.</summary>
    private double TvLayoutWidth() => TvSheet.Parent is Grid host && host.ActualWidth > 0 ? host.ActualWidth : 1920;
}

/// <summary>v1.48 a picture's edge colours (averaged bands along each edge), for extending art into the space around it.</summary>
internal static class ArtEdges
{
    public static (Color Top, Color Bottom) TopBottom(System.Windows.Media.Imaging.BitmapSource bmp)
    {
        var e = All(bmp);
        return (e.Top, e.Bottom);
    }

    /// <summary>Top, bottom, left and right bands (about 6% deep), from a 48-pixel-wide copy; works on any thread for a frozen bitmap.</summary>
    public static (Color Top, Color Bottom, Color Left, Color Right) All(System.Windows.Media.Imaging.BitmapSource bmp)
    {
        try
        {
            double s = 48.0 / Math.Max(1, bmp.PixelWidth);
            System.Windows.Media.Imaging.BitmapSource small = new System.Windows.Media.Imaging.TransformedBitmap(bmp, new ScaleTransform(s, s));
            small = new System.Windows.Media.Imaging.FormatConvertedBitmap(small, PixelFormats.Bgra32, null, 0);
            int w = small.PixelWidth, h = Math.Max(1, small.PixelHeight);
            var px = new byte[w * h * 4];
            small.CopyPixels(px, w * 4, 0);
            int band = Math.Max(1, (int)Math.Round(h * 0.06)), sideBand = Math.Max(1, (int)Math.Round(w * 0.06));
            Color Avg(int x0, int x1, int y0, int y1)
            {
                long r = 0, g = 0, b = 0, n = 0;
                for (int y = y0; y < y1; y++)
                    for (int x = x0; x < x1; x++) { int i = (y * w + x) * 4; b += px[i]; g += px[i + 1]; r += px[i + 2]; n++; }
                return n == 0 ? Color.FromRgb(0x1A, 0x15, 0x17) : Color.FromRgb((byte)(r / n), (byte)(g / n), (byte)(b / n));
            }
            return (Avg(0, w, 0, band), Avg(0, w, h - band, h), Avg(0, sideBand, 0, h), Avg(w - sideBand, w, 0, h));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or NotSupportedException)
        {
            var d = Color.FromRgb(0x1A, 0x15, 0x17);
            return (d, d, d, d);
        }
    }
}

public partial class MainWindow
{
    /// <summary>v1.48 only the poster is behind Details so far (no saved artwork for this title).</summary>
    private bool _ddArtPosterOnly;

    /// <summary>
    /// v1.48 Discover, a Series part (earlier or later entry) or a linked work without saved artwork: the backdrop becomes the open
    /// title's own VNDB screenshot (the hero pick when the filters allow it, never a flagged one), with the same soft copy, shading
    /// and palette highlight as Want to read › Single title. The page was almost black before: the backdrop existed only there.
    /// </summary>
    private void UpgradeDdArtFromShots(string vnId)
    {
        if (!TvDdOpen || DdRow?.Result.Vn.Id != vnId || _ddShots.Count == 0) return;
        var hero = Core.Vndb.ScreenshotPicker.HeroCandidate(_ddShots);
        var pick = (hero is not null && !hero.IsSensitive ? hero : null) ?? _ddShots.FirstOrDefault(x => !x.IsSensitive);
        if (pick is null) { Log.Info($"TV Details: {vnId} keeps its poster backdrop (no unflagged screenshot)"); return; }
        int v = _ddArtVer;
        var cache = S.Screenshots;
        double dpi = VisualTreeHelperDpi();
        int width = (int)Math.Min(2560, Math.Max(1280, TvRoot.ActualWidth * dpi));
        Task.Run(async () =>
        {
            string? p = cache.TryGet(pick.Url) ?? await cache.GetAsync(pick.Url);
            if (p is null || !System.IO.File.Exists(p)) return (Src: (System.Windows.Media.Imaging.BitmapSource?)null, Soft: (System.Windows.Media.Imaging.BitmapSource?)null, Pal: (VNLibrary.Core.Models.ThemePalette?)null);
            return (Src: Art.LoadUpTo(p, width), Soft: Art.LoadSoft(p, 320, 4), Pal: ThemeFor(p));
        }).ContinueWith(t =>
        {
            if (v != _ddArtVer || !TvDdOpen || DdRow?.Result.Vn.Id != vnId || !_ddArtPosterOnly) return;
            if (!t.IsCompletedSuccessfully || t.Result.Src is not { } src) { Log.Info($"TV Details: {vnId} screenshot backdrop couldn't load; poster kept"); return; }
            _ddArtPosterOnly = false;
            TvDdSingleImg.Source = src;
            TvDdSingleSoft.Source = t.Result.Soft;
            ApplyDdSingleHighlight(t.Result.Pal);
            if (Animate && !DebugNoFx("ddartfade")) TvDdSingleArt.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0.35, 1, Ms(240)) { EasingFunction = MotionEase });
            Log.Info($"TV Details: backdrop of {vnId} '{DdRow?.Title}' is its VNDB screenshot {src.PixelWidth}x{src.PixelHeight} ({(ReferenceEquals(pick, hero) ? "hero pick" : "first unflagged")})");
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }
}

public partial class MainWindow
{
    /// <summary>
    /// v1.48 verification hook: each character as a keyboard types it. WPF raises PreviewKeyDown / KeyDown for the key; only when
    /// nobody handled it does Windows translate the key into a character (TranslateMessage → WM_CHAR → TextInput). That is how a
    /// handled I lost its letter, so the hook follows the same rule and logs what the focused field holds afterwards.
    /// </summary>
    private void DebugType(string text)
    {
        if (PresentationSource.FromVisual(this) is not { } src) return;
        var dropped = new List<char>();
        foreach (char ch in text)
        {
            var target = Keyboard.FocusedElement ?? this;
            Key key = ch == ' ' ? Key.Space : char.IsLetter(ch) ? Key.A + (char.ToUpperInvariant(ch) - 'A') : char.IsDigit(ch) ? Key.D0 + (ch - '0') : Key.OemPeriod;
            var down = new KeyEventArgs(Keyboard.PrimaryDevice, src, Environment.TickCount, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent, Source = target };
            string before = (Keyboard.FocusedElement as TextBox)?.Text ?? "";
            InputManager.Current.ProcessInput(down);
            if ((Keyboard.FocusedElement as TextBox)?.Text != before) continue; // the field took it on KeyDown itself (Space)
            if (down.Handled) { dropped.Add(ch); continue; }
            TextCompositionManager.StartComposition(new TextComposition(InputManager.Current, Keyboard.FocusedElement ?? target, ch.ToString()));
        }
        var box = Keyboard.FocusedElement as TextBox;
        Log.Info($"Debug type: '{text}' → field '{(box?.Tag ?? box?.Name)}' text '{box?.Text}'; {(dropped.Count == 0 ? "no key taken by a shortcut" : $"taken by shortcuts: '{new string(dropped.ToArray())}'")}; focus {PadNavigator.DescribeFocus(this)}");
    }
}
