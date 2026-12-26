using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace LiquidShell;

/// <summary>Top menu bar: system menu, active app, working File/Edit/View/Go/Window menus, and status items.</summary>
public sealed class MenuBarWindow : ShellWindow
{
    public const double BarHeight = 34;
    readonly Monitor _mon;
    readonly GlassSurface _glass = new() { Pad = 0, Radius = new CornerRadius(0), Smooth = false, Interactive = false };
    readonly StackPanel _left = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 0, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
    readonly StackPanel _right = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 8, 0), HorizontalAlignment = HorizontalAlignment.Right };
    readonly TextBlock _app = Ui.Text("File Explorer", 13.5, FontWeights.Bold), _clock = Ui.Digits("", 13.5, FontWeights.Medium);
    readonly Symbol _net = Ui.Icon("wifi", 17), _vol = Ui.Icon("speaker.2", 17), _mic = Ui.Icon("mic", 15, Theme.Orange);
    readonly BatteryIcon _batt = new(); readonly TextBlock _song = Ui.Text("", 12.5, FontWeights.Medium), _load = Ui.Digits("", 12.5, FontWeights.Medium);
    readonly Border _micBox, _songBox;
    readonly DispatcherTimer _t = new() { Interval = TimeSpan.FromSeconds(1) };
    static Settings S => Settings.Current;
    static IntPtr Target => App.LastForeground;

    /// <param name="hidden">Something fills this monitor right now, so wait for it to go.</param>
    public MenuBarWindow(Monitor m, bool hidden)
    {
        _mon = m; WatchesLuma = true;
        _micBox = Button(_mic, () => App.Island?.OpenPage("call")); _songBox = Button(_song, () => App.Island?.OpenPage("media")); _song.MaxWidth = 220;
        Content = new Grid { Children = { _glass, _left, _right } };
        _t.Tick += (_, _) => Update(); _t.Start();
        Backdrop.Frame += Adapt;
        App.ForegroundChanged += Update; Audio.VolumeChanged += Update; Audio.MicChanged += Update; Settings.Changed += Rebuild; Media.Changed += Update; Discord.Changed += Update;
        Closed += (_, _) => { _t.Stop(); App.ForegroundChanged -= Update; Audio.VolumeChanged -= Update; Audio.MicChanged -= Update; Settings.Changed -= Rebuild; Media.Changed -= Update; Discord.Changed -= Update; };
        int h = (int)Math.Round(BarHeight * m.Scale);
        Rebuild();
        Place(m.Bounds.Left, m.Bounds.Top, m.Bounds.Width, h); if (!hidden) Show();
        Reserve(m, Side.Top, h); Place(m.Bounds.Left, m.Bounds.Top, m.Bounds.Width, h);
    }

    string _sig = "";
    void Rebuild()
    {
        _glass.Strength = S.MenuBarStyle == BarStyle.Clear ? 0 : 1; _glass.Material = S.MenuBarStyle == BarStyle.Solid ? GlassStyle.Solid : null; Adapt();
        var sig = S.MenuLogo + string.Join(",", S.MenuItems); if (sig != _sig)
        {
            _sig = sig; _left.Children.Clear(); _right.Children.Clear();
            _left.Children.Add(Head(Logo(), SystemMenu)); _left.Children.Add(Head(Detach(_app), AppMenu));
            foreach (var (n, f) in new (string, Func<IEnumerable<MenuEntry>>)[] { ("File", FileMenu), ("Edit", EditMenu), ("View", ViewMenu), ("Go", GoMenu), ("Window", WindowMenu), ("Help", HelpMenu) }) _left.Children.Add(Head(Ui.Text(n, 13.5, FontWeights.Medium), f));
            _right.Children.Add(_songBox); _right.Children.Add(_micBox);
            if (S.MenuItems.Contains("load")) _right.Children.Add(Button(Detach(_load), () => App.Island?.OpenPage("stats")));
            if (S.MenuItems.Contains("battery") && HasBattery) _right.Children.Add(Button(Detach(_batt), () => Pc.Open("ms-settings:powersleep")));
            if (S.MenuItems.Contains("network")) _right.Children.Add(Button(Detach(_net), () => Pc.Open("ms-availablenetworks:")));
            if (S.MenuItems.Contains("volume")) { var v = Button(Detach(_vol), () => App.ToggleControlCenter(_mon)); v.MouseWheel += (_, e) => Audio.Nudge(e.Delta > 0 ? 0.02 : -0.02); v.MouseRightButtonUp += (_, _) => Audio.ToggleMute(); _right.Children.Add(v); }
            if (S.MenuItems.Contains("search")) _right.Children.Add(Button(Ui.Icon("search", 15), App.ToggleSpotlight));
            if (S.MenuItems.Contains("control")) _right.Children.Add(Button(Ui.Icon("switches", 16), () => App.ToggleControlCenter(_mon)));
            _right.Children.Add(Button(Detach(_clock), () => App.ToggleToday(_mon)));
        }
        Update();
        static T Detach<T>(T e) where T : FrameworkElement { if (e.Parent is Border b) b.Child = null; return e; }
    }
    static bool HasBattery => System.Windows.Forms.SystemInformation.PowerStatus.BatteryChargeStatus != System.Windows.Forms.BatteryChargeStatus.NoSystemBattery;

    static FrameworkElement Logo()
    {
        if (S.MenuLogo.Length > 14 || S.MenuLogo.Contains('.') && File.Exists(S.MenuLogo))
            try { var i = new BitmapImage(); i.BeginInit(); i.CacheOption = BitmapCacheOption.OnLoad; i.DecodePixelHeight = 40; i.UriSource = new Uri(S.MenuLogo); i.EndInit(); var im = new Image { Source = i, Height = 18, VerticalAlignment = VerticalAlignment.Center }; RenderOptions.SetBitmapScalingMode(im, BitmapScalingMode.HighQuality); return im; }
            catch (Exception e) { Log.Write("Menu logo: " + e.Message); }
        return Ui.Icon(Symbols.Get(S.MenuLogo) != null ? S.MenuLogo : "spark", 16);
    }

    // On a clear bar the text turns black or white to suit the wallpaper behind it, like macOS.
    bool? _dark;
    void Adapt()
    {
        bool dark = Theme.IsDark;
        if (S.MenuBarStyle == BarStyle.Clear) { double l = Backdrop.Luma; dark = _dark == true ? l < 0.66 : l < 0.56; }
        if (dark == _dark) return; _dark = dark; Theme.Apply(Resources, dark); _batt.InvalidateVisual();
    }

    int _n;
    void Update()
    {
        _app.Text = App.ActiveName;
        var n = DateTime.Now; string sec = S.ClockSeconds ? ":ss" : "", day = (S.ClockWeekday ? "ddd " : "") + (S.ClockDate ? "MMM d" : ""), time = n.ToString(S.Clock24h ? "HH:mm" + sec : "h:mm" + sec + " tt");
        var text = day.Trim() == "" ? time : n.ToString(day.Trim().Length == 1 ? "%" + day.Trim() : day.Trim()) + "  " + time; if (_clock.Text != text) _clock.Text = text;
        _vol.Swap(Ui.Speaker);
        _micBox.Visibility = Discord.InCall ? Visibility.Visible : Visibility.Collapsed; _mic.Swap(Discord.Silent ? "mic.slash" : "mic");
        bool song = S.MenuItems.Contains("song") && Media.Has && Media.Playing; _songBox.Visibility = song ? Visibility.Visible : Visibility.Collapsed; if (song) _song.Text = Media.Artist == "" ? Media.Title : $"{Media.Title}  \u00B7  {Media.Artist}";
        if (S.MenuItems.Contains("load")) { if (_n % 2 == 0) Task.Run(Stats.Sample); _load.Text = $"CPU {Stats.Cpu * 100:0}%  RAM {Stats.Ram * 100:0}%"; }
        if (_n++ % 5 == 0)
        {
            _net.Swap(Pc.Network() == "Offline" ? "wifi.slash" : Pc.OnEthernet() ? "ethernet" : "wifi");
            if (HasBattery) { var p = System.Windows.Forms.SystemInformation.PowerStatus; _batt.Set(p.BatteryLifePercent, p.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Online); }
        }
    }

    // ---------------------------------------------------------------- items
    static Border Box(UIElement c)
    {
        var b = new Border { Child = c, Padding = new Thickness(9, 0, 9, 1), CornerRadius = new CornerRadius(12), Background = Brushes.Transparent, Margin = new Thickness(0.5, 5, 0.5, 5) };
        b.MouseEnter += (_, _) => b.SetResourceReference(Border.BackgroundProperty, "Fill"); b.MouseLeave += (_, _) => { if (GlassMenu.Current?.Tag != b) b.Background = Brushes.Transparent; };
        return b;
    }
    static Border Button(UIElement c, Action a) { var b = Box(c); b.MouseLeftButtonUp += (_, _) => a(); return b; }
    Border Head(UIElement c, Func<IEnumerable<MenuEntry>> items)
    {
        var b = Box(c); long closedAt = 0;
        void Open()
        {
            var p = b.PointToScreen(new Point(0, b.ActualHeight + 6)); GlassMenu.Open(items(), new POINT { X = (int)p.X, Y = (int)p.Y }, Side.Bottom, this); b.SetResourceReference(Border.BackgroundProperty, "FillHover");
            var m = GlassMenu.Current!; m.Tag = b; m.Dismissed += () => { closedAt = Environment.TickCount64; b.Background = Brushes.Transparent; };
        }
        b.MouseLeftButtonUp += (_, _) => { if (Environment.TickCount64 - closedAt > 250) Open(); };
        // Once a menu is open, sliding along the bar opens its neighbours.
        b.MouseEnter += (_, _) => { if (GlassMenu.Current is { } m && m.Source == this && m.Tag != b) Open(); };
        return b;
    }

    static MenuEntry Key(string t, string g, string hint, params ushort[] k) => new(t, () => Native.SendChord(k), g, false, App.HasActiveApp, hint);
    static IEnumerable<MenuEntry> SystemMenu() =>
    [
        new("About This PC", () => Pc.Open("ms-settings:about"), "\uE946"), MenuEntry.Line,
        new("System Settings", () => Pc.Open("ms-settings:"), "\uE713"), new("LiquidShell Settings", () => App.OpenSettings("Appearance"), "drop"), new("App Store", () => Pc.Open("ms-windows-store:"), "\uE719"), MenuEntry.Line,
        new("Force Quit", () => Pc.Open("taskmgr.exe"), "\uE9D9", false, true, "Task Manager"), new("Show Windows Taskbar", Taskbar.TogglePeek, "", Taskbar.Peeking, S.Taskbar == TaskbarMode.Hidden, "Ctrl Alt T"), MenuEntry.Line,
        new("Sleep", Pc.Sleep, "moon"), new("Restart", () => { if (Pc.Confirm("Restart this PC now? Unsaved work may be lost.", "Restart")) Pc.Open("shutdown.exe", "/r /t 0"); }, "\uE777"),
        new("Shut Down", () => { if (Pc.Confirm("Shut down this PC now? Unsaved work may be lost.", "Shut Down")) Pc.Open("shutdown.exe", "/s /t 0"); }, "power"), MenuEntry.Line,
        new("Lock Screen", () => Native.LockWorkStation(), "lock", false, true, "Win L"), new("Quit LiquidShell", App.Quit, "xmark")
    ];
    static IEnumerable<MenuEntry> AppMenu()
    {
        var h = Target; bool ok = App.HasActiveApp;
        return [MenuEntry.Head(App.ActiveName), new("Hide " + App.ActiveName, () => Native.ShowWindowAsync(h, 6), "\uE921", false, ok), new("Hide Others", () => { foreach (var w in Apps.Windows()) if (w.Handle != h) Native.ShowWindowAsync(w.Handle, 6); }, "", false, ok), MenuEntry.Line,
            new("Quit " + App.ActiveName, () => Native.PostMessage(h, 0x10, IntPtr.Zero, IntPtr.Zero), "xmark", false, ok, "Alt F4")];
    }
    static IEnumerable<MenuEntry> FileMenu() => [Key("New", "plus", "Ctrl N", 0x11, 'N'), Key("New Tab", "", "Ctrl T", 0x11, 'T'), Key("Open", "folder", "Ctrl O", 0x11, 'O'), MenuEntry.Line, Key("Close Tab", "", "Ctrl W", 0x11, 'W'), Key("Save", "\uE74E", "Ctrl S", 0x11, 'S'), Key("Save As", "", "Ctrl Shift S", 0x11, 0x10, 'S'), MenuEntry.Line, Key("Print", "\uE749", "Ctrl P", 0x11, 'P')];
    static IEnumerable<MenuEntry> EditMenu() => [Key("Undo", "\uE7A7", "Ctrl Z", 0x11, 'Z'), Key("Redo", "\uE7A6", "Ctrl Y", 0x11, 'Y'), MenuEntry.Line, Key("Cut", "\uE8C6", "Ctrl X", 0x11, 'X'), Key("Copy", "\uE8C8", "Ctrl C", 0x11, 'C'), Key("Paste", "\uE77F", "Ctrl V", 0x11, 'V'), Key("Select All", "\uE8B3", "Ctrl A", 0x11, 'A'), MenuEntry.Line, Key("Find", "search", "Ctrl F", 0x11, 'F'),
        new("Emoji & Symbols", () => Native.SendChord(0x5B, 0xBE), "\uE76E", false, true, "Win ."), new("Clipboard History", () => Native.SendChord(0x5B, 0x56), "\uE81C", false, true, "Win V")];
    static IEnumerable<MenuEntry> ViewMenu() => [Key("Reload", "\uE72C", "Ctrl R", 0x11, 'R'), MenuEntry.Line, Key("Actual Size", "", "Ctrl 0", 0x11, '0'), Key("Zoom In", "\uE8A3", "Ctrl +", 0x11, 0xBB), Key("Zoom Out", "\uE71F", "Ctrl -", 0x11, 0xBD), MenuEntry.Line, Key("Enter Full Screen", "\uE740", "F11", 0x7A)];
    static IEnumerable<MenuEntry> WindowMenu()
    {
        var h = Target; bool ok = App.HasActiveApp;
        var l = new List<MenuEntry> { new("Minimize", () => Native.ShowWindowAsync(h, 6), "\uE921", false, ok), new(Native.IsZoomed(h) ? "Restore" : "Zoom", () => Native.ShowWindowAsync(h, Native.IsZoomed(h) ? 9 : 3), "\uE922", false, ok), MenuEntry.Line,
            new("Tile Left", () => Native.SendChord(0x5B, 0x25), "\uE90C", false, ok, "Win \u2190"), new("Tile Right", () => Native.SendChord(0x5B, 0x27), "\uE90D", false, ok, "Win \u2192"), new("Mission Control", () => Native.SendChord(0x5B, 0x09), "\uE7C4", false, true, "Win Tab"), new("Show Desktop", () => Native.SendChord(0x5B, 0x44), "\uE8FC", false, true, "Win D"), MenuEntry.Line };
        l.AddRange(Apps.Windows().Take(12).Select(w => new MenuEntry(w.Title.Length > 46 ? w.Title[..44] + "\u2026" : w.Title, () => Apps.Focus(w.Handle), "", w.Handle == h)));
        return l;
    }
    static IEnumerable<MenuEntry> GoMenu()
    {
        static MenuEntry F(string n, string g, Environment.SpecialFolder f) => new(n, () => Pc.Open(Environment.GetFolderPath(f)), g);
        return [F("Home", "\uE80F", Environment.SpecialFolder.UserProfile), F("Desktop", "\uE8FC", Environment.SpecialFolder.DesktopDirectory), F("Documents", "\uE8A5", Environment.SpecialFolder.MyDocuments),
            new("Downloads", () => Pc.Open(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads")), "\uE896"), F("Pictures", "\uE8B9", Environment.SpecialFolder.MyPictures), F("Music", "note", Environment.SpecialFolder.MyMusic), MenuEntry.Line,
            new("This PC", () => Pc.Open("explorer.exe", "shell:MyComputerFolder"), "\uE977"), new("Applications", App.ToggleApps, "grid")];
    }
    static IEnumerable<MenuEntry> HelpMenu() => [new("Search", App.ToggleSpotlight, "search"), Key("Help for This App", "\uE897", "F1", 0x70), new("Get Windows Help", () => Pc.Open("ms-contact-support:"), "")];
}

/// <summary>Battery drawn like the Mac menu bar, with the charge level and a bolt while charging.</summary>
public sealed class BatteryIcon : FrameworkElement
{
    double _v = 1; bool _on;
    public BatteryIcon() { Width = 27; Height = 13; VerticalAlignment = VerticalAlignment.Center; }
    public void Set(double v, bool charging) { if (v == _v && charging == _on) return; _v = Math.Clamp(v, 0, 1); _on = charging; InvalidateVisual(); }
    protected override void OnRender(DrawingContext d)
    {
        var ink = (Brush)FindResource("Fg"); d.PushOpacity(0.45); d.DrawRoundedRectangle(null, new Pen(ink, 1), new Rect(0.5, 0.5, 23, 12), 3.8, 3.8); d.DrawGeometry(ink, null, Geometry.Parse("M25,4.4 C26.6,4.9 26.6,8.1 25,8.6 Z")); d.Pop();
        d.DrawRoundedRectangle(_on ? Ui.Br(Theme.Green) : _v < 0.2 ? Ui.Br(Theme.Red) : ink, null, new Rect(2.5, 2.5, Math.Max(2, 19 * _v), 8), 2.2, 2.2);
        if (_on && Symbols.Get("bolt") is { } b) { d.PushTransform(new MatrixTransform(0.5, 0, 0, 0.5, 6, 0.5)); d.DrawGeometry(Brushes.White, new Pen(Ui.Br(Color.FromArgb(120, 0, 0, 0)), 1), b); d.Pop(); }
    }
}
