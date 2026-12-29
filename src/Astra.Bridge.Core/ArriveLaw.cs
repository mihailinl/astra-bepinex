// SPDX-License-Identifier: MIT
namespace Astra.Bridge
{
    /// <summary>
    /// Where she may appear beside the player. In a place too small for her (a closed lift a level starts in) there was
    /// no spot, and she was put at the player's own feet: the camera stood inside her, her legs across the whole view,
    /// until they walked off. So the first time she waits for room, unseen; then a nearer place will do where they do
    /// not see it; and only in the end, their own feet: in a game whose floor is not found at all she must still come.
    /// </summary>
    internal static class ArriveLaw
    {
        /// <summary>She waits this long for room for one of her size, seconds: a lift's ride...</summary>
        internal const float WaitsFor = 15f;

        /// <summary>...and is put at the player's feet, as there is no other place, after this long.</summary>
        internal const float FeetAfter = 20f;

        /// <summary>How often a place is looked for while she waits, seconds (ten rays or more a time).</summary>
        internal const float AskEvery = 0.25f;

        /// <summary>No floor even under the player for this long, seconds: this game's floor is not found (or they
        /// fall), so there is no room to wait for.</summary>
        internal const float FloorlessFor = 3f;

        /// <summary>Without a player this long, seconds, they were somewhere else (a menu, a load), not blinked out.</summary>
        internal const float GoneFor = 1f;

        /// <summary>Who the player is to her when they are there again.</summary>
        internal enum Arrival
        {
            /// <summary>Who they were: she goes on, and comes back to them as ever.</summary>
            Same,
            /// <summary>They may be somewhere new: if she is far from them now, she comes as the first time.</summary>
            NewIfFar,
            /// <summary>Another level: she comes as the first time.</summary>
            New,
        }

        /// <summary>The player is there: in a scene she has not seen (<paramref name="newScene"/>), after
        /// <paramref name="gone"/> seconds without one. A level started again from the menu is one: she still stood
        /// where the last one ended, came back to the player at once, and in the closed lift that was at their feet.
        /// A scene that changes around a player who stays (a ship that lands) moves nobody.</summary>
        internal static Arrival Of(bool newScene, float gone) =>
            gone > GoneFor ? (newScene ? Arrival.New : Arrival.NewIfFar) : newScene ? Arrival.NewIfFar : Arrival.Same;

        /// <summary>One distance she is looked a place for at.</summary>
        internal readonly struct Try
        {
            /// <summary>How far from the player.</summary>
            internal readonly float Distance;
            /// <summary>Only behind them, out of a first-person view.</summary>
            internal readonly bool Behind;

            internal Try(float distance, bool behind)
            {
                Distance = distance;
                Behind = behind;
            }
        }

        /// <summary>The distances to look at, the best first, when she has waited <paramref name="waited"/> seconds:
        /// <paramref name="distance"/>, else the edge of her personal space (<paramref name="keep"/>); both are her
        /// size's, <paramref name="wider"/> times those at 100 %. Nearer than that, big as she is, she does not fit in
        /// the view: at once only for one who has been here already (<paramref name="again"/>: she comes back to the
        /// player, and waiting would leave her behind), else once she has waited, and behind them.</summary>
        internal static Try[] Tries(float distance, float keep, float wider, float waited, bool again)
        {
            bool small = wider > 1 && (again || waited >= WaitsFor);
            var tries = new Try[small ? 4 : 2];
            tries[0] = new Try(distance, false);
            tries[1] = new Try(keep, false);
            if (small)
            {
                tries[2] = new Try(distance / wider, !again);
                tries[3] = new Try(keep / wider, !again);
            }
            return tries;
        }

        /// <summary>With no place found: whether she is put at the player's own feet now (else she waits on).
        /// <paramref name="floorless"/>: how long there has been no floor under the player either.</summary>
        internal static bool Feet(float waited, bool again, float floorless) =>
            again || waited >= FeetAfter || floorless >= FloorlessFor;
    }
}
