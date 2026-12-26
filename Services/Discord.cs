using System.IO.Pipes;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace LiquidShell;

public sealed class CallUser { public string Id = "", Name = "", Avatar = ""; public bool Speaking, Muted, Deaf; }

/// <summary>
/// Calls work with no setup, by watching Discord's voice connection and pressing its own buttons (see DiscordApp).
/// Linking the user's own Discord application adds who is in the call and who is talking.
/// </summary>
public static class Discord
{
    public static bool InCall { get; private set; }
    public static DateTime Since { get; private set; }
    public static string Channel { get; private set; } = "";
    public static string Server { get; private set; } = "";
    public static List<CallUser> Users { get; private set; } = [];
    public static bool Linked { get; private set; }
    public static string LinkStatus { get; private set; } = "Not linked";
    public static bool Muted => _mute || _deaf;       // nobody hears a deafened user either
    public static bool Deafened => _deaf;
    /// <summary>False while Discord's switches cannot be read, so their state shown here is a guess.</summary>
    public static bool InSync => InCall && (Linked || _demo || _reach);
    public static bool CanLeave => InCall && (Linked || _demo || _canLeave || !_reach);
    /// <summary>The microphone Discord uses is off in Windows itself, so nobody hears the user whatever Discord shows.</summary>
    public static bool MicOff => InCall && Audio.CallMicMuted;
    public static bool Silent => Muted || MicOff;
    public static bool Speaking => Linked ? Users.Any(u => u.Speaking) : Audio.CallPeak > 0.02;
    public static event Action? Changed;
    public static event Action<string, string>? Message;   // title, body

    static bool _mute, _deaf, _demo, _reach, _canLeave;
    static Dispatcher _ui = null!;
    static int _misses;

    public static void Start()
    {
        _ui = Dispatcher.CurrentDispatcher;
        Audio.MicChanged += () => { if (InCall) Changed?.Invoke(); };
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(800) };
        t.Tick += (_, _) => Poll();
        t.Start(); Poll();
        if (Settings.Current.DiscordClientId != "") Link(false);
    }

    // ---------------------------------------------------------------- detection without linking
    static bool _polling;
    static async void Poll()
    {
        if (_polling || _demo || Linked) return;         // a linked account announces its own calls
        _polling = true;
        DateTime? since; DiscordApp.State? own = null; long asked = Environment.TickCount64;
        bool on = InCall;
        try { (since, own) = await Task.Run(() => { var t = DiscordApp.VoiceSince(); return (t, t != null || on ? DiscordApp.Read(!on) : null); }); }
        catch (Exception e) { Log.Write("Call detection: " + e.Message); return; }
        finally { _polling = false; }
        if (_demo || Linked) return;
        if (since <= _hungUp && DateTime.Now - _hungUp < TimeSpan.FromSeconds(5)) since = null;      // the old connection, still closing
        // Discord opens a connection for a moment to compare servers, so a new one has to last a second to count as a call.
        // During a call it also swaps the connection for a fresh one now and then, which must not look like hanging up.
        if (!InCall && since is { } t0 && DateTime.Now - t0 < TimeSpan.FromSeconds(1)) since = null;
        // Discord's own panel knows best: while it shows no call, the connection is a speed test. Give in after a few looks, in case the panel has changed.
        if (!InCall && since != null && own is { CanLeave: false } && ++_doubts < 8) return;
        _doubts = 0;
        if (since == null)
        {
            // If Discord still shows the call it is reconnecting; if it does not, the user hung up.
            if (InCall && ++_misses >= (own == null ? 3 : own.CanLeave ? 12 : 1)) End();
            return;
        }
        _misses = 0;
        bool fresh = !InCall, moved = false;
        if (fresh) { InCall = true; Since = since.Value; Channel = Server = ""; Users = []; }
        // Just after a press the old state can still be on its way, so trust the press for a moment.
        if (own == null) moved = Take(ref _reach, false) | Take(ref _canLeave, false);
        else if (asked >= _pressed)
        {
            bool elsewhere = Channel != "" && own.Channel != "" && (own.Channel, own.Server) != (Channel, Server);
            if (elsewhere) Since = DateTime.Now;                                 // another channel is another call
            moved = Take(ref _reach, true) | Take(ref _canLeave, own.CanLeave) | Take(ref _mute, own.Muted) | Take(ref _deaf, own.Deafened) | elsewhere;
            if (own.Channel != "" && own.Channel != Channel) moved = true;
            if (own.Channel != "") (Channel, Server) = (own.Channel, own.Server);
        }
        if (fresh || moved) Changed?.Invoke();
        static bool Take(ref bool field, bool v) { if (field == v) return false; field = v; return true; }
    }
    static long _pressed; static DateTime _hungUp; static int _doubts;

    // Linked, Discord only reports changes to mute and deafen, so what is known about them has to outlive the call.
    static void End() { InCall = _reach = _canLeave = false; if (!Linked) _mute = _deaf = false; Channel = Server = ""; Users = []; Changed?.Invoke(); }

    // ---------------------------------------------------------------- actions
    // Discord's own buttons come first even with a linked account: what an app sets through the link is undone when that app closes.
    public static void ToggleMute()
    {
        bool to = !Muted;
        Press(DiscordApp.Key.Mute, () => { _mute = to; if (!to) _deaf = false; }, new JsonObject { ["mute"] = to });       // as in Discord, unmuting also undeafens
    }
    public static void ToggleDeafen()
    {
        bool to = !_deaf;
        Press(DiscordApp.Key.Deafen, () => { _deaf = to; if (to) _mute = true; }, new JsonObject { ["deaf"] = to });
    }
    public static void Leave()
    {
        if (Linked) Send("SELECT_VOICE_CHANNEL", new JsonObject { ["channel_id"] = null });
        else Press(DiscordApp.Key.Leave, () => { }, []);
    }
    static bool _leaving;
    static async void Press(DiscordApp.Key key, Action show, JsonObject viaLink)
    {
        bool leave = key == DiscordApp.Key.Leave;
        if (!InCall || (leave && _leaving)) return;                     // the Windows microphone is never touched from here
        if (_demo) { show(); Changed?.Invoke(); return; }
        var before = (_mute, _deaf); _leaving |= leave; _pressed = long.MaxValue; show(); Changed?.Invoke();
        var press = Attempt();
        // Showing the change at once feels right, but never claim for long what Discord has not confirmed.
        if (!leave && await Task.WhenAny(press, Task.Delay(1400)) != press) { (_mute, _deaf) = before; Changed?.Invoke(); }
        var got = await press;
        if (got == DiscordApp.Result.Missing && InCall)
            if (Linked) { Send("SET_VOICE_SETTINGS", viaLink); got = DiscordApp.Result.Done; }
            else
            {
                // Discord says nothing about its buttons until its window has been on screen, so bring it up and press the button then.
                Open();
                for (int i = 0; i < 10 && got == DiscordApp.Result.Missing; i++) { await Task.Delay(300); got = await Attempt(); }
            }
        _pressed = Environment.TickCount64; if (leave) _leaving = false;
        if (!InCall) return;                                            // it ended in the meantime
        if (got != DiscordApp.Result.Done)
        {
            Log.Write($"Discord's {key} button: {got}"); (_mute, _deaf) = before; Changed?.Invoke();
            if (got == DiscordApp.Result.Ignored) Open();
        }
        else if (leave) { _hungUp = DateTime.Now; End(); }
        Poll();
        async Task<DiscordApp.Result> Attempt()
        {
            try { return await Task.Run(() => DiscordApp.Press(key)); }
            catch (Exception e) { Log.Write("Discord button: " + e.Message); return DiscordApp.Result.Missing; }
        }
    }
    public static void Open()
    {
        if (_demo) return;
        var w = Apps.Windows().FirstOrDefault(x => x.Key.StartsWith("discord", StringComparison.OrdinalIgnoreCase));
        if (w != null) Apps.Focus(w.Handle);
        else try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("discord://") { UseShellExecute = true }); } catch { }
    }

    // ---------------------------------------------------------------- linked mode (Discord's local RPC)
    static NamedPipeClientStream? _pipe;
    static CancellationTokenSource? _cts;
    static readonly SemaphoreSlim WriteLock = new(1);
    static string _channelId = "";
    static readonly HttpClient Http = new();

    public static void Unlink()
    {
        _cts?.Cancel(); _cts = null;
        var s = Settings.Current; s.DiscordToken = s.DiscordRefresh = ""; Settings.Commit();
        // A call that is on stays on, with its time; the next look at Discord fills in the channel.
        Linked = false; _channelId = Channel = Server = ""; Users = []; Status("Not linked");
    }

    /// <param name="interactive">True when the user pressed Link, so Discord may show its approval prompt.</param>
    public static void Link(bool interactive)
    {
        _cts?.Cancel();
        var c = _cts = new CancellationTokenSource();
        _ = Task.Run(() => Run(interactive, c.Token));
    }

    static void Status(string s) => _ui.BeginInvoke(() => { LinkStatus = s; Changed?.Invoke(); });

    static async Task Run(bool interactive, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try { await Session(interactive, ct); }
            catch (OperationCanceledException) { return; }
            catch (UnauthorizedAccessException e) { Status(e.Message); return; }   // needs the user; do not retry
            catch (TimeoutException) { Status("Waiting for Discord to open"); }
            catch (Exception e) { Log.Write("Discord link: " + e.Message); Status("Reconnecting"); }
            finally
            {
                _pipe?.Dispose(); _pipe = null;
                if (!ct.IsCancellationRequested) _ = _ui.BeginInvoke(() => { bool had = _channelId != ""; Linked = false; _channelId = ""; if (had) End(); });
            }
            interactive = false;
            try { await Task.Delay(8000, ct); } catch { return; }
        }
    }

    static async Task Session(bool interactive, CancellationToken ct)
    {
        var s = Settings.Current;
        string id = s.DiscordClientId, token = Settings.Unprotect(s.DiscordToken);
        NamedPipeClientStream? pipe = null;
        // The first pipe is normally Discord's. Tests point this somewhere else so they never talk to the real app.
        int.TryParse(Environment.GetEnvironmentVariable("LIQUIDSHELL_DISCORD_PIPE"), out int first);
        for (int i = first; i < 10 && pipe == null; i++)
        {
            var p = new NamedPipeClientStream(".", $"discord-ipc-{i}", PipeDirection.InOut, PipeOptions.Asynchronous);
            try { await p.ConnectAsync(150, ct); pipe = p; } catch (Exception e) when (e is TimeoutException or IOException) { p.Dispose(); }
        }
        _pipe = pipe ?? throw new TimeoutException();
        await Write(0, new JsonObject { ["v"] = 1, ["client_id"] = id }, ct);
        await Expect("READY", ct);

        bool ok = token != "" && await Authenticate(token, ct);
        if (!ok && s.DiscordRefresh != "") ok = await Exchange(new() { ["grant_type"] = "refresh_token", ["refresh_token"] = Settings.Unprotect(s.DiscordRefresh) }, ct) is { } t && await Authenticate(t, ct);
        if (!ok)
        {
            if (!interactive) throw new UnauthorizedAccessException("Press Link to connect");
            Status("Approve the request in Discord");
            await Cmd("AUTHORIZE", new JsonObject { ["client_id"] = id, ["scopes"] = new JsonArray("rpc", "rpc.voice.read", "rpc.voice.write", "rpc.notifications.read", "identify") }, null, ct);
            var r = await Expect("AUTHORIZE", ct);
            var code = r["data"]?["code"]?.GetValue<string>() ?? throw new UnauthorizedAccessException("Discord declined: " + (r["data"]?["message"]?.ToString() ?? "no code"));
            var fresh = await Exchange(new() { ["grant_type"] = "authorization_code", ["code"] = code, ["redirect_uri"] = "http://localhost" }, ct)
                ?? throw new UnauthorizedAccessException("Client ID or secret was rejected");
            if (!await Authenticate(fresh, ct)) throw new UnauthorizedAccessException("Discord rejected the sign-in");
        }

        _ = _ui.BeginInvoke(() => Linked = true); Status("Linked");
        // Read while sending: if both ends wrote first, each could wait forever for the other to read.
        var hello = Task.Run(async () =>
        {
            foreach (var e in new[] { "VOICE_CHANNEL_SELECT", "VOICE_SETTINGS_UPDATE", "NOTIFICATION_CREATE" }) await Cmd("SUBSCRIBE", [], e, ct);
            await Cmd("GET_VOICE_SETTINGS", [], null, ct);
            await Cmd("GET_SELECTED_VOICE_CHANNEL", [], null, ct);
        }, ct);
        _ = hello.ContinueWith(t => Log.Write("Discord setup: " + t.Exception!.InnerException!.Message), TaskContinuationOptions.OnlyOnFaulted);
        while (true)
        {
            var m = await Read(ct);
            await _ui.InvokeAsync(() => Handle(m));
        }
    }

    static async Task<bool> Authenticate(string token, CancellationToken ct)
    {
        await Cmd("AUTHENTICATE", new JsonObject { ["access_token"] = token }, null, ct);
        return (await Expect("AUTHENTICATE", ct))["evt"]?.ToString() != "ERROR";
    }

    static async Task<string?> Exchange(Dictionary<string, string> form, CancellationToken ct)
    {
        form["client_id"] = Settings.Current.DiscordClientId; form["client_secret"] = Settings.Unprotect(Settings.Current.DiscordSecret);
        using var r = await Http.PostAsync("https://discord.com/api/oauth2/token", new FormUrlEncodedContent(form), ct);
        if (!r.IsSuccessStatusCode) { Log.Write($"Discord token exchange: {(int)r.StatusCode}"); return null; }
        var j = JsonNode.Parse(await r.Content.ReadAsStringAsync(ct))!;
        var token = j["access_token"]!.GetValue<string>();
        await _ui.InvokeAsync(() =>
        {
            Settings.Current.DiscordToken = Settings.Protect(token);
            Settings.Current.DiscordRefresh = Settings.Protect(j["refresh_token"]?.GetValue<string>() ?? "");
            Settings.Commit();
        });
        return token;
    }

    static readonly string[] ChannelEvents = ["VOICE_STATE_CREATE", "VOICE_STATE_UPDATE", "VOICE_STATE_DELETE", "SPEAKING_START", "SPEAKING_STOP"];

    static void Handle(JsonNode m)
    {
        string cmd = m["cmd"]?.ToString() ?? "", evt = m["evt"]?.ToString() ?? "";
        var d = m["data"];
        if (evt == "ERROR") { Log.Write($"Discord {cmd}: {d?["message"]}"); return; }
        if (cmd is "GET_VOICE_SETTINGS" or "SET_VOICE_SETTINGS" || evt == "VOICE_SETTINGS_UPDATE")
        {
            if (d?["mute"] is JsonNode a) _mute = a.GetValue<bool>();
            if (d?["deaf"] is JsonNode b) _deaf = b.GetValue<bool>();
        }
        else if (cmd == "GET_SELECTED_VOICE_CHANNEL") Enter(d);
        else if (cmd == "DISPATCH")
        {
            string uid = d?["user"]?["id"]?.ToString() ?? d?["user_id"]?.ToString() ?? "";
            switch (evt)
            {
                case "VOICE_CHANNEL_SELECT":
                    if (d?["channel_id"] == null) Enter(null); else Send("GET_SELECTED_VOICE_CHANNEL", []);
                    return;
                case "VOICE_STATE_CREATE": case "VOICE_STATE_UPDATE":
                    var fresh = User(d!); int at = Users.FindIndex(u => u.Id == uid);
                    if (at < 0) Users.Add(fresh); else { fresh.Speaking = Users[at].Speaking; Users[at] = fresh; }
                    break;
                case "VOICE_STATE_DELETE": Users.RemoveAll(u => u.Id == uid); break;
                case "SPEAKING_START": case "SPEAKING_STOP":
                    foreach (var u in Users) if (u.Id == uid) u.Speaking = evt == "SPEAKING_START"; break;
                case "NOTIFICATION_CREATE": Message?.Invoke(d?["title"]?.ToString() ?? "Discord", d?["body"]?.ToString() ?? ""); return;
            }
        }
        Changed?.Invoke();
    }

    static void Enter(JsonNode? c)
    {
        if (_channelId != "") foreach (var e in ChannelEvents) Send("UNSUBSCRIBE", new JsonObject { ["channel_id"] = _channelId }, e);
        if (c == null) { _channelId = ""; if (InCall) End(); return; }
        _channelId = c["id"]!.ToString();
        Channel = c["name"]?.ToString() is { Length: > 0 } n ? n : "Direct call";
        Users = c["voice_states"]?.AsArray().Select(v => User(v!)).ToList() ?? [];
        if (!InCall) { InCall = true; Since = DateTime.Now; }
        foreach (var e in ChannelEvents) Send("SUBSCRIBE", new JsonObject { ["channel_id"] = _channelId }, e);
        Changed?.Invoke();
    }

    static CallUser User(JsonNode v)
    {
        var u = v["user"]; var st = v["voice_state"];
        string id = u?["id"]?.ToString() ?? "", hash = u?["avatar"]?.ToString() ?? "";
        static bool B(JsonNode? n) => n != null && n.GetValueKind() == JsonValueKind.True;
        return new CallUser
        {
            Id = id, Name = v["nick"]?.ToString() ?? u?["username"]?.ToString() ?? "?",
            Avatar = hash == "" ? "" : $"https://cdn.discordapp.com/avatars/{id}/{hash}.png?size=64",
            Muted = B(st?["mute"]) || B(st?["self_mute"]), Deaf = B(st?["deaf"]) || B(st?["self_deaf"])
        };
    }

    static async void Send(string cmd, JsonObject args, string? evt = null)
    { try { await Cmd(cmd, args, evt, _cts?.Token ?? default); } catch (Exception e) { Log.Write("Discord send: " + e.Message); } }
    static Task Cmd(string cmd, JsonObject args, string? evt, CancellationToken ct)
    {
        var o = new JsonObject { ["cmd"] = cmd, ["args"] = args, ["nonce"] = Guid.NewGuid().ToString() };
        if (evt != null) o["evt"] = evt;
        return Write(1, o, ct);
    }
    static async Task Write(int op, JsonObject o, CancellationToken ct)
    {
        var body = Encoding.UTF8.GetBytes(o.ToJsonString());
        var buf = new byte[8 + body.Length];
        BitConverter.TryWriteBytes(buf, op); BitConverter.TryWriteBytes(buf.AsSpan(4), body.Length); body.CopyTo(buf, 8);
        await WriteLock.WaitAsync(ct);
        try { await (_pipe ?? throw new IOException("closed")).WriteAsync(buf, ct); } finally { WriteLock.Release(); }
    }
    static async Task<JsonNode> Read(CancellationToken ct)
    {
        while (true)
        {
            var p = _pipe ?? throw new IOException("closed");
            var head = new byte[8]; await p.ReadExactlyAsync(head, ct);
            int op = BitConverter.ToInt32(head), len = BitConverter.ToInt32(head, 4);
            if (len is < 0 or > 16 * 1024 * 1024) throw new IOException("bad frame");
            var body = new byte[len]; await p.ReadExactlyAsync(body, ct);
            var j = JsonNode.Parse(body)!;
            // Only a wrong application ID needs the user. Signing out or restarting Discord passes, so keep trying.
            if (op == 2) { var why = "Discord closed the link: " + j["message"]; throw j["code"]?.ToString() is "4000" or "4001" ? new UnauthorizedAccessException(why) : new IOException(why); }
            if (op == 3) { await Write(4, j.AsObject(), ct); continue; }
            return j;
        }
    }
    static async Task<JsonNode> Expect(string what, CancellationToken ct)
    { while (true) { var m = await Read(ct); if (m["evt"]?.ToString() == what || m["cmd"]?.ToString() == what) return m; } }

    public static void Demo(bool on)
    {
        _demo = on;
        if (!on) { End(); return; }
        InCall = true; Since = DateTime.Now.AddSeconds(-754); Channel = "Game Night"; Server = "Friends";
        Users = [new() { Id = "1", Name = "Alex", Speaking = true }, new() { Id = "2", Name = "Sam" }, new() { Id = "3", Name = "Riley", Muted = true }];
        Changed?.Invoke();
    }
}
