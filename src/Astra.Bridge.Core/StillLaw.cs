// SPDX-License-Identifier: MIT
namespace Astra.Bridge
{
    /// <summary>
    /// Astra stands still for a moment (a loaded processor) and draws no new picture of her: her last one stays
    /// on the screen, in one pose, wherever she is put. So she is not walked meanwhile: the pose would slide
    /// over the ground.
    /// </summary>
    public sealed class StillLaw
    {
        /// <summary>No new picture for this long, s: Astra stands still. Between two pictures it is a frame or a few.</summary>
        public const float After = 1f;
        /// <summary>How long her last picture is shown without a newer one, s. Longer it is no moment: she is
        /// hidden, and her steps go on, so she is beside the player when Astra draws again.</summary>
        public const float For = 10f;

        int seen;
        float without;

        /// <summary>One frame. True: she stays where she is.</summary>
        /// <param name="shows">She is shown, and there is a picture of her.</param>
        /// <param name="pictures">The running count of pictures taken.</param>
        /// <param name="dt">This frame's length, s. One long frame is the GAME standing still: it counts as a short one.</param>
        public bool Step(bool shows, int pictures, float dt)
        {
            if (!shows || pictures != seen) without = 0;
            else without += dt < 0.1f ? dt : 0.1f;
            seen = pictures;
            return without > After && without <= For;
        }
    }
}
