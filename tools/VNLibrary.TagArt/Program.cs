// v1.31 VN Library: original illustrations for the Discover Refine tag cards (one coherent set, drawn here; no third-party art).
// Every scene shares one language: a two-stop sky, a soft glow, two or three layered silhouettes in darker tones of the palette,
// light particles, a vignette, and a dark lower third where the card prints the tag name.
//   dotnet run --project tools\VNLibrary.TagArt -- <outDir>
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Path = System.Windows.Shapes.Path;

const int W = 1200, H = 1400;
string outDir = args.FirstOrDefault() ?? "tagart";
Directory.CreateDirectory(outDir);
var t = new Thread(() =>
{
    var scenes = new (string Id, string Name, Action<Scene> Draw)[]
    {
        ("g19", "Mystery", Mystery), ("g96", "Romance", Romance), ("g104", "Comedy", Comedy), ("g147", "Drama", Drama),
        ("g7", "Horror", Horror), ("g454", "Slice of Life", SliceOfLife), ("g105", "Science Fiction", SciFi), ("g2", "Fantasy", Fantasy),
        ("g47", "School", School), ("g596", "Nakige", Nakige), ("g693", "Utsuge", Utsuge),
    };
    foreach (var (id, name, draw) in scenes)
    {
        var s = new Scene(id.GetHashCode() & 0x7fff);
        draw(s);
        s.Finish();
        var file = System.IO.Path.Combine(outDir, id + ".jpg");
        s.Save(file);
        Console.WriteLine($"{file}  {name}");
    }
});
t.SetApartmentState(ApartmentState.STA);
t.Start(); t.Join();

// ---------------------------------------------------------------- scenes

static void Mystery(Scene s)
{
    s.Sky("#0E1636", "#2B3E78");
    s.Glow(820, 330, 420, "#9FB8FF", 0.35);
    s.Disc(820, 330, 150, "#E8EEFF", 0.95, blur: 2);
    s.Glow(820, 330, 200, "#FFFFFF", 0.4);
    s.Stars(70, 0, 0, W, 700, "#DDE6FF");
    s.Skyline(820, 60, 150, 260, "#1A2550", windows: "#FFD98A", lit: 0.12);
    s.Fog(860, "#7C8FC9", 0.25);
    s.Skyline(940, 90, 220, 380, "#0D1430", windows: "#FFCF70", lit: 0.18);
    // street lamp
    s.Rect(300, 600, 18, 600, "#070B1C");
    s.Path("M 250,600 L 370,600 L 345,540 L 275,540 Z", "#070B1C");
    s.Glow(310, 610, 190, "#FFD98A", 0.55);
    s.Disc(310, 615, 22, "#FFF1C9", 1);
    // magnifying glass catching the moon
    s.Ring(700, 470, 150, 22, "#F2E6C8", 0.95);
    s.Disc(700, 470, 128, "#B9CCFF", 0.12);
    s.Path("M 795,580 L 820,560 L 980,730 L 950,755 Z", "#F2E6C8", 0.95);
    s.Fog(1080, "#5E6FA8", 0.3);
}

static void Romance(Scene s)
{
    s.Sky("#3A1238", "#F39AA8");
    s.Glow(600, 760, 600, "#FFC9A8", 0.55);
    s.Disc(600, 820, 210, "#FFE1C4", 0.9, blur: 4);
    s.Hills(930, 50, "#8E3557", 1);
    s.Hills(1010, 35, "#5A1C3E", 2);
    // blossom tree
    s.Path("M 250,1000 C 260,880 230,760 300,640 C 330,600 360,560 420,520 L 432,540 C 380,580 340,640 330,700 C 320,780 330,900 320,1000 Z", "#3A1029");
    s.Cluster(330, 520, 260, 26, new[] { "#F7B6C8", "#F49AB4", "#FFD3DF", "#E57A9B" }, 0.9);
    // two figures holding hands on the hill
    s.Figure(640, 935, 1.0, "#2A0B21");
    s.Figure(730, 945, 0.92, "#2A0B21");
    s.Path("M 655,860 Q 690,880 718,870", null, 1, "#2A0B21", 9);
    s.Petals(60, "#FFC6D6", 0, 0, W, 1100);
    s.Heart(880, 380, 70, "#FFD6E2", 0.8);
}

static void Comedy(Scene s)
{
    s.Sky("#FF7A3D", "#FFD25A");
    s.Burst(600, 520, 900, 28, "#FFE08A", 0.35);
    s.Disc(600, 520, 230, "#FFF2B8", 1, blur: 3);
    // grin on the sun
    s.Disc(530, 470, 26, "#B8481C", 1); s.Disc(670, 470, 26, "#B8481C", 1);
    s.Path("M 480,560 Q 600,690 720,560 Q 600,620 480,560 Z", "#B8481C");
    // balloons
    foreach (var (x, y, c) in new[] { (220, 360, "#FF4F7B"), (300, 280, "#3FB6FF"), (950, 330, "#7BE07B"), (1030, 420, "#B07BFF") })
    {
        s.Path($"M {x},{y + 90} Q {x + 20},{y + 260} {x - 10},{y + 420}", null, 1, "#7A3A10", 4);
        s.Ellipse(x, y, 70, 88, c, 1);
        s.Ellipse(x - 22, y - 30, 16, 24, "#FFFFFF", 0.5);
    }
    s.Confetti(140, new[] { "#FF4F7B", "#3FB6FF", "#7BE07B", "#FFFFFF", "#B07BFF" });
    s.Hills(1010, 45, "#E0622B", 1);
}

static void Drama(Scene s)
{
    s.Sky("#12060A", "#3B0E19");
    // spotlight cone and stage
    s.Path("M 520,0 L 680,0 L 980,1060 L 220,1060 Z", "#FFE9C2", 0.16, blur: 30);
    s.Ellipse(600, 1060, 400, 70, "#FFE9C2", 0.35, blur: 12);
    s.Rect(0, 1060, W, 340, "#1C0A0E");
    // lone chair in the light
    s.Rect(545, 820, 16, 230, "#2A1015"); s.Rect(655, 820, 16, 230, "#2A1015");
    s.Rect(540, 900, 136, 22, "#2A1015"); s.Rect(545, 660, 16, 180, "#2A1015"); s.Rect(655, 660, 16, 180, "#2A1015");
    s.Rect(545, 660, 126, 20, "#2A1015");
    s.Path("M 600,560 L 618,600 L 660,604 L 628,632 L 640,674 L 600,650 L 560,674 L 572,632 L 540,604 L 582,600 Z", "#FFE9C2", 0.0);
    // curtains
    s.Curtain(0, 330, "#8E1626", "#4A0912", left: true);
    s.Curtain(W - 330, 330, "#8E1626", "#4A0912", left: false);
    s.Path("M 0,0 L 1200,0 L 1200,120 Q 900,180 600,120 Q 300,180 0,120 Z", "#6E1020");
    s.Dust(50, "#FFE9C2", 260, 80, 700, 980);
}

static void Horror(Scene s)
{
    s.Sky("#05080A", "#1E2E24");
    s.Glow(860, 300, 360, "#C2242C", 0.45);
    s.Disc(860, 300, 130, "#D8463C", 0.95, blur: 2);
    s.Fog(760, "#5E7B66", 0.22);
    s.Hills(900, 40, "#0E1712", 3);
    // crooked house with one lit window
    s.Path("M 420,900 L 420,640 L 540,540 L 660,640 L 660,900 Z", "#060A08");
    s.Rect(520, 690, 40, 54, "#F2C14E", 0.9);
    s.Glow(540, 717, 110, "#F2C14E", 0.35);
    // dead trees
    s.DeadTree(180, 1000, 1.25, "#040705");
    s.DeadTree(1020, 1010, 1.05, "#040705");
    s.Bats(9, "#020403", 500, 140, 1100, 520);
    s.Fog(1040, "#3E5446", 0.35);
}

static void SliceOfLife(Scene s)
{
    s.Sky("#F3B27A", "#FFE9C8");
    s.Glow(860, 360, 520, "#FFF6D6", 0.7);
    // window frame
    s.Rect(140, 120, 920, 860, "#FFF4E4", 0.18);
    s.Rect(140, 120, 920, 26, "#6B3F2A"); s.Rect(140, 954, 920, 26, "#6B3F2A");
    s.Rect(140, 120, 26, 860, "#6B3F2A"); s.Rect(1034, 120, 26, 860, "#6B3F2A"); s.Rect(587, 120, 26, 860, "#6B3F2A");
    s.Rect(140, 520, 920, 20, "#6B3F2A");
    // town outside
    s.Skyline(950, 70, 90, 220, "#D98B5B", windows: "#FFF2D0", lit: 0.25, x0: 170, x1: 1030);
    // sill with a cup and a plant
    s.Rect(0, 1000, 1200, 400, "#3A2418"); // the room wall under the sill
    s.Rect(90, 980, 1020, 46, "#7A4A31");
    s.Path("M 380,860 L 520,860 L 505,975 L 395,975 Z", "#FFFDF8");
    s.Path("M 518,885 Q 580,900 515,950", null, 1, "#FFFDF8", 14);
    for (int i = 0; i < 3; i++) s.Path($"M {420 + i * 30},840 C {400 + i * 30},790 {450 + i * 30},770 {425 + i * 30},720", null, 0.55, "#FFFFFF", 6, blur: 4);
    s.Path("M 720,975 L 860,975 L 840,880 L 740,880 Z", "#C0623E");
    s.Cluster(790, 830, 90, 12, new[] { "#5E9E4F", "#79B860", "#4A8640" }, 1);
    s.Dust(30, "#FFFFFF", 170, 150, 1030, 940);
}

static void SciFi(Scene s)
{
    s.Sky("#040B1E", "#0E4A5E");
    s.Stars(140, 0, 0, W, 900, "#CFF6FF");
    s.Glow(330, 360, 420, "#3FE0D0", 0.3);
    s.Disc(330, 360, 190, "#1F7A8C", 1);
    s.Disc(290, 320, 150, "#36A9B8", 0.6, blur: 20);
    s.Ellipse(330, 380, 320, 52, null, 1, stroke: "#9FF3EA", strokeW: 10, angle: -14);
    s.Disc(930, 210, 46, "#E7C9FF", 0.95);
    // neon city
    s.Skyline(880, 80, 220, 470, "#071624", windows: "#4FF0E0", lit: 0.22);
    s.Skyline(1010, 110, 120, 300, "#030A12", windows: "#FF5FD2", lit: 0.2);
    s.Path("M 0,1000 L 1200,1000", null, 0.8, "#4FF0E0", 4, blur: 3);
    // a ship crossing
    s.Path("M 780,560 L 900,540 L 960,556 L 900,572 Z", "#E8FBFF", 0.95);
    s.Path("M 600,566 L 780,560", null, 0.6, "#4FF0E0", 6, blur: 6);
}

static void Fantasy(Scene s)
{
    s.Sky("#1E0E3E", "#8C5BC8");
    s.Stars(90, 0, 0, W, 800, "#FFF1D6");
    s.Glow(250, 240, 260, "#FFE3A8", 0.4);
    s.Path("M 250,130 A 110,110 0 1 0 330,330 A 90,90 0 1 1 250,130 Z", "#FFF0C8");
    // floating island with a castle
    s.Path("M 380,640 L 900,640 Q 860,720 760,800 Q 680,900 640,980 Q 600,880 520,800 Q 420,720 380,640 Z", "#2A1648");
    s.Path("M 380,640 Q 640,610 900,640 L 890,660 Q 640,640 390,660 Z", "#4E7A4A");
    foreach (var (x, w, h) in new[] { (470, 60, 210), (560, 90, 290), (680, 70, 240), (780, 50, 170) })
    {
        s.Rect(x, 640 - h, w, h, "#24133F");
        s.Path($"M {x - 10},{640 - h} L {x + w / 2},{640 - h - 90} L {x + w + 10},{640 - h} Z", "#24133F");
        s.Rect(x + w / 2 - 7, 640 - h + 50, 14, 22, "#FFD98A", 0.9);
    }
    s.Glow(640, 560, 300, "#FFD98A", 0.18);
    s.Path("M 520,980 Q 560,1060 540,1160", null, 0.5, "#B48CFF", 6, blur: 3);
    s.Path("M 760,900 Q 790,980 770,1080", null, 0.5, "#B48CFF", 6, blur: 3);
    s.Hills(1100, 50, "#2A1250", 2);
    s.Sparkles(45, "#FFE9B0");
}

static void School(Scene s)
{
    s.Sky("#4F9BE0", "#CFEFFF");
    s.Glow(950, 200, 360, "#FFFFFF", 0.6);
    // clouds
    s.Cluster(260, 230, 150, 9, new[] { "#FFFFFF" }, 0.9);
    s.Cluster(860, 330, 120, 7, new[] { "#FFFFFF" }, 0.8);
    // school building with clock tower
    s.Rect(150, 620, 900, 330, "#EDE6DA");
    s.Rect(150, 600, 900, 30, "#C7B8A4");
    s.Rect(520, 430, 160, 200, "#EDE6DA");
    s.Path("M 505,430 L 600,350 L 695,430 Z", "#7D8FA6");
    s.Disc(600, 510, 44, "#FFFFFF"); s.Ring(600, 510, 44, 6, "#7D8FA6", 1);
    s.Path("M 600,510 L 600,480 M 600,510 L 620,520", null, 1, "#3C4A5C", 5);
    for (int r = 0; r < 2; r++) for (int c = 0; c < 9; c++) s.Rect(185 + c * 96, 660 + r * 130, 62, 80, "#8FC3EA", 0.9);
    s.Rect(560, 840, 80, 110, "#7D8FA6");
    // cherry trees and the road
    s.Path("M 0,1400 L 520,950 L 680,950 L 1200,1400 Z", "#BFB3A3");
    s.Cluster(90, 820, 220, 20, new[] { "#FFC4D6", "#FFB0C8", "#FFDCE6" }, 0.95);
    s.Cluster(1120, 840, 220, 20, new[] { "#FFC4D6", "#FFB0C8", "#FFDCE6" }, 0.95);
    s.Petals(55, "#FFC9D8", 0, 0, W, 1200);
}

static void Nakige(Scene s)
{
    s.Sky("#1A2638", "#5D7590");
    s.Glow(600, 420, 520, "#A9C7E8", 0.3);
    s.Rain(220, "#CFE3F7");
    // a figure under an umbrella, reflected in a puddle
    s.Path("M 420,690 Q 600,530 780,690 Z", "#0E1622");
    s.Rect(597, 690, 7, 180, "#0E1622");
    s.Figure(600, 1000, 1.25, "#0E1622");
    s.Ellipse(600, 1012, 330, 46, "#8FB0D6", 0.35, blur: 6);
    s.Path("M 470,1020 Q 600,1120 730,1020 Z", "#0E1622", 0.3, blur: 6);
    // one tear-shaped drop of light
    s.Path("M 860,300 C 900,360 920,400 900,430 C 880,460 840,460 822,432 C 804,404 820,360 860,300 Z", "#E6F2FF", 0.9);
    s.Glow(862, 400, 120, "#E6F2FF", 0.35);
    s.Fog(1100, "#3E5470", 0.4);
}

static void Utsuge(Scene s)
{
    s.Sky("#211C2E", "#7A6E8A");
    s.Glow(600, 900, 600, "#C9A9B8", 0.3);
    s.Hills(1000, 30, "#2C2538", 1);
    // a bare tree, an empty bench, a single falling leaf
    s.DeadTree(330, 1000, 1.35, "#17121F");
    s.Rect(640, 930, 300, 18, "#17121F"); s.Rect(640, 880, 300, 14, "#17121F");
    s.Rect(660, 930, 12, 70, "#17121F"); s.Rect(908, 930, 12, 70, "#17121F");
    s.Path("M 820,520 C 850,500 880,520 870,550 C 860,580 820,580 812,560 C 806,545 808,530 820,520 Z", "#C98A6A", 0.95);
    s.Path("M 812,560 L 790,585", null, 0.95, "#C98A6A", 4);
    s.Path("M 860,560 C 930,640 760,720 840,830", null, 0.35, "#E9D9E4", 3, dash: true);
    s.Dust(40, "#E9D9E4", 0, 0, W, 1000);
    s.Fog(1080, "#4A405C", 0.4);
}

// ---------------------------------------------------------------- the drawing kit

sealed class Scene
{
    private readonly Canvas _c = new() { Width = 1200, Height = 1400, ClipToBounds = true };
    private readonly Random _r;
    public Scene(int seed) => _r = new Random(seed);
    static Brush B(string hex) => new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
    static Color C(string hex, double a = 1) { var c = (Color)ColorConverter.ConvertFromString(hex); c.A = (byte)(a * 255); return c; }
    void Add(UIElement e, double blur) { if (blur > 0) e.Effect = new BlurEffect { Radius = blur, RenderingBias = RenderingBias.Quality }; _c.Children.Add(e); }

    public void Sky(string top, string bottom) =>
        _c.Children.Add(new Rectangle { Width = 1200, Height = 1400, Fill = new LinearGradientBrush(C(top), C(bottom), 90) });

    public void Glow(double x, double y, double r, string hex, double a)
    {
        var g = new RadialGradientBrush(C(hex, a), C(hex, 0));
        var e = new Ellipse { Width = r * 2, Height = r * 2, Fill = g };
        Canvas.SetLeft(e, x - r); Canvas.SetTop(e, y - r); _c.Children.Add(e);
    }

    public void Disc(double x, double y, double r, string hex, double a = 1, double blur = 0) => Ellipse(x, y, r, r, hex, a, blur);

    public void Ellipse(double x, double y, double rx, double ry, string? fill, double a = 1, double blur = 0, string? stroke = null, double strokeW = 0, double angle = 0)
    {
        var e = new Ellipse { Width = rx * 2, Height = ry * 2, Fill = fill is null ? null : B(fill), Opacity = a, Stroke = stroke is null ? null : B(stroke), StrokeThickness = strokeW };
        if (angle != 0) { e.RenderTransformOrigin = new Point(0.5, 0.5); e.RenderTransform = new RotateTransform(angle); }
        Canvas.SetLeft(e, x - rx); Canvas.SetTop(e, y - ry); Add(e, blur);
    }

    public void Ring(double x, double y, double r, double w, string hex, double a) => Ellipse(x, y, r, r, null, a, 0, hex, w);

    public void Rect(double x, double y, double w, double h, string hex, double a = 1)
    {
        var e = new Rectangle { Width = w, Height = h, Fill = B(hex), Opacity = a };
        Canvas.SetLeft(e, x); Canvas.SetTop(e, y); _c.Children.Add(e);
    }

    public void Path(string data, string? fill, double a = 1, string? stroke = null, double strokeW = 0, double blur = 0, bool dash = false)
    {
        var p = new Path { Data = Geometry.Parse(data), Fill = fill is null ? null : B(fill), Opacity = a, Stroke = stroke is null ? null : B(stroke), StrokeThickness = strokeW,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round };
        if (dash) p.StrokeDashArray = new DoubleCollection { 3, 4 };
        Add(p, blur);
    }
    public void Path(string data, string fill, double a, double blur) => Path(data, fill, a, null, 0, blur);

    public void Stars(int n, double x0, double y0, double x1, double y1, string hex)
    {
        for (int i = 0; i < n; i++)
        {
            double r = 1 + _r.NextDouble() * 2.6;
            Disc(x0 + _r.NextDouble() * (x1 - x0), y0 + _r.NextDouble() * (y1 - y0), r, hex, 0.35 + _r.NextDouble() * 0.6);
        }
    }

    public void Skyline(double baseY, double minW, double maxW, double maxH, string hex, string windows, double lit, double x0 = -20, double x1 = 1220)
    {
        double x = x0;
        while (x < x1)
        {
            double w = minW + _r.NextDouble() * (maxW - minW), h = maxH * (0.45 + _r.NextDouble() * 0.55);
            Rect(x, baseY - h, w + 1, h + 600, hex);
            for (double wy = baseY - h + 24; wy < baseY - 20; wy += 38)
                for (double wx = x + 14; wx < x + w - 20; wx += 30)
                    if (_r.NextDouble() < lit) Rect(wx, wy, 12, 18, windows, 0.85);
            x += w + _r.NextDouble() * 10;
        }
    }

    public void Hills(double y, double amp, string hex, int seed)
    {
        var sb = new System.Text.StringBuilder($"M 0,1400 L 0,{y:0} ");
        double ph = seed * 1.7;
        for (int x = 0; x <= 1200; x += 40) sb.Append($"L {x},{y - amp * Math.Sin(x / 210.0 + ph) - amp * 0.4 * Math.Sin(x / 77.0 + ph * 2):0.#} ");
        sb.Append("L 1200,1400 Z");
        Path(sb.ToString(), hex);
    }

    public void Fog(double y, string hex, double a)
    {
        var e = new Rectangle { Width = 1500, Height = 220, Fill = new LinearGradientBrush(new GradientStopCollection { new(C(hex, 0), 0), new(C(hex, a), 0.5), new(C(hex, 0), 1) }, 90) };
        Canvas.SetLeft(e, -150); Canvas.SetTop(e, y - 110); Add(e, 20);
    }

    public void Cluster(double x, double y, double spread, int n, string[] colors, double a)
    {
        for (int i = 0; i < n; i++)
        {
            double ang = _r.NextDouble() * Math.PI * 2, d = Math.Sqrt(_r.NextDouble()) * spread * 0.6, r = spread * (0.18 + _r.NextDouble() * 0.2);
            Disc(x + Math.Cos(ang) * d * 1.3, y + Math.Sin(ang) * d * 0.8, r, colors[_r.Next(colors.Length)], a);
        }
    }

    public void Petals(int n, string hex, double x0, double y0, double x1, double y1)
    {
        for (int i = 0; i < n; i++)
            Ellipse(x0 + _r.NextDouble() * (x1 - x0), y0 + _r.NextDouble() * (y1 - y0), 7 + _r.NextDouble() * 6, 4 + _r.NextDouble() * 3, hex, 0.5 + _r.NextDouble() * 0.5, 0, null, 0, _r.NextDouble() * 180);
    }

    public void Dust(int n, string hex, double x0, double y0, double x1, double y1)
    {
        for (int i = 0; i < n; i++) Disc(x0 + _r.NextDouble() * (x1 - x0), y0 + _r.NextDouble() * (y1 - y0), 1.5 + _r.NextDouble() * 3, hex, 0.2 + _r.NextDouble() * 0.4);
    }

    public void Sparkles(int n, string hex)
    {
        for (int i = 0; i < n; i++)
        {
            double x = _r.NextDouble() * 1200, y = 100 + _r.NextDouble() * 900, r = 6 + _r.NextDouble() * 12;
            Path($"M {x},{y - r} L {x + r * 0.25},{y - r * 0.25} L {x + r},{y} L {x + r * 0.25},{y + r * 0.25} L {x},{y + r} L {x - r * 0.25},{y + r * 0.25} L {x - r},{y} L {x - r * 0.25},{y - r * 0.25} Z", hex, 0.5 + _r.NextDouble() * 0.5);
        }
    }

    public void Confetti(int n, string[] colors)
    {
        for (int i = 0; i < n; i++)
        {
            var e = new Rectangle { Width = 10 + _r.NextDouble() * 10, Height = 5 + _r.NextDouble() * 6, Fill = B(colors[_r.Next(colors.Length)]), Opacity = 0.85,
                RenderTransform = new RotateTransform(_r.NextDouble() * 180) };
            Canvas.SetLeft(e, _r.NextDouble() * 1200); Canvas.SetTop(e, _r.NextDouble() * 1000); _c.Children.Add(e);
        }
    }

    public void Burst(double x, double y, double r, int rays, string hex, double a)
    {
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < rays; i++)
        {
            double a0 = i * Math.PI * 2 / rays, a1 = a0 + Math.PI / rays;
            sb.Append($"M {x},{y} L {x + Math.Cos(a0) * r:0},{y + Math.Sin(a0) * r:0} L {x + Math.Cos(a1) * r:0},{y + Math.Sin(a1) * r:0} Z ");
        }
        Path(sb.ToString(), hex, a);
    }

    public void Heart(double x, double y, double r, string hex, double a) =>
        Path($"M {x},{y + r} C {x - r * 1.6},{y - r * 0.1} {x - r * 0.7},{y - r * 1.2} {x},{y - r * 0.4} C {x + r * 0.7},{y - r * 1.2} {x + r * 1.6},{y - r * 0.1} {x},{y + r} Z", hex, a);

    public void Figure(double x, double footY, double k, string hex)
    {
        Disc(x, footY - 175 * k, 26 * k, hex);
        Path($"M {x - 38 * k},{footY - 140 * k} Q {x},{footY - 160 * k} {x + 38 * k},{footY - 140 * k} L {x + 46 * k},{footY - 20 * k} L {x - 46 * k},{footY - 20 * k} Z", hex);
        Rect(x - 24 * k, footY - 30 * k, 16 * k, 30 * k, hex); Rect(x + 8 * k, footY - 30 * k, 16 * k, 30 * k, hex);
    }

    public void DeadTree(double x, double baseY, double k, string hex)
    {
        Path($"M {x - 22 * k},{baseY} C {x - 10 * k},{baseY - 200 * k} {x - 30 * k},{baseY - 360 * k} {x},{baseY - 520 * k} C {x + 20 * k},{baseY - 360 * k} {x + 12 * k},{baseY - 200 * k} {x + 26 * k},{baseY} Z", hex);
        for (int i = 0; i < 7; i++)
        {
            double y0 = baseY - (200 + i * 50) * k, dir = i % 2 == 0 ? -1 : 1, len = (150 - i * 12) * k;
            Path($"M {x},{y0} Q {x + dir * len * 0.5},{y0 - len * 0.2} {x + dir * len},{y0 - len * 0.7}", null, 1, hex, (10 - i) * k);
            Path($"M {x + dir * len * 0.6},{y0 - len * 0.3} L {x + dir * len * 0.8},{y0 - len * 0.05}", null, 1, hex, 4 * k);
        }
    }

    public void Bats(int n, string hex, double x0, double y0, double x1, double y1)
    {
        for (int i = 0; i < n; i++)
        {
            double x = x0 + _r.NextDouble() * (x1 - x0), y = y0 + _r.NextDouble() * (y1 - y0), k = 0.6 + _r.NextDouble() * 0.8;
            Path($"M {x},{y} Q {x - 20 * k},{y - 18 * k} {x - 44 * k},{y - 6 * k} Q {x - 30 * k},{y} {x - 24 * k},{y + 10 * k} Q {x - 12 * k},{y + 2 * k} {x},{y + 8 * k} Q {x + 12 * k},{y + 2 * k} {x + 24 * k},{y + 10 * k} Q {x + 30 * k},{y} {x + 44 * k},{y - 6 * k} Q {x + 20 * k},{y - 18 * k} {x},{y} Z", hex);
        }
    }

    public void Rain(int n, string hex)
    {
        for (int i = 0; i < n; i++)
        {
            double x = _r.NextDouble() * 1300 - 50, y = _r.NextDouble() * 1300, l = 30 + _r.NextDouble() * 50;
            Path($"M {x},{y} L {x - l * 0.25},{y + l}", null, 0.2 + _r.NextDouble() * 0.35, hex, 2);
        }
    }

    public void Curtain(double x, double w, string light, string dark, bool left)
    {
        int folds = 5;
        for (int i = 0; i < folds; i++)
        {
            double fx = x + i * w / folds, fw = w / folds + 2;
            var e = new Rectangle { Width = fw, Height = 1400, Fill = new LinearGradientBrush(new GradientStopCollection { new(C(dark), 0), new(C(light), 0.5), new(C(dark), 1) }, 0) };
            Canvas.SetLeft(e, fx); _c.Children.Add(e);
        }
        Path(left ? $"M {x + w},0 L {x + w},1400 Q {x + w - 40},900 {x + w + 30},600 Q {x + w + 60},300 {x + w},0 Z" : $"M {x},0 L {x},1400 Q {x + 40},900 {x - 30},600 Q {x - 60},300 {x},0 Z", dark);
    }

    /// <summary>The shared finish: a vignette and a dark lower third (the card prints the tag name there).</summary>
    public void Finish()
    {
        var v = new Rectangle { Width = 1200, Height = 1400, Fill = new RadialGradientBrush(new GradientStopCollection { new(C("#000000", 0), 0.55), new(C("#000000", 0.45), 1) }) { RadiusX = 0.75, RadiusY = 0.7 } };
        _c.Children.Add(v);
        var bottom = new Rectangle { Width = 1200, Height = 560, Fill = new LinearGradientBrush(new GradientStopCollection { new(C("#0B0809", 0), 0), new(C("#0B0809", 0.55), 0.55), new(C("#0B0809", 0.85), 1) }, 90) };
        Canvas.SetTop(bottom, 840); _c.Children.Add(bottom);
    }

    public void Save(string file)
    {
        _c.Measure(new Size(1200, 1400)); _c.Arrange(new Rect(0, 0, 1200, 1400)); _c.UpdateLayout();
        var rtb = new RenderTargetBitmap(1200, 1400, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(_c);
        var enc = new JpegBitmapEncoder { QualityLevel = 88 };
        enc.Frames.Add(BitmapFrame.Create(rtb));
        using var fs = File.Create(file);
        enc.Save(fs);
    }
}
