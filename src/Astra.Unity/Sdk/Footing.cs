// SPDX-License-Identifier: MIT
using Astra.Bridge;
using UnityEngine;

namespace Astra.Sdk
{
    /// <summary>
    /// Her FEET for a brain that walks her itself (a carry, a path, boarding a ship): it moves her across,
    /// this keeps her height. She stands on the ground under her (<see cref="FrameContext.SupportBelow"/>:
    /// a crack narrower than her foot is no hole), steps up at most
    /// <see cref="StepUp"/> a frame and down at most <see cref="StepDown"/>; past that she falls with
    /// gravity until she lands, <see cref="Her.Airborne"/> once she has fallen 0.12 s — the stock follower
    /// walks on one of these, so she stands and falls the same under every brain.
    /// <code>
    /// readonly Footing feet = new Footing();          // one per body she has; Reset() when another brain had her
    /// // every frame, after your own step across (Gait, a path, a slide along the colliders):
    /// feet.Step(f, next, gait.Direction);             // next.y: your path's height, kept where there is no ground
    /// if (feet.Landed) ...;                            // she came down this frame
    /// if (!feet.Airborne) TryTakeTheItem();            // never mid-fall
    /// // she comes out somewhere (a door, out of sight, a teleport): on the ground there at once
    /// feet.Put(f, door, inward);
    /// </code>
    /// Only her height is its (and, if asked, her turn toward where she goes): the horizontal step stays
    /// the brain's.
    /// </summary>
    public sealed class Footing
    {
        /// <summary>Falling this long she is airborne, seconds (a step down a stair is no fall).</summary>
        public const float AirborneAfter = FootingLaw.AirborneAfter;

        /// <summary>The highest step she takes in a frame (a stair, a kerb), metres; higher is a wall.</summary>
        public float StepUp = FootingLaw.StepUp;
        /// <summary>The deepest step down she walks, metres; deeper she falls.</summary>
        public float StepDown = FootingLaw.StepDown;
        /// <summary>Her foot: the ground is looked for under a disc this wide (radius, metres).</summary>
        public float Radius = 0.2f;
        /// <summary>How far below her the ground is looked for, metres.</summary>
        public float LookDown = 30f;
        /// <summary>No ground within <see cref="LookDown"/>: true (the default) keeps the height
        /// <see cref="Step"/> was given (a path that knows its height — a navigation mesh — never drops her
        /// through the world); false lets her fall (the stock follower, which puts her back near the player
        /// after 3 s in the air).</summary>
        public bool HoldWithoutGround = true;
        /// <summary>A body the physics moves (a rigidbody that is not kinematic: a crate, a ragdoll) is no
        /// ground. Off by default: a ship's deck (Valheim) or a cart (R.E.P.O.) is such a body and she stands
        /// on it.</summary>
        public bool SkipMovingBodies;

        float fall, air;

        /// <summary>Seconds she has been falling (0 on the ground).</summary>
        public float AirTime => air;
        /// <summary>How fast she falls, metres a second (0 on the ground).</summary>
        public float FallSpeed => -fall;
        /// <summary>Falling past <see cref="AirborneAfter"/>: what <see cref="Her.Airborne"/> is set to.</summary>
        public bool Airborne => FootingLaw.Airborne(air);
        /// <summary>She came down on the ground this frame (after a fall).</summary>
        public bool Landed { get; private set; }
        /// <summary>She stands on the ground this frame; <see cref="Ground"/> is what.</summary>
        public bool OnGround { get; private set; }
        /// <summary>The ground she stands on, when <see cref="OnGround"/> (its own face's point and normal).</summary>
        public RaycastHit Ground { get; private set; }

        /// <summary>No fall under way: she was put somewhere, or another brain had her.</summary>
        public void Reset()
        {
            fall = 0;
            air = 0;
            Landed = false;
        }

        /// <summary>
        /// Put her at <paramref name="at"/> at once, on the ground under it (a door she comes out of, a
        /// spot out of sight, a teleport); with no ground under it, at <paramref name="at"/> itself. No fall
        /// under way; she faces <paramref name="facing"/> (its horizontal part) when it is not zero.
        /// </summary>
        public void Put(FrameContext f, Vector3 at, Vector3 facing = default)
        {
            var her = f.Her;
            OnGround = f.SupportBelow(at + Vector3.up * StepUp, StepUp + LookDown, Radius, out var ground, SkipMovingBodies, StepUp);
            Ground = ground;
            if (OnGround) at.y = ground.point.y;
            Reset();
            her.Position = at;
            her.Airborne = false;
            Turn(her, facing, 0f, 0f);
        }

        /// <summary>
        /// One frame: her across at <paramref name="at"/> (x, z: where your step took her; y: your path's
        /// height, kept only where there is no ground within <see cref="LookDown"/> and
        /// <see cref="HoldWithoutGround"/>), on the ground under her or falling to it, and
        /// <see cref="Her.Airborne"/> set. <paramref name="facing"/>: turn her toward it at
        /// <paramref name="turnRate"/> radians a second (zero: she keeps her facing; a rate of 0 or less:
        /// at once). <paramref name="carried"/>: how far what she stands on moved her this frame (a ship, a
        /// lift), added first, so its rise or fall is never hers.
        /// </summary>
        public void Step(FrameContext f, Vector3 at, Vector3 facing = default, float turnRate = 6f, Vector3 carried = default)
        {
            var her = f.Her;
            float dt = Mathf.Min(f.DeltaTime, 0.1f);
            at += carried;
            // Her own height (a step up at most from where she is), not the path's: never a climb in one frame.
            float y = her.Placed ? her.Position.y + carried.y : at.y;
            OnGround = f.SupportBelow(new Vector3(at.x, y + StepUp, at.z), StepUp + LookDown, Radius, out var ground, SkipMovingBodies, StepUp);
            Ground = ground;
            y = FootingLaw.Step(y, OnGround ? ground.point.y : float.NaN, at.y, HoldWithoutGround, StepUp, StepDown, dt,
                ref fall, ref air, out bool landed);
            Landed = landed;
            OnGround &= air <= 0;
            her.Position = new Vector3(at.x, y, at.z);
            her.Airborne = Airborne;
            Turn(her, facing, turnRate, dt);
        }

        static void Turn(Her her, Vector3 facing, float rate, float dt)
        {
            facing.y = 0;
            if (facing.sqrMagnitude < 1e-6f) return;
            facing.Normalize();
            her.Facing = rate <= 0 ? facing : Vector3.RotateTowards(her.Facing, facing, rate * dt, 0f);
        }
    }
}
