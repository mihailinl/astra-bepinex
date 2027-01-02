// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;

namespace Astra.Bridge
{
    /// <summary>One monster as the game lists it: which one, how far from her, and whether she sees it.</summary>
    internal struct AlarmSight
    {
        internal int Id;
        internal float Metres;
        /// <summary>Nothing solid between her eyes and it.</summary>
        internal bool Seen;
        /// <summary>How far it is from you, metres: one by her while she works far off is none of your business.</summary>
        internal float FromYou;
    }

    /// <summary>
    /// When a monster alarms her, for how long, and when she says so. She knows only of what is near her and in
    /// her sight, never of what is behind a wall. Alarmed, she leaves what she was doing until it is gone; a monster that
    /// stays and stays (one that sleeps there, one on the ceiling) stops alarming her, or she would never get back
    /// to it. She says it once per monster, with a pause between any two warnings.
    /// </summary>
    internal sealed class AlarmLaw
    {
        /// <summary>A monster in her sight this near alarms her, metres...</summary>
        internal const float Near = 10f;
        /// <summary>...and goes on alarming her until it is this far: at the edge she would go to and fro.</summary>
        internal const float Gone = 13f;
        /// <summary>Seen for this long it is there, seconds: not for a glimpse through a closing door.</summary>
        internal const float Sure = 0.4f;
        /// <summary>Out of her sight or far off for this long it is gone, and she goes back to what she did, seconds.</summary>
        internal const float Calm = 4f;
        /// <summary>A monster that stays by her alarms her for this long, seconds...</summary>
        internal const float Patience = 30f;
        /// <summary>...and not again before it has been gone for this long, seconds.</summary>
        internal const float Forget = 15f;
        /// <summary>Between two warnings at least this long, seconds.</summary>
        internal const float Pause = 20f;
        /// <summary>Of the same monster she warns again only after this long, seconds.</summary>
        internal const float Again = 60f;
        /// <summary>She tells you of a monster this near you, metres: farther off she would be calling across the level.</summary>
        internal const float Tell = 20f;

        sealed class Known
        {
            internal float FromYou, SeenFor, LastSeen = float.NegativeInfinity, Alarming, Said = float.NegativeInfinity;
            internal bool Used;
        }

        readonly Dictionary<int, Known> known = new Dictionary<int, Known>();
        readonly List<int> old = new List<int>();
        float now, said = float.NegativeInfinity;

        /// <summary>A monster alarms her.</summary>
        internal bool On { get; private set; }

        /// <summary>The monster that alarms her: the nearest in her sight, or the last that was.</summary>
        internal int Id { get; private set; }

        /// <summary>One look, <paramref name="dt"/> seconds after the last one, at every monster near her. True when
        /// she warns of <see cref="Id"/> now.</summary>
        internal bool Step(IReadOnlyList<AlarmSight> monsters, float dt)
        {
            if (!(dt > 0)) dt = 0;
            now += dt;
            int nearest = 0;
            float best = float.MaxValue;
            for (int i = 0; i < monsters.Count; i++)
            {
                var m = monsters[i];
                if (!m.Seen || !(m.Metres <= Gone)) continue;
                if (!known.TryGetValue(m.Id, out var k)) known[m.Id] = k = new Known();
                // Gone for a while, or only ever a glimpse: seen from now on.
                if (now - k.LastSeen > Forget) { k.Alarming = 0; k.Used = false; }
                if (now - k.LastSeen > Calm) k.SeenFor = 0;
                else k.SeenFor += Math.Min(dt, now - k.LastSeen);
                k.LastSeen = now;
                k.FromYou = m.FromYou;
                if (k.Alarming >= Patience) k.Used = true; // the next nearest, if any, alarms her at once
                if (k.Used || k.SeenFor < Sure) continue;
                if (m.Metres > Near && !(On && k.Alarming > 0)) continue;
                if (m.Metres >= best) continue;
                best = m.Metres;
                nearest = m.Id;
            }
            if (best < float.MaxValue)
            {
                On = true;
                Id = nearest;
            }
            else if (On && (!known.TryGetValue(Id, out var last) || last.Used || now - last.LastSeen > Calm)) On = false;
            else if (On && now - known[Id].LastSeen <= 0) On = false; // in sight, and too far off to matter

            bool warn = false;
            if (On)
            {
                var k = known[Id];
                k.Alarming += dt;
                if (best < float.MaxValue && k.FromYou <= Tell && now - said >= Pause && now - k.Said >= Again)
                {
                    said = k.Said = now;
                    warn = true;
                }
            }
            Tidy();
            return warn;
        }

        /// <summary>Another level, or nobody to warn: what she saw is behind her. The pause between two warnings holds.</summary>
        internal void Reset()
        {
            known.Clear();
            On = false;
        }

        void Tidy()
        {
            if (known.Count < 64) return;
            old.Clear();
            foreach (var p in known)
                if (now - p.Value.LastSeen > Again) old.Add(p.Key);
            foreach (int id in old) known.Remove(id);
        }

        /// <summary>
        /// Whether going to you leads her to the monster: it stands nearer than you, within 45° of her way. Then she
        /// stays where she is. Her, you and it on the ground plan.
        /// </summary>
        internal static bool InTheWay(float herX, float herZ, float youX, float youZ, float itX, float itZ)
        {
            float yx = youX - herX, yz = youZ - herZ, ix = itX - herX, iz = itZ - herZ;
            float you = (float)Math.Sqrt(yx * yx + yz * yz), it = (float)Math.Sqrt(ix * ix + iz * iz);
            return it < you && yx * ix + yz * iz > 0.7071f * you * it;
        }

        /// <summary>
        /// Alarmed, she stands by you, <paramref name="apart"/> metres off, rather than walks: as near as the follower
        /// brings her (<paramref name="keep"/>: her personal space, <paramref name="start"/>: where she sets off after
        /// you); <paramref name="stands"/>, until you are half a metre past where she sets off.
        /// </summary>
        internal static bool Beside(float apart, bool stands, float keep, float start)
        {
            start = Math.Max(keep, start);
            return apart <= (stands ? start + 0.5f : keep + (start - keep) * 0.75f);
        }
    }

    /// <summary>What she says of a monster: where it is, as you look. Ready words, in English and in Russian.</summary>
    internal static class AlarmLines
    {
        internal enum Side { Ahead, Right, Behind, Left }

        static readonly string[][] English =
        {
            new[] { "Monster ahead!", "Careful, there's a monster ahead." },
            new[] { "Monster on your right!", "Careful, there's a monster on the right." },
            new[] { "Monster behind you!", "Careful, there's a monster behind us." },
            new[] { "Monster on your left!", "Careful, there's a monster on the left." },
        };

        static readonly string[][] Russian =
        {
            new[] { "Монстр впереди!", "Осторожно, впереди монстр." },
            new[] { "Монстр справа!", "Осторожно, справа монстр." },
            new[] { "Монстр сзади!", "Осторожно, сзади монстр." },
            new[] { "Монстр слева!", "Осторожно, слева монстр." },
        };

        /// <summary>Which side of you (x, z) is on, you looking along (<paramref name="lookX"/>, <paramref name="lookZ"/>).</summary>
        internal static Side Of(float lookX, float lookZ, float x, float z)
        {
            float ahead = lookX * x + lookZ * z, right = lookZ * x - lookX * z;
            if (Math.Abs(ahead) >= Math.Abs(right)) return ahead >= 0 ? Side.Ahead : Side.Behind;
            return right > 0 ? Side.Right : Side.Left;
        }

        /// <summary>The words for <paramref name="side"/>, never the ones said <paramref name="last"/>.</summary>
        internal static string Say(Side side, bool russian, string last)
        {
            var lines = (russian ? Russian : English)[(int)side];
            return lines[0] == last ? lines[1] : lines[0];
        }
    }

    /// <summary>Where a bubble over her stands on the screen: over her head, or, with her off the screen or behind
    /// you, at the edge nearest her, where it can still be read.</summary>
    internal static class BubbleLaw
    {
        /// <summary>The bubble's middle, 0..1 across and up the screen. <paramref name="x"/>, <paramref name="y"/>: the
        /// point over her head as the camera sees it (0..1), <paramref name="ahead"/>: how far in front of the camera,
        /// negative behind it. <paramref name="halfWide"/>, <paramref name="halfHigh"/>: half the bubble, with its
        /// margin, in the same measure.</summary>
        internal static void Place(float x, float y, float ahead, float halfWide, float halfHigh, out float atX, out float atY)
        {
            if (!(ahead > 0))
            {
                // Behind the camera the picture is turned about: what is on your left comes out on the right.
                x = x < 0.5f ? 1 : 0;
                y = 0.3f;
            }
            atX = Hold(x, halfWide);
            atY = Hold(y, halfHigh);
        }

        static float Hold(float v, float half)
        {
            if (float.IsNaN(v) || half >= 0.5f) return 0.5f;
            return Math.Max(half, Math.Min(1 - half, v));
        }
    }
}
