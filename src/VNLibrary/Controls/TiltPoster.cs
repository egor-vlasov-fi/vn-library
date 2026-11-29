using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace VNLibrary.Controls;

/// <summary>
/// A portrait cover that tilts in 3D toward the cursor. Horizontal cursor movement rotates around the
/// vertical axis, vertical movement around the horizontal axis, and it eases back to neutral on leave.
/// The element's own rectangle is the hit area, and its layout size never changes: the 3D view is drawn
/// in a non-hit-testable overlay slightly larger than the card.
/// </summary>
public sealed class TiltPoster : Panel
{
    public static readonly DependencyProperty SourceProperty = DependencyProperty.Register(nameof(Source), typeof(ImageSource), typeof(TiltPoster),
        new FrameworkPropertyMetadata(null, (d, _) => ((TiltPoster)d).OnSourceChanged()));
    public static readonly DependencyProperty TiltEnabledProperty = DependencyProperty.Register(nameof(TiltEnabled), typeof(bool), typeof(TiltPoster),
        new FrameworkPropertyMetadata(true, (d, e) => { if (!(bool)e.NewValue) ((TiltPoster)d).SnapToNeutral(); }));
    public static readonly DependencyProperty AspectRatioProperty = DependencyProperty.Register(nameof(AspectRatio), typeof(double), typeof(TiltPoster),
        new FrameworkPropertyMetadata(1.5, FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static readonly DependencyProperty CornerRadiusProperty = DependencyProperty.Register(nameof(CornerRadius), typeof(double), typeof(TiltPoster),
        new FrameworkPropertyMetadata(8.0, (d, _) => ((TiltPoster)d).OnSourceChanged()));
    public static readonly DependencyProperty MaxAngleProperty = DependencyProperty.Register(nameof(MaxAngle), typeof(double), typeof(TiltPoster),
        new FrameworkPropertyMetadata(10.0));

    public ImageSource? Source { get => (ImageSource?)GetValue(SourceProperty); set => SetValue(SourceProperty, value); }
    public bool TiltEnabled { get => (bool)GetValue(TiltEnabledProperty); set => SetValue(TiltEnabledProperty, value); }
    public double AspectRatio { get => (double)GetValue(AspectRatioProperty); set => SetValue(AspectRatioProperty, value); }
    public double CornerRadius { get => (double)GetValue(CornerRadiusProperty); set => SetValue(CornerRadiusProperty, value); }
    public double MaxAngle { get => (double)GetValue(MaxAngleProperty); set => SetValue(MaxAngleProperty, value); }

    /// <summary>Current rotation in degrees (exposed for diagnostics).</summary>
    public double AngleX => _curX;
    public double AngleY => _curY;

    private readonly Border _flat;
    private readonly ImageBrush _flatBrush = new() { Stretch = Stretch.UniformToFill };
    private Viewport3D? _viewport;
    private PerspectiveCamera? _camera;
    private MeshGeometry3D? _mesh;
    private DiffuseMaterial? _material;
    private EmissiveMaterial? _glare;
    private RadialGradientBrush? _glareBrush;
    private readonly AxisAngleRotation3D _rotX = new(new Vector3D(1, 0, 0), 0);
    private readonly AxisAngleRotation3D _rotY = new(new Vector3D(0, 1, 0), 0);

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
        _flat = new Border { Background = _flatBrush, IsHitTestVisible = false, SnapsToDevicePixels = true };
        Children.Add(_flat);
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
        _flat.Arrange(new Rect(finalSize));
        _flat.CornerRadius = new CornerRadius(CornerRadius);
        if (_viewport is not null)
        {
            if (_builtFor != finalSize) ConfigureScene(finalSize);
            _viewport.Arrange(new Rect(-_pad, -_pad, finalSize.Width + 2 * _pad, finalSize.Height + 2 * _pad));
        }
        return finalSize;
    }

    private void OnSourceChanged()
    {
        _flatBrush.ImageSource = Source;
        if (_viewport is not null) _builtFor = default; // rebuild texture on next arrange
        InvalidateArrange();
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
        _targetX = _targetY = 0;
        _glareAlphaTarget = 0;
    }

    /// <summary>Drive the tilt programmatically (normalized -1..1); used by diagnostics.</summary>
    public void SetPointer(double nx, double ny, bool inside)
    {
        if (!inside) { _targetX = _targetY = 0; _glareAlphaTarget = 0; return; }
        UpdateTarget(new Point((nx + 1) / 2 * ActualWidth, (ny + 1) / 2 * ActualHeight));
    }

    private void UpdateTarget(Point p)
    {
        if (!TiltEnabled || ActualWidth <= 0 || ActualHeight <= 0) return;
        double nx = Math.Clamp(p.X / ActualWidth * 2 - 1, -1, 1);
        double ny = Math.Clamp(p.Y / ActualHeight * 2 - 1, -1, 1);
        // Cursor on the right pushes the right edge away (rotation around the vertical axis);
        // cursor at the top pushes the top edge away (rotation around the horizontal axis).
        _targetY = nx * MaxAngle;
        _targetX = ny * MaxAngle;
        _glareTarget = new Point((nx + 1) / 2, (ny + 1) / 2);
        _glareAlphaTarget = 1;
        StartAnimation();
    }

    private void StartAnimation()
    {
        if (_animating) return;
        EnsureScene();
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
        _glareAlpha = _glareAlphaTarget = 0;
        StopAnimation();
        ShowFlat(true);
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

        bool neutral = _targetX == 0 && _targetY == 0 && Math.Abs(_curX) < 0.05 && Math.Abs(_curY) < 0.05 && _glareAlpha < 0.02;
        if (neutral)
        {
            _curX = _curY = 0;
            _glareAlpha = 0;
            ShowFlat(true);
            StopAnimation();
            return;
        }

        _rotX.Angle = _curX;
        _rotY.Angle = _curY;
        if (_glareBrush is not null)
        {
            _glareBrush.Center = _glareBrush.GradientOrigin = _glareCur;
            _glareBrush.GradientStops[0].Color = Color.FromArgb((byte)(42 * _glareAlpha), 255, 255, 255);
        }
        ShowFlat(false);
    }

    private void ShowFlat(bool flat)
    {
        _flat.Visibility = flat ? Visibility.Visible : Visibility.Hidden;
        if (_viewport is not null) _viewport.Visibility = flat ? Visibility.Hidden : Visibility.Visible;
    }

    private void EnsureScene()
    {
        if (_viewport is not null) return;
        _camera = new PerspectiveCamera { LookDirection = new Vector3D(0, 0, -1), UpDirection = new Vector3D(0, 1, 0), NearPlaneDistance = 1 };
        _mesh = new MeshGeometry3D();
        _material = new DiffuseMaterial();
        _glareBrush = new RadialGradientBrush { RadiusX = 0.75, RadiusY = 0.55 };
        _glareBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 0));
        _glareBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 1));
        _glare = new EmissiveMaterial();

        var model = new GeometryModel3D(_mesh, new MaterialGroup { Children = { _material, _glare } });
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
        if (_camera is null || _mesh is null || _material is null || _glare is null || _glareBrush is null) return;
        _builtFor = size;
        double w = size.Width, h = size.Height;
        _pad = Math.Ceiling(Math.Max(w, h) * 0.08) + 4;
        double vw = w + 2 * _pad;

        // Camera distance sets perspective strength; FOV is chosen so the quad at z=0 maps 1:1 to the card.
        double d = h * 2.4;
        _camera.Position = new Point3D(0, 0, d);
        _camera.FarPlaneDistance = d * 4;
        _camera.FieldOfView = 2 * Math.Atan(vw / 2 / d) * 180 / Math.PI;

        _mesh.Positions = new Point3DCollection { new(-w / 2, -h / 2, 0), new(w / 2, -h / 2, 0), new(w / 2, h / 2, 0), new(-w / 2, h / 2, 0) };
        _mesh.TextureCoordinates = new PointCollection { new(0, 1), new(1, 1), new(1, 0), new(0, 0) };
        _mesh.TriangleIndices = new Int32Collection { 0, 1, 2, 0, 2, 3 };

        // Texture: the cover cropped like UniformToFill, with rounded corners.
        var clip = new RectangleGeometry(new Rect(0, 0, w, h), CornerRadius, CornerRadius);
        var dg = new DrawingGroup { ClipGeometry = clip };
        dg.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, w, h))));
        if (Source is { } src && src.Width > 0 && src.Height > 0)
        {
            double s = Math.Max(w / src.Width, h / src.Height);
            double dw = src.Width * s, dh = src.Height * s;
            dg.Children.Add(new ImageDrawing(src, new Rect((w - dw) / 2, (h - dh) / 2, dw, dh)));
        }
        var texture = new DrawingBrush(dg) { Stretch = Stretch.Fill, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, w, h) };
        RenderOptions.SetCachingHint(texture, CachingHint.Cache);
        RenderOptions.SetCacheInvalidationThresholdMinimum(texture, 0.5);
        RenderOptions.SetCacheInvalidationThresholdMaximum(texture, 2.0);
        _material.Brush = texture;

        var glareGroup = new DrawingGroup { ClipGeometry = clip };
        glareGroup.Children.Add(new GeometryDrawing(_glareBrush, null, new RectangleGeometry(new Rect(0, 0, w, h))));
        _glare.Brush = new DrawingBrush(glareGroup) { Stretch = Stretch.Fill, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, w, h) };
    }
}
