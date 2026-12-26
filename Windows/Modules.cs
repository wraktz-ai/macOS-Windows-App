using System.Windows.Controls.Primitives;
using System.Windows.Shapes;
using Windows.Devices.Radios;

namespace LiquidShell;

/// <summary>Everything that can be placed in the Control Center or the widget panel.</summary>
public static class Modules
{
    static Settings S => Settings.Current;
    static readonly Brush White = Brushes.White;

    public static readonly Module[] All =
    [
        new("connectivity", "Connectivity", "wifi", (2, 2)) { Build = Connectivity, Expand = ConnectivityCard, ExpandHeight = 336 },
        new("media", "Now Playing", "note", (2, 2), (4, 2)) { Build = NowPlaying, Expand = MediaCard, ExpandHeight = 372 },
        new("island", "Island Position", "up", (2, 1)) { Build = IslandPicker },
        new("look", "Glass Style", "drop", (2, 1)) { Build = LookPicker },
        new("brightness", "Brightness", "sun", (1, 2)) { Build = (p, _, _) => Tall(p, "sun", () => Pc.Brightness, v => Pc.SetBrightness(Mon(p), v), null), Expand = p => Big(p, "Brightness", "sun", () => Pc.Brightness, v => Pc.SetBrightness(Mon(p), v),
            Round(p, "contrast", "Dark Mode", () => Theme.SystemDark, Pc.ToggleDark, Theme.Gray), Round(p, "moon", "Night Light", () => false, () => { p.Dismiss(); Pc.Open("ms-settings:nightlight"); }, Theme.Orange)), ExpandHeight = 400 },
        new("volume", "Volume", "speaker.2", (1, 2)) { Build = (p, _, _) => Tall(p, null, () => Audio.Muted ? 0 : Audio.Volume, Audio.SetVolume, Audio.ToggleMute), Expand = p => Big(p, "Sound", null, () => Audio.Muted ? 0 : Audio.Volume, Audio.SetVolume,
            Round(p, "speaker.slash", "Mute", () => Audio.Muted, Audio.ToggleMute, Theme.Red), Round(p, "mic.slash", "Mute Mic", () => Audio.MicMuted, Audio.ToggleMic, Theme.Red), Round(p, "headphones", "Output", () => false, () => { p.Dismiss(); Pc.Open("ms-settings:sound"); }, Theme.Blue)), ExpandHeight = 400 },
        new("call", "Discord", "phone", (2, 1)) { Build = Call },
        Tile("mic", "Microphone", "mic", Audio.ToggleMic, () => Audio.MicMuted ? "Muted" : "On", () => Audio.MicMuted ? Theme.Red : null, () => Audio.MicMuted ? "mic.slash" : "mic"),
        Tile("timer", "Timer", "timer", () => { if (Countdown.Active) App.Island?.OpenPage("timer"); else Countdown.Start(TimeSpan.FromMinutes(5)); }, () => Countdown.Active ? Ui.Clock(Countdown.Shown) : "5 minutes", () => Countdown.Active ? Theme.Orange : null),
        Tile("capture", "Screenshot", "camera", () => { ShellWindow.Freeze(12); Pc.Open("ms-screenclip:"); }, null, null, null, true),
        Tile("calculator", "Calculator", "calculator", () => Pc.Open("calc.exe"), null, null, null, true),
        Tile("apps", "Apps", "grid", App.ToggleApps, null, null, null, true),
        Tile("spotlight", "Spotlight", "search", App.ToggleSpotlight, null, null, null, true),
        Tile("lock", "Lock", "lock", () => Native.LockWorkStation(), null, null, null, true),
        Tile("taskbar", "Taskbar", "\uE90E", Taskbar.TogglePeek, () => Taskbar.Peeking ? "Showing" : "Hidden", () => Taskbar.Peeking ? Theme.Accent : null),
        Tile("sleep", "Sleep", "moon", Pc.Sleep, null, null, null, true),
        Tile("dark", "Dark Mode", "contrast", Pc.ToggleDark, () => Theme.SystemDark ? "On" : "Off", null),
        Tile("awake", "Keep Awake", "\uEC32", Pc.ToggleAwake, () => Pc.Awake ? "On" : "Off", () => Pc.Awake ? Theme.Orange : null),
        Tile("wifi", "Wi-Fi", "wifi", () => Pc.ToggleRadio(RadioKind.WiFi), Pc.Network, () => Pc.RadioOn(RadioKind.WiFi) == true ? Theme.Blue : null),
        Tile("bluetooth", "Bluetooth", "bluetooth", () => Pc.ToggleRadio(RadioKind.Bluetooth), () => Pc.RadioOn(RadioKind.Bluetooth) switch { true => "On", false => "Off", _ => "Not available" }, () => Pc.RadioOn(RadioKind.Bluetooth) == true ? Theme.Blue : null),
        Tile("nightlight", "Night Light", "sun", () => Pc.Open("ms-settings:nightlight"), null, null, null, true),
        Tile("project", "Project Screen", "\uEBC6", () => Native.SendChord(0x5B, 0x50), null, null, null, true),
        Tile("record", "Game Bar", "\uE7FC", () => Native.SendChord(0x5B, 0x47), null, null, null, true),
        Tile("files", "File Shelf", "tray", () => App.Island?.OpenPage("shelf"), null, null, null, true),
        Tile("notifications", "Notifications", "bell", () => Native.SendChord(0x5B, 0x4E), null, null, null, true),
        new("date", "Date", "\uE787", (2, 2)) { Build = DateWidget },
        new("clock", "Clock", "\uE823", (2, 2)) { Build = (_, _, _) => new AnalogClock { Margin = new Thickness(13) } },
        new("calendar", "Calendar", "\uE787", (4, 3), (2, 2)) { Build = Month },
        new("rings", "System Rings", "chart", (4, 2), (2, 2)) { Build = Rings },
        new("network", "Network Speed", "\uE968", (2, 1)) { Build = Net },
        new("battery", "Battery", "\uE83F", (2, 1)) { Build = BatteryWidget },
        new("worldclock", "World Clock", "\uE909", (2, 2)) { Build = WorldClockWidget },
        new("countdown", "Countdown", "\uE916", (2, 2)) { Build = CountdownWidget },
        new("todo", "To Do", "\uE8FD", (2, 2)) { Build = ToDoWidget },
        new("weather", "Weather", "\uE753", (2, 2)) { Build = WeatherWidget },
        new("steam", "Steam", "\uE7FC", (2, 2)) { Build = SteamWidget },
    ];

    static IntPtr Mon(ModulePanel p) => Native.MonitorFromWindow(p.Handle, 2);

    // ---------------------------------------------------------------- small tiles: a circle, or a capsule with a label
    static Module Tile(string id, string name, string glyph, Action act, Func<string>? note, Func<Color?>? active, Func<string>? icon = null, bool closes = false) => new(id, name, glyph, (1, 1), (2, 1))
    {
        Round = true, Active = active,
        Build = (p, w, _) =>
        {
            var g = Ui.Icon(glyph, 26); FrameworkElement view = g;
            if (w == 2)
            {
                g.FontSize = 22; g.Width = 40; var a = Ui.Text(name, 13, FontWeights.SemiBold); var b = Ui.Text("", 12, null, "FgDim"); var words = note != null ? Ui.Col(0, a, b) : Ui.Col(0, a); words.VerticalAlignment = VerticalAlignment.Center; words.Margin = new Thickness(6, 0, 10, 0);
                var d = new DockPanel { Margin = new Thickness(14, 0, 0, 0) }; DockPanel.SetDock(g, Dock.Left); d.Children.Add(g); d.Children.Add(words); view = d; if (note != null) p.OnPaint(() => b.Text = note());
            }
            if (icon != null) p.OnPaint(() => g.Swap(icon()));
            var btn = new GlassButton(view, double.NaN, double.NaN, 35) { PressScale = 0.93 }; btn.Click += () => { if (closes) p.Dismiss(); act(); };
            return btn;
        }
    };

    // ---------------------------------------------------------------- connectivity
    static GlassButton Dot(ModulePanel p, string glyph, Color on, Func<bool?> state, Action act, string name, string settings, double size = 58, double icon = 24)
    {
        var b = GlassButton.Glyph(glyph, () => { if (state() == null) { p.Dismiss(); Pc.Open(settings); } else act(); }, size, icon, "Fill", name);
        p.OnPaint(() => { var v = state(); b.Solid = v == true ? on : null; b.Opacity = v == null ? 0.35 : 1; if (v == true) b.Icon.Foreground = White; else b.Icon.SetResourceReference(Symbol.ForegroundProperty, "Fg"); });
        return b;
    }
    static (string Glyph, Color On, Func<bool?> State, Action Act, string Name, string Settings, Func<string> Note)[] Links() =>
    [
        ("wifi", Theme.Blue, () => Pc.RadioOn(RadioKind.WiFi), () => Pc.ToggleRadio(RadioKind.WiFi), "Wi-Fi", "ms-settings:network-wifi", () => Pc.RadioOn(RadioKind.WiFi) switch { null => "Not available", false => "Off", _ => Pc.OnEthernet() ? "On" : Pc.Network() }),
        ("bluetooth", Theme.Blue, () => Pc.RadioOn(RadioKind.Bluetooth), () => Pc.ToggleRadio(RadioKind.Bluetooth), "Bluetooth", "ms-settings:bluetooth", () => Pc.RadioOn(RadioKind.Bluetooth) switch { null => "Not available", false => "Off", _ => "On" }),
        ("contrast", Theme.Indigo, () => Theme.SystemDark, Pc.ToggleDark, "Dark Mode", "ms-settings:colors", () => Theme.SystemDark ? "On" : "Off"),
        ("\uEC32", Theme.Orange, () => Pc.Awake, Pc.ToggleAwake, "Keep Awake", "ms-settings:powersleep", () => Pc.Awake ? "On" : "Off")
    ];
    static FrameworkElement Connectivity(ModulePanel p, int w, int h)
    {
        var g = new UniformGrid { Rows = 2, Columns = 2, Margin = new Thickness(10) };
        foreach (var l in Links()) g.Children.Add(Dot(p, l.Glyph, l.On, l.State, l.Act, l.Name, l.Settings));
        return g;
    }
    static FrameworkElement ConnectivityCard(ModulePanel p)
    {
        var col = new StackPanel { Margin = new Thickness(20, 16, 14, 0) };
        foreach (var l in Links())
        {
            var a = Ui.Text(l.Name, 14.5, FontWeights.SemiBold); var b = Ui.Text("", 12.5, null, "FgDim"); p.OnPaint(() => b.Text = l.Note());
            var words = Ui.Col(0, a, b); words.Margin = new Thickness(14, 0, 0, 0); words.VerticalAlignment = VerticalAlignment.Center;
            var more = GlassButton.Glyph("right", () => { p.Dismiss(); Pc.Open(l.Settings); }, 34, 12, "", l.Name + " settings"); var d = new DockPanel { Height = 64, LastChildFill = true }; var dot = Dot(p, l.Glyph, l.On, l.State, l.Act, l.Name, l.Settings, 48, 21);
            DockPanel.SetDock(dot, Dock.Left); DockPanel.SetDock(more, Dock.Right); d.Children.Add(dot); d.Children.Add(more); d.Children.Add(words); col.Children.Add(d);
        }
        var net = Ui.Text("", 12.5, null, "FgDim"); net.HorizontalAlignment = HorizontalAlignment.Center; net.Margin = new Thickness(0, 14, 6, 0); p.OnPaint(() => net.Text = Pc.Network() == "Offline" ? "Not connected to the internet" : "Connected to " + Pc.Network()); col.Children.Add(net);
        return col;
    }

    // ---------------------------------------------------------------- music
    static (StackPanel Keys, FillSlider Bar) Player(ModulePanel p, double k)
    {
        var play = GlassButton.Glyph("play", Media.PlayPause, 44 * k, 27 * k, "", "Play or pause"); GlassButton prev = null!, next = null!;
        prev = GlassButton.Glyph("prev", () => { prev.Icon.Nudge(-4); Media.Previous(); }, 38 * k, 21 * k, "", "Previous"); next = GlassButton.Glyph("next", () => { next.Icon.Nudge(4); Media.Next(); }, 38 * k, 21 * k, "", "Next");
        var keys = Ui.Row(4 * k, prev, play, next); keys.HorizontalAlignment = HorizontalAlignment.Center;
        var bar = new FillSlider(false, 5, 2.5) { Height = 16, Grows = true }; bar.Released += Media.Seek;
        p.OnPaint(() => { play.Icon.Swap(Media.Playing ? "pause" : "play"); keys.Opacity = Media.Has ? 1 : 0.4; Ui.Allow(prev, !Media.Has || Media.CanPrevious); Ui.Allow(next, !Media.Has || Media.CanNext); bar.IsHitTestVisible = Media.CanSeek; if (!bar.Dragging) bar.Value = Media.Duration > TimeSpan.Zero ? Media.Position / Media.Duration : 0; });
        return (keys, bar);
    }
    static (Artwork Art, StackPanel Names) Song(ModulePanel p, double art, double radius, double size)
    {
        var a = new Artwork(art, radius); var t = new Marquee(size, FontWeights.SemiBold); var n = Ui.Text("", size - 1, null, "FgDim"); var names = Ui.Col(0, t, n); names.VerticalAlignment = VerticalAlignment.Center;
        p.OnPaint(() => { a.Set(Media.Art); t.Text = Media.Has ? Media.Title : "Not playing"; n.Text = Media.Has ? Media.Artist : "Spotify"; }); return (a, names);
    }
    static FrameworkElement NowPlaying(ModulePanel p, int w, int h)
    {
        bool wide = w == 4; var (art, names) = Song(p, wide ? 58 : 42, wide ? 13 : 10, wide ? 14.5 : 13); var (keys, bar) = Player(p, wide ? 1.1 : 1);
        names.Margin = new Thickness(11, 0, 0, 0); var top = new DockPanel { Height = wide ? 58 : 42 }; DockPanel.SetDock(art, Dock.Left); top.Children.Add(art); top.Children.Add(names);
        bar.Margin = new Thickness(0, wide ? 7 : 9, 0, wide ? 0 : 3); var s = Ui.Col(0, top, bar, keys); s.Margin = new Thickness(15, wide ? 14 : 15, 15, 0); return s;
    }
    static FrameworkElement MediaCard(ModulePanel p)
    {
        var (art, names) = Song(p, 128, 22, 17); var (keys, bar) = Player(p, 1.35); art.HorizontalAlignment = HorizontalAlignment.Center; names.Margin = new Thickness(0, 16, 0, 8);
        var vol = new FillSlider(false, 6, 3) { Height = 18, Grows = true, Margin = new Thickness(10, 0, 10, 0) }; vol.Changed += Audio.SetVolume; p.OnPaint(() => vol.Value = Audio.Muted ? 0 : Audio.Volume);
        var row = new DockPanel { Margin = new Thickness(0, 12, 0, 0) }; var lo = Ui.Icon("speaker", 14, "FgDim"); var hi = Ui.Icon("speaker.3", 16, "FgDim"); DockPanel.SetDock(lo, Dock.Left); DockPanel.SetDock(hi, Dock.Right); row.Children.Add(lo); row.Children.Add(hi); row.Children.Add(vol);
        var s = Ui.Col(0, art, names, bar, keys, row); s.Margin = new Thickness(26, 24, 26, 0); keys.Margin = new Thickness(0, 4, 0, 0); return s;
    }

    // ---------------------------------------------------------------- pickers
    static FrameworkElement Picker(string title, params UIElement[] b)
    {
        var row = Ui.Row(3, b); row.HorizontalAlignment = HorizontalAlignment.Center; var t = Ui.Text(title, 11.5, FontWeights.Medium, "FgDim"); t.HorizontalAlignment = HorizontalAlignment.Center; var s = Ui.Col(3, t, row); s.VerticalAlignment = VerticalAlignment.Center; return s;
    }
    static FrameworkElement IslandPicker(ModulePanel p, int w, int h) => Picker("Island", new[] { (Side.Left, "left"), (Side.Top, "up"), (Side.Bottom, "down"), (Side.Right, "right") }.Select(x =>
    {
        var b = GlassButton.Glyph(x.Item2, () => { S.IslandSide = x.Item1; S.IslandOffset = 50; Settings.Commit(); }, 32, 12, "", "Island " + x.Item1); p.OnPaint(() => b.Solid = S.IslandSide == x.Item1 ? Theme.Accent : null); return (UIElement)b;
    }).ToArray());
    static FrameworkElement LookPicker(ModulePanel p, int w, int h) => Picker("Glass", new[] { (GlassStyle.Liquid, "drop", "Liquid"), (GlassStyle.Frosted, "circle", "Frosted"), (GlassStyle.Solid, "contrast", "Solid") }.Select(x =>
    {
        var b = GlassButton.Glyph(x.Item2, () => { S.Glass = S.IslandGlass = x.Item1; Settings.Commit(); }, 34, 15, "", x.Item3); p.OnPaint(() => b.Solid = S.Glass == x.Item1 ? Theme.Accent : null); return (UIElement)b;
    }).ToArray());

    static FrameworkElement Call(ModulePanel p, int w, int h)
    {
        // While the microphone is off in Windows, turning that on is what unmutes the user; Discord's own switch would not help.
        var icon = GlassButton.Glyph("phone", () => { if (Discord.MicOff) Audio.UnmuteCallMic(); else if (Discord.InCall) Discord.ToggleMute(); else { p.Dismiss(); Discord.Open(); } }, 46, 21, "Fill", "Discord call");
        var a = Ui.Text("Discord", 13.5, FontWeights.SemiBold); var b = Ui.Digits("", 12, null, "FgDim"); var names = Ui.Col(0, a, b); names.VerticalAlignment = VerticalAlignment.Center; names.Margin = new Thickness(10, 0, 8, 0);
        p.OnPaint(() =>
        {
            a.Text = Discord.InCall && Discord.Channel != "" ? Discord.Channel : "Discord"; b.Text = !Discord.InCall ? "No call" : Discord.MicOff ? "Mic off in Windows" : (Discord.Muted ? "Muted  " : "") + Ui.Clock(DateTime.Now - Discord.Since);
            icon.Solid = !Discord.InCall ? null : Discord.Silent ? Theme.Red : Theme.Green; icon.Icon.Swap(Discord.InCall && Discord.Silent ? "mic.slash" : "phone");
        });
        var d = new DockPanel { Margin = new Thickness(12, 0, 0, 0) }; DockPanel.SetDock(icon, Dock.Left); d.Children.Add(icon); d.Children.Add(names); return d;
    }

    // ---------------------------------------------------------------- sliders
    static readonly Brush Fill = Ui.Br(Color.FromArgb(236, 255, 255, 255));
    static readonly Brush Ink = Ui.Br(Color.FromRgb(112, 116, 126));
    static Grid Pour(ModulePanel p, double width, double radius, double icon, string? glyph, Func<double> get, Action<double> set, Action? alt)
    {
        var s = new FillSlider(true, width, radius, "Fill", Fill); s.Changed += set;
        var g = Ui.Icon(glyph ?? Ui.Speaker, icon); g.VerticalAlignment = VerticalAlignment.Bottom; g.Margin = new Thickness(0, 0, 0, icon * 0.7); g.IsHitTestVisible = false;
        p.OnPaint(() => { double v = get(); bool ok = v >= 0; s.IsEnabled = ok; s.Opacity = ok ? 1 : 0.35; s.Value = ok ? v : 0; if (glyph == null) g.Swap(Ui.Speaker); g.Foreground = (ok ? v : 0) > 0.17 ? Ink : White; });
        var host = new Grid { Children = { s, g } }; if (alt != null) host.MouseRightButtonUp += (_, e) => { };
        return host;
    }
    static FrameworkElement Tall(ModulePanel p, string? glyph, Func<double> get, Action<double> set, Action? alt) => Pour(p, ModulePanel.Cell, 32, 25, glyph, get, set, alt);
    static FrameworkElement Big(ModulePanel p, string title, string? glyph, Func<double> get, Action<double> set, params FrameworkElement[] extra)
    {
        var t = Ui.Text(title, 15, FontWeights.SemiBold); t.HorizontalAlignment = HorizontalAlignment.Center; var s = Pour(p, 104, 40, 36, glyph, get, set, null); s.Width = 104; s.Height = 220; s.HorizontalAlignment = HorizontalAlignment.Center;
        var row = Ui.Row(26, extra); row.HorizontalAlignment = HorizontalAlignment.Center; var c = Ui.Col(16, t, s, row); c.Margin = new Thickness(0, 20, 0, 0); return c;
    }
    static FrameworkElement Round(ModulePanel p, string glyph, string name, Func<bool> on, Action act, Color c)
    {
        var b = GlassButton.Glyph(glyph, act, 50, 21, "FillHover", name); p.OnPaint(() => { b.Solid = on() ? c : null; }); var t = Ui.Text(name, 11.5, null, "FgDim"); t.HorizontalAlignment = HorizontalAlignment.Center; return Ui.Col(6, b, t);
    }

    // ---------------------------------------------------------------- widgets
    static FrameworkElement DateWidget(ModulePanel p, int w, int h)
    {
        var day = Ui.Text("", 13, FontWeights.Bold); day.Foreground = Ui.Br(Theme.Red); var num = Ui.Text("", 52, FontWeights.Normal); var month = Ui.Text("", 13, FontWeights.Medium, "FgDim"); num.Margin = new Thickness(-2, -8, 0, 0);
        p.OnPaint(() => { var d = DateTime.Now; day.Text = d.ToString("dddd").ToUpper(); num.Text = d.Day.ToString(); month.Text = d.ToString("MMMM yyyy"); });
        var s = Ui.Col(0, day, num, month); s.Margin = new Thickness(18, 17, 10, 0); return s;
    }
    static FrameworkElement Month(ModulePanel p, int w, int h)
    {
        bool big = w == 4; double f = big ? 13 : 9.5; var root = new Grid { Margin = big ? new Thickness(20, 16, 20, 14) : new Thickness(13, 13, 13, 10) }; root.RowDefinitions.Add(new() { Height = GridLength.Auto }); root.RowDefinitions.Add(new());
        var title = Ui.Text("", big ? 15 : 11, FontWeights.SemiBold); title.Foreground = Ui.Br(Theme.Red); var grid = new UniformGrid { Columns = 7, Margin = new Thickness(0, big ? 8 : 4, 0, 0) }; int off = 0; string drawn = "";
        var head = new DockPanel(); if (big) { var nav = Ui.Row(2, GlassButton.Glyph("left", () => { off--; Draw(); }, 26, 10, "", "Previous month"), GlassButton.Glyph("right", () => { off++; Draw(); }, 26, 10, "", "Next month")); DockPanel.SetDock(nav, Dock.Right); head.Children.Add(nav); }
        head.Children.Add(title); root.Children.Add(head.At(0)); root.Children.Add(grid.At(1)); p.OnPaint(Draw); return root;
        void Draw()
        {
            var now = DateTime.Today; var m = new DateTime(now.Year, now.Month, 1).AddMonths(off); var key = $"{m:yyyyMM}{now:dd}"; if (key == drawn) return; drawn = key; var c = System.Globalization.CultureInfo.CurrentCulture; int first = (int)c.DateTimeFormat.FirstDayOfWeek;
            title.Text = big ? m.ToString("MMMM yyyy") : m.ToString("MMMM").ToUpper(); grid.Children.Clear();
            for (int i = 0; i < 7; i++) { var t = Ui.Text(c.DateTimeFormat.AbbreviatedDayNames[(first + i) % 7][..1], f - 1, FontWeights.SemiBold, "FgFaint"); grid.Children.Add(t.Center()); }
            int lead = ((int)m.DayOfWeek - first + 7) % 7; for (int i = 0; i < lead; i++) grid.Children.Add(new Border());
            for (int d = 1; d <= DateTime.DaysInMonth(m.Year, m.Month); d++)
            {
                var day = m.AddDays(d - 1); bool today = day == now; var t = Ui.Text(d.ToString(), f, today ? FontWeights.Bold : FontWeights.Medium, day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday ? "FgDim" : "Fg"); if (today) t.Foreground = White;
                double r = big ? 26 : 16; var cell = new Grid(); if (today) cell.Children.Add(new Ellipse { Width = r, Height = r, Fill = Ui.Br(Theme.Red) }); cell.Children.Add(t.Center()); grid.Children.Add(cell);
            }
        }
    }
    static FrameworkElement Rings(ModulePanel p, int w, int h)
    {
        bool wide = w == 4; var c = new Ring(112, 13, Theme.Pink); var r = new Ring(82, 13, Color.FromRgb(166, 255, 0)); var d = new Ring(52, 13, Theme.Teal); var rings = new Grid { Width = 112, Height = 112, Children = { c.Center(), r.Center(), d.Center() } };
        var a = Line("CPU", Theme.Pink, out var ta); var b = Line("Memory", Color.FromRgb(166, 255, 0), out var tb); var e = Line("Disk", Theme.Teal, out var td); double disk = 0; long at = 0;
        p.OnPaint(() =>
        {
            if (Environment.TickCount64 - at > 30_000 || at == 0) { at = Environment.TickCount64; try { var i = new DriveInfo(System.IO.Path.GetPathRoot(Environment.SystemDirectory)!); disk = 1 - i.AvailableFreeSpace / (double)i.TotalSize; } catch { } }
            c.Value = Stats.Cpu; r.Value = Stats.Ram; d.Value = disk; ta.Text = $"{Stats.Cpu * 100:0}%"; tb.Text = $"{Stats.Ram * 100:0}%"; td.Text = $"{disk * 100:0}%";
        });
        if (!wide) return rings.Center();
        var list = Ui.Col(9, a, b, e); list.VerticalAlignment = VerticalAlignment.Center; list.Margin = new Thickness(22, 0, 16, 0); var dock = new DockPanel { Margin = new Thickness(20, 0, 0, 0) }; DockPanel.SetDock(rings, Dock.Left); dock.Children.Add(rings); dock.Children.Add(list); return dock;
        static FrameworkElement Line(string n, Color col, out TextBlock v) { v = Ui.Digits("", 15, FontWeights.SemiBold); v.Foreground = Ui.Br(col); v.HorizontalAlignment = HorizontalAlignment.Right; return new Grid { Children = { Ui.Text(n, 14), v } }; }
    }
    static FrameworkElement Net(ModulePanel p, int w, int h)
    {
        var d = Ui.Digits("", 13, FontWeights.SemiBold); var u = Ui.Digits("", 13, FontWeights.SemiBold); p.OnPaint(() => { d.Text = Stats.Speed(Stats.Down); u.Text = Stats.Speed(Stats.Up); });
        var s = Ui.Col(5, Ui.Row(8, Ui.Icon("down", 12, Theme.Teal), d), Ui.Row(8, Ui.Icon("up", 12, Theme.Pink), u)); s.VerticalAlignment = VerticalAlignment.Center; s.Margin = new Thickness(24, 0, 0, 0); return s;
    }
    // ---------------------------------------------------------------- more widgets
    static T Pad<T>(this T e, double x, double y) where T : FrameworkElement { e.Margin = new Thickness(x, y, x, y); return e; }
    static FrameworkElement BatteryWidget(ModulePanel p, int w, int h)
    {
        var icon = new BatteryIcon { Width = 54, Height = 26 }; var pct = Ui.Digits("", 26, FontWeights.SemiBold); var state = Ui.Text("", 12, null, "FgDim");
        p.OnPaint(() =>
        {
            if (System.Windows.Forms.SystemInformation.PowerStatus.BatteryChargeStatus == System.Windows.Forms.BatteryChargeStatus.NoSystemBattery) { pct.Text = "--"; state.Text = "No battery"; return; }
            var ps = System.Windows.Forms.SystemInformation.PowerStatus; bool plugged = ps.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Online;
            icon.Set(ps.BatteryLifePercent, plugged); pct.Text = $"{Math.Round(ps.BatteryLifePercent * 100)}%";
            state.Text = plugged ? (ps.BatteryLifePercent >= 1 ? "Fully charged" : "Charging") : (ps.BatteryLifeRemaining > 0 ? Ui.Clock(TimeSpan.FromSeconds(ps.BatteryLifeRemaining)) + " left" : "On battery");
        });
        return Ui.Col(6, pct, icon, state).Pad(16, 14);
    }

    static FrameworkElement WorldClockWidget(ModulePanel p, int w, int h)
    {
        var col = Ui.Col(7); var rows = new List<(TextBlock Time, TimeZoneInfo? Zone)>();
        foreach (var entry in S.WorldClocks.Take(4))
        {
            var parts = entry.Split('|'); var label = parts[0].Trim(); var id = (parts.Length > 1 ? parts[1] : parts[0]).Trim();
            TimeZoneInfo? zone = null; try { zone = TimeZoneInfo.FindSystemTimeZoneById(id); } catch { }
            var city = Ui.Text(label, 13, FontWeights.SemiBold); city.TextTrimming = TextTrimming.CharacterEllipsis; var time = Ui.Digits("", 15, FontWeights.SemiBold);
            var line = new Grid(); line.ColumnDefinitions.Add(new ColumnDefinition()); line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            line.Children.Add(city.At(0, 0)); line.Children.Add(time.At(0, 1)); col.Children.Add(line); rows.Add((time, zone));
        }
        if (rows.Count == 0) col.Children.Add(Ui.Text("Add WorldClocks in settings.json", 12, null, "FgDim"));
        p.OnPaint(() =>
        {
            var utc = DateTime.UtcNow;
            foreach (var (time, zone) in rows)
                time.Text = zone == null ? "--" : TimeZoneInfo.ConvertTimeFromUtc(utc, zone).ToString(S.Clock24h ? "HH:mm" : "h:mm tt");
        });
        col.Margin = new Thickness(16, 13, 16, 10); col.VerticalAlignment = VerticalAlignment.Center; return col;
    }

    static FrameworkElement CountdownWidget(ModulePanel p, int w, int h)
    {
        var name = Ui.Text("", 13, FontWeights.SemiBold, "FgDim"); var days = Ui.Digits("", 44, FontWeights.SemiBold); var rest = Ui.Digits("", 12, null, "FgDim");
        p.OnPaint(() =>
        {
            name.Text = S.CountdownName;
            if (!DateTime.TryParse(S.CountdownDate, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var at)) { days.Text = "--"; rest.Text = "Set CountdownDate in settings.json"; return; }
            var left = at - DateTime.Now;
            if (left <= TimeSpan.Zero) { days.Text = "0"; rest.Text = "It's here"; return; }
            days.Text = ((int)left.TotalDays).ToString(); rest.Text = $"days  {left.Hours}h {left.Minutes:00}m";
        });
        return Ui.Col(2, name, days, rest).Pad(16, 14);
    }

    static FrameworkElement ToDoWidget(ModulePanel p, int w, int h)
    {
        var title = Ui.Text("To Do", 13, FontWeights.SemiBold, "FgDim"); var list = Ui.Col(5);
        p.OnPaint(() =>
        {
            list.Children.Clear();
            var items = S.Todo.Where(s => !string.IsNullOrWhiteSpace(s)).Take(6).ToList();
            if (items.Count == 0) list.Children.Add(Ui.Text("Nothing to do. Add items in settings.json", 12, null, "FgDim"));
            foreach (var s in items) { var t = Ui.Text("\u2022  " + s.Trim(), 13); t.TextTrimming = TextTrimming.CharacterEllipsis; list.Children.Add(t); }
        });
        return Ui.Col(8, title, list).Pad(16, 14);
    }

    // Weather from Open-Meteo (no key). Only used when Latitude and Longitude are set in settings.json.
    static readonly System.Net.Http.HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };
    static (double Temp, int Code)? _weather; static long _weatherAt; static bool _fetching;
    static FrameworkElement WeatherWidget(ModulePanel p, int w, int h)
    {
        var temp = Ui.Digits("", 40, FontWeights.SemiBold); var what = Ui.Text("", 13, null, "FgDim"); what.TextWrapping = TextWrapping.Wrap;
        p.OnPaint(() =>
        {
            if (S.Latitude is not double lat || S.Longitude is not double lon) { temp.Text = "--"; what.Text = "Add Latitude and Longitude in settings.json"; return; }
            if (!_fetching && (_weatherAt == 0 || Environment.TickCount64 - _weatherAt > 15 * 60_000))
            {
                _fetching = true; _weatherAt = Environment.TickCount64;
                _ = FetchWeather(lat, lon);
            }
            if (_weather is not { } cur) { temp.Text = "..."; what.Text = "Loading weather"; return; }
            bool metric = System.Globalization.RegionInfo.CurrentRegion.IsMetric; double t = metric ? cur.Temp : cur.Temp * 9 / 5 + 32;
            temp.Text = $"{Math.Round(t)}\u00B0{(metric ? "C" : "F")}"; what.Text = WeatherWords(cur.Code);
        });
        return Ui.Col(4, temp, what).Pad(16, 14);
    }

    static async Task FetchWeather(double lat, double lon)
    {
        try
        {
            var url = "https://api.open-meteo.com/v1/forecast?latitude=" + lat.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "&longitude=" + lon.ToString(System.Globalization.CultureInfo.InvariantCulture) + "&current=temperature_2m,weather_code";
            using var doc = System.Text.Json.JsonDocument.Parse(await Http.GetStringAsync(url));
            var cur = doc.RootElement.GetProperty("current");
            var result = (cur.GetProperty("temperature_2m").GetDouble(), cur.GetProperty("weather_code").GetInt32());
            _weather = result;
        }
        catch (Exception e) { Log.Write("Weather: " + e.Message); }
        finally { _fetching = false; }
    }

    static string WeatherWords(int code) => code switch
    {
        0 => "Clear", 1 or 2 or 3 => "Partly cloudy", 45 or 48 => "Fog",
        >= 51 and <= 57 => "Drizzle", >= 61 and <= 67 => "Rain", >= 71 and <= 77 => "Snow",
        >= 80 and <= 82 => "Showers", >= 85 and <= 86 => "Snow showers", >= 95 => "Thunderstorm", _ => "Cloudy"
    };

    // ---------------------------------------------------------------- Steam: reads the local Steam client only (no login, no network)
    const string SteamKey = @"HKEY_CURRENT_USER\Software\Valve\Steam";
    static string[]? _steamLibs; static long _steamLibsAt; static int _steamInstalled;
    static readonly Dictionary<int, string> _steamNames = [];

    static string[] SteamLibraries()
    {
        if (_steamLibs != null && Environment.TickCount64 - _steamLibsAt < 10 * 60_000) return _steamLibs;
        _steamLibsAt = Environment.TickCount64; var libs = new List<string>();
        try
        {
            var root = (Microsoft.Win32.Registry.GetValue(SteamKey, "SteamPath", null) as string)?.Replace('/', '\\');
            if (!string.IsNullOrEmpty(root))
            {
                libs.Add(System.IO.Path.Combine(root, "steamapps"));
                var vdf = System.IO.Path.Combine(root, "steamapps", "libraryfolders.vdf");
                if (File.Exists(vdf))
                    foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
                        libs.Add(System.IO.Path.Combine(m.Groups[1].Value.Replace(@"\\", @"\"), "steamapps"));
            }
        }
        catch (Exception e) { Log.Write("Steam: " + e.Message); }
        _steamLibs = libs.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        _steamInstalled = _steamLibs.Sum(l => Directory.GetFiles(l, "appmanifest_*.acf").Length);
        return _steamLibs;
    }

    static string SteamName(int id)
    {
        if (_steamNames.TryGetValue(id, out var known)) return known;
        var name = "Game " + id;
        foreach (var lib in SteamLibraries())
        {
            var file = System.IO.Path.Combine(lib, $"appmanifest_{id}.acf");
            if (!File.Exists(file)) continue;
            var m = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(file), "\"name\"\\s+\"([^\"]+)\"");
            if (m.Success) { name = m.Groups[1].Value; break; }
        }
        return _steamNames[id] = name;
    }

    static FrameworkElement SteamWidget(ModulePanel p, int w, int h)
    {
        var head = Ui.Text("STEAM", 11, FontWeights.SemiBold, "FgDim"); head.Foreground = Ui.Br(Color.FromRgb(102, 192, 244));
        var game = Ui.Text("", 17, FontWeights.SemiBold); game.TextWrapping = TextWrapping.Wrap; game.TextTrimming = TextTrimming.CharacterEllipsis; game.MaxHeight = 52;
        var detail = Ui.Text("", 12, null, "FgDim"); detail.TextWrapping = TextWrapping.Wrap;
        long checkedAt = 0; bool steamOpen = false;
        p.OnPaint(() =>
        {
            int id = Convert.ToInt32(Microsoft.Win32.Registry.GetValue(SteamKey, "RunningAppID", 0) ?? 0);
            if (Environment.TickCount64 - checkedAt > 5_000) { checkedAt = Environment.TickCount64; steamOpen = System.Diagnostics.Process.GetProcessesByName("steam").Length > 0; }
            var root = (Microsoft.Win32.Registry.GetValue(SteamKey, "SteamPath", null) as string)?.Replace('/', '\\');
            bool installed = !string.IsNullOrEmpty(root) && File.Exists(System.IO.Path.Combine(root, "steam.exe"));
            SteamLibraries();
            if (id != 0) { game.Text = SteamName(id); detail.Text = "Playing now"; }
            else if (!installed) { game.Text = "Steam not found"; detail.Text = "Install Steam to see your games"; }
            else { game.Text = steamOpen ? "Not playing" : "Steam is closed"; detail.Text = _steamInstalled > 0 ? $"{_steamInstalled} games installed" : ""; }
        });
        return Ui.Col(6, head, game, detail).Pad(16, 14);
    }
}

/// <summary>Analog clock with a sweeping second hand.</summary>
public sealed class AnalogClock : FrameworkElement
{
    readonly DispatcherTimer _t = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(66) };
    public AnalogClock() { _t.Tick += (_, _) => InvalidateVisual(); Loaded += (_, _) => _t.Start(); Unloaded += (_, _) => _t.Stop(); }
    protected override void OnRender(DrawingContext d)
    {
        double r = Math.Min(ActualWidth, ActualHeight) / 2; if (r < 10) return; var c = new Point(ActualWidth / 2, ActualHeight / 2); var n = DateTime.Now; bool dark = Theme.IsDark;
        Brush face = Ui.Br(dark ? Color.FromArgb(70, 0, 0, 0) : Color.FromArgb(200, 255, 255, 255)), ink = Ui.Br(dark ? Colors.White : Color.FromRgb(20, 20, 24)); d.DrawEllipse(face, null, c, r, r);
        Point At(double turn, double len) => new(c.X + Math.Sin(turn * Math.PI * 2) * len, c.Y - Math.Cos(turn * Math.PI * 2) * len);
        for (int i = 0; i < 60; i++) if (i % 5 != 0) d.DrawLine(new Pen(Ui.Br(Color.FromArgb(70, 140, 140, 150)), 1), At(i / 60.0, r - 3), At(i / 60.0, r - 6));
        for (int i = 1; i <= 12; i++)
        {
            var t = new FormattedText(i.ToString(), System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI Variable Display, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), r * 0.2, ink, VisualTreeHelper.GetDpi(this).PixelsPerDip); var p = At(i / 12.0, r * 0.78); d.DrawText(t, new Point(p.X - t.Width / 2, p.Y - t.Height / 2));
        }
        double s = n.Second + n.Millisecond / 1000.0, m = n.Minute + s / 60, h = n.Hour % 12 + m / 60;
        Pen Hand(Brush b, double w) => new(b, w) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        d.DrawLine(Hand(ink, r * 0.075), At(h / 12, r * 0.12), At(h / 12, r * 0.5)); d.DrawLine(Hand(ink, r * 0.06), At(m / 60, r * 0.12), At(m / 60, r * 0.8)); var o = Ui.Br(Theme.Orange); d.DrawLine(Hand(o, 1.4), At(s / 60 + 0.5, r * 0.16), At(s / 60, r * 0.86)); d.DrawEllipse(o, null, c, 2.6, 2.6);
    }
}
