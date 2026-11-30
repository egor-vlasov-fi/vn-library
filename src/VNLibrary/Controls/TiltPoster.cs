using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;

namespace VNLibrary.Controls;

/// <summary>
/// A portrait cover that tilts in 3D toward the cursor. Horizontal cursor movement rotates around the
/// vertical axis, vertical movement around the horizontal axis, and it eases back to neutral on leave.
/// The element's own rectangle is the hit area, and its layout size never changes: the 3D view is drawn
/// in a non-hit-testable overlay slightly larger than the card.
/// <para>
/// v1.10: the selection outline and glow are part of the card itself. Cover, outline, glow and the cursor highlight are one
/// drawing (<see cref="_card"/>); at rest it is drawn flat, and while tilting the same drawing is the texture of the 3D
/// quad. So the outline can't separate from the cover edge during the animation: one transform moves all of them.
/// </para>
/// </summary>
public sealed class TiltPoster : Panel
{
    public static readonly DependencyProperty SourceProperty = DependencyProperty.Register(nameof(Source), typeof(ImageSource), typeof(TiltPoster),
        new FrameworkPropertyMetadata(null, (d, _) => ((TiltPoster)d).OnCardChanged()));
    public static readonly DependencyProperty TiltEnabledProperty = DependencyProperty.Register(nameof(TiltEnabled), typeof(bool), typeof(TiltPoster),
        new FrameworkPropertyMetadata(true, (d, e) => { if (!(bool)e.NewValue) ((TiltPoster)d).SnapToNeutral(); }));
    public static readonly DependencyProperty AspectRatioProperty = DependencyProperty.Register(nameof(AspectRatio), typeof(double), typeof(TiltPoster),
        new FrameworkPropertyMetadata(1.5, FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static readonly DependencyProperty CornerRadiusProperty = DependencyProperty.Register(nameof(CornerRadius), typeof(double), typeof(TiltPoster),
        new FrameworkPropertyMetadata(8.0, (d, _) => ((TiltPoster)d).OnCardChanged()));
    public static readonly DependencyProperty MaxAngleProperty = DependencyProperty.Register(nameof(MaxAngle), typeof(double), typeof(TiltPoster),
        new FrameworkPropertyMetadata(10.0));
    /// <summary>Outline drawn flush with the cover edge (2 px, half outside, half over the art). Null = none.</summary>
    public static readonly DependencyProperty RingBrushProperty = DependencyProperty.Register(nameof(RingBrush), typeof(Brush), typeof(TiltPoster),
        new FrameworkPropertyMetadata(null, (d, _) => ((TiltPoster)d).OnCardChanged()));
    /// <summary>Colour of the soft glow around the cover.</summary>
    public static readonly DependencyProperty GlowBrushProperty = DependencyProperty.Register(nameof(GlowBrush), typeof(Brush), typeof(TiltPoster),
        new FrameworkPropertyMetadata(null, (d, _) => ((TiltPoster)d).OnCardChanged()));
    /// <summary>Resting glow strength (0 = no glow; the selected poster uses 0.28).</summary>
    public static readonly DependencyProperty GlowOpacityProperty = DependencyProperty.Register(nameof(GlowOpacity), typeof(double), typeof(TiltPoster),
        new FrameworkPropertyMetadata(0.0, (d, _) => ((TiltPoster)d).OnCardChanged()));

    /// <summary>
    /// v1.15: the controller focus is on this cover. Drawn as the cover's only outline (a bright white ring, flush with the edge,
    /// with the accent glow), replacing the selection ring, so a selected and focused cover never shows two outlines. The cover's
    /// size and position don't change.
    /// </summary>
    public static readonly DependencyProperty FocusRingProperty = DependencyProperty.Register(nameof(FocusRing), typeof(bool), typeof(TiltPoster),
        new FrameworkPropertyMetadata(false, (d, _) => ((TiltPoster)d).OnCardChanged()));
    public bool FocusRing { get => (bool)GetValue(FocusRingProperty); set => SetValue(FocusRingProperty, value); }

    public ImageSource? Source { get => (ImageSource?)GetValue(SourceProperty); set => SetValue(SourceProperty, value); }
    public bool TiltEnabled { get => (bool)GetValue(TiltEnabledProperty); set => SetValue(TiltEnabledProperty, value); }
    public double AspectRatio { get => (double)GetValue(AspectRatioProperty); set => SetValue(AspectRatioProperty, value); }
    public double CornerRadius { get => (double)GetValue(CornerRadiusProperty); set => SetValue(CornerRadiusProperty, value); }
    public double MaxAngle { get => (double)GetValue(MaxAngleProperty); set => SetValue(MaxAngleProperty, value); }
    public Brush? RingBrush { get => (Brush?)GetValue(RingBrushProperty); set => SetValue(RingBrushProperty, value); }
    public Brush? GlowBrush { get => (Brush?)GetValue(GlowBrushProperty); set => SetValue(GlowBrushProperty, value); }
    public double GlowOpacity { get => (double)GetValue(GlowOpacityProperty); set => SetValue(GlowOpacityProperty, value); }

    /// <summary>Current rotation in degrees (exposed for diagnostics).</summary>
    public double AngleX => _curX;
    public double AngleY => _curY;
    /// <summary>True while the 3D view is shown instead of the flat card (diagnostics).</summary>
    public bool IsTilted => _viewport is { Visibility: Visibility.Visible };
    /// <summary>Cursor highlight position (0..1 of the cover) and strength (diagnostics).</summary>
    public Point HighlightCenter => _glareCur;
    public double HighlightStrength => _glareAlpha;

    private static readonly Brush FocusRingBrush = Freeze(new SolidColorBrush(Color.FromArgb(0xFA, 0xFF, 0xFF, 0xFF)));
    private static Brush Freeze(Brush b) { b.Freeze(); return b; }

    /// <summary>Room around the cover for the glow (its offset plus the blur radius).</summary>
    private const double GlowSpread = 6, GlowBlur = 16, CardPad = GlowSpread + GlowBlur + 2;

    private Viewport3D? _viewport;
    private PerspectiveCamera? _camera;
    private MeshGeometry3D? _mesh;
    private DiffuseMaterial? _material;
    private readonly AxisAngleRotation3D _rotX = new(new Vector3D(1, 0, 0), 0);
    private readonly AxisAngleRotation3D _rotY = new(new Vector3D(0, 1, 0), 0);

    // The card drawing (cover-relative coordinates; extends CardPad past the cover for the glow) and its animated parts.
    private DrawingGroup? _card;
    private Size _cardFor;
    private RadialGradientBrush? _glareBrush, _ringHotBrush, _glowHotMask;
    private DrawingGroup? _glowHot;

    private double _targetX, _targetY, _curX, _curY;
    private Point _glareTarget = new(0.5, 0.5), _glareCur = new(0.5, 0.5);
    private double _glareAlphaTarget, _glareAlpha;
    private bool _animating;
    private TimeSpan _lastFrame;
    private Size _builtFor;
    private double _pad;

    public TiltPoster()
    {
        Background = Brushes.Transparent; // fixed hit area = our own rectangle
        ClipToBounds = false;
        SnapsToDevicePixels = true;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        Unloaded += (_, _) => StopAnimation();
    }

    protected override Size MeasureOverride(Size available)
    {
        double w = double.IsInfinity(available.Width) ? 160 : available.Width;
        var size = new Size(w, Math.Round(w * AspectRatio));
        foreach (UIElement c in InternalChildren) c.Measure(size);
        return size;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (_cardFor != finalSize) BuildCard(finalSize);
        if (_viewport is not null)
        {
            if (_builtFor != finalSize) ConfigureScene(finalSize);
            _viewport.Arrange(new Rect(-_pad, -_pad, finalSize.Width + 2 * _pad, finalSize.Height + 2 * _pad));
        }
        return finalSize;
    }

    /// <summary>At rest the card is drawn flat (sharp, pixel-aligned); the 3D view replaces it only while tilted.</summary>
    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc); // transparent background = hit area
        if (_card is not null && !IsTilted) dc.DrawDrawing(_card);
    }

    private void OnCardChanged()
    {
        _cardFor = default;
        _builtFor = default; // the 3D texture is the card drawing: rebuild both
        InvalidateArrange();
        InvalidateVisual();
    }

    protected override void OnMouseEnter(MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        UpdateTarget(e.GetPosition(this));
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        UpdateTarget(e.GetPosition(this));
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        Release();
    }

    private void Release()
    {
        _targetX = _targetY = 0;
        _glareAlphaTarget = 0;
        if (_glareAlpha > 0 || _curX != 0 || _curY != 0) StartAnimation();
    }

    /// <summary>Drive the tilt programmatically (normalized -1..1); used by diagnostics.</summary>
    public void SetPointer(double nx, double ny, bool inside)
    {
        if (!inside) { Release(); return; }
        UpdateTarget(new Point((nx + 1) / 2 * ActualWidth, (ny + 1) / 2 * ActualHeight));
    }

    private void UpdateTarget(Point p)
    {
        if (ActualWidth <= 0 || ActualHeight <= 0) return;
        double nx = Math.Clamp(p.X / ActualWidth * 2 - 1, -1, 1);
        double ny = Math.Clamp(p.Y / ActualHeight * 2 - 1, -1, 1);
        // Cursor on the right pushes the right edge away (rotation around the vertical axis);
        // cursor at the top pushes the top edge away (rotation around the horizontal axis).
        _targetY = TiltEnabled ? nx * MaxAngle : 0;
        _targetX = TiltEnabled ? ny * MaxAngle : 0;
        _glareTarget = new Point((nx + 1) / 2, (ny + 1) / 2);
        _glareAlphaTarget = 1;
        StartAnimation();
    }

    private void StartAnimation()
    {
        if (_animating) return;
        if (TiltEnabled) EnsureScene();
        _animating = true;
        _lastFrame = TimeSpan.Zero;
        CompositionTarget.Rendering += OnRendering;
    }

    private void StopAnimation()
    {
        if (!_animating) return;
        _animating = false;
        CompositionTarget.Rendering -= OnRendering;
    }

    private void SnapToNeutral()
    {
        _targetX = _targetY = _curX = _curY = 0;
        _rotX.Angle = _rotY.Angle = 0;
        ShowFlat(true);
        if (_glareAlphaTarget == 0) { _glareAlpha = 0; ApplyHighlight(); StopAnimation(); }
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        var t = ((RenderingEventArgs)e).RenderingTime;
        if (t == _lastFrame) return;
        double dt = _lastFrame == TimeSpan.Zero ? 1 / 60.0 : Math.Min((t - _lastFrame).TotalSeconds, 0.1);
        _lastFrame = t;

        double k = 1 - Math.Exp(-dt * 12); // critically-damped-ish exponential ease
        _curX += (_targetX - _curX) * k;
        _curY += (_targetY - _curY) * k;
        _glareAlpha += (_glareAlphaTarget - _glareAlpha) * k;
        _glareCur = new Point(_glareCur.X + (_glareTarget.X - _glareCur.X) * k, _glareCur.Y + (_glareTarget.Y - _glareCur.Y) * k);

        bool flat = _targetX == 0 && _targetY == 0 && Math.Abs(_curX) < 0.05 && Math.Abs(_curY) < 0.05;
        if (flat) { _curX = _curY = 0; }
        if (flat && _glareAlphaTarget == 0 && _glareAlpha < 0.02)
        {
            // Settled: back to the resting outline, drawn flat.
            _glareAlpha = 0;
            _rotX.Angle = _rotY.Angle = 0;
            ApplyHighlight();
            ShowFlat(true);
            StopAnimation();
            return;
        }

        _rotX.Angle = _curX;
        _rotY.Angle = _curY;
        ApplyHighlight();
        ShowFlat(flat || _viewport is null);
    }

    /// <summary>The cursor-following highlight: a soft sheen on the cover, and (selected) a brighter part of the outline and glow.</summary>
    private void ApplyHighlight()
    {
        double w = _cardFor.Width, h = _cardFor.Height;
        if (_glareBrush is null || w <= 0) return;
        var c = new Point(_glareCur.X * w, _glareCur.Y * h);
        _glareBrush.Center = _glareBrush.GradientOrigin = c;
        _glareBrush.GradientStops[0].Color = Color.FromArgb((byte)(42 * _glareAlpha), 255, 255, 255);
        if (_ringHotBrush is not null)
        {
            _ringHotBrush.Center = _ringHotBrush.GradientOrigin = c;
            _ringHotBrush.GradientStops[0].Color = Color.FromArgb((byte)(235 * _glareAlpha), 255, 255, 255);
            _ringHotBrush.GradientStops[1].Color = Color.FromArgb((byte)(110 * _glareAlpha), 255, 255, 255);
        }
        if (_glowHotMask is not null && _glowHot is not null)
        {
            // The mask is mapped over the glow's whole area (cover + CardPad on each side).
            double W = w + 2 * CardPad, H = h + 2 * CardPad;
            var mc = new Point((c.X + CardPad) / W, (c.Y + CardPad) / H);
            _glowHotMask.Center = _glowHotMask.GradientOrigin = mc;
            _glowHot.Opacity = 0.55 * _glareAlpha;
        }
    }

    private void ShowFlat(bool flat)
    {
        if (_viewport is null) return; // flat only: the mutable brushes re-render the card themselves
        var want = flat ? Visibility.Hidden : Visibility.Visible;
        if (_viewport.Visibility != want)
        {
            _viewport.Visibility = want;
            InvalidateVisual(); // OnRender draws the flat card only while the 3D view is hidden
        }
    }

    // ---------- The card drawing ----------

    private static readonly Dictionary<(int, int, int), ImageBrush> GlowMasks = new();

    /// <summary>A white, blurred rounded rectangle the size of the glow area, used as the glow's opacity mask. Cached per size.</summary>
    private static ImageBrush GlowMask(double w, double h, double radius)
    {
        var key = ((int)Math.Round(w), (int)Math.Round(h), (int)Math.Round(radius));
        lock (GlowMasks)
            if (GlowMasks.TryGetValue(key, out var hit)) return hit;
        int W = (int)Math.Ceiling(w + 2 * CardPad), H = (int)Math.Ceiling(h + 2 * CardPad);
        var dv = new DrawingVisual { Effect = new BlurEffect { Radius = GlowBlur, KernelType = KernelType.Gaussian } };
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, W, H));
            dc.DrawRoundedRectangle(Brushes.White, null, new Rect(CardPad - GlowSpread, CardPad - GlowSpread, w + 2 * GlowSpread, h + 2 * GlowSpread),
                radius + GlowSpread - 2, radius + GlowSpread - 2);
        }
        var rtb = new RenderTargetBitmap(W, H, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        rtb.Freeze();
        var brush = new ImageBrush(rtb) { Stretch = Stretch.Fill };
        brush.Freeze();
        lock (GlowMasks)
        {
            if (GlowMasks.Count > 64) GlowMasks.Clear();
            GlowMasks[key] = brush;
        }
        return brush;
    }

    /// <summary>
    /// Builds the card: glow (resting + cursor part), cover clipped to rounded corners, the outline straddling the cover
    /// edge (concentric with the corners, so nothing shows between them) with its cursor-bright part, and the sheen.
    /// </summary>
    private void BuildCard(Size size)
    {
        _cardFor = size;
        double w = size.Width, h = size.Height, r = CornerRadius;
        if (w <= 0 || h <= 0) { _card = null; return; }
        var full = new Rect(-CardPad, -CardPad, w + 2 * CardPad, h + 2 * CardPad);
        var cover = new Rect(0, 0, w, h);
        var clip = new RectangleGeometry(cover, r, r);
        clip.Freeze();
        var card = new DrawingGroup();
        // Fixes the drawing's bounds to the full glow area (flat and 3D map the same rectangle).
        card.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(full)));

        bool focus = FocusRing;
        var ringBrush = focus ? FocusRingBrush : RingBrush;
        double ringWidth = focus ? 4 : 3;
        bool ring = ringBrush is not null;
        var glowBrush = GlowBrush ?? ringBrush;
        double glowOpacity = focus ? Math.Max(GlowOpacity, 0.34) : GlowOpacity;
        _glowHot = null; _glowHotMask = null; _ringHotBrush = null;
        if (glowBrush is not null)
        {
            var mask = GlowMask(w, h, r);
            if (glowOpacity > 0)
            {
                var rest = new DrawingGroup { Opacity = glowOpacity, OpacityMask = mask };
                rest.Children.Add(new GeometryDrawing(glowBrush, null, new RectangleGeometry(full)));
                card.Children.Add(rest);
            }
            if (ring)
            {
                // The brighter part of the glow follows the cursor (selected poster only).
                _glowHotMask = new RadialGradientBrush { RadiusX = 0.42, RadiusY = 0.32 };
                _glowHotMask.GradientStops.Add(new GradientStop(Colors.Black, 0));
                _glowHotMask.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 1));
                var glowAll = new DrawingGroup { OpacityMask = mask };
                glowAll.Children.Add(new GeometryDrawing(glowBrush, null, new RectangleGeometry(full)));
                _glowHot = new DrawingGroup { Opacity = 0, OpacityMask = _glowHotMask };
                _glowHot.Children.Add(glowAll);
                card.Children.Add(_glowHot);
            }
        }

        var art = new DrawingGroup { ClipGeometry = clip };
        if (Source is { } src && src.Width > 0 && src.Height > 0)
        {
            double s = Math.Max(w / src.Width, h / src.Height);
            double dw = src.Width * s, dh = src.Height * s;
            art.Children.Add(new ImageDrawing(src, new Rect((w - dw) / 2, (h - dh) / 2, dw, dh)));
        }
        _glareBrush = new RadialGradientBrush { MappingMode = BrushMappingMode.Absolute, RadiusX = w * 0.75, RadiusY = h * 0.55 };
        _glareBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 0));
        _glareBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 1));
        art.Children.Add(new GeometryDrawing(_glareBrush, null, new RectangleGeometry(cover)));
        card.Children.Add(art);

        if (ring)
        {
            var edge = new RectangleGeometry(cover, r, r);
            card.Children.Add(new GeometryDrawing(null, new Pen(ringBrush, ringWidth), edge));
            _ringHotBrush = new RadialGradientBrush { MappingMode = BrushMappingMode.Absolute, RadiusX = w * 0.55, RadiusY = w * 0.55 };
            _ringHotBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 0));
            _ringHotBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 0.45));
            _ringHotBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 1));
            card.Children.Add(new GeometryDrawing(null, new Pen(_ringHotBrush, ringWidth), edge));
        }
        _card = card;
        ApplyHighlight();
        if (_material is not null) _material.Brush = Texture();
        InvalidateVisual();
    }

    private DrawingBrush? Texture()
    {
        if (_card is null) return null;
        double w = _cardFor.Width, h = _cardFor.Height;
        return new DrawingBrush(_card)
        {
            Stretch = Stretch.Fill,
            ViewboxUnits = BrushMappingMode.Absolute,
            Viewbox = new Rect(-CardPad, -CardPad, w + 2 * CardPad, h + 2 * CardPad),
        };
    }

    // ---------- 3D ----------

    private void EnsureScene()
    {
        if (_viewport is not null) return;
        _camera = new PerspectiveCamera { LookDirection = new Vector3D(0, 0, -1), UpDirection = new Vector3D(0, 1, 0), NearPlaneDistance = 1 };
        _mesh = new MeshGeometry3D();
        _material = new DiffuseMaterial();

        var model = new GeometryModel3D(_mesh, _material);
        var tg = new Transform3DGroup();
        tg.Children.Add(new RotateTransform3D(_rotX));
        tg.Children.Add(new RotateTransform3D(_rotY));
        model.Transform = tg;

        var group = new Model3DGroup();
        group.Children.Add(new AmbientLight(Colors.White)); // unlit: texture colours stay exact
        group.Children.Add(model);

        _viewport = new Viewport3D
        {
            Camera = _camera,
            IsHitTestVisible = false,
            ClipToBounds = false,
            Visibility = Visibility.Hidden,
        };
        _viewport.Children.Add(new ModelVisual3D { Content = group });
        RenderOptions.SetEdgeMode(_viewport, EdgeMode.Unspecified);
        Children.Add(_viewport);
        _builtFor = default;
        InvalidateArrange();
        UpdateLayout();
    }

    private void ConfigureScene(Size size)
    {
        if (_camera is null || _mesh is null || _material is null) return;
        _builtFor = size;
        double w = size.Width, h = size.Height;
        double W = w + 2 * CardPad, H = h + 2 * CardPad;
        // Room for the glow plus what the tilt adds to the projected size.
        _pad = Math.Ceiling(Math.Max(w, h) * 0.08) + 4 + CardPad;
        double vw = w + 2 * _pad;

        // Camera distance sets perspective strength; FOV is chosen so the quad at z=0 maps 1:1 to the card.
        double d = h * 2.4;
        _camera.Position = new Point3D(0, 0, d);
        _camera.FarPlaneDistance = d * 4;
        _camera.FieldOfView = 2 * Math.Atan(vw / 2 / d) * 180 / Math.PI;

        // One quad for the whole card drawing (cover, outline and glow), centred on the cover.
        _mesh.Positions = new Point3DCollection { new(-W / 2, -H / 2, 0), new(W / 2, -H / 2, 0), new(W / 2, H / 2, 0), new(-W / 2, H / 2, 0) };
        _mesh.TextureCoordinates = new PointCollection { new(0, 1), new(1, 1), new(1, 0), new(0, 0) };
        _mesh.TriangleIndices = new Int32Collection { 0, 1, 2, 0, 2, 3 };
        _material.Brush = Texture();
    }
}
