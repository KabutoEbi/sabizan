using System;
using System.Numerics;

namespace Sabizan.Core
{
    public static class Rules
    {
        public const int Protocol = 1, MaxPlayers = 8, TickRate = 30;
        public const float Dt = 1f / TickRate, MaxHp = 100, MaxStamina = 100;
        public const float RespawnDelay = 5, Protection = 5, LogoutDelay = 30;
        public const float MealTime = 10, MealCooldown = 15, CombatTimeout = 8;
        public const float Radius = .35f, Height = 1.8f, CrouchHeight = 1.15f;
        public const float Windup = .18f, Active = .3f, Recovery = .32f;
        public const float AttackDuration = Windup + Active + Recovery;
        public const float AttackCost = 18, StepCost = 16, RollCost = 25;
        public const int MaxRewindTicks = 6;
        public static float Clamp(float v, float min, float max) => Math.Max(min, Math.Min(max, v));
        public static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
        public static Vector3 Forward(float yaw) => new Vector3((float)Math.Sin(yaw), 0, (float)Math.Cos(yaw));
        public static Vector3 Right(float yaw) => new Vector3((float)Math.Cos(yaw), 0, -(float)Math.Sin(yaw));
        public static Vector3 Flat(Vector3 v) => new Vector3(v.X, 0, v.Z);
        public static Vector3 Unit(Vector3 v) => v.LengthSquared() > .00001f ? Vector3.Normalize(v) : Vector3.Zero;
    }

    [Flags]
    public enum Buttons : ushort
    {
        None = 0, Walk = 1, Sprint = 2, Crouch = 4, Guard = 8, Deflect = 16,
        Jump = 32, Attack = 64, Sheathe = 128, Step = 256, Roll = 512, Climb = 1024, Respawn = 2048
    }

    public struct PlayerInput
    {
        public int Sequence, ViewTick;
        public float X, Z, Yaw, Pitch, Swing;
        public Buttons Buttons;
        public bool Has(Buttons b) => (Buttons & b) != 0;
        public PlayerInput Continuous()
        {
            var copy = this;
            copy.Buttons &= Buttons.Walk | Buttons.Sprint | Buttons.Crouch | Buttons.Guard | Buttons.Deflect;
            return copy;
        }
        public bool IsValid => Sequence >= 0 && Rules.Finite(X) && Rules.Finite(Z) &&
            Rules.Finite(Yaw) && Rules.Finite(Pitch) && Rules.Finite(Swing) &&
            Math.Abs(X) <= 1.01f && Math.Abs(Z) <= 1.01f && Math.Abs(Yaw) < 10000 &&
            Math.Abs(Pitch) <= 1.25f && Math.Abs(Swing) < 10000 && ((int)Buttons & ~4095) == 0;
    }

    public sealed class PlayerState
    {
        public int Id, Ack, Kills, Deaths, Streak, BestStreak, AttackId, EventId;
        public string Name = "Ronin";
        public Vector3 Position, Velocity, DodgeDirection;
        public float Yaw, Pitch, Swing, Hp = Rules.MaxHp, Stamina = Rules.MaxStamina;
        public float AttackTime, DodgeTime, Stun, Invulnerable, RespawnTime, MealTime, MealCooldown;
        public float CombatTime, LogoutTime, ClimbTime;
        public Vector3 ClimbStart, ClimbEnd;
        public bool Drawn, Guarding, Deflecting, Crouched, Grounded = true, Connected = true, Rolling;
        public int Effect; // 1 hit, 2 blade clash, 3 death, 4 meal complete, 5 voluntary death
        public bool Dead => Hp <= 0;
        public bool Eating => MealTime > 0;
        public bool Attacking => AttackTime > 0;
        public bool ActiveBlade => AttackTime > Rules.Recovery && AttackTime <= Rules.Recovery + Rules.Active;
        public float BodyHeight => Crouched ? Rules.CrouchHeight : Rules.Height;
        public bool CanFight => !Dead && !Eating && !WorldMap.InInn(Position) && Invulnerable <= 0 && ClimbTime <= 0;
        public PlayerState Copy() => (PlayerState)MemberwiseClone();
        public void Signal(int effect) { Effect = effect; EventId++; }
    }

    public sealed class Snapshot
    {
        public int Tick, LocalId, EchoSequence;
        public PlayerState[] Players = Array.Empty<PlayerState>();
    }

    public struct WorldBox
    {
        public string Name;
        public Vector3 Min, Max;
        public bool Climbable;
        public int Style;
        public WorldBox(string name, Vector3 center, Vector3 size, bool climbable = false, int style = 0)
        {
            Name = name; Min = center - size / 2; Max = center + size / 2; Climbable = climbable; Style = style;
        }
    }
}
