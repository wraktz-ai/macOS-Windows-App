using System.Data;
using System.Globalization;
using System.Text.RegularExpressions;

namespace LiquidShell;

/// <summary>Spotlight: one glass field that finds apps, open windows and settings, does sums, and searches files or the web.</summary>
public sealed class SpotlightWindow : ShellWindow
{
    sealed record Hit(string Title, string Note, string Glyph, string Icon, Action Run);
    static List<StartApp>? _apps;
    readonly TextBox _box = new() { FontSize = 23, BorderThickness = new Thickness(0) };
    readonly TextBlock _hint = Ui.Text("Spotlight Search", 23, FontWeights.Light, "FgFaint");
    readonly GlassSurface _glass = new() { Pad = 16, Radius = new CornerRadius(30) };
    readonly StackPanel _list = new() { Margin = new Thickness(10, 0, 10, 10) };
    readonly Canvas _canvas = new();
    readonly Grid _root = new();
    readonly Spring _h = new(60, 330, 29), _in = new(0, 330, 25);
    readonly ScaleTransform _scale = new(1, 1);
    List<Hit> _hits = []; int _sel; bool _closing;
    const double Wide = 640, Bar = 60, RowH = 46, Edge = 24;

    public SpotlightWindow(Monitor m, string query = "")
    {
        TakesFocus = true; ShowActivated = true; Content = _canvas; _canvas.Background = Brushes.Transparent;   /* gives motion blur a fixed frame to measure from */ _canvas.Children.Add(_glass); _canvas.Children.Add(_root);
        _box.SetResourceReference(StyleProperty, "Bare"); _box.FontWeight = FontWeights.Light; _box.SetResourceReference(FontFamilyProperty, "FontDisplay");
        var top = new Grid { Height = Bar }; var icon = Ui.Icon("search", 23, "FgDim"); icon.HorizontalAlignment = HorizontalAlignment.Left; icon.Margin = new Thickness(22, 0, 0, 0); _box.Margin = new Thickness(58, 0, 20, 0); _hint.Margin = new Thickness(61, 0, 0, 1); _hint.IsHitTestVisible = false;
        top.Children.Add(icon); top.Children.Add(_hint); top.Children.Add(_box);
        var col = new DockPanel(); DockPanel.SetDock(top, Dock.Top); col.Children.Add(top); col.Children.Add(_list); _root.Children.Add(col); _root.Width = Wide; _root.VerticalAlignment = VerticalAlignment.Top;
        Canvas.SetLeft(_root, Edge); Canvas.SetTop(_root, Edge); _root.RenderTransformOrigin = new Point(0.5, 0); _root.RenderTransform = _scale;
        int w = (int)((Wide + 2 * Edge) * m.Scale), h = (int)((Bar + RowH * 8 + 60 + 2 * Edge) * m.Scale); Place(m.Bounds.Left + (m.Bounds.Width - w) / 2, m.Bounds.Top + (int)(m.Bounds.Height * 0.2), w, h);
        _glass.Width = Wide + 2 * Edge; _glass.Height = h / m.Scale;
        _box.TextChanged += (_, _) => { _hint.Visibility = _box.Text == "" ? Visibility.Visible : Visibility.Collapsed; Find(); };
        PreviewKeyDown += OnKeys; Deactivated += (_, _) => Dismiss(); MouseLeftButtonDown += (_, e) => { var p = e.GetPosition(_canvas); if (!new Rect(Edge, Edge, Wide, _h.Value).Contains(p)) Dismiss(); };
        Loaded += (_, _) => { Activate(); _box.Focus(); if (query != "") { _box.Text = query; _box.CaretIndex = query.Length; } _in.Target = 1; Ticker.Run(this, Frame); };
        _root.Opacity = 0; Load();
    }
    async void Load() { try { _apps ??= await Apps.Installed(); if (_box.Text != "") Find(); } catch { } }

    bool Frame(double dt)
    {
        dt = Warm(dt); bool more = _h.Step(dt) | _in.Step(dt); double v = _in.Value, k = 0.9 + 0.1 * v, w = Wide * k, x = Edge + (Wide - w) / 2;
        _glass.Body = new Rect(x, Edge, w, Math.Max(20, _h.Value * k)); _glass.Strength = _root.Opacity = Math.Clamp(v * 1.4, Faint, 1); _scale.ScaleX = _scale.ScaleY = k; _root.Clip = new RectangleGeometry(new Rect(0, 0, Wide, Math.Max(0, _h.Value)), 28, 28); _glass.Sync();
        var b = _glass.Body.Value; Smear.Follow(_canvas, b, dt, 1, new Point(b.X + b.Width / 2, b.Y + b.Height / 2));
        if (!more && _closing) Retire(); return more;
    }

    // ---------------------------------------------------------------- finding things
    static readonly (string Name, string Uri, string Glyph)[] Pages =
    [
        ("Display Settings", "ms-settings:display", "sun"), ("Sound Settings", "ms-settings:sound", "speaker.2"), ("Bluetooth & Devices", "ms-settings:bluetooth", "bluetooth"), ("Wi-Fi Settings", "ms-settings:network-wifi", "wifi"), ("Network Settings", "ms-settings:network", "\uE968"), ("Wallpaper", "ms-settings:personalization-background", "\uE91B"),
        ("Colors", "ms-settings:colors", "contrast"), ("Notifications", "ms-settings:notifications", "bell"), ("Windows Update", "ms-settings:windowsupdate", "\uE895"), ("Installed Apps", "ms-settings:appsfeatures", "grid"), ("Startup Apps", "ms-settings:startupapps", "bolt"), ("Storage", "ms-settings:storagesense", "\uEDA2"),
        ("Mouse Settings", "ms-settings:mousetouchpad", "\uE962"), ("Keyboard Settings", "ms-settings:keyboard", "\uE92E"), ("Date & Time", "ms-settings:dateandtime", "\uE823"), ("Power & Battery", "ms-settings:powersleep", "power"), ("Privacy & Security", "ms-settings:privacy", "lock")
    ];
    void Find()
    {
        var q = _box.Text.Trim(); var l = new List<Hit>();
        if (q != "")
        {
            if (Sum(q) is { } r) l.Add(new(r, "Calculator, press Enter to copy", "calculator", "", () => { try { Clipboard.SetText(r.Replace(CultureInfo.CurrentCulture.NumberFormat.NumberGroupSeparator, "")); } catch { } }));
            int Rank(string n) => n.StartsWith(q, StringComparison.CurrentCultureIgnoreCase) ? 0 : n.Contains(" " + q, StringComparison.CurrentCultureIgnoreCase) ? 1 : 2;
            l.AddRange((_apps ?? []).Where(a => a.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase)).OrderBy(a => Rank(a.Name)).ThenBy(a => a.Name.Length).Take(4).Select(a => new Hit(a.Name, "App", "", a.Launch, () => Pc.Open("explorer.exe", $"\"{a.Launch}\""))));
            l.AddRange(Apps.Windows().Where(w => w.Title.Contains(q, StringComparison.CurrentCultureIgnoreCase)).Take(2).Select(w => new Hit(w.Title, "Open window", "", w.Path, () => Apps.Focus(w.Handle))));
            l.AddRange(Pages.Where(p => p.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase)).Take(2).Select(p => new Hit(p.Name, "Settings", p.Glyph, "", () => Pc.Open(p.Uri))));
            l.Add(new($"Search files for \u201C{q}\u201D", "File Explorer", "folder", "", () => Pc.Open($"search-ms:query={Uri.EscapeDataString(q)}")));
            l.Add(new($"Search the web for \u201C{q}\u201D", "Browser", "search", "", () => Pc.Open("https://www.google.com/search?q=" + Uri.EscapeDataString(q))));
        }
        _hits = l.Take(8).ToList(); _sel = 0; Draw();
    }

    /// <summary>Plain arithmetic only, so ordinary words are never treated as sums.</summary>
    static string? Sum(string q)
    {
        var e = q.TrimEnd('=').Replace("x", "*").Replace("\u00D7", "*").Replace("\u00F7", "/").Replace(",", "").Trim();
        if (!Regex.IsMatch(e, @"^[\d\.\s\+\-\*/%\(\)]+$") || !Regex.IsMatch(e, @"\d\s*[\+\-\*/%]\s*[\d\(\-]")) return null;
        // Whole numbers would divide and overflow as integers, so give every one a decimal point.
        e = Regex.Replace(e, @"(?<![\d\.])(\d+)(?![\d\.])", "$1.0");
        try { double v = Convert.ToDouble(new DataTable().Compute(e, null), CultureInfo.InvariantCulture); return double.IsFinite(v) ? Math.Round(v, 10).ToString("#,##0.##########") : null; } catch { return null; }
    }

    readonly List<Border> _rows = [];
    void Draw()
    {
        _list.Children.Clear(); _rows.Clear();
        for (int i = 0; i < _hits.Count; i++)
        {
            int n = i; var h = _hits[i]; FrameworkElement pic;
            if (h.Icon != "") { var im = new Image { Width = 30, Height = 30 }; Load(im, h.Icon); pic = im; } else { var d = new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(7), Margin = new Thickness(1), Child = Ui.Icon(h.Glyph, 15) }; d.SetResourceReference(Border.BackgroundProperty, "FillHover"); pic = d; }
            var note = Ui.Text(h.Note, 12.5, null, "FgDim"); DockPanel.SetDock(pic, Dock.Left); DockPanel.SetDock(note, Dock.Right); var t = Ui.Text(h.Title, 15); t.Margin = new Thickness(12, 0, 16, 0);
            var row = new Border { Height = RowH, CornerRadius = new CornerRadius(14), Padding = new Thickness(12, 0, 14, 0), Background = Brushes.Transparent, Child = new DockPanel { Children = { pic, note, t } } };
            row.MouseEnter += (_, _) => { _sel = n; Mark(); }; row.MouseLeftButtonUp += (_, _) => Go(n); _rows.Add(row); _list.Children.Add(row);
        }
        Mark(); _h.Target = Bar + (_hits.Count > 0 ? _hits.Count * RowH + 10 : 0); Ticker.Run(this, Frame);
        static async void Load(Image i, string p) { try { i.Source = await IconArt.Get(p, 60); } catch { } }
    }
    void Mark() { for (int i = 0; i < _rows.Count; i++) if (i == _sel) _rows[i].SetResourceReference(Border.BackgroundProperty, "FillHover"); else _rows[i].Background = Brushes.Transparent; }
    void OnKeys(object s, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { if (_box.Text != "") _box.Clear(); else Dismiss(); e.Handled = true; }
        else if (e.Key is Key.Down or Key.Up && _hits.Count > 0) { _sel = (_sel + (e.Key == Key.Down ? 1 : -1) + _hits.Count) % _hits.Count; Mark(); e.Handled = true; }
        else if (e.Key == Key.Enter) { Go(_sel); e.Handled = true; }
    }
    void Go(int n) { if (n < 0 || n >= _hits.Count) return; var h = _hits[n]; Dismiss(); h.Run(); }
    public void Dismiss() { if (_closing) return; _closing = true; App.OnSpotlightClosed(this); _in.K = 560; _in.D = 48; _in.Target = 0; Ticker.Run(this, Frame); }
}
