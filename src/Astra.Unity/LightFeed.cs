// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using Astra.Bridge;
using UnityEngine;
using UnityEngine.Rendering;

namespace Astra.Unity
{
    /// <summary>
    /// The game's light where SHE stands, sent as FACTS for the engine to style — this client never
    /// decides a look, only what is physically there:
    /// <list type="bullet">
    /// <item>the SUN — the scene's sun (or its brightest directional light), its colour and strength,
    /// and how much of her it reaches: 5 rays (head, chest, hips, both shoulders) cast toward it
    /// through every collider of the game (a roof, a tunnel, a rock), eased per light toward the
    /// measured value (an older engine applies it unsmoothed, and a raw jump would pop). Up to 3
    /// EXTRA realtime directional lights travel the same way, strongest first — omitted while an
    /// integration has chosen the sun, which then owns every directional light;</item>
    /// <item>the AMBIENT by direction — the game's light probes interpolated at her chest (LOCAL: what
    /// the game's own characters get there), else one scene-wide value (GLOBAL: the scene's ambient
    /// probe, or HDRP's own sky probe), or NONE when a physical pipeline hands back nothing at all —
    /// <c>ambientSrc</c> says which, and how OPEN the sky above her is (<c>open</c>) travels whenever
    /// it is not local, for the engine's own sky estimate;</item>
    /// <item>the LAMPS — the point and spot lights that reach her (a flashlight, a ceiling lamp), the
    /// eight strongest where she stands, none behind a wall (only a lamp the game draws a shadow for
    /// can be hidden; how much of her it reaches is eased), each flagged HELD when it rides the
    /// camera or the player — ranked unheld-first, so a carried light never bumps a bolted one out
    /// just by being brighter this instant. A lamp sent last time (unheld) keeps a slot while it
    /// still clears 70% of the weakest lamp it would have to displace, so two close lamps do not
    /// swap every message, but a genuinely new strongest lamp still gets in. Each pipeline
    /// attenuates its lights its own way; each lamp's strength is sent so that the engine's one law
    /// (<see cref="Lamp"/>) gives at her chest what THIS pipeline gives there.</item>
    /// </list>
    /// HDRP's lights are in physical units: they are brought to the picture's scale with the
    /// camera's exposure (<see cref="Exposure"/>) and, for direct light, its Lambert's 1/π; HDRP's
    /// per-light dimmer is folded in by reflection (<see cref="Compat.LightDimmer"/>), the primary sun
    /// included. Sent at most 20 times a second, and only when something changed.
    /// </summary>
    sealed class LightFeed
    {
        const int MaxLamps = 8;
        const int MaxSuns = 3;

        Light sun;
        float nextSearch, nextSend, nextLampSearch, nextSunScan, nextOpenAt = -1;
        float openShare;
        string last, ambientSrc = "none", sunNote;
        readonly List<string> sunNotes = new List<string>();
        readonly List<Light> sceneLights = new List<Light>();       // point/spot candidates for Lamps
        readonly List<Light> directionalLights = new List<Light>(); // directional candidates for suns
        readonly List<Candidate> candidates = new List<Candidate>();
        readonly List<Candidate> sunCandidates = new List<Candidate>();
        readonly List<Candidate> priority = new List<Candidate>();  // lamps, hysteresis-ordered
        readonly List<Lamp> lamps = new List<Lamp>();
        readonly List<string> lampNotes = new List<string>(); // Detail: each lamp considered, with its reach
        Color lampFog; // what the sent lamps give the fog at her chest, in her light's scale
        Vector3? viewFrom; // the camera this message is for, where it stands (the fog's phase angle)
        HashSet<int> lastIgnore = new HashSet<int>(); // this message's colliders that cast no shadow on her (hers, yours)
        readonly List<Sun> suns = new List<Sun>();                  // extra suns besides the primary
        readonly List<Light> sunLights = new List<Light>();         // their lights, in the same order (her fog)
        readonly HashSet<int> lastLampIds = new HashSet<int>();
        readonly HashSet<int> newLampIds = new HashSet<int>();
        readonly Dictionary<int, float> sunVisible = new Dictionary<int, float>(); // per-light eased Visible (GetInstanceID)
        readonly Dictionary<int, Vector2> lampReach = new Dictionary<int, Vector2>(); // per-lamp eased reach (x) and when (y)
        readonly List<Vector2> nearest = new List<Vector2>(); // (distance, index in priority) of the lamps a wall can hide
        readonly Vector3[] lampPoints = new Vector3[5]; // head, chest, hips and both shoulders, seen from one lamp
        readonly Vec3[] cube = new Vec3[6];
        readonly Vector3[] probeDirections =
            { Vector3.right, Vector3.left, Vector3.up, Vector3.down, Vector3.forward, Vector3.back };
        readonly Vector3[] points = new Vector3[3];     // head, chest, hips
        readonly Vector3[] fivePoints = new Vector3[5]; // head, chest, hips, +shoulder, -shoulder
        static readonly Vector3[] openRays = BuildOpenRays();

        /// <summary>HDRP: the camera's current exposure multiplier; 0 while unknown (1 elsewhere).</summary>
        public float Exposure { get; set; } = 1;

        /// <summary>True in HDRP: lights in physical units.</summary>
        public bool Physical { get; set; }

        /// <summary>The pipeline's own ambient probe where it does not keep the scene's (HDRP's sky
        /// probe), evaluated toward the given directions — null when it has none to give; an unset
        /// one = use <c>RenderSettings.ambientProbe</c>.</summary>
        public Func<Vector3[], Color[]> PipelineAmbient { get; set; }

        /// <summary>The game's own ambient (its integration's <c>UseAmbient</c>) toward the given directions,
        /// linear: null for "the scene's now". Unset (no integration gave one), the scene's is read exactly as
        /// before (<see cref="AmbientLaw.Pick"/>).</summary>
        public Func<Vector3[], Color[]> GameAmbient { get; set; }

        // The two readers AmbientLaw.Pick chooses between, made once (no allocation per message), and the
        // point the scene's is read at.
        Func<Color[]> readGame, readScene;
        Vector3 ambientAt;
        bool ambientFromGame;

        /// <summary>Said once, when the game's build has no light probe type at all (<see cref="Sh"/>).</summary>
        public Action<string> Note { get; set; }

        /// <summary>The game's build removed what reading its light probes / its ambient probe takes
        /// (<see cref="Sh"/>): skipped for the rest of the run — with no ambient probe, her ambient comes
        /// from <see cref="RenderSettings"/>' ambient COLOURS.</summary>
        static bool noLocalProbes, noAmbientProbe;
#if IL2CPP
        // The game's build removed the managed side of the read: it goes through the engine's own call
        // (ShNative) from then on.
        static bool nativeLocal, nativeAmbient;
#endif

        /// <summary>HDRP's fog between the camera and the point given (her chest), as one exponential fog
        /// (<see cref="Physical"/> only — Built-in/URP read <c>RenderSettings.fog</c> directly): its
        /// density, its colour and the colour's kind (0: an albedo the light at her lights; 1: a tint of
        /// the sky; 2: a colour as it is). Null = no adapter; <c>enabled</c> false = no fog on the way.</summary>
        public Func<Vector3, (bool enabled, float density, Color color, int kind, float anisotropy, float probe)> PipelineFog { get; set; }

        /// <summary>How far from the camera the pipeline draws a directional light's shadows (HDRP's Shadows
        /// override); 0 or none = everywhere. Past it the game's sun lights everything, so it lights her
        /// whatever stands between.</summary>
        public Func<float> PipelineShadowDistance { get; set; }

        // The HDRP fog as last sent, eased toward the fog read now (BuildFog): a camera stepping into a
        // fog box changed the fog's density and colour four- to fivefold from one message to the next,
        // and she flickered light and dark as the ship landed.
        double fogDensity, fogR, fogG, fogB;
        float fogAt = -1;
        /// <summary>The time the HDRP fog takes to come most of the way (1 − 1/e) to a new reading, seconds.</summary>
        const float FogEase = 0.3f;

        /// <summary>The integration's lights that must not light her (<c>IgnoreLights</c>): never a lamp,
        /// so never in the fog's light either. Null = none.</summary>
        public Func<Light, bool> Ignored { get; set; }

        /// <summary>Every lamp near her in <see cref="Summary"/>: its name, how much of her it reaches and
        /// what it gives her (the Diagnostics "Light" setting). For a tester chasing a light that flickers.</summary>
        public bool Detail { get; set; }

        /// <summary>Send <c>light.fog</c> at all — off for an engine whose <c>caps</c> left out
        /// <c>"light.fog"</c>; true (the default) for one that never said <c>caps</c>.</summary>
        public bool SendFog { get; set; } = true;

        /// <summary>URP's <c>2^postExposure</c> multiplier from an active ColorAdjustments override
        /// (1 = no change, every pipeline but URP 17): every light VALUE this feed sends — sun/extra
        /// sun intensities, the ambient scalar and cube, a lamp's intensity, the fog colour — is
        /// scaled by it, because URP applies it to the whole picture after grading, downstream of
        /// every one of these readings.</summary>
        public float PostExposure { get; set; } = 1f;

        /// <summary>What the game's image effects do to light, per channel, where she is drawn after them
        /// (<see cref="PictureGrade"/>; 1, 1, 1 elsewhere): every light value this feed sends — the sun's and
        /// a lamp's colour and intensity, the ambient and its cube, the fog colour — is multiplied by it, so
        /// her engine lights her as the game's grade, exposure and tonemapper would show her.</summary>
        public Vector3 Grade { get; set; } = Vector3.one;

        /// <summary>The engine takes <see cref="Grade"/> as <c>light.gain</c> (its <c>caps</c> has
        /// <c>light.gain</c>): sent as it is, it lands on her AFTER her band. False = an older engine,
        /// where it goes into the light values instead, and her band's curve flattens it.</summary>
        public bool GainField { get; set; }

        /// <summary>What the game's picture shows (<see cref="PictureGrade.Seen"/>), sent as <c>light.seen</c>;
        /// null = nothing read, or an engine that does not take the word.</summary>
        public Seen? Seen { get; set; }
        readonly List<Lamp> gradedLamps = new List<Lamp>();
        readonly List<Sun> gradedSuns = new List<Sun>();
        readonly Vec3[] gradedCube = new Vec3[6];

        /// <summary>What she was lit with last, for the log: one line a player can paste.</summary>
        public string Summary { get; private set; }

        struct Candidate
        {
            public Light Light;
            public float Score;
            public bool Held;
        }

        /// <summary>The message to send now, or null (nothing changed, not time yet).</summary>
        /// <param name="feet">Where she stands.</param>
        /// <param name="height">Her height in the game's units (her size included).</param>
        /// <param name="ignore">Colliders that never shade her (her player's).</param>
        /// <param name="chosen">True when the game's integration chose the sun (then <paramref name="choice"/>
        /// is it, or null for "no sun now"); false for the scene's own.</param>
        /// <param name="choice">The integration's sun.</param>
        /// <param name="camera">The main camera, for a lamp's <c>held</c> (and, nowhere else, its own
        /// light — a flashlight's cone is never read from the camera).</param>
        /// <param name="playerRoot">The local player's root, for <c>held</c> too; null = unknown.</param>
        /// <param name="look">The game integration's taste for her light band (<c>UseLook</c>); null =
        /// the engine's.</param>
        /// <param name="wantSummary">Build <see cref="Summary"/> this call (M5) — false the ~19 times
        /// out of 20 a second its caller would throw the interpolated text away unread.</param>
        public string Message(Vector3 feet, float height, HashSet<int> ignore, bool chosen, Light choice, Camera camera, GameObject playerRoot, Look? look, bool wantSummary = true)
        {
            if (Time.unscaledTime < nextSend) return null;
            nextSend = Time.unscaledTime + 0.05f;
            // Physical units with no exposure to bring them to the picture: send NO world light (she
            // keeps her own) rather than lux taken for display units, which would turn her white.
            if (Physical && !(Exposure > 0))
            {
                const string own = "{\"t\":\"light\"}";
                if (last == own) return null;
                last = own;
                return own;
            }
            viewFrom = camera != null ? camera.transform.position : (Vector3?)null;
            lastIgnore = ignore ?? lastIgnore;
            points[0] = feet + Vector3.up * (0.92f * height); // head
            points[1] = feet + Vector3.up * (0.72f * height); // chest
            points[2] = feet + Vector3.up * (0.5f * height);  // hips
            var chest = points[1];

            // The directional-light roster: its own cadence, independent of whether the integration
            // chooses the primary sun — "every other" light in the scene does not care who picked it.
            if (Time.unscaledTime > nextSunScan)
            {
                nextSunScan = Time.unscaledTime + 3f;
                FindDirectionals();
            }

            sunNotes.Clear();
            sunLights.Clear();
            if (chosen)
            {
                // The integration owns the directional lights (its null means "no sun right now"):
                // no extra suns travel besides whatever it chose.
                sun = choice;
                suns.Clear();
            }
            else
            {
                // "No sun" is a cached answer too (M7): with `sun == null` on its own, THIS clause
                // never expired, so a scene with no sun at all re-scanned every call (up to 20 Hz)
                // instead of every 3 s — `nextSearch` must gate a re-search regardless of what the
                // last one found. A currently-held sun going inactive still searches AT ONCE.
                if ((sun != null && !sun.isActiveAndEnabled) || Time.unscaledTime > nextSearch)
                {
                    sun = FindSun();
                    nextSearch = Time.unscaledTime + 3f;
                }
                BuildSuns(chest, height, ignore, camera, playerRoot);
            }
            Sun? s = BuildSun(sun, chest, height, ignore);
            // For the tester's line: how high the sun stands and what hides it from her chest.
            sunNote = null;
            if (Detail && wantSummary && sun != null && s.HasValue)
            {
                var toward = -sun.transform.forward;
                float up = Mathf.Asin(Mathf.Clamp(toward.normalized.y, -1f, 1f)) * Mathf.Rad2Deg;
                string by = s.Value.Visible < 1f ? Compat.ShadowedBy(chest, toward.normalized, 500f, ignore) : null;
                float reach = PipelineShadowDistance?.Invoke() ?? 0f;
                sunNote = $" ('{sun.name}', colour {s.Value.Color.X:0.##}/{s.Value.Color.Y:0.##}/{s.Value.Color.Z:0.##}" +
                          (sun.useColorTemperature ? $" at {sun.colorTemperature:0} K" : "") + $", {up:0}° above the horizon" + (up <= -3f ? ", under it" : by != null ? $", hidden by {by}" : "") +
                          (sun.shadows == LightShadows.None ? ", casts no shadow" : "") +
                          (reach > 0f && viewFrom.HasValue ? $", her {Vector3.Distance(viewFrom.Value, chest):0} m from the camera, its shadows to {reach:0.#} m" : "") + ")";
            }

            Ambient(chest);
            // A sky estimate from the sun's own openness, where the pipeline gave nothing of its own:
            // that call is the engine's now (it has ambientSrc and open to make it with).
            double? open = ambientSrc != "local" ? (double?)Open(chest, ignore) : null;

            Lamps(chest, height, ignore, camera, playerRoot);

            // The cube's mean as the one ambient colour too: an engine from before the cube reads that.
            double r = 0, g = 0, b = 0;
            foreach (var f in cube)
            {
                r += f.X / 6;
                g += f.Y / 6;
                b += f.Z / 6;
            }
            Fog? fog = SendFog ? BuildFog(s, open, r, g, b, chest) : null;
            string json = Grade == Vector3.one && Seen == null
                ? Messages.Light(s, new Vec3(Fine(r), Fine(g), Fine(b)), cube, lamps, ambientSrc, open, suns, look, fog)
                : GainField || Seen != null // an engine that takes `seen` takes `gain`
                    ? Messages.Light(s, new Vec3(Fine(r), Fine(g), Fine(b)), cube, lamps, ambientSrc, open, suns, look, fog,
                        Grade == Vector3.one ? (Vec3?)null : new Vec3(Grade.x, Grade.y, Grade.z), Seen)
                    : GradedLight(s, new Vec3(r, g, b), ambientSrc, open, look, fog);
            if (wantSummary)
            {
                int held = 0;
                foreach (var l in lamps) if (l.Held) held++;
                Summary = $"sun {(s.HasValue ? $"{s.Value.Intensity:0.##} × visible {s.Value.Visible:0.##}{sunNote}" : "none")}" +
                          (suns.Count > 0 ? $", +{suns.Count} sun{(suns.Count == 1 ? "" : "s")}" + (Detail && sunNotes.Count > 0 ? $" ({string.Join("; ", sunNotes)})" : "") : "") +
                          $", ambient {(r + g + b) / 3:0.####} ({(ambientFromGame ? "the game's" : ambientSrc)}" +
                          (ambientSrc != "local" ? $", open {openShare:0.##}" : "") + ")" +
                          $", {lamps.Count} lamp(s) of {candidates.Count}" +
                          (held > 0 ? $" ({held} held)" : "") +
                          (look.HasValue ? $", look {look.Value.Floor:0.##}..{look.Value.Ceiling:0.##}" + (look.Value.Slope is double sl ? $" slope {sl:0.##}" : "") : "") +
                          (fog.HasValue ? $", fog {fog.Value.Mode} " +
                              (fog.Value.Mode == "linear" ? $"{fog.Value.Start:0.#}..{fog.Value.End:0.#}m" : $"density {fog.Value.Density:0.###}") +
                              $" colour {fog.Value.Color.X:0.####}/{fog.Value.Color.Y:0.####}/{fog.Value.Color.Z:0.####}" : "") +
                          (Physical ? $", exposure {Exposure:0.######}" : "") +
                          (Detail && lampNotes.Count > 0 ? $"; lamps: {string.Join(", ", lampNotes)}" : "") +
                          (PostExposure != 1f ? $", post-exposure ×{PostExposure:0.###}" : "") +
                          (Grade != Vector3.one ? $", the game's picture ×{Grade.x:0.##}/{Grade.y:0.##}/{Grade.z:0.##}" +
                              (GainField ? " (on her after her band)" : " (in the light values)") : "");
            }
            if (json == null || json == last) return null;
            last = json;
            return json;
        }

        /// <summary>Forget what was sent, the lamp hysteresis's memory, the per-light visibility
        /// smoothing and the shadow-caster cache: a new session must be told again, from a clean
        /// slate.</summary>
        public void Reset()
        {
            last = null;
            lastLampIds.Clear();
            sunVisible.Clear();
            lampReach.Clear();
            fogAt = -1;
            Compat.ClearShadowCache();
        }

        /// <summary>What turns one of this pipeline's DIRECT light intensities into the picture's
        /// scale: HDRP's lux and candela times the exposure, over its Lambert's π; 1 elsewhere — and,
        /// on top of either, URP's post-exposure (<see cref="PostExposure"/>), which URP applies
        /// after every one of these readings.</summary>
        float DirectScale => (Physical ? Exposure / Mathf.PI : 1f) * PostExposure;

        /// <summary>The engine's ceiling for any light channel (astra-companion
        /// <c>src/platform/bridge/protocol/light.rs</c>, <c>MAX_LIGHT</c>): one channel above it and the
        /// engine refuses the whole <c>light</c> message.</summary>
        const double MaxLight = 16;

        /// <summary>A lit fog channel within the engine's bounds: the lamps' light grows as 1/d² at her chest,
        /// and a flashlight held right at her could pass the ceiling, which would cost her every light
        /// exactly under it.</summary>
        static double FogChannel(double v) => Math.Min(MaxLight, Math.Max(0, v));

        /// <summary>The haze her picture, composited after the game's own post-processing, never
        /// sees. Built-in/URP: <c>RenderSettings.fog</c> verbatim (colour, mode, density/extent).
        /// HDRP (<see cref="Physical"/>): the fog between the camera and her chest through
        /// <see cref="PipelineFog"/> — an equivalent density and, with volumetric fog, its unlit albedo,
        /// weighted by what each fog gives to the way; that fog is LIT HERE, as HDRP's volumetric lighting
        /// lights it — each light's illuminance times the phase function toward the camera
        /// (<see cref="Phase"/>, the fog's anisotropy) and its volumetric dimmer, never the light a surface
        /// returns — with the light that lights her: her ambient (<paramref name="ar"/>..<paramref name="ab"/>,
        /// the cube's mean, times the fog's probe dimmer), the sun as
        /// far as the sky over her is open (<paramref name="open"/> — the fog is the air between the
        /// camera and her, lit where she herself may stand in a shadow; none where her ambient comes
        /// from local probes, which then carry it), and the lamps at her chest with their cones. With
        /// no light the fog is black ON PURPOSE: she goes dark with the scene, and under a flashlight
        /// the haze around her takes its light. Every colour takes <see cref="PostExposure"/> like every
        /// other light value. Without volumetric fog, HDRP's analytic colour: Sky Color's tint times the
        /// sky's mean, or Constant Color as it is. Density and colour are eased (<see cref="FogEase"/>);
        /// every channel within the engine's ceiling. Null when there is no fog, or a misconfigured scene's numbers would not
        /// pass the engine's bounds (end &lt;= start, a non-positive density) — dropping only the fog,
        /// never the rest of the message.</summary>
        Fog? BuildFog(Sun? sun, double? open, double ar, double ag, double ab, Vector3 chest)
        {
            if (Physical)
            {
                // Named explicitly: a bare `var` here would merge the ternary's branches into an
                // UNNAMED tuple type (the literal fallback carries no names), and `.enabled` below
                // would not compile.
                (bool enabled, float density, Color color, int kind, float anisotropy, float probe) f = PipelineFog != null ? PipelineFog(chest) : default;
                if (!f.enabled || !(f.density > 0))
                {
                    fogAt = -1; // nothing to ease from: the next fog starts where it is read
                    return null;
                }
                double cr, cg, cb;
                switch (f.kind)
                {
                    case 1: // Sky Color: its tint over the sky's mean, already on the picture's scale
                        cr = f.color.r * ar;
                        cg = f.color.g * ag;
                        cb = f.color.b * ab;
                        break;
                    case 2: // Constant Color, exposed by the adapter
                        cr = f.color.r * PostExposure;
                        cg = f.color.g * PostExposure;
                        cb = f.color.b * PostExposure;
                        break;
                    default:
                        // The light the fog itself scatters toward the camera, as HDRP's volumetric
                        // lighting gives it: a light's illuminance times the PHASE function toward the
                        // camera (Cornette-Shanks, the fog's anisotropy) times its volumetric dimmer, and
                        // the sky's probe times the fog's probe dimmer. Not the light a surface facing it
                        // returns (illuminance / π): the sun lit her fog four times too bright, and she
                        // stood out of the storm brighter than the haze round her.
                        // Her ambient (the cube's mean = the mean radiance an isotropic fog takes) is in the
                        // picture's scale with PostExposure; the sun's intensity and the lamps' light carry
                        // DirectScale (… / π), which holds PostExposure too.
                        // Each sun lights the fog where its shadow does not fall: HDRP shadows every
                        // voxel of the way from its shadow map, so the share is measured ALONG the camera's
                        // way to her, not by the open sky above her (a sun on the horizon behind a hill
                        // lit her fog blue at night while the game's stood dark). The extra suns too: a
                        // shadowless fill lights all of it.
                        double fr = 0, fg = 0, fb = 0;
                        void AddSun(Light l, Sun su)
                        {
                            float share = SunAlongWay(l, chest, open);
                            if (share <= 0f) return;
                            float dimmer = Compat.LightDimmer(l);
                            // The angle between the way to the sun and the camera's ray to her (HDRP's cosθ).
                            float cos = viewFrom.HasValue ? Vector3.Dot(-l.transform.forward.normalized, (chest - viewFrom.Value).normalized) : 0f;
                            double lit = su.Intensity * share * Math.PI * Phase(f.anisotropy, cos)
                                         * (dimmer > 1e-4f ? Compat.VolumetricDimmer(l) / dimmer : 1f);
                            fr += su.Color.X * lit;
                            fg += su.Color.Y * lit;
                            fb += su.Color.Z * lit;
                        }
                        if (sun.HasValue && this.sun != null) AddSun(this.sun, sun.Value);
                        for (int i = 0; i < suns.Count && i < sunLights.Count; i++) AddSun(sunLights[i], suns[i]);
                        double probe = f.probe;
                        cr = f.color.r * (ar * probe + lampFog.r + fr);
                        cg = f.color.g * (ag * probe + lampFog.g + fg);
                        cb = f.color.b * (ab * probe + lampFog.b + fb);
                        break;
                }
                float now = Time.unscaledTime;
                if (fogAt < 0 || now - fogAt > 1f)
                {
                    fogDensity = f.density;
                    fogR = cr;
                    fogG = cg;
                    fogB = cb;
                }
                else
                {
                    double k = 1 - Math.Exp(-(now - fogAt) / FogEase);
                    fogDensity += (f.density - fogDensity) * k;
                    fogR += (cr - fogR) * k;
                    fogG += (cg - fogG) * k;
                    fogB += (cb - fogB) * k;
                }
                fogAt = now;
                return new Fog
                {
                    Color = new Vec3(Fine(FogChannel(fogR)), Fine(FogChannel(fogG)), Fine(FogChannel(fogB))),
                    Mode = "exp",
                    Density = Quantise(fogDensity),
                };
            }
            if (!RenderSettings.fog) return null;
            Color c = RenderSettings.fogColor.linear;
            var color = new Vec3(Fine(c.r * PostExposure), Fine(c.g * PostExposure), Fine(c.b * PostExposure));
            switch (RenderSettings.fogMode)
            {
                case UnityEngine.FogMode.Linear:
                    double start = RenderSettings.fogStartDistance, end = RenderSettings.fogEndDistance;
                    return end > start && start >= 0
                        ? new Fog { Color = color, Mode = "linear", Start = Quantise(start), End = Quantise(end) }
                        : (Fog?)null;
                case UnityEngine.FogMode.ExponentialSquared:
                    return RenderSettings.fogDensity > 0 ? new Fog { Color = color, Mode = "exp2", Density = Quantise(RenderSettings.fogDensity) } : (Fog?)null;
                default: // Exponential
                    return RenderSettings.fogDensity > 0 ? new Fog { Color = color, Mode = "exp", Density = Quantise(RenderSettings.fogDensity) } : (Fog?)null;
            }
        }

        /// <summary>How much of the camera's way to her a sun lights: the share of four points along it
        /// (eighths 1, 3, 5, 7) with no shadow caster toward it — all of it for a light with no shadow, and
        /// past the distance the pipeline draws its shadows to. With no camera, the open sky above her.</summary>
        float SunAlongWay(Light l, Vector3 chest, double? open)
        {
            if (l == null) return 0f;
            if (l.shadows == LightShadows.None) return 1f;
            if (!viewFrom.HasValue) return open.HasValue ? (float)open.Value : 0f;
            var toward = -l.transform.forward.normalized;
            float reach = PipelineShadowDistance?.Invoke() ?? 0f;
            int lit = 0;
            for (int i = 0; i < 4; i++)
            {
                float t = (2 * i + 1) / 8f;
                var p = Vector3.Lerp(viewFrom.Value, chest, t);
                if ((reach > 0f && Vector3.Distance(viewFrom.Value, p) > reach) || !Compat.Shadowed(p, toward, 500f, lastIgnore)) lit++;
            }
            return lit / 4f;
        }

        /// <summary>HDRP's Cornette-Shanks phase function for anisotropy <paramref name="g"/> at
        /// <paramref name="cos"/> (the way to the light · the camera's ray): what share of the light an
        /// isotropic-to-forward fog scatters toward the camera, per steradian; 1/(4π) averaged over every way.</summary>
        static double Phase(float g, float cos)
        {
            double gg = g * g;
            return 3.0 / (8.0 * Math.PI) * (1 - gg) / (2 + gg) * (1 + cos * cos) / Math.Pow(Math.Max(1e-4, 1 + gg - 2 * g * cos), 1.5);
        }

        /// <summary>The sun struct for one directional light (the primary or an extra): its colour
        /// times HDRP's per-light dimmer (<see cref="Compat.LightDimmer"/>), normalised, and how much
        /// of her it reaches (<see cref="SunVisible"/>). Null when it contributes nothing.</summary>
        Sun? BuildSun(Light l, Vector3 chest, float height, HashSet<int> ignore)
        {
            if (l == null) return null;
            var toward = -l.transform.forward;
            var c = Rgb(l) * Compat.LightDimmer(l);
            float peak = Mathf.Max(c.r, Mathf.Max(c.g, c.b));
            if (peak <= 1e-4f) return null;
            // A light that casts no shadow (a fill light from one side, as games light a world with no
            // ambient), or her past the distance the pipeline draws the sun's shadows to: nothing hides
            // it, not even the ground under a sun below the horizon; the game lights its world so.
            float raw = l.shadows == LightShadows.None || BeyondSunShadows(chest) ? 1f : SunVisible(chest, height, toward, ignore);
            return new Sun
            {
                Dir = Wire.Of(toward.normalized),
                Color = new Vec3(c.r / peak, c.g / peak, c.b / peak),
                Intensity = Quantise(peak * DirectScale),
                Visible = Quantise(Eased(l, raw)),
            };
        }

        /// <summary>She stands farther from the camera than the pipeline draws the sun's shadows.</summary>
        bool BeyondSunShadows(Vector3 chest)
        {
            if (!Physical || PipelineShadowDistance == null || !viewFrom.HasValue) return false;
            float d = PipelineShadowDistance();
            return d > 0f && Vector3.Distance(viewFrom.Value, chest) > d;
        }

        /// <summary>Eases a light's raw <see cref="SunVisible"/> toward what was just measured, at most
        /// 0.15 per message — kept PER LIGHT (the primary sun and each extra sun have their own
        /// memory, by <c>GetInstanceID</c>) so an older engine, which applies <c>visible</c> unsmoothed,
        /// does not see it pop. Seeded with the raw value the first time a light is seen.</summary>
        float Eased(Light l, float raw)
        {
            int id = l.GetInstanceID();
            float v = sunVisible.TryGetValue(id, out float previous) ? Mathf.MoveTowards(previous, raw, 0.15f) : raw;
            sunVisible[id] = v;
            return v;
        }

        /// <summary>How much of a directional light reaches her: the share of 5 rays — head, chest,
        /// hips and both shoulders — that meet no shadow caster between the point and the light. The
        /// shoulders sit 0.18·height off chest along the horizontal axis PERPENDICULAR to the light's
        /// OWN horizontal direction (world X when it is straight up) — never the camera's, so turning
        /// the camera never changes what "both shoulders" means.</summary>
        float SunVisible(Vector3 chest, float height, Vector3 toward, HashSet<int> ignore)
        {
            if (toward.y <= -0.05f) return 0;
            var flat = new Vector2(toward.x, toward.z);
            var side = flat.sqrMagnitude > 1e-6f ? new Vector3(-flat.y, 0, flat.x).normalized : Vector3.right;
            fivePoints[0] = points[0];
            fivePoints[1] = points[1];
            fivePoints[2] = points[2];
            fivePoints[3] = chest + side * (0.18f * height);
            fivePoints[4] = chest - side * (0.18f * height);
            int lit = 0;
            foreach (var p in fivePoints)
                if (!Compat.Shadowed(p, toward, 500f, ignore)) lit++;
            return lit / (float)fivePoints.Length;
        }

        /// <summary>Every enabled, non-baked directional light in a loaded scene — the candidates for
        /// <see cref="suns"/> (and the primary sun's own rival pool, through <see cref="FindSun"/>'s
        /// separate scan). Rescanned every 3 s.</summary>
        void FindDirectionals()
        {
            directionalLights.Clear();
            foreach (var l in Compat.FindAll<Light>())
                if (l != null && l.isActiveAndEnabled && l.type == LightType.Directional && l.gameObject.scene.IsValid() && !InProbes(l))
                    directionalLights.Add(l);
        }

        /// <summary>Up to <see cref="MaxSuns"/> extra directional lights besides the primary
        /// <see cref="sun"/>, strongest first (ranked fresh every call — the roster is cached, the
        /// scoring is not). Skips a light riding the camera or the player (a viewmodel light, never
        /// a fact about the world) and one with <c>cullingMask == 0</c> (lighting nothing).</summary>
        void BuildSuns(Vector3 chest, float height, HashSet<int> ignore, Camera camera, GameObject playerRoot)
        {
            sunCandidates.Clear();
            foreach (var l in directionalLights)
            {
                if (l == null || l == sun || !l.isActiveAndEnabled || l.cullingMask == 0) continue;
                var t = l.transform;
                if (camera != null && t.IsChildOf(camera.transform)) continue;
                if (playerRoot != null && t.IsChildOf(playerRoot.transform)) continue;
                var c = Rgb(l) * Compat.LightDimmer(l);
                float score = Mathf.Max(c.r, Mathf.Max(c.g, c.b));
                if (score > 1e-4f) sunCandidates.Add(new Candidate { Light = l, Score = score });
            }
            sunCandidates.Sort((a, b) => b.Score.CompareTo(a.Score));
            suns.Clear();
            for (int i = 0; i < sunCandidates.Count && suns.Count < MaxSuns; i++)
            {
                var built = BuildSun(sunCandidates[i].Light, chest, height, ignore);
                if (!built.HasValue) continue;
                suns.Add(built.Value);
                sunLights.Add(sunCandidates[i].Light);
                if (Detail)
                {
                    var l = sunCandidates[i].Light;
                    float up = Mathf.Asin(Mathf.Clamp(-l.transform.forward.normalized.y, -1f, 1f)) * Mathf.Rad2Deg;
                    sunNotes.Add($"'{l.name}' {built.Value.Intensity:0.##} × visible {built.Value.Visible:0.##}, {up:0}°, colour {built.Value.Color.X:0.##}/{built.Value.Color.Y:0.##}/{built.Value.Color.Z:0.##}" +
                                 (l.shadows == LightShadows.None ? ", no shadow" : ""));
                }
            }
        }

        /// <summary>The ambient cube at <paramref name="at"/>, in the bridge's axes (z flips: Unity's
        /// +Z face is the bridge's −Z) — and where it came from (<see cref="ambientSrc"/>): LOCAL light
        /// probes interpolated here, GLOBAL one scene-wide value (<c>RenderSettings.ambientProbe</c>,
        /// HDRP's own sky probe via <see cref="PipelineAmbient"/>, or — in a build with no probe type —
        /// the scene's ambient colours), or NONE — a physical pipeline (HDRP) that gave neither, so the
        /// cube reads all zero.</summary>
        void Ambient(Vector3 at)
        {
            // The game's ambient when its integration gives one now; else the scene's, read as always.
            ambientAt = at;
            readGame ??= () => GameAmbient?.Invoke(probeDirections);
            readScene ??= () => SceneAmbient(ambientAt);
            Color[] c = AmbientLaw.Pick(GameAmbient != null ? readGame : null, readScene, out ambientFromGame);
            if (ambientFromGame) ambientSrc = "global"; // one value the game gives for where she is
            float scale = (Physical ? Exposure : 1f) * PostExposure;
            Vec3 Face(int i) => new Vec3(Fine(Mathf.Max(0, c[i].r) * scale), Fine(Mathf.Max(0, c[i].g) * scale), Fine(Mathf.Max(0, c[i].b) * scale));
            cube[0] = Face(0);
            cube[1] = Face(1);
            cube[2] = Face(2);
            cube[3] = Face(3);
            cube[4] = Face(5); // the bridge's +Z is Unity's −Z
            cube[5] = Face(4);
            // A physical pipeline's sky probe that answered with nothing (HDRP with no sky, Lethal
            // Company) is no reading, not a black sky: the engine estimates one from the sun. A game's
            // own dark ambient is its night, and travels as it is.
            if (Physical && ambientSrc == "global" && !ambientFromGame && Dark(cube)) ambientSrc = "none";
        }

        /// <summary>The scene's ambient at <paramref name="at"/>, toward <see cref="probeDirections"/>, and
        /// where it came from (<see cref="ambientSrc"/>): never null (all zero when there is none).</summary>
        Color[] SceneAmbient(Vector3 at)
        {
            // Each read is its own guarded call (Sh's methods never inline): a build that removed only
            // the light-probe query keeps the scene's ambient probe, and one without either keeps its
            // ambient colours.
            Color[] c = null;
            if (!noLocalProbes)
            {
                try
                {
                    c = LocalProbes(at);
                    if (c != null) ambientSrc = "local";
                }
                catch (Exception e) when (Compat.Stripped(e))
                {
                    noLocalProbes = true;
                    Note?.Invoke($"this game's build cannot read its light probes ({e.GetType().Name}): her ambient is the scene's");
                }
            }
            if (c == null && (c = PipelineAmbient?.Invoke(probeDirections)) != null) ambientSrc = "global";
            if (c == null && !noAmbientProbe)
            {
                try
                {
                    c = AmbientProbe();
                    ambientSrc = Physical ? "none" : "global";
                }
                catch (Exception e) when (Compat.Stripped(e))
                {
                    noAmbientProbe = true;
                    Note?.Invoke($"this game's build has no ambient probe ({e.GetType().Name}): her ambient comes from its ambient colours");
                }
            }
            if (c == null && noAmbientProbe && (c = Flat()) != null) ambientSrc = "global";
            if (c == null)
            {
                ambientSrc = "none";
                c = new Color[probeDirections.Length];
            }
            return c;
        }

        /// <summary>Light probes at <paramref name="at"/> (<see cref="Sh.Local"/>). IL2CPP: where the game's
        /// build removed the managed side, through the engine's own call (<see cref="ShNative"/>); only
        /// when that fails too does the caller give the probes up.</summary>
        Color[] LocalProbes(Vector3 at)
        {
#if IL2CPP
            if (nativeLocal) return ShNative.Local(at, probeDirections);
            try
            {
                return Sh.Local(at, probeDirections);
            }
            catch (Exception e) when (Compat.Stripped(e))
            {
                nativeLocal = true;
                Note?.Invoke($"this game's build removed reading its light probes ({e.GetType().Name}): read through the engine's own call");
                return ShNative.Local(at, probeDirections);
            }
#else
            return Sh.Local(at, probeDirections);
#endif
        }

        /// <summary>The scene's ambient probe (<see cref="Sh.Global"/>), as <see cref="LocalProbes"/>.</summary>
        Color[] AmbientProbe()
        {
#if IL2CPP
            if (nativeAmbient) return ShNative.Global(probeDirections);
            try
            {
                return Sh.Global(probeDirections);
            }
            catch (Exception e) when (Compat.Stripped(e))
            {
                nativeAmbient = true;
                Note?.Invoke($"this game's build removed its ambient probe ({e.GetType().Name}): read through the engine's own call");
                return ShNative.Global(probeDirections);
            }
#else
            return Sh.Global(probeDirections);
#endif
        }

        /// <summary>A game's Trilight toward <paramref name="directions"/> (<see cref="AmbientLaw.Band"/>):
        /// the sky's colour on what faces up, the equator's sideways, the ground's down. Refused (as the
        /// integration's fault) when a colour is not finite.</summary>
        internal static Color[] Trilight(Color sky, Color equator, Color ground, Vector3[] directions)
        {
            var bands = new[] { Checked(sky), Checked(equator), Checked(ground) };
            var faces = new Color[directions.Length];
            for (int i = 0; i < faces.Length; i++) faces[i] = bands[AmbientLaw.Band(directions[i].y)];
            return faces;
        }

        static Color Checked(Color c)
        {
            var v = AmbientLaw.Checked(c.r, c.g, c.b);
            return new Color((float)v.X, (float)v.Y, (float)v.Z);
        }

        /// <summary>
        /// A build with no ambient probe: the scene's ambient COLOURS — Trilight's sky above, equator
        /// around, ground below; a Flat scene's one colour everywhere. Linear, like the probe it stands
        /// in for (Unity keeps these colours in gamma). Null for a Skybox scene (its colours are
        /// leftovers nothing renders with: the engine's own estimate is better) and when even these
        /// were removed.
        /// </summary>
        Color[] Flat()
        {
            try
            {
                return FlatColours();
            }
            catch (Exception e) when (Compat.Stripped(e))
            {
                return null;
            }
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        Color[] FlatColours()
        {
            var mode = RenderSettings.ambientMode;
            if (mode == AmbientMode.Skybox) return null;
            bool tri = mode == AmbientMode.Trilight, linear = QualitySettings.activeColorSpace == ColorSpace.Linear;
            Color Lin(Color g) => linear ? g.linear : g;
            Color sky = Lin(RenderSettings.ambientSkyColor);
            Color equator = tri ? Lin(RenderSettings.ambientEquatorColor) : sky, ground = tri ? Lin(RenderSettings.ambientGroundColor) : sky;
            var faces = new Color[probeDirections.Length];
            for (int i = 0; i < faces.Length; i++)
                faces[i] = probeDirections[i].y > 0.5f ? sky : probeDirections[i].y < -0.5f ? ground : equator;
            return faces;
        }

        static bool Dark(Vec3[] faces)
        {
            foreach (var f in faces)
                if (0.2126 * f.X + 0.7152 * f.Y + 0.0722 * f.Z > 1e-4) return false;
            return true;
        }

        static Vector3[] BuildOpenRays()
        {
            var rays = new Vector3[9];
            rays[0] = Vector3.up;
            float horizontal = Mathf.Cos(45f * Mathf.Deg2Rad), vertical = Mathf.Sin(45f * Mathf.Deg2Rad);
            for (int i = 0; i < 8; i++)
            {
                float azimuth = i * 45f * Mathf.Deg2Rad;
                rays[1 + i] = new Vector3(horizontal * Mathf.Sin(azimuth), vertical, horizontal * Mathf.Cos(azimuth));
            }
            return rays;
        }

        /// <summary>How much of the sky above <paramref name="at"/> is open: the share of 9 rays — one
        /// straight up, eight at 45° elevation every 45° of azimuth — that meet no shadow caster within
        /// 60 units. Recomputed at most every 0.25 s: a per-message freshness would cost it nothing it
        /// needs.</summary>
        double Open(Vector3 at, HashSet<int> ignore)
        {
            if (Time.unscaledTime >= nextOpenAt)
            {
                nextOpenAt = Time.unscaledTime + 0.25f;
                int open = 0;
                foreach (var d in openRays)
                    if (!Compat.Shadowed(at, d, 60f, ignore)) open++;
                openShare = open / (float)openRays.Length;
            }
            return openShare;
        }

        /// <summary>The eight strongest point and spot lights at her chest, none behind a wall — a lamp
        /// with no shadow is never hidden; one with a shadow is asked with five rays (the nearest
        /// <see cref="MaxLampRays"/>) or one, and its reach eased over <see cref="LampEase"/>.
        /// Candidates are ranked unheld-first (by score), held ones last, so a carried light never
        /// bumps a bolted one out of the top 8 just by being brighter this instant; the fresh top 8
        /// of that order is the start. A lamp sent last time (unheld, and not already in the top 8)
        /// then displaces the weakest unheld lamp in the top 8 that is not itself an incumbent,
        /// PROVIDED it still clears 70% of that lamp's score — so two close lamps do not swap every
        /// message, but a lamp that beats an incumbent by more than 1/0.7 gets in at once.</summary>
        void Lamps(Vector3 chest, float height, HashSet<int> ignore, Camera camera, GameObject playerRoot)
        {
            if (Time.unscaledTime > nextLampSearch)
            {
                nextLampSearch = Time.unscaledTime + 2f;
                sceneLights.Clear();
                foreach (var l in Compat.FindAll<Light>())
                    if (l != null && (l.type == LightType.Point || l.type == LightType.Spot) && l.gameObject.scene.IsValid())
                        sceneLights.Add(l);
            }
            candidates.Clear();
            foreach (var l in sceneLights)
            {
                if (l == null || !l.isActiveAndEnabled || l.intensity <= 0 || l.range <= 0 || l.cullingMask == 0 || InProbes(l)) continue;
                if (Ignored != null && Ignored(l)) continue;
                float d = Vector3.Distance(l.transform.position, chest);
                if (d >= l.range) continue;
                var c = Rgb(l);
                // HDRP's per-light dimmer as the send below has it: a lamp dimmed to nothing takes no slot.
                float score = Falloff(l, d) * Cone(l, chest) * (0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b) * DirectScale * Compat.LightDimmer(l);
                // Held is decided HERE, before ranking: the rank and the hysteresis swap below both need it.
                if (score > 0.01f) candidates.Add(new Candidate { Light = l, Score = score, Held = Held(l, camera, playerRoot) });
            }
            // Unheld first (by score), held last (by score): held lamps never compete with the world's
            // own lamps for a slot, they only take one left over.
            candidates.Sort((a, b) => a.Held != b.Held ? (a.Held ? 1 : -1) : b.Score.CompareTo(a.Score));

            priority.Clear();
            int fresh = Mathf.Min(MaxLamps, candidates.Count);
            for (int i = 0; i < fresh; i++) priority.Add(candidates[i]);

            // Every candidate OUTSIDE the fresh top 8: an unheld one sent last time (an incumbent) may
            // reclaim a slot from the weakest unheld lamp in the top 8 that is not itself an incumbent.
            for (int i = fresh; i < candidates.Count; i++)
            {
                var incumbent = candidates[i];
                if (incumbent.Held || !lastLampIds.Contains(incumbent.Light.GetInstanceID())) continue;
                int weakest = -1;
                for (int j = 0; j < priority.Count; j++)
                {
                    if (priority[j].Held || lastLampIds.Contains(priority[j].Light.GetInstanceID())) continue;
                    if (weakest < 0 || priority[j].Score < priority[weakest].Score) weakest = j;
                }
                if (weakest >= 0 && incumbent.Score >= 0.7f * priority[weakest].Score) priority[weakest] = incumbent;
            }

            // The lamps a wall can hide (the game draws a shadow for them), nearest first: only the
            // nearest few are asked with all five rays, so the cost stays the same however many
            // lamps a room holds.
            nearest.Clear();
            for (int i = 0; i < priority.Count; i++)
                if (priority[i].Light.shadows != LightShadows.None)
                    nearest.Add(new Vector2(Vector3.Distance(priority[i].Light.transform.position, chest), i));
            nearest.Sort((a, b) => a.x.CompareTo(b.x));
            if (lampReach.Count > 512) lampReach.Clear(); // lamps of scenes long unloaded

            lamps.Clear();
            newLampIds.Clear();
            lampFog = Color.black;
            lampNotes.Clear();
            for (int ci = 0; ci < priority.Count; ci++)
            {
                if (lamps.Count == MaxLamps) break;
                var cand = priority[ci];
                var l = cand.Light;
                var at = l.transform.position;
                // How much of her it reaches. A lamp that draws no shadow lights her through any wall,
                // as it lights the player's suit: never hidden. One that does: rays FROM the lamp — cast
                // that way, its own fixture (a shade, a globe, the hand that holds a flashlight) cannot
                // hide it, a ray never hits a collider it starts inside — to her head, chest, hips and
                // both shoulders for the nearest MaxLampRays lamps, to her chest alone for the rest.
                // Eased over LampEase: two rays flipped a ceiling lamp 1 → 0 → 0.5 → 1 as she shifted a
                // step under it, and she flickered.
                int rays = 0;
                float raw = 1;
                if (l.shadows != LightShadows.None)
                {
                    int rank = 0;
                    while (rank < nearest.Count && (int)nearest[rank].y != ci) rank++;
                    rays = rank < MaxLampRays ? LampPoints(at, chest, height) : 1;
                    int lit = 0;
                    for (int i = 0; i < rays; i++)
                    {
                        var to = (rays == 1 ? chest : lampPoints[i]) - at;
                        float dist = to.magnitude;
                        if (dist <= 1e-3f || !Compat.Shadowed(at, to / dist, dist, ignore)) lit++;
                    }
                    raw = lit / (float)rays;
                }
                float reach = EasedReach(l, raw);
                if (Detail) lampNotes.Add($"'{l.name}'{(cand.Held ? " held" : "")} {Vector3.Distance(at, chest):0.0} m reach {reach:0.##}" +
                                          (rays == 0 ? " (no shadow)" : $" ({raw:0.##} of {rays})"));
                if (reach <= 0.01f) continue;
                float d = Vector3.Distance(at, chest);
                // HDRP's per-light dimmer of what it gives surfaces, as the sun's (1 elsewhere).
                var c = Rgb(l) * Compat.LightDimmer(l);
                float peak = Mathf.Max(c.r, Mathf.Max(c.g, c.b));
                if (peak <= 1e-4f) continue;
                // Its strength in the engine's law (inverse square, windowed to zero at the range sent),
                // set so the engine gives at her chest what this pipeline gives there, and over the rest of
                // her as this pipeline does (LampLaw: a hard cut at the range is sent twice the range). The
                // cone is the engine's to apply, per pixel.
                float range = LampLaw.SentRange(l.range, fades: !HardCut(l));
                float intensity = LampLaw.Intensity(Falloff(l, d), d, range) * peak * DirectScale * reach;
                if (intensity <= 0) continue;
                var lamp = new Lamp
                {
                    Pos = Wire.Of(at),
                    Range = Quantise(range),
                    Color = new Vec3(Quantise(c.r / peak), Quantise(c.g / peak), Quantise(c.b / peak)),
                    Intensity = Quantise(intensity),
                    Held = cand.Held,
                };
                if (l.type == LightType.Spot)
                {
                    lamp.Spot = true;
                    lamp.Aim = Wire.Of(l.transform.forward);
                    lamp.CosOuter = Quantise(Mathf.Cos(0.5f * l.spotAngle * Mathf.Deg2Rad));
                    lamp.CosInner = Quantise(Mathf.Cos(0.5f * InnerAngle(l) * Mathf.Deg2Rad));
                }
                lamps.Add(lamp);
                // What the engine makes of it at her chest (intensity × window / d², its colour, the
                // cone), as the fog around her scatters it: × π (DirectScale holds a Lambert's 1/π)
                // × the phase function averaged over every way, 1/(4π), × its volumetric dimmer.
                // The fog's own dimmer in place of the surfaces' (as the sun's fog has it).
                float lightDimmer = Compat.LightDimmer(l);
                lampFog += c * (Falloff(l, d) * DirectScale * reach * Cone(l, chest) * 0.25f
                                * (lightDimmer > 1e-4f ? Compat.VolumetricDimmer(l) / lightDimmer : 1f));
                newLampIds.Add(l.GetInstanceID());
            }
            lastLampIds.Clear();
            lastLampIds.UnionWith(newLampIds);
        }

        /// <summary>How many of the lamps a wall can hide are asked with all five rays (the nearest).</summary>
        const int MaxLampRays = 4;

        /// <summary>The time a lamp's reach takes to come most of the way (1 − 1/e) to a new reading, seconds.</summary>
        const float LampEase = 0.3f;

        /// <summary>Her five points as one lamp sees them, into <see cref="lampPoints"/>: head, chest, hips
        /// (<see cref="points"/>) and both shoulders, 0.18·height off her chest along the horizontal axis
        /// across the lamp's own direction to her (world X when it hangs straight over her). Returns 5.</summary>
        int LampPoints(Vector3 at, Vector3 chest, float height)
        {
            var flat = new Vector2(chest.x - at.x, chest.z - at.z);
            var side = flat.sqrMagnitude > 1e-6f ? new Vector3(-flat.y, 0, flat.x).normalized : Vector3.right;
            lampPoints[0] = points[0];
            lampPoints[1] = points[1];
            lampPoints[2] = points[2];
            lampPoints[3] = chest + side * (0.18f * height);
            lampPoints[4] = chest - side * (0.18f * height);
            return lampPoints.Length;
        }

        /// <summary>A lamp's reach eased toward what was just measured (<see cref="LampEase"/>), per lamp;
        /// seeded with the raw value the first time a lamp is seen, or when it was not seen for a second.</summary>
        float EasedReach(Light l, float raw)
        {
            int id = l.GetInstanceID();
            float now = Time.unscaledTime;
            float v = raw;
            if (lampReach.TryGetValue(id, out var was) && now - was.y <= 1f)
                v = was.x + (raw - was.x) * (1 - Mathf.Exp(-(now - was.y) / LampEase));
            lampReach[id] = new Vector2(v, now);
            return v;
        }

        /// <summary>Is this lamp carried — on the camera, or on the player's own root? No distance
        /// rule any more: it flagged a wall sconce the player merely walked past, and a teammate's
        /// own light.</summary>
        static bool Held(Light l, Camera camera, GameObject playerRoot)
        {
            // Only a SPOT follows where the player looks (a flashlight). A point light on the player — a
            // night vision, a glow round them — lights all round, her too (Lethal Company's night vision: a
            // 4311 lm point light on the player that shows the walls round them; held, it left her black).
            if (l.type != LightType.Spot) return false;
            var t = l.transform;
            if (camera != null && t.IsChildOf(camera.transform)) return true;
            return playerRoot != null && t.IsChildOf(playerRoot.transform);
        }

        /// <summary>The light (per unit of intensity) this pipeline delivers at distance
        /// <paramref name="d"/> — what the game's own characters get from it there.</summary>
        float Falloff(Light l, float d)
        {
            if (Physical || GraphicsSettings.currentRenderPipeline != null)
            {
                // HDRP with the light's range attenuation off: the plain inverse square up to the range
                // (clamped at a centimetre, as HDRP's), and nothing past it.
                if (HardCut(l)) return d < l.range ? 1f / Mathf.Max(d * d, 1e-4f) : 0f;
                return LampLaw.Window(d, l.range) / Mathf.Max(d * d, 1e-4f); // URP and HDRP: inverse square, smooth window
            }
            float q = d / l.range;
            return 1f / (1f + 25f * q * q) * Mathf.Clamp01((1 - q) * 10f); // Built-in's falloff, to zero at the range
        }

        /// <summary>HDRP with the light's range attenuation off: the plain inverse square up to its range, and
        /// nothing past it (<see cref="Compat.SmoothRange"/>).</summary>
        bool HardCut(Light l) => Physical && !Compat.SmoothRange(l);

        /// <summary>A spot's angular falloff at <paramref name="p"/> (1 for a point light).</summary>
        static float Cone(Light l, Vector3 p)
        {
            if (l.type != LightType.Spot) return 1;
            float cosOuter = Mathf.Cos(0.5f * l.spotAngle * Mathf.Deg2Rad);
            float cosInner = Mathf.Cos(0.5f * InnerAngle(l) * Mathf.Deg2Rad);
            float c = Vector3.Dot(l.transform.forward, (p - l.transform.position).normalized);
            float t = Mathf.Clamp01((c - cosOuter) / Mathf.Max(cosInner - cosOuter, 1e-4f));
            return t * t * (3 - 2 * t);
        }

        /// <summary>The spot's inner angle: its own where the pipeline has one, else three quarters of the outer.</summary>
        static float InnerAngle(Light l)
        {
            float inner = l.innerSpotAngle;
            return inner > 0 && inner < l.spotAngle ? inner : 0.75f * l.spotAngle;
        }

        /// <summary>A light's colour TIMES its intensity as the game renders it: its colour temperature
        /// where the project uses them; in a linear project, linear — and where the project keeps
        /// gamma intensities (Built-in's default, <c>lightsUseLinearIntensity</c> off) Unity takes the
        /// whole product to linear, so a light of 3 lights things like 3^2.2.</summary>
        static Color Rgb(Light l)
        {
            var c = l.color;
            if (QualitySettings.activeColorSpace == ColorSpace.Linear)
                c = GraphicsSettings.lightsUseLinearIntensity ? c.linear * l.intensity : (c * l.intensity).linear;
            else c *= l.intensity;
            // The temperature's colour is linear already: Unity multiplies it in AFTER the filter colour
            // goes linear (HDRP's own emissive and GI code do the same). Taken to linear with the filter,
            // as it was, a 5000 K sun came out twice as saturated: her and her fog red in an orange haze.
            if (GraphicsSettings.lightsUseColorTemperature && l.useColorTemperature)
                c *= Mathf.CorrelatedColorTemperatureToRGB(l.colorTemperature);
            return c;
        }

        /// <summary>Is this light's light already in the light probes she is lit by? A BAKED light (and,
        /// under Subtractive lighting, a mixed one other than the sun) lights a moving thing only
        /// through them — counted again as a lamp, it would light her twice.</summary>
        static bool InProbes(Light l)
        {
            var baking = l.bakingOutput;
            if (!baking.isBaked) return false;
            return baking.lightmapBakeType == LightmapBakeType.Baked
                || (baking.lightmapBakeType == LightmapBakeType.Mixed && baking.mixedLightingMode == MixedLightingMode.Subtractive && l.type != LightType.Directional);
        }

        /// <summary>The scene's declared sun, else its brightest directional light — picked from the
        /// already-scanned <see cref="directionalLights"/> roster (M7) rather than a fresh
        /// <c>FindObjectsOfTypeAll</c> here: that roster is rescanned on its own 3 s cadence
        /// (<see cref="FindDirectionals"/>), so a scene with no sun at all no longer pays for a whole
        /// new scan every time this is asked.</summary>
        Light FindSun()
        {
            var declared = RenderSettings.sun;
            if (declared != null && declared.isActiveAndEnabled && declared.type == LightType.Directional && !InProbes(declared)) return declared;
            Light best = null;
            foreach (var l in directionalLights)
            {
                // The roster can be up to 3 s stale (destroyed, disabled, moved out of probes since):
                // re-check what changing state the roster itself does not re-verify until its own scan.
                if (l == null || !l.isActiveAndEnabled || InProbes(l)) continue;
                if (best == null || l.intensity > best.intensity) best = l;
            }
            return best;
        }

        /// <summary>Two decimals: a light that flickers in the fifth digit is not a change worth a message.</summary>
        static double Quantise(double v) => Math.Round(v, 2);

        /// <summary>Four decimals for the ambient: a cave's is a few thousandths in linear light, and two
        /// decimals would round it to black.</summary>
        static double Fine(double v) => Math.Round(v, 4);

        /// <summary>The light message with every value through <see cref="Grade"/>, for an engine without
        /// <c>light.gain</c>: its band's curve then flattens the grade (×1.5 came out +18% in a room).</summary>
        string GradedLight(Sun? sun, Vec3 ambient, string ambientSrc, double? open, Look? look, Fog? fog)
        {
            for (int i = 0; i < 6; i++) gradedCube[i] = Graded(cube[i]);
            gradedLamps.Clear();
            foreach (var l in lamps)
            {
                var g = l;
                Graded(ref g.Color, ref g.Intensity, double.MaxValue);
                gradedLamps.Add(g);
            }
            gradedSuns.Clear();
            foreach (var x in suns)
            {
                var g = x;
                Graded(ref g.Color, ref g.Intensity, MaxLight);
                gradedSuns.Add(g);
            }
            if (sun is Sun one)
            {
                Graded(ref one.Color, ref one.Intensity, MaxLight);
                sun = one;
            }
            if (fog is Fog f)
            {
                f.Color = Graded(f.Color);
                fog = f;
            }
            return Messages.Light(sun, Graded(ambient), gradedCube, gradedLamps, ambientSrc, open, gradedSuns, look, fog);
        }

        /// <summary>A colour of light (the ambient's, the fog's) through <see cref="Grade"/>.</summary>
        Vec3 Graded(Vec3 c) => new Vec3(
            Fine(Math.Min(MaxLight, c.X * Grade.x)), Fine(Math.Min(MaxLight, c.Y * Grade.y)), Fine(Math.Min(MaxLight, c.Z * Grade.z)));

        /// <summary>A sun's or lamp's normalised colour (its brightest channel 1) and intensity through
        /// <see cref="Grade"/>: the colour stays normalised, the rest goes into the intensity (a sun's
        /// held to <paramref name="cap"/>, the engine's 0..16; a lamp's has none).</summary>
        void Graded(ref Vec3 color, ref double intensity, double cap)
        {
            double r = color.X * Grade.x, g = color.Y * Grade.y, b = color.Z * Grade.z;
            double top = Math.Max(r, Math.Max(g, b));
            if (!(top > 0)) return;
            color = new Vec3(Quantise(r / top), Quantise(g / top), Quantise(b / top));
            intensity = Quantise(Math.Min(cap, intensity * top));
        }
    }
}
