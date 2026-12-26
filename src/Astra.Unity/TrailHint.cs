// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using Astra.Bridge;
using Astra.Sdk;
using UnityEngine;

namespace Astra.Unity
{
    /// <summary>
    /// The way round walls in a game whose integration gives none (<see cref="IPathHint"/>): the way the player went
    /// (<see cref="Trail"/>). Where she can walk straight to where she is going the way is straight; where she
    /// cannot, it leads along the player's trail. With no trail that helps it is the straight line again, so she
    /// does there what she did without it (slides along the wall, and is put near them in her puff).
    /// </summary>
    sealed class TrailHint : IPathHint
    {
        // Slimmer than her steps' capsule: the player brushes the corners they go round, and a body as wide as
        // theirs reads each of those crumbs as blocked.
        const float Radius = 0.2f, Height = 1.6f;
        /// <summary>A ground that rises on the way (a slope, a mound) is met by her low capsule and is no wall: it is
        /// tried again this much higher.</summary>
        const float Lift = 0.5f;

        readonly Trail trail = new Trail();
        readonly Func<int, bool> clear;
        FrameContext frame;
        Vector3 feet, from;

        internal TrailHint()
        {
            clear = i => Clear(from, Crumb(i)); // one delegate for good, not one a look
        }

        /// <summary>One frame, before the brain's: the player's feet. On something that carries her (a ship) the
        /// crumbs would stay behind it: none there.</summary>
        internal void Step(FrameContext f)
        {
            frame = f;
            if (f.Player == null || f.Her.Carrier != null)
            {
                trail.Clear();
                return;
            }
            var p = f.Player.Value;
            feet = p.Feet;
            if (p.Grounded) trail.Note(feet.x, feet.y, feet.z);
        }

        /// <summary>The place on the player's way <paramref name="distance"/> behind them, and which way they went
        /// there (<see cref="Trail.Back"/>); false when the trail is not that long.</summary>
        internal bool Behind(float distance, out Vector3 at, out Vector3 way)
        {
            bool there = trail.Back(feet.x, feet.z, distance, out float x, out float z, out float dx, out float dz);
            at = new Vector3(x, feet.y, z);
            way = new Vector3(dx, 0, dz);
            return there;
        }

        public bool TryPath(Vector3 from, Vector3 to, List<Vector3> corners)
        {
            corners.Add(from);
            if (frame == null || trail.Count == 0 || Clear(from, to))
            {
                corners.Add(to);
                return true;
            }
            this.from = from;
            int k = trail.Reach(from.x, from.z, clear);
            if (k < 0)
            {
                corners.Add(to);
                return true;
            }
            for (int i = k; i < trail.Count; i++) corners.Add(Crumb(i));
            corners.Add(feet);
            // ...and on to her place beside them, unless that is in a wall: then as far as they are.
            var on = to - feet;
            if (new Vector3(on.x, 0, on.z).magnitude > 0.05f && Clear(feet, to)) corners.Add(to);
            return true;
        }

        Vector3 Crumb(int i)
        {
            trail.At(i, out float x, out float y, out float z);
            return new Vector3(x, y, z);
        }

        /// <summary>Her body, slim, gets from <paramref name="a"/> to <paramref name="b"/> with nothing in the way
        /// but ground that rises and bodies that move (those are the follower's to go round).</summary>
        bool Clear(Vector3 a, Vector3 b)
        {
            var d = b - a;
            float len = d.magnitude;
            if (len < 1e-3f) return true;
            for (float up = FootingLaw.StepUp; up < FootingLaw.StepUp + 2 * Lift; up += Lift)
            {
                if (!frame.CapsuleCast(a + Vector3.up * (up + Radius), a + Vector3.up * (Height - Radius), Radius, d / len, len, out var hit)) return true;
                if (hit.normal.y <= 0.5f) return Compat.Moves(hit.collider);
            }
            return true;
        }
    }
}
