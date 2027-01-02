// SPDX-License-Identifier: MIT
using System;
using Astra.Bridge;
using UnityEngine;

namespace Astra.Unity
{
    /// <summary>
    /// A few words in a bubble over her head, on the player's screen only. Drawn by Unity's immediate UI, which
    /// every game's picture ends under, with the system's font (the game's own may lack the letters). With her off
    /// the screen it stands at the edge nearest her (<see cref="BubbleLaw"/>). The component is on only while there
    /// is something to show: its OnGUI costs nothing otherwise.
    /// </summary>
    public sealed class SpeechBubble : MonoBehaviour
    {
#if IL2CPP
        public SpeechBubble(IntPtr ptr) : base(ptr) { }
#endif
        const float FadeFor = 0.15f;
        /// <summary>The letters' height on a screen 1080 high, and the bubble's margins in letters.</summary>
        const float FontAt1080 = 24f, PadAcross = 0.75f, PadUp = 0.45f;

        string text;
        float since, until;
        Vector3 head;
        Camera cam;
        int placedFrame = -10;
        GUIStyle style;
        // A game whose build lacks the immediate UI shows no bubble; nothing else of hers depends on it.
        readonly Feature drawing = new Feature("her speech bubble");

        void Awake() => enabled = false;

        /// <summary>Show <paramref name="words"/> for <paramref name="seconds"/>, in place of any shown now.</summary>
        internal void Show(string words, float seconds)
        {
            if (drawing.Off) return;
            text = words;
            since = Time.unscaledTime;
            until = since + seconds;
            enabled = true;
        }

        /// <summary>Every frame she is drawn: the point over her head, and the camera it is seen by. A frame without
        /// it shows no bubble.</summary>
        internal void Place(Vector3 overHead, Camera camera)
        {
            head = overHead;
            cam = camera;
            placedFrame = Time.frameCount;
        }

        void OnGUI()
        {
            float now = Time.unscaledTime;
            if (now >= until || text == null)
            {
                enabled = false;
                return;
            }
            if (Event.current.type != EventType.Repaint || cam == null || Time.frameCount - placedFrame > 1) return;
            try { Draw(now); }
            catch (Exception e)
            {
                drawing.Fail(e, m => Driver.Warn(m));
                enabled = false;
            }
        }

        void Draw(float now)
        {
            if (style == null) style = new GUIStyle { alignment = TextAnchor.MiddleCenter, wordWrap = false, richText = false };
            int size = Mathf.Max(12, Mathf.RoundToInt(FontAt1080 * Screen.height / 1080f));
            style.fontSize = size;
            var words = new GUIContent(text);
            var fits = style.CalcSize(words);
            float wide = fits.x + 2 * PadAcross * size, high = fits.y + 2 * PadUp * size;
            var at = cam.WorldToViewportPoint(head);
            float margin = size * 0.5f;
            BubbleLaw.Place(at.x, at.y, at.z, (wide / 2 + margin) / Screen.width, (high / 2 + margin) / Screen.height, out float x, out float y);
            var box = new Rect(x * Screen.width - wide / 2, (1 - y) * Screen.height - high / 2, wide, high);
            float shown = Mathf.Clamp01(Mathf.Min(now - since, until - now) / FadeFor);
            GUI.DrawTexture(box, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0, new Color(0.07f, 0.07f, 0.09f, 0.85f * shown), 0, high * 0.3f);
            style.normal.textColor = new Color(1, 1, 1, shown);
            GUI.Label(box, words, style);
        }
    }
}
