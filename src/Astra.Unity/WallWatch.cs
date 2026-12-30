using System;
using Astra.Sdk;
using UnityEngine;

namespace Astra.Unity
{
    /// <summary>Diagnostics ([Diagnostics] Follow): whether her steps go through what stands in the world. Whoever walks
    /// her, each step's line at the height of her waist is asked about; a jump (a puff, a seat) is no step. Every 30
    /// seconds of the time she is here it says how far it has looked, so that a log without a wall in it says so.</summary>
    sealed class WallWatch
    {
        const float Waist = 0.9f, Jump = 0.5f, TellEvery = 30, SameFor = 1;

        float tellIn = TellEvery, saidAgo = 99;
        double walked;
        internal int Through { get; private set; }

        /// <summary>After her frame: she stood at <paramref name="was"/> before it.</summary>
        internal void Step(FrameContext f, Vector3 was, Action<string> note)
        {
            float dt = f.DeltaTime;
            saidAgo += dt;
            var her = f.Her;
            if (!her.Placed) return;
            var step = her.Position - was;
            float len = step.magnitude, size = Mathf.Max(f.Scale, 1e-3f);
            if (len > 1e-5f && len < Jump * size && !her.cut)
            {
                walked += len;
                if (Compat.Raycast(was + Vector3.up * (Waist * size), step / len, len, f.GroundMask, f.Ignore, out var hit) && Mathf.Abs(hit.normal.y) <= 0.5f)
                {
                    Through++;
                    if (saidAgo >= SameFor)
                        note?.Invoke($"walls: her step goes through '{hit.collider.name}' (layer {LayerMask.LayerToName(hit.collider.gameObject.layer)}) at ({hit.point.x:0.0}, {hit.point.y:0.0}, {hit.point.z:0.0})");
                    saidAgo = 0;
                }
            }
            if ((tellIn -= dt) > 0) return;
            tellIn = TellEvery;
            note?.Invoke($"walls: {walked:0} units walked, {Through} steps through something");
        }
    }
}
