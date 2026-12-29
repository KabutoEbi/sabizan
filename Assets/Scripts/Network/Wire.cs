using System;
using System.IO;
using System.Numerics;
using System.Text;
using Sabizan.Core;

namespace Sabizan.Network
{
    public enum Message : byte { Hello = 1, Input = 2, Snapshot = 3, Reject = 4, Logout = 5, Ping = 6, Pong = 7 }
    public static class Wire
    {
        public const int MaxFrame = 16384;
        public static byte[] Pack(Message kind, Action<BinaryWriter> write = null)
        {
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream, Encoding.UTF8, true))
            { writer.Write((byte)kind); write?.Invoke(writer); return stream.ToArray(); }
        }
        public static BinaryReader Read(byte[] bytes) => new BinaryReader(new MemoryStream(bytes), Encoding.UTF8);
        public static byte[] Hello(string name, string sessionId) => Pack(Message.Hello, w =>
        {
            w.Write(Rules.Protocol); w.Write(GameSimulation.CleanName(name)); w.Write(GameSimulation.CleanSessionId(sessionId));
        });
        public static byte[] Input(PlayerInput p) => Pack(Message.Input, w =>
        {
            w.Write(p.Sequence); w.Write(p.ViewTick); w.Write(p.X); w.Write(p.Z); w.Write(p.Yaw); w.Write(p.Pitch); w.Write(p.Swing); w.Write(p.HandX); w.Write(p.HandY); w.Write((ushort)p.Buttons);
        });
        public static PlayerInput ReadInput(BinaryReader r) => new PlayerInput
        {
            Sequence = r.ReadInt32(), ViewTick = r.ReadInt32(), X = r.ReadSingle(), Z = r.ReadSingle(),
            Yaw = r.ReadSingle(), Pitch = r.ReadSingle(), Swing = r.ReadSingle(), HandX = r.ReadSingle(), HandY = r.ReadSingle(), Buttons = (Buttons)r.ReadUInt16()
        };
        static void Vec(BinaryWriter w, Vector3 v) { w.Write(v.X); w.Write(v.Y); w.Write(v.Z); }
        static Vector3 Vec(BinaryReader r) => new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
        public static byte[] Snapshot(Snapshot snapshot) => Pack(Message.Snapshot, w =>
        {
            w.Write(snapshot.Tick); w.Write(snapshot.LocalId); w.Write(snapshot.EchoSequence); w.Write((byte)snapshot.Players.Length);
            foreach (var p in snapshot.Players)
            {
                w.Write(p.Id); w.Write(p.Ack); w.Write(p.Name);
                Vec(w, p.Position); Vec(w, p.Velocity); Vec(w, p.DodgeDirection); Vec(w, p.ClimbStart); Vec(w, p.ClimbEnd);
                w.Write(p.Yaw); w.Write(p.Pitch); w.Write(p.Swing); w.Write(p.Hp); w.Write(p.Stamina);
                Vec(w, p.Sword.Grip); Vec(w, p.Sword.Direction); Vec(w, p.Sword.Velocity); Vec(w, p.Sword.AngularVelocity);
                w.Write(p.AttackTime); w.Write(p.DodgeTime); w.Write(p.Stun);
                w.Write(p.MealTime); w.Write(p.MealCooldown); w.Write(p.CombatTime); w.Write(p.LogoutTime); w.Write(p.ClimbTime);
                w.Write(p.Kills); w.Write(p.Deaths); w.Write(p.Streak); w.Write(p.BestStreak); w.Write(p.AttackId); w.Write(p.EventId); w.Write(p.Effect);
                w.Write(p.Drawn); w.Write(p.Guarding); w.Write(p.Deflecting); w.Write(p.Crouched); w.Write(p.Grounded); w.Write(p.Connected); w.Write(p.Rolling);
            }
        });
        public static Snapshot ReadSnapshot(BinaryReader r)
        {
            var snapshot = new Snapshot { Tick = r.ReadInt32(), LocalId = r.ReadInt32(), EchoSequence = r.ReadInt32() };
            int count = r.ReadByte();
            if (count > Rules.MaxPlayers) throw new InvalidDataException("Too many players");
            snapshot.Players = new PlayerState[count];
            for (int i = 0; i < count; i++)
            {
                var p = new PlayerState { Id = r.ReadInt32(), Ack = r.ReadInt32(), Name = r.ReadString() };
                p.Position = Vec(r); p.Velocity = Vec(r); p.DodgeDirection = Vec(r); p.ClimbStart = Vec(r); p.ClimbEnd = Vec(r);
                p.Yaw = r.ReadSingle(); p.Pitch = r.ReadSingle(); p.Swing = r.ReadSingle(); p.Hp = r.ReadSingle(); p.Stamina = r.ReadSingle();
                p.Sword.Grip = Vec(r); p.Sword.Direction = Vec(r); p.Sword.Velocity = Vec(r); p.Sword.AngularVelocity = Vec(r);
                p.AttackTime = r.ReadSingle(); p.DodgeTime = r.ReadSingle(); p.Stun = r.ReadSingle();
                p.MealTime = r.ReadSingle(); p.MealCooldown = r.ReadSingle(); p.CombatTime = r.ReadSingle(); p.LogoutTime = r.ReadSingle(); p.ClimbTime = r.ReadSingle();
                p.Kills = r.ReadInt32(); p.Deaths = r.ReadInt32(); p.Streak = r.ReadInt32(); p.BestStreak = r.ReadInt32();
                p.AttackId = r.ReadInt32(); p.EventId = r.ReadInt32(); p.Effect = r.ReadInt32();
                p.Drawn = r.ReadBoolean(); p.Guarding = r.ReadBoolean(); p.Deflecting = r.ReadBoolean(); p.Crouched = r.ReadBoolean();
                p.Grounded = r.ReadBoolean(); p.Connected = r.ReadBoolean(); p.Rolling = r.ReadBoolean(); snapshot.Players[i] = p;
            }
            return snapshot;
        }
    }
}
