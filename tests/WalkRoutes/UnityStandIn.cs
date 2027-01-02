// SPDX-License-Identifier: MIT
// The little of UnityEngine that the stock follower asks for, so that it walks in a test with no game: vectors, a
// camera, and a world of boxes on a floor (World) in place of the physics. Its own maths is Unity's as documented.
using System;
using System.Collections.Generic;

namespace UnityEngine
{
    public struct Vector3 : IEquatable<Vector3>
    {
        public float x, y, z;
        public Vector3(float x, float y, float z) { this.x = x; this.y = y; this.z = z; }
        public static Vector3 zero => default;
        public static Vector3 one => new Vector3(1, 1, 1);
        public static Vector3 up => new Vector3(0, 1, 0);
        public static Vector3 down => new Vector3(0, -1, 0);
        public static Vector3 forward => new Vector3(0, 0, 1);
        public static Vector3 right => new Vector3(1, 0, 0);
        public float sqrMagnitude => x * x + y * y + z * z;
        public float magnitude => (float)Math.Sqrt(sqrMagnitude);
        public void Normalize() => this = normalized;
        public Vector3 normalized { get { float m = magnitude; return m > 1e-5f ? this / m : zero; } }
        public static Vector3 operator +(Vector3 a, Vector3 b) => new Vector3(a.x + b.x, a.y + b.y, a.z + b.z);
        public static Vector3 operator -(Vector3 a, Vector3 b) => new Vector3(a.x - b.x, a.y - b.y, a.z - b.z);
        public static Vector3 operator -(Vector3 a) => new Vector3(-a.x, -a.y, -a.z);
        public static Vector3 operator *(Vector3 a, float k) => new Vector3(a.x * k, a.y * k, a.z * k);
        public static Vector3 operator *(float k, Vector3 a) => a * k;
        public static Vector3 operator /(Vector3 a, float k) => new Vector3(a.x / k, a.y / k, a.z / k);
        public static bool operator ==(Vector3 a, Vector3 b) => (a - b).sqrMagnitude < 9.99999944e-11f;
        public static bool operator !=(Vector3 a, Vector3 b) => !(a == b);
        public bool Equals(Vector3 o) => x == o.x && y == o.y && z == o.z;
        public override bool Equals(object o) => o is Vector3 v && Equals(v);
        public override int GetHashCode() => HashCode.Combine(x, y, z);
        public override string ToString() => $"({x:0.00}, {y:0.00}, {z:0.00})";
        public static float Dot(Vector3 a, Vector3 b) => a.x * b.x + a.y * b.y + a.z * b.z;
        public static Vector3 Cross(Vector3 a, Vector3 b) => new Vector3(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x);
        public static float Distance(Vector3 a, Vector3 b) => (a - b).magnitude;
        public static Vector3 Lerp(Vector3 a, Vector3 b, float t) => a + (b - a) * Mathf.Clamp01(t);
        public static Vector3 ClampMagnitude(Vector3 v, float max) => v.sqrMagnitude > max * max ? v.normalized * max : v;
        public static Vector3 ProjectOnPlane(Vector3 v, Vector3 n) => v - n * (Dot(v, n) / Dot(n, n));
        public static Vector3 Scale(Vector3 a, Vector3 b) => new Vector3(a.x * b.x, a.y * b.y, a.z * b.z);
        public static float Angle(Vector3 a, Vector3 b)
        {
            float d = (float)Math.Sqrt(a.sqrMagnitude * b.sqrMagnitude);
            return d < 1e-15f ? 0 : Mathf.Acos(Mathf.Clamp(Dot(a, b) / d, -1f, 1f)) * Mathf.Rad2Deg;
        }
        public static float SignedAngle(Vector3 a, Vector3 b, Vector3 axis) => Angle(a, b) * (Dot(axis, Cross(a, b)) < 0 ? -1 : 1);
        public static Vector3 MoveTowards(Vector3 a, Vector3 b, float most)
        {
            var d = b - a;
            float m = d.magnitude;
            return m <= most || m == 0 ? b : a + d / m * most;
        }
        public static Vector3 RotateTowards(Vector3 a, Vector3 b, float most, float mostMagnitude)
        {
            float la = a.magnitude, lb = b.magnitude, angle = Angle(a, b) * Mathf.Deg2Rad;
            float l = Mathf.MoveTowards(la, lb, mostMagnitude);
            if (la < 1e-6f || lb < 1e-6f || angle < 1e-5f) return b.normalized * l;
            var axis = Cross(a, b);
            if (axis.sqrMagnitude < 1e-10f) axis = Math.Abs(a.y) < 0.9f * la ? Cross(a, up) : right;
            return Quaternion.AngleAxis(Mathf.Min(angle, most) * Mathf.Rad2Deg, axis.normalized) * a / la * l;
        }
    }

    public struct Quaternion
    {
        public float x, y, z, w;
        public Quaternion(float x, float y, float z, float w) { this.x = x; this.y = y; this.z = z; this.w = w; }
        public static Quaternion identity => new Quaternion(0, 0, 0, 1);
        public static Quaternion AngleAxis(float degrees, Vector3 axis)
        {
            axis = axis.normalized;
            float h = degrees * Mathf.Deg2Rad / 2, s = Mathf.Sin(h);
            return new Quaternion(axis.x * s, axis.y * s, axis.z * s, Mathf.Cos(h));
        }
        public static Quaternion Inverse(Quaternion q) => new Quaternion(-q.x, -q.y, -q.z, q.w);
        public static Vector3 operator *(Quaternion q, Vector3 v)
        {
            var u = new Vector3(q.x, q.y, q.z);
            var t = Vector3.Cross(u, v) * 2;
            return v + t * q.w + Vector3.Cross(u, t);
        }
    }

    public static class Mathf
    {
        public const float PI = (float)Math.PI, Deg2Rad = PI / 180, Rad2Deg = 180 / PI, Infinity = float.PositiveInfinity;
        public static float Sin(float v) => (float)Math.Sin(v);
        public static float Cos(float v) => (float)Math.Cos(v);
        public static float Tan(float v) => (float)Math.Tan(v);
        public static float Asin(float v) => (float)Math.Asin(v);
        public static float Acos(float v) => (float)Math.Acos(v);
        public static float Atan(float v) => (float)Math.Atan(v);
        public static float Atan2(float y, float x) => (float)Math.Atan2(y, x);
        public static float Sqrt(float v) => (float)Math.Sqrt(v);
        public static float Exp(float v) => (float)Math.Exp(v);
        public static float Pow(float a, float b) => (float)Math.Pow(a, b);
        public static float Abs(float v) => Math.Abs(v);
        public static float Sign(float v) => v >= 0 ? 1 : -1;
        public static float Min(float a, float b) => a < b ? a : b;
        public static float Max(float a, float b) => a > b ? a : b;
        public static int Min(int a, int b) => a < b ? a : b;
        public static int Max(int a, int b) => a > b ? a : b;
        public static float Clamp(float v, float a, float b) => v < a ? a : v > b ? b : v;
        public static int Clamp(int v, int a, int b) => v < a ? a : v > b ? b : v;
        public static float Clamp01(float v) => Clamp(v, 0, 1);
        public static float Lerp(float a, float b, float t) => a + (b - a) * Clamp01(t);
        public static float MoveTowards(float a, float b, float most) => Abs(b - a) <= most ? b : a + Sign(b - a) * most;
        public static int CeilToInt(float v) => (int)Math.Ceiling(v);
        public static int FloorToInt(float v) => (int)Math.Floor(v);
        public static int RoundToInt(float v) => (int)Math.Round(v);
    }

    public struct Color { public float r, g, b, a; public Color(float r, float g, float b, float a = 1) { this.r = r; this.g = g; this.b = b; this.a = a; } }
    public struct Matrix4x4 { public float m00, m11; }
    public struct Vector2
    {
        public float x, y;
        public Vector2(float x, float y) { this.x = x; this.y = y; }
        public float sqrMagnitude => x * x + y * y;
        public float magnitude => (float)Math.Sqrt(sqrMagnitude);
        public Vector2 normalized { get { float m = magnitude; return m > 1e-5f ? new Vector2(x / m, y / m) : default; } }
        public static float Dot(Vector2 a, Vector2 b) => a.x * b.x + a.y * b.y;
        public static Vector2 operator +(Vector2 a, Vector2 b) => new Vector2(a.x + b.x, a.y + b.y);
        public static Vector2 operator -(Vector2 a, Vector2 b) => new Vector2(a.x - b.x, a.y - b.y);
        public static Vector2 operator *(Vector2 a, float k) => new Vector2(a.x * k, a.y * k);
    }
    public struct LayerMask { public static string LayerToName(int layer) => ""; }

    public class Object
    {
        static int ids;
        readonly int id = ++ids;
        public string name = "";
        public int GetInstanceID() => id;
        public static implicit operator bool(Object o) => o is not null;
    }
    public class GameObject : Object { public Transform transform = new Transform(); public int layer; }
    public class Component : Object { public Transform transform = new Transform(); public GameObject gameObject = new GameObject(); }
    public class Transform : Object
    {
        public Vector3 position, forward = Vector3.forward, up = Vector3.up;
        public Quaternion rotation = Quaternion.identity;
        public Transform parent;
        public Vector3 right => Vector3.Cross(up, forward);
        public Vector3 lossyScale => Vector3.one;
        public Vector3 TransformPoint(Vector3 p) => position + rotation * p;
        public Vector3 InverseTransformPoint(Vector3 p) => Quaternion.Inverse(rotation) * (p - position);
        public Vector3 TransformDirection(Vector3 p) => rotation * p;
        public Vector3 InverseTransformDirection(Vector3 p) => p;
        public Vector3 TransformVector(Vector3 p) => p;
        public Vector3 InverseTransformVector(Vector3 p) => p;
    }
    public class Light : Component { }
    public class Rigidbody : Component { public bool isKinematic; public Vector3 velocity, position; public Quaternion rotation; }
    public struct Bounds { public Vector3 center, size; public Vector3 min => center - size / 2; public Vector3 max => center + size / 2; }
    public class Collider : Component { public Rigidbody attachedRigidbody; public bool isTrigger; public Bounds bounds; }
    public class BoxCollider : Collider { public Vector3 center, size; }
    public struct RaycastHit
    {
        public Vector3 point, normal;
        public float distance;
        public Collider collider;
        public Rigidbody rigidbody => collider?.attachedRigidbody;
        public Transform transform => collider?.transform;
    }
    public enum QueryTriggerInteraction { UseGlobal, Ignore, Collide }

    /// <summary>A lens at the player's eyes or behind them; upright, so what is on its picture is angles.</summary>
    public class Camera : Component
    {
        public float fieldOfView = 60, aspect = 16f / 9;
        public bool orthographic;
        /// <summary>The next one that asks for the picture's measures gets an error: the shared walk does first.</summary>
        internal bool Fails;
        public Matrix4x4 projectionMatrix => Fails && !(Fails = false) ? throw new System.InvalidOperationException("the camera fails") : new Matrix4x4 { m11 = 1 / Mathf.Tan(fieldOfView * Mathf.Deg2Rad / 2), m00 = 1 / (Mathf.Tan(fieldOfView * Mathf.Deg2Rad / 2) * aspect) };
        public Vector3 WorldToViewportPoint(Vector3 p)
        {
            var d = p - transform.position;
            float along = Vector3.Dot(d, transform.forward), half = Mathf.Tan(fieldOfView * Mathf.Deg2Rad / 2) * Mathf.Max(Mathf.Abs(along), 1e-4f);
            return new Vector3(0.5f + Vector3.Dot(d, transform.right) / (2 * half * aspect), 0.5f + Vector3.Dot(d, transform.up) / (2 * half), along);
        }
    }

    public static class Time { public static int frameCount; public static float realtimeSinceStartup, unscaledTime, time, deltaTime, unscaledDeltaTime; }

    public static class Physics
    {
        public const int DefaultRaycastLayers = -5;
        public static bool Linecast(Vector3 a, Vector3 b, int mask, QueryTriggerInteraction _) => World.Cast(a, (b - a).normalized, (b - a).magnitude, 0, 0, null, out var _);
    }

    /// <summary>What there is to stand on and to walk into: a floor at height 0 and boxes on it.</summary>
    public static class World
    {
        public static readonly List<BoxCollider> Boxes = new List<BoxCollider>();
        static readonly Collider Floor = new Collider { name = "floor" };
        /// <summary>The floor's height at (x, z), NaN where there is none; null: 0 everywhere. And what it is of there.</summary>
        public static Func<float, float, float> Height;
        public static Func<float, float, Collider> Under;

        /// <summary>How many were asked so far.</summary>
        public static long Casts;

        public static void Clear()
        {
            Boxes.Clear();
            Height = null;
            Under = null;
        }

        /// <summary>A box the physics moves (a cart).</summary>
        public static BoxCollider Cart(float x0, float z0, float x1, float z1, float tall)
        {
            Box(x0, z0, x1, z1, tall);
            var box = Boxes[^1];
            box.name = "cart";
            box.center = box.bounds.center;
            box.attachedRigidbody = new Rigidbody { name = "cart", position = box.bounds.center };
            return box;
        }

        /// <summary>A box over the ground from (x0, z0) to (x1, z1), this tall.</summary>
        public static void Box(float x0, float z0, float x1, float z1, float tall)
        {
            var b = new Bounds { center = new Vector3((x0 + x1) / 2, tall / 2, (z0 + z1) / 2), size = new Vector3(x1 - x0, tall, z1 - z0) };
            Boxes.Add(new BoxCollider { name = "wall", bounds = b, size = b.size });
        }

        /// <summary>The nearest thing an upright capsule meets on its way: its middle's lower end at <paramref name="from"/>,
        /// <paramref name="high"/> to the upper one, <paramref name="radius"/> thick (0 and 0: a ray). Started inside a
        /// thing it does not meet it, as Unity's casts.</summary>
        public static bool Cast(Vector3 from, Vector3 dir, float far, float high, float radius, HashSet<int> ignore, out RaycastHit best, Predicate<Collider> only = null)
        {
            Casts++;
            best = default;
            best.distance = float.MaxValue;
            float floor = Height == null ? 0 : Height(from.x, from.z);
            if (only == null && dir.y < -1e-6f && from.y - radius > floor)
            {
                float d = (from.y - radius - floor) / -dir.y;
                if (d <= far) best = new RaycastHit { distance = d, normal = Vector3.up, point = new Vector3(from.x + dir.x * d, floor, from.z + dir.z * d), collider = Under?.Invoke(from.x, from.z) ?? Floor };
            }
            foreach (var box in Boxes)
            {
                if (ignore != null && ignore.Contains(box.GetInstanceID())) continue;
                if (only != null && !only(box)) continue;
                Vector3 lo = box.bounds.min, hi = box.bounds.max;
                Vector3 a = new Vector3(lo.x - radius, lo.y - radius - high, lo.z - radius), b = new Vector3(hi.x + radius, hi.y + radius, hi.z + radius);
                float enter = float.MinValue, leave = float.MaxValue;
                Vector3 n = Vector3.zero;
                if (!Slab(from.x, dir.x, a.x, b.x, Vector3.right, ref enter, ref leave, ref n) || !Slab(from.y, dir.y, a.y, b.y, Vector3.up, ref enter, ref leave, ref n)
                    || !Slab(from.z, dir.z, a.z, b.z, Vector3.forward, ref enter, ref leave, ref n)) continue;
                if (enter < 0 || enter > far || enter > leave || enter >= best.distance) continue;
                var at = from + dir * enter;
                best = new RaycastHit
                {
                    distance = enter, normal = n, collider = box,
                    point = new Vector3(Mathf.Clamp(at.x, lo.x, hi.x), Mathf.Clamp(at.y, lo.y, hi.y), Mathf.Clamp(at.z, lo.z, hi.z)),
                };
            }
            return best.collider is not null;
        }

        static bool Slab(float from, float dir, float lo, float hi, Vector3 axis, ref float enter, ref float leave, ref Vector3 normal)
        {
            if (Math.Abs(dir) < 1e-9f) return from > lo && from < hi;
            float a = (lo - from) / dir, b = (hi - from) / dir;
            if (Math.Min(a, b) > enter) { enter = Math.Min(a, b); normal = axis * (dir > 0 ? -1 : 1); }
            leave = Math.Min(leave, Math.Max(a, b));
            return enter <= leave;
        }
    }
}

namespace UnityEngine.AI
{
    // No game in this test has a baked mesh.
    public enum NavMeshPathStatus { PathComplete, PathPartial, PathInvalid }
    public class NavMeshPath { public Vector3[] corners = new Vector3[0]; public NavMeshPathStatus status = NavMeshPathStatus.PathInvalid; }
    public struct NavMeshHit { public Vector3 position, normal; public float distance; }
    public struct NavMeshQueryFilter { public int agentTypeID, areaMask; }
    public struct NavMeshBuildSettings { public int agentTypeID; public float agentRadius, agentHeight; }
    public static class NavMesh
    {
        public const int AllAreas = -1;
        public static int GetSettingsCount() => 0;
        public static NavMeshBuildSettings GetSettingsByIndex(int i) => default;
        public static string GetSettingsNameFromID(int id) => "";
        public static bool SamplePosition(Vector3 p, out NavMeshHit hit, float r, NavMeshQueryFilter f) { hit = default; return false; }
        public static bool SamplePosition(Vector3 p, out NavMeshHit hit, float r, int areas) { hit = default; return false; }
        public static bool FindClosestEdge(Vector3 p, out NavMeshHit hit, NavMeshQueryFilter f) { hit = default; return false; }
        public static bool Raycast(Vector3 a, Vector3 b, out NavMeshHit hit, NavMeshQueryFilter f) { hit = default; return false; }
        public static bool CalculatePath(Vector3 a, Vector3 b, NavMeshQueryFilter f, NavMeshPath path) => false;
    }
}

namespace Astra.Unity
{
    using Astra.Bridge;
    using UnityEngine;

    /// <summary>The bridge's axes: Unity's z the other way.</summary>
    static class Wire { public static Vector3 Back(Vec3 v) => new Vector3((float)v.X, (float)v.Y, (float)-v.Z); }
    static class Runtime { public static bool Connected => true; public static bool Drawn => true; }
    static class MyPluginInfo { public const string PLUGIN_GUID = "astra.unity-foundation", PLUGIN_NAME = "Astra", PLUGIN_VERSION = "0.0.0"; }

    /// <summary>The physics queries as the foundation's own Compat answers them, over <see cref="World"/>.</summary>
    static class Compat
    {
        public static T As<T>(object o) where T : class => o as T;
        public static bool Raycast(Vector3 origin, Vector3 dir, float distance, int mask, HashSet<int> ignore, out RaycastHit hit) =>
            World.Cast(origin, dir.normalized, distance, 0, 0, ignore, out hit);
        public static bool CapsuleCast(Vector3 p1, Vector3 p2, float radius, Vector3 dir, float distance, int mask, HashSet<int> ignore, out RaycastHit hit) =>
            World.Cast(p1.y < p2.y ? p1 : p2, dir.normalized, distance, Mathf.Abs(p1.y - p2.y), radius, ignore, out hit);
        public static bool CapsuleCastMoving(Vector3 p1, Vector3 p2, float radius, Vector3 dir, float distance, int mask, HashSet<int> ignore, out RaycastHit hit) =>
            World.Cast(p1.y < p2.y ? p1 : p2, dir.normalized, distance, Mathf.Abs(p1.y - p2.y), radius, ignore, out hit, Moves);
        public static bool Support(Vector3 top, float radius, float reach, int mask, HashSet<int> ignore, float minUp, float climbOut, bool skipMovingBodies, out RaycastHit best) =>
            World.Cast(top, Vector3.down, reach, 0, 0, ignore, out best) && best.normal.y > minUp && !(skipMovingBodies && Moves(best.collider));
        public static Rigidbody MovingBody(Collider c) => c?.attachedRigidbody;
        public static bool Moves(Collider c) => MovingBody(c) is not null;
        public static bool Held(Collider c, Vector3 lens, float size, float near) => false;
        public static void BodyColliders(Rigidbody body, List<Collider> into)
        {
            into.Clear();
            into.AddRange(World.Boxes.FindAll(b => b.attachedRigidbody == body));
        }
    }
}
