namespace LiquidShell;

/// <summary>One control or widget that can live in a panel.</summary>
public sealed class Module(string id, string name, string glyph, params (int W, int H)[] sizes)
{
    public readonly string Id = id, Name = name, Glyph = glyph;
    public readonly (int W, int H)[] Sizes = sizes;
    public Func<ModulePanel, int, int, FrameworkElement> Build = null!;
    public Func<Color?>? Active;                                   // tints the whole tile
    public Func<ModulePanel, FrameworkElement>? Expand;            // press and hold
    public double ExpandHeight = 300;
    public bool Round;                                             // single tiles are circles
}

/// <summary>
/// A grid of separate glass modules that springs in from the corner. Press and hold a module to expand it, or the
/// empty space to edit: modules jiggle, drag to rearrange, and can be resized, removed or added.
/// </summary>
public abstract class ModulePanel : ShellWindow
{
    public const double Cell = 70, Gap = 12, Pad = 16, Head = 46;
    const int Cols = 4;
    public const double Inner = Cols * Cell + (Cols - 1) * Gap;

    sealed class Slot
    {
        public Module M = null!; public int W, H, Col, Row;
        public Grid View = new() { Background = Brushes.Transparent }; public GlassSurface Glass = new(); public Border Body = new(), Edit = new(); public GlassButton? Minus; public FrameworkElement? Grip;
        public ScaleTransform Scale = new(); public RotateTransform Turn = new();
        public Spring X = new(0, 260, 25), Y = new(0, 260, 25), S = new(0, 270, 22), Lift = new(0, 360, 24), Wd = new(0, 260, 25), Ht = new(0, 260, 25);
        public Size Seen; public double Delay, Phase; public List<Action> Paint = [];
        public string Entry => W == M.Sizes[0].W && H == M.Sizes[0].H ? M.Id : $"{M.Id}:{W}x{H}";
    }

    protected readonly Monitor Mon;
    readonly Canvas _canvas = new() { Background = Brushes.Transparent };
    readonly List<Slot> _slots = [];
    readonly DispatcherTimer _t = new() { Interval = TimeSpan.FromMilliseconds(500) }, _hold = new() { Interval = TimeSpan.FromMilliseconds(430) };
    readonly GlassButton _edit; readonly StackPanel _head; readonly GlassButton _add;
    readonly Grid _headRow = new() { Width = Inner, Height = 32, Opacity = 0 };
    bool _closing, _editing; double _time; int _rows;
    protected static Settings S => Settings.Current;
    public bool Editing => _editing;

    protected abstract List<string> Entries { get; set; }
    protected abstract string[] Defaults { get; }
    protected abstract void OnGone();

    protected ModulePanel(Monitor m, bool edit)
    {
        Mon = m; Content = _canvas;
        _edit = GlassButton.Glyph("plus", () => SetEditing(!_editing), 32, 14, "", "Edit controls");
        _add = new GlassButton(Ui.Row(7, Ui.Icon("plus", 13), Ui.Text("Add a Control", 13.5, FontWeights.Medium)).Center(), 168, 40, 20) { Visibility = Visibility.Collapsed }; _add.Click += Gallery;
        _head = Ui.Row(6, GlassButton.Glyph("\uE713", () => { Dismiss(); App.OpenSettings("Control Center"); }, 32, 15, "", "Settings"), GlassButton.Glyph("power", PowerMenu, 32, 16, "", "Power")); _head.HorizontalAlignment = HorizontalAlignment.Right;
        _edit.HorizontalAlignment = HorizontalAlignment.Left;
        _headRow.Children.Add(new GlassSurface { Radius = new CornerRadius(16), Pad = 5, Width = 32, HorizontalAlignment = HorizontalAlignment.Left }); _headRow.Children.Add(new GlassSurface { Radius = new CornerRadius(16), Pad = 5, Width = 70, HorizontalAlignment = HorizontalAlignment.Right });
        _headRow.Children.Add(_edit); _headRow.Children.Add(_head);
        Canvas.SetLeft(_headRow, Pad); Canvas.SetTop(_headRow, 8); _canvas.Children.Add(_headRow);
        var addHost = new Grid { Width = 168, Height = 40, Children = { new GlassSurface { Radius = new CornerRadius(20), Pad = 6 }, _add } }; _addHost = addHost; addHost.Visibility = Visibility.Collapsed; Canvas.SetLeft(addHost, Pad + (Inner - 168) / 2); _canvas.Children.Add(addHost);
        _canvas.MouseRightButtonUp += (_, _) => { if (_card == null) SetEditing(true); };
        _canvas.MouseLeftButtonDown += (_, e) => { if (e.OriginalSource != _canvas) return; if (_card != null) Shrink(); else if (_editing) SetEditing(false); else Dismiss(); };

        _t.Tick += (_, _) => { Paint(); Slow(); }; _hold.Tick += (_, _) => Held();
        Closed += (_, _) => { _t.Stop(); _hold.Stop(); Unhook(); ClickWatcher.Stop(this); };
        Media.Changed += Paint; Audio.VolumeChanged += Paint; Audio.MicChanged += Paint; Discord.Changed += Paint; Countdown.Changed += Paint; Pc.RadiosChanged += Paint; Pc.BrightnessChanged += Paint; Settings.Changed += Paint;

        foreach (var e in Entries) if (Create(e) is { } s) _slots.Add(s);
        Pack(true);
        foreach (var s in _slots) { s.Delay = (s.Row * 0.8 + (Cols - s.Col - s.W)) * 0.022; s.S.Snap(0); }
        Fit(); Show(); Fit();
        Pc.ReadBrightness(m.Handle); Paint(); Slow(); _t.Start(); Ui.Fade(_headRow, 1, 240);
        Ticker.Run(this, Frame);
        ClickWatcher.Watch(this, p => Bounds.Contains(p), Dismiss);
        if (edit) SetEditing(true);
    }
    readonly Grid _addHost;
    void Unhook() { Media.Changed -= Paint; Audio.VolumeChanged -= Paint; Audio.MicChanged -= Paint; Discord.Changed -= Paint; Countdown.Changed -= Paint; Pc.RadiosChanged -= Paint; Pc.BrightnessChanged -= Paint; Settings.Changed -= Paint; }

    int _slow;
    void Slow() { if (_slow++ % 2 == 0 && _slots.Any(s => s.M.Id is "rings" or "network")) Task.Run(Stats.Sample); }

    // ---------------------------------------------------------------- slots
    Slot? _building; List<Action>? _cardPaint;
    /// <summary>Called by modules while they build: keeps their look in step with the state they show.</summary>
    public void OnPaint(Action a) { if (_cardPaint != null) _cardPaint.Add(a); else _building!.Paint.Add(a); a(); }
    void Paint()
    {
        foreach (var s in _slots) { foreach (var a in s.Paint) a(); Tone(s); }
        if (_card != null && _cardActs != null) foreach (var a in _cardActs) a();
    }
    static void Tone(Slot s)
    {
        if (s.M.Active == null) return;
        var c = s.M.Active(); if (s.Glass.TintColor == c) return;
        s.Glass.TintColor = c; s.Glass.TintAmount = c == null ? null : 0.88; s.Glass.Sync();
    }

    Slot? Create(string entry)
    {
        var p = entry.Split(':'); var m = Modules.All.FirstOrDefault(x => x.Id == p[0]); if (m == null || _slots.Any(x => x.M == m)) return null;
        var (w, h) = m.Sizes[0];
        if (p.Length > 1 && p[1].Split('x') is [var a, var b] && int.TryParse(a, out int pw) && int.TryParse(b, out int ph) && m.Sizes.Contains((pw, ph))) (w, h) = (pw, ph);
        var s = new Slot { M = m, W = w, H = h, Phase = _slots.Count * 1.7 };
        s.Glass.Pad = 8; s.View.Children.Add(s.Glass); s.View.Children.Add(s.Body);
        s.View.RenderTransformOrigin = new Point(0.5, 0.5); s.View.RenderTransform = new TransformGroup { Children = { s.Scale, s.Turn } };
        s.View.PreviewMouseLeftButtonDown += (_, _) => { if (_editing) return; _held = s; _heldAt = Native.Cursor; _hold.Stop(); _hold.Start(); s.Lift.Target = -0.55; Ticker.Run(this, Frame); };
        s.View.PreviewMouseLeftButtonUp += (_, _) => Release(s); s.View.MouseLeave += (_, _) => Release(s);
        s.View.MouseRightButtonUp += (_, e) => { e.Handled = true; if (_editing) return; if (m.Expand != null) Grow(s); else SetEditing(true); };
        s.Edit = new Border { Background = Brushes.Transparent, Visibility = Visibility.Collapsed, Cursor = Cursors.SizeAll };
        s.Edit.MouseLeftButtonDown += (_, e) => { e.Handled = true; Grab(s, e); }; s.Edit.MouseMove += (_, e) => Carry(s, e); s.Edit.MouseLeftButtonUp += (_, _) => LetGo(s); s.Edit.LostMouseCapture += (_, _) => LetGo(s);
        s.View.Children.Add(s.Edit);
        s.Minus = GlassButton.Glyph("minus", () => Remove(s), 24, 11, "", "Remove " + m.Name); s.Minus.Solid = Color.FromRgb(174, 174, 180); s.Minus.Icon.Foreground = Ui.Br(Color.FromRgb(30, 30, 34)); s.Minus.Visibility = Visibility.Collapsed;
        s.Minus.HorizontalAlignment = HorizontalAlignment.Left; s.Minus.VerticalAlignment = VerticalAlignment.Top; s.Minus.Margin = new Thickness(-6, -6, 0, 0); s.View.Children.Add(s.Minus);
        if (m.Sizes.Length > 1)
        {
            var g = GlassButton.Glyph("resize", () => Resize(s), 26, 13, "", "Resize " + m.Name); g.HorizontalAlignment = HorizontalAlignment.Right; g.VerticalAlignment = VerticalAlignment.Bottom; g.Margin = new Thickness(0, 0, -3, -3); g.Visibility = Visibility.Collapsed; s.Grip = g; s.View.Children.Add(g);
        }
        Fill(s); _canvas.Children.Add(s.View); s.View.Opacity = 0;
        return s;
    }
    void Fill(Slot s)
    {
        s.Paint.Clear(); _building = s; s.Body.Child = s.M.Build(this, s.W, s.H); _building = null;
        s.Glass.Radius = new CornerRadius(s.M.Round && s.W == 1 && s.H == 1 ? Cell / 2 : s.H == 1 ? Cell / 2 : 32); Tone(s);
    }
    static double Wide(int w) => w * Cell + (w - 1) * Gap;

    // First free place that fits, in order, like icons on an iPhone.
    void Pack(bool now = false)
    {
        var used = new HashSet<(int, int)>(); _rows = 0;
        foreach (var s in _slots)
            for (int r = 0, done = 0; done == 0; r++)
                for (int c = 0; c + s.W <= Cols && done == 0; c++)
                {
                    bool free = true; for (int y = 0; y < s.H && free; y++) for (int x = 0; x < s.W && free; x++) free = !used.Contains((c + x, r + y));
                    if (!free) continue;
                    for (int y = 0; y < s.H; y++) for (int x = 0; x < s.W; x++) used.Add((c + x, r + y));
                    s.Col = c; s.Row = r; _rows = Math.Max(_rows, r + s.H); done = 1;
                    if (s == _dragged) continue;
                    double tx = Pad + c * (Cell + Gap), ty = Head + r * (Cell + Gap); s.Wd.Target = Wide(s.W); s.Ht.Target = Wide(s.H); s.X.Target = tx; s.Y.Target = ty;
                    if (now || s.Wd.Value == 0) { s.X.Snap(tx); s.Y.Snap(ty); s.Wd.Snap(s.Wd.Target); s.Ht.Snap(s.Ht.Target); }
                }
        double bottom = Head + _rows * (Cell + Gap); Canvas.SetTop(_addHost, bottom + 6);
        Fit(); Ticker.Run(this, Frame);
    }

    void Fit()
    {
        double k = Mon.Scale; int top = App.MenuBarOn(Mon) ? (int)(MenuBarWindow.BarHeight * k) : 6;
        double need = Head + _rows * (Cell + Gap) - Gap + Pad + (_editing ? 60 : 0); if (_card != null) need = Math.Max(need, Head + _cardH + Pad);
        int w = (int)Math.Ceiling((Inner + 2 * Pad) * k), h = Math.Min(Mon.Bounds.Height - top, (int)Math.Ceiling(need * k)), x = Mon.Bounds.Right - w - 2, y = Mon.Bounds.Top + top;
        if (Bounds.Left == x && Bounds.Top == y && Bounds.Width == w && Bounds.Height == h) return;
        Place(x, y, w, h);
    }

    bool Frame(double dt)
    {
        dt = Warm(dt); _time += dt; Swap(); bool more = _dim.Step(dt); double dim = Math.Clamp(_dim.Value, 0, 1); bool flat = Flat;
        foreach (var s in _slots)
        {
            s.S.Target = _closing ? 0 : _time >= s.Delay ? 1 : 0; if (_closing) { s.S.K = 560; s.S.D = 48; }
            more |= s.S.Step(dt) | s.X.Step(dt) | s.Y.Step(dt) | s.Lift.Step(dt) | s.Wd.Step(dt) | s.Ht.Step(dt) || (!_closing && _time < s.Delay);
            double v = s.S.Value, k = (0.7 + 0.3 * v) * (1 + 0.07 * s.Lift.Value) * (1 - 0.08 * dim);
            s.Scale.ScaleX = s.Scale.ScaleY = Math.Max(0.01, k);
            s.Turn.Angle = _editing && s != _dragged && !Motion.Reduced ? Math.Sin(_time * 17 + s.Phase) * 1.5 / Math.Max(s.W, s.H) : 0;
            Canvas.SetLeft(s.View, s.X.Value + (1 - Math.Clamp(v, 0, 1)) * 22); Canvas.SetTop(s.View, s.Y.Value - (1 - Math.Clamp(v, 0, 1)) * 26);
            double w = Math.Max(1, s.Wd.Value), h = Math.Max(1, s.Ht.Value); if (Math.Abs(s.View.Width - w) > 0.05 || double.IsNaN(s.View.Width)) s.View.Width = w; if (Math.Abs(s.View.Height - h) > 0.05 || double.IsNaN(s.View.Height)) s.View.Height = h;
            s.View.Opacity = Math.Clamp(v * 1.3, Faint, 1) * (1 - 0.9 * dim); 
            if (flat) { bool sized = s.Glass.Strength != 1 || Math.Abs(s.Seen.Width - w) + Math.Abs(s.Seen.Height - h) > 0.05; s.Seen = new Size(w, h); Freeze(s.View, true); if (sized) { s.Glass.Strength = 1; s.Glass.Sync(); } }
            else { Freeze(s.View, false); s.Glass.Strength = s.View.Opacity; s.Glass.Sync(); }
            double left = Canvas.GetLeft(s.View) + w * (1 - k) / 2, top = Canvas.GetTop(s.View) + h * (1 - k) / 2; Smear.Follow(s.View, new Rect(left, top, w * k, h * k), dt, k);
        }
        more |= CardFrame(dt);
        if (!more && _closing) { Unhook(); Retire(); return false; }
        if (!more && !_editing) foreach (var s in _slots) { Freeze(s.View, false); s.Glass.Sync(); }      // sharp and live again at rest
        return more || _editing;
    }

    public void Dismiss()
    {
        if (_closing) return;
        if (_editing) SetEditing(false);
        _closing = true; ClickWatcher.Stop(this); OnGone(); Ui.Fade(_headRow, 0, 120); if (_card != null) Ui.Fade(_card, 0, 120); Ticker.Run(this, Frame);
    }

    // ---------------------------------------------------------------- press and hold
    Slot? _held; POINT _heldAt;
    void Release(Slot s) { _hold.Stop(); if (_held == s) _held = null; if (s.Lift.Target < 0) { s.Lift.Target = 0; Ticker.Run(this, Frame); } }
    void Held()
    {
        _hold.Stop(); var s = _held; _held = null; if (s == null) return;
        var c = Native.Cursor; if (Math.Abs(c.X - _heldAt.X) + Math.Abs(c.Y - _heldAt.Y) > 7) return;
        Mouse.Capture(null); s.Lift.Target = 0;
        if (s.M.Expand != null) Grow(s); else SetEditing(true);
    }

    // ---------------------------------------------------------------- a module opening into a card
    Grid? _card; GlassSurface? _cardGlass; FrameworkElement? _cardBody; List<Action>? _cardActs; Slot? _from; double _cardH; bool _shrinking;
    readonly Spring _dim = new(0, 260, 30), _cx = new(0, 260, 24), _cy = new(0, 260, 24), _cw = new(0, 260, 24), _ch = new(0, 260, 24), _co = new(0, 230, 28);
    void Grow(Slot s)
    {
        if (_card != null || s.M.Expand == null) return;
        _from = s; _shrinking = false; _cardH = s.M.ExpandHeight; _cardPaint = []; _cardBody = new Grid { Children = { s.M.Expand(this) } }; _cardActs = _cardPaint; _cardPaint = null;
        _cardGlass = new GlassSurface { Radius = new CornerRadius(38), Pad = 10 }; _cardBody.Width = Inner; _cardBody.Height = _cardH; _cardBody.HorizontalAlignment = HorizontalAlignment.Center; _cardBody.VerticalAlignment = VerticalAlignment.Center;
        _card = new Grid { Background = Brushes.Transparent, ClipToBounds = false, Children = { _cardGlass, _cardBody } }; Panel.SetZIndex(_card, 50); _card.MouseLeftButtonDown += (_, e) => e.Handled = true; _canvas.Children.Add(_card);
        _cx.Snap(s.X.Value); _cy.Snap(s.Y.Value); _cw.Snap(s.Wd.Value); _ch.Snap(s.Ht.Value); _co.Snap(0);
        _cx.Target = Pad; _cy.Target = Head; _cw.Target = Inner; _ch.Target = _cardH; _co.Target = 1; _dim.Target = 1;
        foreach (var o in _slots) o.View.IsHitTestVisible = false;
        Fit(); Ticker.Run(this, Frame);
    }
    /// <summary>Open one module's card directly, for shortcuts.</summary>
    public void Reveal(string id) { if (_card != null || _closing) return; if (_slots.FirstOrDefault(s => s.M.Id == id) is { } s) { s.S.Snap(1); Grow(s); } }
    void Shrink()
    {
        if (_card == null || _shrinking || _from == null) return; _shrinking = true;
        _cx.Target = _from.X.Target; _cy.Target = _from.Y.Target; _cw.Target = _from.Wd.Target; _ch.Target = _from.Ht.Target; _co.Target = 0; _dim.Target = 0; Ticker.Run(this, Frame);
    }
    bool CardFrame(double dt)
    {
        if (_card == null) return false;
        bool more = _cx.Step(dt) | _cy.Step(dt) | _cw.Step(dt) | _ch.Step(dt) | _co.Step(dt); double o = Math.Clamp(_co.Value, 0, 1);
        Canvas.SetLeft(_card, _cx.Value); Canvas.SetTop(_card, _cy.Value); _card.Width = Math.Max(1, _cw.Value); _card.Height = Math.Max(1, _ch.Value);
        _cardBody!.Opacity = Math.Clamp(o * 1.8 - 0.6, 0, 1); _cardBody.RenderTransformOrigin = new Point(0.5, 0.5); double k = 0.82 + 0.18 * _co.Value; _cardBody.RenderTransform = new ScaleTransform(k, k);
        _cardGlass!.Strength = _shrinking ? Math.Clamp(o * 3, 0, 1) : 1; _cardGlass.Sync();
        Smear.Follow(_card, new Rect(_cx.Value, _cy.Value, _card.Width, _card.Height), dt);
        if (_shrinking && o < 0.02) { _canvas.Children.Remove(_card); _card = null; _cardActs = null; foreach (var s in _slots) s.View.IsHitTestVisible = true; Fit(); }
        return more;
    }

    // ---------------------------------------------------------------- editing
    void SetEditing(bool on)
    {
        if (_editing == on || _closing) return; _editing = on; if (_gallery != null) CloseGallery();
        _edit.Icon.Swap(on ? "check" : "plus");
        foreach (var s in _slots) Dress(s);
        _addHost.Visibility = _add.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (!on) Save(); Fit(); Ticker.Run(this, Frame);
    }
    void Dress(Slot s)
    {
        var v = _editing ? Visibility.Visible : Visibility.Collapsed; s.Edit.Visibility = v; s.Minus!.Visibility = v; if (s.Grip != null) s.Grip.Visibility = v; s.Body.IsHitTestVisible = !_editing; if (!_editing) Panel.SetZIndex(s.View, 0);
    }
    void Save() { Entries = _slots.Select(s => s.Entry).ToList(); Settings.Commit(); }

    Slot? _dragged; Vector _grab; long _moved;
    void Grab(Slot s, MouseButtonEventArgs e)
    { _dragged = s; var p = e.GetPosition(_canvas); _grab = new Vector(p.X - s.X.Value, p.Y - s.Y.Value); s.Lift.Target = 1; Panel.SetZIndex(s.View, 20); s.Edit.CaptureMouse(); Ticker.Run(this, Frame); }
    void Carry(Slot s, MouseEventArgs e)
    {
        if (_dragged != s) return; var p = e.GetPosition(_canvas); s.X.Snap(p.X - _grab.X); s.Y.Snap(p.Y - _grab.Y);
    }
    /// <summary>Trade places with whatever the carried module rests on, whether or not the mouse is still moving.</summary>
    void Swap()
    {
        if (_dragged is not { } s) return;
        double cx = s.X.Value + s.Wd.Value / 2, cy = s.Y.Value + s.Ht.Value / 2; long now = Environment.TickCount64; if (now - _moved < 240) return;
        var over = _slots.FirstOrDefault(o => o != s && new Rect(o.X.Target, o.Y.Target, Wide(o.W), Wide(o.H)).Contains(cx, cy)); if (over == null) return;
        int a = _slots.IndexOf(s), b = _slots.IndexOf(over); _slots.RemoveAt(a); _slots.Insert(Math.Min(b, _slots.Count), s); _moved = now; Pack();
    }
    void LetGo(Slot s) { if (_dragged != s) return; _dragged = null; s.Edit.ReleaseMouseCapture(); s.Lift.Target = 0; Panel.SetZIndex(s.View, 0); Pack(); Save(); }
    void Remove(Slot s) { _slots.Remove(s); Ui.Fade(s.View, 0, 140); var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(160) }; t.Tick += (_, _) => { t.Stop(); _canvas.Children.Remove(s.View); }; t.Start(); Pack(); Save(); }
    void Resize(Slot s) { int i = (Array.IndexOf(s.M.Sizes, (s.W, s.H)) + 1) % s.M.Sizes.Length; (s.W, s.H) = s.M.Sizes[i]; Fill(s); Dress(s); Pack(); Save(); }

    // ---------------------------------------------------------------- the gallery of controls to add
    Grid? _gallery;
    void Gallery()
    {
        if (_gallery != null) { CloseGallery(); return; }
        var wrap = new WrapPanel { Margin = new Thickness(10, 0, 0, 10) };
        foreach (var m in Modules.All.Where(m => _slots.All(s => s.M != m)))
        {
            var icon = new Border { Width = 46, Height = 46, CornerRadius = new CornerRadius(23), Child = Ui.Icon(m.Glyph, 20) }; icon.SetResourceReference(Border.BackgroundProperty, "FillHover");
            var t = Ui.Text(m.Name, 11.5); t.TextAlignment = TextAlignment.Center; t.TextWrapping = TextWrapping.Wrap; t.MaxHeight = 32; t.HorizontalAlignment = HorizontalAlignment.Center;
            var b = new GlassButton(Ui.Col(6, icon, t), 96, 96, 18) { PressScale = 0.92 }; ((StackPanel)b.Child).Margin = new Thickness(4, 8, 4, 0);
            b.Click += () => { CloseGallery(); if (Create(m.Id) is { } s) { s.Delay = 0; _slots.Add(s); Dress(s); Pack(); Save(); Paint(); } }; wrap.Children.Add(b);
        }
        if (wrap.Children.Count == 0) wrap.Children.Add(new Border { Margin = new Thickness(20), Child = Ui.Text("Every control is already here", 13, null, "FgDim") });
        var title = Ui.Text("Add a Control", 17, FontWeights.SemiBold); title.Margin = new Thickness(20, 16, 0, 10); var reset = new GlassButton(Ui.Text("Reset", 12.5, FontWeights.Medium).Center(), 62, 28, 14, "Fill") { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 14, 0) };
        reset.Click += () => { CloseGallery(); foreach (var s in _slots) _canvas.Children.Remove(s.View); _slots.Clear(); foreach (var e in Defaults) if (Create(e) is { } s) { _slots.Add(s); Dress(s); } Pack(true); Save(); Paint(); };
        var dock = new DockPanel(); var top = new Grid { Children = { title, reset } }; DockPanel.SetDock(top, Dock.Top); dock.Children.Add(top); dock.Children.Add(new ScrollViewer { Content = wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        double h = Math.Min(430, Math.Max(200, ActualHeight - Head - Pad)); _gallery = new Grid { Background = Brushes.Transparent, Width = Inner, Height = h, Children = { new GlassSurface { Radius = new CornerRadius(34), TintAmount = 0.7 }, dock }, Opacity = 0 };
        _gallery.MouseLeftButtonDown += (_, e) => e.Handled = true; Panel.SetZIndex(_gallery, 60); Canvas.SetLeft(_gallery, Pad); Canvas.SetTop(_gallery, Head); _canvas.Children.Add(_gallery); Ui.Fade(_gallery, 1, 160);
    }
    void CloseGallery() { if (_gallery == null) return; _canvas.Children.Remove(_gallery); _gallery = null; }

    public static void PowerMenu() => GlassMenu.Open([new("Lock", () => Native.LockWorkStation(), "lock"), new("Sleep", Pc.Sleep, "moon"), MenuEntry.Line,
        new("Restart", () => { if (Pc.Confirm("Restart this PC now? Unsaved work may be lost.", "Restart")) Pc.Open("shutdown.exe", "/r /t 0"); }, "\uE777"),
        new("Shut Down", () => { if (Pc.Confirm("Shut down this PC now? Unsaved work may be lost.", "Shut Down")) Pc.Open("shutdown.exe", "/s /t 0"); }, "power")], Native.Cursor, Side.Bottom, null, true);
}

public sealed class ControlCenter(Monitor m, bool edit = false) : ModulePanel(m, edit)
{
    protected override List<string> Entries { get => S.Controls; set => S.Controls = value; }
    protected override string[] Defaults => Settings.DefaultControls;
    protected override void OnGone() => App.OnPanelClosed(this);
}

/// <summary>Widgets behind the clock: date, calendar, clock and system rings.</summary>
public sealed class TodayPanel(Monitor m, bool edit = false) : ModulePanel(m, edit)
{
    protected override List<string> Entries { get => S.Today; set => S.Today = value; }
    protected override string[] Defaults => Settings.DefaultToday;
    protected override void OnGone() => App.OnPanelClosed(this);
}
