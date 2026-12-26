using System.Diagnostics;

namespace LiquidShell;

/// <summary>Plays each animation in turn and logs how evenly its frames arrive. Started with --bench.</summary>
public static class Bench
{
    /// <summary>Time the animation code itself took this frame, in milliseconds.</summary>
    public static double Work;
    static bool _on;

    static readonly System.Reflection.FieldInfo? Method = typeof(DispatcherOperation).GetField("_method", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
    static string Name(DispatcherOperation o) { var m = (Method?.GetValue(o) as Delegate)?.Method; return $"{m?.DeclaringType?.Name}.{m?.Name}"; }

    public static async void Run(Action<string> command, string only)
    {
        if (_on) return; _on = true;
        try
        {
            foreach (var (name, open, close) in new[] { ("idle", "", ""), ("island", "island", "island"), ("control", "control", "control"), ("today", "today", "today"), ("spotlight", "spotlight a", "spotlight"), ("apps", "apps", "apps"), ("rest", "", "") })
            {
                if (only != "" && !only.Split(',').Contains(name)) continue;
                if (open != "") { command(open); await Task.Delay(700); command(close); await Task.Delay(500); }      // first use loads things
                var gaps = new List<double>(); double work = 0, worst = 0; int seen = 0, moving = 0; var at = new List<int>(); TimeSpan last = default;
                EventHandler h = (_, e) =>
                {
                    var now = ((RenderingEventArgs)e).RenderingTime; if (now == last) return;
                    if (last != default) { gaps.Add((now - last).TotalMilliseconds); work += Work; worst = Math.Max(worst, Work); if (Ticker.Streak > 3) { seen++; if ((now - last).TotalMilliseconds > 20) { moving++; at.Add(Ticker.Streak); } } }
                    last = now;
                };
                // Everything the UI thread does, so layout and drawing show up as well as animation code.
                double busy = 0; int heavy = 0; var slow = new List<(double Ms, string What)>(); var began = new Stack<long>(); var hooks = Dispatcher.CurrentDispatcher.Hooks;
                DispatcherHookEventHandler up = (_, _) => began.Push(Stopwatch.GetTimestamp()), down = (_, e) =>
                {
                    if (!began.TryPop(out var t0)) return; double ms = Stopwatch.GetElapsedTime(t0).TotalMilliseconds; if (began.Count > 0) return; busy += ms; if (ms > 8) { heavy++; slow.Add((ms, Name(e.Operation))); }
                };
                hooks.OperationStarted += up; hooks.OperationCompleted += down; int gc = GC.CollectionCount(0), gc2 = GC.CollectionCount(2);
                CompositionTarget.Rendering += h; var sw = Stopwatch.StartNew();
                for (int i = 0; i < 6; i++) { var c = i % 2 == 0 ? open : close; if (c != "") command(c); await Task.Delay(500); }
                CompositionTarget.Rendering -= h; hooks.OperationStarted -= up; hooks.OperationCompleted -= down; double s = sw.Elapsed.TotalSeconds; gaps.Sort();
                Log.Write($"BENCH {name,-10} {gaps.Count / s:0.0} fps  missed {gaps.Count(g => g > 20)}, of them {moving} during {seen} moving frames  95% within {gaps[(int)(gaps.Count * 0.95)]:0.0} ms  worst {gaps[^1]:0} ms  animation code {work / gaps.Count:0.00} ms, worst {worst:0.0}" + (moving > 0 ? "  missed at frame " + string.Join(" ", at) : ""));
                Log.Write($"      UI thread {busy / gaps.Count:0.0} ms a frame, {heavy} steps over 8 ms, collections {GC.CollectionCount(0) - gc}/{GC.CollectionCount(2) - gc2}: " + string.Join(", ", slow.OrderByDescending(x => x.Ms).Take(6).Select(x => $"{x.Ms:0} {x.What}")));
                await Task.Delay(300);
            }
        }
        catch (Exception e) { Log.Write("Bench: " + e.Message); }
        finally
        {
            if (only is "" or "window") await Window();
            _on = false; Log.Write("BENCH done");
        }
    }

    /// <summary>Moves an ordinary window back and forth to time the blur other programs' windows get.</summary>
    static async Task Window()
    {
        var w = new Window { Title = "LiquidShell benchmark", Width = 420, Height = 260, Left = 200, Top = 300, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual };
        w.Show(); await Task.Delay(600); Trail.Steps = Trail.Late = 0; var sw = Stopwatch.StartNew();
        EventHandler move = (_, _) => w.Left = 500 + 300 * Math.Sin(sw.Elapsed.TotalSeconds * 4);
        CompositionTarget.Rendering += move; await Task.Delay(3000); CompositionTarget.Rendering -= move;
        Log.Write($"BENCH app window blur {Trail.Steps / sw.Elapsed.TotalSeconds:0.0} fps, {Trail.Late} late"); w.Close();
    }
}
