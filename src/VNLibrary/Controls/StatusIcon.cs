using System.Windows;
using System.Windows.Media;
using VNLibrary.Core.Models;

namespace VNLibrary.Controls;

/// <summary>
/// v1.15 reading-status icon, drawn from vector shapes (no font or emoji glyphs, so it looks the same on every Windows setup):
/// Reading = open book (blue), On hold = pause (amber), Finished = checkmark (green), Plan to read = bookmark (lavender).
/// No status draws an empty ring (used for "Clear status"). <see cref="Badge"/> adds a dark disc behind the symbol, for covers.
/// </summary>
public sealed class StatusIcon : FrameworkElement
{
    public static readonly DependencyProperty StatusProperty = DependencyProperty.Register(nameof(Status), typeof(ReadingStatus?), typeof(StatusIcon),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty BadgeProperty = DependencyProperty.Register(nameof(Badge), typeof(bool), typeof(StatusIcon),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public ReadingStatus? Status { get => (ReadingStatus?)GetValue(StatusProperty); set => SetValue(StatusProperty, value); }
    public bool Badge { get => (bool)GetValue(BadgeProperty); set => SetValue(BadgeProperty, value); }

    public StatusIcon()
    {
        Width = 16; Height = 16;
        SnapsToDevicePixels = true;
        IsHitTestVisible = false;
    }

    // ---- Palette ----
    public static Color ColorOf(ReadingStatus? s) => s switch
    {
        ReadingStatus.Reading => Color.FromRgb(0x5E, 0xAE, 0xF7),    // blue
        ReadingStatus.OnHold => Color.FromRgb(0xF4, 0xB4, 0x3F),     // amber
        ReadingStatus.Finished => Color.FromRgb(0x5F, 0xCB, 0x8A),   // green
        ReadingStatus.PlanToRead => Color.FromRgb(0xBB, 0xA6, 0xF4), // lavender
        _ => Color.FromRgb(0x9A, 0x8F, 0x8B),
    };

    private static readonly Dictionary<ReadingStatus, SolidColorBrush> Brushes = new();
    public static SolidColorBrush BrushOf(ReadingStatus? s)
    {
        if (s is not { } v) { var muted = new SolidColorBrush(ColorOf(null)); muted.Freeze(); return muted; }
        if (!Brushes.TryGetValue(v, out var b)) { b = new SolidColorBrush(ColorOf(v)); b.Freeze(); Brushes[v] = b; }
        return b;
    }

    // ---- Shapes (24 × 24 design grid) ----
    private static readonly Geometry Book = Frozen("M12,7.2 C10,5.6 7.2,5.1 3.8,5.6 L3.8,18.2 C7.2,17.7 10,18.2 12,19.6 C14,18.2 16.8,17.7 20.2,18.2 L20.2,5.6 C16.8,5.1 14,5.6 12,7.2 Z M12,7.2 L12,19.6");
    private static readonly Geometry Pause = Frozen("M7,5.5 h3.4 v13 h-3.4 Z M13.6,5.5 h3.4 v13 h-3.4 Z");
    private static readonly Geometry Check = Frozen("M5.2,12.6 L10,17.2 L18.8,7.4");
    private static readonly Geometry Bookmark = Frozen("M7,4.2 H17 V19.8 L12,15.6 L7,19.8 Z");

    private static Geometry Frozen(string data) { var g = Geometry.Parse(data); g.Freeze(); return g; }

    protected override void OnRender(DrawingContext dc)
    {
        double size = Math.Min(ActualWidth, ActualHeight);
        if (size <= 0) return;
        var color = ColorOf(Status);
        var brush = BrushOf(Status);
        double ox = (ActualWidth - size) / 2, oy = (ActualHeight - size) / 2;
        var center = new Point(ox + size / 2, oy + size / 2);
        // v1.19: the shapes use about two thirds of their 24-unit grid; without the disc they are drawn larger so the icon
        // reads at a glance (covers, TV Mode), still inside its box.
        double inner = size * 1.3;
        if (Badge)
        {
            // Dark disc with a thin ring in the status colour: readable on light and dark artwork alike.
            dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(0xE6, 0x15, 0x0F, 0x11)), new Pen(new SolidColorBrush(Color.FromArgb(0x8C, color.R, color.G, color.B)), 1.2),
                center, size / 2 - 0.6, size / 2 - 0.6);
            inner = size * 0.64;
        }
        double k = inner / 24;
        dc.PushTransform(new TranslateTransform(center.X - inner / 2, center.Y - inner / 2));
        dc.PushTransform(new ScaleTransform(k, k));
        var round = new Pen(brush, 2.1) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        switch (Status)
        {
            case ReadingStatus.Reading:
                dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(0x40, color.R, color.G, color.B)), round, Book);
                break;
            case ReadingStatus.OnHold:
                dc.DrawGeometry(brush, null, Pause);
                break;
            case ReadingStatus.Finished:
                dc.DrawGeometry(null, new Pen(brush, 2.8) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, Check);
                break;
            case ReadingStatus.PlanToRead:
                dc.DrawGeometry(brush, new Pen(brush, 1.2) { LineJoin = PenLineJoin.Round }, Bookmark);
                break;
            default:
                dc.DrawEllipse(null, new Pen(brush, 1.8) { DashStyle = new DashStyle([1.6, 1.8], 0) }, new Point(12, 12), 7.5, 7.5);
                break;
        }
        dc.Pop(); dc.Pop();
    }
}
