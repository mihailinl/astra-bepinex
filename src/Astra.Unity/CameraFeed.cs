// SPDX-License-Identifier: MIT
using System;
using Astra.Bridge;
using UnityEngine;

namespace Astra.Unity
{
    /// <summary>Unity's world (left-handed, +Y up) → the bridge's (glTF: right-handed, +Y up): z flips.
    /// Mirroring the world and the camera together leaves the picture the same.</summary>
    static class Wire
    {
        public static Vec3 Of(Vector3 v) => new Vec3(v.x, v.y, -v.z);

        /// <summary>...and back: a point the engine names, in Unity's world.</summary>
        public static Vector3 Back(Vec3 v) => new Vector3((float)v.X, (float)v.Y, (float)-v.Z);
    }

    /// <summary>
    /// A camera's pose as it RENDERS — read off its view matrix, never its transform: a mirror's
    /// camera may be handed an explicit <c>worldToCameraMatrix</c>, usually a REFLECTED one, and its
    /// transform is then wherever the mirror's script left it. A reflected view is taken apart into
    /// the proper camera behind the mirror, which the engine can draw her from, and
    /// <see cref="Mirrored"/>: the picture that camera renders is the proper one flipped left to
    /// right. For any other camera this is its transform's pose.
    /// <para>A plain camera's view matrix is ITSELF a reflection (OpenGL's convention, looking down
    /// −z: determinant −1), so a reflected view is the one with a POSITIVE determinant. Testing for a
    /// negative one took every camera for a mirror and drew her mirrored about the screen's centre
    /// (seen in the testbed).</para>
    /// </summary>
    struct CameraPose
    {
        public Vector3 Pos, Right, Up, Fwd;
        public bool Mirrored;

        public static CameraPose Of(Camera cam)
        {
            var w = cam.worldToCameraMatrix; // view space: x right, y up, looking down −z
            bool mirrored = w.determinant > 0;
            if (mirrored) w.SetRow(0, -w.GetRow(0));
            var c = w.inverse;
            Vector3 right = c.GetColumn(0), up = c.GetColumn(1), back = c.GetColumn(2);
            return new CameraPose { Pos = c.GetColumn(3), Right = right.normalized, Up = up.normalized, Fwd = -back.normalized, Mirrored = mirrored };
        }
    }

    /// <summary>One camera we sent, kept to composite the picture rendered for it.</summary>
    struct Shot
    {
        public long Id;
        public Vector3 Pos;
        public Vector3 Right, Up, Fwd;
        /// <summary>tan of the half field of view, horizontally and vertically.</summary>
        public float TanX, TanY;
        /// <summary>When it was sent (unscaled time): how old a picture drawn for it is when shown.</summary>
        public float SentAt;
        /// <summary>The middle of her body when it was sent (<see cref="HasHer"/>): her picture is moved
        /// as the camera moved relative to HER (<c>Reprojection.Rows</c>), and she may run with it.</summary>
        public Vector3 Her;
        public bool HasHer;
        /// <summary>What carried her then (a ship, a lift; null for none), and where it stood.</summary>
        public Transform Carrier;
        public Vector3 CarrierPos;
        public Quaternion CarrierTurn;
        /// <summary>Sent for her card in a 2D game (<see cref="WorldCard"/>), not for a camera of the game's.</summary>
        public bool Card;
    }

    /// <summary>
    /// Sends the game's camera, once per frame, and remembers what it sent: the picture that comes
    /// back says which camera it was drawn for, and the compositor needs that camera's pose.
    /// </summary>
    sealed class CameraFeed
    {
        /// <summary>Every camera sent in the last second (unscaled time), up to 4096 of them: a picture
        /// comes back about one engine frame plus a GPU readback later, whatever the game's frame rate.
        /// Held by AGE: the last 64 cameras were less than 0.2 s at several hundred FPS, and every
        /// picture then came back for a camera already forgotten (see <see cref="RecentById{T}"/>).</summary>
        readonly RecentById<Shot> history = new RecentById<Shot>(4096, 1.0);
        long next;

        /// <summary>The newest cameras are found however old they are: a game frozen for more than a
        /// second (loading a world) sends none meanwhile, and the picture that comes back after it is
        /// still drawn for one of them — by age alone she was gone until the game ran again.</summary>
        const int NewestFoundAtAnyAge = 8;

        /// <summary>How long the last picture goes on being shown while no newer one comes, s. An engine that
        /// stands still for a moment (a loaded processor) leaves her standing in her last pose; by the second
        /// above she was gone from the game until its next picture. She stands still meanwhile (<see cref="StillLaw"/>).</summary>
        const double LastPictureFor = StillLaw.For;

        /// <summary>Why the last <see cref="Message"/> refused its camera, as a line for the log; null
        /// when it built a message, or when the protocol's builder refused it instead (then
        /// <c>Messages.Rejection</c> says why).</summary>
        public string Refusal { get; private set; }

        /// <summary>Build the <c>cam</c> message for <paramref name="cam"/>, as <paramref name="view"/>,
        /// now (null if it cannot be sent, and <see cref="Refusal"/> says why). Its field of view and
        /// aspect are read off the camera's PROJECTION, which a game may set explicitly (a mirror's
        /// camera borrows the player camera's). <paramref name="her"/> is the middle of her body now,
        /// kept with the camera (null while she is not placed), as is <paramref name="carrier"/>.</summary>
        public string Message(Camera cam, int maxHeight, int view = 0, Vector3? her = null, Transform carrier = null)
        {
            Refusal = null;
            var pose = CameraPose.Of(cam);
            var p = cam.projectionMatrix;
            // An orthographic camera (a menu's, a 2D scene's) has no field of view to draw her with,
            // and the compositor never reprojects a picture through one.
            if (cam.orthographic)
            {
                Refusal = Refuse(cam, lensless: false);
                return null;
            }
            // A projection may flip an axis (a mirror done in the projection): the lens is the same.
            if (!(Mathf.Abs(p.m00) > 1e-4f) || !(Mathf.Abs(p.m11) > 1e-4f))
            {
                Refusal = Refuse(cam, lensless: true);
                return null;
            }
            float tanY = 1f / Mathf.Abs(p.m11), tanX = 1f / Mathf.Abs(p.m00);
            float aspect = tanX / tanY;
            int h = Math.Max(16, Math.Min(cam.pixelHeight, maxHeight));
            int w = Math.Max(16, (int)Math.Round(h * aspect));
            var shot = new Shot
            {
                Id = ++next,
                Pos = pose.Pos,
                Right = pose.Right,
                Up = pose.Up,
                Fwd = pose.Fwd,
                TanX = tanX,
                TanY = tanY,
                SentAt = Time.unscaledTime,
                Her = her ?? default,
                HasHer = her.HasValue,
            };
            if (carrier != null)
            {
                shot.Carrier = carrier;
                shot.CarrierPos = carrier.position;
                shot.CarrierTurn = carrier.rotation;
            }
            double fovY = 2 * Math.Atan(tanY) * (180 / Math.PI);
            string json = Messages.Cam(shot.Id, Wire.Of(shot.Pos), Wire.Of(shot.Fwd), Wire.Of(shot.Up), fovY, w, h, null, view);
            if (json != null) history.Put(shot.Id, Time.unscaledTime, shot);
            return json;
        }

        /// <summary>The <c>cam</c> message for her card's own lens (<see cref="WorldCard.LensOn"/>).</summary>
        public string Message(in WorldCard.Lens lens)
        {
            Refusal = null;
            float tan = Mathf.Tan(WorldCard.Fov * 0.5f * Mathf.Deg2Rad);
            var shot = new Shot
            {
                Id = ++next, Pos = lens.Eye, Right = lens.Right, Up = lens.Up, Fwd = lens.Forward,
                TanX = tan, TanY = tan, SentAt = Time.unscaledTime, Card = true,
            };
            string json = Messages.Cam(shot.Id, Wire.Of(shot.Pos), Wire.Of(shot.Fwd), Wire.Of(shot.Up), WorldCard.Fov, lens.Pixels, lens.Pixels, null, 0);
            if (json != null) history.Put(shot.Id, Time.unscaledTime, shot);
            return json;
        }

        int refusedCam;
        bool refusedLensless;
        string refused;

        /// <summary>The refusal's line for <paramref name="cam"/>, built again only when the camera or the
        /// reason changed: a game left on an orthographic camera is refused every frame.</summary>
        string Refuse(Camera cam, bool lensless)
        {
            int id = cam.GetInstanceID();
            if (refused != null && id == refusedCam && lensless == refusedLensless) return refused;
            refusedCam = id;
            refusedLensless = lensless;
            return refused = lensless
                ? $"the camera '{cam.name}' has a projection with no field of view: Astra cannot draw for it"
                : $"the camera '{cam.name}' is orthographic: Astra draws for perspective cameras only";
        }

        /// <summary>The id of the newest camera sent (0 before the first).</summary>
        public long LastId => next;

        /// <summary>The camera sent as <paramref name="id"/>, while it is no older than a second — or, if it
        /// is one of the newest few sent, however old it is.</summary>
        public bool Find(long id, out Shot shot) =>
            history.Find(id, Time.unscaledTime, out shot)
            || (id > next - NewestFoundAtAnyAge && id <= next && history.FindHeld(id, out shot));

        /// <summary>The camera of the last picture there is, up to <see cref="LastPictureFor"/> old.</summary>
        public bool FindLast(long id, out Shot shot) => history.FindWithin(id, Time.unscaledTime, LastPictureFor, out shot);
    }
}
