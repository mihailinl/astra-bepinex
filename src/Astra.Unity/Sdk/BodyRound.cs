// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using Astra.Bridge;
using UnityEngine;

namespace Astra.Sdk
{
    /// <summary>
    /// Her way round a body the physics moves (a rigidbody that is not kinematic: a cart, a crate) that stands
    /// on the leg to her next corner. A path map leaves such bodies out, so her path led into a cart: she was
    /// held up against it, then put past it in her puff, and to the player she went through it (R.E.P.O.). The
    /// stock follower goes round them with this; a brain that walks her along a path itself keeps one per walk
    /// and asks <see cref="Way"/> every <see cref="CheckEvery"/> seconds for the leg ahead (a cart is pushed: the
    /// way changes), then walks the corners it gives before that corner, as any path's corners
    /// (<see cref="Gait.Walk(Vector3, Vector3, Vector3, float, float)"/>).
    /// <code>
    /// if ((roundIn -= f.DeltaTime) &lt;= 0) { roundIn = BodyRound.CheckEvery; round.Way(f, her, corner, ahead); }
    /// var next = ahead.Count > 0 ? ahead[0] : corner; // passed ones are dropped as she reaches them
    /// </code>
    /// The way goes round the body's box (its colliders at her height, turned as the body is), her body and some
    /// room off it, by the shorter side; she keeps the side she goes round by unless the other is much shorter.
    /// Each corner stands on ground she walks to (on the game's navigation mesh, when that is her path's map),
    /// with nothing in her capsule's way on any leg. No way free (a
    /// wall beside the cart): none is given, and she walks the leg as it is — the stock follower then steps
    /// aside, and puffs.
    /// </summary>
    public sealed class BodyRound
    {
        /// <summary>How often to ask for the leg ahead, seconds.</summary>
        public const float CheckEvery = RoundLaw.CheckEvery;

        /// <summary>Her capsule: its radius and height, metres (the stock follower's).</summary>
        public float Radius = 0.25f, Height = 1.6f;
        /// <summary>How she steps: the ground along the way is looked for as this footing would (its step up and
        /// down, its foot). Null: a default <see cref="Footing"/>'s.</summary>
        public Footing Feet;

        /// <summary>The body on the leg last asked (null: none there).</summary>
        public Collider Body { get; private set; }
        /// <summary>A body that moves stood on the leg last asked and no way round it was free: she walks the leg
        /// as it is.</summary>
        public bool NoWay { get; private set; }
        /// <summary>The side the last way passed the body by: +1 her left, -1 her right (0: no way).</summary>
        public int Side { get; private set; }

        const float Every = 0.5f; // the ground along a leg is looked for this often, metres
        const float Narrower = 0.05f; // her capsule's casts along the way: this much thinner (the box keeps her body off)
        const float OnMesh = 0.6f; // a corner this near the navigation mesh is on it
        static readonly Footing DefaultFeet = new Footing();
        readonly RoundWay first = new RoundWay(), second = new RoundWay();
        readonly List<Collider> colliders = new List<Collider>();
        int lastBody;

        /// <summary>A new walk: the side kept so far is forgotten.</summary>
        public void Reset()
        {
            lastBody = 0;
            Side = 0;
            Body = null;
            NoWay = false;
        }

        /// <summary>
        /// The corners of her way round the nearest body that moves on the leg from <paramref name="from"/> (her
        /// feet) to <paramref name="corner"/>, into <paramref name="round"/> (cleared first), in the order she walks
        /// them. False, with none, when no such body stands on the leg (or one far larger than a cart), when she
        /// already stands against it, or when no way round it is free.
        /// </summary>
        public bool Way(FrameContext f, Vector3 from, Vector3 corner, List<Vector3> round)
        {
            round.Clear();
            NoWay = false;
            Body = null;
            var feet = Feet ?? DefaultFeet;
            var flat = new Vector3(corner.x - from.x, 0, corner.z - from.z);
            float len = flat.magnitude;
            // Looked for from just above her feet: a cart whose top is a step for her (at a truck's door) is on
            // her way too, she does not step up onto it (StepsOnto). A small thing she steps over is not gone round.
            if (f == null || len < 0.05f || !Cast(f, feet, Radius, from, flat / len, len, moving: true, out var hit)
                || hit.rigidbody == null || !Box(hit.rigidbody, from.y + RoundLaw.Low, from.y + Height, out var box)
                || RoundLaw.Small(box) || box.Hx > RoundLaw.Largest || box.Hz > RoundLaw.Largest)
            {
                Forget();
                return false;
            }
            Body = hit.collider;
            int id = hit.rigidbody.GetInstanceID();
            if (RoundLaw.Ways(from.x, from.z, corner.x, corner.z, box, Radius, RoundLaw.Room, id == lastBody ? Side : 0,
                    first, second) != Round.Ways)
            {
                // Against it already (a step aside is what helps there), or past it after all.
                Forget();
                return false;
            }
            if (Walkable(f, feet, from, corner, first, round))
            {
                lastBody = id;
                Side = first.Side;
                return true;
            }
            if (Walkable(f, feet, from, corner, second, round))
            {
                lastBody = id;
                Side = second.Side;
                return true;
            }
            round.Clear();
            NoWay = true;
            Forget();
            return false;
        }

        void Forget()
        {
            lastBody = 0;
            Side = 0;
        }

        /// <summary>
        /// May her step from <paramref name="from"/> (her feet) to <paramref name="to"/> take her up onto a body that
        /// moves? Not up onto a wide one (a cart, a crate) from other ground: it is no step, she goes round it or is
        /// held up by it. Small things on the floor she steps over, and on the body she stands on already (a ship's
        /// deck) she walks about. <paramref name="standsOn"/>: what she stands on now (her footing's ground). False,
        /// with <paramref name="onto"/> the body's collider, when the step would take her up onto it.
        /// </summary>
        public bool StepsOnto(FrameContext f, Vector3 from, Vector3 to, Rigidbody standsOn, out Collider onto)
        {
            onto = null;
            var feet = Feet ?? DefaultFeet;
            if (f == null || !f.SupportBelow(new Vector3(to.x, from.y + feet.StepUp, to.z), feet.StepUp + feet.StepDown, feet.Radius,
                    out var ground, skipMovingBodies: false, stepUp: feet.StepUp))
                return true;
            var body = ground.rigidbody;
            if (body == null || body.isKinematic) return true;
            bool on = standsOn != null && standsOn.GetInstanceID() == body.GetInstanceID();
            // The cheap tests first: the box is only looked at for a step up onto a body she is not on.
            if (RoundLaw.StepsOnto(ground.point.y - from.y, small: false, on)) return true;
            if (!Box(body, from.y + RoundLaw.Low, from.y + Height, out var box) || RoundLaw.Small(box)) return true;
            onto = ground.collider;
            return false;
        }

        /// <summary>The way's corners on the ground, every leg walkable with nothing in her capsule's way (the last
        /// to <paramref name="corner"/> too).</summary>
        bool Walkable(FrameContext f, Footing feet, Vector3 from, Vector3 corner, RoundWay way, List<Vector3> into)
        {
            into.Clear();
            if (way.Count == 0) return false;
            var at = from;
            for (int i = 0; i <= way.Count; i++)
            {
                var to = i < way.Count ? new Vector3(way.X[i], at.y, way.Z[i]) : corner;
                if (!Leg(f, feet, at, to, out float y))
                {
                    into.Clear();
                    return false;
                }
                if (i == way.Count) break;
                to.y = y;
                into.Add(to);
                at = to;
            }
            return true;
        }

        /// <summary>One leg: nothing in her (a little thinner) capsule's way, and ground she walks on all along it,
        /// <paramref name="y"/> its height at the end.</summary>
        bool Leg(FrameContext f, Footing feet, Vector3 from, Vector3 to, out float y)
        {
            y = from.y;
            var flat = new Vector3(to.x - from.x, 0, to.z - from.z);
            float len = flat.magnitude;
            if (len < 1e-3f) return true;
            if (Cast(f, feet, Radius - Narrower, from, flat / len, len, moving: false, out _)) return false;
#if !IL2CPP
            // On the game's navigation mesh, when that is her path's map: straight across it, no edge between.
            if (ReferenceEquals(f.Paths, PathHints.NavMesh) && !NavPath.Straight(from, to, OnMesh)) return false;
#endif
            int steps = Mathf.CeilToInt(len / Every);
            for (int i = 1; i <= steps; i++)
            {
                var p = from + flat * ((float)i / steps);
                // A body that moves is no ground to go round it on (she would stand on the cart).
                if (!f.SupportBelow(new Vector3(p.x, y + feet.StepUp, p.z), feet.StepUp + feet.StepDown, feet.Radius, out var ground,
                        skipMovingBodies: true, stepUp: feet.StepUp))
                    return false;
                y = ground.point.y;
            }
            return true;
        }

        bool Cast(FrameContext f, Footing feet, float r, Vector3 at, Vector3 dir, float len, bool moving, out RaycastHit hit)
        {
            var p1 = at + Vector3.up * ((moving ? RoundLaw.Low : feet.StepUp) + r);
            var p2 = at + Vector3.up * Mathf.Max(feet.StepUp + r, Height - r);
            return moving ? f.CapsuleCastMoving(p1, p2, r, dir, len, out hit) : f.CapsuleCast(p1, p2, r, dir, len, out hit);
        }

        /// <summary>The body's box seen from above: its colliders between <paramref name="low"/> and
        /// <paramref name="high"/> (her capsule's height), in the body's own turn.</summary>
        bool Box(Rigidbody body, float low, float high, out BodyBox box)
        {
            box = default;
            Astra.Unity.Compat.BodyColliders(body, colliders);
            var t = body.transform;
            var u = new Vector3(t.right.x, 0, t.right.z);
            if (u.sqrMagnitude < 0.09f) u = new Vector3(t.forward.x, 0, t.forward.z); // on its side
            if (u.sqrMagnitude < 0.09f) u = Vector3.right;
            u.Normalize();
            var o = body.position;
            float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
            bool any = false;
            foreach (var c in colliders)
            {
                var b = c.bounds;
                if (b.max.y <= low || b.min.y >= high) continue;
                any = true;
                var bc = Astra.Unity.Compat.As<BoxCollider>(c);
                for (int k = 0; k < 8; k++)
                {
                    var s = new Vector3((k & 1) == 0 ? -0.5f : 0.5f, (k & 2) == 0 ? -0.5f : 0.5f, (k & 4) == 0 ? -0.5f : 0.5f);
                    var p = bc != null ? bc.transform.TransformPoint(bc.center + Vector3.Scale(bc.size, s))
                        : b.center + Vector3.Scale(b.size, s);
                    float dx = p.x - o.x, dz = p.z - o.z;
                    float lx = dx * u.x + dz * u.z, lz = -dx * u.z + dz * u.x;
                    if (lx < minX) minX = lx;
                    if (lx > maxX) maxX = lx;
                    if (lz < minZ) minZ = lz;
                    if (lz > maxZ) maxZ = lz;
                }
            }
            if (!any) return false;
            float cx = (minX + maxX) / 2, cz = (minZ + maxZ) / 2;
            box = new BodyBox(o.x + cx * u.x - cz * u.z, o.z + cx * u.z + cz * u.x, u.x, u.z, (maxX - minX) / 2, (maxZ - minZ) / 2);
            return true;
        }
    }
}
