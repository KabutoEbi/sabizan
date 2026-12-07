using System;
using System.Diagnostics;
using System.Threading;
using Sabizan.Core;
using Sabizan.Network;

internal static class Program
{
    static int Main(string[] args)
    {
        int port = 7777, metricsInterval = 0;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--port":
                    if (++i == args.Length || !int.TryParse(args[i], out port) || port < 1 || port > 65535) return Usage();
                    break;
                case "--metrics-interval":
                    if (++i == args.Length || !int.TryParse(args[i], out metricsInterval) || metricsInterval < 1) return Usage();
                    break;
            }
        }
        bool running = true;
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; running = false; };
        try
        {
            using (var server = new GameServer(port))
            using (var process = metricsInterval > 0 ? Process.GetCurrentProcess() : null)
            {
                server.Log = Console.WriteLine;
                Console.WriteLine($"Sabizan MVP | TCP :{server.Port} | {Rules.TickRate} Hz | {Rules.MaxPlayers} players | Ctrl+C to stop");
                var clock = Stopwatch.StartNew();
                double next = clock.Elapsed.TotalSeconds;
                double budget = 1.0 / Rules.TickRate;
                double windowStart = next, totalTickTime = 0, maxTickTime = 0;
                int ticks = 0, overBudget = 0, scheduleResets = 0;
                while (running)
                {
                    double now = clock.Elapsed.TotalSeconds;
                    if (now < next) { Thread.Sleep(1); continue; }
                    server.Tick();
                    next += budget;
                    if (now - next > .2)
                    {
                        Console.Error.WriteLine("Tick overrun; dropping excess elapsed time");
                        next = now;
                        scheduleResets++;
                    }
                    if (process == null) continue;

                    double end = clock.Elapsed.TotalSeconds;
                    double elapsed = end - now;
                    ticks++;
                    totalTickTime += elapsed;
                    maxTickTime = Math.Max(maxTickTime, elapsed);
                    if (elapsed > budget) overBudget++;
                    double window = end - windowStart;
                    if (window < metricsInterval) continue;

                    process.Refresh();
                    Console.WriteLine(FormattableString.Invariant(
                        $"METRICS seconds={window:F2} ticks={ticks} hz={ticks / window:F2} mean_ms={1000 * totalTickTime / ticks:F3} max_ms={1000 * maxTickTime:F3} over_budget={overBudget} schedule_resets={scheduleResets} actors={server.Simulation.Players.Count} working_set_bytes={process.WorkingSet64} threads={process.Threads.Count}"));
                    windowStart = end;
                    ticks = overBudget = scheduleResets = 0;
                    totalTickTime = maxTickTime = 0;
                }
            }
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
    }

    static int Usage()
    {
        Console.Error.WriteLine("Usage: Sabizan.Server [--port 7777] [--metrics-interval <seconds>]");
        return 1;
    }
}
