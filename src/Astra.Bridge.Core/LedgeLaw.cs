// SPDX-License-Identifier: MIT
using System;

namespace Astra.Bridge
{
    /// <summary>
    /// Where she walks along with the player when the ground ends beside them (a path along a cliff, a bridge, a
    /// narrow ledge; the farther off she stands, the sooner): her place beside them, else nearer to them, else behind
    /// them on their own tracks, and from there on their other side if the ground goes on there. Where there is
    /// ground at her place it stays exactly what it was. What counts as ground is the follower's to say, by her
    /// feet's own steps (<see cref="FootingLaw.StepDown"/>); no Unity here, so the tests run it.
    /// <para>To a worse place she goes at once, to a better one only when it has been there for
    /// <see cref="BackAfter"/>, so a ragged edge does not have her step in and out. She changes sides only from
    /// behind them, never across their way, and not twice within <see cref="SideAfter"/>.</para>
    /// </summary>
    internal sealed class LedgeLaw
    {
        /// <summary>The ground is looked at every this many seconds.</summary>
        internal const float LookEvery = 0.25f;
        /// <summary>A better place has been there this long before she takes it.</summary>
        internal const float BackAfter = 1f;
        /// <summary>She stays on a side she changed to at least this long.</summary>
        internal const float SideAfter = 6f;

        internal enum Place { Beside, Near, Behind }

        /// <summary>Where she walks now.</summary>
        internal Place At { get; private set; }

        float lookIn, sinceLook, betterFor, sinceSide = SideAfter;

        /// <summary>She sets off after them anew, or was put somewhere.</summary>
        internal void Reset()
        {
            At = Place.Beside;
            lookIn = sinceLook = betterFor = 0;
            sinceSide = SideAfter;
        }

        /// <summary>One frame: whether to <see cref="Look"/> now. Not while the player is in the air
        /// (<paramref name="grounded"/> false): what is beside them is measured from ground they stand on, and until
        /// they are on it again she walks where she did.</summary>
        internal bool Due(float dt, bool grounded)
        {
            lookIn -= dt;
            sinceLook += dt;
            sinceSide += dt;
            if (lookIn > 0 || !grounded) return false;
            lookIn = LookEvery;
            return true;
        }

        /// <summary>
        /// A look. <paramref name="ground"/>(other side, nearer): whether the ground goes on from the player to that
        /// place. <paramref name="tucked"/>: she is behind them, in their tracks. True when she changes sides.
        /// </summary>
        internal bool Look(Func<bool, bool, bool> ground, bool tucked)
        {
            // (A long jump of theirs is no time a place has been there.)
            float passed = Math.Min(sinceLook, 2 * LookEvery);
            sinceLook = 0;
            var best = ground(false, false) ? Place.Beside : ground(false, true) ? Place.Near : Place.Behind;
            bool other = false;
            if (best == Place.Behind && sinceSide >= SideAfter)
            {
                best = ground(true, false) ? Place.Beside : ground(true, true) ? Place.Near : Place.Behind;
                other = best != Place.Behind;
                // Her own side is gone, whatever there is on the other: behind them first.
                if (other && At != Place.Behind)
                {
                    At = Place.Behind;
                    betterFor = 0;
                    return false;
                }
            }
            if (best >= At)
            {
                At = best;
                betterFor = 0;
                return false;
            }
            betterFor += passed;
            if (betterFor < BackAfter - 1e-4f || (other && !tucked)) return false;
            At = best;
            betterFor = 0;
            if (other) sinceSide = 0;
            return other;
        }

        /// <summary>How near the player her nearest place beside them is: just outside her personal space
        /// (<paramref name="keep"/>, as wide as it is at the size the player set), never farther than
        /// <paramref name="trip"/>. Not as near as at 100 %, as before a wall (<see cref="RoomLaw.Beside"/>): no step
        /// of hers goes toward the player in that space, so she would slide round it, out to the edge, and here no
        /// wall holds her.</summary>
        internal static float Nearest(float trip, float keep) => Math.Min(trip, Math.Max(keep * RoomLaw.BesideKeep, 1f));
    }
}
