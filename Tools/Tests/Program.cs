using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Sockets;
using System.Numerics;
using System.Threading;
using Sabizan.Core;
using Sabizan.Network;

internal static class Program
{
    static int passed, failed;
    static readonly Dictionary<int, PlayerInput> commands = new Dictionary<int, PlayerInput>();
    static void Main(string[] args)
    {
        int soakSeconds = 0;
        if ((args.Length == 3 || args.Length == 5) && args[0] == "--server" &&
            int.TryParse(args[2], out int port) && port >= 1 && port <= 65535 &&
            (args.Length == 3 || (args[3] == "--soak-seconds" && int.TryParse(args[4], out soakSeconds) && soakSeconds > 0)))
        {
            Test("dedicated server: eight clients, input replication and capacity", () => ServerSmoke(args[1], port, soakSeconds));
        }
        else if (args.Length != 0)
        {
            Console.Error.WriteLine("Usage: Sabizan.Tests [--server <host> <port> [--soak-seconds <seconds>]]");
            Environment.ExitCode = 1;
            return;
        }
        else RunLocalTests();
        Console.WriteLine($"{passed} passed, {failed} failed");
        Environment.ExitCode = failed == 0 ? 0 : 1;
    }

    static void RunLocalTests()
    {
        Test("movement, sprint stamina, crouch, jump and no fall damage", Movement);
        Test("wall collision, step, roof climbing and non-climbable walls", Terrain);
        Test("player collision keeps actors separated", PlayerCollision);
        Test("death reconnect uses a random unoccupied spawn", SpawnSelection);
        Test("step and roll use movement direction and spend stamina", Dodge);
        Test("attack input draws the sword and preserves the swing direction", AttackDirection);
        Test("grip steering, momentum and prediction roundtrip", SwordControl);
        Test("blade accelerates through center and eases into recovery", AttackTiming);
        Test("one swing hits multiple people only once", MultiHit);
        Test("body multipliers and lethal neck contact", BodyParts);
        Test("guard, deflect and attacking blade collisions", Guards);
        Test("same-tick trade credits both kills and deaths", Trade);
        Test("simultaneous attackers share kill credit", SharedKill);
        Test("death returns to lobby and reconnect respawns immediately", DeathReconnect);
        Test("inn locks movement and combat, heals and ejects after 10 seconds", Inn);
        Test("logout reconnect restores the saved position", Logout);
        Test("client prediction replays the same movement", Prediction);
        Test("bounded pose rewind compensates latency without bypassing safe zones", Rewind);
        Test("protocol roundtrip and invalid input validation", Protocol);
        Test("real TCP: eight clients, full rejection, replication and disconnect", Network);
        Test("real TCP: logout reconnect restores identity and position", NetworkRejoin);
        Test("eight-player simulation tick budget", TickBudget);
    }
    static void Test(string name, Action test)
    {
        try { commands.Clear(); test(); Console.WriteLine("PASS " + name); passed++; }
        catch (Exception ex) { Console.Error.WriteLine("FAIL " + name + ": " + ex); failed++; }
    }
    static void Check(bool value, string reason) { if (!value) throw new Exception(reason); }
    static PlayerState Add(GameSimulation sim, Vector3 position)
    {
        var p = sim.Join("Test"); p.Position = position; p.CombatTime = 100;
        return p;
    }
    static void Step(GameSimulation sim, int count = 1)
    { for (int i = 0; i < count; i++) sim.Step(commands); }
    static void Input(PlayerState p, Buttons b = Buttons.None, float x = 0, float z = 0, float pitch = 0)
    { commands[p.Id] = new PlayerInput { Sequence = p.Ack + 1, Buttons = b, X = x, Z = z, Yaw = p.Yaw, Pitch = pitch }; }
    static void Strike(PlayerState p, float pitch = 0)
    {
        p.Drawn = true; p.AttackId++; p.AttackTime = Rules.Recovery + Rules.Active / 2 + Rules.Dt;
        p.Pitch = pitch;
        p.Sword = SwordMotion.Ready(p);
        float remaining = p.AttackTime;
        for (int tick = 1; tick <= 9; tick++)
        {
            p.AttackTime = remaining + (9 - tick) * Rules.Dt;
            p.Sword.Advance(p, default);
        }
        Input(p, p.Crouched ? Buttons.Crouch : Buttons.None, pitch: pitch);
    }
    static void Movement()
    {
        var sim = new GameSimulation(); var p = Add(sim, Vector3.Zero);
        Input(p, z: 1); Step(sim, 30); float run = p.Position.Z; Check(run > 4 && run < 5, "run speed");
        p.Position = Vector3.Zero; Input(p, Buttons.Walk, z: 1); Step(sim, 30);
        Check(p.Position.Z > 1.9f && p.Position.Z < 2.1f, "walk speed");
        p.Position = Vector3.Zero; Input(p, Buttons.Sprint, z: 1); Step(sim, 30);
        Check(p.Position.Z > run + 2 && p.Stamina < 90, "sprint cost");
        Input(p, Buttons.Crouch, z: 1); Step(sim); Check(p.Crouched, "crouch");
        Input(p, Buttons.Jump); Step(sim); Check(p.Position.Y > 0, "jump");
        Input(p); Step(sim, 60); Check(p.Grounded && Math.Abs(p.Hp - 100) < .01, "fall damage");
        p.Hp = 50; p.CombatTime = 0; Step(sim, 30); Check(p.Hp > 54, "out of combat healing");
    }
    static void Terrain()
    {
        var sim = new GameSimulation(); var p = Add(sim, new Vector3(-15, 0, -10));
        Input(p, z: 1); Step(sim, 30); Check(p.Position.Z < -9.3f, "wall penetration");
        Input(p, Buttons.Climb); Step(sim); Input(p); Step(sim, 24);
        Check(p.Position.Y > 3.29f && p.Position.Y < 3.4f, "roof climb");
        Input(p, z: 1); Step(sim, 20); Check(p.Position.Y > 3.2f, "roof traversal");
        p.Position = new Vector3(5, 0, 10.4f); p.Grounded = true; Input(p, z: 1); Step(sim, 7); Check(p.Position.Y >= .39f, "step up");
        p.Position = new Vector3(27, 0, -33); p.Grounded = true; Input(p, Buttons.Climb); Step(sim); Check(p.ClimbTime <= 0, "storehouse must not be climbable");
    }
    static void PlayerCollision()
    {
        var sim = new GameSimulation(); var a = Add(sim, Vector3.Zero); var b = Add(sim, Vector3.Zero);
        Step(sim);
        Check(Vector3.Distance(a.Position, b.Position) >= Rules.Radius * 2 - .01f, "actors overlap");
    }
    static void SpawnSelection()
    {
        var sim = new GameSimulation(3);
        const string session = "spawn-test-session";
        var player = sim.Join("Test", session);
        player.Position = WorldMap.Spawns[0];
        var other = Add(sim, WorldMap.Spawns[1]);
        var previous = player.Position;
        Input(player, Buttons.Die); Step(sim);
        sim.Disconnect(player.Id);
        var returned = sim.Join("Test", session);
        Check(returned == player && !returned.Dead, "death session was not restored");
        Check(WorldMap.Spawns.Contains(returned.Position), "reconnect did not use a spawn candidate");
        Check(Vector3.DistanceSquared(returned.Position, previous) > 9, "death reconnect reused the death location");
        Check(Vector3.DistanceSquared(returned.Position, other.Position) > 1, "death reconnect overlapped another player");
    }
    static void MultiHit()
    {
        var sim = new GameSimulation(); var a = Add(sim, Vector3.Zero);
        var b = Add(sim, new Vector3(-.5f, 0, 1.3f)); var c = Add(sim, new Vector3(.5f, 0, 1.3f));
        Input(a, Buttons.Attack); Step(sim); Input(a); Step(sim, 24);
        Check(b.Hp < 100 && c.Hp < 100, $"multi target {b.Hp}/{c.Hp}");
        Check(b.Hp >= 58 && c.Hp >= 58, "multiple body hits from a single swing");
        b.Hp = c.Hp = 20; a.AttackTime = 0; Input(a, Buttons.Attack); Step(sim); Input(a); Step(sim, 24);
        Check(a.Kills == 2 && a.Streak == 2 && b.Deaths == 1 && c.Deaths == 1, "multi kill statistics");
    }
    static void Dodge()
    {
        var sim = new GameSimulation();
        var step = Add(sim, new Vector3(-3, 0, 0));
        var roll = Add(sim, new Vector3(3, 0, 0));
        Input(step, Buttons.Step, x: 1);
        Input(roll, Buttons.Roll);
        Step(sim);
        Check(step.DodgeTime > 0 && !step.Rolling && step.Position.X > -3 &&
            step.Stamina == Rules.MaxStamina - Rules.StepCost, "step did not follow move input or spend stamina");
        Check(roll.DodgeTime > step.DodgeTime && roll.Rolling && roll.Position.Z < 0 &&
            roll.Stamina == Rules.MaxStamina - Rules.RollCost, "neutral roll did not move backward or spend stamina");
    }
    static void SwordControl()
    {
        var p = new PlayerState();
        GameSimulation.MoveActor(p, new PlayerInput { Buttons = Buttons.Attack });
        for (int tick = 0; tick < 7; tick++) GameSimulation.MoveActor(p, default);
        var unsteered = p.Copy();
        var resting = SwordMotion.Ready(p);
        resting.AngularVelocity = resting.Direction * 12;
        Check(!resting.Cutting, "rotation along blade counted as a cut");
        resting.AngularVelocity = Vector3.UnitX * 5;
        Check(resting.Cutting, "fast slash ignored");
        var drag = new PlayerInput { HandY = .8f, HandX = -.25f };
        using (var reader = Wire.Read(Wire.Input(drag)))
        {
            reader.ReadByte();
            var received = Wire.ReadInput(reader);
            Check(received.HandY == drag.HandY && received.HandX == drag.HandX, "hand input roundtrip");
        }
        Check(!new PlayerInput { HandX = float.NaN }.IsValid && !new PlayerInput { HandY = 2 }.IsValid &&
              !new PlayerInput { HandX = .8f, HandY = .8f }.IsValid, "hand bounds");
        var snap = new Snapshot { Players = new[] { p } };
        using (var reader = Wire.Read(Wire.Snapshot(snap)))
        {
            reader.ReadByte();
            var predicted = Wire.ReadSnapshot(reader).Players[0];
            var before = p.Sword;
            for (int tick = 0; tick < 3; tick++)
            {
                GameSimulation.MoveActor(p, drag);
                GameSimulation.MoveActor(predicted, drag);
                GameSimulation.MoveActor(unsteered, default);
                Check(p.Sword.Grip == predicted.Sword.Grip && p.Sword.Direction == predicted.Sword.Direction, "sword replay diverged");
            }
            Check(p.Sword.Direction.Y > unsteered.Sword.Direction.Y + .18f, "drag did not lift blade");
            Check(p.Sword.Grip != unsteered.Sword.Grip && p.Sword.AngularVelocity != before.AngularVelocity, "grip or momentum frozen");
            GameSimulation.Blade(p, p.AttackTime + Rules.Dt, out var root, out var tip);
            Check(Vector3.Distance(Vector3.Normalize(tip - root), p.PreviousSword.Direction) < .0001f, "sweep skipped prior pose");
        }
    }
    static void AttackTiming()
    {
        var player = new PlayerState();
        GameSimulation.MoveActor(player, new PlayerInput { Buttons = Buttons.Attack });
        float firstSpeed = 0, peak = 0, lastSpeed = 0;
        for (int tick = 1; tick <= 24; tick++)
        {
            GameSimulation.MoveActor(player, default);
            GameSimulation.Blade(player, player.AttackTime, out var root, out var tip);
            Check(MathF.Abs(Vector3.Distance(root, tip) - SwordMotion.BladeLength) < .0001f, "blade length");
            if (!player.ActiveBlade) continue;
            float speed = player.Sword.AngularVelocity.Length();
            if (firstSpeed == 0) firstSpeed = speed;
            peak = MathF.Max(peak, speed);
            lastSpeed = speed;
        }
        Check(peak > 2 * firstSpeed && peak > 2 * lastSpeed, $"swing speed {firstSpeed}/{peak}/{lastSpeed}");
    }
    static void AttackDirection()
    {
        foreach (float angle in new[] { 0f, MathF.PI / 4, MathF.PI / 2 })
        {
            commands.Clear();
            var sim = new GameSimulation();
            var player = Add(sim, Vector3.Zero);
            commands[player.Id] = new PlayerInput { Sequence = 1, Buttons = Buttons.Attack, Swing = angle };
            Step(sim);
            Check(player.Drawn && player.Attacking && player.Swing == angle, "draw attack did not capture swing");
            commands[player.Id] = new PlayerInput { Sequence = 2, Swing = angle + MathF.PI / 2 };
            Step(sim);
            Check(player.Swing == angle, "later input changed the active swing");

            Input(player);
            for (int tick = 0; tick < Rules.TickRate && !player.ActiveBlade; tick++) Step(sim);
            Check(player.ActiveBlade, "attack never became active");
            GameSimulation.Blade(player, player.AttackTime, out _, out var firstTip);
            for (int tick = 0; tick < Rules.TickRate && player.ActiveBlade; tick++) Step(sim);
            Check(!player.ActiveBlade, "attack never recovered");
            GameSimulation.Blade(player, player.AttackTime, out _, out var lastTip);
            var expected = new Vector3(MathF.Cos(angle), MathF.Sin(angle), 0);
            // Inertia changes depth at the ends. Check the cut as seen in the input plane.
            var cut = lastTip - firstTip;
            cut.Z = 0;
            Check(Vector3.Dot(Vector3.Normalize(cut), expected) > .98f, $"swing {angle} moved along {cut}");

            Input(player);
            Step(sim, Rules.TickRate);
            Input(player, Buttons.Sheathe);
            Step(sim);
            Check(!player.Drawn && !player.Attacking, "sheathe after attack failed");
        }
    }
    static void BodyParts()
    {
        var sim = new GameSimulation(); var a = Add(sim, Vector3.Zero); var b = Add(sim, new Vector3(0, 0, 1.6f));
        Strike(a); Step(sim); Check(b.Hp == 58 && b.Stun > 0, "torso damage");
        b.Hp = 100; Strike(a, .2f); Step(sim); Check(b.Dead && b.Deaths == 1 && a.Kills == 1, "lethal neck condition");
    }
    static void Guards()
    {
        foreach (bool deflect in new[] { false, true })
        {
            commands.Clear(); var sim = new GameSimulation(); var a = Add(sim, Vector3.Zero); var b = Add(sim, new Vector3(0, 0, 1.4f));
            b.Yaw = (float)Math.PI; b.Drawn = true; Strike(a); Input(b, Buttons.Guard | (deflect ? Buttons.Deflect : Buttons.None)); Step(sim);
            Check(b.Hp == 100 && a.Effect == 2 && b.Stamina < 100, "guard failed " + deflect);
        }
        commands.Clear(); var clash = new GameSimulation(); var c = Add(clash, Vector3.Zero); var d = Add(clash, new Vector3(0, 0, 1.4f));
        d.Yaw = (float)Math.PI; Strike(c); Strike(d); Step(clash);
        Check(c.Hp == 100 && d.Hp == 100 && c.Effect == 2 && d.Effect == 2, "blade clash");
        commands.Clear();
        var rear = new GameSimulation();
        var attacker = Add(rear, Vector3.Zero);
        var defender = Add(rear, new Vector3(0, 0, 1.4f));
        defender.Drawn = true;
        Strike(attacker);
        Input(defender, Buttons.Guard | Buttons.Deflect);
        Step(rear);
        Check(defender.Hp < Rules.MaxHp, "guard blocked an attack from behind");
    }
    static void Trade()
    {
        var sim = new GameSimulation(); var a = Add(sim, Vector3.Zero); var b = Add(sim, new Vector3(0, 0, 1.4f));
        b.Yaw = (float)Math.PI; b.Crouched = true; a.Hp = b.Hp = 20; Strike(a); Strike(b); Step(sim);
        Check(a.Dead && b.Dead && a.Kills == 1 && b.Kills == 1 && a.Deaths == 1 && b.Deaths == 1, $"trade {a.Hp}/{b.Hp}, K {a.Kills}/{b.Kills}");
        Check(a.Streak == 0 && b.Streak == 0, "dead streak");
    }
    static void SharedKill()
    {
        var sim = new GameSimulation(); var a = Add(sim, new Vector3(-.4f, 0, 0)); var b = Add(sim, new Vector3(.4f, 0, 0));
        var victim = Add(sim, new Vector3(0, 0, 1.3f)); victim.Hp = 60;
        a.Yaw = .3f; b.Yaw = -.3f; b.Crouched = true; Strike(a); Strike(b); Step(sim);
        Check(victim.Dead && a.Kills == 1 && b.Kills == 1, $"shared kill {victim.Hp} {a.Kills}/{b.Kills}");
    }
    static void DeathReconnect()
    {
        const string session = "death-return-session";
        var sim = new GameSimulation(2); var p = sim.Join("Test", session); var target = Add(sim, new Vector3(20, 0, 20));
        p.Position = Vector3.Zero; p.Streak = 5; p.BestStreak = 5;
        Input(p, Buttons.Die); Step(sim); Input(p);
        Check(p.Dead && p.Deaths == 1 && p.Streak == 0, "voluntary death");
        Step(sim, Rules.TickRate * 10); Check(p.Dead, "death auto-respawned without reconnect");
        sim.Disconnect(p.Id); Check(!sim.Players.Contains(p), "dead player remained in the world after returning to lobby");
        var returned = sim.Join("Test", session);
        Check(returned == p && !p.Dead && p.Hp == 100 && p.Stamina == 100 && !p.Drawn && p.BestStreak == 5, "death reconnect reset");
        Check(p.Position.LengthSquared() > 9, "death reconnect reused the death location");
        p.Position = Vector3.Zero; target.Position = new Vector3(0, 0, 1.5f); target.Hp = 100;
        Input(p, Buttons.Attack); Step(sim); Input(p); Step(sim, 24);
        Check(target.Hp < 100, "reconnected player could not attack immediately");
    }
    static void Inn()
    {
        var sim = new GameSimulation(); var p = Add(sim, new Vector3(0, 0, 22)); p.Hp = p.Stamina = 10; p.Drawn = true;
        Step(sim); Check(p.Eating && !p.Drawn, "entry"); var position = p.Position;
        Input(p, Buttons.Attack | Buttons.Jump, z: 1); Step(sim, 299);
        Check(p.Eating && p.Position == position && !p.Attacking, "meal movement/time");
        Input(p); Step(sim, 3);
        Check(!p.Eating && p.Hp == 100 && p.Stamina == 100 && p.MealCooldown > 14 && p.Position == WorldMap.InnExit, "meal completion");
        p.Position = new Vector3(0, 0, 22);
        Check(!p.CanFight, "inn interior must always be safe");
        Step(sim); Check(!p.Eating && p.Position == WorldMap.InnExit, "reentry cooldown");
    }
    static void Logout()
    {
        const string session = "logout-return-session";
        var sim = new GameSimulation(); var p = sim.Join("Test", session);
        var logoutPosition = new Vector3(7, 0, -12); p.Position = logoutPosition; p.Hp = 20; p.Stamina = 30; p.Drawn = true; p.Streak = 3;
        sim.Disconnect(p.Id); Check(!p.Connected && p.Streak == 0, "logout state");
        Step(sim, Rules.TickRate * (int)Rules.LogoutDelay + 2);
        Check(!sim.Players.Contains(p), "body still present after ten seconds");
        var returned = sim.Join("Test", session);
        Check(returned == p && p.Connected && p.Position == logoutPosition, "logout position was not restored");
        Check(p.Hp == 100 && p.Stamina == 100 && !p.Drawn, "logout reconnect did not reset actor state");

        var attacker = Add(sim, Vector3.Zero); p.Position = new Vector3(0, 0, 1.5f); p.Hp = 20;
        sim.Disconnect(p.Id); Strike(attacker); Step(sim);
        Check(p.Dead && p.Deaths == 1 && attacker.Kills == 1, "logout body is not vulnerable");
        var afterDeath = sim.Join("Test", session);
        Check(afterDeath == p && !p.Dead && p.Position != p.LogoutPosition, "killed logout body did not switch to random spawn");
    }
    static void Prediction()
    {
        var sim = new GameSimulation(); var p = Add(sim, Vector3.Zero); var copy = p.Copy();
        for (int i = 0; i < 120; i++)
        {
            Input(p, i == 5 ? Buttons.Jump : Buttons.Sprint, x: .4f, z: .8f);
            var input = commands[p.Id]; GameSimulation.MoveActor(copy, input); Step(sim);
            Check(Vector3.DistanceSquared(copy.Position, p.Position) < .000001f && Math.Abs(copy.Stamina - p.Stamina) < .001f, "prediction divergence");
        }
    }
    static void Protocol()
    {
        var sim = new GameSimulation(); var p = Add(sim, new Vector3(3, 1, 7)); p.Name = "剣士"; p.Kills = 7; p.ClimbTime = .3f; p.DodgeDirection = Vector3.UnitZ;
        const string session = "protocol-session-01";
        using (var hello = Wire.Read(Wire.Hello(p.Name, session)))
        {
            Check((Message)hello.ReadByte() == Message.Hello && hello.ReadInt32() == Rules.Protocol &&
                hello.ReadString() == p.Name && hello.ReadString() == session && hello.BaseStream.Position == hello.BaseStream.Length,
                "hello identity roundtrip");
        }
        byte[] bytes = Wire.Snapshot(sim.Capture(p.Id, 17)); Check(bytes.Length < Wire.MaxFrame, "oversized snapshot");
        using (var reader = Wire.Read(bytes))
        {
            Check((Message)reader.ReadByte() == Message.Snapshot, "snapshot kind"); var snapshot = Wire.ReadSnapshot(reader); var q = snapshot.Players[0];
            Check(snapshot.LocalId == p.Id && snapshot.EchoSequence == 17 && q.Position == p.Position && q.Name == p.Name && q.Kills == 7 && q.ClimbTime == p.ClimbTime && q.DodgeDirection == p.DodgeDirection, "roundtrip");
            Check(reader.BaseStream.Position == reader.BaseStream.Length, "extra data");
        }
        Check(!new PlayerInput { X = float.NaN }.IsValid && !new PlayerInput { X = 2 }.IsValid && !new PlayerInput { Buttons = (Buttons)65535 }.IsValid, "input validation");
        Check(GameSimulation.CleanName("<b>\nName") == "bName", "name escaping");
        Check(GameSimulation.CleanSessionId("short") == "" && GameSimulation.CleanSessionId(session) == session, "session identity validation");
    }
    static void Rewind()
    {
        foreach (bool enabled in new[] { false, true })
        {
            commands.Clear(); var sim = new GameSimulation(); sim.RewindTicksLimit = enabled ? 6 : 0;
            var a = Add(sim, Vector3.Zero); var b = Add(sim, new Vector3(0, 0, 1.6f)); Step(sim);
            b.Position = new Vector3(2.5f, 0, 1.6f); Strike(a);
            var input = commands[a.Id]; input.ViewTick = 1; commands[a.Id] = input; Step(sim);
            Check(enabled ? b.Hp < 100 : b.Hp == 100, "rewind did not change hit result");
            b.Hp = 100; b.MealTime = 2; Strike(a); Step(sim); Check(b.Hp == 100, "rewind bypassed meal safe zone");
        }
        foreach (int age in new[] { 2, 4, Rules.MaxRewindTicks, Rules.MaxRewindTicks + 1 })
        {
            commands.Clear();
            var sim = new GameSimulation();
            var attacker = Add(sim, Vector3.Zero);
            var victim = Add(sim, new Vector3(0, 0, 1.6f));
            Step(sim);
            int viewTick = sim.Tick;
            victim.Position = new Vector3(2.5f, 0, 1.6f);
            Step(sim, age - 1);
            Strike(attacker);
            var input = commands[attacker.Id];
            input.ViewTick = viewTick;
            commands[attacker.Id] = input;
            Step(sim);
            Check((victim.Hp < Rules.MaxHp) == (age <= Rules.MaxRewindTicks), $"unexpected rewind result at {age} ticks");
        }
    }
    static void Network()
    {
        using (var server = new GameServer(0, 1, true))
        {
            var clients = Enumerable.Range(0, 8).Select(i => new GameClient("127.0.0.1", server.Port, "Player " + i)).ToArray();
            try
            {
                Pump(server, clients, 100);
                Check(clients.All(c => c.Latest != null && c.Error == "" && c.Latest.Players.Length == 8), "eight clients failed: " + string.Join(",", clients.Select(c => c.Error)));
                Check(clients.Select(c => c.Latest.LocalId).Distinct().Count() == 8, "duplicate ids");
                using (var ninth = new GameClient("127.0.0.1", server.Port, "Ninth"))
                {
                    Pump(server, clients.Concat(new[] { ninth }).ToArray(), 50);
                    Check(ninth.Error.Contains("full"), "ninth not rejected: " + ninth.Error);
                }
                var local = clients[0].Latest.LocalId; var before = server.Simulation.Players.Find(p => p.Id == local).Position;
                for (int i = 1; i <= 40; i++)
                {
                    clients[0].Send(new PlayerInput { Sequence = i, X = 1, ViewTick = server.Simulation.Tick }); Pump(server, clients, 1);
                }
                Pump(server, clients, 5);
                Check(server.Simulation.Players.Find(p => p.Id == local).Ack == 40, "input acknowledgement");
                Check(server.Simulation.Players.Find(p => p.Id == local).Position != before, "network movement");
                var attacker = server.Simulation.Players.Find(p => p.Id == local);
                var victim = server.Simulation.Players.Find(p => p.Id == clients[1].Latest.LocalId);
                attacker.Position = Vector3.Zero; attacker.AttackTime = 0; attacker.Stamina = 100;
                victim.Position = new Vector3(0, 0, 1.5f); victim.Hp = 20;
                foreach (var other in server.Simulation.Players.Where(p => p != attacker && p != victim)) other.Position = new Vector3(-30 + other.Id, 0, -30);
                clients[0].Send(new PlayerInput { Sequence = 41, Buttons = Buttons.Attack, ViewTick = server.Simulation.Tick }); Pump(server, clients, 40);
                Check(attacker.Kills == 1 && victim.Deaths == 1, "network combat failed");
                Check(clients.All(c => c.Latest.Players.Any(p => p.Id == local && p.Kills == 1) && c.Latest.Players.Any(p => p.Id == victim.Id && p.Deaths == 1)), "combat result differs between clients");
                // Every client receives the same authoritative tick and combat state.
                foreach (var c in clients) c.Poll();
                var reference = server.Simulation.Capture();
                Check(clients.All(c => c.Latest.Players.All(p => reference.Players.Any(q => q.Id == p.Id && q.Kills == p.Kills && q.Deaths == p.Deaths))), "replication mismatch");
                Pump(server, clients, 100);
                Check(!server.Simulation.Players.Any(p => p.Id == victim.Id) && clients[1].Error.Length > 0,
                    "dead client was not returned to the lobby");
                clients[0].Logout(); Pump(server, clients, 10);
                Check(!server.Simulation.Players.Find(p => p.Id == local).Connected, "logout not applied");
                using (var invalid = new TcpClient("127.0.0.1", server.Port))
                { invalid.GetStream().Write(new byte[] { 255, 255, 255, 127 }, 0, 4); Pump(server, clients, 5); }
                Check(clients.Skip(2).All(c => c.Error == ""), "bad frame affected other peers");
            }
            finally { foreach (var c in clients) c.Dispose(); }
        }
    }
    static void Pump(GameServer server, GameClient[] clients, int count)
    {
        for (int i = 0; i < count; i++)
        { server.Tick(); foreach (var c in clients) c.Poll(); Thread.Sleep(3); }
    }
    static void NetworkRejoin()
    {
        using var server = new GameServer(0, 1, true);
        var sessions = Enumerable.Range(0, Rules.MaxPlayers).Select(i => "network-session-" + i).ToArray();
        var clients = Enumerable.Range(0, Rules.MaxPlayers)
            .Select(i => new GameClient("127.0.0.1", server.Port, "Player " + i, sessions[i])).ToArray();
        try
        {
            Pump(server, clients, 100);
            Check(clients.All(c => c.Latest?.Players.Length == Rules.MaxPlayers), "initial lobby did not fill");
            int logoutId = clients[0].Latest.LocalId;
            int lostId = clients[1].Latest.LocalId;
            var logoutPosition = clients[0].Latest.Players.Single(p => p.Id == logoutId).Position;
            var remaining = clients.Skip(2).ToArray();
            clients[0].Logout();
            clients[1].Dispose();
            Pump(server, remaining, 30);
            var departing = server.Simulation.Players.Where(p => p.Id == logoutId || p.Id == lostId).ToArray();
            Check(departing.Length == 2 && departing.All(p => !p.Connected), "both disconnect paths must leave bodies");
            Check(remaining.All(c => c.Latest.Players.Count(p => (p.Id == logoutId || p.Id == lostId) && !p.Connected) == 2),
                "disconnect state did not reach all remaining clients");

            using (var waiting = new GameClient("127.0.0.1", server.Port, "Waiting"))
            {
                Pump(server, remaining.Append(waiting).ToArray(), 50);
                Check(waiting.Error.Contains("full"), "reserved slots were reused early");
            }

            using (var rejoined = new GameClient("127.0.0.1", server.Port, "Player 0", sessions[0]))
            {
                Pump(server, remaining.Append(rejoined).ToArray(), 50);
                var restored = rejoined.Latest?.Players.SingleOrDefault(p => p.Id == logoutId);
                Check(rejoined.Error == "" && rejoined.Latest?.LocalId == logoutId && restored != null && restored.Position == logoutPosition,
                    "logout reconnect did not reclaim the player at the saved position");
            }
            Pump(server, remaining, 10);
            Pump(server, remaining, Rules.TickRate * (int)Rules.LogoutDelay);
            Check(remaining.All(c => c.Latest.Players.Length == remaining.Length), "expired bodies are still replicated");

            using var replacement = new GameClient("127.0.0.1", server.Port, "Replacement");
            Pump(server, remaining.Append(replacement).ToArray(), 50);
            Check(replacement.Error == "" && replacement.Latest?.Players.Length == remaining.Length + 1,
                "late join after expiry failed");
            int replacementId = replacement.Latest.LocalId;
            Check(replacementId != logoutId && replacementId != lostId &&
                remaining.All(c => c.Latest.Players.Any(p => p.Id == replacementId && p.Connected)),
                "late join did not reach all remaining clients");
        }
        finally { foreach (var client in clients) client.Dispose(); }
    }
    static void ServerSmoke(string host, int port, int soakSeconds)
    {
        var clients = new List<GameClient>();
        try
        {
            for (int i = 0; i < Rules.MaxPlayers; i++)
                clients.Add(new GameClient(host, port, "Acceptance " + i));
            PollUntil(clients, () =>
            {
                Check(clients.All(c => c.Error == ""), string.Join(", ", clients.Select(c => c.Error)));
                return clients.All(c => c.Latest?.Players.Length == Rules.MaxPlayers);
            }, "eight clients did not receive a full snapshot");
            var ids = clients.Select(c => c.Latest.LocalId).ToHashSet();
            Check(ids.Count == Rules.MaxPlayers && clients.All(c => ids.SetEquals(c.Latest.Players.Select(p => p.Id))),
                "clients disagree on the roster");

            var moving = clients[0];
            int id = moving.Latest.LocalId;
            var initial = moving.Latest.Players.Single(p => p.Id == id).Position;
            for (int sequence = 1; sequence <= 12; sequence++)
            {
                // Jumping and alternating directions allow movement from spawns next to walls.
                moving.Send(new PlayerInput { Sequence = sequence, X = sequence <= 6 ? 1 : -1,
                    Buttons = sequence == 1 ? Buttons.Jump : Buttons.None, ViewTick = moving.Latest.Tick });
                PollUntil(clients, () => moving.Latest.EchoSequence >= sequence, "server did not acknowledge input");
                if (clients.All(c => c.Latest.Players.Any(p => p.Id == id && p.Ack >= sequence && p.Position != initial)))
                    break;
            }
            PollUntil(clients, () => clients.All(c => c.Latest.Players.Any(p => p.Id == id && p.Ack > 0 && p.Position != initial)),
                "movement did not reach all clients");

            using (var extra = new GameClient(host, port, "Acceptance Extra"))
            {
                PollUntil(clients.Append(extra), () => extra.Error.Length > 0, "ninth client was not rejected");
                Check(extra.Error.Contains("full") && clients.All(c => c.Error == ""), "unexpected connection result: " + extra.Error);
            }
            Console.WriteLine($"  {host}:{port}: {ids.Count} clients, common roster and movement, ninth rejected");
            if (soakSeconds > 0) RunSoak(clients, soakSeconds);
        }
        finally { foreach (var client in clients) client.Dispose(); }
    }
    static void RunSoak(List<GameClient> clients, int seconds)
    {
        var clock = Stopwatch.StartNew();
        int firstSequence = clients.Max(c => c.Latest.EchoSequence) + 1;
        int sequence = firstSequence;
        while (clock.Elapsed.TotalSeconds < seconds)
        {
            double next = clock.Elapsed.TotalSeconds + .1;
            for (int i = 0; i < clients.Count; i++)
            {
                var client = clients[i];
                client.Send(new PlayerInput
                {
                    Sequence = sequence,
                    ViewTick = client.Latest.Tick,
                    X = (sequence / 10 + i) % 2 == 0 ? 1 : -1,
                    Z = (sequence / 20 + i) % 2 == 0 ? 1 : -1,
                    Buttons = sequence % 10 == 0 ? Buttons.Attack : Buttons.None
                });
            }
            PollUntil(clients, () =>
            {
                Check(clients.All(c => c.Error == "" && c.Latest.Players.Length == Rules.MaxPlayers),
                    "player dropped during sustained traffic");
                return clock.Elapsed.TotalSeconds >= next && clients.All(c => c.Latest.EchoSequence >= sequence);
            }, "input acknowledgement stalled during sustained traffic");
            sequence++;
        }
        Console.WriteLine($"  sustained traffic: {seconds}s, {sequence - firstSequence} acknowledged inputs per client");
    }
    static void PollUntil(IEnumerable<GameClient> clients, Func<bool> condition, string failure)
    {
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed.TotalSeconds < 5)
        {
            foreach (var client in clients) client.Poll();
            if (condition()) return;
            Thread.Sleep(5);
        }
        throw new TimeoutException(failure);
    }
    static void TickBudget()
    {
        var sim = new GameSimulation();
        for (int i = 0; i < 8; i++) Add(sim, new Vector3((i % 4 - 2) * 1.2f, 0, (i / 4) * 1.5f));
        var samples = new List<double>();
        for (int tick = 0; tick < 3600; tick++)
        {
            foreach (var p in sim.Players) Input(p, tick % 30 == 0 ? Buttons.Attack : Buttons.None, x: tick % 60 < 30 ? .3f : -.3f, z: .2f);
            var clock = Stopwatch.StartNew(); sim.Step(commands); _ = Wire.Snapshot(sim.Capture()); clock.Stop(); samples.Add(clock.Elapsed.TotalMilliseconds);
        }
        samples.Sort(); double p95 = samples[(int)(samples.Count * .95)];
        Console.WriteLine($"  8 actors / 3600 ticks: mean {samples.Average():F3} ms, p95 {p95:F3} ms; snapshot {Wire.Snapshot(sim.Capture()).Length} bytes");
        Check(p95 < 1000.0 / Rules.TickRate, "simulation exceeds 30 Hz tick budget");
    }
}
