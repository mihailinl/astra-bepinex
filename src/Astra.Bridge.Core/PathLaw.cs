// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;

namespace Astra.Bridge
{
    /// <summary>
    /// The law of her walking a PATH a game's path hint gave (its corners, from her to where she is going):
    /// which corner she heads for, how she turns at it, when the path is asked again and when it is no way
    /// at all. Plain arithmetic with no Unity, so the tests run it; the stock follower walks by it
    /// (<c>Astra.Unity.PathSteer</c>). The rule it keeps: a straight path (one leg, the corner is the goal)
    /// changes nothing — on open ground she walks as before; only a bent one turns her want toward its
    /// next corner, at the same pace, slowed into the turn (a sharp turn almost at a walk: at speed her
    /// gait's arc would catch the door's jamb). Why a path at all (R.E.P.O.): going
    /// straight, she stumbled at every turn and bump and pressed into nearly every doorway.
    /// </summary>
    internal sealed class PathCursor
    {
        /// <summary>A corner is passed once she is this near it, horizontally.</summary>
        internal const float Pass = 0.4f;
        /// <summary>The highest rise or drop between two corners she walks over when it is short: higher
        /// and steeper than <see cref="Steepest"/> is a jump or a ledge (an off-mesh link), not a stair.</summary>
        internal const float StepUp = 0.45f;
        /// <summary>A rise over a run steeper than this (a stair is ~0.7) is a jump, not a slope.</summary>
        internal const float Steepest = 1f;

        readonly List<float> xs = new List<float>(), ys = new List<float>(), zs = new List<float>();
        // Which corners are put in for a while (her way round a body the physics moves: RoundLaw), not the hint's.
        readonly List<bool> temporary = new List<bool>();

        /// <summary>The corner she heads for.</summary>
        internal int Index { get; private set; }
        internal int Count => xs.Count;
        /// <summary>No corner left.</summary>
        internal bool Done => Index >= xs.Count;
        /// <summary>Only the goal is left ahead: she walks as she would without a path.</summary>
        internal bool Straight => xs.Count - Index <= 1;

        internal void Clear()
        {
            xs.Clear();
            ys.Clear();
            zs.Clear();
            temporary.Clear();
            Index = 0;
        }

        internal void Add(float x, float y, float z)
        {
            xs.Add(x);
            ys.Add(y);
            zs.Add(z);
            temporary.Add(false);
        }

        /// <summary>The corner she heads for; false with none left.</summary>
        internal bool Next(out float x, out float y, out float z)
        {
            x = y = z = 0;
            if (Done) return false;
            x = xs[Index];
            y = ys[Index];
            z = zs[Index];
            return true;
        }

        /// <summary>A corner put in for a while just ahead of the one she heads for, after any put in so before
        /// it: her way round a body the physics moves on the leg there (<see cref="RoundLaw"/>). The leg is
        /// looked at again a few times a second: <see cref="Unround"/> takes these out first.</summary>
        internal void Ahead(float x, float y, float z)
        {
            int at = Index;
            while (at < xs.Count && temporary[at]) at++;
            xs.Insert(at, x);
            ys.Insert(at, y);
            zs.Insert(at, z);
            temporary.Insert(at, true);
        }

        /// <summary>Corners put in by <see cref="Ahead"/> are taken out, passed ones too: she heads for the
        /// path's own corner she was going round to.</summary>
        internal void Unround()
        {
            for (int i = xs.Count - 1; i >= 0; i--)
            {
                if (!temporary[i]) continue;
                xs.RemoveAt(i);
                ys.RemoveAt(i);
                zs.RemoveAt(i);
                temporary.RemoveAt(i);
                if (i < Index) Index--;
            }
        }

        /// <summary>How many of the path's own corners she has passed (corners put in by <see cref="Ahead"/> not
        /// counted): it grows when she is on a new leg of the path, not when she passes a corner round a body.</summary>
        internal int PathIndex
        {
            get
            {
                int n = 0;
                for (int i = 0; i < Index && i < xs.Count; i++)
                    if (!temporary[i]) n++;
                return n;
            }
        }

        /// <summary>A corner put in by <see cref="Ahead"/> is still ahead of her.</summary>
        internal bool Rounding
        {
            get
            {
                for (int i = Index; i < xs.Count; i++)
                    if (temporary[i]) return true;
                return false;
            }
        }

        /// <summary>From her place (<paramref name="hx"/>, <paramref name="hz"/>): past every corner she is
        /// already at — the first a hint gives is usually where she stands — or already beyond, near it,
        /// along the leg that led to it (her gait's arc swings wider than <see cref="Pass"/> at speed, and
        /// she was pulled back to the corner until the path was asked again: ea's review of #20). Along the
        /// leg IN, not the leg out: a little inside the turn, short of the corner, is "along the leg out"
        /// too, and she cut across into the door's jamb.</summary>
        internal void Advance(float hx, float hz)
        {
            while (Index < xs.Count - 1 && (Flat(hx, hz, Index) < Pass || Overshot(hx, hz))) Index++;
        }

        bool Overshot(float hx, float hz)
        {
            // The first corner is where she stood when the path was asked: no leg in, Pass covers it.
            if (Index == 0 || Flat(hx, hz, Index) > OvershotWithin) return false;
            float ix = xs[Index] - xs[Index - 1], iz = zs[Index] - zs[Index - 1];
            return (hx - xs[Index]) * ix + (hz - zs[Index]) * iz > 0;
        }

        /// <summary>A corner she has gone beyond along the leg in counts as passed within this of it.</summary>
        internal const float OvershotWithin = 1f;

        /// <summary>The way to the corner she heads for: a unit direction and how far, horizontally.</summary>
        internal void Toward(float hx, float hz, out float dx, out float dz, out float distance)
        {
            dx = dz = 0;
            distance = 0;
            if (Done) return;
            float x = xs[Index] - hx, z = zs[Index] - hz;
            distance = (float)Math.Sqrt(x * x + z * z);
            if (distance < 1e-4f) return;
            dx = x / distance;
            dz = z / distance;
        }

        /// <summary>How much she turns at the corner she heads for (radians, 0 = straight on): between the
        /// way there from her and the way on to the corner after. 0 at the last one.</summary>
        internal float TurnAt(float hx, float hz)
        {
            if (Index >= xs.Count - 1) return 0;
            return PathLaw.Turn(xs[Index] - hx, zs[Index] - hz, xs[Index + 1] - xs[Index], zs[Index + 1] - zs[Index]);
        }

        /// <summary>How far she still walks along it from (<paramref name="hx"/>, <paramref name="hz"/>),
        /// horizontally.</summary>
        internal float Remaining(float hx, float hz)
        {
            if (Done) return 0;
            float l = Flat(hx, hz, Index);
            for (int i = Index + 1; i < xs.Count; i++)
            {
                float x = xs[i] - xs[i - 1], z = zs[i] - zs[i - 1];
                l += (float)Math.Sqrt(x * x + z * z);
            }
            return l;
        }

        /// <summary>Whether she can walk it from her height <paramref name="hy"/>: no leg ahead rises or
        /// drops more than <see cref="StepUp"/> steeper than <see cref="Steepest"/> (a jump, a ledge — the
        /// mesh's links over gaps). Her feet keep to the ground (her own ground and slide); the corners
        /// only give the way across.</summary>
        internal bool Passable(float hx, float hy, float hz)
        {
            float px = hx, py = hy, pz = hz;
            for (int i = Index; i < xs.Count; i++)
            {
                float rise = Math.Abs(ys[i] - py);
                float run = (float)Math.Sqrt((xs[i] - px) * (xs[i] - px) + (zs[i] - pz) * (zs[i] - pz));
                if (rise > StepUp && rise > run * Steepest) return false;
                px = xs[i];
                py = ys[i];
                pz = zs[i];
            }
            return true;
        }

        /// <summary>How far its last corner is from (<paramref name="x"/>, <paramref name="z"/>), horizontally
        /// (infinity with no corner).</summary>
        internal float EndOff(float x, float z) => xs.Count == 0 ? float.PositiveInfinity : Flat(x, z, xs.Count - 1);

        float Flat(float hx, float hz, int i)
        {
            float x = xs[i] - hx, z = zs[i] - hz;
            return (float)Math.Sqrt(x * x + z * z);
        }
    }

    /// <summary>What the way to a stroll's spot says of it (<see cref="PathLaw.JudgeStroll"/>).</summary>
    internal enum StrollWay
    {
        /// <summary>She walks there.</summary>
        Go,
        /// <summary>The hint found no way there.</summary>
        NoWay,
        /// <summary>The way ends short of the spot (the hint's walkable spot nearest it is too far off).</summary>
        ShortOfIt,
        /// <summary>A jump or a ledge on the way.</summary>
        Jump,
        /// <summary>A long way round for a stroll.</summary>
        TooFarRound,
        /// <summary>A closed door on the way: a stroll does not open doors.</summary>
        ClosedDoor,
    }

    internal static class PathLaw
    {
        /// <summary>The path is asked again this often at most (a mesh query is not free)…</summary>
        internal const float AskEvery = 0.4f;
        /// <summary>…or once the goal has moved this far from the one it was asked for, or the corners ran out.</summary>
        internal const float AskMoved = 1f;
        /// <summary>A hint that finds no way while she follows, this long (and she is held up): she goes
        /// to you in her puff instead of pressing into a wall for the stuck time.</summary>
        internal const float NoWayFor = 1.5f;
        /// <summary>A path this many times the teleport distance: she goes in her puff too.</summary>
        internal const float LongerThan = 2f;
        /// <summary>The speed she takes a corner at: <see cref="CornerTop"/> straight on down to
        /// <see cref="CornerLeast"/> for a turn back (about a walk for a right angle, a doorway's).</summary>
        internal const float CornerTop = 3f, CornerLeast = 0.5f;

        /// <summary>Deciding whether she is near you, the way she holds must lead within this of you, metres;
        /// else it is asked again at once (it led to her place beside you, a metre or more off).</summary>
        internal const float AwayMoved = 0.3f;

        /// <summary>How often, standing still near you, she asks whether the way to you is a long way round.</summary>
        internal const float IdleAskEvery = 0.5f;

        /// <summary>Standing near you, she comes round when the way to you (<paramref name="round"/>) is past
        /// <paramref name="beyond"/> (where she would set off anyway) and a metre longer than the straight
        /// line (<paramref name="flat"/>): she is behind a wall from you, not round a chair.</summary>
        internal static bool GoRound(float round, float flat, float beyond) => round > Math.Max(beyond, flat + 1f);

        /// <summary>With no way to the goal itself (a tent, a nook the mesh leaves out), the walkable points
        /// looked at round it, metres, nearest ring first; and how many in a ring.</summary>
        internal static readonly float[] EdgeRadii = { 1.5f, 3f };
        internal const int EdgeDirections = 8;

        /// <summary>The longest last leg she walks straight from the mesh's edge to the goal, metres.</summary>
        internal const float EdgeLeg = 3.5f;

        /// <summary>The heights she looks along from the edge to the goal (knee, chest): nothing between.</summary>
        internal static readonly float[] SeeHeights = { 0.4f, 1f };

        /// <summary>A point on the mesh's edge she may walk straight on from: the goal within
        /// <see cref="EdgeLeg"/>, and no higher or lower than a step (<see cref="PathCursor.StepUp"/>).</summary>
        internal static bool EdgeFits(float leg, float rise) => leg <= EdgeLeg && Math.Abs(rise) <= PathCursor.StepUp;

        /// <summary>Which edge point: the shortest walk, the straight last leg counting twice (the way is the
        /// mesh's, the leg is only hers).</summary>
        internal static float EdgeScore(float way, float leg) => way + 2 * leg;

        /// <summary>A stroll whose way round (<paramref name="round"/>) is more than twice the straight line
        /// to its spot (<paramref name="straight"/>), and a metre: not worth walking; the stroll ends (it
        /// never sends her to you in her puff: ea's review of #20).</summary>
        internal static bool StrollTooFarRound(float round, float straight) => round > LongerThan * straight + 1f;

        /// <summary>
        /// Whether "no way there" ends her walk. To a rest (<paramref name="toRest"/>) she goes by the straight way
        /// that was looked at when its place was chosen: ground all along, nothing to meet. There a hint that knows no
        /// ground where she stands (<paramref name="known"/> false: a ship off its level's mesh) says nothing of it;
        /// one that knows the ground and finds no way does. A stroll ends either way.
        /// </summary>
        internal static bool NoWayEnds(bool toRest, bool known) => !toRest || known;

        /// <summary>A stroll's way may end this far from its spot, metres: the mesh keeps off walls by its
        /// creatures' radius, and she walks the last bit straight.</summary>
        internal const float StrollEndWithin = 1f;

        /// <summary>
        /// Whether she strolls to a spot (<paramref name="sx"/>, <paramref name="sz"/>) in a game with a path
        /// hint, by the way it found from her (<paramref name="way"/>, empty for none; advanced here from her
        /// place): only a spot with a whole way she walks. Picked by sight alone, a spot often had none (R.E.P.O.:
        /// 62 strolls given up short, 13 times "no way, straight at it" on setting off,
        /// and she pressed into what was between).
        /// </summary>
        internal static StrollWay JudgeStroll(PathCursor way, float hx, float hy, float hz, float sx, float sz)
        {
            if (way.Count == 0) return StrollWay.NoWay;
            if (way.EndOff(sx, sz) > StrollEndWithin) return StrollWay.ShortOfIt;
            way.Advance(hx, hz);
            if (!way.Passable(hx, hy, hz)) return StrollWay.Jump;
            float straight = (float)Math.Sqrt((sx - hx) * (sx - hx) + (sz - hz) * (sz - hz));
            if (!way.Straight && StrollTooFarRound(way.Remaining(hx, hz), straight)) return StrollWay.TooFarRound;
            return StrollWay.Go;
        }

        /// <summary>Whether to ask for the path again.</summary>
        internal static bool Ask(float sinceAsked, float goalMoved, bool corners) =>
            !corners || sinceAsked >= AskEvery || goalMoved > AskMoved;

        /// <summary>The fastest she goes <paramref name="distance"/> before a turn of <paramref name="turn"/>
        /// radians at <paramref name="speed"/>: so that slowing as her gait does she takes it at
        /// <see cref="CornerSpeed"/>.</summary>
        internal static float CornerCap(float speed, float distance, float turn)
        {
            float a = GaitLaw.ArriveSpeed(speed, distance), c = CornerSpeed(turn);
            return (float)Math.Sqrt(a * a + c * c);
        }

        /// <summary>
        /// <see cref="CornerCap"/> for a walk from (<paramref name="hx"/>, <paramref name="hz"/>) at
        /// <paramref name="speed"/> toward the corner (<paramref name="cx"/>, <paramref name="cz"/>) she walks
        /// on past, to (<paramref name="nx"/>, <paramref name="nz"/>): the distance and the turn read from
        /// the three points (<c>Astra.Sdk.Gait.CornerPace</c>, for a brain's own walk along a path).
        /// </summary>
        internal static float CornerPace(float speed, float hx, float hz, float cx, float cz, float nx, float nz)
        {
            float ax = cx - hx, az = cz - hz;
            return CornerCap(speed, (float)Math.Sqrt(ax * ax + az * az), Turn(ax, az, nx - cx, nz - cz));
        }

        /// <summary>The turn, radians (0 straight on, π back), from the way (<paramref name="ax"/>,
        /// <paramref name="az"/>) onto the way (<paramref name="bx"/>, <paramref name="bz"/>); 0 when either
        /// is next to nothing long.</summary>
        internal static float Turn(float ax, float az, float bx, float bz)
        {
            float la = (float)Math.Sqrt(ax * ax + az * az), lb = (float)Math.Sqrt(bx * bx + bz * bz);
            if (la < 1e-4f || lb < 1e-4f) return 0;
            float cos = (ax * bx + az * bz) / (la * lb);
            return (float)Math.Acos(cos < -1 ? -1 : cos > 1 ? 1 : cos);
        }

        /// <summary>The fastest she takes a turn of <paramref name="turn"/> radians: CornerTop straight on,
        /// ~1.1 at a right angle, CornerLeast turning back (her gait's arc at speed is v²/4 wide: at 1.1 a
        /// quarter of a metre, inside a doorway).</summary>
        internal static float CornerSpeed(float turn)
        {
            float c = (1 + (float)Math.Cos(turn)) * 0.5f;
            return CornerLeast + (CornerTop - CornerLeast) * c * c;
        }

        /// <summary>
        /// Her want (<paramref name="wantX"/>, <paramref name="wantZ"/>, what the follower's own pacing chose)
        /// along a path from her place: unchanged when the path is straight; else the same pace toward the
        /// next corner, but no faster than she can slow into it from to take its turn at
        /// <see cref="CornerSpeed"/>: √(A² + c²), A being <see cref="GaitLaw.ArriveSpeed"/> from her
        /// <paramref name="speed"/> (A + c, as first written, let her come at a doorway at a run and brake
        /// late and hard: ea's review of #20).
        /// </summary>
        internal static void Steer(PathCursor path, float hx, float hz, float speed, float wantX, float wantZ, out float x, out float z)
        {
            x = wantX;
            z = wantZ;
            if (path.Straight) return;
            float mag = (float)Math.Sqrt(wantX * wantX + wantZ * wantZ);
            if (mag < 1e-3f) return;
            path.Toward(hx, hz, out var dx, out var dz, out var distance);
            if (dx == 0 && dz == 0) return;
            float most = CornerCap(speed, distance, path.TurnAt(hx, hz));
            float m = Math.Min(mag, most);
            x = dx * m;
            z = dz * m;
        }
    }
}
