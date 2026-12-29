using System;
using System.Numerics;

namespace Sabizan.Core
{
    public static class Rules
    {
        public const int Protocol = 4, MaxPlayers = 8, TickRate = 30;
        public const float Dt = 1f / TickRate, MaxHp = 100, MaxStamina = 100;
        public const float LogoutDelay = 10;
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

    // World-space offsets from the player. The server and client prediction integrate
    // the same damped grip and angular springs, including their momentum between ticks.
    public struct SwordMotion
    {
        public const float BladeLength = 1.45f, HalfHilt = .15f;
        public Vector3 Grip, Direction, Velocity, AngularVelocity;

        // Only motion across the edge contributes to a cut. Rotation about the
        // blade's own axis leaves its cutting speed unchanged.
        public bool Cutting
        {
            get
            {
                const float minimumSpeed = 3;
                var linear = Velocity - Direction * Vector3.Dot(Velocity, Direction);
                var tipSpeed = linear + Vector3.Cross(AngularVelocity, Direction) * (HalfHilt + BladeLength);
                return tipSpeed.LengthSquared() >= minimumSpeed * minimumSpeed;
            }
        }

        public static SwordMotion Ready(PlayerState p)
        {
            return new SwordMotion {
                Grip = Vector3.UnitY * (p.Crouched ? .86f : 1.31f) + Rules.Forward(p.Yaw) * .32f,
                Direction = Rules.Unit(Rules.Forward(p.Yaw) * .5f + Vector3.UnitY * 1.35f)
            };
        }

        public static float Extension(float remaining)
        {
            float windup = (Rules.AttackDuration - remaining) / Rules.Windup;
            float recovery = remaining / Rules.Recovery;
            return Smooth(Rules.Clamp(Math.Min(windup, recovery), 0, 1));
        }

        static float Smooth(float t) => t * t * (3 - 2 * t);

        public void Advance(PlayerState p, PlayerInput input)
        {
            var forward = Rules.Forward(p.Yaw);
            var right = Rules.Right(p.Yaw);
            var up = Vector3.UnitY;
            var aim = forward * (float)Math.Cos(p.Pitch) + up * (float)Math.Sin(p.Pitch);
            var vertical = up * (float)Math.Cos(p.Pitch) - forward * (float)Math.Sin(p.Pitch);
            var plane = right * (float)Math.Cos(p.Swing) + vertical * (float)Math.Sin(p.Swing);
            var ready = Ready(p);
            var guide = right * input.HandX + vertical * input.HandY;
            // Gradually yield the click gesture to the player's hand. At full
            // deflection the mouse controls the whole target, even a reversal.
            float assist = 1 - Math.Min(1, guide.Length());


            // Six 180 Hz physics steps per network tick. A click supplies a two-handed
            // cutting gesture. Dragging moves the target independently along both axes.
            const float dt = Rules.Dt / 6;
            for (int step = 5; step >= 0; step--)
            {
                float remaining = p.AttackTime + step * dt;
                float elapsed = Rules.AttackDuration - remaining;
                // Lead the springs during windup and let them settle before the end.
                float extension = Extension(remaining - .055f);
                float travel = Smooth(Rules.Clamp((elapsed - Rules.Windup + .06f) / Rules.Active, 0, 1)) * 2 - 1;
                var hand = forward * (.29f + .07f * (1 - travel * travel));
                var gesture = plane * (assist * travel) + guide;
                hand += up * (p.Crouched ? .78f : 1.15f) + gesture * .14f;
                var tilt = gesture * 1.28f;
                float angle = tilt.Length();
                var target = aim * (float)Math.Cos(angle) + Rules.Unit(tilt) * (float)Math.Sin(angle);
                var gripTarget = Vector3.Lerp(ready.Grip, hand, extension);
                var axisTarget = Rules.Unit(Vector3.Lerp(ready.Direction, target, extension)
                    + forward * (2 * extension * (1 - extension)));

                Velocity += ((gripTarget - Grip) * 1600 - Velocity * 72) * dt;
                Grip += Velocity * dt;
                float frequency = elapsed < Rules.Windup ? 48 : 30;
                var torque = Vector3.Cross(Direction, axisTarget) * (frequency * frequency) - AngularVelocity * (1.8f * frequency);
                AngularVelocity += torque * dt;
                Direction = Vector3.Normalize(Direction + Vector3.Cross(AngularVelocity, Direction) * dt);
            }
        }
    }

    [Flags]
    public enum Buttons : ushort
    {
        None = 0, Walk = 1, Sprint = 2, Crouch = 4, Guard = 8, Deflect = 16,
        Jump = 32, Attack = 64, Sheathe = 128, Step = 256, Roll = 512, Climb = 1024, Die = 2048
    }

    public struct PlayerInput
    {
        public int Sequence, ViewTick;
        public float X, Z, Yaw, Pitch, Swing, HandX, HandY;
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
            HandX * HandX + HandY * HandY <= 1.00001f &&
            Math.Abs(X) <= 1.01f && Math.Abs(Z) <= 1.01f && Math.Abs(Yaw) < 10000 &&
            Math.Abs(Pitch) <= 1.25f && Math.Abs(Swing) < 10000 && ((int)Buttons & ~4095) == 0;
    }

    public sealed class PlayerState
    {
        public int Id, Ack, Kills, Deaths, Streak, BestStreak, AttackId, EventId;
        public string Name = "Ronin";
        public string SessionId = "";
        public Vector3 Position, LogoutPosition, Velocity, DodgeDirection;
        public float Yaw, Pitch, Swing, Hp = Rules.MaxHp, Stamina = Rules.MaxStamina;
        public SwordMotion Sword, PreviousSword;
        public float AttackTime, DodgeTime, Stun, MealTime, MealCooldown;
        public float CombatTime, LogoutTime, ClimbTime;
        public Vector3 ClimbStart, ClimbEnd;
        public bool Drawn, Guarding, Deflecting, Crouched, Grounded = true, Connected = true, Rolling;
        public int Effect; // 1 hit, 2 blade clash, 3 death, 4 meal complete, 5 voluntary death
        public bool Dead => Hp <= 0;
        public bool Eating => MealTime > 0;
        public bool Attacking => AttackTime > 0;
        public bool ActiveBlade => AttackTime > Rules.Recovery && AttackTime <= Rules.Recovery + Rules.Active;
        public float BodyHeight => Crouched ? Rules.CrouchHeight : Rules.Height;
        public bool CanFight => !Dead && !Eating && !WorldMap.InInn(Position) && ClimbTime <= 0;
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
