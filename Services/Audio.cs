using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace LiquidShell;

/// <summary>System volume, microphone mute and live output levels.</summary>
public static class Audio
{
    public static double Volume { get; private set; }
    public static bool Muted { get; private set; }
    public static bool MicMuted { get; private set; }
    /// <summary>The microphone Discord is recording from right now is off. It need not be the one Windows uses by default.</summary>
    public static bool CallMicMuted { get; private set; }
    public static double MediaPeak { get; private set; }
    public static double CallPeak { get; private set; }
    /// <summary>Process name of the player to meter; empty means the whole mix.</summary>
    public static string MediaProcess { get; set; } = "";
    public static event Action? Peak;
    public static event Action? VolumeChanged;
    public static event Action? MicChanged;
    /// <summary>Kind and name of the output that sound just moved to, such as Headphones and WH-1000XM4.</summary>
    public static event Action<string, string>? DeviceChanged;
    static Dispatcher _ui = null!;

    static readonly BlockingCollection<Action> Queue = [];
    static IMMDeviceEnumerator? _enum;
    static IAudioEndpointVolume? _vol, _mic, _callMic;
    static IAudioMeterInformation? _meter;
    static string _id = "", _micId = "";
    static readonly List<(string Proc, IAudioSessionControl2 S)> Sessions = [];
    static Guid _none = Guid.Empty;
    static double _ownSet = -1;

    public static void Start()
    {
        var ui = _ui = Dispatcher.CurrentDispatcher;
        new Thread(() => Loop(ui)) { IsBackground = true, Name = "Audio" }.Start();
    }

    static void Loop(Dispatcher ui)
    {
        long nextDevice = 0, nextVol = 0; bool first = true, quiet = false;
        while (true)
        {
            if (Queue.TryTake(out var job, 33)) { try { job(); } catch (Exception e) { Log.Write("Audio: " + e.Message); nextDevice = 0; } }
            long now = Environment.TickCount64;
            try
            {
                if (now >= nextDevice) { nextDevice = now + 2000; Refresh(); }
                if (now >= nextVol && _vol != null)
                {
                    nextVol = now + 90;
                    _vol.GetMasterVolumeLevelScalar(out float v); _vol.GetMute(out bool m);
                    bool mic = false; _mic?.GetMute(out mic);
                    if (Math.Abs(v - Volume) > 0.002 || m != Muted)
                    {
                        bool own = Math.Abs(v - _ownSet) < 0.006 && m == Muted;
                        Volume = v; Muted = m;
                        if (!first && !own) ui.BeginInvoke(() => VolumeChanged?.Invoke());
                    }
                    bool call = false; _callMic?.GetMute(out call);
                    if (mic != MicMuted || call != CallMicMuted) { MicMuted = mic; CallMicMuted = call; if (!first) ui.BeginInvoke(() => MicChanged?.Invoke()); }
                    first = false;
                }
                if (Peak != null)
                {
                    double call = PeakOf(IsDiscord) ?? 0;
                    double media = !Media.Playing ? 0 : MediaProcess == "" ? Master() : PeakOf(p => p.Equals(MediaProcess, StringComparison.OrdinalIgnoreCase)) ?? Master();
                    MediaPeak = media; CallPeak = call;
                    bool silent = media < 0.001 && call < 0.001;
                    _settle = silent ? _settle + 1 : 0;
                    quiet = _settle > 40;                       // let the bars fall, then stop drawing
                    if (!quiet) ui.BeginInvoke(DispatcherPriority.Render, () => Peak?.Invoke());
                }
            }
            catch (Exception) { nextDevice = now + 500; _vol = _callMic = null; _id = _micId = ""; Sessions.Clear(); }
        }
    }
    static int _settle;

    static double Master() { if (_meter == null) return 0; _meter.GetPeakValue(out float p); return p; }
    static double? PeakOf(Func<string, bool> match)
    {
        double? best = null;
        foreach (var (proc, s) in Sessions)
            if (match(proc) && ((IAudioMeterInformation)s).GetPeakValue(out float p) == 0) best = Math.Max(best ?? 0, p);
        return best;
    }

    static void Refresh()
    {
        _enum ??= (IMMDeviceEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"))!)!;
        if (_enum.GetDefaultAudioEndpoint(0, 1, out var dev) == 0 && dev != null)
        {
            dev.GetId(out var id);
            if (id != _id)
            {
                if (_known != "" && _known != id) Announce(dev);
                _id = _known = id;
                _vol = Get<IAudioEndpointVolume>(dev); _meter = Get<IAudioMeterInformation>(dev);
            }
        }
        else { _vol = null; _meter = null; _id = ""; }
        if (_enum.GetDefaultAudioEndpoint(1, 2, out var mic) == 0 && mic != null)
        {
            mic.GetId(out var id);
            if (id != _micId) { _micId = id; _mic = Get<IAudioEndpointVolume>(mic); }
        }
        else { _mic = null; _micId = ""; }

        foreach (var (_, old) in Sessions) Marshal.ReleaseComObject(old);
        Sessions.Clear();
        // Every output counts: Discord talks through the one Windows uses for calls, and a player can be set to its own.
        if (Peak != null) Walk(0, (_, proc, s) => { Sessions.Add((proc, s)); return true; });
        IAudioEndpointVolume? used = null;
        if (Discord.InCall) Walk(1, (d, proc, s) => { s.GetState(out int st); if (st == 1 && IsDiscord(proc)) used = Get<IAudioEndpointVolume>(d); return false; });
        _callMic = used;
    }
    static bool IsDiscord(string proc) => proc.StartsWith("Discord", StringComparison.OrdinalIgnoreCase);

    /// <summary>Every program using a speaker (0) or microphone (1). The visitor returns true to keep the session it was handed.</summary>
    static void Walk(int flow, Func<IMMDevice, string, IAudioSessionControl2, bool> visit)
    {
        if (_enum!.EnumAudioEndpoints(flow, 1, out var all) != 0) return;
        all.GetCount(out uint count);
        for (uint o = 0; o < count; o++)
        {
            all.Item(o, out var d);
            try
            {
                var mgr = Get<IAudioSessionManager2>(d);                       // asked for afresh, or a headset that comes back shows no sound
                if (mgr.GetSessionEnumerator(out var list) == 0)
                {
                    list.GetCount(out int n);
                    for (int i = 0; i < n; i++)
                        if (list.GetSession(i, out var s) == 0 && !(s is IAudioSessionControl2 c && c.GetProcessId(out uint pid) >= 0 && pid != 0 && visit(d, Path.GetFileNameWithoutExtension(Native.ProcessPath(pid)), c)))
                            Marshal.ReleaseComObject(s);
                    Marshal.ReleaseComObject(list);
                }
                Marshal.ReleaseComObject(mgr);
            }
            catch (Exception) { }                                              // one faulty device must not take the volume controls down with it
            Marshal.ReleaseComObject(d);
        }
        Marshal.ReleaseComObject(all);
    }

    static string _known = "";
    static void Announce(IMMDevice d)
    {
        try
        {
            d.OpenPropertyStore(0, out var p); if (p == IntPtr.Zero) return;
            var store = (Native.IPropertyStore)Marshal.GetObjectForIUnknown(p); Marshal.Release(p);
            var key = new Native.PROPERTYKEY { fmt = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), pid = 14 };
            if (store.GetValue(ref key, out var v) != 0 || v.vt != 31) return;
            var full = Marshal.PtrToStringUni(v.p) ?? ""; Marshal.FreeCoTaskMem(v.p);
            int a = full.IndexOf('('); string kind = a > 0 ? full[..a].Trim() : "Speakers", name = a > 0 ? full[(a + 1)..].TrimEnd(')') : full;
            _ui.BeginInvoke(() => DeviceChanged?.Invoke(kind, name));
        }
        catch (Exception e) { Log.Write("Audio device name: " + e.Message); }
    }

    static T Get<T>(IMMDevice d) where T : class { var g = typeof(T).GUID; d.Activate(ref g, 23, IntPtr.Zero, out var o); return (T)o; }

    public static void SetVolume(double v)
    {
        _ownSet = v;
        Queue.Add(() => { if (_vol == null) return; _vol.SetMasterVolumeLevelScalar((float)Math.Clamp(v, 0, 1), ref _none); if (v > 0 && Muted) _vol.SetMute(false, ref _none); Volume = v; });
    }
    public static void Nudge(double by) => Queue.Add(() => _vol?.SetMasterVolumeLevelScalar((float)Math.Clamp(Volume + by, 0, 1), ref _none));
    public static void ToggleMute() => Queue.Add(() => _vol?.SetMute(!Muted, ref _none));
    public static void ToggleMic() => Queue.Add(() => _mic?.SetMute(!MicMuted, ref _none));
    public static void UnmuteCallMic() => Queue.Add(() => _callMic?.SetMute(false, ref _none));

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int flow, int mask, out IMMDeviceCollection list);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice? dev);
    }
    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceCollection { void GetCount(out uint n); void Item(uint i, out IMMDevice d); }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        void Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o);
        void OpenPropertyStore(int access, out IntPtr s);
        void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    }
    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioEndpointVolume
    {
        void RegisterControlChangeNotify(IntPtr p); void UnregisterControlChangeNotify(IntPtr p); void GetChannelCount(out uint n);
        void SetMasterVolumeLevel(float db, ref Guid ctx); void SetMasterVolumeLevelScalar(float v, ref Guid ctx);
        void GetMasterVolumeLevel(out float db); void GetMasterVolumeLevelScalar(out float v);
        void SetChannelVolumeLevel(uint c, float db, ref Guid ctx); void SetChannelVolumeLevelScalar(uint c, float v, ref Guid ctx);
        void GetChannelVolumeLevel(uint c, out float db); void GetChannelVolumeLevelScalar(uint c, out float v);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool m, ref Guid ctx);
        void GetMute([MarshalAs(UnmanagedType.Bool)] out bool m);
    }
    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioMeterInformation { [PreserveSig] int GetPeakValue(out float p); }
    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionManager2
    {
        void GetAudioSessionControl(IntPtr g, uint f, out IntPtr s); void GetSimpleAudioVolume(IntPtr g, uint f, out IntPtr v);
        [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator e);
    }
    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionEnumerator { void GetCount(out int n); [PreserveSig] int GetSession(int i, [MarshalAs(UnmanagedType.IUnknown)] out object s); }
    [ComImport, Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionControl2
    {
        void GetState(out int s); void GetDisplayName(out IntPtr s); void SetDisplayName(IntPtr s, ref Guid c); void GetIconPath(out IntPtr s); void SetIconPath(IntPtr s, ref Guid c);
        void GetGroupingParam(out Guid g); void SetGroupingParam(ref Guid g, ref Guid c); void Register(IntPtr p); void Unregister(IntPtr p);
        void GetSessionIdentifier(out IntPtr s); void GetSessionInstanceIdentifier(out IntPtr s); [PreserveSig] int GetProcessId(out uint pid);
    }
}
