// SPDX-License-Identifier: MIT
using System;

namespace Astra.Bridge
{
    /// <summary>What she takes up when a stroll is due.</summary>
    internal enum Pastime
    {
        Stroll,
        /// <summary>She sits down: by a wall or on open floor near them, where there is room.</summary>
        Rest,
        /// <summary>Something of her own: she comes up to the player's lens, or warms up where she stands.</summary>
        Own,
    }

    /// <summary>
    /// How she passes the time while the player is away from the keyboard: they stand, and their view with them.
    /// Now and then, instead of a stroll, she sits down, or does something of her own. What a rest LOOKS like is her
    /// animation set's (the tokens below, <c>rest_*</c>); here is when, how long, and where from a wall. Only to an
    /// engine that names <see cref="Cap"/>.
    /// </summary>
    internal sealed class RestLaw
    {
        internal const string Cap = "rest";
        internal const string Floor = "rest_floor", Lie = "rest_lie", Wall = "rest_wall", Lean = "rest_lean",
            Camera = "rest_camera", Play = "rest_play", End = "rest_end";

        /// <summary>Away once they have stood this long, seconds, their view within <see cref="Turned"/> degrees (to a
        /// side, up or down) and themselves within <see cref="Stepped"/> of where they stood, metres of a person's size:
        /// a slow step back from her at their lens is no walk by its pace.</summary>
        internal const float After = 45f, Turned = 5f, Stepped = 0.15f;
        /// <summary>Each time a stroll is due: she sits down instead, or does something of her own. They go with how long
        /// she stands between strolls (<see cref="StandLaw.PauseShortest"/>): a throw every 21 s at 0.12 and 0.35 was a
        /// quarter fewer rests than one every 11 s, and the first of them a minute later.</summary>
        internal const double RestChance = 0.21, OwnChance = 0.55;
        /// <summary>By a wall she can lean on standing, she does rather than sit, this often.</summary>
        internal const double LeanChance = 0.4;
        /// <summary>From one rest's beginning to the next, seconds, at least; a rest's length. What she seldom does is
        /// what is worth seeing: more often it soon grates.</summary>
        internal const float Every = 240f, Shortest = 45f, Longest = 130f;
        /// <summary>Something of her own: not before they have been away this long, and this long from one to the next
        /// (whether they were back meanwhile or not). The first comes early and the next one late: a game's own
        /// character soon takes something out or turns the view, and then there is no lens to come up to.</summary>
        internal const float OwnAfter = 60f, OwnEvery = 600f;
        /// <summary>It is a visit to their lens this often; else she warms up. No place before it, or no way there: she
        /// strolls on and tries again from elsewhere, for this long, before she warms up instead.</summary>
        internal const double CameraChance = 0.6;
        internal const float VisitWaits = 120f;
        /// <summary>How long she stands for the warm-up, and before their lens.</summary>
        internal const float PlayFor = 20.5f, VisitFor = 12f;
        /// <summary>On open floor she lies down rather than sits, this often, where there is room for it; so far to
        /// each side of her feet it takes, at her authored size.</summary>
        internal const double LieChance = 0.15;
        internal const float LieRoom = 0.75f;
        /// <summary>Having sat on open floor last, with no wall near: she lies down this often, else the warm-up takes
        /// the rest's turn. So she does not sit twice on end, and lies down in one rest of four or five there.</summary>
        internal const double LieAfterSitting = 0.45;
        /// <summary>She has stood this long before she sits: told so while she still walks up to her spot, her set
        /// would not take it (its rests begin from standing).</summary>
        internal const float Still = 0.5f;
        /// <summary>She gets up this long before she walks (they run off: at once).</summary>
        internal const float GetUp = 2.2f, GetUpLying = 3.7f, LeaveLens = 0.6f;

        /// <summary>How long <paramref name="token"/>'s end takes her, before she walks.</summary>
        internal static float EndOf(string token) => token == Lie ? GetUpLying : token == Camera ? LeaveLens : GetUp;

        /// <summary>Before a lens she stands this far from it, at her authored size, or farther, up to <see cref="LensFar"/>,
        /// where a lens over her would see nothing of her: her feet stay on the ground, so the top of her head,
        /// <see cref="Crown"/> high, has to be no lower than this many degrees under the middle of its picture. A lens
        /// tilted more than <see cref="LensTilt"/> has no place before it, nor one that looks lower than her chest.</summary>
        internal const float LensOff = 0.4f, LensFar = 0.75f, LensTilt = 35f, LensLow = 1.1f, Crown = 1.3f, LensSees = 27f;

        /// <summary>How far from a lens <paramref name="up"/> over her ground, looking <paramref name="pitch"/> degrees up
        /// (down: negative), she stands to be seen by it. 0: there is no place before it.</summary>
        internal static float LensAway(float up, float pitch, float scale)
        {
            if (!(Math.Abs(pitch) <= LensTilt) || !(scale > 0)) return 0;
            up /= scale;
            if (!(up + Math.Tan(pitch * Math.PI / 180) * LensOff >= LensLow)) return 0;
            double sees = Math.Tan((LensSees - pitch) * Math.PI / 180), under = up - Crown;
            if (under <= sees * LensOff) return LensOff * scale;
            return under <= sees * LensFar ? (float)(under / sees) * scale : 0;
        }
        /// <summary>From a wall, her feet: her set's wall poses have her back this far behind them, units at her
        /// authored size.</summary>
        internal const float WallBack = 0.36f;
        /// <summary>A wall this near her is one to rest at; no less flat than this over her back (a shelf, a railing,
        /// a trunk are none).</summary>
        internal const float WallWithin = 9f, WallFlat = 0.06f;
        /// <summary>By a wall rather than out on the floor, this often, when there is room for both.</summary>
        internal const double WallChance = 0.65;
        /// <summary>The farthest from the player she sits down.</summary>
        internal const float Far = 10f;

        /// <summary>How far from the player she may be before she comes back, them standing: her strolls'
        /// <paramref name="leash"/>, or, on her way to a rest and in it, where rests are.</summary>
        internal static float Leash(float leash, bool resting) => resting ? Math.Max(leash, Far + 1f) : leash;

        /// <summary>Which of the fit places she takes, by a <paramref name="roll"/> of 0..1: any of them, a near one
        /// more often (each weighs 1 / (2 + its distance)). -1: there is none.</summary>
        internal static int Take(System.Collections.Generic.IReadOnlyList<float> distances, double roll)
        {
            double all = 0;
            foreach (float d in distances) all += 1 / (2.0 + d);
            double left = roll * all;
            for (int i = 0; i < distances.Count; i++)
                if ((left -= 1 / (2.0 + distances[i])) < 0) return i;
            return distances.Count - 1;
        }

        float awayFor, yaw, tilt, x, z, again, own;
        string last; // what she did last, whichever of the tokens
        float? visitSince; // she means to visit their lens: since they had been away this long
        bool haveYaw;

        /// <summary>How long they have been away.</summary>
        internal float AwayFor => awayFor;

        /// <summary>One frame: whether they <paramref name="stand"/>, their view's bearing and how far it
        /// looks up, degrees, and where they are on the ground, in metres of a person's size.</summary>
        internal void Step(float dt, bool stand, float view, float up = 0, float atX = 0, float atZ = 0)
        {
            again = Math.Max(0, again - dt);
            own = Math.Max(0, own - dt);
            if (awayFor < After) visitSince = null;
            if (!stand || !haveYaw || Math.Abs(Off(view, yaw)) > Turned || float.IsNaN(view)
                || Math.Abs(up - tilt) > Turned || (atX - x) * (atX - x) + (atZ - z) * (atZ - z) > Stepped * Stepped)
            {
                awayFor = 0;
                yaw = view;
                tilt = up;
                x = atX;
                z = atZ;
                haveYaw = !float.IsNaN(view);
            }
            else awayFor += dt;
        }

        /// <summary>A stroll is due: what she takes up, by a <paramref name="roll"/> of 0..1.</summary>
        internal Pastime Pick(double roll)
        {
            if (awayFor < After) return Pastime.Stroll;
            if (roll < RestChance) return again > 0 ? Pastime.Stroll : Pastime.Rest;
            return roll < RestChance + OwnChance && awayFor >= OwnAfter && own <= 0 ? Pastime.Own : Pastime.Stroll;
        }

        /// <summary>A rest begins.</summary>
        internal void Began() => again = Every;

        /// <summary>She is at it: a rest, or something of her own. The next one is another, where there is one.</summary>
        internal void Did(string token) => last = token;

        /// <summary>The rests to try for, the first that has a place near them is the one: by a wall before the floor
        /// or not, one that <paramref name="lies"/> or <paramref name="leans"/> or not, as the rolls fell. What she did
        /// last comes after all the others: again only where nothing else has a place. After sitting on the floor: a
        /// wall, else she lies down or warms up, by <paramref name="after"/>, a roll of 0..1
        /// (<see cref="LieAfterSitting"/>; <see cref="Play"/> needs no place).</summary>
        internal string[] Order(bool wallFirst, bool lies, bool leans, double after)
        {
            var walls = leans ? new[] { Lean, Wall } : last == Wall ? new[] { Wall, Lean } : new[] { Wall };
            var order = new System.Collections.Generic.List<string>(walls);
            if (last == Floor)
            {
                if (after < LieAfterSitting) order.Add(Lie);
                order.Add(Play);
                return order.ToArray();
            }
            order.InsertRange(wallFirst ? order.Count : 0, lies ? new[] { Lie, Floor } : new[] { Floor });
            if (order.Remove(last)) order.Add(last);
            return order.ToArray();
        }

        /// <summary>Something of her own is due: whether it is a visit to their lens, by a <paramref name="roll"/> of
        /// 0..1. Once it is, it stays one while she finds no place there, <see cref="VisitWaits"/> long. Not the one
        /// she did last: warmed up last, she tries for their lens long enough for a rest to come between.</summary>
        internal bool Visits(double roll)
        {
            if (visitSince == null && last != Camera && (last == Play || roll < CameraChance)) visitSince = awayFor;
            return visitSince != null && awayFor - visitSince.Value <= VisitWaits + (last == Play ? 2 * Every : 0);
        }

        /// <summary>Something of her own begins.</summary>
        internal void BeganOwn()
        {
            own = OwnEvery;
            visitSince = null;
        }

        static float Off(float a, float b)
        {
            float d = (a - b) % 360f;
            return d > 180f ? d - 360f : d < -180f ? d + 360f : d;
        }
    }
}
