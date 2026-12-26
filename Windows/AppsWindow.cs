namespace LiquidShell;

/// <summary>Launchpad: every installed app in a searchable glass grid, with the same icon style as the dock.</summary>
public sealed class AppsWindow : ShellWindow
{
    static List<StartApp>? _cache;
    readonly WrapPanel _wrap = new();
    readonly TextBox _search = new() { FontSize = 15 };
    readonly TextBlock _hint = Ui.Text("Search", 15, null, "FgFaint"), _none = Ui.Text("Loading apps", 14, null, "FgDim");
    readonly ScrollViewer _scroll; readonly Grid _root; readonly GlassSurface _glass = new() { Radius = new CornerRadius(38), Pad = 14, Margin = new Thickness(18) };
    readonly ScaleTransform _scale = new(0.92, 0.92); readonly Spring _in = new(0, 300, 24);
    List<StartApp> _shown = []; bool _closing;

    public AppsWindow(Monitor m)
    {
        TakesFocus = true; ShowActivated = true;
        _scroll = new ScrollViewer { Content = _wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 14, 0, 0) };
        _hint.Margin = new Thickness(38, 0, 0, 0); _hint.IsHitTestVisible = false; _none.HorizontalAlignment = HorizontalAlignment.Center;
        var g = new Grid { Margin = new Thickness(24, 22, 14, 16) }; g.RowDefinitions.Add(new() { Height = GridLength.Auto }); g.RowDefinitions.Add(new());
        var field = new Border { Height = 38, CornerRadius = new CornerRadius(19), Margin = new Thickness(170, 0, 180, 0) }; field.SetResourceReference(Border.BackgroundProperty, "Fill"); _search.SetResourceReference(StyleProperty, "Bare"); _search.Margin = new Thickness(35, 0, 14, 0);
        var glass = Ui.Icon("search", 15, "FgDim"); glass.HorizontalAlignment = HorizontalAlignment.Left; glass.Margin = new Thickness(14, 0, 0, 0); field.Child = new Grid { Children = { glass, _hint, _search } };
        g.Children.Add(field); g.Children.Add(_scroll.At(1)); g.Children.Add(_none.At(1));
        _root = new Grid { Children = { _glass, new Border { Margin = new Thickness(18), Child = g } }, Opacity = 0, RenderTransform = _scale, RenderTransformOrigin = new Point(0.5, 0.55) }; Content = _root;
        int w = (int)(800 * m.Scale), h = (int)(620 * m.Scale);
        Place(m.Bounds.Left + (m.Bounds.Width - w) / 2, m.Bounds.Top + (m.Bounds.Height - h) / 2, w, h);
        _search.TextChanged += (_, _) => { _hint.Visibility = _search.Text == "" ? Visibility.Visible : Visibility.Collapsed; Filter(); };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Dismiss(); else if (e.Key == Key.Enter && _shown.Count > 0) Launch(_shown[0]); };
        Deactivated += (_, _) => { if (GlassMenu.Current == null) Dismiss(); };
        Loaded += (_, _) => { Activate(); _search.Focus(); _in.Target = 1; Ticker.Run(this, Frame); };
        Load();
    }
    bool Frame(double dt)
    {
        dt = Warm(dt); bool more = _in.Step(dt); double v = _in.Value; _scale.ScaleX = _scale.ScaleY = 0.9 + 0.1 * v; _root.Opacity = Math.Clamp(v * 1.4, Faint, 1); _glass.Strength = 1; Freeze(_root, Flat && more); if (!Flat || !more) _glass.Sync(); Smear.Scaled(_root, _scale.ScaleX, dt);
        if (!more && _closing) Retire(); else if (!more) Rest(); return more;
    }
    async void Load()
    {
        try { _cache ??= await Apps.Installed(); Filter(); } catch { _none.Text = "Could not read the app list"; }
    }
    readonly Dictionary<string, GlassButton> _made = [];
    void Filter()
    {
        if (_cache == null) return;
        var q = _search.Text.Trim();
        _shown = _cache.Where(a => a.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase)).OrderBy(a => q != "" && !a.Name.StartsWith(q, StringComparison.CurrentCultureIgnoreCase)).ToList();
        _wrap.Children.Clear(); _scroll.ScrollToTop();
        _none.Text = "No apps match"; _none.Visibility = _shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Put(_ready ? _shown.Count : 36);
    }
    bool _ready;
    /// <summary>Only the first screenful is there while the window opens; the rest joins once it has settled.</summary>
    void Rest() { if (_ready) return; _ready = true; More(); }
    void More() { if (_closing || _wrap.Children.Count >= _shown.Count) return; Put(_wrap.Children.Count + 12); Dispatcher.BeginInvoke(DispatcherPriority.Background, More); }
    void Put(int upTo)
    {
        for (int i = _wrap.Children.Count; i < Math.Min(upTo, _shown.Count); i++) { var a = _shown[i]; if (!_made.TryGetValue(a.Launch, out var b)) _made[a.Launch] = b = Cell(a); _wrap.Children.Add(b); }
    }
    GlassButton Cell(StartApp a)
    {
        var img = new Image { Width = 62, Height = 62 }; Icon(img, a.Launch);
        var t = Ui.Text(a.Name, 12, FontWeights.Medium); t.HorizontalAlignment = HorizontalAlignment.Center; t.MaxWidth = 100;
        var b = new GlassButton(Ui.Col(6, img, t), 119, 112, 22) { PressScale = 0.92 }; ((StackPanel)b.Child).VerticalAlignment = VerticalAlignment.Center;
        b.Click += () => Launch(a);
        b.RightClick = () =>
        {
            bool pinned = Settings.Current.DockPins?.Any(p => p.Launch == a.Launch) == true;
            GlassMenu.Open([new("Open", () => Launch(a), "right"), new("Add to Dock", () => { var id = a.Launch["shell:AppsFolder\\".Length..]; Settings.Current.DockPins!.Add(new PinnedApp { Name = a.Name, Launch = a.Launch, Icon = a.Launch, Key = id.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? Path.GetFileName(id) : id }); Settings.Commit(); }, "\uE718", false, !pinned)], Native.Cursor);
        };
        return b;
        static async void Icon(Image i, string p) { try { i.Source = await IconArt.Get(p, 124); } catch { } }
    }
    void Launch(StartApp a) { Dismiss(); Pc.Open("explorer.exe", $"\"{a.Launch}\""); }
    public void Dismiss() { if (_closing) return; _closing = true; App.OnAppsClosed(this); _in.K = 560; _in.D = 48; _in.Target = 0; Ticker.Run(this, Frame); }
}
