// SPDX-License-Identifier: MIT
// The shared walk (astra_behaviour.h) in Unity's hands: it says where she wants to go and what it has to know, this
// answers with the game's own casts and moves her past its walls and over its ground.
using System;
using System.Runtime.InteropServices;
using Astra.Bridge;
using Astra.Sdk;
using UnityEngine;

namespace Astra.Unity
{
    static class Behaviour
    {
        const string Lib = "astra_behaviour";
        [StructLayout(LayoutKind.Sequential)] internal struct Game { public double Keep, FollowStart, RoamRadius, TopSpeed, RunOff, Calm, Jog, Over, Behind, Aside; public uint SpotEvery, WayEvery, Chance, Pad; }
        [StructLayout(LayoutKind.Sequential)] internal struct Facts { public double Dt, Clock, X, Y, Z, Yaw, Ground, Size, OwnSize; public int Seen, Pad; }
        [StructLayout(LayoutKind.Sequential)] internal struct Question { public int Number, What, ByMap, Walks; public double X, Y, Z, ToX, ToY, ToZ; }
        [StructLayout(LayoutKind.Sequential)] internal struct Answer { public int Number, Says; }
        [StructLayout(LayoutKind.Sequential)] internal struct Want { public int Moves, Put; public double X, Y, Z, StepX, StepY; }
        [StructLayout(LayoutKind.Sequential)] internal struct Went { public double X, Y, Z; }
        [StructLayout(LayoutKind.Sequential)] internal struct Her { public double X, Y, Z, Yaw, Vx, Vy, Speed; public int Placed, Mode, Vanished, Appeared, Settled, Pad; }
        [DllImport(Lib)] internal static extern IntPtr astra_behaviour_new(ref Game game);
        [DllImport(Lib)] internal static extern void astra_behaviour_free(IntPtr b);
        [DllImport(Lib)] internal static extern int astra_behaviour_ask(IntPtr b, ref Facts facts, [Out] Question[] q, int most);
        [DllImport(Lib)] internal static extern void astra_behaviour_answer(IntPtr b, Answer[] a, int n);
        [DllImport(Lib)] internal static extern void astra_behaviour_think(IntPtr b, out Want want);
        [DllImport(Lib)] internal static extern void astra_behaviour_moved(IntPtr b, ref Went went, out Her her);
    }

    sealed class CoreBrain : IBrain, IDisposable
    {
        const float Radius = 0.25f, Slim = 0.2f, Height = 1.6f, StepUp = FootingLaw.StepUp, Skin = 0.02f, Lift = 0.5f, PathEvery = 0.5f;
        readonly Footing feet = new Footing { HoldWithoutGround = false };
        readonly Behaviour.Question[] q = new Behaviour.Question[Most];
        readonly Behaviour.Answer[] a = new Behaviour.Answer[Most];
        internal static int Most = 1;
        internal static long Asked, Rounds, MostAsked;
        IntPtr b;
        double clock = 1;
        int vanished, appeared, settled;
        readonly uint chance;

        internal CoreBrain(uint chance) { this.chance = chance; }
        public void Dispose() { if (b != IntPtr.Zero) Behaviour.astra_behaviour_free(b); b = IntPtr.Zero; }

        // Ahead is x, left is y, up is z there.
        static Vector3 Here(double x, double y, double z) => new Vector3((float)-y, (float)z, (float)x);

        public void Step(FrameContext f)
        {
            var s = f.Follow;
            if (b == IntPtr.Zero)
            {
                var g = new Behaviour.Game { Keep = s.KeepDistance, FollowStart = s.FollowStart, RoamRadius = s.RoamRadius, TopSpeed = GaitLaw.Top, RunOff = 2.5, Over = 1, Behind = -1.953, Aside = 1.639, Chance = chance };
                b = Behaviour.astra_behaviour_new(ref g);
            }
            var p = f.Player.Value;
            clock += f.DeltaTime;
            var facts = new Behaviour.Facts { Dt = f.DeltaTime, Clock = clock, X = p.Feet.z, Y = -p.Feet.x, Z = p.Feet.y, Yaw = Math.Atan2(-p.Forward.x, p.Forward.z) * 180 / Math.PI, Ground = double.NaN, Size = 1, OwnSize = 1, Seen = 1 };
            if (f.Her.Placed) facts.Ground = f.Her.Position.y;
            long asked = 0;
            for (int n; (n = Behaviour.astra_behaviour_ask(b, ref facts, q, Most)) > 0; asked += n, Rounds++)
            {
                for (int i = 0; i < n; i++) a[i] = new Behaviour.Answer { Number = q[i].Number, Says = Says(f, q[i]) };
                Behaviour.astra_behaviour_answer(b, a, n);
            }
            Asked += asked;
            MostAsked = Math.Max(MostAsked, asked);
            Behaviour.astra_behaviour_think(b, out var want);
            f.Her.Placed = true;
            if (want.Put != 0) { feet.Reset(); f.Her.Position = Here(want.X, want.Y, want.Z); }
            else if (want.Moves != 0) f.Her.Position += Slide(f, Here(want.StepX, want.StepY, 0));
            feet.Step(f, f.Her.Position);
            var at = f.Her.Position;
            var went = new Behaviour.Went { X = at.z, Y = -at.x, Z = at.y };
            Behaviour.astra_behaviour_moved(b, ref went, out var her);
            f.Her.Facing = Here(Math.Cos(her.Yaw * Math.PI / 180), Math.Sin(her.Yaw * Math.PI / 180), 0);
            if (her.Vanished != vanished) { vanished = her.Vanished; f.Cues.Trigger("teleport_out"); }
            if (her.Appeared != appeared) { appeared = her.Appeared; f.Cues.Trigger("teleport_in"); }
            if (her.Settled != settled) { settled = her.Settled; f.Cues.Trigger("teleport_done"); }
        }

        int Says(FrameContext f, in Behaviour.Question o)
        {
            var at = Here(o.X, o.Y, o.Z);
            switch (o.What)
            {
                case 1: return 1;
                case 2: return f.SupportBelow(at + Vector3.up * StepUp, StepUp + FootingLaw.StepDown, 0.2f, out _) ? 1 : 0;
                case 4: return Clear(f, at, Here(o.ToX, o.ToY, o.ToZ)) ? 1 : 0;
                default: return 0;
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
