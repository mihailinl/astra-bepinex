// SPDX-License-Identifier: MIT
using System;

namespace Astra.Bridge
{
    /// <summary>
    /// How she stands about (the stock follower's Idle): when she turns to you, and how long she looks at you
    /// before she strolls off. Here, away from UnityEngine, so that a test plays a stand through with her gait
    /// (<see cref="GaitLaw"/>).
    /// </summary>
    internal static class StandLaw
    {
        /// <summary>She turns to you once you are this far off her facing, degrees: sooner near you (you came up to
        /// her), later farther off...</summary>
        internal const float TurnNear = 12f, TurnFar = 35f;

        /// <summary>...and all the way round, to under this: stopping at the threshold had her turn again at your
        /// every step, left and right (PEAK).</summary>
        internal const float TurnDone = 3f;

        /// <summary>Turned to you, she looks at you at least this long (seconds) before she strolls off. A stroll
        /// due the moment after a turn to you set off the same way round from where the turn left her: the two were
        /// one turn of 200–310° in a second or so, and her body turned it all.</summary>
        internal const float LookBeforeStroll = 1.2f;

        /// <summary>A stroll's pace, of her own metres a second (times her size in the game): an unhurried walk about
        /// a person who stands, the same in every game, drawn anew for each stroll. Up to 1.3 the fastest of them
        /// looked hurried beside the rest.</summary>
        internal const float StrollSlowest = 0.9f, StrollFastest = 1.1f;

        /// <summary>She stands this long between strolls, seconds: at 3 to 8 she was walking about half of the time,
        /// never at rest beside a person who stood.</summary>
        internal const float PauseShortest = 10, PauseLongest = 20;

        /// <summary>The player stopped: she walks up to where she stands beside them at this pace, faster by
        /// <see cref="WalkUpPerUnit"/> a unit past <see cref="WalkUpFrom"/>, at most <see cref="WalkUpFastest"/>.
        /// Of her own metres, as <see cref="StrollSlowest"/>.</summary>
        internal const float WalkUpSlowest = 0.55f, WalkUpPerUnit = 0.35f, WalkUpFrom = 0.45f, WalkUpFastest = 1.7f;

        /// <summary>With more than this many of her own metres to go (you ran and stopped, she is far behind) she
        /// comes faster again, <see cref="WalkUpPerUnit"/> a unit past it, a jog of <see cref="WalkUpFarFastest"/> at
        /// most: at a walk the whole way, 18 metres were 14 s of waiting for her. The last metres are the walk.</summary>
        internal const float WalkUpFar = 6f, WalkUpFarFastest = 3.8f;

        /// <summary>Her pace walking up to a player who stands, units/s: <paramref name="left"/> units to go, her own
        /// metre <paramref name="metre"/> units long.</summary>
        internal static float WalkUp(float left, float metre) =>
            Math.Min(metre * WalkUpFarFastest,
                Math.Min(metre * WalkUpFastest, metre * WalkUpSlowest + Math.Max(0, left - metre * WalkUpFrom) * WalkUpPerUnit)
                + Math.Max(0, left - metre * WalkUpFar) * WalkUpPerUnit);

        /// <summary>A stroll's way keeps this far outside your personal space, units.</summary>
        internal const float StrollClear = 0.2f;

        /// <summary>The nearest the leg from (<paramref name="ax"/>, <paramref name="az"/>) to
        /// (<paramref name="bx"/>, <paramref name="bz"/>) comes to (<paramref name="px"/>, <paramref name="pz"/>).</summary>
        internal static float Nearest(float ax, float az, float bx, float bz, float px, float pz)
        {
            float dx = bx - ax, dz = bz - az;
            float l2 = dx * dx + dz * dz;
            float t = l2 > 1e-8f ? Math.Max(0, Math.Min(1, ((px - ax) * dx + (pz - az) * dz) / l2)) : 0;
            float x = ax + dx * t - px, z = az + dz * t - pz;
            return (float)Math.Sqrt(x * x + z * z);
        }

        /// <summary>A stroll's way, its <paramref name="nearest"/> to you, keeps clear of you: never nearer than
        /// <paramref name="keep"/> (your personal space) and <see cref="StrollClear"/>, nor, from nearer than that,
        /// nearer than she stands now (<paramref name="startApart"/>: she walks off or round, never closer). Why: a
        /// spot out of your personal space on your far side had its way through it, and on that way what her
        /// steps took toward you was taken off each frame: she slid round you sideways, her stride cut.</summary>
        internal static bool StrollKeepsClear(float nearest, float startApart, float keep) =>
            nearest >= Math.Min(startApart, keep + StrollClear) - 0.05f;

        /// <summary>Filmed from behind you, a stroll ends where you see her: within this many degrees of the camera's
        /// line to you (in a 16:9 picture whole), no nearer the camera than this, units...</summary>
        internal const float LensIn = 35f, LensNear = 2f;

        /// <summary>...nor, farther off than you, behind your own back: this far to either side of the camera's line to
        /// you, at your distance from it, you cover her, units...</summary>
        internal const float LensHides = 0.7f;

        /// <summary>...and its way keeps this far off the camera. A camera nearer you than this is your own eyes, or
        /// pressed to your back by a wall: the rule is off.</summary>
        internal const float LensClear = 1.1f;

        /// <summary>Her chest over her feet, sitting and standing, at her authored size: what the camera has to see of her
        /// where she rests or strolls to.</summary>
        internal const float ChestSitting = 0.6f, ChestStanding = 1.2f;

        /// <summary>Every spot of a stroll is covered from the camera: she goes to one only when you do not see her where
        /// she is either (she is off the picture, or something covers her there). Else she stays in sight.</summary>
        internal static bool GoesCovered(bool inPicture, bool clear) => !(inPicture && clear);

        /// <summary>Whether you are filmed from off yourself: the camera this far off you across the ground.</summary>
        internal static bool Filmed(float lensToYou) => lensToYou >= LensClear;

        /// <summary>Whether a stroll may end at (<paramref name="x"/>, <paramref name="z"/>): the camera, at
        /// (<paramref name="lx"/>, <paramref name="lz"/>) and looking at you at (<paramref name="px"/>,
        /// <paramref name="pz"/>), has her in its picture there. Always, when it is your own eyes (<see cref="Filmed"/>):
        /// there you turn your head. Without it she strolled off behind the camera and stood there, out of sight
        /// (The Witcher 3: every sixth moment of standing), or right behind the player's back.</summary>
        internal static bool StrollInPicture(float lx, float lz, float px, float pz, float x, float z)
        {
            float ax = px - lx, az = pz - lz, l = (float)Math.Sqrt(ax * ax + az * az);
            if (!Filmed(l)) return true;
            float dx = x - lx, dz = z - lz, d = (float)Math.Sqrt(dx * dx + dz * dz);
            float along = (dx * ax + dz * az) / l;
            if (along > l && Math.Abs(dx * az - dz * ax) / along < LensHides) return false;
            return d >= LensNear && along / d >= (float)Math.Cos(LensIn * Math.PI / 180);
        }

        /// <summary>A stroll's way, its <paramref name="nearest"/> to the camera, keeps off it: no nearer than
        /// <see cref="LensClear"/>, or than she stands now (<paramref name="startApart"/>).</summary>
        internal static bool StrollClearsLens(float nearest, float startApart) =>
            nearest >= Math.Min(startApart, LensClear) - 0.05f;

        /// <summary>Whether she may rest at (<paramref name="x"/>, <paramref name="z"/>), walking there from
        /// (<paramref name="hx"/>, <paramref name="hz"/>): where a stroll may end (<see cref="StrollInPicture"/>), and
        /// not past the camera on the way. A rest is long: off the picture's edge she was gone until you moved.</summary>
        internal static bool RestInPicture(float lx, float lz, float px, float pz, float hx, float hz, float x, float z)
        {
            if (!StrollInPicture(lx, lz, px, pz, x, z)) return false;
            float ax = px - lx, az = pz - lz, sx = hx - lx, sz = hz - lz;
            return !Filmed((float)Math.Sqrt(ax * ax + az * az))
                || StrollClearsLens(Nearest(hx, hz, x, z, lx, lz), (float)Math.Sqrt(sx * sx + sz * sz));
        }

        /// <summary>Through your own eyes: once you have stood this long, your view still, seconds, she rests where you see
        /// her, and comes into your picture if she is out of it (a stroll goes where you see her from the first)...</summary>
        internal const float FramedAfter = 10f;

        /// <summary>...within this part of the picture's half, to a side: the whole of her, not an elbow. No narrower
        /// and no wider than these, degrees (a scope; a picture so wide that its side is no place to look at).</summary>
        internal const float FramedPart = 0.8f, FramedLeast = 15f, FramedMost = 45f;

        /// <summary>How many spots of a stroll are looked at in the picture, and how many ways to them asked, before any
        /// other will do, when she stands outside it: you look at a wall, and there is no place before you.</summary>
        internal const int FramedLooks = 6, FramedAsks = 2;

        /// <summary>How far to a side of the middle she is still in the picture, degrees, by the lens's
        /// <paramref name="fov"/> (top to bottom, degrees) and the picture's <paramref name="aspect"/>.</summary>
        internal static float Frame(float fov, float aspect)
        {
            return Math.Max(FramedLeast, Math.Min(FramedMost, Side(fov, aspect) * FramedPart));
        }

        /// <summary>How far to a side of the middle she is out of the picture: half way from where her strolls end
        /// (<paramref name="half"/>) to the picture's own side. At one line your breath moved it past her and back.</summary>
        internal static float Outside(float half, float fov, float aspect) => Math.Max(half + 2, (half + Side(fov, aspect)) / 2);

        /// <summary>From the picture's middle to its side, degrees.</summary>
        static float Side(float fov, float aspect) =>
            (float)(Math.Atan(Math.Tan(Math.Max(1f, Math.Min(fov, 170f)) * Math.PI / 360) * Math.Max(aspect, 0.1f)) * 180 / Math.PI);

        /// <summary>You stand, your view still, and she is out of the picture: she does not wait her pause out, she comes
        /// into it (<see cref="After"/>, seconds). No way into it after <see cref="Tries"/> (you look at a wall): her
        /// usual strolls and pauses, until you look elsewhere or she is in it.</summary>
        internal struct Into
        {
            internal const float After = 1f;
            internal const int Tries = 6;
            int tried;

            /// <summary>One frame: whether she is to come into it now.</summary>
            internal bool Step(bool watched, bool outside)
            {
                if (!watched || !outside) tried = 0;
                return watched && outside && tried < Tries;
            }

            /// <summary>She looked for a way into it, whether she found one or not.</summary>
            internal void Tried() => tried++;
        }

        /// <summary>No way leads straight into the picture (you stand between): a spot at (<paramref name="x"/>,
        /// <paramref name="z"/>) is a step round you toward it, this much nearer where the lens looks than she is at
        /// (<paramref name="hx"/>, <paramref name="hz"/>).</summary>
        internal static bool ComesRound(float lx, float lz, float vx, float vz, float hx, float hz, float x, float z) =>
            OffView(lx, lz, vx, vz, x, z) <= OffView(lx, lz, vx, vz, hx, hz) - 20;

        /// <summary>How far to a side of where the lens looks, degrees over the ground.</summary>
        static double OffView(float lx, float lz, float vx, float vz, float x, float z)
        {
            double dx = x - lx, dz = z - lz;
            return Math.Abs(Math.Atan2(dx * vz - dz * vx, dx * vx + dz * vz)) * 180 / Math.PI;
        }

        /// <summary>Whether (<paramref name="x"/>, <paramref name="z"/>) is within <paramref name="half"/> degrees of
        /// where the lens at (<paramref name="lx"/>, <paramref name="lz"/>) looks, (<paramref name="vx"/>,
        /// <paramref name="vz"/>) over the ground.</summary>
        internal static bool InFrame(float lx, float lz, float vx, float vz, float x, float z, float half)
        {
            float dx = x - lx, dz = z - lz;
            double d = Math.Sqrt((double)dx * dx + dz * dz) * Math.Sqrt((double)vx * vx + vz * vz);
            return d > 1e-6 && (dx * vx + dz * vz) / d >= Math.Cos(half * Math.PI / 180);
        }

        /// <summary>Whether she turns to you this frame, standing: you are <paramref name="off"/> degrees off her
        /// facing, <paramref name="near"/> her or not; <paramref name="lookingAround"/> (after a stroll) she does not
        /// start.</summary>
        internal static bool Turning(bool turning, float off, bool near, bool lookingAround) =>
            turning ? !(off < TurnDone) : off > (near ? TurnNear : TurnFar) && !lookingAround;

        /// <summary>How much longer (seconds) a stroll that is due waits: she last turned to you
        /// <paramref name="sinceTurned"/> seconds ago.</summary>
        internal static float StrollWait(float sinceTurned) =>
            sinceTurned >= LookBeforeStroll || !(sinceTurned >= 0) ? 0 : LookBeforeStroll - sinceTurned;
    }
}
