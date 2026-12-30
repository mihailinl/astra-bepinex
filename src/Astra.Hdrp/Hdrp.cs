// SPDX-License-Identifier: MIT
using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using Astra.Bridge;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace Astra.Unity
{
    /// <summary>
    /// HDRP keeps the camera's depth as a mip-pyramid ATLAS (a texture array on most APIs) that a
    /// plain shader cannot sample, and frees it when the camera is done. So in HDRP she is drawn by a
    /// CUSTOM PASS on the main camera, after post-processing, with the camera's depth BUFFER bound
    /// beside its colour: she writes her own depth and the GPU tests it (the shader's pass 1).
    /// <para>
    /// Its own assembly, compiled against HDRP (10+: <c>CustomPass.Execute(CustomPassContext)</c>), loaded
    /// by reflection only in an HDRP game (<c>Adapters</c>), so the plugin itself never depends on HDRP.
    /// The foundation PROVES this class before the pass goes in (<c>AdapterProof.Prove</c> compiles all
    /// of it at load: an HDRP that lacks a member it names gets her without the pass, and one line in
    /// the log, never a broken camera); whatever still fails inside HDRP's render is caught there and
    /// switches the pass off (<see cref="Failed"/>). The light readings are OPTIONAL and outside the
    /// proof (<see cref="HdrpLight"/>): an HDRP that lacks what one of them names loses that reading only.
    /// </para>
    /// </summary>
    static class Hdrp
    {
        static CustomPassVolume volume;
        static AstraPass pass;

        /// <summary>Her pass inside HDRP's render: its first failure there switches it off for the
        /// session (said once, by the foundation, as it stands the adapter down).</summary>
        static readonly Feature running = new Feature("her pass inside the camera's HDRP render");

        /// <summary>Why her pass switched itself off inside HDRP's render; null while it runs. Read by
        /// reflection (<c>HdrpHook</c>) every frame: it then stands the adapter down.</summary>
        static string Failed() => running.Why;

        /// <summary>Put her pass on <paramref name="main"/>'s render (once; again when the main camera
        /// changes). Called by reflection.</summary>
        static bool Attach(Camera main, Compositor compositor)
        {
            if (volume == null)
            {
                var host = new GameObject("Astra (HDRP pass)") { hideFlags = HideFlags.HideAndDontSave };
                UnityEngine.Object.DontDestroyOnLoad(host);
                volume = host.AddComponent<CustomPassVolume>();
                volume.isGlobal = true;
                volume.injectionPoint = CustomPassInjectionPoint.AfterPostProcess;
                volume.priority = 1000;
                pass = new AstraPass { name = "Astra" };
                volume.customPasses.Add(pass);
            }
            pass.Compositor = compositor;
            volume.targetCamera = main; // only the camera she is composited for
            return true;
        }

        sealed class AstraPass : CustomPass
        {
            public Compositor Compositor;
            readonly MaterialPropertyBlock block = new MaterialPropertyBlock();

            // The FENCE around the body in its own method: a body that does not compile fails at the
            // fence's call, inside its try — never in HDRP's frame, which would drop the camera's
            // render graph. NoInlining keeps the body out of the fence.
            protected override void Execute(CustomPassContext ctx)
            {
                if (running.Off) return;
                try { Draw(ctx); }
                catch (Exception e) { running.Fail(e); }
            }

            [MethodImpl(MethodImplOptions.NoInlining)]
            void Draw(CustomPassContext ctx)
            {
                var c = Compositor;
                if (c == null || !c.PrepareForPass(ctx.hdCamera.camera, intoTexture: true, block)) return;
                var match = c.Match;
                var box = default(RectInt);
                bool read = match.Due && Box(ctx, match.Area.Value, match.RowsFromTop, LightMatch.MaxSide, out box);
                var refBox = default(RectInt);
                bool withRef = read && match.Reference is LightMatch.Thing thing && Box(ctx, thing.Area, match.RowsFromTop, LightMatch.ReferenceSide, out refBox, least: 2);
                if (read) Read(ctx, box, match, isBefore: true);
                // The thing beside her, as the world shows it before she is drawn.
                if (withRef) ReadReference(ctx, refBox, match);
                Copy(ctx, c, after: false);
                CoreUtils.SetRenderTarget(ctx.cmd, ctx.cameraColorBuffer, ctx.cameraDepthBuffer, ClearFlag.None);
                ctx.cmd.DrawProcedural(Matrix4x4.identity, c.Material, Compositor.DepthBufferPass, MeshTopology.Triangles, 3, 1, block);
                Copy(ctx, c, after: true);
                if (read)
                {
                    Read(ctx, box, match, isBefore: false);
                    match.Sent(box.width, box.height, injectionPoint.ToString(), withRef, ctx.hdCamera.actualHeight);
                }
            }

            static readonly Feature copying = new Feature("the light about her in the picture");

            /// <summary>The picture, small, right before she is drawn or right <paramref name="after"/>: what
            /// lights her besides the scene's lamps is read from it (<see cref="HdrpSeen"/>). A failure costs
            /// only that reading.</summary>
            static void Copy(CustomPassContext ctx, Compositor c, bool after)
            {
                if (copying.Off) return;
                try { HdrpSeen.Copy(ctx, c, after); }
                catch (Exception e)
                {
                    copying.Fail(e);
                    c.PictureCopyFailed(copying.Why);
                }
            }

            /// <summary>The box about her (viewport) in the camera's colour texture, pixels, at most
            /// <paramref name="maxSide"/> a side about its middle, at least <paramref name="least"/>.</summary>
            static bool Box(CustomPassContext ctx, Rect area, bool rowsFromTop, int maxSide, out RectInt box, int least = 4)
            {
                int w = ctx.hdCamera.actualWidth, h = ctx.hdCamera.actualHeight;
                float x0 = area.xMin * w, x1 = area.xMax * w;
                float y0 = rowsFromTop ? (1f - area.yMax) * h : area.yMin * h;
                float y1 = rowsFromTop ? (1f - area.yMin) * h : area.yMax * h;
                int bw = Mathf.Min(maxSide, Mathf.Max(1, Mathf.RoundToInt(x1 - x0)));
                int bh = Mathf.Min(maxSide, Mathf.Max(1, Mathf.RoundToInt(y1 - y0)));
                int bx = Mathf.Clamp(Mathf.RoundToInt((x0 + x1 - bw) * 0.5f), 0, Mathf.Max(0, w - bw));
                int by = Mathf.Clamp(Mathf.RoundToInt((y0 + y1 - bh) * 0.5f), 0, Mathf.Max(0, h - bh));
                box = new RectInt(bx, by, bw, bh);
                return bw >= least && bh >= least;
            }

            /// <summary>The read of the thing beside her, sent with the pair.</summary>
            static void ReadReference(CustomPassContext ctx, RectInt box, LightMatch match)
            {
                var rt = ctx.cameraColorBuffer.rt;
                if (rt == null) return;
                int pair = match.Next;
                ctx.cmd.RequestAsyncReadback(rt, 0, box.x, box.width, box.y, box.height, 0, 1, TextureFormat.RGBAFloat,
                    r => match.TookReference(r, pair));
            }

            /// <summary>One read of the box, queued in the pass's command buffer (it reads the colour as
            /// it is at this point of the frame); its answer comes back a few frames later.</summary>
            static void Read(CustomPassContext ctx, RectInt box, LightMatch match, bool isBefore)
            {
                var rt = ctx.cameraColorBuffer.rt;
                if (rt == null)
                {
                    match.Stop();
                    return;
                }
                int pair = match.Next;
                ctx.cmd.RequestAsyncReadback(rt, 0, box.x, box.width, box.y, box.height, 0, 1, TextureFormat.RGBAFloat,
                    r => match.Took(r, pair, isBefore));
            }
        }
    }

    /// <summary>The camera's finished picture, small, for <see cref="PictureGrade.PassCopy"/>. Its own class,
    /// outside the pass's proof (<see cref="Hdrp"/>): an HDRP that lacks what it names loses only this.</summary>
    static class HdrpSeen
    {
        static readonly RenderTexture[] textures = new RenderTexture[2];
        static readonly RTHandle[] handles = new RTHandle[2];

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Copy(CustomPassContext ctx, Compositor c, bool after)
        {
            var to = c.PictureCopy(ctx.hdCamera.camera, after);
            if (to == null) return;
            int i = after ? 1 : 0;
            if (textures[i] != to || handles[i] == null)
            {
                handles[i]?.Release(); // its texture is gone already: the foundation makes both anew
                textures[i] = to;
                handles[i] = RTHandles.Alloc(to);
            }
            HDUtils.BlitCameraTexture(ctx.cmd, ctx.cameraColorBuffer, handles[i], 0f, true);
            c.PictureCopied(after);
        }
    }

    /// <summary>
    /// The HDRP adapter's OPTIONAL readings — the camera's exposure, the sky's ambient probe, the fog
    /// volume — outside the pass's proof (<see cref="Hdrp"/>): an HDRP that lacks what one of them
    /// names (an older HDRP has no <c>LocalVolumetricFog</c>) loses that reading only. Each is bound and
    /// fenced on its own by the foundation.
    /// </summary>
    static class HdrpLight
    {
        static float exposure = -1;
        static bool reading;
        static float nextRead;
        static MethodInfo exposureTexture;
        static bool noExposure;
        static float log2Exposure;
        static bool hasLog2;
        static float lastReadbackAt = -1;
        static Camera lastCamera;
        static float cameraChangedAt = -100;

        /// <summary>
        /// The camera's current EXPOSURE multiplier: HDRP's lights are in physical units (lux,
        /// candela) and its picture is exposed, so her light is brought to the picture's scale with
        /// it. HDRP keeps it on the GPU (a 1×1 texture its shaders read, <c>GetCurrentExposureMultiplier</c>);
        /// it is read back a few times a second, smoothed in LOG2 with a 3 s time constant (a jump
        /// cut's exposure should ease like the game's own auto-exposure, not snap). A reading taken
        /// within 1 s of a camera CHANGE is dropped: HDRP's texture (and its history) briefly still
        /// reflects the old camera, and folding that in would yank her light toward it. 0 until the
        /// first valid reading. Called by reflection.
        /// </summary>
        static float Exposure(Camera cam)
        {
            if (cam != lastCamera)
            {
                lastCamera = cam;
                cameraChangedAt = Time.unscaledTime;
            }
            if (!reading && !noExposure && cam != null && Time.unscaledTime >= nextRead)
            {
                nextRead = Time.unscaledTime + 0.25f;
                // HDRenderPipeline.GetExposureTexture(HDCamera) is internal (HDRP 10–17): reflection.
                exposureTexture ??= typeof(HDRenderPipeline).GetMethod("GetExposureTexture",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, new[] { typeof(HDCamera) }, null);
                var pipeline = RenderPipelineManager.currentPipeline as HDRenderPipeline;
                if (exposureTexture == null || pipeline == null)
                {
                    noExposure = exposureTexture == null;
                }
                else if (exposureTexture.Invoke(pipeline, new object[] { HDCamera.GetOrCreate(cam) }) is RTHandle h && h.rt != null)
                {
                    reading = true;
                    AsyncGPUReadback.Request(h.rt, 0, TextureFormat.RGFloat, r =>
                    {
                        reading = false;
                        if (r.hasError) return;
                        var v = r.GetData<Vector2>()[0];
                        // (1, 0) is HDRP's EMPTY exposure texture (a camera cut, a history reset):
                        // not an exposure, keep the last.
                        if (!(v.x > 0 && !float.IsInfinity(v.x) && !(v.x == 1 && v.y == 0))) return;
                        if (Time.unscaledTime - cameraChangedAt < 1f) return; // still the old camera's history
                        float target = Mathf.Log(v.x, 2);
                        float now = Time.unscaledTime;
                        if (!hasLog2)
                        {
                            log2Exposure = target;
                            hasLog2 = true;
                        }
                        else
                        {
                            float dt = Mathf.Max(0, now - lastReadbackAt);
                            log2Exposure += (target - log2Exposure) * (1 - Mathf.Exp(-dt / 3f));
                        }
                        lastReadbackAt = now;
                        exposure = Mathf.Pow(2, log2Exposure);
                    });
                }
            }
            return exposure > 0 ? exposure : 0;
        }

        static FieldInfo skyManager;
        static MethodInfo ambientProbe;

        /// <summary>
        /// HDRP's AMBIENT light for <paramref name="cam"/> — the sky's probe it lights every moving thing
        /// with where no light probe reaches. HDRP does not keep <c>RenderSettings.ambientProbe</c>, so
        /// that one reads black, and she went black wherever the sun did not reach her. Physical units,
        /// as the game's own lights. All zero when it cannot be read. Called by reflection
        /// (<c>SkyManager.GetAmbientProbe(HDCamera)</c> is internal, HDRP 10–17).
        /// </summary>
        static SphericalHarmonicsL2 Ambient(Camera cam)
        {
            var pipeline = RenderPipelineManager.currentPipeline as HDRenderPipeline;
            if (pipeline == null || cam == null) return default;
            skyManager ??= typeof(HDRenderPipeline).GetField("m_SkyManager", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            var sky = skyManager?.GetValue(pipeline);
            if (sky == null) return default;
            ambientProbe ??= sky.GetType().GetMethod("GetAmbientProbe",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, new[] { typeof(HDCamera) }, null);
            return ambientProbe?.Invoke(sky, new object[] { HDCamera.GetOrCreate(cam) }) is SphericalHarmonicsL2 sh ? sh : default;
        }

        /// <summary>
        /// HDRP's fog BETWEEN the camera and <paramref name="to"/> (her chest) — the haze her picture,
        /// composited after HDRP's own fog, never sees — as the one exponential fog the engine draws:
        /// <c>density</c> = the optical depth along the way ÷ its length, so the engine's
        /// <c>exp(−density·d)</c> leaves exactly as much of her as the game's fog leaves of a thing
        /// standing there. Along the way, at <see cref="Steps"/> points: the camera's height fog
        /// (extinction 1/meanFreePath at and below baseHeight, falling as exp(−Δy/H) above it,
        /// H = 0.144765 × (maximumHeight − baseHeight), none past maxFogDistance), and — with volumetric
        /// fog on — every Local Volumetric Fog box the point is in, in priority order, by its blending
        /// mode, faded at its faces (positive/negative fade) and with the distance from the camera
        /// (distanceFadeStart..End). Its volume mask texture is not read.
        /// The colour: with volumetric fog, the boxes' and the fog's ALBEDO weighted by what each gives
        /// to the way (<c>kind</c> 0) — unlit: the foundation lights it with the light that lights her
        /// (<c>LightFeed.BuildFog</c>), through the fog's anisotropy and probe dimmer, returned with it. Without volumetric fog, the analytic fog's own: Sky Color's tint
        /// (<c>kind</c> 1: the foundation multiplies it by the sky's mean) or Constant Color times the
        /// exposure (<c>kind</c> 2, as it is). <c>(false, …)</c> with no Fog override, or nothing on the
        /// way. The CAMERA's own volume stack: HDRP updates only each camera's
        /// (HDCamera.UpdateVolumeAndPhysicalParameters → VolumeManager.Update(volumeStack, …)), never
        /// the shared VolumeManager.instance.stack, which held stale values. Called by reflection, once
        /// a light message.
        /// </summary>
        /// <summary>How far from <paramref name="cam"/> HDRP draws a directional light's shadows (its
        /// Shadows override, <c>HDShadowSettings.maxShadowDistance</c>, from the camera's own volume stack);
        /// past it the sun lights everything. 0 when there is no reading. Called by reflection, once a
        /// light message.</summary>
        static float ShadowDistance(Camera cam)
        {
            if (cam == null) return 0f;
            var shadows = HDCamera.GetOrCreate(cam).volumeStack?.GetComponent<HDShadowSettings>();
            return shadows != null ? shadows.maxShadowDistance.value : 0f;
        }

        static (bool enabled, float density, Color color, int kind, float anisotropy, float probe) ReadFogAlong(Camera cam, Vector3 to)
        {
            var none = (false, 0f, Color.black, 0, 0f, 1f);
            if (cam == null) return none;
            var hd = HDCamera.GetOrCreate(cam);
            var fog = hd.volumeStack?.GetComponent<UnityEngine.Rendering.HighDefinition.Fog>();
            if (fog == null || !fog.active || !fog.enabled.value) return none;
            var from = cam.transform.position;
            float d = Vector3.Distance(from, to);
            if (d < 0.05f) return none;

            float sigmaFog = 1f / Mathf.Max(fog.meanFreePath.value, 0.01f);
            float baseHeight = fog.baseHeight.value;
            float scaleHeight = 0.144765f * Mathf.Max(0.01f, fog.maximumHeight.value - baseHeight);
            float maxDistance = fog.maxFogDistance.value > 0 ? fog.maxFogDistance.value : float.MaxValue;
            Color fogAlbedo = fog.albedo.value;
            bool volumetric = fog.enableVolumetricFog.value && hd.frameSettings.IsEnabled(FrameSettingsField.Volumetrics);
            float extent = fog.depthExtent.value;
            if (volumetric && !noBoxes)
            {
                // Its own class: an HDRP without Local Volumetric Fog (before 12) fails only there.
                try { FogBoxes.Read(boxes); }
                catch (Exception) { noBoxes = true; boxes.Clear(); }
            }

            float tau = 0f;
            Color scattered = Color.black;
            for (int i = 0; i < Steps; i++)
            {
                float t = (i + 0.5f) / Steps;
                var p = Vector3.Lerp(from, to, t);
                float dist = t * d;
                float sigma = dist <= maxDistance ? sigmaFog * Mathf.Exp(-Mathf.Max(0f, p.y - baseHeight) / scaleHeight) : 0f;
                Color s = fogAlbedo * sigma;
                if (volumetric && dist <= extent)
                    foreach (var box in boxes)
                    {
                        float w = box.Weight(p, dist);
                        if (w <= 0f) continue;
                        Color bs = box.Albedo * box.Sigma;
                        switch (box.Blend)
                        {
                            case (int)LocalVolumetricFogBlendingMode.Overwrite:
                                sigma = Mathf.Lerp(sigma, box.Sigma, w);
                                s = Color.Lerp(s, bs, w);
                                break;
                            case (int)LocalVolumetricFogBlendingMode.Multiply:
                                float m = Mathf.Lerp(1f, box.Sigma, w);
                                sigma *= m;
                                s *= m;
                                break;
                            case (int)LocalVolumetricFogBlendingMode.Min:
                                if (box.Sigma < sigma) { sigma = Mathf.Lerp(sigma, box.Sigma, w); s = Color.Lerp(s, bs, w); }
                                break;
                            case (int)LocalVolumetricFogBlendingMode.Max:
                                if (box.Sigma > sigma) { sigma = Mathf.Lerp(sigma, box.Sigma, w); s = Color.Lerp(s, bs, w); }
                                break;
                            default: // Additive
                                sigma += w * box.Sigma;
                                s += bs * w;
                                break;
                        }
                    }
                tau += sigma;
                scattered += s;
            }
            if (!(tau > 1e-6f)) return none;
            float density = tau / Steps; // = optical depth / d: each sample stands for d/Steps metres
            if (volumetric)
                return (true, density, new Color(scattered.r / tau, scattered.g / tau, scattered.b / tau, 1f), 0,
                        Mathf.Clamp(fog.anisotropy.value, -1f, 1f), Mathf.Max(0f, fog.globalLightProbeDimmer.value));
            if (fog.colorMode.value == FogColorMode.ConstantColor)
            {
                float e = Exposure(cam);
                if (!(e > 0)) return none;
                var c = fog.color.value;
                return (true, density, new Color(c.r * e, c.g * e, c.b * e, 1f), 2, 0f, 1f);
            }
            var tint = fog.tint.value;
            return (true, density, new Color(tint.r, tint.g, tint.b, 1f), 1, 0f, 1f);
        }

        /// <summary>The points along the way the fog is summed at.</summary>
        const int Steps = 24;

        /// <summary>One Local Volumetric Fog box, as read for one light message.</summary>
        struct Box
        {
            public Vector3 Centre, Half, PositiveFade, NegativeFade;
            public Quaternion Inverse;
            public float Sigma, FadeStart, FadeEnd;
            public Color Albedo;
            public bool Invert;
            public int Priority;
            /// <summary>Its <c>LocalVolumetricFogBlendingMode</c>, as a number: the enum is HDRP 14's, and a
            /// field of its type would fail to load this class in an older HDRP (and with it every
            /// reading of <c>HdrpLight</c>). The cases compare with its values, constants in this build.</summary>
            public int Blend;

            /// <summary>How much of it is at <paramref name="p"/>, <paramref name="dist"/> metres from the
            /// camera: 0 outside, its face fades (fractions of its size) and its fade with distance.</summary>
            public float Weight(Vector3 p, float dist)
            {
                var l = Inverse * (p - Centre);
                if (Mathf.Abs(l.x) > Half.x || Mathf.Abs(l.y) > Half.y || Mathf.Abs(l.z) > Half.z) return 0f;
                // 0 at its negative face, 1 at its positive one.
                float ux = Half.x > 0 ? l.x / (2 * Half.x) + 0.5f : 0.5f;
                float uy = Half.y > 0 ? l.y / (2 * Half.y) + 0.5f : 0.5f;
                float uz = Half.z > 0 ? l.z / (2 * Half.z) + 0.5f : 0.5f;
                float f = Ramp(1 - ux, PositiveFade.x) * Ramp(1 - uy, PositiveFade.y) * Ramp(1 - uz, PositiveFade.z)
                        * Ramp(ux, NegativeFade.x) * Ramp(uy, NegativeFade.y) * Ramp(uz, NegativeFade.z);
                if (Invert) f = 1 - f;
                if (FadeEnd > FadeStart) f *= Mathf.Clamp01((FadeEnd - dist) / (FadeEnd - FadeStart));
                else if (dist > FadeEnd) return 0f;
                return f;
            }

            static float Ramp(float x, float fade) => fade > 1e-4f ? Mathf.Clamp01(x / fade) : 1f;
        }

        static readonly System.Collections.Generic.List<Box> boxes = new System.Collections.Generic.List<Box>();
        static bool noBoxes;

        /// <summary>The scene's Local Volumetric Fog boxes. A class of its own, so that an HDRP whose
        /// fog boxes differ from this build's (none before 12; no priority or blending mode before 14)
        /// loses the boxes, never the rest of <see cref="HdrpLight"/>.</summary>
        static class FogBoxes
        {
            static readonly System.Collections.Generic.List<LocalVolumetricFog> localFogs = new System.Collections.Generic.List<LocalVolumetricFog>();
            static float nextFogScan;
            static bool noBlending;

            /// <summary>The active boxes into <paramref name="into"/>, in priority order (a higher
            /// priority blends over a lower one).</summary>
            public static void Read(System.Collections.Generic.List<Box> into)
            {
                RefreshLocalFogs();
                into.Clear();
                foreach (var f in localFogs)
                {
                    if (f == null || !f.isActiveAndEnabled) continue;
                    var p = f.parameters;
                    // HDRP 14 blends boxes by priority and mode; an older one only adds them up.
                    int priority = 0, blend = (int)LocalVolumetricFogBlendingMode.Additive;
                    if (!noBlending)
                    {
                        try { Blending(p, out priority, out blend); }
                        catch (Exception) { noBlending = true; priority = 0; blend = (int)LocalVolumetricFogBlendingMode.Additive; }
                    }
                    into.Add(new Box
                    {
                        Centre = f.transform.position,
                        Half = p.size * 0.5f,
                        Inverse = Quaternion.Inverse(f.transform.rotation),
                        Sigma = 1f / Mathf.Max(p.meanFreePath, 0.01f),
                        Albedo = p.albedo,
                        PositiveFade = p.positiveFade,
                        NegativeFade = p.negativeFade,
                        Invert = p.invertFade,
                        FadeStart = p.distanceFadeStart,
                        FadeEnd = p.distanceFadeEnd,
                        Priority = priority,
                        Blend = blend,
                    });
                }
                into.Sort((a, b) => a.Priority.CompareTo(b.Priority));
            }

            /// <summary>A box's priority and blending mode, HDRP 14's: in an older HDRP this method fails
            /// to compile at its call, inside <see cref="Read"/>'s catch, and the boxes add up.</summary>
            [MethodImpl(MethodImplOptions.NoInlining)]
            static void Blending(LocalVolumetricFogArtistParameters p, out int priority, out int blend)
            {
                priority = p.priority;
                blend = (int)p.blendingMode;
            }

            /// <summary>The scene's Local Volumetric Fog boxes, rescanned every 2 s (a box can appear with
            /// a weather change or a level load).</summary>
            static void RefreshLocalFogs()
            {
                if (Time.unscaledTime < nextFogScan) return;
                nextFogScan = Time.unscaledTime + 2f;
                localFogs.Clear();
                localFogs.AddRange(UnityEngine.Object.FindObjectsOfType<LocalVolumetricFog>());
            }
        }
    }
}
