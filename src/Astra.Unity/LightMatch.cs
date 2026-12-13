// SPDX-License-Identifier: MIT
#if !IL2CPP
using UnityEngine;
using UnityEngine.Rendering;

namespace Astra.Unity
{
    /// <summary>
    /// A tester's measure of how bright she is against the game's own picture around her (the
    /// Diagnostics "Light" setting, HDRP only): the camera's colour is read back, a small box about her,
    /// just before her pass draws and just after it. The pixels her pass changed are hers, the rest are the
    /// world around her; their mean luminance, and the ratio of the two, make one log line. At most one
    /// pair of reads a second, never waited for in a frame, and none sent while one is still out; with the
    /// setting off nothing is read at all.
    /// </summary>
    public sealed class LightMatch
    {
        /// <summary>The box to compare in, in the camera's viewport (0..1, y up); null = no reading wanted.
        /// Set by the driver while the setting is on and she is in front of the camera.</summary>
        public Rect? Area { get; set; }

        /// <summary>The largest side of the box read back, pixels: a near view of her is read about her middle.</summary>
        public const int MaxSide = 256;

        bool pending, off, gotBefore, gotAfter;
        float nextAt, sentAt;
        int sent; // which pair is out: an answer to an older one (dropped) is ignored
        float[] before = new float[0], after = new float[0];
        int width, height;
        string line, where;

        /// <summary>Which way the texture's rows run is not known for every API and pipeline setup: rows
        /// counted from the picture's top first (D3D, Vulkan, Metal), and after a pair in which her pass
        /// changed nothing, the other way (the line says which found her).</summary>
        public bool RowsFromTop { get; private set; } = SystemInfo.graphicsUVStartsAtTop;

        /// <summary>A pair of reads is due now (the pass then sends both, <see cref="Sent"/>).</summary>
        public bool Due
        {
            get
            {
                // A pair that never came back in 10 s is dropped, so one lost read does not end the measure.
                if (pending && Time.unscaledTime - sentAt > 10f) pending = false;
                return !off && Area.HasValue && !pending && Time.unscaledTime >= nextAt;
            }
        }

        /// <summary>The number of the pair about to be sent (its answers carry it back).</summary>
        public int Next => sent + 1;

        /// <summary>Both reads are on their way, <paramref name="w"/> by <paramref name="h"/> pixels, at the
        /// pass's <paramref name="point"/> (the line names it).</summary>
        public void Sent(int w, int h, string point)
        {
            sent++;
            pending = true;
            sentAt = Time.unscaledTime;
            nextAt = sentAt + 1f;
            width = w;
            height = h;
            where = point;
            gotBefore = gotAfter = false;
            if (before.Length < w * h)
            {
                before = new float[w * h];
                after = new float[w * h];
            }
        }

        /// <summary>The reads cannot be sent here (the pass said why): no more of them this session.</summary>
        public void Stop() => off = true;

        /// <summary>One read is back (Unity calls this on the main thread).</summary>
        public void Took(AsyncGPUReadbackRequest r, int pair, bool isBefore)
        {
            if (!pending || pair != sent) return;
            if (r.hasError || !r.done)
            {
                pending = false;
                return;
            }
            var data = r.GetData<float>();
            var into = isBefore ? before : after;
            int n = Mathf.Min(data.Length / 4, width * height);
            for (int i = 0; i < n; i++)
            {
                int k = i * 4;
                into[i] = Luminance(data[k], data[k + 1], data[k + 2]);
            }
            if (isBefore) gotBefore = true; else gotAfter = true;
            if (!gotBefore || !gotAfter) return;
            pending = false;
            line = Compare(before, after, n);
        }

        /// <summary>The newest reading's line, once; null when there is none new.</summary>
        public string TakeLine()
        {
            var l = line;
            line = null;
            return l;
        }

        string Compare(float[] b, float[] a, int n)
        {
            double her = 0, world = 0;
            int herPx = 0, worldPx = 0;
            for (int i = 0; i < n; i++)
            {
                float yb = b[i], ya = a[i];
                if (!(ya >= 0) || !(yb >= 0) || float.IsInfinity(ya) || float.IsInfinity(yb)) continue;
                if (Mathf.Abs(ya - yb) > 1e-5f + 1e-3f * yb)
                {
                    her += ya;
                    herPx++;
                }
                else
                {
                    world += yb;
                    worldPx++;
                }
            }
            string rows = RowsFromTop ? "rows from the top" : "rows from the bottom";
            if (herPx == 0)
            {
                RowsFromTop = !RowsFromTop;
                return $"her pass changed none of the {n} pixels read about her ({where}, {rows}; the next read counts them the other way)";
            }
            double h = her / herPx, w = worldPx > 0 ? world / worldPx : double.NaN;
            return $"her {h:0.####} over {herPx} px, the world about her {(worldPx > 0 ? $"{w:0.####} over {worldPx} px" : "none (she fills the box)")}" +
                   (worldPx > 0 && w > 1e-6 ? $", ratio {h / w:0.##}" : "") + $" ({where}, {width}×{height} px, {rows})";
        }

        static float Luminance(float r, float g, float b) => 0.2126f * r + 0.7152f * g + 0.0722f * b;

        /// <summary>The box about her in <paramref name="cam"/>'s viewport — her height and a quarter of it each
        /// side, half again round it — or null when any of it is behind the camera.</summary>
        public static Rect? AreaOf(Camera cam, Vector3 feet, float height)
        {
            var up = Vector3.up * height;
            var side = cam.transform.right * (height * 0.25f);
            Vector2 min = new Vector2(float.MaxValue, float.MaxValue), max = new Vector2(float.MinValue, float.MinValue);
            foreach (var p in new[] { feet - side, feet + side, feet + up - side, feet + up + side })
            {
                var v = cam.WorldToViewportPoint(p);
                if (v.z <= 0f) return null;
                min = Vector2.Min(min, v);
                max = Vector2.Max(max, v);
            }
            var size = max - min;
            min -= size * 0.5f;
            max += size * 0.5f;
            min = Vector2.Max(min, Vector2.zero);
            max = Vector2.Min(max, Vector2.one);
            if (max.x - min.x <= 0f || max.y - min.y <= 0f) return null;
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }
    }
}
#endif
