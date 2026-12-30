// SPDX-License-Identifier: MIT
// Walks the stock follower along the routes tools/walk_routes.py --plain wrote and says where she was, twenty times a
// second: "route seed t player-x player-y her-x her-y puts". tools/walk_routes.py judges it.
//   WalkRoutes <routes.txt> <trace.txt> [seeds]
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

    static bool core;

    static int Main(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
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
        core = args.Length > 3 && args[3] == "core";
        if (args.Length > 4) CoreBrain.Most = int.Parse(args[4]);
        using var to = new StreamWriter(args[1]) { NewLine = "\n" };
        for (int r = 0; r < routes.Count; r++)
            for (int seed = 1; seed <= seeds; seed++)
                Walk(routes[r], r, seed, to);
        if (core) Console.WriteLine($"asked {CoreBrain.Asked}, in {CoreBrain.Rounds} rounds, {CoreBrain.MostAsked} at most in a frame");
        return 0;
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
        using var shared = core ? new CoreBrain((uint)seed * 2654435761u) : null;
        var feet = Vector3.zero;
        var forward = Vector3.forward;
        int puts = 0, frame = 0;
        float t = -1; // a second to appear in, before the route
        void Step(Vector3 go)
        {
            feet += go * dt;
            if (go.sqrMagnitude > 0.01f) forward = go.normalized;
            f.Camera.transform.position = feet + Vector3.up * 1.6f;
            f.Camera.transform.forward = forward;
            f.Player = new PlayerInfo { Feet = feet, Forward = forward, Grounded = true, Height = 1.8f };
            Time.frameCount++;
            Time.unscaledTime = Time.time += dt;
            trail.Step(f);
            if (core) shared.Step(f);
            else brain.Step(f);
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
    }
}
