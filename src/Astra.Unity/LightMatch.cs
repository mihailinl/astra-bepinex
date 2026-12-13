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
    /// <para>
    /// The world about her mixes near walls with far dark ones and many colours, so the line also names a
    /// small thing beside her at her depth, seen from the camera (<see cref="Beside"/>), with its own colour
    /// and its brightness, read before she is drawn: lit as she is, she should be about as bright as
    /// something of her colour there.
    /// </para>
    /// </summary>
    public sealed class LightMatch
    {
        /// <summary>The box to compare in, in the camera's viewport (0..1, y up); null = no reading wanted.
        /// Set by the driver while the setting is on and she is in front of the camera.</summary>
        public Rect? Area { get; set; }

        /// <summary>The largest side of the box read back, pixels: a near view of her is read about her middle.</summary>
        public const int MaxSide = 256;

        /// <summary>A thing beside her to compare with: the middle of it in the viewport, its name, how far
        /// from her it is, and its material's colour (linear); null = none. Set with <see cref="Area"/>.</summary>
        public Thing? Reference { get; set; }

        /// <summary>The largest side of the patch read of the thing beside her, pixels.</summary>
        public const int ReferenceSide = 32;

        /// <summary>She runs past the frame's edge (<see cref="AreaOf"/>); set with <see cref="Area"/>.</summary>
        public bool Cut { get; set; }

        /// <summary>
        /// Fewer of her pixels than this, in a picture 1440 rows high (scaled by the square of the rows), and
        /// the reading is marked partial. On Lethal Company at 2560×1440, every reading under it was a piece of
        /// her (her hair or a sleeve at the frame's edge) or a few pixels, and 1.6 to 6 times off the reading
        /// of all of her at the same spot; the smallest whole view was 1474 px.
        /// </summary>
        public const int WholePx = 1500;

        public struct Thing
        {
            /// <summary>The middle third of it in the viewport (<see cref="Middle"/>), this frame.</summary>
            public Rect Area;
            /// <summary>Its bounds in the world.</summary>
            public Bounds Bounds;
            public string Name;
            public float FromHer;
            public Color Colour;
        }

        bool pending, off, gotBefore, gotAfter, wantRef, gotRef, cutAtSend;
        float nextAt, sentAt;
        int sent; // which pair is out: an answer to an older one (dropped) is ignored
        float[] before = new float[0], after = new float[0], beside = new float[0];
        int width, height, besideCount, frameRows = 1440;
        string line, where;
        Thing thing;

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
        /// pass's <paramref name="point"/> (the line names it); <paramref name="withRef"/>: the patch of the
        /// thing beside her too (<see cref="Reference"/>, as it was when sent); <paramref name="rows"/>: the
        /// picture's height, pixels (<see cref="WholePx"/> scales with it).</summary>
        public void Sent(int w, int h, string point, bool withRef = false, int rows = 1440)
        {
            wantRef = withRef && Reference.HasValue;
            if (wantRef) thing = Reference.Value;
            cutAtSend = Cut;
            frameRows = Mathf.Max(1, rows);
            gotRef = false;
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

        /// <summary>The patch of the thing beside her is back (Unity calls this on the main thread).</summary>
        public void TookReference(AsyncGPUReadbackRequest r, int pair)
        {
            if (!pending || pair != sent) return;
            if (r.hasError || !r.done) wantRef = false;
            else
            {
                var data = r.GetData<float>();
                besideCount = data.Length / 4;
                if (beside.Length < besideCount) beside = new float[besideCount];
                for (int i = 0; i < besideCount; i++)
                    beside[i] = Luminance(data[i * 4], data[i * 4 + 1], data[i * 4 + 2]);
                gotRef = true;
            }
            Finish();
        }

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
            count = n;
            Finish();
        }

        int count;

        /// <summary>Every read of the pair is back: its line.</summary>
        void Finish()
        {
            if (!gotBefore || !gotAfter || (wantRef && !gotRef)) return;
            pending = false;
            line = Compare(before, after, count);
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
                   (worldPx > 0 && w > 1e-6 ? $", ratio {h / w:0.##}" : "") + BesideLine(h) + Partial(herPx) + $" ({where}, {width}×{height} px, {rows})";
        }

        /// <summary>
        /// "; partial: …" when the reading is of a piece of her, not of her light: she runs past the frame's
        /// edge, or too few of her pixels were read (<see cref="WholePx"/>). The ratio then measures that piece's
        /// own colour (her light hair alone on a dark wall reads 3 to 6), so such a line is kept for the log but
        /// is no evidence of how she is lit.
        /// </summary>
        string Partial(int herPx)
        {
            float rowsShare = frameRows / 1440f;
            int least = Mathf.RoundToInt(WholePx * rowsShare * rowsShare);
            bool few = herPx < least;
            if (!cutAtSend && !few) return "";
            return "; partial: " + (cutAtSend ? "at the frame's edge" : "") + (cutAtSend && few ? ", " : "") + (few ? $"{herPx} px" : "");
        }

        /// <summary>The thing beside her, its colour and brightness, and her brightness over it; empty without one.</summary>
        string BesideLine(double her)
        {
            if (!wantRef || !gotRef || besideCount == 0) return "";
            double sum = 0;
            int px = 0;
            for (int i = 0; i < besideCount; i++)
            {
                float y = beside[i];
                if (!(y >= 0) || float.IsInfinity(y)) continue;
                sum += y;
                px++;
            }
            if (px == 0) return "";
            double t = sum / px;
            var c = thing.Colour;
            return $"; beside her '{thing.Name}' {thing.FromHer:0.0} m from her (colour {c.r:0.##}/{c.g:0.##}/{c.b:0.##}, luminance {Luminance(c.r, c.g, c.b):0.##}) {t:0.####} over {px} px" +
                   (t > 1e-6 ? $", her over it {her / t:0.##}" : "");
        }

        /// <summary>
        /// A small thing beside her to compare with (<see cref="Reference"/>): within 4 m of her, at her
        /// depth from the camera (within 1.2 m), between 8 cm and 1.5 m across, seen from the camera (the
        /// first thing on the line to its middle), not under <paramref name="skip"/> (the player); the one
        /// nearest her depth. Null when there is none. A tester's measure only: a sphere's colliders each
        /// second.
        /// </summary>
        public static Thing? Beside(Camera cam, Vector3 feet, float height, Transform skip)
        {
            var eye = cam.transform.position;
            var chest = feet + Vector3.up * (height * 0.6f);
            float herDepth = Vector3.Distance(eye, chest);
            Thing? best = null;
            float bestScore = float.MaxValue;
            foreach (var col in Physics.OverlapSphere(chest, 4f, ~0, QueryTriggerInteraction.Ignore))
            {
                if (col == null || (skip != null && col.transform.IsChildOf(skip))) continue;
                var r = col.GetComponentInChildren<MeshRenderer>() ?? col.GetComponentInParent<MeshRenderer>();
                if (r == null || !r.enabled || r.sharedMaterial == null) continue;
                var b = r.bounds;
                float across = b.size.magnitude;
                if (across < 0.08f || across > 1.5f) continue;
                float depth = Vector3.Distance(eye, b.center);
                float off = Mathf.Abs(depth - herDepth);
                if (off > 1.2f) continue;
                var v = cam.WorldToViewportPoint(b.center);
                if (v.z <= 0f || v.x < 0f || v.x > 1f || v.y < 0f || v.y > 1f) continue;
                // Something nearer than it on the line to its middle: hidden.
                if (Physics.Linecast(eye, b.center, out var hit, ~0, QueryTriggerInteraction.Ignore) && hit.collider != col
                    && hit.distance < depth - 0.3f) continue;
                float fromHer = Vector3.Distance(new Vector3(b.center.x, feet.y, b.center.z), feet);
                float score = off + 0.2f * fromHer;
                if (score >= bestScore || !(Middle(cam, b) is Rect area)) continue;
                var m = r.sharedMaterial;
                var colour = m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor") : m.HasProperty("_Color") ? m.GetColor("_Color") : Color.white;
                if (QualitySettings.activeColorSpace == ColorSpace.Linear) colour = colour.linear;
                bestScore = score;
                best = new Thing { Area = area, Bounds = b, Name = r.name, FromHer = fromHer, Colour = colour };
            }
            return best;
        }

        /// <summary>The middle third of <paramref name="b"/> in <paramref name="cam"/>'s viewport (the patch read
        /// is the thing, not what is round it); null when any of it is behind the camera or off the screen.</summary>
        public static Rect? Middle(Camera cam, Bounds b)
        {
            var e = b.extents / 3f;
            Vector2 min = new Vector2(float.MaxValue, float.MaxValue), max = new Vector2(float.MinValue, float.MinValue);
            for (int i = 0; i < 8; i++)
            {
                var p = b.center + new Vector3((i & 1) == 0 ? -e.x : e.x, (i & 2) == 0 ? -e.y : e.y, (i & 4) == 0 ? -e.z : e.z);
                var q = cam.WorldToViewportPoint(p);
                if (q.z <= 0f) return null;
                min = Vector2.Min(min, q);
                max = Vector2.Max(max, q);
            }
            min = Vector2.Max(min, Vector2.zero);
            max = Vector2.Min(max, Vector2.one);
            if (max.x <= min.x || max.y <= min.y) return null;
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        static float Luminance(float r, float g, float b) => 0.2126f * r + 0.7152f * g + 0.0722f * b;

        /// <summary>The box about her in <paramref name="cam"/>'s viewport — her height and a quarter of it each
        /// side, half again round it — or null when any of it is behind the camera. <paramref name="cut"/>: her
        /// own outline (her height, a sixth of it each side of her middle) runs past the frame's edge.</summary>
        public static Rect? AreaOf(Camera cam, Vector3 feet, float height, out bool cut)
        {
            var up = Vector3.up * height;
            var side = cam.transform.right * (height * 0.25f);
            Vector2 min = new Vector2(float.MaxValue, float.MaxValue), max = new Vector2(float.MinValue, float.MinValue);
            cut = false;
            foreach (var p in new[] { feet - side, feet + side, feet + up - side, feet + up + side })
            {
                var v = cam.WorldToViewportPoint(p);
                if (v.z <= 0f) return null;
                min = Vector2.Min(min, v);
                max = Vector2.Max(max, v);
            }
            var body = cam.transform.right * (height / 6f);
            foreach (var p in new[] { feet - body, feet + body, feet + up - body, feet + up + body })
            {
                var o = cam.WorldToViewportPoint(p);
                if (o.x < 0f || o.x > 1f || o.y < 0f || o.y > 1f) cut = true;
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
