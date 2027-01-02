// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using UnityEngine;
#if !IL2CPP
using UnityEngine.AI;
#endif

namespace Astra.Sdk
{
    /// <summary>
    /// The way across this game's level from one point to another, for the stock follower (and any brain
    /// that walks her by <see cref="Gait"/>): register one with <c>astra.UsePathHint(...)</c>, read it as
    /// <see cref="FrameContext.Paths"/>. She walks straight at where she is going unless a path is bent
    /// around a wall or through a door; with no hint, or none found, she walks straight as she always has.
    /// Why (R.E.P.O.): going straight at you, she pressed into every door frame and
    /// bump by the walls until she was put near you in her puff.
    /// </summary>
    public interface IPathHint
    {
        /// <summary>
        /// The corners of a way from <paramref name="from"/> (the first) to <paramref name="to"/> or the
        /// walkable spot nearest it (the last), into <paramref name="corners"/>. False when there is none
        /// (no map of the level here, not connected): she then walks straight. Asked a few times a second
        /// at most, never every frame; it must not throw (if it does, she walks straight and it is logged
        /// once).
        /// </summary>
        bool TryPath(Vector3 from, Vector3 to, List<Vector3> corners);
    }

    /// <summary>A path hint that can tell whether it knows the ground at a point at all: "no way" from where it knows
    /// none says nothing.</summary>
    internal interface IGroundHint
    {
        bool Knows(Vector3 at);
    }

    /// <summary>Path hints the foundation ships.</summary>
    public static class PathHints
    {
        /// <summary>
        /// The game's own baked navigation mesh (Unity's NavMesh, the one its creatures walk), when it has
        /// one: <c>astra.UsePathHint(PathHints.NavMesh)</c>. Both ends are moved onto the mesh within 2 m
        /// (a player often stands just off it: by a wall, on a crate). In a game without Unity's AI module
        /// it finds nothing and says so once. In an IL2CPP game it is null for now (no hint).
        /// </summary>
#if IL2CPP
        public static IPathHint NavMesh => null;
#else
        public static IPathHint NavMesh { get; } = new NavMeshHint();

        sealed class NavMeshHint : IPathHint, IGroundHint
        {
            bool none;

            public bool Knows(Vector3 at) => !none && NavPath.Near(at, NavPath.HintOptions.Snap);

            public bool TryPath(Vector3 from, Vector3 to, List<Vector3> corners)
            {
                if (none) return false;
                try
                {
                    return NavPath.Find(from, to, corners, NavPath.HintOptions);
                }
                catch (Exception e) when (e is TypeLoadException || e is System.IO.FileNotFoundException
                    || e is MissingMethodException || e is TypeInitializationException)
                {
                    none = true;
                    corners.Clear();
                    AstraSdk.Warn?.Invoke($"path hint: this game has no Unity navigation ({e.GetType().Name}); she walks straight");
                    return false;
                }
            }
        }
#endif
    }

#if !IL2CPP
    /// <summary>
    /// A way across a game's own baked navigation mesh (Unity's <see cref="NavMesh"/>: the one its creatures
    /// walk), for a companion who is not a body in the game's physics: the path is what keeps her out of
    /// walls. Read-only: asking for a path changes nothing in the game. (From astra-repo, where it was
    /// written for R.E.P.O.'s carts and carrying; Mono games for now.)
    /// </summary>
    public static class NavPath
    {
        /// <summary>What <see cref="PathHints.NavMesh"/> asks with: both ends within 2 m of the mesh.</summary>
        internal static readonly Options HintOptions = new Options { Snap = 2f, StartRings = new[] { 1.5f, 3f }, Directions = 8, AreaMask = -1 };

        public struct Options
        {
            /// <summary>How far from a point the mesh may be and still count as the point, metres.</summary>
            public float Snap;
            /// <summary>The longest path accepted, metres (0: any).</summary>
            public float MaxLength;
            /// <summary>When the start is off the mesh (beside a ledge, on a crate), rings this far around and
            /// below it are tried for a start, metres; null: none.</summary>
            public float[] StartRings;
            /// <summary>How many points on each ring.</summary>
            public int Directions;
            /// <summary>Which of the mesh's areas the path may cross (Unity's area bits); 0: all of them.</summary>
            public int AreaMask;
            /// <summary>How far from the mesh's edges the path keeps, metres (0: as close as the mesh allows).
            /// For something wider than the creatures the mesh was baked for (a pushed cart): its sides stay
            /// off walls and door frames. Where the way is narrower, the path keeps to its middle.</summary>
            public float Clearance;
            /// <summary>When the mesh holds no whole way, a part of one is taken if it ends within this many metres
            /// of the goal and the goal is in sight from there (<see cref="PartialSight"/>): the goal is then its
            /// last point, straight on from where the part ends. For a mesh that stops at door thresholds. 0: whole
            /// ways only.</summary>
            public float Partial;
            /// <summary>The layers that hide the goal from a part's end (<see cref="Partial"/>), a level's static
            /// geometry; 0: the part is taken without looking.</summary>
            public int PartialSight;

            public static Options Default => new Options { Snap = 1.5f, MaxLength = 0, StartRings = new[] { 1.5f, 3f }, Directions = 8, AreaMask = NavMesh.AllAreas };
        }

        // Held as object and made on first use: a field of a NavMesh type fails this class's load in a game
        // without Unity's AI module, before PathHints.NavMesh could turn it off.
        static object scratchPath;
        static NavMeshPath Scratch => (NavMeshPath)(scratchPath ?? (scratchPath = new NavMeshPath()));
        static readonly List<Vector3> dense = new List<Vector3>();

        /// <summary>
        /// <see cref="Options.Clearance"/>: the path cut into steps of at most a metre, and every point between
        /// its ends moved away from the nearest edge of the mesh until it is <paramref name="clearance"/> from
        /// it, as long as the move stays on the mesh, gets farther from the edges and keeps the point before
        /// it in a straight line on the mesh. A point that cannot move stays where the mesh put it.
        /// </summary>
        static void KeepClear(List<Vector3> path, float clearance, NavMeshQueryFilter filter)
        {
            if (clearance <= 0f || path.Count < 2) return;
            dense.Clear();
            dense.Add(path[0]);
            for (int i = 1; i < path.Count; i++)
            {
                var a = path[i - 1];
                var b = path[i];
                int steps = Mathf.Max(1, Mathf.CeilToInt(Vector3.Distance(a, b)));
                for (int k = 1; k <= steps; k++) dense.Add(Vector3.Lerp(a, b, k / (float)steps));
            }
            for (int i = 1; i < dense.Count - 1; i++)
            {
                var p = dense[i];
                for (int tries = 0; tries < 3; tries++)
                {
                    if (!NavMesh.FindClosestEdge(p, out var edge, filter) || edge.distance >= clearance) break;
                    var away = p - edge.position;
                    away.y = 0;
                    if (away.sqrMagnitude < 1e-4f) away = new Vector3(edge.normal.x, 0, edge.normal.z);
                    if (away.sqrMagnitude < 1e-4f) break;
                    var moved = p + away.normalized * (clearance - edge.distance);
                    if (!NavMesh.SamplePosition(moved, out var on, 0.3f, filter)) break;
                    if (!NavMesh.FindClosestEdge(on.position, out var after, filter) || after.distance <= edge.distance + 0.02f) break;
                    if (NavMesh.Raycast(dense[i - 1], on.position, out _, filter)) break;
                    p = on.position;
                }
                dense[i] = p;
            }
            path.Clear();
            path.AddRange(dense);
        }
        /// <summary>The agent type whose mesh answered last (a game may bake for several; the first that
        /// answers is tried first next time). Null before any: an agent type's id may be any int, negative
        /// ones included (R.E.P.O.'s cart-wide one is), so no id can stand for "none".</summary>
        static int? lastAgent;

        /// <summary>
        /// A whole path on the mesh from <paramref name="from"/> to the walkable spot nearest
        /// <paramref name="to"/>, into <paramref name="corners"/> (the first is <paramref name="from"/> itself).
        /// False when there is none: no mesh here, the two are not connected, or it is longer than allowed.
        /// </summary>
        public static bool Find(Vector3 from, Vector3 to, List<Vector3> corners, Options o)
        {
            corners.Clear();
            int count = NavMesh.GetSettingsCount();
            if (count == 0) return false;
            if (lastAgent is int last && Try(last, from, to, corners, o)) return true;
            for (int i = 0; i < count; i++)
            {
                int agent = NavMesh.GetSettingsByIndex(i).agentTypeID;
                if (agent == lastAgent) continue;
                if (!Try(agent, from, to, corners, o)) continue;
                lastAgent = agent;
                return true;
            }
            corners.Clear();
            return false;
        }

        /// <summary>Whether any mesh of the game is within <paramref name="within"/> metres of the point.</summary>
        internal static bool Near(Vector3 at, float within)
        {
            for (int i = 0, count = NavMesh.GetSettingsCount(); i < count; i++)
            {
                var filter = new NavMeshQueryFilter { agentTypeID = NavMesh.GetSettingsByIndex(i).agentTypeID, areaMask = NavMesh.AllAreas };
                if (NavMesh.SamplePosition(at, out _, within, filter)) return true;
            }
            return false;
        }

        static bool Try(int agent, Vector3 from, Vector3 to, List<Vector3> corners, Options o)
        {
            var filter = new NavMeshQueryFilter { agentTypeID = agent, areaMask = o.AreaMask == 0 ? NavMesh.AllAreas : o.AreaMask };
            if (!NavMesh.SamplePosition(to, out var end, Mathf.Max(0.1f, o.Snap), filter)) return false;
            if (NavMesh.SamplePosition(from, out var start, Mathf.Max(0.1f, o.Snap), filter) && Ask(start.position, end.position, filter, corners, o))
            {
                corners.Insert(0, from);
                KeepClear(corners, o.Clearance, filter);
                return true;
            }
            if (o.StartRings == null) return false;
            int dirs = Mathf.Max(1, o.Directions);
            foreach (float r in o.StartRings)
                for (int i = 0; i < dirs; i++)
                {
                    float a = i * (2f * Mathf.PI / dirs);
                    var p = from + new Vector3(Mathf.Cos(a) * r, -r, Mathf.Sin(a) * r);
                    if (!NavMesh.SamplePosition(p, out var s, r, filter)) continue;
                    if (!Ask(s.position, end.position, filter, corners, o)) continue;
                    corners.Insert(0, from);
                    KeepClear(corners, o.Clearance, filter);
                    return true;
                }
            return false;
        }

        static bool Ask(Vector3 a, Vector3 b, NavMeshQueryFilter filter, List<Vector3> corners, Options o)
        {
            corners.Clear();
            if (!NavMesh.CalculatePath(a, b, filter, Scratch) || Scratch.status == NavMeshPathStatus.PathInvalid) return false;
            corners.AddRange(Scratch.corners);
            if (corners.Count == 0) return false;
            if (Scratch.status != NavMeshPathStatus.PathComplete)
            {
                // A part: taken only when it ends near the goal, the goal in sight (Options.Partial).
                var end = corners[corners.Count - 1];
                if (o.Partial <= 0f || Vector3.Distance(end, b) > o.Partial) return false;
                if (o.PartialSight != 0 && Physics.Linecast(end + Vector3.up * 0.5f, b + Vector3.up * 0.5f, o.PartialSight, QueryTriggerInteraction.Ignore))
                    return false;
                corners.Add(b);
            }
            return o.MaxLength <= 0 || Length(corners) <= o.MaxLength;
        }

        /// <summary>
        /// Why <see cref="Find"/> found nothing, for a log: for every agent type the mesh was baked for, whether
        /// the start and the goal are on it and how far they were moved to it, and what a path between them is.
        /// </summary>
        public static string Explain(Vector3 from, Vector3 to, Options o)
        {
            var sb = new System.Text.StringBuilder();
            int count = NavMesh.GetSettingsCount();
            if (count == 0) return "no mesh";
            for (int i = 0; i < count; i++)
            {
                var settings = NavMesh.GetSettingsByIndex(i);
                var filter = new NavMeshQueryFilter { agentTypeID = settings.agentTypeID, areaMask = o.AreaMask == 0 ? NavMesh.AllAreas : o.AreaMask };
                sb.Append(i > 0 ? "; " : "").Append("agent ").Append(settings.agentTypeID).Append(" r").Append(settings.agentRadius.ToString("0.00"));
                bool s = NavMesh.SamplePosition(from, out var start, Mathf.Max(0.1f, o.Snap), filter);
                bool e = NavMesh.SamplePosition(to, out var end, Mathf.Max(0.1f, o.Snap), filter);
                sb.Append(s ? $" start +{Vector3.Distance(from, start.position):0.0}" : " start off").Append(e ? $" goal +{Vector3.Distance(to, end.position):0.0}" : " goal off");
                // Off the mesh: how far the mesh is, and whether above or below (stairs, a table, a ledge).
                if (!s && NavMesh.SamplePosition(from, out var nearS, 10f, filter))
                    sb.Append($" (mesh {Vector3.Distance(from, nearS.position):0.0} m, dy {nearS.position.y - from.y:0.0})");
                if (!e && NavMesh.SamplePosition(to, out var nearE, 10f, filter))
                    sb.Append($" (goal's mesh {Vector3.Distance(to, nearE.position):0.0} m, dy {nearE.position.y - to.y:0.0})");
                if (!s || !e) continue;
                if (!NavMesh.CalculatePath(start.position, end.position, filter, Scratch)) { sb.Append(" no path"); continue; }
                sb.Append(' ').Append(Scratch.status);
                var c = Scratch.corners;
                if (c.Length > 0) sb.Append($", ends {Vector3.Distance(c[c.Length - 1], end.position):0.0} m short");
            }
            return sb.ToString();
        }

        /// <summary>The length of a path, metres.</summary>
        public static float Length(List<Vector3> corners)
        {
            float l = 0;
            for (int i = 1; i < corners.Count; i++) l += Vector3.Distance(corners[i - 1], corners[i]);
            return l;
        }

        /// <summary>The mesh's floor nearest <paramref name="p"/> within <paramref name="radius"/>, on the mesh
        /// of the agent type that answered last (else of any): for a body that rides on it, as a cart does.</summary>
        public static bool Floor(Vector3 p, float radius, out Vector3 onMesh)
        {
            onMesh = p;
            if (lastAgent is int last && NavMesh.SamplePosition(p, out var hit, radius, new NavMeshQueryFilter { agentTypeID = last, areaMask = NavMesh.AllAreas }))
            {
                onMesh = hit.position;
                return true;
            }
            for (int i = 0; i < NavMesh.GetSettingsCount(); i++)
            {
                var filter = new NavMeshQueryFilter { agentTypeID = NavMesh.GetSettingsByIndex(i).agentTypeID, areaMask = NavMesh.AllAreas };
                if (NavMesh.SamplePosition(p, out hit, radius, filter))
                {
                    onMesh = hit.position;
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Whether one can walk straight from <paramref name="from"/> to <paramref name="to"/> on the mesh (of the
        /// agent type that answered last, else of any): both within <paramref name="snap"/> of it, and the line
        /// between crosses no edge (a wall, a door's frame, a corner). A body that goes straight at a point
        /// through physics gets stuck where this is false.
        /// </summary>
        public static bool Straight(Vector3 from, Vector3 to, float snap)
        {
            if (lastAgent is int last && Straight(last, from, to, snap, out bool clear)) return clear;
            for (int i = 0; i < NavMesh.GetSettingsCount(); i++)
                if (Straight(NavMesh.GetSettingsByIndex(i).agentTypeID, from, to, snap, out clear)) return clear;
            return true; // no mesh here: nothing to say against it
        }

        static bool Straight(int agent, Vector3 from, Vector3 to, float snap, out bool clear)
        {
            clear = true;
            var filter = new NavMeshQueryFilter { agentTypeID = agent, areaMask = NavMesh.AllAreas };
            if (!NavMesh.SamplePosition(from, out var a, snap, filter) || !NavMesh.SamplePosition(to, out var b, snap, filter)) return false;
            clear = !NavMesh.Raycast(a.position, b.position, out _, filter);
            return true;
        }

        /// <summary>The walkable spot of the mesh nearest <paramref name="p"/> within <paramref name="radius"/>, on
        /// the areas of <paramref name="areaMask"/> (all by default).</summary>
        public static bool Snap(Vector3 p, float radius, out Vector3 onMesh, int areaMask = NavMesh.AllAreas)
        {
            onMesh = p;
            if (NavMesh.SamplePosition(p, out var hit, radius, areaMask))
            {
                onMesh = hit.position;
                return true;
            }
            return false;
        }
    }
#endif
}
