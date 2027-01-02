// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Astra.Bridge;
using Astra.Sdk;
using BepInEx.Logging;
using UnityEngine;

namespace Astra.Unity
{
    /// <summary>
    /// The foundation's one MonoBehaviour. It owns the link to Astra, the frame ring and the
    /// systems, and runs them at the points of Unity's frame that every Unity game has:
    /// <list type="number">
    /// <item><c>LateUpdate</c> (the game has moved the player by now): the FRAME. The player is
    /// located, the integration's frame handlers set raw facts, and the brain places her. Each comes
    /// from the game's integration (<see cref="AstraSdk"/>) when it has one, else from the
    /// foundation's default;</item>
    /// <item>a camera BEGINS rendering: her light, the cues, her placement, then the camera. The
    /// <c>cam</c> goes LAST because it commits the frame and the engine starts drawing at once;</item>
    /// <item>inside or after that camera (post-processing included): her picture is composited.</item>
    /// </list>
    /// Every callback is fenced. A fault in an INTEGRATION's code drops the integration (the
    /// foundation's defaults take over); a fault in an OPTIONAL part of the foundation (her light, her
    /// shadow, a default locator, a diagnostic: a <see cref="Feature"/>) switches that part off; a
    /// fault in its essential chain stands it down. Either way it is logged, and the game goes on.
    /// </summary>
    public sealed partial class Driver : MonoBehaviour
    {
#if IL2CPP
        public Driver(IntPtr ptr) : base(ptr) { }
#endif
        /// <summary>Her height at scale 1, in metres: what <see cref="IntegrationDefaults.MatchPlayerHeight"/>
        /// sizes against. Nominal (the built-in character); the engine will report the real one.</summary>
        const float HerHeight = 1.55f;

        static ManualLogSource log;
        static Settings settings;

        BridgeLink link;
        FrameRing ring;
        int ringSession;
        Compositor compositor;
        ShadowCaster shadow;
        readonly CameraFeed shots = new CameraFeed();
        readonly LightFeed light = new LightFeed();
        readonly ParamSet parameters = new ParamSet();
        readonly HashSet<int> ignore = new HashSet<int>();
        GameObject ignoredRoot;
        float nextIgnoreRefresh;

        // Field initialisers, never a constructor: an IL2CPP game creates this component through its
        // IntPtr constructor, which would skip a parameterless one.
        readonly FrameContext frame = new FrameContext(new Her(), new ParamSet(), new Cues());
        readonly FollowBrain follow = new FollowBrain();
        readonly WallWatch walls = new WallWatch();
        readonly FlatFollower flatFollow = new FlatFollower(); // Driver.Flat.cs
        readonly TrailHint trail = new TrailHint();
        readonly DefaultPlayer defaultPlayer = new DefaultPlayer();
        readonly DefaultCamera defaultCamera = new DefaultCamera();
        GameIntegration integration;
        GameIntegration dropped; // an integration that faulted: not taken up again until it re-registers
        /// <summary>The declarations of the integration in charge, for the link's thread to read at each
        /// hello (<see cref="TellLink"/>).</summary>
        volatile ParamDeclarations declared;
        Vector3 lastPosition, velocity;
        // Her carrier (Her.Carrier) as it stood when her motion was last measured: its id (0 = none) and
        // pose; its origin then, for the avatar message (null = none); a cut owed to the engine, and the
        // frame her placement last went.
        int carrierId;
        Vector3 carrierPos;
        Quaternion carrierTurn = Quaternion.identity;
        Vector3? carrierAt;
        bool cutOwed;
        int placedFrame = -10;
        Vector3 goodPosition, goodFacing = Vector3.forward;
        float scale = 1;
        /// <summary>What <see cref="scale"/> is made of: the size this game gives her (<see cref="Size"/>),
        /// and the player's own beside it (<see cref="BridgeLink.HerSize"/>), eased.</summary>
        float gameScale = 1, playersSize = 1;
        readonly HurryLaw hurry = new HurryLaw();
        /// <summary>The player's head, where the camera is not their eyes.</summary>
        readonly EyesLaw eyes = new EyesLaw();
        // Her size from the player's height (MatchPlayerHeight): the size in force, a new one waiting
        // to prove itself steady, and since when.
        float matched = -1, pending, pendingSince;
        /// <summary>A 2D game: the most height its camera has shown where the player is.</summary>
        float view;
        float lastSent; // when the last message went to the engine (unscaled time)
        Camera depthHeld; // the main camera whose URP depth texture is held for her (DepthRequests)
        static readonly string KeepAlive = Messages.Param(new ParamSet()); // an empty set: changes nothing

        Camera main;
        string lastPick; // the bare foundation's own camera+player choice, logged only when it changes
        bool playerDefaulted; // this frame's player came from DefaultPlayer, not an integration's own locator
        KeyCode toggle = KeyCode.None;
        int mask = Physics.DefaultRaycastLayers;
        string maskLayers;
        bool faulted, visible = true;
        bool wasLive;      // the link and the ring were up last frame
        bool wasShown;     // she was drawn into the game last frame (live, not hidden, on)
        bool wasVisible = true; // the toggle key's state last frame
        readonly HashSet<string> logged = new HashSet<string>();

        // The OPTIONAL parts: each is switched off by its first failure, says so once and never stops
        // her (only the essential chain may: the shader, the camera hook, the picture, the composite,
        // the link and the ring). Each body is a [NoInlining] method of its own, so a type or member
        // the game's build stripped fails as THAT method compiles — inside its Feature's catch. The
        // default camera and player locators carry their own (DefaultCamera.Pick, DefaultPlayer.Pick).
        /// <summary>The "her:" diagnostic line (<see cref="WhereLine.Check"/>).</summary>
        readonly Feature sayingWhere = new Feature("the 'her:' log line");
        /// <summary>That line's own state.</summary>
        readonly WhereLine whereLine = new WhereLine();
        /// <summary>Asking URP for a camera's depth texture, held only while she is drawn into it.</summary>
        readonly DepthRequests depth = new DepthRequests(m => log.LogInfo(m), m => log.LogWarning(m));
        /// <summary>Where a feature's one warning goes.</summary>
        readonly Action<string> warn = m => log.LogWarning(m);

        Her her => frame.Her;
        /// <summary>The game's render pipeline and the events hooked in it (settled at Start).</summary>
        readonly Hooks hooks = new Hooks();
        bool srp => hooks.Srp;
        bool hdrp => hooks.Hdrp;

        /// <summary>Called by the plugin entry before the component is added.</summary>
        internal static void Configure(ManualLogSource source, Settings s)
        {
            log = source;
            settings = s;
            AstraSdk.Warn = m => source.LogWarning(m);
        }

        /// <summary>Show or hide her (the hotkey). Hidden, the game keeps her (<see cref="LinkLife"/>),
        /// so showing her again brings her back at once.</summary>
        public bool Visible
        {
            get => visible;
            set => visible = value;
        }

        void Start()
        {
            Fenced("start", () =>
            {
                // Constant for the component's life: assigned once (M5), not a new delegate every
                // RunFrame.
                frame.HoldImpl = follow.Hold;
                frame.HaltImpl = follow.Halt;
                follow.Note = m => log.LogInfo("follow: " + m);
                string profile = ProfileDir(), library = profile == null ? null : System.IO.Path.Combine(profile, "BepInEx", "plugins", "Astra");
                if (library != null && SharedWalk.IsIn(library))
                {
                    // (switched off it is not loaded either)
                    bool on = settings.WalksShared();
                    if (on && SharedWalk.Load(library, m => log.LogWarning(m))) follow.Shared = new SharedWalk();
                    if (!on || follow.Shared != null) log.LogInfo("the walk every game shares is here" + (on ? ": she walks by it" : ", switched off"));
                }
                if (!string.IsNullOrEmpty(settings.Toggle.Value))
                {
                    try { toggle = (KeyCode)Enum.Parse(typeof(KeyCode), settings.Toggle.Value.Trim(), true); }
                    catch (ArgumentException) { log.LogWarning($"Toggle: no key named '{settings.Toggle.Value}'"); }
                }
                compositor = Compositor.Create();
                if (compositor == null) log.LogError($"Astra cannot be drawn in this game: {Compositor.Failure}");
                else
                {
                    compositor.Bind(shots, settings, ViewOf, cam => cam == main);
                    compositor.Note = m => log.LogInfo("compositor: " + m);
                    compositor.Grade.Note = m => log.LogInfo(m);
                    compositor.Warn = warn;
                    // Driver.Bones.cs: the items held in her hand follow each main picture taken.
                    compositor.MainTaken = PlaceHeld;
                    Runtime.Bone = TryBone;
                }
                shadow = new ShadowCaster { Note = m => log.LogInfo(m) };
                light.Note = m => log.LogInfo(m);
                card.Note = m => log.LogInfo(m);
                if (!hooks.Attach(settings, compositor, log, OnBeginCamera, OnEndCamera, OnEndContext, OnBuiltInPreCull))
                {
                    // No camera events, no moment to draw her in. Not a stop: without a compositor
                    // UpdateLink never claims her (B1), and the rest of the plugin stays harmless.
                    compositor?.Dispose();
                    compositor = null;
                }
                if (compositor != null)
                {
                    string where = hooks.Compositing(settings.BeforePostProcessing.Value);
                    if (hooks.AdapterRefused) log.LogWarning(where);
                    else log.LogInfo(where);
                }
                log.LogInfo($"{Application.productName} (Unity {Application.unityVersion}, {SystemInfo.graphicsDeviceType}, " +
                            $"{(srp ? Compat.PipelineClass() : "Built-in pipeline")})");
                // The link itself is started lazily, from LateUpdate: never while there is no way to
                // draw her (B1 — "the foundation must never hold her when it cannot draw her").
            });
        }

        void Update()
        {
            if (toggle == KeyCode.None) return;
            try
            {
                if (Input.GetKeyDown(toggle)) visible = !visible;
            }
            catch (Exception)
            {
                // The game uses only the new Input System: no legacy input to read the hotkey from
                // (an InvalidOperationException; under IL2CPP an Il2CppException).
                log.LogWarning("this game has no legacy input: the toggle key is off (use General.Enabled)");
                toggle = KeyCode.None;
            }
        }

        void LateUpdate()
        {
            StepLink(); // Driver.Link.cs: the AI's channel, which goes on whatever happens to her picture
            if (faulted) return;
            Fenced("frame", () =>
            {
                AdoptIntegration();
                UpdateLink();

                if (link != null && link.Session != ringSession) OpenRing();
                bool live = link != null && link.Ready && ring != null;
                // The engine went away: forget her last picture, or it would stay composited — a
                // frozen cut-out at her old place — until it comes back.
                if (wasLive && !live)
                {
                    compositor?.Reset();
                    shadow?.Reset(0);
                    card.Reset();
                }
                wasLive = live;
                Runtime.Connected = live;
                bool shown = live && visible && settings.Enabled.Value;
                // Shown again after a hide (the link was held): only pictures drawn from now on. The
                // newest one in the ring was drawn before the hide (or for a cue while she was hidden),
                // so it would show her for a frame where she stood then.
                if (shown && !wasShown) ForgetPictures();
                wasShown = shown;
                if (compositor != null) compositor.Show = shown && !flat;
                // Shown again by the toggle key: she is placed anew, near the player (the follower's
                // TrySpotNear, appearing in her puff), not where she was hidden. Her brain did not run
                // meanwhile and the player may have gone on: from her old place, she would walk the
                // whole way, or puff out there first to teleport.
                if (visible && !wasVisible) her.Placed = false;
                wasVisible = visible;
                // No player (a menu, a loading screen) means nothing to send — and the engine hands her
                // back to the desktop after 10 s of silence, then the game takes her again: a loop.
                // While the game runs, it keeps her.
                if (link != null && link.Ready && Time.unscaledTime - lastSent > 2f)
                {
                    link.Send(KeepAlive);
                    lastSent = Time.unscaledTime;
                }
                var pick = integration?.CameraLocator;
                bool cameraDefaulted = pick == null;
                main = cameraDefaulted ? defaultCamera.Pick(main, warn) : Guarded("camera", pick, () => defaultCamera.Pick(main, warn));
                // Skip her placement and follow logic while there is no picture to draw her into
                // anyway (M6): the engine disconnected, or the ring is not open yet — or while the
                // player has hidden her: the link is held then (LinkLife), but an integration's
                // OnFrame runs only while she is not hidden, and her brain resumes where it stopped,
                // as it did when a hide still closed the link.
                if (main != null && live && visible)
                {
                    RunFrame(main);
                    // The bare foundation's own camera/player choice, for whichever of the two has
                    // no integration in charge of it: one line when either changes, so a tester's
                    // log shows what "any Unity game" picked with no per-game code at all.
                    string picked = cameraDefaulted ? $"camera {defaultCamera.Description}" : null;
                    if (playerDefaulted)
                        picked = picked == null ? $"player {defaultPlayer.Description}" : picked + $", player {defaultPlayer.Description}";
                    if (picked != null && picked != lastPick)
                    {
                        lastPick = picked;
                        log.LogInfo("picked " + picked + (cameraDefaulted ? defaultCamera.Inventory : ""));
                    }
                    else if (picked == null) lastPick = null;
                }
            });
            // What a Link tool asks before it moves her (AstraSdk.Drawn): drawn into the main camera, placed.
            Runtime.Drawn = !faulted && (flat ? wasShown : compositor != null && compositor.Show) && main != null && her.Placed;
            // The frame's optional parts, outside its fence: each answers for itself (Feature).
            if (faulted) return;
            try { StepHeld(); } // Driver.Bones.cs: no picture of her, no item in her hand
            catch (Exception e) { Once("held", $"the items in her hand could not be hidden: {e.Message}"); }
            StepCapture(wasLive && main != null); // Driver.Capture.cs
            // Her depth test reads the camera's depth texture; URP renders one only for a camera that
            // asks (or whose pipeline asset says so) — without it she is drawn over everything
            // (Compositor.DepthState says so). Held only while she is drawn into the main camera.
            HoldDepth(compositor != null && compositor.Show ? main : null);
            // Where her picture is looked up from: the middle of her body, along her own up, from the
            // point her placement names (her feet, or a bone such as her hips: AnchorHeight).
            if (compositor != null) compositor.Carrier = her.Placed ? Live(her.Carrier) : null;
            if (compositor != null)
                compositor.HerCentre = her.Placed
                    ? her.Position + (her.Up ?? Vector3.up) * (HerHeight * scale * (float)(0.5 - AnchorHeight.Of(her.Anchor)))
                    : (Vector3?)null;
            if (main == null) return;
            if (wasLive && !flat && whereLine.Due) sayingWhere.Run(() => whereLine.Check(main, her, HerHeight * scale, compositor, log, settings.PictureAge.Value), warn);
        }

        /// <summary>
        /// B1: the link's lifetime follows whether she can be drawn at all right now — never held
        /// while she cannot be (<see cref="LinkLife.Holds"/>). Starts it (lazily — never in
        /// <see cref="Start"/>) the first time she could be shown, tells it every frame that the main
        /// thread is alive (<see cref="BridgeLink.MarkWanted"/>), and closes it AT ONCE (not after the
        /// heartbeat's own timeout, which exists for a STALLED main thread, not this one) the moment she
        /// is off in this game (<c>General.Enabled</c>) or cannot be drawn (no compositor at all: an
        /// unsupported Unity line, platform or pipeline). The toggle key only HIDES her: the link stays,
        /// with no camera sent (<see cref="OnBeginCamera"/>), as in a menu.
        /// </summary>
        void UpdateLink()
        {
            bool wanted = LinkLife.Holds(compositor != null, settings.Enabled.Value, visible, link != null);
            if (wanted)
            {
                if (link == null)
                {
                    link = new BridgeLink("astra-unity/" + Application.productName, settings.Port.Value,
                        string.IsNullOrEmpty(settings.Token.Value) ? null : settings.Token.Value);
                    link.Log = m => log.LogInfo(m);
                    link.Warn = m => log.LogWarning(m);
                    link.Warned = CaptureWarned; // Driver.Capture.cs: a refused capture is removed
                    // Her shadow here is the game's own, cast by her caster: the engine need not make
                    // her view from the sun (and makes neither when shadows are off).
                    link.Shadow = settings.Shadows.Value ? "caster" : "none";
                    // Only her rectangle of each picture (flag 128), where this game can copy between
                    // textures on the GPU — a few hundred KB a frame on the main thread, not ~16 MB.
                    link.Crop = Picture.CanTakeCropped;
                    // A ring that holds the margin past the screen's edge too (EdgeLaw).
                    link.WantWidth = settings.EdgeMargin.Value > 0 ? EdgeLaw.Want(EdgeLaw.PlainWidth, settings.EdgeMargin.Value) : 0;
                    link.WantHeight = settings.EdgeMargin.Value > 0 ? EdgeLaw.Want(EdgeLaw.PlainHeight, settings.EdgeMargin.Value) : 0;
                    link.Foundation = AstraSdk.Version;
                    // What it sends, for Astra to show the player, asked at EVERY hello (a reconnect
                    // says the list as it is then): only with an integration (the engine keeps the
                    // list per integration id, and nothing without one).
                    link.Params = () => declared?.ForHello();
                    // Her bones beside every picture (Driver.Bones.cs), asked the same way.
                    link.Bones = BonesForHello;
                    TellLink();
                    ringSession = 0;
                    link.Start();
                }
                link.MarkWanted();
            }
            else if (link != null)
            {
                link.Dispose();
                link = null;
                ringSession = 0;
                ring?.Dispose();
                ring = null;
                if (compositor != null) compositor.Ring = null;
            }
        }

        readonly StillLaw still = new StillLaw();

        /// <summary>One frame: locate the player, let the integration set facts, let the brain place her.</summary>
        void RunFrame(Camera cam)
        {
            var d = integration?.Defaults;
            // Not placed yet: she comes in at the size the player set, and her distances are that size's from the
            // first frame. The engine named it in its hello, before there was anything to show.
            if (!her.Placed)
            {
                playersSize = link?.HerSize ?? 1;
                scale = SizeLaw.Of(gameScale, playersSize);
            }
            bool playerSetLayers = settings.GroundLayers.Value != (string)settings.GroundLayers.DefaultValue;
            if (!playerSetLayers && d?.GroundMask != null)
            {
                mask = d.GroundMask.Value;
                maskLayers = null;
            }
            else
            {
                string layers = Settings.Pick(settings.GroundLayers, d?.GroundLayers);
                if (layers != maskLayers || maskLayers == null)
                {
                    maskLayers = layers ?? "";
                    mask = Mask(layers);
                }
            }
            frame.DeltaTime = Time.deltaTime;
            frame.Camera = cam;
            frame.GroundMask = mask;
            // Made bigger by the player, she keeps farther off (RoomLaw).
            float keep = Settings.Pick(settings.KeepDistance, d?.KeepDistance), start = Settings.Pick(settings.FollowStart, d?.FollowStart);
            float far = Settings.Pick(settings.TeleportDistance, d?.TeleportDistance);
            float wider = RoomLaw.Wider(playersSize, start, far);
            frame.Wider = wider;
            frame.Follow = new FollowSettings
            {
                KeepDistance = keep * wider,
                FollowStart = start * wider,
                TeleportDistance = far,
                MaxSpeed = Settings.Pick(settings.MaxSpeed, d?.MaxSpeed),
                RoamRadius = RoomLaw.Roam(Settings.Pick(settings.RoamRadius, d?.RoamRadius), keep, wider),
            };
            frame.Default = follow;
            if (compositor != null) compositor.Defaults = d;
            frame.Paths = integration?.PathHint;
            frame.Doors = integration?.DoorHint;
            follow.Verbose = settings.FollowLog.Value;
            frame.Ignore = ignore;
            frame.Params.Clear();
            // How far her carrier moved the point she stood on: the same carrier as when her motion was
            // last measured, else nothing (taken, left or switched this frame).
            var rides = Live(her.Carrier);
            frame.Carried = rides != null && her.Placed && rides.GetInstanceID() == carrierId ? Carry(rides, her.Position) - her.Position : Vector3.zero;
            if (!Finite(frame.Carried)) frame.Carried = Vector3.zero;

            // The player the config names wins over the integration's; the default last.
            string configured = settings.PlayerObject.Value;
            bool usesIntegrationPlayer = string.IsNullOrEmpty(configured) && integration?.PlayerLocator != null;
            playerDefaulted = !usesIntegrationPlayer;
            frame.Player = usesIntegrationPlayer
                ? Guarded("player", () => Checked(integration.PlayerLocator(cam)),
                    () => defaultPlayer.Pick(cam, configured, mask, frame.Player, warn))
                : defaultPlayer.Pick(cam, configured, mask, frame.Player, warn);
            IgnorePlayer(frame.Player?.Root);
            StepArrival();
            StepFlat();
            // The way you went, for the follower where the integration gives none.
            if (!flat) trail.Step(frame);
            frame.Trail = trail;
            frame.Scale = scale;
            frame.Unit = gameScale;
            frame.OwnPace = gameScale * GaitLaw.PaceAt(playersSize);
            frame.HerHeight = HerHeight * scale;
            frame.CanRest = link != null && link.Names(RestLaw.Cap);
            frame.CanWave = link != null && link.Names(RestLaw.Back);
            frame.Gather = link?.Gather;

            if (integration != null)
            {
                // By index (M5), never ToArray(): a fresh copy of the list every frame, for however
                // many handlers an integration registered (usually one or two, forever).
                var handlers = integration.FrameHandlers;
                for (int i = 0; i < handlers.Count; i++)
                {
                    var handler = handlers[i];
                    if (!Guarded("frame handler", () => { handler(frame); return true; }, () => false)) break;
                }
            }

            StepMonsters(); // Driver.Monsters.cs

            // Her run at its fastest in this world (her size, the game's MaxSpeed): no gait goes faster.
            // The size the player set changes it by GaitLaw.PaceAt, not by as much as she grows.
            // Made small by the player and left far behind, she hurries a little past it (HurryLaw).
            float ownRun = GaitLaw.TopFor(gameScale * GaitLaw.PaceAt(playersSize), frame.Follow.MaxSpeed);
            if (her.Placed && frame.Player is PlayerInfo p)
                ownRun *= hurry.Step(playersSize, p.Feet.x, p.Feet.z, Across(p.Feet - her.Position), ownRun,
                    frame.Follow.FollowStart, frame.Follow.TeleportDistance, frame.DeltaTime);
            GaitLaw.Top = GaitLaw.TopFor(ownRun / GaitLaw.RunTop, frame.Follow.MaxSpeed);
            var brain = integration?.Brain;
            var stood = her.Position;
            // Astra stands still: so does she, on what carries her, whoever walks her.
            if (still.Step(!flat && wasShown && her.Placed && compositor != null && compositor.HasPicture, compositor?.Pictures ?? 0, Time.unscaledDeltaTime))
                her.Position += frame.Carried;
            else if (brain == null || !Guarded("brain", () => { brain.Step(frame); Checked(her); return true; }, () => false)) (flat ? (IBrain)flatFollow : follow).Step(frame);
            // (what carries her moves her by no step of hers)
            if (settings.FollowLog.Value && !flat) walls.Step(frame, stood + (her.Carrier != null ? frame.Carried : Vector3.zero), follow.Note);
            if (!Finite(her.Position) || !Finite(her.Facing) || (her.Up.HasValue && !Finite(her.Up.Value)))
            {
                // Only reachable from the foundation's own follower now (an integration's NaN is
                // caught above): put her back where she last was whole, and let her be placed anew.
                Once("nan", "her placement came out non-finite; she is placed again");
                her.Position = goodPosition;
                her.Facing = goodFacing;
                her.Up = null;
                her.Placed = false;
            }
            else
            {
                goodPosition = her.Position;
                goodFacing = her.Facing;
            }

            // Not here (another level, no room yet): her last picture goes with her. Every frame of it: one the
            // engine was still drawing when she went comes after, and would stand there until she is back.
            if (!her.Placed) ForgetPictures();

            // Her motion, measured — her OWN: on a carrier, from where it took her (a ship that lands made her
            // run on the spot when it was measured in the world: Lethal Company). A jump of metres
            // in a frame is a teleport, not speed; a carrier taken, left or switched leaves this frame's motion
            // unknown, and her speed holds. Each is a cut for the engine (Her.Cut).
            float dt = Mathf.Max(frame.DeltaTime, 1e-4f);
            var carrier = Live(her.Carrier);
            int id = carrier != null ? carrier.GetInstanceID() : 0;
            bool switched = id != carrierId;
            var moved = her.Position - (carrier != null && !switched ? Carry(carrier, lastPosition) : lastPosition);
            lastPosition = her.Position;
            bool jumped = her.cut || (!switched && moved.magnitude > 3f);
            her.cut = false;
            if (jumped) velocity = Vector3.zero;
            else if (!switched) velocity = Vector3.Lerp(velocity, moved / dt, 1 - Mathf.Exp(-dt * 12));
            if (!Finite(velocity)) velocity = Vector3.zero;
            // ...and her stride, unsmoothed, for a brain that takes her over walking (Gait.Moving): this frame's
            // own move and the frame before's; none across a cut or a carrier taken, left or switched, nor in the
            // air (a brain's leap: PEAK flew her over the ground at up to 8.75 units/s, and she halted from that).
            her.stride.Record(Time.frameCount, Time.realtimeSinceStartup, moved.x, moved.z, dt, jumped || switched, her.Airborne);
            cutOwed |= jumped || switched;
            carrierId = id;
            if (carrier != null)
            {
                carrierPos = carrier.position;
                carrierTurn = carrier.rotation;
            }
            carrierAt = carrier != null && Finite(carrierPos) ? carrierPos : (Vector3?)null;

            gameScale = Size(d, dt);
            // The player's slider: she grows under it while they look, and is simply that size when they do not.
            float set = link?.HerSize ?? 1;
            playersSize = wasShown ? SizeLaw.Toward(playersSize, set, 1.5f, dt) : set;
            scale = SizeLaw.Of(gameScale, playersSize);
        }

        static float Across(Vector3 v) => (float)Math.Sqrt(v.x * v.x + v.z * v.z);

        /// <summary>A carrier that still exists (a destroyed one is none).</summary>
        static Transform Live(Transform t) => t != null ? t : null;

        /// <summary>Where <paramref name="carrier"/>, moved and turned since her motion was last measured,
        /// has taken the point <paramref name="p"/> that stood on it then.</summary>
        Vector3 Carry(Transform carrier, Vector3 p) =>
            carrier.position + carrier.rotation * Quaternion.Inverse(carrierTurn) * (p - carrierPos);

        /// <summary>
        /// The size this game gives her: the player's own Scale wins; else the integration's "this tall next to the
        /// player" (<see cref="IntegrationDefaults.MatchPlayerHeight"/>); else its fixed Scale; else 1.
        /// A player's height is their STANDING height, but a game may report the height of the pose
        /// of the moment (PEAK's head height drops in a crouch): so a new height is taken up only
        /// once it has held for a second, an unknown one (0) keeps the size she has, and she grows or
        /// shrinks smoothly — a crouch, a jump or one odd frame never resizes her.
        /// </summary>
        float Size(IntegrationDefaults d, float dt)
        {
            float fixedScale = SizeLaw.Configured(Settings.Pick(settings.Scale, d?.Scale));
            bool playerSetScale = settings.Scale.Value != (float)settings.Scale.DefaultValue;
            // A 2D game's units are any size: there she is sized to the player unless told otherwise.
            float? match = d?.MatchPlayerHeight ?? (flat && d?.Scale == null ? 1f : (float?)null);
            // There the player's own Scale is beside the hero's height, not beside metres.
            bool byPicture = flat && match.HasValue;
            sizedToPlayer = byPicture || (match.HasValue && !playerSetScale);
            if (!sizedToPlayer)
            {
                matched = -1;
                return fixedScale;
            }
            float height = frame.Player?.Height ?? 0;
            if (byPicture != sizedToPicture) matched = -1;
            if (matched < 0) view = 0;
            sizedToPicture = byPicture;
            if (height > 0 && !float.IsInfinity(height) && !(byPicture && card.Tall <= 0))
            {
                if (byPicture)
                {
                    if (main != null && frame.Player?.Root is GameObject body && body != null)
                    {
                        var eye = main.transform;
                        view = Mathf.Max(view, FlatLook.View(main.orthographic, main.orthographicSize, main.fieldOfView,
                            Vector3.Dot(body.transform.position - eye.position, eye.forward)));
                    }
                    height = FlatLook.Beside(height, view);
                }
                float share = byPicture ? match.Value * SizeLaw.Configured(settings.Scale.Value) / card.Tall : match.Value;
                float wanted = Mathf.Clamp(height * share / HerHeight, 0.05f, 20f);
                if (matched < 0)
                {
                    matched = pending = wanted; // the first height: at once, before she is seen
                    pendingSince = Time.unscaledTime;
                    log.LogInfo($"sized to the player: {height:0.00} units tall -> her scale {matched:0.00}");
                    return matched;
                }
                if (Mathf.Abs(wanted - pending) > 0.03f * pending)
                {
                    pending = wanted;
                    pendingSince = Time.unscaledTime;
                }
                else if (Time.unscaledTime - pendingSince > 1f && Mathf.Abs(pending - matched) > 0.03f * matched)
                {
                    matched = pending;
                    log.LogInfo($"sized to the player: {height:0.00} units tall -> her scale {matched:0.00}");
                }
            }
            if (matched < 0) return fixedScale;
            return SizeLaw.Toward(gameScale, matched, 0.5f, dt);
        }

        /// <summary>Take up the integration registered most recently (and say so) — unless it is the
        /// one that faulted: that stays off until it registers again (a new registration is a new
        /// object).</summary>
        void AdoptIntegration()
        {
            var current = AstraSdk.Current;
            if (current == integration || ReferenceEquals(current, dropped)) return;
            integration = current;
            extraCameras.Clear(); // the cameras it wanted her in are its own answer
            views.Clear();
            if (current != null) log.LogInfo($"integration '{current.Id}' for {current.Game} is in charge"
                + (link != null && link.Ready ? "; Astra hears of it when it next connects" : ""));
            TellLink();
        }

        /// <summary>Who this game is, for the link's NEXT hello (the link reads these at every
        /// (re)connect): the integration in charge — or none, once it faulted — and its declarations.
        /// Main thread (it reads Unity's product name).</summary>
        void TellLink()
        {
            declared = integration?.Declared;
            bonesOf = integration;
            if (link == null) return;
            link.Game = integration?.Game ?? Application.productName;
            link.Integration = integration?.Id;
        }

        static bool Finite(Vector3 v) =>
            !(float.IsNaN(v.x) || float.IsNaN(v.y) || float.IsNaN(v.z) || float.IsInfinity(v.x) || float.IsInfinity(v.y) || float.IsInfinity(v.z));

        /// <summary>An integration's player, refused (as a fault of the integration) if it is not whole.</summary>
        static PlayerInfo? Checked(PlayerInfo? p)
        {
            if (p.HasValue && (!Finite(p.Value.Feet) || !Finite(p.Value.Forward) || float.IsNaN(p.Value.Height) || float.IsInfinity(p.Value.Height)))
                throw new ArithmeticException("the player's feet, facing or height are not finite numbers");
            return p;
        }

        /// <summary>Her placement after an integration's brain, refused (as its fault) if it is not whole.</summary>
        static void Checked(Her h)
        {
            if (!Finite(h.Position) || !Finite(h.Facing) || (h.Up.HasValue && !Finite(h.Up.Value)))
                throw new ArithmeticException("her position, facing or up are not finite numbers");
        }

        /// <summary>Run an INTEGRATION's code; on a fault, log it, drop the integration (until it
        /// registers again) and fall back to the foundation's default for this frame.</summary>
        T Guarded<T>(string what, Func<T> body, Func<T> fallback)
        {
            try
            {
                return body();
            }
            catch (Exception e)
            {
                log.LogError($"the integration '{integration?.Id}' failed ({what}) and is switched off; Astra goes on with her defaults: {e}");
                dropped = integration;
                integration = null;
                TellLink();
                extraCameras.Clear(); // the cameras it wanted her in were its answer, gone with it
                views.Clear();
                return fallback();
            }
        }

        /// <summary>Her player's own colliders are never ground or walls for her.</summary>
        void IgnorePlayer(GameObject root)
        {
            if (root == ignoredRoot && Time.unscaledTime < nextIgnoreRefresh) return;
            if (root != ignoredRoot) matched = -1; // another player (or none): size her to them afresh
            ignoredRoot = root;
            nextIgnoreRefresh = Time.unscaledTime + 2f;
            ignore.Clear();
            if (root != null)
                foreach (var c in Compat.CollidersUnder(root))
                    ignore.Add(c.GetInstanceID());
        }

        /// <summary>Only pictures drawn from now on show her.</summary>
        void ForgetPictures()
        {
            if (ring == null) return;
            compositor?.Reset(ring.Counter);
            shadow?.Reset(ring.Counter);
            card.Reset(ring.Counter);
        }

        // An empty object of the scene the player was last in: gone with it. (Not the scene's own handle: its type
        // is another one in newer Unity, and a level begun again has the same name.)
        GameObject sceneMark;
        float playerSeenAt = float.NegativeInfinity;

        /// <summary>Another level, or the same one begun again (<see cref="ArriveLaw.Of"/>): she comes anew.</summary>
        void StepArrival()
        {
            if (frame.Player == null) return;
            float now = Time.unscaledTime, gone = now - playerSeenAt;
            playerSeenAt = now;
            bool newScene = sceneMark == null;
            if (newScene) sceneMark = new GameObject("Astra (scene)") { hideFlags = HideFlags.HideInHierarchy };
            var arrival = ArriveLaw.Of(newScene, gone);
            if (arrival == ArriveLaw.Arrival.Same) return;
            if (arrival == ArriveLaw.Arrival.New) her.Placed = false;
            frame.Newcomer = her.Placed;
        }

        void OpenRing()
        {
            ringSession = link.Session;
            ring?.Dispose();
            ring = null;
            shots.RingWidth = shots.RingHeight = 0;
            if (compositor != null) compositor.Ring = null;
            compositor?.Reset();
            shadow?.Reset(0);
            card.Reset();
            light.Reset();
            views.Count = 0;
            try
            {
                ring = FrameRing.Open(link.Hello.Shm, settings.RingPath.Value);
                if (compositor != null) compositor.Ring = ring;
                shots.RingWidth = ring.MaxWidth;
                shots.RingHeight = ring.MaxHeight;
                // Only frames this session publishes; the ones still in the ring are the last engine's.
                compositor?.Reset(ring.Counter);
                BonesSession(); // the bones list and revision this session's frames carry
                shadow?.Reset(ring.Counter);
                card.Reset(ring.Counter);
                // Views besides the main one: as many as the engine draws and its ring holds (none for an
                // engine from before views, which would take every camera for the main one, or one that
                // named its caps without "views").
                // Half the slots at most: a wake writes one frame per view, and the next wake must not
                // come round to a slot the game is still copying the last one's from.
                int viewsOffered = link.Supports("views") ? link.Hello.Views : 0;
                views.Count = Math.Min(viewsOffered, ring.Slots / 2) - 1;
                log.LogInfo($"frames from {ring.Source} ({ring.MaxWidth}x{ring.MaxHeight})");
            }
            catch (System.IO.IOException e)
            {
                log.LogError($"cannot read Astra's frames ({e.Message}). If this game runs under Wine/Proton, " +
                             "set Connection.RingPath to Z:\\dev\\shm\\astra-frame");
                // B1: without a ring there is nothing to draw her with — let go rather than hold a
                // claim she can never be shown through. UpdateLink() opens a fresh one next frame.
                link?.Dispose();
                link = null;
                ringSession = 0;
            }
        }

        /// <summary>Cameras the integration asked her into (besides the main one), checked once each;
        /// the yes ones get a VIEW of their own while one is free — the engine draws her for each.</summary>
        readonly Dictionary<int, bool> extraCameras = new Dictionary<int, bool>();
        readonly ViewTable views = new ViewTable();

        /// <summary>The view <paramref name="cam"/> is: 0 for the main camera (and an extra camera that
        /// found no view free, which then gets the main picture reprojected).</summary>
        int ViewOf(Camera cam) => cam == main ? 0 : views.Of(cam);

        /// <summary>Her shadow caster, before <paramref name="cam"/> draws its shadow maps: the newest one
        /// from her frames, or hidden (shadows off, or none sent).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        void UpdateShadow(Camera cam) => shadow?.Update(ring, cam, compositor != null && compositor.Show && !flat && settings.Shadows.Value);

        bool IsExtraKnown(Camera cam) =>
            integration?.ExtraCamera != null && her.Placed && link != null && link.Ready
            && extraCameras.TryGetValue(cam.GetInstanceID(), out bool yes) && yes;

        /// <summary>Keep <paramref name="cam"/>'s depth for her draw at the context's end (<see cref="Compositor.KeepDepth"/>).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        void KeepDepthOf(Camera cam) => compositor.KeepDepth(cam);

        void DrawAfterCamera(Camera cam, bool keptDepth = false) => Fenced("draw", drawNow ??= DrawNow, (cam, keptDepth));

        Action<(Camera cam, bool keptDepth)> drawNow;

        void PrepareBuiltIn(Camera cam) => compositor.PrepareBuiltIn(cam);

        void Once(string key, string message)
        {
            if (logged.Add(key)) log.LogInfo(message);
        }

        void Fenced(string what, Action body)
        {
            try
            {
                body();
            }
            catch (Exception e)
            {
                Fault(what, e);
            }
        }

        /// <summary><see cref="Fenced(string, Action)"/> for a body that takes one argument, kept in a
        /// field by a caller that runs every frame: no closure is made per call.</summary>
        void Fenced<T>(string what, Action<T> body, T arg)
        {
            try
            {
                body(arg);
            }
            catch (Exception e)
            {
                Fault(what, e);
            }
        }

        /// <summary>The essential chain failed: everything stops, said once, and lets go of her.</summary>
        void Fault(string what, Exception e)
        {
            faulted = true;
            Runtime.Connected = false;
            Runtime.Drawn = false;
            Runtime.Bone = null;
            try { HideHeld(integration); }
            catch (Exception) { /* stopping anyway */ }
            log.LogError($"Astra stopped ({what}): {e}");
            // Take her out of the picture too: a Built-in camera keeps running our command buffer.
            try { compositor?.Dispose(); }
            catch (Exception) { /* already broken */ }
            compositor = null;
            try { shadow?.Dispose(); }
            catch (Exception) { /* already broken */ }
            shadow = null;
            try { card.Dispose(); }
            catch (Exception) { /* already broken */ }
            // B1: a foundation that is broken must let go of her too — never hold her mute.
            try { link?.Dispose(); }
            catch (Exception) { /* already broken */ }
            link = null;
            // …and of the cameras' depth textures asked for her (DepthRequests never throws).
            depth.ReleaseAll();
            depthHeld = null;
        }

        static int Mask(string layers)
        {
            if (string.IsNullOrEmpty(layers)) return Physics.DefaultRaycastLayers;
            int mask = 0;
            foreach (var name in layers.Split(','))
            {
                int l = LayerMask.NameToLayer(name.Trim());
                if (l >= 0) mask |= 1 << l;
                else log.LogWarning($"no layer named '{name.Trim()}'");
            }
            return mask == 0 ? Physics.DefaultRaycastLayers : mask;
        }

        void OnDestroy()
        {
            Runtime.Connected = false;
            Runtime.Drawn = false;
            Runtime.Bone = null;
            try { HideHeld(integration); }
            catch (Exception) { /* closing anyway */ }
            try { CloseLink(); }
            catch (Exception) { /* closing anyway */ }
            follow.Shared?.Dispose();
            Compat.UnhookAll();
            depth.ReleaseAll();
            StopCapture();
            link?.Dispose();
            ring?.Dispose();
            compositor?.Dispose();
            shadow?.Dispose();
            card.Dispose();
        }
    }
}
