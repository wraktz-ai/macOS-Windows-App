using System.Text.RegularExpressions;
using System.Windows.Shapes;

namespace LiquidShell;

/// <summary>macOS style dock: pinned and running apps, magnification, launch bounce, badges, reordering and a Trash.</summary>
public sealed class DockWindow : ShellWindow
{
    sealed class Item
    {
        public string Id = "", Name = "", Key = "", Source = ""; public PinnedApp? Pin; public bool Separator;
        public List<AppWindow> Open = [];
        public Grid View = new() { Background = Brushes.Transparent }; public MatrixTransform At = new();
        public Image? Img; public ImageSource? Rest, Big; public string Art = "";
        public Ellipse Dot = new() { Width = 4, Height = 4, IsHitTestVisible = false }; public TranslateTransform DotAt = new();
        public Border? Badge; public TextBlock? Count;
        public Spring Bounce = new(0, 190, 7), Grow = new(0, 240, 24), Shift = new(0, 260, 27);
        public Action? Click; public Func<List<MenuEntry>>? Menu;
        public double Size, U = double.NaN;
    }

    readonly Canvas _canvas = new() { Background = Brushes.Transparent };
    readonly GlassSurface _glass = new() { Pad = 14, Body = new Rect(0, 0, 100, 60) };
    readonly Grid _label = new() { IsHitTestVisible = false, Opacity = 0 };
    readonly TextBlock _labelText = Ui.Text("", 13, FontWeights.Medium);
    readonly TranslateTransform _slideT = new(), _labelAt = new();
    List<Item> _items = [];
    readonly Spring _in = new(0, 240, 29), _slide = new(0, 210, 27), _len = new(0, 240, 27), _mu = new(0, 900, 60) { Soft = false };
    readonly DispatcherTimer _scan = new() { Interval = TimeSpan.FromMilliseconds(800) }, _edge = new() { Interval = TimeSpan.FromMilliseconds(60) }, _hoverT = new() { Interval = TimeSpan.FromMilliseconds(420) };
    double _mouse, _b = 50; long _away; bool _hidden, _relist = true; Item? _hover;
    Monitor _mon = Screens.Find(""); int _lastIndex, _ticks; bool _trashFull;

    static Settings S => Settings.Current;
    const double PadIn = 8, PadOut = 12, PadEnd = 9, FloatY = 7;
    Side Side => S.DockSide == Side.Top ? Side.Bottom : S.DockSide;
    bool Flat => Side == Side.Bottom;
    double Gap => Math.Clamp(S.DockSpacing, 0, 20);
    public double BarHeight => _b + PadIn + PadOut;
    public Monitor Screen => _mon;

    public DockWindow() : base(true)
    {
        Content = _canvas; _canvas.RenderTransform = _slideT;
        _labelText.Margin = new Thickness(12, 5, 12, 6);
        _label.Children.Add(new GlassSurface { Radius = new CornerRadius(14), Pad = 6, Interactive = false }); _label.Children.Add(_labelText); _label.RenderTransform = _labelAt;
        _canvas.Children.Add(_glass); _canvas.Children.Add(_label);
        _canvas.MouseRightButtonUp += (_, _) => DockMenu();
        _canvas.AllowDrop = true; _canvas.Drop += OnDrop;
        MouseMove += (_, e) => { var p = e.GetPosition(_canvas); _mouse = Flat ? p.X : p.Y; if (_in.Value < 0.02) _mu.Snap(_mouse); _mu.Target = _mouse; if (_drag == null) _in.Target = 1; Ticker.Run(this, Frame); };
        MouseLeave += (_, _) => { if (_drag != null) return; _in.Target = 0; Label(null); Ticker.Run(this, Frame); };
        _scan.Tick += async (_, _) =>
        {
            if (!IsVisible || _scanning || _drag != null) return;
            _scanning = true;
            try
            {
                bool trash = _ticks++ % 6 == 0;
                var (open, full) = await Task.Run(() => (Apps.Windows(), trash ? Pc.Trash().Items > 0 : _trashFull));
                if (_gone || _drag != null) return;
                if (full != _trashFull) { _trashFull = full; if (_items.LastOrDefault() is { Id: "trash" } t) { t.Source = full ? "sys:trash.full" : "sys:trash"; Paint(t); } }
                Scan(open);
            }
            finally { _scanning = false; }
        };
        _edge.Tick += (_, _) => WatchEdge();
        _hoverT.Tick += (_, _) => { _hoverT.Stop(); if (_hover is { Open.Count: > 0 } i && S.DockPreviews && _drag == null && GlassMenu.Current == null) { Ui.Fade(_label, 0, 80); PreviewWindow.Show(i.Open, Anchor(i, 12), Side); } };
        Settings.Changed += Apply; Taskbar.PeekChanged += Fit;
        Closed += (_, _) => { _gone = true; _scan.Stop(); _edge.Stop(); _hoverT.Stop(); PreviewWindow.HideNow(); Settings.Changed -= Apply; Taskbar.PeekChanged -= Fit; };
        S.DockPins ??= Apps.ImportTaskbarPins();
    }

    void OnDrop(object s, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] f) return;
        foreach (var x in f)
            if ((x.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) || x.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) && Apps.FromFile(x) is { } p && S.DockPins!.All(y => !y.Key.Equals(p.Key, StringComparison.OrdinalIgnoreCase))) S.DockPins!.Add(p);
        Settings.Commit();
    }

    // ---------------------------------------------------------------- contents
    string _sig = ""; bool _scanning, _gone;
    void Scan() => Scan(Apps.Windows());
    void Scan(List<AppWindow> open)
    {
        var groups = open.GroupBy(w => w.Key, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
        var next = new List<Item>();
        Item Reuse(string id, Func<Item> make) => _items.FirstOrDefault(i => i.Id == id) ?? make();

        next.Add(Reuse("apps", () => Make("apps", "Apps", "sys:apps", App.ToggleApps, DockEntries)));
        foreach (var p in S.DockPins!)
        {
            var it = Reuse("pin:" + p.Launch, () => AppItem("pin:" + p.Launch, p.Name, p.Key, "", p));
            it.Name = p.Name; it.Source = p.Custom != "" ? p.Custom : p.Key.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase) && S.DockIcons != IconStyle.Original ? "sys:files" : p.Icon;
            it.Open = groups.Remove(p.Key, out var w) ? w : []; next.Add(it);
            // Apps such as Steam draw their windows from a helper exe inside their own folder.
            foreach (var g in groups.Where(g => Helper(p, g.Value[0])).ToList()) { it.Open.AddRange(g.Value); groups.Remove(g.Key); }
        }
        if (S.DockShowRunning && groups.Count > 0)
        {
            next.Add(Reuse("sep1", () => Sep("sep1")));
            foreach (var (k, w) in groups.OrderBy(g => Order(g.Key)))
            { var it = Reuse("run:" + k, () => AppItem("run:" + k, Apps.FriendlyName(w[0]), k, w[0].Path, null)); it.Open = w; next.Add(it); }
        }
        next.Add(Reuse("sep2", () => Sep("sep2")));
        next.Add(Reuse("downloads", () => { var path = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"); return Make("downloads", "Downloads", "sys:downloads", () => Pc.Open(path), () => [new("Open Downloads", () => Pc.Open(path), "folder")]); }));
        next.Add(Reuse("trash", Trash));

        foreach (var i in next)
        {
            i.Dot.Visibility = i.Open.Count > 0 && S.DockDots ? Visibility.Visible : Visibility.Hidden;
            Badge(i); Paint(i);
        }
        var sig = string.Join("|", next.Select(i => i.Id));
        if (sig == _sig) return;
        bool fresh = _sig == ""; _sig = sig;
        foreach (var o in _items.Except(next)) { _canvas.Children.Remove(o.View); _canvas.Children.Remove(o.Dot); }
        foreach (var n in next.Except(_items)) { _canvas.Children.Insert(1, n.View); _canvas.Children.Insert(1, n.Dot); if (fresh || n.Separator) n.Grow.Snap(1); else { n.Grow.Snap(0.01); n.Grow.Target = 1; } }
        _items = next; _relist = !fresh; Fit(); Ticker.Run(this, Frame);
    }

    static bool Helper(PinnedApp p, AppWindow w)
    {
        if (!p.Icon.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || p.Key.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase)) return false;
        if (S.DockPins!.Any(o => o.Key.Equals(w.Key, StringComparison.OrdinalIgnoreCase))) return false;
        var dir = System.IO.Path.GetDirectoryName(p.Icon) ?? "";
        return dir.Count(c => c == '\\') >= 2 && !dir.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows), StringComparison.OrdinalIgnoreCase)
            && w.Path.StartsWith(dir + "\\", StringComparison.OrdinalIgnoreCase);
    }
    readonly Dictionary<string, int> _order = new(StringComparer.OrdinalIgnoreCase);
    int Order(string k) => _order.TryGetValue(k, out var n) ? n : _order[k] = _lastIndex++;   // keep first-seen order

    // Two bitmaps per icon: one at the exact resting size, so it is pin sharp, and one for magnification.
    async void Paint(Item i)
    {
        if (i.Img == null) return;
        int rest = (int)Math.Round(_b * _mon.Scale), big = (int)Math.Round(_b * Math.Max(1, S.DockMagnify) * _mon.Scale);
        var key = $"{i.Source}|{rest}|{big}|{S.DockIcons}|{(S.DockIcons == IconStyle.Tinted ? S.Accent : "")}"; if (key == i.Art) return; i.Art = key;
        try
        {
            var r = await IconArt.Get(i.Source, rest); var b = big > rest ? await IconArt.Get(i.Source, big) : r;
            if (i.Art != key) return;
            i.Rest = r; i.Big = b ?? r; i.Img.Source = null; Ticker.Run(this, Frame);
        }
        catch { }
    }

    // Many apps, Discord and web apps included, put their unread count at the start of the window title.
    static readonly Regex Unread = new(@"^\((\d{1,4})\+?\)", RegexOptions.Compiled);
    static void Badge(Item i)
    {
        int n = 0; if (S.DockBadges) foreach (var w in i.Open) if (Unread.Match(w.Title) is { Success: true } m) n += int.Parse(m.Groups[1].Value);
        if (n == 0) { if (i.Badge != null) i.Badge.Visibility = Visibility.Collapsed; return; }
        if (i.Badge == null)
        {
            i.Count = new TextBlock { FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, Margin = new Thickness(5, 0, 5, 1) }.Center();
            i.Badge = new Border { MinWidth = 18, Height = 18, CornerRadius = new CornerRadius(9), Background = Ui.Br(Theme.Red), Child = i.Count, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, -1, -2, 0) };
            i.View.Children.Add(i.Badge);
        }
        i.Badge.Visibility = Visibility.Visible; i.Count!.Text = n > 999 ? "999+" : n.ToString();
    }

    Item Sep(string id)
    {
        var i = new Item { Id = id, Separator = true }; var l = new Rectangle { RadiusX = 0.5, RadiusY = 0.5 };
        l.SetResourceReference(Shape.FillProperty, "FgFaint"); i.View.Children.Add(l); i.View.IsHitTestVisible = false; i.View.RenderTransform = i.At; return i;
    }
    Item Make(string id, string name, string source, Action click, Func<List<MenuEntry>> menu)
    {
        var i = new Item { Id = id, Name = name, Source = source, Click = click, Menu = menu };
        i.Img = new Image { Stretch = Stretch.Fill }; RenderOptions.SetBitmapScalingMode(i.Img, BitmapScalingMode.Linear);
        i.View.Children.Add(i.Img); i.View.RenderTransform = i.At; i.Dot.RenderTransform = i.DotAt; i.Dot.SetResourceReference(Shape.FillProperty, "Fg");
        System.Windows.Automation.AutomationProperties.SetName(i.View, name);
        i.View.MouseEnter += (_, _) => Label(i);
        i.View.MouseLeftButtonDown += (_, _) => { i.Img.Opacity = 0.68; _pressed = i; _pressAt = Native.Cursor; PreviewWindow.HideNow(); i.View.CaptureMouse(); };
        i.View.MouseMove += (_, _) => Dragging(i);
        i.View.MouseLeftButtonUp += (_, _) => { i.Img.Opacity = 1; bool was = _pressed == i; _pressed = null; i.View.ReleaseMouseCapture(); if (_drag != null) { DropIcon(); return; } if (was && i.View.IsMouseOver) { Label(null); i.Click?.Invoke(); } };
        i.View.LostMouseCapture += (_, _) => { i.Img.Opacity = 1; if (_drag == i) DropIcon(); _pressed = null; };
        i.View.MouseRightButtonUp += (_, e) => { e.Handled = true; Label(null); PreviewWindow.HideNow(); if (i.Menu != null) GlassMenu.Open(i.Menu(), Anchor(i, 8), Side switch { Side.Left => Side.Right, Side.Right => Side.Left, _ => Side.Top }, this, true); };
        return i;
    }
    Item AppItem(string id, string name, string key, string icon, PinnedApp? pin)
    {
        Item i = null!; i = Make(id, name, icon, () => Press(i), () => AppMenu(i)); i.Key = key; i.Pin = pin; return i;
    }
    Item Trash()
    {
        Item i = null!;
        i = Make("trash", "Trash", _trashFull ? "sys:trash.full" : "sys:trash", () => Pc.Open("explorer.exe", "shell:RecycleBinFolder"), () =>
        {
            var (n, _) = Pc.Trash();
            return [new("Open Trash", i.Click, "folder"), new("Empty Trash", () =>
            {
                if (Pc.Confirm($"Permanently delete {n} item{(n == 1 ? "" : "s")} in the Recycle Bin? You can't undo this.", "Empty Trash")) Task.Run(() => Native.SHEmptyRecycleBin(IntPtr.Zero, null, 1));
            }, "\uE74D", false, n > 0, n > 0 ? n.ToString() : "Empty", n > 0)];
        });
        return i;
    }

    /// <summary>Screen point just past an icon, on the side facing the desktop.</summary>
    POINT Anchor(Item i, double off)
    {
        double s = i.Size > 0 ? i.Size : _b, c = i.U + s / 2, edge = FloatY + PadOut + s + off;
        var p = Side switch { Side.Left => new Point(edge, c), Side.Right => new Point(W - edge, c), _ => new Point(c, H - edge) };
        p = _canvas.PointToScreen(p); return new POINT { X = (int)p.X, Y = (int)p.Y };
    }

    void Press(Item i)
    {
        var w = i.Open.Where(x => Native.IsWindow(x.Handle)).ToList();
        if (w.Count == 0) { Launch(i); return; }
        var fg = App.LastForeground; int at = w.FindIndex(x => x.Handle == fg);
        if (at < 0) { Apps.Focus((w.FirstOrDefault(x => !Native.IsIconic(x.Handle)) ?? w[0]).Handle); return; }
        if (w.Count == 1) { if (Native.IsIconic(fg)) Apps.Focus(fg); else Native.ShowWindowAsync(fg, 6); }         // click the active app again to minimize it
        else { var o = w.OrderBy(x => x.Handle).ToList(); Apps.Focus(o[(o.FindIndex(x => x.Handle == fg) + 1) % o.Count].Handle); }
    }
    void Launch(Item i)
    {
        if (!Motion.Reduced) { i.Bounce.Velocity = -600; Ticker.Run(this, Frame); }
        Pc.Open(i.Pin?.Launch ?? (i.Open.FirstOrDefault()?.Path ?? ""));
    }

    List<MenuEntry> AppMenu(Item i)
    {
        var m = new List<MenuEntry> { MenuEntry.Head(i.Name) };
        foreach (var w in i.Open.Take(8)) m.Add(new(w.Title.Length > 42 ? w.Title[..40] + "\u2026" : w.Title, () => Apps.Focus(w.Handle), "\uE737", w.Handle == App.LastForeground));
        if (i.Open.Count > 0) m.Add(MenuEntry.Line);
        var path = i.Pin?.Launch ?? i.Open.FirstOrDefault()?.Path ?? "";
        m.Add(new(i.Open.Count > 0 ? "New Window" : "Open", () => { if (path != "") Launch(i); }, "plus"));
        if (i.Pin is { } pin)
        {
            m.Add(new("Change Icon", () =>
            {
                var d = new Microsoft.Win32.OpenFileDialog { Title = "Choose an icon for " + pin.Name, Filter = "Pictures and apps|*.png;*.jpg;*.jpeg;*.ico;*.webp;*.bmp;*.exe" };
                if (d.ShowDialog() == true) { pin.Custom = d.FileName; Settings.Commit(); }
            }, "\uE91B"));
            if (pin.Custom != "") m.Add(new("Use Original Icon", () => { pin.Custom = ""; Settings.Commit(); }, "\uE72C"));
            m.Add(new("Remove from Dock", () => { S.DockPins!.Remove(pin); Settings.Commit(); }, "minus"));
        }
        else m.Add(new("Keep in Dock", () => { S.DockPins!.Add(new PinnedApp { Name = i.Name, Key = i.Key, Launch = path, Icon = path }); Settings.Commit(); }, "\uE718"));
        if (i.Open.Count > 0)
        {
            m.Add(MenuEntry.Line);
            m.Add(new("Hide", () => { foreach (var w in i.Open) Native.ShowWindowAsync(w.Handle, 6); }, "\uE921"));
            m.Add(new("Quit", () => { foreach (var w in i.Open) Native.PostMessage(w.Handle, 0x10, IntPtr.Zero, IntPtr.Zero); }, "xmark"));
        }
        return m;
    }
    List<MenuEntry> DockEntries() =>
    [
        MenuEntry.Head("Position on screen"),
        new("Left", () => { S.DockSide = Side.Left; Settings.Commit(); }, "left", Side == Side.Left), new("Bottom", () => { S.DockSide = Side.Bottom; Settings.Commit(); }, "down", Side == Side.Bottom), new("Right", () => { S.DockSide = Side.Right; Settings.Commit(); }, "right", Side == Side.Right),
        MenuEntry.Line,
        new("Turn Hiding On", () => { S.DockAutoHide = !S.DockAutoHide; Settings.Commit(); }, "", S.DockAutoHide),
        new("Magnification", () => { S.DockMagnify = S.DockMagnify > 1.05 ? 1 : 1.55; Settings.Commit(); }, "", S.DockMagnify > 1.05),
        MenuEntry.Line,
        new("Show Windows Taskbar", Taskbar.TogglePeek, "", Taskbar.Peeking, S.Taskbar == TaskbarMode.Hidden, "Ctrl Alt T"),
        new("Dock Settings", () => App.OpenSettings("Dock"), "\uE713")
    ];
    void DockMenu() => GlassMenu.Open(DockEntries(), Native.Cursor, Side switch { Side.Left => Side.Right, Side.Right => Side.Left, _ => Side.Top }, this, true);

    void Label(Item? i)
    {
        if (_drag != null) return;
        _hover = i; _hoverT.Stop();
        if (i == null || i.Separator) { Ui.Fade(_label, 0, 90); PreviewWindow.HideSoon(); return; }
        if (PreviewWindow.Visible) { if (i.Open.Count > 0 && S.DockPreviews) { PreviewWindow.Show(i.Open, Anchor(i, 12), Side); return; } PreviewWindow.HideSoon(); }
        _labelText.Text = i.Name; _label.Measure(new Size(500, 60)); Ui.Fade(_label, 1, 90); Ticker.Run(this, Frame);
        if (i.Open.Count > 0) _hoverT.Start();
    }

    // ---------------------------------------------------------------- dragging icons: along the dock to reorder, away from it to remove
    Item? _pressed, _drag; POINT _pressAt; double _dragU, _dragOut;
    void Dragging(Item i)
    {
        if (_pressed != i || i.Pin == null) return;
        var c = Native.Cursor; double dx = c.X - _pressAt.X, dy = c.Y - _pressAt.Y;
        if (_drag == null) { if (dx * dx + dy * dy < 90) return; _drag = i; Label(null); _hover = null; Ui.Fade(_label, 0, 80); _in.Target = 0; Panel.SetZIndex(i.View, 5); }
        var p = Mouse.GetPosition(_canvas); _dragU = Flat ? p.X : p.Y;
        _dragOut = Math.Max(0, (Side switch { Side.Left => p.X, Side.Right => W - p.X, _ => H - p.Y }) - FloatY - PadOut - _b * 0.5);
        int at = _items.IndexOf(i);
        for (int n = at - 1; n > 0 && _items[n].Pin != null && _dragU < _items[n].U + _items[n].Size / 2; n--) { (_items[n], _items[n + 1]) = (_items[n + 1], _items[n]); _relist = true; }
        at = _items.IndexOf(i);
        for (int n = at + 1; n < _items.Count && _items[n].Pin != null && _dragU > _items[n].U + _items[n].Size / 2; n++) { (_items[n], _items[n - 1]) = (_items[n - 1], _items[n]); _relist = true; }
        bool gone = _dragOut > _b * 1.3; if (gone != (_labelText.Text == "Remove" && _label.Opacity > 0.1)) { if (gone) { _labelText.Text = "Remove"; _label.Measure(new Size(500, 60)); Ui.Fade(_label, 1, 90); } else Ui.Fade(_label, 0, 90); }
        Ticker.Run(this, Frame);
    }
    void DropIcon()
    {
        var i = _drag; if (i == null) return; _drag = null; Panel.SetZIndex(i.View, 0); Ui.Fade(_label, 0, 90);
        if (_dragOut > _b * 1.3) { S.DockPins!.Remove(i.Pin!); i.Grow.Target = 0; }
        else { S.DockPins = _items.Where(x => x.Pin != null).Select(x => x.Pin!).ToList(); _sig = string.Join("|", _items.Select(x => x.Id)); i.U = _dragU - i.Size / 2; _relist = true; }
        Settings.Commit(); Ticker.Run(this, Frame);
    }

    // ---------------------------------------------------------------- layout
    double W => Bounds.Width / _mon.Scale; double H => Bounds.Height / _mon.Scale;
    double Base(Item i) => i.Separator ? 9 : _b;
    double Total() => _items.Sum(i => Base(i) * Math.Clamp(i.Grow.Value, 0, 1.2)) + Gap * Math.Max(0, _items.Count - 1);

    bool Frame(double dt)
    {
        bool more = _in.Step(dt) | _slide.Step(dt) | _mu.Step(dt);
        foreach (var i in _items) more |= i.Grow.Step(dt) | i.Shift.Step(dt);
        double k = _in.Value, mouse = _mu.Value, range = _b * 2.7, L = Flat ? W : H, total0 = Total(), left0 = (L - total0) / 2, x0 = left0, total = 0;
        // Size every icon by its resting distance from the cursor.
        foreach (var i in _items)
        {
            double b = Base(i) * Math.Clamp(i.Grow.Value, 0, 1.2), d = Math.Abs(mouse - (x0 + b / 2));
            double f = i.Separator || d > range ? 0 : Math.Pow(Math.Cos(d / range * Math.PI / 2), 2);
            i.Size = b * (1 + (S.DockMagnify - 1) * f * k); x0 += b + Gap; total += i.Size;
        }
        total += Gap * Math.Max(0, _items.Count - 1);
        // Slide the row so the point under the cursor stays under the cursor.
        double shift = 0, a0 = left0, a1 = 0, m = Math.Clamp(mouse, left0, left0 + total0);
        foreach (var i in _items)
        {
            double s0 = Base(i) * Math.Clamp(i.Grow.Value, 0, 1.2) + Gap, s1 = i.Size + Gap;
            if (m <= a0 + s0) { shift = m - (a1 + (s0 > 0 ? (m - a0) / s0 * s1 : 0)); break; }
            a0 += s0; a1 += s1;
        }
        double u = shift * k + (L - total) / 2 * (1 - k), thick = BarHeight;
        double barU = u - PadEnd, barL = total + 2 * PadEnd;
        _glass.Body = Side switch { Side.Left => new Rect(FloatY, barU, thick, barL), Side.Right => new Rect(W - FloatY - thick, barU, thick, barL), _ => new Rect(barU, H - FloatY - thick, barL, thick) };
        _glass.Radius = new CornerRadius(Math.Min(28, thick * 0.37));

        foreach (var i in _items)
        {
            double at = u, seen = double.IsNaN(i.U) ? at : i.U;
            if (_relist && i != _drag && Math.Abs(seen - at) > 0.5 && !double.IsNaN(i.U)) { i.Shift.Value = seen - at; i.Shift.Velocity = 0; i.Shift.Target = 0; more = true; }
            i.U = at + i.Shift.Value;
            if (i.Bounce.Velocity != 0 || i.Bounce.Value != 0)
            {
                more |= i.Bounce.Step(dt);
                if (i.Bounce.Value > 0) { i.Bounce.Value = 0; i.Bounce.Velocity = Math.Abs(i.Bounce.Velocity) < 100 ? 0 : -Math.Abs(i.Bounce.Velocity) * 0.74; }
            }
            double lift = -i.Bounce.Value, s = i.Size, scale = i.Separator ? 1 : s / _b, pu = i.U, out0 = FloatY + PadOut + lift;
            if (i == _drag) { pu = _dragU - s / 2; out0 += _dragOut; i.U = pu; }
            double px = Side switch { Side.Left => out0, Side.Right => W - out0 - s, _ => pu }, py = Flat ? H - out0 - s : pu;
            if (i.Separator) { px = Flat ? pu + s / 2 - 0.5 : px + (Side == Side.Right ? s - _b : 0) + _b * 0.16; py = Flat ? H - FloatY - PadOut - _b * 0.84 : pu + s / 2 - 0.5; var r = (Rectangle)i.View.Children[0]; r.Width = Flat ? 1 : _b * 0.68; r.Height = Flat ? _b * 0.68 : 1; }
            i.At.Matrix = new Matrix(scale, 0, 0, scale, px, py);
            i.View.Opacity = Math.Clamp(i.Grow.Value * 1.4, 0, 1);
            if (!i.Separator) Smear.Follow(i.View, new Rect(px, py, s, s), dt, scale, new Point(_b / 2, _b / 2), 0.6);   // gentler, icons follow the pointer
            if (i.Img != null) { var want = s > _b + 0.6 || s < _b - 0.6 ? i.Big : i.Rest; if (i.Img.Source != want) i.Img.Source = want; if (i.View.Width != _b) i.View.Width = i.View.Height = _b; }
            double mid = pu + s / 2 - 2;
            (i.DotAt.X, i.DotAt.Y) = Side switch { Side.Left => (FloatY + 3.5, mid), Side.Right => (W - FloatY - 7.5, mid), _ => (mid, H - FloatY - 7.5) };
            if (i == _hover || i == _drag)
            {
                double lw = _label.DesiredSize.Width, lh = _label.DesiredSize.Height, reach = out0 + s + 12;
                (_labelAt.X, _labelAt.Y) = Side switch { Side.Left => (reach, pu + s / 2 - lh / 2), Side.Right => (W - reach - lw, pu + s / 2 - lh / 2), _ => (Math.Clamp(pu + s / 2 - lw / 2, 4, Math.Max(4, W - lw - 4)), H - reach - lh) };
            }
            u += s + Gap;
        }
        _relist = false;
        double off = Math.Max(0, _slide.Value) * (thick + FloatY + 16); (_slideT.X, _slideT.Y) = Side switch { Side.Left => (-off, 0.0), Side.Right => (off, 0.0), _ => (0.0, off) };
        Smear.Follow(_canvas, new Rect(_slideT.X, _slideT.Y, W, H), dt);
        _glass.Sync(); if (_label.Opacity > 0) ((GlassSurface)_label.Children[0]).Sync();
        return more;
    }

    void Fit()
    {
        var b = _mon.Bounds; double k = _mon.Scale; int bar = App.MenuBarOn(_mon) ? (int)(MenuBarWindow.BarHeight * k) : 0;
        double room = (Flat ? b.Width : b.Height - bar) / k - 40, n = _items.Count(i => !i.Separator), fixedPart = _items.Count(i => i.Separator) * 9 + Gap * Math.Max(0, _items.Count - 1) + 2 * PadEnd;
        // Too many apps to fit: shrink the icons, as macOS does.
        double size = n > 0 ? Math.Clamp((room - fixedPart) / n, 20, S.DockSize) : S.DockSize;
        if (Math.Abs(size - _b) > 0.01) { _b = size; foreach (var i in _items) Paint(i); }
        double grown = _b * (S.DockMagnify - 1), len = _items.Sum(Base) + Gap * Math.Max(0, _items.Count - 1) + 2 * PadEnd + grown * 5 + 60, deep = _b + grown + PadOut + PadIn + FloatY + (Flat ? 50 : 190);
        int pl = Math.Min(Flat ? b.Width : b.Height - bar, (int)Math.Ceiling(len * k)), pd = (int)Math.Ceiling(deep * k);
        if (Flat) Place(b.Left + (b.Width - pl) / 2, b.Bottom - pd - Taskbar.HeightOn(_mon), pl, pd);
        else Place(Side == Side.Left ? b.Left : b.Right - pd, b.Top + bar + (b.Height - bar - pl) / 2, pd, pl);
        _canvas.Width = _glass.Width = W; _canvas.Height = _glass.Height = H;
        Ticker.Run(this, Frame);
    }

    // ---------------------------------------------------------------- hiding
    void WatchEdge()
    {
        if (!S.DockAutoHide || _hidden) return;
        var c = Native.Cursor; var b = _mon.Bounds; long now = Environment.TickCount64; double k = _mon.Scale;
        double half = (Total() / 2 + PadEnd) * k + 30; int mid = Flat ? (b.Left + b.Right) / 2 : (Bounds.Top + Bounds.Bottom) / 2;
        bool across = Math.Abs((Flat ? c.X : c.Y) - mid) < half, shown = _slide.Target == 0;
        int deep = shown ? (int)((BarHeight + FloatY + 14) * k) : 2;
        bool over = b.Contains(c) && across && Side switch { Side.Left => c.X < b.Left + deep, Side.Right => c.X >= b.Right - deep, _ => c.Y >= b.Bottom - deep };
        if (over || (shown && (GlassMenu.Current?.Source == this || PreviewWindow.Visible || _drag != null))) _away = now;
        double t = over || now - _away < 450 ? 0 : 1;
        if (t != _slide.Target) { _slide.Target = t; Ticker.Run(this, Frame); }
    }

    Side _was = Side.Bottom; IconStyle _style; bool _dark;
    public void Apply()
    {
        _mon = Screens.Find(S.Display); _glass.Material = S.DockGlass;
        if (_was != Side) { _was = Side; foreach (var i in _items) { i.U = double.NaN; i.Shift.Snap(0); } _relist = false; if (!Motion.Reduced && IsVisible) { _slide.Value = 1; _slide.Velocity = 0; Smear.Forget(_canvas); } }
        _style = S.DockIcons; _dark = Theme.IsDark;
        Scan(); Fit();
        _scan.Start(); if (S.DockAutoHide) _edge.Start(); else { _edge.Stop(); _slide.Target = 0; }
        Reserve(_mon, Side, S.DockAutoHide || !S.DockEnabled ? 0 : (int)Math.Round((BarHeight + FloatY + 3) * _mon.Scale) + (Flat && S.Taskbar != TaskbarMode.Hidden ? Taskbar.HeightOn(_mon) : 0));
        Ticker.Run(this, Frame);
        SetHidden(_hidden);
    }
    public void SetHidden(bool hidden)
    {
        _hidden = hidden;
        if (!hidden && !IsVisible) { Show(); Fit(); if (!Motion.Reduced) { _slide.Value = 1; _slide.Velocity = 0; Smear.Forget(_canvas); } Ticker.Run(this, Frame); } else if (hidden && IsVisible) { PreviewWindow.HideNow(); Hide(); }
    }
}
