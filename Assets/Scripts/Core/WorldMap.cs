using System;
using System.Collections.Generic;
using System.Numerics;

namespace Sabizan.Core
{
    // This geometry is shared by server movement, client prediction and Unity rendering.
    public static class WorldMap
    {
        public const float Extent = 36;
        public static readonly Vector3 InnExit = new Vector3(0, 0, 19);
        public static readonly Vector3[] Spawns =
        {
            new Vector3(-5,0,-5), new Vector3(5,0,-5), new Vector3(-5,0,5), new Vector3(5,0,5),
            new Vector3(-27,0,-18), new Vector3(27,0,18), new Vector3(-25,0,22), new Vector3(24,0,-22),
            new Vector3(0,0,-26), new Vector3(-22,0,0), new Vector3(22,0,0), new Vector3(0,0,15)
        };
        public static readonly WorldBox[] Boxes = CreateBoxes();
        static WorldBox[] CreateBoxes()
        {
            var boxes = new List<WorldBox>();
            foreach (var x in new[] { -15f, 15f })
            foreach (var z in new[] { -18f, -5f, 9f })
                boxes.Add(new WorldBox("Machiya", new Vector3(x, 1.65f, z), new Vector3(9, 3.3f, 8), true));
            boxes.Add(new WorldBox("Low wall", new Vector3(-5, .5f, -14), new Vector3(5, 1, 1), true, 1));
            boxes.Add(new WorldBox("Step", new Vector3(5, .2f, 12), new Vector3(4, .4f, 2), true, 1));
            boxes.Add(new WorldBox("Storehouse", new Vector3(27, 3.5f, -30), new Vector3(6, 7, 5), false));
            // Open-front inn. The safe zone fits between the walls, below its roof.
            boxes.Add(new WorldBox("Inn back", new Vector3(0, 1.8f, 30), new Vector3(12, 3.6f, .5f), false, 2));
            boxes.Add(new WorldBox("Inn left", new Vector3(-6, 1.8f, 25), new Vector3(.5f, 3.6f, 10), false, 2));
            boxes.Add(new WorldBox("Inn right", new Vector3(6, 1.8f, 25), new Vector3(.5f, 3.6f, 10), false, 2));
            boxes.Add(new WorldBox("Inn roof", new Vector3(0, 3.75f, 25), new Vector3(13, .3f, 11), false, 2));
            boxes.Add(new WorldBox("North wall", new Vector3(0, 3, Extent + .5f), new Vector3(74, 6, 1), false, 1));
            boxes.Add(new WorldBox("South wall", new Vector3(0, 3, -Extent - .5f), new Vector3(74, 6, 1), false, 1));
            boxes.Add(new WorldBox("East wall", new Vector3(Extent + .5f, 3, 0), new Vector3(1, 6, 74), false, 1));
            boxes.Add(new WorldBox("West wall", new Vector3(-Extent - .5f, 3, 0), new Vector3(1, 6, 74), false, 1));
            return boxes.ToArray();
        }
        public static bool InInn(Vector3 p) => Math.Abs(p.X) < 5.6f && p.Z > 21 && p.Z < 29.5f && p.Y < 1;

        public static bool OverlapXZ(Vector3 p, WorldBox b, float radius = Rules.Radius) =>
            p.X > b.Min.X - radius && p.X < b.Max.X + radius && p.Z > b.Min.Z - radius && p.Z < b.Max.Z + radius;

        public static bool Fits(Vector3 p, float height)
        {
            foreach (var b in Boxes)
                if (OverlapXZ(p, b) && p.Y + height > b.Min.Y + .01f && p.Y < b.Max.Y - .01f) return false;
            return true;
        }

        public static void Move(PlayerState p, Vector3 delta)
        {
            // Substeps prevent sprint/roll tunnelling through narrow walls.
            int steps = Math.Max(1, (int)Math.Ceiling(delta.Length() / .15f));
            for (int i = 0; i < steps; i++) MovePart(p, delta / steps);
        }
        static void MovePart(PlayerState p, Vector3 delta)
        {
            var old = p.Position;
            var next = old + new Vector3(delta.X, 0, 0);
            ResolveHorizontal(p, ref next, old, true);
            old = next;
            next.Z += delta.Z;
            ResolveHorizontal(p, ref next, old, false);
            old = next;
            next.Y += delta.Y;
            p.Grounded = false;
            if (next.Y <= 0) { next.Y = 0; p.Velocity.Y = 0; p.Grounded = true; }
            foreach (var b in Boxes)
            {
                if (!OverlapXZ(next, b)) continue;
                if (delta.Y <= 0 && old.Y >= b.Max.Y - .01f && next.Y <= b.Max.Y)
                { next.Y = b.Max.Y; p.Velocity.Y = 0; p.Grounded = true; }
                else if (delta.Y > 0 && old.Y + p.BodyHeight <= b.Min.Y + .01f && next.Y + p.BodyHeight > b.Min.Y)
                { next.Y = b.Min.Y - p.BodyHeight; p.Velocity.Y = 0; }
            }
            next.X = Rules.Clamp(next.X, -Extent + Rules.Radius, Extent - Rules.Radius);
            next.Z = Rules.Clamp(next.Z, -Extent + Rules.Radius, Extent - Rules.Radius);
            p.Position = next;
        }
        static void ResolveHorizontal(PlayerState p, ref Vector3 next, Vector3 old, bool xAxis)
        {
            foreach (var b in Boxes)
            {
                if (!OverlapXZ(next, b) || next.Y >= b.Max.Y - .01f || next.Y + p.BodyHeight <= b.Min.Y + .01f) continue;
                if (p.Grounded && b.Max.Y - next.Y <= .45f && Fits(new Vector3(next.X, b.Max.Y, next.Z), p.BodyHeight))
                { next.Y = b.Max.Y; continue; }
                if (xAxis) next.X = old.X; else next.Z = old.Z;
            }
        }

        public static bool TryClimb(PlayerState p, Vector3 direction)
        {
            if (!p.Grounded || p.Attacking || p.DodgeTime > 0) return false;
            var probe = p.Position + direction * .85f;
            foreach (var b in Boxes)
            {
                float rise = b.Max.Y - p.Position.Y;
                if (!b.Climbable || rise < .5f || rise > 3.6f || !OverlapXZ(probe, b, 0)) continue;
                var end = probe;
                end.X = Rules.Clamp(end.X, b.Min.X + .5f, b.Max.X - .5f);
                end.Z = Rules.Clamp(end.Z, b.Min.Z + .5f, b.Max.Z - .5f);
                end.Y = b.Max.Y;
                if (!Fits(end, p.BodyHeight) || p.Stamina < 15) continue;
                p.Stamina -= 15; p.ClimbStart = p.Position; p.ClimbEnd = end; p.ClimbTime = .7f;
                p.Velocity = Vector3.Zero; p.Guarding = p.Deflecting = false;
                return true;
            }
            return false;
        }

        public static bool Occluded(Vector3 a, Vector3 b)
        {
            foreach (var box in Boxes)
                if (SegmentBox(a, b, box)) return true;
            return false;
        }
        static bool SegmentBox(Vector3 a, Vector3 b, WorldBox box)
        {
            float lo = 0, hi = 1;
            var d = b - a;
            return Slab(a.X, d.X, box.Min.X, box.Max.X, ref lo, ref hi) &&
                Slab(a.Y, d.Y, box.Min.Y, box.Max.Y, ref lo, ref hi) &&
                Slab(a.Z, d.Z, box.Min.Z, box.Max.Z, ref lo, ref hi) && hi > .01f && lo < .99f;
        }
        static bool Slab(float a, float d, float min, float max, ref float lo, ref float hi)
        {
            if (Math.Abs(d) < .00001f) return a >= min && a <= max;
            float t1 = (min - a) / d, t2 = (max - a) / d;
            lo = Math.Max(lo, Math.Min(t1, t2)); hi = Math.Min(hi, Math.Max(t1, t2));
            return lo <= hi;
        }
    }
}
