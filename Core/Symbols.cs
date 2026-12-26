namespace LiquidShell;

/// <summary>
/// One icon. Text is either a character from the Windows icon font or the name of a vector symbol below,
/// drawn on a 24 unit grid with the weight and roundness of the iPhone and Mac interface.
/// </summary>
public sealed class Symbol : FrameworkElement
{
    const FrameworkPropertyMetadataOptions Draw = FrameworkPropertyMetadataOptions.AffectsRender;
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(string), typeof(Symbol), new FrameworkPropertyMetadata("", Draw));
    public static readonly DependencyProperty FontSizeProperty = DependencyProperty.Register(nameof(FontSize), typeof(double), typeof(Symbol), new FrameworkPropertyMetadata(16.0, Draw | FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static readonly DependencyProperty ForegroundProperty = DependencyProperty.Register(nameof(Foreground), typeof(Brush), typeof(Symbol), new FrameworkPropertyMetadata(Brushes.White, Draw));
    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public double FontSize { get => (double)GetValue(FontSizeProperty); set => SetValue(FontSizeProperty, value); }
    public Brush Foreground { get => (Brush)GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }

    readonly ScaleTransform _s = new(1, 1);
    readonly TranslateTransform _t = new();
    readonly Spring _pop = new(1, 420, 22), _nudge = new(0, 420, 18);
    string? _goal;

    public Symbol()
    {
        HorizontalAlignment = HorizontalAlignment.Center; VerticalAlignment = VerticalAlignment.Center;
        RenderTransformOrigin = new Point(0.5, 0.5);
        RenderTransform = new TransformGroup { Children = { _s, _t } };
    }

    /// <summary>Change the icon the way iOS does: the old one shrinks away and the new one springs in.</summary>
    public void Swap(string to)
    {
        if (to == (_goal ?? Text)) return;
        _goal = to;
        if (!IsVisible || Motion.Reduced) { Text = to; _s.ScaleX = _s.ScaleY = 1; return; }
        double v = 1; bool back = false;
        Ticker.Run(_s, dt =>
        {
            bool more = true;
            if (!back) { v -= dt / 0.07; if (v <= 0) { Text = _goal; back = true; _pop.Value = 0.4; _pop.Velocity = 0; _pop.Target = 1; } _s.ScaleX = _s.ScaleY = 0.4 + 0.6 * Math.Max(v, 0); }
            else { more = _pop.Step(dt); _s.ScaleX = _s.ScaleY = _pop.Value; }
            Smear.Scaled(this, _s.ScaleX, dt);
            return more;
        });
    }
    /// <summary>A short kick sideways, for skip buttons.</summary>
    public void Nudge(double dx) { if (Motion.Reduced) return; _nudge.Velocity = dx * 46; Ticker.Run(_nudge, dt => { bool m = _nudge.Step(dt); _t.X = _nudge.Value; Smear.Push(this, new(_nudge.Velocity, 0)); return m; }); }

    protected override Size MeasureOverride(Size a) => new(FontSize, FontSize);
    static readonly Typeface Face = new(Ui.Icons, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (Text.Length > 1 && Symbols.Get(Text) is { } g)
        {
            double k = FontSize * 1.14 / 24;
            dc.PushTransform(new MatrixTransform(k, 0, 0, k, w / 2 - 12 * k, h / 2 - 12 * k));
            dc.DrawGeometry(Foreground, null, g); dc.Pop();
        }
        else if (Text.Length > 0)
        {
            var t = new FormattedText(Text, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, FontSize, Foreground, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            dc.DrawText(t, new Point((w - t.Width) / 2, (h - t.Height) / 2));
        }
    }
}

public static class Symbols
{
    static readonly Dictionary<string, Geometry?> Cache = [];
    public static Geometry? Get(string name)
    {
        if (Cache.TryGetValue(name, out var g)) return g;
        try { g = Make(name); g?.Freeze(); } catch (Exception e) { Log.Write($"Symbol {name}: {e.Message}"); g = null; }
        return Cache[name] = g;
    }

    // ---- building blocks
    static Geometry P(string d) => Geometry.Parse(d);
    static Geometry Line(string d, double w, bool flat = false)
    {
        var cap = flat ? PenLineCap.Flat : PenLineCap.Round;
        return P(d).GetWidenedPathGeometry(new Pen(Brushes.Black, w) { StartLineCap = cap, EndLineCap = cap, LineJoin = PenLineJoin.Round }, 0.01, ToleranceType.Absolute).GetOutlinedPathGeometry();
    }
    static Geometry Soft(string d, double w) => Add(P(d), Line(d, w));                 // filled shape with rounded corners
    static Geometry Rect(double x, double y, double w, double h, double r) => new RectangleGeometry(new Rect(x, y, w, h), r, r);
    static Geometry Dot(double x, double y, double r) => new EllipseGeometry(new Point(x, y), r, r);
    static Geometry Ring(double x, double y, double r, double w) => Cut(Dot(x, y, r), Dot(x, y, r - w));
    static Geometry Add(params Geometry[] g) => g.Aggregate((a, b) => Geometry.Combine(a, b, GeometryCombineMode.Union, null, 0.01, ToleranceType.Absolute));
    static Geometry Cut(Geometry a, params Geometry[] b) => b.Aggregate(a, (x, y) => Geometry.Combine(x, y, GeometryCombineMode.Exclude, null, 0.01, ToleranceType.Absolute));
    static Geometry Slash(Geometry g) => Add(Cut(g, Line("M4.4,3.2 L21.4,20.8", 2.6)), Line("M3.4,3.4 L20.6,21", 1.8));
    static Geometry Turn(Geometry g, double deg) { var c = g.Clone(); c.Transform = new RotateTransform(deg, 12, 12); return c.GetFlattenedPathGeometry(0.01, ToleranceType.Absolute); }
    static Geometry Flip(Geometry g) { var c = g.Clone(); c.Transform = new ScaleTransform(-1, 1, 12, 12); return c.GetFlattenedPathGeometry(0.01, ToleranceType.Absolute); }
    // Arc measured in degrees clockwise from straight up.
    static Geometry Arc(double x, double y, double r, double from, double to, double w, bool flat = false)
    {
        Point At(double a) => new(x + r * Math.Sin(a * Math.PI / 180), y - r * Math.Cos(a * Math.PI / 180));
        var f = new PathFigure(At(from), [new ArcSegment(At(to), new Size(r, r), 0, to - from > 180, SweepDirection.Clockwise, true)], false);
        var cap = flat ? PenLineCap.Flat : PenLineCap.Round;
        return new PathGeometry([f]).GetWidenedPathGeometry(new Pen(Brushes.Black, w) { StartLineCap = cap, EndLineCap = cap }, 0.01, ToleranceType.Absolute);
    }

    // The handset outline is the "call" icon from Google's Material Icons (Apache License 2.0).
    const string Handset = "M6.62,10.79 C8.06,13.62 10.38,15.94 13.21,17.38 L15.41,15.18 C15.68,14.91 16.08,14.82 16.43,14.94 C17.55,15.31 18.76,15.51 20,15.51 C20.55,15.51 21,15.96 21,16.51 L21,20 C21,20.55 20.55,21 20,21 C10.61,21 3,13.39 3,4 C3,3.45 3.45,3 4,3 L7.5,3 C8.05,3 8.5,3.45 8.5,4 C8.5,5.25 8.7,6.45 9.07,7.57 C9.18,7.92 9.1,8.31 8.82,8.59 Z";
    static Geometry Horn => Soft("M3.4,9.8 H6.3 L10.6,6.3 V17.7 L6.3,14.2 H3.4 Z", 1.8);
    static Geometry Mic => Add(Rect(8.9, 2.2, 6.2, 11.8, 3.1), Line("M5.5,10.6 V11.4 A6.5,6.5 0 0 0 18.5,11.4 V10.6", 1.8), Line("M12,18 V21.2 M8.8,21.2 H15.2", 1.8));
    static Geometry Wifi => Add(Arc(12, 20, 13.6, -44, 44, 2.7, true), Arc(12, 20, 8.9, -44, 44, 2.7, true), Cut(Dot(12, 20, 5.6), P("M12,20 L2,10.2 V30 H22 V10.2 Z")));

    static Geometry? Make(string n) => n switch
    {
        "play" => Soft("M8.4,5.7 L18.4,12 L8.4,18.3 Z", 2.6),
        "pause" => Add(Rect(6.2, 4.6, 4.1, 14.8, 1.3), Rect(13.7, 4.6, 4.1, 14.8, 1.3)),
        "next" => Add(Soft("M3.6,7.4 L10.4,12 L3.6,16.6 Z", 2), Soft("M13,7.4 L19.8,12 L13,16.6 Z", 2)),
        "prev" => Flip(Get("next")!),
        "shuffle" => Add(Line("M3.2,7.6 H5.8 C10.2,7.6 11.6,16.4 16,16.4 H20", 1.9), Line("M3.2,16.4 H5.8 C7.6,16.4 8.8,15 9.8,13.4 M12.4,9.6 C13.3,8.4 14.4,7.6 16,7.6 H20", 1.9), Line("M17.8,4.8 L20.6,7.6 L17.8,10.4 M17.8,13.6 L20.6,16.4 L17.8,19.2", 1.9)),
        "repeat" => Add(Line("M4,12 V10.6 A3.6,3.6 0 0 1 7.6,7 H19.2 M16.4,4.2 L19.4,7 L16.4,9.8", 1.9), Line("M20,12 V13.4 A3.6,3.6 0 0 1 16.4,17 H4.8 M7.6,14.2 L4.6,17 L7.6,19.8", 1.9)),
        "repeat1" => Add(Get("repeat")!, Line("M10.9,10.7 L12.5,9.7 V14.3", 1.6)),
        "phone" => P(Handset), "phone.down" => Turn(P(Handset), 135),
        "mic" => Mic, "mic.slash" => Slash(Mic),
        "headphones" => Add(Line("M4.2,15 V12.6 A7.8,7.8 0 0 1 19.8,12.6 V15", 2), Rect(3.2, 13.4, 4.6, 7.2, 2), Rect(16.2, 13.4, 4.6, 7.2, 2)),
        "headphones.slash" => Slash(Get("headphones")!),
        "speaker" => Horn, "speaker.slash" => Slash(Add(Horn, Arc(9.6, 12, 5.6, 52, 128, 1.9))),
        "speaker.1" => Add(Horn, Arc(9.6, 12, 5.2, 50, 130, 1.9)),
        "speaker.2" => Add(Get("speaker.1")!, Arc(9.6, 12, 8.7, 50, 130, 1.9)),
        "speaker.3" => Add(Get("speaker.2")!, Arc(9.6, 12, 12.2, 50, 130, 1.9)),
        "wifi" => Wifi, "wifi.slash" => Slash(Wifi),
        "ethernet" => Add(Cut(Rect(3, 3.6, 18, 12.6, 2.4), Rect(4.9, 5.5, 14.2, 8.8, 0.9)), Line("M12,16 V19.6 M7.6,19.8 H16.4", 1.9)),
        "switches" => Add(Cut(Rect(2.6, 3.4, 18.8, 7.8, 3.9), Dot(17.4, 7.3, 2.3)), Cut(Rect(2.6, 12.8, 18.8, 7.8, 3.9), Rect(4.2, 14.4, 15.6, 4.6, 2.3)), Dot(6.7, 16.7, 2.5)),
        "search" => Add(Ring(10.3, 10.3, 7.2, 1.95), Line("M15.6,15.6 L20.6,20.6", 2.3)),
        "sun" => Add([Dot(12, 12, 4.4), .. Enumerable.Range(0, 8).Select(i => { double a = i * Math.PI / 4, c = Math.Cos(a), s = Math.Sin(a); return Line(FormattableString.Invariant($"M{12 + 7.4 * c:0.###},{12 + 7.4 * s:0.###} L{12 + 9.4 * c:0.###},{12 + 9.4 * s:0.###}"), 2); })]),
        "moon" => Cut(Dot(11.4, 12.6, 8.9), Dot(16.8, 8, 7.6)),
        "contrast" => Add(Ring(12, 12, 9.2, 1.9), Cut(Dot(12, 12, 8), Rect(0, 0, 12, 24, 0))),
        "bluetooth" => Line("M6.8,7.7 L17,16.2 L12,20.8 V3.2 L17,7.8 L6.8,16.3", 1.8),
        "timer" => Add(Ring(12, 13.3, 8.3, 1.9), Line("M12,13.3 V8.9", 1.9), Dot(12, 13.3, 1.5), Line("M9.7,2.5 H14.3", 1.9), Line("M18.7,6.1 L19.9,7.3", 1.9)),
        "camera" => Add(Cut(Add(Rect(2.2, 6.4, 19.6, 13.6, 3.2), Soft("M8.7,7 L9.8,5 H14.2 L15.3,7 Z", 1.4)), Dot(12, 13, 4.7)), Dot(12, 13, 3)),
        "calculator" => Cut(Rect(5, 2.4, 14, 19.2, 3), [Rect(7.4, 4.9, 9.2, 3.7, 1), .. Enumerable.Range(0, 9).Select(i => Dot(8.6 + i % 3 * 3.4, 11.7 + i / 3 * 3.2, 1.05))]),
        "lock" => Add(Rect(5.2, 10.3, 13.6, 10.9, 2.7), Line("M8.1,10.6 V7.4 A3.9,3.9 0 0 1 15.9,7.4 V10.6", 2)),
        "lock.open" => Add(Rect(5.2, 10.3, 13.6, 10.9, 2.7), Line("M8.1,10.6 V5.8 A3.9,3.9 0 0 1 15.9,5.8 V6.8", 2)),
        "power" => Add(Arc(12, 12.6, 8, 38, 322, 2), Line("M12,3 V11.4", 2)),
        "plus" => Line("M12,4.6 V19.4 M4.6,12 H19.4", 2.2), "minus" => Line("M5.4,12 H18.6", 2.4),
        "xmark" => Line("M6,6 L18,18 M18,6 L6,18", 2.3), "check" => Line("M5,12.8 L9.8,17.4 L19,6.8", 2.4),
        "left" => Line("M14.8,4.8 L7.8,12 L14.8,19.2", 2.4), "right" => Line("M9.2,4.8 L16.2,12 L9.2,19.2", 2.4),
        "up" => Line("M4.8,15 L12,8 L19.2,15", 2.4), "down" => Line("M4.8,9 L12,16 L19.2,9", 2.4),
        "grid" => Add(Rect(3.2, 3.2, 7.8, 7.8, 2.3), Rect(13, 3.2, 7.8, 7.8, 2.3), Rect(3.2, 13, 7.8, 7.8, 2.3), Rect(13, 13, 7.8, 7.8, 2.3)),
        "note" => Add(Line("M9,17.4 V5.8 L18.6,3.8 V15.4", 1.9), Soft("M9,7 L18.6,5 V7 L9,9 Z", 0.6), Dot(6.7, 17.7, 2.9), Dot(16.3, 15.7, 2.9)),
        "tray" => Add(Cut(Rect(2.6, 5, 18.8, 14, 3.4), Rect(4.4, 6.8, 15.2, 6.2, 1.2))),
        "folder" => Add(Soft("M3.6,7 V17.4 A1.6,1.6 0 0 0 5.2,19 H18.8 A1.6,1.6 0 0 0 20.4,17.4 V9 A1.6,1.6 0 0 0 18.8,7.4 H11.6 L9.6,5.2 H5.2 A1.6,1.6 0 0 0 3.6,6.8 Z", 1)),
        "chart" => Add(Rect(3.4, 12, 4.4, 8.4, 1.4), Rect(9.8, 7.4, 4.4, 13, 1.4), Rect(16.2, 3.4, 4.4, 17, 1.4)),
        "bubble" => Cut(Add(Dot(12, 11.2, 8.9), Soft("M5.4,15.4 L4.6,20 L9.6,18.4 Z", 1)), Dot(8, 11.2, 1.25), Dot(12, 11.2, 1.25), Dot(16, 11.2, 1.25)),
        "bell" => Add(Soft("M12,4 C8.2,4 6.6,6.8 6.6,10 C6.6,13.6 5.4,15 4.6,16.4 H19.4 C18.6,15 17.4,13.6 17.4,10 C17.4,6.8 15.8,4 12,4 Z", 1.2), Cut(Dot(12, 18.4, 2.7), Rect(6, 14, 12, 4.4, 0)), Dot(12, 3.4, 1.4)),
        "spark" => P("M12,2 C13.1,8.2 15.8,10.9 22,12 C15.8,13.1 13.1,15.8 12,22 C10.9,15.8 8.2,13.1 2,12 C8.2,10.9 10.9,8.2 12,2 Z"),
        "windows" => Add(Rect(3, 3, 8.5, 8.5, 0.8), Rect(12.5, 3, 8.5, 8.5, 0.8), Rect(3, 12.5, 8.5, 8.5, 0.8), Rect(12.5, 12.5, 8.5, 8.5, 0.8)),
        "command" => Add(Line("M8.6,8.6 H15.4 V15.4 H8.6 Z", 1.9), Ring(6.1, 6.1, 3.45, 1.9), Ring(17.9, 6.1, 3.45, 1.9), Ring(6.1, 17.9, 3.45, 1.9), Ring(17.9, 17.9, 3.45, 1.9)),
        "drop" => P("M12,2.4 C15.4,7 18.6,10.6 18.6,14.8 A6.6,6.6 0 0 1 5.4,14.8 C5.4,10.6 8.6,7 12,2.4 Z"),
        "circle" => Ring(12, 12, 9, 2.6),
        "heart" => P("M12,20.6 C5,15.8 2.6,12.4 2.6,8.9 C2.6,5.9 4.9,3.8 7.5,3.8 C9.4,3.8 11,4.8 12,6.5 C13,4.8 14.6,3.8 16.5,3.8 C19.1,3.8 21.4,5.9 21.4,8.9 C21.4,12.4 19,15.8 12,20.6 Z"),
        "bolt" => Soft("M13.4,3.4 L5.8,13.4 H11.2 L10.4,20.6 L18.2,10.4 H12.6 Z", 1.2),
        "resize" => Line("M6,18 A12,12 0 0 0 18,6", 3),
        _ => null
    };
}
