// SPDX-License-Identifier: MIT
using System;

namespace Astra.Bridge
{
    /// <summary>
    /// Her way round a body the physics moves (a cart, a crate) that holds her up while she follows you:
    /// a step aside along it, then the way to you asked again; her puff only when the steps aside got her
    /// nowhere. A path map leaves such a body out, so the way she walks led straight into it, and she
    /// was put near you in her puff after two seconds pressed against it (R.E.P.O., live check
    /// 2026-12-14: "held up … against a cart's body", you 7 m away). Plain arithmetic with no Unity, so
    /// the tests run it; the stock follower keeps one (<c>Astra.Unity.FollowBrain</c>).
    /// </summary>
    internal sealed class Detour
    {
        /// <summary>Held up this long against a moving body: she steps aside.</summary>
        internal const float After = 0.6f;
        /// <summary>A step aside lasts this long at most…</summary>
        internal const float StepFor = 0.8f;
        /// <summary>…or this far, metres.</summary>
        internal const float Step = 1f;
        /// <summary>Her pace stepping aside (a walk).</summary>
        internal const float Speed = 1.4f;
        /// <summary>Steps aside for one hold-up; after them, held up as long as ever, her puff.</summary>
        internal const int Tries = 2;
        /// <summary>Not held up this long: a new hold-up has its steps aside again.</summary>
        internal const float Clear = 1.5f;
        /// <summary>How much of a step aside backs off the body (the rest goes along it): scraping along it,
        /// her capsule was held up by its edge again.</summary>
        internal const float BackOff = 0.35f;

        int tries;
        float left, gone, clearFor;

        /// <summary>A step aside under way.</summary>
        internal bool Active => left > 0;
        /// <summary>This hold-up's steps aside are used up.</summary>
        internal bool Spent => tries >= Tries;
        /// <summary>Its direction, horizontal, unit length.</summary>
        internal float X { get; private set; }
        internal float Z { get; private set; }

        internal void Reset()
        {
            tries = 0;
            left = gone = clearFor = 0;
            X = Z = 0;
        }

        /// <summary>
        /// The two ways aside from a body whose face's normal is (<paramref name="nx"/>, <paramref name="nz"/>),
        /// pointing from it to her, horizontal: along the face, backing off it a little. The first is the one
        /// nearer the way to you (<paramref name="tx"/>, <paramref name="tz"/>); false for no normal.
        /// </summary>
        internal static bool Sides(float nx, float nz, float tx, float tz,
            out float ax, out float az, out float bx, out float bz)
        {
            ax = az = bx = bz = 0;
            float n = (float)Math.Sqrt(nx * nx + nz * nz);
            if (n < 1e-4f) return false;
            nx /= n;
            nz /= n;
            // Along the face: the normal turned a quarter each way.
            float lx = -nz, lz = nx;
            if (lx * tx + lz * tz < 0)
            {
                lx = -lx;
                lz = -lz;
            }
            Aside(lx, lz, nx, nz, out ax, out az);
            Aside(-lx, -lz, nx, nz, out bx, out bz);
            return true;
        }

        static void Aside(float lx, float lz, float nx, float nz, out float x, out float z)
        {
            x = lx + BackOff * nx;
            z = lz + BackOff * nz;
            float m = (float)Math.Sqrt(x * x + z * z);
            x /= m;
            z /= m;
        }

        /// <summary>A step aside in (<paramref name="x"/>, <paramref name="z"/>); false once the hold-up's
        /// steps are spent.</summary>
        internal bool Begin(float x, float z)
        {
            if (Spent) return false;
            tries++;
            left = StepFor;
            gone = 0;
            X = x;
            Z = z;
            return true;
        }

        /// <summary>
        /// One frame: <paramref name="moved"/> metres she went, and whether she is held up now. True the frame
        /// a step aside ends (its time or its length gone): the way to you is then asked again.
        /// </summary>
        internal bool Tick(float dt, float moved, bool heldUp)
        {
            clearFor = heldUp ? 0 : clearFor + dt;
            if (!Active)
            {
                if (clearFor >= Clear) tries = 0;
                return false;
            }
            left -= dt;
            gone += moved;
            if (left > 0 && gone < Step) return false;
            left = 0;
            return true;
        }
    }
}
