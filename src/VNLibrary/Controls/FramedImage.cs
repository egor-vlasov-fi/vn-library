using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using VNLibrary.Core.Models;

namespace VNLibrary.Controls;

/// <summary>
/// Draws an image with Fit or Fill and a focus point (<see cref="ArtFraming"/>), keeping its aspect ratio and centred by
/// default. Unlike <c>Image Stretch=UniformToFill</c>, which crops from the top-left, the crop follows the focus point,
/// so the same part of the picture stays in view at every size. With <see cref="AllowPan"/> the image can be dragged to
/// reframe it; <see cref="Framing"/> is updated two-way.
/// </summary>
public sealed class FramedImage : FrameworkElement
{
    public static readonly DependencyProperty SourceProperty = DependencyProperty.Register(nameof(Source), typeof(ImageSource), typeof(FramedImage),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((FramedImage)d).UpdateCursor()));
    public static readonly DependencyProperty FramingProperty = DependencyProperty.Register(nameof(Framing), typeof(ArtFraming), typeof(FramedImage),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            (d, _) => ((FramedImage)d).UpdateCursor()));
    /// <summary>Overrides the framing's fit (e.g. a blurred Fill underlay behind a Fit banner).</summary>
    public static readonly DependencyProperty ForceFitProperty = DependencyProperty.Register(nameof(ForceFit), typeof(ArtFit?), typeof(FramedImage),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty AllowPanProperty = DependencyProperty.Register(nameof(AllowPan), typeof(bool), typeof(FramedImage),
        new FrameworkPropertyMetadata(false, (d, _) => ((FramedImage)d).UpdateCursor()));

    /// <summary>
    /// v1.7 banner mode (the Edit preview): when set, the picture is placed exactly like the library's artwork column
    /// (<see cref="ArtFramingMath.BannerLayout"/>): the subject point goes to this fraction of the width.
    /// </summary>
    public double? BannerTarget { get; set; }
    /// <summary>Automatic subject position used while the focus point is centred (banner mode).</summary>
    public double? AutoSubjectX { get; set; }

    public ImageSource? Source { get => (ImageSource?)GetValue(SourceProperty); set => SetValue(SourceProperty, value); }
    public ArtFraming? Framing { get => (ArtFraming?)GetValue(FramingProperty); set => SetValue(FramingProperty, value); }
    public ArtFit? ForceFit { get => (ArtFit?)GetValue(ForceFitProperty); set => SetValue(ForceFitProperty, value); }
    public bool AllowPan { get => (bool)GetValue(AllowPanProperty); set => SetValue(AllowPanProperty, value); }

    /// <summary>True when the image is cropped here and can be dragged.</summary>
    public bool CanPan => AllowPan && Source is { Width: > 0, Height: > 0 } s
                          && (BannerTarget is double t
                              ? ArtFramingMath.BannerCanPan(s.Width, s.Height, ActualWidth, ActualHeight, EffectiveFraming, AutoSubjectX, t)
                              : ArtFramingMath.CanPan(s.Width, s.Height, ActualWidth, ActualHeight, EffectiveFraming));

    private ArtFraming EffectiveFraming
    {
        get
        {
            var f = Framing ?? ArtFraming.Default;
            return ForceFit is { } fit ? f with { Fit = fit } : f;
        }
    }

    private Point? _dragFrom;

    public FramedImage()
    {
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        SizeChanged += (_, _) => UpdateCursor();
    }

    protected override Size MeasureOverride(Size availableSize) => new(0, 0); // takes whatever space its parent gives

    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new FramedImagePeer(this);

    private sealed class FramedImagePeer(FramedImage owner) : System.Windows.Automation.Peers.FrameworkElementAutomationPeer(owner)
    {
        protected override System.Windows.Automation.Peers.AutomationControlType GetAutomationControlTypeCore() =>
            System.Windows.Automation.Peers.AutomationControlType.Image;
        protected override string GetClassNameCore() => nameof(FramedImage);
        protected override bool IsContentElementCore() => ((FramedImage)Owner).AllowPan;
        protected override bool IsControlElementCore() => ((FramedImage)Owner).AllowPan;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (AllowPan) dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h)); // whole frame is draggable
        if (Source is not { Width: > 0, Height: > 0 } src || w <= 0 || h <= 0) return;
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h)));
        if (BannerTarget is double t)
        {
            var (r, pillar) = ArtFramingMath.BannerLayout(src.Width, src.Height, w, h, EffectiveFraming, AutoSubjectX, t);
            if (pillar) dc.PushOpacityMask(new LinearGradientBrush(new GradientStopCollection { new(Colors.Transparent, 0), new(Colors.Black, 0.12), new(Colors.Black, 0.88), new(Colors.Transparent, 1) }, new Point(0, 0), new Point(1, 0)));
            dc.DrawImage(src, new Rect(r.X, r.Y, r.Width, r.Height));
            if (pillar) dc.Pop();
            // Where the library puts the subject: a faint marker, so the preview explains itself.
            var pen = new Pen(new SolidColorBrush(Color.FromArgb(90, 255, 255, 255)), 1) { DashStyle = DashStyles.Dash };
            dc.DrawLine(pen, new Point(Math.Round(t * w) + 0.5, 0), new Point(Math.Round(t * w) + 0.5, h));
        }
        else
        {
            var r = ArtFramingMath.Layout(src.Width, src.Height, w, h, EffectiveFraming);
            dc.DrawImage(src, new Rect(r.X, r.Y, r.Width, r.Height));
        }
        dc.Pop();
    }

    private void UpdateCursor() => Cursor = CanPan ? Cursors.SizeAll : null;

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (!CanPan) return;
        _dragFrom = e.GetPosition(this);
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragFrom is not { } from || Source is not { } src) return;
        var p = e.GetPosition(this);
        Framing = PanBy(src, p.X - from.X, p.Y - from.Y);
        _dragFrom = p;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        EndDrag();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        _dragFrom = null;
    }

    private void EndDrag()
    {
        if (_dragFrom is null) return;
        _dragFrom = null;
        ReleaseMouseCapture();
    }

    /// <summary>Keyboard reframing for the crop preview (arrow keys move by 2% of the frame).</summary>
    public void Nudge(double fx, double fy)
    {
        if (!CanPan || Source is not { } src) return;
        Framing = PanBy(src, -fx * ActualWidth, -fy * ActualHeight);
    }

    private ArtFraming PanBy(ImageSource src, double dx, double dy) =>
        (BannerTarget is double t
            ? ArtFramingMath.BannerPan(EffectiveFraming, src.Width, src.Height, ActualWidth, ActualHeight, dx, dy, AutoSubjectX, t)
            : ArtFramingMath.Pan(EffectiveFraming, src.Width, src.Height, ActualWidth, ActualHeight, dx, dy))
        with { Fit = (Framing ?? ArtFraming.Default).Fit };
}

/// <summary>Gives its child a height of width / <see cref="Aspect"/>, so a frame keeps one aspect ratio at every width.</summary>
public sealed class AspectBox : System.Windows.Controls.Decorator
{
    public static readonly DependencyProperty AspectProperty = DependencyProperty.Register(nameof(Aspect), typeof(double), typeof(AspectBox),
        new FrameworkPropertyMetadata(ArtFramingMath.BannerAspect, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public double Aspect { get => (double)GetValue(AspectProperty); set => SetValue(AspectProperty, value); }

    private Size For(double width)
    {
        double a = Aspect > 0.05 && double.IsFinite(Aspect) ? Aspect : ArtFramingMath.BannerAspect;
        return new Size(width, Math.Round(width / a));
    }

    protected override Size MeasureOverride(Size constraint)
    {
        double w = double.IsInfinity(constraint.Width) ? 440 : constraint.Width;
        var s = For(w);
        Child?.Measure(s);
        return s;
    }

    protected override Size ArrangeOverride(Size arrangeSize)
    {
        var s = For(arrangeSize.Width);
        Child?.Arrange(new Rect(s));
        return s;
    }
}
