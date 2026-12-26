using System.Windows.Media.Effects;
using Microsoft.Win32;

namespace LiquidShell;

/// <summary>
/// The Dynamic Island. Rests as a pill, shows live activities, splits in two like a drop of liquid when there are two,
/// and springs open into pages. Drag it to any screen edge to move it.
/// </summary>
public sealed class IslandWindow : ShellWindow
{
    enum Act { Idle, Media, Timer, Call, Hud, Notice, Unlock }

    readonly Canvas _canvas = new();
    readonly GlassSurface _glass = new() { Pad = 12, Body = new Rect(0, 0, 90, 30) };
    readonly Grid _body = new() { Background = Brushes.Transparent, AllowDrop = true }, _bubble = new() { Background = Brushes.Transparent, Visibility = Visibility.Hidden };
    readonly Grid _compact = new(), _expanded = new() { Visibility = Visibility.Collapsed };
    readonly Grid _pageHost = new() { ClipToBounds = false };
    readonly StackPanel _tabs = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
    readonly RectangleGeometry _clip = new();
    readonly ScaleTransform _in = new(1, 1), _out = new(1, 1);
    readonly BlurEffect _blurIn = new() { RenderingBias = RenderingBias.Performance }, _blurOut = new() { RenderingBias = RenderingBias.Performance };
    readonly Spring _x = new(0, 270, 24), _y = new(0, 270, 24), _w = new(80, 270, 24), _h = new(30, 270, 24), _r = new(15, 270, 26), _split = new(0, 210, 19), _open = new(0, 230, 28), _p = new(1, 520, 24), _wash = new(0, 90, 19);
    readonly Spring _wx = new(0, 210, 23), _wy = new(0, 210, 23);
    readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(500) };
    readonly List<IslandPage> _all;
    readonly ShelfPage _shelf = new();
    List<IslandPage> _pages = [];
    IslandPage? _page;

    Act _main = Act.Idle, _second = Act.Idle;
    bool _isOpen, _hover, _peek, _placed, _hidden;
    long _hudUntil, _noticeUntil, _peekUntil, _unlockUntil, _leftAt;
    string _nTitle = "", _nBody = "", _nGlyph = ""; Color _nColor;
    TextBlock? _live; Func<string>? _liveText; FillSlider? _hudBar; Symbol? _hudIcon, _lock;
    Monitor _mon = Screens.Find("");

    static Settings S => Settings.Current;
    Side Edge => S.IslandSide;
    bool Upright => Edge is Side.Left or Side.Right;
    double Cw => Upright ? 416 : 500;
    double Ch => Upright ? 420 : 262;
    double Thick => (Upright ? 40 : 30) + S.IslandHeight;

    public IslandWindow() : base(true)
    {
        _all = [new MediaPage(), new CallPage(), new TimerPage(), _shelf, new StatsPage()];
        Content = _canvas; _canvas.Background = Brushes.Transparent;   /* gives motion blur a fixed frame to measure from */
        _expanded.RowDefinitions.Add(new()); _expanded.RowDefinitions.Add(new() { Height = new GridLength(34) });
        _expanded.Children.Add(_pageHost.At(0)); _expanded.Children.Add(_tabs.At(1));
        _expanded.RenderTransform = _in; _compact.RenderTransform = _out; _expanded.RenderTransformOrigin = _compact.RenderTransformOrigin = new Point(0.5, 0.5);
        _body.Children.Add(_compact); _body.Children.Add(_expanded); _body.Clip = _clip;
        foreach (var e in new UIElement[] { _glass, _bubble, _body }) _canvas.Children.Add(e);

        _body.MouseEnter += (_, _) => { _hover = true; if (S.IslandHoverExpand && !_drag) Open(true); Relayout(); };
        _body.MouseLeave += (_, _) => { _hover = false; _leftAt = Environment.TickCount64; if (!_down) Relayout(); };
        _body.MouseLeftButtonDown += Down; _body.MouseMove += Move; _body.MouseLeftButtonUp += Up;
        _body.MouseWheel += (_, e) => { if (_isOpen) Turn(e.Delta < 0 ? 1 : -1); else { Audio.Nudge(e.Delta > 0 ? 0.02 : -0.02); ShowHud(); } };
        _body.MouseRightButtonUp += (_, _) => Menu();
        _bubble.MouseLeftButtonUp += (_, _) => OpenPage(PageFor(_second));
        _body.DragEnter += (_, e) => { if (e.Data.GetDataPresent(DataFormats.FileDrop)) OpenPage("shelf"); };
        _body.DragOver += (_, e) => { e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Link : DragDropEffects.None; e.Handled = true; };
        _body.Drop += (_, e) => { if (e.Data.GetData(DataFormats.FileDrop) is string[] f) { Go("shelf"); _shelf.Add(f); } };

        Media.Changed += Refresh; Discord.Changed += Refresh; Countdown.Changed += Refresh;
        Media.TrackChanged += () => { if (S.IslandTrackPopup && !_isOpen) { _peekUntil = Environment.TickCount64 + 4200; Refresh(true); } };
        Audio.VolumeChanged += ShowHud;
        Audio.DeviceChanged += (kind, name) =>
        {
            if (!S.IslandDevices) return;
            bool ear = kind.Contains("head", StringComparison.OrdinalIgnoreCase) || kind.Contains("ear", StringComparison.OrdinalIgnoreCase) || name.Contains("buds", StringComparison.OrdinalIgnoreCase) || name.Contains("pods", StringComparison.OrdinalIgnoreCase);
            Notice(name, "Connected", ear ? "headphones" : "speaker.2", Theme.Green, 3200);
        };
        Discord.Message += (t, b) => { if (S.IslandMessages) Notice(t, b, "bubble", Theme.Blurple); };
        Countdown.Finished += () => Notice("Timer", "Time is up", "timer", Theme.Orange, 8000);
        SystemEvents.SessionSwitch += OnSession;
        Settings.Changed += Apply;
        _tick.Tick += (_, _) => Heartbeat(); _tick.Start();
        Closed += (_, _) => { _tick.Stop(); Settings.Changed -= Apply; SystemEvents.SessionSwitch -= OnSession; };
    }

    void OnSession(object s, SessionSwitchEventArgs e) { if (e.Reason == SessionSwitchReason.SessionUnlock) Dispatcher.BeginInvoke(Unlock); }
    /// <summary>The padlock that opens after you sign in, like Face ID on iPhone.</summary>
    public void Unlock()
    {
        if (!S.IslandUnlock || _isOpen) return;
        _unlockUntil = Environment.TickCount64 + 2100; Refresh(true);
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(520) }; t.Tick += (_, _) => { t.Stop(); _lock?.Swap("lock.open"); }; t.Start();
    }

    // ---------------------------------------------------------------- activity
    public void Notice(string title, string body, string glyph, Color c, int ms = 4500)
    { _nTitle = title; _nBody = body.ReplaceLineEndings(" "); _nGlyph = glyph; _nColor = c; _noticeUntil = Environment.TickCount64 + ms; if (!_isOpen) Refresh(true); }

    void ShowHud()
    {
        if (!S.IslandVolumeHud || _isOpen || App.ControlCenterOpen) return;
        bool was = _main == Act.Hud;
        _hudUntil = Environment.TickCount64 + 1500;
        if (was && _hudBar != null) PaintHud(); else Refresh(true);
    }
    void PaintHud() { _hudBar!.Value = Audio.Muted ? 0 : Audio.Volume; _hudIcon!.Swap(Ui.Speaker); }

    void Heartbeat()
    {
        long now = Environment.TickCount64;
        if (_live != null && _liveText != null) { var t = _liveText(); if (_live.Text != t) _live.Text = t; }
        if (_isOpen) { _page?.Tick(); if (S.IslandHoverExpand && !_hover && now - _leftAt > 700 && GlassMenu.Current == null) Open(false); }
        if ((_main == Act.Hud && now > _hudUntil) || (_main == Act.Notice && now > _noticeUntil) || (_main == Act.Unlock && now > _unlockUntil) || (_peek && now > _peekUntil) || (_main == Act.Media && !Media.Live)) Refresh(true);
        if (_main == Act.Idle && S.IslandIdle == "stats" && !_isOpen && now % 2000 < 520) Task.Run(Stats.Sample);
    }

    string _sig = "";
    void Refresh() => Refresh(false);
    void Refresh(bool force)
    {
        if (!_placed) return;
        long now = Environment.TickCount64;
        var live = new List<Act>();
        if (Discord.InCall && Has("call")) live.Add(Act.Call);
        if (Countdown.Active && Has("timer")) live.Add(Act.Timer);
        if (Media.Live && Has("media")) live.Add(Act.Media);
        _main = now < _unlockUntil ? Act.Unlock : now < _hudUntil ? Act.Hud : now < _noticeUntil ? Act.Notice : live.Count > 0 ? live[0] : Act.Idle;
        _second = _main is Act.Hud or Act.Notice or Act.Unlock ? Act.Idle : live.Count > 1 ? live[1] : Act.Idle;
        _peek = now < _peekUntil && _main == Act.Media && !Upright;
        if (_isOpen) _page?.Update();
        // Rebuild the pill only when what it shows really changed; media events arrive constantly.
        var sig = $"{_main}{_second}{_peek}{Edge}{Media.Title}{Media.Art?.GetHashCode()}{Media.Playing}{Discord.Silent}{Countdown.Paused}{_nTitle}{_nBody}{S.IslandArtColors}{S.Clock24h}{S.IslandIdle}{S.IslandWidth}{S.IslandHeight}";
        if (sig != _sig || (force && _main is Act.Hud or Act.Notice or Act.Unlock)) { _sig = sig; BuildCompact(); }
        Relayout();
        static bool Has(string id) => S.IslandPages.Contains(id);
    }

    static string PageFor(Act a) => a switch { Act.Media => "media", Act.Call => "call", Act.Timer => "timer", _ => "" };

    // ---------------------------------------------------------------- pill content
    double _len = 90; bool _medium;
    void BuildCompact()
    {
        _live = null; _liveText = null; _hudBar = null; _lock = null; _medium = false;
        _compact.Children.Clear(); _bubble.Children.Clear();
        FrameworkElement? a = null, mid = null, b = null;
        var art = S.IslandArtColors ? Media.Accent : Colors.White;
        double grow = S.IslandHeight * 0.55;
        switch (_main)
        {
            case Act.Idle:
                if (S.IslandIdle == "none") { _len = Upright ? 84 : 104; break; }
                Func<string> f = S.IslandIdle switch
                {
                    "date" => () => DateTime.Now.ToString(Upright ? "ddd\nd" : "ddd d MMM"),
                    "stats" => () => Upright ? $"{Stats.Cpu * 100:0}%\n{Stats.Ram * 100:0}%" : $"CPU {Stats.Cpu * 100:0}%   RAM {Stats.Ram * 100:0}%",
                    _ => () => DateTime.Now.ToString(Upright ? (S.Clock24h ? "HH\nmm" : "%h\nmm") : S.Clock24h ? "HH:mm" : "h:mm")
                };
                var idle = LiveText(f, 13 + grow * 0.5, FontWeights.SemiBold); idle.TextAlignment = TextAlignment.Center; idle.Center(); mid = idle;
                idle.Measure(new Size(300, 100)); _len = Upright ? 64 : Math.Max(92, idle.DesiredSize.Width + 40); break;
            case Act.Media:
                var cover = new Artwork((Upright ? 28 : 21) + S.IslandHeight * 0.8, Upright ? 8 : 6); cover.Set(Media.Art); a = cover;
                b = new WaveBars(6, 24, 17 + grow) { Color = art }; if (!Media.Playing) b.Opacity = 0.5;
                if (_peek)
                {
                    var t = new Marquee(12.5, FontWeights.SemiBold) { Text = Media.Artist == "" ? Media.Title : $"{Media.Title}  \u00B7  {Media.Artist}", Margin = new Thickness(10, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center }; mid = t;
                    var probe = Ui.Text(t.Text, 12.5, FontWeights.SemiBold); probe.Measure(new Size(900, 40)); _len = Math.Min(330, probe.DesiredSize.Width + 82);
                }
                else _len = Upright ? 112 : 176;
                break;
            case Act.Call:
                var call = Ui.Icon(Discord.Silent ? "mic.slash" : "phone", 16 + grow * 0.6, Discord.Silent ? Theme.Red : Theme.Green); a = call;
                var dur = LiveText(() => Ui.Clock(DateTime.Now - Discord.Since), Upright ? 10.5 : 12.5, FontWeights.SemiBold); dur.Foreground = Ui.Br(Theme.Green);
                dur.HorizontalAlignment = HorizontalAlignment.Center;
                if (Upright) { mid = dur; b = new WaveBars(5, 20, 14) { Color = Theme.Green, Level = () => Audio.CallPeak }; }
                else { a = Ui.Row(7, call, dur); b = new WaveBars(6, 24, 17) { Color = Theme.Green, Level = () => Audio.CallPeak }; }
                _len = Upright ? 118 : 184; break;
            case Act.Timer:
                a = Ui.Icon("timer", 16 + grow * 0.6, Theme.Orange);
                var left = LiveText(() => Ui.Clock(Countdown.Shown), Upright ? 10.5 : 13, FontWeights.SemiBold); left.Foreground = Ui.Br(Theme.Orange); left.Opacity = Countdown.Paused ? 0.55 : 1;
                left.HorizontalAlignment = HorizontalAlignment.Center; b = left; _len = Upright ? 86 : 148; break;
            case Act.Hud:
                a = _hudIcon = Ui.Icon(Ui.Speaker, 17);
                _hudBar = new FillSlider(Upright, 6, 3) { IsHitTestVisible = false };
                if (Upright) { _hudBar.Width = 20; _hudBar.Margin = new Thickness(0, 8, 0, 4); } else { _hudBar.Height = 16; _hudBar.Margin = new Thickness(11, 0, 4, 0); }
                mid = _hudBar; PaintHud(); _len = Upright ? 176 : 232; break;
            case Act.Unlock:
                a = _lock = Ui.Icon("lock", 17 + grow * 0.6); _len = Upright ? 92 : 178; break;
            case Act.Notice:
                // A taller card with two lines, whichever edge the island is on.
                _medium = true;
                var disc = new Border { Width = 40, Height = 40, CornerRadius = new CornerRadius(20), Background = Ui.Br(_nColor), Child = Ui.Icon(_nGlyph, 20, Colors.White), Margin = new Thickness(10, 0, 0, 0) };
                var words = Ui.Col(0, Ui.Text(_nTitle, 13.5, FontWeights.SemiBold), Ui.Text(_nBody, 12.5, null, "FgDim")); words.VerticalAlignment = VerticalAlignment.Center; words.Margin = new Thickness(12, 0, 20, 1);
                words.Measure(new Size(900, 80)); _len = Math.Clamp(words.DesiredSize.Width + 54, 200, 350);
                var card = new DockPanel(); DockPanel.SetDock(disc, Dock.Left); card.Children.Add(disc); card.Children.Add(words); Fill(card);
                break;
        }
        if (!_medium)
        {
            double end = Math.Max(9, Thick * 0.36);
            var d = new DockPanel { LastChildFill = true, Margin = Upright ? new Thickness(0, end - 3, 0, end - 3) : new Thickness(_main == Act.Media ? Math.Max(4.5, (Thick - 21 - S.IslandHeight * 0.8) / 2) : end + 1, 0, end + 1, 0) };
            if (a != null) { DockPanel.SetDock(a, Upright ? Dock.Top : Dock.Left); d.Children.Add(a); }
            if (b != null) { DockPanel.SetDock(b, Upright ? Dock.Bottom : Dock.Right); d.Children.Add(b); }
            d.Children.Add(mid ?? new Border()); Fill(d);
        }

        if (_second == Act.Media) { var c = new Artwork(Thick - 9, 99); c.Set(Media.Art); _bubble.Children.Add(c.Center()); }
        else if (_second != Act.Idle) _bubble.Children.Add(Ui.Icon(_second == Act.Timer ? "timer" : "phone", 15, _second == Act.Timer ? Theme.Orange : Theme.Green));

        void Fill(FrameworkElement e) { _compact.Children.Add(e); if (!_isOpen) { e.Opacity = 0; Ui.Fade(e, 1, 260); } }
        TextBlock LiveText(Func<string> f, double size, FontWeight w) { var t = Ui.Digits(f(), size, w); _live = t; _liveText = f; return t; }
    }

    // ---------------------------------------------------------------- pages
    string _tabSig = "";
    void BuildTabs()
    {
        _pages = S.IslandPages.Select(id => _all.FirstOrDefault(p => p.Id == id)).OfType<IslandPage>().ToList();
        if (_pages.Count == 0) _pages.Add(_all[0]);
        var sig = string.Join(",", _pages.Select(p => p.Id)); if (sig == _tabSig) return; _tabSig = sig;
        if (_page == null || !_pages.Contains(_page)) _page = _pages[0];
        _tabs.Children.Clear();
        foreach (var p in _pages)
        {
            var b = GlassButton.Glyph(p.Glyph, () => { Go(p.Id); Relayout(); }, 28, 14, "", p.Label);
            b.Tag = p; b.Margin = new Thickness(4, 0, 4, 6); _tabs.Children.Add(b);
        }
        ShowPage(0);
    }
    void Go(string id)
    {
        var p = _pages.FirstOrDefault(x => x.Id == id); if (p == null || p == _page) return;
        int dir = _page == null ? 0 : Math.Sign(_pages.IndexOf(p) - _pages.IndexOf(_page)); _page = p; ShowPage(_isOpen ? dir : 0);
    }
    void Turn(int by) { if (_page == null) return; int i = Math.Clamp(_pages.IndexOf(_page) + by, 0, _pages.Count - 1); if (_pages[i] == _page) { _bump = by; _slide.Value = 0.82; _slide.Velocity = 0; _slide.Target = 1; Ticker.Run(_slide, Slide); return; } Go(_pages[i].Id); Relayout(); }

    // Pages slide past each other; reaching the last one gives a small bounce instead.
    readonly Spring _slide = new(1, 250, 26); int _bump; IslandPage? _old;
    void ShowPage(int dir)
    {
        if (_page == null) return;
        var keep = dir != 0 && !Motion.Reduced && _pageHost.Children.Count > 0 ? _pageHost.Children[^1] as IslandPage : null;
        _pageHost.Children.Clear(); _old = keep == _page ? null : keep; _bump = dir;
        if (_old != null) { _pageHost.Children.Add(_old); _old.IsHitTestVisible = false; }
        _pageHost.Children.Add(_page); _page.IsHitTestVisible = true; _page.Update();
        foreach (var p in new[] { _page, _old }) if (p != null) p.RenderTransform = new TranslateTransform();
        if (_old == null) { _slide.Snap(1); _page.Opacity = 1; } else { _slide.Snap(0); _slide.Target = 1; }
        Ticker.Run(_slide, Slide);
        foreach (GlassButton b in _tabs.Children) Ui.Fade(b.Icon, b.Tag == _page ? 1 : 0.38, 160);
    }
    bool Slide(double dt)
    {
        bool more = _slide.Step(dt); double v = _slide.Value, o = Math.Clamp(v, 0, 1);
        if (_page?.RenderTransform is TranslateTransform a) a.X = (1 - v) * _bump * 130;
        if (_page != null) _page.Opacity = _old == null ? 1 : Math.Clamp(o * 1.5 - 0.3, 0, 1);
        if (_old != null) { ((TranslateTransform)_old.RenderTransform).X = -v * _bump * 130; _old.Opacity = Math.Clamp(1 - o * 1.9, 0, 1); }
        foreach (var p in new[] { _page, _old }) if (p != null) Smear.Push(p, new(-_slide.Velocity * _bump * 130, 0));
        if (!more && _old != null) { _pageHost.Children.Remove(_old); _old = null; }
        return more;
    }

    public bool IsOpen => _isOpen;
    public void Toggle() => Open(!_isOpen);
    public void OpenPage(string page) { if (_isOpen) { Go(page); Relayout(); } else Open(true, page); }
    void Open(bool open, string? page = null)
    {
        if (open == _isOpen || (_hidden && open)) return;
        if (open)
        {
            _peekUntil = _hudUntil = _noticeUntil = _unlockUntil = 0;
            if (page == null && PageFor(_main) is { Length: > 0 } want) page = want;
            if (page != null) Go(page);
            _isOpen = true; _page?.Update();
            _expanded.Visibility = Visibility.Visible;
            ClickWatcher.Watch(this, Inside, () => Open(false));
        }
        else { _isOpen = false; ClickWatcher.Stop(this); Refresh(true); }
        Relayout();
    }
    bool Inside(POINT p) { var l = ToLocal(p); double k = S.IslandScale; return new Rect(_x.Value * k, _y.Value * k, Math.Max(0, _w.Value * k), Math.Max(0, _h.Value * k)).Contains(l); }

    // ---------------------------------------------------------------- geometry
    void Relayout()
    {
        if (!_placed) return;
        double w, h, r, gap = Gap();
        bool split = !_isOpen && _second != Act.Idle;
        if (_isOpen) { w = 376; h = (_page?.PageHeight ?? 150) + 10; r = 40; }
        else if (_medium) { w = _len + (_hover ? 8 : 0); h = 60 + (_hover ? 3 : 0); r = h / 2; }
        else
        {
            double len = Math.Max(Thick, _len * S.IslandWidth) + (_hover ? 13 : 0), th = Thick + (_hover ? 4 : 0);
            (w, h) = Upright ? (th, len) : (len, th); r = Math.Min(w, h) / 2;
        }
        double extra = split ? Thick + 8 : 0;                    // the pair stays centred when it splits
        double cx = (Cw - w - (Upright ? 0 : extra)) / 2, cy = (Ch - h - (Upright ? extra : 0)) / 2;
        (_x.Target, _y.Target) = Edge switch { Side.Top => (cx, gap), Side.Bottom => (cx, Ch - gap - h), Side.Left => (gap, cy), _ => (Cw - gap - w, cy) };
        _w.Target = w; _h.Target = h; _r.Target = r; _split.Target = split ? 1 : 0; (_split.K, _split.D) = _isOpen ? (700, 50) : (210, 19); _open.Target = _isOpen ? 1 : 0;
        _wash.Target = _isOpen && _page is MediaPage && S.IslandGlow && S.IslandArtColors && Media.Has ? 0.42 : 0; _glass.Wash = Media.Accent;
        double see = S.IslandHideWhenIdle && _main == Act.Idle && !_isOpen && !_hover ? 0.02 : 1; if (see != _see) { _see = see; Ui.Fade(_canvas, see); }
        Ticker.Run(this, Frame);
    }
    double _see = 1;

    double Gap() => S.IslandNotch ? 0 : Edge == Side.Top && App.MenuBarOn(_mon) ? Math.Max(1.5, (MenuBarWindow.BarHeight / S.IslandScale - Thick) / 2) : 9;

    bool Frame(double dt)
    {
        bool more = _x.Step(dt) | _y.Step(dt) | _w.Step(dt) | _h.Step(dt) | _r.Step(dt) | _split.Step(dt) | _open.Step(dt) | _p.Step(dt) | _wash.Step(dt);
        double x = _x.Value, y = _y.Value, w = Math.Max(8, _w.Value), h = Math.Max(8, _h.Value), r = Math.Clamp(_r.Value, 4, Math.Min(w, h) / 2), o = Math.Clamp(_open.Value, 0, 1);
        double press = _p.Value; x += w * (1 - press) / 2; y += h * (1 - press) / 2; w *= press; h *= press;
        bool notch = S.IslandNotch;
        _glass.Body = new Rect(x, y, w, h);
        // As a notch, the corners touching the screen edge are square.
        double Corner(Side a, Side b) => notch && (Edge == a || Edge == b) ? 0.01 : r;
        _glass.Radius = new CornerRadius(Corner(Side.Top, Side.Left), Corner(Side.Top, Side.Right), Corner(Side.Bottom, Side.Right), Corner(Side.Bottom, Side.Left));
        _glass.WashAmount = Math.Max(0, _wash.Value);

        Canvas.SetLeft(_body, x); Canvas.SetTop(_body, y); _body.Width = w; _body.Height = h;
        _clip.Rect = new Rect(0, 0, w, h); _clip.RadiusX = _clip.RadiusY = notch ? 0 : r;

        // Content blurs and scales between states instead of cutting.
        bool mid = o > 0.015 && o < 0.985 && !Motion.Reduced;
        if (mid) { _blurIn.Radius = 18 * (1 - o); _blurOut.Radius = 12 * o; }
        if (mid != _expanded.Effect is not null) { _expanded.Effect = mid ? _blurIn : null; _compact.Effect = mid ? _blurOut : null; }
        _in.ScaleX = _in.ScaleY = 0.78 + 0.22 * _open.Value; _out.ScaleX = _out.ScaleY = 1 + 0.18 * o;
        _compact.Opacity = Math.Clamp(1 - o * 2.6, 0, 1); _compact.IsHitTestVisible = o < 0.4;
        _expanded.Opacity = Math.Clamp(o * 1.7 - 0.6, 0, 1);
        double ph = (_page?.PageHeight ?? 150) + 10; if (_expanded.Height != ph) { _expanded.Width = 376; _expanded.Height = ph; }
        if (o < 0.01 && !_isOpen && _expanded.Visibility == Visibility.Visible) _expanded.Visibility = Visibility.Collapsed;

        // The second activity pulls out of the pill like a drop: joined by a neck at first, then free.
        double b = Math.Clamp(_split.Value, 0, 1.15);
        if (b > 0.02)
        {
            double t = Thick, size = t * (0.55 + 0.45 * Math.Min(b, 1)), travel = (t + 8) * b;
            // Level with the pill even while the card is opening, so it is swallowed where it stood.
            double level = (Math.Min(Upright ? w : h, t) - size) / 2, far = Edge is Side.Bottom ? h - Math.Min(h, t) : Edge is Side.Right ? w - Math.Min(w, t) : 0;
            var blob = Upright ? new Rect(x + far + level, y + h - t + travel + (t - size) / 2, size, size) : new Rect(x + w - t + travel + (t - size) / 2, y + far + level, size, size);
            _glass.Blob = blob; _glass.BlobRadius = size / 2; _glass.BlobSoftness = 3 + 17 * Math.Pow(1 - Math.Clamp(b, 0, 1), 0.7);
            Canvas.SetLeft(_bubble, blob.X); Canvas.SetTop(_bubble, blob.Y); _bubble.Width = _bubble.Height = size; _bubble.Opacity = Math.Clamp(b * 2.4 - 1.2, 0, 1); _bubble.Visibility = Visibility.Visible;
        }
        else if (!_glass.Blob.IsEmpty) { _glass.Blob = Rect.Empty; _bubble.Visibility = Visibility.Hidden; }
        _glass.Sync();
        Smear.Follow(_canvas, new Rect(x, y, w, h), dt, 1, new Point(x + w / 2, y + h / 2));
        return more;
    }

    // ---------------------------------------------------------------- pressing, swiping and dragging
    bool _down, _drag, _swiped; POINT _start; RECT _from;
    void Down(object s, MouseButtonEventArgs e)
    {
        _down = true; _drag = _swiped = false; _start = Native.Cursor; _from = Bounds;
        _p.Target = _isOpen ? 0.985 : 0.93; Ticker.Run(this, Frame);
        _body.CaptureMouse();
    }
    void Move(object s, MouseEventArgs e)
    {
        if (!_down) return;
        var c = Native.Cursor; int dx = c.X - _start.X, dy = c.Y - _start.Y;
        if (_isOpen) { if (!_swiped && Math.Abs(dx) > 46 && Math.Abs(dx) > Math.Abs(dy) * 1.5) { _swiped = true; Turn(dx < 0 ? 1 : -1); } return; }
        if (!_drag && dx * dx + dy * dy > 120) { _drag = true; Ticker.Stop(_wx); }
        if (_drag) Place(_from.Left + dx, _from.Top + dy, _from.Width, _from.Height);
    }
    void Up(object s, MouseButtonEventArgs e)
    {
        if (!_down) return;
        _down = false; _p.Target = 1; _body.ReleaseMouseCapture(); Ticker.Run(this, Frame);
        if (!_drag) { if (!_isOpen) Open(true); return; }
        _drag = false; SnapToEdge();
    }

    // Snap to whichever edge the pill was dropped nearest to.
    void SnapToEdge()
    {
        var c = Native.Cursor; var m = Screens.At(c); var b = m.Bounds;
        double fx = Math.Clamp((c.X - b.Left) / (double)b.Width, 0, 1), fy = Math.Clamp((c.Y - b.Top) / (double)b.Height, 0, 1);
        var d = new (Side Edge, double Dist)[] { (Side.Top, c.Y - b.Top), (Side.Bottom, b.Bottom - c.Y), (Side.Left, c.X - b.Left), (Side.Right, b.Right - c.X) }.MinBy(t => t.Dist);
        double along = d.Edge is Side.Top or Side.Bottom ? fx * 100 : fy * 100;
        if (Math.Abs(along - 50) < 6) along = 50;                // magnetic centre
        S.IslandSide = d.Edge; S.IslandOffset = Math.Round(along, 1); S.IslandDisplay = m.Device;
        Settings.Commit();
    }

    void Menu()
    {
        var items = new List<MenuEntry> { MenuEntry.Head("Island position") };
        foreach (var (e, g) in new[] { (Side.Top, "up"), (Side.Bottom, "down"), (Side.Left, "left"), (Side.Right, "right") }) items.Add(new(e.ToString(), () => { S.IslandSide = e; S.IslandOffset = 50; Settings.Commit(); }, g, Edge == e));
        items.Add(MenuEntry.Line);
        items.Add(MenuEntry.Head("Material"));
        foreach (var (t, g) in new[] { ("Liquid Glass", GlassStyle.Liquid), ("Frosted", GlassStyle.Frosted), ("Black", GlassStyle.Solid) }) items.Add(new(t, () => { S.IslandGlass = g; Settings.Commit(); }, "drop", S.IslandGlass == g));
        items.Add(MenuEntry.Line);
        items.Add(new("Notch shape", () => { S.IslandNotch = !S.IslandNotch; Settings.Commit(); }, "", S.IslandNotch));
        items.Add(new("Island settings", () => App.OpenSettings("Island"), "\uE713"));
        GlassMenu.Open(items, Native.Cursor, Edge switch { Side.Bottom => Side.Top, Side.Right => Side.Left, Side.Left => Side.Right, _ => Side.Bottom });
    }

    // ---------------------------------------------------------------- placement
    public void Apply()
    {
        bool black = S.IslandGlass == GlassStyle.Solid;
        Theme.Apply(Resources, black ? true : Theme.IsDark);
        _glass.Dark = black ? true : null; _glass.Material = S.IslandGlass;
        _mon = Screens.Find(S.IslandDisplay != "" ? S.IslandDisplay : S.Display);
        double k = _mon.Scale * S.IslandScale;
        _canvas.LayoutTransform = S.IslandScale == 1 ? Transform.Identity : new ScaleTransform(S.IslandScale, S.IslandScale); _canvas.Width = _glass.Width = Cw; _canvas.Height = _glass.Height = Ch;
        _canvas.HorizontalAlignment = HorizontalAlignment.Left; _canvas.VerticalAlignment = VerticalAlignment.Top;
        int w = (int)Math.Ceiling(Cw * k), h = (int)Math.Ceiling(Ch * k);
        var b = _mon.Bounds; double t = Math.Clamp(S.IslandOffset, 0, 100) / 100;
        int along(int lo, int len, int size) => (int)Math.Clamp(lo + len * t - size / 2.0, lo, Math.Max(lo, lo + len - size));
        int dock = App.DockInset(_mon, Edge);
        var (x, y) = Edge switch
        {
            Side.Top => (along(b.Left, b.Width, w), b.Top), Side.Bottom => (along(b.Left, b.Width, w), b.Bottom - h - dock),
            Side.Left => (b.Left + dock, along(b.Top, b.Height, h)), _ => (b.Right - w - dock, along(b.Top, b.Height, h))
        };
        bool glide = _placed && Bounds.Width > 0 && (Bounds.Left != x || Bounds.Top != y) && !Motion.Reduced;
        bool first = !_placed; _placed = true;
        BuildTabs();
        if (glide)
        {
            if (_wx.Target != x || _wy.Target != y || _wx.Velocity == 0) { _wx.Value = Bounds.Left + (Bounds.Width - w) / 2.0; _wy.Value = Bounds.Top + (Bounds.Height - h) / 2.0; _wx.Velocity = _wy.Velocity = 0; }
            _wx.Target = x; _wy.Target = y;
            Ticker.Run(_wx, dt => { bool m = _wx.Step(dt) | _wy.Step(dt); Place((int)Math.Round(_wx.Value), (int)Math.Round(_wy.Value), w, h); Smear.Push(_canvas, new Vector(_wx.Velocity, _wy.Velocity) / k); return m; });
        }
        else { _wx.Snap(x); _wy.Snap(y); Place(x, y, w, h); }
        Refresh(false);
        if (first) foreach (var s in new[] { _x, _y, _w, _h, _r }) s.Snap(s.Target);
        SetHidden(_hidden);
    }

    public Monitor Screen => _mon;
    public void SetHidden(bool hidden)
    {
        _hidden = hidden;
        bool show = S.IslandEnabled && !hidden;
        if (show && !IsVisible) { Show(); Place(Bounds.Left, Bounds.Top, Bounds.Width, Bounds.Height); Relayout(); }
        else if (!show && IsVisible) { Open(false); Hide(); }
    }
}
