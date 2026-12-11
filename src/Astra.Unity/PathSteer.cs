// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using Astra.Bridge;
using Astra.Sdk;
using UnityEngine;

namespace Astra.Unity
{
    /// <summary>
    /// The stock follower's walk along the integration's path hint (<see cref="IPathHint"/>), by
    /// <see cref="PathLaw"/>: the path is asked a few times a second at most, its corners are passed in
    /// order, and the follower's want — what its own pacing chose — is turned toward the next corner only
    /// when the way is bent. A hint that finds nothing, throws, or has a jump on the way: she walks
    /// straight, as without one; a path never stops her.
    /// </summary>
    sealed class PathSteer
    {
        readonly PathCursor cursor = new PathCursor();
        readonly List<Vector3> corners = new List<Vector3>();
        Vector3 askedFor;
        float sinceAsked = float.MaxValue;
        bool have, threw;

        /// <summary>How long the hint has found no way to where she is going (0 while it has one).</summary>
        internal float NoWayFor { get; private set; }

        /// <summary>She walks a way round something (not a straight line).</summary>
        internal bool Bent => have && !cursor.Straight;

        /// <summary>How far she still walks along the way, horizontally (0 without one).</summary>
        internal float Remaining(Vector3 her) => have ? cursor.Remaining(her.x, her.z) : 0;

        internal void Reset()
        {
            have = false;
            cursor.Clear();
            sinceAsked = float.MaxValue;
            NoWayFor = 0;
        }

        /// <summary>
        /// One frame: <paramref name="want"/> (her pacing's velocity toward <paramref name="goal"/>) along the
        /// way there from <paramref name="her"/>; unchanged without a hint, without a way, or on a straight one.
        /// </summary>
        internal Vector3 Steer(IPathHint hint, Vector3 her, Vector3 goal, Vector3 want, float speed, float dt, Action<string> note)
        {
            if (hint == null)
            {
                if (have || NoWayFor > 0) Reset();
                return want;
            }
            sinceAsked += dt;
            float moved = new Vector3(goal.x - askedFor.x, 0, goal.z - askedFor.z).magnitude;
            if (PathLaw.Ask(sinceAsked, moved, corners: !(have && cursor.Done)))
            {
                bool had = Bent;
                sinceAsked = 0;
                askedFor = goal;
                have = Ask(hint, her, goal, note);
                if (note != null && Bent != had)
                    note(Bent ? $"path: round something, {cursor.Count} corners, {Remaining(her):0.0} to go" : have ? "path: straight on" : "path: none; straight at it");
            }
            if (!have)
            {
                NoWayFor += dt;
                return want;
            }
            NoWayFor = 0;
            cursor.Advance(her.x, her.z);
            PathLaw.Steer(cursor, her.x, her.z, speed, want.x, want.z, out var x, out var z);
            return new Vector3(x, want.y, z);
        }

        bool Ask(IPathHint hint, Vector3 her, Vector3 goal, Action<string> note)
        {
            corners.Clear();
            cursor.Clear();
            bool found;
            try
            {
                found = hint.TryPath(her, goal, corners) && corners.Count > 0;
            }
            catch (Exception e)
            {
                if (!threw)
                {
                    threw = true;
                    AstraSdk.Warn?.Invoke($"the path hint threw ({e.GetType().Name}: {e.Message}); she walks straight where it does");
                }
                found = false;
            }
            if (!found) return false;
            foreach (var c in corners) cursor.Add(c.x, c.y, c.z);
            cursor.Advance(her.x, her.z);
            if (cursor.Passable(her.x, her.y, her.z)) return true;
            note?.Invoke("path: a jump or a ledge on the way; no way she walks");
            cursor.Clear();
            return false;
        }
    }
}
