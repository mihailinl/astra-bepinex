// SPDX-License-Identifier: MIT
// A readability shard of Compat: shadow/dimmer reflection and the physics-query family.
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
#if IL2CPP
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
#endif

namespace Astra.Unity
{
    static partial class Compat
    {
        static class PhysicsQuery
        {
#if IL2CPP
            public static readonly Il2CppStructArray<RaycastHit> Hits = new Il2CppStructArray<RaycastHit>(32);
#else
            public static readonly RaycastHit[] Hits = new RaycastHit[32];
#endif
        }

        static readonly Dictionary<int, bool> castsShadow = new Dictionary<int, bool>();
        // When a NEGATIVE verdict was judged (unscaled time); a POSITIVE one is kept forever and
        // never appears here.
        static readonly Dictionary<int, float> castsShadowNegativeAt = new Dictionary<int, float>();

        /// <summary>
        /// Does something that casts a SHADOW lie along the ray? Only a collider that belongs to a
        /// renderer the game draws shadows from — on its object, under it, on an ancestor up to 3
        /// levels up, or on that ancestor's OTHER direct children (the collider's siblings, and its
        /// parent's siblings, and so on — never a whole subtree past this object's own, and never
        /// past a scene root) — counts, and terrain: a game's invisible colliders — map bounds,
        /// zones, blockers — stop no light. (Lethal Company is full of them: her sun read "hidden"
        /// in open daylight.) A verdict is cached; a NEGATIVE one expires after 5 s (a renderer can
        /// start casting shadows after the game first judges it), a positive one never does.
        /// </summary>
        public static bool Shadowed(Vector3 origin, Vector3 dir, float distance, HashSet<int> ignore)
        {
            int n = Physics.RaycastNonAlloc(origin, dir, PhysicsQuery.Hits, distance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                var h = PhysicsQuery.Hits[i];
                var c = h.collider;
                if (c == null || h.distance <= 0) continue;
                int id = c.GetInstanceID();
                if (ignore.Contains(id)) continue;
                if (!castsShadow.TryGetValue(id, out bool casts) ||
                    (!casts && Time.unscaledTime - castsShadowNegativeAt[id] > 5f))
                {
                    if (castsShadow.Count > 4096) { castsShadow.Clear(); castsShadowNegativeAt.Clear(); }
                    castsShadow[id] = casts = CastsShadow(c);
                    if (!casts) castsShadowNegativeAt[id] = Time.unscaledTime;
                }
                if (casts) return true;
            }
            return false;
        }

        /// <summary>For a log: the nearest shadow caster along the ray (as <see cref="Shadowed"/> finds them),
        /// its name and distance; null when nothing casts one there.</summary>
        public static string ShadowedBy(Vector3 origin, Vector3 dir, float distance, HashSet<int> ignore)
        {
            int n = Physics.RaycastNonAlloc(origin, dir, PhysicsQuery.Hits, distance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            Collider best = null;
            float at = float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                var h = PhysicsQuery.Hits[i];
                var c = h.collider;
                if (c == null || h.distance <= 0 || h.distance >= at || ignore.Contains(c.GetInstanceID()) || !CastsShadow(c)) continue;
                best = c;
                at = h.distance;
            }
            return best == null ? null : $"'{best.name}' at {at:0} m";
        }

        /// <summary>Forgets every shadow-caster verdict, positive and negative: a new session may
        /// find different casters where the same collider ids sat before.</summary>
        public static void ClearShadowCache()
        {
            castsShadow.Clear();
            castsShadowNegativeAt.Clear();
        }

        static bool CastsShadow(Collider c)
        {
            if (As<TerrainCollider>(c) != null) return true;
            var go = c.gameObject;
            if (Casts(Get<Renderer>(go))) return true;
#if IL2CPP
            if (Exists<Renderer>())
                foreach (var o in go.GetComponentsInChildren(Il2CppType.Of<Renderer>(), false))
                    if (Casts(o.TryCast<Renderer>())) return true;
#else
            foreach (var r in go.GetComponentsInChildren<Renderer>(false))
                if (Casts(r)) return true;
#endif
            // Up to 3 ancestors (parent, grandparent, great-grandparent): each one's own renderer,
            // and each one's OTHER direct children (this object's siblings at that level) — never
            // past a scene root (an ancestor with no parent of its own ends the walk).
            var at = c.transform.parent;
            for (int level = 0; level < 3 && at != null; level++)
            {
                if (Casts(Get<Renderer>(at.gameObject))) return true;
                for (int i = 0; i < at.childCount; i++)
                {
                    var sibling = at.GetChild(i);
                    if (sibling != c.transform && Casts(Get<Renderer>(sibling.gameObject))) return true;
                }
                at = at.parent;
            }
            return false;
        }

        static bool Casts(Renderer r) => r != null && r.enabled && r.shadowCastingMode != UnityEngine.Rendering.ShadowCastingMode.Off;

#if !IL2CPP
        static readonly Dictionary<int, Component> dimmerComponent = new Dictionary<int, Component>();
        static readonly Dictionary<int, PropertyInfo> dimmerProperty = new Dictionary<int, PropertyInfo>();
        static readonly Dictionary<int, PropertyInfo> volumetricProperty = new Dictionary<int, PropertyInfo>();
        static readonly Dictionary<int, PropertyInfo> rangeProperty = new Dictionary<int, PropertyInfo>();
#endif

        /// <summary>HDRP's <c>HDAdditionalLightData.applyRangeAttenuation</c>: true (the usual) when the light
        /// fades smoothly to zero at its range, false when it keeps the plain inverse square up to the range
        /// and stops there. True where there is none, and always under IL2CPP, as <see cref="LightDimmer"/>.</summary>
        public static bool SmoothRange(Light l)
        {
#if IL2CPP
            return true;
#else
            var comp = HdLight(l);
            if (comp == null) return true;
            int id = l.GetInstanceID();
            if (!rangeProperty.TryGetValue(id, out var prop))
            {
                prop = comp.GetType().GetProperty("applyRangeAttenuation");
                rangeProperty[id] = prop;
            }
            return prop == null || prop.PropertyType != typeof(bool) || (bool)prop.GetValue(comp, null);
#endif
        }

        /// <summary>HDRP's per-light multiplier of what the light gives the volumetric fog
        /// (<c>HDAdditionalLightData.volumetricDimmer</c>) — the fog's, where <see cref="LightDimmer"/> is
        /// the surfaces'. 1 where there is none, and always under IL2CPP, as <see cref="LightDimmer"/>.</summary>
        public static float VolumetricDimmer(Light l)
        {
#if IL2CPP
            return 1f;
#else
            return HdLightFloat(l, "volumetricDimmer", volumetricProperty);
#endif
        }

        /// <summary>HDRP's own per-light multiplier (<c>HDAdditionalLightData.lightDimmer</c>), read
        /// by reflection so this assembly never references the HDRP package; 1 where there is none (no
        /// HDRP, or the component is absent). Mono only: under IL2CPP a component's native type is
        /// never reachable as this C# property by reflection, so it is always 1 there.</summary>
        public static float LightDimmer(Light l)
        {
#if IL2CPP
            return 1f;
#else
            return HdLightFloat(l, "lightDimmer", dimmerProperty);
#endif
        }

#if !IL2CPP
        /// <summary>A float property of the light's <c>HDAdditionalLightData</c>; 1 where there is none.</summary>
        static float HdLightFloat(Light l, string name, Dictionary<int, PropertyInfo> properties)
        {
            var comp = HdLight(l);
            if (comp == null) return 1f;
            int id = l.GetInstanceID();
            if (!properties.TryGetValue(id, out var prop))
            {
                prop = comp.GetType().GetProperty(name);
                properties[id] = prop;
            }
            return prop != null && prop.PropertyType == typeof(float) ? (float)prop.GetValue(comp, null) : 1f;
        }

        /// <summary>The light's <c>HDAdditionalLightData</c>, found once per light; null where there is none.</summary>
        static Component HdLight(Light l)
        {
            if (l == null) return null;
            int id = l.GetInstanceID();
            if (!dimmerComponent.TryGetValue(id, out var comp))
            {
                foreach (var c in l.GetComponents<Component>())
                {
                    if (c == null || c.GetType().Name != "HDAdditionalLightData") continue;
                    comp = c;
                    break;
                }
                if (dimmerComponent.Count > 4096) { dimmerComponent.Clear(); dimmerProperty.Clear(); volumetricProperty.Clear(); rangeProperty.Clear(); }
                dimmerComponent[id] = comp; // null cached too: no HDAdditionalLightData on this light
            }
            return comp;
        }
#endif

        /// <summary>The nearest hit along a ray, skipping colliders in <paramref name="ignore"/> and triggers.</summary>
        public static bool Raycast(Vector3 origin, Vector3 dir, float distance, int mask, HashSet<int> ignore, out RaycastHit nearest)
        {
            int n = Physics.RaycastNonAlloc(origin, dir, PhysicsQuery.Hits, distance, mask, QueryTriggerInteraction.Ignore);
            return Nearest(n, ignore, out nearest);
        }

        /// <summary>The nearest hit of a capsule swept along <paramref name="dir"/>, skipping <paramref name="ignore"/>.</summary>
        public static bool CapsuleCast(Vector3 p1, Vector3 p2, float radius, Vector3 dir, float distance, int mask, HashSet<int> ignore, out RaycastHit nearest)
        {
            int n = Physics.CapsuleCastNonAlloc(p1, p2, radius, dir, PhysicsQuery.Hits, distance, mask, QueryTriggerInteraction.Ignore);
            return Nearest(n, ignore, out nearest);
        }

        // The sphere's hits, copied out of PhysicsQuery.Hits: reading a face again casts into that buffer.
        // Then, in place, the walkable faces read again, and their heights for FootingLaw.Choose.
        static readonly RaycastHit[] supports = new RaycastHit[32];
        static readonly float[] heights = new float[32];

        /// <summary>
        /// The ground a foot stands on at <paramref name="top"/>, within <paramref name="reach"/> below it
        /// (a surface facing up: <c>normal.y</c> above <paramref name="minUp"/>). Under the foot's centre
        /// first, by a ray — unless there it is a hole deeper than <paramref name="climbOut"/> below the ground
        /// around it, or no ground at all: then the highest walkable face under a disc of
        /// <paramref name="radius"/> (a sphere swept down), so a crack narrower than the disc is no hole
        /// (PEAK's basalt columns: a thin ray fell between them). The centre wins otherwise, so
        /// beside a kerb or a crate lower than a step she stands on the ground under her, not on the kerb's
        /// edge a disc away. Where the sphere meets an EDGE its normal points from the edge to its centre,
        /// not up the face (a column's rim read as a wall): each face it met is read again by a short ray
        /// straight down there, and that ray's hit (the face's own point and normal) is what is returned.
        /// A face above <paramref name="top"/> never is (a crate's edge the sphere's rim grazed: the choice is
        /// <c>FootingLaw.Choose</c>, tested in Core).
        /// <paramref name="skipMovingBodies"/>: a body the physics moves (a rigidbody that is not kinematic:
        /// a crate, a ragdoll) is no ground — off by default, since a ship's deck or a cart is one.
        /// </summary>
        public static bool Support(Vector3 top, float radius, float reach, int mask, HashSet<int> ignore, float minUp,
            float climbOut, bool skipMovingBodies, out RaycastHit best)
        {
            // Under the centre: the nearest hit straight down that counts, if it faces up.
            int n = Physics.RaycastNonAlloc(top, Vector3.down, PhysicsQuery.Hits, reach, mask, QueryTriggerInteraction.Ignore);
            bool centre = false;
            var under = default(RaycastHit);
            for (int i = 0; i < n; i++)
            {
                var h = PhysicsQuery.Hits[i];
                if (!Counts(h, ignore, skipMovingBodies) || (centre && h.distance >= under.distance)) continue;
                under = h;
                centre = true;
            }
            centre &= under.normal.y > minUp;

            // Under the disc: the highest face that faces up.
            best = default;
            var start = top + Vector3.up * radius;
            n = Physics.SphereCastNonAlloc(start, radius, Vector3.down, PhysicsQuery.Hits, reach, mask, QueryTriggerInteraction.Ignore);
            int kept = 0;
            for (int i = 0; i < n && kept < supports.Length; i++)
            {
                var h = PhysicsQuery.Hits[i];
                if (Counts(h, ignore, skipMovingBodies)) supports[kept++] = h;
            }
            int found = 0;
            for (int i = 0; i < kept; i++)
            {
                var h = supports[i];
                var face = h;
                // Off the sphere's centre toward the edge it met, a centimetre into the face, from just above.
                var centreAt = start + Vector3.down * h.distance;
                var outward = new Vector3(h.point.x - centreAt.x, 0, h.point.z - centreAt.z);
                outward = outward.sqrMagnitude > 1e-8f ? outward.normalized * 0.01f : Vector3.zero;
                int m = Physics.RaycastNonAlloc(h.point + outward + Vector3.up * 0.05f, Vector3.down, PhysicsQuery.Hits, 0.15f, mask, QueryTriggerInteraction.Ignore);
                for (int j = 0; j < m; j++)
                {
                    var r = PhysicsQuery.Hits[j];
                    if (r.collider != h.collider || (r.distance <= 0f && r.point == Vector3.zero)) continue;
                    face = r;
                    break;
                }
                if (face.normal.y <= minUp) continue;
                // In place: found <= i, so no hit still to be read is overwritten.
                supports[found] = face;
                heights[found++] = face.point.y;
            }

            // The centre, unless it is a hole she could not step out of; never a face above the foot.
            int pick = Astra.Bridge.FootingLaw.Choose(top.y, climbOut, centre ? under.point.y : float.NaN, heights, found);
            if (pick == Astra.Bridge.FootingLaw.Centre) best = under;
            else if (pick >= 0) best = supports[pick];
            return pick != Astra.Bridge.FootingLaw.Nothing;
        }

        static bool bodiesUnread;

        /// <summary>The rigidbody a collider moves with when the physics moves it (not kinematic: a cart, a crate,
        /// a ragdoll); null for one that does not. Read for her every frame she follows, in every game: when this
        /// game's interop cannot read a collider's rigidbody (a getter it stripped), every collider is taken as
        /// still from then on, said once, and she follows as before.</summary>
        public static Rigidbody MovingBody(Collider c)
        {
            if (c == null || bodiesUnread) return null;
            try
            {
                var body = c.attachedRigidbody;
                return body != null && !body.isKinematic ? body : null;
            }
            catch (System.Exception e)
            {
                bodiesUnread = true;
                Astra.Sdk.AstraSdk.Warn?.Invoke($"this game's colliders do not say their rigidbody ({e.GetType().Name}: {e.Message}); bodies that move are taken as still");
                return null;
            }
        }

        /// <summary>A small thing with a body of its own (a kinematic one too: what is in a player's hands often is) this
        /// near the lens: something in the player's hands. Where a collider's rigidbody cannot be read
        /// (<see cref="MovingBody"/>), nothing is.</summary>
        public static bool Held(Collider c, Vector3 lens, float size, float near)
        {
            if (c == null || bodiesUnread) return false;
            try
            {
                if (c.attachedRigidbody == null) return false;
                var bounds = c.bounds;
                return bounds.size.magnitude < size && (bounds.center - lens).magnitude < near;
            }
            catch (System.Exception e)
            {
                bodiesUnread = true;
                Astra.Sdk.AstraSdk.Warn?.Invoke($"this game's colliders do not say their rigidbody ({e.GetType().Name}: {e.Message}); what the player holds is taken as a wall");
                return false;
            }
        }

        /// <summary>The physics moves this collider's body (<see cref="MovingBody"/>).</summary>
        public static bool Moves(Collider c) => MovingBody(c) != null;

        // Started inside it (distance 0, no point): a wall she stands against, not ground below.
        static bool Counts(RaycastHit h, HashSet<int> ignore, bool skipMovingBodies)
        {
            var c = h.collider;
            if (c == null || ignore.Contains(c.GetInstanceID())) return false;
            if (h.distance <= 0f && h.point == Vector3.zero) return false;
            if (!skipMovingBodies) return true;
            var body = h.rigidbody;
            return body == null || body.isKinematic;
        }

        /// <summary>The nearest body the physics moves (a rigidbody that is not kinematic: a cart, a crate, a
        /// ragdoll) a capsule swept along <paramref name="dir"/> meets, skipping <paramref name="ignore"/>; the
        /// rest of what it meets is not looked at. A game's path map (a baked mesh) leaves such bodies out:
        /// they move.</summary>
        public static bool CapsuleCastMoving(Vector3 p1, Vector3 p2, float radius, Vector3 dir, float distance, int mask, HashSet<int> ignore, out RaycastHit nearest)
        {
            int n = Physics.CapsuleCastNonAlloc(p1, p2, radius, dir, PhysicsQuery.Hits, distance, mask, QueryTriggerInteraction.Ignore);
            return Nearest(n, ignore, out nearest, movingOnly: true);
        }

        /// <summary>A rigidbody's own colliders (on it and on its children, not on a child body of its own),
        /// triggers left out, into <paramref name="into"/> (cleared first).</summary>
        public static void BodyColliders(Rigidbody body, List<Collider> into)
        {
            into.Clear();
            if (body == null) return;
            int id = body.GetInstanceID();
#if IL2CPP
            if (!Exists<Collider>()) return;
            foreach (var o in body.GetComponentsInChildren(Il2CppType.Of<Collider>(), false))
            {
                var c = o.TryCast<Collider>();
                if (c != null && !c.isTrigger && c.attachedRigidbody != null && c.attachedRigidbody.GetInstanceID() == id) into.Add(c);
            }
#else
            foreach (var c in body.GetComponentsInChildren<Collider>(false))
                if (!c.isTrigger && c.attachedRigidbody != null && c.attachedRigidbody.GetInstanceID() == id) into.Add(c);
#endif
        }

        static bool Nearest(int n, HashSet<int> ignore, out RaycastHit nearest, bool movingOnly = false)
        {
            nearest = default;
            bool found = false;
            for (int i = 0; i < n; i++)
            {
                var h = PhysicsQuery.Hits[i];
                var c = h.collider;
                if (c == null || ignore.Contains(c.GetInstanceID())) continue;
                // A cast that starts inside a collider reports it at distance 0 with no point: that is
                // her standing in the geometry, not something ahead of her.
                if (h.distance <= 0f && h.point == Vector3.zero) continue;
                if (movingOnly && !Moves(c)) continue;
                if (found && h.distance >= nearest.distance) continue;
                nearest = h;
                found = true;
            }
            return found;
        }
    }
}
