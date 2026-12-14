// SPDX-License-Identifier: MIT
using System;

namespace Astra.Bridge
{
    /// <summary>
    /// A body's box seen from above: its centre, its own x axis (a unit vector, horizontal) and its half
    /// sizes along that axis and along the axis a quarter turn from it. A cart turned on the floor keeps its
    /// box: the box turns with it.
    /// </summary>
    internal readonly struct BodyBox
    {
        internal readonly float Cx, Cz, Ux, Uz, Hx, Hz;

        internal BodyBox(float cx, float cz, float ux, float uz, float hx, float hz)
        {
            float n = (float)Math.Sqrt(ux * ux + uz * uz);
            if (n < 1e-4f)
            {
                ux = 1;
                uz = 0;
                n = 1;
            }
            Cx = cx;
            Cz = cz;
            Ux = ux / n;
            Uz = uz / n;
            Hx = Math.Max(0, hx);
            Hz = Math.Max(0, hz);
        }

        /// <summary>A world point in the box's own frame.</summary>
        internal void Local(float x, float z, out float lx, out float lz)
        {
            float dx = x - Cx, dz = z - Cz;
            lx = dx * Ux + dz * Uz;
            lz = -dx * Uz + dz * Ux;
        }

        /// <summary>A point of the box's own frame in the world.</summary>
        internal void World(float lx, float lz, out float x, out float z)
        {
            x = Cx + lx * Ux - lz * Uz;
            z = Cz + lx * Uz + lz * Ux;
        }
    }

    /// <summary>One way round a body: up to three corners, in the order she walks them.</summary>
    internal sealed class RoundWay
    {
        internal readonly float[] X = new float[3], Z = new float[3];
        internal int Count;
        /// <summary>From her to the leg's end by these corners, metres.</summary>
        internal float Length;
        /// <summary>Which side of the leg it passes the body by: +1 on the left (seen from above, the leg going
        /// from her to its end), -1 on the right.</summary>
        internal int Side;

        internal void Clear()
        {
            Count = 0;
            Length = 0;
            Side = 0;
        }
    }

    /// <summary>
    /// What is said in the log of her way round a body that moves (<c>[Diagnostics] Follow</c>), the leg looked at
    /// a few times a second: each thing once until her way is clear again or she sets off on a new way. Standing
    /// behind a cart in a truck's aisle, "no way round" came one or two times a second, the flag that it was said
    /// put back whenever a look found her against the cart's box.
    /// </summary>
    internal sealed class RoundNotes
    {
        internal enum Say { Nothing, Round, NoWay, Clear }

        bool round, noWay;

        /// <summary>One look at the leg: <paramref name="found"/> a way round was given; <paramref name="noFreeWay"/>
        /// a body stood on it and no way round it was free; <paramref name="body"/> a body that moves stood on it at
        /// all (she against it, a way given or not). What to say now.</summary>
        internal Say Next(bool found, bool noFreeWay, bool body)
        {
            if (found)
            {
                if (round) return Say.Nothing;
                round = true;
                return Say.Round;
            }
            if (noFreeWay)
            {
                if (noWay) return Say.Nothing;
                noWay = true;
                return Say.NoWay;
            }
            // Against it, or the cast met it but there is nothing to go round: no new thing to say.
            if (body) return Say.Nothing;
            bool said = round || noWay;
            round = noWay = false;
            return said ? Say.Clear : Say.Nothing;
        }

        /// <summary>A new way: everything may be said again.</summary>
        internal void Reset() => round = noWay = false;
    }

    /// <summary>What <see cref="RoundLaw.Ways"/> found.</summary>
    internal enum Round
    {
        /// <summary>The leg passes the body: nothing to go round.</summary>
        Clear,
        /// <summary>She, or the leg's end, is in the body's box grown by her body: no way round it from there
        /// (she is held up against it; a step aside, <see cref="Detour"/>, is what helps).</summary>
        Inside,
        /// <summary>Ways round it: the one to take first.</summary>
        Ways,
    }

    /// <summary>
    /// Her way round a body the physics moves (a cart, a crate) that stands on the leg to the next corner
    /// of her path: a path map leaves such a body out, so the way led into it, she was held up against it,
    /// and after a step aside (<see cref="Detour"/>) was put past it in her puff — to the player she went
    /// through the cart (R.E.P.O.'s carts). Now, the
    /// leg looked at a few times a second, she goes round the body's box, her body and some room off it, by
    /// the shorter side: one corner past its end, or two when the leg crosses its long side. A body is moved
    /// (a cart is pushed): the way is looked at again and may change; she keeps the side she goes round by
    /// unless the other is much shorter, never swapping sides from one look to the next. Plain arithmetic
    /// with no Unity, so the tests run it; the stock follower (<c>Astra.Unity.PathSteer</c>) and
    /// <c>Astra.Sdk.BodyRound</c> use it.
    /// </summary>
    internal static class RoundLaw
    {
        /// <summary>How far past her body her way keeps off the box at its corners, metres.</summary>
        internal const float Room = 0.2f;
        /// <summary>The leg is looked at this often (a body moves, and a cast is not free).</summary>
        internal const float CheckEvery = 0.25f;
        /// <summary>A body with a half size past this (metres) is not gone round this way (a vehicle, a wall
        /// that moves): her path's own way, and her step aside, are what she has there.</summary>
        internal const float Largest = 3f;
        /// <summary>She keeps the side she goes round by unless the other way is this much shorter, metres.</summary>
        internal const float Stick = 0.75f;

        /// <summary>The leg from (<paramref name="ax"/>, <paramref name="az"/>) to (<paramref name="bx"/>,
        /// <paramref name="bz"/>) passes through the box grown by <paramref name="grow"/> (its inside, not its
        /// edge).</summary>
        internal static bool Crosses(float ax, float az, float bx, float bz, in BodyBox box, float grow)
        {
            box.Local(ax, az, out float px, out float pz);
            box.Local(bx, bz, out float qx, out float qz);
            return CrossesLocal(px, pz, qx, qz, box.Hx + grow, box.Hz + grow);
        }

        /// <summary>The point is inside the box grown by <paramref name="grow"/>.</summary>
        internal static bool Inside(float x, float z, in BodyBox box, float grow)
        {
            box.Local(x, z, out float lx, out float lz);
            return Math.Abs(lx) < box.Hx + grow && Math.Abs(lz) < box.Hz + grow;
        }

        /// <summary>
        /// The ways round <paramref name="box"/> for the leg from her (<paramref name="ax"/>, <paramref name="az"/>)
        /// to (<paramref name="bx"/>, <paramref name="bz"/>), keeping <paramref name="body"/> (her radius) and
        /// <paramref name="room"/> off it at its corners. <paramref name="first"/>: the shorter way, or the side
        /// <paramref name="keep"/> (+1, -1; 0 for none) while it is no more than <see cref="Stick"/> longer;
        /// <paramref name="second"/>: the other side (no corners when there is none). Every leg of a way passes
        /// the box grown by her body.
        /// </summary>
        internal static Round Ways(float ax, float az, float bx, float bz, in BodyBox box, float body, float room, int keep,
            RoundWay first, RoundWay second)
        {
            first.Clear();
            second.Clear();
            box.Local(ax, az, out float px, out float pz);
            box.Local(bx, bz, out float qx, out float qz);
            float ox = box.Hx + body, oz = box.Hz + body;
            if (InsideLocal(px, pz, ox, oz) || InsideLocal(qx, qz, ox, oz)) return Round.Inside;
            if (!CrossesLocal(px, pz, qx, qz, ox, oz)) return Round.Clear;

            // The box's corners grown by her body and the room, counter-clockwise from above.
            float kx = ox + room, kz = oz + room;
            var cx = new Span4(kx, -kx, -kx, kx);
            var cz = new Span4(kz, kz, -kz, -kz);

            // The shortest way by each side of the leg: from a corner she sees, on round the box (either way)
            // until the end is in sight.
            int lStart = -1, lCount = 0, lDir = 0, rStart = -1, rCount = 0, rDir = 0;
            float lLen = float.MaxValue, rLen = float.MaxValue;
            for (int dir = 1; dir >= -1; dir -= 2)
                for (int start = 0; start < 4; start++)
                {
                    if (!Walk(px, pz, qx, qz, ox, oz, cx, cz, start, dir, out int count, out float len)) continue;
                    if (Left(px, pz, qx, qz, cx[start], cz[start]))
                    {
                        if (len < lLen) { lLen = len; lStart = start; lCount = count; lDir = dir; }
                    }
                    else if (len < rLen) { rLen = len; rStart = start; rCount = count; rDir = dir; }
                }
            if (lStart < 0 && rStart < 0) return Round.Clear; // no corner she sees: nothing to take
            // The shorter first; the side she went round by last while it is not much longer.
            bool leftFirst = lLen <= rLen;
            if (keep > 0 && lStart >= 0 && lLen <= rLen + Stick) leftFirst = true;
            if (keep < 0 && rStart >= 0 && rLen <= lLen + Stick) leftFirst = false;
            if (leftFirst)
            {
                Fill(first, box, cx, cz, lStart, lCount, lDir, lLen, 1);
                if (rStart >= 0) Fill(second, box, cx, cz, rStart, rCount, rDir, rLen, -1);
            }
            else
            {
                Fill(first, box, cx, cz, rStart, rCount, rDir, rLen, -1);
                if (lStart >= 0) Fill(second, box, cx, cz, lStart, lCount, lDir, lLen, 1);
            }
            return Round.Ways;
        }

        /// <summary>From her to the corner <paramref name="start"/>, on round the box <paramref name="dir"/>
        /// (+1 counter-clockwise) until the leg's end is in sight, three corners at most: false when she does
        /// not see that corner or the end never comes in sight.</summary>
        static bool Walk(float px, float pz, float qx, float qz, float ox, float oz, Span4 cx, Span4 cz, int start, int dir,
            out int count, out float len)
        {
            count = 0;
            len = 0;
            if (CrossesLocal(px, pz, cx[start], cz[start], ox, oz)) return false;
            len = Dist(px, pz, cx[start], cz[start]);
            int at = start;
            count = 1;
            while (CrossesLocal(cx[at], cz[at], qx, qz, ox, oz))
            {
                if (count == 3) return false;
                int next = (at + dir + 4) & 3;
                len += Dist(cx[at], cz[at], cx[next], cz[next]);
                at = next;
                count++;
            }
            len += Dist(cx[at], cz[at], qx, qz);
            return true;
        }

        /// <summary>The corner lies left of the leg (seen from above, the leg going from her to its end); in the
        /// box's frame, a turn of the world's (left stays left).</summary>
        static bool Left(float px, float pz, float qx, float qz, float x, float z) =>
            (qx - px) * (z - pz) - (qz - pz) * (x - px) >= 0;

        static void Fill(RoundWay way, in BodyBox box, Span4 cx, Span4 cz, int start, int count, int dir, float len, int side)
        {
            way.Count = count;
            way.Length = len;
            way.Side = side;
            int at = start;
            for (int i = 0; i < count; i++)
            {
                box.World(cx[at], cz[at], out way.X[i], out way.Z[i]);
                at = (at + dir + 4) & 3;
            }
        }

        static bool InsideLocal(float x, float z, float ox, float oz) => Math.Abs(x) < ox && Math.Abs(z) < oz;

        /// <summary>The segment passes through the open rectangle |x| &lt; ox, |z| &lt; oz (Liang–Barsky): a
        /// segment along its edge, or touching it at a corner, does not.</summary>
        static bool CrossesLocal(float px, float pz, float qx, float qz, float ox, float oz)
        {
            const float Edge = 1e-3f; // on the edge is outside
            ox -= Edge;
            oz -= Edge;
            if (ox <= 0 || oz <= 0) return false;
            float dx = qx - px, dz = qz - pz;
            float t0 = 0, t1 = 1;
            if (!Clip(-dx, px + ox, ref t0, ref t1) || !Clip(dx, ox - px, ref t0, ref t1)
                || !Clip(-dz, pz + oz, ref t0, ref t1) || !Clip(dz, oz - pz, ref t0, ref t1))
                return false;
            return t1 - t0 > 1e-5f;
        }

        static bool Clip(float p, float q, ref float t0, ref float t1)
        {
            if (Math.Abs(p) < 1e-9f) return q > 0;
            float r = q / p;
            if (p < 0)
            {
                if (r > t1) return false;
                if (r > t0) t0 = r;
            }
            else
            {
                if (r < t0) return false;
                if (r < t1) t1 = r;
            }
            return true;
        }

        static float Dist(float ax, float az, float bx, float bz)
        {
            float x = bx - ax, z = bz - az;
            return (float)Math.Sqrt(x * x + z * z);
        }

        /// <summary>Four floats without an array (the box's corners, looked at a few times a second).</summary>
        readonly struct Span4
        {
            readonly float a, b, c, d;
            internal Span4(float a, float b, float c, float d)
            {
                this.a = a;
                this.b = b;
                this.c = c;
                this.d = d;
            }
            internal float this[int i] => i == 0 ? a : i == 1 ? b : i == 2 ? c : d;
        }
    }
}
