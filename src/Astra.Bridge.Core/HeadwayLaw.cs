// SPDX-License-Identifier: MIT
using System;

namespace Astra.Bridge
{
    /// <summary>
    /// The law of her being HELD UP: over the last seconds she wanted to go, did her steps take her the
    /// way she stepped? Plain arithmetic in the horizontal plane with no Unity, so the tests run it; the
    /// stock follower keeps one (<c>Astra.Unity.FollowBrain</c>): held up while she follows, she appears
    /// near you in her puff; while she strolls, the stroll ends; with no way to you (a path hint), she
    /// goes at once.
    /// <para>Why a window and not a frame (PEAK: she stopped in a bush and stood
    /// there until you were past the teleport distance; R.E.P.O. the same). The old rule asked each
    /// frame whether she moved less than a tenth of her step and started again from nothing the first
    /// frame she did not: in a bush she shuffles sideways along its branches, and any shuffle faster
    /// than ~6 cm/s reset it every few frames (foundation 0.11.0). In 0.10.0 it never fired at all
    /// above 20 frames a second: her step was built from what she moved the frame before, so against
    /// anything it was 10·dt, under its own 0.5 floor.</para>
    /// <para>What counts is her HEADWAY: how far she got along the way she stepped (her gait's step,
    /// before what stops it), against how far that step meant. A wall gives none; a bush's sideways
    /// shuffle none; walking into a wall at a slant, along it, some. Her own gait is the yardstick, not
    /// the way she wants to go nor how near you she gets: as her gait sets off or turns she steps
    /// little and is asked for little, and beside a walking player (the distance to you stays the
    /// same) or behind one who outruns her (it grows) she makes all the way she steps.</para>
    /// </summary>
    internal sealed class Headway
    {
        /// <summary>Held up this long while she follows: she appears near you (her puff).</summary>
        internal const float TeleportAfter = 2f;
        /// <summary>Held up this long with no way to you (a path hint said so): she goes at once.</summary>
        internal const float NoWayAfter = 0.25f;
        /// <summary>Held up this long on a stroll: the stroll ends.</summary>
        internal const float StrollEndsAfter = 0.5f;
        /// <summary>Less than this share of the way her steps meant is no headway.</summary>
        internal const float Share = 0.25f;
        /// <summary>She means to go only when she wants to go this fast (units/s); below it she is
        /// arriving or standing, and the count starts again. Under PathLaw's slowest corner (0.5), so a
        /// sharp turn at a door is counted through.</summary>
        internal const float Meaning = 0.3f;
        /// <summary>A window her gait stepped less than this much in, per second, says nothing (she
        /// was turning on the spot to set off).</summary>
        internal const float LeastPace = 0.1f;
        /// <summary>She leans into what stops her at this speed (units/s) and builds no more.</summary>
        internal const float LeanSpeed = 0.5f;

        /// <summary>Her own metre in units (<c>Astra.Sdk.FrameContext.OwnPace</c>), 1 at most: smaller than herself she walks
        /// slower, and <see cref="Meaning"/> and <see cref="LeastPace"/> go down with her. At half her size a slow
        /// stroll is 0.25 units/s: under a flat <see cref="Meaning"/> it was never held up, and she stepped on the
        /// spot at a wall until the stroll's time was out.</summary>
        internal float Metre
        {
            get => metre;
            set => metre = value > 0 ? Math.Min(1, value) : 1;
        }
        float metre = 1;

        // Frames are kept in buckets of at least Bucket seconds, the newest Kept of them: a window is the
        // same at 30 frames a second and at 300, and nothing is allocated after this.
        internal const float Bucket = 0.05f;
        const int Kept = 48; // 2.4 s at least: past the longest window asked (TeleportAfter)
        readonly float[] spans = new float[Kept], meants = new float[Kept], mades = new float[Kept];
        int newest = -1, count;
        float span, meant, made; // the bucket being filled
        // What she stands on that moves her (Astra.Sdk.Her.Carrier, by its id; 0 = the ground), and
        // whether it moved her this frame.
        int carrier;
        bool carried;

        /// <summary>Start counting again: a teleport, a frame another brain had her, her errand changed.</summary>
        internal void Reset()
        {
            newest = -1;
            count = 0;
            span = meant = made = 0;
        }

        /// <summary>
        /// What she stands on this frame: <paramref name="carrier"/> is its id (<c>Her.Carrier</c>; 0 = the
        /// ground), <paramref name="moving"/> whether it moved her since the last frame. Asked before
        /// <see cref="Add"/>, every frame.
        /// <para>A frame it moved her is not counted: its floor and walls moved under her (the game may move
        /// their colliders later in the frame), so how far her steps got her says nothing of being held up —
        /// a ship that lands would otherwise puff her out of it. On one that stands still she counts as on
        /// the ground: a parked ship's room can hold her up like any other. A new carrier, or none any more,
        /// starts the count again: what held her up before it was somewhere else.</para>
        /// </summary>
        internal void On(int carrier, bool moving)
        {
            if (carrier != this.carrier)
            {
                this.carrier = carrier;
                Reset();
            }
            carried = carrier != 0 && moving;
        }

        /// <summary>One frame: how fast she wanted to go (<paramref name="want"/>), her gait's step
        /// (<paramref name="stepX"/>, <paramref name="stepZ"/>: her velocity × dt) and where it took her
        /// (<paramref name="movedX"/>, <paramref name="movedZ"/>: after the colliders, before any part of it
        /// she gave up on purpose). Not counted while a carrier moves her (<see cref="On"/>).</summary>
        internal void Add(float dt, float want, float stepX, float stepZ, float movedX, float movedZ)
        {
            if (dt <= 0 || carried) return;
            if (want < Meaning * metre)
            {
                Reset();
                return;
            }
            float len = (float)Math.Sqrt(stepX * stepX + stepZ * stepZ);
            span += dt;
            meant += len;
            if (len > 1e-6f) made += (movedX * stepX + movedZ * stepZ) / len;
            if (span < Bucket) return;
            newest = (newest + 1) % Kept;
            spans[newest] = span;
            meants[newest] = meant;
            mades[newest] = made;
            if (count < Kept) count++;
            span = meant = made = 0;
        }

        /// <summary>Held up over the last <paramref name="over"/> seconds she meant to go (at most
        /// TeleportAfter): her steps took her less than <see cref="Share"/> of the way they meant.</summary>
        internal bool HeldUp(float over) => HeldUp(over, out _, out _, out _);

        /// <inheritdoc cref="HeldUp(float)"/>
        /// <param name="over">The window, in seconds.</param>
        /// <param name="during">How long the window she has is (less than asked: not held up yet).</param>
        /// <param name="stepped">How far her steps meant in it.</param>
        /// <param name="got">How far they took her, along themselves.</param>
        internal bool HeldUp(float over, out float during, out float stepped, out float got)
        {
            during = span;
            stepped = meant;
            got = made;
            for (int i = 0, at = newest; i < count && during < over; i++, at = (at - 1 + Kept) % Kept)
            {
                during += spans[at];
                stepped += meants[at];
                got += mades[at];
            }
            return during >= over && Stepping(stepped, during) && got < Share * stepped;
        }

        /// <summary>Her steps in a window of <paramref name="during"/> seconds meant enough
        /// (<paramref name="stepped"/>) for their headway to say anything: not turning on the spot, not
        /// falling with her stride stopped. Whatever reports a share of it asks this first (the follower's
        /// Verbose note printed "0.0 of 0.0" in a fall in R.E.P.O.).</summary>
        internal bool Stepping(float stepped, float during) => stepped > LeastPace * metre * during;

        /// <summary>Up against something, her stride is what it lets through plus a lean
        /// (<see cref="LeanSpeed"/>): no speed builds up into a wall, and the ramp that sets her off
        /// stops there too (<c>Astra.Sdk.Gait.Change</c>). <paramref name="step"/> and
        /// <paramref name="moved"/> are this frame's lengths.</summary>
        internal static void Lean(ref float speed, ref float change, float step, float moved, float dt)
        {
            if (dt <= 0 || step <= LeanSpeed * dt || moved >= 0.1f * step) return;
            speed = Math.Min(speed, moved / dt + LeanSpeed);
            change = Math.Min(change, 0);
        }
    }
}
