using System.Windows.Media.Imaging;

namespace LiquidShell;

/// <summary>Keeps a blurred copy of the pixels behind one window, for the glass shader to refract.</summary>
public sealed unsafe class Backdrop : IDisposable
{
    public readonly ImageBrush Brush = new() { Stretch = Stretch.Fill };
    public double Luma { get; private set; } = 0.3;
    public event Action? Frame;
    public int FramesDelivered { get; private set; }
    public string Name = "";
    /// <summary>Shortest time between updates in ms; panels that only need the brightness set it high.</summary>
    public double MinInterval;
    int _captures; double _msGrab, _msWork, _msWait, _msUi;

    /// <summary>Writes frame rates and timings for every visible panel to the log.</summary>
    public static void Measure(double seconds)
    {
        Backdrop[] l; lock (All) l = All.Where(b => b._active).ToArray();
        foreach (var b in l) { b._captures = b.FramesDelivered = 0; b._msGrab = b._msWork = b._msWait = b._msUi = 0; }
        int drawn = 0, late = 0; double worst = 0; TimeSpan last = default; EventHandler h = (_, e) => { var now = ((RenderingEventArgs)e).RenderingTime; if (now != last) { double gap = last == default ? 0 : (now - last).TotalMilliseconds; if (gap > 25) late++; worst = Math.Max(worst, gap); last = now; drawn++; } };
        CompositionTarget.Rendering += h; var sw = System.Diagnostics.Stopwatch.StartNew();
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
        t.Tick += (_, _) =>
        {
            t.Stop();
            CompositionTarget.Rendering -= h; double s = sw.Elapsed.TotalSeconds;
            Log.Write($"UI redraws {drawn / s:0} per second, {late} late frames, longest gap {worst:0} ms");
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); using var me = System.Diagnostics.Process.GetCurrentProcess();
            Log.Write($"Memory {GC.GetTotalMemory(false) >> 20} MB managed, {me.PrivateMemorySize64 >> 20} MB in all, {Native.GetGuiResources(me.Handle, 0)} graphics objects, {ShellWindow.Alive()} panels alive of {Application.Current.Windows.Count} open");
            foreach (var b in l) { double n = Math.Max(1, b._captures), f = Math.Max(1, b.FramesDelivered); Log.Write($"{b.Name,-16} {b.Region.Width}x{b.Region.Height}  tries {b._captures / s:0}/s  shown {b.FramesDelivered / s:0} fps  grab {b._msGrab / n:0.0} ms  blur {b._msWork / n:0.0} ms  queue {b._msWait / f:0.0} ms  upload {b._msUi / f:0.0} ms"); }
        };
        t.Start();
    }

    readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    readonly object _gate = new();
    RECT _region;
    volatile bool _active, _dirty = true, _disposed;
    volatile string _screen = "";
    int _working; double _lastMs;
    int _pending;
    long _due;
    int _still;
    ulong _hash;
    IntPtr _dc, _bmp, _old, _bits;
    int _w, _h;
    int[] _a = [], _b = [];
    WriteableBitmap? _wb;

    public RECT Region { get { lock (_gate) return _region; } set { lock (_gate) _region = value; _screen = Screens.At(new POINT { X = (value.Left + value.Right) / 2, Y = (value.Top + value.Bottom) / 2 }).Device; _dirty = true; } }
    public bool Active { get => _active; set { _active = value; if (value) { _dirty = true; Wake.Set(); Duplicator.Wake(); } } }
    public void Invalidate() { _dirty = true; Wake.Set(); Duplicator.Wake(); }

    // ---------------------------------------------------------------- one capture thread for every window
    static readonly List<Backdrop> All = [];
    static readonly AutoResetEvent Wake = new(false);
    static Thread? _thread;
    /// <summary>Holds the last frame, so the panels can be made visible to a screenshot without seeing themselves.</summary>
    public static volatile bool Frozen;

    public Backdrop()
    {
        lock (All)
        {
            All.Add(this);
            if (_thread == null)
            {
                _thread = new Thread(Loop) { IsBackground = true, Name = "Backdrop", Priority = ThreadPriority.BelowNormal };
                _thread.Start();
            }
        }
    }

    // ---------------------------------------------------------------- GPU path, driven by Duplicator
    public static Backdrop[] On(string device) { lock (All) return All.Where(b => b._active && !b._disposed && b._screen == device).ToArray(); }
    static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();

    /// <summary>Whether this panel should take the current screen image.</summary>
    public bool Wants(bool fresh)
    {
        if ((!fresh && !_dirty) || Volatile.Read(ref _working) != 0 || Volatile.Read(ref _pending) != 0) { _dirty |= fresh; return false; }
        double now = Clock.Elapsed.TotalMilliseconds; int fps = Settings.Current.GlassFps;
        if (now - _lastMs < MinInterval) { _dirty = true; return false; }
        if (fps < 60 && now - _lastMs < 1000.0 / fps - 4) { _dirty = true; return false; }
        _lastMs = now; return true;
    }

    /// <summary>Copies the pixels out quickly, then blurs on a pool thread so panels never wait for each other.</summary>
    public void Load(RECT r, byte* src, int pitch)
    {
        _dirty = false; Interlocked.Exchange(ref _working, 1);
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        int w = r.Width, h = r.Height;
        lock (_buffer)
        {
            if (_disposed) { Interlocked.Exchange(ref _working, 0); return; }
            Allocate(w, h);
            for (int y = 0; y < h; y++) Buffer.MemoryCopy(src + (long)y * pitch, (byte*)_bits + (long)y * w * 4, w * 4, w * 4);
        }
        ThreadPool.UnsafeQueueUserWorkItem(_ =>
        {
            try { lock (_buffer) if (!_disposed) Process(w, h, t0, false); }
            catch (Exception e) { Log.Write("Backdrop: " + e.Message); }
            finally { Interlocked.Exchange(ref _working, 0); }
        }, null);
    }
    readonly object _buffer = new();

    public static void InvalidateAll() { lock (All) foreach (var b in All) b._dirty = true; Wake.Set(); Duplicator.Wake(); }

    static void Loop()
    {
        while (true)
        {
            Backdrop[] list;
            lock (All) list = All.ToArray();
            long next = Environment.TickCount64 + 250;
            foreach (var b in list)
            {
                if (!b._active || b._disposed || Frozen) continue;
                if (!Settings.Current.ShowInCaptures && Duplicator.For(b._screen) != null) continue;
                long now = Environment.TickCount64;
                if (now >= b._due || b._dirty)
                {
                    try { b.Capture(); } catch (Exception e) { Log.Write("Backdrop: " + e.Message); b._due = now + 1000; b._dirty = false; }
                }
                next = Math.Min(next, b._due);
            }
            Wake.WaitOne((int)Math.Clamp(next - Environment.TickCount64, 2, 250));
        }
    }

    void Capture()
    {
        var s = Settings.Current;
        long started = Environment.TickCount64;
        bool force = _dirty; _dirty = false;
        RECT r; lock (_gate) r = _region;
        int w = r.Width, h = r.Height;
        if (w < 4 || h < 4) { _due = started + 200; return; }
        if (Volatile.Read(ref _pending) != 0) { _due = started + 8; _dirty |= force; return; }

        lock (_buffer)
        {
        if (_disposed) return;
        Allocate(w, h);
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        if (s.ShowInCaptures) Wallpaper.Copy(r, (int*)_bits);
        else
        {
            var screen = Native.GetDC(IntPtr.Zero);
            bool ok = Native.BitBlt(_dc, 0, 0, w, h, screen, r.Left, r.Top, 0x00CC0020);
            Native.ReleaseDC(IntPtr.Zero, screen);
            if (!ok) { _due = started + 500; return; }   // secure desktop, sleep, or display change
        }

        bool same = !Process(w, h, t0, force);
        _still = same ? _still + 1 : 0;
        _due = started + (s.ShowInCaptures ? 1000 : _still > 30 ? 120 : 1000 / Math.Clamp(s.GlassFps, 5, 60));
        }
    }

    /// <summary>Blur the grabbed pixels and hand them to the UI. False when nothing behind the panel changed.</summary>
    bool Process(int w, int h, long t0, bool force)
    {
        long t1 = System.Diagnostics.Stopwatch.GetTimestamp(); _captures++; _msGrab += Ms(t0, t1);
        ulong hash = 14695981039346656037;
        var q = (ulong*)_bits;
        for (int i = 0, n = w * h / 2; i < n; i++) hash = (hash ^ q[i]) * 1099511628211;
        bool same = hash == _hash;
        _hash = hash;
        double blur = Settings.Current.Blur;
        // Large panels are blurred at a quarter size: the result looks the same once it is soft, for a fraction of the work.
        int f = w * h > 260_000 && blur >= 3 ? 4 : 2, hw = w / f, hh = h / f;
        if (same && !force && blur == _blur && hw * hh == _a.Length) return false;
        _blur = blur;
        if (_a.Length != hw * hh) { _a = new int[hw * hh]; _b = new int[hw * hh]; }
        double luma = Downsample((int*)_bits, w, f, hw, hh, _a);
        int radius = (int)Math.Round(blur * 0.64 / f); if (blur >= 1.2) radius = Math.Max(1, radius);
        for (int pass = 0; pass < (radius > 0 ? 2 : 0); pass++) { Box(_a, _b, hw, hh, radius); Box(_b, _a, hh, hw, radius); }
        long t2 = System.Diagnostics.Stopwatch.GetTimestamp(); _msWork += Ms(t1, t2);
        Interlocked.Exchange(ref _pending, 1);
        _ui.BeginInvoke(DispatcherPriority.Render, () =>
        {
            try
            {
                if (_disposed) return;
                long t3 = System.Diagnostics.Stopwatch.GetTimestamp(); _msWait += Ms(t2, t3);
                if (_wb == null || _wb.PixelWidth != hw || _wb.PixelHeight != hh)
                {
                    _wb = new WriteableBitmap(hw, hh, 96, 96, PixelFormats.Bgr32, null);
                    Brush.ImageSource = _wb;
                }
                _wb.WritePixels(new Int32Rect(0, 0, hw, hh), _a, hw * 4, 0);
                Luma = luma;
                FramesDelivered++;
                Frame?.Invoke();
                _msUi += Ms(t3, System.Diagnostics.Stopwatch.GetTimestamp());
            }
            finally { Interlocked.Exchange(ref _pending, 0); }
        });
        return true;
    }

    double _blur = -1;
    static double Ms(long a, long b) => (b - a) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;

    static double Downsample(int* src, int w, int f, int hw, int hh, int[] dst)
    {
        long sum = 0;
        fixed (int* d = dst)
            for (int y = 0; y < hh; y++)
            {
                // Two samples each way are enough at either size, because the blur that follows covers the rest.
                byte* p = (byte*)(src + (long)y * f * w), q = p + (long)w * 2 * f; int half = f * 2, step = f * 4;
                int* o = d + y * hw;
                for (int x = 0; x < hw; x++, p += step, q += step)
                {
                    int b = (p[0] + p[half] + q[0] + q[half]) >> 2, g = (p[1] + p[half + 1] + q[1] + q[half + 1]) >> 2, r = (p[2] + p[half + 2] + q[2] + q[half + 2]) >> 2;
                    o[x] = b | g << 8 | r << 16;
                    sum += b + g * 7 + r * 2;
                }
            }
        return sum / (10.0 * 255 * hw * hh);
    }

    // Horizontal box blur that writes transposed, so two calls blur both axes.
    // The three colour sums share one 64-bit integer, 21 bits apart, which keeps the inner loop to a few additions.
    static void Box(int[] src, int[] dst, int w, int h, int r)
    {
        const ulong M = 0x1FFFFF;
        ulong mul = (ulong)((1 << 16) / (r * 2 + 1) + 1);
        static ulong Spread(int c) => (uint)c & 0xFFu | (ulong)((uint)c & 0xFF00u) << 13 | (ulong)((uint)c & 0xFF0000u) << 26;
        fixed (int* s0 = src, d0 = dst)
            for (int y = 0; y < h; y++)
            {
                int* s = s0 + y * w, d = d0 + y; ulong sum = 0;
                for (int i = -r; i <= r; i++) sum += Spread(s[Math.Clamp(i, 0, w - 1)]);
                for (int x = 0; x < w; x++, d += h)
                {
                    *d = (int)((sum & M) * mul >> 16 | ((sum >> 21 & M) * mul >> 16) << 8 | ((sum >> 42) * mul >> 16) << 16);
                    int add = x + r + 1, off = x - r;
                    sum += Spread(s[add < w ? add : w - 1]) - Spread(s[off > 0 ? off : 0]);
                }
            }
    }

    void Allocate(int w, int h)
    {
        if (_w == w && _h == h) return;
        Free();
        var bi = new Native.BITMAPINFO { size = 40, width = w, height = -h, planes = 1, bits = 32 };
        _dc = Native.CreateCompatibleDC(IntPtr.Zero);
        _bmp = Native.CreateDIBSection(_dc, ref bi, 0, out _bits, IntPtr.Zero, 0);
        if (_bmp == IntPtr.Zero) { Native.DeleteDC(_dc); _dc = IntPtr.Zero; throw new InvalidOperationException("no capture surface"); }
        _old = Native.SelectObject(_dc, _bmp);
        _w = w; _h = h;
    }

    void Free()
    {
        if (_dc == IntPtr.Zero) return;
        Native.SelectObject(_dc, _old); Native.DeleteObject(_bmp); Native.DeleteDC(_dc);
        _dc = IntPtr.Zero; _w = _h = 0;
    }

    public void Dispose()
    {
        _disposed = true; _active = false; lock (All) All.Remove(this);
        // A capture may still be using the bitmap on another thread. Wait for it there, not on the interface thread.
        ThreadPool.UnsafeQueueUserWorkItem(_ => { lock (_buffer) Free(); }, null);
    }
}

/// <summary>Desktop wallpaper pixels, used as the glass source when panels must appear in screenshots.</summary>
public static unsafe class Wallpaper
{
    static readonly object Gate = new();
    static readonly List<(RECT Area, int[] Pixels)> Cache = [];
    public static bool Ready { get; private set; }

    /// <summary>Reads the wallpaper again, but only while something uses it: decoding it takes a moment and a lot of memory.</summary>
    public static void Refresh()
    {
        Ready = Settings.Current.ShowInCaptures;
        if (!Ready) { lock (Gate) Cache.Clear(); return; }
        var fresh = new List<(RECT, int[])>();
        BitmapSource? img = null;
        var themes = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Windows\Themes\TranscodedWallpaper");
        var reg = Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\Desktop", "WallPaper", null) as string;
        foreach (var f in new[] { themes, reg })
        {
            if (string.IsNullOrEmpty(f) || !File.Exists(f)) continue;
            try
            {
                using var fs = File.OpenRead(f);
                img = BitmapDecoder.Create(fs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
                break;
            }
            catch (Exception e) { Log.Write("Wallpaper: " + e.Message); }
        }
        foreach (var m in Screens.All())
        {
            int w = m.Bounds.Width, h = m.Bounds.Height;
            var v = new DrawingVisual();
            using (var dc = v.RenderOpen())
            {
                dc.DrawRectangle(Brushes.Black, null, new Rect(0, 0, w, h));
                if (img != null)
                {
                    double k = Math.Max((double)w / img.PixelWidth, (double)h / img.PixelHeight);
                    double iw = img.PixelWidth * k, ih = img.PixelHeight * k;
                    dc.DrawImage(img, new Rect((w - iw) / 2, (h - ih) / 2, iw, ih));
                }
            }
            var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(v);
            var px = new int[w * h];
            rtb.CopyPixels(px, w * 4, 0);
            fresh.Add((m.Bounds, px));
        }
        lock (Gate) { Cache.Clear(); Cache.AddRange(fresh); }
    }

    public static void Copy(RECT r, int* dst)
    {
        lock (Gate)
        {
            int w = r.Width, h = r.Height;
            new Span<int>(dst, w * h).Fill(0x202028);
            foreach (var (a, px) in Cache)
            {
                int x0 = Math.Max(r.Left, a.Left), x1 = Math.Min(r.Right, a.Right);
                if (x1 <= x0) continue;
                for (int y = Math.Max(r.Top, a.Top); y < Math.Min(r.Bottom, a.Bottom); y++)
                    px.AsSpan((y - a.Top) * a.Width + x0 - a.Left, x1 - x0).CopyTo(new Span<int>(dst + (y - r.Top) * w + x0 - r.Left, x1 - x0));
            }
        }
    }
}
