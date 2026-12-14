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
        readonly List<Vector3> scratch = new List<Vector3>();
        Vector3 askedFor, edgeFailedFor;
        float sinceAsked = float.MaxValue, idleAskIn;
        bool have, threw, edgeFailed;
        // Her way round a body the physics moves on the leg ahead (a cart: the path map leaves it out).
        readonly BodyRound round;
        readonly List<Vector3> roundCorners = new List<Vector3>();
        float roundIn;
        int roundAt = -1;
        readonly RoundNotes roundNotes = new RoundNotes();

        /// <param name="round">How she goes round a body that moves on her way (her capsule and her feet); null:
        /// she does not, and walks into it as the path leads.</param>
        internal PathSteer(BodyRound round = null)
        {
            this.round = round;
        }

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
            idleAskIn = 0;
            edgeFailed = false;
            NoWayFor = 0;
            round?.Reset();
            roundIn = 0;
            roundAt = -1;
            roundNotes.Reset();
        }

        /// <summary>
        /// One frame: <paramref name="want"/> (her pacing's velocity toward <paramref name="goal"/>) along the
        /// way there from <paramref name="her"/>; unchanged without a hint, without a way, or on a straight one.
        /// </summary>
        internal Vector3 Steer(FrameContext f, Vector3 her, Vector3 goal, Vector3 want, float speed, float dt, Action<string> note)
        {
            if (f.Paths == null)
            {
                if (have || NoWayFor > 0) Reset();
                return want;
            }
            sinceAsked += dt;
            if (PathLaw.Ask(sinceAsked, Flat(goal - askedFor), corners: !(have && cursor.Done)))
                Refresh(f, her, goal, note);
            if (!have)
            {
                NoWayFor += dt;
                return want;
            }
            NoWayFor = 0;
            cursor.Advance(her.x, her.z);
            // A body that moves on the leg ahead (a cart pushed across her way): looked at a few times a second,
            // and at once on a fresh way or a new leg.
            if (round != null && ((roundIn -= dt) <= 0 || cursor.Index != roundAt))
            {
                roundIn = RoundLaw.CheckEvery;
                RoundAhead(f, her, note);
                roundAt = cursor.Index;
            }
            PathLaw.Steer(cursor, her.x, her.z, speed, want.x, want.z, out var x, out var z);
            return new Vector3(x, want.y, z);
        }

        /// <summary>
        /// How far she is from <paramref name="goal"/> to walk: the way's length when it bends round
        /// something, else <paramref name="flat"/> (the straight line). Asks the hint at once when the way it
        /// holds leads anywhere else (<see cref="PathLaw.AwayMoved"/>; her place beside you is a metre or more
        /// from you): deciding she was near you by the way to her old place beside you, the straight line
        /// through a wall counted, and she stopped behind it (live check 2026-12-12).
        /// </summary>
        internal float Away(FrameContext f, Vector3 her, Vector3 goal, float flat, Action<string> note)
        {
            if (f.Paths == null) return flat;
            if (sinceAsked == float.MaxValue || Flat(goal - askedFor) > PathLaw.AwayMoved) Refresh(f, her, goal, note);
            return Bent ? Mathf.Max(flat, Remaining(her)) : flat;
        }

        /// <summary>
        /// Standing still near you: is the way to <paramref name="goal"/> a long way round (she is behind a
        /// wall from you, near only through it)? Asked every <see cref="PathLaw.IdleAskEvery"/>, never every frame.
        /// </summary>
        internal bool FartherRound(FrameContext f, Vector3 her, Vector3 goal, float flat, float beyond, float dt, Action<string> note)
        {
            if (f.Paths == null || (idleAskIn -= dt) > 0) return false;
            idleAskIn = PathLaw.IdleAskEvery;
            Refresh(f, her, goal, null);
            if (!Bent || !PathLaw.GoRound(Remaining(her), flat, beyond)) return false;
            note?.Invoke($"path: you are {flat:0.0} away through a wall, {Remaining(her):0.0} round it; she comes round");
            return true;
        }

        readonly PathCursor strollCursor = new PathCursor();

        /// <summary>
        /// A stroll's spot judged by the way to it (<see cref="PathLaw.JudgeStroll"/>), its corners from her
        /// into <paramref name="legs"/> (with no hint: her and the spot, the straight line). Without a hint
        /// every spot is <see cref="StrollWay.Go"/>, as before. Changes nothing of the way she walks now.
        /// </summary>
        internal StrollWay Stroll(FrameContext f, Vector3 her, Vector3 spot, System.Collections.Generic.List<Vector3> legs)
        {
            legs.Clear();
            if (f.Paths == null)
            {
                legs.Add(her);
                legs.Add(spot);
                return StrollWay.Go;
            }
            strollCursor.Clear();
            if (TryHint(f.Paths, her, spot, legs))
                foreach (var c in legs) strollCursor.Add(c.x, c.y, c.z);
            var way = PathLaw.JudgeStroll(strollCursor, her.x, her.y, her.z, spot.x, spot.z);
            // The last leg, from where the way ends to the spot, is hers too.
            if (way == StrollWay.Go && Flat(spot - legs[legs.Count - 1]) > 0.05f) legs.Add(spot);
            return way;
        }

        /// <summary>The leg to the corner she heads for (the path's own: corners put in round a body before are
        /// taken out first) gone round any body that moves on it (<see cref="BodyRound"/>); with no free way
        /// round she walks it as it is (the follower then steps aside, and puffs).</summary>
        void RoundAhead(FrameContext f, Vector3 her, Action<string> note)
        {
            cursor.Unround();
            bool asked = cursor.Next(out float x, out float y, out float z);
            bool found = asked && round.Way(f, her, new Vector3(x, y, z), roundCorners);
            if (found)
                foreach (var c in roundCorners) cursor.Ahead(c.x, c.y, c.z);
            switch (roundNotes.Next(found, asked && round.NoWay, asked && round.Body != null))
            {
                case RoundNotes.Say.Round:
                    note?.Invoke($"round: '{round.Body?.name}' that moves is on her way; {roundCorners.Count} corners round it by her {(round.Side > 0 ? "left" : "right")}");
                    break;
                case RoundNotes.Say.NoWay:
                    note?.Invoke($"round: '{round.Body?.name}' that moves is on her way and no way round it is free; straight on");
                    break;
                case RoundNotes.Say.Clear:
                    note?.Invoke("round: her way is clear again");
                    break;
            }
        }

        void Refresh(FrameContext f, Vector3 her, Vector3 goal, Action<string> note)
        {
            bool had = Bent, hadAny = have;
            sinceAsked = 0;
            askedFor = goal;
            roundIn = 0; // the corners round a body went with the old way
            have = Ask(f, her, goal, note, out bool edge);
            if (note != null && (Bent != had || have != hadAny))
                note(!have ? "path: none; straight at it"
                    : edge ? $"path: to the mesh's edge where she sees it, {cursor.Count} corners, {Remaining(her):0.0} to go"
                    : Bent ? $"path: round something, {cursor.Count} corners, {Remaining(her):0.0} to go" : "path: straight on");
        }

        /// <summary>The way to <paramref name="goal"/>; with none to it, the way to the nearest walkable
        /// point she sees it from, and the goal after it (a tent, a nook the mesh leaves out: she was put
        /// inside in her puff rather than walk in, live check 2026-12-12).</summary>
        bool Ask(FrameContext f, Vector3 her, Vector3 goal, Action<string> note, out bool edge)
        {
            edge = false;
            cursor.Clear();
            if (!TryHint(f.Paths, her, goal, corners))
            {
                if (!ToEdge(f, her, goal)) return false;
                edge = true;
            }
            foreach (var c in corners) cursor.Add(c.x, c.y, c.z);
            cursor.Advance(her.x, her.z);
            if (cursor.Passable(her.x, her.y, her.z)) return true;
            note?.Invoke("path: a jump or a ledge on the way; no way she walks");
            cursor.Clear();
            edge = false;
            return false;
        }

        /// <summary>The walkable point nearest <paramref name="goal"/> (rings of
        /// <see cref="PathLaw.EdgeRadii"/> round it, nearest first) that she reaches and from which the goal
        /// is in plain sight by the game's own colliders — the ones her step meets
        /// (<see cref="FrameContext.Raycast"/>), so never through a thin wall. <see cref="corners"/> then ends
        /// with the goal itself: the last leg is an ordinary straight step. A ring point the goal is hidden
        /// from is passed over before any path is asked (a ray costs far less than a path), and a search that
        /// found nothing is not made again until the goal has moved (you on a crate, in a nook out of sight:
        /// 16 paths and 32 rays every half second were frame drops on a weak PC; ea's review of #20).</summary>
        bool ToEdge(FrameContext f, Vector3 her, Vector3 goal)
        {
            if (edgeFailed && Flat(goal - edgeFailedFor) <= PathLaw.AskMoved) return false;
            float best = float.MaxValue;
            foreach (float r in PathLaw.EdgeRadii)
            {
                for (int k = 0; k < PathLaw.EdgeDirections; k++)
                {
                    float a = k * (2 * Mathf.PI / PathLaw.EdgeDirections);
                    var c = goal + new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)) * r;
                    if (!Sees(f, c, goal) || !TryHint(f.Paths, her, c, scratch)) continue;
                    var e = scratch[scratch.Count - 1];
                    float leg = Flat(goal - e);
                    if (!PathLaw.EdgeFits(leg, goal.y - e.y) || !Sees(f, e, goal)) continue;
                    float score = PathLaw.EdgeScore(Length(her, scratch), leg);
                    if (score >= best) continue;
                    best = score;
                    corners.Clear();
                    corners.AddRange(scratch);
                }
                // The nearer ring had one: stop there. A farther ring's point may yet score better (a shorter
                // way to it can outweigh its longer last leg), but each ring is up to 8 more paths.
                if (best < float.MaxValue) break;
            }
            edgeFailed = best == float.MaxValue;
            edgeFailedFor = goal;
            if (edgeFailed) return false;
            corners.Add(goal);
            return true;
        }

        bool TryHint(IPathHint hint, Vector3 from, Vector3 to, List<Vector3> into)
        {
            into.Clear();
            try
            {
                return hint.TryPath(from, to, into) && into.Count > 0;
            }
            catch (Exception e)
            {
                if (!threw)
                {
                    threw = true;
                    AstraSdk.Warn?.Invoke($"the path hint threw ({e.GetType().Name}: {e.Message}); she walks straight where it does");
                }
                into.Clear();
                return false;
            }
        }

        /// <summary>Nothing of the game's between the two, at her knee and at her chest.</summary>
        static bool Sees(FrameContext f, Vector3 from, Vector3 to)
        {
            foreach (float h in PathLaw.SeeHeights)
            {
                var a = from + Vector3.up * h;
                var d = to + Vector3.up * h - a;
                float len = d.magnitude;
                if (len > 1e-3f && f.Raycast(a, d / len, len, out _)) return false;
            }
            return true;
        }

        static float Length(Vector3 from, List<Vector3> path)
        {
            float l = 0;
            var p = from;
            foreach (var c in path)
            {
                l += Flat(c - p);
                p = c;
            }
            return l;
        }

        static float Flat(Vector3 v) => new Vector3(v.x, 0, v.z).magnitude;
    }
}
