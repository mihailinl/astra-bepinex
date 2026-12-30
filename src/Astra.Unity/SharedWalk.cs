// SPDX-License-Identifier: MIT
using System;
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
        [StructLayout(LayoutKind.Sequential)] internal struct Game { public double Keep, FollowStart, RoamRadius, TopSpeed, RunOff, Calm, Jog, Over, Teleport, Behind, Aside; public uint SpotEvery, WayEvery, Chance, Pad; }
        [StructLayout(LayoutKind.Sequential)] internal struct Facts { public double Dt, Clock, X, Y, Z, Yaw, Ground, Size, OwnSize; public int Seen, OffGround; }
        [StructLayout(LayoutKind.Sequential)] internal struct Question { public int Number, What, ByMap, Walks; public double X, Y, Z, ToX, ToY, ToZ; }
        [StructLayout(LayoutKind.Sequential)] internal struct Answer { public int Number, Says; }
        [StructLayout(LayoutKind.Sequential)] internal struct Want { public int Moves, Put; public double X, Y, Z, StepX, StepY; }
        [StructLayout(LayoutKind.Sequential)] internal struct Went { public double X, Y, Z; }
        [StructLayout(LayoutKind.Sequential)] internal struct Stride { public double X, Y, Z, Yaw, Vx, Vy; }
        [StructLayout(LayoutKind.Sequential)] internal struct Her { public double X, Y, Z, Yaw, Vx, Vy, Speed; public int Placed, Mode, Vanished, Appeared, Settled, Pad; }
        [DllImport(Lib, CallingConvention = C)] internal static extern int astra_behaviour_version();
        [DllImport(Lib, CallingConvention = C)] internal static extern IntPtr astra_behaviour_new(ref Game game);
        [DllImport(Lib, CallingConvention = C)] internal static extern void astra_behaviour_free(IntPtr b);
        [DllImport(Lib, CallingConvention = C)] internal static extern void astra_behaviour_here(IntPtr b, ref Stride at);
        [DllImport(Lib, CallingConvention = C)] internal static extern int astra_behaviour_ask(IntPtr b, ref Facts facts, [Out] Question[] q, int most);
        [DllImport(Lib, CallingConvention = C)] internal static extern void astra_behaviour_answer(IntPtr b, [In] Answer[] a, int n);
        [DllImport(Lib, CallingConvention = C)] internal static extern void astra_behaviour_think(IntPtr b, out Want want);
        [DllImport(Lib, CallingConvention = C)] internal static extern void astra_behaviour_moved(IntPtr b, ref Went went, out Her her);
        // Asked for by name afterwards, a library already in the process is found wherever it lies.
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] internal static extern IntPtr LoadLibraryW(string path);
    }

    /// <summary>
    /// The walk every game shares (astra_behaviour.dll, from astra-reshade), in Unity's hands: it says where she wants to
    /// go and what it has to know, this answers with the game's own casts and moves her past its walls and over its ground.
    /// Only where that library lies beside the foundation (<see cref="Load"/>); <see cref="FollowBrain"/> keeps what it does
    /// not have yet: her first arrival, her rests, what carries her, waiting on a mod's word.
    /// </summary>
    sealed class SharedWalk : IDisposable
    {
        const float Radius = 0.25f, Slim = 0.2f, Height = 1.6f, StepUp = FootingLaw.StepUp, Skin = 0.02f, Lift = 0.5f;
        const int Knows = 1, Free = 2, Clears = 4, Follows = 1;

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
                if (version != 1) note($"the shared walk is version {version}, not 1: not used");
                return version == 1;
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

        /// <summary>One frame of hers, she being in the world. After frames another had her it takes her where she is, in
        /// the stride she is in.</summary>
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
                    TopSpeed = GaitLaw.RunTop, RunOff = 2.5, Over = 1, Behind = -1.953, Aside = 1.639, Chance = chance,
                };
                b = Behaviour.astra_behaviour_new(ref game);
                vanished = appeared = settled = mode = 0;
                lastFrame = -10;
            }
            if (Time.frameCount != lastFrame + 1)
            {
                var v = Gait.Moving(f).Velocity;
                var at = her.Position;
                var stride = new Behaviour.Stride { X = at.z, Y = -at.x, Z = at.y, Yaw = Yaw(her.Facing), Vx = v.z, Vy = -v.x };
                Behaviour.astra_behaviour_here(b, ref stride);
                feet.Reset();
                mode = 0;
                note?.Invoke($"shared walk: takes her at {v.magnitude:0.0} units/s, you {Flat(p.Feet - at):0.0} away");
            }
            lastFrame = Time.frameCount;
            clock += f.DeltaTime;

            var ahead = FollowBrain.Horizontal(p.Forward);
            if (ahead == Vector3.zero) ahead = FollowBrain.Horizontal(f.Camera.transform.forward);
            var facts = new Behaviour.Facts
            {
                Dt = f.DeltaTime, Clock = clock, X = p.Feet.z, Y = -p.Feet.x, Z = p.Feet.y, Yaw = Yaw(ahead), Ground = her.Position.y,
                Size = f.Scale / unit, OwnSize = unit, Seen = 1, OffGround = p.Grounded ? 0 : 1,
            };
            long asked = 0, began = System.Diagnostics.Stopwatch.GetTimestamp();
            for (int n; (n = Behaviour.astra_behaviour_ask(b, ref facts, q, Most)) > 0; asked += n, Rounds++)
            {
                for (int i = 0; i < n; i++) a[i] = new Behaviour.Answer { Number = q[i].Number, Says = Says(f, p.Feet, q[i]) ? 1 : 0 };
                Behaviour.astra_behaviour_answer(b, a, n);
            }
            slowest = Math.Max(slowest, (System.Diagnostics.Stopwatch.GetTimestamp() - began) * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
            Asked += asked;
            MostAsked = Math.Max(MostAsked, asked);

            Behaviour.astra_behaviour_think(b, out var want);
            if (want.Put != 0)
            {
                feet.Reset();
                her.Position = Here(want.X, want.Y, want.Z);
                her.Airborne = false;
                her.Cut();
            }
            else if (want.Moves != 0)
            {
                var wanted = Here(want.StepX, want.StepY, 0);
                var step = Slide(f, wanted);
                // Along a wall no step turns toward you in your personal space, where she asked for none.
                var toYou = new Vector3(p.Feet.x - her.Position.x, 0, p.Feet.z - her.Position.z);
                float off = toYou.magnitude;
                if (off > 1e-3f && off < s.KeepDistance - GaitLaw.SpaceGive)
                {
                    toYou /= off;
                    float mine = Mathf.Max(0, Vector3.Dot(wanted, toYou)) + 1e-4f, nearer = Vector3.Dot(step, toYou);
                    // (taken off, what is left may lead into the wall)
                    if (nearer > mine) step = Slide(f, step - toYou * nearer);
                    if (Vector3.Dot(step, toYou) > mine) step = Vector3.zero;
                }
                // Strolling or halting, never off the ground she stands on.
                if (mode == Follows || step.sqrMagnitude < 1e-8f || FollowBrain.WalkableTo(f, feet, her.Position, her.Position + step))
                    her.Position += step;
            }
            feet.Step(f, her.Position);
            var to = her.Position;
            var went = new Behaviour.Went { X = to.z, Y = -to.x, Z = to.y };
            Behaviour.astra_behaviour_moved(b, ref went, out var now);
            her.Facing = Here(Math.Cos(now.Yaw * Math.PI / 180), Math.Sin(now.Yaw * Math.PI / 180), 0);
            if (now.Vanished != vanished)
            {
                f.Cues.Trigger("teleport_out");
                note?.Invoke($"shared walk: teleport: you {Flat(p.Feet - to):0.0} away, {p.Feet.y - to.y:0.0} up, {Says(mode)}");
            }
            if (now.Appeared != appeared) f.Cues.Trigger("teleport_in");
            if (now.Settled != settled) f.Cues.Trigger("teleport_done");
            vanished = now.Vanished;
            appeared = now.Appeared;
            settled = now.Settled;
            if (now.Mode != mode) note?.Invoke($"shared walk: {Says(now.Mode)}, you {Flat(p.Feet - to):0.0} away");
            mode = now.Mode;
            if (note == null || (tellIn -= f.DeltaTime) > 0) return;
            tellIn = 5;
            note($"shared walk: {Says(mode)}, you {Flat(p.Feet - to):0.0} away, {now.Speed:0.0} units/s; {MostAsked} questions and {slowest:0.0} ms in a frame at most");
            MostAsked = 0;
            slowest = 0;
        }

        static string Says(int mode) => mode == 0 ? "stands" : mode == Follows ? "comes along" : "strolls";
        static float Flat(Vector3 v) => new Vector2(v.x, v.z).magnitude;

        bool Says(FrameContext f, Vector3 you, in Behaviour.Question o)
        {
            var at = Here(o.X, o.Y, o.Z);
            switch (o.What)
            {
                case Knows: return true;
                case Free: return f.SupportBelow(at + Vector3.up * StepUp, StepUp + FootingLaw.StepDown, 0.2f, out _);
                case Clears:
                    var to = Here(o.ToX, o.ToY, o.ToZ);
                    // After you she may drop off a ledge; a place beside you, and a stroll, is on the ground all the way.
                    bool grounded = (mode != 0 && mode != Follows) || (at - you).sqrMagnitude < 1e-4f;
                    return Clear(f, at, to) && (!grounded || FollowBrain.WalkableTo(f, feet, at, to));
                default: return false;
            }
        }

        // As the way the player went is looked along (TrailHint): slim, over ground that rises.
        static bool Clear(FrameContext f, Vector3 a, Vector3 b)
        {
            var d = b - a;
            float len = d.magnitude;
            if (len < 1e-3f) return true;
            for (float up = StepUp; up < StepUp + 2 * Lift; up += Lift)
            {
                if (!f.CapsuleCast(a + Vector3.up * (up + Slim), a + Vector3.up * (Height - Slim), Slim, d / len, len, out var hit)) return true;
                if (hit.normal.y <= 0.5f) return false;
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
