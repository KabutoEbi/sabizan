using System;
using System.Diagnostics;
using System.Threading;
using Sabizan.Core;
using Sabizan.Network;

internal static class Program
{
    static int Main(string[] args)
    {
        int port = 7777;
        for (int i = 0; i < args.Length; i++)
            if (args[i] == "--port" && (i + 1 >= args.Length || !int.TryParse(args[++i], out port) || port < 1 || port > 65535))
            { Console.Error.WriteLine("Usage: Sabizan.Server --port 7777"); return 1; }
        bool running = true;
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; running = false; };
        try
        {
            using (var server = new GameServer(port))
            {
                server.Log = Console.WriteLine;
                Console.WriteLine($"Sabizan MVP | TCP :{server.Port} | {Rules.TickRate} Hz | {Rules.MaxPlayers} players | Ctrl+C to stop");
                var clock = Stopwatch.StartNew(); double next = clock.Elapsed.TotalSeconds;
                while (running)
                {
                    double now = clock.Elapsed.TotalSeconds;
                    if (now < next) { Thread.Sleep(1); continue; }
                    server.Tick(); next += 1.0 / Rules.TickRate;
                    if (now - next > .2) { Console.Error.WriteLine("Tick overrun; dropping excess elapsed time"); next = now; }
                }
            }
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
    }
}
