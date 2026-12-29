// SPDX-License-Identifier: MIT
using System.Collections.Generic;

namespace Astra.Bridge
{
    /// <summary>One <c>gather</c> message of the engine: where her stream flies, or that it no longer asks.</summary>
    internal sealed class GatherAsk
    {
        /// <summary>The point her stream flies at, in the bridge's axes, in the air; null = she has taken shape, or
        /// the player ran on and she goes on flying.</summary>
        internal readonly Vec3? At;
        /// <summary>When it came (<see cref="System.Environment.TickCount"/>).</summary>
        internal readonly int CameMs;

        internal GatherAsk(Vec3? at, int cameMs)
        {
            At = at;
            CameMs = cameMs;
        }

        /// <summary>What a <c>{"t":"gather","pos":…}</c> message says (<see cref="JsonReader.ReadValue"/> of it): a
        /// place, or none (<c>null</c>); null for a place that is not three finite numbers — nothing was asked.</summary>
        internal static GatherAsk From(object message, int nowMs)
        {
            if (!(message is Dictionary<string, object> m) || !m.TryGetValue("pos", out var pos)) return null;
            if (pos == null) return new GatherAsk(null, nowMs);
            if (!(pos is List<object> p) || p.Count != 3 || !(p[0] is double x) || !(p[1] is double y) || !(p[2] is double z)) return null;
            var at = new Vec3((float)x, (float)y, (float)z);
            return Whole(at.X) && Whole(at.Y) && Whole(at.Z) ? new GatherAsk(at, nowMs) : null;
        }

        static bool Whole(double v) => !double.IsNaN(v) && !double.IsInfinity(v);
    }

    /// <summary>
    /// She takes shape where her stream flies. Left behind by a running player she goes as a stream beside them, and
    /// her unseen body comes after on foot: they stopped, she stood behind them, and the stream crossed over to there.
    /// So the engine says where the stream is when it is time (<c>gather</c>) and her body is put on that side of the
    /// player at once, with a cut, and stays until she has taken shape.
    /// </summary>
    internal sealed class GatherLaw
    {
        /// <summary>The word in <c>hello.caps</c>.</summary>
        internal const string Cap = "gather";
        /// <summary>The stream waits this long for her body, ms. Asked longer ago (something else had her, a climb, a
        /// seat), it has gone to her already, and putting her elsewhere now would send it across again.</summary>
        internal const int AnswerWithinMs = 500;
        /// <summary>She stays where she was put this long at most, s, should the engine never say she is whole.</summary>
        internal const float HoldFor = 3f;

        internal enum Say
        {
            /// <summary>Nothing asked, or it is over: she goes about as ever.</summary>
            Free,
            /// <summary>Put her now, once (<see cref="Refuse"/> when there is nowhere).</summary>
            Put,
            /// <summary>She stays where she was put.</summary>
            Stay,
        }

        GatherAsk last;
        float left;

        /// <summary>One frame: the engine's last word (null = none in this session).</summary>
        internal Say Step(GatherAsk ask, int nowMs, float dt)
        {
            if (!ReferenceEquals(ask, last))
            {
                last = ask;
                left = 0;
                if (ask?.At == null || unchecked(nowMs - ask.CameMs) > AnswerWithinMs) return Say.Free;
                left = HoldFor;
                return Say.Put;
            }
            if (left <= 0) return Say.Free;
            left -= dt;
            return Say.Stay;
        }

        /// <summary>There was nowhere to put her: she goes about as ever.</summary>
        internal void Refuse() => left = 0;

        /// <summary>How far from the player she is put when the stream is <paramref name="flies"/> from them: there,
        /// but never inside their personal space (<paramref name="keep"/>), nor past where she would come along
        /// (<paramref name="start"/>: a stream still on its way to them).</summary>
        internal static float Distance(float flies, float keep, float start)
        {
            if (!(flies > keep)) return keep;
            return flies < start ? flies : start > keep ? start : keep;
        }

        /// <summary>Degrees to either side of the stream she is looked a place for, the nearest first.</summary>
        internal static readonly float[] Sides = { 0, 20, -20, 40, -40, 60, -60 };

        /// <summary>How much worse than the stream's own side a spot is, the least taken: the farther round the more
        /// (past 1.5 m from the stream her landing is seen as one more flight), a height other than the player's as two
        /// steps round (a sofa, a table), the edge of a drop worse than anything.</summary>
        internal static float Cost(float side, bool firm, bool level) =>
            System.Math.Abs(side) / 20 + (level ? 0 : 2) + (firm ? 0 : 100);
    }
}
