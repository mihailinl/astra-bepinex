// SPDX-License-Identifier: MIT
using System;

namespace Astra.Bridge
{
    /// <summary>
    /// The player's head, for <see cref="Placement.Look"/>: only where the game's camera is not the player's own eyes.
    /// Without it the engine takes the camera for them: she looks into the lens, and their place and pace are a guess
    /// along the camera's view, wrong whenever a camera behind them zooms or lags. In first person there is nothing to
    /// send. Judged only while they stand on the ground at a known height: crouched, climbing or in the air the camera is
    /// anywhere about the body, so what was decided last stays. Plain arithmetic with no Unity, so the tests run it.
    /// </summary>
    internal sealed class EyesLaw
    {
        /// <summary>The eyes' height, as a share of the standing height.</summary>
        internal const double Eyes = 0.93;
        /// <summary>For a player <see cref="Person"/> tall, metres along the ground from the feet: past the second the
        /// camera is not their eyes, within the first it is them again. Between the two what was decided stays, so a
        /// camera resting at the edge does not flick her gaze.</summary>
        internal const double Near = 0.6, Away = 0.9;
        /// <summary>The height the two distances are meant for (metres).</summary>
        internal const double Person = 1.76;
        /// <summary>Their eyes are no higher over the feet than this share of the height: a camera straight above them is
        /// not their eyes.</summary>
        internal const double Over = 1.3;
        /// <summary>Seconds the camera has to be away before it counts: a shake or a lean is no new view.</summary>
        internal const double Hold = 0.3;

        int who;
        double tall, held;
        bool away;

        /// <summary>The point she is to look at, or null (first person, or not known).</summary>
        /// <param name="player">Whoever it is, 0 for none: another one starts afresh. The object's number, not the object: an
        /// IL2CPP game may hand out a new wrapper of the same one every frame.</param>
        /// <param name="feet">Their feet; Y is up.</param>
        /// <param name="height">Their standing height, 0 when not standing or not known.</param>
        /// <param name="eye">The camera.</param>
        internal Vec3? Head(int player, Vec3 feet, double height, bool grounded, Vec3 eye, double dt)
        {
            if (player == 0 || player != who)
            {
                who = player;
                tall = held = 0;
                away = false;
            }
            if (player == 0 || !feet.IsFinite || !eye.IsFinite) return null;
            if (height > 0 && !double.IsInfinity(height))
            {
                tall = height;
                if (grounded) Judge(feet, eye, dt);
            }
            return away && tall > 0 ? feet + new Vec3(0, tall * Eyes, 0) : (Vec3?)null;
        }

        void Judge(Vec3 feet, Vec3 eye, double dt)
        {
            double size = tall / Person, x = eye.X - feet.X, z = eye.Z - feet.Z;
            double across = Math.Sqrt(x * x + z * z);
            if (away)
            {
                if (across < Near * size && eye.Y - feet.Y < tall * Over) away = false;
                held = 0;
                return;
            }
            held = across > Away * size ? held + dt : 0;
            away = held >= Hold;
        }
    }
}
