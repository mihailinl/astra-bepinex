// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using BepInEx.Configuration;

namespace Astra.Unity
{
    /// <summary>
    /// Every knob, bound to the foundation's BepInEx config file
    /// (<c>BepInEx/config/astra.unity-foundation.cfg</c>). A game integration sets DEFAULTS
    /// (<see cref="Sdk.IntegrationDefaults"/>); <see cref="Pick{T}"/> applies the rule: a value the PLAYER changed
    /// wins, else the integration's default, else the foundation's.
    /// </summary>
    sealed class Settings
    {
        public ConfigEntry<bool> Enabled;
        public ConfigEntry<string> Toggle;
        public ConfigEntry<int> Port;
        public ConfigEntry<string> Token;
        public ConfigEntry<string> RingPath;

        public ConfigEntry<float> Scale;
        public ConfigEntry<string> PlayerObject;
        public ConfigEntry<float> KeepDistance;
        public ConfigEntry<float> FollowStart;
        public ConfigEntry<float> TeleportDistance;
        public ConfigEntry<float> MaxSpeed;
        public ConfigEntry<float> RoamRadius;
        public ConfigEntry<string> GroundLayers;

        public ConfigEntry<float> DepthBias;
        public ConfigEntry<float> DepthSoftness;
        public ConfigEntry<string> ColourSpace;
        public ConfigEntry<int> MaxPictureHeight;
        public ConfigEntry<bool> BeforePostProcessing;
        public ConfigEntry<string> BeforeTransparents;
        public ConfigEntry<bool> MatchEffects;
        public ConfigEntry<float> MatchLight;
        public ConfigEntry<bool> SendLight;
        public ConfigEntry<bool> Shadows;
        public ConfigEntry<string> Flat;

        public ConfigEntry<float> EdgeMargin;
        public ConfigEntry<bool> PictureAge;
        public ConfigEntry<bool> FollowLog;
        /// <summary>Asked (and written into the file) only where the shared walk's library is.</summary>
        public System.Func<bool> WalksShared;
        public ConfigEntry<bool> LightLog;

        /// <summary>The player's value if they changed it from the foundation's default, else the
        /// integration's default when it set one, else the foundation's. <c>EqualityComparer&lt;T&gt;.Default</c>
        /// (M5), never <c>object.Equals</c>, which boxes both sides — this runs several times a frame.</summary>
        public static T Pick<T>(ConfigEntry<T> entry, T? integration) where T : struct =>
            !EqualityComparer<T>.Default.Equals(entry.Value, (T)entry.DefaultValue) || !integration.HasValue ? entry.Value : integration.Value;

        public static string Pick(ConfigEntry<string> entry, string integration) =>
            entry.Value != (string)entry.DefaultValue || integration == null ? entry.Value : integration;

        public static Settings Bind(ConfigFile c)
        {
            return new Settings
            {
                WalksShared = () => c.Bind("Follow", "SharedWalk", true, "She goes with you, rests and takes the doors by the walk every game shares (astra_behaviour.dll). Off: by this foundation's own follower.").Value,
                Enabled = c.Bind("General", "Enabled", true, "Astra in this game. Off lets her go: Astra on the desktop takes her back."),
                Toggle = c.Bind("General", "Toggle", "F8", "A key (Unity KeyCode name) that hides and shows her; the game keeps her while she is hidden. Empty = none."),
                Port = c.Bind("Connection", "Port", Bridge.BridgeLink.DefaultPort, "Astra's game-bridge port (WGPU_BRIDGE_PORT)."),
                Token = c.Bind("Connection", "Token", "", "Astra's bridge token, if you set WGPU_BRIDGE_TOKEN. Empty = none."),
                RingPath = c.Bind("Connection", "RingPath", "",
                    "Map the frame ring from here instead of where Astra says (a path, or a Windows mapping name). Empty = automatic."),

                Scale = c.Bind("Astra", "Scale", 1f, "Her size in this game's world (1 = her own height in metres; in a 2D game, 1 = as tall as the player)."),
                PlayerObject = c.Bind("Follow", "PlayerObject", "",
                    "Name of the GameObject she follows. Empty = automatic (this game's integration, else the nearest object tagged Player, else the camera)."),
                KeepDistance = c.Bind("Follow", "KeepDistance", 1.6f, "Her personal space: she never comes closer to you on her own (game units)."),
                FollowStart = c.Bind("Follow", "FollowStart", 3.5f, "How far you may walk off before she comes along (while you stand, she may roam as far as RoamRadius + 1)."),
                TeleportDistance = c.Bind("Follow", "TeleportDistance", 30f, "Beyond this (or stuck for 2 s) she appears near you instead of running."),
                MaxSpeed = c.Bind("Follow", "MaxSpeed", 7f, "Her top speed (game units per second). Her run at its fastest is the top anyway (4 of her own metres a second at her size): a higher value does nothing."),
                RoamRadius = c.Bind("Follow", "RoamRadius", 5f, "How far from you she wanders on her own while you stand still (game units). 0 = she stays where she stopped."),
                GroundLayers = c.Bind("Follow", "GroundLayers", "",
                    "Comma-separated layer names she walks on and bumps into. Empty = this game's integration, else every layer that raycasts."),

                DepthBias = c.Bind("Picture", "DepthBias", 0.03f,
                    "Metres she may be behind a surface and still show (hides z-fighting where she touches the ground)."),
                DepthSoftness = c.Bind("Picture", "DepthSoftness", 0.02f, "Metres over which she fades behind a surface."),
                ColourSpace = c.Bind("Picture", "ColourSpace", "auto",
                    "auto / linear / gamma: how her colours are written into the game's picture. Try the other if she looks too dark or washed out."),
                // 1080 (the engine's frame ring's own maximum): at 720 she looked blurred beside a
                // 1440p game (MiSide). The key was MaxPictureHeight = 720 — a
                // NEW key, so a profile's saved 720 stops applying. Each frame she is in is copied on
                // the game's main thread until the engine crops to her bounding rect (H4).
                MaxPictureHeight = c.Bind("Picture", "MaxHeight", 1080, "Her picture's height at most (the game's aspect is kept). Lower = cheaper."),
                EdgeMargin = c.Bind("Picture", "EdgeMargin", (float)Bridge.EdgeLaw.Margin,
                    "How much wider than the screen her picture is drawn, so that a quick turn or a step back does not cut her off at the screen's edge while it stands (0.03 = 3 %; at most 0.25); while the camera moves, more. 0 = never."),
                BeforePostProcessing = c.Bind("Picture", "BeforePostProcessing", true,
                    "URP 2022-2023 and Built-in games: draw her inside the camera, before the game's post-processing, tested against its depth buffer, so walls drawn with any shader hide her and the game's look is on her too. Off = over the finished frame, tested against the depth texture."),
                BeforeTransparents = c.Bind("Picture", "BeforeTransparents", "auto",
                    "With BeforePostProcessing: where among the game's transparent objects she is drawn. before = before them, writing her depth, so particles, glass and water in front of her cover her; after = after them, over every one (Astra 0.6.1). auto = before, except in a Built-in game that runs its own effects there (a command buffer at BeforeForwardAlpha): after."),
                MatchEffects = c.Bind("Picture", "MatchEffects", true,
                    "Built-in games where she is drawn after the game's image effects: measure what they do to the game's picture (its colour grading, exposure, tonemapper) and light her the same way. Off = she keeps the light as the scene gives it."),
                MatchLight = c.Bind("Picture", "MatchLight", 1f,
                    "How far the brightness and colour of the game's picture about her move her light (0 = not at all, 1 = all the way). Astra decides what a dark or a bright place does to her, the same in every game. Read in URP 17 and HDRP games, and in Built-in games where she is drawn after the game's image effects; an older Astra: in the last only, where a dark place darkens her a little."),
                SendLight = c.Bind("Picture", "SendLight", true, "Light her with this game's sun and sky."),
                Shadows = c.Bind("Picture", "Shadows", true,
                    "Let this game's own lights cast her shadow (a copy of her body that only casts shadows, never drawn)."),
                Flat = c.Bind("Picture", "Flat", "auto",
                    "2D games: she is one of the game's sprites, beside the player's, and goes the way they went. auto = when the player has a body of Unity's 2D physics; on / off = always / never."),
                PictureAge = c.Bind("Diagnostics", "PictureAge", false,
                    "Every 10 s while she is drawn, log how old her picture was when shown (game frames and ms since its camera was sent) and how far the camera had turned and moved since: what she lags or doubles by. For testers."),
                FollowLog = c.Bind("Diagnostics", "Follow", false,
                    "Log what the stock follower decides: every 5 s her mode, your distance and pace; each stroll and why none was found. For testers."),
                LightLog = c.Bind("Diagnostics", "Light", false,
                    "Log what lights her every second (not every 10 s), with each lamp near her: its name, distance and how much of her it reaches; in HDRP also how bright she is against the game's picture about her. For testers."),
            };
        }
    }
}
