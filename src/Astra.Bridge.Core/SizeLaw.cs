// SPDX-License-Identifier: MIT
using System;

namespace Astra.Bridge
{
    /// <summary>
    /// Her size in a game's world: what the game gives her, times what the player set in Astra. Plain arithmetic on
    /// purpose: it runs every frame in every game, and an IL2CPP game may have been built without a method of
    /// Unity's own that it never calls itself (<c>Mathf.MoveTowards</c>, <c>Vector2.magnitude</c>); she would be
    /// gone for the session.
    /// </summary>
    internal static class SizeLaw
    {
        /// <summary>The sizes the player's slider in Astra has.</summary>
        internal const float Smallest = 0.5f, Largest = 2f;

        /// <summary>The size an engine named: held to the slider's; what is no size is 1.</summary>
        internal static float Said(double size) =>
            size > 0 && !double.IsInfinity(size) ? (float)Math.Min(Math.Max(size, Smallest), Largest) : 1f;

        /// <summary>A scale from a config or an integration: 0, less or no number is "not set", her own size.</summary>
        internal static float Configured(float scale) => scale > 0 && !float.IsInfinity(scale) ? scale : 1f;

        /// <summary><paramref name="now"/> on its way to <paramref name="to"/>, by at most
        /// <paramref name="perSecond"/> of the larger of the two in a second.</summary>
        internal static float Toward(float now, float to, float perSecond, float dt)
        {
            float step = Math.Max(now, to) * perSecond * dt;
            return to > now ? Math.Min(now + step, to) : Math.Max(now - step, to);
        }

        /// <summary>The two together, held to what the engine draws.</summary>
        internal static float Of(float game, float players) => Math.Min(Math.Max(game * players, 0.05f), 20f);
    }
}
