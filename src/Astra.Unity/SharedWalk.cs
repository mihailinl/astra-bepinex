// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using Astra.Bridge;
using Astra.Sdk;
using UnityEngine;

namespace Astra.Unity
{
    /// <summary>astra-reshade's behaviour/astra_behaviour.h.</summary>
    static class Behaviour
    {
        internal const string Lib = "astra_behaviour";
        const CallingConvention C = CallingConvention.Cdecl;
        [StructLayout(LayoutKind.Sequential)] internal struct Game { public double Keep, FollowStart, RoamRadius, TopSpeed, RunOff, Calm, Jog, Over, Teleport, Behind, Aside; public uint SpotEvery, WayEvery, Chance, Waits; }
        [StructLayout(LayoutKind.Sequential)] internal struct Facts { public double Dt, Clock, X, Y, Z, Yaw, Ground, Size, OwnSize; public int Seen, OffGround, HasMap, Floorless, Held, Barred; public double HoldX, HoldY; public int Carried, Pad; public double FloorX, FloorY, FloorZ, FloorYaw; }
        [StructLayout(LayoutKind.Sequential)] internal struct Question { public int Number, What, ByMap, Walks; public double X, Y, Z, ToX, ToY, ToZ; }
        [StructLayout(LayoutKind.Sequential)] internal struct Answer { public int Number, Says; public double X, Y, Left; }
        [StructLayout(LayoutKind.Sequential)] internal struct Want { public int Moves, Put; public double X, Y, Z, StepX, StepY; }
        [StructLayout(LayoutKind.Sequential)] internal struct Went { public double X, Y, Z; }
        [StructLayout(LayoutKind.Sequential)] internal struct Stride { public double X, Y, Z, Yaw, Vx, Vy; }
        [StructLayout(LayoutKind.Sequential)] internal struct Her { public double X, Y, Z, Yaw, Vx, Vy, Speed; public int Placed, Mode, Vanished, Appeared, Settled, Pad; public double ToX, ToY; }
        [DllImport(Lib, CallingConvention = C)] internal static extern int astra_behaviour_version();
        [DllImport(Lib, CallingConvention = C)] internal static extern IntPtr astra_behaviour_new(ref Game game);
        [DllImport(Lib, CallingConvention = C)] internal static extern void astra_behaviour_free(IntPtr b);
        [DllImport(Lib, CallingConvention = C)] internal static extern void astra_behaviour_here(IntPtr b, ref Stride at);
        [DllImport(Lib, CallingConvention = C)] internal static extern void astra_behaviour_gone(IntPtr b);
        [DllImport(Lib, CallingConvention = C)] internal static extern int astra_behaviour_ask(IntPtr b, ref Facts facts, [Out] Question[] q, int most);
        [DllImport(Lib, CallingConvention = C)] internal static extern void astra_behaviour_answer(IntPtr b, [In] Answer[] a, int n);
        [DllImport(Lib, CallingConvention = C)] internal static extern void astra_behaviour_think(IntPtr b, out Want want);
        [DllImport(Lib, CallingConvention = C)] internal static extern void astra_behaviour_moved(IntPtr b, ref Went went, out Her her);
        // Asked for by name afterwards, a library already in the process is found wherever it lies.
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] internal static extern IntPtr LoadLibraryW(string path);
    }

    /// <summary>
    /// The walk every game shares (astra_behaviour.dll, from astra-reshade), in Unity's hands: it says where she wants to
    /// go and what it has to know, this answers with the game's own casts and the integration's path hint, and moves her past
    /// its walls and over its ground. The game's doors (<see cref="DoorWay"/>) and the bodies its physics moves
    /// (<see cref="BodyRound"/>) are met here: the library hears where she is to stand or to pass.
    /// Only where that library lies beside the foundation (<see cref="Load"/>); <see cref="FollowBrain"/> keeps what it does
    /// not have yet: her rests, her stream, waiting on a mod's word.
    /// </summary>
    sealed class SharedWalk : IDisposable
    {
        const float Radius = 0.25f, Slim = 0.2f, Height = 1.6f, StepUp = FootingLaw.StepUp, Skin = 0.02f, Lift = 0.5f;
        const int Knows = 1, Free = 2, Clears = 4, Leads = 5, Stands = 0, Follows = 1, Version = 2;

        readonly Footing feet = new Footing { HoldWithoutGround = false };
        readonly Behaviour.Question[] q = new Behaviour.Question[Most];
        readonly Behaviour.Answer[] a = new Behaviour.Answer[Most];
        /// <summary>Questions answered at a time; what was asked, for the log and the route test.</summary>
        internal static int Most = 1;
        internal long Asked, Rounds, MostAsked;

        IntPtr b;
        Behaviour.Game game;
        double clock = 1;
        int vanished, appeared, settled, mode, lastFrame = -10;
        // Her way to where she goes, and how long the one to you is; the doors and the bodies on it.
        readonly PathSteer way = new PathSteer(), round = new PathSteer();
        readonly DoorWay doors = new DoorWay();
        readonly BodyRound bodies = new BodyRound { Radius = Radius, Height = Height };
        readonly List<Vector3> roundCorners = new List<Vector3>();
        readonly PathCursor leg = new PathCursor();
        float wayAsked, roundAsked, bodiesIn, speed;
        bool bodiesFailed;
        // A body she was not led round (no free way, or against it already) is a wall to her for a while.
        const float WallFor = 2;
        int wallBody, sizedBody;
        bool sizedFits;
        float wallIn, sizedIn, waitedAt = -10;
        Vector3 to;
        // Where it left her, on what and how that was turned, and whether you stand on the same.
        Vector3 left, turned, yours;
        int carrier;
        bool placed, together;
        uint chance;
        float tellIn;
        double slowest;

        /// <summary>The library is in <paramref name="folder"/> and is one this knows.</summary>
        internal static bool Load(string folder, Action<string> note)
        {
            try
            {
                string path = Path.Combine(folder, Behaviour.Lib + ".dll");
                if (!File.Exists(path)) return false;
                if (Behaviour.LoadLibraryW(path) == IntPtr.Zero)
                {
                    note($"the shared walk did not load (error {Marshal.GetLastWin32Error()}): {path}");
                    return false;
                }
                int version = Behaviour.astra_behaviour_version();
                if (version != Version) note($"the shared walk is version {version}, not {Version}: not used");
                return version == Version;
            }
            catch (Exception e)
            {
                note("the shared walk did not load: " + e.Message);
                return false;
            }
        }

        internal SharedWalk(uint chance = 0) => this.chance = chance != 0 ? chance : (uint)Environment.TickCount | 1;

        public void Dispose()
        {
            if (b != IntPtr.Zero) Behaviour.astra_behaviour_free(b);
            b = IntPtr.Zero;
        }

        // Ahead is x, left is y, up is z there.
        static Vector3 Here(double x, double y, double z) => new Vector3((float)-y, (float)z, (float)x);
        static double Yaw(Vector3 v) => Math.Atan2(-v.x, v.z) * 180 / Math.PI;

        /// <summary>One frame of hers. After frames another had her it takes her where she is, in the stride she is in; not
        /// in the world yet, she comes when there is room for her.</summary>
        internal void Step(FrameContext f, Action<string> note = null)
        {
            var her = f.Her;
            var p = f.Player.Value;
            var s = f.Follow;
            // (her size is the library's to fit: the game's own numbers)
            float wider = Mathf.Max(f.Wider, 1), unit = Mathf.Max(f.Unit, 1e-3f);
            float keep = s.KeepDistance / wider, start = s.FollowStart / wider;
            if (b == IntPtr.Zero || Math.Abs(game.Keep - keep) > 0.01 || Math.Abs(game.FollowStart - start) > 0.01 || Math.Abs(game.Teleport - s.TeleportDistance) > 0.01)
            {
                Dispose();
                game = new Behaviour.Game
                {
                    Keep = keep, FollowStart = start, RoamRadius = s.RoamRadius > 0 ? s.RoamRadius - s.KeepDistance + keep : -1, Teleport = s.TeleportDistance,
                    TopSpeed = GaitLaw.RunTop, RunOff = 2.5, Over = 1, Behind = -1.953, Aside = 1.639, Chance = chance, Waits = 1,
                };
                b = Behaviour.astra_behaviour_new(ref game);
                vanished = appeared = settled = mode = 0;
                lastFrame = -10;
            }
            var off = p.Feet - her.Position;
            if (f.Newcomer && (Flat(off) > s.TeleportDistance || Mathf.Abs(off.y) > s.TeleportDistance)) her.Placed = false;
            f.Newcomer = false;
            bool goesOn = Time.frameCount == lastFrame + 1;
            if (!her.Placed)
            {
                // (a frame or two without you is no new wait)
                bool anew = placed || Time.unscaledTime - waitedAt > ArriveLaw.GoneFor;
                waitedAt = Time.unscaledTime;
                if (anew)
                {
                    Behaviour.astra_behaviour_gone(b);
                    NewWalk();
                    carrier = 0;
                    note?.Invoke("shared walk: she is not here yet, and comes when there is room for her");
                }
            }
            else if (!goesOn || !placed)
            {
                var v = Gait.Moving(f).Velocity;
                var at = her.Position;
                var stride = new Behaviour.Stride { X = at.z, Y = -at.x, Z = at.y, Yaw = Yaw(her.Facing), Vx = v.z, Vy = -v.x };
                Behaviour.astra_behaviour_here(b, ref stride);
                feet.Reset();
                mode = 0;
                NewWalk();
                carrier = 0;
                note?.Invoke($"shared walk: takes her at {v.magnitude:0.0} units/s, you {Flat(p.Feet - at):0.0} away");
            }
            lastFrame = Time.frameCount;
            clock += f.DeltaTime;

            var ahead = FollowBrain.Horizontal(p.Forward);
            if (ahead == Vector3.zero) ahead = FollowBrain.Horizontal(f.Camera.transform.forward);
            var facts = new Behaviour.Facts
            {
                Dt = f.DeltaTime, Clock = clock, X = p.Feet.z, Y = -p.Feet.x, Z = p.Feet.y, Yaw = Yaw(ahead), Ground = her.Position.y,
                Size = f.Scale / unit, OwnSize = unit, Seen = 1, OffGround = p.Grounded ? 0 : 1, HasMap = f.Paths != null ? 1 : 0,
                Floorless = her.Placed || f.GroundBelow(p.Feet + Vector3.up * 0.5f, 3f, out _) ? 0 : 1,
            };
            if (her.Placed)
            {
                Ride(f, p, ref facts);
                Meet(f, ref facts, note);
            }
            wallIn -= f.DeltaTime;
            sizedIn -= f.DeltaTime;
            wayAsked += f.DeltaTime;
            roundAsked += f.DeltaTime;
            long asked = 0, began = System.Diagnostics.Stopwatch.GetTimestamp();
            for (int n; (n = Behaviour.astra_behaviour_ask(b, ref facts, q, Most)) > 0; asked += n, Rounds++)
            {
                for (int i = 0; i < n; i++) a[i] = q[i].What == Leads ? Way(f, p.Feet, q[i], note)
                    : new Behaviour.Answer { Number = q[i].Number, Says = Says(f, p.Feet, q[i]) ? 1 : 0 };
                Behaviour.astra_behaviour_answer(b, a, n);
            }
            slowest = Math.Max(slowest, (System.Diagnostics.Stopwatch.GetTimestamp() - began) * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
            Asked += asked;
            MostAsked = Math.Max(MostAsked, asked);

            Behaviour.astra_behaviour_think(b, out var want);
            if (want.Put != 0)
            {
                feet.Reset();
                NewWalk();
                var at = Here(want.X, want.Y, want.Z);
                // (the first time the ground there may be up to a metre off yours: Arrives)
                if (!her.Placed && f.GroundBelow(at + Vector3.up * 1.5f, 3f, out var ground) && Mathf.Abs(ground.point.y - at.y) < 1f) at.y = ground.point.y;
                her.Position = at;
                her.Placed = true;
                her.Airborne = false;
                her.Cut();
            }
            else if (want.Moves != 0)
            {
                var wanted = Here(want.StepX, want.StepY, 0);
                var step = Slide(f, wanted);
                // Along a wall no step turns toward you in your personal space, where she asked for none.
                var toYou = new Vector3(p.Feet.x - her.Position.x, 0, p.Feet.z - her.Position.z);
                float near = toYou.magnitude;
                if (near > 1e-3f && near < s.KeepDistance - GaitLaw.SpaceGive)
                {
                    toYou /= near;
                    float mine = Mathf.Max(0, Vector3.Dot(wanted, toYou)) + 1e-4f, nearer = Vector3.Dot(step, toYou);
                    // (taken off, what is left may lead into the wall)
                    if (nearer > mine) step = Slide(f, step - toYou * nearer);
                    if (Vector3.Dot(step, toYou) > mine) step = Vector3.zero;
                }
                // Strolling or halting, never off the ground she stands on.
                if (mode == Follows || step.sqrMagnitude < 1e-8f || FollowBrain.WalkableTo(f, feet, her.Position, her.Position + step))
                    her.Position += step;
            }
            if (her.Placed) feet.Step(f, her.Position);
            var stood = her.Position;
            var went = new Behaviour.Went { X = stood.z, Y = -stood.x, Z = stood.y };
            Behaviour.astra_behaviour_moved(b, ref went, out var now);
            placed = her.Placed = now.Placed != 0;
            left = stood;
            yours = p.Feet;
            if (!placed) return;
            to = Here(now.ToX, now.ToY, stood.y);
            speed = (float)now.Speed;
            her.Facing = Here(Math.Cos(now.Yaw * Math.PI / 180), Math.Sin(now.Yaw * Math.PI / 180), 0);
            if (now.Vanished != vanished)
            {
                f.Cues.Trigger("teleport_out");
                note?.Invoke($"shared walk: teleport: you {Flat(p.Feet - stood):0.0} away, {p.Feet.y - stood.y:0.0} up, {Says(mode)}");
            }
            if (now.Appeared != appeared) f.Cues.Trigger("teleport_in");
            if (now.Settled != settled) f.Cues.Trigger("teleport_done");
            vanished = now.Vanished;
            appeared = now.Appeared;
            settled = now.Settled;
            if (now.Mode != mode) note?.Invoke($"shared walk: {Says(now.Mode)}, you {Flat(p.Feet - stood):0.0} away");
            mode = now.Mode;
            if (note == null || (tellIn -= f.DeltaTime) > 0) return;
            tellIn = 5;
            note($"shared walk: {Says(mode)}, you {Flat(p.Feet - stood):0.0} away, {now.Speed:0.0} units/s; {MostAsked} questions and {slowest:0.0} ms in a frame at most");
            MostAsked = 0;
            slowest = 0;
        }

        /// <summary>Another way from here on: what was met on the last one is not on this.</summary>
        void NewWalk()
        {
            way.Reset();
            round.Reset();
            doors.Reset();
            bodies.Reset();
            leg.Clear();
            wayAsked = roundAsked = bodiesIn = wallIn = sizedIn = speed = 0;
            to = Vector3.zero;
        }

        /// <summary>What she stands on took her along (<see cref="Her.Carrier"/>), if a brain has not put her there already
        /// by <see cref="FrameContext.Carried"/>; and you, if you stand on the same.</summary>
        void Ride(FrameContext f, PlayerInfo p, ref Behaviour.Facts facts)
        {
            var her = f.Her;
            int id = her.Carrier != null ? her.Carrier.GetInstanceID() : 0;
            bool same = id != 0 && id == carrier;
            carrier = id;
            if (id == 0) return;
            var ahead = her.Carrier.TransformDirection(Vector3.forward);
            var went = her.Position - left;
            if (same && went.sqrMagnitude < 1e-8f) went = f.Carried;
            if (p.Grounded || !same) together = Together(f, p.Feet, went);
            if (same)
            {
                her.Position = left + went;
                var before = new Vector3(turned.x, 0, turned.z);
                var now = new Vector3(ahead.x, 0, ahead.z);
                float turn = before.sqrMagnitude < 1e-3f || now.sqrMagnitude < 1e-3f ? 0 : -Vector3.SignedAngle(before, now, Vector3.up);
                if (went != Vector3.zero || Mathf.Abs(turn) > 1e-3f)
                {
                    facts.Carried = together ? 2 : 1;
                    facts.FloorX = went.z;
                    facts.FloorY = -went.x;
                    facts.FloorZ = went.y;
                    facts.FloorYaw = turn;
                    facts.Ground = her.Position.y;
                }
            }
            turned = ahead;
        }

        bool Together(FrameContext f, Vector3 you, Vector3 went)
        {
            if (f.GroundBelow(you + Vector3.up * 0.5f, 3f, out var under) && under.collider != null)
            {
                if (feet.OnGround && feet.Ground.collider == under.collider) return true;
                for (var t = under.collider.transform; t != null; t = t.parent)
                    if (t == f.Her.Carrier) return true;
            }
            // (a floor whose colliders are not its own: you went as it did)
            var yourWay = you - yours;
            return went.sqrMagnitude > 1e-6f ? (yourWay - went).sqrMagnitude < went.sqrMagnitude * 0.25f : together;
        }

        /// <summary>What stands on the way to where she heads: a closed door of the game, or a body its physics moves.</summary>
        void Meet(FrameContext f, ref Behaviour.Facts facts, Action<string> note)
        {
            var her = f.Her.Position;
            if (mode == Stands || to == Vector3.zero)
            {
                doors.Reset();
                leg.Clear();
                bodiesIn = 0;
                return;
            }
            doors.OpensDoors = mode == Follows;
            doors.Note = note;
            var step = f.Doors == null ? DoorStep.Walk : doors.Step(f, her, speed, to, out _);
            if (step != DoorStep.Walk)
            {
                var at = doors.Door?.At ?? her;
                facts.Held = 1;
                facts.HoldX = at.z;
                facts.HoldY = -at.x;
                // (a stroll opens none: it ends)
                facts.Barred = step == DoorStep.Wall || mode != Follows ? 1 : 0;
                return;
            }
            if (bodiesFailed) return;
            if ((bodiesIn -= f.DeltaTime) <= 0)
            {
                bodiesIn = BodyRound.CheckEvery;
                leg.Clear();
                try
                {
                    if (bodies.Way(f, her, to, roundCorners))
                    {
                        foreach (var c in roundCorners) leg.Add(c.x, c.y, c.z);
                        leg.Add(to.x, to.y, to.z);
                    }
                    else if (bodies.Body != null)
                    {
                        wallBody = bodies.Body.GetInstanceID();
                        wallIn = WallFor;
                    }
                }
                catch (Exception e)
                {
                    bodiesFailed = true;
                    leg.Clear();
                    AstraSdk.Warn?.Invoke($"her way round bodies that move failed ({e.GetType().Name}: {e.Message}); she walks as if there were none");
                }
            }
            leg.Advance(her.x, her.z);
            if (leg.Straight || !leg.Next(out float x, out _, out float z)) return;
            facts.Held = 2;
            facts.HoldX = z;
            facts.HoldY = -x;
        }

        Behaviour.Answer Way(FrameContext f, Vector3 you, in Behaviour.Question o, Action<string> note)
        {
            var at = Here(o.X, o.Y, o.Z);
            var goal = Here(o.ToX, o.ToY, o.ToZ);
            bool toYou = (goal - you).sqrMagnitude < 1e-4f;
            int says = (toYou ? round : way).Way(f, at, goal, toYou ? roundAsked : wayAsked, toYou ? null : note, out var next, out float left);
            if (toYou) roundAsked = 0;
            else wayAsked = 0;
            return new Behaviour.Answer { Number = o.Number, Says = says, X = next.z, Y = -next.x, Left = left };
        }

        static string Says(int mode) => mode == 0 ? "stands" : mode == Follows ? "comes along" : "strolls";
        static float Flat(Vector3 v) => new Vector2(v.x, v.z).magnitude;

        bool Says(FrameContext f, Vector3 you, in Behaviour.Question o)
        {
            var at = Here(o.X, o.Y, o.Z);
            switch (o.What)
            {
                case Knows: return true;
                case Free when !f.Her.Placed: return Arrives(f, you, at);
                case Clears when !f.Her.Placed: return true; // (Arrives has looked)
                case Free: return f.SupportBelow(at + Vector3.up * StepUp, StepUp + FootingLaw.StepDown, 0.2f, out _);
                case Clears:
                    var to = Here(o.ToX, o.ToY, o.ToZ);
                    // After you she may drop off a ledge; a place beside you, and a stroll, is on the ground all the way.
                    bool grounded = (mode != 0 && mode != Follows) || (at - you).sqrMagnitude < 1e-4f;
                    return Clear(f, at, to, past: (at - you).sqrMagnitude >= 1e-4f) && (!grounded || FollowBrain.WalkableTo(f, feet, at, to));
                default: return false;
            }
        }

        /// <summary>A place she may appear at the first time: nothing between it and your chest, ground within a metre of
        /// your feet's height (<see cref="FrameContext.TrySpotNear"/>'s own rules).</summary>
        static bool Arrives(FrameContext f, Vector3 you, Vector3 at)
        {
            var way = new Vector3(at.x - you.x, 0, at.z - you.z);
            float far = way.magnitude;
            return (far < 1e-3f || !f.Raycast(you + Vector3.up * 1.2f, way / far, far, out _))
                && f.GroundBelow(at + Vector3.up * 1.5f, 3f, out var ground) && Mathf.Abs(ground.point.y - you.y) < 1f;
        }

        /// <summary>A body that moves, and one she is led round.</summary>
        bool Passes(Collider c, float feetAt)
        {
            if (bodiesFailed || !Compat.Moves(c)) return false;
            int id = c.GetInstanceID();
            if (wallIn > 0 && id == wallBody) return false;
            if (sizedIn > 0 && id == sizedBody) return sizedFits;
            sizedBody = id;
            sizedIn = BodyRound.CheckEvery;
            return sizedFits = bodies.Fits(c, feetAt);
        }

        // As the way the player went is looked along (TrailHint): slim, over ground that rises. past: a body the physics
        // moves is no wall, she is led round it (Meet).
        bool Clear(FrameContext f, Vector3 a, Vector3 b, bool past)
        {
            var d = b - a;
            float len = d.magnitude;
            if (len < 1e-3f) return true;
            for (float up = StepUp; up < StepUp + 2 * Lift; up += Lift)
            {
                if (!f.CapsuleCast(a + Vector3.up * (up + Slim), a + Vector3.up * (Height - Slim), Slim, d / len, len, out var hit)) return true;
                if (hit.normal.y <= 0.5f) return past && Passes(hit.collider, a.y);
            }
            return true;
        }

        static Vector3 Slide(FrameContext f, Vector3 step)
        {
            var moved = Vector3.zero;
            var at = f.Her.Position;
            for (int i = 0; i < 2 && step.sqrMagnitude > 1e-8f; i++)
            {
                float len = step.magnitude;
                var dir = step / len;
                if (!f.CapsuleCast(at + moved + Vector3.up * (StepUp + Radius), at + moved + Vector3.up * (Height - Radius), Radius, dir, len + Skin, out var hit)) return moved + step;
                float free = Mathf.Max(0, hit.distance - Skin);
                moved += dir * free;
                var n = new Vector3(hit.normal.x, 0, hit.normal.z);
                if (n.sqrMagnitude < 1e-6f) break;
                n.Normalize();
                var rest = step - dir * free;
                step = rest - n * Vector3.Dot(rest, n);
            }
            return moved;
        }
    }
}
