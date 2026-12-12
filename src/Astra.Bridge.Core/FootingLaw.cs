// SPDX-License-Identifier: MIT
namespace Astra.Bridge
{
    /// <summary>
    /// The law of her HEIGHT while something walks her: she stays on the ground under her, steps up and
    /// down what a person steps up and down, and past that falls with gravity until she lands. Plain
    /// arithmetic with no Unity, so the tests run it; <c>Astra.Sdk.Footing</c> asks the game's physics
    /// for the ground and keeps one of these per body (the stock follower's and any brain's that walks
    /// her itself).
    /// <para>Why one law (PEAK, 2026-12-12: on a plateau of basalt columns she fell into the cracks
    /// between them and was put back in her puff after 3 s «in the air»; Lethal Company the same day:
    /// a drop off a ledge was a cut, never a fall). The follower and each integration's brain kept their
    /// own height; here is the one the follower keeps, for every brain.</para>
    /// </summary>
    internal static class FootingLaw
    {
        /// <summary>Metres per second², down.</summary>
        internal const float Gravity = 9.81f;
        /// <summary>Falling this long she is airborne (her animations show a fall): a step down a stair
        /// is no fall.</summary>
        internal const float AirborneAfter = 0.12f;
        /// <summary>The highest step she takes in a frame (a stair, a kerb); higher is a wall.</summary>
        internal const float StepUp = 0.45f;
        /// <summary>The deepest step down she walks; deeper, she falls.</summary>
        internal const float StepDown = 0.6f;

        /// <summary>
        /// One frame of her height.
        /// <paramref name="y"/>: her height now (after anything that carries her moved her);
        /// <paramref name="ground"/>: the ground under her, found from <c>y + stepUp</c> down
        /// (<see cref="float.NaN"/>: none within the look); <paramref name="path"/>: the height to keep
        /// when there is none and <paramref name="hold"/> (a path that knows its height — a navigation
        /// mesh), where without <paramref name="hold"/> she falls (nothing below her at all).
        /// <paramref name="fall"/> (m/s, negative down) and <paramref name="air"/> (seconds falling) are the
        /// body's own, carried from frame to frame. <paramref name="landed"/>: she came down this frame.
        /// Returns her new height.
        /// </summary>
        internal static float Step(float y, float ground, float path, bool hold, float stepUp, float stepDown, float dt,
            ref float fall, ref float air, out bool landed)
        {
            landed = false;
            if (dt <= 0) return y;
            if (float.IsNaN(ground) || ground > y + stepUp + 1e-4f)
            {
                if (hold)
                {
                    fall = 0;
                    air = 0;
                    return path;
                }
                return Drop(y, dt, ref fall, ref air);
            }
            // Walking: on the ground under her, a step up or down away.
            if (air <= 0 && fall >= 0 && ground >= y - stepDown)
                return ground;
            // A drop deeper than a step, or a fall under way: gravity, until the ground is reached.
            float next = Drop(y, dt, ref fall, ref air);
            if (next > ground) return next;
            landed = true;
            fall = 0;
            air = 0;
            return ground;
        }

        /// <summary>Falling: she is airborne past <see cref="AirborneAfter"/>.</summary>
        internal static bool Airborne(float air) => air > AirborneAfter;

        static float Drop(float y, float dt, ref float fall, ref float air)
        {
            fall -= Gravity * dt;
            air += dt;
            return y + fall * dt;
        }
    }
}
