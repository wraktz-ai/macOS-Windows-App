using System.Collections.Concurrent;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;

namespace LiquidShell;

/// <summary>
/// Turns Windows icons into a matching set of rounded tiles. Each icon is studied first: solid squares and circles
/// fill the whole tile, everything else sits on a plate. Results are cached bitmaps, so the dock animates pictures, not vectors.
/// </summary>
public static class IconArt
{
    static readonly ConcurrentDictionary<string, Task<ImageSource?>> Cache = new(StringComparer.OrdinalIgnoreCase);
    static readonly StaWorker Worker = new("Icon art");

    /// <param name="source">A file, a shell:AppsFolder id, a picture, or sys:apps, files, downloads, trash, trash.full, settings.</param>
    public static Task<ImageSource?> Get(string source, int px, IconStyle? style = null)
    {
        var s = Settings.Current; var st = style ?? s.DockIcons; bool dark = Theme.IsDark; var accent = Theme.Accent;
        px = Math.Clamp(px, 16, 512);
        var key = $"{source}|{px}|{st}|{(st == IconStyle.Tinted ? accent.ToString() : "")}";
        return Cache.GetOrAdd(key, _ => Build(source, px, st, accent));
    }
    public static void Forget() => Cache.Clear();

    static async Task<ImageSource?> Build(string source, int px, IconStyle style, Color accent)
    {
        BitmapSource? raw = null;
        if (!source.StartsWith("sys:"))
        {
            raw = IsPicture(source) ? null : await Apps.Icon(source, 256) as BitmapSource;
            // Old apps have only a small icon, which Windows centres in a large empty frame. Ask for the small one instead.
            if (raw != null && Sparse(raw) && await Apps.Icon(source, 48) is BitmapSource small) raw = small;
            if (raw == null && !IsPicture(source)) return null;
        }
        try { return await Worker.Run(() => Compose(source, raw ?? (source.StartsWith("sys:") ? BuiltIn(source) : Picture(source)), px, style, accent)); }
        catch (Exception e) { Log.Write($"Icon {source}: {e.Message}"); return raw; }
    }

    static bool Sparse(BitmapSource b)
    {
        int w = b.PixelWidth, h = b.PixelHeight; if (w < 128 || b.Format.BitsPerPixel != 32) return false;
        var p = new int[w * h]; b.CopyPixels(p, w * 4, 0); int n = 0; foreach (var v in p) if ((v >> 24 & 255) > 60) n++;
        return n < w * h * 0.09;
    }

    static bool IsPicture(string f) => Path.GetExtension(f).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".bmp" or ".webp" or ".gif" or ".ico";
    static BitmapSource Picture(string f)
    {
        var d = BitmapDecoder.Create(new Uri(f), BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
        var b = d.Frames.MaxBy(x => x.PixelWidth)!; if (b.CanFreeze) b.Freeze(); return b;
    }

    // ---------------------------------------------------------------- studying an icon
    sealed class Study
    {
        public BitmapSource Img = null!; public byte[] Px = []; public int W, H;
        public bool Fills, Round, Even; public Color Top, Bottom; public double Lum;
    }

    static Study Look(BitmapSource src)
    {
        var b = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
        int w = b.PixelWidth, h = b.PixelHeight; var p = new byte[w * h * 4]; b.CopyPixels(p, w * 4, 0);
        int x0 = w, y0 = h, x1 = -1, y1 = -1;
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) if (p[(y * w + x) * 4 + 3] > 40) { if (x < x0) x0 = x; if (x > x1) x1 = x; if (y < y0) y0 = y; if (y > y1) y1 = y; }
        if (x1 < x0) { x0 = y0 = 0; x1 = w - 1; y1 = h - 1; }
        int bw = x1 - x0 + 1, bh = y1 - y0 + 1;
        var s = new Study { W = bw, H = bh, Px = new byte[bw * bh * 4] };
        long solid = 0; double lum = 0, sum = 0;
        for (int y = 0; y < bh; y++)
        {
            Array.Copy(p, ((y + y0) * w + x0) * 4, s.Px, y * bw * 4, bw * 4);
            for (int x = 0; x < bw; x++) { int i = (y * bw + x) * 4; double a = s.Px[i + 3] / 255.0; if (a > 0.7) solid++; lum += a * Lum(s.Px, i); sum += a; }
        }
        s.Lum = sum > 0 ? lum / sum : 0.5;
        s.Img = BitmapSource.Create(bw, bh, 96, 96, PixelFormats.Bgra32, null, s.Px, bw * 4);

        // Walk in from outside at many angles to find the outline and the colour just inside it.
        double cx = bw / 2.0, cy = bh / 2.0, max = Math.Sqrt(cx * cx + cy * cy), cover = solid / (double)(bw * bh), aspect = bw / (double)bh;
        var radii = new List<double>(); var tone = new List<(double Y, Color C)>();
        for (int k = 0; k < 56; k++)
        {
            double a = k * Math.PI * 2 / 56, dx = Math.Cos(a), dy = Math.Sin(a);
            for (double r = max; r > 2; r -= 0.75)
            {
                int x = (int)(cx + dx * r), y = (int)(cy + dy * r);
                if (x < 0 || y < 0 || x >= bw || y >= bh || s.Px[(y * bw + x) * 4 + 3] < 200) continue;
                radii.Add(r); double q = r - Math.Max(3, max * 0.05); x = (int)(cx + dx * q); y = (int)(cy + dy * q);
                int i = (Math.Clamp(y, 0, bh - 1) * bw + Math.Clamp(x, 0, bw - 1)) * 4;
                tone.Add((y / (double)bh, Color.FromRgb(s.Px[i + 2], s.Px[i + 1], s.Px[i]))); break;
            }
        }
        if (radii.Count < 40) return s;
        double mean = radii.Average(), dev = Math.Sqrt(radii.Average(r => (r - mean) * (r - mean))) / mean;
        bool even = aspect is > 0.9 and < 1.11;
        s.Round = even && dev < 0.035 && cover is > 0.7 and < 0.86;
        s.Fills = s.Round || (even && cover > 0.87);
        var top = tone.Where(t => t.Y < 0.35).Select(t => t.C).ToList(); var bot = tone.Where(t => t.Y > 0.65).Select(t => t.C).ToList();
        if (top.Count == 0 || bot.Count == 0) return s;
        s.Top = Mean(top); s.Bottom = Mean(bot);
        // "Even" means the outline is one colour or a clean vertical gradient, so a tile can continue it.
        s.Even = tone.Average(t => Far(t.C, Mix(s.Top, s.Bottom, Math.Clamp((t.Y - 0.12) / 0.76, 0, 1)))) < 30;
        return s;
    }
    static double Lum(byte[] p, int i) => (p[i + 2] * 0.2126 + p[i + 1] * 0.7152 + p[i] * 0.0722) / 255;
    static double Lum(Color c) => (c.R * 0.2126 + c.G * 0.7152 + c.B * 0.0722) / 255;
    static Color Mean(List<Color> l) => Color.FromRgb((byte)l.Average(c => c.R), (byte)l.Average(c => c.G), (byte)l.Average(c => c.B));
    static Color Mix(Color a, Color b, double t) => Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
    static double Far(Color a, Color b) { double r = a.R - b.R, g = a.G - b.G, c = a.B - b.B; return Math.Sqrt(r * r + g * g + c * c); }

    /// <summary>Keeps only the drawing inside an icon, as one flat colour or in its own colours.</summary>
    static BitmapSource Glyph(Study s, Color? paint)
    {
        var o = new byte[s.Px.Length]; bool cut = s.Fills && s.Even;
        // Filled icons with a busier background, such as Steam: lift out the logo by its brightness if that isolates something sensible.
        bool light = false, dark = false;
        if (s.Fills && !s.Even && paint != null)
        {
            int hi = 0, lo = 0, all = 0; for (int i = 0; i < s.Px.Length; i += 4) if (s.Px[i + 3] > 128) { all++; double l = Lum(s.Px, i); if (l > 0.72) hi++; else if (l < 0.24) lo++; }
            double a = hi / (double)Math.Max(1, all), b = lo / (double)Math.Max(1, all); light = a is > 0.04 and < 0.5; dark = !light && b is > 0.04 and < 0.4;
        }
        for (int y = 0; y < s.H; y++)
        {
            var bg = Mix(s.Top, s.Bottom, Math.Clamp(((double)y / s.H - 0.12) / 0.76, 0, 1));
            for (int x = 0; x < s.W; x++)
            {
                int i = (y * s.W + x) * 4; double a = s.Px[i + 3] / 255.0;
                var c = Color.FromRgb(s.Px[i + 2], s.Px[i + 1], s.Px[i]);
                double nx = (x - s.W / 2.0) / (s.W / 2.0), ny = (y - s.H / 2.0) / (s.H / 2.0);
                double m = light ? Math.Clamp((Lum(c) - 0.55) / 0.25, 0, 1) : dark ? Math.Clamp((0.42 - Lum(c)) / 0.2, 0, 1) : cut ? Math.Clamp((Far(c, bg) - 66) / 84, 0, 1) : paint == null ? 1 : 0.38 + 0.62 * Lum(c);
                if (cut && (s.Round ? nx * nx + ny * ny > 0.86 : Math.Max(Math.Abs(nx), Math.Abs(ny)) > 0.93)) m = 0;     // drop the outline itself
                var q = paint ?? (cut && Lum(c) > 0.82 ? Lift(bg) : cut && Lum(c) < 0.12 ? Lift(bg) : c);
                o[i] = q.B; o[i + 1] = q.G; o[i + 2] = q.R; o[i + 3] = (byte)(255 * a * m);
            }
        }
        return BitmapSource.Create(s.W, s.H, 96, 96, PixelFormats.Bgra32, null, o, s.W * 4);
    }
    /// <summary>A round icon without its own edge, so it melts into a tile of the same colour.</summary>
    static BitmapSource Rimless(Study s)
    {
        var o = (byte[])s.Px.Clone();
        for (int y = 0; y < s.H; y++)
        {
            var bg = Mix(s.Top, s.Bottom, Math.Clamp(((double)y / s.H - 0.12) / 0.76, 0, 1));
            for (int x = 0; x < s.W; x++)
            {
                double nx = (x - s.W / 2.0) / (s.W / 2.0), ny = (y - s.H / 2.0) / (s.H / 2.0), r = Math.Sqrt(nx * nx + ny * ny); if (r < 0.8) continue;
                int i = (y * s.W + x) * 4; if (r > 0.985 || Far(Color.FromRgb(o[i + 2], o[i + 1], o[i]), bg) < 80) o[i + 3] = (byte)(o[i + 3] * Math.Clamp((0.95 - r) / 0.15, 0, 1));
            }
        }
        return BitmapSource.Create(s.W, s.H, 96, 96, PixelFormats.Bgra32, null, o, s.W * 4);
    }
    static Color Lift(Color c) { double m = Math.Max(c.R, Math.Max(c.G, c.B)); if (m < 40) return Colors.White; double k = Math.Min(1.7, 245 / m); return Color.FromRgb((byte)Math.Min(255, c.R * k), (byte)Math.Min(255, c.G * k), (byte)Math.Min(255, c.B * k)); }

    // ---------------------------------------------------------------- drawing, on a 100 unit square
    static readonly Rect Plate = new(5, 4.4, 90, 90);
    public static Geometry Squircle(Rect r, double n = 5)
    {
        var g = new StreamGeometry(); const int N = 180;
        using (var c = g.Open())
            for (int i = 0; i <= N; i++)
            {
                double t = i * Math.PI * 2 / N, x = Math.Cos(t), y = Math.Sin(t);
                var p = new Point(r.X + r.Width / 2 * (1 + Math.Sign(x) * Math.Pow(Math.Abs(x), 2 / n)), r.Y + r.Height / 2 * (1 + Math.Sign(y) * Math.Pow(Math.Abs(y), 2 / n)));
                if (i == 0) c.BeginFigure(p, true, true); else c.LineTo(p, true, true);
            }
        g.Freeze(); return g;
    }
    static LinearGradientBrush Down(Color a, Color b) => new(a, b, 90);
    static Color A(byte a, Color c) => Color.FromArgb(a, c.R, c.G, c.B);
    static Color Hex(string s) => (Color)ColorConverter.ConvertFromString(s);

    static BitmapSource Compose(string source, BitmapSource raw, int px, IconStyle style, Color accent)
    {
        bool free = source is "sys:downloads" or "sys:trash" or "sys:trash.full";
        var s = Look(raw); var tile = Squircle(Plate);
        var root = new ContainerVisual(); var under = new DrawingVisual(); var over = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(over, BitmapScalingMode.HighQuality); RenderOptions.SetBitmapScalingMode(under, BitmapScalingMode.HighQuality);
        Rect Fit(double part) { double k = 90 * part / Math.Max(s.W, s.H), w = s.W * k, h = s.H * k; return new Rect(50 - w / 2, 49.4 - h / 2, w, h); }
        void Shade(DrawingVisual v, double blur, double y, double a) => v.Effect = new DropShadowEffect { BlurRadius = px * blur, ShadowDepth = px * y, Direction = 270, Opacity = a, Color = Colors.Black };

        using (var u = under.RenderOpen())
        using (var o = over.RenderOpen())
        {
            if (style == IconStyle.Original || (free && style is (IconStyle.Auto or IconStyle.Light or IconStyle.Dark)))
            {
                double k = 94.0 / Math.Max(s.W, s.H); o.DrawImage(s.Img, new Rect(50 - s.W * k / 2, 50 - s.H * k / 2, s.W * k, s.H * k));
                if (free) Shade(over, 0.05, 0.012, 0.28);
            }
            else
            {
                Brush plate; ImageSource pic = s.Img; Rect at; bool fills = s.Fills && !source.StartsWith("sys:");
                switch (style)
                {
                    case IconStyle.Clear: plate = Down(Color.FromArgb(76, 255, 255, 255), Color.FromArgb(40, 255, 255, 255)); pic = Glyph(s, Colors.White); at = Fit(fills ? 1 : 0.66); break;
                    case IconStyle.Tinted: plate = Down(Color.FromRgb(46, 47, 54), Color.FromRgb(20, 20, 24)); pic = Glyph(s, Lift(accent)); at = Fit(fills ? 1 : 0.66); break;
                    case IconStyle.Dark: plate = Down(Color.FromRgb(58, 59, 66), Color.FromRgb(24, 24, 28)); pic = fills && s.Even ? Glyph(s, null) : s.Img; at = Fit(fills ? 1 : 0.66); break;
                    default:
                        if (fills && s.Even) { plate = Down(s.Top, s.Bottom); if (s.Round) pic = Rimless(s); at = Fit(s.Round ? 1 : 1.02); }
                        else if (fills) { plate = Down(s.Top, s.Bottom); at = Fit(1.06); }
                        else { plate = s.Lum > 0.8 && style == IconStyle.Auto ? Down(Color.FromRgb(66, 68, 78), Color.FromRgb(30, 31, 37)) : Down(Colors.White, Color.FromRgb(228, 231, 238)); at = Fit(0.68); }
                        break;
                }
                u.DrawGeometry(plate, null, tile);
                if (style != IconStyle.Clear) Shade(under, 0.07, 0.016, 0.34);
                o.PushClip(tile);
                o.DrawImage(pic, at);
                o.DrawRectangle(new LinearGradientBrush(Color.FromArgb(style == IconStyle.Clear ? (byte)40 : (byte)30, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90) { EndPoint = new Point(0, 0.55) }, null, Plate);
                o.Pop();
                // Bright rim at the top left and bottom right, like light on polished glass.
                var rim = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
                byte hi = style == IconStyle.Clear ? (byte)190 : (byte)120;
                rim.GradientStops.Add(new GradientStop(Color.FromArgb(hi, 255, 255, 255), 0)); rim.GradientStops.Add(new GradientStop(Color.FromArgb(18, 255, 255, 255), 0.42));
                rim.GradientStops.Add(new GradientStop(Color.FromArgb(14, 255, 255, 255), 0.62)); rim.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(hi * 0.7), 255, 255, 255), 1));
                o.DrawGeometry(null, new Pen(rim, 1.3), Squircle(Rect.Inflate(Plate, -0.6, -0.6)));
            }
        }
        root.Children.Add(under); root.Children.Add(over);
        root.Transform = new ScaleTransform(px / 100.0, px / 100.0);
        var host = new ContainerVisual(); host.Children.Add(root);
        var r = new RenderTargetBitmap(px, px, 96, 96, PixelFormats.Pbgra32); r.Render(host); r.Freeze();
        return r;
    }

    // ---------------------------------------------------------------- original artwork for the built-in items
    static BitmapSource BuiltIn(string id)
    {
        var v = new DrawingVisual();
        using (var d = v.RenderOpen())
            switch (id)
            {
                case "sys:apps":
                    string[] c = ["#FF5F57", "#FF9F0A", "#FFCC02", "#34C759", "#5AC8FA", "#0A84FF", "#5E5CE6", "#BF5AF2", "#FF2D55"];
                    for (int i = 0; i < 9; i++) { var q = Hex(c[i]); d.DrawGeometry(Down(Mix(q, Colors.White, 0.22), q), null, Squircle(new Rect(4 + i % 3 * 33, 4 + i / 3 * 33, 26, 26), 4.4)); }
                    break;
                case "sys:files": Folder(d, null); break;
                case "sys:downloads": Folder(d, "M50,46 V69 M40.5,60 L50,69.5 L59.5,60"); break;
                case "sys:settings":
                    var f = new FormattedText("\uE713", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(Ui.Icons, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), 96, new SolidColorBrush(Color.FromRgb(98, 102, 112)), 1);
                    d.DrawText(f, new Point(50 - f.Width / 2, 50 - f.Height / 2)); break;
                default: Bin(d, id.EndsWith("full")); break;
            }
        var r = new RenderTargetBitmap(256, 256, 245.76, 245.76, PixelFormats.Pbgra32); r.Render(v); r.Freeze();   // 100 units across 256 pixels
        return r;
    }

    static void Folder(DrawingContext d, string? mark)
    {
        d.DrawGeometry(Down(Hex("#3FA6F2"), Hex("#2B8FE6")), null, Geometry.Parse("M6,24 A7,7 0 0 1 13,17 H35 C38,17 40,18 42,20.5 L45.5,24.5 H87 A7,7 0 0 1 94,31.5 V60 H6 Z"));
        d.DrawRectangle(Down(Color.FromArgb(230, 255, 255, 255), Color.FromArgb(150, 255, 255, 255)), null, new Rect(12, 29, 76, 14));
        var front = new RectangleGeometry(new Rect(4, 34, 92, 52), 8, 8);
        d.DrawGeometry(Down(Hex("#86D3FF"), Hex("#3BA5F6")), null, front);
        d.DrawGeometry(null, new Pen(Down(Color.FromArgb(170, 255, 255, 255), Color.FromArgb(0, 255, 255, 255)), 1.2), new RectangleGeometry(new Rect(4.6, 34.6, 90.8, 50.8), 7.6, 7.6));
        if (mark != null) d.DrawGeometry(null, new Pen(new SolidColorBrush(Hex("#1F78CC")), 5.2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, Geometry.Parse(mark));
    }

    static void Bin(DrawingContext d, bool full)
    {
        var glass = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
        foreach (var (a, t) in new[] { ((byte)215, 0.0), ((byte)130, 0.22), ((byte)105, 0.55), ((byte)175, 0.86), ((byte)225, 1.0) }) glass.GradientStops.Add(new GradientStop(Color.FromArgb(a, 236, 240, 247), t));
        d.DrawEllipse(new SolidColorBrush(Color.FromArgb(190, 120, 128, 142)), null, new Point(50, 20), 32, 7);
        if (full)
        {
            Brush w = Down(Colors.White, Color.FromRgb(214, 219, 228)); var edge = new Pen(new SolidColorBrush(Color.FromArgb(120, 150, 158, 172)), 0.7);
            d.DrawGeometry(w, edge, Geometry.Parse("M25,22 L30,8 L39,4 L47,10 L50,22 Z")); d.DrawGeometry(w, edge, Geometry.Parse("M44,22 L49,7 L60,2 L69,9 L74,22 Z")); d.DrawGeometry(w, edge, Geometry.Parse("M36,23 L41,13 L52,11 L61,15 L64,24 Z"));
        }
        d.DrawGeometry(glass, null, Geometry.Parse("M18,20 A32,7 0 0 0 82,20 L74.6,88 C74,94 70,97 63,97 H37 C30,97 26,94 25.4,88 Z"));
        var rib = new Pen(new SolidColorBrush(Color.FromArgb(70, 110, 118, 134)), 1.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        for (int i = -3; i <= 3; i++) d.DrawLine(rib, new Point(50 + i * 8.2, 34 - Math.Abs(i) * 0.9), new Point(50 + i * 6.4, 88));
        d.DrawEllipse(null, new Pen(Down(Color.FromArgb(250, 255, 255, 255), Color.FromArgb(200, 205, 211, 222)), 2.6), new Point(50, 20), 32, 7);
    }
}

/// <summary>A background thread for work that needs a single-threaded apartment: shell COM objects and WPF drawing.</summary>
public sealed class StaWorker
{
    readonly BlockingCollection<Action> _work = [];
    public StaWorker(string name)
    {
        var t = new Thread(() => { foreach (var a in _work.GetConsumingEnumerable()) a(); }) { IsBackground = true, Name = name, Priority = ThreadPriority.BelowNormal };
        t.SetApartmentState(ApartmentState.STA); t.Start();
    }
    public Task<T> Run<T>(Func<T> f)
    {
        var t = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _work.Add(() => { try { t.SetResult(f()); } catch (Exception e) { t.SetException(e); } });
        return t.Task;
    }
}
