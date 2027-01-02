// SPDX-License-Identifier: MIT
// Walks the stock follower along the routes tools/walk_routes.py --plain wrote and says where she was, twenty times a
// second: "route seed t player-x player-y her-x her-y puts". tools/walk_routes.py judges it.
//   WalkRoutes <routes.txt> <trace.txt> [seeds] [core|mod|ownmod] [questions at a time] [the library's folder] [questions a frame]
// core: by the shared walk (its library beside this program); mod: ...and every few seconds a mod has her for a while;
// ownmod: the same with the follower's own walk.
//   WalkRoutes cases <the library's folder> [case]
// what the routes do not have, each by the follower's own walk and by the shared one (Cases.cs).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using Astra.Bridge;
using Astra.Sdk;
using Astra.Unity;
using UnityEngine;

static class Program
{
    sealed class Route
    {
        public readonly List<float[]> Goes = new List<float[]>(), Walls = new List<float[]>();
    }

    static bool core, mod;
    static long asked, rounds, most;
    static float jolt;

    static int Main(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        if (args[0] == "cases") return Cases.Run(args[1], args.Length > 2 ? args[2] : null);
        var routes = new List<Route>();
        foreach (string line in File.ReadAllLines(args[0]))
        {
            var w = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (w.Length == 0) continue;
            if (w[0] == "route") { routes.Add(new Route()); continue; }
            var n = new float[w.Length - 1];
            for (int i = 0; i < n.Length; i++) n[i] = float.Parse(w[i + 1], CultureInfo.InvariantCulture);
            (w[0] == "go" ? routes[^1].Goes : routes[^1].Walls).Add(n);
        }
        int seeds = args.Length > 2 ? int.Parse(args[2]) : 10;
        core = args.Length > 3 && (args[3] == "core" || args[3] == "mod");
        mod = args.Length > 3 && args[3].EndsWith("mod");
        if (args.Length > 4) SharedWalk.Most = int.Parse(args[4]);
        // Windows: from its own folder, as in a game's profile.
        if (core && args.Length > 5 && !SharedWalk.Load(args[5], Console.WriteLine)) return 1;
        if (args.Length > 6) SharedWalk.AFrame = int.Parse(args[6]);
        if (!WatchSees()) return 1;
        using var to = new StreamWriter(args[1]) { NewLine = "\n" };
        for (int r = 0; r < routes.Count; r++)
            for (int seed = 1; seed <= seeds; seed++)
                Walk(routes[r], r, seed, to);
        Console.WriteLine($"{through} steps through a wall");
        if (core || mod) Console.WriteLine($"asked {asked}, in {rounds} rounds, {most} at most in a frame" + (mod ? $"; given back, her pace jumped by {jolt:0.00} units/s at most" : ""));
        return 0;
    }

    static long through;

    /// <summary>The diagnostics' own check: a step into a wall is seen, one along it and a jump over it are not.</summary>
    static bool WatchSees()
    {
        World.Clear();
        World.Box(-5, 1, 5, 1.2f, 3);
        int Seen(Vector3 from, Vector3 to)
        {
            var watch = new WallWatch();
            var f = new FrameContext(new Her { Position = to, Placed = true }, new ParamSet(), new Cues()) { DeltaTime = 1 / 60f, GroundMask = -1, Ignore = new HashSet<int>() };
            watch.Step(f, from, null);
            return watch.Through;
        }
        bool sees = Seen(new Vector3(0, 0, 0.98f), new Vector3(0, 0, 1.02f)) == 1 && Seen(new Vector3(0, 0, 0.9f), new Vector3(0.04f, 0, 0.9f)) == 0
            && Seen(Vector3.zero, new Vector3(0, 0, 3)) == 0;
        if (!sees) Console.WriteLine("the watch over walls does not see them");
        return sees;
    }

    static void Walk(Route route, int r, int seed, StreamWriter to)
    {
        const float dt = 1 / 60f;
        World.Clear();
        foreach (var w in route.Walls) World.Box(w[1], w[0], w[3], w[2], 3);
        var brain = new FollowBrain();
        // Her chances, the same every time this route is walked.
        typeof(FollowBrain).GetField("rng", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(brain, new System.Random(seed));
        var trail = new TrailHint();
        var cues = new Cues();
        var f = new FrameContext(new Her(), new ParamSet(), cues)
        {
            DeltaTime = dt, Camera = new Camera(), GroundMask = -1, Ignore = new HashSet<int>(), Default = brain, Trail = trail,
            // Settings.cs's own (docs/walk-rules.json: Follow.*).
            Follow = new FollowSettings { KeepDistance = 1.6f, FollowStart = 3.5f, TeleportDistance = 30, MaxSpeed = 7, RoamRadius = 5 },
        };
        f.HoldImpl = brain.Hold;
        f.HaltImpl = brain.Halt;
        using var shared = core ? new SharedWalk((uint)seed * 2654435761u) : null;
        brain.Shared = shared;
        var had = new Gait();
        var watch = new WallWatch();
        int modFrame = 0;
        var feet = Vector3.zero;
        var forward = Vector3.forward;
        int puts = 0, frame = 0;
        float pace = 0;
        float t = -1; // a second to appear in, before the route
        void Step(Vector3 go)
        {
            feet += go * dt;
            if (go.sqrMagnitude > 0.01f) forward = go.normalized;
            f.Camera.transform.position = feet + Vector3.up * 1.6f;
            f.Camera.transform.forward = forward;
            f.Player = new PlayerInfo { Feet = feet, Forward = forward, Grounded = true, Height = 1.8f };
            Time.frameCount++;
            Time.realtimeSinceStartup = Time.unscaledTime = Time.time += dt;
            trail.Step(f);
            var was = f.Her.Position;
            // A mod: 5 s of the walk, then 1.5 s in which it holds her, halts her or walks her its own way.
            int turn = mod && t > 0 ? modFrame++ % 390 : 0, kind = (modFrame / 390 + seed) % 3;
            if (turn < 300) brain.Step(f);
            else if (kind == 0) f.Hold(feet);
            else if (kind == 1) f.Halt(feet);
            else
            {
                if (turn == 300) had = Gait.Moving(f);
                f.Her.Position += had.Walk(f.Her.Position, feet, 2f, dt, stopThere: false);
                f.Her.Facing = had.Direction;
            }
            if (t > 0) watch.Step(f, was, null);
            f.Her.cut = false;
            var now = (f.Her.Position - was) / dt;
            now.y = 0;
            f.Her.stride.Record(Time.frameCount, Time.realtimeSinceStartup, now.x * dt, now.z * dt, dt, now.magnitude > 20, f.Her.Airborne);
            if (mod && turn < 2 && modFrame > 2 && now.magnitude < 9) jolt = Mathf.Max(jolt, Mathf.Abs(now.magnitude - pace));
            pace = now.magnitude;
            foreach (string cue in cues.Pending)
                if (t > 0 && cue.Contains("teleport_in")) puts++;
            cues.Pending.Clear();
            t += dt;
        }
        while (t < 0) Step(Vector3.zero);
        foreach (var go in route.Goes)
            for (float left = go[0]; left > dt / 2; left -= dt)
            {
                Step(new Vector3(go[2], 0, go[1]));
                if (frame++ % 3 == 0) to.WriteLine($"{r} {seed} {t:0.000} {feet.z:0.000} {feet.x:0.000} {f.Her.Position.z:0.000} {f.Her.Position.x:0.000} {puts}");
            }
        through += watch.Through;
        if (shared == null) return;
        asked += shared.Asked;
        rounds += shared.Rounds;
        most = Math.Max(most, shared.MostAsked);
    }
}
