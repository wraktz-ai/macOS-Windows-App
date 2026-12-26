using System.Windows.Documents;
using System.Windows.Markup;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace LiquidShell;

public static class Theme
{
    public static bool IsDark { get; private set; } = true;
    public static Color Accent { get; private set; } = Color.FromRgb(10, 132, 255);
    public static readonly Color Blue = Color.FromRgb(10, 132, 255), Green = Color.FromRgb(48, 209, 88), Red = Color.FromRgb(255, 69, 58), Yellow = Color.FromRgb(255, 214, 10),
        Orange = Color.FromRgb(255, 159, 10), Purple = Color.FromRgb(191, 90, 242), Pink = Color.FromRgb(255, 55, 95), Teal = Color.FromRgb(100, 210, 255), Indigo = Color.FromRgb(94, 92, 230), Gray = Color.FromRgb(142, 142, 147), Blurple = Color.FromRgb(88, 101, 242);

    public static bool SystemDark => Microsoft.Win32.Registry.GetValue(
        @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is int v && v == 0;

    /// <summary>Colours and fonts for a window, or for the whole app when no tone is forced.</summary>
    public static void Apply(ResourceDictionary r, bool? force = null)
    {
        var s = Settings.Current;
        bool dark = force ?? (s.Theme switch { Look.Dark => true, Look.Light => false, _ => SystemDark });
        if (force == null)
        {
            IsDark = dark;
            try { Accent = (Color)ColorConverter.ConvertFromString(s.Accent); } catch { Accent = Blue; }
            // Apple's own font is used when it is installed; otherwise the closest one that is.
            string own = string.IsNullOrWhiteSpace(s.Font) ? "" : s.Font + ", ";
            r["Font"] = new FontFamily(own + "SF Pro Text, SF Pro, Inter, Segoe UI Variable Text, Segoe UI");
            r["FontDisplay"] = new FontFamily(own + "SF Pro Display, SF Pro, Inter Display, Inter, Segoe UI Variable Display, Segoe UI");
            r["Accent"] = Ui.Br(Accent);
        }
        var c = dark ? Colors.White : Color.FromRgb(18, 18, 22);
        r["Fg"] = B(c, 255); r["FgDim"] = B(c, (byte)(dark ? 168 : 158)); r["FgFaint"] = B(c, 102);
        r["Fill"] = B(c, (byte)(dark ? 30 : 20)); r["FillHover"] = B(c, (byte)(dark ? 54 : 38)); r["Line"] = B(c, 32);
        r["Card"] = dark ? B(Colors.White, 16) : B(Colors.White, 150);
        static SolidColorBrush B(Color c, byte a) => Ui.Br(Color.FromArgb(a, c.R, c.G, c.B));
    }
}

public static class Ui
{
    public static readonly FontFamily Icons = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    public static SolidColorBrush Br(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
    public static Color Lighter(Color c, int by = 18) => Color.FromArgb(c.A, (byte)Math.Clamp(c.R + by, 0, 255), (byte)Math.Clamp(c.G + by, 0, 255), (byte)Math.Clamp(c.B + by, 0, 255));

    public static TextBlock Text(string s, double size = 13, FontWeight? w = null, string brush = "Fg")
    {
        var t = new TextBlock { Text = s, FontSize = size, FontWeight = w ?? FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        if (size >= 18) t.SetResourceReference(TextBlock.FontFamilyProperty, "FontDisplay");
        t.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return t;
    }
    /// <summary>Text whose digits all take the same width, so counters do not jitter.</summary>
    public static TextBlock Digits(string s, double size = 13, FontWeight? w = null, string brush = "Fg")
    { var t = Text(s, size, w, brush); Typography.SetNumeralAlignment(t, FontNumeralAlignment.Tabular); t.TextTrimming = TextTrimming.None; return t; }
    public static Symbol Icon(string glyph, double size = 16, string brush = "Fg")
    {
        var t = new Symbol { Text = glyph, FontSize = size };
        t.SetResourceReference(Symbol.ForegroundProperty, brush);
        return t;
    }
    public static Symbol Icon(string glyph, double size, Color c) => new() { Text = glyph, FontSize = size, Foreground = Br(c) };
    public static StackPanel Row(double gap, params UIElement[] kids) => Stack(Orientation.Horizontal, gap, kids);
    public static StackPanel Col(double gap, params UIElement[] kids) => Stack(Orientation.Vertical, gap, kids);
    static StackPanel Stack(Orientation o, double gap, UIElement[] kids)
    {
        var p = new StackPanel { Orientation = o };
        for (int i = 0; i < kids.Length; i++)
        {
            if (i > 0 && kids[i] is FrameworkElement f)
                f.Margin = o == Orientation.Horizontal ? new Thickness(f.Margin.Left + gap, f.Margin.Top, f.Margin.Right, f.Margin.Bottom)
                                                       : new Thickness(f.Margin.Left, f.Margin.Top + gap, f.Margin.Right, f.Margin.Bottom);
            p.Children.Add(kids[i]);
        }
        return p;
    }
    public static T At<T>(this T e, int row = 0, int col = 0, int rs = 1, int cs = 1) where T : UIElement
    { Grid.SetRow(e, row); Grid.SetColumn(e, col); Grid.SetRowSpan(e, rs); Grid.SetColumnSpan(e, cs); return e; }
    public static T Center<T>(this T e) where T : FrameworkElement { e.HorizontalAlignment = HorizontalAlignment.Center; e.VerticalAlignment = VerticalAlignment.Center; return e; }

    public static void Fade(UIElement e, double to, double ms = 180)
    {
        if (Motion.Reduced) ms = Math.Min(ms, 90);
        e.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } });
        Smear.Fade(e, ms);
    }

    /// <summary>Dims a button that would do nothing right now.</summary>
    public static void Allow(GlassButton b, bool on) { b.IsEnabled = on; b.Opacity = on ? 1 : 0.3; }

    public static string Clock(TimeSpan t) => t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
    public static string Speaker => Audio.Muted || Audio.Volume < 0.005 ? "speaker.slash" : Audio.Volume < 0.34 ? "speaker.1" : Audio.Volume < 0.67 ? "speaker.2" : "speaker.3";

    /// <summary>Thin overlay scrollbars and rounded text boxes.</summary>
    public static ResourceDictionary Styles() => (ResourceDictionary)XamlReader.Parse("""
        <ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
          <Style TargetType="ScrollBar">
            <Setter Property="Width" Value="9"/><Setter Property="MinWidth" Value="9"/><Setter Property="Background" Value="Transparent"/>
            <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="ScrollBar">
              <Track x:Name="PART_Track" IsDirectionReversed="True"><Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType="Thumb">
                <Border CornerRadius="3" Margin="2,2,1,2" Background="{DynamicResource FillHover}"/></ControlTemplate></Thumb.Template></Thumb></Track.Thumb></Track>
            </ControlTemplate></Setter.Value></Setter>
          </Style>
          <Style TargetType="TextBox">
            <Setter Property="Foreground" Value="{DynamicResource Fg}"/><Setter Property="CaretBrush" Value="{DynamicResource Accent}"/><Setter Property="SelectionBrush" Value="{DynamicResource Accent}"/><Setter Property="FontSize" Value="13"/>
            <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="TextBox">
              <Border CornerRadius="8" Background="{DynamicResource Fill}" BorderBrush="{DynamicResource Line}" BorderThickness="1" Padding="8,6">
                <ScrollViewer x:Name="PART_ContentHost"/></Border></ControlTemplate></Setter.Value></Setter>
          </Style>
          <Style x:Key="Bare" TargetType="TextBox">
            <Setter Property="Foreground" Value="{DynamicResource Fg}"/><Setter Property="CaretBrush" Value="{DynamicResource Accent}"/><Setter Property="SelectionBrush" Value="{DynamicResource Accent}"/>
            <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="TextBox"><ScrollViewer x:Name="PART_ContentHost" Background="Transparent" VerticalAlignment="Center"/></ControlTemplate></Setter.Value></Setter>
          </Style>
          <Style TargetType="PasswordBox">
            <Setter Property="Foreground" Value="{DynamicResource Fg}"/><Setter Property="CaretBrush" Value="{DynamicResource Accent}"/><Setter Property="FontSize" Value="13"/>
            <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="PasswordBox">
              <Border CornerRadius="8" Background="{DynamicResource Fill}" BorderBrush="{DynamicResource Line}" BorderThickness="1" Padding="8,6">
                <ScrollViewer x:Name="PART_ContentHost"/></Border></ControlTemplate></Setter.Value></Setter>
          </Style>
        </ResourceDictionary>
        """);
}

/// <summary>Round or pill button with hover fill and a springy press.</summary>
public sealed class GlassButton : Border
{
    public event Action? Click;
    public Action? RightClick;
    readonly ScaleTransform _scale = new(1, 1);
    readonly Spring _s = new(1, 520, 23);
    bool _down;
    public double PressScale { get; set; } = 0.86;
    public string Rest { get; set; } = "";
    public Color? Solid { get => _solid; set { if (_solid == value) return; _solid = value; Paint(IsMouseOver); } }
    Color? _solid;

    public GlassButton(UIElement content, double w = double.NaN, double h = double.NaN, double radius = 999, string rest = "")
    {
        Child = content; Width = w; Height = h; Rest = rest;
        CornerRadius = new CornerRadius(Math.Min(radius, double.IsNaN(h) ? radius : h / 2));
        RenderTransform = _scale; RenderTransformOrigin = new Point(0.5, 0.5);
        Paint(false);
        MouseEnter += (_, _) => Paint(true);
        MouseLeave += (_, _) => { Paint(false); if (_down) { _down = false; Go(1); } };
        MouseLeftButtonDown += (_, e) => { _down = true; Go(PressScale); e.Handled = true; };
        MouseLeftButtonUp += (_, e) => { if (!_down) return; _down = false; Go(1); e.Handled = true; Click?.Invoke(); };
        MouseRightButtonUp += (_, e) => { if (RightClick == null) return; e.Handled = true; RightClick(); };
    }
    public static GlassButton Glyph(string g, Action act, double size = 34, double icon = 15, string rest = "", string? tip = null)
    {
        var b = new GlassButton(Ui.Icon(g, icon), size, size, 999, rest);
        b.Click += act;
        if (tip != null) System.Windows.Automation.AutomationProperties.SetName(b, tip);
        return b;
    }
    public Symbol Icon => (Symbol)Child;

    void Paint(bool hover)
    {
        if (_solid is Color c) Background = Ui.Br(hover ? Ui.Lighter(c) : c);
        else if (hover) SetResourceReference(BackgroundProperty, Rest == "" ? "Fill" : "FillHover");
        else if (Rest != "") SetResourceReference(BackgroundProperty, Rest);
        else Background = Brushes.Transparent;
    }
    void Go(double t)
    {
        _s.Target = t;
        Ticker.Run(this, dt => { bool m = _s.Step(dt); _scale.ScaleX = _scale.ScaleY = _s.Value; Smear.Scaled(this, _s.Value, dt); return m; });
    }
}

/// <summary>
/// iOS style slider. Vertical ones fill like Control Center and stretch when pushed past the end;
/// horizontal ones thicken while held, or show a capsule knob in settings.
/// </summary>
public sealed class FillSlider : Grid
{
    public event Action<double>? Changed;   // while dragging
    public event Action<double>? Released;
    readonly Border _track = new(), _fill = new();
    readonly Border? _knob;
    readonly bool _vertical;
    readonly double _thick;
    readonly ScaleTransform _stretch = new(1, 1);
    readonly Spring _pull = new(0, 300, 20), _fat = new(0, 380, 26), _shown = new(0, 420, 38);
    double _value;
    public bool Grows { get; set; }
    public bool Dragging { get; private set; }
    public double Value
    {
        get => _value;
        set
        {
            value = Math.Clamp(double.IsFinite(value) ? value : 0, 0, 1);
            if (Dragging || value == _value) return;
            bool jump = Math.Abs(value - _value) > 0.012 && IsVisible; _value = value; _shown.Target = value;
            if (jump) Ticker.Run(_shown, dt => { bool m = _shown.Step(dt); Lay(); Streak(); return m; }); else { _shown.Snap(value); Lay(); }
        }
    }

    public FillSlider(bool vertical, double thickness, double radius, string track = "Fill", Brush? fill = null, bool knob = false)
    {
        _vertical = vertical; _thick = thickness;
        Background = Brushes.Transparent;
        _track.CornerRadius = _fill.CornerRadius = new CornerRadius(radius);
        _track.SetResourceReference(Border.BackgroundProperty, track);
        if (fill != null) _fill.Background = fill; else _fill.SetResourceReference(Border.BackgroundProperty, "Fg");
        if (vertical) { _track.Width = _fill.Width = thickness; _fill.VerticalAlignment = VerticalAlignment.Bottom; _fill.CornerRadius = new CornerRadius(0); RenderTransform = _stretch; RenderTransformOrigin = new Point(0.5, 0.5); }
        else { _track.Height = _fill.Height = thickness; _fill.HorizontalAlignment = HorizontalAlignment.Left; }
        Children.Add(_track); Children.Add(_fill);
        if (knob)
        {
            _knob = new Border { Width = 26, Height = 17, CornerRadius = new CornerRadius(8.5), Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left, BorderBrush = Ui.Br(Color.FromArgb(40, 0, 0, 0)), BorderThickness = new Thickness(0.5) };
            Children.Add(_knob);
        }
        SizeChanged += (_, _) =>
        {
            if (vertical) Clip = new RectangleGeometry(new Rect((ActualWidth - thickness) / 2, 0, thickness, ActualHeight), radius, radius);
            Lay();
        };
        MouseLeftButtonDown += (_, e) => { Dragging = true; CaptureMouse(); _shown.Snap(_value); Move(e.GetPosition(this), true); Swell(); e.Handled = true; };
        MouseMove += (_, e) => { if (Dragging) Move(e.GetPosition(this), false); };
        MouseEnter += (_, _) => Swell(); MouseLeave += (_, _) => Swell();
        MouseLeftButtonUp += (_, e) => { if (!Dragging) return; Dragging = false; ReleaseMouseCapture(); e.Handled = true; Relax(); Released?.Invoke(_value); };
        LostMouseCapture += (_, _) => { if (Dragging) { Dragging = false; Relax(); } };
        MouseWheel += (_, e) => { e.Handled = true; _value = Math.Clamp(_value + e.Delta / 120.0 * 0.04, 0, 1); Glide(); Changed?.Invoke(_value); Released?.Invoke(_value); };
    }
    public Brush Fill { set => _fill.Background = value; }

    void Swell() { if (!Grows && _knob == null) return; _fat.Target = Dragging ? 1 : IsMouseOver && Grows ? 0.55 : 0; Ticker.Run(_fat, dt => { bool m = _fat.Step(dt); Lay(); return m; }); }
    void Relax() { Swell(); if (!_vertical) return; _pull.Target = 0; Ticker.Run(_pull, dt => { bool m = _pull.Step(dt); Pull(); return m; }); }
    void Pull() { double p = _pull.Value; _stretch.ScaleY = 1 + Math.Abs(p) * 0.05; _stretch.ScaleX = 1 - Math.Abs(p) * 0.035; _stretch.CenterY = -p * ActualHeight * 0.5; }
    void Glide() { _shown.Target = _value; Ticker.Run(_shown, dt => { bool m = _shown.Step(dt); Lay(); Streak(); return m; }); }
    /// <summary>Only the moving end smears; the other end of the fill stays put.</summary>
    void Streak()
    {
        double v = _shown.Velocity, z = v / Math.Max(0.08, _shown.Value);
        if (_vertical) Smear.Push(_fill, default, new(0, z), new Point(_fill.ActualWidth / 2, _fill.ActualHeight));
        else if (_knob != null) Smear.Push(_knob, new(v * Math.Max(0, ActualWidth - 26), 0));
        else Smear.Push(_fill, default, new(z, 0), new Point(0, _fill.ActualHeight / 2));
    }
    void Move(Point p, bool first)
    {
        double raw = _vertical ? 1 - p.Y / Math.Max(1, ActualHeight) : _knob != null ? (p.X - 13) / Math.Max(1, ActualWidth - 26) : p.X / Math.Max(1, ActualWidth);
        _value = Math.Clamp(raw, 0, 1);
        if (_vertical && !Motion.Reduced)
        {
            // Past the end the whole slider stretches, with resistance that grows the further it goes.
            double over = raw > 1 ? raw - 1 : raw < 0 ? raw : 0;
            _pull.Snap(Math.Sign(over) * (1 - Math.Exp(-Math.Abs(over) * 2.2))); Pull();
        }
        if (first) Glide(); else { _shown.Snap(_value); Lay(); }
        Changed?.Invoke(_value);
    }
    void Lay()
    {
        double v = Math.Clamp(_shown.Value, 0, 1), f = Math.Max(0, _fat.Value);
        if (_vertical) { _fill.Height = ActualHeight * v; return; }
        double th = _thick * (Grows ? 1 + 0.75 * f : 1); _track.Height = _fill.Height = th; _track.CornerRadius = _fill.CornerRadius = new CornerRadius(th / 2);
        if (_knob == null) { _fill.Width = ActualWidth * v; return; }
        double kw = 26 + 6 * f, x = Math.Max(0, ActualWidth - kw) * v; _knob.Width = kw; _knob.Height = 17 + 4 * f; _knob.CornerRadius = new CornerRadius(_knob.Height / 2);
        _knob.Margin = new Thickness(x, 0, 0, 0); _fill.Width = x + kw / 2;
    }
}

/// <summary>iOS 26 style switch: a wide capsule knob that swells while pressed.</summary>
public sealed class Toggle : Border
{
    readonly Border _knob = new() { Width = 25, Height = 18, CornerRadius = new CornerRadius(9), Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left };
    readonly TranslateTransform _x = new();
    readonly Border _tint = new() { CornerRadius = new CornerRadius(11) };
    readonly Spring _s = new(0, 420, 30), _p = new(0, 500, 30);
    bool _on;
    public event Action<bool>? Changed;
    public bool On { get => _on; set { if (_on == value) return; _on = value; Go(); } }
    public Toggle(bool on)
    {
        Width = 46; Height = 22; CornerRadius = new CornerRadius(11); SetResourceReference(BackgroundProperty, "FillHover");
        _knob.RenderTransform = _x; _knob.Margin = new Thickness(2, 0, 0, 0); Child = new Grid { Children = { _tint, _knob } };
        _on = on; _s.Snap(on ? 1 : 0); Lay();
        MouseLeftButtonDown += (_, e) => { e.Handled = true; _p.Target = 1; Run(); };
        MouseLeave += (_, _) => { _p.Target = 0; Run(); };
        MouseLeftButtonUp += (_, e) => { e.Handled = true; _p.Target = 0; _on = !_on; Go(); Changed?.Invoke(_on); };
    }
    void Go() { _s.Target = _on ? 1 : 0; Run(); }
    void Run() => Ticker.Run(this, dt => { bool m = _s.Step(dt) | _p.Step(dt); Lay(); Smear.Push(_knob, new(_s.Velocity * 17, 0)); return m; });
    void Lay()
    {
        double p = Math.Clamp(_p.Value, 0, 1.2), v = _s.Value, w = 25 + 4 * p;
        _knob.Width = w; _knob.Height = 18 + 2 * p; _knob.CornerRadius = new CornerRadius(_knob.Height / 2); _x.X = v * (42 - w);
        _tint.Opacity = Math.Clamp(v, 0, 1); _tint.Background = Ui.Br(Theme.Accent == Theme.Blue ? Theme.Green : Theme.Accent);
    }
}

/// <summary>macOS style segmented picker with a thumb that slides between choices.</summary>
public sealed class Segments : Border
{
    readonly Border _thumb = new() { CornerRadius = new CornerRadius(8), HorizontalAlignment = HorizontalAlignment.Left };
    readonly TranslateTransform _x = new();
    readonly Spring _sx = new(0, 420, 32), _sw = new(0, 420, 36);
    readonly List<Border> _items = [];
    int _sel;
    public Segments(string[] names, int selected, Action<int> pick)
    {
        CornerRadius = new CornerRadius(10); Padding = new Thickness(2); HorizontalAlignment = HorizontalAlignment.Right; _sel = selected;
        SetResourceReference(BackgroundProperty, "Fill"); _thumb.SetResourceReference(BackgroundProperty, "FillHover"); _thumb.RenderTransform = _x;
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        for (int i = 0; i < names.Length; i++)
        {
            int n = i;
            var b = new Border { Padding = new Thickness(12, 4, 12, 5), Background = Brushes.Transparent, Child = Ui.Text(names[i], 12.5, FontWeights.Medium) };
            b.MouseLeftButtonUp += (_, _) => { if (_sel == n) return; _sel = n; Slide(true); pick(n); };
            _items.Add(b); row.Children.Add(b);
        }
        Child = new Grid { Children = { _thumb, row } };
        row.SizeChanged += (_, _) => Slide(false);
    }
    void Slide(bool animate)
    {
        if (_sel < 0 || _sel >= _items.Count) { _thumb.Visibility = Visibility.Collapsed; return; }
        _thumb.Visibility = Visibility.Visible;
        double x = _items.Take(_sel).Sum(b => b.ActualWidth), w = _items[_sel].ActualWidth;
        if (!animate || _sw.Value == 0) { _sx.Snap(x); _sw.Snap(w); _x.X = x; _thumb.Width = w; return; }
        _sx.Target = x; _sw.Target = w; Ticker.Run(this, dt => { bool m = _sx.Step(dt) | _sw.Step(dt); _x.X = _sx.Value; _thumb.Width = Math.Max(1, _sw.Value); Smear.Push(_thumb, new(_sx.Velocity + _sw.Velocity / 2, 0)); return m; });
    }
}

/// <summary>Album art with rounded corners. New covers settle in over the old one.</summary>
public sealed class Artwork : Grid
{
    readonly Symbol _glyph;
    readonly double _r;
    readonly ScaleTransform _s = new(1, 1);
    readonly Spring _pop = new(1, 300, 18);
    Border? _now; ImageSource? _img; bool _first = true;
    public Artwork(double size, double radius)
    {
        Width = Height = size; _r = radius; RenderTransform = _s; RenderTransformOrigin = new Point(0.5, 0.5);
        var back = new Border { CornerRadius = new CornerRadius(radius) }; back.SetResourceReference(Border.BackgroundProperty, "FillHover");
        Children.Add(back); Children.Add(_glyph = Ui.Icon("note", size * 0.44, "FgDim"));
    }
    public void Set(ImageSource? img)
    {
        if (img == _img && !_first) return;
        bool animate = !_first && IsVisible && !Motion.Reduced; _first = false; _img = img;
        _glyph.Visibility = img == null ? Visibility.Visible : Visibility.Collapsed;
        while (Children.Count > 3) Children.RemoveAt(2);
        var old = _now; _now = null;
        if (img != null)
        {
            var b = new ImageBrush(img) { Stretch = Stretch.UniformToFill }; RenderOptions.SetBitmapScalingMode(b, BitmapScalingMode.HighQuality);
            _now = new Border { CornerRadius = new CornerRadius(_r), Background = b }; Children.Add(_now);
            if (animate) { _now.Opacity = 0; Ui.Fade(_now, 1, 320); }
        }
        if (img == null && old != null) Children.Remove(old);
        if (!animate) { if (old != null) Children.Remove(old); return; }
        _pop.Value = 0.86; _pop.Velocity = 0; Ticker.Run(this, Pop);
    }
    /// <summary>iPhone behaviour: the cover shrinks back a little while paused.</summary>
    public void Rest(bool resting) { _pop.Target = resting ? 0.86 : 1; Ticker.Run(this, Pop); }
    bool Pop(double dt) { bool m = _pop.Step(dt); _s.ScaleX = _s.ScaleY = _pop.Value; Smear.Scaled(this, _pop.Value, dt); return m; }
}

/// <summary>Single line of text that scrolls when it does not fit.</summary>
public sealed class Marquee : Canvas
{
    readonly TextBlock _a;
    readonly TranslateTransform _x = new();
    string _text = "";
    public Marquee(double size, FontWeight w, string brush = "Fg")
    {
        _a = Ui.Text("", size, w, brush); _a.TextTrimming = TextTrimming.None; _a.RenderTransform = _x; Children.Add(_a);
        ClipToBounds = true; Height = Math.Ceiling(size * 1.45);
        SizeChanged += (_, _) => Restart(); IsVisibleChanged += (_, _) => Restart();
    }
    public string Text { get => _text; set { if (_text == value) return; _text = value; _a.Text = value; Restart(); } }
    void Restart()
    {
        _x.BeginAnimation(TranslateTransform.XProperty, null); _x.X = 0;
        _a.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double over = _a.DesiredSize.Width - ActualWidth;
        OpacityMask = null;
        if (over < 2 || !IsVisible || ActualWidth < 10) return;
        OpacityMask = new LinearGradientBrush([new GradientStop(Colors.White, 0), new GradientStop(Colors.White, 1 - 16 / ActualWidth), new GradientStop(Colors.Transparent, 1)], 0);
        if (Motion.Reduced) return;
        double run = over + 14, secs = run / 26;
        var k = new DoubleAnimationUsingKeyFrames { RepeatBehavior = RepeatBehavior.Forever };
        void Key(double v, double t) => k.KeyFrames.Add(new LinearDoubleKeyFrame(v, TimeSpan.FromSeconds(t)));
        Key(0, 0); Key(0, 2.2); Key(-run, 2.2 + secs); Key(-run, 4.2 + secs); Key(0, 4.2 + 2 * secs); Key(0, 5 + 2 * secs);
        Timeline.SetDesiredFrameRate(k, 60); _x.BeginAnimation(TranslateTransform.XProperty, k);
    }
}

/// <summary>Activity ring gauge.</summary>
public sealed class Ring : FrameworkElement
{
    readonly Spring _v = new(0, 120, 20);
    readonly Color _c; readonly double _w;
    public Ring(double size, double width, Color c) { Width = Height = size; _w = width; _c = c; }
    public double Value { set { _v.Target = Math.Clamp(value, 0, 1); Ticker.Run(this, dt => { bool m = _v.Step(dt); InvalidateVisual(); return m; }); } }
    protected override void OnRender(DrawingContext dc)
    {
        double r = Math.Min(ActualWidth, ActualHeight) / 2 - _w / 2; if (r < 2) return; var c = new Point(ActualWidth / 2, ActualHeight / 2);
        dc.DrawEllipse(null, new Pen(Ui.Br(Color.FromArgb(56, _c.R, _c.G, _c.B)), _w), c, r, r);
        double a = Math.Clamp(_v.Value, 0.001, 0.9995) * Math.PI * 2;
        var f = new PathFigure(new Point(c.X, c.Y - r), [new ArcSegment(new Point(c.X + r * Math.Sin(a), c.Y - r * Math.Cos(a)), new Size(r, r), 0, a > Math.PI, SweepDirection.Clockwise, true)], false);
        dc.DrawGeometry(null, new Pen(Ui.Br(_c), _w) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, new PathGeometry([f]));
    }
}

/// <summary>Live audio bars driven by the player's real output level.</summary>
public sealed class WaveBars : FrameworkElement
{
    readonly double[] _v, _t; double _loud;
    readonly Random _r = new();
    Brush _brush = Brushes.White;
    public bool Vertical { get; set; }
    public Func<double> Level { get; set; } = () => Audio.MediaPeak;
    public WaveBars(int n, double w, double h)
    {
        _v = new double[n]; _t = new double[n]; Width = w; Height = h; VerticalAlignment = VerticalAlignment.Center;
        Loaded += (_, _) => { Audio.Peak -= Step; Audio.Peak += Step; }; Unloaded += (_, _) => Audio.Peak -= Step;
    }
    public Color Color { set { var b = new LinearGradientBrush(Ui.Lighter(value, 34), value, 90); b.Freeze(); _brush = b; InvalidateVisual(); } }
    void Step()
    {
        if (!IsVisible) return;
        // Measured against the loudest recent moment, so quiet playback moves the bars as much as loud playback does.
        double v = Math.Clamp(Level(), 0, 1); _loud = Math.Max(Math.Max(v, _loud * 0.996), 0.04);
        double p = v < 0.002 ? 0 : Math.Pow(v / _loud, 0.8), mid = (_v.Length - 1) / 2.0;
        for (int i = 0; i < _v.Length; i++) _t[i] = p < 0.01 ? 0 : Math.Min(1, p * (1 - Math.Abs(i - mid) / (mid + 1) * 0.55) * (0.45 + _r.NextDouble() * 0.8));
        // New levels arrive 30 times a second; glide between them so the bars move at the full frame rate.
        Ticker.Run(this, dt =>
        {
            bool moving = false;
            for (int i = 0; i < _v.Length; i++) { double d = _t[i] - _v[i]; if (Math.Abs(d) > 0.006) moving = true; _v[i] += d * (1 - Math.Exp(-dt * (d > 0 ? 26 : 13))); }
            InvalidateVisual(); return moving;
        });
    }
    protected override void OnRender(DrawingContext dc)
    {
        int n = _v.Length;
        double len = Vertical ? ActualHeight : ActualWidth, th = Vertical ? ActualWidth : ActualHeight, step = len / n, bw = Math.Max(2, step * 0.58);
        for (int i = 0; i < n; i++)
        {
            double h = Math.Clamp(_v[i], 0, 1) * (th - bw) + bw, a = i * step + (step - bw) / 2, b = (th - h) / 2;
            dc.DrawRoundedRectangle(_brush, null, Vertical ? new Rect(b, a, h, bw) : new Rect(a, b, bw, h), bw / 2, bw / 2);
        }
    }
}
