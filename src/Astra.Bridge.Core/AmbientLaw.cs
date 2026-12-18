// SPDX-License-Identifier: MIT
using System;

namespace Astra.Bridge
{
    /// <summary>
    /// Whose ambient lights her: the game's, when its integration gives one now (<c>UseAmbient</c>), else the
    /// scene's, read as the foundation has always read it. Some games darken their world with shaders that read
    /// sky colours of their own, and keep the scene's ambient as bright at night as by day: read from the
    /// scene, she glows in their dark. While a game gives no ambient, the scene's is read exactly as before
    /// and its answer travels unchanged. Plain arithmetic, so the tests run it.
    /// </summary>
    internal static class AmbientLaw
    {
        /// <summary>
        /// The game's ambient when <paramref name="game"/> gives one now, else the scene's. The scene is read
        /// only when the game gave none, and its answer is returned as it came. A game with no ambient of its
        /// own (<paramref name="game"/> null) is never asked.
        /// </summary>
        internal static T Pick<T>(Func<T> game, Func<T> scene, out bool fromGame) where T : class
        {
            var given = game?.Invoke();
            fromGame = given != null;
            return given ?? scene();
        }

        /// <summary>
        /// Which of a Trilight's three colours a surface gets, given <paramref name="up"/>, the y of its unit
        /// normal: 0 (the sky's) facing up, 2 (the ground's) facing down, 1 (the equator's) facing sideways.
        /// This is how Unity lights a Trilight scene's faces.
        /// </summary>
        internal static int Band(double up) => up > 0.5 ? 0 : up < -0.5 ? 2 : 1;

        /// <summary>A game's ambient colour as the foundation can send it: refused (as the integration's
        /// fault) when it is not a finite colour; a negative channel is no light, 0.</summary>
        internal static Vec3 Checked(double r, double g, double b)
        {
            if (!Vec3.Finite(r) || !Vec3.Finite(g) || !Vec3.Finite(b))
                throw new ArithmeticException("the game's ambient colour is not a finite colour");
            return new Vec3(Math.Max(0, r), Math.Max(0, g), Math.Max(0, b));
        }
    }
}
