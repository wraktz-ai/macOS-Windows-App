using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LiquidShell;

public enum Side { Top, Bottom, Left, Right }
public enum GlassStyle { Liquid, Frosted, Solid }
public enum TaskbarMode { Hidden, Transparent, Normal }
public enum Look { Auto, Dark, Light }
public enum IconStyle { Auto, Light, Dark, Clear, Tinted, Original }
public enum BarStyle { Clear, Glass, Solid }

public sealed class PinnedApp
{
    public string Name { get; set; } = "";
    public string Launch { get; set; } = "";   // .lnk, .exe or shell:AppsFolder\<id>
    public string Key { get; set; } = "";      // exe file name or app id, used to match running windows
    public string Icon { get; set; } = "";     // file the icon is read from
    public string Custom { get; set; } = "";   // picture chosen by the user
}

public sealed class Settings
{
    // Island
    public bool IslandEnabled { get; set; } = true;
    public Side IslandSide { get; set; } = Side.Top;
    public double IslandOffset { get; set; } = 50;
    public double IslandScale { get; set; } = 1;
    public bool IslandNotch { get; set; }
    public GlassStyle IslandGlass { get; set; } = GlassStyle.Liquid;
    public bool IslandHoverExpand { get; set; }
    public bool IslandHideWhenIdle { get; set; }
    public bool IslandInFullscreen { get; set; }
    public bool IslandTrackPopup { get; set; } = true;
    public bool IslandVolumeHud { get; set; } = true;
    public bool IslandArtColors { get; set; } = true;
    public bool IslandGlow { get; set; } = true;
    public bool IslandDevices { get; set; } = true;
    public bool IslandMessages { get; set; } = true;
    public bool IslandUnlock { get; set; } = true;
    public string IslandIdle { get; set; } = "time";      // time, date, stats, none
    public double IslandWidth { get; set; } = 1;
    public double IslandHeight { get; set; }
    public string IslandDisplay { get; set; } = "";
    public List<string> IslandPages { get; set; } = ["media", "call", "timer", "shelf", "stats"];
    public bool OtherPlayers { get; set; } = true;

    // Glass
    public GlassStyle Glass { get; set; } = GlassStyle.Liquid;
    public double Refraction { get; set; } = 0.6;
    public double Blur { get; set; } = 5;
    public double Chroma { get; set; } = 0.35;
    public double Saturation { get; set; } = 1.35;
    public double Tint { get; set; } = 0.26;
    public double Shine { get; set; } = 1;
    public bool PointerLight { get; set; } = true;
    public int GlassFps { get; set; } = 60;
    public bool ShowInCaptures { get; set; }
    public Look Theme { get; set; } = Look.Auto;
    public string Accent { get; set; } = "#0A84FF";
    public string Font { get; set; } = "";

    // Motion
    public double MotionSpeed { get; set; } = 1;
    public double MotionBounce { get; set; } = 0.5;
    public bool ReduceMotion { get; set; }
    /// <summary>How much moving widgets smear while they travel. 0 turns it off.</summary>
    public double MotionBlur { get; set; } = 0.5;
    /// <summary>Blur other programs' windows too while they move.</summary>
    public bool WindowBlur { get; set; } = true;

    // Dock
    public bool DockEnabled { get; set; } = true;
    public double DockSize { get; set; } = 50;
    public double DockMagnify { get; set; } = 1.55;
    public bool DockAutoHide { get; set; }
    public Side DockSide { get; set; } = Side.Bottom;
    public IconStyle DockIcons { get; set; } = IconStyle.Auto;
    public double DockSpacing { get; set; } = 6;
    public bool DockDots { get; set; } = true;
    public bool DockBadges { get; set; } = true;
    public bool DockPreviews { get; set; } = true;
    public GlassStyle? DockGlass { get; set; }
    public bool DockShowRunning { get; set; } = true;
    public List<PinnedApp>? DockPins { get; set; }

    // Menu bar and taskbar
    public bool MenuBarEnabled { get; set; } = true;
    public bool MenuBarEverywhere { get; set; } = true;
    public BarStyle MenuBarStyle { get; set; } = BarStyle.Clear;
    public string MenuLogo { get; set; } = "spark";       // a built-in symbol, or a picture file
    public List<string> MenuItems { get; set; } = ["battery", "network", "volume", "search", "control"];
    public bool ClockDate { get; set; } = true;
    public bool ClockWeekday { get; set; } = true;
    public bool Clock24h { get; set; }
    public bool ClockSeconds { get; set; }
    public TaskbarMode Taskbar { get; set; } = TaskbarMode.Hidden;
    public double TaskbarOpacity { get; set; } = 0.6;
    public string Display { get; set; } = "";

    // Control Center
    public static readonly string[] DefaultControls = ["connectivity", "media", "island", "brightness", "volume", "call", "mic", "timer", "capture", "calculator", "apps", "lock", "taskbar", "sleep"];
    public static readonly string[] DefaultToday = ["date", "clock", "calendar", "rings", "media"];
    public List<string> Controls { get; set; } = [.. DefaultControls];
    public List<string> Today { get; set; } = [.. DefaultToday];

    // Widget data (edit in settings.json; the widgets read these when they are placed)
    public List<string> WorldClocks { get; set; } = ["Tokyo|Tokyo Standard Time", "London|GMT Standard Time", "New York|Eastern Standard Time"];  // "Label|Windows time zone id"
    public string CountdownName { get; set; } = "New Year";
    public string CountdownDate { get; set; } = "2027-01-01 00:00";
    public List<string> Todo { get; set; } = [];
    public double? Latitude { get; set; }    // for Weather, e.g. 51.5
    public double? Longitude { get; set; }   // for Weather, e.g. -0.12

    // General
    public bool Hotkeys { get; set; } = true;
    public bool SpotlightAltSpace { get; set; } = true;

    // Discord (optional link to the user's own Discord application)
    public string DiscordClientId { get; set; } = "";
    public string DiscordSecret { get; set; } = "";   // DPAPI protected
    public string DiscordToken { get; set; } = "";    // DPAPI protected
    public string DiscordRefresh { get; set; } = "";  // DPAPI protected

    // ---------------------------------------------------------------- storage
    public static Settings Current { get; private set; } = new();
    public static event Action? Changed;
    public static string Folder { get; private set; } = "";
    static string FilePath => Path.Combine(Folder, "settings.json");
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
    static DispatcherTimer? _save; static bool _queued;

    public static void Load()
    {
        Folder = PickFolder();
        try { if (File.Exists(FilePath)) Current = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath), Json) ?? new(); }
        catch (Exception e)
        {
            Log.Write("Settings unreadable, using defaults: " + e.Message);
            try { File.Copy(FilePath, FilePath + ".bad", true); } catch { }
        }
    }

    // Portable: settings live next to the exe, or in AppData when that folder is read-only.
    static string PickFolder()
    {
        var env = Environment.GetEnvironmentVariable("LIQUIDSHELL_DATA");
        foreach (var dir in new[] { env, Path.Combine(AppContext.BaseDirectory, "data"),
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LiquidShell") })
        {
            if (string.IsNullOrEmpty(dir)) continue;
            try
            {
                Directory.CreateDirectory(dir);
                var probe = Path.Combine(dir, ".write"); File.WriteAllText(probe, ""); File.Delete(probe);
                return dir;
            }
            catch { }
        }
        return Path.GetTempPath();
    }

    /// <summary>Apply an edit everywhere now, and write it to disk shortly after.</summary>
    public static void Commit()
    {
        // Dragging a slider commits far faster than the screen refreshes; apply once per frame at most.
        if (!_queued)
        {
            _queued = true;
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { _queued = false; Changed?.Invoke(); });
        }
        if (_save == null)
        {
            _save = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            _save.Tick += (_, _) => { _save.Stop(); SaveNow(); };
        }
        _save.Stop(); _save.Start();
    }

    /// <summary>Save the look to a file, without anything private.</summary>
    public static void Export(string file)
    {
        var copy = JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(Current, Json), Json)!;
        copy.DiscordClientId = copy.DiscordSecret = copy.DiscordToken = copy.DiscordRefresh = ""; copy.DockPins = null;
        File.WriteAllText(file, JsonSerializer.Serialize(copy, Json));
    }
    public static void Import(string file)
    {
        var s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(file), Json) ?? throw new InvalidDataException();
        Keep(s); Current = s; Commit();
    }
    static void Keep(Settings s)
    {
        var o = Current; s.DockPins = o.DockPins; s.DiscordClientId = o.DiscordClientId; s.DiscordSecret = o.DiscordSecret; s.DiscordToken = o.DiscordToken; s.DiscordRefresh = o.DiscordRefresh;
        s.Display = o.Display; s.IslandDisplay = o.IslandDisplay;
    }

    public static void Reset()
    {
        var s = new Settings(); Keep(s); Current = s; Commit();
    }

    public static void SaveNow()
    {
        try
        {
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(Current, Json));
            File.Move(tmp, FilePath, true);
        }
        catch (Exception e) { Log.Write("Could not save settings: " + e.Message); }
    }

    public static string Protect(string s) => s == "" ? "" :
        Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(s), null, DataProtectionScope.CurrentUser));
    public static string Unprotect(string s)
    {
        if (s == "") return "";
        try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(s), null, DataProtectionScope.CurrentUser)); }
        catch { return ""; }
    }
}

public static class Log
{
    static readonly object Gate = new();
    public static void Write(string s)
    {
        try
        {
            lock (Gate)
            {
                var f = Path.Combine(Settings.Folder == "" ? Path.GetTempPath() : Settings.Folder, "log.txt");
                if (File.Exists(f) && new FileInfo(f).Length > 512 * 1024) File.Delete(f);
                File.AppendAllText(f, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {s}\r\n");
            }
        }
        catch { }
    }
}
