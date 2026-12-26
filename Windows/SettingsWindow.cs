using System.Windows.Controls.Primitives;
using System.Windows.Shapes;

namespace LiquidShell;

/// <summary>macOS style settings. Every control applies immediately.</summary>
public sealed class SettingsWindow : ShellWindow
{
    static Settings S => Settings.Current;
    readonly StackPanel _nav = new() { Margin = new Thickness(12, 56, 12, 12) }, _page = new() { Margin = new Thickness(26, 0, 22, 26) };
    readonly TextBlock _title = Ui.Text("", 21, FontWeights.Bold);
    readonly ScrollViewer _scroll;
    readonly (string Name, string Glyph, Color Color, Action Build)[] _tabs;
    readonly Grid _root; readonly ScaleTransform _scale = new(0.94, 0.94); readonly Spring _in = new(0, 300, 26);
    string _tab = ""; bool _closing;

    public SettingsWindow()
    {
        TakesFocus = true; ShowActivated = true; ShowInTaskbar = true; Topmost = false; Title = "LiquidShell Settings"; MinWidth = 700;
        _tabs = [("Appearance", "drop", Theme.Blue, Appearance), ("Motion", "bolt", Theme.Orange, MotionPage), ("Island", "note", Theme.Pink, Island), ("Dock", "\uE90E", Theme.Indigo, DockPage), ("Menu Bar", "\uE700", Theme.Gray, MenuBar),
            ("Control Center", "switches", Theme.Gray, Control), ("Discord", "bubble", Theme.Blurple, DiscordPage), ("General", "\uE713", Theme.Gray, General)];
        var lights = Lights(); lights.HorizontalAlignment = HorizontalAlignment.Left; lights.VerticalAlignment = VerticalAlignment.Top; lights.Margin = new Thickness(21, 21, 0, 0);
        var side = new Border { CornerRadius = new CornerRadius(22), Margin = new Thickness(8), Child = _nav }; side.SetResourceReference(Border.BackgroundProperty, "Card");
        _scroll = new ScrollViewer { Content = _page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 60, 6, 12) };
        _title.VerticalAlignment = VerticalAlignment.Top; _title.Margin = new Thickness(28, 18, 0, 0);
        var g = new Grid(); g.ColumnDefinitions.Add(new() { Width = new GridLength(218) }); g.ColumnDefinitions.Add(new());
        g.Children.Add(side); g.Children.Add(_title.At(0, 1)); g.Children.Add(_scroll.At(0, 1));
        var grip = new Border { Background = Brushes.Transparent, Height = 54, VerticalAlignment = VerticalAlignment.Top }; grip.MouseLeftButtonDown += (_, _) => DragMove();
        _root = new Grid { Margin = new Thickness(16), Children = { new GlassSurface { Radius = new CornerRadius(30), Pad = 16, TintAmount = 0.8 }, g, grip, lights }, RenderTransform = _scale, RenderTransformOrigin = new Point(0.5, 0.5), Opacity = 0 }; Content = _root;
        foreach (var t in _tabs)
        {
            var icon = new Border { Width = 25, Height = 25, CornerRadius = new CornerRadius(7), Background = new LinearGradientBrush(Ui.Lighter(t.Color, 30), t.Color, 90), Child = Ui.Icon(t.Glyph, 14, Colors.White) };
            var r = Ui.Row(10, icon, Ui.Text(t.Name, 13.5, FontWeights.Medium)); r.Margin = new Thickness(9, 0, 9, 0);
            var b = new GlassButton(r, double.NaN, 37, 12) { Margin = new Thickness(0, 1, 0, 1), Tag = t.Name, PressScale = 0.97 }; b.Click += () => Go(t.Name); _nav.Children.Add(b);
        }
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Leave(); };
        SourceInitialized += (_, _) => { var m = Screens.At(Native.Cursor); int w = (int)(900 * m.Scale), h = (int)(690 * m.Scale); Place(m.Bounds.Left + (m.Bounds.Width - w) / 2, m.Bounds.Top + (m.Bounds.Height - h) / 2, w, h); };
        Loaded += (_, _) => { _in.Target = 1; Ticker.Run(this, Frame); };
        Discord.Changed += Status; Settings.Changed += Tone; Closed += (_, _) => { Discord.Changed -= Status; Settings.Changed -= Tone; };
    }
    bool Frame(double dt)
    {
        dt = Warm(dt); bool more = _in.Step(dt); double v = _in.Value; _scale.ScaleX = _scale.ScaleY = 0.94 + 0.06 * v; _root.Opacity = Math.Clamp(v * 1.4, Faint, 1); Freeze(_root, Flat && more); if (!Flat || !more) foreach (var s in Surfaces) s.Sync(); Smear.Scaled(_root, _scale.ScaleX, dt);
        if (!more && _closing) Close(); return more;
    }
    void Leave() { if (_closing) return; _closing = true; _in.K = 560; _in.D = 48; _in.Target = 0; Ticker.Run(this, Frame); }
    TextBlock? _status; void Status() { if (_status != null) _status.Text = Discord.LinkStatus; }
    void Zoom() { var m = Screens.At(Native.Cursor); bool big = Bounds.Height > 750 * m.Scale; int w = (int)((big ? 900 : 1080) * m.Scale), h = (int)((big ? 690 : 900) * m.Scale); Place(m.Bounds.Left + (m.Bounds.Width - w) / 2, m.Bounds.Top + (m.Bounds.Height - h) / 2, w, h); }

    // Window buttons that show their symbols when the pointer is near, as on a Mac.
    FrameworkElement Lights()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Background = Brushes.Transparent }; var marks = new List<Symbol>();
        foreach (var (c, g, a) in new (Color, string, Action)[] { (Color.FromRgb(255, 95, 87), "xmark", Leave), (Color.FromRgb(254, 188, 46), "minus", () => WindowState = WindowState.Minimized), (Color.FromRgb(40, 200, 64), "plus", Zoom) })
        {
            var s = Ui.Icon(g, 8, Color.FromArgb(150, 0, 0, 0)); s.Opacity = 0; marks.Add(s); var d = new Grid { Width = 14, Height = 14, Margin = new Thickness(0, 0, 9, 0), Children = { new Ellipse { Fill = Ui.Br(c) }, s } }; d.MouseLeftButtonDown += (_, e) => e.Handled = true; d.MouseLeftButtonUp += (_, _) => a(); row.Children.Add(d);
        }
        row.MouseEnter += (_, _) => marks.ForEach(s => s.Opacity = 1); row.MouseLeave += (_, _) => marks.ForEach(s => s.Opacity = 0); return row;
    }

    void Tone() { foreach (GlassButton b in _nav.Children) b.Solid = (string)b.Tag == _tab ? Theme.Accent : null; foreach (GlassButton b in _nav.Children) { var t = (TextBlock)((StackPanel)b.Child).Children[1]; if ((string)b.Tag == _tab) t.Foreground = Brushes.White; else t.SetResourceReference(TextBlock.ForegroundProperty, "Fg"); } }
    public void Go(string tab)
    {
        var t = _tabs.FirstOrDefault(x => x.Name == tab); if (t.Name == null) t = _tabs[0];
        _tab = t.Name; _title.Text = t.Name; _page.Children.Clear(); _status = null; _scroll.ScrollToTop(); Tone();
        t.Build(); _page.BeginAnimation(OpacityProperty, null); _page.Opacity = 0; Ui.Fade(_page, 1, 170);
    }
    void Again() { double at = _scroll.VerticalOffset; var t = _tabs.First(x => x.Name == _tab); _page.Children.Clear(); t.Build(); _scroll.UpdateLayout(); _scroll.ScrollToVerticalOffset(at); }

    // ---------------------------------------------------------------- building blocks
    StackPanel? _group;
    void Group(string title)
    {
        if (title != "") { var t = Ui.Text(title, 13, FontWeights.SemiBold); t.Margin = new Thickness(6, 18, 0, 8); _page.Children.Add(t); }
        _group = new StackPanel(); var b = new Border { CornerRadius = new CornerRadius(16), Child = _group, Padding = new Thickness(16, 2, 16, 2), Margin = new Thickness(0, title == "" ? 14 : 0, 0, 0) }; b.SetResourceReference(Border.BackgroundProperty, "Card"); _page.Children.Add(b);
    }
    void Row(string label, FrameworkElement control, string note = "")
    {
        if (_group!.Children.Count > 0) { var l = new Border { Height = 1 }; l.SetResourceReference(Border.BackgroundProperty, "Line"); _group.Children.Add(l); }
        var g = new Grid { MinHeight = 46 }; g.ColumnDefinitions.Add(new()); g.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        var text = Ui.Col(1, Ui.Text(label, 13.5)); text.VerticalAlignment = VerticalAlignment.Center; text.Margin = new Thickness(0, 7, 16, 8);
        if (note != "") { var n = Ui.Text(note, 12, null, "FgDim"); n.TextWrapping = TextWrapping.Wrap; text.Children.Add(n); }
        control.HorizontalAlignment = HorizontalAlignment.Right; control.VerticalAlignment = VerticalAlignment.Center;
        g.Children.Add(text); g.Children.Add(control.At(0, 1)); _group.Children.Add(g);
    }
    void Switch(string label, Func<bool> get, Action<bool> set, string note = "") { var t = new Toggle(get()); t.Changed += v => { set(v); Settings.Commit(); }; Row(label, t, note); }
    void Has(string label, List<string> list, string id, string note = "") => Switch(label, () => list.Contains(id), v => { list.Remove(id); if (v) list.Add(id); }, note);
    void Pick<T>(string label, T now, Action<T> set, params (string, T)[] opts) =>
        Row(label, new Segments(opts.Select(o => o.Item1).ToArray(), Array.FindIndex(opts, o => Equals(o.Item2, now)), i => { set(opts[i].Item2); Settings.Commit(); }));
    /// <summary>Mac pop-up button, for longer lists.</summary>
    void Choose<T>(string label, Func<T> get, Action<T> set, string note, params (string Name, T Value)[] opts)
    {
        var t = Ui.Text("", 13, FontWeights.Medium); var b = new GlassButton(Ui.Row(9, t, Ui.Icon("down", 10, "FgDim")), double.NaN, 30, 9, "Fill") { PressScale = 0.97 }; ((StackPanel)b.Child).Margin = new Thickness(13, 0, 11, 0);
        void Show() => t.Text = opts.FirstOrDefault(o => Equals(o.Value, get())).Name ?? get()?.ToString() ?? ""; Show();
        b.Click += () => { var p = b.PointToScreen(new Point(b.ActualWidth, b.ActualHeight + 4)); GlassMenu.Open(opts.Select(o => new MenuEntry(o.Name, () => { set(o.Value); Settings.Commit(); Show(); }, "", Equals(o.Value, get()))), new POINT { X = (int)p.X - 200, Y = (int)p.Y }); };
        Row(label, b, note);
    }
    void Slide(string label, double min, double max, double now, Action<double> set, Func<double, string> show, string note = "")
    {
        var v = Ui.Digits(show(now), 12.5, null, "FgDim"); v.Width = 48; v.TextAlignment = TextAlignment.Right;
        var s = new FillSlider(false, 5, 2.5, "FillHover", (Brush)Application.Current.Resources["Accent"], true) { Width = 200, Height = 26 }; s.Value = (now - min) / (max - min);
        s.Changed += x => { double n = min + x * (max - min); set(n); v.Text = show(n); Settings.Commit(); };
        Row(label, Ui.Row(8, s, v), note);
    }
    static GlassButton Push(string text, Action a, Color? c = null)
    {
        var t = Ui.Text(text, 13, FontWeights.Medium); t.Margin = new Thickness(15, 0, 15, 0); var b = new GlassButton(t, double.NaN, 30, 15, "FillHover") { Solid = c, PressScale = 0.95 }; if (c != null) t.Foreground = Brushes.White; b.Click += a; return b;
    }
    static string Pct(double v) => $"{v * 100:0}%";
    void Displays(string label, string now, Action<string> set)
    {
        var all = Screens.All(); if (all.Count < 2) return;
        Pick(label, all.Any(m => m.Device == now) ? now : all.First(m => m.Primary).Device, set, all.Select(m => (m.Primary ? "Main" : m.Device.Replace(@"\\.\DISPLAY", "Display "), m.Device)).ToArray());
    }

    // ---------------------------------------------------------------- one-click looks
    static void Look(GlassStyle glass, GlassStyle island, double refr, double blur, double tint, double chroma, double shine, BarStyle bar, IconStyle icons, string? accent = null, bool notch = false)
    {
        S.Glass = glass; S.IslandGlass = island; S.Refraction = refr; S.Blur = blur; S.Tint = tint; S.Chroma = chroma; S.Shine = shine; S.MenuBarStyle = bar; S.DockIcons = icons; S.IslandNotch = notch; S.DockGlass = null; if (accent != null) S.Accent = accent; Settings.Commit();
    }
    static readonly (string Name, Color A, Color B, bool Dark, byte Glass, Action Use)[] Looks =
    [
        ("Liquid Glass", Color.FromRgb(56, 118, 255), Color.FromRgb(190, 90, 240), false, 90, () => Look(GlassStyle.Liquid, GlassStyle.Liquid, 0.6, 5, 0.26, 0.35, 1, BarStyle.Clear, IconStyle.Auto)),
        ("iPhone", Color.FromRgb(255, 140, 70), Color.FromRgb(255, 60, 120), true, 80, () => Look(GlassStyle.Liquid, GlassStyle.Solid, 0.55, 9, 0.34, 0.25, 0.9, BarStyle.Clear, IconStyle.Auto)),
        ("MacBook", Color.FromRgb(70, 170, 210), Color.FromRgb(40, 80, 160), true, 110, () => Look(GlassStyle.Frosted, GlassStyle.Solid, 0.3, 14, 0.3, 0, 0.8, BarStyle.Glass, IconStyle.Auto, null, true)),
        ("Clear", Color.FromRgb(60, 190, 150), Color.FromRgb(40, 110, 200), false, 42, () => Look(GlassStyle.Liquid, GlassStyle.Liquid, 0.85, 1.5, 0.06, 0.5, 1.2, BarStyle.Clear, IconStyle.Clear)),
        ("Midnight", Color.FromRgb(36, 38, 60), Color.FromRgb(12, 12, 20), true, 26, () => Look(GlassStyle.Solid, GlassStyle.Solid, 0, 10, 0.8, 0, 0.5, BarStyle.Solid, IconStyle.Dark, "#BF5AF2")),
        ("Tinted", Color.FromRgb(255, 120, 60), Color.FromRgb(120, 30, 20), true, 70, () => Look(GlassStyle.Liquid, GlassStyle.Liquid, 0.5, 8, 0.45, 0.2, 0.9, BarStyle.Glass, IconStyle.Tinted, "#FF9F0A"))
    ];
    public static void UseLook(string name) => Looks.FirstOrDefault(l => l.Name.Replace(" ", "").Equals(name.Replace(" ", ""), StringComparison.OrdinalIgnoreCase)).Use?.Invoke();
    FrameworkElement Presets()
    {
        var grid = new UniformGrid { Columns = 3, Margin = new Thickness(-5, 0, -5, 0) };
        foreach (var l in Looks)
        {
            var pic = new Grid { Height = 84 }; pic.Children.Add(new Border { CornerRadius = new CornerRadius(14), Background = new LinearGradientBrush(l.A, l.B, 50) });
            var pill = new Border { Width = 40, Height = 11, CornerRadius = new CornerRadius(5.5), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 7, 0, 0), Background = l.Dark ? Brushes.Black : Ui.Br(Color.FromArgb(l.Glass, 255, 255, 255)), BorderBrush = Ui.Br(Color.FromArgb(150, 255, 255, 255)), BorderThickness = new Thickness(l.Dark ? 0 : 0.8) };
            var dots = Ui.Row(4, Enumerable.Range(0, 5).Select(i => (UIElement)new Border { Width = 12, Height = 12, CornerRadius = new CornerRadius(3.4), Background = l.Name == "Clear" ? Ui.Br(Color.FromArgb(120, 255, 255, 255)) : l.Name == "Midnight" ? Ui.Br(Color.FromRgb(58, 58, 68)) : l.Name == "Tinted" ? Ui.Br(Theme.Orange) : new[] { Brushes.White, Ui.Br(Theme.Blurple), Ui.Br(Theme.Green), Ui.Br(Theme.Blue), Ui.Br(Theme.Orange) }[i] }).ToArray());
            var bar = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(6, 5, 6, 5), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 7), Background = l.Name == "Midnight" ? Ui.Br(Color.FromRgb(14, 14, 18)) : Ui.Br(Color.FromArgb(l.Glass, 255, 255, 255)), BorderBrush = Ui.Br(Color.FromArgb(130, 255, 255, 255)), BorderThickness = new Thickness(0.8), Child = dots };
            pic.Children.Add(pill); pic.Children.Add(bar); var n = Ui.Text(l.Name, 12.5, FontWeights.Medium); n.HorizontalAlignment = HorizontalAlignment.Center;
            var b = new GlassButton(Ui.Col(6, pic, n), double.NaN, 120, 18) { Margin = new Thickness(5, 0, 5, 6), Padding = new Thickness(5), PressScale = 0.95 }; b.Click += () => { l.Use(); Dispatcher.BeginInvoke(DispatcherPriority.Background, Again); }; grid.Children.Add(b);
        }
        return grid;
    }
    FrameworkElement Swatches()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var h in new[] { "#0A84FF", "#BF5AF2", "#FF375F", "#FF453A", "#FF9F0A", "#FFD60A", "#30D158", "#8E8E93" })
        {
            var c = (Color)ColorConverter.ConvertFromString(h); bool on = S.Accent.Equals(h, StringComparison.OrdinalIgnoreCase); var g = new Grid { Width = 26, Height = 26, Background = Brushes.Transparent, Children = { new Ellipse { Width = 19, Height = 19, Fill = Ui.Br(c) } } };
            if (on) g.Children.Add(new Ellipse { Width = 7, Height = 7, Fill = Brushes.White }); g.MouseLeftButtonUp += (_, _) => { S.Accent = h; Settings.Commit(); Dispatcher.BeginInvoke(DispatcherPriority.Background, Again); }; row.Children.Add(g);
        }
        return row;
    }

    // ---------------------------------------------------------------- pages
    void Appearance()
    {
        var t = Ui.Text("Looks", 13, FontWeights.SemiBold); t.Margin = new Thickness(6, 10, 0, 6); _page.Children.Add(t); _page.Children.Add(Presets());
        Group("Colors");
        Pick("Appearance", S.Theme, v => S.Theme = v, ("Auto", LiquidShell.Look.Auto), ("Dark", LiquidShell.Look.Dark), ("Light", LiquidShell.Look.Light));
        Row("Accent color", Swatches());
        var hex = new TextBox { Width = 110, Text = S.Accent }; hex.TextChanged += (_, _) => { try { ColorConverter.ConvertFromString(hex.Text); if (hex.Text.Length is 7 or 9) { S.Accent = hex.Text; Settings.Commit(); } } catch { } }; Row("Custom accent", hex, "Any color code, such as #FF6B35");
        Group("Material");
        Pick("Style", S.Glass, v => S.Glass = v, ("Liquid Glass", GlassStyle.Liquid), ("Frosted", GlassStyle.Frosted), ("Solid", GlassStyle.Solid));
        Slide("Refraction", 0, 1, S.Refraction, v => S.Refraction = v, Pct, "How strongly edges bend what is behind them");
        Slide("Blur", 0, 24, S.Blur, v => S.Blur = v, v => $"{v:0.#}"); Slide("Tint", 0, 0.85, S.Tint, v => S.Tint = v, Pct); Slide("Edge shine", 0, 1.6, S.Shine, v => S.Shine = v, Pct);
        Slide("Rainbow edge", 0, 1, S.Chroma, v => S.Chroma = v, Pct); Slide("Color boost", 0.5, 2, S.Saturation, v => S.Saturation = v, Pct);
        Switch("Light follows the pointer", () => S.PointerLight, v => S.PointerLight = v);
        Group("Text");
        Choose("Font", () => S.Font, v => S.Font = v, "Automatic uses SF Pro or Inter if you install them", [("Automatic", ""), .. Fonts.SystemFontFamilies.Select(f => f.Source).Where(f => new[] { "SF Pro", "Inter", "Segoe UI Variable Text", "Segoe UI", "Bahnschrift", "Calibri", "Arial", "Verdana" }.Any(x => f.Equals(x, StringComparison.OrdinalIgnoreCase) || f.StartsWith("SF Pro"))).OrderBy(f => f).Select(f => (f, f))]);
        Group("Share your look");
        Row("Save or load everything on these pages", Ui.Row(8, Push("Load", () => { var d = new Microsoft.Win32.OpenFileDialog { Filter = "LiquidShell look|*.json" }; if (d.ShowDialog() != true) return; try { Settings.Import(d.FileName); Dispatcher.BeginInvoke(DispatcherPriority.Background, Again); } catch (Exception e) { Log.Write("Import: " + e.Message); } }),
            Push("Save", () => { var d = new Microsoft.Win32.SaveFileDialog { Filter = "LiquidShell look|*.json", FileName = "My look.json" }; if (d.ShowDialog() == true) Settings.Export(d.FileName); })), "Your Discord details and pinned apps are left out");
    }
    void MotionPage()
    {
        Group("Animation");
        Slide("Speed", 0.5, 2, S.MotionSpeed, v => S.MotionSpeed = v, Pct); Slide("Bounce", 0, 1, S.MotionBounce, v => S.MotionBounce = v, Pct, "How far things overshoot before they settle");
        Slide("Motion blur", 0, 1, S.MotionBlur, v => S.MotionBlur = v, Pct, "Soft smear on everything that moves");
        Switch("Blur app windows", () => S.WindowBlur, v => S.WindowBlur = v, "Also while you drag, open, snap or maximize any program");
        Switch("Reduce motion", () => S.ReduceMotion, v => S.ReduceMotion = v, "Short, simple transitions");
        Group("Try it"); Row("Island", Ui.Row(8, Push("Open", () => LiquidShell.App.Island?.Toggle()), Push("Unlock", () => LiquidShell.App.Island?.Unlock()))); Row("Control Center", Push("Open", () => LiquidShell.App.ToggleControlCenter(Screens.Find(S.Display))));
        Group("Performance");
        Pick("Glass updates", S.GlassFps, v => S.GlassFps = v, ("Low", 15), ("Medium", 30), ("Full", 60));
        Switch("Show in screenshots and streams", () => S.ShowInCaptures, v => S.ShowInCaptures = v, "Glass then refracts your wallpaper instead of live windows");
    }
    void Island()
    {
        Group("Position");
        Switch("Show Dynamic Island", () => S.IslandEnabled, v => S.IslandEnabled = v);
        Pick("Side", S.IslandSide, v => { S.IslandSide = v; S.IslandOffset = 50; }, ("Top", Side.Top), ("Bottom", Side.Bottom), ("Left", Side.Left), ("Right", Side.Right));
        Slide("Position along edge", 0, 100, S.IslandOffset, v => S.IslandOffset = v, v => $"{v:0}%", "You can also drag the island to any edge");
        Displays("Display", S.IslandDisplay != "" ? S.IslandDisplay : S.Display, v => S.IslandDisplay = v);
        Group("Look");
        Pick("Material", S.IslandGlass, v => S.IslandGlass = v, ("Liquid Glass", GlassStyle.Liquid), ("Frosted", GlassStyle.Frosted), ("Black", GlassStyle.Solid));
        Slide("Size", 0.8, 1.6, S.IslandScale, v => S.IslandScale = v, Pct); Slide("Width", 0.7, 1.8, S.IslandWidth, v => S.IslandWidth = v, Pct); Slide("Thickness", 0, 16, S.IslandHeight, v => S.IslandHeight = Math.Round(v), v => $"+{v:0}");
        Switch("Notch shape", () => S.IslandNotch, v => S.IslandNotch = v, "Joins the screen edge like a MacBook notch");
        Switch("Match album colors", () => S.IslandArtColors, v => S.IslandArtColors = v); Switch("Album glow", () => S.IslandGlow, v => S.IslandGlow = v, "The open player takes on the color of the cover");
        Group("When idle");
        Pick("Show", S.IslandIdle, v => S.IslandIdle = v, ("Time", "time"), ("Date", "date"), ("System", "stats"), ("Nothing", "none"));
        Switch("Hide when idle", () => S.IslandHideWhenIdle, v => S.IslandHideWhenIdle = v);
        Group("Behavior");
        Switch("Open on hover", () => S.IslandHoverExpand, v => S.IslandHoverExpand = v); Switch("Show song title on track change", () => S.IslandTrackPopup, v => S.IslandTrackPopup = v); Switch("Show volume changes", () => S.IslandVolumeHud, v => S.IslandVolumeHud = v);
        Switch("Show headphones and speakers connecting", () => S.IslandDevices, v => S.IslandDevices = v); Switch("Unlock animation", () => S.IslandUnlock, v => S.IslandUnlock = v);
        Switch("Show other players", () => S.OtherPlayers, v => S.OtherPlayers = v, "Browser video and other music apps, when Spotify is not playing"); Switch("Show over full screen apps", () => S.IslandInFullscreen, v => S.IslandInFullscreen = v);
        Group("Pages"); foreach (var (id, n) in new[] { ("media", "Now playing"), ("call", "Discord calls"), ("timer", "Timer"), ("shelf", "File shelf"), ("stats", "System") }) Has(n, S.IslandPages, id);
    }
    void DockPage()
    {
        Group("Dock");
        Switch("Show Dock", () => S.DockEnabled, v => S.DockEnabled = v); Pick("Position on screen", S.DockSide, v => S.DockSide = v, ("Left", Side.Left), ("Bottom", Side.Bottom), ("Right", Side.Right));
        Slide("Size", 34, 80, S.DockSize, v => S.DockSize = Math.Round(v), v => $"{v:0}"); Slide("Magnification", 1, 2.2, S.DockMagnify, v => S.DockMagnify = v, v => v < 1.03 ? "Off" : Pct(v)); Slide("Spacing", 0, 18, S.DockSpacing, v => S.DockSpacing = Math.Round(v), v => $"{v:0}");
        Switch("Hide automatically", () => S.DockAutoHide, v => S.DockAutoHide = v); Displays("Display", S.Display, v => S.Display = v);
        Group("Icons");
        Choose("Icon style", () => S.DockIcons, v => S.DockIcons = v, "Applies to the Dock, Apps and Spotlight", ("Automatic", IconStyle.Auto), ("Light", IconStyle.Light), ("Dark", IconStyle.Dark), ("Clear Glass", IconStyle.Clear), ("Tinted", IconStyle.Tinted), ("Windows Originals", IconStyle.Original));
        Choose("Dock material", () => S.DockGlass, v => S.DockGlass = v, "", ("Same as everything else", null), ("Liquid Glass", GlassStyle.Liquid), ("Frosted", GlassStyle.Frosted), ("Solid", GlassStyle.Solid));
        Switch("Show running apps", () => S.DockShowRunning, v => S.DockShowRunning = v); Switch("Dots under open apps", () => S.DockDots, v => S.DockDots = v); Switch("Unread badges", () => S.DockBadges, v => S.DockBadges = v, "For apps that show a count in their window title"); Switch("Window previews on hover", () => S.DockPreviews, v => S.DockPreviews = v);
        Group("Windows taskbar");
        Pick("Taskbar", S.Taskbar, v => S.Taskbar = v, ("Hidden", TaskbarMode.Hidden), ("See-through", TaskbarMode.Transparent), ("Normal", TaskbarMode.Normal)); Slide("See-through strength", 0.1, 0.8, 1 - S.TaskbarOpacity, v => S.TaskbarOpacity = 1 - v, Pct, "Windows fades the whole taskbar, icons included");
        Group("Pinned apps");
        Row("Import from the taskbar", Push("Import", () => { foreach (var p in Apps.ImportTaskbarPins()) if (S.DockPins!.All(x => !x.Key.Equals(p.Key, StringComparison.OrdinalIgnoreCase))) S.DockPins!.Add(p); Settings.Commit(); }), "Drop an app on the Dock to pin it, drag icons to reorder them, or drag one away to remove it. Right-click to change its picture.");
    }
    void MenuBar()
    {
        Group("Menu Bar");
        Switch("Show menu bar", () => S.MenuBarEnabled, v => S.MenuBarEnabled = v); Switch("Show on every display", () => S.MenuBarEverywhere, v => S.MenuBarEverywhere = v);
        Pick("Style", S.MenuBarStyle, v => S.MenuBarStyle = v, ("Clear", BarStyle.Clear), ("Glass", BarStyle.Glass), ("Solid", BarStyle.Solid));
        var logos = new StackPanel { Orientation = Orientation.Horizontal }; foreach (var l in new[] { "spark", "windows", "command", "drop", "heart", "bolt", "circle" }) { var b = GlassButton.Glyph(l, () => { S.MenuLogo = l; Settings.Commit(); Dispatcher.BeginInvoke(DispatcherPriority.Background, Again); }, 30, 15, "", l); b.Solid = S.MenuLogo == l ? Theme.Accent : null; logos.Children.Add(b); }
        logos.Children.Add(new Border { Width = 8 }); logos.Children.Add(Push("Picture", () => { var d = new Microsoft.Win32.OpenFileDialog { Title = "Choose a menu bar logo", Filter = "Pictures|*.png;*.jpg;*.jpeg;*.ico;*.webp;*.bmp" }; if (d.ShowDialog() == true) { S.MenuLogo = d.FileName; Settings.Commit(); } })); Row("Logo", logos);
        Group("Show in the menu bar"); foreach (var (id, n) in new[] { ("network", "Network"), ("volume", "Volume"), ("search", "Spotlight"), ("control", "Control Center"), ("battery", "Battery"), ("song", "Song title"), ("load", "CPU and memory") }) Has(n, S.MenuItems, id);
        Group("Clock"); Switch("Day of the week", () => S.ClockWeekday, v => S.ClockWeekday = v); Switch("Date", () => S.ClockDate, v => S.ClockDate = v); Switch("Seconds", () => S.ClockSeconds, v => S.ClockSeconds = v); Switch("24-hour time", () => S.Clock24h, v => S.Clock24h = v);
    }
    void Control()
    {
        Group("Arrange");
        Row("Control Center", Push("Edit", () => LiquidShell.App.EditPanel(false), Theme.Accent), "Drag to rearrange, resize from the corner, remove with the minus button, or add more."); Row("Widgets", Push("Edit", () => LiquidShell.App.EditPanel(true), Theme.Accent), "The panel that opens when you click the clock");
        Group("Tips"); Row("Press and hold a control to expand it", Ui.Text("", 13)); Row("Press and hold an empty spot to edit", Ui.Text("", 13));
        Group("Reset"); Row("Put the original controls and widgets back", Push("Reset", () => { S.Controls = [.. Settings.DefaultControls]; S.Today = [.. Settings.DefaultToday]; Settings.Commit(); }));
    }
    void DiscordPage()
    {
        Group("Calls"); Row("Call detection", Ui.Text("On", 13, null, "FgDim"), "Works without setup. Shows the channel and call time, and mute, deafen and leave press Discord's own buttons.");
        Group("Link your account (optional)"); Row("Status", _status = Ui.Text(Discord.LinkStatus, 13, null, "FgDim"), "Adds who is in the call, who is talking, and message notifications.");
        var id = new TextBox { Width = 230, Text = S.DiscordClientId }; var sec = new PasswordBox { Width = 230, Password = S.DiscordSecret == "" ? "" : "\u2022\u2022\u2022\u2022\u2022\u2022\u2022\u2022" }; bool edited = false; sec.PasswordChanged += (_, _) => edited = true;
        Switch("Show messages in the island", () => S.IslandMessages, v => S.IslandMessages = v, "Needs a linked account. Shows whatever Discord would notify you about.");
        Row("Client ID", id); Row("Client secret", sec, "Stored encrypted for your Windows account");
        Row("Connection", Ui.Row(8, Push("Unlink", Discord.Unlink), Push("Link", () => { S.DiscordClientId = id.Text.Trim(); if (edited) S.DiscordSecret = Settings.Protect(sec.Password.Trim()); Settings.Commit(); if (S.DiscordClientId != "") Discord.Link(true); }, Theme.Blurple)));
        Group("How to get these"); Row("1. Create an application", Push("Open Discord Developer Portal", () => Pc.Open("https://discord.com/developers/applications")), "Any name works. Only you will use it."); Row("2. Add a redirect", Ui.Text("http://localhost", 13, FontWeights.SemiBold), "On its OAuth2 page, add this address under Redirects."); Row("3. Copy the ID and secret", Ui.Text("", 13), "Paste them above, press Link, then approve the request inside Discord.");
    }
    void General()
    {
        Group("General");
        var auto = new Toggle(Pc.AutoStart); auto.Changed += v => Pc.AutoStart = v; Row("Start with Windows", auto); Switch("Keyboard shortcuts", () => S.Hotkeys, v => S.Hotkeys = v); Switch("Alt Space opens Spotlight", () => S.SpotlightAltSpace, v => S.SpotlightAltSpace = v, "When off, use Ctrl Alt Space");
        Group("Shortcuts"); foreach (var (k, n) in new[] { (LiquidShell.App.SpotlightKeys, "Spotlight"), ("Ctrl Alt C", "Control Center"), ("Ctrl Alt I", "Open the island"), ("Ctrl Alt A", "Apps"), ("Ctrl Alt T", "Show the Windows taskbar") }) Row(n, Ui.Text(k, 13, null, "FgDim"));
        Group("Reset"); Row("Restore default settings", Push("Reset", () => { if (Pc.Confirm("Reset every setting to its default? Pinned apps and the Discord link are kept.", "Reset")) { Settings.Reset(); Dispatcher.BeginInvoke(DispatcherPriority.Background, Again); } })); Row("Quit and restore Windows", Push("Quit LiquidShell", LiquidShell.App.Quit), "The normal taskbar comes back");
    }
}
