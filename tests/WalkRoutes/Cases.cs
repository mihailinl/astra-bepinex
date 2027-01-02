// SPDX-License-Identifier: MIT
// What docs/walk-routes.json does not have: a path map, doors, a floor that moves, a cart, the first time she comes, her
// rests while the player is away. Each
// case is walked by the follower's own walk and by the shared one, with a few chances of hers, and both keep to the same.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Astra.Bridge;
using Astra.Sdk;
using Astra.Unity;
using UnityEngine;

static class Cases
{
    const float Dt = 1 / 60f;
    const int Seeds = 10;

    /// <summary>The ways of a level: corner to corner of its walls (closed doors and carts are not on such a map).</summary>
    sealed class Map : IPathHint
    {
        readonly List<float[]> walls;
        internal Map(List<float[]> walls) => this.walls = walls;
        const float Off = 0.45f;

        bool Free(Vector3 a, Vector3 b)
        {
            foreach (var w in walls)
            {
                float enter = 0, leave = 1;
                if (Slab(a.x, b.x - a.x, w[0], w[2], ref enter, ref leave) && Slab(a.z, b.z - a.z, w[1], w[3], ref enter, ref leave) && enter < leave) return false;
            }
            return true;
        }

        static bool Slab(float from, float by, float lo, float hi, ref float enter, ref float leave)
        {
            const float thick = 0.3f;
            lo -= thick;
            hi += thick;
            if (Math.Abs(by) < 1e-6f) return from > lo && from < hi;
            float a = (lo - from) / by, b = (hi - from) / by;
            enter = Math.Max(enter, Math.Min(a, b));
            leave = Math.Min(leave, Math.Max(a, b));
            return enter <= leave;
        }

        public bool TryPath(Vector3 from, Vector3 to, List<Vector3> corners)
        {
            var at = new List<Vector3> { from, to };
            foreach (var w in walls)
                foreach (var c in new[] { new Vector3(w[0] - Off, 0, w[1] - Off), new Vector3(w[2] + Off, 0, w[1] - Off), new Vector3(w[0] - Off, 0, w[3] + Off), new Vector3(w[2] + Off, 0, w[3] + Off) })
                    at.Add(c);
            var far = Enumerable.Repeat(float.MaxValue, at.Count).ToArray();
            var by = new int[at.Count];
            var done = new bool[at.Count];
            far[0] = 0;
            for (; ; )
            {
                int k = -1;
                for (int i = 0; i < at.Count; i++)
                    if (!done[i] && far[i] < float.MaxValue && (k < 0 || far[i] < far[k])) k = i;
                if (k < 0) return false;
                if (k == 1) break;
                done[k] = true;
                for (int i = 0; i < at.Count; i++)
                    if (!done[i] && far[k] + (at[i] - at[k]).magnitude < far[i] && Free(at[k], at[i]))
                    {
                        far[i] = far[k] + (at[i] - at[k]).magnitude;
                        by[i] = k;
                    }
            }
            var way = new List<Vector3>();
            for (int i = 1; i != 0; i = by[i]) way.Add(at[i]);
            way.Add(from);
            way.Reverse();
            corners.AddRange(way);
            return true;
        }
    }

    /// <summary>One door in a wall along x at z: closed, a box of the world.</summary>
    sealed class Door : IDoorHint
    {
        readonly float x, z;
        readonly bool locked;
        readonly BoxCollider leaf;
        internal int Opened;
        internal Door(float x, float z, bool locked)
        {
            this.x = x;
            this.z = z;
            this.locked = locked;
            World.Box(x - 0.6f, z - 0.05f, x + 0.6f, z + 0.05f, 3);
            leaf = World.Boxes[^1];
        }
        public bool TryDoor(Vector3 from, Vector3 to, out DoorOnWay door)
        {
            door = default;
            if (Opened > 0 || from.z < z == to.z < z) return false;
            float at = from.x + (to.x - from.x) * (z - from.z) / (to.z - from.z);
            if (Math.Abs(at - x) > 0.6f) return false;
            float side = from.z < z ? -1 : 1;
            door = new DoorOnWay { Key = this, Name = "door", At = new Vector3(x, 0, z + side * 0.7f), Through = new Vector3(x, 0, z - side * 0.7f) };
            return true;
        }
        public bool CanOpen(in DoorOnWay door, out float standFor)
        {
            standFor = 0.5f;
            return !locked;
        }
        public void Open(in DoorOnWay door)
        {
            Opened++;
            World.Boxes.Remove(leaf);
        }
        public bool IsOpen(in DoorOnWay door) => Opened > 0;
    }

    /// <summary>One walk: the world is set up by the case, the player goes as it says, and it is judged at the end.</summary>
    sealed class Walk
    {
        internal Vector3 Feet, Go, Forward = Vector3.forward;
        internal float T;
        internal IPathHint Paths;
        internal Door Door;
        /// <summary>A round floor that moves: its own transform, how fast it goes and turns (degrees a second).</summary>
        internal Transform Floor;
        internal Vector3 FloorGoes;
        internal float FloorTurns, FloorRadius;
        internal bool PlayerRides, ModCarries = true;
        internal Her Her;
        internal Action<Walk> Each;
        internal Func<float, bool> Gone; // (a frame without the player)
        internal Func<Walk, string> Judge;
        internal float Lasts = 20;
        /// <summary>Her size, as the player set it.</summary>
        internal float Size = 1;
        /// <summary>Her engine has her rests, and the wave; where the player looks when not ahead; a mod holds her now.</summary>
        internal bool Rests, Waves = true, Done;
        internal Vector3? View;
        internal Func<Walk, bool> Held, Paused;
        /// <summary>The game's settings for her, which it may change as it goes; and when the shared walk fails.</summary>
        internal FollowSettings Follow = new FollowSettings { KeepDistance = 1.6f, FollowStart = 3.5f, TeleportDistance = 30, MaxSpeed = 7, RoamRadius = 5 };
        internal Func<Walk, bool> Fails;
        /// <summary>The rests this is about: the walk goes on till one begins (<see cref="SatAt"/>).</summary>
        internal string[] About = { RestLaw.Floor, RestLaw.Lie, RestLaw.Wall, RestLaw.Lean };

        // What came of it.
        internal int Puts, Out, Through;
        internal float CameAt = -1, NearAt = -1, FarthestPlaced, Fastest, OffFloor;
        internal readonly List<(float T, string Token)> Told = new List<(float, string)>();
        internal float SatAt = -1, Turned, Look;
        internal int Lines, Casts;
        internal string Kind;
        internal Vector3 Sat, Faced;
        internal int Count(string token) => Told.Count(x => x.Token == token);
        /// <summary>When she was told so, after she sat; -1: never.</summary>
        internal float Then(string token) => Told.Where(x => x.T > SatAt && x.Token == token).Select(x => x.T).DefaultIfEmpty(-1).First();
        internal float Off => Flat(Feet - Her.Position);
        internal bool On => Floor is not null && Flat(Her.Position - Floor.position) < FloorRadius;
    }

    static float Flat(Vector3 v) => new Vector2(v.x, v.z).magnitude;

    static Walk Level(params float[][] walls)
    {
        World.Clear();
        foreach (var w in walls) World.Box(w[0], w[1], w[2], w[3], 3);
        return new Walk { Paths = new Map(walls.ToList()) };
    }

    /// <summary>Where the follower's own walk is known to do worse; it stays as it is beside the shared one.</summary>
    static readonly string[] OwnDoesNot = { "the player climbs on a roof", "a moving floor with the player, who", "the first time, on a narrow beam", "a truck the physics moves", "rest: on a moving floor", "the ground ends: ", "rest: a drop near", "rest: the game is paused" };

    static readonly List<(string Name, Func<Walk> Set)> All = new List<(string, Func<Walk>)>
    {
        ("round a wall by the game's map, the player's trail no help", () =>
        {
            // The player climbs over a wall 16 long: she has to go round it, where nobody walked.
            var w = Level(new[] { -6f, 5, 10, 5.3f });
            w.Each = k =>
            {
                k.Go = k.T > 1 && k.T < 4 ? new Vector3(0, 0, 1.3f) : Vector3.zero;
                if (k.T > 4 && k.Feet.z < 5) k.Feet = new Vector3(0, 0, 7.5f);
            };
            w.Judge = k => k.Puts > 0 ? $"put {k.Puts} times" : k.NearAt < 0 ? "never came" : null;
            return w;
        }),
        ("a way too long: she is put", () =>
        {
            var w = Level(new[] { -60f, 5, 60, 5.3f });
            w.Each = k => { if (k.T > 2 && k.Feet.z < 5) k.Feet = new Vector3(0, 0, 8.5f); };
            w.Judge = k => k.Puts != 1 ? $"put {k.Puts} times, not once" : k.Off > 6 ? "not with the player" : null;
            return w;
        }),
        ("no way by the map", () =>
        {
            // A closed yard the map has no way into.
            var w = Level(new[] { -8f, 5, 8, 5.3f }, new[] { -8f, 20, 8, 20.3f }, new[] { -8.3f, 5, -8, 20.3f }, new[] { 8f, 5, 8.3f, 20.3f });
            w.Each = k => { if (k.T > 2 && k.Feet.z < 5) k.Feet = new Vector3(0, 0, 10f); };
            w.Judge = k => k.Puts < 1 || k.Puts > 2 ? $"put {k.Puts} times" : k.Off > 6 ? "not with the player" : null;
            return w;
        }),
        ("a door she opens", () => Doors(false)),
        ("a door that is a wall", () => Doors(true)),
        ("a stroll opens no door", () =>
        {
            var w = Level(new[] { -12f, 2.5f, -0.6f, 2.7f }, new[] { 0.6f, 2.5f, 12, 2.7f });
            w.Door = new Door(0, 2.6f, false);
            w.Lasts = 90;
            w.Judge = k => k.Door.Opened > 0 ? "a stroll opened it" : k.Puts > 0 ? $"put {k.Puts} times" : null;
            return w;
        }),
        ("a moving floor with the player, who stands and walks on it", () => Ship(true)),
        ("the same, nobody but the walk takes her along", () =>
        {
            var w = Ship(true);
            w.ModCarries = false;
            return w;
        }),
        ("a moving floor without the player", () =>
        {
            // She stands on it as it slides off past the player, who stands on the ground.
            var w = Ship(false);
            w.Each = k => k.FloorGoes = k.T > 3 && k.T < 9 ? new Vector3(1.2f, 0, 0) : Vector3.zero;
            w.FloorRadius = 3;
            w.FloorTurns = 0;
            w.Judge = k => k.Puts > 0 ? $"put {k.Puts} times" : k.Off > 6.5f ? "not with the player" : null;
            return w;
        }),
        ("a cart on her way", () =>
        {
            var w = Level();
            World.Cart(-1.2f, 5, 1.2f, 6.5f, 1.2f);
            w.Each = k => k.Go = k.T > 1 && k.T < 9 ? new Vector3(k.Feet.z > 2.5f && k.Feet.z < 3.9f ? 1.9f : k.Feet.z > 7 && k.Feet.x > 0 ? -1.4f : 0, 0, 1.5f) : Vector3.zero;
            w.Judge = k => k.Puts > 0 ? $"put {k.Puts} times" : k.Off > 6.5f ? "not with the player" : null;
            return w;
        }),
        ("a cart on a way round by the game's map", () =>
        {
            var w = Level(new[] { -6f, 5, 10, 5.3f });
            World.Cart(-5.5f, 2, -4, 3.5f, 1.2f);
            w.Each = k => { if (k.T > 2 && k.Feet.z < 5) k.Feet = new Vector3(0, 0, 7.5f); };
            w.Judge = k => k.Puts > 0 ? $"put {k.Puts} times" : null;
            return w;
        }),
        ("a truck the physics moves", () =>
        {
            // 8 by 2.5 m: nobody leads her round that, it is a wall; the player walks round it.
            var w = Level();
            w.Paths = null;
            World.Cart(-4, 5, 4, 7.5f, 2.5f);
            w.Each = k => k.Go = k.T < 1 || k.T > 12 ? Vector3.zero : k.Feet.z < 3.5f ? new Vector3(0, 0, 1.6f) : k.Feet.z < 9 && k.Feet.x < 5 ? new Vector3(1.6f, 0, 0) : k.Feet.z < 9 ? new Vector3(0, 0, 1.6f) : k.Feet.x > 0 ? new Vector3(-1.6f, 0, 0) : Vector3.zero;
            w.Judge = k => k.Puts > 0 ? $"put {k.Puts} times" : null;
            return w;
        }),
        ("the first time, in a tight place, the player lost for a frame now and then", () =>
        {
            var w = Closet();
            w.Lasts = 24;
            w.Gone = t => t % 5 < Dt;
            w.Judge = k => k.CameAt < 19 || k.CameAt > 21.5f ? $"there after {k.CameAt:0.0} s" : null;
            return w;
        }),
        ("the first time, in a tight place the player leaves", () =>
        {
            var w = Closet();
            w.Each = k =>
            {
                if (k.T > 6 && World.Boxes.Count == 4) World.Boxes.RemoveAt(0);
                k.Go = k.T > 6 && k.T < 8 ? new Vector3(0, 0, 1.5f) : Vector3.zero;
            };
            w.Judge = k => k.CameAt < 6 ? $"there after {k.CameAt:0.0} s, with no room" : k.CameAt > 9 ? $"only there after {k.CameAt:0.0} s" : null;
            return w;
        }),
        ("the first time, in a tight place the player stays in", () =>
        {
            var w = Closet();
            w.Lasts = 24;
            w.Judge = k => k.CameAt < 19 || k.CameAt > 21 ? $"there after {k.CameAt:0.0} s" : k.Through > 0 ? "through a wall" : null;
            return w;
        }),
        ("the first time, on a narrow beam over a void", () =>
        {
            // A beam half a metre wide along z, ground from z = 9 on.
            var w = Level();
            w.Paths = null;
            World.Height = (x, z) => z > 9 || Math.Abs(x) < 0.25f && z > -0.5f ? 0 : float.NaN;
            w.Forward = Vector3.right;
            w.Each = k => k.Go = k.T > 5 && k.T < 11 ? new Vector3(0, 0, 2) : Vector3.zero;
            w.Judge = k => k.CameAt < 0 ? "never there" : k.OffFloor > 0 ? $"over the void for {k.OffFloor:0.0} s" : k.Her.Position.y < -0.5f ? "she fell" : null;
            return w;
        }),
        ("another level: she comes as the first time", () =>
        {
            var w = Level();
            w.Each = k =>
            {
                if (k.T < 5 || k.Feet.z > 100) return;
                k.Feet = new Vector3(0, 0, 200);
                k.Her.Placed = false;
                k.CameAt = -1;
                k.Puts = 0;
            };
            w.Judge = k => k.Out > 0 ? "a puff where she was" : k.Puts != 1 ? $"appeared {k.Puts} times" : k.CameAt > 6 ? "late" : k.Off > 6 ? "not with the player" : null;
            return w;
        }),
    };

    /// <summary>The player goes three seconds, stops and rises: to hang there, or on a roof beside.</summary>
    static Walk Up(float high, bool roof)
    {
        var w = Level();
        w.Paths = null;
        w.Lasts = 30;
        if (roof) World.Height = (x, z) => z > 6 ? high : 0;
        w.Each = k =>
        {
            k.Go = k.T < 3 ? new Vector3(0, 0, 1.5f) : Vector3.zero;
            if (k.T <= 6) return;
            k.Feet.y = Mathf.Min(high, k.Feet.y + 1.5f * Dt);
            if (roof && k.Feet.y >= high && k.Feet.z < 8) k.Go = new Vector3(0, 0, 1.5f);
        };
        w.Judge = k => roof ? (k.Her.Position.y < high - 1 ? "left under the roof" : null) : k.Out > 0 ? $"{k.Out} puffs to a player in the air" : null;
        return w;
    }

    static readonly List<(string Name, Func<Walk> Set)> Settings = new List<(string, Func<Walk>)>
    {
        ("the player hangs 4 m over her, said to stand", () => Up(4, false)),
        ("the player hangs 7.5 m over her, said to stand", () => Up(7.5f, false)),
        ("the player climbs on a roof 4 m over her", () => Up(4, true)),
        ("the game's own top speed, lower than her run", () =>
        {
            var w = Level();
            w.Follow.MaxSpeed = 2.5f;
            w.Each = k => k.Go = k.T > 1 && k.T < 7 ? new Vector3(0, 0, 4) : Vector3.zero;
            w.Judge = k => k.Puts > 0 ? $"put {k.Puts} times" : k.Fastest > 2.6f || k.Fastest < 2.3f ? $"{k.Fastest:0.0} m/s" : k.NearAt < 0 ? "never came" : null;
            return w;
        }),
        ("the game stops her strolls as she goes", () =>
        {
            var w = Level();
            var stood = Vector3.zero;
            float strolled = 0, after = 0;
            w.Lasts = 120;
            w.Each = k =>
            {
                if (k.T > 60) k.Follow.RoamRadius = 0;
                if (k.T > 3 && k.T < 60) strolled = Mathf.Max(strolled, Flat(k.Her.Position - stood));
                else if (k.T > 75) after = Mathf.Max(after, Flat(k.Her.Position - stood));
                else stood = k.Her.Position;
            };
            w.Judge = k => k.Puts > 0 ? $"put {k.Puts} times" : strolled < 1 ? "never strolled" : after > 0.1f ? $"strolled {after:0.0} m all the same" : null;
            return w;
        }),
        ("a mod changes her numbers as she goes and in her puff", () =>
        {
            var w = Level();
            w.Each = k =>
            {
                Meddle(k);
                k.Go = k.T > 1 && k.T < 4 ? new Vector3(0, 0, 2) : Vector3.zero;
                if (k.T > 5 && k.Feet.z < 40) k.Feet += new Vector3(0, 0, 50);
            };
            w.Judge = k => k.Out != 1 || k.Puts != 1 ? $"went {k.Out} times, came {k.Puts} times" : k.NearAt < 0 ? "never came" : null;
            return w;
        }),
        ("rest: a mod changes her numbers as she rests", () => Away((k, t) => Meddle(k), k => k.Then(RestLaw.End) >= 0 ? "got up" : null, 20)),
        ("small, and the game's own top speed above hers", () =>
        {
            var w = Level();
            w.Size = 0.5f;
            w.Follow.MaxSpeed = 3;
            w.Each = k => k.Go = k.T > 1 && k.T < 10 ? new Vector3(0, 0, 2.5f) : Vector3.zero;
            float own = GaitLaw.TopFor(GaitLaw.PaceAt(w.Size), w.Follow.MaxSpeed);
            w.Judge = k => k.Puts > 0 ? $"put {k.Puts} times" : k.Fastest < own - 0.1f || k.Fastest > w.Follow.MaxSpeed + 0.1f ? $"{k.Fastest:0.0} m/s, her own top is {own:0.0}" : k.NearAt < 0 ? "never came" : null;
            return w;
        }),
        ("the shared walk fails as she walks", () => Failing(k => k.T > 3, k => k.Puts > 0 ? $"put {k.Puts} times" : k.Turned > 20 ? $"turned {k.Turned:0} degrees in a frame" : null)),
        ("the shared walk fails before she is there", () => Failing(k => true, k => k.Puts > 0 ? $"put {k.Puts} times" : k.CameAt > 1 ? $"only there after {k.CameAt:0.0} s" : null)),
        ("the shared walk fails in her puff", () =>
        {
            var w = Failing(k => k.Out > 0, k => k.Out != 1 || k.Puts != 1 ? $"went {k.Out} times, came {k.Puts} times" : null);
            var goes = w.Each;
            w.Each = k =>
            {
                goes(k);
                if (k.T > 4 && k.Feet.z < 40) k.Feet += new Vector3(0, 0, 50);
            };
            return w;
        }),
        ("the shared walk fails as she sits", () =>
        {
            var w = Away(null, k => UpIn(k, 5, 0.1f) ?? (k.Told.Count(x => x.T > k.SatAt && x.T < k.SatAt + 9) != 1 ? "got up more than once" : null), 10);
            w.Fails = k => k.SatAt >= 0 && k.T > k.SatAt + 5;
            return w;
        }),
    };

    /// <summary>A mod that sets other numbers for her twice a second.</summary>
    static void Meddle(Walk k)
    {
        bool odd = (int)(k.T * 2) % 2 > 0;
        k.Follow.MaxSpeed = odd ? 6 : 7;
        k.Follow.RoamRadius = odd ? 4 : 5;
    }

    static Walk Failing(Func<Walk, bool> when, Func<Walk, string> judge)
    {
        var w = Level();
        w.Each = k => k.Go = k.T > 1 && k.T < 7 ? new Vector3(0, 0, 1.5f) : Vector3.zero;
        w.Fails = when;
        w.Judge = k => k.NearAt < 0 ? "never came" : judge(k);
        return w;
    }

    /// <summary>Ground that ends beside the player's way, which goes along z at x = 0: how far it goes on to each side there
    /// (left, right). Before and after it there is ground everywhere.</summary>
    static readonly (string Name, Func<float, (float Left, float Right)> Ground)[] Edges =
    {
        ("a path with a drop on the right", z => (9, 0.8f)),
        ("a path with a drop on the left", z => (0.8f, 9)),
        ("a ridge", z => (0.5f, 0.5f)),
        ("a bridge", z => (1, 1)),
        ("a ragged edge", z => (9, z % 2.4f < 1.2f ? 0.6f : 3)),
        ("a drop that changes sides", z => z % 12 < 6 ? (9, 0.6f) : (0.6f, 9)),
    };

    /// <summary>The player walks along such an edge, stands on it a while, and goes on to where the ground is wide again.</summary>
    static IEnumerable<(string Name, Func<Walk> Set)> Ledges()
    {
        foreach (var (name, ground) in Edges)
            foreach (float pace in new[] { 1.5f, 4 })
                foreach (float size in new[] { 1f, 2 })
                    yield return ($"the ground ends: {name}, the player at {pace} m/s, she {size * 100:0} %", () =>
                    {
                        const float from = 6, to = 54;
                        var w = Level();
                        w.Paths = null;
                        w.Size = size;
                        float half = (to - from) / 2 / pace, stands = 12;
                        World.Height = (x, z) =>
                        {
                            if (z < from || z > to) return 0;
                            var (left, right) = ground(z);
                            return x >= -left && x <= right ? 0 : float.NaN;
                        };
                        float first = 2 + from / pace + half, lasts = first + stands + half + 4 / pace;
                        w.Lasts = lasts + 8;
                        w.Each = k => k.Go = k.T > 2 && k.T < first || k.T > first + stands && k.T < lasts ? new Vector3(0, 0, pace) : Vector3.zero;
                        w.Judge = k => k.OffFloor > 0 ? $"over the drop for {k.OffFloor:0.00} s" : k.Puts > 0 ? $"put {k.Puts} times" : null;
                        return w;
                    });
    }

    static readonly string[] Lasting = { RestLaw.Floor, RestLaw.Lie, RestLaw.Wall, RestLaw.Lean, RestLaw.Camera };

    /// <summary>The player stands till she rests, and then it goes by <paramref name="then"/>: seconds since.</summary>
    static Walk Away(Action<Walk, float> then, Func<Walk, string> judge, float after = 30, params float[][] walls)
    {
        var w = Level(walls);
        w.Rests = true;
        w.Lasts = 3000;
        w.Each = k =>
        {
            if (k.SatAt < 0) return;
            then?.Invoke(k, k.T - k.SatAt);
            k.Done = k.T - k.SatAt > after;
        };
        w.Judge = k =>
        {
            if (k.SatAt < 0) return "never rested";
            if (k.SatAt < RestLaw.After) return $"rested after {k.SatAt:0} s";
            if (k.Puts > 0) return $"put {k.Puts} times";
            if (k.Fastest > 6) return $"{k.Fastest:0.0} m/s";
            if (k.Turned > 8) return $"turned {k.Turned:0} degrees in a frame";
            // (each rest ends once: by its end or by the wave)
            bool down = false;
            foreach (var (_, token) in k.Told)
            {
                if (Lasting.Contains(token))
                {
                    if (down) return "sat down twice over";
                    down = true;
                }
                else if (token == RestLaw.End || token == RestLaw.Back) down = false;
            }
            return judge(k);
        };
        return w;
    }

    /// <summary>Looked away from, standing, she gets up and comes into the picture, but not at once.</summary>
    const float LooksOff = 11;

    static string UpIn(Walk k, float at, float within)
    {
        float up = k.Then(RestLaw.End);
        return up < 0 ? "never got up" : up < k.SatAt + at - 0.05f ? $"got up {up - k.SatAt:0.0} s after she sat" : up > k.SatAt + at + within ? $"got up only {up - k.SatAt - at:0.0} s after" : null;
    }

    static readonly List<(string Name, Func<Walk> Set)> Resting = new List<(string, Func<Walk>)>
    {
        ("rest: open floor, the player looks away", () => Away((k, s) => k.View = s > 5 ? Vector3.right : (Vector3?)null,
            k => k.Kind != RestLaw.Floor && k.Kind != RestLaw.Lie ? "by a wall where there is none" : UpIn(k, 5, LooksOff))),
        ("rest: the player runs off", () => Away((k, s) => k.Go = s > 5 && s < 11 ? new Vector3(0, 0, 4) : Vector3.zero, k => UpIn(k, 5, 1.5f), 25)),
        ("rest: its time is over", () => Away(null, k => UpIn(k, RestLaw.Shortest, RestLaw.Longest - RestLaw.Shortest + 1), 150)),
        ("rest: a wall near", () => Away((k, s) => k.View = s > 5 ? Vector3.right : (Vector3?)null, k =>
        {
            if (k.Kind != RestLaw.Wall && k.Kind != RestLaw.Lean) return UpIn(k, 5, LooksOff);
            float off = 6 - k.Sat.z;
            return Math.Abs(off - RestLaw.WallBack) > 0.03f ? $"{off:0.00} from the wall" : Vector3.Angle(k.Faced, new Vector3(0, 0, -1)) > 3 ? "not with her back to it" : UpIn(k, 5, LooksOff);
        }, 30, new[] { -8f, 6, 8, 6.3f })),
        ("rest: a drop near", () =>
        {
            var w = Away((k, s) => k.View = s > 5 ? Vector3.right : (Vector3?)null, k =>
            {
                for (int i = 0; i < 16; i++)
                {
                    var at = k.Sat + new Vector3(Mathf.Cos(i * Mathf.PI / 8), 0, Mathf.Sin(i * Mathf.PI / 8)) * 0.3f;
                    if (float.IsNaN(World.Height(at.x, at.z))) return "sat at the very edge";
                }
                return k.OffFloor > 0 ? "over the drop" : UpIn(k, 5, LooksOff);
            });
            World.Height = (x, z) => x > 2.2f || z > 3.2f ? float.NaN : 0;
            return w;
        }),
        ("rest: room only behind the player", () =>
        {
            // Their nose to a wall: where they would not see her she does not sit.
            var w = Away(null, null, 1, new[] { -8f, 0.7f, 8, 1f }, new[] { -8f, -9, 8, -8.7f });
            w.Lasts = 900;
            w.Judge = k => k.SatAt >= 0 ? "sat where the player does not see her" : k.Puts > 0 ? $"put {k.Puts} times" : null;
            return w;
        }),
        ("rest: before the lens, the player is back: she waves", () => Visit(true)),
        ("rest: before the lens, an engine with no wave", () => Visit(false)),
        ("rest: a mod holds her as she sits, and lets her go", () =>
        {
            var w = Away(null, k =>
            {
                if (UpIn(k, 5, 0.1f) is string wrong) return wrong;
                if (k.Told.Any(x => x.T > k.SatAt + 5.1f && x.T < k.SatAt + 9)) return "told something while a mod had her";
                return k.Told.Count(x => x.T > k.SatAt && x.T < k.SatAt + 9) != 1 ? "got up more than once" : null;
            }, 400);
            w.Held = k => k.SatAt >= 0 && k.T > k.SatAt + 5 && k.T < k.SatAt + 9;
            return w;
        }),
        ("rest: the game is paused as she sits, and goes on", () =>
        {
            var w = Away(null, k => k.Told.Any(x => x.T > k.SatAt && x.T < k.SatAt + 12) ? "got up for a pause" : UpIn(k, RestLaw.Shortest, RestLaw.Longest - RestLaw.Shortest + 6), 150);
            w.Paused = k => k.SatAt >= 0 && k.T > k.SatAt + 5 && k.T < k.SatAt + 9;
            return w;
        }),
        ("rest: on a moving floor with the player", () =>
        {
            var w = Away(null, k => k.OffFloor > 0 ? $"off it for {k.OffFloor:0.0} s" : UpIn(k, RestLaw.Shortest, RestLaw.Longest - RestLaw.Shortest + 1), 150);
            w.Paths = null;
            w.PlayerRides = true;
            w.Floor = new Transform();
            w.FloorRadius = 9;
            w.FloorGoes = new Vector3(2, 0, 1);
            var deck = new Collider { name = "deck", transform = w.Floor };
            World.Under = (x, z) => w.On && Flat(new Vector3(x, 0, z) - w.Floor.position) < w.FloorRadius ? deck : null;
            return w;
        }),
        ("rest: an engine without them", () =>
        {
            var w = Level();
            w.Lasts = 600;
            w.Judge = k => k.Told.Count > 0 ? "told to " + k.Told[0].Token : null;
            return w;
        }),
    };

    static Walk Visit(bool waves)
    {
        var w = Away((k, s) => k.View = s > 5 ? Quaternion.AngleAxis(12, Vector3.up) * Vector3.forward : (Vector3?)null, k =>
        {
            float there = Flat(k.Sat - k.Feet);
            float end = k.Then(waves ? RestLaw.Back : RestLaw.End) - k.SatAt;
            return there > RestLaw.Knocks ? $"{there:0.00} off the lens" : Vector3.Angle(k.Faced, new Vector3(0, 0, -1)) > 5 ? "not facing it"
                : end < 4.9f || end > 5.1f ? $"{(waves ? "waved" : "left")} after {end:0.0} s" : k.Off < 1 ? "still at the lens" : null;
        });
        w.About = new[] { RestLaw.Camera };
        w.Waves = waves;
        return w;
    }

    static Walk Doors(bool locked)
    {
        // A wall along x with a door in it; the player is through it (it shut behind them).
        var w = Level(new[] { -40f, 5, -0.6f, 5.2f }, new[] { 0.6f, 5, 40, 5.2f });
        w.Door = new Door(0, 5.1f, locked);
        w.Each = k => k.Go = k.T > 1 && k.T < 7 ? new Vector3(0, 0, 1.5f) : Vector3.zero;
        w.Judge = k => k.Door.Opened != (locked ? 0 : 1) ? $"opened {k.Door.Opened} times" : k.Puts != (locked ? 1 : 0) ? $"put {k.Puts} times" : k.NearAt < 0 ? "never came" : null;
        return w;
    }

    static Walk Ship(bool rides)
    {
        World.Clear();
        var w = new Walk { PlayerRides = rides, Floor = new Transform(), FloorRadius = 9, FloorGoes = new Vector3(4, 0, 3), FloorTurns = 15, Lasts = 40 };
        var deck = new Collider { name = "deck", transform = w.Floor };
        World.Under = (x, z) => w.On && Flat(new Vector3(x, 0, z) - w.Floor.position) < w.FloorRadius ? deck : null;
        w.Each = k =>
        {
            // On the deck: a stand, a walk across it, a stand.
            k.Go = k.T > 15 && k.T < 19 ? k.Floor.TransformDirection(new Vector3(0, 0, 1.4f)) : k.T > 27 && k.T < 31 ? k.Floor.TransformDirection(new Vector3(1.0f, 0, -1.0f)) : Vector3.zero;
        };
        w.Judge = k => k.Puts > 0 ? $"put {k.Puts} times" : k.OffFloor > 0 ? $"off it for {k.OffFloor:0.0} s" : k.FarthestPlaced > 8.5f ? $"{k.FarthestPlaced:0.0} from the player" : k.Fastest > 6 ? $"{k.Fastest:0.0} m/s on it" : null;
        return w;
    }

    static Walk Closet() => Level(new[] { -0.8f, 0.5f, 0.8f, 0.7f }, new[] { -0.8f, -0.7f, 0.8f, -0.5f }, new[] { -0.8f, -0.7f, -0.6f, 0.7f }, new[] { 0.6f, -0.7f, 0.8f, 0.7f });

    internal static int Run(string library, string one)
    {
        if (!SharedWalk.Load(library, Console.WriteLine)) return 1;
        int bad = 0;
        foreach (var (name, set) in All.Concat(Settings).Concat(Ledges()).Concat(Resting))
        {
            if (one != null && !name.Contains(one)) continue;
            foreach (bool shared in new[] { false, true })
            {
                // (the follower's own walk is taken along by who walks her, never by itself)
                if (!shared && (name.Contains("nobody but") || name.StartsWith("the shared walk"))) continue;
                var walks = new List<Walk>();
                string wrong = null;
                int wrongs = 0;
                for (int seed = 1; seed <= Seeds; seed++)
                {
                    var w = set();
                    Go(w, shared, seed, one != null && seed == 1);
                    walks.Add(w);
                    string why = w.Judge(w) ?? (w.Off > Math.Max(6.5f, 3.75f * w.Size) ? $"{w.Off:0.0} from the player at the end" : null) ?? (w.Through > 0 ? $"{w.Through} steps through a wall" : null);
                    if (why == null) continue;
                    wrongs++;
                    wrong ??= why;
                }
                bool known = !shared && OwnDoesNot.Any(name.StartsWith);
                string came = walks.All(w => w.NearAt >= 0) ? $"with the player at {walks.Average(w => w.NearAt):0.0} s" : "not always with the player";
                Console.WriteLine($"{(wrong == null ? "ok  " : known ? "known" : "FAIL")} {name} | {(shared ? "shared" : "own")} | there at {walks.Min(w => w.CameAt):0.0} to {walks.Max(w => w.CameAt):0.0} s, {came}, farthest {walks.Max(w => w.FarthestPlaced):0.0} m, puts {walks.Min(w => w.Puts)} to {walks.Max(w => w.Puts)}{(wrong == null ? "" : $" | {wrongs} of {Seeds}: {wrong}")}{Told(walks, shared)}");
                if (wrong != null && !known) bad++;
            }
        }
        Console.WriteLine($"walk cases: {bad} bad");
        return bad > 0 ? 1 : 0;
    }

    /// <summary>What rests she took first, when, and the longest frame she looked for room in.</summary>
    static string Told(List<Walk> walks, bool shared)
    {
        var sat = walks.Where(w => w.SatAt >= 0).ToList();
        if (sat.Count == 0) return "";
        return $" | rests {string.Join(", ", sat.GroupBy(w => w.Kind).OrderBy(g => g.Key).Select(g => $"{g.Key.Substring(5)} {g.Count()}"))}, first after {sat.Min(w => w.SatAt):0} to {sat.Max(w => w.SatAt):0} s"
            + $", {walks.Max(w => w.Casts)} casts in a frame at most" + (shared ? $", {walks.Max(w => w.Lines)} of them for room to rest, {walks.Skip(1).Max(w => w.Look):0.00} ms" : "");
    }

    static void Go(Walk w, bool shared, int seed, bool say)
    {
        var brain = new FollowBrain { Verbose = say };
        if (say) brain.Note = s => Console.WriteLine($"  {(shared ? "shared" : "own")} {w.T:0.00}: {s}");
        typeof(FollowBrain).GetField("rng", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(brain, new System.Random(seed));
        var trail = new TrailHint();
        var cues = new Cues();
        var her = w.Her = new Her();
        var f = new FrameContext(her, new ParamSet(), cues)
        {
            DeltaTime = Dt, Camera = new Camera(), GroundMask = -1, Ignore = new HashSet<int>(), Default = brain, Trail = trail,
            CanRest = w.Rests, CanWave = w.Waves,
        };
        f.HoldImpl = brain.Hold;
        using var walk = shared ? new SharedWalk((uint)seed * 2654435761u) : null;
        brain.Shared = walk;
        var watch = new WallWatch();
        bool jumped = true;
        int failed = 0;
        AstraSdk.Warn = _ => failed++;
        for (; w.T < w.Lasts && !w.Done; w.T += Dt)
        {
            var before = w.Feet;
            w.Each?.Invoke(w);
            jumped = (w.Feet - before).magnitude > 1;
            // The floor goes first, and all that stands on it.
            f.Carried = Vector3.zero;
            if (w.Floor is not null)
            {
                Vector3 mine = w.Floor.InverseTransformPoint(w.Feet), hers = w.Floor.InverseTransformPoint(her.Position);
                w.Floor.position += w.FloorGoes * Dt;
                w.Floor.rotation = Quaternion.AngleAxis(w.FloorTurns * (w.T + Dt), Vector3.up);
                if (w.PlayerRides) w.Feet = w.Floor.TransformPoint(mine);
                if (her.Placed && her.Carrier != null) f.Carried = w.Floor.TransformPoint(hers) - her.Position;
            }
            w.Feet += w.Go * Dt;
            if (w.Go.sqrMagnitude > 0.01f) w.Forward = w.Go.normalized;
            f.Camera.transform.position = w.Feet + Vector3.up * 1.6f;
            f.Camera.transform.forward = w.View ?? w.Forward;
            f.Player = new PlayerInfo { Feet = w.Feet, Forward = w.Forward, Grounded = true, Height = 1.8f };
            if (w.Gone != null && w.Gone(w.T)) f.Player = null;
            f.Paths = w.Paths;
            f.Doors = w.Door;
            // (the driver's: made bigger she keeps farther off)
            var follow = w.Follow;
            float wider = f.Wider = RoomLaw.Wider(w.Size, follow.FollowStart, follow.TeleportDistance);
            follow.RoamRadius = RoomLaw.Roam(follow.RoamRadius, follow.KeepDistance, wider);
            follow.KeepDistance *= wider;
            follow.FollowStart *= wider;
            f.Follow = follow;
            f.Scale = w.Size;
            f.OwnPace = GaitLaw.PaceAt(w.Size);
            GaitLaw.Top = GaitLaw.TopFor(f.OwnPace, w.Follow.MaxSpeed); // (the driver's)
            if (failed == 0 && w.Fails != null && w.Fails(w)) f.Camera.Fails = true;
            Time.frameCount++;
            Time.realtimeSinceStartup = Time.unscaledTime = Time.time += Dt;
            trail.Step(f);
            bool was = her.Placed;
            var at = her.Position + f.Carried;
            if (w.ModCarries) her.Position = at;
            var faced = her.Facing;
            long casts = World.Casts;
            f.DeltaTime = w.Paused != null && w.Paused(w) ? 0 : Dt;
            if (w.Held != null && w.Held(w)) f.Hold(w.Feet);
            else brain.Step(f);
            w.Casts = Math.Max(w.Casts, (int)(World.Casts - casts));
            f.Paths = w.Paths;
            bool cut = her.cut;
            her.cut = false;
            var step = (her.Position - at) / Dt;
            step.y = 0;
            her.stride.Record(Time.frameCount, Time.realtimeSinceStartup, step.x * Dt, step.z * Dt, Dt, cut || !was, her.Airborne);
            if (her.Placed)
            {
                if (was && !cut)
                {
                    int seen = watch.Through;
                    watch.Step(f, at, null);
                    w.Through += watch.Through - seen;
                    w.Fastest = Mathf.Max(w.Fastest, step.magnitude);
                    w.Turned = Mathf.Max(w.Turned, Vector3.Angle(faced, her.Facing));
                }
                if (w.CameAt < 0) w.CameAt = w.T;
                if (!jumped) w.FarthestPlaced = Mathf.Max(w.FarthestPlaced, w.Off);
                if (w.Off > 6) w.NearAt = -1;
                else if (w.NearAt < 0 && w.Off < 4) w.NearAt = w.T;
                // (the ground round it is as high: her shoulder over its rim for a frame is no fall)
                if (w.Floor is not null && w.PlayerRides && Flat(her.Position - w.Floor.position) > w.FloorRadius + 0.1f) w.OffFloor += Dt;
                if (World.Height != null && float.IsNaN(World.Height(her.Position.x, her.Position.z))) w.OffFloor += Dt;
            }
            // A mod says what she stands on.
            her.Carrier = her.Placed && w.On ? w.Floor : null;
            foreach (string cue in cues.Pending)
            {
                if (cue.Contains("teleport_in") && (was || w.Puts > 0 || w.T > 5 && w.Out == 0 && w.Feet.z > 100)) w.Puts++;
                if (cue.Contains("teleport_out")) w.Out++;
                foreach (string token in SharedWalk.Rests)
                {
                    if (!cue.Contains(token)) continue;
                    w.Told.Add((w.T, token));
                    if (w.SatAt >= 0 || !w.About.Contains(token)) continue;
                    w.SatAt = w.T;
                    w.Kind = token;
                    w.Sat = her.Position;
                    w.Faced = her.Facing;
                }
            }
            cues.Pending.Clear();
        }
        if (shared)
        {
            w.Lines = walk.MostLines;
            w.Look = (float)walk.SlowestLook;
            if (failed != (w.Fails != null ? 1 : 0) || brain.Shared == null != (w.Fails != null)) throw new Exception($"the shared walk failed {failed} times");
        }
    }
}
