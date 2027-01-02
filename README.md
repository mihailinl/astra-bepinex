# Astra for Unity games (BepInEx)

Puts **Astra**, the desktop companion of the Astra assistant, *into* Unity games: she
walks beside you in the game's world, lit by its sun, hidden by its walls, while the Astra app
gives her voice, face and moods. This repository is the open-source game side: a
[BepInEx](https://github.com/BepInEx/BepInEx) plugin for **Mono** games (BepInEx 5) and **IL2CPP**
games (BepInEx 6), built from one code base.

> **Single-player and co-op games without anti-cheat only.** Never install BepInEx into a game
> with kernel or server-side anti-cheat (EasyAntiCheat, BattlEye, Vanguard, HoYoverse's…): mods
> get accounts banned. Other players never see her — she is drawn only on your screen.

## Supported

- **Unity 2021.3 and newer** (2021.3 LTS, 2022, 6000) — the **Built-in**, **URP** and **HDRP**
  render pipelines.
- **Unity 2020.3** (Mono) — the **Built-in** pipeline, run on the testbed. URP and HDRP games on
  2020 are untested (that line has no end-of-frame event: she is drawn right after the main
  camera). **Unity 2019.4** (Mono): its shader bundle is built and loads on the Built-in testbed;
  no real 2019 game has been tried yet.
- **Windows**, and **Linux through Proton** (see below).
- **BepInEx 5, Mono** — the tested, supported path.
- **BepInEx 6, IL2CPP, is experimental**: the IL2CPP runner (v0.6.1) has run in two real IL2CPP
  games, MiSide (Unity 2021.3, Built-in) and Schedule I (Unity 2022.3, URP), and on the testbed.
  Every IL2CPP game strips its own share of Unity, so a new one can still fail: tell us what you
  find ([what to report](CONTRIBUTING.md#reporting-a-game-that-does-not-work)).
- She works in **any** Unity game with no integration at all: the default follower keeps her near
  the nearest object tagged `Player` (else the camera) through the game's own colliders, lit by
  its sun. A **game integration** only REFINES who the player really is, the camera, her size and
  raw facts for her animation set — see below.
- **2D games** (new; played in Hollow Knight so far): where the player has a body of Unity's 2D physics she is one of
  the game's own sprites, beside the player's: its foreground and interface cover her. She goes the way the player went,
  jumps included, and is as tall as they are whatever character she wears (at most half the picture's height). The player is the object tagged `Player` (or `PlayerObject` in the config).
- macOS is not supported.

## How it works

Astra's engine draws her; the game does not need to know how. The plugin:

1. **sends the game's camera** each frame, and **where she stands** — she follows you through the
   game's own colliders (Unity's physics is the same in every Unity game), plus raw facts about her
   motion (`speed`, `airborne`) that her animation set turns into walking, running and jumping;
2. **sends the game's light** — its sun, how much of it reaches her, the sky colour;
3. **composites her picture** over the game's finished frame, with a depth test against the game's
   own depth buffer both ways, reprojected to the camera of the moment so a fast turn does not
   ghost.

Everything goes over the documented **game-bridge protocol** ([`docs/PROTOCOL.md`](docs/PROTOCOL.md); the animation and accessory packs a game ships are
[`docs/INTEGRATION-PACKS.md`](docs/INTEGRATION-PACKS.md)):
a WebSocket on `127.0.0.1` and a shared-memory frame ring. Nothing here is Unity-specific in the
protocol — `src/Astra.Bridge.Core` is a plain .NET Standard 2.0 library any .NET mod can use.

## Install

You need the **Astra app** running (she switches from your desktop into the game by herself when
the game connects, and back when it closes).

**With Astra, the usual way:** in Astra's **Games** tab, add the game with "Astra for any Unity
game" (or paste a game integration's GitHub address) and press Play. Astra installs BepInEx and the
foundation into a profile of its own, puts only Doorstop's two files beside the game's exe (put back
when you uninstall), and starts the game with them; Steam's own Play stays vanilla.

**By hand**, into the game's own folder:

### Mono games (most Unity games: `<Game>_Data/Managed/Assembly-CSharp.dll` exists)

1. Install **BepInEx 5** (x64): with a mod manager (r2modman, Gale, Thunderstore — install
   "BepInExPack"), or by hand from the [releases](https://github.com/BepInEx/BepInEx/releases)
   (`BepInEx_win_x64_5.4.23.x.zip` unzipped into the game's folder).
2. Copy the foundation into the game: `BepInEx/plugins/Astra/` from the `astra-gi.zip` of a
   [release](https://github.com/mihailinl/astra-bepinex/releases) (or `artifacts/foundation-mono/`
   after `tools/pack.sh`). It holds `Astra.Unity.dll`, `Astra.Bridge.Core.dll`, the pipeline
   adapters (`Astra.Urp17.dll`, `Astra.Urp14.dll`, `Astra.Hdrp.dll`) and `astra-item.json`.

### IL2CPP games (`GameAssembly.dll` and `<Game>_Data/il2cpp_data` exist)

1. Install **BepInEx 6** for IL2CPP (`BepInEx-Unity.IL2CPP-win-x64-6.0.0-…`). Start the game once
   and let BepInEx generate its `interop` folder.
2. Copy the IL2CPP foundation into the game: `BepInEx/plugins/Astra/` from the
   `astra-gi-il2cpp.zip` of a [release](https://github.com/mihailinl/astra-bepinex/releases) (or
   `artifacts/foundation-il2cpp/` after `tools/pack.sh`). It holds `Astra.Unity.dll`,
   `Astra.Bridge.Core.dll` and `astra-item.json`.

### Linux: a Windows game under Proton

BepInEx loads through `winhttp.dll`, which Proton replaces with its own unless told otherwise: in
Steam → the game → Properties → Launch options, put

```
WINEDLLOVERRIDES="winhttp=n,b" %command%
```

The plugin maps Astra's frames through Wine's `Z:` drive automatically.

## Settings

`BepInEx/config/astra.unity-foundation.cfg`, created on the first run. A game's integration may
change the DEFAULTS; a value you change here always wins:

| section | key | default | |
|---|---|---|---|
| General | `Enabled` | `true` | Astra in this game. `false` lets her go: Astra on the desktop takes her back, and Astra started for games only closes after 8 s |
| General | `Toggle` | `F8` | hides and shows her (games with the legacy input manager). While she is hidden the game keeps her, so the key brings her back at once |
| Astra | `Scale` | `1` | her size in this game's world; the size set for the game in Astra multiplies it |
| Follow | `PlayerObject` | *(auto)* | the GameObject she follows; auto = the game's integration, else the nearest object tagged `Player`, else the camera |
| Follow | `KeepDistance` / `FollowStart` / `TeleportDistance` / `MaxSpeed` / `RoamRadius` | 1.6 / 3.5 / 30 / 7 / 5 | how she follows: her personal space, how far you walk off before she comes along, when she appears instead, her top speed, how far she wanders while you stand (0 = never) |
| Follow | `GroundLayers` | *(all)* | layers she walks on and bumps into |
| Follow | `SharedWalk` | `true` | she goes with you, rests and takes the doors by the walk every game with Astra shares (`astra_behaviour.dll`, in the foundation's zip); `false`, or no such file: by this foundation's own follower |
| Picture | `DepthBias` / `DepthSoftness` | 0.03 / 0.02 | the depth test, in metres |
| Picture | `ColourSpace` | `auto` | `linear`/`gamma` if she looks too dark or washed out |
| Picture | `MaxHeight` | 1080 | her picture's resolution (the engine's maximum; with an engine that crops — 0.2.1+ — only her rectangle of it is copied) |
| Picture | `EdgeMargin` | 0.03125 | how much wider than the screen her picture is drawn, so that a quick turn or a step back does not cut her off at the screen's edge (more while the camera moves); `0` = never |
| Picture | `BeforePostProcessing` | true | URP games on Unity 2022–2023: draw her before the game's post-processing, so its look (grading, pixelation, dithering) is on her too |
| Picture | `BeforeTransparents` | `auto` | with BeforePostProcessing: `before` = drawn before the game's transparent objects (particles, glass, water in front of her cover her), `after` = over all of them (0.6.1); `auto` = before, unless a Built-in game runs its own effects there |
| Picture | `MatchEffects` | true | Built-in games where she is drawn after the game's image effects (a game that reads its camera's depth texture for its own outlines or fog): measure what those effects do to the game's own picture (colour grading, exposure, tonemapper) and light her the same way |
| Picture | `MatchLight` | 1 | how far the brightness and colour of the game's picture about her move her light (0 = not at all, 1 = all the way). The plugin only reports what the picture shows (`light.seen`): her engine decides what that does to her, by one rule for every game. Read in URP 17 games (render graph) and HDRP games, and in Built-in games where she is drawn after the game's image effects. For an engine from before the word the plugin does it itself, in the last only (0.85..1.35 of the shown brightness; a dark place at no more than half) |
| Picture | `Flat` | auto | 2D games: she is one of the game's sprites and goes the way the player went. auto = when the player has a body of Unity's 2D physics; `on` / `off` = always / never |
| Picture | `SendLight` | `true` | light her with the game's sun |
| Diagnostics | `PictureAge` | `false` | every 10 s, log how old her picture is when shown (game frames and ms) and how far the camera turned and moved meanwhile: for a report when she lags or shakes |
| Diagnostics | `Follow` | `false` | every 5 s, log what the stock follower decides (her mode, your distance and pace), each stroll she takes and why none was found: for a report when she will not move or keeps too close |
| Connection | `Port` / `Token` / `RingPath` | 25600 / — / auto | only if you changed Astra's |

## A game where she should do better → an integration

The foundation alone makes Astra work in any Unity game. A **game integration** makes her better in
ONE game: who the player really is, the camera, where she stands and how she gets there, her size in
that world, raw facts for her animations. It is a small separate BepInEx plugin in its own
repository, built on the foundation's SDK (`Astra.Unity.Sdk`):

```csharp
var astra = AstraSdk.Register("your-github-name.mygame", "My Game");
astra.Defaults.MatchPlayerHeight = 0.95f;           // as tall as 95% of the player
astra.UsePlayer(cam => new PlayerInfo { Feet = …, Forward = …, Root = …, Height = … });
astra.UseBrain(new MyBrain());                       // where she stands; call f.Default for ordinary frames
astra.DeclareParam("swimming", ParamType.Bool);      // the facts it sends (SDK 0.7.0+, using Astra.Bridge)
astra.OnFrame(f => f.Params.Set("swimming", …));     // RAW FACTS for her animation set
astra.Cues.Trigger("player_died");                   // animation by name, on a game event
```

The integration references the SDK **compile-only**: the foundation keeps its own folder
(`BepInEx/plugins/Astra/`), so a newer foundation needs no rebuild of the integration.

**[Write an integration](docs/WRITE-AN-INTEGRATION.md)** takes you from `dotnet new
astra-integration` to a GitHub release Astra installs. Four are published:
[astra-peak](https://github.com/mihailinl/astra-peak),
[astra-lethal](https://github.com/mihailinl/astra-lethal),
[astra-content-warning](https://github.com/mihailinl/astra-content-warning) and
[astra-repo](https://github.com/mihailinl/astra-repo). The design is
[`docs/GAME-INTEGRATIONS.md`](docs/GAME-INTEGRATIONS.md); `tests/TestbedIntegration` is a working
example on the testbed.

## Build

```bash
dotnet build src/Astra.BepInEx5 -c Release         # the Mono foundation: no Unity, no game needed
dotnet test tests/Astra.Bridge.Core.Tests          # + ASTRA_ENGINE=<engine binary> for end-to-end
tools/pack.sh [<an IL2CPP game>/BepInEx/interop]   # everything → artifacts/
```

`tools/pack.sh` compiles the pipeline adapters and the IL2CPP flavour against assemblies that have
no NuGet package; [`CONTRIBUTING.md`](CONTRIBUTING.md#everything-toolspacksh) says which folders to
point it at. On a fresh clone it builds what it can and ends by naming what it left out and the
variable that brings each part back. The composite shader is a Unity asset bundle per Unity line,
embedded in the plugins: 2019 (2019.4.41), 2020 (2020.3.49), 2021 (2021.3.35), 2022 (2022.3.62) and 6000 (6000.3.18)
today. A bundle loads in its own line and newer ones, never older, and the plugin picks the newest
one not newer than the game's line, so a new line needs only its bundle file
([how](CONTRIBUTING.md#a-shader-bundle-for-another-unity-line)). The build fails if any pass of the shader is missing for
one of a bundle's graphics APIs (`tools/check-bundles.py`). An IL2CPP game's build strips the engine
API the game never uses; check the IL2CPP flavour against a game with
[the stripping audit](CONTRIBUTING.md#il2cpp-games-the-stripping-audit). `unity/AstraTestbed` is a
tiny game built in code to test both plugins without a real game — URP or Built-in, any line
(`tools/build-testbed.sh`), and `-astraScene glass` is the transparents test (glass and sparks in
front of her, a spark cloud behind her).

## Contributing

Fixes, shader bundles for more Unity lines, IL2CPP robustness and new integrations are welcome. Read
[`CONTRIBUTING.md`](CONTRIBUTING.md): the rules (generic fixes here, game-specific ones in an
integration; never commit game files), how to build and test, and the pull-request checklist. Good
first issues are the open follow-ups in [`docs/RENDER-CASES.md`](docs/RENDER-CASES.md). A game where
she does not work: [what to report](CONTRIBUTING.md#reporting-a-game-that-does-not-work).

## License

MIT — see [LICENSE](LICENSE). The Astra app and engine are separate products.
