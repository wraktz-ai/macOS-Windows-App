using System.Runtime.InteropServices;

namespace LiquidShell;

/// <summary>
/// One GPU screen capture per monitor, shared by every glass panel on it. It wakes when the screen changes,
/// so it keeps up with the display's refresh rate and costs almost nothing while the picture is still.
/// </summary>
public sealed unsafe class Duplicator
{
    static readonly Dictionary<string, Duplicator> All = [];

    /// <summary>Null when this monitor cannot be duplicated; callers then use the slower GDI copy.</summary>
    public static Duplicator? For(string device)
    {
        if (device == "") return null;
        lock (All)
        {
            if (!All.TryGetValue(device, out var d)) { All[device] = d = new Duplicator(device); new Thread(d.Run) { IsBackground = true, Name = "Capture " + device }.Start(); }
            return d._ok ? d : null;
        }
    }

    readonly string _device;
    volatile bool _ok = true;          // optimistic, so panels do not flash through the slow path at startup
    void* _dev, _ctx, _dup, _desk;
    RECT _area; int _w, _h; bool _have;
    readonly Dictionary<Backdrop, (IntPtr Tex, int W, int H)> _staging = [];

    readonly List<(Backdrop B, IntPtr Tex, RECT R)> _ready = [];

    Duplicator(string device) => _device = device;

    readonly AutoResetEvent _wake = new(false);
    public static void Wake() { lock (All) foreach (var d in All.Values) d._wake.Set(); }

    void Run()
    {
        int fails = 0; long idle = Environment.TickCount64;
        while (true)
        {
            try
            {
                var mine = Backdrop.On(_device);
                if (mine.Length == 0 || Backdrop.Frozen || Settings.Current.ShowInCaptures)
                {
                    _have = false;
                    // Let go of the screen when nothing is showing, so full screen games run untouched.
                    if (_dup != null && Environment.TickCount64 - idle > 2000) Close();
                    _wake.WaitOne(Backdrop.Frozen ? 10 : 500);
                    continue;
                }
                idle = Environment.TickCount64;
                if (_dup == null) { Open(); fails = 0; _ok = true; }
                Step(mine);
            }
            catch (Exception e)
            {
                Close();
                // Losing the duplication is normal on display changes, the lock screen and full screen games.
                if (++fails == 6) { _ok = false; Log.Write($"GPU capture unavailable on {_device}, using the slower method: {e.Message}"); }
                Thread.Sleep(fails < 6 ? 150 : 3000);
            }
        }
    }

    void Step(Backdrop[] mine)
    {
        FRAME f; void* res = null;
        int hr = ((delegate* unmanaged<void*, uint, FRAME*, void**, int>)V(_dup, 8))(_dup, 12, &f, &res);
        bool fresh = false;
        if (hr == 0)
        {
            try
            {
                if (f.LastPresent != 0 || !_have)      // 0 means only the mouse pointer moved
                {
                    var iid = new Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c"); void* tex;
                    Check(((delegate* unmanaged<void*, Guid*, void**, int>)V(res, 0))(res, &iid, &tex));
                    ((delegate* unmanaged<void*, void*, void*, void>)V(_ctx, 47))(_ctx, _desk, tex);
                    Release(ref tex); fresh = _have = true;
                }
            }
            finally { Release(ref res); ((delegate* unmanaged<void*, int>)V(_dup, 14))(_dup); }
        }
        else if (hr != unchecked((int)0x887A0027)) Check(hr);
        if (!_have || Backdrop.Frozen) return;

        // Queue every copy first, then read them back, so the GPU works while the CPU waits once.
        var ready = _ready; ready.Clear();
        var box = stackalloc uint[6];
        foreach (var b in mine)
        {
            if (!b.Wants(fresh)) continue;
            var r = b.Region; int w = r.Width, h = r.Height;
            if (w < 4 || h < 4) continue;
            if (!_staging.TryGetValue(b, out var s) || s.W != w || s.H != h)
            {
                if (s.Tex != IntPtr.Zero) { void* old = (void*)s.Tex; Release(ref old); }
                _staging[b] = s = ((IntPtr)Texture(w, h, 3, 0, 0x20000), w, h);
            }
            int l = Math.Clamp(r.Left - _area.Left, 0, _w), t = Math.Clamp(r.Top - _area.Top, 0, _h), rr = Math.Clamp(r.Right - _area.Left, 0, _w), bb = Math.Clamp(r.Bottom - _area.Top, 0, _h);
            if (rr <= l || bb <= t) continue;
            box[0] = (uint)l; box[1] = (uint)t; box[2] = 0; box[3] = (uint)rr; box[4] = (uint)bb; box[5] = 1;
            ((delegate* unmanaged<void*, void*, uint, uint, uint, uint, void*, uint, uint*, void>)V(_ctx, 46))(_ctx, (void*)s.Tex, 0, (uint)(l + _area.Left - r.Left), (uint)(t + _area.Top - r.Top), 0, _desk, 0, box);
            ready.Add((b, s.Tex, r));
        }
        foreach (var (b, tex, r) in ready)
        {
            MAPPED m;
            Check(((delegate* unmanaged<void*, void*, uint, uint, uint, MAPPED*, int>)V(_ctx, 14))(_ctx, (void*)tex, 0, 1, 0, &m));
            b.Load(r, (byte*)m.Data, (int)m.Pitch);
            ((delegate* unmanaged<void*, void*, uint, void>)V(_ctx, 15))(_ctx, (void*)tex, 0);
        }
        if (_staging.Count > mine.Length) foreach (var gone in _staging.Keys.Except(mine).ToList()) { void* t = (void*)_staging[gone].Tex; Release(ref t); _staging.Remove(gone); }
    }

    // ---------------------------------------------------------------- set-up
    void Open()
    {
        var fid = new Guid("770aae78-f26f-4dba-a829-253c83d1b387"); void* fac, ad, op;
        Check(CreateDXGIFactory1(&fid, &fac));
        try
        {
            for (uint i = 0; ((delegate* unmanaged<void*, uint, void**, int>)V(fac, 12))(fac, i, &ad) == 0; i++)
                try
                {
                    for (uint j = 0; ((delegate* unmanaged<void*, uint, void**, int>)V(ad, 7))(ad, j, &op) == 0; j++)
                        try { if (TryOutput(ad, op)) return; } finally { Release(ref op); }
                }
                finally { Release(ref ad); }
        }
        finally { Release(ref fac); }
        throw new InvalidOperationException("display not found");
    }

    bool TryOutput(void* adapter, void* output)
    {
        OUTPUT d; Check(((delegate* unmanaged<void*, OUTPUT*, int>)V(output, 7))(output, &d));
        if (new string(d.Name) != _device) return false;
        if (d.Rotation > 1) throw new NotSupportedException("rotated display");
        void* dev, ctx, o1, dup; int level;
        Check(D3D11CreateDevice(adapter, 0, null, 0x20, null, 0, 7, &dev, &level, &ctx));
        _dev = dev; _ctx = ctx;
        var iid = new Guid("00cddea8-939b-4b83-a340-a685226666cc");
        Check(((delegate* unmanaged<void*, Guid*, void**, int>)V(output, 0))(output, &iid, &o1));
        try { Check(((delegate* unmanaged<void*, void*, void**, int>)V(o1, 22))(o1, _dev, &dup)); } finally { Release(ref o1); }
        _dup = dup; _area = d.Desktop; _w = _area.Width; _h = _area.Height; _have = false;
        _desk = Texture(_w, _h, 0, 8, 0);
        return true;
    }

    void* Texture(int w, int h, uint usage, uint bind, uint cpu)
    {
        var d = stackalloc uint[11] { (uint)w, (uint)h, 1, 1, 87, 1, 0, usage, bind, cpu, 0 }; void* t;
        Check(((delegate* unmanaged<void*, uint*, void*, void**, int>)V(_dev, 5))(_dev, d, null, &t));
        return t;
    }

    void Close()
    {
        foreach (var s in _staging.Values) { void* t = (void*)s.Tex; Release(ref t); }
        _staging.Clear(); _have = false;
        Release(ref _desk); Release(ref _dup); Release(ref _ctx); Release(ref _dev);
    }

    static void* V(void* o, int slot) => (*(void***)o)[slot];
    static void Release(ref void* o) { if (o != null) ((delegate* unmanaged<void*, uint>)V(o, 2))(o); o = null; }
    static void Check(int hr) { if (hr < 0) throw new COMException($"0x{hr:X8}", hr); }

    [StructLayout(LayoutKind.Sequential)] struct FRAME { public long LastPresent, LastMouse; public uint Accumulated; public int Coalesced, Protected, X, Y, Visible; public uint Meta, Shape; }
    [StructLayout(LayoutKind.Sequential)] struct MAPPED { public void* Data; public uint Pitch, Depth; }
    [StructLayout(LayoutKind.Sequential)] struct OUTPUT { public fixed char Name[32]; public RECT Desktop; public int Attached; public uint Rotation; public IntPtr Monitor; }
    [DllImport("dxgi.dll")] static extern int CreateDXGIFactory1(Guid* iid, void** f);
    [DllImport("d3d11.dll")] static extern int D3D11CreateDevice(void* adapter, int type, void* sw, uint flags, void* levels, uint n, uint sdk, void** dev, int* level, void** ctx);
}
