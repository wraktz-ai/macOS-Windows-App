using System.IO.Pipes;
using System.Windows.Interop;
using Microsoft.Win32;

namespace LiquidShell;

public static class Program
{
    const string PipeName = "LiquidShell.commands";

    [STAThread]
    public static int Main(string[] args)
    {
        Settings.Load();
        // A tiny helper process puts the taskbar back even if the app is killed.
        if (args is ["--watchdog", var pid])
        {
            try { System.Diagnostics.Process.GetProcessById(int.Parse(pid)).WaitForExit(); } catch { }
            Taskbar.Restore(); return 0;
        }
        if (args is ["--restore"]) { Taskbar.Restore(); return 0; }
        if (args is ["--autostart", var on]) { Pc.AutoStart = on == "on"; return 0; }

        using var one = new Mutex(true, "LiquidShell.single", out bool first);
        if (!first)
        {
            try { using var p = new NamedPipeClientStream(".", PipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly); p.Connect(1500); using var w = new StreamWriter(p); w.Write(args.Length > 0 ? string.Join(' ', args) : "settings"); }
            catch (Exception e) { Log.Write("Second instance: " + e.Message); return 1; }
            return 0;
        }
        // A shell has to keep moving while other programs are busy, and it uses little CPU itself.
        try { System.Diagnostics.Process.GetCurrentProcess().PriorityClass = System.Diagnostics.ProcessPriorityClass.AboveNormal; } catch { }
        // Clean up memory in small steps, never in one pause long enough to drop a frame.
        System.Runtime.GCSettings.LatencyMode = System.Runtime.GCLatencyMode.SustainedLowLatency;
        AppDomain.CurrentDomain.UnhandledException += (_, e) => { Log.Write("Fatal: " + e.ExceptionObject); Taskbar.Restore(); };
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Taskbar.Restore();
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!, $"--watchdog {Environment.ProcessId}") { UseShellExecute = false, CreateNoWindow = true }); }
        catch (Exception e) { Log.Write("Watchdog: " + e.Message); }
        return new App().Run();
    }

    public static void Listen(Action<string> run)
    {
        var ui = Dispatcher.CurrentDispatcher;
        Task.Run(async () =>
        {
            while (true)
                try
                {
                    using var s = new NamedPipeServerStream(PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                    await s.WaitForConnectionAsync(); using var r = new StreamReader(s); var t = await r.ReadToEndAsync();
                    _ = ui.BeginInvoke(() => run(t.Trim()));
                }
                catch (Exception e) { Log.Write("Commands: " + e.Message); await Task.Delay(1000); }
        });
    }
}

public sealed class App : Application
{
    public static IslandWindow? Island { get; private set; }
    static DockWindow? _dock;
    static readonly List<MenuBarWindow> Bars = [];
    static ModulePanel? _panel; static SpotlightWindow? _spot; static AppsWindow? _apps; static SettingsWindow? _settings;
    static System.Windows.Forms.NotifyIcon? _tray;
    static HwndSource? _keys;
    static string _barSig = "";
    static readonly Dictionary<string, IntPtr> Full = [];      // monitor -> the window that fills it

    public static IntPtr LastForeground { get; private set; }
    public static bool HasActiveApp { get; private set; }
    public static string ActiveName { get; private set; } = "Desktop";
    public static event Action? ForegroundChanged;
    public static bool ControlCenterOpen => _panel is ControlCenter;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var before = Native.GetForegroundWindow();
        DispatcherUnhandledException += (_, x) => { Log.Write("UI: " + x.Exception); x.Handled = true; };
        Resources.MergedDictionaries.Add(Ui.Styles());
        Theme.Apply(Resources); Motion.Apply(); Wallpaper.Refresh();
        Audio.Start(); Media.Start(); Discord.Start(); Pc.StartRadios();
        Settings.Changed += Apply;
        Apply();

        var fg = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) }; fg.Tick += (_, _) => WatchForeground(); fg.Start();
        SystemEvents.DisplaySettingsChanged += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Background, () => { _barSig = ""; Wallpaper.Refresh(); Settings.Commit(); });
        SystemEvents.UserPreferenceChanged += (_, x) => { if (x.Category is UserPreferenceCategory.General or UserPreferenceCategory.Desktop or UserPreferenceCategory.Color) Dispatcher.BeginInvoke(DispatcherPriority.Background, OnLook); };
        SessionEnding += (_, _) => Quit();
        // A new process is handed focus with its first window; give it back to whatever was being used.
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => { if (before != IntPtr.Zero && _settings == null && _apps == null) Native.SetForegroundWindow(before); });
        Program.Listen(Command); Tray(); Trail.Start();
        foreach (var c in string.Join(' ', e.Args).Split("--", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) Command(c);
    }

    static bool _wasDark;
    static void OnLook() { Wallpaper.Refresh(); Backdrop.InvalidateAll(); if (Settings.Current.Theme == Look.Auto && Theme.SystemDark != _wasDark) Settings.Commit(); }

    void Apply()
    {
        var s = Settings.Current;
        Theme.Apply(Resources); Motion.Apply(); _wasDark = Theme.SystemDark;
        Taskbar.Apply(s.Taskbar);
        var screens = Screens.All(); if (!s.MenuBarEverywhere) { var main = Screens.Find(s.Display); screens = screens.Where(m => m.Device == main.Device).ToList(); }
        var sig = s.MenuBarEnabled ? string.Join("|", screens.Select(m => $"{m.Device}{m.Bounds.Left},{m.Bounds.Top},{m.Bounds.Width},{m.Bounds.Height},{m.Scale}")) : "";
        if (sig != _barSig)
        {
            _barSig = sig; foreach (var b in Bars) b.Close(); Bars.Clear();
            if (s.MenuBarEnabled) foreach (var m in screens) Bars.Add(new MenuBarWindow(m, Full.ContainsKey(m.Device)) { Tag = m.Device });
        }
        if (s.DockEnabled && _dock == null) { _dock = new DockWindow(); _dock.Apply(); }
        else if (!s.DockEnabled && _dock != null) { _dock.Close(); _dock = null; }
        if (Island == null) { Island = new IslandWindow(); Island.Apply(); }
        RegisterKeys(s.Hotkeys, s.SpotlightAltSpace);
        if (s.ShowInCaptures != Wallpaper.Ready) Wallpaper.Refresh();
        Backdrop.InvalidateAll();
    }

    public static bool MenuBarOn(Monitor m) => Settings.Current.MenuBarEnabled && (Settings.Current.MenuBarEverywhere || m.Device == Screens.Find(Settings.Current.Display).Device);
    /// <summary>Space the island must leave for the dock or taskbar when they share an edge.</summary>
    public static int DockInset(Monitor m, Side edge)
    {
        var s = Settings.Current;
        int bar = edge == Side.Bottom ? Taskbar.HeightOn(m) : 0; var dock = s.DockSide == Side.Top ? Side.Bottom : s.DockSide;
        return bar + (s.DockEnabled && !s.DockAutoHide && _dock != null && dock == edge && m.Device == Screens.Find(s.Display).Device ? (int)((_dock.BarHeight + 8) * m.Scale) : 0);
    }

    // ---------------------------------------------------------------- foreground and full screen
    static void WatchForeground()
    {
        var h = Native.GetForegroundWindow();
        Native.GetWindowThreadProcessId(h, out uint pid);
        bool mine = h == IntPtr.Zero || pid == Environment.ProcessId;
        var cls = mine ? "" : Native.Class(h);
        bool desktop = cls is "Progman" or "WorkerW";
        bool shell = desktop || cls is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "XamlExplorerHostIslandWindow" or "Windows.UI.Core.CoreWindow" or "ForegroundStaging" or "MultitaskingViewFrame";

        // A window that fills a monitor keeps it until it stops filling it or something is opened over it. Clicking on the other
        // monitor changes neither, so the bar and dock stay out of the way of a video or game that is still running.
        var screens = Screens.All(); bool changed = false;
        foreach (var (device, w) in Full.ToList())
            if (screens.FirstOrDefault(m => m.Device == device) is not { } m || !Fills(w, m)) { Full.Remove(device); changed = true; }
        if (!mine && !shell)
        {
            var near = Native.MonitorFromWindow(h, 2);
            foreach (var m in screens)
                if (Fills(h, m)) { changed |= !Full.ContainsKey(m.Device); Full[m.Device] = h; }
                else if (m.Handle == near && Full.TryGetValue(m.Device, out var under) && Native.GetAncestor(h, 3) != under) { Full.Remove(m.Device); changed = true; }
        }
        if (changed) MakeRoom();
        if (mine) return;

        if (h == LastForeground && HasActiveApp == !desktop) return;
        if (shell && !desktop) return;                              // Start menu and switcher: keep the last app
        LastForeground = h; HasActiveApp = !desktop;
        ActiveName = desktop ? "Desktop" : Apps.Windows().FirstOrDefault(w => w.Handle == h) is { } w2 ? Apps.FriendlyName(w2) : Native.Title(h) is { Length: > 0 and < 40 } t ? t : ActiveName;
        ForegroundChanged?.Invoke();
    }

    // An ordinary maximized window also covers the whole monitor when nothing reserves space on it, but it still has its title bar.
    static bool Fills(IntPtr h, Monitor m) => Native.IsWindowVisible(h) && !Native.IsIconic(h) && !(Native.IsZoomed(h) && (Native.GetWindowLong(h, Native.GWL_STYLE) & 0xC00000) == 0xC00000) && !(Native.DwmGetWindowAttribute(h, 14, out int cloaked, 4) == 0 && cloaked != 0)
        && Native.GetWindowRect(h, out var r) && r.Left <= m.Bounds.Left && r.Top <= m.Bounds.Top && r.Right >= m.Bounds.Right && r.Bottom >= m.Bounds.Bottom;

    static void MakeRoom()
    {
        bool back = false;
        foreach (var b in Bars) { bool hide = Full.ContainsKey((string)b.Tag); if (hide && b.IsVisible) b.Hide(); else if (!hide && !b.IsVisible) { b.Show(); back = true; } }
        _dock?.SetHidden(Full.ContainsKey(_dock.Screen.Device));
        if (Island == null) return;
        Island.SetHidden(Full.ContainsKey(Island.Screen.Device) && !Settings.Current.IslandInFullscreen);
        // A bar that returns lands on top of the island and would take its clicks.
        if (back && Island.IsVisible) Island.Place(Island.Bounds.Left, Island.Bounds.Top, Island.Bounds.Width, Island.Bounds.Height);
    }

    // ---------------------------------------------------------------- panels
    static long _panelClosed, _appsClosed, _spotClosed; static Type? _lastPanel;
    public static void ToggleControlCenter(Monitor m) => Toggle<ControlCenter>(() => new ControlCenter(m));
    public static void ToggleToday(Monitor m) => Toggle<TodayPanel>(() => new TodayPanel(m));
    static void Toggle<T>(Func<ModulePanel> make) where T : ModulePanel
    {
        bool same = _panel is T; _panel?.Dismiss(); if (same) return;
        if (_lastPanel == typeof(T) && Environment.TickCount64 - _panelClosed < 250) return;      // the same click that closed it
        _panel = make(); _lastPanel = typeof(T);
    }
    public static void EditPanel(bool today) { _panel?.Dismiss(); var m = Screens.Find(Settings.Current.Display); _panel = today ? new TodayPanel(m, true) : new ControlCenter(m, true); }
    public static void OnPanelClosed(ModulePanel p) { if (_panel == p) _panel = null; _panelClosed = Environment.TickCount64; }
    public static void ToggleSpotlight() => ToggleSpotlight("");
    static void ToggleSpotlight(string query)
    {
        if (_spot != null) { _spot.Dismiss(); return; }
        if (Environment.TickCount64 - _spotClosed < 250) return;
        _spot = new SpotlightWindow(Screens.At(Native.Cursor), query); _spot.Show(); _spot.Raise();
    }
    public static void OnSpotlightClosed(SpotlightWindow w) { if (_spot == w) _spot = null; _spotClosed = Environment.TickCount64; }
    public static void ToggleApps()
    {
        if (_apps != null) { _apps.Dismiss(); return; }
        if (Environment.TickCount64 - _appsClosed < 300) return;
        _apps = new AppsWindow(Screens.At(Native.Cursor)); _apps.Show(); _apps.Raise();
    }
    public static void OnAppsClosed(AppsWindow a) { if (_apps == a) _apps = null; _appsClosed = Environment.TickCount64; }
    public static void OpenSettings(string tab)
    {
        if (_settings == null) { _settings = new SettingsWindow(); _settings.Closed += (_, _) => _settings = null; _settings.Go(tab); _settings.Show(); }
        else { _settings.Go(tab); _settings.WindowState = WindowState.Normal; }
        _settings.Raise();
    }

    public static void Quit() { Settings.SaveNow(); Taskbar.Restore(); if (_tray != null) _tray.Visible = false; foreach (Window w in Current.Windows.Cast<Window>().ToList()) w.Close(); Current.Shutdown(); }

    // ---------------------------------------------------------------- shortcuts, tray, commands
    static (bool, bool)? _keysOn;
    public static string SpotlightKeys { get; private set; } = "";
    static void RegisterKeys(bool on, bool altSpace)
    {
        if (_keys == null)
        {
            _keys = new HwndSource(new HwndSourceParameters("LiquidShellKeys") { ParentWindow = new IntPtr(-3) });
            _keys.AddHook((IntPtr h, int msg, IntPtr w, IntPtr l, ref bool done) =>
            {
                if (msg == 0x312) { done = true; Command(((int)w) switch { 1 => "control", 2 => "island", 3 => "apps", 4 => "taskbar", _ => "spotlight" }); }
                return IntPtr.Zero;
            });
        }
        if (_keysOn == (on, altSpace)) return;
        _keysOn = (on, altSpace);
        const uint Alt = 0x4001, CtrlAlt = 0x4003;
        var keys = new[] { 'C', 'I', 'A', 'T' };
        for (int i = 0; i <= keys.Length; i++) Native.UnregisterHotKey(_keys.Handle, i + 1);
        SpotlightKeys = "Off"; if (!on) return;
        for (int i = 0; i < keys.Length; i++) if (!Native.RegisterHotKey(_keys.Handle, i + 1, CtrlAlt, keys[i])) Log.Write($"Ctrl+Alt+{keys[i]} is taken by another app");
        // Alt+Space is the closest match to a Mac's Command+Space; another app may already own it.
        if (altSpace && Native.RegisterHotKey(_keys.Handle, 5, Alt, 0x20)) SpotlightKeys = "Alt Space";
        else SpotlightKeys = Native.RegisterHotKey(_keys.Handle, 5, CtrlAlt, 0x20) ? "Ctrl Alt Space" : "Taken by another app";
    }

    static void Tray()
    {
        var bmp = new System.Drawing.Bitmap(32, 32);
        using (var g = System.Drawing.Graphics.FromImage(bmp))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var p = new System.Drawing.Drawing2D.GraphicsPath(); p.AddArc(2, 9, 14, 14, 90, 180); p.AddArc(16, 9, 14, 14, 270, 180); p.CloseFigure();
            g.FillPath(System.Drawing.Brushes.White, p);
        }
        _tray = new System.Windows.Forms.NotifyIcon { Icon = System.Drawing.Icon.FromHandle(bmp.GetHicon()), Text = "LiquidShell", Visible = true };
        _tray.MouseUp += (_, e) =>
        {
            if (e.Button == System.Windows.Forms.MouseButtons.Left) OpenSettings("Appearance");
            else GlassMenu.Open([new("Settings", () => OpenSettings("Appearance"), "\uE713"), new("Control Center", () => Command("control"), "switches"), MenuEntry.Line, new("Quit LiquidShell", Quit, "\uE711")], Native.Cursor, Side.Top);
        };
    }

    // Logs what the island shows each time that changes, to follow a player or a call without watching the screen.
    static void Trace(double seconds)
    {
        string last = "";
        void Say(string t) => Log.Write($"{DateTime.Now:ss.fff} {t}");
        void State()
        {
            var now = $"music \"{Media.Title}\" by \"{Media.Artist}\" from {Media.App} {(Media.Playing ? "playing" : "paused")} cover {(Media.Art == null ? "none" : Media.Accent.ToString()[3..])} length {Media.Duration:mm\\:ss} shuffle {Media.Shuffle} repeat {Media.Repeat} can {(Media.CanPrevious ? "prev " : "")}{(Media.CanNext ? "next " : "")}{(Media.CanSeek ? "seek " : "")}{(Media.CanShuffle ? "shuffle " : "")}{(Media.CanRepeat ? "repeat " : "")}"
                + $"| call {(Discord.InCall ? $"\"{Discord.Channel}\" in \"{Discord.Server}\" since {Discord.Since:HH:mm:ss}{(Discord.Muted ? " muted" : "")}{(Discord.Deafened ? " deafened" : "")}{(Discord.CanLeave ? " can leave" : "")}, {Discord.Users.Count} people, {Discord.Users.Count(u => u.Speaking)} talking" : "none")}, link: {Discord.LinkStatus}";
            if (now != last) Say(last = now);
        }
        void New() => Say($"new track \"{Media.Title}\"");
        Media.Changed += State; Media.TrackChanged += New; Discord.Changed += State; State();
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
        t.Tick += (_, _) => { t.Stop(); Media.Changed -= State; Media.TrackChanged -= New; Discord.Changed -= State; Say($"trace ends at {Media.Position:mm\\:ss\\.f}"); }; t.Start();
    }

    static void Command(string line)
    {
        var a = line.TrimStart('-').Split(' ', StringSplitOptions.RemoveEmptyEntries); if (a.Length == 0) return;
        string arg = a.Length > 1 ? string.Join(' ', a[1..]) : ""; var s = Settings.Current;
        switch (a[0])
        {
            case "control": if (arg == "" || _panel is not ControlCenter) ToggleControlCenter(Screens.Find(s.Display)); if (arg != "") _panel?.Reveal(arg); break;
            case "island": if (arg != "") Island?.OpenPage(arg); else Island?.Toggle(); break;
            case "side": if (Enum.TryParse<Side>(arg, true, out var side)) { s.IslandSide = side; s.IslandOffset = 50; Settings.Commit(); } break;
            case "apps": ToggleApps(); break;
            case "today": ToggleToday(Screens.Find(s.Display)); break;
            case "edit": EditPanel(arg == "widgets"); break;
            case "spotlight": ToggleSpotlight(arg); break;
            case "look": SettingsWindow.UseLook(arg); break;
            case "dock": if (Enum.TryParse<Side>(arg, true, out var ds)) { s.DockSide = ds; Settings.Commit(); } break;
            case "unlock": Island?.Unlock(); break;
            case "notice": Island?.Notice(arg == "" ? "WH-1000XM4" : arg, "Connected", "headphones", Theme.Green); break;
            case "taskbar": Taskbar.TogglePeek(); break;
            case "settings": OpenSettings(arg == "" ? "Appearance" : arg); break;
            case "timer": Countdown.Start(TimeSpan.FromMinutes(double.TryParse(arg, out var m) ? m : 5)); break;
            case "demo-media": Media.Demo("Midnight Drive", "Neon Coast"); break;
            case "demo-call": Discord.Demo(arg != "off"); break;
            case "mute": Discord.ToggleMute(); break;
            case "deafen": Discord.ToggleDeafen(); break;
            case "leave": Discord.Leave(); break;
            case "playpause": Media.PlayPause(); break;
            case "next": Media.Next(); break;
            case "previous": Media.Previous(); break;
            case "shuffle": Media.ToggleShuffle(); break;
            case "repeat": Media.CycleRepeat(); break;
            case "seek": if (double.TryParse(arg, out var at)) Media.Seek(at / 100); break;
            case "trace": Trace(double.TryParse(arg, out var ts) ? ts : 10); break;
            case "measure": Backdrop.Measure(double.TryParse(arg, out var ms) ? ms : 5); break;
            case "bench": Bench.Run(Command, arg); break;
            case "freeze": ShellWindow.Freeze(double.TryParse(arg, out var f) ? f : 5); break;
            case "quit": Quit(); break;
            default: Log.Write("Unknown command: " + line); break;
        }
    }
}
