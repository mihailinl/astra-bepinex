// SPDX-License-Identifier: MIT
using System;

namespace Astra.Bridge
{
    /// <summary>
    /// How much farther off a her made bigger by the player stands. At twice her size an ordinary person's distance
    /// puts her across the player's view (PEAK: at 150 % she filled a doorway). So her personal space and where she
    /// comes along grow with the size the player set. Not with the size the game gives her: a game's distances are
    /// chosen for that one. At 100 % and below nothing changes.
    /// </summary>
    internal static class RoomLaw
    {
        /// <summary>She comes along at most this part of the way to where she is put beside the player: never put
        /// beside them before she has set off.</summary>
        internal const float OfFar = 0.7f;

        /// <summary>She walks beside the player no nearer than her personal space times this.</summary>
        internal const float BesideKeep = 1.15f;

        /// <summary>What her distances are multiplied by at the size <paramref name="size"/> the player set, where she
        /// comes along past <paramref name="start"/> and is put beside them past <paramref name="far"/>. Never
        /// under 1: a game that has the two closer than that keeps them.</summary>
        internal static float Wider(float size, float start, float far)
        {
            if (!(size > 1) || float.IsInfinity(size)) return 1;
            if (start > 0 && start * size > OfFar * far) size = OfFar * far / start;
            return size > 1 ? size : 1;
        }

        /// <summary>How far she strolls about the player: as much farther out as her personal space is, so that the
        /// ground she strolls on is as wide as ever. 0 stays 0 (she does not stroll).</summary>
        internal static float Roam(float roam, float keep, float wider) => roam > 0 ? roam + keep * (wider - 1) : roam;

        /// <summary>How far from the player her place beside them is as they walk: <paramref name="trip"/>, or with a
        /// wall before it (a corridor, a small room) the one she has at 100 %. A place behind the wall would send
        /// her the way round into the next room.</summary>
        internal static float Beside(float trip, float wider, bool walled) => walled && wider > 1 ? trip / wider : trip;
    }
}
