// SPDX-License-Identifier: MIT
using System;
using System.Linq;
using Astra.Bridge;
using UnityEngine;
using UnityEngine.Rendering;

namespace Astra.Unity
{
    /// <summary>
    /// What a Built-in game's image effects do to its own picture, for her when she is drawn AFTER them
    /// (a game that reads its camera's depth texture for its own effects: MiSide's outlines). The game's
    /// colour grading, exposure and tonemapper never reach her picture there: in MiSide she stood darker
    /// and less warm than the room around her. So the game's picture is measured. A small copy of it is
    /// taken right BEFORE its image effects (first at BeforeImageEffects, where a post-processing stack
    /// runs its own buffer) and one when the camera is done (AfterEverything). Per channel, the median of
    /// after / before over the world's mid-tones, her own box left out, is what the effects did to the
    /// world. That gain, taken to linear light and smoothed over about a second, is folded into every
    /// light value sent to her engine (<see cref="LightFeed.Grade"/>), so she comes out of her engine as
    /// the game's effects would have made her. Nothing here reads a game's settings: any stack, any
    /// effect, by its result. The reading itself is <see cref="EffectsLaw"/>'s.
    /// <para>
    /// The same copy before the effects also shows the world ABOUT her (she is not in it yet): how bright and
    /// what colour it is moves her light part of the way there (<see cref="Strength"/>, within bounds:
    /// <see cref="SurroundLaw"/>). Her engine lights her with the scene's lamps and ambient, but the game's
    /// own shaders and lights make its world brighter or warmer than that: in MiSide's white bathroom she
    /// stood darker and greyer than the room even with its post-processing measured (it barely changes it).
    /// </para>
    /// <para>
    /// How far it moves her is her engine's to decide, by the same rule in every game, where it takes the word
    /// (<see cref="TellEngine"/>: the reading goes to it as it is, <see cref="Seen"/>, and is no part of
    /// <see cref="Gain"/>). In a game whose pipeline draws her in a pass of its own (URP 17, HDRP: after the
    /// post-processing) the pass makes the two copies, right before and right after her
    /// (<see cref="PassCopy"/>), and only that reading is taken: there is nothing to measure of the effects.
    /// </para>
    /// <para>
    /// Read back every half second where the GPU can do it without waiting (Mono), else every 2 s with a
    /// read that waits for the GPU (a stripped IL2CPP build keeps no asynchronous one): the copies are
    /// 64×36.
    /// </para>
    /// </summary>
    public sealed class PictureGrade : IDisposable
    {
        public const int W = 64, H = 36;

        readonly CommandBuffer beforeCmd = new CommandBuffer { name = "Astra grade before" };
        readonly CommandBuffer afterCmd = new CommandBuffer { name = "Astra grade after" };
        RenderTexture before, after;
        Texture2D read;
        Camera attached;
        int seenBuffers = -1, nextOrderCheck;
        float nextRead, lastRead = -1f;
        bool firstSaid, orderSaid, unrelatedSaid, gotOne, pairFlipped, rowsDown;
        readonly double[] logGain = new double[3], logAbout = new double[3]; // smoothed logs of Gain's two parts, per channel
        readonly double[] effectsLog = new double[3], surroundLog = new double[3]; // the two parts' targets
        readonly LastThree effectsHeld = new LastThree(neutral: true); // the effects' last readings (logs), from neutral: their median is the target
        readonly LastThree surroundHeld = new LastThree(); // the same for the light about her
        readonly LastThree nearHeld = new LastThree(); // the colour about her as shown: what her engine is told
        Vec3 near, all;
        bool told;
        int passBefore = -1000, passAfter = -1000, passAsked; // the frames her pass last made its copies in
        bool unevenSaid;
        readonly float[] b = new float[W * H * 3], a = new float[W * H * 3];
        Func<int, int, bool> isHers;
        string line, lastLine;
        float nextLine;
        double stallMs;
        float readEvery = ReadPace.Base; // a read that waits for the GPU: its pace (ReadPace)
        int stalls;
        bool gaveUp;
#if !IL2CPP
        int pair, gotParts;
        float sentAt;
#endif

        /// <summary>Her box in the camera's viewport (0..1, y up), left out of both copies; null = none.</summary>
        public Rect? Her { get; set; }

        /// <summary>What the game's image effects do to light, and the light about her, per channel, as a
        /// multiplier for every light value she is sent (1, 1, 1 while nothing is measured, or when she is
        /// drawn before them).</summary>
        public Vector3 Gain => new Vector3(Of(0), Of(1), Of(2));

        float Of(int c) => (float)Math.Exp(logGain[c] + (TellEngine ? 0 : logAbout[c]));

        /// <summary>Her engine takes <c>light.seen</c>: it is told what the picture shows (<see cref="Seen"/>)
        /// and moves her by it, so <see cref="Gain"/> leaves that out. False = an older engine: it is in
        /// <see cref="Gain"/>, as it always was.</summary>
        public bool TellEngine { get; set; }

        /// <summary>What the game's picture shows, for her engine; null while nothing is read, or it is not
        /// to be told (<see cref="TellEngine"/>, <see cref="Strength"/>).</summary>
        public Seen? Seen => TellEngine && told && Strength > 0f
            ? new Seen { Near = SurroundLaw.Told(near, Strength), All = SurroundLaw.Told(all, Strength) }
            : (Seen?)null;

        /// <summary>The copy her own pass is to make of the camera's finished picture, right
        /// <paramref name="after"/> it draws her or right before; null = none wanted (an older engine: such
        /// a game's light is the scene's alone there, as it was). Made, it is said so (<see cref="PassCopied"/>).</summary>
        public RenderTexture PassCopy(bool after)
        {
            if (gaveUp || !TellEngine || !(Strength > 0f)) return null;
            // Asked for frame after frame and none made (the camera draws to the screen now): what the last ones
            // showed is old, and would keep her as dark as it was then.
            if (++passAsked > 120) LosePass();
            Make();
            return after ? this.after : before;
        }

        /// <summary>Her pass made that copy in this frame. One that was asked for and not made (a camera drawing
        /// straight to the screen, URP's Compatibility Mode) is no picture, and nothing is read from it.</summary>
        public void PassCopied(bool after)
        {
            passAsked = 0;
            if (after) passAfter = Time.frameCount;
            else passBefore = Time.frameCount;
        }

        /// <summary>Her pass makes no copies any more: what they showed is forgotten, a read still under way too.
        /// Called inside the render, so the textures stay until <see cref="Stop"/>.</summary>
        public void LosePass()
        {
            passAsked = 0;
            passBefore = passAfter = -1000;
            Detach();
        }

        /// <summary>Her pass is making both copies.</summary>
        bool InPass => attached == null && passBefore == passAfter && Time.frameCount - passBefore < 30;

        /// <summary>Measure what the image effects do ([Picture] MatchEffects).</summary>
        public bool Effects { get; set; } = true;

        /// <summary>How far the light about her moves hers, 0..1 ([Picture] MatchLight; 0 = not at all).</summary>
        public float Strength { get; set; }

        /// <summary>One line for the log, when the gain changed: at most every 10 s, else null.</summary>
        public string TakeLine()
        {
            if (line == null || line == lastLine || Time.unscaledTime < nextLine) return null;
            lastLine = line;
            nextLine = Time.unscaledTime + 10f;
            return line;
        }

        /// <summary>Lines said once (how it reads, a buffer it could not put first).</summary>
        public Action<string> Note { get; set; }

        /// <summary>Measure <paramref name="cam"/> from now on (called every frame she is drawn after its
        /// image effects).</summary>
        public void Attach(Camera cam)
        {
            if (attached != cam) Detach();
            if (gaveUp) return; // nothing reads the copies any more: none are made
            if (Make())
            {
                beforeCmd.Clear();
                // The picture the camera rendered, as its post-processing reads it (CameraTarget), then
                // that target bound again for whatever runs next at this event.
                beforeCmd.Blit(BuiltinRenderTextureType.CameraTarget, before);
                beforeCmd.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
                afterCmd.Clear();
                // What the camera finally drew into (its own buffers in a game that sets them): the last
                // thing of this camera, so nothing of it draws after this into the copy.
                afterCmd.Blit(BuiltinRenderTextureType.CurrentActive, after);
                seenBuffers = -1;
            }
            if (attached != cam)
            {
                attached = cam; // first: a failure below is undone by Detach
                cam.AddCommandBuffer(CameraEvent.BeforeImageEffects, beforeCmd);
                cam.AddCommandBuffer(CameraEvent.AfterEverything, afterCmd);
                seenBuffers = -1;
                nextRead = Time.unscaledTime + 0.5f;
            }
            // First at its event, before the game's own post-processing buffer there; checked again when
            // the camera's buffers change, and once a second anyway (a buffer swapped for another).
            if (cam.commandBufferCount != seenBuffers || Time.frameCount >= nextOrderCheck)
            {
                bool first = Compat.KeepFirst(cam, CameraEvent.BeforeImageEffects, beforeCmd, out _, out string why);
                if (!first && !orderSaid)
                {
                    orderSaid = true;
                    Note?.Invoke($"her colour through the game's image effects: cannot put the copy before them ({why}); a game with a post-processing buffer there reads as unchanged");
                }
                seenBuffers = cam.commandBufferCount;
                nextOrderCheck = Time.frameCount + 60;
            }
        }

        /// <summary>Stop measuring: the buffers off the camera, her light ungraded.</summary>
        public void Detach()
        {
            var from = attached;
            attached = null;
            Neutral();
#if !IL2CPP
            pair++;
#endif
            if (from == null) return;
            from.RemoveCommandBuffer(CameraEvent.BeforeImageEffects, beforeCmd);
            from.RemoveCommandBuffer(CameraEvent.AfterEverything, afterCmd);
        }

        /// <summary>Her light is the game's light values again.</summary>
        void Neutral()
        {
            for (int c = 0; c < 3; c++) logGain[c] = logAbout[c] = effectsLog[c] = surroundLog[c] = 0;
            effectsHeld.Neutral();
            surroundHeld.Clear();
            nearHeld.Clear();
            told = false;
            gotOne = false;
        }

        /// <summary>The two copies' textures; whether they are new.</summary>
        bool Make()
        {
            if (before != null && before.IsCreated() && after != null && after.IsCreated()) return false;
            Release();
            before = Small("Astra grade before");
            after = Small("Astra grade after");
            return true;
        }

        static RenderTexture Small(string name)
        {
            var rt = new RenderTexture(W, H, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
            {
                name = name,
                hideFlags = HideFlags.HideAndDontSave,
            };
            rt.Create();
            return rt;
        }

        void Release()
        {
            if (before != null) UnityEngine.Object.Destroy(before);
            if (after != null) UnityEngine.Object.Destroy(after);
            before = after = null;
        }

        /// <summary>No match any more: off the camera, its textures let go of.</summary>
        public void Stop()
        {
            Detach();
            Release();
            if (read != null) UnityEngine.Object.Destroy(read);
            read = null;
        }

        public void Dispose()
        {
            Stop();
            beforeCmd.Release();
            afterCmd.Release();
        }

        /// <summary>Read the copies back when due (call once a frame).</summary>
        public void Tick()
        {
            if ((attached == null && !InPass) || before == null || Time.unscaledTime < nextRead) return;
#if !IL2CPP
            if (SystemInfo.supportsAsyncGPUReadback)
            {
                if (gotParts < 0 && Time.unscaledTime - sentAt < 3f) return; // a pair still out
                nextRead = Time.unscaledTime + 0.5f;
                int p = ++pair;
                gotParts = -1;
                sentAt = Time.unscaledTime;
                SayFirst("read back without waiting, every 0.5 s");
                AsyncGPUReadback.Request(before, 0, TextureFormat.RGBAFloat, r => Take(r, p, b));
                AsyncGPUReadback.Request(after, 0, TextureFormat.RGBAFloat, r => Take(r, p, a));
                return;
            }
#endif
            if (gaveUp) return;
            nextRead = Time.unscaledTime + readEvery;
            SayFirst("read back every 2 s or more seldom, waiting for the GPU (this build has no read that does not)");
            if (read == null) read = new Texture2D(W, H * 2, TextureFormat.RGBAHalf, false, true) { hideFlags = HideFlags.HideAndDontSave };
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var was = RenderTexture.active;
            try
            {
                RenderTexture.active = before;
                read.ReadPixels(new Rect(0, 0, W, H), 0, 0);
                RenderTexture.active = after;
                read.ReadPixels(new Rect(0, 0, W, H), 0, H);
            }
            finally
            {
                RenderTexture.active = was;
            }
            var px = read.GetPixels();
            stallMs = watch.Elapsed.TotalMilliseconds;
            readEvery = ReadPace.Next(readEvery, stallMs, ref stalls);
            if (float.IsPositiveInfinity(readEvery))
            {
                // a game bound by its GPU hitches at each such read: her light goes back to the game's values
                gaveUp = true;
                Stop();
                Note?.Invoke($"reading the game's picture held its frame {stallMs:0.#} ms, {ReadPace.GiveUpAfter} times in a row: the picture match stops here, her light is the game's light values");
                return;
            }
            nextRead = Time.unscaledTime + readEvery;
            for (int i = 0; i < W * H; i++)
            {
                Color cb = px[i], ca = px[W * H + i];
                b[i * 3] = cb.r; b[i * 3 + 1] = cb.g; b[i * 3 + 2] = cb.b;
                a[i * 3] = ca.r; a[i * 3 + 1] = ca.g; a[i * 3 + 2] = ca.b;
            }
            Measure();
        }

        void SayFirst(string how)
        {
            if (firstSaid) return;
            firstSaid = true;
            Note?.Invoke(attached == null
                ? $"the light about her in the game's picture: measured where her pass draws her, {how}"
                : $"her colour through the game's image effects (she is drawn after them): the game's picture measured before and after them, {how}");
        }

#if !IL2CPP
        /// <summary>A failure in the GPU's answer: it comes outside of the frame that asked, so nobody
        /// else catches it.</summary>
        public Action<Exception> Failed { get; set; }

        void Take(AsyncGPUReadbackRequest r, int p, float[] into)
        {
            try { Took(r, p, into); }
            catch (Exception e) when (Failed != null) { Failed(e); }
        }

        void Took(AsyncGPUReadbackRequest r, int p, float[] into)
        {
            if (p != pair) return;
            if (r.hasError || !r.done)
            {
                gotParts = 0;
                return;
            }
            var data = r.GetData<float>();
            int n = Mathf.Min(data.Length / 4, W * H);
            for (int i = 0; i < n; i++)
            {
                into[i * 3] = data[i * 4];
                into[i * 3 + 1] = data[i * 4 + 1];
                into[i * 3 + 2] = data[i * 4 + 2];
            }
            gotParts = gotParts < 0 ? 1 : gotParts + 1;
            if (gotParts < 2) return;
            gotParts = 0;
            stallMs = 0;
            Measure();
        }
#endif

        /// <summary>Whether pixel (x, y) of a copy is in her box, either way up.</summary>
        bool IsHers(int x, int y)
        {
            if (!(Her is Rect r)) return false;
            float u = (x + 0.5f) / W, v = (y + 0.5f) / H;
            return u >= r.xMin && u <= r.xMax && ((v >= r.yMin && v <= r.yMax) || (1f - v >= r.yMin && 1f - v <= r.yMax));
        }

        void Measure()
        {
            bool linear = QualitySettings.activeColorSpace == ColorSpace.Linear;
            string effectsSaid = null, surroundSaid = null;
            bool effects = Effects && attached != null; // between her pass's two copies there is only her
            // What the image effects did to the world (else the last reading stands).
            var got = EffectsLaw.Measure(b, a, W, H, Her.HasValue ? (isHers ??= IsHers) : null);
            if (got.Ok)
            {
                pairFlipped = got.Flipped;
                if (effects)
                {
                    // its colour held near neutral, then the median of the last three: one jump moves nothing
                    var g = EffectsLaw.LightGains(got.R, got.G, got.B, linear);
                    effectsHeld.Add(Math.Log(g[0]), Math.Log(g[1]), Math.Log(g[2]));
                    var med = effectsHeld.Median();
                    for (int c = 0; c < 3; c++) effectsLog[c] = med[c];
                    effectsSaid = $"the game's image effects change its picture ×{got.R:0.00}/{got.G:0.00}/{got.B:0.00} over its mid-tones ({got.Pixels} px, spread ×{Math.Exp(got.Spread):0.00}{(got.Flipped ? ", one copy upside down" : "")}), on her ×{Math.Exp(med[0]):0.00}/{Math.Exp(med[1]):0.00}/{Math.Exp(med[2]):0.00} (median of {effectsHeld.Count})";
                }
            }
            else
            {
                // a refusal counts as what holds: a lone reading among refusals never moves her (LastThree.Hold)
                if (effects) effectsHeld.Hold();
                if (attached == null) { } // only the light about her is read there
                else if (got.Apart > EffectsLaw.Unrelated && !unrelatedSaid)
                {
                    unrelatedSaid = true;
                    Note?.Invoke($"her colour through the game's image effects: {got.Why}: left as it is");
                }
                else if (got.Spread > EffectsLaw.MaxSpread && !unevenSaid)
                {
                    unevenSaid = true;
                    Note?.Invoke($"her colour through the game's image effects: {got.Why}: the last reading stands (said once)");
                }
            }
            if (!effects) effectsLog[0] = effectsLog[1] = effectsLog[2] = 0;
            // The world about her (else the last reading stands, as when she walks out of the view).
            if (Strength > 0f && Her is Rect r)
            {
                var box = new SurroundLaw.Box(r.xMin, r.yMin, r.xMax, r.yMax);
                if (SurroundLaw.RowsDown(b, a, W, H, pairFlipped, box) is bool down) rowsDown = down;
                var about = SurroundLaw.Read(b, W, H, rowsDown, box, linear);
                if (about.Ok)
                {
                    var m = SurroundLaw.LightGain(about.R, about.G, about.B, Strength);
                    surroundHeld.Add(Math.Log(m[0]), Math.Log(m[1]), Math.Log(m[2]));
                    var held = surroundHeld.Median(); // one reading with someone in front of her moves nothing
                    for (int c = 0; c < 3; c++) surroundLog[c] = held[c];
                    nearHeld.Add(Math.Min(1, about.R), Math.Min(1, about.G), Math.Min(1, about.B));
                    var n = nearHeld.Median();
                    near = new Vec3(n[0], n[1], n[2]);
                    all = SurroundLaw.Whole(b, W, H, linear);
                    told = true;
                    surroundSaid = $"the world about her shows {about.R:0.00}/{about.G:0.00}/{about.B:0.00} ({about.Pixels} px{(rowsDown ? ", copies top row first" : "")}) at strength {Strength:0.##}, all of the picture {all.X:0.00}/{all.Y:0.00}/{all.Z:0.00}{(TellEngine ? " (told to her engine, which decides)" : "")}";
                }
            }
            if (Strength <= 0f) surroundLog[0] = surroundLog[1] = surroundLog[2] = 0;
            if (effectsSaid == null && surroundSaid == null && gotOne) return;
            // About a second to settle; the first reading at once.
            float now = Time.unscaledTime;
            double k = !gotOne ? 1 : 1 - Math.Exp(-(now - lastRead) / 1.0);
            lastRead = now;
            gotOne = true;
            for (int c = 0; c < 3; c++)
            {
                logGain[c] += (effectsLog[c] - logGain[c]) * k;
                logAbout[c] += (surroundLog[c] - logAbout[c]) * k;
            }
            line = string.Join("; ", new[] { effectsSaid, surroundSaid }.Where(x => x != null))
                   + $"{(stallMs > 0 ? $" (read in {stallMs:0.#} ms)" : "")}: her light ×{Gain.x:0.00}/{Gain.y:0.00}/{Gain.z:0.00}";
        }

        /// <summary>Her box in the camera's viewport, a little larger than her: from her feet and her
        /// height. Null when she is behind the camera.</summary>
        public static Rect? AreaOf(Camera cam, Vector3 feet, float height)
        {
            var up = Vector3.up * height;
            var side = cam.transform.right * (height * 0.3f);
            Vector2 min = new Vector2(float.MaxValue, float.MaxValue), max = new Vector2(float.MinValue, float.MinValue);
            for (int i = 0; i < 4; i++) // no array: this runs with every light message
            {
                var v = cam.WorldToViewportPoint(feet + ((i & 1) == 0 ? -side : side) + (i < 2 ? Vector3.zero : up));
                if (v.z <= 0f) return null;
                min = Vector2.Min(min, v);
                max = Vector2.Max(max, v);
            }
            var size = max - min;
            min -= size * 0.15f;
            max += size * 0.15f;
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }
    }
}
