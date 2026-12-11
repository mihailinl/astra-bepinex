// SPDX-License-Identifier: MIT
using System;

namespace Astra.Bridge
{
    /// <summary>
    /// The law of her GAIT: how a person speeds up, slows down and turns, the same in every game
    /// (astra-reshade's runners/redengine/common/follow.hpp, its runners/unreal AstraUE). Plain
    /// arithmetic in the horizontal plane (x, z) with no Unity, so the tests run it; its face for an
    /// integration is <c>Astra.Sdk.Gait</c>, and the stock follower walks by it.
    /// The owner, 2026-12-06: «разгоняется она очень не естественно, вместо того чтобы плавно
    /// разгоняться когда отстаёт, она делает это очень быстро, лишь бы как можно скорее догнать …
    /// слишком большую скорость развивает, и это касается всех игр» — her velocity used to ease toward
    /// yours plus 1.2× the gap at 10 units/s², which took her from a stand to MaxSpeed in 0.7 s.
    /// </summary>
    internal static class GaitLaw
    {
        /// <summary>Speeding up at most: 1.5 + 0.22 per unit/s of the speed she is after, 3 at most
        /// (a walk picks up gently, a sprint after a runner harder).</summary>
        internal const float Accel = 1.5f, AccelPer = 0.22f, AccelTop = 3f;
        /// <summary>Slowing down at most (a person stops quicker than she sets off).</summary>
        internal const float Brake = 4.5f;
        /// <summary>How fast that change comes in: gently as she sets off (no jolt), quicker into a stop.</summary>
        internal const float JerkUp = 8f, JerkDown = 15f;
        /// <summary>The speed she wants is closed over about this long.</summary>
        internal const float SpeedTau = 0.6f;
        /// <summary>A turn at speed is an arc: her heading turns at most Lateral / speed, TurnMax from a
        /// stand (radians per second).</summary>
        internal const float Lateral = 4f, TurnMax = 4f;
        /// <summary>Wanting to stand, she stops below this (the ramp's tail alone crept on at
        /// millimetres a second for seconds).</summary>
        internal const float StopSnap = 0.02f;
        /// <summary>She slows into where she stops, gently, from this far ahead (units/s²).</summary>
        internal const float Arrive = 1.5f;

        /// <summary>One step of her gait toward the velocity she wants (<paramref name="wantX"/>,
        /// <paramref name="wantZ"/>): her <paramref name="heading"/> (radians, from +x toward +z) turns at
        /// most Lateral / speed (TurnMax from a stand), she slows into a sharp turn, and her
        /// <paramref name="speed"/> changes at most Accel up and Brake down, that change
        /// (<paramref name="change"/>, units/s²) coming in at JerkUp / JerkDown — never past the speed
        /// she wants on her way to it.</summary>
        internal static void Step(ref float heading, ref float speed, ref float change, float wantX, float wantZ, float dt)
        {
            float wantMag = (float)Math.Sqrt(wantX * wantX + wantZ * wantZ);
            float spWant = 0;
            if (wantMag > 1e-3f)
            {
                float err = Wrap((float)Math.Atan2(wantZ, wantX) - heading);
                float rate = Math.Min(TurnMax, Lateral / Math.Max(speed, 1e-3f)) * dt;
                float turn = Clamp(err, -rate, rate);
                heading += turn;
                err -= turn;
                spWant = wantMag * Clamp((float)Math.Cos(err), 0, 1);
            }
            float aWant = Clamp((spWant - speed) / SpeedTau, -Brake, Math.Min(AccelTop, Accel + AccelPer * spWant));
            change += Clamp(aWant - change, -JerkDown * dt, JerkUp * dt);
            float sp = speed + change * dt;
            // never past the speed she wants on her way to it (the ramp's own lag)
            if ((change > 0 && speed <= spWant && sp > spWant) || (change < 0 && speed >= spWant && sp < spWant))
            {
                sp = spWant;
                change = 0;
            }
            if (sp <= 0)
            {
                sp = 0;
                change = Math.Max(change, 0);
            }
            if (spWant <= 0 && sp < StopSnap)
            {
                sp = 0;
                change = 0;
            }
            speed = sp;
        }

        /// <summary>The speed she slows into a stop <paramref name="left"/> units on at: Arrive's, begun
        /// her gait's own lag (SpeedTau) earlier — from the plain law she still walked ~0.7 where a
        /// stroll ended and ran 0.3–0.5 past it (2026-12-06).</summary>
        internal static float ArriveSpeed(float speed, float left) =>
            (float)Math.Sqrt(2 * Arrive * Math.Max(0, left - speed * SpeedTau));

        /// <summary>An angle brought into (−π, π]: the shorter way round.</summary>
        internal static float Wrap(float a)
        {
            const float Turn = (float)(2 * Math.PI);
            a -= (float)Math.Floor(a / Turn) * Turn;
            return a > Math.PI ? a - Turn : a;
        }

        static float Clamp(float v, float lo, float hi) => v < lo ? lo : v > hi ? hi : v;
    }
}
