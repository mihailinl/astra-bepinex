// SPDX-License-Identifier: MIT
namespace Astra.Bridge
{
    /// <summary>
    /// What the composite shader (<c>AstraComposite.shader</c>, <c>Her</c>) is handed to find, for each
    /// pixel of the camera presenting now, that point in her picture — drawn for an EARLIER camera. The
    /// shader takes three rows M and an eye e: it looks the present ray r up at M·r, and moves the point p
    /// it found there back into the present view as Mᵀ·p + e, for the depth test.
    /// <para>The rows used to be the rotation between the two views alone. That is exact for a camera
    /// that turns where it stands (first person) and wrong for one that ORBITS the player (third person,
    /// Valheim): there turning the mouse moves the camera by metres, she stands near the centre it turns
    /// about, and a lookup by rotation moved her by the whole angle the camera turned since her picture's
    /// camera — every new picture put her back, so she shook whenever the camera turned, more the older
    /// the picture (Valheim: 1 frame old at 60 FPS, 6–15 uncapped).</para>
    /// <para><see cref="ThroughHer"/> gives the homography of the plane through her centre, facing the
    /// camera her picture was drawn for: exact for every point at her depth whatever the camera did, off
    /// for the rest of her body only by the parallax of her own depth, and the rotation itself when the
    /// camera did not move. The rows it gives are then no longer a rotation, so Mᵀ is not its inverse:
    /// the eye is corrected so that the point back in the present view is exact at her centre.</para>
    /// <para>Her picture holds her alone, so what counts is how the camera moved RELATIVE TO HER, not to
    /// the world: <see cref="Rows"/> takes her centre when the picture's camera was sent as well as now.
    /// Running with the camera behind the player, she moves as far as the camera does and stays where
    /// she was on screen; taking the world as standing still put her a parallax off on every new picture
    /// (5 m/s × 30 ms ≈ 15 cm, 30 pixels at 1080p from 4 m: the shake came back on the run).</para>
    /// </summary>
    public static class Reprojection
    {
        /// <summary>Her centre must be at least this far ahead of the camera she was drawn for, and of
        /// the present eye along it: nearer, the plane through her is no plane to look anything up in.</summary>
        public const double MinDepth = 0.05;

        /// <summary>A camera's place in the game's world: its position and its axes (x right, y up,
        /// z forward), as a picture's camera was sent or as the present view is.</summary>
        public struct View
        {
            public Vec3 Pos, Right, Up, Fwd;

            public View(Vec3 pos, Vec3 right, Vec3 up, Vec3 fwd)
            {
                Pos = pos;
                Right = right;
                Up = up;
                Fwd = fwd;
            }

            /// <summary>The world point <paramref name="x"/> in this view.</summary>
            public Vec3 In(Vec3 x) => Along(x - Pos);

            /// <summary>The world direction <paramref name="a"/> in this view.</summary>
            public Vec3 Along(Vec3 a) => new Vec3(Dot(a, Right), Dot(a, Up), Dot(a, Fwd));
        }

        /// <summary>
        /// The rows and the eye the shader is handed to show, in <paramref name="now"/>, her picture drawn
        /// for <paramref name="then"/>. <paramref name="herThen"/> is her centre when that camera was sent
        /// and <paramref name="herNow"/> her centre now (null while she is not placed).
        /// <list type="bullet">
        /// <item>Her centre unknown now: the rotation alone, and the eye as the cameras moved.</item>
        /// <item>Known now: the plane through her (<see cref="ThroughHer"/>), with the cameras taken
        /// relative to her — to her centre then when that is known, else to her centre now (the world
        /// taken as standing still).</item>
        /// </list>
        /// False when the plane through her is no plane to look anything up in (her centre not ahead of
        /// either camera, or a non-finite pose): that frame is not drawn. The rotation alone there would
        /// throw her across the screen by the whole of the camera's move.
        /// </summary>
        public static bool Rows(in View then, Vec3? herThen, in View now, Vec3? herNow,
            out Vec3 r0, out Vec3 r1, out Vec3 r2, out Vec3 eye)
        {
            r0 = now.Along(then.Right);
            r1 = now.Along(then.Up);
            r2 = now.Along(then.Fwd);
            if (!herNow.HasValue)
            {
                eye = now.Along(then.Pos - now.Pos);
                return true;
            }
            var her = herThen ?? herNow.Value;
            eye = now.Along((then.Pos - her) - (now.Pos - herNow.Value));
            return ThroughHer(ref r0, ref r1, ref r2, ref eye, then.In(her));
        }

        /// <summary>The oldest a picture's stream is moved on for, seconds: past it, it is held there.</summary>
        internal const double StarFor = 0.1;

        /// <summary>Nearer to either camera than this, metres ahead, the plane through the stream's head is not used:
        /// a hand's move there would stretch the whole picture.</summary>
        internal const double StarNear = 0.3;

        /// <summary>
        /// <see cref="Rows"/> for a picture with nothing of her body in it (flag 512): she is a stream of particles
        /// beside the player, and her body, hidden, is somewhere else. Moved by the body, the stream hopped back with
        /// every new picture; and with the body behind the camera (it runs after a player who sees through their own
        /// eyes) nothing was drawn at all, the stream right before them.
        /// <para>With <paramref name="star"/> (in the game's axes, as the cameras) the stream goes by its own place and
        /// speed, <paramref name="age"/> seconds on, and by <paramref name="carried"/>, what the ground it flies over (a
        /// ship, a lift) took it meanwhile. Without it (an engine that does not say, the first picture after a
        /// jump) by her body, as before.</para>
        /// <para>Where the plane is none (the stream's head beside or behind the lens, its tail still before it; her
        /// body behind) the picture is looked up by the camera's turn alone: the stream flies with the camera, so that
        /// is close, and better than none. False only for a pose that is not finite.</para>
        /// </summary>
        public static bool StarRows(in View then, Vec3? bodyThen, in View now, Vec3? bodyNow, StarPlace? star, double age, Vec3 carried,
            out Vec3 r0, out Vec3 r1, out Vec3 r2, out Vec3 eye)
        {
            if (star is StarPlace s)
            {
                bodyThen = s.At;
                bodyNow = s.At + s.Vel * (age > 0 ? age < StarFor ? age : StarFor : 0) + carried;
            }
            bool ok = Rows(then, bodyThen, now, bodyNow, out r0, out r1, out r2, out eye);
            if (bodyNow is Vec3 here && !(ok && then.In(bodyThen ?? here).Z >= StarNear && then.Along(here - now.Pos).Z >= StarNear))
            {
                r0 = now.Along(then.Right);
                r1 = now.Along(then.Up);
                r2 = now.Along(then.Fwd);
                eye = now.Along((then.Pos - (bodyThen ?? here)) - (now.Pos - here));
            }
            return r0.IsFinite && r1.IsFinite && r2.IsFinite && eye.IsFinite;
        }

        /// <summary>
        /// Turn the rotation rows <paramref name="r0"/>, <paramref name="r1"/>, <paramref name="r2"/> (the
        /// present view, x right, y up, z forward, to the earlier one) and <paramref name="eye"/> (the
        /// earlier eye in the present view) into the rows and the eye of the plane through
        /// <paramref name="herThen"/> (her centre in the earlier view) facing the earlier camera.
        /// False, leaving all four as they are, when her centre is not ahead of either camera.
        /// </summary>
        public static bool ThroughHer(ref Vec3 r0, ref Vec3 r1, ref Vec3 r2, ref Vec3 eye, Vec3 herThen)
        {
            // pThen = R·(pNow − e). On the plane z_then = D a present point s·r has
            // s = (D + (R·e)_z) / (r2·r), so pThen = H·r up to that scale, with
            // H = R − (R·e) r2ᵀ / (D + (R·e)_z).
            var re = new Vec3(Dot(r0, eye), Dot(r1, eye), Dot(r2, eye));
            double d = herThen.Z, denom = d + re.Z;
            if (!(d >= MinDepth) || !(denom >= MinDepth) || !herThen.IsFinite || !re.IsFinite) return false;
            double k = 1 / denom;
            // Mᵀ·p + e must be Rᵀ·p + e at her centre: with H = R + A, e' = e − Aᵀ·p̄, and every row of A
            // is −k·(R·e)_i·r2ᵀ, so Aᵀ·p̄ = −k·((R·e)·p̄)·r2.
            var eyeOut = eye + r2 * (k * Dot(re, herThen));
            var h0 = r0 - r2 * (re.X * k);
            var h1 = r1 - r2 * (re.Y * k);
            var h2 = r2 * (d * k);
            if (!h0.IsFinite || !h1.IsFinite || !h2.IsFinite || !eyeOut.IsFinite) return false;
            r0 = h0;
            r1 = h1;
            r2 = h2;
            eye = eyeOut;
            return true;
        }

        static double Dot(Vec3 a, Vec3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
    }
}
