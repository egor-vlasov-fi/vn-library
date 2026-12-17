using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using VNLibrary.Core;
using VNLibrary.Core.Models;
using VNLibrary.Core.Storage;
using VNLibrary.Core.Vndb;
using VNLibrary.Controls;
using VNLibrary.Services;

namespace VNLibrary.Views;

/// <summary>Where the editor opens: details (title, description), the VNDB search, or the artwork controls.</summary>
public enum EditSection { Details, Vndb, Artwork }

/// <summary>
/// Set as banner (v1.10): a full-size picture from the screenshot viewer to preview as the banner. Nothing is saved until
/// the editor's Save; the picture is copied into the edition's artwork folder (the source is left as it is).
/// </summary>
public sealed record BannerPreset(string Path, string Description);

public partial class EditEntryWindow : Window
{
    private readonly LibraryEntry _entry;
    private readonly bool _isNew;
    // Pending art changes: null = unchanged, "" = cleared, path = new source file.
    private string? _pendingCover, _pendingBanner, _pendingBackground;
    /// <summary>Origin of a pending banner (chosen here, or set from a screenshot); null = unchanged.</summary>
    private BannerOrigin? _pendingBannerOrigin;
    private readonly BannerPreset? _preset;
    // VNDB changes are applied on Save: a new link/refresh, or unlinking.
    private VndbLinkResult? _pendingVndb;
    private bool _unlinkVndb;
    private CancellationTokenSource? _vndbCts;
    /// <summary>v1.67 the title guessed from the executable (the install folder's name first); the VNDB search starts from it unless the
    /// title was typed by hand.</summary>
    private string? _guessedTitle;
    /// <summary>v1.67 the background VNDB suggestion for a new local edition (shown under the link status; never applied by itself).</summary>
    private string _vndbSuggest = "";
    private CancellationTokenSource? _suggestCts;

    public LibraryEntry? Result { get; private set; }
    public bool Deleted { get; private set; }

    private const string ImageFilter = "Images|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp;*.tif;*.tiff|All files|*.*";

    /// <summary>v1.45 Game Shelf's form: no VNDB or language fields; a Year field. The launch fields are the same.</summary>
    private readonly bool _game;
    /// <summary>v1.45 the year typed in the game form (null = empty or not a year).</summary>
    public int? GameYear { get; private set; }
    /// <summary>v1.45 the year field was emptied (the game has no year now).</summary>
    public bool GameYearCleared { get; private set; }

    /// <summary>v1.45 verification: the executable the next picker returns in a debug-window launch (set through the debug hook).</summary>
    public static string? DebugPickExe { get; set; }

    public EditEntryWindow(LibraryEntry entry, bool isNew, EditSection section = EditSection.Details, BannerPreset? preset = null, bool game = false, int? year = null)
    {
        _game = game;
        InitializeComponent();
        DarkWindow.Apply(this);
        _entry = entry;
        _isNew = isNew;
        _preset = preset;

        bool steam = entry.Source == EntrySource.Steam;
        Title = isNew ? "Add Local Novel" : $"Edit · {entry.Title}";
        Heading.Text = isNew ? "Add a standalone edition" : "Edit edition";
        SubHeading.Text = steam ? "Steam edition" : "Local edition · launched directly from its executable";
        DeleteButton.Visibility = isNew ? Visibility.Collapsed : Visibility.Visible;
        LocalSection.Visibility = steam ? Visibility.Collapsed : Visibility.Visible;
        SteamSection.Visibility = steam ? Visibility.Visible : Visibility.Collapsed;
        SaveButton.Content = isNew ? "Add to library" : "Save";

        TitleBox.Text = entry.Title;
        AliasesBox.Text = entry.Aliases is { Count: > 0 } al ? string.Join(", ", al) : "";
        if (!string.IsNullOrWhiteSpace(entry.ImportedTitle) && entry.ImportedTitle != entry.Title)
            AliasesHint.Text += $" Added as \"{entry.ImportedTitle}\" (still searchable).";
        EditionBox.Text = entry.Edition;
        DescriptionBox.Text = entry.EffectiveDescription;
        LangOverrideBox.Text = entry.LanguageOverride is { Count: > 0 } lo ? string.Join(", ", lo.Select(LanguageNames.Display)) : "";
        LangNoteBox.Text = entry.LanguageNote ?? "";
        ExeBox.Text = entry.ExePath ?? "";
        WorkDirBox.Text = entry.WorkingDirectory ?? "";
        ArgsBox.Text = entry.Arguments ?? "";
        TrackBox.Text = entry.TrackedExeOverride ?? "";
        RemapperCheck.IsChecked = entry.RemapperEnabled;
        SteamInfo.Text = $"AppID {entry.SteamAppId}\nInstall folder: {entry.SteamInstallDir}";
        SteamModeText.Text = entry.SteamControllerMode == SteamControllerMode.VnLibrary
            ? "Controller mode: VN Library (change it under Controller)."
            : "Controller mode: Steam Input (change it under Controller).";
        if (steam) SteamTrackBox.Text = entry.TrackedExeOverride ?? "";

        CoverPreview.Source = Art.Load(App.Services.Paths.ResolveArt(entry.EffectiveCoverFile), 300) ?? Art.CoverPlaceholder(entry.Title, entry.Edition);
        BannerPreview.Source = Art.Load(App.Services.Paths.ResolveArt(entry.BannerFile), BannerDecodeWidth);
        BannerPreview.Framing = (entry.BannerFraming ?? ArtFraming.Default).Normalize();
        BackgroundPreview.Framing = (entry.BackgroundFraming ?? ArtFraming.Default).Normalize() with { Fit = ArtFit.Fill };
        var framingProp = System.ComponentModel.DependencyPropertyDescriptor.FromProperty(FramedImage.FramingProperty, typeof(FramedImage));
        framingProp.AddValueChanged(BannerPreview, (_, _) => UpdateFramingUi());
        framingProp.AddValueChanged(BackgroundPreview, (_, _) => UpdateFramingUi());
        BannerPreview.SizeChanged += (_, _) => UpdateFramingUi();
        BackgroundPreview.SizeChanged += (_, _) => UpdateFramingUi();
        // The background preview has the library window's current shape, so the crop shown is the crop you get.
        if (Application.Current.MainWindow is MainWindow mw && mw.IsLoaded)
        {
            // v1.9: the previews have the full-width banner's shape and place the subject exactly like the library.
            var vp = mw.HeroViewport;
            BackgroundBox.Aspect = Math.Clamp(vp.Width / Math.Max(1, vp.Height), 0.5, 6);
            BannerBox.Aspect = BackgroundBox.Aspect;
            BannerPreview.BannerTarget = BackgroundPreview.BannerTarget = mw.BannerTargetFraction;
            BannerPreview.AutoSubjectX = MainWindow.SubjectFor(App.Services.Paths.ResolveArt(entry.BannerFile));
            _viewportText = $"{vp.Width:0}×{vp.Height:0}";
        }
        if (preset is not null)
        {
            // The screenshot becomes the pending banner: shown in the framing preview (filled and centred to start), saved only on Save.
            _pendingBanner = preset.Path;
            _pendingBannerOrigin = BannerOrigin.Screenshot;
            BannerPreview.AutoSubjectX = MainWindow.SubjectFor(preset.Path);
            BannerPreview.Source = Art.Load(preset.Path, BannerDecodeWidth);
            BannerPreview.Framing = ArtFraming.Default;
            Title = $"Set as banner · {entry.Title}";
            Heading.Text = "Set as banner";
            PresetText.Text = $"{preset.Description}, for {(string.IsNullOrWhiteSpace(entry.Edition) ? entry.Title : $"{entry.Title} ({entry.Edition})")}. " +
                              "Drag the preview (or use the arrow keys) to choose what shows, or switch to Fit. Save applies it to this edition only; Cancel keeps the current banner.";
            PresetNotice.Visibility = Visibility.Visible;
            SaveButton.Content = "Save banner";
        }
        RefreshBackgroundPreview();
        UpdateVndbUi();
        if (game)
        {
            Title = isNew ? "Add a game" : $"Game settings · {entry.Title}";
            Heading.Text = isNew ? "Add a local game" : "Game settings";
            SubHeading.Text = steam ? "Steam game" : "Local game · launched directly from its executable. A catalog match never changes these launch settings.";
            SaveButton.Content = isNew ? "Add to Game Shelf" : "Save";
            EditionBox.ToolTip = "e.g. Enhanced Edition, Director's Cut, GOG";
            AliasesHint.Text = "Search finds this game by these names too, as well as its title. Separate names with commas.";
            foreach (var el in new UIElement[] { VndbLabel, VndbBox, LanguagesLabel, VndbLanguagesText, LanguagesGrid, DescriptionHint }) el.Visibility = Visibility.Collapsed;
            GameYearSection.Visibility = Visibility.Visible;
            GameYearBox.Text = year?.ToString() ?? "";
            DescriptionBox.Text = entry.Description;
        }
        Closed += (_, _) => { _vndbCts?.Cancel(); _suggestCts?.Cancel(); };

        Loaded += (_, _) =>
        {
            if (isNew && string.IsNullOrEmpty(ExeBox.Text)) BrowseExe_Click(this, new RoutedEventArgs());
            switch (section)
            {
                case EditSection.Artwork:
                    ScrollToSection(ArtworkLabel);
                    BannerPreview.Focus();
                    break;
                case EditSection.Vndb:
                    ScrollToSection(VndbLabel);
                    FindVndbButton.Focus();
                    // Straight into the existing search and release picker, once the editor is on screen.
                    Dispatcher.BeginInvoke(() => { if (IsVisible) FindVndb_Click(this, new RoutedEventArgs()); }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                    break;
                default:
                    TitleBox.Focus();
                    TitleBox.CaretIndex = TitleBox.Text.Length;
                    break;
            }
        };
    }

    private const int BannerDecodeWidth = 1400, BackgroundDecodeWidth = 900;
    private string? _viewportText;

    private void ScrollToSection(FrameworkElement el)
    {
        EditScroll.UpdateLayout();
        if (EditScroll.Content is not System.Windows.Media.Visual content) return;
        double y = el.TransformToAncestor(content).Transform(new Point()).Y;
        EditScroll.ScrollToVerticalOffset(Math.Max(0, y - 10));
    }

    // ---------- Artwork ----------

    private string? PickImage(string title)
    {
        var dlg = new OpenFileDialog { Title = title, Filter = ImageFilter, CheckFileExists = true };
        if (dlg.ShowDialog(this) != true) return null;
        if (!Art.CanDecode(dlg.FileName))
        {
            ShowError($"That image couldn't be read: {Path.GetFileName(dlg.FileName)}. Try a PNG or JPEG.");
            return null;
        }
        return dlg.FileName;
    }

    private void ChooseCover_Click(object sender, RoutedEventArgs e)
    {
        var f = PickImage("Choose a cover image");
        if (f is null) return;
        _pendingCover = f;
        CoverPreview.Source = Art.Load(f, 300);
    }

    private void ChooseBanner_Click(object sender, RoutedEventArgs e)
    {
        // v1.19: the same picker as Featured background (VNDB screenshots or a local image), in banner mode.
        var dlg = new BackgroundPickerWindow(CurrentVndbView(), banner: true, bannerAspect: BannerBox.Aspect, bannerTarget: BannerPreview.BannerTarget ?? 0.5) { Owner = this };
        if (dlg.ShowDialog() != true || dlg.ChosenFile is null) return;
        var f = dlg.ChosenFile;
        _pendingBanner = f;
        _pendingBannerOrigin = dlg.ChosenFromVndb ? BannerOrigin.Screenshot : BannerOrigin.Custom;
        BannerPreview.AutoSubjectX = MainWindow.SubjectFor(f);
        BannerPreview.Source = Art.Load(f, BannerDecodeWidth);
        BannerPreview.Framing = (BannerPreview.Framing ?? ArtFraming.Default).Centered(); // new picture: start centred, keep Fit/Fill
        RefreshBackgroundPreview(); // the automatic background may follow the banner
    }

    private void ClearCover_Click(object sender, RoutedEventArgs e)
    {
        _pendingCover = "";
        CoverPreview.Source = Art.CoverPlaceholder(TitleBox.Text, EditionBox.Text);
    }

    private void ClearBanner_Click(object sender, RoutedEventArgs e)
    {
        _pendingBanner = "";
        _pendingBannerOrigin = null;
        BannerPreview.Source = null;
        BannerPreview.Framing = ArtFraming.Default;
        RefreshBackgroundPreview();
    }

    private void ChooseBackground_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new BackgroundPickerWindow(CurrentVndbView()) { Owner = this };
        if (dlg.ShowDialog() != true || dlg.ChosenFile is null) return;
        _pendingBackground = dlg.ChosenFile;
        BackgroundPreview.Framing = ArtFraming.Default;
        RefreshBackgroundPreview();
    }

    private void ClearBackground_Click(object sender, RoutedEventArgs e)
    {
        _pendingBackground = "";
        BackgroundPreview.Framing = ArtFraming.Default;
        RefreshBackgroundPreview();
    }

    // ---------- Framing (crop preview) ----------

    /// <summary>
    /// Show the image the library would use as this edition's background: the chosen one, or (automatic) the banner when
    /// it's a landscape image of at least 1280x720. Framing applies to whichever is shown.
    /// </summary>
    private void RefreshBackgroundPreview()
    {
        var paths = App.Services.Paths;
        string? chosen = _pendingBackground == "" ? null : _pendingBackground ?? paths.ResolveArt(_entry.BackgroundFile);
        string? path = chosen;
        bool auto = false;
        if (path is null)
        {
            var banner = _pendingBanner == "" ? null : _pendingBanner ?? paths.ResolveArt(_entry.BannerFile);
            var size = Art.PixelSize(banner);
            if (Art.IsBackgroundSize(size) && size!.Value.Width > size.Value.Height) { path = banner; auto = true; }
        }
        BackgroundPreview.AutoSubjectX = MainWindow.SubjectFor(path);
        BackgroundPreview.Source = Art.Load(path, BackgroundDecodeWidth);
        BackgroundEmpty.Visibility = BackgroundPreview.Source is null ? Visibility.Visible : Visibility.Collapsed;
        BackgroundAutoTag.Visibility = auto && BackgroundPreview.Source is not null ? Visibility.Visible : Visibility.Collapsed;
        UpdateFramingUi();
    }

    private bool _syncingFit;

    private readonly List<FramedImage> _bannerMinis = new();

    /// <summary>v1.19: small read-only previews of the banner framing at 1280×800, 1920×1080 and 2560×1440 windows.</summary>
    private void BuildBannerSizes()
    {
        if (_bannerMinis.Count > 0) return;
        foreach (var (w, h) in new[] { (1280.0, 800.0), (1920.0, 1080.0), (2560.0, 1440.0) })
        {
            double bh = LibraryLayout.Compute(w, h - 52, App.Services.Settings.EffectivePosterWidth, 99).BannerHeight;
            var img = new FramedImage { BannerTarget = BannerPreview.BannerTarget, IsHitTestVisible = false };
            _bannerMinis.Add(img);
            var box = new AspectBox { Aspect = Math.Clamp(w / Math.Max(1, bh), 0.5, 6), Child = new Border { ClipToBounds = true, CornerRadius = new CornerRadius(5), Background = (System.Windows.Media.Brush)FindResource("SurfaceBrush"), Child = img } };
            var panel = new StackPanel { Margin = new Thickness(3, 0, 3, 0) };
            panel.Children.Add(box);
            panel.Children.Add(new TextBlock { Text = $"{w:0} × {h:0}", Style = (Style)FindResource("Hint"), HorizontalAlignment = HorizontalAlignment.Center });
            System.Windows.Automation.AutomationProperties.SetName(img, $"Banner at a {w:0} by {h:0} window");
            BannerSizes.Children.Add(panel);
        }
    }

    private void UpdateFramingUi()
    {
        var bf = BannerPreview.Framing ?? ArtFraming.Default;
        bool hasBanner = BannerPreview.Source is not null;
        BuildBannerSizes();
        foreach (var m in _bannerMinis) { m.Source = BannerPreview.Source; m.Framing = bf; m.AutoSubjectX = BannerPreview.AutoSubjectX; m.BannerTarget = BannerPreview.BannerTarget; }
        BannerSizes.Visibility = BannerSizesLabel.Visibility = hasBanner ? Visibility.Visible : Visibility.Collapsed;
        _syncingFit = true;
        (bf.Fit == ArtFit.Fit ? BannerFitRadio : BannerFillRadio).IsChecked = true;
        _syncingFit = false;
        BannerFillRadio.IsEnabled = BannerFitRadio.IsEnabled = hasBanner;
        BannerEmpty.Visibility = hasBanner ? Visibility.Collapsed : Visibility.Visible;
        BannerUnderlayPreview.Source = BannerPreview.Source;
        BannerUnderlayPreview.Visibility = Visibility.Collapsed; // v1.4: Fit art is feathered over its own colours, not a blurred copy
        BannerResetButton.IsEnabled = hasBanner && !bf.IsCentered;
        BannerHint.Text = !hasBanner ? "Banner (wide). If empty, the cover is shown at its own shape."
            : (bf.Fit == ArtFit.Fit ? "Fit: the artwork keeps its full height in the banner. " : "Fill: the artwork covers the whole banner. ")
              + (BannerPreview.CanPan
                  ? (bf.IsCentered ? "The subject is placed automatically at the dashed line; drag (or use the arrow keys) to choose the point yourself."
                                   : "Your chosen point sits at the dashed line. Reset framing returns to automatic placement.")
                  : "The whole banner is visible at this size, so there's nothing to reframe.");

        UpdateHeroSource();

        var gf = BackgroundPreview.Framing ?? ArtFraming.Default;
        bool hasBg = BackgroundPreview.Source is not null;
        BackgroundResetButton.IsEnabled = hasBg && !gf.IsCentered;
        BackgroundFrameHint.Visibility = hasBg ? Visibility.Visible : Visibility.Collapsed;
        BackgroundFrameHint.Text = BackgroundPreview.CanPan
            ? $"The preview has the featured area's current shape{(_viewportText is null ? "" : $" ({_viewportText})")}. Drag to choose what stays in view; the same spot stays centred when the window is resized."
            : $"The preview has the featured area's current shape{(_viewportText is null ? "" : $" ({_viewportText})")}. The whole image fits, so there's nothing to reframe at this size.";
    }

    private string? _heroSourceKey;

    /// <summary>
    /// v1.10: names the picture the featured area will show with the choices made here (Custom background, Custom banner,
    /// Steam artwork, VNDB screenshot, Cover fallback), and why a saved banner is skipped when it is.
    /// </summary>
    private void UpdateHeroSource()
    {
        var paths = App.Services.Paths;
        string? background = _pendingBackground == "" ? null : _pendingBackground ?? paths.ResolveArt(_entry.BackgroundFile);
        string? banner = _pendingBanner == "" ? null : _pendingBanner ?? paths.ResolveArt(_entry.BannerFile);
        string? cover = _pendingCover == "" ? paths.ResolveArt(CurrentVndbView().Vndb?.CoverFile) : _pendingCover ?? paths.ResolveArt(CurrentVndbView().EffectiveCoverFile);
        bool bannerExplicit = banner is not null && (_pendingBanner is null ? _entry.BannerIsExplicit : _pendingBannerOrigin is BannerOrigin.Custom or BannerOrigin.Screenshot);
        var shots = CurrentVndbView().Vndb?.Screenshots;
        string key = $"{background}|{banner}|{cover}|{bannerExplicit}|{shots?.Count}";
        if (key == _heroSourceKey) return;
        _heroSourceKey = key;
        static ImageSize? Size(string? p) => Art.PixelSize(p) is { } s ? new ImageSize(s.Width, s.Height) : null;
        var bannerSize = Size(banner);
        var choice = HeroArt.Pick(background, Size(background), null, banner, bannerSize, null, shots, cover, Size(cover), bannerExplicit);
        HeroSourceRun.Text = HeroArtText.Source(choice.Kind, bannerExplicit, _entry.Source)
            + (choice.Kind == HeroArtKind.Banner && bannerSize is { } bs ? $" ({bs.Width}×{bs.Height})" : "");
        var why = HeroArtText.BannerSkipped(bannerSize, bannerExplicit, choice.Kind);
        HeroSourceWhy.Text = why ?? "";
        HeroSourceWhy.Visibility = why is null ? Visibility.Collapsed : Visibility.Visible;
        Log.Info($"Edit artwork for '{_entry.Title}': featured area shows {HeroSourceRun.Text}{(why is null ? "" : $" ({why})")}");
    }

    private void BannerFit_Changed(object sender, RoutedEventArgs e)
    {
        if (_syncingFit || BannerPreview is null) return;
        var fit = BannerFitRadio.IsChecked == true ? ArtFit.Fit : ArtFit.Fill;
        BannerPreview.Framing = (BannerPreview.Framing ?? ArtFraming.Default) with { Fit = fit };
    }

    private void ResetBanner_Click(object sender, RoutedEventArgs e) =>
        BannerPreview.Framing = (BannerPreview.Framing ?? ArtFraming.Default).Centered();

    private void ResetBackground_Click(object sender, RoutedEventArgs e) =>
        BackgroundPreview.Framing = ArtFraming.Default;

    private void FramePreview_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (sender is not FramedImage fi) return;
        const double step = 0.02;
        switch (e.Key)
        {
            case System.Windows.Input.Key.Left: fi.Nudge(-step, 0); break;
            case System.Windows.Input.Key.Right: fi.Nudge(step, 0); break;
            case System.Windows.Input.Key.Up: fi.Nudge(0, -step); break;
            case System.Windows.Input.Key.Down: fi.Nudge(0, step); break;
            default: return;
        }
        e.Handled = true;
    }

    // ---------- VNDB ----------

    /// <summary>The entry as it would look with pending VNDB changes (for the pickers and labels).</summary>
    private LibraryEntry CurrentVndbView()
    {
        var e = _entry.Clone();
        if (_unlinkVndb) { e.VndbId = null; e.VndbReleaseId = null; e.Vndb = null; }
        else if (_pendingVndb is { } r) { e.VndbId = r.VnId; e.VndbReleaseId = r.ReleaseId; e.Vndb = r.Details; }
        e.Title = TitleBox.Text.Trim();
        return e;
    }

    private void UpdateVndbUi()
    {
        if (_game) return; // v1.45
        var e = CurrentVndbView();
        bool linked = e.VndbId is not null;
        FindVndbText.Text = linked ? "Change VNDB link…" : "Link to VNDB…"; // v1.67 was Find on VNDB…
        VndbStatus.Text = !linked
            ? "Not linked. Link it to VNDB to fill in its description, original title, cover, release date and languages." + (_vndbSuggest.Length > 0 ? "\n" + _vndbSuggest : "")
            : $"Linked to {e.VndbId}{(e.VndbReleaseId is null ? " (work only, no release)" : $" · release {e.VndbReleaseId}")}" +
              (e.Vndb is { } d ? $"\n{d.Title}{(d.OriginalTitle is null ? "" : $" · {d.OriginalTitle}")}{(d.Released is null ? "" : $" · {d.Released}")}" +
                                 $"\n{(d.FetchedUtc == default ? "" : $"Cached {d.FetchedUtc.ToLocalTime():g}")}{(_pendingVndb is null ? "" : " · saved when you press Save")}" : "");
        RefreshVndbButton.Visibility = linked ? Visibility.Visible : Visibility.Collapsed;
        UnlinkVndbButton.Visibility = linked ? Visibility.Visible : Visibility.Collapsed;

        if (e.Vndb is { } v && v.Languages.Count > 0)
            VndbLanguagesText.Text = (v.LanguagesFromRelease ? "From VNDB, this release: " : "From VNDB, known languages for the work (work-level availability, not edition-specific): ")
                + string.Join(", ", v.Languages.Select(l => LanguageNames.Display(l.Code) + (l.Mtl ? " (machine translation)" : "")));
        else
            VndbLanguagesText.Text = linked ? "VNDB lists no languages for this link." : "Link to VNDB to fill these in, or enter them below.";

        var vndbDesc = e.Vndb?.Description ?? "";
        DescriptionHint.Visibility = vndbDesc.Length > 0 && DescriptionBox.Text.Trim() == vndbDesc ? Visibility.Visible : Visibility.Collapsed;
        CoverSourceHint.Visibility = _pendingCover is null && _entry.CoverFile is null && e.Vndb?.CoverFile is not null ? Visibility.Visible : Visibility.Collapsed;
        CoverSourceHint.Text = "The cover shown is the cached VNDB cover. Choose your own to replace it; yours always takes priority.";
    }

    private void FindVndb_Click(object sender, RoutedEventArgs e)
    {
        var view = CurrentVndbView();
        var (q, src) = view.VndbId is null && !_game ? VndbQuery() : (null, null);
        var dlg = new VndbWindow(view, q, src) { Owner = this };
        bool ok = dlg.ShowDialog() == true;
        if (ok && dlg.UnlinkRequested) { UnlinkVndb_Click(this, new RoutedEventArgs()); return; } // v1.67 Unlink from the picker
        if (!ok || dlg.Result is not { } r) return;
        var oldVndbDesc = CurrentVndbView().Vndb?.Description ?? "";
        ApplyVndb(r, oldVndbDesc);
    }

    private void ApplyVndb(VndbLinkResult r, string oldVndbDesc)
    {
        _pendingVndb = r;
        _unlinkVndb = false;
        if (r.ApplyTitle && !string.IsNullOrWhiteSpace(r.Details.Title)) TitleBox.Text = r.Details.Title;
        // Description box: follow VNDB unless the user has their own text.
        var cur = DescriptionBox.Text.Trim();
        if (cur.Length == 0 || cur == oldVndbDesc) DescriptionBox.Text = r.Details.Description ?? "";
        if (r.ApplyCover && r.CoverDownload is not null)
        {
            _pendingCover = ""; // VNDB cover replaces the user's cover only when asked
            CoverPreview.Source = Art.Load(r.CoverDownload, 300);
        }
        else if (_entry.CoverFile is null && _pendingCover is null && r.CoverDownload is not null)
            CoverPreview.Source = Art.Load(r.CoverDownload, 300);
        UpdateVndbUi();
    }

    private async void RefreshVndb_Click(object sender, RoutedEventArgs e)
    {
        var view = CurrentVndbView();
        if (view.VndbId is null) return;
        _vndbCts?.Cancel();
        _vndbCts = new CancellationTokenSource();
        var ct = _vndbCts.Token;
        VndbBusy.Visibility = Visibility.Visible;
        VndbBusy.Foreground = (System.Windows.Media.Brush)FindResource("MutedBrush");
        VndbBusy.Text = "Refreshing from VNDB…";
        RefreshVndbButton.IsEnabled = FindVndbButton.IsEnabled = false;
        try
        {
            var api = App.Services.Vndb;
            var vn = await api.GetVnAsync(view.VndbId, ct) ?? throw new VndbException(VndbErrorKind.BadResponse, $"{view.VndbId} is no longer on VNDB. Your cached details were kept.");
            VndbRelease? rel = view.VndbReleaseId is null ? null : await api.GetReleaseAsync(view.VndbReleaseId, ct);
            string? cover = null;
            if (vn.Image is { IsHidden: false } img && (view.Vndb?.CoverFile is not null || _entry.CoverFile is null))
            {
                cover = Path.Combine(App.Services.Store.DownloadsDir, $"vndbcover-{Guid.NewGuid():N}{Path.GetExtension(new Uri(img.Url).AbsolutePath)}");
                await api.DownloadAsync(img.Url, cover, ct);
            }
            var details = VndbMatcher.BuildDetails(vn, rel, null, DateTime.UtcNow);
            var extras = VndbMatcher.BuildExtras(vn, DateTime.UtcNow);
            ApplyVndb(new VndbLinkResult(vn.Id, rel?.Id, details, cover, ApplyTitle: false, ApplyCover: false, extras), view.Vndb?.Description ?? "");
            VndbBusy.Text = "Refreshed. Your own title, description, cover, banner and background were kept. Press Save to keep the update.";
        }
        catch (OperationCanceledException) { }
        catch (VndbException ex)
        {
            VndbBusy.Foreground = (System.Windows.Media.Brush)FindResource("DangerBrush");
            VndbBusy.Text = ex.Message;
        }
        finally { RefreshVndbButton.IsEnabled = FindVndbButton.IsEnabled = true; }
    }

    private void UnlinkVndb_Click(object sender, RoutedEventArgs e)
    {
        var oldDesc = CurrentVndbView().Vndb?.Description ?? "";
        _unlinkVndb = true;
        _pendingVndb = null;
        if (DescriptionBox.Text.Trim() == oldDesc) DescriptionBox.Text = "";
        if (_entry.CoverFile is null && _pendingCover is null) CoverPreview.Source = Art.CoverPlaceholder(TitleBox.Text, EditionBox.Text);
        UpdateVndbUi();
    }

    // ---------- Local launch fields ----------

    private void BrowseExe_Click(object sender, RoutedEventArgs e)
    {
        // v1.45 verification only (debug window): the executable a test chose, never the real file dialog (none set = cancelled)
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("VNLIBRARY_DEBUG_WINDOW")))
        {
            var dbgExe = DebugPickExe ?? Environment.GetEnvironmentVariable("VNLIBRARY_DEBUG_PICK_EXE");
            Core.Log.Info($"Debug: executable picker → {dbgExe ?? "(none: cancelled, no real dialog in a test window)"}");
            if (dbgExe is null or "cancel") return;
            ExeBox.Text = dbgExe;
            ExeChosen(dbgExe);
            return;
        }
        var dlg = new OpenFileDialog { Title = "Choose the game's executable", Filter = "Programs (*.exe)|*.exe|All files|*.*", CheckFileExists = true };
        if (File.Exists(ExeBox.Text)) dlg.InitialDirectory = Path.GetDirectoryName(ExeBox.Text);
        if (dlg.ShowDialog(this) != true) return;
        ExeBox.Text = dlg.FileName;
        ExeChosen(dlg.FileName);
    }

    /// <summary>v1.67 an executable was chosen: the title (empty, or still the earlier guess) becomes the new guess, and a new
    /// unlinked visual novel gets a VNDB suggestion in the background (shown only; Link to VNDB confirms it).</summary>
    private void ExeChosen(string exe)
    {
        if (string.IsNullOrWhiteSpace(TitleBox.Text) || TitleBox.Text.Trim() == _guessedTitle)
        {
            _guessedTitle = GuessTitle(exe);
            TitleBox.Text = _guessedTitle;
            Core.Log.Info($"Add local: title guessed from '{exe}': '{_guessedTitle}' (install folder: {LocalTitleGuess.FolderQuery(exe) ?? "none"})");
        }
        if (!_game && _isNew && CurrentVndbView().VndbId is null) _ = SuggestVndbAsync();
    }

    /// <summary>v1.67 the text the VNDB search starts from: a title typed by hand wins; else the install folder's name; else the title.</summary>
    private (string? Query, string? Source) VndbQuery()
    {
        string title = TitleBox.Text.Trim();
        string? folder = LocalTitleGuess.FolderQuery(ExeBox.Text);
        bool typed = title.Length > 0 && title != _guessedTitle && !(_isNew && title == _entry.Title && LocalTitleGuess.IsGeneric(title));
        if (typed && !LocalTitleGuess.IsGeneric(title)) return (title, null);
        if (folder is not null) return (folder, "the install folder's name");
        return (title.Length > 0 ? title : null, null);
    }

    private async Task SuggestVndbAsync()
    {
        _suggestCts?.Cancel();
        var cts = _suggestCts = new CancellationTokenSource();
        var (q, src) = VndbQuery();
        if (string.IsNullOrWhiteSpace(q)) { _vndbSuggest = ""; UpdateVndbUi(); return; }
        _vndbSuggest = $"Searching VNDB for “{q}”{(src is null ? "" : $" ({src})")}…";
        UpdateVndbUi();
        try
        {
            var found = await App.Services.Vndb.SearchVnsAsync(q, cts.Token);
            if (cts.IsCancellationRequested) return;
            _vndbSuggest = found.Count == 0
                ? $"VNDB has nothing for “{q}”. Add it as it is (it launches without VNDB), or use Link to VNDB to search another title, an id (v88) or a VNDB link."
                : $"VNDB results for “{q}”{(src is null ? "" : $" ({src})")}: " + string.Join("; ", found.Take(3).Select(v => $"{v.Title} ({v.Id}{(v.Released is { Length: >= 4 } r && r != "tba" ? ", " + r[..4] : "")})")) +
                  (found.Count > 3 ? $"; +{found.Count - 3} more" : "") + ". Press Link to VNDB to compare them and confirm one.";
            Core.Log.Info($"Add local: VNDB suggestion for '{q}': {found.Count} result(s){(found.Count > 0 ? $", first {found[0].Id} '{found[0].Title}'" : "")}");
        }
        catch (Exception ex) when (ex is VndbException or System.Net.Http.HttpRequestException or OperationCanceledException)
        {
            if (cts.IsCancellationRequested) return;
            _vndbSuggest = $"VNDB couldn't be searched now ({ex.GetBaseException().Message}). You can add the game anyway and link it later from its menu (Link to VNDB).";
            Core.Log.Info($"Add local: VNDB suggestion for '{q}' failed ({ex.GetBaseException().Message}); the game can still be added");
        }
        UpdateVndbUi();
    }

    private static string GuessTitle(string exe)
    {
        // v1.67 the install folder's name first (D:\VN\Tsui no Sora\bin\game.exe → Tsui no Sora), then a product name that isn't an
        // engine's, then a non-generic executable name (LocalTitleGuess); the old order took the product name first and, for
        // game.exe, only the folder right above it ("bin").
        string? product = null, desc = null;
        try { var vi = FileVersionInfo.GetVersionInfo(exe); product = vi.ProductName; desc = vi.FileDescription; } catch { }
        if (LocalTitleGuess.Guess(exe, product, desc) is { } g) return g;
        // The exe name is usually the game's name ("Katawa Shoujo.exe"); fall back to the folder for generic names.
        var name = Path.GetFileNameWithoutExtension(exe);
        string[] generic = ["game", "launcher", "start", "play", "run", "main", "setup", "bgi", "nw", "siglusengine", "realLive", "reallive", "artemis", "kirikiri", "krkr", "data"];
        if (name.Length > 2 && !generic.Contains(name, StringComparer.OrdinalIgnoreCase)) return name;
        var folder = Path.GetFileName(Path.GetDirectoryName(exe));
        return string.IsNullOrWhiteSpace(folder) ? name : folder;
    }

    private void ExeBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        var dir = SafeDir(ExeBox.Text);
        WorkDirHint.Text = string.IsNullOrEmpty(dir) ? "Defaults to the executable's folder." : $"Defaults to the executable's folder: {dir}";
    }

    private static string? SafeDir(string path)
    {
        try { return string.IsNullOrWhiteSpace(path) ? null : Path.GetDirectoryName(path.Trim().Trim('"')); } catch { return null; }
    }

    private void BrowseWorkDir_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "Choose the working directory" };
        var start = Directory.Exists(WorkDirBox.Text) ? WorkDirBox.Text : SafeDir(ExeBox.Text);
        if (!string.IsNullOrEmpty(start) && Directory.Exists(start)) dlg.InitialDirectory = start;
        if (dlg.ShowDialog(this) == true) WorkDirBox.Text = dlg.FolderName;
    }

    private void BrowseTrack_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Title = "Choose the executable that shows the game window", Filter = "Programs (*.exe)|*.exe|All files|*.*", CheckFileExists = true };
        var start = SafeDir(ExeBox.Text);
        if (!string.IsNullOrEmpty(start) && Directory.Exists(start)) dlg.InitialDirectory = start;
        if (dlg.ShowDialog(this) == true) TrackBox.Text = dlg.FileName;
    }

    private void BrowseSteamTrack_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Title = "Choose the game's own executable (not its launcher)", Filter = "Programs (*.exe)|*.exe|All files|*.*", CheckFileExists = true };
        var start = File.Exists(SteamTrackBox.Text) ? SafeDir(SteamTrackBox.Text) : _entry.SteamInstallDir;
        if (!string.IsNullOrEmpty(start) && Directory.Exists(start)) dlg.InitialDirectory = start;
        if (dlg.ShowDialog(this) == true) SteamTrackBox.Text = dlg.FileName;
    }

    // ---------- Save / delete ----------

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var title = TitleBox.Text.Trim();
        if (title.Length == 0) { ShowError("Please enter a title."); TitleBox.Focus(); return; }

        if (_game)
        {
            var yt = GameYearBox.Text.Trim();
            if (yt.Length == 0) GameYearCleared = true;
            else if (int.TryParse(yt, out var y) && y is > 1950 and < 2100) GameYear = y;
            else { ShowError("The year should be four digits, like 2003."); GameYearBox.Focus(); return; }
        }
        var updated = _entry.Clone();
        updated.Title = title;
        updated.Aliases = Core.Models.LibrarySearch.ParseAliases(AliasesBox.Text);
        updated.ImportedTitle ??= title; // new editions: the first saved title stays searchable after renames
        updated.Edition = EditionBox.Text.Trim();
        updated.LanguageNote = string.IsNullOrWhiteSpace(LangNoteBox.Text) ? null : LangNoteBox.Text.Trim();
        var langs = LanguageNames.ParseList(LangOverrideBox.Text);
        updated.LanguageOverride = langs.Count == 0 ? null : langs;

        if (updated.Source == EntrySource.Local)
        {
            var exe = ExeBox.Text.Trim().Trim('"');
            if (exe.Length == 0) { ShowError("Choose the game's executable."); ExeBox.Focus(); return; }
            if (!File.Exists(exe))
            {
                if (_isNew) { ShowError($"The executable wasn't found: {exe}"); ExeBox.Focus(); return; }
                var r = MessageBox.Show(this, $"The executable wasn't found:\n{exe}\n\nSave anyway? (Useful if the drive is disconnected.)", "Executable not found", MessageBoxButton.YesNo, MessageBoxImage.Warning);
                if (r != MessageBoxResult.Yes) return;
            }
            var wd = WorkDirBox.Text.Trim().Trim('"');
            if (wd.Length > 0 && !Directory.Exists(wd)) { ShowError($"The working directory doesn't exist: {wd}"); WorkDirBox.Focus(); return; }
            updated.ExePath = exe;
            updated.WorkingDirectory = wd.Length == 0 ? null : wd;
            updated.Arguments = string.IsNullOrWhiteSpace(ArgsBox.Text) ? null : ArgsBox.Text.Trim();
            updated.TrackedExeOverride = string.IsNullOrWhiteSpace(TrackBox.Text) ? null : TrackBox.Text.Trim().Trim('"');
            updated.RemapperEnabled = RemapperCheck.IsChecked == true;
        }
        else
        {
            var exe = SteamTrackBox.Text.Trim().Trim('"');
            if (exe.Length > 0)
            {
                bool exact = false;
                try { exact = Path.IsPathFullyQualified(exe) && exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase); } catch { }
                if (!exact) { ShowError("The game executable must be a full path to an .exe, e.g. C:\\…\\steamapps\\common\\Game\\Game.exe."); SteamTrackBox.Focus(); return; }
                if (!File.Exists(exe))
                {
                    var r = MessageBox.Show(this, $"The executable wasn't found:\n{exe}\n\nSave anyway?", "Executable not found", MessageBoxButton.YesNo, MessageBoxImage.Warning);
                    if (r != MessageBoxResult.Yes) return;
                }
            }
            updated.TrackedExeOverride = exe.Length == 0 ? null : exe;
        }

        var store = App.Services.Store;
        try
        {
            if (_pendingCover == "") { store.RemoveArt(updated.Id, ArtKind.Cover); updated.CoverFile = null; }
            else if (_pendingCover is not null) updated.CoverFile = store.ImportArt(updated.Id, _pendingCover, ArtKind.Cover);
            if (_pendingBanner == "") { store.RemoveArt(updated.Id, ArtKind.Banner); updated.BannerFile = null; updated.BannerOrigin = null; }
            else if (_pendingBanner is not null)
            {
                updated.BannerFile = store.ImportArt(updated.Id, _pendingBanner, ArtKind.Banner);
                updated.BannerOrigin = _pendingBannerOrigin ?? BannerOrigin.Custom;
                Log.Info($"Banner for {updated.Id} ('{updated.Title}'): {Path.GetFileName(updated.BannerFile)} ({updated.BannerOrigin}) from {_pendingBanner}");
            }
            if (_pendingBackground == "") { store.RemoveArt(updated.Id, ArtKind.Background); updated.BackgroundFile = null; }
            else if (_pendingBackground is not null)
            {
                if (!Art.IsBackgroundSize(Art.PixelSize(_pendingBackground))) { ShowError("The background must be at least 1280×720."); return; }
                updated.BackgroundFile = store.ImportArt(updated.Id, _pendingBackground, ArtKind.Background);
            }

            if (_unlinkVndb)
            {
                store.RemoveArt(updated.Id, ArtKind.VndbCover);
                updated.VndbId = updated.VndbReleaseId = null;
                updated.Vndb = null;
                updated.VndbExtra = null;
            }
            else if (_pendingVndb is { } r)
            {
                // Title and cover choices were already applied to the form; only the VNDB fields are set here.
                VndbLink.Apply(updated, _entry, r with { ApplyTitle = false, ApplyCover = false }, store);
            }
        }
        catch (Exception ex)
        {
            Log.Error("Importing artwork failed", ex);
            ShowError($"Couldn't copy the artwork: {ex.Message}");
            return;
        }

        // Framing is saved per edition; default framing (fill, centred) is stored as nothing.
        var bannerFraming = (BannerPreview.Framing ?? ArtFraming.Default).Normalize();
        updated.BannerFraming = updated.BannerFile is null || bannerFraming.IsDefault ? null : bannerFraming;
        var bgFraming = (BackgroundPreview.Framing ?? ArtFraming.Default).Normalize() with { Fit = ArtFit.Fill };
        updated.BackgroundFraming = bgFraming.IsCentered ? null : bgFraming;

        // Store only the user's own words: text identical to VNDB's means "follow VNDB" (so refreshes update it).
        var desc = DescriptionBox.Text.Trim();
        updated.Description = desc == (updated.Vndb?.Description ?? "") ? "" : desc;

        Result = updated;
        DialogResult = true;
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        var name = string.IsNullOrWhiteSpace(_entry.Edition) ? _entry.Title : $"{_entry.Title} ({_entry.Edition})";
        var r = MessageBox.Show(this, $"Remove \"{name}\" from your library?\n\nIts artwork and controller profile in VN Library are deleted. Game files are not touched.",
            "Remove from library", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel);
        if (r != MessageBoxResult.OK) return;
        Deleted = true;
        DialogResult = false;
    }
}
