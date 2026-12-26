using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace LiquidShell;

public sealed class Spring(double value, double stiffness = 320, double damping = 27)
{
    public double Value = value, Target = value, Velocity;
    public double K = stiffness, D = damping;
    /// <summary>Ease into motion instead of starting at full force. Off for springs that track the pointer.</summary>
    public bool Soft = true;
    double _lead = value;
    /// <summary>Advance one frame. Returns false once settled.</summary>
    public bool Step(double dt)
    {
        var (speed, damp) = Motion.Feel;
        double k = K * speed * speed, c = D * speed * damp;
        if (!Soft || Motion.Reduced) _lead = Target; else if (Velocity == 0) _lead = Value;
        for (double t = Math.Min(dt, 0.05); t > 0; t -= 1 / 240.0)
        {
            double h = Math.Min(t, 1 / 240.0);
            _lead += (Target - _lead) * Math.Min(1, 38 * speed * h);
            Velocity += (k * (_lead - Value) - c * Velocity) * h;
            Value += Velocity * h;
        }
        if (Math.Abs(Target - Value) < 0.002 && Math.Abs(Velocity) < 0.02) { Value = Target; Velocity = 0; return false; }
        return true;
    }
    public void Snap(double v) { Value = Target = v; Velocity = 0; }
}

/// <summary>How fast and how bouncy every spring in the app feels.</summary>
public static class Motion
{
    public static (double Speed, double Damp) Feel { get; private set; } = (1, 1);
    public static bool Reduced => Settings.Current.ReduceMotion;
    public static void Apply()
    {
        var s = Settings.Current;
        Feel = s.ReduceMotion ? (1.9, 1.5) : (Math.Clamp(s.MotionSpeed, 0.4, 2.5), 1.45 + (0.55 - 1.45) * Math.Clamp(s.MotionBounce, 0, 1));
    }
}

/// <summary>Per-frame callbacks. The render loop runs only while something is animating.</summary>
public static class Ticker
{
    static readonly Dictionary<object, Func<double, bool>> Jobs = [];
    static TimeSpan _last;
    static bool _on;
    static KeyValuePair<object, Func<double, bool>>[] _run = new KeyValuePair<object, Func<double, bool>>[16];

    public static void Run(object key, Func<double, bool> step)
    {
        Jobs[key] = step;
        if (_on) return;
        _on = true; _last = TimeSpan.Zero; _last = TimeSpan.Zero;
        CompositionTarget.Rendering += Tick;
    }

    public static void Stop(object key) => Jobs.Remove(key);
    /// <summary>Frames in a row that something has been moving.</summary>
    public static int Streak { get; private set; }
    public static bool Still => Jobs.Count == 0;

    static void Tick(object? s, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (now == _last) return;
        // After a hitch, carry on from where things were instead of jumping ahead to catch up.
        double dt = _last == TimeSpan.Zero ? 1 / 60.0 : Math.Min((now - _last).TotalSeconds, 1 / 48.0);
        _last = now; Streak++; long began = System.Diagnostics.Stopwatch.GetTimestamp();
        if (_run.Length < Jobs.Count) _run = new KeyValuePair<object, Func<double, bool>>[Jobs.Count * 2];
        int n = Jobs.Count; ((ICollection<KeyValuePair<object, Func<double, bool>>>)Jobs).CopyTo(_run, 0);
        for (int i = 0; i < n; i++)
        {
            var (k, f) = _run[i];
            if (!Jobs.TryGetValue(k, out var live) || live != f) continue;
            bool more;
            try { more = f(dt); } catch (Exception x) { Log.Write("Animation: " + x); more = false; }
            if (!more && Jobs.TryGetValue(k, out live) && live == f) Jobs.Remove(k);
        }
        Array.Clear(_run, 0, n);                       // or it would keep closed panels alive
        Smear.Flush(); Bench.Work = System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalMilliseconds;
        if (Jobs.Count == 0 && Smear.Idle) { _on = false; Streak = 0; CompositionTarget.Rendering -= Tick; }
    }
}

public sealed record Monitor(IntPtr Handle, string Device, RECT Bounds, RECT Work, double Scale, bool Primary);

public static class Screens
{
    public static List<Monitor> All()
    {
        var list = new List<Monitor>();
        Native.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr m, IntPtr _, ref RECT _, IntPtr _) =>
        {
            var i = new Native.MONITORINFOEX { size = Marshal.SizeOf<Native.MONITORINFOEX>() };
            if (Native.GetMonitorInfo(m, ref i))
            {
                uint dpi = 96;
                if (Native.GetDpiForMonitor(m, 0, out var x, out _) == 0) dpi = x;
                list.Add(new Monitor(m, i.device, i.monitor, i.work, dpi / 96.0, (i.flags & 1) != 0));
            }
            return true;
        }, IntPtr.Zero);
        return list;
    }
    public static Monitor Find(string device)
    {
        var all = All();
        return all.FirstOrDefault(m => m.Device == device) ?? all.FirstOrDefault(m => m.Primary) ?? all[0];
    }
    public static Monitor At(POINT p)
    {
        var all = All();
        return all.FirstOrDefault(m => m.Bounds.Contains(p)) ?? all.First(m => m.Primary);
    }
}

/// <summary>Transparent always-on-top window that never takes focus and has glass behind its content.</summary>
public class ShellWindow : Window
{
    public readonly Backdrop Backdrop = new();
    internal readonly List<GlassSurface> Surfaces = [];
    /// <summary>Wants to know how bright the scene is even when it draws no glass.</summary>
    protected bool WatchesLuma;
    public IntPtr Handle { get; private set; }
    public RECT Bounds { get; private set; }
    public bool TakesFocus { get; protected init; }
    AppBar? _bar;
    static readonly int Restarted = (int)Native.RegisterWindowMessage("TaskbarCreated");
    static readonly bool HwndTransparency = RenderCapability.Tier >> 16 == 2;

    readonly bool _layered;

    int _warm;
    /// <summary>Everything is drawn once while still too faint to see, so the first real frame of an entrance is already cheap.</summary>
    protected double Warm(double dt) => _warm < 3 && ++_warm < 3 ? 0 : dt;
    protected const double Faint = 0.004;

    /// <summary>Close a panel that has already faded out. Windows needs over a frame to take one off the screen,
    /// so it waits for anything else that is still moving, though never long.</summary>
    protected void Retire()
    {
        IsHitTestVisible = false; long since = Environment.TickCount64;
        var t = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(15) };
        t.Tick += (_, _) => { if (!Ticker.Still && Environment.TickCount64 - since < 300) return; t.Stop(); Close(); }; t.Start();
    }

    /// <summary>Solid glass looks the same wherever it is, so panels made of it can move as one finished picture
    /// instead of being drawn again for every frame.</summary>
    protected static bool Flat => Settings.Current.Glass == GlassStyle.Solid;
    protected void Freeze(UIElement e, bool on)
    {
        if (on == (e.CacheMode != null)) return;
        e.CacheMode = on ? new BitmapCache(VisualTreeHelper.GetDpi(this).DpiScaleX) { SnapsToDevicePixels = true } : null;
    }

    static readonly List<WeakReference> Made = [];
    /// <summary>Panels still in memory, closed ones included. For checking that closing really lets go.</summary>
    public static int Alive() => Made.Count - Made.RemoveAll(w => !w.IsAlive);

    /// <param name="clickThrough">Lets clicks pass through empty areas. It makes Windows copy every frame through memory,
    /// so only panels floating in a mostly empty window ask for it; the rest are composited on the GPU.</param>
    public ShellWindow(bool clickThrough = false)
    {
        _layered = (clickThrough && Environment.GetEnvironmentVariable("LS_NOLAYER") != "1") || !HwndTransparency; Made.Add(new(this));
        WindowStyle = WindowStyle.None; AllowsTransparency = _layered; TextOptions.SetTextRenderingMode(this, TextRenderingMode.Grayscale); Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; ShowActivated = false; Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual; Left = Top = -4000; Width = Height = 100;
        UseLayoutRounding = true; SnapsToDevicePixels = true;
        Backdrop.Name = GetType().Name; SetResourceReference(FontFamilyProperty, "Font"); Title = "LiquidShell";
        IsVisibleChanged += (_, _) => Demand();
        MouseMove += (_, e) => { if (Settings.Current.PointerLight) for (int i = 0; i < Surfaces.Count; i++) Surfaces[i].PointAt(e.GetPosition(Surfaces[i])); };
        MouseLeave += (_, _) => { for (int i = 0; i < Surfaces.Count; i++) Surfaces[i].PointAt(null); };
        Settings.Changed += ApplyAffinity;
        Closed += (_, _) => { Settings.Changed -= ApplyAffinity; _bar?.Dispose(); Backdrop.Dispose(); };
    }

    /// <summary>Capture the screen only while something visible refracts it.</summary>
    internal void Demand()
    {
        bool glass = IsVisible && Surfaces.Any(s => s.NeedsBackdrop);
        Backdrop.MinInterval = glass ? 0 : 900;
        Backdrop.Active = glass || (IsVisible && WatchesLuma);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        Handle = new WindowInteropHelper(this).Handle;   // before the event, whose handlers call Place
        base.OnSourceInitialized(e);
        if (!_layered)
        {
            HwndSource.FromHwnd(Handle)!.CompositionTarget!.BackgroundColor = Colors.Transparent;
            var all = new Native.MARGINS { l = -1, r = -1, t = -1, b = -1 }; Native.DwmExtendFrameIntoClientArea(Handle, ref all);
            int square = 1, none = unchecked((int)0xFFFFFFFE);
            Native.DwmSetWindowAttribute(Handle, 33, ref square, 4); Native.DwmSetWindowAttribute(Handle, 34, ref none, 4);
        }
        int ex = Native.GetWindowLong(Handle, Native.GWL_EXSTYLE);
        if (!TakesFocus) ex |= Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW;
        Native.SetWindowLong(Handle, Native.GWL_EXSTYLE, ex);
        HwndSource.FromHwnd(Handle)!.AddHook(Hook);
        ApplyAffinity();
    }

    /// <summary>Above other windows without staying on top.</summary>
    public void Raise()
    {
        const uint f = Native.SWP_NOMOVE | Native.SWP_NOSIZE;
        Native.SetWindowPos(Handle, Native.HWND_TOPMOST, 0, 0, 0, 0, f);
        if (!Topmost) Native.SetWindowPos(Handle, new IntPtr(-2), 0, 0, 0, 0, f);
        Activate();
    }

    static DispatcherTimer? _thaw;
    /// <summary>Let screenshots include the panels for a few seconds.</summary>
    public static void Freeze(double seconds)
    {
        if (_thaw == null) { _thaw = new DispatcherTimer(); _thaw.Tick += (_, _) => { _thaw.Stop(); Set(false); Backdrop.InvalidateAll(); }; }
        Set(true); _thaw.Stop(); _thaw.Interval = TimeSpan.FromSeconds(seconds); _thaw.Start();
        static void Set(bool on)
        {
            // Finish captures in flight before the panels turn visible, and hide the panels before capturing again.
            if (on) { Backdrop.Frozen = true; Thread.Sleep(40); }
            foreach (var w in Application.Current.Windows.OfType<ShellWindow>()) w.ApplyAffinity(on);
            if (!on) { Thread.Sleep(40); Backdrop.Frozen = false; }
        }
    }

    void ApplyAffinity() => ApplyAffinity(Backdrop.Frozen);
    void ApplyAffinity(bool visible)
    {
        if (Handle == IntPtr.Zero || !Native.IsWindow(Handle)) return;
        // Leaving the panels out of captures is what lets the glass see what is behind it.
        if (!Native.SetWindowDisplayAffinity(Handle, Settings.Current.ShowInCaptures || visible ? 0u : 0x11u))
            Log.Write($"{GetType().Name}: capture exclusion failed ({Marshal.GetLastWin32Error()})");
    }

    IntPtr Hook(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
    {
        if (msg == 0x21 && !TakesFocus) { handled = true; return 3; }         // WM_MOUSEACTIVATE -> MA_NOACTIVATE
        if (_bar != null && msg == _bar.Message && (int)w == 1) _bar.Update(); // ABN_POSCHANGED
        if (msg == Restarted) { _bar?.Again(); Taskbar.ExplorerRestarted(); }     // Explorer forgot every reservation
        return IntPtr.Zero;
    }

    /// <summary>Position in physical pixels.</summary>
    public void Place(int x, int y, int w, int h)
    {
        var r = new RECT(x, y, x + w, y + h);
        if (Handle == IntPtr.Zero) new WindowInteropHelper(this).EnsureHandle();
        // Moving to a monitor with another scale makes Windows resize the window on arrival, so ask a second time if it did.
        for (int i = 0; i < 2; i++)
        {
            Native.SetWindowPos(Handle, Topmost ? Native.HWND_TOPMOST : IntPtr.Zero, x, y, w, h, Native.SWP_NOACTIVATE | (Topmost ? 0 : Native.SWP_NOZORDER));
            if (!Native.GetWindowRect(Handle, out var now) || (now.Width == w && now.Height == h)) break;
        }
        Bounds = r;
        Backdrop.Region = r;
    }

    protected override void OnLocationChanged(EventArgs e)
    {
        base.OnLocationChanged(e);
        // Windows the user drags by their title bar bypass Place.
        if (TakesFocus && Handle != IntPtr.Zero && Native.GetWindowRect(Handle, out var r)) { Bounds = r; Backdrop.Region = r; }
    }

    public void Reserve(Monitor m, Side edge, int thickness)
    {
        if (thickness <= 0) { _bar?.Dispose(); _bar = null; return; }
        _bar ??= new AppBar(Handle);
        _bar.Set(m, edge, thickness);
    }

    public Point ToLocal(POINT p)
    {
        var src = PresentationSource.FromVisual(this);
        return src == null ? new Point(-9999, -9999) : PointFromScreen(new Point(p.X, p.Y));
    }
}

/// <summary>Reserves screen edge space so maximized windows stop at the menu bar and dock.</summary>
public sealed class AppBar : IDisposable
{
    readonly IntPtr _h;
    public readonly int Message = (int)Native.RegisterWindowMessage("LiquidShellAppBar");
    Monitor? _m; Side _edge; int _t; bool _busy;

    public AppBar(IntPtr h) { _h = h; Register(); }
    void Register() { var d = Data(); d.msg = (uint)Message; Native.SHAppBarMessage(0, ref d); }
    public void Again() { Register(); Update(); }
    Native.APPBARDATA Data() => new() { size = Marshal.SizeOf<Native.APPBARDATA>(), hwnd = _h };

    public void Set(Monitor m, Side edge, int thickness) { if (m == _m && edge == _edge && thickness == _t) return; _m = m; _edge = edge; _t = thickness; Update(); }

    public void Update()
    {
        if (_m == null || _busy) return;
        _busy = true;
        try
        {
            var d = Data(); var b = _m.Bounds;
            d.edge = _edge switch { Side.Left => 0, Side.Top => 1, Side.Right => 2, _ => 3 };
            d.rc = _edge switch
            {
                Side.Top => new RECT(b.Left, b.Top, b.Right, b.Top + _t),
                Side.Bottom => new RECT(b.Left, b.Bottom - _t, b.Right, b.Bottom),
                Side.Left => new RECT(b.Left, b.Top, b.Left + _t, b.Bottom),
                _ => new RECT(b.Right - _t, b.Top, b.Right, b.Bottom)
            };
            Native.SHAppBarMessage(3, ref d);
        }
        finally { _busy = false; }
    }

    public void Dispose() { var d = Data(); Native.SHAppBarMessage(1, ref d); }
}

/// <summary>Hides or clears the Windows taskbar, and always puts it back.</summary>
public static class Taskbar
{
    static DispatcherTimer? _timer;
    static bool _peek;
    static TaskbarMode _applied = TaskbarMode.Normal;
    static string StateFile => Path.Combine(Settings.Folder, "taskbar.original");

    static List<IntPtr> Bars()
    {
        var l = new List<IntPtr>();
        var main = Native.FindWindow("Shell_TrayWnd", null);
        if (main != IntPtr.Zero) l.Add(main);
        for (var h = IntPtr.Zero; (h = Native.FindWindowEx(IntPtr.Zero, h, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero;) l.Add(h);
        return l;
    }

    static int AutoHideState
    {
        get { var d = new Native.APPBARDATA { size = Marshal.SizeOf<Native.APPBARDATA>() }; return (int)Native.SHAppBarMessage(4, ref d); }
        set
        {
            var d = new Native.APPBARDATA { size = Marshal.SizeOf<Native.APPBARDATA>(), hwnd = Native.FindWindow("Shell_TrayWnd", null), lparam = value };
            Native.SHAppBarMessage(10, ref d);
        }
    }

    public static void ExplorerRestarted() { if (_applied == TaskbarMode.Hidden && !_peek) AutoHideState = 1; if (_applied != TaskbarMode.Normal) Enforce(); }

    public static bool Peeking => _peek;
    public static event Action? PeekChanged;
    public static void TogglePeek()
    {
        if (_applied != TaskbarMode.Hidden) return;
        _peek = !_peek; AutoHideState = _peek ? 0 : 1; Enforce();
        // Explorer slides the bar into place first, so measure it a moment later.
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) }; t.Tick += (_, _) => { t.Stop(); PeekChanged?.Invoke(); }; t.Start();
    }

    public static void Apply(TaskbarMode mode)
    {
        if (mode == _applied && _timer != null) return;
        if (!File.Exists(StateFile) && mode != TaskbarMode.Normal)
            try { File.WriteAllText(StateFile, AutoHideState.ToString()); } catch { }
        if (_applied != TaskbarMode.Normal) Restore(false);
        _applied = mode; _peek = false;
        if (mode == TaskbarMode.Hidden) AutoHideState = 1;
        if (_timer == null)
        {
            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
            _timer.Tick += (_, _) => Enforce();
        }
        if (mode == TaskbarMode.Normal) { _timer.Stop(); Restore(); } else { _timer.Start(); Enforce(); }
    }

    // Explorer brings the bar back on its own (Start menu, new windows, restarts), so this repeats.
    static void Enforce()
    {
        foreach (var h in Bars())
        {
            if (_applied == TaskbarMode.Hidden)
            {
                bool vis = Native.IsWindowVisible(h);
                if (vis != _peek) Native.ShowWindow(h, _peek ? 8 : 0);
            }
            else if (_applied == TaskbarMode.Transparent) See(h, Settings.Current.TaskbarOpacity);
        }
    }

    // Windows 11 paints its own taskbar background and ignores the old transparency call,
    // so the whole bar is faded instead. That is the most Windows allows without patching Explorer.
    static void See(IntPtr h, double opacity)
    {
        int ex = Native.GetWindowLong(h, Native.GWL_EXSTYLE); bool layered = (ex & Native.WS_EX_LAYERED) != 0;
        if (opacity >= 1) { if (layered) { Native.SetLayeredWindowAttributes(h, 0, 255, 2); Native.SetWindowLong(h, Native.GWL_EXSTYLE, ex & ~Native.WS_EX_LAYERED); } return; }
        if (!layered) Native.SetWindowLong(h, Native.GWL_EXSTYLE, ex | Native.WS_EX_LAYERED);
        Native.SetLayeredWindowAttributes(h, 0, (byte)Math.Round(255 * opacity), 2);
    }

    /// <summary>Height the visible taskbar takes at the bottom of a monitor, in pixels.</summary>
    public static int HeightOn(Monitor m)
    {
        if (_applied == TaskbarMode.Hidden && !_peek) return 0;
        foreach (var h in Bars())
            if (Native.GetWindowRect(h, out var r) && r.Left >= m.Bounds.Left && r.Right <= m.Bounds.Right && r.Width > r.Height) return Math.Clamp(m.Bounds.Bottom - r.Top, 0, r.Height);
        return 0;
    }

    public static void Restore(bool final = true)
    {
        try
        {
            bool had = File.Exists(StateFile);
            if (had)
            {
                if (int.TryParse(File.ReadAllText(StateFile), out var st)) AutoHideState = st;
                if (final) File.Delete(StateFile);
            }
            foreach (var h in Bars()) { if (had) See(h, 1); Native.ShowWindow(h, 8); }
        }
        catch (Exception e) { Log.Write("Taskbar restore: " + e.Message); }
    }
}

/// <summary>Panels never take focus, so clicks elsewhere are noticed by polling the mouse buttons.</summary>
public static class ClickWatcher
{
    static readonly Dictionary<object, (Func<POINT, bool> Inside, Action Close)> Items = [];
    static DispatcherTimer? _t;
    static bool _down;

    public static void Watch(object key, Func<POINT, bool> inside, Action close)
    {
        Items[key] = (inside, close);
        if (_t == null) { _t = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(25) }; _t.Tick += (_, _) => Poll(); }
        if (!_t.IsEnabled) { _down = Pressed(); _t.Start(); }
    }
    public static void Stop(object key) { Items.Remove(key); if (Items.Count == 0) _t?.Stop(); }

    static bool Pressed() => ((Native.GetAsyncKeyState(1) | Native.GetAsyncKeyState(2)) & 0x8001) != 0;
    static void Poll()
    {
        bool now = Pressed(), esc = (Native.GetAsyncKeyState(0x1B) & 0x8000) != 0;
        if ((now && !_down) || esc)
        {
            var p = Native.Cursor;
            var all = Items.ToArray();
            // A click in a menu counts as inside for the panel that opened it.
            bool inMenu = all.Any(i => i.Key is GlassMenu && i.Value.Inside(p));
            foreach (var (k, v) in all) if (esc || !(v.Inside(p) || inMenu)) v.Close();
        }
        _down = now;
    }
}
