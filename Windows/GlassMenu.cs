namespace LiquidShell;

public sealed record MenuEntry(string Text, Action? Act = null, string Glyph = "", bool Checked = false, bool Enabled = true, string Hint = "", bool Danger = false)
{
    public static readonly MenuEntry Line = new("-");
    public static MenuEntry Head(string t) => new(t, null, "#");
}

/// <summary>Glass pop-up menu that does not steal focus from the app being used.</summary>
public sealed class GlassMenu : ShellWindow
{
    public static GlassMenu? Current { get; private set; }
    public object? Source { get; private set; }
    public event Action? Dismissed;

    /// <param name="at">Anchor in physical pixels.</param>
    /// <param name="grow">Direction the menu opens in, relative to the anchor.</param>
    public static void Open(IEnumerable<MenuEntry> items, POINT at, Side grow = Side.Bottom, object? owner = null, bool center = false)
    {
        Current?.Dismiss();
        var m = new GlassMenu { Source = owner };
        m.Build(items);
        m.ShowAt(at, grow, center);
        Current = m;
    }

    void Build(IEnumerable<MenuEntry> items)
    {
        var col = new StackPanel { Margin = new Thickness(6) };
        foreach (var i in items)
        {
            if (i.Text == "-") { var l = new Border { Height = 1, Margin = new Thickness(10, 5, 10, 5) }; l.SetResourceReference(Border.BackgroundProperty, "Line"); col.Children.Add(l); continue; }
            if (i.Glyph == "#") { var t = Ui.Text(i.Text, 12, FontWeights.SemiBold, "FgDim"); t.Margin = new Thickness(10, 5, 10, 4); col.Children.Add(t); continue; }
            var g = new Grid { Margin = new Thickness(8, 0, 10, 0) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) }); g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var icon = Ui.Icon(i.Checked ? "check" : i.Glyph, 14); icon.HorizontalAlignment = HorizontalAlignment.Left;
            g.Children.Add(icon.At(0, 0)); var label = Ui.Text(i.Text, 13); g.Children.Add(label.At(0, 1));
            if (i.Danger) label.Foreground = icon.Foreground = Ui.Br(Theme.Red);
            TextBlock? h = null; if (i.Hint != "") { h = Ui.Text(i.Hint, 12.5, null, "FgFaint"); h.Margin = new Thickness(28, 0, 0, 0); g.Children.Add(h.At(0, 2)); }
            var b = new Border { Child = g, Height = 26, CornerRadius = new CornerRadius(8), Background = Brushes.Transparent, MinWidth = 200, Opacity = i.Enabled ? 1 : 0.38 };
            if (i.Enabled)
            {
                void Lit(bool on)
                {
                    if (on) b.SetResourceReference(Border.BackgroundProperty, "Accent"); else b.Background = Brushes.Transparent;
                    if (on) { label.Foreground = icon.Foreground = Brushes.White; if (h != null) h.Foreground = Brushes.White; }
                    else { if (i.Danger) label.Foreground = icon.Foreground = Ui.Br(Theme.Red); else { label.SetResourceReference(TextBlock.ForegroundProperty, "Fg"); icon.SetResourceReference(Symbol.ForegroundProperty, "Fg"); } h?.SetResourceReference(TextBlock.ForegroundProperty, "FgFaint"); }
                }
                b.MouseEnter += (_, _) => Lit(true); b.MouseLeave += (_, _) => Lit(false);
                b.MouseLeftButtonUp += (_, _) =>
                {
                    // The chosen row blinks once before the menu goes, as on a Mac.
                    if (_picked) return; _picked = true; int n = 0; var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(45) };
                    t.Tick += (_, _) => { Lit(++n % 2 == 0); if (n >= 2) { t.Stop(); Dismiss(); i.Act?.Invoke(); } }; t.Start();
                };
            }
            col.Children.Add(b);
        }
        Content = new Grid { Children = { new GlassSurface { Radius = new CornerRadius(13), Pad = 0 }, col } };
    }

    bool _picked;
    void ShowAt(POINT at, Side grow, bool center)
    {
        var m = Screens.At(at);
        Place(at.X, at.Y, 10, 10);
        var root = (Grid)Content; root.Opacity = 0;
        root.Measure(new Size(420, 1000));
        int w = (int)Math.Ceiling(root.DesiredSize.Width * m.Scale), h = (int)Math.Ceiling(root.DesiredSize.Height * m.Scale);
        int x = grow switch { Side.Left => at.X - w, Side.Right => at.X, _ => center ? at.X - w / 2 : at.X };
        int y = grow switch { Side.Top => at.Y - h, Side.Bottom => at.Y, _ => at.Y - h / 2 };
        x = Math.Clamp(x, m.Bounds.Left + 6, Math.Max(m.Bounds.Left + 6, m.Bounds.Right - w - 6));
        y = Math.Clamp(y, m.Bounds.Top + 6, Math.Max(m.Bounds.Top + 6, m.Bounds.Bottom - h - 6));
        Place(x, y, w, h);
        Show();
        Place(x, y, w, h);
        Ui.Fade(root, 1, 150);
        ClickWatcher.Watch(this, p => Bounds.Contains(p), Dismiss);
    }

    bool _gone;
    public void Dismiss()
    {
        if (_gone) return;
        _gone = true;
        ClickWatcher.Stop(this);
        if (Current == this) Current = null;
        Dismissed?.Invoke();
        IsHitTestVisible = false; var root = (UIElement)Content; Ui.Fade(root, 0, 110);
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) }; t.Tick += (_, _) => { t.Stop(); Close(); }; t.Start();
    }
}

/// <summary>Small modal question used before anything that cannot be undone.</summary>
public sealed class ConfirmWindow : ShellWindow
{
    public bool Accepted { get; private set; }
    public ConfirmWindow(string text, string yes)
    {
        TakesFocus = true; ShowActivated = true;
        var t = Ui.Text(text, 14); t.TextWrapping = TextWrapping.Wrap; t.TextAlignment = TextAlignment.Center;
        var no = new GlassButton(Ui.Text("Cancel", 13), double.NaN, 32, 10, "Fill"); no.Click += Close;
        var ok = new GlassButton(new TextBlock { Text = yes, FontSize = 13, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center }, double.NaN, 32, 10) { Solid = Theme.Red };
        ok.Click += () => { Accepted = true; Close(); };
        ((TextBlock)no.Child).HorizontalAlignment = ((TextBlock)ok.Child).HorizontalAlignment = HorizontalAlignment.Center;
        var row = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2 }; no.Margin = new Thickness(0, 0, 5, 0); ok.Margin = new Thickness(5, 0, 0, 0); row.Children.Add(no); row.Children.Add(ok);
        var g = new Grid { Margin = new Thickness(22) }; g.RowDefinitions.Add(new RowDefinition()); g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        g.Children.Add(t); g.Children.Add(row.At(1));
        Content = new Grid { Children = { new GlassSurface { Radius = new CornerRadius(24), Pad = 0 }, g } };
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        var body = (UIElement)Content; body.Opacity = 0; Loaded += (_, _) => Ui.Fade(body, 1, 160);
        SourceInitialized += (_, _) =>
        {
            var m = Screens.At(Native.Cursor); int w = (int)(320 * m.Scale), h = (int)(170 * m.Scale);
            Place(m.Bounds.Left + (m.Bounds.Width - w) / 2, m.Bounds.Top + (m.Bounds.Height - h) / 2, w, h);
        };
    }
}
