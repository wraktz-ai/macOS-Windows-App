using System.Runtime.InteropServices;

namespace LiquidShell;

/// <summary>Live miniatures of an app's windows, shown above its dock icon. Windows draws them, so they cost nothing extra.</summary>
public sealed class PreviewWindow : ShellWindow
{
    [StructLayout(LayoutKind.Sequential)] struct PROPS { public int flags; public RECT dest, source; public byte opacity; [MarshalAs(UnmanagedType.Bool)] public bool visible; [MarshalAs(UnmanagedType.Bool)] public bool client; }
    [DllImport("dwmapi.dll")] static extern int DwmRegisterThumbnail(IntPtr dest, IntPtr src, out IntPtr id);
    [DllImport("dwmapi.dll")] static extern int DwmUnregisterThumbnail(IntPtr id);
    [DllImport("dwmapi.dll")] static extern int DwmUpdateThumbnailProperties(IntPtr id, ref PROPS p);
    [DllImport("dwmapi.dll")] static extern int DwmQueryThumbnailSourceSize(IntPtr id, out Native.SIZE s);

    static PreviewWindow? _one;
    static readonly DispatcherTimer Leave = new() { Interval = TimeSpan.FromMilliseconds(220) };
    public static bool Visible => _one != null;
    readonly List<(IntPtr Id, Border Hole, double Aspect)> _thumbs = [];
    string _key = "";

    static PreviewWindow() => Leave.Tick += (_, _) => { if (_one is { IsMouseOver: true }) return; Leave.Stop(); HideNow(); };
    public static void HideSoon() { if (_one != null) Leave.Start(); }
    public static void HideNow() { Leave.Stop(); _one?.Close(); _one = null; }

    public static void Show(List<AppWindow> windows, POINT at, Side dock)
    {
        Leave.Stop();
        var key = string.Join(",", windows.Select(w => w.Handle)); if (_one?._key == key) return;
        _one?.Close(); _one = new PreviewWindow { _key = key }; _one.Build(windows.Take(6).ToList(), at, dock);
    }

    void Build(List<AppWindow> windows, POINT at, Side dock)
    {
        const double Tw = 196, Th = 116;
        var m = Screens.At(at); var row = new StackPanel { Orientation = dock == Side.Bottom ? Orientation.Horizontal : Orientation.Vertical, Margin = new Thickness(8) };
        var holes = new List<(AppWindow W, Border Hole)>();
        foreach (var w in windows)
        {
            var hole = new Border { Width = Tw, Height = Th, CornerRadius = new CornerRadius(10) }; hole.SetResourceReference(Border.BackgroundProperty, "Fill");
            if (Native.IsIconic(w.Handle)) hole.Child = Ui.Text("Minimized", 12, null, "FgFaint").Center();
            var title = Ui.Text(w.Title, 12, FontWeights.Medium); title.MaxWidth = Tw - 34;
            var x = GlassButton.Glyph("xmark", () => { Native.PostMessage(w.Handle, 0x10, IntPtr.Zero, IntPtr.Zero); HideNow(); }, 20, 9, "Fill", "Close window"); x.HorizontalAlignment = HorizontalAlignment.Right;
            var head = new Grid { Height = 24, Margin = new Thickness(4, 0, 2, 5) }; title.HorizontalAlignment = HorizontalAlignment.Left; head.Children.Add(title); head.Children.Add(x);
            var b = new GlassButton(Ui.Col(0, head, hole), Tw + 14, Th + 43, 16) { PressScale = 0.97, Padding = new Thickness(7) };
            b.Click += () => { HideNow(); Apps.Focus(w.Handle); };
            row.Children.Add(b); holes.Add((w, hole));
        }
        var root = new Grid { Children = { new GlassSurface { Radius = new CornerRadius(22), Pad = 0 }, row }, Opacity = 0 }; Content = root;
        root.Measure(new Size(4000, 4000));
        int w0 = (int)Math.Ceiling(root.DesiredSize.Width * m.Scale), h0 = (int)Math.Ceiling(root.DesiredSize.Height * m.Scale);
        int px = dock switch { Side.Left => at.X, Side.Right => at.X - w0, _ => at.X - w0 / 2 }, py = dock == Side.Bottom ? at.Y - h0 : at.Y - h0 / 2;
        px = Math.Clamp(px, m.Bounds.Left + 6, Math.Max(m.Bounds.Left + 6, m.Bounds.Right - w0 - 6)); py = Math.Clamp(py, m.Bounds.Top + 6, Math.Max(m.Bounds.Top + 6, m.Bounds.Bottom - h0 - 6));
        Place(px, py, w0, h0); Show(); Place(px, py, w0, h0);
        MouseLeave += (_, _) => HideSoon();
        Closed += (_, _) => { foreach (var t in _thumbs) DwmUnregisterThumbnail(t.Id); _thumbs.Clear(); };
        Ui.Fade(root, 1, 130);
        UpdateLayout();
        foreach (var (w, hole) in holes)
        {
            if (Native.IsIconic(w.Handle) || DwmRegisterThumbnail(Handle, w.Handle, out var id) != 0) continue;
            DwmQueryThumbnailSourceSize(id, out var s); _thumbs.Add((id, hole, s.cy > 0 ? s.cx / (double)s.cy : 1.6));
        }
        var fade = new Spring(0, 200, 28); fade.Target = 1; Ticker.Run(this, dt => { bool more = fade.Step(dt); Lay((byte)(255 * Math.Clamp(fade.Value, 0, 1)), m.Scale); return more && _one == this; });
    }

    void Lay(byte opacity, double k)
    {
        foreach (var (id, hole, aspect) in _thumbs)
        {
            if (!hole.IsVisible) continue;
            var o = hole.TransformToAncestor(this).Transform(new Point(0, 0)); double w = hole.ActualWidth - 8, h = hole.ActualHeight - 8, tw = Math.Min(w, h * aspect), th = tw / aspect;
            double x = o.X + (hole.ActualWidth - tw) / 2, y = o.Y + (hole.ActualHeight - th) / 2;
            var p = new PROPS { flags = 1 | 4 | 8, dest = new RECT((int)(x * k), (int)(y * k), (int)((x + tw) * k), (int)((y + th) * k)), opacity = opacity, visible = true };
            DwmUpdateThumbnailProperties(id, ref p);
        }
    }
}
