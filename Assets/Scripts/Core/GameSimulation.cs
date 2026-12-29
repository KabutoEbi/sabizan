using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace Sabizan.Core
{
    public sealed class GameSimulation
    {
        public readonly List<PlayerState> Players = new List<PlayerState>();
        public int Tick { get; private set; }
        public int RewindTicksLimit = Rules.MaxRewindTicks;
        readonly Random random;
        readonly Dictionary<int, HashSet<int>> struck = new Dictionary<int, HashSet<int>>();
        readonly Dictionary<string, PlayerState> sessions = new Dictionary<string, PlayerState>();
        readonly Queue<Snapshot> history = new Queue<Snapshot>();
        int nextId = 1;
        public GameSimulation(int seed = 1) { random = new Random(seed); }

        public PlayerState Join(string name, string sessionId = null)
        {
            sessionId = CleanSessionId(sessionId);
            if (sessionId.Length > 0 && sessions.TryGetValue(sessionId, out var returning))
            {
                if (returning.Connected) return null;
                if (!Players.Contains(returning))
                {
                    if (Players.Count >= Rules.MaxPlayers) return null;
                    Players.Add(returning);
                }
                returning.Connected = true;
                if (returning.Dead) Spawn(returning, true);
                else RestoreLogout(returning);
                returning.Name = CleanName(name);
                return returning;
            }
            if (Players.Count >= Rules.MaxPlayers) return null;
            var p = new PlayerState { Id = nextId++, Name = CleanName(name), SessionId = sessionId };
            if (sessionId.Length > 0) sessions[sessionId] = p;
            Players.Add(p); Spawn(p, false); return p;
        }
        public static string CleanName(string name)
        {
            string clean = new string((name ?? "").Where(c => !char.IsControl(c) && c != '<' && c != '>').Take(20).ToArray()).Trim();
            return clean.Length == 0 ? "Ronin" : clean;
        }
        public static string CleanSessionId(string sessionId)
        {
            string clean = new string((sessionId ?? "").Where(c => char.IsLetterOrDigit(c) || c == '-' || c == '_').Take(64).ToArray());
            return clean.Length >= 16 ? clean : "";
        }
        public void Disconnect(int id)
        {
            var p = Players.Find(x => x.Id == id);
            if (p == null || !p.Connected) return;
            p.Connected = false; p.LogoutPosition = p.Position; p.LogoutTime = Rules.LogoutDelay; p.Streak = 0;
            p.Guarding = p.Deflecting = false;
            if (p.Dead) RemoveFromWorld(p);
        }
        void RestoreLogout(PlayerState p)
        {
            p.Position = p.LogoutPosition;
            ResetActor(p);
        }
        void Spawn(PlayerState p, bool avoidPrevious)
        {
            var candidates = WorldMap.Spawns.Where(v => (!avoidPrevious || Vector3.DistanceSquared(v, p.Position) > 9) &&
                Players.All(other => other == p || other.Dead || Vector3.DistanceSquared(v, other.Position) > 1)).ToArray();
            if (candidates.Length == 0)
                candidates = WorldMap.Spawns.Where(v => !avoidPrevious || Vector3.DistanceSquared(v, p.Position) > 9).ToArray();
            if (candidates.Length == 0) candidates = WorldMap.Spawns;
            p.Position = candidates[random.Next(candidates.Length)];
            ResetActor(p);
        }
        void ResetActor(PlayerState p)
        {
            p.Hp = Rules.MaxHp; p.Stamina = Rules.MaxStamina; p.Velocity = Vector3.Zero;
            p.AttackTime = p.DodgeTime = p.Stun = p.MealTime = p.ClimbTime = 0;
            p.MealCooldown = p.CombatTime = p.LogoutTime = 0; p.Ack = 0;
            p.DodgeDirection = Vector3.Zero; p.Effect = 0;
            p.Drawn = p.Guarding = p.Deflecting = p.Crouched = p.Rolling = false;
            p.Grounded = true;
            struck.Remove(p.Id);
        }
        void RemoveFromWorld(PlayerState p)
        {
            Players.Remove(p); struck.Remove(p.Id); attackVersions.Remove(p.Id);
        }

        public void Step(IReadOnlyDictionary<int, PlayerInput> inputs)
        {
            Tick++;
            foreach (var p in Players.ToArray())
            {
                if (!p.Connected)
                {
                    if (p.Dead) { RemoveFromWorld(p); continue; }
                    p.LogoutTime -= Rules.Dt;
                    if (p.LogoutTime <= 0) { RemoveFromWorld(p); continue; }
                }
                var input = inputs.TryGetValue(p.Id, out var value) && value.IsValid && p.Connected ? value : new PlayerInput { Yaw = p.Yaw, Pitch = p.Pitch, Swing = p.Swing };
                if (p.Dead)
                {
                    p.Ack = Math.Max(p.Ack, input.Sequence);
                    continue;
                }
                if (input.Has(Buttons.Die)) { Die(p); p.Signal(5); p.Ack = Math.Max(p.Ack, input.Sequence); continue; }
                MoveActor(p, input);
                if (!p.Eating && p.ClimbTime <= 0 && WorldMap.InInn(p.Position))
                {
                    if (p.MealCooldown > 0) p.Position = WorldMap.InnExit;
                    else p.MealTime = Rules.MealTime;
                    p.Drawn = p.Guarding = p.Deflecting = false;
                    p.AttackTime = p.DodgeTime = 0; p.Velocity = Vector3.Zero;
                }
            }
            ResolvePlayers();
            ResolveCombat(inputs);
            history.Enqueue(Capture());
            while (history.Count > Rules.MaxRewindTicks + 1) history.Dequeue();
        }

        // Runs identically on server and predicting client. Combat and other actors remain server-owned.
        public static void MoveActor(PlayerState p, PlayerInput input)
        {
            if (p.Dead) return;
            float dt = Rules.Dt;
            p.Ack = Math.Max(p.Ack, input.Sequence);
            p.Yaw = input.Yaw; p.Pitch = Rules.Clamp(input.Pitch, -1.2f, 1.2f);
            p.Stun = Math.Max(0, p.Stun - dt);
            p.MealCooldown = Math.Max(0, p.MealCooldown - dt);
            p.CombatTime = Math.Max(0, p.CombatTime - dt);
            p.AttackTime = Math.Max(0, p.AttackTime - dt);
            if (p.Attacking)
            {
                p.PreviousSword = p.Sword;
                p.Sword.Advance(p, input);
            }
            p.DodgeTime = Math.Max(0, p.DodgeTime - dt);
            if (p.Eating)
            {
                p.MealTime = Math.Max(0, p.MealTime - dt);
                if (p.MealTime == 0)
                {
                    p.Hp = Rules.MaxHp; p.Stamina = Rules.MaxStamina;
                    p.Position = WorldMap.InnExit; p.MealCooldown = Rules.MealCooldown; p.Signal(4);
                }
                return;
            }
            if (p.ClimbTime > 0)
            {
                p.ClimbTime = Math.Max(0, p.ClimbTime - dt);
                float t = 1 - p.ClimbTime / .7f;
                var raised = new Vector3(p.ClimbStart.X, p.ClimbEnd.Y + .12f, p.ClimbStart.Z);
                p.Position = t < .65f ? Vector3.Lerp(p.ClimbStart, raised, t / .65f) : Vector3.Lerp(raised, p.ClimbEnd, (t - .65f) / .35f);
                if (p.ClimbTime == 0) p.Grounded = true;
                return;
            }
            bool busy = p.Attacking || p.DodgeTime > 0 || p.Stun > 0;
            bool wantsCrouch = input.Has(Buttons.Crouch);
            p.Crouched = wantsCrouch || !WorldMap.Fits(p.Position, Rules.Height);
            if (!busy && input.Has(Buttons.Sheathe)) p.Drawn = !p.Drawn;
            p.Guarding = !busy && p.CanFight && p.Drawn && p.Stamina >= 1 && input.Has(Buttons.Guard);
            p.Deflecting = p.Guarding && input.Has(Buttons.Deflect);
            if (p.Guarding) p.Swing = input.Swing;
            if (!busy && p.CanFight && input.Has(Buttons.Attack) && p.Stamina >= Rules.AttackCost)
            {
                p.Stamina -= Rules.AttackCost; p.Drawn = true; p.AttackTime = Rules.AttackDuration;
                p.Sword = p.PreviousSword = SwordMotion.Ready(p);
                p.Swing = input.Swing; p.AttackId++; p.CombatTime = Rules.CombatTimeout;
                p.Guarding = p.Deflecting = false;
            }
            var move = Rules.Right(p.Yaw) * input.X + Rules.Forward(p.Yaw) * input.Z;
            move = move.LengthSquared() > 1 ? Vector3.Normalize(move) : move;
            if (!busy && !p.Attacking && p.Stun <= 0 && (input.Has(Buttons.Step) || input.Has(Buttons.Roll)))
            {
                bool roll = input.Has(Buttons.Roll);
                float cost = roll ? Rules.RollCost : Rules.StepCost;
                if (p.Stamina >= cost)
                {
                    p.Stamina -= cost; p.DodgeTime = roll ? .52f : .22f; p.Rolling = roll;
                    p.DodgeDirection = move.LengthSquared() > .01f ? Vector3.Normalize(move) : -Rules.Forward(p.Yaw);
                    p.Guarding = p.Deflecting = false;
                }
            }
            if (!p.Attacking && p.Stun <= 0 && p.DodgeTime <= 0 && input.Has(Buttons.Climb) && WorldMap.TryClimb(p, Rules.Forward(p.Yaw))) return;
            if (input.Has(Buttons.Jump) && p.Grounded && !p.Crouched && !p.Attacking && p.Stun <= 0 && p.DodgeTime <= 0 && p.Stamina >= 8)
            { p.Velocity.Y = 7.2f; p.Grounded = false; p.Stamina -= 8; }
            float speed = input.Has(Buttons.Walk) ? 2 : 4.5f;
            bool sprint = input.Has(Buttons.Sprint) && !p.Crouched && !p.Attacking && !p.Guarding && p.DodgeTime <= 0 && p.Stun <= 0 && p.Stamina >= 12 * dt && move.LengthSquared() > .01f;
            if (sprint) { speed = p.Drawn ? 6 : 8; p.Stamina -= 12 * dt; }
            if (p.Crouched) speed = 1.8f;
            if (p.Drawn && !sprint) speed *= .85f;
            if (p.Attacking) speed *= .48f;
            if (p.Guarding) speed *= .5f;
            if (p.Stun > 0) speed *= .25f;
            var horizontal = p.DodgeTime > 0 ? p.DodgeDirection * (p.Rolling ? 8 : 10) : move * speed;
            p.Velocity = new Vector3(horizontal.X, p.Velocity.Y - 20 * dt, horizontal.Z);
            WorldMap.Move(p, p.Velocity * dt);
            if (!sprint && !p.Attacking && p.DodgeTime <= 0 && !p.Guarding) p.Stamina = Math.Min(Rules.MaxStamina, p.Stamina + 18 * dt);
            if (p.CombatTime <= 0) p.Hp = Math.Min(Rules.MaxHp, p.Hp + 5 * dt);
        }

        void ResolvePlayers()
        {
            for (int iteration = 0; iteration < 3; iteration++)
            for (int i = 0; i < Players.Count; i++)
            for (int j = i + 1; j < Players.Count; j++)
            {
                var a = Players[i]; var b = Players[j];
                if (a.Dead || b.Dead || a.Position.Y + a.BodyHeight <= b.Position.Y || b.Position.Y + b.BodyHeight <= a.Position.Y) continue;
                var delta = Rules.Flat(a.Position - b.Position);
                float distance = delta.Length();
                if (distance >= Rules.Radius * 2) continue;
                var push = (distance > .0001f ? delta / distance : Vector3.UnitX) * ((Rules.Radius * 2 - distance) * .51f);
                bool aFixed = a.Eating || a.ClimbTime > 0, bFixed = b.Eating || b.ClimbTime > 0;
                if (!aFixed) WorldMap.Move(a, push * (bFixed ? 2 : 1));
                if (!bFixed) WorldMap.Move(b, -push * (aFixed ? 2 : 1));
            }
        }

        public static void Blade(PlayerState p, float attackTime, out Vector3 root, out Vector3 tip)
        {
            var pose = SwordMotion.Ready(p);
            if (p.Guarding)
            {
                var up = Vector3.UnitY;
                var vertical = up * (float)Math.Cos(p.Pitch) - Rules.Forward(p.Yaw) * (float)Math.Sin(p.Pitch);
                var plane = Rules.Right(p.Yaw) * (float)Math.Cos(p.Swing) + vertical * (float)Math.Sin(p.Swing);
                pose.Grip = Rules.Forward(p.Yaw) * .35f + up * (p.Crouched ? .84f : 1.28f) - plane * .1f;
                pose.Direction = Rules.Unit(plane + up * .3f);
            }
            else if (p.Attacking)
            {
                pose = p.Sword;
                // Collision sweeps sample the actual previous tick. Render frames
                // between ticks can advance the current pose by at most one tick.
                float offset = attackTime - p.AttackTime;
                if (offset > 0)
                {
                    float t = Rules.Clamp(offset / Rules.Dt, 0, 1);
                    pose.Grip = Vector3.Lerp(pose.Grip, p.PreviousSword.Grip, t);
                    pose.Direction = Rules.Unit(Vector3.Lerp(pose.Direction, p.PreviousSword.Direction, t));
                }
                else if (offset < 0)
                {
                    float dt = Math.Min(-offset, Rules.Dt);
                    pose.Grip += pose.Velocity * dt;
                    pose.Direction = Rules.Unit(pose.Direction + Vector3.Cross(pose.AngularVelocity, pose.Direction) * dt);
                }
            }
            root = p.Position + pose.Grip + pose.Direction * SwordMotion.HalfHilt;
            tip = root + pose.Direction * SwordMotion.BladeLength;
        }

        struct Hit { public PlayerState Attacker, Victim; public float Damage; public bool Fatal; }
        void ResolveCombat(IReadOnlyDictionary<int, PlayerInput> inputs)
        {
            var hits = new List<Hit>();
            var clashed = new HashSet<int>();
            var fighters = Players.Where(p => p.CanFight).ToArray();
            // Resolve blade/blade contacts before body hits; each attack can clash only once.
            for (int i = 0; i < fighters.Length; i++)
            for (int j = i + 1; j < fighters.Length; j++)
            {
                var a = fighters[i]; var b = fighters[j];
                if (!a.ActiveBlade || !b.ActiveBlade || clashed.Contains(a.Id) || clashed.Contains(b.Id)) continue;
                if (Vector3.DistanceSquared(a.Position, b.Position) > 20 || WorldMap.Occluded(a.Position + Vector3.UnitY, b.Position + Vector3.UnitY)) continue;
                bool contact = false;
                for (int s = 0; s <= 6; s++)
                {
                    Blade(a, a.AttackTime + Rules.Dt * s / 6, out var a0, out var a1);
                    Blade(b, b.AttackTime + Rules.Dt * s / 6, out var b0, out var b1);
                    if (SegmentDistance(a0, a1, b0, b1) < .16f) { contact = true; break; }
                }
                if (!contact) continue;
                clashed.Add(a.Id); clashed.Add(b.Id);
                Clash(a, b, false);
            }
            foreach (var attacker in fighters)
            {
                if (!attacker.ActiveBlade || clashed.Contains(attacker.Id)) continue;
                if (!struck.TryGetValue(attacker.Id, out var already) || attacker.AttackId != attackVersions.GetValueOrDefault(attacker.Id))
                { already = new HashSet<int>(); struck[attacker.Id] = already; attackVersions[attacker.Id] = attacker.AttackId; }
                foreach (var victim in fighters)
                {
                    if (victim == attacker || already.Contains(victim.Id)) continue;
                    var target = victim;
                    // Bounded positional rewind only changes position; current meals and death remain authoritative.
                    if (inputs.TryGetValue(attacker.Id, out var input) && RewindTicksLimit > 0)
                    {
                        int targetTick = Math.Max(Tick - RewindTicksLimit, Math.Min(Tick, input.ViewTick));
                        var old = history.FirstOrDefault(h => h.Tick >= targetTick)?.Players.FirstOrDefault(p => p.Id == victim.Id);
                        if (old != null && !old.Dead && Vector3.DistanceSquared(old.Position, victim.Position) < 9) { target = victim.Copy(); target.Position = old.Position; }
                    }
                    if (Vector3.DistanceSquared(attacker.Position, target.Position) > 16 || WorldMap.Occluded(attacker.Position + Vector3.UnitY, target.Position + Vector3.UnitY)) continue;
                    float damage = 0; bool fatal = false; bool blocked = false;
                    for (int sample = 0; sample <= 8; sample++)
                    {
                        Blade(attacker, attacker.AttackTime + Rules.Dt * sample / 8, out var root, out var tip);
                        if (target.Guarding)
                        {
                            Blade(target, 0, out var g0, out var g1);
                            float facing = Vector3.Dot(Rules.Forward(target.Yaw), Rules.Unit(Rules.Flat(attacker.Position - target.Position)));
                            if (facing > (target.Deflecting ? .55f : .15f) && SegmentDistance(root, tip, g0, g1) < (target.Deflecting ? .38f : .5f))
                            { blocked = true; break; }
                        }
                        // A blade held still can meet a guard but cannot deliver a cut.
                        if (attacker.Sword.Cutting)
                            BodyContact(target, root, tip, ref damage, ref fatal);
                    }
                    if (blocked)
                    {
                        already.Add(victim.Id); Clash(attacker, victim, victim.Deflecting); break;
                    }
                    if (damage <= 0) continue;
                    already.Add(victim.Id);
                    hits.Add(new Hit { Attacker = attacker, Victim = victim, Damage = damage, Fatal = fatal });
                }
            }
            // Collect a complete tick before killing anyone, allowing trades and shared kill credit.
            foreach (var group in hits.GroupBy(h => h.Victim))
            {
                var victim = group.Key;
                victim.Hp -= group.Sum(h => h.Damage);
                victim.Stun = .16f; victim.CombatTime = Rules.CombatTimeout; victim.Signal(1);
                foreach (var hit in group) { hit.Attacker.CombatTime = Rules.CombatTimeout; if (!hit.Attacker.Dead) hit.Attacker.Signal(1); }
                if (victim.Hp > 0 && !group.Any(h => h.Fatal)) continue;
                Die(victim);
                foreach (var killer in group.Select(h => h.Attacker).Distinct()) killer.Kills++;
            }
            foreach (var killer in hits.Where(h => h.Victim.Dead).Select(h => h.Attacker).Distinct())
            {
                int kills = hits.Where(h => h.Attacker == killer && h.Victim.Dead).Select(h => h.Victim.Id).Distinct().Count();
                if (killer.Dead || !killer.Connected) killer.Streak = 0;
                else { killer.Streak += kills; killer.BestStreak = Math.Max(killer.BestStreak, killer.Streak); }
            }
        }
        readonly Dictionary<int, int> attackVersions = new Dictionary<int, int>();

        static void Rebound(PlayerState p)
        {
            p.AttackTime = Math.Min(p.AttackTime, Rules.Recovery);
            p.Sword.AngularVelocity *= -.32f;
            p.Sword.Velocity *= -.25f;
        }

        static void Clash(PlayerState attacker, PlayerState other, bool deflect)
        {
            Rebound(attacker);
            attacker.Stun = deflect ? .2f : .12f;
            attacker.Stamina = Math.Max(0, attacker.Stamina - 6);
            other.Stamina = Math.Max(0, other.Stamina - (deflect ? 5 : 10));
            if (other.Attacking) Rebound(other);
            attacker.CombatTime = other.CombatTime = Rules.CombatTimeout;
            attacker.Signal(2); other.Signal(2);
        }
        static void BodyContact(PlayerState victim, Vector3 root, Vector3 tip, ref float damage, ref bool fatal)
        {
            float scale = victim.Crouched ? .64f : 1;
            var origin = victim.Position;
            // Neck is a smaller lethal target, evaluated separately from the head and torso.
            if (PointSegment(origin + Vector3.UnitY * (1.48f * scale), root, tip) < .105f) { fatal = true; damage = Math.Max(damage, 42); }
            if (PointSegment(origin + Vector3.UnitY * (1.66f * scale), root, tip) < .205f) damage = Math.Max(damage, 75);
            if (SegmentDistance(root, tip, origin + Vector3.UnitY * (.75f * scale), origin + Vector3.UnitY * (1.32f * scale)) < .27f) damage = Math.Max(damage, 42);
            if (SegmentDistance(root, tip, origin + Vector3.UnitY * .18f, origin + Vector3.UnitY * (.7f * scale)) < .28f) damage = Math.Max(damage, 30);
            var right = Rules.Right(victim.Yaw);
            foreach (float side in new[] { -.39f, .39f })
                if (SegmentDistance(root, tip, origin + right * side + Vector3.UnitY * (.8f * scale), origin + right * side + Vector3.UnitY * (1.3f * scale)) < .13f) damage = Math.Max(damage, 25);
        }
        static void Die(PlayerState p)
        {
            p.Hp = 0; p.Deaths++; p.Streak = 0;
            p.AttackTime = p.DodgeTime = p.MealTime = p.ClimbTime = 0;
            p.Guarding = p.Deflecting = false; p.Velocity = Vector3.Zero; p.Signal(3);
        }
        public Snapshot Capture(int localId = 0, int echo = 0) => new Snapshot
        { Tick = Tick, LocalId = localId, EchoSequence = echo, Players = Players.Select(p => p.Copy()).ToArray() };

        public static float PointSegment(Vector3 p, Vector3 a, Vector3 b)
        {
            var ab = b - a;
            float t = ab.LengthSquared() > .000001f ? Rules.Clamp(Vector3.Dot(p - a, ab) / ab.LengthSquared(), 0, 1) : 0;
            return Vector3.Distance(p, a + ab * t);
        }
        public static float SegmentDistance(Vector3 p1, Vector3 q1, Vector3 p2, Vector3 q2)
        {
            var d1 = q1 - p1; var d2 = q2 - p2; var r = p1 - p2;
            float a = Vector3.Dot(d1, d1), e = Vector3.Dot(d2, d2), f = Vector3.Dot(d2, r), s, t;
            if (a <= .000001f && e <= .000001f) return Vector3.Distance(p1, p2);
            if (a <= .000001f) { s = 0; t = Rules.Clamp(f / e, 0, 1); }
            else
            {
                float c = Vector3.Dot(d1, r);
                if (e <= .000001f) { t = 0; s = Rules.Clamp(-c / a, 0, 1); }
                else
                {
                    float b = Vector3.Dot(d1, d2), denom = a * e - b * b;
                    s = denom != 0 ? Rules.Clamp((b * f - c * e) / denom, 0, 1) : 0;
                    t = (b * s + f) / e;
                    if (t < 0) { t = 0; s = Rules.Clamp(-c / a, 0, 1); }
                    else if (t > 1) { t = 1; s = Rules.Clamp((b - c) / a, 0, 1); }
                }
            }
            return Vector3.Distance(p1 + d1 * s, p2 + d2 * t);
        }
    }
}
