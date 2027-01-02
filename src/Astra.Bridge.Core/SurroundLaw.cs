// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;

namespace Astra.Bridge
{
    /// <summary>
    /// How far a dark or a bright place moves her is the ENGINE's to decide, by one rule for every game: it
    /// is told the reading (<see cref="Told"/>, <c>light.seen</c>). <see cref="LightGain"/> is for an engine
    /// from before that word, and does here what it did.
    /// The game's light around her, read from its own picture, for her when she is drawn over the finished
    /// frame: how bright and what colour the world about her is, as a multiplier for her light. Her engine
    /// already lights her with the scene's lights, so this only moves her part of the way (a strength), and
    /// within bounds: a bright room brightens her, a dark place darkens her a little, the colour about her
    /// tints her a little. The world's picture is its surfaces' colour times its light, so this is an
    /// estimate; a white floor reads as bright light. The bounds keep that from washing her out.
    /// <para>
    /// The copies of the picture (taken before her, and after her for <see cref="RowsDown"/>) are
    /// <c>w</c>×<c>h</c> RGB, rows in order; which row is the top is found from where she is.
    /// </para>
    /// </summary>
    public static class SurroundLaw
    {
        /// <summary>The picture's brightness about her (shown, sRGB luma) that leaves her as she is.</summary>
        public const double Reference = 0.42;

        /// <summary>How far the brightness about her may move her, before the strength: in SHOWN brightness
        /// (sRGB), so in light (what reaches her engine, ^2.2) about ×0.70..×1.94, a channel's tint on top.</summary>
        public const double Darkest = 0.85, Brightest = 1.35;

        /// <summary>How much of the colour about her goes into her light's colour, and how far it may move
        /// any channel from neutral.</summary>
        public const double Tint = 0.55, TintMax = 0.15;

        /// <summary>The most of the strength that may DARKEN her (a dark place, a channel the colour about her
        /// lacks): a dark game's picture is dark by its own design, and she must stay readable in it.</summary>
        public const double DarkenMax = 0.5;

        /// <summary>Fewer pixels than this about her and there is no reading.</summary>
        public const int MinPixels = 12;

        /// <summary>A box in the camera's viewport, 0..1, y up.</summary>
        public struct Box
        {
            public double XMin, YMin, XMax, YMax;
            public Box(double xMin, double yMin, double xMax, double yMax)
            {
                XMin = xMin; YMin = yMin; XMax = xMax; YMax = yMax;
            }
        }

        public struct Reading
        {
            public bool Ok;
            /// <summary>The colour about her, as shown (sRGB): each channel's median over the pixels, so a patch
            /// of bright sky or grass beside whoever stands in front of her does not pull it; and how many
            /// pixels it was read from.</summary>
            public double R, G, B;
            public int Pixels;
        }

        static double Luma(double r, double g, double b) => 0.2126 * r + 0.7152 * g + 0.0722 * b;

        /// <summary>Row y of a copy, as a band of the viewport's height (y up).</summary>
        static double V(int y, int h, bool rowsDown) => rowsDown ? 1 - (y + 0.5) / h : (y + 0.5) / h;

        /// <summary>Whether the copies' first row is the TOP of the viewport: she is drawn into the copy after,
        /// not into the one before, so her box is where they differ most. Null when she is in neither place
        /// (off the picture, or too small to tell).</summary>
        /// <param name="pairFlipped">The copy after is paired with the one before upside down
        /// (<see cref="EffectsLaw.Reading.Flipped"/>); rows here are the copy before's.</param>
        public static bool? RowsDown(float[] before, float[] after, int w, int h, bool pairFlipped, Box her)
        {
            double up = Difference(before, after, w, h, pairFlipped, her, false, out int nUp);
            double down = Difference(before, after, w, h, pairFlipped, her, true, out int nDown);
            if (nUp < MinPixels && nDown < MinPixels) return null;
            if (Math.Max(up, down) < 0.03) return null; // nothing of her there
            if (Math.Abs(up - down) < 0.25 * Math.Max(up, down)) return null; // the box and its mirror alike
            return down > up;
        }

        static double Difference(float[] b, float[] a, int w, int h, bool pairFlipped, Box her, bool rowsDown, out int n)
        {
            double sum = 0;
            n = 0;
            for (int y = 0; y < h; y++)
            {
                double v = V(y, h, rowsDown);
                if (v < her.YMin || v > her.YMax) continue;
                for (int x = 0; x < w; x++)
                {
                    double u = (x + 0.5) / w;
                    if (u < her.XMin || u > her.XMax) continue;
                    int i = (y * w + x) * 3, j = ((pairFlipped ? h - 1 - y : y) * w + x) * 3;
                    sum += Math.Abs(Luma(a[j], a[j + 1], a[j + 2]) - Luma(b[i], b[i + 1], b[i + 2]));
                    n++;
                }
            }
            return n == 0 ? 0 : sum / n;
        }

        // The pixels about her, per channel, kept between readings (as EffectsLaw's).
        [ThreadStatic] static List<double>[] scratch;

        /// <summary>The world about her in the copy before her: her box widened by half its width each side,
        /// from a quarter of her height below her feet (the floor she stands on) to her top; the wall behind
        /// her counts too (she is not in this copy). Each pixel as shown: a linear project's values are taken
        /// to sRGB first.</summary>
        public static Reading Read(float[] before, int w, int h, bool rowsDown, Box her, bool linearProject)
        {
            double width = her.XMax - her.XMin, height = her.YMax - her.YMin;
            if (!(width > 0) || !(height > 0)) return default;
            double x0 = her.XMin - 0.5 * width, x1 = her.XMax + 0.5 * width, y0 = her.YMin - 0.25 * height, y1 = her.YMax;
            var lists = scratch ??= new[] { new List<double>(), new List<double>(), new List<double>() };
            foreach (var l in lists) l.Clear();
            List<double> r = lists[0], g = lists[1], bl = lists[2];
            int n = 0;
            for (int y = 0; y < h; y++)
            {
                double v = V(y, h, rowsDown);
                if (v < y0 || v > y1) continue;
                for (int x = 0; x < w; x++)
                {
                    double u = (x + 0.5) / w;
                    if (u < x0 || u > x1) continue;
                    int i = (y * w + x) * 3;
                    r.Add(Shown(before[i], linearProject));
                    g.Add(Shown(before[i + 1], linearProject));
                    bl.Add(Shown(before[i + 2], linearProject));
                    n++;
                }
            }
            if (n < MinPixels) return new Reading { Pixels = n };
            return new Reading { Ok = true, R = Median(r), G = Median(g), B = Median(bl), Pixels = n };
        }

        static double Median(List<double> v)
        {
            v.Sort();
            int n = v.Count;
            return n % 2 == 1 ? v[n / 2] : 0.5 * (v[n / 2 - 1] + v[n / 2]);
        }

        static double Shown(float c, bool linearProject)
        {
            double v = Math.Max(0, Math.Min(4, (double)c));
            return linearProject ? Math.Pow(v, 1 / 2.2) : v;
        }

        /// <summary>The mean of a whole copy, as shown: is the game's picture dark all over, or only about her?</summary>
        public static Vec3 Whole(float[] before, int w, int h, bool linearProject)
        {
            double r = 0, g = 0, b = 0;
            int n = Math.Min(before.Length / 3, w * h);
            for (int i = 0; i < n; i++)
            {
                r += Math.Min(1, Shown(before[i * 3], linearProject));
                g += Math.Min(1, Shown(before[i * 3 + 1], linearProject));
                b += Math.Min(1, Shown(before[i * 3 + 2], linearProject));
            }
            return n == 0 ? Vec3.Zero : new Vec3(r / n, g / n, b / n);
        }

        /// <summary>A reading as her engine is told it, at <paramref name="strength"/> (0..1): 1 = as it is; less
        /// = that much of the way from the brightness that leaves her as she is, so half of it moves her by half.</summary>
        public static Vec3 Told(Vec3 shown, double strength)
        {
            strength = Math.Max(0, Math.Min(1, strength));
            double To(double x) => Reference + (x - Reference) * strength;
            return new Vec3(To(shown.X), To(shown.Y), To(shown.Z));
        }

        /// <summary>Her light's multiplier per channel (linear light) from the colour about her, as shown:
        /// its brightness against <see cref="Reference"/> held to <see cref="Darkest"/>..<see cref="Brightest"/>,
        /// its colour at <see cref="Tint"/> held to <see cref="TintMax"/>, both moved by
        /// <paramref name="strength"/> (0 = none, 1 = all; what would darken her by no more than
        /// <see cref="DarkenMax"/>), then taken from shown to linear light.</summary>
        public static double[] LightGain(double r, double g, double b, double strength)
        {
            var m = new[] { 1.0, 1.0, 1.0 };
            strength = Math.Max(0, Math.Min(1, strength));
            double lum = Luma(r, g, b);
            if (strength <= 0 || !(lum > 1e-3)) return m;
            double gain = Math.Max(Darkest, Math.Min(Brightest, lum / Reference));
            var t = new[] { r / lum, g / lum, b / lum };
            double shift = 0;
            for (int c = 0; c < 3; c++)
            {
                t[c] = 1 + (t[c] - 1) * Tint;
                shift = Math.Max(shift, Math.Abs(t[c] - 1));
            }
            double scale = shift > TintMax ? TintMax / shift : 1;
            for (int c = 0; c < 3; c++)
            {
                double move = gain * (1 + (t[c] - 1) * scale) - 1;
                double shown = 1 + move * (move < 0 ? Math.Min(strength, DarkenMax) : strength);
                m[c] = Math.Max(EffectsLaw.MinGain, Math.Min(EffectsLaw.MaxGain, Math.Pow(Math.Max(shown, 1e-3), 2.2)));
            }
            return m;
        }
    }
}
