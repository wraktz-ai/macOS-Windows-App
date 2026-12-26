using System.Windows.Automation;

namespace LiquidShell;

/// <summary>
/// What the Discord app itself is doing, without linking an account. A call is on exactly as long as Discord's voice
/// engine holds a network socket, muted or not. Discord's own Mute, Deafen and Disconnect buttons are read and pressed
/// through Windows accessibility, the way a screen reader would, so Discord always agrees with the island.
/// Everything here can wait on another program, so call it from a worker thread.
/// </summary>
static class DiscordApp
{
    public enum Key { Mute, Deafen, Leave }
    public enum Result { Missing, Ignored, Done }
    public sealed record State(bool Muted, bool Deafened, bool CanLeave, string Channel, string Server);

    // ---------------------------------------------------------------- is a call on?
    static readonly Dictionary<uint, (long Born, bool Voice)> Kinds = [];
    static volatile string _exe = "";          // the Discord that is in the call; Stable, PTB and Canary can all be open at once

    /// <summary>When the current voice connection was opened, or null when there is none.</summary>
    public static DateTime? VoiceSince()
    {
        long first = long.MaxValue; uint owner = 0;
        lock (Kinds) foreach (var (pid, since) in Native.UdpSockets()) if (since < first && IsVoice(pid)) (first, owner) = (since, pid);
        if (owner == 0) return null;
        _exe = Native.ProcessPath(owner); return DateTime.FromFileTime(first);
    }

    // The voice engine lives in the process that draws Discord's window. Its web helper has sockets too, but those say nothing about calls.
    static bool IsVoice(uint pid)
    {
        long born = Native.ProcessStart(pid);
        if (Kinds.TryGetValue(pid, out var k) && k.Born == born) return k.Voice;
        if (Kinds.Count > 500) Kinds.Clear();
        bool voice = IsDiscord(pid) && Native.CommandLine(pid).Contains("--type=renderer");
        Kinds[pid] = (born, voice); return voice;
    }
    static bool IsDiscord(uint pid) => Path.GetFileName(Native.ProcessPath(pid)).StartsWith("Discord", StringComparison.OrdinalIgnoreCase);

    // ---------------------------------------------------------------- its buttons
    static readonly object Gate = new();
    static AutomationElement? _mute, _deaf, _leave, _place; static long _nextLook; static string _of = "";

    /// <summary>The state of Discord's own switches, or null when its window cannot be read.</summary>
    /// <param name="eager">Look for the call's buttons every time, because a call may just be starting.</param>
    public static State? Read(bool eager)
    {
        lock (Gate)
            return Try(() =>
            {
                if (_of != _exe) _mute = null;
                // The call's own row appears a moment after the call starts, and is rebuilt when the user changes channel.
                // Discord hides the whole panel behind its settings page, so do not search its window more often than needed.
                if ((_mute == null || _leave == null) && (eager || Environment.TickCount64 >= _nextLook)) { _nextLook = Environment.TickCount64 + 2000; Find(); }
                if (_mute == null) return null;
                Nudge();
                var place = _place?.Current.Name ?? ""; int cut = place.LastIndexOf(" / ", StringComparison.Ordinal);
                return new State(On(_mute!), On(_deaf!), _leave is { Current.IsEnabled: true }, cut > 0 ? place[..cut] : place, cut > 0 ? place[(cut + 3)..] : "");
            }, null);
    }

    /// <summary>Presses a button and waits for Discord to act on it.</summary>
    public static Result Press(Key key)
    {
        lock (Gate)
            return Try(() =>
            {
                if (!Connected()) return key == Key.Leave ? Result.Done : Result.Missing;
                if ((_mute == null || _of != _exe || (key == Key.Leave && _leave == null)) && !Find()) return Result.Missing;
                var b = key switch { Key.Mute => _mute, Key.Deafen => _deaf, _ => _leave };
                if (b == null) return Result.Missing;
                if (key == Key.Leave)
                {
                    ((InvokePattern)b.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
                    for (int i = 0; i < 30; i++) { Thread.Sleep(50); if (VoiceSince() == null) return Result.Done; }
                    return Result.Ignored;
                }
                // The press moves Discord's keyboard focus to the button. Someone typing in Discord would press it again with the next space.
                var typing = Typing();
                var s = (TogglePattern)b.GetCurrentPattern(TogglePattern.Pattern); var was = s.Current.ToggleState; s.Toggle();
                // Discord flips the switch about a quarter second later; until then it still reports the old state.
                bool done = false;
                try { for (int i = 0; i < 25 && !(done = s.Current.ToggleState != was); i++) Nudge(); } catch (Exception) { _mute = null; done = true; }
                if (typing != null) Task.Run(() => { try { typing.SetFocus(); } catch (Exception) { } });
                return done ? Result.Done : Result.Ignored;
            }, Result.Missing);
    }

    // The connection is swapped for a new one now and then, so look twice before believing there is none.
    static bool Connected() { if (VoiceSince() != null) return true; Thread.Sleep(400); return VoiceSince() != null; }
    /// <summary>Where the keyboard is in Discord, when Discord is in front. A window that is slow to say must not hold up the press.</summary>
    static AutomationElement? Typing()
    {
        Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out uint pid); if (Native.ProcessPath(pid) != _exe) return null;
        var ask = Task.Run(() => { try { return AutomationElement.FocusedElement; } catch (Exception) { return null; } });
        return ask.Wait(250) ? ask.Result : null;
    }

    // A window that is minimized, covered or in the tray stops reporting changes and would answer with an old state.
    // Asking for something that is already on screen to be scrolled into view does nothing, except make it catch up.
    static void Nudge()
    {
        if (_mute!.TryGetCurrentPattern(ScrollItemPattern.Pattern, out var p)) ((ScrollItemPattern)p).ScrollIntoView();
        Thread.Sleep(50);
    }

    static bool On(AutomationElement e) => ((TogglePattern)e.GetCurrentPattern(TogglePattern.Pattern)).Current.ToggleState == ToggleState.On;

    // Discord redraws parts of its window at any time, which kills the element; look it up again once.
    static T Try<T>(Func<T> f, T failed)
    {
        for (int i = 0; ; i++)
            try { return f(); }
            catch (Exception)                  // whatever went wrong, it only means the buttons are out of reach for now
            {
                _mute = _deaf = _leave = _place = null;
                if (i == 1) return failed;
            }
    }

    // Found by where the buttons are rather than what they are called, because their names change with Discord's language:
    // the bottom left panel holds two switches, mute then deafen, and during a call the row with the channel's link ends with Disconnect.
    static bool Find()
    {
        _mute = _deaf = _leave = _place = null; _of = _exe;
        var buttons = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button);
        var cache = new CacheRequest(); foreach (var p in new[] { AutomationElement.ClassNameProperty, AutomationElement.NameProperty, AutomationElement.IsTogglePatternAvailableProperty }) cache.Add(p);
        foreach (var h in Windows())
        {
            List<AutomationElement> All(AutomationElement from) { using (cache.Activate()) return from.FindAll(TreeScope.Descendants, buttons).Cast<AutomationElement>().ToList(); }
            foreach (var b in All(AutomationElement.FromHandle(h)).Where(Switch))
            {
                var panel = b; for (int up = 0; up < 6 && panel != null && !Class(panel).StartsWith("panels"); up++) panel = TreeWalker.RawViewWalker.GetParent(panel);
                if (panel == null || !Class(panel).StartsWith("panels")) continue;
                // Others, such as Share Your Screen, can come first, so take the last two and insist that they are a matching pair.
                var row = All(panel); var pair = row.Where(Switch).TakeLast(2).ToList();
                if (pair.Count < 2 || First(pair[0]) != First(pair[1])) continue;        // only the first class stays the same: a switch that is on gets a glow
                _mute = pair[0]; _deaf = pair[1];
                var kind = First(_mute);
                foreach (AutomationElement link in panel.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Hyperlink)))
                {
                    var line = link;
                    for (int up = 0; up < 5 && _leave == null; up++)
                    {
                        line = TreeWalker.RawViewWalker.GetParent(line); if (line == null || Class(line).StartsWith("panels")) break;
                        var here = All(line).Where(x => First(x) == kind && !Switch(x)).ToList();
                        _leave = here.FirstOrDefault(x => x.Cached.Name == "Disconnect") ?? here.LastOrDefault();
                    }
                    if (_leave != null) { _place = link; break; }
                }
                // A call without a link to its channel: hanging up is still the last plain button of that kind above the switches.
                _leave ??= row.TakeWhile(x => x != _mute).LastOrDefault(x => First(x) == kind && !Switch(x));
                return true;
            }
        }
        return false;
        static bool Switch(AutomationElement e) => e.GetCachedPropertyValue(AutomationElement.IsTogglePatternAvailableProperty) is true;
        static string First(AutomationElement e) => e.Cached.ClassName.Split(' ')[0];
        static string Class(AutomationElement e) => e.Current.ClassName;
    }

    static List<IntPtr> Windows()
    {
        var list = new List<IntPtr>();
        Native.EnumWindows((h, _) =>
        {
            if (Native.Class(h) != "Chrome_WidgetWin_1" || Native.Title(h) == "") return true;
            Native.GetWindowThreadProcessId(h, out uint pid);
            if (IsDiscord(pid) && (_exe == "" || Native.ProcessPath(pid) == _exe)) list.Add(h);
            return true;
        }, IntPtr.Zero);
        return list;
    }
}
