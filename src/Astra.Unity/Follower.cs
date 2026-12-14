// SPDX-License-Identifier: MIT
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
    /// her and a third-person camera looks through her; she paces you instead of chasing a point;</item>
    /// <item>she never comes closer than <see cref="FollowSettings.KeepDistance"/> on her own;</item>
    /// <item>she slides along walls, steps up and down, falls off ledges, and appears near you (in
    /// front of you at a side first) when you are far or she is stuck.</item>
    /// </list>
    /// Why (the owner, PEAK, 2026-12-02): she used to keep a spot a step behind and beside you that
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
        /// her speed and heading twitch beside you (the owner, Cyberpunk, 2026-12-06: «когда она бежит
        /// рядом — её заметно потрясывает»).</summary>
        const float PaceTau = 0.35f;
        /// <summary>Your position as she walks with you: led by your eased pace, a body's centimetre
        /// jitter eased out (her place beside you swung with it).</summary>
        const float SeeTau = 0.2f;
        /// <summary>You run off (units/s): she comes along at once, not only once you are FollowStart away.</summary>
        const float RunOff = 2.5f;
        /// <summary>Behind her place beside you she goes this much faster per unit — by at most
        /// 0.6 + 25 % of your pace + 0.06 per unit past 3 (2 at most): a brisk walk after a walker, a
        /// jog after a runner, never a sprint to your heels.</summary>
        const float CatchUp = 0.5f, CatchUpBase = 0.6f, CatchUpPerPace = 0.25f, CatchUpPerUnit = 0.06f, CatchUpTop = 2f;
        /// <summary>You stopped: she walks up at 1.2, a little faster the further she is, a jog at most.</summary>
        const float WalkUp = 1.2f, WalkUpPerUnit = 0.35f, WalkUpTop = 3.8f;
        /// <summary>A teleport in a PUFF OF SMOKE (the owner, 2026-12-06: «когда она телепортируется,
        /// она должна делать это с анимацией дымка, которую мы используем при переодевании … с места
        /// исчезновения взрыв дыма и в месте появления»): she vanishes in a puff where she stands
        /// (<c>teleport_out</c>), and this long after she is put near you in another
        /// (<c>teleport_in</c>) — the dress smoke's own swap lead; PuffDone later <c>teleport_done</c>
        /// lets it go. Her animation set throws the smoke (astra-companion's teleport rows).</summary>
        const float Vanish = 0.12f, PuffDone = 1f;
        /// <summary>She means to go once she wants this fast.</summary>
        const float SetOff = 0.05f;

        enum Mode { Idle, Follow, Roam }

        // Randomness that never touches UnityEngine.Random: a game may seed and replay that one.
        readonly System.Random rng = new System.Random();

        Mode mode;
        Vector3 vel;
        bool havePlayer;
        float walking;
        // Her height: on the ground under her foot (a crack between basalt columns is no hole: PEAK,
        // 2026-12-12), falling past a step down; with nothing below at all she falls (and is put near you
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
        // at 120 FPS read as walking, and she never thought you stood still (2026-12-02).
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

        // Idle: how long until she roams; how long she keeps looking where she looked.
        float idleLeft = 3f, lookAroundLeft;
        bool turning;
        // Roam: where to, how fast, for how long at most.
        Vector3 roamTo;
        float roamSpeed, roamLeft;
        // Follow: the place beside you she keeps (angle off your heading, distance, which side),
        // re-picked every few seconds so she drifts ahead and back like someone walking with you.
        float tripAngle, tripDistance, tripLeft, side = 1;
        // Your pace eased (PaceTau) and your position as she walks with you (SeeTau).
        Vector3 paceVel, seen;
        // Her gait: her travel heading, her speed and how fast it changes.
        Gait gait;
        // A teleport under way: vanishing in her puff, then how long until teleport_done.
        float vanishLeft, doneLeft;
        // Her way round walls and through doors, when the integration gave a path hint (PathSteer), and round a
        // body the physics moves that stands on it (a cart: the path map leaves it out; BodyRound), which is no
        // step for her either.
        readonly BodyRound bodyRound;
        readonly PathSteer paths;

        internal FollowBrain()
        {
            bodyRound = new BodyRound { Radius = Radius, Height = Height, Feet = feet };
            paths = new PathSteer(bodyRound);
        }

        public void Step(FrameContext f)
        {
            float dt = Mathf.Min(f.DeltaTime, 0.1f);
            if (dt <= 0 || f.Player == null) return;
            // Skipped for a frame or more (an integration's brain had her — a climb, a leap)? What
            // it remembers is stale: the player's "speed" would be a whole climb in one frame.
            if (Time.frameCount != lastFrame + 1) Reseed();
            lastFrame = Time.frameCount;
            var her = f.Her;
            // On a moving floor her steps say nothing of being held up (Headway.On).
            headway.On(her.Carrier != null ? her.Carrier.GetInstanceID() : 0, f.Carried != Vector3.zero);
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

            if (doneLeft > 0 && (doneLeft -= dt) <= 0) f.Cues.Trigger("teleport_done");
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
                Teleport(f, target, ahead); // she appears in her puff
                return;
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
            bool noWay = mode == Mode.Follow && paths.NoWayFor > PathLaw.NoWayFor && headway.HeldUp(Headway.NoWayAfter);
            float round = mode == Mode.Follow && paths.Bent ? paths.Remaining(her.Position) : 0;
            if (flat > s.TeleportDistance || Mathf.Abs(toPlayer.y) > s.TeleportDistance
                || (player.Grounded && Mathf.Abs(toPlayer.y) > 8f) || stuck || feet.AirTime > 3f
                || noWay || round > PathLaw.LongerThan * s.TeleportDistance)
            {
                if (Verbose) Note?.Invoke($"teleport: you {flat:0.0} away{(round > 0 ? $" ({round:0.0} round)" : "")}, {(stuck ? $"held up (her steps got her {got:0.0} of {stepped:0.0} in {heldFor:0.0} s, against {StoppedBy}), " : "")}in the air {feet.AirTime:0.0} s{(noWay ? $", no way for {paths.NoWayFor:0.0} s" : "")}");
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
            float leash = Mathf.Max(s.FollowStart, s.RoamRadius + 1f);
            if (mode != Mode.Follow && (runsOff || flat > (goingAway ? s.FollowStart : leash))) StartFollow(s);
            // Standing near you only through a wall (the way round past where she would set off): she comes
            // round, rather than wait there until you walk off (live check 2026-12-12).
            else if (mode == Mode.Idle && paths.FartherRound(f, her.Position, target, flat, s.FollowStart, dt, Verbose ? Note : null))
                StartFollow(s);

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
                    break;
                case Mode.Roam:
                    want = RoamVelocity(her, dt);
                    want = paths.Steer(f, her.Position, roamTo, want, gait.Speed, dt, Verbose ? Note : null);
                    // No way to the stroll's spot, or a long way round to it: the stroll ends.
                    if (paths.NoWayFor > 0 || (paths.Bent && PathLaw.StrollTooFarRound(paths.Remaining(her.Position),
                            new Vector3(roamTo.x - her.Position.x, 0, roamTo.z - her.Position.z).magnitude)))
                        roamLeft = Mathf.Min(roamLeft, 0.4f);
                    break;
                default:
                    Idle(f, pace, dt);
                    break;
            }
            // Inside your personal space she never heads toward you, whatever she is doing. Following a way
            // round a wall, how near she is is that way's length: by a thin wall the straight line was
            // under KeepDistance and stripped the path's step toward the door (ea's review of #20).
            var towardYou = flatToPlayer / Mathf.Max(flat, 1e-3f);
            float personal = mode == Mode.Follow && paths.Bent ? Mathf.Max(flat, paths.Remaining(her.Position)) : flat;
            float closer = Vector3.Dot(want, towardYou);
            if (personal < s.KeepDistance && closer > 0) want -= towardYou * closer;

            // Standing with nowhere to go, her heading is the way she faces: she sets off from there,
            // turning on the spot first (taken again every frame she meant to go, a stroll behind her
            // never started: 7 of 60, 2026-12-06).
            float wantFlat = new Vector3(want.x, 0, want.z).magnitude;
            if (gait.Speed < 0.05f && wantFlat <= SetOff) gait.Heading = Mathf.Atan2(her.Facing.z, her.Facing.x);
            gait.Step(want, dt);
            var horizontal = gait.Velocity;
            var moved = Slide(f, horizontal * dt);
            // Not up onto a cart or a crate from the floor: it is no step (a cart's top at a truck's door was one, and
            // she walked up onto it and over). It holds her up as a wall would: she goes round it, or steps aside, or
            // is put past it in her puff.
            if (moved.x * moved.x + moved.z * moved.z > 1e-8f
                && !bodyRound.StepsOnto(f, her.Position, her.Position + moved, feet.OnGround ? feet.Ground.rigidbody : null, out var onto))
            {
                stoppedBy = onto;
                stoppedNormal = -new Vector3(moved.x, 0, moved.z).normalized;
                moved = Vector3.zero;
            }
            // How far her step got her: after the colliders, before what she gives up on purpose below.
            headway.Add(dt, wantFlat, horizontal.x * dt, horizontal.z * dt, moved.x, moved.z);
            // ...and no step of hers takes her nearer you in it (her gait may still be turning away).
            float nearer = Vector3.Dot(new Vector3(moved.x, 0, moved.z), towardYou);
            if (personal < s.KeepDistance && nearer > 0)
            {
                moved -= towardYou * nearer;
                gait.Speed = new Vector3(moved.x, 0, moved.z).magnitude / dt;
                gait.Change = Mathf.Min(gait.Change, 0);
            }
            // Up against a wall her stride is the wall's: no speed builds up into it.
            Headway.Lean(ref gait.Speed, ref gait.Change, horizontal.magnitude * dt, new Vector3(moved.x, 0, moved.z).magnitude, dt);
            // Held up while strolling: the stroll ends (while following: her puff, above). Verbose says what
            // she met: a stroll that ends at once, again and again, is a collider of the ground mask she
            // should walk through (PEAK's self-check, 2026-12-12: 9 strolls of 34 ended so, no culprit seen).
            if (mode == Mode.Roam && roamLeft > 0.4f && headway.HeldUp(Headway.StrollEndsAfter, out float rFor, out float rStepped, out float rGot))
            {
                roamLeft = 0.4f;
                if (Verbose) Note?.Invoke($"roam: held up (her steps got her {rGot:0.00} of {rStepped:0.00} in {rFor:0.0} s, against {StoppedBy}); the stroll ends");
            }
            // Getting under half her steps' way for a second or more: say so, before any puff.
            if (Verbose && mode == Mode.Follow && heldFor >= 1f && Headway.Stepping(stepped, heldFor) && got < 0.5f * stepped && (heldNoteIn -= dt) <= 0)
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
            // stopping AT 35° made her twitch left and right when you stood at her (PEAK,
            // 2026-12-02). After a stroll she looks around a moment first, unless you are near.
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
            else
            {
                float off = Vector3.Angle(her.Facing, face);
                if (!turning && off > (near ? 12f : 35f) && lookAroundLeft <= 0) turning = true;
                else if (turning && off < 3f) turning = false;
            }
            if (face.sqrMagnitude > 1e-4f && (going > 0.3f || settingOff || turning))
                her.Facing = Vector3.RotateTowards(her.Facing, face.normalized, (near ? 3.5f : 4.7f) * dt, 0f);

            if (Verbose && (statusIn -= dt) <= 0)
            {
                statusIn = 5f;
                Note?.Invoke($"{mode}: you {flat:0.0} away, your pace {pace:0.00}, {(feet.AirTime > 0 ? $"in the air {feet.AirTime:0.0} s" : "on the ground")}, roams in {Mathf.Max(0, idleLeft):0.0} s (RoamRadius {s.RoamRadius:0.#})");
            }
        }

        void StartFollow(FollowSettings s)
        {
            if (Verbose) Note?.Invoke($"follow: you went off ({mode})");
            mode = Mode.Follow;
            // A stroll's way (and its no-way, and how held up she was on it) is not the way to you: asked
            // afresh this frame.
            paths.Reset();
            headway.Reset();
            PickTrip(s);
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
                // her place beside you while you walked, and through the wall she was "near" (2026-12-12).
                float away = paths.Away(f, at, target, flat, Verbose ? Note : null);
                if (away <= stopAt)
                {
                    BeginIdle(lookAround: false);
                    return Vector3.zero;
                }
                float left = away - stopAt;
                float sp = Mathf.Min(WalkUpTop, WalkUp + Mathf.Max(0, left - 1f) * WalkUpPerUnit, s.MaxSpeed);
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
            var spot = seen + Quaternion.AngleAxis(side * tripAngle, Vector3.up) * dir * tripDistance;
            aim = spot;
            var toSpot = spot - (target - flatToPlayer);
            toSpot.y = 0;
            float along = Vector3.Dot(toSpot, dir), across = Vector3.Dot(toSpot, right);
            float most = Mathf.Min(CatchUpTop, CatchUpBase + CatchUpPerPace * eased + CatchUpPerUnit * Mathf.Max(0, along - 3f));
            float forward = Mathf.Max(0, eased + Mathf.Clamp(along * CatchUp, -0.4f * eased, most));
            float sideways = Mathf.Clamp(across * 0.8f, -Mathf.Max(0.8f, 0.5f * eased), Mathf.Max(0.8f, 0.5f * eased));
            var want = dir * forward + right * sideways;
            // Never faster than her top speed — unless you are: then a little faster than you, so you
            // do not leave her behind for good (a horse, a car: she is put near you in her puff).
            return Vector3.ClampMagnitude(want, Mathf.Max(s.MaxSpeed, Mathf.Min(eased + 1f, s.MaxSpeed * 1.25f)));
        }

        void Idle(FrameContext f, float pace, float dt)
        {
            lookAroundLeft -= dt;
            if (f.Follow.RoamRadius <= 0 || feet.AirTime > 0) return;
            // Roam only while you stand about: you walking within her leash is no time to wander.
            if (pace > Walking) idleLeft = Mathf.Max(idleLeft, 1.5f);
            idleLeft -= dt;
            if (idleLeft > 0) return;
            if (PickRoam(f))
            {
                mode = Mode.Roam;
                headway.Reset();
            }
            else idleLeft = Range(1f, 2.5f);
        }

        void BeginIdle(bool lookAround)
        {
            mode = Mode.Idle;
            paths.Reset();
            headway.Reset();
            detour.Reset();
            noAsideSaid = false;
            turning = false;
            idleLeft = Range(3f, 8f);
            lookAroundLeft = lookAround ? Range(0.8f, 2.5f) : 0;
        }

        /// <summary>A spot to stroll to: around you, out of your personal space, within
        /// RoamRadius, more often where you are looking; ground she can walk to (no steeper than
        /// about 30° from where she stands — a mountain is a slope; nothing solid between).</summary>
        bool PickRoam(FrameContext f)
        {
            var s = f.Follow;
            var her = f.Her.Position;
            var player = f.Player.Value.Feet;
            var look = Horizontal(f.Camera.transform.forward);
            if (look == Vector3.zero) look = Vector3.forward;
            float near = Mathf.Max(s.KeepDistance * 1.2f, 1f);
            if (s.RoamRadius <= near) return false;
            int tooNear = 0, noGround = 0, steep = 0, blocked = 0, uneven = 0, drop = 0, noWay = 0, moving = 0, asks = 0;
            for (int i = 0; i < 12; i++)
            {
                float angle = rng.NextDouble() < 0.6 ? Range(-75f, 75f) : Range(-180f, 180f);
                var dir = Quaternion.AngleAxis(angle, Vector3.up) * look;
                var at = player + dir * Range(near, s.RoamRadius);
                float across = new Vector3(at.x - her.x, 0, at.z - her.z).magnitude;
                if (across < 1.5f) { tooNear++; continue; }
                // The ground is looked for over the height a 30° slope climbs on the way there.
                float rise = Mathf.Max(1.2f, across * 0.6f);
                var above = new Vector3(at.x, her.y + rise + 0.5f, at.z);
                if (!f.GroundBelow(above, 2 * rise + 0.5f, out var ground)) { noGround++; continue; }
                if (Mathf.Abs(ground.point.y - her.y) > rise) { steep++; continue; }
                // Ground she can stand on wherever she stops near it (her gait halts within ArrivedWithin of
                // it): no higher ground around it than under it — a spot over a crack between basalt columns,
                // or at a step's foot, is not one (PEAK, 2026-12-12: she fell in and was put back in her puff).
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
                // is in sight and within the slope, and she walked off its edge to it and fell (PEAK, 2026-12-13).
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
                roamTo = ground.point;
                roamSpeed = Range(1.1f, 1.9f);
                roamLeft = 10f;
                if (Verbose) Note?.Invoke($"roam: off to a spot {across:0.0} away ({Vector3.Distance(roamTo, player):0.0} from you)");
                return true;
            }
            if (Verbose && (failNoteIn -= 1) <= 0)
            {
                failNoteIn = 3;
                Note?.Invoke($"roam: no spot in 12 tries ({tooNear} too near her, {noGround} no ground, {steep} too steep, {uneven} uneven, {blocked} blocked, {drop} a drop on the way, {noWay} no way, {moving} a moving body on the way{(asks > StrollAsks ? $", {StrollAsks} ways asked" : "")})");
            }
            return false;
        }

        /// <summary>How many ways to stroll spots are asked a pick at most (with a path hint).</summary>
        const int StrollAsks = 4;
        readonly System.Collections.Generic.List<Vector3> strollLegs = new System.Collections.Generic.List<Vector3>();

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
        static bool WalkableTo(FrameContext f, Footing feet, Vector3 from, Vector3 to)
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
            if (d < 0.3f || roamLeft <= 0)
            {
                if (Verbose) Note?.Invoke(d < 0.3f ? "roam: there" : $"roam: given up {d:0.0} short (stuck or slow)");
                BeginIdle(lookAround: true);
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
        static bool Moves(Collider c)
        {
            var body = c != null ? c.attachedRigidbody : null;
            return body != null && !body.isKinematic;
        }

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
        /// <see cref="FrameContext.TrySpotNear"/>); only when there is none at all, the player's own
        /// feet. She arrives facing the player.</summary>
        void Teleport(FrameContext f, Vector3 target, Vector3 ahead)
        {
            var her = f.Her;
            var s = f.Follow;
            float distance = Mathf.Max(s.KeepDistance * 1.3f, Mathf.Lerp(s.KeepDistance, s.FollowStart, 0.5f));
            f.TrySpotNear(target, ahead, distance, out var at);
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
            // ...in a puff of smoke (raised before her new place goes out: the engine throws it where
            // the frame's placement puts her)
            f.Cues.Trigger("teleport_in");
            doneLeft = PuffDone;
        }

        /// <summary><see cref="FrameContext.Hold"/>: stay put, obey gravity, turn toward a point.</summary>
        public void Hold(FrameContext f, Vector3 lookAt)
        {
            float dt = Mathf.Min(f.DeltaTime, 0.1f);
            if (dt <= 0 || !f.Her.Placed) return;
            // Not a Step: the next Step sees the gap and reseeds what it knows of the player.
            vel.x = vel.z = 0;
            gait.Stop();
            mode = Mode.Idle;
            feet.Step(f, f.Her.Position);
            var face = lookAt - f.Her.Position;
            face.y = 0;
            if (face.sqrMagnitude > 1e-4f && Vector3.Angle(f.Her.Facing, face) > 20f)
                f.Her.Facing = Vector3.RotateTowards(f.Her.Facing, face.normalized, 4.7f * dt, 0f);
        }

        void Reseed()
        {
            havePlayer = false;
            paths.Reset();
            detour.Reset(); // ...and so is a step aside: another brain had her
            playerVel = Vector3.zero;
            walking = 0;
            // ...and so is her fall: the other brain put her where she is.
            feet.Reset();
            // ...and so is how held up she was: another brain's frames are no part of her walk.
            headway.Reset();
            vel.x = vel.z = 0;
            gait.Stop();
            // Standing already, she keeps her countdown to a stroll: a brain that takes a frame now
            // and then must not keep her from ever roaming.
            if (mode != Mode.Idle) BeginIdle(lookAround: false);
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
