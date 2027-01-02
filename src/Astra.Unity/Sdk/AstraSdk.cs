// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using Astra.Bridge;
using UnityEngine;

namespace Astra.Sdk
{
    /// <summary>
    /// The Astra foundation's public API: what a GAME INTEGRATION builds on. The foundation already
    /// makes Astra work in any Unity game — she follows the player through the game's colliders, is lit
    /// by its sun and hidden by its walls. An integration makes her better in ONE game: who the
    /// player really is, where she stands and how she gets there, her size in that world, and raw
    /// facts about her for her animation set.
    /// <code>
    /// [BepInPlugin("astra.peak", "Astra for PEAK", "1.0.0")]
    /// [BepInDependency(AstraSdk.Guid, AstraSdk.Dependency)]
    /// public sealed class Plugin : BaseUnityPlugin
    /// {
    ///     void Awake()
    ///     {
    ///         var astra = AstraSdk.Register("astra.peak", "PEAK");
    ///         astra.Defaults.Scale = 1.3f;
    ///         astra.UsePlayer(cam => PeakPlayer.Locate());
    ///         astra.OnFrame(f => f.Params.Set("climbing", PeakPlayer.Climbing));
    ///     }
    /// }
    /// </code>
    /// Everything here is called on Unity's main thread. Every extension point has a default that
    /// already works; an integration replaces only what it knows better.
    /// </summary>
    public static class AstraSdk
    {
        /// <summary>The foundation's BepInEx GUID — name it in <c>[BepInDependency]</c>.</summary>
        public const string Guid = Astra.Unity.MyPluginInfo.PLUGIN_GUID;

        /// <summary>This SDK's (and its foundation's) version.</summary>
        public const string Version = Astra.Unity.MyPluginInfo.PLUGIN_VERSION;

        /// <summary>
        /// What an integration passes to <c>[BepInDependency(AstraSdk.Guid, AstraSdk.Dependency)]</c>:
        /// "this foundation or a newer one of the same major". BepInEx 5 reads a plain version as a
        /// MINIMUM; BepInEx 6 reads it as an EXACT version and wants a range — so the Mono build of
        /// this SDK carries the plain version and the IL2CPP build a range. Never pass
        /// <see cref="Version"/> there: on BepInEx 6 every foundation update would unload the
        /// integration.
        /// </summary>
#if IL2CPP
        public const string Dependency = ">=" + Version + " <" + NextMajor;
#else
        public const string Dependency = Version;
#endif

        /// <summary>The first version that may break integrations built against this one.</summary>
        const string NextMajor = "1.0.0";

        static GameIntegration current;

        /// <summary>The integration this game runs, or null (the foundation's defaults).</summary>
        public static GameIntegration Current => current;

        /// <summary>
        /// Register this game's integration. One per game: a second registration replaces the first
        /// (and the foundation logs it). Call it from your plugin's <c>Awake</c>/<c>Load</c>.
        /// </summary>
        /// <param name="id">Your integration's id (the marketplace id, e.g. <c>astra.peak</c>).</param>
        /// <param name="game">The game's name, for the logs.</param>
        public static GameIntegration Register(string id, string game)
        {
            var previous = current;
            current = new GameIntegration(id, game);
            Registered?.Invoke(previous, current);
            return current;
        }

        /// <summary>Is Astra's engine connected (her pictures arriving)?</summary>
        public static bool Connected => Astra.Unity.Runtime.Connected;

        /// <summary>
        /// Is she drawn in this game right now: the engine connected, her picture composited into the
        /// player's camera (not hidden by the toggle key or <c>General.Enabled</c>), and placed in the
        /// world? As of the last frame. A Link tool that moves her or turns her answers
        /// <see cref="LinkRefusal.NotHolding"/> while this is false; one that only reads the game does not
        /// need her.
        /// </summary>
        public static bool Drawn => Astra.Unity.Runtime.Drawn;

        /// <summary>For the foundation: told when an integration registers (old, new).</summary>
        internal static event Action<GameIntegration, GameIntegration> Registered;

        /// <summary>For the foundation: where the SDK's own warnings go (the plugin's log).</summary>
        internal static Action<string> Warn;
    }

    /// <summary>One game's integration: what it changes about Astra in that game.</summary>
    public sealed partial class GameIntegration
    {
        internal Func<Camera, PlayerInfo?> PlayerLocator;
        internal Func<Camera> CameraLocator;
        internal Func<Camera, bool> ExtraCamera;
        internal IBrain Brain;
        internal IPathHint PathHint;
        internal IDoorHint DoorHint;
        internal Func<Light> Sun;
        internal Func<AmbientLight?> Ambient;
        internal float? LookFloor, LookCeiling, LookSlope;
        internal Func<Light, bool> LightsIgnored;
        internal readonly List<Action<FrameContext>> FrameHandlers = new List<Action<FrameContext>>();
        /// <summary>What this game sends: the foundation's measured two, then <see cref="DeclareParam"/>'s.</summary>
        internal readonly ParamDeclarations Declared = new ParamDeclarations(ParamDecl.Speed, ParamDecl.Airborne);

        internal GameIntegration(string id, string game)
        {
            Id = id;
            Game = game;
            Link.Warn = m => AstraSdk.Warn?.Invoke(m);
        }

        public string Id { get; }
        public string Game { get; }

        /// <summary>Defaults for the player's settings in this game. A value the player changed in the
        /// config always wins; a default can be changed at any time (e.g. once the game has loaded).</summary>
        public IntegrationDefaults Defaults { get; } = new IntegrationDefaults();

        /// <summary>Animation by name: the same cues Astra's own brain sends.</summary>
        public Cues Cues { get; } = new Cues();

        /// <summary>
        /// Astra Link: the tools Astra's AI may call in this game, the events and context it is told, the
        /// triggers and the voice key (<see cref="GameLink"/>). It is live only when Astra started the game
        /// with a link file for this integration (an integration from the signed catalogue, declaring
        /// <c>[integration.link]</c> in its manifest), and only for what the user switched on; otherwise
        /// every call does nothing. It does not follow her picture: hiding her does not close it, and its own
        /// <see cref="GameLink.OnFrame"/> runs while <see cref="OnFrame"/> does not (she is not drawn).
        /// </summary>
        public GameLink Link { get; } = new GameLink();

        /// <summary>
        /// Who she accompanies. Called every frame; return null when there is no player right now (a
        /// menu, a cutscene) and she stays where she is. The default: the nearest object tagged
        /// <c>Player</c>, else the ground under the camera.
        /// </summary>
        public GameIntegration UsePlayer(Func<Camera, PlayerInfo?> locate)
        {
            PlayerLocator = locate;
            return this;
        }

        /// <summary>
        /// The camera she is composited into — the one the player looks through. Called every frame;
        /// return null for "none now" (she is not drawn). The default: <c>Camera.main</c> (the
        /// camera tagged MainCamera), which many games do not tag, or switch away from (a spectator
        /// camera, a vehicle camera).
        /// </summary>
        public GameIntegration UseCamera(Func<Camera> camera)
        {
            CameraLocator = camera;
            return this;
        }

        /// <summary>
        /// Draw her into OTHER cameras of the game too — an in-game video camera, a mirror, a security
        /// monitor: <paramref name="pick"/> is asked for each camera that renders (keep it cheap) and
        /// says whether she belongs in it. She is the main camera's picture reprojected into that
        /// camera's view and tested against ITS depth, so a camera looking roughly where the player
        /// looks shows her right; one pointed far away shows her only where the main picture covers.
        /// (URP; the Built-in pipeline and HDRP draw her into the main camera only, for now.)
        /// </summary>
        public GameIntegration AlsoDrawInto(Func<Camera, bool> pick)
        {
            ExtraCamera = pick;
            return this;
        }

        /// <summary>Where she stands and how she gets there, every frame. The default is the
        /// follower; your brain can call it (<see cref="FrameContext.Default"/>) for the frames it has
        /// nothing better to do.</summary>
        public GameIntegration UseBrain(IBrain brain)
        {
            Brain = brain;
            return this;
        }

        /// <summary>
        /// The way across this game's level (<see cref="IPathHint"/>): the follower then walks round walls
        /// and through doors instead of straight at you, and gives up sooner (in her puff) where there is no
        /// way. A game with Unity's baked navigation mesh: <c>UsePathHint(PathHints.NavMesh)</c>. None by
        /// default: she walks straight, as she always has. Your brain reads it as
        /// <see cref="FrameContext.Paths"/>.
        /// </summary>
        public GameIntegration UsePathHint(IPathHint hint)
        {
            PathHint = hint;
            return this;
        }

        /// <summary>
        /// The closed doors of this game's level (<see cref="IDoorHint"/>): the follower then walks up to a closed
        /// door on her way, stands, the game opens it, and she goes through once it is open; one she may not open is
        /// a wall to her. A path map passes through a closed door as through an open one, so without this she walks
        /// through closed doors. None by default. A brain that walks her along a path itself keeps a
        /// <see cref="DoorWay"/>, which reads it as <see cref="FrameContext.Doors"/>.
        /// </summary>
        public GameIntegration UseDoors(IDoorHint doors)
        {
            DoorHint = doors;
            return this;
        }

        /// <summary>The light that is this game's sun (the default: the scene's sun, else its
        /// brightest directional light). Return null for "no sun right now" (night, indoors).</summary>
        public GameIntegration UseSun(Func<Light> sun)
        {
            Sun = sun;
            return this;
        }

        /// <summary>
        /// This game's ambient: the light that reaches her from all around, given as a Trilight. The sky's
        /// colour lights what faces up, the equator's what faces sideways, the ground's what faces down. Use it
        /// for a game that darkens its world by its own means (its shaders read sky colours of its own) while
        /// its scene's ambient stays as bright at night as by day: read from the scene, she glows in its dark.
        /// Called once per light message. Return null for "the scene's own now" (a menu, a level without the
        /// game's sky). Unset, her ambient is the scene's, read exactly as before. The colours are LINEAR, as
        /// the light reaches her (<c>Color.linear</c> of a colour read in gamma), scaled as the game lights its
        /// own characters. A throw, or a colour that is not finite, switches the integration off, as any of its
        /// callbacks.
        /// </summary>
        public GameIntegration UseAmbient(Func<AmbientLight?> ambient)
        {
            Ambient = ambient;
            return this;
        }

        /// <summary>
        /// This game's taste for her light: the band the engine holds it in — how dim she gets where
        /// the game's light says darkness (<paramref name="floor"/>, the engine's default 0.20) and
        /// the brightest she approaches (<paramref name="ceiling"/>, default 1.40), as multiples of
        /// her albedo (bounded to 0.01..0.40 and 0.8..2.0; an engine from before 0.01 holds the floor at
        /// 0.05 itself). Set it only where a look at the game asks: a game whose dark is darker than
        /// most wants a lower floor. Below 0.05 the integration answers for its light being honest:
        /// wherever the game lights her and the light this foundation reads says otherwise, she goes black.
        /// </summary>
        public GameIntegration UseLook(float floor, float ceiling = 1.40f)
        {
            LookFloor = floor;
            LookCeiling = ceiling;
            LookSlope = null;
            return this;
        }

        /// <summary>
        /// <see cref="UseLook(float, float)"/> with a straight line instead of the engine's curve:
        /// between <paramref name="floor"/> and <paramref name="ceiling"/> her level is
        /// <c>floor + slope · Y</c>, Y the luminance of the world's light where she stands. The curve
        /// keeps a dark world's light near the floor bright on purpose (about six times dimmer at
        /// night than by day where the world drops 25-fold); the line dims her as far as the game's
        /// light drops, down to the floor — for a game whose nights are its own darkness. Pick the
        /// slope so the day lands where the curve put it (Y 2.24 at 0.42 gives 0.99). An engine from
        /// before <c>look.slope</c> is not sent it and keeps its curve (0.05..2.0).
        /// </summary>
        public GameIntegration UseLook(float floor, float ceiling, float slope)
        {
            LookFloor = floor;
            LookCeiling = ceiling;
            LookSlope = slope;
            return this;
        }

        /// <summary>
        /// Lights of this game that must not light her: true for a light she should not get. A game's
        /// light that is not a lamp in its world (Lethal Company's night vision, a dim light the game keeps
        /// on its player inside a building so the walls are faintly seen) lit her brighter than the walls
        /// it is meant for. Asked of each point and spot light near her, every light message; a throw
        /// switches the integration off, as any of its callbacks.
        /// </summary>
        public GameIntegration IgnoreLights(Func<Light, bool> ignore)
        {
            LightsIgnored = ignore;
            return this;
        }

        /// <summary>Called every frame before the brain: set raw facts in <see cref="FrameContext.Params"/>,
        /// send cues. Several handlers run in the order they were added. Only while she is drawn (the
        /// engine connected, a camera, not hidden): what Astra Link says goes in <see cref="GameLink.OnFrame"/>.</summary>
        public GameIntegration OnFrame(Action<FrameContext> handler)
        {
            FrameHandlers.Add(handler);
            return this;
        }

        /// <summary>
        /// Declare a raw parameter this integration sends in <see cref="FrameContext.Params"/>: its name
        /// and type. The foundation says the list to Astra when the game connects (<c>hello.params</c>),
        /// and Astra keeps it for this integration, so the player sees what the game sends before ever
        /// starting it, and can make her react to it. Declare every parameter you send, once, where you
        /// register. <c>speed</c> and <c>airborne</c> are the foundation's own, declared for you.
        /// </summary>
        /// <remarks>Declared after Astra was told this game's parameters (its first connection), it is
        /// said only at the next connection, and Astra keeps the shorter list until then: the foundation
        /// warns in the log.</remarks>
        /// <exception cref="ArgumentException">The name is not a parameter name (a letter or <c>_</c>,
        /// then letters, digits or <c>_</c>, at most 32 characters), is one of the foundation's own, was
        /// declared with the other type, or would be past 64 in all (62 beside the foundation's
        /// two).</exception>
        public GameIntegration DeclareParam(string name, ParamType type)
        {
            if (Declared.Declare(name, type) == DeclareOutcome.AddedAfterHello)
                AstraSdk.Warn?.Invoke($"integration '{Id}' declared the parameter '{name}' after Astra was told this game's parameters: "
                    + "Astra hears of it only when it next connects, and keeps the shorter list until then. Declare every parameter where you register.");
            return this;
        }
    }

    /// <summary>A game's ambient as Unity's Trilight gives it (<see cref="GameIntegration.UseAmbient"/>):
    /// linear colours from above, from around and from below her.</summary>
    public struct AmbientLight
    {
        /// <summary>From above: what lights a surface facing up.</summary>
        public Color Sky;
        /// <summary>From around: what lights a surface facing sideways.</summary>
        public Color Equator;
        /// <summary>From below: what lights a surface facing down.</summary>
        public Color Ground;

        public AmbientLight(Color sky, Color equator, Color ground)
        {
            Sky = sky;
            Equator = equator;
            Ground = ground;
        }
    }

    /// <summary>The player she accompanies, as an integration (or the default) sees them this frame.</summary>
    public struct PlayerInfo
    {
        /// <summary>The player's FEET: the ground point under them (the point she keeps near).</summary>
        public Vector3 Feet;
        /// <summary>Which way the player faces or moves, horizontal (zero = use the camera's).</summary>
        public Vector3 Forward;
        /// <summary>The player's root object: its colliders never count as ground or walls for her.
        /// Optional.</summary>
        public GameObject Root;
        /// <summary>Is the player on the ground (false while jumping, climbing, flying)?</summary>
        public bool Grounded;
        /// <summary>
        /// The player's STANDING height in game units (feet to the top of the head). Report 0 when
        /// the player is not standing (crouching, prone, mid-jump, climbing) or you do not know it:
        /// the foundation sizes her to it (<see cref="IntegrationDefaults.MatchPlayerHeight"/>) and
        /// keeps her size while it is 0. It also takes up a new height only once it has held for a
        /// second, so the height of a pose cannot resize her — but do not count on that.
        /// </summary>
        public float Height;
    }

    /// <summary>Where she is: what a brain reads and writes. Positions are the game's world.</summary>
    public sealed class Her
    {
        /// <summary>Her FEET (or the point <see cref="Anchor"/> names).</summary>
        public Vector3 Position;
        /// <summary>Her facing, horizontal for an upright stance.</summary>
        public Vector3 Facing = Vector3.forward;
        /// <summary>Optional: tilt her (a seat in a vehicle). Null keeps her upright.</summary>
        public Vector3? Up;
        /// <summary>Optional: which of her points <see cref="Position"/> names — a VRM humanoid bone
        /// (<c>"hips"</c>) or <c>"feet"</c> (null = feet).</summary>
        public string Anchor;
        /// <summary>Off the ground (a jump or a fall): a raw fact her animation set reads.</summary>
        public bool Airborne;
        /// <summary>Has she been placed in the world yet? Until then nothing is drawn.</summary>
        public bool Placed;
        /// <summary>
        /// Optional: what she stands on that moves — a ship, a lift, a cart (null = the world). Set it while
        /// she is on it. Her motion is then measured against it: her <c>speed</c> is her walk on its floor,
        /// not its flight, and her hair and clothes feel only her own steps, not its landing (an engine
        /// that names <c>carrier</c>). The brain still moves her with it
        /// (<see cref="FrameContext.Carried"/> says how far): the foundation only measures.
        /// <para>Taking one, leaving it or switching to another is a cut (<see cref="Cut"/>) by itself.</para>
        /// </summary>
        public Transform Carrier;

        internal bool cut;

        // Her own moves (on a carrier, on it) of the last two frames: what Gait.Moving takes her stride from.
        // The driver measures them after every brain's frame (Astra.Bridge.StrideLog).
        internal Astra.Bridge.StrideLog stride;

        /// <summary>Her next placement is no motion: she was put somewhere at once (a puff, a seat out of
        /// sight). Her hair and clothes keep their shape instead of swinging from the jump. The stock
        /// follower's teleport and <see cref="Footing.Put"/> say it themselves; a jump of over 3 m in a
        /// frame, a carrier taken or left and frames she was not drawn count as one too.</summary>
        public void Cut() => cut = true;
    }

    /// <summary>A brain: decides, every frame, where she stands (<see cref="FrameContext.Her"/>).</summary>
    public interface IBrain
    {
        void Step(FrameContext frame);
    }

    /// <summary>
    /// One frame of the game, as an integration sees it: the camera, the player, her, the raw facts
    /// for her animation set, and the game's physics queries the foundation makes safe to use
    /// (her player's own colliders and triggers are never hit, and the same calls work in a Mono
    /// and an IL2CPP game).
    /// </summary>
    public sealed class FrameContext
    {
        internal FrameContext(Her her, ParamSet extra, Cues cues)
        {
            Her = her;
            Params = extra;
            Cues = cues;
        }

        public float DeltaTime { get; internal set; }
        public Camera Camera { get; internal set; }
        /// <summary>The player this frame (null: none — a menu, a loading screen).</summary>
        public PlayerInfo? Player { get; internal set; }
        /// <summary>Where she is; a brain writes it.</summary>
        public Her Her { get; }
        /// <summary>How far her <see cref="Her.Carrier"/> moved the point she stood on since the last frame
        /// (its turn included): what a brain moves her by to keep her on it, and what
        /// <see cref="Footing.Step"/> takes as <c>carried</c>. Zero with no carrier, and the frame one is
        /// taken, left or switched.</summary>
        public Vector3 Carried { get; internal set; }
        /// <summary>Her animation set's parameters beyond the two the foundation measures itself
        /// (<c>speed</c> from her motion, <c>airborne</c> from <see cref="Her.Airborne"/>): RAW FACTS
        /// only — <c>climbing = true</c>, never <c>animation = "climb"</c>. Cleared every frame.</summary>
        public ParamSet Params { get; }
        public Cues Cues { get; }
        /// <summary>The stock follower, for a brain that delegates the ordinary frames to it.</summary>
        public IBrain Default { get; internal set; }
        /// <summary>The way across the level the integration registered (<see cref="GameIntegration.UsePathHint"/>),
        /// null when none: for a brain that walks her itself.</summary>
        public IPathHint Paths { get; internal set; }
        /// <summary>The level's doors the integration registered (<see cref="GameIntegration.UseDoors"/>), null when
        /// none: read by <see cref="DoorWay"/>.</summary>
        public IDoorHint Doors { get; internal set; }
        /// <summary>The monster that alarms her (<see cref="GameIntegration.UseMonsters"/>), null when none. A brain
        /// then puts aside what she was doing, lets <see cref="Wary"/> and the follower keep her by the player, and
        /// goes on with it once this is null again.</summary>
        public MonsterAlarm? Alarm { get; internal set; }

        bool waryStands;

        /// <summary>
        /// One frame of hers while a monster alarms her (<see cref="Alarm"/>), for a brain: true when she stands this
        /// frame, turned to it: by the player, or where she is when it stands between them. False when nothing alarms
        /// her, or she has to come to the player first: walk her as on any other frame (<see cref="Default"/>).
        /// </summary>
        public bool Wary()
        {
            if (!(Alarm is MonsterAlarm a) || !(Player is PlayerInfo you) || !Her.Placed) return waryStands = false;
            var to = you.Feet - Her.Position;
            float apart = new Vector3(to.x, 0, to.z).magnitude;
            bool beside = Mathf.Abs(to.y) < 1.5f && Astra.Bridge.AlarmLaw.Beside(apart, waryStands, Follow.KeepDistance, Follow.FollowStart)
                && (apart < 0.01f || !Raycast(Her.Position + Vector3.up * 1.2f, to / to.magnitude, to.magnitude, out _));
            waryStands = beside || a.InTheWay && apart < Follow.TeleportDistance;
            if (waryStands) Halt(a.At);
            return waryStands;
        }
        /// <summary>The layers she walks on and bumps into.</summary>
        public int GroundMask { get; internal set; }
        /// <summary>The effective settings (the player's, else the integration's defaults).</summary>
        public FollowSettings Follow { get; internal set; }

        internal HashSet<int> Ignore;

        /// <summary>The way the player went, for the stock follower when <see cref="Paths"/> is null.</summary>
        internal IPathHint Trail;
        /// <summary>Her size beside her authored one.</summary>
        internal float Scale = 1;
        /// <summary>...without the part of it the player set: a metre in this game's units.</summary>
        internal float Unit = 1;
        /// <summary>Her own metre for her paces, units: her size in this game, the part of it the player set
        /// by <see cref="GaitLaw.PaceAt"/>.</summary>
        internal float OwnPace = 1;
        /// <summary>What that makes of her distances (<see cref="Astra.Bridge.RoomLaw"/>); they are in
        /// <see cref="Follow"/> already.</summary>
        internal float Wider = 1;
        /// <summary>
        /// How tall she stands in this game's units NOW, feet to the top of the head: what you size a hold,
        /// a seat or a hint by her body with, never a constant. The size you gave her
        /// (<see cref="IntegrationDefaults.Scale"/>, <see cref="IntegrationDefaults.MatchPlayerHeight"/>)
        /// times the one the player set in Astra, so it can change while they play. Reckoned for the
        /// built-in character: another one the player wears may be a little taller or shorter.
        /// </summary>
        public float HerHeight { get; internal set; }
        /// <summary>The player may be somewhere new (<see cref="Astra.Bridge.ArriveLaw.Arrival.NewIfFar"/>), until the
        /// stock follower has seen whether she is far from them.</summary>
        internal bool Newcomer;
        /// <summary>The engine knows her rests (<see cref="Astra.Bridge.RestLaw.Cap"/>).</summary>
        internal bool CanRest;
        /// <summary>...and to wave at a player who is back (<see cref="Astra.Bridge.RestLaw.Back"/>).</summary>
        internal bool CanWave;
        /// <summary>The engine's last word on where her stream takes shape (<see cref="Astra.Bridge.GatherLaw"/>).</summary>
        internal Astra.Bridge.GatherAsk Gather;

        /// <summary>The nearest hit along a ray (her player's colliders and triggers skipped).</summary>
        public bool Raycast(Vector3 origin, Vector3 direction, float distance, out RaycastHit hit) =>
            Astra.Unity.Compat.Raycast(origin, direction, distance, GroundMask, Ignore, out hit);

        /// <summary>The nearest hit of a capsule swept along a direction (the same skips).</summary>
        public bool CapsuleCast(Vector3 p1, Vector3 p2, float radius, Vector3 direction, float distance, out RaycastHit hit) =>
            Astra.Unity.Compat.CapsuleCast(p1, p2, radius, direction, distance, GroundMask, Ignore, out hit);

        /// <summary>The nearest body the physics moves (a rigidbody that is not kinematic) a capsule swept along a
        /// direction meets (the same skips); walls and floors are not looked at.</summary>
        internal bool CapsuleCastMoving(Vector3 p1, Vector3 p2, float radius, Vector3 direction, float distance, out RaycastHit hit) =>
            Astra.Unity.Compat.CapsuleCastMoving(p1, p2, radius, direction, distance, GroundMask, Ignore, out hit);

        /// <summary>Walkable ground below a point (a surface facing up, within <paramref name="reach"/>).</summary>
        public bool GroundBelow(Vector3 point, float reach, out RaycastHit hit) =>
            Raycast(point, Vector3.down, reach, out hit) && hit.normal.y > 0.5f;

        /// <summary>
        /// The ground a FOOT stands on at <paramref name="point"/>, within <paramref name="reach"/> below it:
        /// walkable ground (facing up) under the foot's centre — unless there it is a hole deeper than
        /// <paramref name="stepUp"/> below the ground around it, or none: then the highest walkable face
        /// under a disc of <paramref name="radius"/>. Unlike <see cref="GroundBelow"/>'s one thin ray, a crack
        /// narrower than the disc is no hole (PEAK's basalt columns); beside a kerb lower than a
        /// step she still stands on the ground under her. The hit's point and normal are the face's own.
        /// <paramref name="skipMovingBodies"/>: a body the physics moves (a rigidbody that is not kinematic:
        /// a crate, a ragdoll) is no ground — off by default (a ship's deck, a cart are such bodies).
        /// <see cref="Footing"/> keeps her on it.
        /// </summary>
        public bool SupportBelow(Vector3 point, float reach, float radius, out RaycastHit hit,
            bool skipMovingBodies = false, float stepUp = FootingLaw.StepUp) =>
            Astra.Unity.Compat.Support(point, radius, reach, GroundMask, Ignore, 0.5f, stepUp, skipMovingBodies, out hit);

        /// <summary>
        /// A spot about <paramref name="distance"/> from <paramref name="feet"/> where she can stand:
        /// walkable ground within a metre of the feet's height, nothing solid between it and the
        /// player's chest. Tried in front at a side first (where a first-person player sees her and a
        /// third-person camera does not look through her), then the sides, then straight ahead, then
        /// behind. Of those not behind, one level with the player's feet before one that is not (a sofa,
        /// a table: she would appear standing on it). False when there is none (a pinnacle, a narrow
        /// ledge) — never "the player's own feet". When the player has made her bigger and there is none that far
        /// off, one nearer, as far as she would stand at 100 %.
        /// </summary>
        public bool TrySpotNear(Vector3 feet, Vector3 forward, float distance, out Vector3 spot) =>
            SpotAt(feet, forward, distance, out spot) || (Wider > 1 && SpotAt(feet, forward, distance / Wider, out spot));

        /// <summary>One distance of <see cref="TrySpotNear"/>; <paramref name="behind"/>: only behind the player.</summary>
        internal bool SpotAt(Vector3 feet, Vector3 forward, float distance, out Vector3 spot, bool behind = false)
        {
            forward.y = 0;
            forward = forward.sqrMagnitude > 1e-6f ? forward.normalized : Vector3.forward;
            var chest = feet + Vector3.up * 1.2f;
            Vector3? uneven = null;
            foreach (float angle in SpotAngles)
            {
                if (behind && Mathf.Abs(angle) >= SpotBehind) continue;
                if (uneven.HasValue && !behind && Mathf.Abs(angle) < SpotBehind) break;
                var dir = Quaternion.AngleAxis(angle, Vector3.up) * -forward;
                var near = feet + dir * distance;
                if (Raycast(chest, dir, distance, out _)) continue;
                if (GroundBelow(near + Vector3.up * 1.5f, 3f, out var hit) && Mathf.Abs(hit.point.y - feet.y) < 1f)
                {
                    spot = hit.point;
                    if (Mathf.Abs(hit.point.y - feet.y) <= SpotLevel) return true;
                    uneven ??= hit.point;
                }
            }
            spot = uneven ?? feet;
            return uneven.HasValue;
        }

        /// <summary>A spot <paramref name="distance"/> from <paramref name="feet"/> on the side <paramref name="toward"/>
        /// points to, or a little round from it, where she can stand by <see cref="TrySpotNear"/>'s rules: the best by
        /// <see cref="Astra.Bridge.GatherLaw.Cost"/>. False when there is none on that side.</summary>
        internal bool TrySpotToward(Vector3 feet, Vector3 toward, float distance, out Vector3 spot)
        {
            var chest = feet + Vector3.up * 1.2f;
            spot = feet;
            float best = float.MaxValue;
            foreach (float angle in Astra.Bridge.GatherLaw.Sides)
            {
                if (Astra.Bridge.GatherLaw.Cost(angle, true, true) >= best) break; // no better one farther round
                var dir = Quaternion.AngleAxis(angle, Vector3.up) * toward;
                if (Raycast(chest, dir, distance + BodyRadius, out _)) continue;
                if (!GroundBelow(feet + dir * distance + Vector3.up * 1.5f, 3f, out var hit)) continue;
                float off = Mathf.Abs(hit.point.y - feet.y);
                if (off >= 1f) continue;
                float cost = Astra.Bridge.GatherLaw.Cost(angle, FirmAround(hit.point, dir), off <= SpotLevel);
                if (cost >= best) continue;
                best = cost;
                spot = hit.point;
            }
            return best < float.MaxValue;
        }

        /// <summary>Ground on all four sides of a spot, a step from it, no more than she steps up or down.</summary>
        bool FirmAround(Vector3 at, Vector3 dir)
        {
            var across = new Vector3(dir.z, 0, -dir.x);
            for (int i = 0; i < 4; i++)
            {
                var side = (i < 2 ? dir : across) * ((i & 1) == 0 ? EdgeRoom : -EdgeRoom);
                if (!GroundBelow(at + side + Vector3.up * EdgeStep, 2 * EdgeStep, out _)) return false;
            }
            return true;
        }

        // Her body's half width: the wall behind her spot is at least this far. A step from a spot, and how much lower or
        // higher the ground may be there (a slope of 50 degrees), for it to be no edge.
        const float BodyRadius = 0.25f, EdgeRoom = 0.5f, EdgeStep = 0.6f;

        // A spot this near the height of the player's feet is level with them; nearer to straight behind the
        // player than this many degrees is behind.
        const float SpotLevel = 0.3f, SpotBehind = 80f;

        // Degrees from straight BEHIND the player (180 = straight ahead). Behind came first
        // once: in PEAK (first person) she kept appearing in the player's back.
        static readonly float[] SpotAngles = { 140, -140, 110, -110, 80, -80, 180, 40, -40, 0 };

        /// <summary>
        /// Keep her where she stands for this frame, but obey gravity: on the ground she stays on it,
        /// with nothing under her she falls (and is <see cref="Her.Airborne"/>). Turns her toward
        /// <paramref name="lookAt"/> once it is over 20° off, all the way round. For a brain that wants her to
        /// WAIT (the player is climbing, in a cutscene…) without the follower walking her off, or to stand
        /// on a spot exactly (at a thing she takes, at a handle). Walking, she stops dead: to stop as a
        /// person does, <see cref="Halt"/>.
        /// </summary>
        public void Hold(Vector3 lookAt) => HoldImpl?.Invoke(this, lookAt);

        /// <summary>
        /// As <see cref="Hold"/>, but first she comes to a halt in the stride she is in
        /// (<see cref="Gait.Moving"/>), as a person stops: her gait's brake, about 0.4 units in half a second
        /// from a walk, 1.4 in 0.8 s from a jog at 3 — along the game's colliders, never off the ground she stands on (a stair's edge, a drop), and
        /// short of the player's personal space (<see cref="FollowSettings.KeepDistance"/>): halted at its edge still walking,
        /// she brakes harder, within a stride, up to 0.4 units into it, never stopped dead at it. Then she holds. For a
        /// brain that walked her up to the player or a spot, an order to wait, a walk handed over to a wait:
        /// Hold there stopped her dead from 3 units/s (R.E.P.O.). Standing, it is Hold.
        /// </summary>
        public void Halt(Vector3 lookAt) => HaltImpl?.Invoke(this, lookAt);

        internal Action<FrameContext, Vector3> HoldImpl, HaltImpl;
    }

    /// <summary>The follow settings in effect this frame. When the player has made her bigger in Astra (over 100 %),
    /// <see cref="KeepDistance"/>, <see cref="FollowStart"/> and <see cref="RoamRadius"/> are that much farther than
    /// what was set.</summary>
    public struct FollowSettings
    {
        public float KeepDistance;
        public float FollowStart;
        public float TeleportDistance;
        public float MaxSpeed;
        /// <summary>How far from the player she wanders on her own while the player stands still
        /// (0 = she stays where she stopped).</summary>
        public float RoamRadius;
    }

    /// <summary>Defaults an integration sets for its game (null = the foundation's own default).</summary>
    public sealed class IntegrationDefaults
    {
        /// <summary>Her size in this world (1 = her own height in metres).</summary>
        public float? Scale;
        /// <summary>Size her so she is this fraction of the player's height (<see cref="PlayerInfo.Height"/>),
        /// when the player's height is known; wins over <see cref="Scale"/>.</summary>
        public float? MatchPlayerHeight;
        public float? KeepDistance;
        public float? FollowStart;
        public float? TeleportDistance;
        public float? MaxSpeed;
        /// <summary>See <see cref="FollowSettings.RoamRadius"/>.</summary>
        public float? RoamRadius;
        /// <summary>Comma-separated layer names she walks on and bumps into.</summary>
        public string GroundLayers;
        /// <summary>The same as a layer MASK, for a game that keeps its own (wins over
        /// <see cref="GroundLayers"/>; the player's GroundLayers in the config wins over both).</summary>
        public int? GroundMask;
        public float? DepthBias;
        public float? DepthSoftness;
        /// <summary>Whether her light follows what the game's image effects do to its picture, where she is
        /// drawn after them ([Picture] MatchEffects).</summary>
        public bool? MatchEffects;
        /// <summary>A 2D game: she is one of its sprites and goes the way the player went ([Picture] Flat).
        /// Unset, it is seen from the player the foundation finds.</summary>
        public bool? Flat;
        /// <summary>How far the light about her in the picture moves hers, 0..1 ([Picture] MatchLight).</summary>
        public float? MatchLight;
    }

    /// <summary>Animation by name, sent with the next frame.</summary>
    public sealed class Cues
    {
        internal readonly List<string> Pending = new List<string>();

        /// <summary>Enter a state of her animation set by name and hold it until the graph leaves it.</summary>
        public void Play(string state, string expectedSet = null) => Add(Messages.Play(state, expectedSet));

        /// <summary>Raise a token into her graph (the current state's edge for it, or nothing).</summary>
        public void Trigger(string name, string expectedSet = null) => Add(Messages.Trigger(name, expectedSet));

        /// <summary>Hand her back to her graph's default state.</summary>
        public void Resume() => Add(Messages.Resume());

        void Add(string json)
        {
            if (json != null && Pending.Count < 32) Pending.Add(json);
        }
    }
}
