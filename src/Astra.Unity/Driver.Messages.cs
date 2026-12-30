// SPDX-License-Identifier: MIT
// A readability shard of Driver: the messages sent to Astra.
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Astra.Bridge;
using Astra.Sdk;
using UnityEngine;

namespace Astra.Unity
{
    public sealed partial class Driver
    {
        float nextLightLog;
        string loggedLight;
        readonly HashSet<string> refusalsSaid = new HashSet<string>();

        /// <summary>Her light message for <paramref name="cam"/>, when one is due: what lights her where
        /// she stands (the sun, the game's lamps, the ambient and the fog) — and every 10 s, when it
        /// changed, the line that says so.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        void SendLight(Camera cam)
        {
            // The integration's sun runs under ITS guard: a throw there drops the integration
            // (the scene's sun takes over), never the foundation.
            var choose = integration?.Sun;
            Light sun = choose != null ? Guarded("sun", () => choose(), () => null) : null;
            light.SendFog = link.Supports("light.fog");
            // The integration's lights that must not light her, under ITS guard like its sun.
            var ignored = integration?.LightsIgnored;
            light.Ignored = ignored != null ? l => Guarded("lights ignored", () => ignored(l), () => false) : (Func<Light, bool>)null;
            // The integration's ambient, under ITS guard like its sun. Unset, the scene's is read as always.
            var ambient = integration?.Ambient;
            light.GameAmbient = ambient != null
                ? directions => Guarded("ambient", () => ambient() is AmbientLight a ? LightFeed.Trilight(a.Sky, a.Equator, a.Ground, directions) : null, () => null)
                : (Func<Vector3[], Color[]>)null;
            light.Detail = settings.LightLog.Value;
            light.Physical = hdrp;
            if (hdrp)
            {
                light.Exposure = HdrpHook.Exposure(cam);
                light.PipelineAmbient ??= directions => HdrpHook.Ambient(main, directions);
                light.PipelineFog ??= to => HdrpHook.Fog(main, to);
                light.PipelineShadowDistance ??= () => HdrpHook.ShadowDistance(main);
            }
            // URP 17's post-exposure (1 elsewhere, including HDRP: its own exposure already
            // covers it): read once per light message, folded into every value the feed sends.
            light.PostExposure = UrpHook.PostExposure();
            // What the game's image effects do to its picture, where she is drawn after them (else 1).
            if (compositor != null)
            {
                compositor.Grade.TellEngine = link.Supports("light.seen");
                light.Grade = compositor.ReadGrade(cam, her.Position, HerHeight * scale, her.Placed);
                light.GainField = link.Supports("light.gain");
                light.Seen = compositor.Grade.Seen;
            }
            // Its slope only to an engine that knows the word: an older one keeps its curve anyway.
            Look? look = integration?.LookFloor is float floor
                ? new Look
                {
                    Floor = floor,
                    Ceiling = integration.LookCeiling ?? 1.40f,
                    Slope = integration.LookSlope is float slope && link.Supports("look.slope") ? slope : (double?)null,
                }
                : (Look?)null;
            // What she is lit with, every 10 s when it changed: the line a player pastes when
            // she looks wrong. wantSummary (M5) tells Message() to build the interpolated
            // Summary text only when it might actually be logged, not on every call (up to
            // 20 Hz) only for this comparison to throw it away unread the other ~19 times.
            bool wantSummary = Time.unscaledTime > nextLightLog;
            float every = light.Detail ? 1f : 10f; // the Diagnostics "Light" setting: every second
            Send(light.Message(her.Position, HerHeight * scale, ignore, choose != null && integration != null, sun,
                cam, frame.Player?.Root, look, wantSummary));
#if !IL2CPP
            // Her brightness against the picture about her: HDRP's pass reads it while a tester logs her light.
            if (compositor != null)
            {
                bool measure = light.Detail && hdrp && her.Placed;
                bool cut = false;
                compositor.Match.Area = measure ? LightMatch.AreaOf(cam, her.Position, HerHeight * scale, out cut) : null;
                compositor.Match.Cut = cut;
                // The thing beside her: looked for once a second, with the summary; where it is on the
                // screen, every frame (the camera turns).
                var thing = !measure ? null : wantSummary ? LightMatch.Beside(cam, her.Position, HerHeight * scale, frame.Player?.Root?.transform) : compositor.Match.Reference;
                if (thing is LightMatch.Thing t && LightMatch.Middle(cam, t.Bounds) is Rect area)
                {
                    t.Area = area;
                    compositor.Match.Reference = t;
                }
                else compositor.Match.Reference = null;
            }
#endif
            if (wantSummary)
            {
                nextLightLog = Time.unscaledTime + every;
                if (light.Summary != null && light.Summary != loggedLight)
                {
                    log.LogInfo("her light here: " + light.Summary);
                    loggedLight = light.Summary;
                }
                var effects = compositor?.Grade.TakeLine();
                if (effects != null) log.LogInfo(effects);
#if !IL2CPP
                var match = compositor?.Match.TakeLine();
                if (match != null) log.LogInfo("her against the picture: " + match);
#endif
            }
        }
        /// <summary>Her shadow, off: the caster is taken out of the scene.</summary>
        void DropShadow()
        {
            shadow?.Dispose();
            shadow = null;
        }
        /// <summary>Send a built message; a builder that refused its input (null) is said once per reason.</summary>
        void Send(string json)
        {
            if (json != null) link.Send(json);
            else if (Messages.Rejection != null) Once("rejected: " + Messages.Rejection, "a message to Astra was not sent: " + Messages.Rejection);
        }
        /// <summary>Send <paramref name="cam"/> as <paramref name="view"/>. A camera the feed refused (an
        /// orthographic one) is said once per reason and per camera. The link is kept: a game that switches
        /// to a menu's camera and back would otherwise bounce her between the desktop and the game.</summary>
        void SendCamera(Camera cam, int view = 0)
        {
            shots.Margin = settings.EdgeMargin.Value;
            string json = shots.Message(cam, settings.MaxPictureHeight.Value, view, compositor?.HerCentre, compositor?.Carrier);
            if (json == null && shots.Refusal != null)
            {
                // Looked up by the text itself (the feed builds it once per camera and reason): no key is
                // built every frame of an orthographic camera.
                if (refusalsSaid.Add(shots.Refusal)) log.LogInfo(shots.Refusal);
            }
            else Send(json);
        }
        void SendCues(Cues cues)
        {
            foreach (var json in cues.Pending) link.Send(json);
            cues.Pending.Clear();
        }
    }
}
