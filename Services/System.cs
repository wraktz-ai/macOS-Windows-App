using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Windows.Devices.Radios;

namespace LiquidShell;

public static class Countdown
{
    static DateTime _end; static TimeSpan _left;
    public static bool Active { get; private set; }
    public static bool Paused { get; private set; }
    public static TimeSpan Total { get; private set; }
    public static event Action? Changed;
    public static event Action? Finished;
    static readonly DispatcherTimer T = new() { Interval = TimeSpan.FromMilliseconds(250) };
    static Countdown() => T.Tick += (_, _) => { if (Active && !Paused && Left <= TimeSpan.Zero) { Stop(); Finished?.Invoke(); System.Media.SystemSounds.Exclamation.Play(); } };

    // Round up so a fresh 5 minute timer reads 5:00, not 4:59.
    public static TimeSpan Left { get { var l = Paused ? _left : _end - DateTime.Now; return l < TimeSpan.Zero ? TimeSpan.Zero : l; } }
    public static TimeSpan Shown => TimeSpan.FromSeconds(Math.Ceiling(Left.TotalSeconds));
    public static void Start(TimeSpan t) { Total = t; _end = DateTime.Now + t; Active = true; Paused = false; T.Start(); Changed?.Invoke(); }
    public static void Add(TimeSpan t) { if (!Active) { Start(t); return; } Total += t; if (Paused) _left += t; else _end += t; Changed?.Invoke(); }
    public static void Toggle() { if (Paused) { _end = DateTime.Now + _left; Paused = false; } else { _left = Left; Paused = true; } Changed?.Invoke(); }
    public static void Stop() { Active = Paused = false; T.Stop(); Changed?.Invoke(); }
}

public static class Stats
{
    static long _idle, _all, _rx, _tx, _at;
    public static double Cpu { get; private set; }
    public static double Ram { get; private set; }
    public static double RamUsedGb { get; private set; }
    public static double Down { get; private set; }
    public static double Up { get; private set; }

    public static void Sample()
    {
        if (Native.GetSystemTimes(out var i, out var k, out var u))
        {
            long all = k + u;
            if (_all != 0 && all > _all) Cpu = Math.Clamp(1 - (i - _idle) / (double)(all - _all), 0, 1);
            _idle = i; _all = all;
        }
        var m = new Native.MEMORYSTATUSEX { length = 64 };
        if (Native.GlobalMemoryStatusEx(ref m)) { Ram = m.load / 100.0; RamUsedGb = (m.total - m.avail) / 1073741824.0; }
        try
        {
            long rx = 0, tx = 0, now = Environment.TickCount64;
            foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
                if (n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211)
                { var s = n.GetIPStatistics(); rx += s.BytesReceived; tx += s.BytesSent; }
            if (_at != 0 && now > _at) { Down = Math.Max(0, rx - _rx) * 1000.0 / (now - _at); Up = Math.Max(0, tx - _tx) * 1000.0 / (now - _at); }
            _rx = rx; _tx = tx; _at = now;
        }
        catch { }
    }
    public static string Speed(double b) => b >= 1048576 ? $"{b / 1048576:0.0} MB/s" : $"{b / 1024:0} KB/s";
}

public static class Pc
{
    // ---- Wi-Fi and Bluetooth
    static List<Radio> _radios = [];
    public static event Action? RadiosChanged;
    public static async void StartRadios()
    {
        var ui = Dispatcher.CurrentDispatcher;
        try
        {
            await Radio.RequestAccessAsync();
            _radios = (await Radio.GetRadiosAsync()).Where(r => r.Kind is RadioKind.WiFi or RadioKind.Bluetooth).ToList();
            foreach (var r in _radios) r.StateChanged += (_, _) => ui.BeginInvoke(() => RadiosChanged?.Invoke());
            RadiosChanged?.Invoke();
        }
        catch (Exception e) { Log.Write("Radios: " + e.Message); }
    }
    /// <summary>Null when this PC has no such radio.</summary>
    public static bool? RadioOn(RadioKind k) { var l = _radios.Where(r => r.Kind == k).ToList(); return l.Count == 0 ? null : l.Any(r => r.State == RadioState.On); }
    public static async void ToggleRadio(RadioKind k)
    {
        bool on = RadioOn(k) == true;
        foreach (var r in _radios.Where(r => r.Kind == k))
            try { var a = await r.SetStateAsync(on ? RadioState.Off : RadioState.On); if (a != RadioAccessStatus.Allowed) Log.Write($"{k}: {a}"); }
            catch (Exception e) { Log.Write($"{k}: {e.Message}"); }
        RadiosChanged?.Invoke();
    }
    // Both lookups can take many milliseconds, so the UI only ever reads the last answer.
    static string _net = ""; static bool _wired; static int _netBusy; static long _netAt;
    public static string Network() { RefreshNet(); return _net; }
    public static bool OnEthernet() => _wired;
    static void RefreshNet()
    {
        if (_net != "" && Environment.TickCount64 - _netAt < 4000 || Interlocked.Exchange(ref _netBusy, 1) == 1) return;
        _netAt = Environment.TickCount64;
        Task.Run(() => { try { _wired = ReadEthernet(); _net = ReadNetwork(); } finally { Interlocked.Exchange(ref _netBusy, 0); } });
    }
    static string ReadNetwork()
    {
        try { return Windows.Networking.Connectivity.NetworkInformation.GetInternetConnectionProfile()?.ProfileName ?? "Offline"; } catch { return "Offline"; }
    }
    static bool ReadEthernet()
    {
        try { return Windows.Networking.Connectivity.NetworkInformation.GetInternetConnectionProfile()?.NetworkAdapter.IanaInterfaceType == 6; } catch { return false; }
    }

    // ---- Brightness over DDC/CI. Monitors answer slowly, so it all runs off the UI thread and only the newest value is sent.
    public static double Brightness { get; private set; } = -1;   // -1: not supported
    static double _want = -1; static int _busy;
    public static event Action? BrightnessChanged;
    public static void ReadBrightness(IntPtr monitor)
    {
        var ui = Dispatcher.CurrentDispatcher;
        Task.Run(() =>
        {
            double v = -1;
            WithMonitor(monitor, h => { if (Native.GetMonitorBrightness(h, out var min, out var cur, out var max) && max > min) v = (cur - min) / (double)(max - min); });
            Brightness = v;
            ui.BeginInvoke(() => BrightnessChanged?.Invoke());
        });
    }
    public static void SetBrightness(IntPtr monitor, double v)
    {
        Brightness = v; _want = v;
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        Task.Run(() =>
        {
            try
            {
                double sent = -1;
                while (Math.Abs(sent - _want) > 0.004)
                {
                    sent = _want;
                    WithMonitor(monitor, h => { if (Native.GetMonitorBrightness(h, out var min, out _, out var max)) Native.SetMonitorBrightness(h, (uint)Math.Round(min + (max - min) * sent)); });
                }
            }
            finally { Interlocked.Exchange(ref _busy, 0); }
        });
    }
    static void WithMonitor(IntPtr m, Action<IntPtr> f)
    {
        if (!Native.GetNumberOfPhysicalMonitorsFromHMONITOR(m, out uint n) || n == 0) return;
        var a = new Native.PHYSICAL_MONITOR[n];
        if (!Native.GetPhysicalMonitorsFromHMONITOR(m, n, a)) return;
        try { f(a[0].h); } finally { Native.DestroyPhysicalMonitors(n, a); }
    }

    // ---- Appearance, power, shell
    public static void ToggleDark()
    {
        int v = Theme.SystemDark ? 1 : 0;
        const string k = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        Registry.SetValue(k, "AppsUseLightTheme", v); Registry.SetValue(k, "SystemUsesLightTheme", v);
        Task.Run(() => Native.SendMessageTimeout(0xffff, 0x1A, IntPtr.Zero, "ImmersiveColorSet", 2, 300, out _));
    }
    public static bool Awake { get; private set; }
    public static void ToggleAwake() { Awake = !Awake; Native.SetThreadExecutionState(Awake ? 0x80000003 : 0x80000000); }

    public static void Open(string target, string args = "")
    {
        try { Process.Start(new ProcessStartInfo(target, args) { UseShellExecute = true }); }
        catch (Exception e) { Log.Write($"Open {target}: {e.Message}"); }
    }
    public static void Sleep() => System.Windows.Forms.Application.SetSuspendState(System.Windows.Forms.PowerState.Suspend, false, false);
    public static bool Confirm(string text, string yes)
    {
        var d = new ConfirmWindow(text, yes); d.ShowDialog(); return d.Accepted;
    }
    public static (long Items, long Bytes) Trash()
    {
        var i = new Native.SHQUERYRBINFO { size = Marshal.SizeOf<Native.SHQUERYRBINFO>() };
        return Native.SHQueryRecycleBin(null, ref i) == 0 ? (i.items, i.bytes) : (0, 0);
    }

    public static bool AutoStart
    {
        get => Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Run", "LiquidShell", null) is string;
        set
        {
            using var k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
            if (value) k.SetValue("LiquidShell", $"\"{Environment.ProcessPath}\""); else k.DeleteValue("LiquidShell", false);
        }
    }
}
