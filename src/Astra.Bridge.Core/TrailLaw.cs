// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;

namespace Astra.Bridge
{
    /// <summary>
    /// The player's trail: a crumb at their feet every <see cref="Every"/> units they walk. Where a wall stands
    /// between them and her there is a way after all, the one THEY went: from the newest crumb she can walk
    /// straight to, on along the crumbs. No map of the level is needed for it, so it works in every game whose
    /// colliders her steps are tried against. Pure: what she can walk straight to is the caller's to say.
    /// </summary>
    internal sealed class Trail
    {
        /// <summary>A crumb every this far, units…</summary>
        internal const float Every = 0.6f;
        /// <summary>…this many kept: about 48 units of their way.</summary>
        internal const int Most = 80;
        /// <summary>A jump of theirs this long (a load, a lift, a teleport) is no way she can go: the trail starts
        /// over there.</summary>
        internal const float Jump = 5f;
        /// <summary>A crumb is reached this near: a newer one is wanted.</summary>
        internal const float There = 0.4f;
        /// <summary>Crumbs tried a look at most, the ones between the one found and the newer one that was not aside
        /// (<see cref="Halvings"/> of them).</summary>
        internal const int Looks = 6, Halvings = 4;

        readonly List<float> xs = new List<float>(), ys = new List<float>(), zs = new List<float>();
        // Crumbs dropped off the old end so far: a crumb's number is this and its index, and stays its own.
        int dropped;
        int heading = -1;

        internal int Count => xs.Count;

        internal void Clear()
        {
            dropped += xs.Count;
            xs.Clear();
            ys.Clear();
            zs.Clear();
            heading = -1;
        }

        internal void At(int i, out float x, out float y, out float z)
        {
            x = xs[i];
            y = ys[i];
            z = zs[i];
        }

        /// <summary>The player's feet, standing or walking on something (not in a jump).</summary>
        internal void Note(float x, float y, float z)
        {
            if (xs.Count > 0)
            {
                int l = xs.Count - 1;
                float dx = x - xs[l], dy = y - ys[l], dz = z - zs[l];
                float d = (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
                if (d < Every) return;
                if (d > Jump) Clear();
            }
            xs.Add(x);
            ys.Add(y);
            zs.Add(z);
            if (xs.Count > Most) Drop(1);
        }

        void Drop(int n)
        {
            xs.RemoveRange(0, n);
            ys.RemoveRange(0, n);
            zs.RemoveRange(0, n);
            dropped += n;
        }

        /// <summary>The place on their way <paramref name="distance"/> behind the player at (<paramref name="px"/>,
        /// <paramref name="pz"/>), as they walked it, and which way they went there (<paramref name="dx"/>,
        /// <paramref name="dz"/>, a unit long). False when the trail is not that long.</summary>
        internal bool Back(float px, float pz, float distance, out float x, out float z, out float dx, out float dz)
        {
            x = px;
            z = pz;
            dx = dz = 0;
            for (int i = xs.Count - 1; i >= 0; i--)
            {
                float ox = x - xs[i], oz = z - zs[i];
                float len = (float)Math.Sqrt(ox * ox + oz * oz);
                if (len < 1e-3f) continue;
                dx = ox / len;
                dz = oz / len;
                float go = Math.Min(len, distance);
                x -= dx * go;
                z -= dz * go;
                distance -= go;
                if (distance <= 1e-4f) return true;
            }
            return false;
        }

        /// <summary>
        /// The crumb she goes to from (<paramref name="hx"/>, <paramref name="hz"/>): the newest that
        /// <paramref name="clear"/> says she can walk straight to, looked for newest first a stride of crumbs apart;
        /// −1 for none. Never one older than the one she is on her way to while that one is still clear (a look a
        /// stride apart may pass it over), nor one she has been to: where they went on as she cannot (climbed over,
        /// jumped down) she has no way by the trail either, rather than one back and forth.
        /// </summary>
        internal int Reach(float hx, float hz, Func<int, bool> clear)
        {
            int to = heading >= 0 ? heading - dropped : -1;
            if (to >= 0 && Near(to, hx, hz))
            {
                Drop(to + 1);
                to = -1;
            }
            int n = xs.Count, found = -1;
            int stride = Math.Max(1, (n + Looks - 1) / Looks);
            for (int i = n - 1; i >= 0; i -= stride)
                if (!Near(i, hx, hz) && clear(i))
                {
                    found = i;
                    break;
                }
            if (found < 0 && n > 0)
            {
                // On the trail itself, the crumbs a stride apart all out of sight: the next ones from her nearest.
                int near = 0;
                for (int i = 1; i < n; i++)
                    if (Off(i, hx, hz) < Off(near, hx, hz)) near = i;
                for (int i = Math.Min(n - 1, near + 2); i >= near && found < 0; i--)
                    if (!Near(i, hx, hz) && clear(i)) found = i;
            }
            else if (found >= 0)
            {
                int hi = Math.Min(n - 1, found + stride);
                for (int k = 0; k < Halvings && hi - found > 1; k++)
                {
                    int mid = (found + hi) / 2;
                    if (clear(mid)) found = mid;
                    else hi = mid;
                }
            }
            if (to > found && clear(to)) found = to;
            heading = found >= 0 ? dropped + found : -1;
            return found;
        }

        bool Near(int i, float x, float z) => Off(i, x, z) <= There * There;

        float Off(int i, float x, float z)
        {
            float dx = xs[i] - x, dz = zs[i] - z;
            return dx * dx + dz * dz;
        }
    }
}
