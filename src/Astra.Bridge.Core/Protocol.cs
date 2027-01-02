// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;

namespace Astra.Bridge
{
    /// <summary>A vector in the bridge's world: glTF axes — right-handed, +Y up, metres.</summary>
    public struct Vec3
    {
        public double X, Y, Z;

        public Vec3(double x, double y, double z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        public static readonly Vec3 Zero = new Vec3(0, 0, 0);
        public double Length => Math.Sqrt(X * X + Y * Y + Z * Z);
        public bool IsFinite => Finite(X) && Finite(Y) && Finite(Z);

        public static Vec3 operator +(Vec3 a, Vec3 b) => new Vec3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static Vec3 operator -(Vec3 a, Vec3 b) => new Vec3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static Vec3 operator *(Vec3 a, double k) => new Vec3(a.X * k, a.Y * k, a.Z * k);

        public override string ToString() => $"({X:0.###}, {Y:0.###}, {Z:0.###})";

        internal static bool Finite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);
    }

    /// <summary>
    /// Animator parameters for <c>avatar.params</c> / <c>param</c>: RAW FACTS about her (how fast she
    /// moves, whether she is off the ground), never decisions — what a fact means is her animation
    /// set's business. Reuse one instance; it keeps its order.
    /// </summary>
    public sealed class ParamSet
    {
        enum Kind { Number, Flag, Default }

        struct Entry
        {
            public string Name;
            public Kind Kind;
            public double Value;
        }

        readonly List<Entry> entries = new List<Entry>();

        public int Count => entries.Count;

        public ParamSet Set(string name, double value) => Put(name, Kind.Number, value);
        public ParamSet Set(string name, bool value) => Put(name, Kind.Flag, value ? 1 : 0);

        /// <summary>Hand the parameter back to her animation set's default (<c>null</c> on the wire).</summary>
        public ParamSet Unset(string name) => Put(name, Kind.Default, 0);

        public void Clear() => entries.Clear();

        /// <summary>The value of the true/false parameter <paramref name="name"/> set this frame; false
        /// when it is not set, or set as a number or back to its default.</summary>
        public bool TryGetFlag(string name, out bool value)
        {
            foreach (var e in entries)
            {
                if (e.Name != name) continue;
                value = e.Kind == Kind.Flag && e.Value != 0;
                return e.Kind == Kind.Flag;
            }
            value = false;
            return false;
        }

        /// <summary>Copy every parameter of <paramref name="other"/> into this set (its value wins).</summary>
        public void MergeFrom(ParamSet other)
        {
            foreach (var e in other.entries) Put(e.Name, e.Kind, e.Value);
        }

        internal bool AllFinite()
        {
            foreach (var e in entries)
                if (e.Kind == Kind.Number && !Vec3.Finite(e.Value)) return false;
            return true;
        }

        internal void Write(JsonWriter w, string key)
        {
            w.Open(key);
            foreach (var e in entries)
            {
                switch (e.Kind)
                {
                    case Kind.Number: w.Num(e.Name, e.Value); break;
                    case Kind.Flag: w.Bool(e.Name, e.Value != 0); break;
                    default: w.Null(e.Name); break;
                }
            }
            w.Close();
        }

        ParamSet Put(string name, Kind kind, double value)
        {
            for (int i = 0; i < entries.Count; i++)
            {
                if (entries[i].Name != name) continue;
                entries[i] = new Entry { Name = name, Kind = kind, Value = value };
                return this;
            }
            entries.Add(new Entry { Name = name, Kind = kind, Value = value });
            return this;
        }
    }

    /// <summary>The game's sun, for <c>light</c>.</summary>
    /// <summary>One point or spot light of the game, as <c>light</c>'s <c>lamps</c> carry it. Its
    /// light at a distance d is <c>Color · Intensity / d² · (1 − (d/Range)⁴)²</c>, times a spot's cone
    /// (full inside <see cref="CosInner"/>, none outside <see cref="CosOuter"/>); <see cref="Intensity"/>
    /// is on the sun's scale.</summary>
    public struct Lamp
    {
        public Vec3 Pos;
        public double Range;
        /// <summary>Linear RGB, normalised (the brightest channel 1).</summary>
        public Vec3 Color;
        public double Intensity;
        /// <summary>A spot (else a point light): where it points, and its cone's cosines.</summary>
        public bool Spot;
        public Vec3 Aim;
        public double CosOuter, CosInner;
        /// <summary>True when the game can tell this light is carried (the camera, the player, or
        /// within arm's reach of either) rather than bolted to the world; omitted on the wire when
        /// false.</summary>
        public bool Held;
    }

    public struct Sun
    {
        /// <summary>Unit direction TOWARD the sun.</summary>
        public Vec3 Dir;
        /// <summary>Linear RGB, normalised (the brightest channel 1).</summary>
        public Vec3 Color;
        /// <summary>Against her own key light: 1 ≈ a daytime sun, 0..16.</summary>
        public double Intensity;
        /// <summary>0..1: how much of her the sun reaches (the game's occlusion — a roof, a rock).</summary>
        public double Visible;
    }

    /// <summary>A game's taste for the band her light is held in, for <c>light</c>'s <c>look</c>
    /// (<c>GameIntegration.UseLook</c>): the floor she never goes below and the ceiling she never goes
    /// above, as multiples of her albedo, and — for an engine whose <c>caps</c> has
    /// <c>look.slope</c> — a straight line from the floor instead of the engine's curve.</summary>
    public struct Look
    {
        public double Floor, Ceiling;
        /// <summary>Her level per unit of the world's light, on a straight line from the floor that
        /// stops at the ceiling; null = the engine's curve (and the field is not sent).</summary>
        public double? Slope;
    }

    /// <summary>The haze her picture — composited AFTER the game's own post-processing — never
    /// sees otherwise (a crisp cut-out in grey haze), for <c>light</c>'s <c>fog</c>.</summary>
    public struct Fog
    {
        /// <summary>Linear RGB, what the haze itself looks like — the same 0..16 scale as every
        /// other light colour.</summary>
        public Vec3 Color;
        /// <summary><c>"exp"</c>, <c>"exp2"</c> or <c>"linear"</c>.</summary>
        public string Mode;
        /// <summary>Per-metre falloff; read for <c>"exp"</c>/<c>"exp2"</c> only.</summary>
        public double Density;
        /// <summary>Metres; read for <c>"linear"</c> only (<c>End &gt; Start &gt;= 0</c>).</summary>
        public double Start, End;
    }

    /// <summary>What the game's picture shows without her in it, for <c>light</c>'s <c>seen</c>: colours as
    /// shown (sRGB), 0..1, before what <c>gain</c> says the game's effects do to them.</summary>
    public struct Seen
    {
        /// <summary>Around her: the ground she stands on, the wall behind her.</summary>
        public Vec3 Near;
        /// <summary>The mean of the whole picture.</summary>
        public Vec3 All;
    }

    /// <summary>Where she stands, for <c>avatar</c>.</summary>
    public struct Placement
    {
        /// <summary>The point <see cref="Anchor"/> names — her FEET unless it says otherwise.</summary>
        public Vec3 Pos;
        /// <summary>Her facing.</summary>
        public Vec3 Fwd;
        /// <summary>Optional: completes the basis (a tilted seat tilts her). Null keeps her upright.</summary>
        public Vec3? Up;
        /// <summary>Optional: m/s — her OWN motion: on a <see cref="Carrier"/>, relative to it.</summary>
        public Vec3? Vel;
        /// <summary>Optional: a VRM humanoid bone (<c>"hips"</c>…) or <c>"feet"</c> (the default).</summary>
        public string Anchor;
        /// <summary>Her size in the game's world, 0.05..20; 0 = leave it out (1).</summary>
        public double Scale;
        /// <summary>Optional, only to an engine whose <c>caps</c> list <c>carrier</c>: the origin of what she
        /// stands on that moves (a ship, a lift), in the axes of <see cref="Pos"/>. Her springs feel only how
        /// <c>Pos − Carrier</c> changes, not the carrier's own motion. Null: she stands on the world.</summary>
        public Vec3? Carrier;
        /// <summary>Only to an engine whose <c>caps</c> list <c>carrier</c>: her motion since the last
        /// <c>avatar</c> is no motion — a teleport, a puff, a carrier taken or left, frames she was not sent.
        /// Her springs keep their shape instead of feeling the jump.</summary>
        public bool Cut;
        /// <summary>Optional: the point she looks at when she looks at the player, and where the engine takes the player
        /// to be. For a game whose camera is not the player's own eyes; null: the camera.</summary>
        public Vec3? Look;
    }

    /// <summary>
    /// The protocol's messages (game → engine), as compact JSON. Each builder returns NULL when its
    /// input would be refused by the engine (a non-finite number, a zero direction, a fov or size out
    /// of range) — and says why in <see cref="Rejection"/> — so a bad frame is skipped here rather
    /// than answered with an error there.
    /// </summary>
    public static class Messages
    {
        public const int ProtocolVersion = 1;

        /// <summary>The highest view a <c>cam</c> may name.</summary>
        public const int MaxView = 7;

        /// <summary>The most lamps one <c>light</c> may carry.</summary>
        public const int MaxLamps = 8;

        /// <summary>The most EXTRA directional lights one <c>light</c> may carry, besides <c>sun</c>.</summary>
        public const int MaxSuns = 3;

        /// <summary>The most bones one <c>hello.bones</c> may name (the engine refuses a hello with more).</summary>
        public const int MaxBones = 8;

        /// <summary>A light level the engine takes: 0..16.</summary>
        static double Level(double v) => Math.Max(0, Math.Min(16, v));

        [ThreadStatic] static JsonWriter writer;
        [ThreadStatic] static string rejection;

        /// <summary>Why the last builder on this thread returned null.</summary>
        public static string Rejection => rejection;

        public static string Hello(string client, string token) => Hello(client, token, null);

        /// <param name="client">Who is asking (a log line on the engine's side).</param>
        /// <param name="token">The engine's bridge token, if it has one.</param>
        /// <param name="shadow">Which of her shadows the game reads: <c>"sun"</c> (her view from the
        /// sun), <c>"caster"</c> (her shadow caster), <c>"both"</c>, <c>"none"</c>; null = not said,
        /// which the engine takes for the sun view. Each costs the engine every frame.</param>
        public static string Hello(string client, string token, string shadow) => Hello(client, token, shadow, null, null, null);

        /// <param name="client">Who is asking (a log line on the engine's side).</param>
        /// <param name="token">The engine's bridge token, if it has one.</param>
        /// <param name="shadow">Which of her shadows the game reads: <c>"sun"</c> (her view from the
        /// sun), <c>"caster"</c> (her shadow caster), <c>"both"</c>, <c>"none"</c>; null = not said,
        /// which the engine takes for the sun view. Each costs the engine every frame.</param>
        /// <param name="game">The game's display name; null = not said (the engine derives it from
        /// <paramref name="client"/>'s part after the last <c>/</c>).</param>
        /// <param name="foundation">This foundation's version; null = not said.</param>
        /// <param name="integration">The game's integration id, when one is registered; null = none.</param>
        public static string Hello(string client, string token, string shadow, string game, string foundation, string integration) =>
            Hello(client, token, shadow, game, foundation, integration, false);

        /// <param name="client">Who is asking (a log line on the engine's side).</param>
        /// <param name="token">The engine's bridge token, if it has one.</param>
        /// <param name="shadow">Which of her shadows the game reads (see the overloads above).</param>
        /// <param name="game">The game's display name; null = not said.</param>
        /// <param name="foundation">This foundation's version; null = not said.</param>
        /// <param name="integration">The game's integration id, when one is registered; null = none.</param>
        /// <param name="crop">Ask for her RECTANGLE of each picture only (flag 128): a few hundred KB a
        /// frame instead of the whole picture. An engine without the <c>crop</c> cap ignores it, so a
        /// reader checks <see cref="FrameRing.FlagCrop"/> on every frame.</param>
        public static string Hello(string client, string token, string shadow, string game, string foundation, string integration, bool crop) =>
            Hello(client, token, shadow, game, foundation, integration, crop, null, null);

        /// <param name="client">Who is asking (a log line on the engine's side).</param>
        /// <param name="token">The engine's bridge token, if it has one.</param>
        /// <param name="shadow">Which of her shadows the game reads (see the overloads above).</param>
        /// <param name="game">The game's display name; null = not said.</param>
        /// <param name="foundation">This foundation's version; null = not said.</param>
        /// <param name="integration">The game's integration id, when one is registered; null = none.</param>
        /// <param name="crop">Ask for her rectangle of each picture only (see the overload above).</param>
        /// <param name="parameters">The raw parameters this game sends (<c>params</c>), kept by the
        /// engine per <paramref name="integration"/> so Astra can show them to the player; null = not
        /// said, empty = "none". An entry whose name is not a parameter name
        /// (<see cref="ParamDecl.ValidName"/>), a name already listed and any past the
        /// <see cref="ParamDeclarations.MaxCount"/>th are left out.</param>
        /// <param name="caps">What THIS side understands beyond the first contract (<c>caps</c>), e.g.
        /// <c>"warn"</c>: the engine then sends those optional messages; null or empty = not said.</param>
        public static string Hello(string client, string token, string shadow, string game, string foundation, string integration, bool crop,
            IList<ParamDecl> parameters, IList<string> caps) =>
            Hello(client, token, shadow, game, foundation, integration, crop, parameters, caps, null);

        /// <param name="client">Who is asking (a log line on the engine's side).</param>
        /// <param name="token">The engine's bridge token, if it has one.</param>
        /// <param name="shadow">Which of her shadows the game reads (see the overloads above).</param>
        /// <param name="game">The game's display name; null = not said.</param>
        /// <param name="foundation">This foundation's version; null = not said.</param>
        /// <param name="integration">The game's integration id, when one is registered; null = none.</param>
        /// <param name="crop">Ask for her rectangle of each picture only (see the overload above).</param>
        /// <param name="parameters">The raw parameters this game sends (see the overload above).</param>
        /// <param name="caps">What THIS side understands beyond the first contract (see the overload above).</param>
        /// <param name="bones">Her bones whose POSE the game is given in every slot beside her picture
        /// (flag 256, <see cref="FrameRing.FlagBones"/>): VRM 1.0 humanoid bone names, camelCase
        /// (<c>"rightHand"</c>, <c>"head"</c>…) — to draw an item in her hand in lockstep with her
        /// picture. Null or empty = none. An empty or repeated name, and any past the
        /// <see cref="MaxBones"/>th, are left out (more would refuse the whole hello); a name that is no
        /// humanoid bone is the engine's to drop (it warns <c>bone_unknown</c>).</param>
        public static string Hello(string client, string token, string shadow, string game, string foundation, string integration, bool crop,
            IList<ParamDecl> parameters, IList<string> caps, IList<string> bones) =>
            Hello(client, token, shadow, game, foundation, integration, crop, parameters, caps, bones, 0, 0);

        /// <summary>...and <c>want</c>: the largest picture this game will ask for, <paramref name="wantWidth"/>
        /// by <paramref name="wantHeight"/> pixels (either under 1 = not said; past 8192 = 8192).</summary>
        internal static string Hello(string client, string token, string shadow, string game, string foundation, string integration, bool crop,
            IList<ParamDecl> parameters, IList<string> caps, IList<string> bones, int wantWidth, int wantHeight)
        {
            var w = Begin("hello").Num("v", ProtocolVersion).Str("client", client ?? "unknown");
            if (!string.IsNullOrEmpty(token)) w.Str("token", token);
            if (!string.IsNullOrEmpty(shadow)) w.Str("shadow", shadow);
            if (crop) w.Bool("crop", true);
            if (wantWidth > 0 && wantHeight > 0) w.Nums("want", new double[] { Math.Min(wantWidth, 8192), Math.Min(wantHeight, 8192) }, 2);
            if (!string.IsNullOrEmpty(game)) w.Str("game", game);
            if (!string.IsNullOrEmpty(foundation)) w.Str("foundation", foundation);
            if (!string.IsNullOrEmpty(integration)) w.Str("integration", integration);
            if (caps != null && caps.Count > 0) w.Strs("caps", caps);
            if (parameters != null)
            {
                w.OpenArray("params");
                var named = new HashSet<string>();
                foreach (var p in parameters)
                {
                    if (named.Count >= ParamDeclarations.MaxCount) break;
                    if (!ParamDecl.ValidName(p.Name) || !named.Add(p.Name)) continue;
                    w.Item().Str("name", p.Name).Str("type", p.TypeWord).Close();
                }
                w.CloseArray();
            }
            var bonesSent = BonesForHello(bones);
            if (bonesSent.Count > 0) w.Strs("bones", bonesSent);
            return End(w);
        }

        /// <summary>The <c>hello.bones</c> list as sent: <paramref name="bones"/> without empty or repeated
        /// names, at most <see cref="MaxBones"/>, in order. The INDEX of a bone in a frame's section is its
        /// place in THIS list (<see cref="BonePose.Index"/>).</summary>
        public static List<string> BonesForHello(IList<string> bones)
        {
            var named = new List<string>();
            if (bones == null) return named;
            foreach (var bone in bones)
            {
                if (named.Count >= MaxBones) break;
                if (string.IsNullOrEmpty(bone) || named.Contains(bone)) continue;
                named.Add(bone);
            }
            return named;
        }

        /// <summary>The main camera's <c>cam</c> (view 0) — the 0.2 signature, kept so a mod built
        /// against it still binds.</summary>
        public static string Cam(long id, Vec3 pos, Vec3 fwd, Vec3 up, double fovY, int width, int height, double[] echo = null) =>
            Cam(id, pos, fwd, up, fovY, width, height, echo, 0);

        /// <param name="id">The game's frame id; it comes back in the published frame.</param>
        /// <param name="pos">The eye.</param>
        /// <param name="fwd">Where it looks.</param>
        /// <param name="up">Fixes the roll.</param>
        /// <param name="fovY">VERTICAL field of view, degrees, 1..179.</param>
        /// <param name="width">Picture width wanted (the engine scales an oversize one down).</param>
        /// <param name="height">Picture height wanted.</param>
        /// <param name="echo">Up to 3 numbers copied into the frame verbatim (may be null).</param>
        /// <param name="view">Which VIEW this camera is (0..7): each is drawn separately, with the same
        /// pose of her — the main camera is 0, a video camera or a mirror another. The picture's size
        /// follows view 0; another view's width/height give only its aspect.</param>
        public static string Cam(long id, Vec3 pos, Vec3 fwd, Vec3 up, double fovY, int width, int height, double[] echo, int view)
        {
            if (view < 0 || view > MaxView) return Reject($"cam: view {view} is outside 0..{MaxView}");
            if (!pos.IsFinite || !Direction(fwd) || !Direction(up)) return Reject("cam: a non-finite or zero vector");
            if (!(fovY >= 1 && fovY <= 179)) return Reject($"cam: fovY {fovY} is outside 1..179");
            if (width < 1 || height < 1 || width > 8192 || height > 8192) return Reject($"cam: size {width}x{height}");
            int n = echo == null ? 0 : Math.Min(echo.Length, 3);
            for (int i = 0; i < n; i++)
                if (!Vec3.Finite(echo[i])) return Reject("cam: a non-finite echo");
            var w = Begin("cam").Num("id", id).Vec("pos", pos).Vec("fwd", fwd).Vec("up", up)
                .Num("fovY", fovY).Num("w", width).Num("h", height);
            if (n > 0) w.Nums("echo", echo, n);
            if (view != 0) w.Num("view", view);
            return End(w);
        }

        public static string Avatar(Placement p, ParamSet parameters = null)
        {
            if (!p.Pos.IsFinite || !Direction(p.Fwd)) return Reject("avatar: a non-finite position or a zero facing");
            if (p.Up.HasValue && !Direction(p.Up.Value)) return Reject("avatar: a non-finite or zero up");
            if (p.Vel.HasValue && !p.Vel.Value.IsFinite) return Reject("avatar: a non-finite velocity");
            if (p.Carrier.HasValue && !p.Carrier.Value.IsFinite) return Reject("avatar: a non-finite carrier");
            if (p.Scale != 0 && !(p.Scale >= 0.05 && p.Scale <= 20)) return Reject($"avatar: scale {p.Scale} is outside 0.05..20");
            if (p.Look.HasValue && !p.Look.Value.IsFinite) return Reject("avatar: a non-finite look");
            if (parameters != null && !parameters.AllFinite()) return Reject("avatar: a non-finite parameter");
            var w = Begin("avatar").Num("id", 0).Vec("pos", p.Pos).Vec("fwd", p.Fwd);
            if (p.Up.HasValue) w.Vec("up", p.Up.Value);
            if (p.Vel.HasValue) w.Vec("vel", p.Vel.Value);
            if (!string.IsNullOrEmpty(p.Anchor)) w.Str("anchor", p.Anchor);
            if (p.Scale != 0) w.Num("scale", p.Scale);
            if (p.Carrier.HasValue) w.Vec("carrier", p.Carrier.Value);
            if (p.Cut) w.Bool("cut", true);
            if (p.Look.HasValue) w.Vec("look", p.Look.Value);
            if (parameters != null && parameters.Count > 0) parameters.Write(w, "params");
            return End(w);
        }

        /// <summary>Parameters on their own.</summary>
        public static string Param(ParamSet parameters)
        {
            if (!parameters.AllFinite()) return Reject("param: a non-finite parameter");
            var w = Begin("param");
            parameters.Write(w, "set");
            return End(w);
        }

        /// <summary>Enter a state of her animation set by name (and hold it until the graph leaves).</summary>
        public static string Play(string state, string expectedSet = null)
        {
            var w = Begin("play").Str("state", state);
            if (!string.IsNullOrEmpty(expectedSet)) w.Str("set", expectedSet);
            return End(w);
        }

        /// <summary>Raise a token into her graph.</summary>
        public static string Trigger(string name, string expectedSet = null)
        {
            var w = Begin("trigger").Str("name", name);
            if (!string.IsNullOrEmpty(expectedSet)) w.Str("set", expectedSet);
            return End(w);
        }

        /// <summary>Hand her back to her graph's default state.</summary>
        public static string Resume() => End(Begin("resume"));

        /// <summary>The inbox a <c>{"t":"capture","inbox":…}</c> message names: a non-empty string, or
        /// null (<c>null</c>, absent, empty or not a string = capture off).</summary>
        public static string CaptureInboxOf(Dictionary<string, object> m) =>
            m != null && m.TryGetValue("inbox", out var v) && v is string s && s.Length > 0 ? s : null;

        /// <summary>Her size a hello reply (<c>size</c>) or a <c>{"t":"size","k":…}</c> message names,
        /// beside the size this game gives her, held to the slider's (<see cref="SizeLaw"/>); 1 when absent or no size.</summary>
        public static float SizeOf(Dictionary<string, object> m, string key) =>
            m != null && m.TryGetValue(key, out var v) && v is double k ? SizeLaw.Said(k) : 1f;

        /// <summary>
        /// <c>clip_ready</c>: a move captured from the game, written into the capture inbox the hello
        /// reply named (<see cref="HelloReply.Inbox"/>) as <paramref name="file"/> — its bare name — to
        /// be filed as <c>captured-&lt;name&gt;</c>, a move for the parameter <paramref name="forParam"/>.
        /// Null (with <see cref="Rejection"/>) for a file name or a name the engine refuses.
        /// </summary>
        public static string ClipReady(string file, string name, string forParam)
        {
            if (!Capture.CaptureInbox.ValidFileName(file)) return Reject($"'{file}' is not a bare .vrma file name the engine takes");
            if (!Capture.CaptureInbox.ValidName(name)) return Reject($"'{name}' is not a clip name the engine takes");
            if (!Capture.CaptureInbox.ValidName(forParam)) return Reject($"'{forParam}' is not a parameter name the engine takes");
            return End(Begin("clip_ready").Str("file", file).Str("name", name).Str("for", forParam));
        }

        /// <summary>The light of the game's world around her; both parts null hands her own light back.</summary>
        public static string Light(Sun? sun, Vec3? ambient) => Light(sun, ambient, null, null);

        /// <param name="sun">The key light; null = hers.</param>
        /// <param name="ambient">One ambient colour; null = hers (or the cube's, for an engine that knows it).</param>
        /// <param name="cube">The ambient on a surface facing +X, −X, +Y, −Y, +Z, −Z (the bridge's axes):
        /// six colours, or null.</param>
        /// <param name="lamps">At most eight point and spot lights, strongest first; null or empty = none.</param>
        public static string Light(Sun? sun, Vec3? ambient, Vec3[] cube, IList<Lamp> lamps) =>
            Light(sun, ambient, cube, lamps, null, null, null, null);

        /// <param name="sun">The key light; null = hers.</param>
        /// <param name="ambient">One ambient colour; null = hers (or the cube's, for an engine that knows it).</param>
        /// <param name="cube">The ambient on a surface facing +X, −X, +Y, −Y, +Z, −Z (the bridge's axes):
        /// six colours, or null.</param>
        /// <param name="lamps">At most eight point and spot lights, strongest first; null or empty = none.</param>
        /// <param name="ambientSrc">Where <paramref name="cube"/> came from: <c>"local"</c> (light
        /// probes at her own point — what the game's own characters get there), <c>"global"</c> (one
        /// scene-wide value), <c>"none"</c> (a physical pipeline, HDRP, with neither — the cube is all
        /// zero); null = not said.</param>
        /// <param name="open">0..1: the share of the sky above her that is open (no shadow caster
        /// within 60 units), for an engine filling in its own sky estimate when
        /// <paramref name="ambientSrc"/> is not local; null = not said.</param>
        /// <param name="suns">Up to three EXTRA realtime directional lights besides <paramref name="sun"/>,
        /// strongest first, each validated and clamped the same way; null or empty = none.</param>
        /// <param name="look">The game's taste for her light's band; null = the engine's.</param>
        public static string Light(Sun? sun, Vec3? ambient, Vec3[] cube, IList<Lamp> lamps, string ambientSrc, double? open, IList<Sun> suns, Look? look) =>
            Light(sun, ambient, cube, lamps, ambientSrc, open, suns, look, null);

        /// <param name="sun">The key light; null = hers.</param>
        /// <param name="ambient">One ambient colour; null = hers (or the cube's, for an engine that knows it).</param>
        /// <param name="cube">The ambient on a surface facing +X, −X, +Y, −Y, +Z, −Z (the bridge's axes):
        /// six colours, or null.</param>
        /// <param name="lamps">At most eight point and spot lights, strongest first; null or empty = none.</param>
        /// <param name="ambientSrc">Where <paramref name="cube"/> came from: <c>"local"</c> (light
        /// probes at her own point — what the game's own characters get there), <c>"global"</c> (one
        /// scene-wide value), <c>"none"</c> (a physical pipeline, HDRP, with neither — the cube is all
        /// zero); null = not said.</param>
        /// <param name="open">0..1: the share of the sky above her that is open (no shadow caster
        /// within 60 units), for an engine filling in its own sky estimate when
        /// <paramref name="ambientSrc"/> is not local; null = not said.</param>
        /// <param name="suns">Up to three EXTRA realtime directional lights besides <paramref name="sun"/>,
        /// strongest first, each validated and clamped the same way; null or empty = none.</param>
        /// <param name="look">The game's taste for her light's band; null = the engine's.</param>
        /// <param name="fog">The haze her picture never sees; null = none.</param>
        public static string Light(Sun? sun, Vec3? ambient, Vec3[] cube, IList<Lamp> lamps, string ambientSrc, double? open, IList<Sun> suns, Look? look, Fog? fog) =>
            Light(sun, ambient, cube, lamps, ambientSrc, open, suns, look, fog, null);

        /// <summary>The bounds of <c>light</c>'s <c>gain</c>, per channel: two stops down, two up (the
        /// engine's own).</summary>
        public const double MinGain = 0.25, MaxGain = 4.0;

        /// <inheritdoc cref="Light(Sun?, Vec3?, Vec3[], IList{Lamp}, string, double?, IList{Sun}, Look?, Fog?)"/>
        /// <param name="gain">What the game's picture does to its world's light, measured, linear per
        /// channel: her light times it AFTER the engine's band (send it only to an engine whose
        /// <c>caps</c> has <c>light.gain</c>); null = none. Bounded to <see cref="MinGain"/>..<see
        /// cref="MaxGain"/>, rounded to 0.01.</param>
        public static string Light(Sun? sun, Vec3? ambient, Vec3[] cube, IList<Lamp> lamps, string ambientSrc, double? open, IList<Sun> suns, Look? look, Fog? fog, Vec3? gain) =>
            Light(sun, ambient, cube, lamps, ambientSrc, open, suns, look, fog, gain, null);

        /// <inheritdoc cref="Light(Sun?, Vec3?, Vec3[], IList{Lamp}, string, double?, IList{Sun}, Look?, Fog?, Vec3?)"/>
        /// <param name="seen">What the game's picture shows without her in it (send it only to an engine whose
        /// <c>caps</c> has <c>light.seen</c>: that engine then decides how far it darkens or brightens her,
        /// so <paramref name="gain"/> must not say it too); null = not said.</param>
        public static string Light(Sun? sun, Vec3? ambient, Vec3[] cube, IList<Lamp> lamps, string ambientSrc, double? open, IList<Sun> suns, Look? look, Fog? fog, Vec3? gain, Seen? seen)
        {
            var w = Begin("light");
            if (sun.HasValue)
            {
                var s = sun.Value;
                if (!Direction(s.Dir) || !s.Color.IsFinite || !Vec3.Finite(s.Intensity) || !Vec3.Finite(s.Visible))
                    return Reject("light: a non-finite sun");
                w.Open("sun");
                WriteSunFields(w, s);
                w.Close();
            }
            if (suns != null && suns.Count > 0)
            {
                if (suns.Count > MaxSuns) return Reject($"light: {suns.Count} extra suns, at most {MaxSuns}");
                w.OpenArray("suns");
                foreach (var extra in suns)
                {
                    if (!Direction(extra.Dir) || !extra.Color.IsFinite || !Vec3.Finite(extra.Intensity) || !Vec3.Finite(extra.Visible))
                        return Reject("light: a non-finite extra sun");
                    w.Item();
                    WriteSunFields(w, extra);
                    w.Close();
                }
                w.CloseArray();
            }
            if (ambient.HasValue)
            {
                if (!ambient.Value.IsFinite) return Reject("light: a non-finite ambient");
                w.Vec("ambient", new Vec3(Level(ambient.Value.X), Level(ambient.Value.Y), Level(ambient.Value.Z)));
            }
            if (cube != null)
            {
                if (cube.Length != 6) return Reject("light: an ambient cube has six faces");
                var faces = new double[18];
                for (int i = 0; i < 6; i++)
                {
                    if (!cube[i].IsFinite) return Reject("light: a non-finite ambient cube");
                    faces[3 * i] = Level(cube[i].X);
                    faces[3 * i + 1] = Level(cube[i].Y);
                    faces[3 * i + 2] = Level(cube[i].Z);
                }
                w.Nums("ambientCube", faces, 18);
            }
            if (ambientSrc != null)
            {
                if (ambientSrc != "local" && ambientSrc != "global" && ambientSrc != "none")
                    return Reject($"light: ambientSrc '{ambientSrc}' is none of local/global/none");
                w.Str("ambientSrc", ambientSrc);
            }
            if (open.HasValue)
            {
                if (!Vec3.Finite(open.Value)) return Reject("light: a non-finite open");
                w.Num("open", Math.Round(Math.Max(0, Math.Min(1, open.Value)), 2));
            }
            if (lamps != null && lamps.Count > 0)
            {
                if (lamps.Count > MaxLamps) return Reject($"light: {lamps.Count} lamps, at most {MaxLamps}");
                w.OpenArray("lamps");
                foreach (var l in lamps)
                {
                    if (!l.Pos.IsFinite || !l.Color.IsFinite || !Vec3.Finite(l.Range) || !Vec3.Finite(l.Intensity) || !(l.Range > 0))
                        return Reject("light: a lamp with a non-finite or empty part");
                    w.Item().Vec("pos", l.Pos).Num("range", Math.Min(l.Range, 1e4))
                        .Vec("color", new Vec3(Level(l.Color.X), Level(l.Color.Y), Level(l.Color.Z)))
                        .Num("intensity", Math.Max(0, Math.Min(1e4, l.Intensity)));
                    if (l.Spot)
                    {
                        if (!Direction(l.Aim) || !Vec3.Finite(l.CosOuter) || !Vec3.Finite(l.CosInner)) return Reject("light: a spot with no aim");
                        double outer = Math.Max(-1, Math.Min(1, l.CosOuter)), inner = Math.Max(outer, Math.Min(1, l.CosInner));
                        w.Open("spot").Vec("dir", l.Aim).Nums("cos", new[] { outer, inner }, 2).Close();
                    }
                    if (l.Held) w.Bool("held", true);
                    w.Close();
                }
                w.CloseArray();
            }
            if (look.HasValue)
            {
                var lk = look.Value;
                if (!Vec3.Finite(lk.Floor) || !Vec3.Finite(lk.Ceiling)) return Reject("light: a non-finite look");
                if (lk.Slope.HasValue && !Vec3.Finite(lk.Slope.Value)) return Reject("light: a non-finite look slope");
                double floor = Math.Max(0.01, Math.Min(0.40, lk.Floor)), ceiling = Math.Max(0.8, Math.Min(2.0, lk.Ceiling));
                w.Open("look").Num("floor", floor).Num("ceiling", ceiling);
                if (lk.Slope.HasValue) w.Num("slope", Math.Max(0.05, Math.Min(2.0, lk.Slope.Value)));
                w.Close();
            }
            if (fog.HasValue)
            {
                var fg = fog.Value;
                if (fg.Mode != "exp" && fg.Mode != "exp2" && fg.Mode != "linear")
                    return Reject($"light: fog mode '{fg.Mode}' is none of exp/exp2/linear");
                if (!fg.Color.IsFinite) return Reject("light: a non-finite fog color");
                var c = new Vec3(Level(fg.Color.X), Level(fg.Color.Y), Level(fg.Color.Z));
                w.Open("fog").Vec("color", c).Str("mode", fg.Mode);
                if (fg.Mode == "linear")
                {
                    if (!Vec3.Finite(fg.Start) || !Vec3.Finite(fg.End) || fg.Start < 0 || !(fg.End > fg.Start))
                        return Reject("light: fog start/end must be end > start >= 0");
                    w.Num("start", fg.Start).Num("end", fg.End);
                }
                else
                {
                    if (!Vec3.Finite(fg.Density) || fg.Density < 0) return Reject("light: fog density must be >= 0");
                    w.Num("density", fg.Density);
                }
                w.Close();
            }
            if (gain.HasValue)
            {
                if (!gain.Value.IsFinite) return Reject("light: a non-finite gain");
                double G(double x) => Math.Round(Math.Max(MinGain, Math.Min(MaxGain, x)), 2);
                w.Vec("gain", new Vec3(G(gain.Value.X), G(gain.Value.Y), G(gain.Value.Z)));
            }
            if (seen.HasValue)
            {
                if (!seen.Value.Near.IsFinite || !seen.Value.All.IsFinite) return Reject("light: a non-finite seen");
                double S(double x) => Math.Round(Math.Max(0, Math.Min(1, x)), 3);
                Vec3 C(Vec3 c) => new Vec3(S(c.X), S(c.Y), S(c.Z));
                w.Open("seen").Vec("near", C(seen.Value.Near)).Vec("all", C(seen.Value.All)).Close();
            }
            return End(w);
        }

        /// <summary>A sun's 4 fields, shared by <c>sun</c> and every <c>suns</c> item: same units, same
        /// clamps.</summary>
        static void WriteSunFields(JsonWriter w, Sun s)
        {
            w.Vec("dir", s.Dir).Vec("color", s.Color)
                .Num("intensity", Math.Max(0, Math.Min(16, s.Intensity)))
                .Num("visible", Math.Max(0, Math.Min(1, s.Visible)));
        }

        static JsonWriter Begin(string type)
        {
            var w = writer ?? (writer = new JsonWriter());
            w.Reset();
            rejection = null;
            return w.Open().Str("t", type);
        }

        static string End(JsonWriter w) => w.Close().ToString();

        static string Reject(string why)
        {
            rejection = why;
            return null;
        }

        static bool Direction(Vec3 v) => v.IsFinite && v.Length > 1e-9;
    }

    /// <summary>The engine's <c>hello</c> reply: where its frame ring is and how big a picture it carries.</summary>
    public sealed class HelloReply
    {
        public int Version;
        public string Engine;
        public string EngineVersion;
        /// <summary>The ring as the ENGINE names it: <c>/dev/shm/…</c> (Linux), <c>Local\…</c> (Windows),
        /// a temp-dir path (macOS). <see cref="FrameRing.Open"/> turns it into what this process can map.</summary>
        public string Shm;
        public int MaxWidth;
        public int MaxHeight;
        /// <summary>How many views (<c>cam.view</c> 0..Views−1) the engine draws; 0 = an engine from
        /// before views, which takes EVERY <c>cam</c> for the main camera — send it no other view.</summary>
        public int Views;

        /// <summary>What this engine accepts beyond protocol v1's first contract (<c>BRIDGE.md</c>'s
        /// <c>CAPS</c>); null = an engine from before capability negotiation.</summary>
        public List<string> Caps;

        /// <summary>The capture inbox (PROTOCOL.md, <c>clip_ready</c>): the folder a captured
        /// <c>.vrma</c> goes into, as the ENGINE names it. Present only while the player has capture
        /// switched on for the integration this game's hello named; null = do not capture.</summary>
        public string Inbox;

        /// <summary>Her size in this game as the player set it in Astra, beside the size this game gives
        /// her (1 = as the game has it, and for an engine without <c>size</c>).</summary>
        public float Size = 1;

        /// <summary>The bones streamed in every slot (flag 256), in order: the ones of our
        /// <c>hello.bones</c> the engine knows; null = none, or an engine without <c>bones</c>.</summary>
        public List<string> Bones;

        /// <summary>The REVISION of the list a frame's bones section indexes (1..8191; 0 = none): use a
        /// section only when its <see cref="BonesView.Rev"/> equals this — frames captured before the
        /// engine applied our list carry another.</summary>
        public int BonesRev;

        /// <summary>Is <paramref name="cap"/> one of <paramref name="caps"/>? Null <paramref name="caps"/>
        /// means an engine from before capability negotiation: taken for "supports everything a
        /// foundation without this check already sent", never a refusal.</summary>
        public static bool Supports(List<string> caps, string cap) => caps == null || caps.Contains(cap);

        /// <summary>Null when <paramref name="m"/> is not a hello.</summary>
        public static HelloReply From(Dictionary<string, object> m)
        {
            if (!(m.TryGetValue("t", out var t) && (t as string) == "hello")) return null;
            return new HelloReply
            {
                Version = Int(m, "v"),
                Engine = m.TryGetValue("engine", out var e) ? e as string : null,
                EngineVersion = m.TryGetValue("ver", out var ver) ? ver as string : null,
                Shm = m.TryGetValue("shm", out var s) ? s as string : null,
                MaxWidth = Int(m, "maxW"),
                MaxHeight = Int(m, "maxH"),
                Views = Int(m, "views"),
                Caps = m.TryGetValue("caps", out var caps) ? caps as List<string> : null,
                Inbox = m.TryGetValue("inbox", out var inbox) && inbox is string dir && dir.Length > 0 ? dir : null,
                Size = Messages.SizeOf(m, "size"),
                Bones = m.TryGetValue("bones", out var bones) ? bones as List<string> : null,
                BonesRev = Int(m, "bones_rev"),
            };
        }

        static int Int(Dictionary<string, object> m, string key) =>
            m.TryGetValue(key, out var v) && v is double d ? (int)d : 0;
    }
}
