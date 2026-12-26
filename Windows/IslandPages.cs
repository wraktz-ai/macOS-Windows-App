using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace LiquidShell;

public abstract class IslandPage : Grid
{
    public abstract string Id { get; }
    public abstract string Glyph { get; }
    public abstract string Label { get; }
    public virtual double PageHeight => 150;
    /// <summary>Refresh when state changes.</summary>
    public virtual void Update() { }
    /// <summary>Twice a second while visible.</summary>
    public virtual void Tick() { }
    protected IslandPage() => Margin = new Thickness(20, 18, 20, 0);
}

public sealed class MediaPage : IslandPage
{
    public override string Id => "media"; public override string Glyph => "note"; public override string Label => "Now playing";
    public override double PageHeight => 200;
    readonly Artwork _art = new(62, 14);
    readonly Marquee _title = new(15.5, FontWeights.SemiBold);
    readonly TextBlock _artist = Ui.Text("", 13.5, null, "FgDim"), _pos = Ui.Digits("0:00", 11, FontWeights.Medium, "FgDim"), _left = Ui.Digits("0:00", 11, FontWeights.Medium, "FgDim");
    readonly WaveBars _wave = new(6, 28, 26);
    readonly FillSlider _seek = new(false, 6, 3) { Height = 20, Grows = true };
    readonly GlassButton _play, _prev, _next, _shuffle, _repeat;

    public MediaPage()
    {
        RowDefinitions.Add(new() { Height = GridLength.Auto }); RowDefinitions.Add(new() { Height = GridLength.Auto }); RowDefinitions.Add(new() { Height = GridLength.Auto });
        var top = new DockPanel();
        DockPanel.SetDock(_art, Dock.Left); DockPanel.SetDock(_wave, Dock.Right);
        var names = Ui.Col(0, _title, _artist); names.Margin = new Thickness(13, 0, 12, 0); names.VerticalAlignment = VerticalAlignment.Center;
        top.Children.Add(_art); top.Children.Add(_wave); top.Children.Add(names);
        Children.Add(top.At(0));

        var bar = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        bar.ColumnDefinitions.Add(new() { Width = new GridLength(38) }); bar.ColumnDefinitions.Add(new()); bar.ColumnDefinitions.Add(new() { Width = new GridLength(42) });
        _left.HorizontalAlignment = HorizontalAlignment.Right;
        bar.Children.Add(_pos.At(0, 0)); bar.Children.Add(_seek.At(0, 1)); bar.Children.Add(_left.At(0, 2));
        Children.Add(bar.At(1));

        _shuffle = GlassButton.Glyph("shuffle", Media.ToggleShuffle, 38, 17, "", "Shuffle");
        _play = GlassButton.Glyph("play", Media.PlayPause, 48, 30, "", "Play or pause");
        _repeat = GlassButton.Glyph("repeat", Media.CycleRepeat, 38, 17, "", "Repeat");
        GlassButton prev = null!, next = null!;
        prev = GlassButton.Glyph("prev", () => { prev.Icon.Nudge(-5); Media.Previous(); }, 46, 26, "", "Previous");
        next = GlassButton.Glyph("next", () => { next.Icon.Nudge(5); Media.Next(); }, 46, 26, "", "Next");
        _prev = prev; _next = next;
        var keys = Ui.Row(12, _shuffle, prev, _play, next, _repeat);
        keys.HorizontalAlignment = HorizontalAlignment.Center; keys.Margin = new Thickness(0, 1, 0, 0);
        Children.Add(keys.At(2));
        _seek.Released += Media.Seek;
        _seek.Changed += v => _pos.Text = Ui.Clock(Media.Duration * v);
    }
    public override void Update()
    {
        _art.Set(Media.Art); _art.Rest(Media.Has && !Media.Playing);
        _title.Text = Media.Has ? Media.Title : "Not playing"; _artist.Text = Media.Has ? Media.Artist : "Play something in Spotify";
        _play.Icon.Swap(Media.Playing ? "pause" : "play");
        var c = Settings.Current.IslandArtColors && Media.Has ? Media.Accent : Colors.White;
        _wave.Color = c; _seek.Fill = Ui.Br(c);
        Ui.Allow(_prev, Media.CanPrevious); Ui.Allow(_next, Media.CanNext); Ui.Allow(_shuffle, Media.CanShuffle); Ui.Allow(_repeat, Media.CanRepeat); _seek.IsHitTestVisible = Media.CanSeek;
        _shuffle.Icon.Opacity = Media.Shuffle ? 1 : 0.45;
        _repeat.Icon.Swap(Media.Repeat == 1 ? "repeat1" : "repeat"); _repeat.Icon.Opacity = Media.Repeat != 0 ? 1 : 0.45;
        Tick();
    }
    public override void Tick()
    {
        if (_seek.Dragging) return;
        var d = Media.Duration; var p = Media.Position;
        _pos.Text = Ui.Clock(p); _left.Text = d > TimeSpan.Zero ? "-" + Ui.Clock(d - p) : "";
        _seek.Value = d > TimeSpan.Zero ? p / d : 0;
    }
}

public sealed class CallPage : IslandPage
{
    public override string Id => "call"; public override string Glyph => "phone"; public override string Label => "Discord call";
    public override double PageHeight => 180;
    readonly TextBlock _name = Ui.Text("", 15.5, FontWeights.SemiBold), _sub = Ui.Digits("", 13, null, "FgDim");
    readonly StackPanel _people = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    readonly WaveBars _wave = new(6, 28, 24) { Level = () => Audio.CallPeak };
    readonly GlassButton _mute, _deaf, _open, _leave, _micOn, _micDot;
    static readonly Dictionary<string, BitmapImage> Avatars = [];

    public CallPage()
    {
        RowDefinitions.Add(new() { Height = GridLength.Auto }); RowDefinitions.Add(new());
        var badge = new Border { Width = 50, Height = 50, CornerRadius = new CornerRadius(25), Background = new LinearGradientBrush(Color.FromRgb(120, 132, 255), Theme.Blurple, 90), Child = Ui.Icon("phone", 22, Colors.White) };
        var top = new DockPanel { Height = 54 };
        _wave.Color = Theme.Green;
        _micOn = new GlassButton(new TextBlock { Text = "Turn on mic", FontSize = 13, FontWeight = FontWeights.Medium, Foreground = Ui.Br(Theme.Orange), Margin = new Thickness(13, 0, 13, 0) }.Center(), double.NaN, 34) { Solid = Color.FromArgb(46, 255, 159, 10), ToolTip = "Your microphone is off in Windows", VerticalAlignment = VerticalAlignment.Center };
        _micOn.Click += Audio.UnmuteCallMic;
        // Next to people there is only room for the icon.
        _micDot = GlassButton.Glyph("mic.slash", Audio.UnmuteCallMic, 32, 15, "", "Turn on microphone"); _micDot.Solid = Color.FromArgb(46, 255, 159, 10); _micDot.Icon.Foreground = Ui.Br(Theme.Orange); _micDot.ToolTip = "Your microphone is off in Windows. Click to turn it on."; _micDot.VerticalAlignment = VerticalAlignment.Center;
        var right = Ui.Row(10, _people, _wave, _micOn, _micDot); DockPanel.SetDock(badge, Dock.Left); DockPanel.SetDock(right, Dock.Right);
        _sub.TextTrimming = TextTrimming.CharacterEllipsis;
        var names = Ui.Col(1, _name, _sub); names.Margin = new Thickness(12, 0, 8, 0); names.VerticalAlignment = VerticalAlignment.Center;
        top.Children.Add(badge); top.Children.Add(right); top.Children.Add(names);
        Children.Add(top.At(0));
        _mute = GlassButton.Glyph("mic", Discord.ToggleMute, 50, 21, "Fill", "Mute microphone");
        _deaf = GlassButton.Glyph("headphones", Discord.ToggleDeafen, 50, 21, "Fill", "Deafen");
        _open = GlassButton.Glyph("bubble", Discord.Open, 50, 21, "Fill", "Open Discord");
        _leave = GlassButton.Glyph("phone.down", Discord.Leave, 50, 23, "", "Leave call"); _leave.Solid = Theme.Red; _leave.Icon.Foreground = Brushes.White;
        var keys = Ui.Row(20, _mute, _deaf, _open, _leave).Center();
        Children.Add(keys.At(1));
    }
    public override void Update()
    {
        _name.Text = !Discord.InCall ? "No call" : Discord.Channel != "" ? Discord.Channel : "Discord call";
        Set(_mute, Discord.InCall && Discord.Muted, "mic.slash", "mic"); Set(_deaf, Discord.InCall && Discord.Deafened, "headphones.slash", "headphones");
        _leave.Visibility = Discord.CanLeave ? Visibility.Visible : Visibility.Collapsed;
        _mute.IsEnabled = _deaf.IsEnabled = Discord.InCall; _mute.Opacity = _deaf.Opacity = Discord.InSync ? 1 : 0.45;
        // Muted in Windows and muted in Discord are different things; say which one is stopping the user from being heard.
        bool faces = Discord.Users.Count > 0;
        _micOn.Visibility = Discord.MicOff && !faces ? Visibility.Visible : Visibility.Collapsed; _micDot.Visibility = Discord.MicOff && faces ? Visibility.Visible : Visibility.Collapsed; _wave.Visibility = Discord.InCall && !Discord.MicOff ? Visibility.Visible : Visibility.Collapsed;
        _people.Children.Clear();
        foreach (var u in Discord.Users.Take(4)) _people.Children.Add(Avatar(u));
        if (Discord.Users.Count > 4) { var more = Ui.Text("+" + (Discord.Users.Count - 4), 12, null, "FgDim"); more.Margin = new Thickness(5, 0, 0, 0); _people.Children.Add(more); }
        Tick();
        // Like the iPhone call screen: a button that is on turns white with a dark icon.
        static void Set(GlassButton b, bool on, string a, string z) { b.Icon.Swap(on ? a : z); b.Solid = on ? Colors.White : null; if (on) b.Icon.Foreground = Ui.Br(Theme.Red); else b.Icon.SetResourceReference(Symbol.ForegroundProperty, "Fg"); }
    }
    static FrameworkElement Avatar(CallUser u)
    {
        Brush fill = Ui.Br(Theme.Blurple);
        if (u.Avatar != "")
        {
            if (!Avatars.TryGetValue(u.Avatar, out var img)) Avatars[u.Avatar] = img = new BitmapImage(new Uri(u.Avatar));
            fill = new ImageBrush(img) { Stretch = Stretch.UniformToFill };
        }
        var g = new Grid { Width = 30, Height = 30, Margin = new Thickness(-7, 0, 0, 0), Opacity = u.Muted || u.Deaf ? 0.55 : 1 };
        g.Children.Add(new Ellipse { Fill = fill, Stroke = u.Speaking ? Ui.Br(Theme.Green) : Ui.Br(Color.FromArgb(120, 0, 0, 0)), StrokeThickness = u.Speaking ? 2.6 : 1 });
        if (u.Avatar == "") g.Children.Add(new TextBlock { Text = System.Globalization.StringInfo.GetNextTextElement(u.Name).ToUpperInvariant(), FontSize = 12.5, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White }.Center());
        return g;
    }
    public override void Tick() => _sub.Text = !Discord.InCall ? "Join a voice channel in Discord"
        : Ui.Clock(DateTime.Now - Discord.Since) + (Discord.MicOff ? Discord.Users.Count > 0 || DateTime.Now - Discord.Since > TimeSpan.FromHours(1) ? "  \u00B7  Mic off" : "  \u00B7  Mic off in Windows" : Discord.Users.Count > 0 ? $"  \u00B7  {Discord.Users.Count} {(Discord.Users.Count == 1 ? "person" : "people")}" : Discord.Server != "" ? "  \u00B7  " + Discord.Server : "");
}

/// <summary>Laid out like the iPhone timer: round buttons on the left, large digits on the right.</summary>
public sealed class TimerPage : IslandPage
{
    public override string Id => "timer"; public override string Glyph => "timer"; public override string Label => "Timer";
    public override double PageHeight => 134;
    readonly TextBlock _time = Ui.Digits("0:00", 42, FontWeights.Light), _label = Ui.Text("Timer", 14, FontWeights.Medium);
    readonly StackPanel _run, _presets;
    readonly GlassButton _pause;
    readonly FillSlider _bar = new(false, 4, 2, "Fill", Ui.Br(Theme.Orange)) { IsHitTestVisible = false, Height = 4 };
    static readonly Color Warm = Color.FromArgb(70, 255, 159, 10);
    public TimerPage()
    {
        RowDefinitions.Add(new()); RowDefinitions.Add(new() { Height = GridLength.Auto });
        _pause = GlassButton.Glyph("pause", Countdown.Toggle, 50, 22, "", "Pause timer"); _pause.Solid = Warm; _pause.Icon.Foreground = Ui.Br(Theme.Orange);
        _run = Ui.Row(10, _pause, GlassButton.Glyph("xmark", Countdown.Stop, 50, 18, "Fill", "Cancel timer"), Pill("+1 min", () => Countdown.Add(TimeSpan.FromMinutes(1))));
        _presets = Ui.Row(8, Pill("1", () => Begin(1)), Pill("5", () => Begin(5)), Pill("10", () => Begin(10)), Pill("25", () => Begin(25)));
        foreach (var p in new[] { _run, _presets }) { p.HorizontalAlignment = HorizontalAlignment.Left; p.VerticalAlignment = VerticalAlignment.Center; }
        var right = Ui.Row(9, _label, _time); right.HorizontalAlignment = HorizontalAlignment.Right; right.VerticalAlignment = VerticalAlignment.Center;
        _label.VerticalAlignment = VerticalAlignment.Bottom; _label.Margin = new Thickness(0, 0, 0, 9);
        Children.Add(right.At(0)); Children.Add(_run.At(0)); Children.Add(_presets.At(0)); Children.Add(_bar.At(1));
        _bar.Margin = new Thickness(0, 2, 0, 8);
        static void Begin(int m) => Countdown.Start(TimeSpan.FromMinutes(m));
        static GlassButton Pill(string t, Action a)
        {
            bool dot = t.Length < 3;
            var b = new GlassButton(new TextBlock { Text = t, FontSize = dot ? 17 : 13.5, FontWeight = FontWeights.Medium, Foreground = Ui.Br(Theme.Orange), Margin = dot ? default : new Thickness(13, 0, 13, 0) }.Center(), dot ? 42 : double.NaN, dot ? 42 : 36) { Solid = Color.FromArgb(46, 255, 159, 10) };
            b.Click += a; return b;
        }
    }
    public override void Update()
    {
        _run.Visibility = Countdown.Active ? Visibility.Visible : Visibility.Collapsed; _presets.Visibility = Countdown.Active ? Visibility.Collapsed : Visibility.Visible;
        _pause.Icon.Swap(Countdown.Paused ? "play" : "pause"); _label.Text = Countdown.Active ? "Timer" : "Minutes"; Tick();
    }
    public override void Tick()
    {
        _time.Text = Countdown.Active ? Ui.Clock(Countdown.Shown) : "";
        _time.Foreground = _label.Foreground = Ui.Br(Theme.Orange);
        _bar.Value = Countdown.Active && Countdown.Total > TimeSpan.Zero ? Countdown.Left / Countdown.Total : 0; _bar.Opacity = Countdown.Active ? 1 : 0;
    }
}

/// <summary>Drop files here to carry them between windows, then drag them back out.</summary>
public sealed class ShelfPage : IslandPage
{
    public override string Id => "shelf"; public override string Glyph => "tray"; public override string Label => "File shelf";
    public override double PageHeight => 156;
    public static readonly List<string> Files = [];
    readonly StackPanel _row = new() { Orientation = Orientation.Horizontal };
    readonly StackPanel _hint;
    public ShelfPage()
    {
        _hint = Ui.Col(8, Ui.Icon("tray", 26, "FgFaint"), Ui.Text("Drop files here to keep them handy", 13, null, "FgDim")).Center();
        var sv = new ScrollViewer { Content = _row, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
        sv.PreviewMouseWheel += (_, e) => { if (sv.ScrollableWidth <= 0) return; sv.ScrollToHorizontalOffset(sv.HorizontalOffset - e.Delta); e.Handled = true; };
        Children.Add(sv); Children.Add(_hint); _hint.IsHitTestVisible = false;
    }
    public void Add(IEnumerable<string> f) { foreach (var x in f) if (!Files.Contains(x)) Files.Add(x); Update(); }
    public override void Update()
    {
        Files.RemoveAll(f => !File.Exists(f) && !Directory.Exists(f));
        _hint.Visibility = Files.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _row.Children.Clear();
        foreach (var f in Files)
        {
            var img = new Image { Width = 52, Height = 52 }; Load(img, f);
            var name = Ui.Text(System.IO.Path.GetFileName(f), 11); name.MaxWidth = 72; name.HorizontalAlignment = HorizontalAlignment.Center;
            var b = new GlassButton(Ui.Col(5, img, name).Center(), 84, 94, 16) { PressScale = 0.94 }; b.Margin = new Thickness(0, 0, 4, 0);
            Point start = default;
            b.PreviewMouseLeftButtonDown += (_, e) => start = e.GetPosition(this);
            b.MouseMove += (_, e) =>
            {
                if (e.LeftButton != MouseButtonState.Pressed || (e.GetPosition(this) - start).Length < 6) return;
                var r = DragDrop.DoDragDrop(b, new DataObject(DataFormats.FileDrop, new[] { f }), DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link);
                if (r != DragDropEffects.None) { Files.Remove(f); Update(); }
            };
            b.Click += () => Pc.Open(f);
            b.RightClick = () => GlassMenu.Open([new("Open", () => Pc.Open(f), "right"), new("Show in File Explorer", () => Pc.Open("explorer.exe", $"/select,\"{f}\""), "folder"), MenuEntry.Line,
                new("Remove from shelf", () => { Files.Remove(f); Update(); }, "xmark"), new("Clear shelf", () => { Files.Clear(); Update(); }, "\uE74D")], Native.Cursor);
            _row.Children.Add(b);
        }
        static async void Load(Image i, string f) { try { i.Source = await Apps.Icon(f, 96); } catch { } }
    }
}

public sealed class StatsPage : IslandPage
{
    public override string Id => "stats"; public override string Glyph => "chart"; public override string Label => "System";
    public override double PageHeight => 142;
    readonly Ring _c = new(62, 8, Theme.Blue), _r = new(62, 8, Theme.Green);
    readonly TextBlock _cpu = Ui.Digits("", 13.5, FontWeights.SemiBold), _ram = Ui.Digits("", 13.5, FontWeights.SemiBold), _ramGb = Ui.Digits("", 11.5, null, "FgDim"), _down = Ui.Digits("", 13, FontWeights.SemiBold), _up = Ui.Digits("", 13, FontWeights.SemiBold);
    public StatsPage()
    {
        for (int i = 0; i < 3; i++) ColumnDefinitions.Add(new() { Width = i == 2 ? new GridLength(1.05, GridUnitType.Star) : new GridLength(1, GridUnitType.Star) });
        Children.Add(Gauge(_c, _cpu, Ui.Text("CPU", 11.5, null, "FgDim")).At(0, 0)); Children.Add(Gauge(_r, _ram, _ramGb).At(0, 1));
        var net = Ui.Col(9, Ui.Row(7, Ui.Icon("down", 11, Theme.Teal), _down), Ui.Row(7, Ui.Icon("up", 11, Theme.Pink), _up), Ui.Text("Network", 11.5, null, "FgDim"));
        net.VerticalAlignment = VerticalAlignment.Center; Children.Add(net.At(0, 2));
        static StackPanel Gauge(Ring r, TextBlock v, TextBlock n) { v.Center(); n.HorizontalAlignment = HorizontalAlignment.Center; var s = Ui.Col(5, new Grid { Children = { r, v } }, n); s.HorizontalAlignment = HorizontalAlignment.Left; s.VerticalAlignment = VerticalAlignment.Center; return s; }
    }
    int _n;
    public override void Update() { _n = 0; Tick(); }
    public override async void Tick()
    {
        if (_n++ % 2 != 0) return;
        await Task.Run(Stats.Sample);
        _cpu.Text = $"{Stats.Cpu * 100:0}%"; _ram.Text = $"{Stats.Ram * 100:0}%"; _ramGb.Text = $"{Stats.RamUsedGb:0.0} GB"; _c.Value = Stats.Cpu; _r.Value = Stats.Ram; _down.Text = Stats.Speed(Stats.Down); _up.Text = Stats.Speed(Stats.Up);
    }
}
