using System.Windows.Media.Effects;
using System.Windows.Media.Media3D;

namespace LiquidShell;

public sealed class LiquidGlassEffect : ShaderEffect
{
    static readonly PixelShader Px = Load();
    static PixelShader Load()
    {
        var p = new PixelShader();
        p.SetStreamSource(typeof(LiquidGlassEffect).Assembly.GetManifestResourceStream("LiquidGlass.ps")!);
        p.Freeze();
        return p;
    }

    static DependencyProperty C(string n, int reg) =>
        DependencyProperty.Register(n, typeof(Point4D), typeof(LiquidGlassEffect), new UIPropertyMetadata(new Point4D(), PixelShaderConstantCallback(reg)));

    public static readonly DependencyProperty InputProperty = RegisterPixelShaderSamplerProperty("Input", typeof(LiquidGlassEffect), 0);
    public static readonly DependencyProperty BackdropProperty = RegisterPixelShaderSamplerProperty("Backdrop", typeof(LiquidGlassEffect), 1, SamplingMode.Bilinear);
    public static readonly DependencyProperty Shape = C("Shape", 0), Radii = C("Radii", 1), Map = C("Map", 2), Tint = C("Tint", 3), Optics = C("Optics", 4),
        Light = C("Light", 5), Blob = C("Blob", 6), Blob2 = C("Blob2", 7), Area = C("Area", 8), Glow = C("Glow", 9), Wash = C("Wash", 10);
    static readonly DependencyProperty[] Constants = [Shape, Radii, Map, Tint, Optics, Light, Blob, Blob2, Area, Glow, Wash];

    public LiquidGlassEffect()
    {
        PixelShader = Px;
        UpdateShaderValue(InputProperty); UpdateShaderValue(BackdropProperty);
        foreach (var p in Constants) UpdateShaderValue(p);
    }

    public Brush? Backdrop { set => SetValue(BackdropProperty, value); }
    /// <summary>The shared shader remembers every effect that uses it, and through it the whole panel, so let go of it when the panel closes.</summary>
    public void Hold(bool on) { if (on != (PixelShader != null)) PixelShader = on ? Px : null; }
    public void Set(DependencyProperty p, double x, double y, double z, double w)
    {
        var v = new Point4D(x, y, z, w);
        if ((Point4D)GetValue(p) != v) SetValue(p, v);
    }
}

/// <summary>
/// A rounded sheet of glass. Put it behind content; it draws nothing but the material.
/// Give it a Body to animate a shape inside a larger element without layout, and a Blob for a second shape that melts into it.
/// </summary>
public sealed class GlassSurface : FrameworkElement
{
    public CornerRadius Radius { get; set; } = new(20);
    public double Pad { get; set; } = 10;
    public bool Smooth { get; set; } = true;
    public GlassStyle? Material { get; set; }        // null follows the global style
    public Color? TintColor { get; set; }            // null follows the theme
    public double? TintAmount { get; set; }
    public bool? Dark { get; set; }
    public double Strength { get; set; } = 1;
    public bool Interactive { get; set; } = true;
    public Color Wash { get; set; }
    public double WashAmount { get; set; }
    public Rect? Body { get; set; }
    public Rect Blob { get; set; } = Rect.Empty;
    public double BlobRadius { get; set; }
    public double BlobSoftness { get; set; } = 10;

    readonly LiquidGlassEffect? _fx;
    ShellWindow? _win;
    Rect _area = Rect.Empty;
    readonly Spring _glow = new(0, 160, 24), _gx = new(0, 420, 40) { Soft = false }, _gy = new(0, 420, 40) { Soft = false };
    static readonly bool Shaders = RenderCapability.IsPixelShaderVersionSupported(3, 0);

    public GlassSurface()
    {
        IsHitTestVisible = false;
        if (Shaders) Effect = _fx = new LiquidGlassEffect();
        Loaded += (_, _) =>
        {
            if (_win != null || Window.GetWindow(this) is not ShellWindow w) return;
            _win = w; _win.Surfaces.Add(this);
            if (_fx != null) { _fx.Hold(true); Effect = _fx; _fx.Backdrop = _win.Backdrop.Brush; }
            _win.Backdrop.Frame += Sync; Settings.Changed += Refresh; SizeChanged += OnSize; IsVisibleChanged += OnShown;
            Refresh();
        };
        Unloaded += (_, _) =>
        {
            if (_win == null) return;
            _win.Backdrop.Frame -= Sync; Settings.Changed -= Refresh; SizeChanged -= OnSize; IsVisibleChanged -= OnShown;
            _win.Surfaces.Remove(this); _win.Demand(); _win = null;
            if (_fx != null) { Effect = null; _fx.Backdrop = null; _fx.Hold(false); }
        };
    }
    void OnSize(object s, SizeChangedEventArgs e) => Sync();
    void OnShown(object s, DependencyPropertyChangedEventArgs e) => Refresh();
    void Refresh() { _win?.Demand(); Sync(); }

    GlassStyle Look2 => Material ?? Settings.Current.Glass;
    /// <summary>Solid panels need no screen capture at all.</summary>
    public bool NeedsBackdrop => IsVisible && Strength > 0.01 && Look2 != GlassStyle.Solid && (TintAmount ?? 0) < 0.97;

    /// <summary>Light that follows the pointer across the glass.</summary>
    public void PointAt(Point? at)
    {
        if (_fx == null || !Interactive) return;
        var b = Body ?? new Rect(0, 0, ActualWidth, ActualHeight);
        bool near = at is Point q && Rect.Inflate(b, 46, 46).Contains(q);
        if (!near && _glow.Target == 0) return;
        if (near)
        {
            double x = at!.Value.X - b.X - b.Width / 2, y = at.Value.Y - b.Y - b.Height / 2;
            if (_glow.Value < 0.02) { _gx.Snap(x); _gy.Snap(y); } else { _gx.Target = x; _gy.Target = y; }
        }
        _glow.Target = near ? 1 : 0;
        Ticker.Run(_glow, dt => { bool m = _glow.Step(dt) | _gx.Step(dt) | _gy.Step(dt); Light(); return m; });
    }
    void Light()
    {
        double r = Math.Clamp(Math.Max(Body?.Height ?? ActualHeight, 40) * 0.9, 40, 130);
        _fx!.Set(LiquidGlassEffect.Glow, _gx.Value, _gy.Value, r, Math.Clamp(_glow.Value, 0, 1));
    }

    public void Sync()
    {
        if (_win == null || ActualWidth < 1 || ActualHeight < 1) return;
        if (_fx == null) { InvalidateVisual(); return; }
        if (!IsVisible) return;
        var s = Settings.Current;
        var style = Look2;
        bool dark = Dark ?? Theme.IsDark, solid = style == GlassStyle.Solid;

        Matrix m;
        try { if (TransformToAncestor(_win) is not Transform tr) return; m = tr.Value; }
        catch (InvalidOperationException) { return; }

        var b = Body ?? new Rect(0, 0, ActualWidth, ActualHeight);
        double w = Math.Max(1, b.Width), h = Math.Max(1, b.Height), half = Math.Min(w, h) / 2;
        double scale = Math.Sqrt(Math.Abs(m.Determinant)); if (scale < 0.001) scale = 0.001;
        var origin = m.Transform(b.TopLeft);

        // Snap the drawn rectangle outward so small animations do not rebuild the visual every frame.
        var area = b; if (!Blob.IsEmpty) area.Union(Blob); area.Inflate(Pad, Pad);
        if (Body != null) { double x0 = Math.Floor(area.X / 16) * 16, y0 = Math.Floor(area.Y / 16) * 16; area = new Rect(x0, y0, Math.Ceiling(area.Right / 16) * 16 - x0, Math.Ceiling(area.Bottom / 16) * 16 - y0); }
        if (area != _area) { _area = area; InvalidateVisual(); }

        // Continuous corners, easing back to true circles as the shape becomes a pill.
        double big = Math.Max(Radius.TopLeft, Math.Max(Radius.TopRight, Math.Max(Radius.BottomLeft, Radius.BottomRight))) * 1.0;
        double f = Math.Clamp((big / half - 0.62) / 0.34, 0, 1); f = f * f * (3 - 2 * f);
        double n = Smooth ? 2.8 + (2 - 2.8) * f : 2, grow = Smooth ? 1.33 + (1 - 1.33) * f : 1;
        double R(double v) => Math.Min(Math.Max(v * grow, 0.01), half);
        _fx.Set(LiquidGlassEffect.Shape, w, h, n, scale);
        _fx.Set(LiquidGlassEffect.Radii, R(Radius.TopLeft), R(Radius.TopRight), R(Radius.BottomRight), R(Radius.BottomLeft));
        _fx.Set(LiquidGlassEffect.Map, origin.X, origin.Y, Math.Max(1, _win.ActualWidth), Math.Max(1, _win.ActualHeight));
        _fx.Set(LiquidGlassEffect.Area, area.X - b.X, area.Y - b.Y, area.Width, area.Height);
        if (Blob.IsEmpty) _fx.Set(LiquidGlassEffect.Blob, 0, 0, 0, 0);
        else _fx.Set(LiquidGlassEffect.Blob, Blob.X + Blob.Width / 2 - b.X - w / 2, Blob.Y + Blob.Height / 2 - b.Y - h / 2, Blob.Width / 2, Blob.Height / 2);
        _fx.Set(LiquidGlassEffect.Blob2, BlobRadius, BlobSoftness, Math.Clamp(Strength, 0, 1), 0);

        // Text stays readable by adding tint when the scene behind is the wrong brightness.
        double luma = Math.Round(_win.Backdrop.Luma * 40) / 40;
        double help = dark ? Math.Max(0, luma - 0.35) * 0.75 : Math.Max(0, 0.65 - luma) * 0.75;
        var c = TintColor ?? (solid ? dark ? Colors.Black : Color.FromRgb(242, 242, 246) : dark ? Color.FromRgb(16, 16, 21) : Color.FromRgb(248, 248, 252));
        double tint = TintAmount ?? Math.Min(0.92, s.Tint + help);
        if (style == GlassStyle.Frosted && TintAmount == null) tint = Math.Min(0.94, tint + 0.28);
        _fx.Set(LiquidGlassEffect.Tint, c.R / 255.0, c.G / 255.0, c.B / 255.0, tint);
        bool liquid = style == GlassStyle.Liquid;
        _fx.Set(LiquidGlassEffect.Optics, liquid ? Math.Min(s.Refraction * 52, half * 1.7) : 0, Math.Min(half, 26), liquid ? s.Chroma * 0.35 : 0, s.Saturation);
        _fx.Set(LiquidGlassEffect.Light, solid ? TintColor == null ? 0.05 : 0.25 : liquid ? 0.85 * s.Shine : 0.36 * s.Shine, dark ? 0.36 : 0.22, solid ? 0 : 1, Pad);
        _fx.Set(LiquidGlassEffect.Wash, Wash.R / 255.0, Wash.G / 255.0, Wash.B / 255.0, WashAmount);
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (_fx != null) { if (!_area.IsEmpty) dc.DrawRectangle(Brushes.White, null, _area); return; }
        // No pixel shader support (some remote sessions): plain translucent panel.
        var c = TintColor ?? (Dark ?? Theme.IsDark ? Color.FromRgb(24, 24, 30) : Color.FromRgb(246, 246, 250));
        var b = Body ?? new Rect(RenderSize); double r = Math.Min(Radius.BottomLeft, Math.Min(b.Width, b.Height) / 2);
        var fill = new SolidColorBrush(Color.FromArgb((byte)(235 * Math.Clamp(Strength, 0, 1)), c.R, c.G, c.B));
        dc.DrawRoundedRectangle(fill, null, b, r, r);
        if (!Blob.IsEmpty) dc.DrawRoundedRectangle(fill, null, Blob, BlobRadius, BlobRadius);
    }
}
