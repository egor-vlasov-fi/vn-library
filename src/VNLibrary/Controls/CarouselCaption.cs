using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using VNLibrary.Core.Models;
using VNLibrary.ViewModels;

namespace VNLibrary.Controls;

/// <summary>
/// v1.32 the caption under the selected carousel cover (Continue, Library, a collection): title, then status and total play time,
/// then when it was last played, centred on the cover's axis over a restrained dark backing so it reads on bright artwork. Long
/// titles wrap to two lines and end with "…" (never drift sideways or reach the footer). Total and last played are separate
/// figures: total is the edition's cumulative time (Steam's own total for Steam editions, as in Details), never the last session.
/// </summary>
public sealed class CarouselCaption : Border
{
    private readonly TextBlock _title, _edition, _status, _total, _dot, _last, _note, _tags;
    private readonly StackPanel _tagRow;
    private EntryViewModel? _shown;
    private string? _shownNote;
    /// <summary>v1.34 Library / My Collections: the selected edition's own tags (the user's, not VNDB's) under the title.</summary>
    public bool ShowPersonalTags { get; set; }
    private readonly StatusIcon _icon;
    private readonly Border _running;
    private readonly StackPanel _meta;

    public CarouselCaption()
    {
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Top;
        CornerRadius = new CornerRadius(20);
        Padding = new Thickness(34, 12, 34, 14);
        SetResourceReference(BackgroundProperty, "TvCaptionBrush"); // v1.53 tinted from the title, stronger with Dim wallpapers off
        MaxWidth = 1240;
        IsHitTestVisible = false;
        _title = new TextBlock
        {
            FontSize = 44, LineHeight = 50, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, FontWeight = FontWeights.SemiBold, FontStyle = FontStyles.Italic,
            TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.WordEllipsis, MaxHeight = 100, TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
        };
        _title.SetResourceReference(TextBlock.FontFamilyProperty, "SerifDisplayFont");
        TitleFit.SetMinFontSize(_title, 32); // v1.61.2 complete names before an ellipsis
        _title.SetResourceReference(TextBlock.ForegroundProperty, "T_FFF8F1EC");
        _edition = new TextBlock { FontSize = 20, TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 0, 2) };
        _edition.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        _icon = new StatusIcon { Width = 26, Height = 26, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
        _status = new TextBlock { FontSize = 25, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        _status.SetResourceReference(TextBlock.ForegroundProperty, "T_FFF8F1EC");
        _dot = new TextBlock { Text = "·", FontSize = 25, Margin = new Thickness(14, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
        _dot.SetResourceReference(TextBlock.ForegroundProperty, "T_FFEADFD9");
        _total = new TextBlock { FontSize = 25, VerticalAlignment = VerticalAlignment.Center };
        _total.SetResourceReference(TextBlock.ForegroundProperty, "T_FFF8F1EC");
        var runText = new TextBlock { Text = "Running", FontSize = 17, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(Color.FromArgb(0xE6, 0xFF, 0xFF, 0xFF)) };
        _running = new Border
        {
            CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 2, 12, 3), Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed,
            Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { new System.Windows.Shapes.Ellipse { Width = 9, Height = 9, Fill = new SolidColorBrush(Color.FromRgb(0x6F, 0xCF, 0x8B)), Margin = new Thickness(0, 1, 8, 0), VerticalAlignment = VerticalAlignment.Center }, runText } },
        };
        _running.SetResourceReference(Border.BackgroundProperty, "T_D9150F11");
        _meta = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0), Children = { _icon, _status, _dot, _total, _running } };
        _last = new TextBlock { FontSize = 21, TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0) };
        _last.SetResourceReference(TextBlock.ForegroundProperty, "T_FFEADFD9");
        _note = new TextBlock { FontSize = 18, TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0), Visibility = Visibility.Collapsed };
        _note.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        // v1.34 the user's own tags: one line under the title (tag icon, "#comfy  #rainy day" in the accent's light tone), trimmed
        // with "…" when long, so the status / play time line and the card size never move.
        var tagIcon = new TextBlock { Text = "", FontSize = 17, Margin = new Thickness(0, 2, 10, 0), VerticalAlignment = VerticalAlignment.Center };
        tagIcon.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
        tagIcon.SetResourceReference(TextBlock.ForegroundProperty, "AccentHoverBrush");
        _tags = new TextBlock { FontSize = 21, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 900, VerticalAlignment = VerticalAlignment.Center };
        _tags.SetResourceReference(TextBlock.ForegroundProperty, "AccentHoverBrush");
        _tagRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0), Visibility = Visibility.Collapsed, Children = { tagIcon, _tags } };
        System.Windows.Automation.AutomationProperties.SetName(_tagRow, "Your tags");
        Child = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Children = { _title, _tagRow, _meta, _last } }; // v1.32 at most: 2 title lines + 2 lines (v1.34 + the user's tags)
    }

    /// <summary>The text that was set (for logs and automation).</summary>
    public string Describe() => string.Join(" | ", new[] { _title.Text, _tagRow.Visibility == Visibility.Visible ? "tags " + _tags.Text : "", $"{_status.Text} {_total.Text}".Trim(), _last.Text }.Where(t => t.Length > 0));

    /// <summary>Show <paramref name="vm"/>; <paramref name="note"/> is an optional quiet line (a position like "4 / 12").</summary>
    public void Show(EntryViewModel? vm, string? note = null)
    {
        Visibility = vm is null ? Visibility.Collapsed : Visibility.Visible;
        // v1.34 a tag or favourite edited while this title is shown updates the caption at once
        if (!ReferenceEquals(_shown, vm))
        {
            if (_shown is not null) _shown.PropertyChanged -= OnShownChanged;
            _shown = vm;
            if (vm is not null) vm.PropertyChanged += OnShownChanged;
        }
        _shownNote = note;
        if (vm is null) return;
        _tags.Text = ShowPersonalTags ? vm.PersonalTagsText : "";
        _tagRow.Visibility = _tags.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _tagRow.ToolTip = vm.PersonalTags.Length > 0 ? vm.PersonalTags : null;
        // two title lines and a tag line would reach the footer: with tags the title keeps one line
        _title.MaxHeight = _tagRow.Visibility == Visibility.Visible ? 50 : 100;
        _title.Text = vm.Title;
        _edition.Text = vm.HasEditionCue ? vm.EditionCue : "";
        _icon.Status = vm.Status;
        _icon.Visibility = vm.HasStatus ? Visibility.Visible : Visibility.Collapsed;
        _status.Text = vm.HasStatus ? vm.StatusText : "";
        _status.Visibility = vm.HasStatus ? Visibility.Visible : Visibility.Collapsed;
        _total.Text = PlayTimeText.Total(vm.EffectivePlaySeconds) ?? (vm.HasLastPlayed ? "" : "Not played yet");
        _total.Visibility = _total.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _dot.Visibility = _status.Visibility == Visibility.Visible && _total.Visibility == Visibility.Visible ? Visibility.Visible : Visibility.Collapsed;
        _meta.Visibility = _status.Visibility == Visibility.Visible || _total.Visibility == Visibility.Visible || vm.IsRunning ? Visibility.Visible : Visibility.Collapsed;
        _running.Visibility = vm.IsRunning ? Visibility.Visible : Visibility.Collapsed;
        // one quiet line: the edition, when it was last played, and the place in the list (each only when known / useful)
        _note.Text = note ?? "";
        _last.Text = string.Join("   ·   ", new[] { _edition.Text, PlayTimeText.LastPlayed(vm.EffectiveLastPlayedUtc, DateTime.UtcNow) ?? "", _note.Text }.Where(t => t.Length > 0));
        _last.Visibility = _last.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        System.Windows.Automation.AutomationProperties.SetName(this, Describe().Replace(" | ", ". "));
    }

    private void OnShownChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(EntryViewModel.PersonalTags) or nameof(EntryViewModel.PersonalTagsText) && ReferenceEquals(sender, _shown))
            Dispatcher.BeginInvoke(() => { if (ReferenceEquals(sender, _shown)) Show(_shown, _shownNote); });
    }
}
