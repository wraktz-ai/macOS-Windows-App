using System.Runtime.CompilerServices;
using System.Windows.Media.Effects;
using System.Windows.Media.Media3D;

namespace LiquidShell;

public sealed class MotionBlurEffect : ShaderEffect
{
    static readonly PixelShader Px = Load();
    static PixelShader Load()
    {
        var p = new PixelShader();
        using var s = typeof(MotionBlurEffect).Assembly.GetManifestResourceStream("MotionBlur.ps")!;
        p.SetStreamSource(s); p.Freeze(); return p;
    }
    public static readonly DependencyProperty InputProperty = RegisterPixelShaderSamplerProperty("Input", typeof(MotionBlurEffect), 0);
    public static readonly DependencyProperty MoveProperty = DependencyProperty.Register("Move", typeof(Point4D), typeof(MotionBlurEffect), new UIPropertyMetadata(new Point4D(), PixelShaderConstantCallback(0)));
    public static readonly DependencyProperty MidProperty = DependencyProperty.Register("Mid", typeof(Point4D), typeof(MotionBlurEffect), new UIPropertyMetadata(new Point4D(), PixelShaderConstantCallback(1)));

    public MotionBlurEffect() { PixelShader = Px; UpdateShaderValue(InputProperty); UpdateShaderValue(MoveProperty); UpdateShaderValue(MidProperty); }

    /// <param name="area">What the element draws, in its own units.</param>
    public void Set(Rect area, Vector travel, Vector growth, Point mid)
    {
        // Room for the smear to spill past the element's edges, in steps so it does not resize every frame.
        static double Room(double v) => Math.Ceiling((Math.Abs(v) / 2 + 1) / 8) * 8;
        double px = Room(Math.Abs(travel.X) + Math.Abs(growth.X) * area.Width), py = Room(Math.Abs(travel.Y) + Math.Abs(growth.Y) * area.Height);
        PaddingLeft = PaddingRight = px; PaddingTop = PaddingBottom = py;
        double w = area.Width + 2 * px, h = area.Height + 2 * py;
        SetValue(MoveProperty, new Point4D(travel.X / w, travel.Y / h, growth.X, growth.Y));
        SetValue(MidProperty, new Point4D((mid.X - area.X + px) / w, (mid.Y - area.Y + py) / h, 0, 0));
    }
}

/// <summary>
/// Motion blur. Animations say where their element is each frame; it is smeared along the path it really
/// took, and only it. Everything is sharp again as soon as it slows down.
/// </summary>
public static class Smear
{
    sealed class Track
    {
        public Rect Last; public bool Known, Touched, On; public Vector V, Z;   // smoothed speed and growth per second
        public Vector Travel, Growth; public Point? Mid; public double Opacity;
        public MotionBlurEffect? Fx;
    }
    const double Longest = 34, Start = 0.9, Stop = 0.35;
    static readonly ConditionalWeakTable<UIElement, Track> Tracks = [];
    static readonly List<(UIElement E, Track T)> Live = [];
    static readonly bool Able = RenderCapability.IsPixelShaderVersionSupported(3, 0);

    // At 50% the shutter stays open for one 60 Hz frame, so each picture runs into the next.
    static double Shutter => !Able || Motion.Reduced ? 0 : Math.Clamp(Settings.Current.MotionBlur, 0, 1) / 30;
    /// <summary>True once nothing is blurred any more.</summary>
    public static bool Idle => Live.Count == 0;

    /// <summary>Report where an element is now. Speed comes from the change, so dragging counts as well as springs.</summary>
    /// <param name="scale">How much the element is enlarged on screen.</param>
    /// <param name="mid">Centre of growth in the element's own units; its middle when left out.</param>
    public static void Follow(UIElement e, Rect now, double dt, double scale = 1, Point? mid = null, double strength = 1)
    {
        var t = Tracks.GetOrCreateValue(e); var was = t.Last; t.Last = now;
        if (!t.Known || dt <= 0) { t.Known = true; return; }
        var d = new Vector(now.X + now.Width / 2 - was.X - was.Width / 2, now.Y + now.Height / 2 - was.Y - was.Height / 2);
        if (d.Length > 400) { t.V = t.Z = default; return; }     // a jump to a new place, not a movement
        var z = new Vector((now.Width - was.Width) / Math.Max(8, now.Width), (now.Height - was.Height) / Math.Max(8, now.Height));
        t.V = (t.V + d / dt) / 2; t.Z = (t.Z + z / dt) / 2;
        Add(e, t, t.V * strength / Math.Max(0.05, scale), t.Z * strength, mid);
    }
    /// <summary>Same, for something that only grows or shrinks around its middle.</summary>
    public static void Scaled(FrameworkElement e, double scale, double dt)
    {
        double w = e.ActualWidth * scale, h = e.ActualHeight * scale; if (w > 0 && h > 0) Follow(e, new Rect(-w / 2, -h / 2, w, h), dt, scale);
    }
    /// <summary>Speed that is already known, in units per second.</summary>
    public static void Push(UIElement e, Vector speed, Vector growth = default, Point? mid = null) => Add(e, Tracks.GetOrCreateValue(e), speed, growth, mid);

    /// <summary>Fades do not travel, so they get a slight outward smear that follows how fast they change.</summary>
    public static void Fade(UIElement e, double ms)
    {
        if (Shutter == 0) return;
        var t = Tracks.GetOrCreateValue(e); t.Opacity = e.Opacity; double left = ms / 1000 + 0.03;
        Ticker.Run(t, dt =>
        {
            double o = e.Opacity, rate = Math.Abs(o - t.Opacity) / Math.Max(dt, 0.001); t.Opacity = o; left -= dt;
            double size = Math.Max(e.RenderSize.Width, e.RenderSize.Height); if (size < 1) return left > 0;
            double g = Math.Min(rate * 0.3, 8 / size / Math.Max(Shutter, 1e-4)); Add(e, t, default, new Vector(g, g), null);
            return left > 0;
        });
    }

    /// <summary>The element was put somewhere new, so the next report is a starting point and not a movement.</summary>
    public static void Forget(UIElement e) { if (Tracks.TryGetValue(e, out var t)) { t.Known = false; t.V = t.Z = default; } }

    static void Add(UIElement e, Track t, Vector v, Vector z, Point? mid)
    {
        double s = Shutter; if (s == 0) return;
        if (!t.Touched) { t.Touched = true; t.Travel = t.Growth = default; t.Mid = null; if (!t.On) Live.Add((e, t)); t.On = true; }
        t.Travel += v * s; t.Growth += z * s; t.Mid ??= mid;
    }

    /// <summary>After every animation has moved, blur what is moving and sharpen what has stopped.</summary>
    public static void Flush()
    {
        for (int i = Live.Count - 1; i >= 0; i--)
        {
            var (e, t) = Live[i]; bool ours = t.Fx != null && e.Effect == t.Fx, keep = false;
            if (t.Touched && (ours || e.Effect == null))
            {
                var area = VisualTreeHelper.GetDescendantBounds(e);
                if (!area.IsEmpty && area.Width >= 1 && area.Height >= 1)
                {
                    double x = Math.Abs(t.Travel.X) + Math.Abs(t.Growth.X) * e.RenderSize.Width / 2, y = Math.Abs(t.Travel.Y) + Math.Abs(t.Growth.Y) * e.RenderSize.Height / 2, len = Math.Max(x, y);
                    keep = double.IsFinite(len) && len > (ours ? Stop : Start);
                    if (keep)
                    {
                        double k = Math.Min(1, Longest / len);
                        (t.Fx ??= new()).Set(area, t.Travel * k, t.Growth * k, t.Mid ?? new Point(e.RenderSize.Width / 2, e.RenderSize.Height / 2));
                        if (!ours) e.Effect = t.Fx;
                    }
                }
            }
            if (!keep && ours) e.Effect = null;
            if (!t.Touched) { t.On = false; t.V = t.Z = default; Live.RemoveAt(i); }
            t.Touched = false;
        }
    }
}
