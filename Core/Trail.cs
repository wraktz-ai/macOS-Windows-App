using System.Runtime.InteropServices;

namespace LiquidShell;

/// <summary>
/// Motion blur for every program's windows. While one moves, Windows itself draws faint live copies of it along
/// the path it just took, which add up to the blur a camera would record. It all happens on the graphics card, on a
/// thread of its own, and nothing inside the other programs is touched.
/// </summary>
public static unsafe class Trail
{
    const int Copies = 16;
    static IntPtr _over; static RECT _desk;
    static readonly IntPtr[] _thumbs = new IntPtr[Copies];
    static readonly Dictionary<IntPtr, RECT> Known = []; static readonly HashSet<IntPtr> Away = [];
    /// <summary>For the benchmark: frames drawn, and how many came late.</summary>
    public static int Steps, Late;
    static readonly WndProc Proc = DefWindowProcW; static readonly WinEvent OnEvent = Event;

    static IntPtr _win, _drag; static bool _settle; static RECT _from; static double _began, _movedAt;
    struct Edges { public double L, T, R, B; public Edges(RECT r) { L = r.Left; T = r.Top; R = r.Right; B = r.Bottom; } }
    static Edges _last, _speed; static double _time;
    static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();
    static double Now => Clock.Elapsed.TotalSeconds;
    static double Shutter => Motion.Reduced || !Settings.Current.WindowBlur ? 0 : Math.Clamp(Settings.Current.MotionBlur, 0, 1) / 30;

    public static void Start() => new Thread(Run) { IsBackground = true, Name = "Window blur", Priority = ThreadPriority.AboveNormal }.Start();

    static void Run()
    {
        try
        {
            var name = Marshal.StringToHGlobalUni("LiquidShellTrail"); var inst = GetModuleHandleW(null);
            var c = new WNDCLASSEX { size = sizeof(WNDCLASSEX), proc = Marshal.GetFunctionPointerForDelegate(Proc), inst = inst, name = name };
            RegisterClassExW(ref c);
            // Layered and transparent to the mouse, never focused, and with no picture of its own.
            _over = CreateWindowExW(0x00080000 | 0x20 | 0x80 | 0x08000000 | 0x00200000, "LiquidShellTrail", "", 0x80000000, 0, 0, 1, 1, IntPtr.Zero, IntPtr.Zero, inst, IntPtr.Zero);
            if (_over == IntPtr.Zero) { Log.Write("Window blur: no overlay " + Marshal.GetLastWin32Error()); return; }
            SetLayeredWindowAttributes(_over, 0, 255, 2);
            EnumWindows((h, _) => { if (Fits(h) && Frame(h, out var r)) Known[h] = r; return true; }, IntPtr.Zero);
            foreach (var (a, b) in new (uint, uint)[] { (0x0A, 0x0B), (0x16, 0x17), (0x8001, 0x8002), (0x800B, 0x800B), (0x8018, 0x8018) }) SetWinEventHook(a, b, IntPtr.Zero, OnEvent, 0, 0, 0);
            while (true)
            {
                if (_win == IntPtr.Zero) { if (GetMessageW(out var m, IntPtr.Zero, 0, 0) <= 0) return; DispatchMessageW(ref m); }
                while (PeekMessageW(out var q, IntPtr.Zero, 0, 0, 1)) DispatchMessageW(ref q);
                if (_win == IntPtr.Zero) continue;
                if (DwmFlush() != 0) Thread.Sleep(8);
                Step();
            }
        }
        catch (Exception e) { Log.Write("Window blur: " + e); }
    }

    /// <summary>The part of a window you can see. Windows counts an invisible border into its size.</summary>
    static bool Frame(IntPtr h, out RECT r)
    {
        fixed (RECT* p = &r) return DwmGetWindowAttribute(h, 9, p, sizeof(RECT)) == 0 && r.Width > 0;
    }

    /// <summary>Real program windows only: no menus, tooltips, desktop parts or full screen games.</summary>
    static bool Fits(IntPtr h)
    {
        if (h == _over || GetAncestor(h, 2) != h || !IsWindowVisible(h) || IsIconic(h)) return false;
        long style = GetWindowLongPtrW(h, -16), ex = GetWindowLongPtrW(h, -20);
        if ((style & 0x00C00000) != 0x00C00000 && (style & 0x00040000) == 0 || (ex & 0x08000080) != 0) return false;
        int cloaked = 0; DwmGetWindowAttribute(h, 14, &cloaked, 4); if (cloaked != 0) return false;
        return Frame(h, out var r) && r.Width > 120 && r.Height > 80;
    }

    static void Event(IntPtr hook, uint ev, IntPtr h, int obj, int child, uint thread, uint time)
    {
        try
        {
            if (h == IntPtr.Zero || obj != 0 || child != 0) return;
            switch (ev)
            {
                case 0x0A: _drag = h; if (Shutter > 0) Begin(h, false); return;                      // picked up by its title bar or edge
                case 0x0B: _drag = IntPtr.Zero; if (Frame(h, out var end)) Known[h] = end; return;
                case 0x16: Away.Add(h); if (_win == h) End(); return;                              // minimising has an animation of its own
                case 0x8001: Known.Remove(h); if (!IsWindow(h)) Away.Remove(h); if (_win == h) End(); return;
            }
            if (h == _drag || !Fits(h) || !Frame(h, out var r)) return;
            bool seen = Known.TryGetValue(h, out var was); Known[h] = r;
            if (Shutter == 0) return;
            if (Away.Remove(h)) return;                                                                 // so does coming back
            if (ev is 0x8002 or 0x8018 || !seen)
            {
                // Opened: it grows into place.
                if (_win == h && Now - _began < 0.3) return;
                int dx = r.Width / 12, dy = r.Height / 12; _from = new RECT(r.Left + dx, r.Top + dy, r.Right - dx, r.Bottom - dy); Begin(h, true); return;
            }
            int far = Math.Max(Math.Max(Math.Abs(r.Left - was.Left), Math.Abs(r.Right - was.Right)), Math.Max(Math.Abs(r.Top - was.Top), Math.Abs(r.Bottom - was.Bottom)));
            if (far == 0) return;
            if (_win == h) return;                                                                      // already followed frame by frame
            if (far > 60) { _from = was; Begin(h, true); }                                              // snapped, maximised or put elsewhere
            else Begin(h, false);
        }
        catch (Exception e) { Log.Write("Window blur: " + e.Message); }
    }

    static void Begin(IntPtr h, bool settle)
    {
        if (!Frame(h, out var r)) return;
        if (_win != h)
        {
            End();
            for (int i = 0; i < Copies; i++) if (DwmRegisterThumbnail(_over, h, out _thumbs[i]) != 0) { _thumbs[i] = IntPtr.Zero; _win = h; End(); return; }
            _win = h;
            _desk = new RECT(GetSystemMetrics(76), GetSystemMetrics(77), GetSystemMetrics(76) + GetSystemMetrics(78), GetSystemMetrics(77) + GetSystemMetrics(79));
            // Right above the window that moves, so the dock and anything else on top stays on top.
            SetWindowPos(_over, new IntPtr((GetWindowLongPtrW(h, -20) & 8) != 0 ? -1 : -2), 0, 0, 0, 0, 0x13);      // same layer as the window first
            var above = GetWindow(h, 3); if (above == _over) above = GetWindow(_over, 3);
            SetWindowPos(_over, above, _desk.Left, _desk.Top, _desk.Width, _desk.Height, 0x10 | 0x40);
        }
        _settle = settle; _began = _movedAt = _time = Now; _last = new Edges(r); _speed = default;
    }

    static void End()
    {
        for (int i = 0; i < Copies; i++) if (_thumbs[i] != IntPtr.Zero) { DwmUnregisterThumbnail(_thumbs[i]); _thumbs[i] = IntPtr.Zero; }
        if (_win != IntPtr.Zero) ShowWindow(_over, 0);
        _win = IntPtr.Zero;
    }

    static void Step()
    {
        double now = Now, dt = Math.Max(now - _time, 0.002); _time = now; Steps++; if (dt > 0.02 && now - _began > 0.05) Late++;
        if (Shutter == 0) { End(); return; }
        if (IsIconic(_win) || !IsWindowVisible(_win) || !Frame(_win, out var r)) { End(); return; }
        var e = new Edges(r); double show = 1; Edges back;
        if (_settle)
        {
            // Windows plays its own animation here, so this only smears the arrival and is gone when it ends.
            const double Length = 0.24; double t = (now - _began) / Length; if (t >= 1) { End(); return; }
            double left = Math.Pow(1 - t, 3) * 0.16 * Math.Min(1, Shutter * 60); show = Math.Min(1, t / 0.3);
            back = new Edges { L = (_from.Left - e.L) * left, T = (_from.Top - e.T) * left, R = (_from.Right - e.R) * left, B = (_from.Bottom - e.B) * left };
        }
        else
        {
            var v = new Edges { L = (e.L - _last.L) / dt, T = (e.T - _last.T) / dt, R = (e.R - _last.R) / dt, B = (e.B - _last.B) / dt };
            if (e.L != _last.L || e.T != _last.T || e.R != _last.R || e.B != _last.B) _movedAt = now;
            _last = e; _speed = new Edges { L = (_speed.L + v.L) / 2, T = (_speed.T + v.T) / 2, R = (_speed.R + v.R) / 2, B = (_speed.B + v.B) / 2 };
            if (now - _movedAt > 0.15 && _win != _drag) { End(); return; }
            double s = Shutter * 1.5; back = new Edges { L = -_speed.L * s, T = -_speed.T * s, R = -_speed.R * s, B = -_speed.B * s };
        }
        Draw(e, back, show);
    }

    static void Draw(Edges e, Edges back, double show)
    {
        double far = Math.Max(Math.Max(Math.Abs(back.L), Math.Abs(back.R)), Math.Max(Math.Abs(back.T), Math.Abs(back.B))), k = far > 110 ? 110 / far : 1; bool any = far > 1.2 && show > 0.02;
        // The nearest copy is drawn first at 1/2, the next at 1/3 and so on: every copy ends up weighing the same.
        for (int i = 0; i < Copies; i++)
        {
            double u = k * (i + 1) / Copies;
            var p = new Props { flags = 1 | 4 | 8 | 16, opacity = (byte)Math.Round(255.0 / (i + 2) * show), visible = any ? 1 : 0, client = 0 };
            p.dest = new RECT((int)Math.Round(e.L + back.L * u) - _desk.Left, (int)Math.Round(e.T + back.T * u) - _desk.Top, (int)Math.Round(e.R + back.R * u) - _desk.Left, (int)Math.Round(e.B + back.B * u) - _desk.Top);
            if (DwmUpdateThumbnailProperties(_thumbs[i], ref p) != 0) { End(); return; }
        }
    }

    delegate IntPtr WndProc(IntPtr h, uint m, IntPtr w, IntPtr l);
    delegate void WinEvent(IntPtr hook, uint ev, IntPtr h, int obj, int child, uint thread, uint time);
    delegate bool EnumProc(IntPtr h, IntPtr l);
    [StructLayout(LayoutKind.Sequential)] struct WNDCLASSEX { public int size; public uint style; public IntPtr proc; public int a, b; public IntPtr inst, icon, cursor, back, menu, name, small; }
    [StructLayout(LayoutKind.Sequential)] struct MSG { public IntPtr h; public uint m; public IntPtr w, l; public uint t; public POINT p; public uint x; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] struct Props { public uint flags; public RECT dest, source; public byte opacity; public int visible, client; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr DefWindowProcW(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll", SetLastError = true)] static extern ushort RegisterClassExW(ref WNDCLASSEX c);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateWindowExW(uint ex, string c, string n, uint s, int x, int y, int w, int h, IntPtr p, IntPtr m, IntPtr i, IntPtr l);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandleW(string? n);
    [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr h, uint k, byte a, uint f);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc p, IntPtr l);
    [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint a, uint b, IntPtr m, WinEvent p, uint pid, uint tid, uint f);
    [DllImport("user32.dll")] static extern int GetMessageW(out MSG m, IntPtr h, uint a, uint b);
    [DllImport("user32.dll")] static extern bool PeekMessageW(out MSG m, IntPtr h, uint a, uint b, uint r);
    [DllImport("user32.dll")] static extern IntPtr DispatchMessageW(ref MSG m);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint f);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] static extern long GetWindowLongPtrW(IntPtr h, int i);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint c);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int t, uint f);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int c);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int i);
    [DllImport("dwmapi.dll")] static extern int DwmFlush();
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int a, void* v, int n);
    [DllImport("dwmapi.dll")] static extern int DwmRegisterThumbnail(IntPtr d, IntPtr s, out IntPtr t);
    [DllImport("dwmapi.dll")] static extern int DwmUnregisterThumbnail(IntPtr t);
    [DllImport("dwmapi.dll")] static extern int DwmUpdateThumbnailProperties(IntPtr t, ref Props p);
}
