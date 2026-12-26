using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;

namespace LiquidShell;

public sealed record AppWindow(IntPtr Handle, string Title, string Key, string Path);
public sealed record StartApp(string Name, string Launch);

/// <summary>Open windows, installed apps and their icons.</summary>
public static class Apps
{
    static readonly uint Self = (uint)Environment.ProcessId;

    public static List<AppWindow> Windows()
    {
        var list = new List<AppWindow>();
        var shell = Native.FindWindow("Progman", null);
        Native.EnumWindows((h, _) =>
        {
            if (h == shell || !Native.IsWindowVisible(h)) return true;
            int ex = Native.GetWindowLong(h, Native.GWL_EXSTYLE);
            if ((ex & Native.WS_EX_TOOLWINDOW) != 0) return true;
            if (Native.GetWindow(h, 4) != IntPtr.Zero && (ex & Native.WS_EX_APPWINDOW) == 0) return true;
            if (Native.DwmGetWindowAttribute(h, 14, out int cloaked, 4) == 0 && cloaked != 0) return true;
            var title = Native.Title(h);
            if (title == "") return true;
            Native.GetWindowThreadProcessId(h, out uint pid);
            if (pid == Self) return true;
            var (key, path) = Identify(h, pid);
            if (key != "") list.Add(new AppWindow(h, title, key, path));
            return true;
        }, IntPtr.Zero);
        return list;
    }

    static readonly Dictionary<uint, (long Born, string Path)> Paths = [];
    static readonly object PathLock = new();
    static (string, string) Identify(IntPtr h, uint pid)
    {
        long born = Native.ProcessStart(pid);
        (long Born, string Path) c;
        lock (PathLock) if (!Paths.TryGetValue(pid, out c) || c.Born != born) { if (Paths.Count > 400) Paths.Clear(); Paths[pid] = c = (born, Native.ProcessPath(pid)); }
        var exe = System.IO.Path.GetFileName(c.Path);
        // Store apps share one host process, so they are told apart by app id.
        if (exe.Equals("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase))
        {
            var id = Native.WindowAumid(h);
            return id == "" ? ("", "") : (id, "shell:AppsFolder\\" + id);
        }
        return (exe, c.Path);
    }

    public static string FriendlyName(AppWindow w)
    {
        if (w.Path.StartsWith("shell:")) return w.Title;
        if (w.Key.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase)) return "File Explorer";
        if (Names.TryGetValue(w.Path, out var n)) return n;
        string r;
        try { r = System.Diagnostics.FileVersionInfo.GetVersionInfo(w.Path).FileDescription ?? ""; } catch { r = ""; }
        if (string.IsNullOrWhiteSpace(r) || r.Length > 40) r = System.IO.Path.GetFileNameWithoutExtension(w.Path);
        return Names[w.Path] = r.Trim();
    }
    static readonly Dictionary<string, string> Names = [];

    public static void Focus(IntPtr h)
    {
        if (Native.IsIconic(h)) Native.ShowWindowAsync(h, 9);
        Native.SetForegroundWindow(h);
    }

    // ---------------------------------------------------------------- pins
    public static List<PinnedApp> ImportTaskbarPins()
    {
        var pins = new List<PinnedApp> { new() { Name = "File Explorer", Launch = "explorer.exe", Key = "explorer.exe", Icon = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe") } };
        var dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");
        if (Directory.Exists(dir))
            foreach (var f in Directory.GetFiles(dir, "*.lnk"))
                if (FromFile(f) is { } p && pins.All(x => !x.Key.Equals(p.Key, StringComparison.OrdinalIgnoreCase))) pins.Add(p);
        return pins;
    }

    public static PinnedApp? FromFile(string file)
    {
        var name = System.IO.Path.GetFileNameWithoutExtension(file);
        if (!file.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
            return new PinnedApp { Name = name, Launch = file, Key = System.IO.Path.GetFileName(file), Icon = file };
        try
        {
            dynamic sh = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
            dynamic l = sh.CreateShortcut(file);
            string target = l.TargetPath, args = l.Arguments;
            if (string.IsNullOrEmpty(target)) return null;
            // Updater stubs such as Discord's launch a different exe than the one they point at.
            var m = System.Text.RegularExpressions.Regex.Match(args ?? "", @"--processStart\s+""?([^""\s]+\.exe)");
            return new PinnedApp { Name = name, Launch = file, Key = m.Success ? m.Groups[1].Value : System.IO.Path.GetFileName(target), Icon = m.Success ? file : target };
        }
        catch (Exception e) { Log.Write($"Shortcut {name}: {e.Message}"); return null; }
    }

    // ---------------------------------------------------------------- installed apps
    public static Task<List<StartApp>> Installed() => OnSta(() =>
    {
        var l = new List<StartApp>();
        dynamic sh = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
        foreach (dynamic i in sh.NameSpace("shell:AppsFolder").Items())
        {
            string n = i.Name, p = i.Path;
            if (n.StartsWith("Uninstall", StringComparison.OrdinalIgnoreCase) || p.StartsWith("http", StringComparison.OrdinalIgnoreCase)) continue;
            l.Add(new StartApp(n, "shell:AppsFolder\\" + p));
        }
        return l.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    });

    // ---------------------------------------------------------------- icons
    static readonly ConcurrentDictionary<string, Task<ImageSource?>> Icons = new(StringComparer.OrdinalIgnoreCase);
    public static Task<ImageSource?> Icon(string path, int size = 128) => Icons.GetOrAdd(path + "|" + size, _ => OnSta(() => LoadIcon(path, size)));

    static ImageSource? LoadIcon(string path, int size)
    {
        var iid = typeof(Native.IShellItemImageFactory).GUID;
        if (Native.SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out var f) != 0 || f == null) return null;
        try
        {
            if (f.GetImage(new Native.SIZE { cx = size, cy = size }, 4 | 1, out var hbm) != 0) return null;
            try
            {
                var bi = new Native.BITMAPINFO { size = 40 };
                var dc = Native.CreateCompatibleDC(IntPtr.Zero);
                try
                {
                    GetDIBits(dc, hbm, 0, 0, null, ref bi, 0);
                    int w = bi.width, h = Math.Abs(bi.height);
                    if (w <= 0 || h <= 0) return null;
                    bi = new Native.BITMAPINFO { size = 40, width = w, height = -h, planes = 1, bits = 32 };
                    var px = new int[w * h];
                    GetDIBits(dc, hbm, 0, (uint)h, px, ref bi, 0);
                    bool alpha = px.Any(p => (p >> 24 & 255) != 0);
                    var b = BitmapSource.Create(w, h, 96, 96, alpha ? PixelFormats.Pbgra32 : PixelFormats.Bgr32, null, px, w * 4);
                    b.Freeze(); return b;
                }
                finally { Native.DeleteDC(dc); }
            }
            finally { Native.DeleteObject(hbm); }
        }
        finally { Marshal.ReleaseComObject(f); }
    }
    [DllImport("gdi32.dll")] static extern int GetDIBits(IntPtr dc, IntPtr bmp, uint start, uint lines, int[]? bits, ref Native.BITMAPINFO bi, uint usage);

    static readonly StaWorker Shell = new("Shell");
    static Task<T> OnSta<T>(Func<T> f) => Shell.Run(f);
}
