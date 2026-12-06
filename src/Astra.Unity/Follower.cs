// SPDX-License-Identifier: MIT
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
        const float Gravity = 9.81f;
        const float Radius = 0.25f;
        const float Height = 1.6f;
        const float StepUp = 0.45f;   // her capsule starts this high, so a stair or a kerb never blocks her
        const float StepDown = 0.6f;  // she follows the ground this far down before she counts as falling
        const float Skin = 0.02f;
        /// <summary>The player counts as going somewhere above this pace (units per second)…</summary>
        const float Walking = 0.8f;
        /// <summary>…held this long (a step aside or a turn on the spot is not a walk).</summary>
        const float WalkingFor = 0.35f;

        // Her GAIT: how a person speeds up, slows down and turns — the same in every game
        // (astra-reshade's runners/redengine/common/follow.hpp, its runners/unreal AstraUE). The owner,
        // 2026-12-06: «разгоняется она очень не естественно, вместо того чтобы плавно разгоняться
        // когда отстаёт, она делает это очень быстро, лишь бы как можно скорее догнать … слишком
        // большую скорость развивает, и это касается всех игр» — her velocity eased toward yours plus
        // 1.2× the gap at 10 units/s², which took her from a stand to MaxSpeed in 0.7 s.
        /// <summary>Speeding up at most: 1.5 + 0.22 per unit/s of the speed she is after, 3 at most
        /// (a walk picks up gently, a sprint after a runner harder).</summary>
        const float Accel = 1.5f, AccelPer = 0.22f, AccelTop = 3f;
        /// <summary>Slowing down at most (a person stops quicker than she sets off).</summary>
        const float Brake = 4.5f;
        /// <summary>How fast that change comes in: gently as she sets off (no jolt), quicker into a stop.</summary>
        const float JerkUp = 8f, JerkDown = 15f;
        /// <summary>The speed she wants is closed over about this long.</summary>
        const float SpeedTau = 0.6f;
        /// <summary>A turn at speed is an arc: her heading turns at most Lateral / speed, TurnMax from a
        /// stand (radians per second).</summary>
        const float Lateral = 4f, TurnMax = 4f;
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
        /// <summary>She slows into where she stops, gently, from this far ahead (units/s²).</summary>
        const float Arrive = 1.5f;
        /// <summary>A teleport in a PUFF OF SMOKE (the owner, 2026-12-06: «когда она телепортируется,
        /// она должна делать это с анимацией дымка, которую мы используем при переодевании … с места
        /// исчезновения взрыв дыма и в месте появления»): she vanishes in a puff where she stands
        /// (<c>teleport_out</c>), and this long after she is put near you in another
        /// (<c>teleport_in</c>) — the dress smoke's own swap lead; PuffDone later <c>teleport_done</c>
        /// lets it go. Her animation set throws the smoke (astra-companion's teleport rows).</summary>
        const float Vanish = 0.12f, PuffDone = 1f;
        /// <summary>She means to go once she wants this fast; wanting to stand, she stops below StopSnap
        /// (the ramp's tail alone crept on at millimetres a second for seconds).</summary>
        const float SetOff = 0.05f, StopSnap = 0.02f;

        enum Mode { Idle, Follow, Roam }

        // Randomness that never touches UnityEngine.Random: a game may seed and replay that one.
        readonly System.Random rng = new System.Random();

        Mode mode;
        Vector3 vel;
        bool havePlayer;
        float airTime, stuckTime, walking;
        // The player's velocity, from where the feet were at least SampleEvery ago — never frame to
        // frame: a physics-driven body (PEAK's ragdoll scouts) jitters by centimetres a frame, which
        // at 120 FPS read as walking, and she never thought you stood still (2026-12-02).
        const float SampleEvery = 0.15f;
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
        // Her gait: her travel heading (radians, from +x toward +z), her speed and how fast it changes.
        float heading, speed, acc;
        // A teleport under way: vanishing in her puff, then how long until teleport_done.
        float vanishLeft, doneLeft;

        public void Step(FrameContext f)
        {
            float dt = Mathf.Min(f.DeltaTime, 0.1f);
            if (dt <= 0 || f.Player == null) return;
            // Skipped for a frame or more (an integration's brain had her — a climb, a leap)? What
            // it remembers is stale: the player's "speed" would be a whole climb in one frame.
            if (Time.frameCount != lastFrame + 1) Reseed();
            lastFrame = Time.frameCount;
            var her = f.Her;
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
                speed = acc = 0;
                Ground(f, dt);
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
            if (flat > s.TeleportDistance || Mathf.Abs(toPlayer.y) > s.TeleportDistance
                || (player.Grounded && Mathf.Abs(toPlayer.y) > 8f) || stuckTime > 2f || airTime > 3f)
            {
                if (Verbose) Note?.Invoke($"teleport: you {flat:0.0} away, stuck {stuckTime:0.0} s, in the air {airTime:0.0} s");
                f.Cues.Trigger("teleport_out");
                vanishLeft = Vanish;
                doneLeft = 0; // an arrival still settling: its teleport_done would cut this puff short
                vel.x = vel.z = 0;
                speed = acc = 0;
                return;
            }

            // She comes along when you WALK AWAY past FollowStart; while you stand she may be as far
            // as her roaming takes her (plus a step) before she comes back.
            bool goingAway = walking > WalkingFor && Vector3.Dot(moving, flatToPlayer) > 0;
            bool runsOff = goingAway && paceVel.magnitude > RunOff;
            float leash = Mathf.Max(s.FollowStart, s.RoamRadius + 1f);
            if (mode != Mode.Follow && (runsOff || flat > (goingAway ? s.FollowStart : leash))) StartFollow(s);

            var want = Vector3.zero;
            switch (mode)
            {
                case Mode.Follow:
                    want = FollowVelocity(s, target, pace, flatToPlayer, flat, dt);
                    break;
                case Mode.Roam:
                    want = RoamVelocity(her, dt);
                    break;
                default:
                    Idle(f, pace, dt);
                    break;
            }
            // Inside your personal space she never heads toward you, whatever she is doing.
            var towardYou = flatToPlayer / Mathf.Max(flat, 1e-3f);
            float closer = Vector3.Dot(want, towardYou);
            if (flat < s.KeepDistance && closer > 0) want -= towardYou * closer;

            // Standing with nowhere to go, her heading is the way she faces: she sets off from there,
            // turning on the spot first (taken again every frame she meant to go, a stroll behind her
            // never started: 7 of 60, 2026-12-06).
            float wantFlat = new Vector3(want.x, 0, want.z).magnitude;
            if (speed < 0.05f && wantFlat <= SetOff) heading = Mathf.Atan2(her.Facing.z, her.Facing.x);
            Gait(want, dt);
            var horizontal = new Vector3(Mathf.Cos(heading), 0, Mathf.Sin(heading)) * speed;
            var moved = Slide(f, horizontal * dt);
            // ...and no step of hers takes her nearer you in it (her gait may still be turning away).
            float nearer = Vector3.Dot(new Vector3(moved.x, 0, moved.z), towardYou);
            if (flat < s.KeepDistance && nearer > 0)
            {
                moved -= towardYou * nearer;
                speed = new Vector3(moved.x, 0, moved.z).magnitude / dt;
                acc = Mathf.Min(acc, 0);
            }
            bool blocked = horizontal.magnitude > 0.5f && moved.magnitude < 0.1f * horizontal.magnitude * dt;
            // Up against a wall her stride is the wall's: no speed builds up into it.
            if (blocked) speed = Mathf.Min(speed, new Vector3(moved.x, 0, moved.z).magnitude / dt + 0.5f);
            // Stuck while following: she soon appears near you. Stuck while roaming: the stroll ends.
            stuckTime = blocked && mode == Mode.Follow ? stuckTime + dt : 0;
            if (blocked && mode == Mode.Roam) roamLeft = Mathf.Min(roamLeft, 0.4f);
            her.Position += moved;
            vel = new Vector3(moved.x / dt, vel.y, moved.z / dt);
            Ground(f, dt);
            her.Airborne = airTime > 0.12f;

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
                : settingOff ? new Vector3(Mathf.Cos(heading), 0, Mathf.Sin(heading)) : toLook;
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
                Note?.Invoke($"{mode}: you {flat:0.0} away, your pace {pace:0.00}, {(airTime > 0 ? $"in the air {airTime:0.0} s" : "on the ground")}, roams in {Mathf.Max(0, idleLeft):0.0} s (RoamRadius {s.RoamRadius:0.#})");
            }
        }

        void StartFollow(FollowSettings s)
        {
            if (Verbose) Note?.Invoke($"follow: you went off ({mode})");
            mode = Mode.Follow;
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

        Vector3 FollowVelocity(FollowSettings s, Vector3 target, float pace, Vector3 flatToPlayer, float flat, float dt)
        {
            tripLeft -= dt;
            if (tripLeft <= 0) PickTrip(s);
            var towardPlayer = flatToPlayer / Mathf.Max(flat, 1e-3f);
            if (pace < Walking)
            {
                // You stopped: she walks up to about where she would walk beside you and stops there,
                // wherever around you that is, slowing into it. No place that turns with your look.
                float stopAt = tripDistance + 0.5f;
                if (flat <= stopAt)
                {
                    BeginIdle(lookAround: false);
                    return Vector3.zero;
                }
                float left = flat - stopAt;
                float sp = Mathf.Min(WalkUpTop, WalkUp + Mathf.Max(0, left - 1f) * WalkUpPerUnit, s.MaxSpeed);
                return towardPlayer * Mathf.Min(sp, ArriveSpeed(left) + 0.3f);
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

        /// <summary>The speed she slows into a stop <paramref name="left"/> units on at: Arrive's, begun her
        /// gait's own lag (SpeedTau) earlier — from the plain law she still walked ~0.7 where a stroll
        /// ended and ran 0.3–0.5 past it (2026-12-06).</summary>
        float ArriveSpeed(float left) => Mathf.Sqrt(2 * Arrive * Mathf.Max(0, left - speed * SpeedTau));

        /// <summary>Her gait toward the velocity she wants: her heading turns at most Lateral / speed
        /// (TurnMax from a stand), she slows into a sharp turn, and her speed changes at most Accel up
        /// and Brake down, the change coming in at JerkUp / JerkDown.</summary>
        void Gait(Vector3 want, float dt)
        {
            float wantMag = new Vector3(want.x, 0, want.z).magnitude;
            float spWant = 0;
            if (wantMag > 1e-3f)
            {
                float err = Mathf.DeltaAngle(heading * Mathf.Rad2Deg, Mathf.Atan2(want.z, want.x) * Mathf.Rad2Deg) * Mathf.Deg2Rad;
                float rate = Mathf.Min(TurnMax, Lateral / Mathf.Max(speed, 1e-3f)) * dt;
                float turn = Mathf.Clamp(err, -rate, rate);
                heading += turn;
                err -= turn;
                spWant = wantMag * Mathf.Clamp01(Mathf.Cos(err));
            }
            float aWant = Mathf.Clamp((spWant - speed) / SpeedTau, -Brake, Mathf.Min(AccelTop, Accel + AccelPer * spWant));
            acc += Mathf.Clamp(aWant - acc, -JerkDown * dt, JerkUp * dt);
            float sp = speed + acc * dt;
            // never past the speed she wants on her way to it (the ramp's own lag)
            if ((acc > 0 && speed <= spWant && sp > spWant) || (acc < 0 && speed >= spWant && sp < spWant))
            {
                sp = spWant;
                acc = 0;
            }
            if (sp <= 0)
            {
                sp = 0;
                acc = Mathf.Max(acc, 0);
            }
            if (spWant <= 0 && sp < StopSnap)
            {
                sp = 0;
                acc = 0;
            }
            speed = sp;
        }

        void Idle(FrameContext f, float pace, float dt)
        {
            lookAroundLeft -= dt;
            if (f.Follow.RoamRadius <= 0 || airTime > 0) return;
            // Roam only while you stand about: you walking within her leash is no time to wander.
            if (pace > Walking) idleLeft = Mathf.Max(idleLeft, 1.5f);
            idleLeft -= dt;
            if (idleLeft > 0) return;
            if (PickRoam(f)) mode = Mode.Roam;
            else idleLeft = Range(1f, 2.5f);
        }

        void BeginIdle(bool lookAround)
        {
            mode = Mode.Idle;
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
            int tooNear = 0, noGround = 0, steep = 0, blocked = 0;
            for (int i = 0; i < 12; i++)
            {
                float angle = rng.NextDouble() < 0.6 ? Range(-75f, 75f) : Range(-180f, 180f);
                var dir = Quaternion.AngleAxis(angle, Vector3.up) * look;
                var at = player + dir * Range(near, s.RoamRadius);
                float across = new Vector3(at.x - her.x, 0, at.z - her.z).magnitude;
                if (across < 1.5f) { tooNear++; continue; }
                // The ground is looked for over the height a 30° slope climbs on the way there.
                float rise = Mathf.Max(1.2f, across * 0.6f);
                if (!f.GroundBelow(new Vector3(at.x, her.y + rise + 0.5f, at.z), 2 * rise + 0.5f, out var ground)) { noGround++; continue; }
                if (Mathf.Abs(ground.point.y - her.y) > rise) { steep++; continue; }
                var from = her + Vector3.up * 1.2f;
                var path = ground.point + Vector3.up * 1.2f - from;
                if (f.Raycast(from, path, path.magnitude, out var wall))
                {
                    blocked++;
                    if (Verbose && blocked == 1) Note?.Invoke($"roam: a spot {across:0.0} away is behind '{wall.collider.name}' (layer {LayerMask.LayerToName(wall.collider.gameObject.layer)}) {wall.distance:0.0} on");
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
                Note?.Invoke($"roam: no spot in 12 tries ({tooNear} too near her, {noGround} no ground, {steep} too steep, {blocked} blocked)");
            }
            return false;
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
            return to / d * Mathf.Min(roamSpeed, ArriveSpeed(d) + 0.2f);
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
                moved += dir * free;
                var n = new Vector3(hit.normal.x, 0, hit.normal.z);
                if (n.sqrMagnitude < 1e-6f) break;
                n.Normalize();
                var rest = step - dir * free;
                step = rest - n * Vector3.Dot(rest, n);
            }
            return moved;
        }

        /// <summary>Stick to the ground below her, or fall.</summary>
        void Ground(FrameContext f, float dt)
        {
            var her = f.Her;
            float reach = StepUp + StepDown + Mathf.Max(0, -vel.y * dt);
            bool hit = f.Raycast(her.Position + Vector3.up * StepUp, Vector3.down, reach, out var ground);
            if (hit && vel.y <= 0.01f && ground.normal.y > 0.5f)
            {
                her.Position.y = ground.point.y;
                vel.y = 0;
                airTime = 0;
                return;
            }
            vel.y -= Gravity * dt;
            her.Position.y += vel.y * dt;
            airTime += dt;
            if (hit && her.Position.y < ground.point.y)
            {
                her.Position.y = ground.point.y;
                vel.y = 0;
            }
        }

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
            vel = Vector3.zero;
            speed = acc = 0;
            heading = Mathf.Atan2(her.Facing.z, her.Facing.x);
            stuckTime = 0;
            airTime = 0;
            vanishLeft = 0;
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
            speed = acc = 0;
            mode = Mode.Idle;
            Ground(f, dt);
            f.Her.Airborne = airTime > 0.12f;
            var face = lookAt - f.Her.Position;
            face.y = 0;
            if (face.sqrMagnitude > 1e-4f && Vector3.Angle(f.Her.Facing, face) > 20f)
                f.Her.Facing = Vector3.RotateTowards(f.Her.Facing, face.normalized, 4.7f * dt, 0f);
        }

        void Reseed()
        {
            havePlayer = false;
            playerVel = Vector3.zero;
            walking = 0;
            stuckTime = 0;
            vel.x = vel.z = 0;
            speed = acc = 0;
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
