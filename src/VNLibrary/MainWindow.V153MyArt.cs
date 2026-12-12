using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using VNLibrary.Controls;
using VNLibrary.Core;
using VNLibrary.Core.Input;
using VNLibrary.Core.Models;
using VNLibrary.Core.Storage;
using VNLibrary.Services;
using VNLibrary.ViewModels;

namespace VNLibrary;

/// <summary>
/// v1.53 My Artwork: a per-title gallery of kept pictures (VN Library and Game Shelf alike). Pictures come from the background
/// preview (Save to My Artwork: kept, not applied, no rotation) or from the title's current background (Save current background:
/// the exact file in use, or the rotation picture on screen, with its recorded source link). From the gallery a picture opens full
/// screen, becomes the background (the usual preview, framing and Apply), joins a wallpaper set, or becomes the poster (the poster
/// editor: the real card frame, pan, zoom, reset). Files live once in the shared picture pool; see <see cref="MyArtworkStore"/>.
/// </summary>
public partial class MainWindow
{
    private MyArtworkStore? _myArt;
    private MyArtworkStore MyArt => _myArt ??= new MyArtworkStore(S.Paths.Root);
    private static string ArtOwner(EntryViewModel vm) => MyArtworkStore.OwnerOf(vm.Id);
    private int MyArtCount(EntryViewModel vm) => MyArt.For(ArtOwner(vm)).Count;

    /// <summary>Keeps a picture in the title's gallery (one pool copy for identical bytes). Returns the item, or null when it failed.</summary>
    private MyArtworkItem? SaveToMyArtwork(EntryViewModel vm, string file, int w, int h, string? source, string? page, string how)
    {
        try
        {
            var rel = S.Rotations.Store(file);
            if ((w <= 0 || h <= 0) && Art.PixelSize(file) is { } px) (w, h) = (px.Width, px.Height);
            var (item, existed) = MyArt.Add(ArtOwner(vm), rel, w, h, source, page is { Length: > 0 } && !page.StartsWith("data:", StringComparison.Ordinal) ? page : null);
            if (!existed) MyArt.Save();
            _vm.SetStatus(existed ? $"Already in My Artwork for {vm.Title} ({item.SizeText})." : $"Saved to My Artwork for {vm.Title} ({item.SizeText}). Nothing was applied.");
            Log.Info($"My Artwork: '{vm.Title}' {(existed ? "already has" : "kept")} {rel} {item.SizeText} from {source ?? "?"} ({how}); {MyArtCount(vm)} item(s)");
            return item;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _vm.SetStatus($"The picture couldn't be kept: {ex.Message}", error: true);
            Log.Warn($"My Artwork: '{vm.Title}' not saved ({ex.Message})");
            return null;
        }
    }

    /// <summary>The background on screen for a title now: a wallpaper set's current picture, else the custom background, with what is known of its source.</summary>
    private (string Path, string What, string? Source, string? Page, int W, int H)? CurrentBackgroundOf(EntryViewModel vm)
    {
        if (RotationShown.TryGetValue(vm.Id, out var rot) && File.Exists(rot.Path) && S.Rotations.SetOf(vm.Id) is { } set)
        {
            var cur = S.Rotations.Doc.Current.TryGetValue(vm.Id, out var cid) ? set.Entries.FirstOrDefault(e => e.Id == cid) : null;
            int at = cur is null ? 0 : set.Entries.IndexOf(cur) + 1;
            return (rot.Path, $"picture {at} of {set.Entries.Count} in “{set.Name}” (on screen now)", cur?.Source, cur?.Page, cur?.Width ?? 0, cur?.Height ?? 0);
        }
        if (S.Paths.ResolveArt(vm.Model.BackgroundFile) is { } bg && File.Exists(bg))
        {
            string? source = null, page = null; int w = 0, h = 0;
            try
            {
                var p = Path.Combine(S.Paths.Root, "background-sources.json");
                if (File.Exists(p) && JsonNode.Parse(File.ReadAllText(p))?[vm.Id.ToString()] is JsonObject rec)
                {
                    source = rec["source"]?.ToString(); page = rec["page"]?.ToString();
                    w = rec["width"]?.GetValue<int>() ?? 0; h = rec["height"]?.GetValue<int>() ?? 0;
                }
            }
            catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or InvalidOperationException or FormatException) { Log.Warn($"My Artwork: background source record unreadable ({ex.Message})"); }
            return (bg, "the background in use", source ?? "current background", page, w, h);
        }
        return null;
    }

    private void SaveCurrentBackgroundToMyArtwork(EntryViewModel vm, Action then)
    {
        if (CurrentBackgroundOf(vm) is not { } cb) { _vm.SetStatus($"{vm.Title} has no custom background or wallpaper set picture to keep."); then(); return; }
        var item = SaveToMyArtwork(vm, cb.Path, cb.W, cb.H, cb.Source, cb.Page, $"current background: {cb.What}");
        if (item is not null) _vm.SetStatus($"{_vm.Status} Kept: {cb.What}.");
        then();
    }

    // ---------- the gallery ----------

    /// <summary>My Artwork for one title: what's kept, newest first, plus Save current background. A picture opens its actions.</summary>
    private void OpenMyArtwork(EntryViewModel vm, FrameworkElement anchor, Action back, string? focusKey = null)
    {
        void Again(string? k) => OpenMyArtwork(vm, anchor, back, k);
        var items = MyArt.For(ArtOwner(vm));
        var rows = new List<SheetRow>();
        var cb = CurrentBackgroundOf(vm);
        rows.Add(new(null, false, "Save current background", false, "Save current background to My Artwork", () => SaveCurrentBackgroundToMyArtwork(vm, () => Again("savecur")))
            { Glyph = MenuGlyphs.Save, Key = "savecur", Enabled = cb is not null, Note = cb is { } c ? $"Keeps {c.What}{(c.Source is { } s ? $" · {s}" : "")}" : "No custom background now" });
        if (items.Count == 0)
            rows.Add(new(null, false, "Nothing kept yet", false, "Nothing kept yet", () => { }) { Heading = true });
        foreach (var it in items)
        {
            var item = it;
            var path = S.Paths.ResolveArt(item.File);
            bool ok = path is not null && File.Exists(path);
            string used = MyArtUses(vm, item);
            rows.Add(new SheetRow(null, false, $"{item.SizeText}{(item.Width > 0 && item.Height > item.Width ? " · portrait" : "")}", false, $"My Artwork picture {item.SizeText} from {item.Source}", () => OpenMyArtworkItem(vm, item, anchor, () => Again("i" + item.Id.ToString("N"))))
            {
                Key = "i" + item.Id.ToString("N"), Opens = true, Sub = $"{item.Source ?? "kept"} · {item.AddedUtc.ToLocalTime():d MMM yyyy}{(used.Length > 0 ? " · " + used : "")}", Note = ok ? null : "Missing",
                ThumbShape = item.Height > item.Width ? SheetThumb.Poster : SheetThumb.Wide, Thumb = ok ? () => Task.FromResult<string?>(path) : null,
            });
        }
        OpenTvSheet("My Artwork", $"{vm.Title} · {items.Count} kept", rows, anchor, "my artwork", focusKey: focusKey, onCancel: back,
            width: Math.Clamp(TvLayoutWidth() - 240, 640, 1000), hintColumn: true);
        Log.Info($"My Artwork: '{vm.Title}' opened, {items.Count} item(s)");
    }

    /// <summary>What else uses the same stored file ("background", "poster", "in 2 sets").</summary>
    private string MyArtUses(EntryViewModel vm, MyArtworkItem item)
    {
        var parts = new List<string>();
        static bool Same(string? a, string b) => a is not null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        if (Same(vm.Model.BackgroundFile, item.File)) parts.Add("background");
        if (Same(vm.Model.CoverFile, item.File)) parts.Add("poster");
        int sets = S.Rotations.Doc.Sets.Count(s => s.Entries.Any(e => Same(e.File, item.File)));
        if (sets > 0) parts.Add(sets == 1 ? "in a wallpaper set" : $"in {sets} wallpaper sets");
        return string.Join(", ", parts);
    }

    private void OpenMyArtworkItem(EntryViewModel vm, MyArtworkItem item, FrameworkElement anchor, Action back)
    {
        var path = S.Paths.ResolveArt(item.File);
        bool ok = path is not null && File.Exists(path);
        var rows = new List<SheetRow>
        {
            new(null, false, "Open original", false, "Open original", () => PreviewMyArtwork(vm, item, path!, back, then: null)) { Glyph = MenuGlyphs.Open, Key = "open", Enabled = ok, Note = "Full screen, as the background would look" },
            new(null, false, "Apply as background…", false, "Apply as background", () => PreviewMyArtwork(vm, item, path!, back, then: null)) { Glyph = MenuGlyphs.Picture, Key = "apply", Enabled = ok, Primary = true, Note = "Preview and frame it, then Apply" },
            new(null, false, "Add to rotation…", false, "Add to rotation", () => PreviewMyArtwork(vm, item, path!, back, then: f => OpenAddToRotation(f, null))) { Glyph = "", Key = "rotate", Enabled = ok, Note = "Into a wallpaper set (same stored file)" },
            new(null, false, "Use as poster…", false, "Use as poster", () => OpenPosterEditor(vm, item.File, item.Source, back)) { Glyph = "", Key = "poster", Enabled = ok, Note = "Frame it inside the card, then Save" },
        };
        if (item.Page is { } page) rows.Add(new(null, false, "Open source page", false, "Open source page", () => WantOpenUrl(page, new Uri(page).Host)) { Glyph = MenuGlyphs.Open, Key = "page", Note = new Uri(page).Host });
        rows.Add(new(null, false, "Remove from My Artwork", false, "Remove from My Artwork", () =>
        {
            MyArt.Remove(item.Id); MyArt.Save();
            int freed = CollectArtPool();
            Log.Info($"My Artwork: '{vm.Title}' removed {item.File} ({(freed > 0 ? "file freed" : "file kept: still used elsewhere or by another item")})");
            _vm.SetStatus($"Removed from My Artwork.{(MyArtUses(vm, item) is { Length: > 0 } u ? $" The picture stays as the {u}." : "")}");
            back();
        }) { Glyph = MenuGlyphs.Remove, Key = "remove", Note = "Backgrounds, posters and sets using it keep it" });
        OpenTvSheet(item.SizeText, $"{vm.Title} · {item.Source ?? "kept"}", rows, anchor, "my artwork item", back: back, onCancel: back,
            width: Math.Clamp(TvLayoutWidth() - 300, 600, 900), hintColumn: true,
            preview: ok ? new Image { Height = 170, Stretch = Stretch.Uniform, Margin = new Thickness(0, 0, 0, 14), Source = Art.Load(path, 600), HorizontalAlignment = HorizontalAlignment.Center } : null);
    }

    /// <summary>The shared pool keeps only files something uses: wallpaper sets, backgrounds, covers and My Artwork.</summary>
    private int CollectArtPool() =>
        S.Rotations.CollectGarbage(AllCards().SelectMany(v => new[] { v.Model.BackgroundFile, v.Model.CoverFile }).Concat(MyArt.Files));

    /// <summary>A gallery picture in the full-screen background preview (Apply makes it the background; Back returns to the gallery).</summary>
    private void PreviewMyArtwork(EntryViewModel vm, MyArtworkItem item, string path, Action back, Action<BgFind>? then)
    {
        var anchor = PadNavigator.FocusOf(this) as FrameworkElement ?? TvRoot;
        if (TvSheetOpen) CloseTvSheet("my artwork preview", null);
        var f = new BgFind { Vm = vm, Anchor = anchor, Back = () => Dispatcher.BeginInvoke(back, DispatcherPriority.Loaded), Vn = !GamesActive, Query = vm.Title, DefaultQuery = vm.Title, Sources = [BgSource.Wallhaven], FromMyArt = item };
        _bgFind = f;
        if (then is not null) _bgAfterReady = () => then(f);
        StartBgPreview(f, new BgHit(BgSource.File, item.Id.ToString("N")[..12], path, path, item.Page ?? "", item.Width, item.Height, null), "rotation");
    }

    // ---------- the preview's Save to My Artwork ----------

    private Button? _bgPvKeep;

    private void BuildBgKeepButton(Func<string, string, string, Action, bool, Button> btn) =>
        _bgPvKeep = btn("Save to My Artwork", "bgpvkeep", MenuGlyphs.Save, () => { if (_bgFind is { } f) KeepPreview(f); }, false);

    private void KeepPreview(BgFind f)
    {
        if (f.PvState != "ready" || f.PreviewFile is not { } file || f.Previewing is not { } h) return;
        var item = SaveToMyArtwork(f.Vm, file, f.PvSize?.W ?? 0, f.PvSize?.H ?? 0, h.Source == BgSource.File ? "local file" : h.SourceName, h.PageUrl, "background preview");
        if (item is not null) f.FromMyArt = item;
        UpdateBgPreviewChrome(f);
    }

    private void UpdateBgKeepButton(BgFind f, bool ready)
    {
        if (_bgPvKeep is null) return;
        _bgPvKeep.IsEnabled = ready && f.FromMyArt is null;
        _bgPvKeep.Visibility = f.RotationEntry is null ? Visibility.Visible : Visibility.Collapsed;
        SetBgButtonText(_bgPvKeep, f.FromMyArt is null ? "Save to My Artwork" : "In My Artwork");
    }

    // ---------- the poster editor ----------

    private Grid? _pe;
    private FramedImage? _peImg;
    private TextBlock? _peInfo;
    private (EntryViewModel Vm, string File, string? Source, Action Back, (int W, int H) Size)? _peFor;
    /// <summary>v1.54 the poster belongs to a saved Want to read work (Wishlist.SetArt), not to a library card.</summary>
    private WantToReadItem? _peWant;
    private string? _peSourceUrl;
    private bool PosterEditOpen => _pe is { Visibility: Visibility.Visible };
    private const double PeW = 520, PeH = 780;

    private Button? _peFrame;
    private StackPanel? _peBar;
    private TextBlock? _peError;
    private Action? _peSaved;

    /// <summary>
    /// v1.54 two focus places: the picture (D-pad and the left stick move it; A goes to the buttons) and the button row (Left / Right
    /// choose, A presses, Up goes back to the picture). LB / RB zoom, X resets and B cancels from either. v1.53 sent every press to the
    /// crop: A always saved, so Zoom in / Zoom out / Reset / Cancel could not be reached with a controller.
    /// </summary>
    private void EnsurePosterEditor()
    {
        if (_pe is not null) return;
        _pe = new Grid { Visibility = Visibility.Collapsed, Background = new SolidColorBrush(Color.FromArgb(0xF2, 0x0B, 0x08, 0x09)) };
        AutomationProperties.SetName(_pe, "Poster editor");
        _peImg = new FramedImage { ForceFit = ArtFit.Fill, MaxUpscale = 0, AllowPan = true, Width = PeW, Height = PeH };
        AutomationProperties.SetName(_peImg, "Poster frame");
        System.ComponentModel.DependencyPropertyDescriptor.FromProperty(FramedImage.FramingProperty, typeof(FramedImage)).AddValueChanged(_peImg, (_, _) => { if (PosterEditOpen) PeInfo(); }); // mouse drag too
        var card = new Border { Width = PeW, Height = PeH, CornerRadius = new CornerRadius(16), ClipToBounds = true, Child = _peImg, BorderThickness = new Thickness(2), BorderBrush = new SolidColorBrush(Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF)) };
        RoundClip.SetRadius(card, 16);
        // the picture is a focus place of its own (white ring when the controller moves it)
        _peFrame = new Button { Style = (Style)FindResource("TvShotFrame"), Content = card, Tag = "peframe", Focusable = true, Cursor = Cursors.SizeAll, HorizontalAlignment = HorizontalAlignment.Center }; // the ring hugs the 2:3 card
        AutomationProperties.SetName(_peFrame, "Poster picture: move it");
        _peFrame.PreviewMouseLeftButtonDown += (_, _) => PadNavigator.SetFocus(_peFrame); // a click (or drag) on the picture only moves it
        _peFrame.MouseWheel += (_, e) => { e.Handled = true; PeZoom(e.Delta > 0 ? ProfileFraming.ZoomStep : 1 / ProfileFraming.ZoomStep, "wheel"); };
        var title = new TextBlock { FontSize = 30, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, Text = "Poster", Margin = new Thickness(0, 0, 0, 6), HorizontalAlignment = HorizontalAlignment.Center };
        _peInfo = new TextBlock { FontSize = 19, Foreground = new SolidColorBrush(Color.FromRgb(0xEA, 0xDF, 0xD9)), Margin = new Thickness(0, 0, 0, 18), HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center };
        _peError = new TextBlock { FontSize = 21, Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x8A, 0x80)), Margin = new Thickness(0, 14, 0, 0), HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 900, Visibility = Visibility.Collapsed };
        AutomationProperties.SetName(_peError, "Poster editor error");
        Button B(string text, string tag, Action run, bool accent = false)
        {
            var b = new Button { Style = (Style)FindResource(accent ? "TvAccentButton" : "TvButton"), Tag = tag, Height = 56, FontSize = 20, Padding = new Thickness(22, 0, 22, 0), Margin = new Thickness(8, 0, 8, 0), Content = text };
            AutomationProperties.SetName(b, text); b.Click += (_, _) => run(); return b;
        }
        _peBar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 22, 0, 0), Children =
        {
            B("Zoom out", "pezoomout", () => PeZoom(1 / ProfileFraming.ZoomStep, "button")), B("Zoom in", "pezoomin", () => PeZoom(ProfileFraming.ZoomStep, "button")),
            B("Reset", "pereset", () => PeReset("button")), B("Save poster", "pesave", () => SavePoster("button"), accent: true), B("Cancel", "pecancel", () => ClosePosterEditor("Cancel", saved: false)),
        } };
        var col = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Children = { title, _peInfo, _peFrame, _peBar, _peError }, LayoutTransform = TvScale };
        _pe.Children.Add(col);
        Panel.SetZIndex(_pe, 905);
        Grid.SetRowSpan(_pe, 2);
        TvRoot.Children.Add(_pe);
        // the left stick moves the picture wherever focus is (analog: slow for a light push)
        _pad.LeftStickMoved += (x, y, dt) => { if (PosterEditOpen) PePan(x * dt * PeW * 1.4, y * dt * PeW * 1.4); };
    }

    private Button PeButton(string tag) => _peBar!.Children.OfType<Button>().First(b => b.Tag as string == tag);
    private bool PeOnFrame => ReferenceEquals(PadNavigator.FocusOf(this), _peFrame);

    /// <summary>The poster editor on a picture: the card's own 2:3 frame, Fill, pan (drag, D-pad, stick), zoom, reset; Save keeps the crop.
    /// <paramref name="back"/> runs on Cancel; <paramref name="saved"/> (else <paramref name="back"/>) after a successful save.</summary>
    private void OpenPosterEditor(EntryViewModel vm, string poolFile, string? source, Action back, ArtFraming? start = null, Action? saved = null, WantToReadItem? want = null, string? sourceUrl = null)
    {
        _peWant = want; _peSourceUrl = sourceUrl;
        var path = S.Paths.ResolveArt(poolFile);
        if (path is null || !File.Exists(path) || Art.PixelSize(path) is not { } px) { _vm.SetStatus("That picture isn't available."); ShowTvToast("That picture isn't available", ok: false); back(); return; }
        if (TvSheetOpen) CloseTvSheet("poster editor", null);
        EnsurePosterEditor();
        _peFor = (vm, poolFile, source, back, (px.Width, px.Height));
        _peSaved = saved;
        _peImg!.Source = Art.Load(path, 1600);
        _peImg.Framing = (start ?? (want is null && string.Equals(vm.Model.CoverFile, poolFile, StringComparison.OrdinalIgnoreCase) ? vm.Model.CoverFraming : null) ?? ArtFraming.Default) with { Fit = ArtFit.Fill };
        _peError!.Visibility = Visibility.Collapsed;
        _pe!.Visibility = Visibility.Visible;
        _pad.LeftStickCaptured = true;
        PeInfo();
        PadNavigator.SetFocus(_peFrame!);
        Log.Info($"Poster editor: '{vm.Title}' {poolFile} {px.Width}x{px.Height}");
        QueueTvHints();
    }

    private void PeInfo()
    {
        if (_peFor is not { } p || _peImg is null) return;
        var (x, y, w, h) = PosterCrop.SourceRect(p.Size.W, p.Size.H, _peImg.Framing);
        bool room = w < p.Size.W || h < p.Size.H;
        _peInfo!.Text = $"{p.Vm.Title} · picture {p.Size.W}×{p.Size.H} · the card shows {w}×{h} · zoom {(_peImg.Framing?.Zoom ?? 1) * 100:0}%"
            + (room ? "" : "\nThe whole picture fits the card: zoom in to move it.");
    }

    private void PeZoom(double factor, string how)
    {
        if (_peFor is not { } p) return;
        _peImg!.Framing = ProfileFraming.Zoom(_peImg.Framing ?? ArtFraming.Default, factor, p.Size.W, p.Size.H, PeW, PeH) with { Fit = ArtFit.Fill };
        PeInfo(); Log.Info($"Poster editor: zoom {(_peImg.Framing?.Zoom ?? 1) * 100:0}% ({how})");
    }

    private void PePan(double dx, double dy)
    {
        if (_peFor is not { } p) return;
        var fr = _peImg!.Framing ?? ArtFraming.Default;
        _peImg.Framing = ProfileFraming.Pan(fr, p.Size.W, p.Size.H, PeW, PeH, dx, dy) with { Fit = ArtFit.Fill };
        PeInfo();
    }

    private void PeReset(string how) { _peImg!.Framing = ArtFraming.Default with { Fit = ArtFit.Fill }; PeInfo(); Log.Info($"Poster editor: reset ({how})"); }

    /// <summary>Saves the crop. On success the card's poster changes at once, the editor closes, the invoking screen comes back with
    /// "Poster saved"; on failure the editor stays open with the reason.</summary>
    private void SavePoster(string how)
    {
        if (_peFor is not { } p) return;
        var vm = p.Vm; var fr = (_peImg!.Framing ?? ArtFraming.Default).Normalize() with { Fit = ArtFit.Fill };
        if (_peWant is { } want) { SaveWantPoster(want, p, fr, how); return; }
        var (oldFile, oldFraming) = (vm.Model.CoverFile, vm.Model.CoverFraming);
        vm.Model.CoverFile = p.File; // the pool file itself: no second copy
        vm.Model.CoverFraming = fr.IsDefault ? ArtFraming.Default : fr;
        bool ok;
        try { ok = DebugEnv("VNLIBRARY_DEBUG_POSTER_SAVE_FAIL") != "1" && SaveLibrary(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn($"Poster editor: save failed ({ex.Message})"); ok = false; }
        if (!ok)
        {
            vm.Model.CoverFile = oldFile; vm.Model.CoverFraming = oldFraming;
            _peError!.Text = "The poster couldn't be saved (the library file could not be written). Nothing changed; try Save poster again.";
            _peError.Visibility = Visibility.Visible;
            Log.Warn($"Poster editor: '{vm.Title}' save failed ({how}); editor kept open");
            PadNavigator.SetFocus(PeButton("pesave"));
            return;
        }
        if (GamesActive) MarkGsCustomCover(vm);
        vm.RefreshArtwork();
        RefreshPosterEverywhere(vm);
        var (x, y, w, h) = PosterCrop.SourceRect(p.Size.W, p.Size.H, fr);
        Log.Info($"Poster editor: '{vm.Title}' poster saved from {p.File} crop {x},{y} {w}x{h} (focus {fr.FocusX:0.000},{fr.FocusY:0.000}, zoom {fr.Zoom:0.00}, {how})");
        _vm.SetStatus($"Poster saved for {vm.Title}.");
        ClosePosterEditor("saved", saved: true);
        ShowTvToast("Poster saved", ok: true, sub: vm.Title);
    }

    /// <summary>v1.54 a saved poster shows at once wherever the card is drawn (Cover is bound everywhere; Game Shelf Details and the
    /// Steam-view pages draw their own copies).</summary>
    private void RefreshPosterEverywhere(EntryViewModel vm)
    {
        foreach (var other in AllCards().Where(v => v.Id == vm.Id && !ReferenceEquals(v, vm))) other.RefreshArtwork();
        if (GsDetailsOpen && GdEntry()?.Id == vm.Id) RenderGsDetails();
    }

    /// <summary>v1.54 a saved-only Want to read work: the framed picture becomes its own poster (kept by Update from VNDB); no library entry.</summary>
    private void SaveWantPoster(WantToReadItem want, (EntryViewModel Vm, string File, string? Source, Action Back, (int W, int H) Size) p, ArtFraming fr, string how)
    {
        var path = S.Paths.ResolveArt(p.File);
        bool ok = path is not null && File.Exists(path) && DebugEnv("VNLIBRARY_DEBUG_POSTER_SAVE_FAIL") != "1"
            && Wishlist.SetArt(want.VnId, WantArtSlot.Poster, path, _peSourceUrl ?? want.PosterArt?.SourceUrl ?? p.Source, fr.IsDefault ? ArtFraming.Default : fr);
        if (!ok)
        {
            _peError!.Text = "The poster couldn't be saved (the file could not be written). Nothing changed; try Save poster again.";
            _peError.Visibility = Visibility.Visible;
            Log.Warn($"Poster editor: Want to read {want.VnId} save failed ({how}); editor kept open");
            PadNavigator.SetFocus(PeButton("pesave"));
            return;
        }
        var (x, y, w, h) = PosterCrop.SourceRect(p.Size.W, p.Size.H, fr);
        Log.Info($"Poster editor: Want to read {want.VnId} '{want.Title}' poster saved from {p.File} crop {x},{y} {w}x{h} (zoom {fr.Zoom:0.00}, {how}); not added to the library");
        if (_tv && _tvPage == LibraryPage.WantToRead) ReloadWant(want.VnId, keepScroll: true);
        _vm.SetStatus($"Poster saved for {want.Title}.");
        ClosePosterEditor("saved", saved: true);
        ShowTvToast("Poster saved", ok: true, sub: want.Title);
    }

    private void ClosePosterEditor(string how, bool saved)
    {
        if (_pe is null || _peFor is not { } p) return;
        _peWant = null; _peSourceUrl = null;
        _pe.Visibility = Visibility.Collapsed; _peImg!.Source = null; _peFor = null;
        _pad.LeftStickCaptured = false;
        var after = saved ? _peSaved ?? p.Back : p.Back;
        _peSaved = null;
        if (!saved) Log.Info($"Poster editor: closed ({how}); poster unchanged");
        if (GsDetailsOpen && GdEntry() == p.Vm) RenderGsDetails();
        after();
        QueueTvHints();
    }

    private bool HandlePosterEditPad(NavCommand cmd)
    {
        if (!PosterEditOpen) return false;
        double step = ProfileFraming.Nudge * 2 * PeW;
        var f = PadNavigator.FocusOf(this) as FrameworkElement;
        bool onFrame = ReferenceEquals(f, _peFrame) || f is null || !_pe!.IsAncestorOf(f);
        switch (cmd)
        {
            case NavCommand.PrevTab: PeZoom(1 / ProfileFraming.ZoomStep, "LB"); break;
            case NavCommand.NextTab: PeZoom(ProfileFraming.ZoomStep, "RB"); break;
            case NavCommand.Menu: PeReset("X"); break;
            case NavCommand.Back: ClosePosterEditor("B", saved: false); break;
            case NavCommand.StickLeft or NavCommand.StickLeftRepeat: PePan(-step, 0); break;   // stick marks (when not captured as analog)
            case NavCommand.StickRight or NavCommand.StickRightRepeat: PePan(step, 0); break;
            case NavCommand.Left when onFrame: PePan(-step, 0); break;
            case NavCommand.Right when onFrame: PePan(step, 0); break;
            case NavCommand.Up when onFrame: PePan(0, -step); break;
            case NavCommand.Down when onFrame: PePan(0, step); break;
            case NavCommand.Accept when onFrame:
                PadNavigator.SetFocus(PeButton("pesave"));
                Log.Info("Poster editor: A on the picture → the buttons (Save poster)");
                break;
            case NavCommand.Up: PadNavigator.SetFocus(_peFrame!); break;
            case NavCommand.Left or NavCommand.Right:
            {
                var bar = _peBar!.Children.OfType<Button>().ToList();
                int at = bar.IndexOf(f as Button ?? bar[0]), to = Math.Clamp(at + (cmd == NavCommand.Right ? 1 : -1), 0, bar.Count - 1);
                PadNavigator.SetFocus(bar[to]);
                break;
            }
            case NavCommand.Accept when f is Button b: PadNavigator.Activate(b); break;
        }
        QueueTvHints();
        return true;
    }

    private bool PosterEditKey(Key key)
    {
        if (!PosterEditOpen) return false;
        switch (key)
        {
            case Key.Left: return HandlePosterEditPad(NavCommand.Left);
            case Key.Right: return HandlePosterEditPad(NavCommand.Right);
            case Key.Up: return HandlePosterEditPad(NavCommand.Up);
            case Key.Down: return HandlePosterEditPad(NavCommand.Down);
            case Key.OemPlus or Key.Add: return HandlePosterEditPad(NavCommand.NextTab);
            case Key.OemMinus or Key.Subtract: return HandlePosterEditPad(NavCommand.PrevTab);
            case Key.R: return HandlePosterEditPad(NavCommand.Menu);
            case Key.Enter or Key.Space: return HandlePosterEditPad(NavCommand.Accept);
            case Key.Tab: PadNavigator.SetFocus(PeOnFrame ? PeButton("pesave") : _peFrame!); QueueTvHints(); return true;
            case Key.Escape or Key.Back: return HandlePosterEditPad(NavCommand.Back);
        }
        return true;
    }

    private IEnumerable<(string Pad, string Key, string Text, Action Run)> PosterEditHints()
    {
        if (PeOnFrame)
        {
            yield return ("", "Arrows", "Move picture", () => { });
            yield return ("A", "Enter", "Buttons", () => HandlePosterEditPad(NavCommand.Accept));
        }
        else
        {
            yield return ("A", "Enter", PadNavigator.FocusOf(this) is Button fb ? AutomationProperties.GetName(fb) : "Select", () => HandlePosterEditPad(NavCommand.Accept));
            yield return ("", "↑", "Move picture", () => HandlePosterEditPad(NavCommand.Up));
        }
        yield return ("LB", "−", "Zoom out", () => HandlePosterEditPad(NavCommand.PrevTab));
        yield return ("RB", "+", "Zoom in", () => HandlePosterEditPad(NavCommand.NextTab));
        yield return ("X", "R", "Reset", () => HandlePosterEditPad(NavCommand.Menu));
        yield return ("B", "Esc", "Cancel", () => HandlePosterEditPad(NavCommand.Back));
    }

    /// <summary>Game Shelf: a poster the user framed is theirs (never replaced by a catalog cover or Steam's capsule).</summary>
    private void MarkGsCustomCover(EntryViewModel vm)
    {
        foreach (var m in AllGameMeta.Where(m => m.EntryId == vm.Id && m.CatalogId is not null))
            try { var d = S.Games.CacheDir(m.CatalogId!); Directory.CreateDirectory(d); File.WriteAllText(Path.Combine(d, GsCustomCoverMarker), "my artwork poster"); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn($"Poster editor: custom marker not written ({ex.Message})"); }
        try { File.Delete(Path.Combine(S.Paths.Root, "art", vm.Id.ToString("N"), AutoCoverMarker)); } catch (IOException) { }
    }

    // ---------- Details entry points ----------

    private void TvMyArtTab_Click(object sender, RoutedEventArgs e)
    {
        if (TvDetails.DataContext is not EntryViewModel vm) return;
        OpenMyArtwork(vm, TvMyArtTab, () => Dispatcher.BeginInvoke(() => { UpdateMyArtCounts(vm); if (TvMyArtTab.IsVisible) PadNavigator.SetFocus(TvMyArtTab); }, DispatcherPriority.Loaded));
    }

    /// <summary>The count beside My Artwork in Details (VN and Game Shelf).</summary>
    private void UpdateMyArtCounts(EntryViewModel? vm)
    {
        if (vm is null) return;
        int n = MyArtCount(vm);
        TvMyArtCount.Text = n > 0 ? n.ToString() : "";
        if (_gdMyArt?.Content is StackPanel sp && sp.Children.OfType<TextBlock>().LastOrDefault() is { } t) t.Text = n > 0 ? $"My Artwork  {n}" : "My Artwork";
    }

    private Button? _gdMyArt;

    // ---------- Find a poster ----------

    /// <summary>Minimum size for posters: the presets, or a custom width × height.</summary>
    private void OpenPosterMinSheet(BgFind f)
    {
        var rows = ShapeRules.PosterMins.Select(m => new SheetRow(null, false, ShapeRules.MinName(m), f.Min == m, ShapeRules.MinName(m), () => { f.Min = m; Log.Info($"Find a poster: minimum size → {ShapeRules.MinName(m)}"); RenderBgFind("size"); })
            { Key = $"m{m.W}", SavedText = "Chosen", Glyph = "" }).ToList();
        rows.Add(new(null, false, "Custom…", false, "Custom minimum size", () => AskName("Minimum width × height", f.Min.W > 0 ? $"{f.Min.W}×{f.Min.H}" : "600×900", "Done", t =>
        {
            if (ShapeRules.ParseMin(t) is { } m) { f.Min = m; Log.Info($"Find a poster: minimum size → {ShapeRules.MinName(m)} (custom)"); }
            else _vm.SetStatus("Type two numbers, width and height, like 900×1350.");
            RenderBgFind("size");
        }, () => OpenPosterMinSheet(f), maxLength: 20, freeText: true)) { Key = "custom", Glyph = MenuGlyphs.Edit, Note = "Width × height, e.g. 900×1350" });
        OpenTvSheet("Minimum size", "Posters: both sides at least this, in the picture's own shape", rows, f.Anchor, "poster min size", back: () => RenderBgFind("size"), onCancel: () => RenderBgFind("size"),
            width: Math.Clamp(TvLayoutWidth() - 300, 600, 900), hintColumn: true);
    }

    /// <summary>The edition's own covers ahead of the search results: Steam's capsule (by AppID), the catalog cover (IGDB) and VNDB's cover.</summary>
    private async Task AddOfficialPosters(BgFind f)
    {
        var vm = f.Vm; var list = new List<BgHit>();
        if (vm.Model.SteamAppId is int app && await S.Catalog.SteamAssetsAsync(app) is { Capsule: { } cap })
            list.Add(new BgHit(BgSource.Official, "steam" + app, cap, cap, $"https://store.steampowered.com/app/{app}", 0, 0, null));
        if (AllGameMeta.FirstOrDefault(m => m.EntryId == vm.Id)?.CatalogId is { } cid && S.Games.ReadInfo(cid) is { CoverUrl: { } cu } info && cu.StartsWith("https://", StringComparison.Ordinal))
            list.Add(new BgHit(BgSource.Official, "catalog" + cid, cu, cu.Replace("/t_cover_big/", "/t_1080p/"), info.SourceUrl ?? cu, 0, 0, null));
        if (f.Want is { ImageUrl: { } wu, CoverHidden: false } wi && wu.StartsWith("https://", StringComparison.Ordinal)) // v1.54 a saved work's VNDB cover
            list.Add(new BgHit(BgSource.Official, "vndb" + wi.VnId, wu, wu, wi.VndbUrl, 0, 0, null));
        if (vm.Model.Vndb?.CoverUrl is { } vu && vu.StartsWith("https://", StringComparison.Ordinal) && !(vm.Model.Vndb.CoverSensitive && S.Settings.HideNsfwArtwork))
            list.Add(new BgHit(BgSource.Official, "vndb" + vm.Model.VndbId, vu, vu, $"https://vndb.org/{vm.Model.VndbId}", 0, 0, null));
        if (_bgFind != f || list.Count == 0) return;
        f.Hits.InsertRange(0, list.Where(h => !f.Hits.Any(x => x.Id == h.Id)));
        Log.Info($"Find a poster: {list.Count} official cover(s) for '{vm.Title}' ({string.Join(", ", list.Select(h => h.SourceName))})");
        if (BgResultsOpen) ShowBgResults(rebuild: true, focusIndex: 0);
    }

    /// <summary>A poster result (or a local file / pasted link): downloaded, checked to be a real picture, stored once, then framed in the card.</summary>
    private async Task PosterFromHitAsync(BgFind f, BgHit h, string from)
    {
        _vm.SetStatus($"Loading the poster from {h.SourceName}…");
        var client = BgClient; var cache = BgCacheDir;
        var (file, error) = await Task.Run(async () =>
        {
            try
            {
                byte[]? bytes; string? err = null;
                if (h.Source == BgSource.File) bytes = await File.ReadAllBytesAsync(h.OriginalUrl).ConfigureAwait(false);
                else { var r = await client.FetchAsync(h.OriginalUrl, 60_000_000, h.PageUrl.Length > 0 ? h.PageUrl : null, CancellationToken.None).ConfigureAwait(false); bytes = r.Bytes; err = r.Error; }
                if (bytes is null || ImageExtension(bytes) is not { } ext) return ((string?)null, err ?? "not an image");
                Directory.CreateDirectory(cache);
                var p = Path.Combine(cache, $"poster-{Guid.NewGuid():N}{ext}");
                await File.WriteAllBytesAsync(p, bytes).ConfigureAwait(false);
                if (Art.PixelSize(p) is null) { TryDelete(p); return (null, "the file isn't a picture this app can read"); }
                return (p, (string?)null);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return (null, ex.Message); }
        });
        if (_bgFind != f) { if (file is not null) TryDelete(file); return; }
        if (file is null) { _vm.SetStatus($"The poster couldn't be loaded: {error}.", error: true); return; }
        string rel;
        try { rel = S.Rotations.Store(file); } finally { TryDelete(file); }
        var px = Art.PixelSize(S.Paths.ResolveArt(rel));
        Log.Info($"Find a poster: {h.Source} {h.Id} → {rel} ({px?.Width}x{px?.Height} decoded) from {from}");
        _vm.SetStatus("");
        if (BgResultsOpen) { f.ResultsOffset = _bgScroll!.VerticalOffset; f.ResultsFocus = PadNavigator.FocusOf(this) as Button; _bgRoot!.Visibility = Visibility.Collapsed; }
        if (TvSheetOpen) CloseTvSheet("poster editor", null);
        OpenPosterEditor(f.Vm, rel, h.Source == BgSource.File ? "local file" : h.SourceName, () =>
        {
            if (_bgFind != f) return;
            if (from == "results" && f.Hits.Count > 0) ResumeBgResults(f); else RenderBgFind("go");
        }, saved: () => { if (_bgFind == f) CloseBgFind(f); f.Back(); }, want: f.Want, sourceUrl: h.PageUrl.Length > 0 ? h.PageUrl : h.OriginalUrl); // v1.54 saved: the search closes, back to where it was opened
    }
}
