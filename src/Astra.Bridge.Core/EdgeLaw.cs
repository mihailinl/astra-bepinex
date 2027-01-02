// SPDX-License-Identifier: MIT
using System;

namespace Astra.Bridge
{
    /// <summary>
    /// How much wider than the screen her picture is asked for. A picture is shown a frame or more after its
    /// camera: drawn for the screen alone it had nothing past the screen's edge, and when the camera stepped
    /// back from her or turned, she was cut off there by a straight line until the next pictures came.
    /// <para>So the lens sent is wider than the game's by <see cref="Margin"/>, and the picture has as many more
    /// pixels: she is as sharp as before. That margin costs pixels all the time, so it is
    /// small; while the camera moves, the lens opens further, in the same pixels: a little softer, only then.</para>
    /// </summary>
    static class EdgeLaw
    {
        /// <summary>The share of the screen added to each side of the picture, both halves together.</summary>
        public const double Margin = 0.03125;

        /// <summary>The widest margin a config may ask for.</summary>
        public const double MostMargin = 0.25;

        /// <summary>The widest lens, over the game's own.</summary>
        public const double Widest = 1.5;

        /// <summary>How many times over the lens opens what the camera moved since the last picture shown: it may be
        /// gathering speed still.</summary>
        public const double Ahead = 1.5;

        /// <summary>A reach of less than this past the screen (a few pixels) is no movement: she sways, the head
        /// bobs.</summary>
        public const double Still = 0.004;

        /// <summary>How fast the lens closes again once the camera slows, of the game's own a second.</summary>
        public const double Closes = 0.5;

        /// <summary>A reach past this is a camera that jumped.</summary>
        public const double Jump = 2.5;

        /// <summary>The picture an engine draws for a game that names no size.</summary>
        public const int PlainWidth = 1920, PlainHeight = 1080;

        /// <summary>A margin from a config, as it is used.</summary>
        public static double Held(double margin) => margin > 0 ? Math.Min(margin, MostMargin) : 0;

        /// <summary>The ring's side to ask the engine for (<c>hello.want</c>) for a plain side of
        /// <paramref name="plain"/> pixels.</summary>
        public static int Want(int plain, double margin) => plain + 2 * (int)Math.Ceiling(plain * Held(margin) / 2);

        /// <summary>
        /// The picture to ask for, for a screen of <paramref name="w"/>×<paramref name="h"/> pixels and half-angle
        /// tangents <paramref name="tanX"/>, <paramref name="tanY"/>; all four are changed in place.
        /// </summary>
        /// <param name="ringW">The largest picture the engine publishes (0 = not known: nothing is added).</param>
        /// <param name="ringH">...and its height.</param>
        /// <param name="margin">See <see cref="Margin"/>; 0 = the screen and nothing more, as before.</param>
        /// <param name="needed">The lens this camera's movement asks for, over the game's own (<see cref="Needed"/>).</param>
        public static void Widen(ref double tanX, ref double tanY, ref int w, ref int h, int ringW, int ringH, double margin, double needed)
        {
            margin = Held(margin);
            if (margin <= 0 || ringW < 1 || ringH < 1) return;
            // What the engine would have scaled the screen down to, so that the margin is not taken from it.
            double fit = Math.Min(1, Math.Min(Math.Max(Math.Min(PlainWidth, ringW), ringW / (1 + margin)) / w,
                Math.Max(Math.Min(PlainHeight, ringH), ringH / (1 + margin)) / h));
            int bw = Math.Max(1, (int)Math.Round(w * fit)), bh = Math.Max(1, (int)Math.Round(h * fit));
            // As many whole pixels on either side: while the camera stands, a pixel of hers is a pixel of the screen.
            int pw = bw + 2 * Side(bw, ringW, margin), ph = bh + 2 * Side(bh, ringH, margin);
            double kx = (double)pw / bw, ky = (double)ph / bh;
            double more = needed > 1 ? Math.Max(1, Math.Min(needed, Widest) / Math.Min(kx, ky)) : 1;
            tanX *= kx * more;
            tanY *= ky * more;
            w = pw;
            h = ph;
        }

        static int Side(int plain, int ring, double margin) =>
            Math.Max(0, (int)Math.Floor(Math.Min(plain * margin, ring - plain) / 2 + 1e-9));

        /// <summary>
        /// How far past the middle of the picture shown the corners of the screen look, in halves of a lens of
        /// <paramref name="tanX"/>, <paramref name="tanY"/>: over 1, that lens left a part of the screen without
        /// her. The rows are <see cref="Reprojection.Rows"/>'; the rays of the screen go from
        /// <paramref name="left"/> to <paramref name="right"/> and <paramref name="down"/> to <paramref name="up"/>.
        /// </summary>
        public static double Reach(Vec3 r0, Vec3 r1, Vec3 r2, double left, double right, double down, double up, double tanX, double tanY)
        {
            double most = 0;
            for (int i = 0; i < 4; i++)
            {
                double x = (i & 1) == 0 ? left : right, y = (i & 2) == 0 ? down : up;
                double z = r2.X * x + r2.Y * y + r2.Z;
                if (!(z > 1e-4)) return double.PositiveInfinity;
                most = Math.Max(most, Math.Max(
                    Math.Abs(r0.X * x + r0.Y * y + r0.Z) / z / tanX,
                    Math.Abs(r1.X * x + r1.Y * y + r1.Z) / z / tanY));
            }
            return most;
        }

        /// <summary>Her rectangle in a picture comes this near its side (a share of the picture), about where the
        /// screen ends in it.</summary>
        public const double Near = 0.06;

        /// <summary>Is she near a side of the picture, or not in it at all (coming in, perhaps)? Elsewhere a camera
        /// that moves cuts nothing of her.</summary>
        public static bool AtEdge(int x, int y, int w, int h, int width, int height) =>
            w < 1 || h < 1 || x < Near * width || y < Near * height || x + w > (1 - Near) * width || y + h > (1 - Near) * height;

        /// <summary>The lens to ask for with the camera now sent, over the game's own: at once what the last picture
        /// shown would lack for it (<paramref name="reach"/>, <see cref="Reach"/> of the game's own lens),
        /// <see cref="Ahead"/> times over; closing again no faster than <see cref="Closes"/>.</summary>
        public static double Needed(double last, double reach, double dt)
        {
            double closed = Math.Max(1, last - Closes * Math.Max(0, dt));
            // A camera that jumped (another one, a teleport) is no movement to be ready for.
            if (double.IsNaN(reach) || reach > Jump) return closed;
            return reach > 1 + Still ? Math.Max(closed, Math.Min(1 + Ahead * (reach - 1), Widest)) : closed;
        }
    }
}
