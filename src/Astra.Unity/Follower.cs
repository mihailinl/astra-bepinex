// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using Astra.Bridge;
using Astra.Sdk;
using UnityEngine;

namespace Astra.Unity
{
    /// <summary>
    /// The stock BRAIN: a companion that keeps near the player through the GAME's own physics —
    /// Unity's colliders are the same in every Unity game, so this needs no per-game code. It is a
    /// companion, not a shadow:
    /// <list type="bullet">
    /// <item>while you stand, she stays where she is however you look around — and every few seconds
    /// she wanders off to a spot near you (more often one you can see), looks around, and turns back
    /// to you (<see cref="FollowSettings.RoamRadius"/>);</item>
    /// <item>when you walk off, she comes along BESIDE you, on the side she is on, sometimes a little
    /// ahead, sometimes a little behind — never in your back, where a first-person player cannot see
    /// her and a third-person camera looks through her; she paces you instead of chasing a point, never
    /// faster than her run (<see cref="Gait.Top"/>): a player who runs faster leaves her behind until she
    /// catches up;</item>
    /// <item>she never heads closer than <see cref="FollowSettings.KeepDistance"/> on her own: coming up to you as you
    /// stand she halts in time to stand at its edge, and her strolls go round it;</item>
    /// <item>round a wall she goes the way you went (<see cref="TrailHint"/>), or the integration's way;</item>
    /// <item>while you are away from the keyboard she sits down now and then, by a wall or on open floor, or
    /// does something of her own (<see cref="RestLaw"/>);</item>
    /// <item>she slides along walls, steps up and down, falls off ledges, and appears near you (in
    /// front of you at a side first) when you are far or she is stuck.</item>
    /// </list>
    /// Why (PEAK): she used to keep a spot a step behind and beside you that
    /// turned with your LOOK, so looking at her sent her round to your back, and she matched your
    /// every step at 1.6 m. An integration's brain may call this for the frames it has nothing better
    /// to do (<see cref="FrameContext.Default"/>).
    /// </summary>
    sealed class FollowBrain : IBrain
    {
        const float Radius = 0.25f;
        const float Height = 1.6f;
        const float StepUp = FootingLaw.StepUp; // her capsule starts this high, so a stair or a kerb never blocks her
        const float Skin = 0.02f;
        /// <summary>The player counts as going somewhere above this pace (units per second)…</summary>
        const float Walking = 0.8f;
        /// <summary>…held this long (a step aside or a turn on the spot is not a walk).</summary>
        const float WalkingFor = 0.35f;

        // Her GAIT (how a person speeds up, slows down and turns) is Astra.Sdk.Gait, the law an
        // integration's own walking uses too (Astra.Bridge.GaitLaw holds it and its reasons).
        /// <summary>Your pace as she paces you: the SampleEvery steps eased in — a step every 0.15 s made
        /// her speed and heading twitch beside you (Cyberpunk: she shook visibly running
        /// beside you).</summary>
        const float PaceTau = 0.35f;
        /// <summary>Your position as she walks with you: led by your eased pace, a body's centimetre
        /// jitter eased out (her place beside you swung with it).</summary>
        const float SeeTau = 0.2f;
        /// <summary>You run off (units/s): she comes along at once, not only once you are FollowStart away.</summary>
        const float RunOff = 2.5f;
        /// <summary>Behind her place beside you she goes this much faster per unit — by at most
        /// 0.6 + 25 % of your pace + 0.06 per unit past 3 (2 at most), never past her run (GaitLaw.Top): a
        /// brisk walk after a walker, a jog after a runner, never a sprint to your heels.</summary>
        const float CatchUp = 0.5f, CatchUpBase = 0.6f, CatchUpPerPace = 0.25f, CatchUpPerUnit = 0.06f, CatchUpTop = 2f;
        /// <summary>A teleport in a PUFF OF SMOKE (the dress smoke, a burst where
        /// she vanishes and another where she appears): she vanishes in a puff where she stands
        /// (<c>teleport_out</c>), and this long after she is put near you in another
        /// (<c>teleport_in</c>) — the dress smoke's own swap lead; PuffDone later <c>teleport_done</c>
        /// lets it go. Her animation set throws the smoke (astra-companion's teleport rows).</summary>
        const float Vanish = 0.12f, PuffDone = 1f;
        /// <summary>She means to go once she wants this fast.</summary>
        const float SetOff = 0.05f;

        enum Mode { Idle, Follow, Roam, Rest }

        // Randomness that never touches UnityEngine.Random: a game may seed and replay that one.
        readonly System.Random rng = new System.Random();

        Mode mode;
        Vector3 vel;
        bool havePlayer;
        float walking;
        // Her height: on the ground under her foot (a crack between basalt columns is no hole:
        // PEAK), falling past a step down; with nothing below at all she falls (and is put near you
        // after 3 s). The same Footing a brain that walks her itself keeps.
        readonly Footing feet = new Footing { HoldWithoutGround = false };
        // Held up: her headway over the last seconds she meant to go (Astra.Bridge.Headway holds the law
        // and its reasons), and what her step last met, for the log.
        readonly Headway headway = new Headway();
        Collider stoppedBy;
        // The face her step last met, its normal: which way is aside from it (Detour).
        Vector3 stoppedNormal;
        // Her way round a body the physics moves that holds her up while she follows (Astra.Bridge.Detour).
        readonly Detour detour = new Detour();
        float asideIn;
        bool noAsideSaid;
        float heldNoteIn;
        // The player's velocity, from where the feet were at least SampleEvery ago — never frame to
        // frame: a physics-driven body (PEAK's ragdoll scouts) jitters by centimetres a frame, which
        // at 120 FPS read as walking, and she never thought you stood still.
        const float SampleEvery = 0.15f;
        /// <summary>How often the ground is looked for on the way to a spot she roams to, metres.</summary>
        const float PathEvery = 0.5f;
        Vector3 sampleAt, playerVel;
        float sampleAge;
        // Where she looks while she stands: your feet, smoothed, so a step of yours turns her
        // gently instead of swinging her bearing.
        Vector3 lookAt;
        int lastFrame = -10;

        /// <summary>Set by the driver: say what she decides ([Diagnostics] Follow).</summary>
        internal bool Verbose;
        internal System.Action<string> Note;
        float statusIn, failNoteIn;
        /// <summary>The walk every game shares, where its library lies beside the foundation; null: this one's own.</summary>
        internal SharedWalk Shared;

        // Idle: how long until she roams; how long she keeps looking where she looked.
        float idleLeft = 3f, lookAroundLeft;
        bool turning;
        // How long ago she last turned to you standing: a stroll waits until she has looked at you a moment
        // (StandLaw.StrollWait).
        float sinceTurned = 99f;
        // Roam: where to, how fast, for how long at most.
        Vector3 roamTo;
        float roamSpeed, roamLeft;
        /// <summary>Her own metre for her paces, units: her size in the game, and the size the player set
        /// (<see cref="GaitLaw.PaceAt"/>).</summary>
        float ownPace = 1;
        // Halting to stand at the edge of your personal space (GaitLaw.HaltBefore), until she stands or no longer
        // nears you.
        bool bracing;
        // Follow: the place beside you she keeps (angle off your heading, distance, which side),
        // re-picked every few seconds so she drifts ahead and back like someone walking with you.
        float tripAngle, tripDistance, tripLeft, side = 1;
        // Your pace eased (PaceTau) and your position as she walks with you (SeeTau).
        Vector3 paceVel, seen;
        // Her gait: her travel heading, her speed and how fast it changes.
        Gait gait;
        // A teleport under way: vanishing in her puff, then how long until teleport_done.
        float vanishLeft, doneLeft;
        RestLaw.Underfoot floor; // the one that carries her
        // Her stream takes shape where it flies: her body is put there and stays till she is whole.
        readonly GatherLaw gather = new GatherLaw();
        bool gathering;
        // Not here yet: how long she has waited for room to appear in, and when she looks for it again (ArriveLaw).
        float waited, askIn, floorless, waitedAt = float.NegativeInfinity;
        // Her way round walls and through doors, when the integration gave a path hint (PathSteer), and round a
        // body the physics moves that stands on it (a cart: the path map leaves it out; BodyRound).
        readonly PathSteer paths = new PathSteer(new BodyRound { Radius = Radius, Height = Height });

        // Rests while you are away (RestLaw): the wall she strolls to, what she does there, how far she is with it.
        enum RestPhase { Back, Down, Up }
        readonly RestLaw away = new RestLaw();
        WallSpot? wall;
        RestPhase rest;
        string restToken;
        float restLeft, restStill;
        bool waving; // the visit's end is a wave (RestLaw.WavesAt)
        StandLaw.Into into;
        bool outside, coming; // you stand, your view still: she is out of your picture; she is to come into it now
        float playing; // of a warm-up (RestLaw.Play), left
        float stood, unseen, sideways, goneFor, goneMost, seenNoteIn; // diagnostics: of the time you stood still, how much she was off your picture
        // She has been told to sit down and not yet to get up; and through which cues.
        Cues restCues;

        public void Step(FrameContext f)
        {
            if (Shared != null && Shares(f))
            {
                GetUp();
                if (mode != Mode.Idle) BeginIdle(lookAround: false);
                try
                {
                    Shared.Step(f, Verbose ? Note : null);
                    return;
                }
                catch (System.Exception e)
                {
                    NoLonger(e);
                }
            }
            if (Shared != null && f.DeltaTime <= 0)
            {
                Shared.Wait(); // the game is paused: as she is
                return;
            }
            Shared?.StandUp();
            // Without the integration's own path hint, the way you went (TrailHint) — not for a stroll: that ends at
            // what is in its way, as ever.
            var given = f.Paths;
            ownPace = f.OwnPace;
            headway.Metre = ownPace;
            try
            {
                Go(f);
            }
            finally
            {
                f.Paths = given;
            }
        }

        /// <summary>The shared walk failed: for the rest of the session she goes by this one, from where that left her.</summary>
        void NoLonger(System.Exception e)
        {
            var failed = Shared;
            Shared = null;
            // (her puff is under way: its other half is this walk's)
            if (failed.Gone) vanishLeft = 1e-3f;
            else if (failed.Settling) doneLeft = PuffDone;
            try { failed.Dispose(); }
            catch (System.Exception) { /* failed already */ }
            AstraSdk.Warn?.Invoke($"the walk every game shares failed ({e.GetType().Name}: {e.Message}); she goes with you by the foundation's own");
        }

        /// <summary>A frame the shared walk has: no puff of this one's is under way, and no stream of hers.</summary>
        bool Shares(FrameContext f) =>
            f.DeltaTime > 0 && f.Player != null
            && vanishLeft <= 0 && doneLeft <= 0 && !gathering
            && (f.Gather?.At == null || unchecked(System.Environment.TickCount - f.Gather.CameMs) > GatherLaw.AnswerWithinMs);

        void Go(FrameContext f)
        {
            bool ownWay = f.Paths == null;
            if (ownWay) f.Paths = f.Trail;
            float dt = Mathf.Min(f.DeltaTime, 0.1f);
            if (dt <= 0 || f.Player == null) return;
            // Skipped for a frame or more (an integration's brain had her — a climb, a leap)? What
            // it remembers is stale: the player's "speed" would be a whole climb in one frame.
            if (Time.frameCount != lastFrame + 1) Reseed(f);
            lastFrame = Time.frameCount;
            var her = f.Her;
            // On a moving floor her steps say nothing of being held up (Headway.On).
            headway.On(her.Carrier != null ? her.Carrier.GetInstanceID() : 0, f.Carried != Vector3.zero);
            floor.Step(dt, her.Carrier != null ? her.Carrier.GetInstanceID() : 0, f.Carried.x, f.Carried.y, f.Carried.z);
            var s = f.Follow;
            var player = f.Player.Value;
            var target = player.Feet;
            var ahead = Horizontal(player.Forward);
            if (ahead == Vector3.zero) ahead = Horizontal(f.Camera.transform.forward);
            if (ahead == Vector3.zero) ahead = Vector3.forward;
            if (!havePlayer)
            {
                sampleAt = lookAt = seen = target;
                sampleAge = 0;
                paceVel = Vector3.zero;
            }
            havePlayer = true;
            sampleAge += dt;
            if (sampleAge >= SampleEvery)
            {
                playerVel = Vector3.Lerp(playerVel, (target - sampleAt) / sampleAge, 0.6f);
                sampleAt = target;
                sampleAge = 0;
            }
            lookAt = Vector3.Lerp(lookAt, target, 1 - Mathf.Exp(-dt * 3));
            paceVel = Vector3.Lerp(paceVel, new Vector3(playerVel.x, 0, playerVel.z), 1 - Mathf.Exp(-dt / PaceTau));
            seen += paceVel * dt;
            seen = Vector3.Lerp(seen, target, 1 - Mathf.Exp(-dt / SeeTau));
            if ((seen - target).sqrMagnitude > 4f) seen = target; // a jump of yours
            var moving = new Vector3(playerVel.x, 0, playerVel.z);
            float pace = moving.magnitude;
            walking = pace > Walking ? walking + dt : 0;
            // Where the CAMERA looks: a third-person body does not turn with it.
            var view = Horizontal(f.Camera.transform.forward);
            float person = Mathf.Max(f.Scale, 1e-3f);
            away.Step(dt, pace < Walking, view == Vector3.zero ? float.NaN : Mathf.Atan2(view.x, view.z) * Mathf.Rad2Deg,
                Mathf.Asin(Mathf.Clamp(f.Camera.transform.forward.y, -1f, 1f)) * Mathf.Rad2Deg, target.x / person, target.z / person);
            bool watched = Watched(f, out var sees);
            outside = watched && sees.Lost(her.Position);
            coming = into.Step(watched, outside);

            if (Verbose)
            {
                TellSeen(f, dt);
                TellSunk(f, dt);
            }

            if (doneLeft > 0 && (doneLeft -= dt) <= 0) f.Cues.Trigger("teleport_done");
            var say = gather.Step(f.Gather, System.Environment.TickCount, dt);
            if (say == GatherLaw.Say.Put && !PutAtHerStream(f, target, ahead)) gather.Refuse();
            else if (say != GatherLaw.Say.Free)
            {
                vel.x = vel.z = 0;
                gait.Stop();
                feet.Step(f, her.Position);
                gathering = true;
                return;
            }
            // You are walking on: she goes with you at once, taking shape on the way, not once you are well off.
            if (gathering && vanishLeft <= 0 && pace >= Walking) StartFollow(s, "her stream has come to her and you walk on");
            gathering = false;
            if (vanishLeft > 0)
            {
                // Vanishing in her puff: she stands in it, then is put near you.
                vel.x = vel.z = 0;
                gait.Stop();
                feet.Step(f, her.Position);
                if ((vanishLeft -= dt) > 0) return;
                Teleport(f, target, ahead);
                return;
            }

            var toPlayer = target - her.Position;
            var flatToPlayer = new Vector3(toPlayer.x, 0, toPlayer.z);
            float flat = flatToPlayer.magnitude;
            // Too far, stuck, or far above/below a player who STANDS (one mid-jump or mid-climb lands
            // somewhere first — a brain that knows the game handles that); and whatever the player
            // does, never a fall out of the world: more than the teleport distance below or above,
            // or falling for 3 s (Extermination Ship: placed during a cutscene over nothing, she fell
            // for 250 m under a player its own physics moves, whom a CharacterController never calls
            // grounded).
            if (!her.Placed)
            {
                // (Hidden or without a player meanwhile: a new wait.)
                if (Time.unscaledTime - waitedAt > ArriveLaw.GoneFor)
                {
                    waited = askIn = floorless = 0;
                    GetUp();
                }
                waitedAt = Time.unscaledTime;
                if ((askIn -= dt) <= 0)
                {
                    askIn = ArriveLaw.AskEvery;
                    floorless = f.GroundBelow(target + Vector3.up * 0.5f, 3f, out _) ? 0 : floorless + ArriveLaw.AskEvery;
                    Teleport(f, target, ahead); // she appears in her puff
                }
                if (!her.Placed) waited += dt;
                return;
            }
            // The player was gone and is there again, or the scene changed (ArriveLaw.Of): far from them now, she
            // comes as the first time, with a wait for room, and no smoke where they are not.
            if (f.Newcomer)
            {
                f.Newcomer = false;
                if (flat > s.TeleportDistance || Mathf.Abs(toPlayer.y) > s.TeleportDistance)
                {
                    if (Verbose) Note?.Invoke($"you are somewhere new, {flat:0.0} away: she comes as the first time");
                    her.Placed = false;
                    return;
                }
            }
            // Held up while she follows: her steps got her under a quarter of their way for 2 s (a wall, a
            // bush she shuffles in; Headway). With a path hint, also: no way to you while she follows and
            // is held up (rather than 2 s pressed into a wall), or a way round to you more than twice the
            // teleport distance long (a stroll's way round only ends the stroll, below).
            // Held up against a body the physics moves (a cart: no path map has it): first a step aside along it
            // and the way to you asked again (Detour); her puff only once those got her nowhere.
            if (mode == Mode.Follow && !detour.Active && Moves(stoppedBy) && headway.HeldUp(Detour.After) && (asideIn -= dt) <= 0)
            {
                asideIn = 0.25f; // two casts and a walk check: not every frame while no way aside is free
                StepAside(f, target - her.Position);
            }
            bool stuck = headway.HeldUp(Headway.TeleportAfter, out float heldFor, out float stepped, out float got) && mode == Mode.Follow && !detour.Active;
            // Before a door that is a wall to her (DoorWay): held up there as against any wall, her puff after as long.
            bool doorWall = mode == Mode.Follow && paths.DoorWallFor > Headway.TeleportAfter;
            bool noWay = mode == Mode.Follow && paths.NoWayFor > PathLaw.NoWayFor && headway.HeldUp(Headway.NoWayAfter);
            float round = mode == Mode.Follow && paths.Bent ? paths.Remaining(her.Position) : 0;
            if (flat > s.TeleportDistance || Mathf.Abs(toPlayer.y) > s.TeleportDistance
                || (player.Grounded && Mathf.Abs(toPlayer.y) > 8f) || stuck || feet.AirTime > 3f
                || noWay || doorWall || round > PathLaw.LongerThan * s.TeleportDistance)
            {
                if (Verbose) Note?.Invoke($"teleport: you {flat:0.0} away{(round > 0 ? $" ({round:0.0} round)" : "")}, {(stuck ? $"held up (her steps got her {got:0.0} of {stepped:0.0} in {heldFor:0.0} s, against {StoppedBy}), " : "")}in the air {feet.AirTime:0.0} s{(noWay ? $", no way for {paths.NoWayFor:0.0} s" : "")}{(doorWall ? $", before a door that is a wall ({paths.DoorWallBecause}) for {paths.DoorWallFor:0.0} s" : "")}");
                GetUp();
                f.Cues.Trigger("teleport_out");
                vanishLeft = Vanish;
                doneLeft = 0; // an arrival still settling: its teleport_done would cut this puff short
                vel.x = vel.z = 0;
                gait.Stop();
                return;
            }

            // She comes along when you WALK AWAY past FollowStart; while you stand she may be as far
            // as her roaming takes her (plus a step) before she comes back.
            bool goingAway = walking > WalkingFor && Vector3.Dot(moving, flatToPlayer) > 0;
            bool runsOff = goingAway && paceVel.magnitude > RunOff;
            float leash = RestLaw.Leash(Mathf.Max(s.FollowStart, s.RoamRadius + 1f), wall.HasValue);
            if (mode == Mode.Rest)
            {
                Rest(f, runsOff || flat > (goingAway ? s.FollowStart : leash), runsOff, dt);
                return;
            }
            // On her way to your lens (RestLaw.Camera), the one time she comes into your personal space of her own
            // will: you are not there. You are back: she leaves it.
            if (mode == Mode.Roam && wall.HasValue && restToken == RestLaw.Camera && (away.AwayFor < RestLaw.After || !FloorStands(her))) BeginIdle(lookAround: false);
            bool visiting = mode == Mode.Roam && wall.HasValue && restToken == RestLaw.Camera;
            if (mode != Mode.Follow && (runsOff || flat > (goingAway ? s.FollowStart : leash))) StartFollow(s, "you went off");
            // Standing near you only through a wall (the way round past where she would set off): she comes
            // round, rather than wait there until you walk off (R.E.P.O.).
            else if (mode == Mode.Idle && paths.FartherRound(f, her.Position, target, flat, s.FollowStart, dt, Verbose ? Note : null))
                StartFollow(s, "you went off");

            var want = Vector3.zero;
            switch (mode)
            {
                case Mode.Follow when detour.Active:
                    want = new Vector3(detour.X, 0, detour.Z) * Detour.Speed;
                    break;
                case Mode.Follow:
                    want = FollowVelocity(f, s, target, pace, flatToPlayer, flat, her.Position, dt, out var aim);
                    // Round walls and through doors when the way there is bent (a path hint).
                    want = paths.Steer(f, her.Position, aim, want, gait.Speed, dt, Verbose ? Note : null);
                    want = Nearing(want, flatToPlayer, flat, her.Position, s.KeepDistance);
                    break;
                case Mode.Roam:
                    want = RoamVelocity(her, dt);
                    // A stroll does not open doors: one closed after its spot was chosen is a wall she stops
                    // before, and the stroll ends.
                    if (ownWay) f.Paths = null;
                    want = paths.Steer(f, her.Position, roamTo, want, gait.Speed, dt, Verbose ? Note : null, opensDoors: false);
                    // No way to the stroll's spot, a closed door on it, or a long way round to it: the stroll ends.
                    if ((paths.NoWayFor > 0 && PathLaw.NoWayEnds(wall.HasValue, paths.Knows(f.Paths, her.Position))) || paths.AtDoor || (paths.Bent && PathLaw.StrollTooFarRound(paths.Remaining(her.Position),
                            new Vector3(roamTo.x - her.Position.x, 0, roamTo.z - her.Position.z).magnitude)))
                        roamLeft = Mathf.Min(roamLeft, 0.4f);
                    break;
                default:
                    if (ownWay) f.Paths = null;
                    Idle(f, pace, dt);
                    break;
            }
            // Inside your personal space she never heads toward you, whatever she is doing. Following a way
            // round a wall, how near she is is that way's length: by a thin wall the straight line was
            // under KeepDistance and stripped the path's step toward the door (ea's review of #20).
            var towardYou = flatToPlayer / Mathf.Max(flat, 1e-3f);
            float personal = mode == Mode.Follow && paths.Bent ? Mathf.Max(flat, paths.Remaining(her.Position)) : flat;
            float closer = Vector3.Dot(want, towardYou);
            if (personal < s.KeepDistance && closer > 0 && !visiting) want -= towardYou * closer;

            // Standing with nowhere to go, her heading is the way she faces: she sets off from there,
            // turning on the spot first (taken again every frame she meant to go, a stroll behind her
            // never started: 7 of 60).
            float wantFlat = new Vector3(want.x, 0, want.z).magnitude;
            if (gait.Speed < 0.05f && wantFlat <= SetOff) gait.Heading = Mathf.Atan2(her.Facing.z, her.Facing.x);
            // Standing about with her stride still on (arrived, a stroll over, taken over walking away): she stops as
            // a person does (GaitLaw.Halt), not on the tail of a stop that creeps on for seconds, her feet sliding.
            // Coming up to you as you stand, she halts in time to stand at the edge of your personal space
            // (GaitLaw.HaltBefore): she slowed late, toward where she meant to stand, and reached it still walking.
            // Not while you walk (she keeps beside you, and would stop and go) nor on a stroll (its way keeps clear
            // of you).
            // Along her line (GaitLaw.Ahead): passing you by outside it, she does not brake for it. Round a wall,
            // as near as the way's length, toward you.
            float closing, room;
            if (mode == Mode.Follow && paths.Bent)
            {
                closing = Vector3.Dot(gait.Velocity, towardYou);
                room = personal - s.KeepDistance;
            }
            else
            {
                var v = gait.Velocity;
                GaitLaw.Ahead(-flatToPlayer.x, -flatToPlayer.z, v.x, v.z, s.KeepDistance, out closing, out room);
            }
            // No longer nearing you: barely, and with little of her speed (at the end of a halt toward you all of
            // her speed is toward you, and it was let go at 0.05 units/s, to start again).
            if (bracing && (gait.Speed <= 0 || (closing <= 0.05f && closing < 0.5f * gait.Speed) || mode == Mode.Roam)) bracing = false;
            if (!bracing && mode != Mode.Roam && pace < Walking && GaitLaw.HaltBefore(gait.Speed, gait.Change, closing, room, dt))
            {
                bracing = true;
                if (Verbose) Note?.Invoke($"halts short of you: {gait.Speed:0.0} units/s, {room:0.0} outside your personal space");
            }
            bool braking = (mode == Mode.Idle && gait.Speed > 0) || bracing;
            if (braking) GaitLaw.HaltShort(ref gait.Speed, ref gait.Change, Mathf.Max(0, closing), room, dt);
            else gait.Step(want, dt);
            var horizontal = gait.Velocity;
            var moved = Slide(f, horizontal * dt);
            // Halting, never off the ground she stands on (a ledge, a stair's edge, a drop), as Halt: the footing
            // check her strolls are picked by. Where it ends she stops, there.
            if (braking && moved.sqrMagnitude > 1e-8f && !WalkableTo(f, feet, her.Position, her.Position + moved))
            {
                moved = Vector3.zero;
                gait.Stop();
            }
            // How far her step got her: after the colliders, before what she gives up on purpose below.
            headway.Add(dt, wantFlat, horizontal.x * dt, horizontal.z * dt, moved.x, moved.z);
            // ...and no step of hers takes her nearer you in it (her gait may still be turning away) — a halt at
            // speed may carry her a little in (GaitLaw.SpaceGive), never further: there it is taken off.
            float nearer = Vector3.Dot(new Vector3(moved.x, 0, moved.z), towardYou);
            if (personal < s.KeepDistance - GaitLaw.SpaceGive && nearer > 0 && !visiting)
            {
                moved -= towardYou * nearer;
                gait.Speed = new Vector3(moved.x, 0, moved.z).magnitude / dt;
                gait.Change = Mathf.Min(gait.Change, 0);
            }
            // Up against a wall her stride is the wall's: no speed builds up into it.
            Headway.Lean(ref gait.Speed, ref gait.Change, horizontal.magnitude * dt, new Vector3(moved.x, 0, moved.z).magnitude, dt);
            // Held up while strolling: the stroll ends (while following: her puff, above). Verbose says what
            // she met: a stroll that ends at once, again and again, is a collider of the ground mask she
            // should walk through (PEAK: 9 strolls of 34 ended so, no culprit seen).
            if (mode == Mode.Roam && roamLeft > 0.4f && headway.HeldUp(Headway.StrollEndsAfter, out float rFor, out float rStepped, out float rGot))
            {
                roamLeft = 0.4f;
                if (Verbose) Note?.Invoke($"roam: held up (her steps got her {rGot:0.00} of {rStepped:0.00} in {rFor:0.0} s, against {StoppedBy}); the stroll ends");
            }
            // Getting under half her steps' way for a second or more: say so, before any puff.
            if (Verbose && mode == Mode.Follow && heldFor >= 1f && headway.Stepping(stepped, heldFor) && got < 0.5f * stepped && (heldNoteIn -= dt) <= 0)
            {
                heldNoteIn = 0.5f;
                Note?.Invoke($"held up: her steps got her {got:0.0} of {stepped:0.0} in {heldFor:0.0} s, you {flat:0.0} away, against {StoppedBy}");
            }
            her.Position += moved;
            // A step aside over (its time or its length): the way to you is asked afresh from here, and how held
            // up she is counts from here.
            if (detour.Tick(dt, new Vector3(moved.x, 0, moved.z).magnitude, headway.HeldUp(Detour.After)))
            {
                paths.Reset();
                headway.Reset();
                if (Verbose) Note?.Invoke("detour: stepped aside; the way to you asked again");
            }
            vel = new Vector3(moved.x / dt, 0, moved.z / dt);
            feet.Step(f, her.Position);

            // Face where she goes. Standing, she turns to you — from a little way off once you are
            // well to her side, close by (you came up to her) to your face almost at once — and
            // then all the way round, toward your smoothed position: turning only past 35° and
            // stopping AT 35° made her twitch left and right when you stood at her
            // (PEAK). After a stroll she looks around a moment first, unless you are near.
            float going = new Vector3(vel.x, 0, vel.z).magnitude;
            var toLook = new Vector3(lookAt.x - her.Position.x, 0, lookAt.z - her.Position.z);
            // setting off: she turns the way she will go (her gait's heading) before she walks
            bool settingOff = going <= 0.3f && wantFlat > SetOff;
            var face = going > 0.3f ? new Vector3(vel.x, 0, vel.z)
                : settingOff ? gait.Direction : toLook;
            bool near = flat < Mathf.Max(2.5f, s.KeepDistance * 1.5f);
            if (near) lookAroundLeft = 0;
            if (going > 0.3f || settingOff) turning = false;
            else if (toLook.magnitude < 0.35f) turning = false; // you stand in her: no bearing to keep
            else turning = StandLaw.Turning(turning, Vector3.Angle(her.Facing, face), near, lookAroundLeft > 0);
            sinceTurned = turning ? 0 : sinceTurned + dt;
            if (face.sqrMagnitude > 1e-4f && (going > 0.3f || settingOff || turning))
                her.Facing = Vector3.RotateTowards(her.Facing, face.normalized, (near ? 3.5f : 4.7f) * dt, 0f);

            if (Verbose && (statusIn -= dt) <= 0)
            {
                statusIn = 5f;
                Note?.Invoke($"{mode}: you {flat:0.0} away, your pace {pace:0.00}, {(feet.AirTime > 0 ? $"in the air {feet.AirTime:0.0} s" : "on the ground")}, roams in {Mathf.Max(0, idleLeft):0.0} s (RoamRadius {s.RoamRadius:0.#})");
            }
        }

        void StartFollow(FollowSettings s, string why)
        {
            if (Verbose) Note?.Invoke($"follow: {why} ({mode})");
            mode = Mode.Follow;
            wall = null;
            GetUp();
            // A stroll's way (and its no-way, and how held up she was on it) is not the way to you: asked
            // afresh this frame.
            paths.Reset();
            headway.Reset();
            PickTrip(s);
        }

        /// <summary>
        /// Her <paramref name="want"/> nearing you along her line no faster than she can stop short of your personal
        /// space should you stand (GaitLaw.NearingTop: what a halt seen a sample of your pace late stops her from;
        /// catching you up, she comes up to that room and walks on at your pace). Beside you her line goes by and
        /// nothing changes; in your personal space already, what heads toward you is taken off below. Round a wall,
        /// as her brace: toward you, as near as the way's length. Why: R.E.P.O., 3.2 units/s 2.3 behind you at a
        /// walk; you stood, and she stopped from 3.2 in half a second, 0.4 into your personal space.
        /// </summary>
        Vector3 Nearing(Vector3 want, Vector3 flatToPlayer, float flat, Vector3 at, float keep)
        {
            var flatWant = new Vector3(want.x, 0, want.z);
            float speed = flatWant.magnitude;
            if (!(speed > 1e-4f)) return want;
            float closing, room;
            if (paths.Bent)
            {
                closing = Vector3.Dot(flatWant, flatToPlayer / Mathf.Max(flat, 1e-3f));
                room = Mathf.Max(flat, paths.Remaining(at)) - keep;
            }
            else GaitLaw.Ahead(-flatToPlayer.x, -flatToPlayer.z, want.x, want.z, keep, out closing, out room);
            if (!(closing > 0) || !(room > 0)) return want;
            float yours = Mathf.Max(0, Vector3.Dot(paceVel, flatWant) / speed);
            float most = GaitLaw.NearingTop(room, yours, gait.Speed, SampleEvery);
            return closing > most ? want * (most / closing) : want;
        }

        /// <summary>A new place beside you: 50° (a little ahead) to 105° (a little behind) off your
        /// heading, between her personal space and 70% of the way to FollowStart.</summary>
        void PickTrip(FollowSettings s)
        {
            float near = Mathf.Max(s.KeepDistance * 1.15f, 1f);
            float far = Mathf.Max(near + 0.3f, Mathf.Lerp(s.KeepDistance, s.FollowStart, 0.7f));
            tripAngle = Range(50f, 105f);
            tripDistance = Range(near, far);
            tripLeft = Range(3f, 7f);
        }

        Vector3 FollowVelocity(FrameContext f, FollowSettings s, Vector3 target, float pace, Vector3 flatToPlayer, float flat, Vector3 at, float dt, out Vector3 aim)
        {
            aim = target;
            tripLeft -= dt;
            if (tripLeft <= 0) PickTrip(s);
            var towardPlayer = flatToPlayer / Mathf.Max(flat, 1e-3f);
            if (pace < Walking)
            {
                // You stopped: she walks up to about where she would walk beside you and stops there,
                // wherever around you that is, slowing into it. No place that turns with your look.
                float stopAt = tripDistance + 0.5f;
                // Round a wall, how far she is is the way's length, not the line through the wall (she
                // stopped behind the wall of your room) — the way to YOU, asked now: the one she held led to
                // her place beside you while you walked, and through the wall she was "near".
                float away = paths.Away(f, at, target, flat, Verbose ? Note : null);
                if (away <= stopAt)
                {
                    BeginIdle(lookAround: false, calm: true);
                    return Vector3.zero;
                }
                float left = away - stopAt;
                float sp = Mathf.Min(StandLaw.WalkUp(left, ownPace), GaitLaw.Top);
                return towardPlayer * Mathf.Min(sp, gait.ArriveSpeed(left) + 0.3f);
            }
            // You walk: she keeps her place beside you, on the side she is on (switching only once
            // she is clearly on the other — you turned round): your pace along your heading, a little
            // faster while she is behind her place (a little slower ahead of it), and across toward
            // it; her gait does the rest.
            float eased = paceVel.magnitude;
            var dir = eased > 0.3f ? paceVel / eased : new Vector3(playerVel.x, 0, playerVel.z).normalized;
            var right = new Vector3(dir.z, 0, -dir.x);
            if (Vector3.Dot(-flatToPlayer, right) * side < -0.5f) side = -side;
            var beside = Quaternion.AngleAxis(side * tripAngle, Vector3.up) * dir;
            bool walled = f.Wider > 1 && f.Raycast(seen + Vector3.up * 1.2f, beside, tripDistance, out _);
            var spot = seen + beside * RoomLaw.Beside(tripDistance, f.Wider, walled);
            aim = spot;
            var toSpot = spot - (target - flatToPlayer);
            toSpot.y = 0;
            float along = Vector3.Dot(toSpot, dir), across = Vector3.Dot(toSpot, right);
            float most = Mathf.Min(CatchUpTop, CatchUpBase + CatchUpPerPace * eased + CatchUpPerUnit * Mathf.Max(0, along - 3f));
            float forward = Mathf.Max(0, eased + Mathf.Clamp(along * CatchUp, -0.4f * eased, most));
            float sideways = Mathf.Clamp(across * 0.8f, -Mathf.Max(0.8f, 0.5f * eased), Mathf.Max(0.8f, 0.5f * eased));
            var want = dir * forward + right * sideways;
            // Never faster than her run (GaitLaw.Top), nor when you are: she falls behind and catches up at it,
            // and far behind (a horse, a car) she is put near you in her puff. Not a little faster than you: after
            // a sprinting player (R.E.P.O.: 4.6–5 units/s) that was 6.6, lunging, her feet dragged behind her.
            return Vector3.ClampMagnitude(want, GaitLaw.Top);
        }

        void Idle(FrameContext f, float pace, float dt)
        {
            lookAroundLeft -= dt;
            if (f.Follow.RoamRadius <= 0 || feet.AirTime > 0) return;
            // Roam only while you stand about: you walking within her leash is no time to wander.
            if (pace > Walking) idleLeft = Mathf.Max(idleLeft, 1.5f);
            idleLeft -= dt;
            playing -= dt;
            if (coming && playing <= 0) idleLeft = Mathf.Min(idleLeft, StandLaw.Into.After);
            if (idleLeft > 0) return;
            // Just turned to you, she looks at you a moment before she strolls off: a stroll due the moment after set
            // off the same way round from where the turn left her, the two one turn of 200–310° (StandLaw).
            float wait = StandLaw.StrollWait(sinceTurned);
            if (wait > 0)
            {
                idleLeft = wait;
                return;
            }
            if (f.CanRest && PickRest(f)) return;
            if (coming) into.Tried();
            if (PickRoam(f))
            {
                mode = Mode.Roam;
                headway.Reset();
            }
            else idleLeft = Range(1f, 2.5f);
        }

        /// <summary><paramref name="calm"/>: she has come to stand beside you, or ended a stroll (at a wall too): the long
        /// pause. After a puff, a rest or a change of who moves her, a short one.</summary>
        void BeginIdle(bool lookAround, bool calm = false)
        {
            mode = Mode.Idle;
            wall = null;
            GetUp();
            paths.Reset();
            headway.Reset();
            detour.Reset();
            noAsideSaid = false;
            turning = false;
            playing = 0;
            idleLeft = calm ? Range(StandLaw.PauseShortest, StandLaw.PauseLongest) : Range(3f, 8f);
            lookAroundLeft = lookAround ? Range(0.8f, 2.5f) : 0;
        }

        /// <summary>A spot to stroll to: around you, out of your personal space, within
        /// RoamRadius, more often where you are looking; ground she can walk to (no steeper than
        /// about 30° from where she stands — a mountain is a slope; nothing solid between).</summary>
        bool PickRoam(FrameContext f) => PickRoam(f, false) || PickRoam(f, true);

        /// <summary><paramref name="round"/>: she is to come into your picture and no way leads straight there: a step
        /// round you first, or aside, from between the camera and you.</summary>
        bool PickRoam(FrameContext f, bool round)
        {
            // At once, not after StandLaw.FramedAfter: a stroll begun just before it took her behind your back.
            bool framed = Stands(f, out var sees) && !sees.Filmed;
            bool seen = framed && !sees.Lost(f.Her.Position);
            var s = f.Follow;
            var her = f.Her.Position;
            var player = f.Player.Value.Feet;
            var look = Horizontal(f.Camera.transform.forward);
            if (look == Vector3.zero) look = Vector3.forward;
            float near = Mathf.Max(s.KeepDistance * 1.2f, 1f);
            if (s.RoamRadius <= near) return false;
            // Filmed from behind you, a spot is one you see her at (StandLaw.StrollInPicture): most are not, so more are
            // drawn, and as many as ever looked at in the scene.
            var lens = f.Camera.transform.position;
            bool filmed = StandLaw.Filmed(new Vector3(lens.x - player.x, 0, lens.z - player.z).magnitude);
            // Between the camera and you (she knocked at it): every way into the picture may lead through you. Aside, then.
            bool between = filmed && away.AwayFor >= StandLaw.FramedAfter && new Vector3(lens.x - her.x, 0, lens.z - her.z).magnitude < StandLaw.LensClear;
            if (round && !coming && !between) return false;
            int tooNear = 0, noGround = 0, steep = 0, blocked = 0, uneven = 0, drop = 0, noWay = 0, moving = 0, throughYou = 0, asks = 0;
            int unseen = 0, looked = 0, covered = 0;
            Vector3? hidden = null; // the first spot fit but for what stands between it and the camera
            for (int i = 0; i < (filmed || framed ? 60 : 12) && looked < 12; i++)
            {
                // You stand looking through your own eyes: a spot in your picture (StandLaw.InFrame) - any, when there
                // is none and she stands outside it already (StandLaw.Into).
                bool inside = framed && !round && (seen || coming || (looked < StandLaw.FramedLooks && asks < StandLaw.FramedAsks && i < 40));
                float angle = inside ? Range(-sees.Half, sees.Half) : rng.NextDouble() < 0.6 ? Range(-75f, 75f) : Range(-180f, 180f);
                var dir = Quaternion.AngleAxis(angle, Vector3.up) * look;
                var at = player + dir * Range(near, s.RoamRadius);
                float across = new Vector3(at.x - her.x, 0, at.z - her.z).magnitude;
                if (across < 1.5f) { tooNear++; continue; }
                bool fits = !round ? StandLaw.StrollInPicture(lens.x, lens.z, player.x, player.z, at.x, at.z) && (!inside || sees.Has(at))
                    : between ? new Vector3(lens.x - at.x, 0, lens.z - at.z).magnitude >= StandLaw.LensClear
                    : StandLaw.ComesRound(lens.x, lens.z, sees.View.x, sees.View.z, her.x, her.z, at.x, at.z);
                if (!fits) { unseen++; continue; }
                looked++;
                // The ground is looked for over the height a 30° slope climbs on the way there.
                float rise = Mathf.Max(1.2f, across * 0.6f);
                var above = new Vector3(at.x, her.y + rise + 0.5f, at.z);
                if (!f.GroundBelow(above, 2 * rise + 0.5f, out var ground)) { noGround++; continue; }
                if (Mathf.Abs(ground.point.y - her.y) > rise) { steep++; continue; }
                // Ground she can stand on wherever she stops near it (her gait halts within ArrivedWithin of
                // it): no higher ground around it than under it — a spot over a crack between basalt columns,
                // or at a step's foot, is not one (PEAK: she fell in and was put back in her puff).
                if (!f.SupportBelow(above, 2 * rise + 0.5f, Gait.ArrivedWithin, out var footing) || footing.point.y - ground.point.y > 0.15f)
                {
                    uneven++;
                    continue;
                }
                var from = her + Vector3.up * 1.2f;
                var path = ground.point + Vector3.up * 1.2f - from;
                if (f.Raycast(from, path, path.magnitude, out var wall))
                {
                    blocked++;
                    if (Verbose && blocked == 1) Note?.Invoke($"roam: a spot {across:0.0} away is behind '{wall.collider.name}' (layer {LayerMask.LayerToName(wall.collider.gameObject.layer)}) {wall.distance:0.0} on");
                    continue;
                }
                // Ground all the way there, no step on it taller than a stair: a spot below the rock she stands on
                // is in sight and within the slope, and she walked off its edge to it and fell (PEAK).
                if (!WalkableTo(f, feet, her, ground.point))
                {
                    drop++;
                    continue;
                }
                // With a path hint, only a spot with a whole way she walks (PathLaw.JudgeStroll): picked by sight
                // alone, a spot often had none and the stroll ended short against what was between (R.E.P.O.).
                // A few ways asked a pick at most: a mesh query is not free.
                if (f.Paths != null && ++asks > StrollAsks) break;
                if (paths.Stroll(f, her, ground.point, strollLegs) != StrollWay.Go)
                {
                    noWay++;
                    continue;
                }
                // A body the physics moves on the way (a cart, a crate): a game's path map leaves it out, and the
                // stroll ended against it (R.E.P.O.: a cart's wheels and its body).
                if (MovingOnTheWay(f, strollLegs, out var body))
                {
                    moving++;
                    if (Verbose && moving == 1) Note?.Invoke($"roam: a spot {across:0.0} away has '{body.collider.name}' (layer {LayerMask.LayerToName(body.collider.gameObject.layer)}) on the way, a body that moves");
                    continue;
                }
                // Its way round you, not through your personal space (StandLaw.StrollKeepsClear).
                if (!StrollKeepsClear(strollLegs, player, new Vector3(her.x - player.x, 0, her.z - player.z).magnitude, s.KeepDistance))
                {
                    throughYou++;
                    continue;
                }
                // Nor past the camera, her head filling the picture.
                if (filmed && !StrollClearsLens(strollLegs, lens))
                {
                    unseen++;
                    continue;
                }
                if (!round && (filmed || inside) && !InSight(f, ground.point, StandLaw.ChestStanding))
                {
                    covered++;
                    hidden ??= ground.point;
                    continue;
                }
                return GoRoam(her, ground.point, player, false);
            }
            // All of them covered: to the first, rather than stand still in hiding; seen where she is, she stays there.
            if (hidden.HasValue && StandLaw.GoesCovered(framed ? seen : !OffPicture(f, out _), InSight(f, her, StandLaw.ChestStanding)))
                return GoRoam(her, hidden.Value, player, true);
            if (Verbose && (failNoteIn -= 1) <= 0)
            {
                failNoteIn = 3;
                Note?.Invoke($"roam: no spot in {looked + tooNear + unseen} tries ({tooNear} too near her, {noGround} no ground, {steep} too steep, {uneven} uneven, {blocked} blocked, {drop} a drop on the way, {noWay} no way, {moving} a moving body on the way, {throughYou} through your personal space, {unseen} out of the picture, {covered} covered from the camera{(asks > StrollAsks ? $", {StrollAsks} ways asked" : "")})");
            }
            return false;
        }

        bool GoRoam(Vector3 her, Vector3 to, Vector3 player, bool covered)
        {
            float across = new Vector3(to.x - her.x, 0, to.z - her.z).magnitude;
            roamTo = to;
            roamSpeed = Range(StandLaw.StrollSlowest, StandLaw.StrollFastest) * ownPace;
            roamLeft = Mathf.Max(10f, 1.5f * across / roamSpeed + 4f);
            if (Verbose) Note?.Invoke($"roam: off to a spot {across:0.0} away ({Vector3.Distance(to, player):0.0} from you){(covered ? ", none in sight of the camera" : "")}");
            return true;
        }

        /// <summary>Nothing of the scene stands between the camera and her at <paramref name="at"/>, her chest
        /// <paramref name="up"/> over it: a house or a rock may cover a place that is inside the picture. What you hold
        /// before your lens does not.</summary>
        static bool InSight(FrameContext f, Vector3 at, float up)
        {
            var lens = f.Camera.transform.position;
            var way = at + Vector3.up * (up * f.Scale) - lens;
            return !BlockedPastHeld(f, lens, (HashSet<int> ignore, out RaycastHit hit) => Compat.Raycast(lens, way, way.magnitude, f.GroundMask, ignore, out hit));
        }

        internal delegate bool Cast(HashSet<int> ignore, out RaycastHit hit);

        /// <summary>Whether <paramref name="cast"/> meets something that is not in the player's hands
        /// (<see cref="Compat.Held"/>: a map, a passport before the lens is no wall).</summary>
        static bool BlockedPastHeld(FrameContext f, Vector3 lens, Cast cast) => BlockedPastHeld(f, lens, cast, out _);

        internal static bool BlockedPastHeld(FrameContext f, Vector3 lens, Cast cast, out RaycastHit hit)
        {
            hit = default;
            var held = f.Ignore;
            for (int i = 0; i < HeldAtMost; i++)
            {
                if (!cast(held, out hit)) return false;
                if (!Compat.Held(hit.collider, lens, RestLaw.HeldSize * f.Unit, RestLaw.HeldNear * f.Unit)) return true;
                held = held == f.Ignore ? (held == null ? new HashSet<int>() : new HashSet<int>(held)) : held;
                held.Add(hit.collider.GetInstanceID());
            }
            return true;
        }

        /// <summary>A stroll is due and you are away: now and then she sits down instead, by a wall or on
        /// open floor near you, or does something of her own where she stands (<see cref="RestLaw"/>). False: a stroll.</summary>
        bool PickRest(FrameContext f)
        {
            var s = f.Follow;
            var her = f.Her;
            bool framed = Framed(f, out var sees);
            switch (away.Pick(rng.NextDouble()))
            {
                case Pastime.Rest:
                    var you = f.Player.Value.Feet;
                    // (On something that moves, a ship, only where she stands: the wall would go on without her walk.)
                    if (her.Carrier != null)
                    {
                        if ((framed && !sees.Has(her.Position)) || !WallSpot.Room(f, feet, her.Position, her.Facing, f.Scale)) return false;
                        SitDown(f, RestLaw.Floor);
                    }
                    else
                    {
                        var lens = f.Camera.transform.position;
                        bool Seen(Vector3 at) => StandLaw.RestInPicture(lens.x, lens.z, you.x, you.z, her.Position.x, her.Position.z, at.x, at.z)
                            && (!framed || sees.Has(at));
                        bool looksOn = framed || StandLaw.Filmed(new Vector3(lens.x - you.x, 0, lens.z - you.z).magnitude);
                        bool Shown(Vector3 at) => !looksOn || InSight(f, at, StandLaw.ChestSitting);
                        bool Reach(Vector3 at) => Seen(at) && WalkableTo(f, feet, her.Position, at) && ClearTo(f, her.Position, at) && Shown(at);
                        bool ByWall() => WallSpot.Find(f, feet, her.Position, you, f.Scale, s.KeepDistance, RestLaw.Far, Range(0, 360f), rng.NextDouble(), Reach, out var spot)
                            && GoSit(spot, spot.Tall && rng.NextDouble() < RestLaw.LeanChance ? RestLaw.Lean : RestLaw.Wall);
                        bool lies = rng.NextDouble() < RestLaw.LieChance;
                        bool OnFloor() => (lies && FloorSpot(f, you, Seen, Shown, Reach, true, out var spot) && GoSit(spot, RestLaw.Lie))
                            || (FloorSpot(f, you, Seen, Shown, Reach, false, out spot) && GoSit(spot, RestLaw.Floor));
                        bool found = rng.NextDouble() < RestLaw.WallChance ? ByWall() || OnFloor() : OnFloor() || ByWall();
                        if (!found)
                        {
                            if (Verbose) Note?.Invoke("rest: nowhere to sit near you");
                            return false;
                        }
                    }
                    away.Began();
                    return true;
                case Pastime.Own:
                    if (FloorStands(her) && away.Visits(rng.NextDouble()))
                    {
                        if (LensSpot(f, out var before) && GoSit(before, RestLaw.Camera))
                        {
                            away.BeganOwn();
                            return true;
                        }
                        if (Verbose) Note?.Invoke("rest: no place before your lens now; later, from elsewhere");
                        return false;
                    }
                    if (framed && !sees.Has(her.Position)) return false; // (into your picture first)
                    away.BeganOwn();
                    f.Cues.Trigger(RestLaw.Play);
                    idleLeft = playing = RestLaw.PlayFor;
                    if (Verbose) Note?.Invoke($"rest: {RestLaw.Play} (you have been away {away.AwayFor:0} s)");
                    return true;
                default:
                    return false;
            }
        }

        float sunkFor, sunkLookIn;
        bool sunkSaid;

        /// <summary>Diagnostics: a floor is over her feet, by more than she steps up: she stands in it (the ground is
        /// looked for from a step over her feet down, so nothing lifts her out).</summary>
        void TellSunk(FrameContext f, float dt)
        {
            if ((sunkLookIn -= dt) > 0) return;
            sunkLookIn = 0.2f;
            var at = f.Her.Position;
            float top = 1.2f * f.Scale;
            if (!f.Her.Placed || feet.AirTime > 0 || !Compat.Raycast(at + Vector3.up * top, Vector3.down, top - StepUp, f.GroundMask, f.Ignore, out var over))
            {
                if (sunkSaid) Note?.Invoke($"in the floor: out of it after {sunkFor:0.0} s");
                sunkFor = 0;
                sunkSaid = false;
                return;
            }
            sunkFor += 0.2f;
            if (sunkSaid || sunkFor < 0.4f) return;
            sunkSaid = true;
            var on = feet.OnGround ? feet.Ground.collider : null;
            Note?.Invoke($"in the floor: '{over.collider.name}' (layer {LayerMask.LayerToName(over.collider.gameObject.layer)}) is {over.point.y - at.y:0.00} over her feet, which stand on '{(on != null ? on.name : "nothing")}'; you stand {f.Player.Value.Feet.y - at.y:0.00} over them; {mode} at ({at.x:0.0}, {at.y:0.0}, {at.z:0.0})");
        }

        /// <summary>Diagnostics: how much of the time you stood still she was off the picture, and for how long at once.</summary>
        void TellSeen(FrameContext f, float dt)
        {
            if (away.AwayFor < StandLaw.FramedAfter || !f.Her.Placed) { goneFor = 0; return; }
            stood += dt;
            bool off = OffPicture(f, out bool aside);
            if (off) unseen += dt;
            if (aside) sideways += dt;
            goneFor = off ? goneFor + dt : 0;
            goneMost = Mathf.Max(goneMost, goneFor);
            if ((seenNoteIn -= dt) > 0) return;
            seenNoteIn = 20f;
            Note?.Invoke($"seen: off your picture {100 * unseen / stood:0}% of the {stood:0} s you stood ({100 * sideways / stood:0}% to a side or behind, the rest over or under it), {goneMost:0} s at once at most; you look {Mathf.Asin(Mathf.Clamp(f.Camera.transform.forward.y, -1, 1)) * Mathf.Rad2Deg:0}° up now");
        }

        /// <summary>Her middle is off the camera's picture; <paramref name="aside"/>: to a side of it, or behind it.</summary>
        static bool OffPicture(FrameContext f, out bool aside)
        {
            var at = f.Camera.WorldToViewportPoint(f.Her.Position + Vector3.up * (0.9f * f.Scale));
            aside = at.z <= 0 || at.x < 0 || at.x > 1;
            return aside || at.y < 0 || at.y > 1;
        }

        /// <summary>What you see of the ground through your own eyes: from where, which way, how far to a side.</summary>
        struct Sees
        {
            public Vector3 Eye, View;
            public float Half, Edge;
            public bool Filmed;
            /// <summary>...she is out of it (<see cref="StandLaw.Outside"/>).</summary>
            public bool Lost(Vector3 at) => !StandLaw.InFrame(Eye.x, Eye.z, View.x, View.z, at.x, at.z, Edge);
            public bool Has(Vector3 at) => StandLaw.InFrame(Eye.x, Eye.z, View.x, View.z, at.x, at.z, Half);
        }

        /// <summary>You stand, your view still, and look through your own eyes: she keeps to what you see
        /// (<see cref="StandLaw.InFrame"/>). Filmed from behind you, <see cref="StandLaw.StrollInPicture"/> says it.</summary>
        bool Framed(FrameContext f, out Sees sees) => Watched(f, out sees) && !sees.Filmed;

        /// <summary>You have stood <see cref="StandLaw.FramedAfter"/>, your view still, whosever eyes it is from.</summary>
        bool Watched(FrameContext f, out Sees sees) => Stands(f, out sees) && away.AwayFor >= StandLaw.FramedAfter;

        /// <summary>You stand and do not look about, however short a while.</summary>
        bool Stands(FrameContext f, out Sees sees)
        {
            var lens = f.Camera.transform;
            var you = f.Player.Value.Feet;
            sees = new Sees { Eye = lens.position, View = Horizontal(lens.forward) };
            sees.Filmed = StandLaw.Filmed(new Vector3(sees.Eye.x - you.x, 0, sees.Eye.z - you.z).magnitude);
            sees.Half = sees.Filmed ? StandLaw.LensIn : StandLaw.Frame(f.Camera.fieldOfView, f.Camera.aspect);
            sees.Edge = StandLaw.Outside(sees.Half, f.Camera.fieldOfView, f.Camera.aspect);
            return away.AwayFor > 0 && sees.View != Vector3.zero;
        }

        /// <summary>She walks to <paramref name="spot"/> and rests there (<see cref="Rest"/>, once she is at it).</summary>
        bool GoSit(WallSpot spot, string token)
        {
            wall = spot;
            restToken = token;
            mode = Mode.Roam;
            headway.Reset();
            roamTo = spot.At;
            roamSpeed = Range(StandLaw.StrollSlowest, StandLaw.StrollFastest) * ownPace;
            roamLeft = RestLaw.Far / (StandLaw.StrollSlowest * ownPace) + 4f;
            if (Verbose) Note?.Invoke($"rest: you have been away {away.AwayFor:0} s; off to sit ({token})");
            return true;
        }

        /// <summary>Open floor to sit on, half turned to you, whichever way there is room for her legs: where she
        /// stands, else a spot near you she walks to; <paramref name="seen"/>: whether you see her at it (most are
        /// not such, filmed from behind you, so more are drawn); <paramref name="lying"/>: room to lie there.</summary>
        bool FloorSpot(FrameContext f, Vector3 you, System.Func<Vector3, bool> seen, System.Func<Vector3, bool> shown, System.Func<Vector3, bool> reach, bool lying, out WallSpot spot)
        {
            var her = f.Her.Position;
            var s = f.Follow;
            float near = Mathf.Max(s.KeepDistance * 1.2f, 1f), apart = new Vector3(her.x - you.x, 0, her.z - you.z).magnitude;
            spot = default;
            for (int i = 0, looked = 0; i <= FloorDraws && looked <= FloorLooks; i++)
            {
                var at = i == 0 ? her : you + Quaternion.AngleAxis(Range(0, 360f), Vector3.up) * Vector3.forward * Range(near, Mathf.Max(near + 1f, s.RoamRadius));
                if (!seen(at)) continue;
                looked++;
                // On the ground itself: where she stands is a little off it on a slope or a rug.
                if (!f.SupportBelow(new Vector3(at.x, her.y + 0.6f, at.z), 1.2f, feet.Radius, out var ground)) continue;
                at.y = ground.point.y;
                if (i == 0 ? !shown(at) : !StandLaw.StrollKeepsClear(StandLaw.Nearest(her.x, her.z, at.x, at.z, you.x, you.z), apart, s.KeepDistance) || !reach(at)) continue;
                var toYou = Horizontal(you - at);
                if (toYou == Vector3.zero) toYou = f.Her.Facing;
                float turn = Range(25f, 55f) * (rng.NextDouble() < 0.5 ? -1 : 1);
                foreach (float more in SitTurns)
                {
                    var facing = Quaternion.AngleAxis(turn * more, Vector3.up) * toYou;
                    if (!(lying ? WallSpot.RoomToLie(f, feet, at, facing, f.Scale) : WallSpot.Room(f, feet, at, facing, f.Scale))) continue;
                    spot = new WallSpot { At = at, Facing = facing };
                    return true;
                }
            }
            return false;
        }

        /// <summary>What she stands on stays where it is: the ground, or a floor that carries her and has stood a while
        /// (a ship that has landed). A place on one that goes on would be left behind on her way to it.</summary>
        bool FloorStands(Her her) => her.Carrier == null || floor.Stands;

        /// <summary>The place before your lens, facing it, when there is one: her ground there, she in the picture
        /// (<see cref="RestLaw.LensAway"/>), nothing between, and a straight way there that does not go through you.
        /// As near as she fits: she knocks at the glass, not at the air before it.</summary>
        bool LensSpot(FrameContext f, out WallSpot spot)
        {
            for (float near = RestLaw.LensOff; near < RestLaw.LensFar + 0.01f; near += RestLaw.LensStep)
                if (LensSpot(f, near, out spot)) return true;
            spot = default;
            return false;
        }

        bool LensSpot(FrameContext f, float near, out WallSpot spot)
        {
            spot = default;
            var lens = f.Camera.transform;
            var view = Horizontal(lens.forward);
            if (view == Vector3.zero) return false;
            var her = f.Her.Position;
            var you = f.Player.Value.Feet;
            var eye = lens.position;
            float pitch = Mathf.Asin(Mathf.Clamp(lens.forward.normalized.y, -1, 1)) * Mathf.Rad2Deg;
            // (its picture as it is drawn: a game may set it by hand, past Camera.fieldOfView)
            float zoom = f.Camera.orthographic ? 0 : Mathf.Abs(f.Camera.projectionMatrix.m11);
            float half = zoom > 0 ? Mathf.Atan(1f / zoom) * Mathf.Rad2Deg * RestLaw.LensPart : 0;
            float away = RestLaw.LensAway(eye.y - her.y, pitch, f.Scale, half, near);
            if (away <= 0) return false;
            var at = eye + view * away;
            if (!f.SupportBelow(new Vector3(at.x, her.y + 0.6f, at.z), 1.2f, feet.Radius, out var ground)) return false;
            at.y = ground.point.y;
            // The ground there may be a step from where she is now: the lens is as high as it is over THAT ground.
            float onIt = RestLaw.LensAway(eye.y - at.y, pitch, f.Scale, half, near);
            if (onIt <= 0) return false;
            if (Mathf.Abs(onIt - away) > 0.01f)
            {
                away = onIt;
                at = eye + view * away;
                if (!f.SupportBelow(new Vector3(at.x, her.y + 0.6f, at.z), 1.2f, feet.Radius, out ground)) return false;
                at.y = ground.point.y;
                // (no even ground between the two: not here)
                if (Mathf.Abs(RestLaw.LensAway(eye.y - at.y, pitch, f.Scale, half, near) - away) > 0.05f * f.Scale) return false;
            }
            // Out of your body, and no nearer it on the way than where she sets off or ends.
            float apart = new Vector3(her.x - you.x, 0, her.z - you.z).magnitude, there = new Vector3(at.x - you.x, 0, at.z - you.z).magnitude;
            if (there < 0.25f * f.Scale || StandLaw.Nearest(her.x, her.z, at.x, at.z, you.x, you.z) < Mathf.Min(apart, there) - 0.1f) return false;
            var face = at + Vector3.up * (1.2f * f.Scale) - eye;
            if (!WalkableTo(f, feet, her, at)) return false;
            // What you hold before your lens (a map, a passport) is neither a wall between you nor one in her way.
            if (BlockedPastHeld(f, eye, (HashSet<int> ignore, out RaycastHit hit) =>
                    Compat.Raycast(eye, face, face.magnitude, f.GroundMask, ignore, out hit) || !ClearTo(f, her, at, ignore, out hit))) return false;
            spot = new WallSpot { At = at, Facing = -view };
            if (Verbose) Note?.Invoke($"rest: before your lens, {away:0.00} off it: it is {eye.y - at.y:0.00} over her ground, looks {pitch:0}° up, {half:0}° of its picture below; her scale {f.Scale:0.00}");
            return true;
        }

        const int HeldAtMost = 12;

        const int FloorLooks = 16, FloorDraws = 80;
        static readonly float[] SitTurns = { 1f, -1f, 2.2f, -2.2f };

        /// <summary>Nothing her step would meet on the straight way to <paramref name="to"/>, short of the wall there.</summary>
        static bool ClearTo(FrameContext f, Vector3 from, Vector3 to) => ClearTo(f, from, to, f.Ignore, out _);

        static bool ClearTo(FrameContext f, Vector3 from, Vector3 to, HashSet<int> ignore, out RaycastHit hit)
        {
            hit = default;
            var d = to - from;
            float len = d.magnitude;
            return len < 1e-3f || !Compat.CapsuleCast(from + Vector3.up * (StepUp + Radius), from + Vector3.up * (Height - Radius), Radius, d / len, len, f.GroundMask, ignore, out hit);
        }

        void SitDown(FrameContext f, string token)
        {
            mode = Mode.Rest;
            rest = RestPhase.Down;
            restStill = 0;
            restToken = token;
            restLeft = token == RestLaw.Camera ? RestLaw.VisitFor : Range(RestLaw.Shortest, RestLaw.Longest);
            restCues = f.Cues;
            f.Cues.Trigger(token);
            if (Verbose) Note?.Invoke($"rest: {token} for {restLeft:0} s (you have been away {away.AwayFor:0} s)");
        }

        /// <summary>She is told to get up, once, when she sits: whatever ends a rest (you, its time, another brain, her puff).</summary>
        void GetUp()
        {
            restCues?.Trigger(RestLaw.End);
            restCues = null;
        }

        /// <summary>One frame of a rest: she steps back to the wall and turns her back to it, is down, gets up.
        /// <paramref name="leave"/>: you went off; <paramref name="atOnce"/>: you run.</summary>
        void Rest(FrameContext f, bool leave, bool atOnce, float dt)
        {
            var her = f.Her;
            var at = her.Position;
            gait.Stop();
            restLeft -= dt;
            // (at your lens she is in your way as soon as you are back)
            bool atLens = restToken == RestLaw.Camera, goesOff = leave;
            leave |= !atLens && outside; // (you have turned, and stand: she gets up and comes into your picture)
            leave |= atLens && (away.AwayFor < RestLaw.After || !FloorStands(her));
            if (rest == RestPhase.Back)
            {
                var to = wall.Value;
                at = Vector3.MoveTowards(at, new Vector3(to.At.x, at.y, to.At.z), 0.45f * dt);
                her.Facing = Vector3.RotateTowards(her.Facing, to.Facing, 2.8f * dt, 0f);
                bool there = new Vector3(to.At.x - at.x, 0, to.At.z - at.z).magnitude < 0.005f && Vector3.Angle(her.Facing, to.Facing) < 0.5f;
                restStill = there ? restStill + dt : 0;
                if (leave || restLeft <= 0) BeginIdle(lookAround: false);
                else if (restStill > RestLaw.Still) SitDown(f, restToken);
            }
            else if (rest == RestPhase.Down)
            {
                if (leave || restLeft <= 0)
                {
                    waving = RestLaw.WavesAt(restToken, away.AwayFor >= RestLaw.After, goesOff, f.CanWave);
                    if (waving)
                    {
                        restCues = null; // its end is said by the wave
                        f.Cues.Trigger(RestLaw.Back);
                        if (Verbose) Note?.Invoke("rest: you are back: she waves");
                    }
                    GetUp();
                    rest = RestPhase.Up;
                    restLeft = atOnce ? 0 : waving ? RestLaw.Waves : RestLaw.EndOf(restToken);
                }
            }
            else if (atOnce || restLeft <= 0 || (waving && goesOff))
            {
                BeginIdle(lookAround: true);
                if (atLens) idleLeft = 0.3f; // a stroll, out of your face
            }
            if (waving && rest == RestPhase.Up && mode == Mode.Rest)
            {
                // Her face to you while she waves: your view has turned since she came up to it.
                var to = Horizontal(f.Camera.transform.position - at);
                if (to != Vector3.zero) her.Facing = Vector3.RotateTowards(her.Facing, to, 2.8f * dt, 0f);
            }
            vel = (at - her.Position) / dt;
            her.Position = at;
            feet.Step(f, at);
            gait.Heading = Mathf.Atan2(her.Facing.z, her.Facing.x);
            turning = false;
            if (feet.AirTime > 0.2f && mode == Mode.Rest) BeginIdle(lookAround: false); // what she sat on is gone
        }

        /// <summary>How many ways to stroll spots are asked a pick at most (with a path hint).</summary>
        const int StrollAsks = 4;
        readonly System.Collections.Generic.List<Vector3> strollLegs = new System.Collections.Generic.List<Vector3>();

        /// <summary>Whether a stroll's way, <paramref name="legs"/> (corners, from her), keeps out of your personal
        /// space (<see cref="StandLaw.StrollKeepsClear"/>): <paramref name="startApart"/>, how far off you she sets
        /// off.</summary>
        static bool StrollKeepsClear(System.Collections.Generic.List<Vector3> legs, Vector3 you, float startApart, float keep)
        {
            for (int i = 1; i < legs.Count; i++)
                if (!StandLaw.StrollKeepsClear(StandLaw.Nearest(legs[i - 1].x, legs[i - 1].z, legs[i].x, legs[i].z, you.x, you.z), startApart, keep))
                    return false;
            return true;
        }

        /// <summary>Whether a stroll's way (its legs, from her) keeps off the camera (<see cref="StandLaw.StrollClearsLens"/>).</summary>
        static bool StrollClearsLens(System.Collections.Generic.List<Vector3> legs, Vector3 lens)
        {
            if (legs.Count == 0) return true;
            float apart = new Vector3(legs[0].x - lens.x, 0, legs[0].z - lens.z).magnitude;
            for (int i = 1; i < legs.Count; i++)
                if (!StandLaw.StrollClearsLens(StandLaw.Nearest(legs[i - 1].x, legs[i - 1].z, legs[i].x, legs[i].z, lens.x, lens.z), apart))
                    return false;
            return true;
        }

        /// <summary>The nearest body the physics moves her capsule meets walking <paramref name="legs"/> (corners,
        /// from her): walls and floors are the path's and the checks' before; such a body is in no path map.</summary>
        static bool MovingOnTheWay(FrameContext f, System.Collections.Generic.List<Vector3> legs, out RaycastHit hit)
        {
            hit = default;
            for (int i = 1; i < legs.Count; i++)
            {
                var a = legs[i - 1];
                var d = legs[i] - a;
                float len = d.magnitude;
                if (len < 1e-3f) continue;
                if (f.CapsuleCastMoving(a + Vector3.up * (StepUp + Radius), a + Vector3.up * (Height - Radius), Radius, d / len, len, out hit))
                    return true;
            }
            return false;
        }

        /// <summary>Whether the ground goes on from <paramref name="from"/> to <paramref name="to"/> in steps she
        /// walks: looked for every <see cref="PathEvery"/> m, never more than her step up above or her step down
        /// below the ground before it — under her foot as <paramref name="feet"/> will stand on it, so a crack
        /// between basalt columns is no drop (a thin ray falls into it).</summary>
        internal static bool WalkableTo(FrameContext f, Footing feet, Vector3 from, Vector3 to)
        {
            var flat = new Vector3(to.x - from.x, 0, to.z - from.z);
            int steps = Mathf.CeilToInt(flat.magnitude / PathEvery);
            float y = from.y;
            for (int i = 1; i <= steps; i++)
            {
                var at = from + flat * ((float)i / steps);
                if (!f.SupportBelow(new Vector3(at.x, y + feet.StepUp, at.z), feet.StepUp + feet.StepDown, feet.Radius, out var hit,
                        feet.SkipMovingBodies, feet.StepUp))
                    return false;
                y = hit.point.y;
            }
            return true;
        }

        Vector3 RoamVelocity(Her her, float dt)
        {
            roamLeft -= dt;
            var to = new Vector3(roamTo.x - her.Position.x, 0, roamTo.z - her.Position.z);
            float d = to.magnitude;
            if (d < 0.3f && wall.HasValue)
            {
                // At the wall: she steps back to it.
                mode = Mode.Rest;
                rest = RestPhase.Back;
                restLeft = 4f;
                return Vector3.zero;
            }
            if (d < 0.3f || roamLeft <= 0)
            {
                if (Verbose) Note?.Invoke(d < 0.3f ? "roam: there" : $"roam: given up {d:0.0} short (stuck or slow)");
                BeginIdle(lookAround: true, calm: true);
                return Vector3.zero;
            }
            return to / d * Mathf.Min(roamSpeed, gait.ArriveSpeed(d) + 0.2f);
        }

        float Range(float a, float b) => a + (float)rng.NextDouble() * (b - a);

        /// <summary>Move her capsule by <paramref name="step"/>, sliding along what it meets.</summary>
        Vector3 Slide(FrameContext f, Vector3 step)
        {
            var moved = Vector3.zero;
            var at = f.Her.Position;
            for (int i = 0; i < 2 && step.sqrMagnitude > 1e-8f; i++)
            {
                float len = step.magnitude;
                var dir = step / len;
                var p1 = at + moved + Vector3.up * (StepUp + Radius);
                var p2 = at + moved + Vector3.up * (Height - Radius);
                if (!f.CapsuleCast(p1, p2, Radius, dir, len + Skin, out var hit))
                    return moved + step;
                float free = Mathf.Max(0, hit.distance - Skin);
                stoppedBy = hit.collider;
                stoppedNormal = hit.normal;
                moved += dir * free;
                var n = new Vector3(hit.normal.x, 0, hit.normal.z);
                if (n.sqrMagnitude < 1e-6f) break;
                n.Normalize();
                var rest = step - dir * free;
                step = rest - n * Vector3.Dot(rest, n);
            }
            return moved;
        }

        /// <summary>A body the physics moves (a rigidbody that is not kinematic: a cart, a crate, a ragdoll) —
        /// the same test as the footing's skipMovingBodies, no game's names.</summary>
        static bool Moves(Collider c) => Compat.Moves(c);

        /// <summary>A step aside from the body that holds her up (<see cref="Detour"/>): along its face toward
        /// you first, else the other way; a way her capsule fits and ground she walks on. None free, or the
        /// hold-up's steps spent: she stays held up, and her puff comes as before.</summary>
        void StepAside(FrameContext f, Vector3 toYou)
        {
            if (detour.Spent || !Detour.Sides(stoppedNormal.x, stoppedNormal.z, toYou.x, toYou.z,
                    out float ax, out float az, out float bx, out float bz))
                return;
            var at = f.Her.Position;
            var p1 = at + Vector3.up * (StepUp + Radius);
            var p2 = at + Vector3.up * (Height - Radius);
            for (int i = 0; i < 2; i++)
            {
                var dir = i == 0 ? new Vector3(ax, 0, az) : new Vector3(bx, 0, bz);
                if (f.CapsuleCast(p1, p2, Radius, dir, Detour.Step, out _)) continue;
                if (!WalkableTo(f, feet, at, at + dir * Detour.Step)) continue;
                detour.Begin(dir.x, dir.z);
                paths.Reset();
                noAsideSaid = false;
                if (Verbose) Note?.Invoke($"detour: held up against {StoppedBy}, a body that moves; a step aside ({(i == 0 ? "toward you" : "the other way")})");
                return;
            }
            if (Verbose && !noAsideSaid) Note?.Invoke($"detour: held up against {StoppedBy}, a body that moves; no way aside");
            noAsideSaid = true;
        }

        /// <summary>What her step last met, for the log (a bush she should walk through shows its layer
        /// here: that layer leaves the integration's ground mask).</summary>
        string StoppedBy => stoppedBy == null ? "nothing"
            : $"'{stoppedBy.name}' (layer {LayerMask.LayerToName(stoppedBy.gameObject.layer)})";

        /// <summary>A spot near the player she can stand on (in front at a side first:
        /// <see cref="FrameContext.TrySpotNear"/>); the first time she waits for one, and only when there is none at
        /// all, the player's own feet (<see cref="ArriveLaw"/>). She arrives facing the player.</summary>
        void Teleport(FrameContext f, Vector3 target, Vector3 ahead)
        {
            bool again = f.Her.Placed, found = false;
            var at = target;
            foreach (var t in ArriveLaw.Tries(AppearsAt(f.Follow), f.Follow.KeepDistance, f.Wider, waited, again))
                if (found = f.SpotAt(target, ahead, t.Distance, out at, t.Behind)) break;
            if (!found && !ArriveLaw.Feet(waited, again, floorless))
            {
                if (Verbose && waited <= 0) Note?.Invoke("no room to appear near you: she waits for it");
                return;
            }
            if (!found) at = target;
            PutAt(f, at, target, ahead);
            // ...in a puff of smoke (raised before her new place goes out: the engine throws it where
            // the frame's placement puts her)
            f.Cues.Trigger("teleport_in");
            doneLeft = PuffDone;
        }

        /// <summary>How far from the player she appears.</summary>
        static float AppearsAt(FollowSettings s) =>
            Mathf.Max(s.KeepDistance * 1.3f, Mathf.Lerp(s.KeepDistance, s.FollowStart, 0.5f));

        /// <summary>
        /// Her stream is about to take shape: her unseen body is put on its side of the player, facing them, with a
        /// cut and no smoke; where she cannot stand there, at the spot she would appear at. False, and she is left
        /// where she is, when there is neither.
        /// </summary>
        bool PutAtHerStream(FrameContext f, Vector3 target, Vector3 ahead)
        {
            var s = f.Follow;
            var flies = Wire.Back(f.Gather.At.Value) - target;
            flies.y = 0;
            float off = flies.magnitude, distance = GatherLaw.Distance(off, s.KeepDistance, s.FollowStart);
            var at = target;
            // Right over you it has no side.
            bool there = off > 0.1f && (f.TrySpotToward(target, flies / off, distance, out at)
                || (f.Wider > 1 && f.TrySpotToward(target, flies / off, distance / f.Wider, out at)));
            if (!there && !f.TrySpotNear(target, ahead, AppearsAt(s), out at))
            {
                if (Verbose) Note?.Invoke("gather: nowhere to stand near you; she takes shape where she is");
                return false;
            }
            if (Verbose) Note?.Invoke($"gather: her stream {off:0.0} from you; put {Flat(at - target):0.0} from you, {(there ? "on its side" : "where she appears: no room on its side")}, {Flat(at - f.Her.Position):0.0} from where she was");
            // Her smoke's first half was out: this is its other half.
            bool vanishing = vanishLeft > 0;
            PutAt(f, at, target, ahead);
            if (vanishing)
            {
                f.Cues.Trigger("teleport_in");
                doneLeft = PuffDone;
            }
            return true;
        }

        static float Flat(Vector3 v) => new Vector2(v.x, v.z).magnitude;

        /// <summary>Put at a spot with a cut, standing, facing the player.</summary>
        void PutAt(FrameContext f, Vector3 at, Vector3 target, Vector3 ahead)
        {
            var her = f.Her;
            waited = floorless = 0;
            waitedAt = float.NegativeInfinity; // the next time is a new wait
            her.Position = at;
            var back = Horizontal(target - at);
            her.Facing = back == Vector3.zero ? ahead : back;
            her.Placed = true;
            her.Airborne = false;
            her.Cut(); // a jump, not a run: her hair does not fly from it
            vel = Vector3.zero;
            gait = Gait.Standing(her.Facing);
            headway.Reset();
            stoppedBy = null;
            feet.Reset();
            vanishLeft = 0;
            paths.Reset();
            BeginIdle(lookAround: false);
        }

        // The frame she last waited by Hold or Halt, whether that was a halt, and whether she is turning to what
        // she waits facing.
        int heldFrame = -10;
        bool halting, holdTurning;

        /// <summary><see cref="FrameContext.Hold"/>: stay put, obey gravity, turn toward a point.</summary>
        public void Hold(FrameContext f, Vector3 lookAt) => Wait(f, lookAt, halt: false);

        /// <summary><see cref="FrameContext.Halt"/>: as Hold, once she has come to a halt in her stride.</summary>
        public void Halt(FrameContext f, Vector3 lookAt) => Wait(f, lookAt, halt: true);

        void Wait(FrameContext f, Vector3 lookAt, bool halt)
        {
            float dt = Mathf.Min(f.DeltaTime, 0.1f);
            if (dt <= 0 || !f.Her.Placed) return;
            Shared?.StandUp();
            GetUp(); // sat down while you were away: what she waits for now is standing
            var her = f.Her;
            int frame = Time.frameCount;
            // Not a Step: the next Step sees the gap and reseeds what it knows of the player.
            if (!halt) gait.Stop();
            // Halting: her own gait the frame after she walked by it or halted by it, else the stride the frames
            // before left her in, whoever walked her.
            else if (frame != lastFrame + 1 && !(halting && frame == heldFrame + 1)) gait = Gait.Moving(f);
            halting = halt;
            heldFrame = frame;
            mode = Mode.Idle;
            var moved = Vector3.zero;
            if (gait.Speed > 0)
            {
                // A person stopping: her gait's brake, at once and kept (GaitLaw.Halt), heading kept — harder when
                // it would carry her well into your personal space (a brain halts her at its edge still walking:
                // GaitLaw.HaltShort), not stopped dead at it.
                var toYou = Vector3.zero;
                float flat = 0;
                if (f.Player is PlayerInfo p)
                {
                    toYou = new Vector3(p.Feet.x - her.Position.x, 0, p.Feet.z - her.Position.z);
                    flat = toYou.magnitude;
                    if (flat > 1e-3f) toYou /= flat;
                }
                float closing = 0, room = flat - f.Follow.KeepDistance;
                if (f.Player is PlayerInfo)
                {
                    var v = gait.Velocity;
                    GaitLaw.Ahead(-toYou.x * flat, -toYou.z * flat, v.x, v.z, f.Follow.KeepDistance, out closing, out room);
                }
                GaitLaw.HaltShort(ref gait.Speed, ref gait.Change, Mathf.Max(0, closing), room, dt);
                var step = gait.Velocity * dt;
                moved = Slide(f, step);
                // Never more than a little into your personal space...
                float nearer = Vector3.Dot(new Vector3(moved.x, 0, moved.z), toYou);
                if (f.Player is PlayerInfo && flat < f.Follow.KeepDistance - GaitLaw.SpaceGive && nearer > 0) moved -= toYou * nearer;
                // ...and never off the ground she stands on (a stair's edge, a drop, a grating's rim): the footing
                // check her strolls are picked by. Where it ends she stops, there.
                if (moved.sqrMagnitude > 1e-8f && !WalkableTo(f, feet, her.Position, her.Position + moved))
                {
                    moved = Vector3.zero;
                    gait.Stop();
                }
                // Up against a wall her stride is the wall's.
                Headway.Lean(ref gait.Speed, ref gait.Change, step.magnitude, new Vector3(moved.x, 0, moved.z).magnitude, dt);
                her.Position += moved;
            }
            vel = new Vector3(moved.x / dt, 0, moved.z / dt);
            feet.Step(f, her.Position);
            // Still halting, she looks the way she goes (she slid on sideways for up to 2 s when nothing turned her);
            // standing, she turns to what she waits facing once it is over 20° off, and all the way round:
            // stopping at 20° had her turn again at its every step.
            if (gait.Speed > 0.3f) her.Facing = Vector3.RotateTowards(her.Facing, gait.Direction, 4.7f * dt, 0f);
            var face = lookAt - her.Position;
            face.y = 0;
            if (gait.Speed > 0.3f || face.sqrMagnitude <= 1e-4f) holdTurning = false;
            else
            {
                float off = Vector3.Angle(her.Facing, face);
                if (!holdTurning && off > 20f) holdTurning = true;
                else if (holdTurning && off < 3f) holdTurning = false;
            }
            if (holdTurning) her.Facing = Vector3.RotateTowards(her.Facing, face.normalized, 4.7f * dt, 0f);
        }

        void Reseed(FrameContext f)
        {
            // Halting the frame before (FrameContext.Halt), her own gait is her stride.
            bool halted = halting && Time.frameCount == heldFrame + 1;
            havePlayer = false;
            paths.Reset();
            detour.Reset(); // ...and so is a step aside: another brain had her
            playerVel = Vector3.zero;
            walking = 0;
            // ...and so is her fall: the other brain put her where she is.
            feet.Reset();
            // ...and so is how held up she was: another brain's frames are no part of her walk.
            headway.Reset();
            // Her stride is not: she carries on in the one the frames before left her in, whoever walked her
            // (Gait.Moving; standing after a cut, a placement or a gap). A dead stop here stopped her from 3 units/s
            // and set her off again from nothing (R.E.P.O.: a walk back handed over 3.5 m from you).
            if (!halted) gait = Gait.Moving(f);
            vel = gait.Velocity;
            // Taken over walking your way, she goes on with you: slowing in her stride into where she stops by you,
            // or walking on beside you. Walking away (she led you, went for something), she halts in her stride
            // where she is: standing, she wants to go nowhere, and her gait brakes.
            var toYou = f.Player.Value.Feet - f.Her.Position;
            bool yourWay = toYou.x * gait.Direction.x + toYou.z * gait.Direction.z > 0;
            if (gait.Speed > Walking && yourWay) StartFollow(f.Follow, $"taken over walking your way at {gait.Speed:0.0}");
            // Standing already, she keeps her countdown to a stroll: a brain that takes a frame now
            // and then must not keep her from ever roaming.
            else if (mode != Mode.Idle) BeginIdle(lookAround: false);
        }

        /// <summary>Shared with <see cref="DefaultPlayer"/>: an object's forward, flattened (zero
        /// when it points straight up/down — the caller falls back to the camera's).</summary>
        internal static Vector3 Horizontal(Vector3 v)
        {
            v.y = 0;
            return v.sqrMagnitude > 1e-6f ? v.normalized : Vector3.zero;
        }
    }
}
