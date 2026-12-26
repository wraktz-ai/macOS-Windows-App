using System.Security.Cryptography;
using System.Windows.Media.Imaging;
using Windows.Media;
using Windows.Media.Control;
using Windows.Storage.Streams;
using Manager = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using Status = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;

namespace LiquidShell;

/// <summary>
/// Now playing. Spotify wins; other players are used when it has nothing on.
/// Players are read on a worker thread, because one that does not answer would otherwise freeze the whole shell.
/// </summary>
public static class Media
{
    public static string Title { get; private set; } = "";
    public static string Artist { get; private set; } = "";
    public static string App { get; private set; } = "";
    public static ImageSource? Art { get; private set; }
    public static Color Accent { get; private set; } = Theme.Green;
    public static bool Playing { get; private set; }
    public static bool Has => _demo || Title != "";
    public static bool Shuffle { get; private set; }
    public static int Repeat { get; private set; }   // 0 off, 1 track, 2 list
    public static TimeSpan Duration { get; private set; }
    // What the player accepts at the moment. Adverts and web videos refuse some of it.
    public static bool CanSeek { get; private set; }
    public static bool CanNext { get; private set; }
    public static bool CanPrevious { get; private set; }
    public static bool CanShuffle { get; private set; }
    public static bool CanRepeat { get; private set; }
    public static event Action? Changed;
    public static event Action? TrackChanged;

    static TimeSpan _pos, _from; static DateTimeOffset _posAt; static double _rate = 1;
    static Dispatcher _ui = null!;
    static long _pausedAt; static string _told = "";

    public static TimeSpan Position
    {
        get
        {
            var p = Playing ? _pos + (DateTimeOffset.Now - _posAt) * _rate : _pos;
            return p < TimeSpan.Zero ? TimeSpan.Zero : Duration > TimeSpan.Zero && p > Duration ? Duration : p;
        }
    }
    /// <summary>Playing, or paused recently enough to still deserve the island.</summary>
    public static bool Live => _demo || Has && (Playing || Environment.TickCount64 - _pausedAt < 60_000);

    public static async void Start()
    {
        _ui = Dispatcher.CurrentDispatcher;
        bool others = Settings.Current.OtherPlayers;
        Settings.Changed += () => { if (others == Settings.Current.OtherPlayers) return; others = !others; Look(); };
        try
        {
            _m = await Manager.RequestAsync();
            _m.SessionsChanged += (_, _) => Look(scan: true);
            _m.CurrentSessionChanged += (_, _) => Look();
            Look(scan: true);
            // Windows has been seen to stop announcing players after a while, so compare the list now and then.
            _check = new Timer(_ => { try { if (!_m.GetSessions().Select(x => x.SourceAppUserModelId).SequenceEqual(_ids)) Look(scan: true); } catch { } }, null, 7000, 7000);
        }
        catch (Exception e) { Log.Write("Media controls unavailable: " + e.Message); }
    }

    // ---------------------------------------------------------------- one reader at a time, on a worker thread
    static Manager? _m; static Session? _s; static List<Session> _all = [];
    static Timer? _check; static string[] _ids = [];
    static string _id = "", _key = "", _artKey = "", _artHash = "", _bareKey = "";
    static long _blankAt, _bareAt; static string _lastError = "";
    static int _busy; static volatile bool _again, _scan, _full, _props, _cover;

    /// <summary>Something changed, so read it again. Requests that arrive meanwhile are folded into one more round.</summary>
    static void Look(bool scan = false, bool props = false, bool cover = false, bool timeOnly = false)
    {
        if (scan) _scan = true; if (props) _props = true; if (cover) _cover = true; if (!timeOnly) _full = true;
        _again = true;
        if (Interlocked.Exchange(ref _busy, 1) == 0) Task.Run(Work);
    }
    static void Later(int ms) => Task.Delay(ms).ContinueWith(_ => Look(props: true, cover: true));
    static async Task Work()
    {
        while (_again)
        {
            _again = false;
            try { await Round(); }
            catch (TimeoutException) { Later(1500); }                        // the player is busy; ask again shortly
            catch (OperationCanceledException) { }                                      // the app is closing
            catch (Exception e) { if (e.Message != _lastError) Log.Write("Media read: " + (_lastError = e.Message)); _scan = true; Later(2000); }
        }
        Interlocked.Exchange(ref _busy, 0);
        if (_again) Look(timeOnly: true);                                    // asked for in the last instant
    }

    static async Task Round()
    {
        if (_demo) return;
        if (!_full && _s is { } same) { var only = same.GetTimelineProperties(); await _ui.InvokeAsync(() => { Time(only, false); Changed?.Invoke(); }); return; }
        _full = false;
        if (_scan) { _scan = false; Listen(); }

        var s = Choose(); var id = s?.SourceAppUserModelId ?? ""; bool other = id != _id; _s = s; _id = id;
        if (s == null) { _key = _artKey = _artHash = ""; await _ui.InvokeAsync(Clear); return; }

        // What the player is doing shows at once; its title and cover can take longer to arrive.
        var info = s.GetPlaybackInfo(); var time = s.GetTimelineProperties();
        await _ui.InvokeAsync(() => { State(id, info, other); Time(time, false); Changed?.Invoke(); });
        bool read = _props || other || _key == "", cover = _cover || other;
        if (!read) return;
        _props = _cover = false;                                              // from here on, a new request gets its own round
        var p = await s.TryGetMediaPropertiesAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(2));

        string title = p?.Title ?? "", artist = new[] { p?.Artist, p?.AlbumArtist, p?.AlbumTitle }.FirstOrDefault(x => !string.IsNullOrEmpty(x)) ?? "";   // podcasts only name the show
        string key = title + "\n" + artist + "\n" + p?.AlbumTitle; long now = Environment.TickCount64;
        if (title == "" && _key != "" && !other)
        {
            // A player can leave the title empty for a moment between two items. That is not the music stopping.
            if (_blankAt == 0) _blankAt = now;
            if (now - _blankAt < 1500) { Later(300); return; }
        }
        _blankAt = 0; _key = title == "" ? "" : key; if (title == "") artist = "";

        ImageSource? art = null; Color? tone = null; bool redraw = other;
        if (title == "") { redraw = true; _artKey = _artHash = _bareKey = ""; }
        else if (cover || key != _artKey)
        {
            var bytes = p?.Thumbnail == null ? null : await Bytes(p.Thumbnail).WaitAsync(TimeSpan.FromSeconds(2));
            if (bytes is { Length: > 0 })
            {
                _bareKey = ""; _artKey = key; var hash = Convert.ToHexString(MD5.HashData(bytes));
                if (hash != _artHash || other) { _artHash = hash; (art, tone) = Decode(bytes); redraw = true; }
            }
            else
            {
                // No picture yet. Keep the last one for a moment rather than flashing an empty square.
                if (_bareKey != key) { _bareKey = key; _bareAt = now; }
                if (now - _bareAt < 1200) Later(now - _bareAt < 200 ? 250 : 500);
                else { redraw |= _artHash != ""; _artHash = ""; _artKey = key; }
            }
        }
        await _ui.InvokeAsync(() =>
        {
            if (_demo) return;
            Title = title; Artist = artist;
            if (redraw) { Art = art; Accent = tone ?? (IsSpotify(id) ? Theme.Green : Theme.Blue); }
            Time(time, true);
            bool news = Playing && title != "" && key != _told; if (news) _told = key;
            Changed?.Invoke(); if (news) TrackChanged?.Invoke();
        });
    }

    // Listen to every player, so one that starts is noticed even while another is on show.
    static void Listen()
    {
        foreach (var x in _all) { x.PlaybackInfoChanged -= OnPlay; x.MediaPropertiesChanged -= OnProps; x.TimelinePropertiesChanged -= OnTime; }
        _all = _m!.GetSessions().ToList(); _ids = _all.Select(x => x.SourceAppUserModelId).ToArray();
        foreach (var x in _all) { x.PlaybackInfoChanged += OnPlay; x.MediaPropertiesChanged += OnProps; x.TimelinePropertiesChanged += OnTime; }
        _props = _cover = true;
    }
    static void OnPlay(Session x, PlaybackInfoChangedEventArgs e) => Look();
    static void OnProps(Session x, MediaPropertiesChangedEventArgs e) { if (Shown(x)) Look(props: true, cover: true); }
    static void OnTime(Session x, TimelinePropertiesChangedEventArgs e) { if (Shown(x)) Look(timeOnly: true); }
    static bool Shown(Session x) { try { return x.SourceAppUserModelId == _id; } catch { return false; } }

    static Session? Choose()
    {
        var spot = _all.FirstOrDefault(x => IsSpotify(x.SourceAppUserModelId));
        if (!Settings.Current.OtherPlayers || (spot != null && IsPlaying(spot))) return spot;
        // With everything paused, stay with the player that was on show, so its play button resumes it.
        var shown = _all.FirstOrDefault(x => x.SourceAppUserModelId == _id);
        if (shown != null && IsPlaying(shown)) return shown;
        return _all.FirstOrDefault(IsPlaying) ?? shown ?? spot ?? _m!.GetCurrentSession();
    }
    static bool IsSpotify(string id) => id.Contains("spotify", StringComparison.OrdinalIgnoreCase);
    static bool IsPlaying(Session x)
    {
        try { var st = x.GetPlaybackInfo()?.PlaybackStatus; return st == Status.Playing || (st == Status.Changing && Playing && x.SourceAppUserModelId == _id); }
        catch { return false; }
    }

    // ---------------------------------------------------------------- applied on the interface thread
    static void State(string id, GlobalSystemMediaTransportControlsSessionPlaybackInfo? info, bool other)
    {
        bool was = Playing; var c = info?.Controls;
        if (other || info?.PlaybackStatus != Status.Changing) Playing = info?.PlaybackStatus == Status.Playing;     // Changing means the next item is loading
        if (was && !Playing) _pausedAt = Environment.TickCount64;
        Shuffle = info?.IsShuffleActive == true;
        Repeat = info?.AutoRepeatMode switch { MediaPlaybackAutoRepeatMode.Track => 1, MediaPlaybackAutoRepeatMode.List => 2, _ => 0 };
        CanSeek = c?.IsPlaybackPositionEnabled == true; CanNext = c?.IsNextEnabled == true; CanPrevious = c?.IsPreviousEnabled == true; CanShuffle = c?.IsShuffleEnabled == true; CanRepeat = c?.IsRepeatEnabled == true;
        _rate = info?.PlaybackRate is > 0 and var r ? r : 1;
        App = Friendly(id); Audio.MediaProcess = IsSpotify(id) ? "Spotify" : Path.GetFileNameWithoutExtension(id.Split('!')[0]);
    }
    /// <param name="sure">The title was read too. Without it, a length of nothing is more likely the gap between two items.</param>
    static void Time(GlobalSystemMediaTransportControlsSessionTimelineProperties? t, bool sure)
    {
        if (t == null || (!sure && t.EndTime <= t.StartTime && Duration > TimeSpan.Zero)) return;
        _from = t.StartTime; Duration = t.EndTime - t.StartTime; _pos = t.Position - t.StartTime;
        _posAt = t.LastUpdatedTime.Year < 2000 ? DateTimeOffset.Now : t.LastUpdatedTime;
    }
    static void Clear()
    {
        if (_demo || (Title == "" && !Playing && Duration == TimeSpan.Zero)) return;
        Title = Artist = App = ""; Art = null; Playing = Shuffle = CanSeek = CanNext = CanPrevious = CanShuffle = CanRepeat = false; Repeat = 0; Duration = _pos = TimeSpan.Zero;
        Changed?.Invoke();
    }

    static string Friendly(string id)
    {
        if (IsSpotify(id)) return "Spotify";
        var n = Path.GetFileNameWithoutExtension(id.Split('!')[0].Split('_')[0]);
        return n.ToLowerInvariant() switch { "chrome" => "Chrome", "msedge" => "Edge", "firefox" => "Firefox", _ => n.Contains('.') ? n[(n.LastIndexOf('.') + 1)..] : n };
    }

    static async Task<byte[]> Bytes(IRandomAccessStreamReference r)
    {
        using var s = await r.OpenReadAsync(); var ms = new MemoryStream();
        await s.AsStreamForRead().CopyToAsync(ms); return ms.ToArray();
    }
    static (ImageSource?, Color?) Decode(byte[] bytes)
    {
        try
        {
            var b = new BitmapImage(); b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.StreamSource = new MemoryStream(bytes); b.EndInit(); b.Freeze();
            return (b, Vivid(b));
        }
        catch (Exception e) { Log.Write("Album art: " + e.Message); return (null, null); }
    }

    // The most colourful region of the cover, brightened enough to read on glass.
    static Color? Vivid(BitmapSource src)
    {
        var small = new FormatConvertedBitmap(new TransformedBitmap(src, new ScaleTransform(24.0 / src.PixelWidth, 24.0 / src.PixelHeight)), PixelFormats.Bgra32, null, 0);
        int w = small.PixelWidth, h = small.PixelHeight; var px = new byte[w * h * 4]; small.CopyPixels(px, w * 4, 0);
        double r = 0, g = 0, b = 0, sum = 0;
        for (int i = 0; i < px.Length; i += 4)
        {
            double max = Math.Max(px[i], Math.Max(px[i + 1], px[i + 2])), min = Math.Min(px[i], Math.Min(px[i + 1], px[i + 2]));
            double k = max < 40 ? 0 : Math.Pow((max - min) / max, 2) * max;
            b += px[i] * k; g += px[i + 1] * k; r += px[i + 2] * k; sum += k;
        }
        if (sum < 200) return Colors.White;
        r /= sum; g /= sum; b /= sum;
        double up = Math.Max(1, 215 / Math.Max(r, Math.Max(g, b)));
        return Color.FromRgb((byte)Math.Min(255, r * up), (byte)Math.Min(255, g * up), (byte)Math.Min(255, b * up));
    }

    // ---------------------------------------------------------------- controls
    static void Do(Func<Session, Windows.Foundation.IAsyncOperation<bool>> f)
    { if (_s is { } s) Task.Run(async () => { try { await f(s); } catch (Exception e) { Log.Write("Media command: " + e.Message); } }); }
    public static void PlayPause() => Do(s => s.TryTogglePlayPauseAsync());
    public static void Next() => Do(s => s.TrySkipNextAsync());
    public static void Previous() => Do(s => s.TrySkipPreviousAsync());
    public static void ToggleShuffle() { bool to = !Shuffle; Do(s => s.TryChangeShuffleActiveAsync(to)); }
    public static void CycleRepeat() { var to = Repeat switch { 0 => MediaPlaybackAutoRepeatMode.List, 2 => MediaPlaybackAutoRepeatMode.Track, _ => MediaPlaybackAutoRepeatMode.None }; Do(s => s.TryChangeAutoRepeatModeAsync(to)); }
    public static void Seek(double fraction)
    {
        if (!CanSeek) return;
        var t = Duration * Math.Clamp(fraction, 0, 1); long to = (_from + t).Ticks;
        _pos = t; _posAt = DateTimeOffset.Now;
        Do(s => s.TryChangePlaybackPositionAsync(to));
    }

    /// <summary>Sample content for previewing the island without a player running.</summary>
    public static void Demo(string title, string artist)
    {
        Title = title; Artist = artist; App = "Demo"; Playing = CanSeek = CanNext = CanPrevious = CanShuffle = CanRepeat = true; Duration = TimeSpan.FromSeconds(214); _pos = TimeSpan.FromSeconds(73); _posAt = DateTimeOffset.Now;
        var v = new DrawingVisual();
        using (var dc = v.RenderOpen())
        {
            dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(255, 94, 98), Color.FromRgb(120, 70, 255), 50), null, new Rect(0, 0, 200, 200));
            dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(200, 255, 214, 120)), null, new Point(132, 74), 38, 38);
        }
        var b = new RenderTargetBitmap(200, 200, 96, 96, PixelFormats.Pbgra32); b.Render(v); b.Freeze();
        Art = b; Accent = Vivid(b) ?? Theme.Green; _demo = true;
        Changed?.Invoke(); TrackChanged?.Invoke();
    }
    static bool _demo;
}
