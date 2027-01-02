# Write a game integration

This is a step-by-step guide to a **game integration** for Astra: a small BepInEx plugin, in its own
repository, that makes Astra better in ONE Unity game. It is built on this repository's foundation
and its SDK (`Astra.Unity.Sdk`). At the end you have a GitHub repository whose releases carry an
`astra-gi.zip`, and players install it by pasting your repository's address into Astra's **Games**
tab.

Four integrations are published and are good examples:
[astra-peak](https://github.com/mihailinl/astra-peak) (PEAK: climbing, its own brain),
[astra-lethal](https://github.com/mihailinl/astra-lethal) (Lethal Company: the game's camera, a
darker light, many raw facts),
[astra-content-warning](https://github.com/mihailinl/astra-content-warning) (Content Warning: her in
the in-game video camera and in mirrors) and
[astra-repo](https://github.com/mihailinl/astra-repo) (R.E.P.O.).

**You need:** the .NET 8 SDK, the game, the Astra app, a GitHub account, and git. A .NET decompiler
(ILSpy, dnSpyEx) helps you read the game's code on your machine.

The design behind all this is [`GAME-INTEGRATIONS.md`](GAME-INTEGRATIONS.md); the install contract
is [`GAME-INTEGRATION-MANIFEST.md`](GAME-INTEGRATION-MANIFEST.md); the wire protocol is
[`PROTOCOL.md`](PROTOCOL.md). You do not need to read them to follow this guide.

## 1. Do you need one?

Often not. The foundation alone makes Astra work in any Unity game. She follows the nearest object
tagged `Player` (else the camera) through the game's own colliders. She is lit by its sun and
hidden by its walls. Players can tune her per game in `BepInEx/config/astra.unity-foundation.cfg`
(`Scale`, `PlayerObject`, `GroundLayers`, the follow distances; the table is in the
[README](../README.md#settings)). Try that first.

Write an integration when the game needs knowledge only code can have:

| problem | the SDK call |
|---|---|
| In multiplayer she follows someone else, not you. | `UsePlayer`: return YOUR player. |
| The camera she is drawn into is wrong (an untagged camera, a spectator or vehicle camera). | `UseCamera` |
| She is too small or too big for this world. | `Defaults.Scale` or `Defaults.MatchPlayerHeight` |
| Where she stands needs the game's rules: you climb, swim, drive. | `UseBrain` |
| She walks into walls and door frames on her way to you (rooms, corridors). | `UsePathHint` |
| She walks through the game's closed doors (the path map passes through them). | `UseDoors` |
| The game has states her animations could react to (crouching, underwater, afraid). | `OnFrame` with `f.Params`, and `DeclareParam` |
| The game animates its player doing something she could do too (climbing, dancing). | `CaptureWhile` ([§12](#12-your-own-animations-and-the-games)) |
| The game has monsters she should warn you of. | `UseMonsters` |
| A game event deserves a gesture. | `Cues` |
| She should show up in mirrors or in-game cameras. | `AlsoDrawInto` (URP games only, for now) |
| The game's light is unusual (its own day cycle, darker than most). | `UseSun`, `UseLook` |
| The world darkens at night but she does not (the game's shaders light it with sky colours of their own). | `UseAmbient` |

An integration is the wrong place for rendering problems that a whole kind of game shares (walls,
particles, a pipeline). Those are foundation fixes: see [`CONTRIBUTING.md`](../CONTRIBUTING.md).

## 2. Know your game

- **Mono or IL2CPP?** A game folder with `<Game>_Data/Managed/Assembly-CSharp.dll` is Mono:
  BepInEx 5, the path every published integration takes. A folder with `GameAssembly.dll` is
  IL2CPP: BepInEx 6, experimental (see [IL2CPP integrations](#11-il2cpp-integrations)).
- **Single-player or co-op without anti-cheat only.** Never mod a game with kernel or server-side
  anti-cheat: players get banned.
- **Run it with the foundation alone first.** In Astra's Games tab, add the game with "Astra for any
  Unity game" and press Play. Watch what is wrong; that is your to-do list. The log's first
  foundation lines name the Unity version, the graphics API and the render pipeline (where the log
  is: [step 7](#7-test-it-in-the-game)).

## 3. Create the project

The template comes from this repository (neither it nor the SDK package is on nuget.org yet):

```bash
git clone https://github.com/mihailinl/astra-bepinex
dotnet new install ./astra-bepinex/templates/astra-integration
dotnet new astra-integration -n AstraMyGame --game "My Game" --id your-github-name.mygame --runtime mono \
  --steamAppId 1234560 --owner your-github-name
cd AstraMyGame && git init      # your new repository
```

`dotnet new` cannot fail on an option's value, so an `--id` or `--owner` that is not one writes
nothing and prints `REFUSED: nothing was written.` with the rule it breaks; run it again.

| option | meaning |
|---|---|
| `-n` | the project, assembly and folder name |
| `--game` | the game's name as players know it (required; in code and manifests a `"` becomes `'` and a `\` is dropped) |
| `--steamAppId` | the game's Steam app id; its store page address has it (required) |
| `--id` | your integration's id: its BepInEx GUID, and the id in `astra-gi.toml`, under a prefix of your own (`<your name>.<game>`; letters, digits, `.`, `_`, `-`, and never starting with `astra.` or `minice.`, which are reserved for Astra's own integrations and refused by the Workshop; else nothing is written) |
| `--runtime` | `mono` (BepInEx 5) or `il2cpp` (BepInEx 6, [step 11](#11-il2cpp-integrations)) |
| `--owner` | the GitHub user or organisation that will own the repository: its address in `astra-gi.toml`, the author, the `LICENSE`'s copyright (a GitHub name: letters, digits, `-`, else nothing is written) |
| `--exe` | the game's executable, relative to its folder (default: `<game>.exe`; a `\` becomes `/`) |
| `--gameDir` | the game's folder; leave it out (see below) |

You get a repository that can already make a release:

| file | what it is |
|---|---|
| `AstraMyGame.csproj` | the plugin. `<AstraVersion>` is the foundation release it builds against (0.6.1), and the SDK's range starts there; `packages.lock.json` pins every package |
| `Plugin.cs` | your code (step 5) |
| `astra-gi.toml` | the manifest Astra installs from (step 8) |
| `tools/fetch.sh` | downloads that release's SDK package into `nuget-local/` and its "Astra for any Unity game" zip into `foundation/`, each checked against a pinned SHA-256 |
| `tools/make-astra-gi.sh` | lays out `astra-gi.zip` (step 8) |
| `.github/workflows/release.yml` | builds `astra-gi.zip` on a pushed tag, attests it and attaches it to the release (step 9; for IL2CPP it packs the build you commit in `prebuilt/`, step 11) |
| `nuget.config` | nuget.org, BepInEx's feed, and `nuget-local/` for the SDK |
| `LICENSE` | MIT, in your name, like the published integrations. Want another licence? Change it and `license` in `astra-gi.toml` |
| `astra-item.toml` | a proposed marketplace manifest that nothing reads yet |
| `README.md`, `.gitignore` | what players and pack authors read; what git leaves out (`nuget-local/`, `foundation/`, `astra-gi.zip`) |

Build:

```bash
bash tools/fetch.sh            # once, and after every foundation bump
dotnet build -c Release        # → bin/Release/netstandard2.1/AstraMyGame.dll and astra-item.json
```

The first restore writes `packages.lock.json`; commit it, because the release workflow restores
exactly what it pins. The SDK version also sets the oldest foundation your plugin loads with:
`AstraSdk.Dependency` in your `[BepInDependency]` starts at that version. Keep
`ExcludeAssets="runtime"` on the SDK: your plugin never ships the foundation's DLLs.

**Leave `GameDir` empty.** Then the project compiles against Unity's public API
(`UnityEngine.Modules`) and nothing of the game, and you reach the game's own types by name through
`GameType` (step 5). That is what lets a CI machine, which has no copy of the game, build your
releases. With `GameDir` set, the template also references every DLL in the game's
`<Game>_Data/Managed`; that is handy for a quick experiment, but such code cannot be built in CI.
The target is `netstandard2.1` (Unity 2021.2 and newer); for an older game use `netstandard2.0`.

## 4. Find your way around the game

Read the game's code on your machine with a decompiler: open
`<Game>_Data/Managed/Assembly-CSharp.dll`. Look for the local player (often a static: PEAK has
`Character.localCharacter`), the camera the player looks through, flags such as grounded,
crouching or swimming, and the layer mask the game walks on. What you read is for your eyes only:
never commit or post decompiled code.

This repository's `check-game-members` tool reads a game's metadata without running anything.
`dump` lists a type's fields and properties with their types:

```bash
dotnet run --project ../astra-bepinex/tools/check-game-members -- dump "<game>/<Game>_Data/Managed" CharacterData
```

`check` verifies every lookup your integration makes. Write them in a `members.tsv`, one per line
(`Type Member Kind ExpectedType`; kinds are `type`, `static`, `instance` and `method0`; `object`
accepts any reference type):

```
# Type          Member          Kind      ExpectedType
Character       -               type      -
Character       localCharacter  static    object
Character       data            instance  object
CharacterData   isGrounded      instance  Boolean
CharacterData   groundPos       instance  Vector3
```

```bash
dotnet run --project ../astra-bepinex/tools/check-game-members -- check "<game>/<Game>_Data/Managed" members.tsv
```

It prints a `PASS` or `FAIL` line per row and exits with 1 if any row fails. Run it again after every
game update: a renamed field does not crash your plugin (it reads as its default), it just quietly
stops working.

## 5. The SDK

Everything is in the `Astra.Sdk` namespace, and every call happens on Unity's main thread. Every
extension point has a default that already works: replace only what you know better.

### Register

```csharp
[BepInPlugin(MyPluginInfo.PLUGIN_GUID, MyPluginInfo.PLUGIN_NAME, MyPluginInfo.PLUGIN_VERSION)]
[BepInDependency(AstraSdk.Guid, AstraSdk.Dependency)]   // after the foundation; refuses an older one
public sealed class Plugin : BaseUnityPlugin
{
    void Awake()
    {
        var astra = AstraSdk.Register(MyPluginInfo.PLUGIN_GUID, "My Game");
        // … the calls below
    }
}
```

- `AstraSdk.Register(id, game)` returns your `GameIntegration`. One per game: a second registration
  replaces the first. Use the same id everywhere (BepInEx GUID, `astra-gi.toml`): the engine knows
  your integration by it.
- Name `AstraSdk.Dependency` in the attribute, never `AstraSdk.Version`: BepInEx 6 reads a plain
  version as an exact one, and every foundation update would unload your plugin.
- `AstraSdk.Connected` says whether Astra's engine is connected.

### Reach the game: `GameType`

```csharp
static readonly GameType PlayerType = GameType.Find("PlayerController");     // by short name
static readonly Member<bool> InWater = PlayerType.Member<bool>("inWater");    // a cached accessor

object local = PlayerType.Static<object>("Local");   // a static field or property, read now
bool swimming = InWater.Get(local);                  // false if anything is missing
```

- `GameType.Find(name, assembly = "Assembly-CSharp")` looks in the game's code first, then every
  other loaded assembly. `Exists` and `ClrType` tell you what it found.
- `Static<T>(name)` reads a static member now. `Member<T>(name)` returns an accessor; keep it in a
  `static readonly` field and call `Get(instance, fallback)` every frame.
- It never throws. A missing type or member reads as the default (or your `fallback`) and is listed
  once in `GameType.Missing`: log that list once, after your lookups have run.
- Fields and properties read the same way, so the same code reads a Mono game and an IL2CPP game
  (where Il2CppInterop turns fields into properties).
- Lookups are cached, misses too.
- It only reads. An integration observes the game; it does not change it.

### Who she follows: `UsePlayer`

`UsePlayer(Func<Camera, PlayerInfo?>)` is called every frame. Return `null` when there is no player
(a menu, a loading screen, the player is dead): she stays where she is.

| `PlayerInfo` field | meaning |
|---|---|
| `Feet` | the ground point under the player: the point she keeps near |
| `Forward` | where the player faces or moves, horizontal (zero: the camera's) |
| `Root` | the player's root object: its colliders never count as ground or walls for her |
| `Grounded` | false while the player jumps, climbs, flies |
| `Height` | the player's STANDING height in game units; 0 when not standing (crouching, climbing) or unknown |

### The camera: `UseCamera`

`UseCamera(Func<Camera>)` returns the camera she is composited into, every frame (`null`: none
now, she is not drawn). The default is `Camera.main`, which many games do not tag, or switch away
from.

### Her size and how she follows: `Defaults`

`astra.Defaults` (`IntegrationDefaults`) sets this game's defaults. A value the player changed in
`astra.unity-foundation.cfg` always wins. You can change a default at any time (Lethal Company sets
`GroundMask` once the round exists).

| field | meaning |
|---|---|
| `Scale` | her size in this world (1 = her own height in metres) |
| `MatchPlayerHeight` | her height as a fraction of `PlayerInfo.Height`; wins over `Scale` when the height is known |
| `Flat` | true: a 2D game, she is one of its sprites and goes the way the player went, jumps included; false: never. Unset, it is seen from the player the foundation finds — an integration with its own `UsePlayer` says it itself. In a 2D game `Feet`, `Grounded` and `Height` are all she needs, and she is sized to the player (`MatchPlayerHeight` 1) unless `Scale` or `MatchPlayerHeight` is set |
| `KeepDistance`, `FollowStart`, `TeleportDistance`, `MaxSpeed`, `RoamRadius` | how she follows (`RoamRadius`: how far she wanders while the player stands; 0 = never; `MaxSpeed` only lowers her run, `Gait.Top`) |
| `GroundLayers` | comma-separated layer names she walks on and bumps into |
| `GroundMask` | the same as a layer mask; wins over `GroundLayers` |
| `DepthBias`, `DepthSoftness` | the depth test, in metres |
| `MatchEffects`, `MatchLight` | her light by the game's picture: whether it follows what the image effects do (where she is drawn after them), and how far (0..1) the light about her moves hers |

She takes up a new player height only after it has held for a second, but report 0 whenever the
player is not standing anyway.

The player can also set her size for your game in Astra (Games, half to twice the size you gave her), and
change it while they play. The foundation multiplies it in; whatever YOU fit to her body — a hold her hands
reach, a hint above her head, the room she needs — must be sized by `f.HerHeight`, never by a constant.
It has the size from `MatchPlayerHeight` in it already: where you reckoned her height as
`player.Height * share`, read `f.HerHeight` instead and multiply by nothing. A constant `c` fitted when she
stood `H` tall is `c * f.HerHeight / H`.

### Where she stands: `UseBrain`

A brain is an `IBrain` with one method, `Step(FrameContext f)`, called every frame. It writes
`f.Her`. For the frames it has nothing better to do, it calls the stock follower: `f.Default.Step(f)`.

| `FrameContext` | |
|---|---|
| `DeltaTime`, `Camera`, `Player` | this frame (`Player` is null when there is none) |
| `Her` | where she is; the brain writes it |
| `Params`, `Cues` | raw facts and cues (below) |
| `Default` | the stock follower |
| `Follow` | the follow settings in effect (`KeepDistance`, `FollowStart`, `TeleportDistance`, `MaxSpeed`, `RoamRadius`); when the player has made her bigger in Astra, the first two and the last are farther than what you set: read them here, never your own constants |
| `HerHeight` | how tall she stands now, in this game's units: yours times the size the player set in Astra |
| `GroundMask` | the layers she walks on |
| `Raycast`, `CapsuleCast`, `GroundBelow` | physics queries that skip the player's own colliders and triggers |
| `SupportBelow(point, reach, radius, out hit)` | the ground a foot stands on: under its centre, or where that is a hole deeper than a step, the highest walkable face under a disc (a crack narrower than it is no hole); `skipMovingBodies` leaves out bodies the physics moves |
| `TrySpotNear(feet, forward, distance, out spot)` | a place to stand about `distance` from the feet: in front at a side first, then the sides, then straight ahead, then behind; made bigger by the player, nearer when there is none that far; false when there is none |
| `Hold(lookAt)` | stay where she is under gravity, turned toward `lookAt` once it is over 20° off; walking, she stops dead (for a spot she must stand on exactly) |
| `Halt(lookAt)` | as `Hold`, after she comes to a halt in her stride as a person does (about 0.4 units from a walk, 1.4 from a jog at 3, under a second), never off the ground she stands on, and short of the player's personal space — braking harder (a stride, not a frame) when halted at its edge still walking, which may carry her up to 0.4 units into it (an order to wait, a walk that ends by the player: better end it before `KeepDistance` at a walk's speed) |

| `Her` | |
|---|---|
| `Position` | her feet (or the point `Anchor` names), in the game's world |
| `Facing` | horizontal for an upright stance |
| `Up` | optional tilt (a seat in a vehicle); null keeps her upright |
| `Anchor` | which of her points `Position` names: a VRM humanoid bone such as `"hips"`, or `"feet"` (null) |
| `Airborne` | off the ground: a raw fact for her animations |
| `Placed` | has she been placed yet? Nothing is drawn until she is |
| `Carrier` | optional: what she stands on that moves (a ship, a lift, a cart); null is the world |
| `Cut()` | her next placement is no motion: she was put somewhere at once |

A seat in a vehicle is `Her.Anchor = "hips"`, `Her.Up` set to the seat's up, and
`Cues.Play("seat")`. PEAK's `MountainBrain` is a full example: she waits under a wall while you
climb and leaps up after you.

**On something that moves.** While she stands on a ship, a lift or a cart, set `Her.Carrier` to its
transform, and null when she steps off. Her motion is then measured against it. Her `speed` is her walk
on its floor, so she does not run on the spot while the ship flies. Her hair and clothes feel only her
own steps, not its landing (with an engine that supports it). The stock follower's held-up rule
(`UsePathHint` below) does not count the frames it moves her. The foundation only measures. Your brain
still moves her with it: `f.Carried` is how far it moved the point she stood on since the last frame
(its turn included), and `Footing.Step` takes it as `carried`. Taking a carrier, leaving it or switching
to another is a cut by itself.

**Put somewhere at once.** When your brain moves her in one go (a puff into a seat, out of sight to a
door), call `Her.Cut()`. Her hair then keeps its shape instead of swinging from the jump. `Footing.Put`
and the stock follower's teleport call it themselves. A jump of over 3 m in one frame, and the first
frame she is drawn after frames she was not, count as a cut too.

### How she walks: `Gait`

A brain that walks her itself (along a path, to a cart, into a fight) walks her by `Gait`, the law
the stock follower walks by: she picks up speed gently (a walk gently, a sprint harder), slows down
quicker, turns at speed in an arc, and never runs past the speed she wants. A constant speed from
her first step reads as a teleport at a walking pace.

```csharp
Gait gait = Gait.Standing(f.Her.Facing);   // when the walk starts
// every frame, toward the next corner of the path: past a corner slowed into its turn, at the last a stop
var step = isLast
    ? gait.Walk(f.Her.Position, corner, 2.5f, f.DeltaTime)
    : gait.Walk(f.Her.Position, corner, cornerAfter, 2.5f, f.DeltaTime);
f.Her.Position += step;                    // or slide it along the game's colliders first
if (gait.Speed > 0.05f)
    f.Her.Facing = Vector3.RotateTowards(f.Her.Facing, gait.Direction, 4.7f * f.DeltaTime, 0f);
```

Give the corner after the one she heads for. At speed her gait turns in an arc v²/4 wide, so a
right angle at full pace swings her about a metre off the path, into a door's jamb or over the edge
of a stair. With the corner after, she slows into the turn as the stock follower does: about a walk
at a right angle (`CornerPace(from, corner, next)` is that speed, for a brain that calls `Step`).

When the brain takes her over from another (the stock follower had her, or another walk of yours),
start from `Gait.Moving(f)`, not `Standing`: the stride she is in, measured by the foundation from her
own moves, so she carries on instead of stopping dead and setting off again. It is standing after a
cut, a placement (a frame's jump the frame before did not make), a menu or a load, and after a frame in the
air (`Her.Airborne`: a leap you fly her through hands her back standing); it is never faster than her
run (`Gait.Top`). The stock
follower does the same when a brain hands her back (`f.Default.Step(f)` after frames it did not have):
taken over walking your way, she goes on with you and slows in her stride into where she stops; walking
away, she halts in her stride. To end a walk standing, `f.Halt(lookAt)` rather than `f.Hold(lookAt)`.

Her gait never goes faster than her run, `Gait.Top`: 4 of her own metres a second at her size, at most
`MaxSpeed`. Past it her run cannot keep up with her: the engine stretches her stride and drags her feet
behind her. Whatever pace you give `Walk` or `Step`, she runs at `Gait.Top` at most, and a player who
runs faster leaves her behind until she catches up. If your brain moves her itself, not by a gait (a
straight step of its own, a fight's dash), move her no faster than `Gait.Top` either.

`Gait.Top` follows the size the player set in Astra, so read it each frame. Made smaller, she is slower by as
much; made bigger, she is faster by the root of it (at 200 %, 1.4 times), her steps longer and rarer. A small
her left far behind hurries up to 1.5 times her run (never past the one she has at 100 %) when that catches
the player up; after one who runs faster she keeps her own pace, and past `TeleportDistance` she is put beside
them as ever. A pace of your own (a stroll, a walk to a thing) is
yours to scale.

`Step(want, dt)` takes the velocity she wants instead of a place; `ArriveSpeed(left)` is the speed
to slow into a stop `left` on; `Stop()` stands her still at once (a teleport, a seat). Only the
horizontal plane is the gait's: her height (ground, gravity, a fall) stays the brain's.

### Her height: `Footing`

The gait moves her across; `Footing` keeps her height, as the stock follower's own does: on the
ground under her foot, a stair up (`StepUp`, 0.45) or down (`StepDown`, 0.6) at once, past that a fall
with gravity until she lands, `Her.Airborne` once she has fallen 0.12 s. Keep one per body she has
(a carry and a brain each keep their own) and `Reset()` it when another brain had her.

```csharp
readonly Footing feet = new Footing();
// every frame, after your step across:
feet.Step(f, next, gait.Direction);   // next.y: your path's height, kept only where there is no ground within LookDown (30)
if (!feet.Airborne) TryTakeTheItem(); // never mid-fall; feet.Landed: she came down this frame
// she comes out somewhere (a door, a spot out of sight, a teleport): on the ground there at once
feet.Put(f, door, inward);
```

`HoldWithoutGround = false` lets her fall where there is nothing below at all (the follower, which
puts her back near the player after 3 s in the air). `Step`'s `carried` is how far what she stands on
moved her this frame (a ship: `f.Carried` while `Her.Carrier` is set): added first, so its rise is never
her fall. `Put` is a cut (`Her.Cut()`).

### The way round walls: `UsePathHint`

Going straight at you, the follower slides along a wall it meets, and in a level of rooms she presses
into door frames until she is put near you in her puff. Without a hint she then goes the way YOU went:
the foundation remembers the last 50 m or so of your steps and leads her along them wherever she cannot
walk straight to you. That is enough in most games; it knows nothing of a way you have not walked. Give
her the way across the level and she walks round walls and through doors by the shortest one; on open
ground, where the way is straight, nothing changes either way.

```csharp
astra.UsePathHint(PathHints.NavMesh);   // the game's own baked NavMesh, if it has one (Mono games)
```

Or your own `IPathHint`: `TryPath(from, to, corners)` fills the corners from `from` to `to` (or the
walkable spot nearest it) and returns false when there is no way. It is asked a few times a second at
most. With no way, a hint that throws, or a jump on the way, she walks straight as before; with no way
to you while she is held up, or a way round longer than twice the teleport distance, she goes to you in
her puff. A brain that walks her itself reads the hint as `f.Paths`, and `NavPath` (Mono games) has the
NavMesh queries behind it: `Find`, `Floor`, `Straight`, `Explain`.

### Monsters: `UseMonsters`

List the game's living monsters that would hurt the player, and she warns of them by one rule, the same in
every game (`src/Astra.Bridge.Core/AlarmLaw.cs`): she notices one within 10 m of her that nothing solid hides
from her, and says where it is in a few ready words over her head, without the AI. Once per monster (again
after a minute at the soonest), never two warnings within 20 s, never the same words twice running.

```csharp
astra.UseMonsters(list =>
{
    foreach (var e in MyGame.LivingEnemies()) list.Add(new Monster(e, e.Centre));
});
```

She is alarmed until it has been out of her sight for 4 s, or for 30 s at most when it stays. Meanwhile
`f.Alarm` is set for your brain: pause her work and put down what she holds, then `if (!f.Wary()) f.Default.Step(f);`:
she comes to the player and stands by them turned to the monster, or stays where she is when it stands
between them. Once `f.Alarm` is null she goes on with what she did: `Astra.Bridge.WorkPause` keeps a job of hers
across the alarm (after three alarms running with nothing done between she works on past the monster). Without a brain of your own there is nothing to write. A game with a speech bubble of its
own passes it as `say`. What her AI may be told of is `astra.MonstersInSight`: the ones she sees herself.

### While you are away from the keyboard

You stand 45 s without moving your view, and now and then, instead of a stroll (`RoamRadius`), she sits
down for a minute or two, by a wall with her back to it or on open floor near you, or does something of
her own. She gets up when you go. There is nothing to write for it: a brain that takes her for a frame
(`Hold`, its own walking) ends a rest, and `RoamRadius = 0` turns it off with her strolls. It needs an
engine whose hello lists `rest`; what a rest looks like is her animation set's.

### Closed doors: `UseDoors`

A path map passes through a closed door's frame as through an open one, so on the way it gives she walks
through the game's closed doors. Tell her where they are, and she walks up to a closed door on her way,
stands a moment, the game opens it, and she goes through once it is open. One she may not open is a
wall to her: she stands before it, and is put near you in her puff after as long as against any wall.

```csharp
astra.UseDoors(new MyDoors());   // your IDoorHint: only what the game knows about its doors
```

`IDoorHint` has four calls, each about one `DoorOnWay` (its `Key` is yours: the foundation only hands it
back; `At` is where she stands to open it, on her side; `Through` its far side; `Name` for the log):

- `TryDoor(from, to, out door)`: the nearest closed door on the leg from her feet to her next corner, or
  false. Asked four times a second at most while she walks, and for every leg of the ways to the spots she may
  stroll to. Return a locked door too.
- `CanOpen(door, out standFor)`: whether she may open it now (not locked, and she acts in this game: in
  a game played with others, whatever rule your integration keeps for what changes the world), and how
  many seconds she stands at it first (as long as one of the game's creatures takes, about a second).
- `Open(door)`: open it the game's own way, the one every player sees (the call its creatures make, not
  a change of the door's state behind the game's back). Called once each time she has stood at it: the same
  door again when it did not open and she tries it later, so open it, never toggle it.
- `IsOpen(door)`: whether it is open, whoever opened it (you, a creature). Asked every frame while she
  walks to it, stands at it or waits: open, she goes on at once.

The walk is the foundation's and the same in every game: at the door within 0.6 m and still, she stands
`standFor` (3 s at most), the game opens it, and it is open within 2 s or it is a wall; a wall is asked
again after 10 s. A stroll never opens a door: a spot beyond a closed one is not one she strolls to. With
`Diagnostics` `Follow` on, the log says `door: '…' closed on her way, … m ahead; she opens it`, `door:
'…' open, on`, and `door: '…' would not open …; a wall`. A hint that throws leaves doors out from then on,
logged once.

A brain that walks her along a path itself keeps a `DoorWay` for each walk and asks it every frame for
the leg to the corner she heads for:

```csharp
var step = doors.Step(f, her.Position, speed, corner, out var aim);
// Walk: walk to corner as ever. ToDoor and Wall: walk to aim and stop there. Stand: stand.
```

With no doors registered (`f.Doors` null) it is always `Walk` and costs nothing.

### Animation by name: `Cues`

`astra.Cues` and `f.Cues` send a cue with the next frame:

- `Play(state)`: enter a state of her animation set and hold it until the set leaves it;
- `Trigger(name)`: raise a token into her animation graph;
- `Resume()`: hand her back to her set's default state.

Use cues for EVENTS ("the player died", "a song started"); use raw facts (below) for anything that
lasts. A name her set does not have is ignored. `Play` and `Trigger` take an optional
`expectedSet`: the engine declines the cue if she wears another set. The built-in set has, for
example, `seat` and `dance_slow` / `dance_mid` / `dance_fast` ([`PROTOCOL.md`](PROTOCOL.md) lists
them).

### More cameras: `AlsoDrawInto`

`AlsoDrawInto(Func<Camera, bool>)` is asked about every camera that renders (keep it cheap) and says
whether she belongs in it: an in-game video camera, a mirror, a security monitor. She is the main
camera's picture reprojected into that view, so a camera looking roughly where the player looks shows
her right. URP games only, for now. Content Warning's integration uses it for the video camera and
mirrors.

### Light: `UseSun`, `UseAmbient`, `UseLook` and `IgnoreLights`

- `UseSun(Func<Light>)`: the light that is this game's sun (null: no sun now). The default is the
  scene's sun, else its brightest directional light.
- `UseAmbient(Func<AmbientLight?>)`: the game's own ambient as a Trilight: `Sky` lights what faces up,
  `Equator` what faces sideways, `Ground` what faces down. Give linear colours (`Color.linear` of one read
  in gamma), scaled as the game lights its own characters. Return null for "the scene's now" (a menu, a
  level without the game's sky). Use it for a game whose world darkens at night through shaders that read
  sky colours of their own, while the scene's ambient (`RenderSettings`) stays as bright as by day: read
  from the scene, she glows in its dark (PEAK). Unset, her ambient is the scene's, read exactly as before.
  With `[Diagnostics] Light` on, the light line says `(the game's` where her ambient came from your answer.
- `UseLook(floor, ceiling = 1.40f)`: the band her light is held in. Lower the floor for a game whose
  dark is darker than most (Lethal Company uses `UseLook(floor: 0.05f)`). The floor is bounded to 0.01–0.40
  (an older engine holds it at 0.05 itself) and the ceiling to 0.8–2.0. Set it only after looking at her in
  the game. Below 0.05 your integration answers for its light being honest: where the game lights her and
  the light the foundation reads says darkness, she goes black.
- `IgnoreLights(Func<Light, bool>)`: true for a light of the game that must not light her: not a lamp of
  its world, but a light it keeps for the player's own eyes (Lethal Company's night vision inside a
  building). It is then neither one of her lamps nor in the light of her fog. The `[Diagnostics] Light`
  setting logs every lamp near her each second, with how much of her it reaches, to find such a light:
  `(no shadow)` marks a lamp the game draws no shadow for, which lights her through any wall as it lights
  the game's own characters; `(0.6 of 5)` is the share of her five points (head, chest, hips, shoulders)
  a lamp with a shadow reaches. That reach is eased over 0.3 s, so a lamp does not flicker on her as she
  steps under its edge. In HDRP the same setting adds `her against the picture:` once a second: the mean
  luminance of her pixels, of the game's picture in a small box about her, and their ratio, read back
  from the camera just before and after her pass (nothing is read with the setting off). The box mixes
  near walls with far dark ones, so the line also names a small thing beside her at her depth that the
  camera sees (`beside her 'name'`), its material's colour and its own brightness, and `her over it`: lit
  as she is, she should be about as bright as something of her colour there. A reading of a piece of her
  (she runs past the frame's edge, or fewer than 1500 of her pixels in a picture 1440 rows high) ends
  `; partial: …`: it measures that piece's own colour (light hair alone on a dark wall reads 3 to 6), not
  how she is lit, so leave it out. Compare her with the walls and items around her by these numbers, not
  by eye.

### An item in her hand: `UseBones` and `HoldItem`

Her picture is drawn by Astra, and an axe, a torch or a cup she holds is drawn by your game, in its
own scene, so its depth, light and shadows are the game's. The engine tells you where her hand is in
EACH picture of her (`hello.bones`, flag 256 in [PROTOCOL.md](PROTOCOL.md)), so the item moves with
her arm and never lags it by a frame.

- `UseBones("rightHand", …)`: the VRM humanoid bones whose pose you want (`"rightHand"`,
  `"leftHand"`, `"head"`, `"hips"`…, at most 8). Name them where you register: the list is said to
  Astra when the game connects, and one named later is streamed only from the next connection.
- `HoldItem(item, "rightHand", gripPosition, gripRotation)` returns a `HeldItem`. Each picture, the
  foundation puts `item` at the bone's pose in that picture, offset by your grip (a position and a
  turn in the bone's frame: at rest her bones' axes are her body's own, +Y up, +Z her facing, +X her
  left), and activates it. While there is no pose (no picture, a 2D character, a bone her body
  lacks), it deactivates it. `Release()` lets go of it; the GameObject is yours to destroy.
- Give `HoldItem` a GameObject that is only the item's LOOK: a copy of the game's model with no game
  script, no collider and no network object, since it is switched on and off at will.
- `TryBone(name, out position, out rotation)` reads a bone's pose in the main camera's picture, for
  anything else you place by her.
- Tune the grip once, on her default character: the pose is relative to her rest pose, so the same
  numbers hold on other characters.
- On the Built-in pipeline the item is placed at the main camera's pre-cull, from the very picture
  drawn into it. On URP and HDRP the picture is taken after the camera renders, so the item shows the
  pose of the picture taken at the end of the frame before (one frame behind).

### Astra's AI: `Link`

`Link` is the game's side of Astra Link (AstraPlugins `spec/games/link-v1.md`): tools Astra's AI may
call in your game, the events and the context it is told, your triggers, and a voice key on her. It
is its own socket to the daemon, never the bridge that draws her. It arrives in the foundation
0.9.0: build against `<AstraVersion>0.9.0</AstraVersion>` or later.

```csharp
astra.Link.Tool("come_here", args => AstraSdk.Drawn
    ? LinkResult.Done(new LinkData().Set("arrived", Viking.WalkToPlayer()))
    : LinkResult.Refuse(LinkRefusal.NotHolding));
astra.Link.Tool("time_until_night", _ => LinkResult.Done(new LinkData().Set("minutes", Sky.MinutesToNight)));
astra.Link.OnFrame(() =>
{
    if (Viking.JustFell) astra.Link.Event("player_fell", new LinkData().Set("height_m", Viking.FallHeight));
    astra.Link.Quiet(Viking.InMenu || Viking.InCutscene);
    if (Time.frameCount % 60 == 0) astra.Link.Context(Viking.Facts());
});
```

- **It is off unless Astra turns it on.** The foundation connects only when Astra started the game
  with a link file for your integration: an integration from the signed catalogue that declares
  `[integration.link]` in its manifest (§8). Astra then grants only what the user switched on for
  your game ("AI may act", "Tell Astra what happens", "She may speak on her own"), all off by
  default. Without a link file every call does nothing: `Tool` keeps the handler, `Event`, `Trigger`
  and `Talk` answer false. So you write the same code either way, and test the rest without Astra.
- **Send from `Link.OnFrame`, not from `OnFrame`.** Your `OnFrame` handlers run only while she is
  drawn; `Link.OnFrame` runs every frame while Link has a connection, in a menu, with her hidden,
  with no camera. That is where a menu's `Quiet(true)` or a `session_ended` can be said at all.
- **Tools** run on the main thread, in the frame. Answer at once: Astra waits 10 seconds for a call,
  and a call that waited 9 for the frame is refused `busy` without running. Answer with what the
  tool's declared result schema names: enums, numbers and booleans only, never a string a player
  wrote. Refuse with a `LinkRefusal` code: `not_holding` for a tool that moves or turns her while
  `AstraSdk.Drawn` is false, `not_in_world` in a menu or a loading screen, `busy` in a cutscene or
  a teleport, `player_dead`, `unknown_target`, `bad_args`. A tool that only reads the game does not
  need her drawn. **The list of codes is closed** (`LinkRefusal.Codes`): `LinkResult.Refuse` throws on
  any other, and Astra would hand the model any other as `bad_result` anyway, so a refusal never
  carries your own words.
- **Events** are the v1 words (`session_started`, `session_ended`, `player_hurt`, `player_fell`,
  `player_died`, `player_revived`, `goal_reached`, `work_ended`) that your manifest declares. Send
  one at the change, once, never every frame while a state holds: a state is the context, or a
  raw fact for her animations (§6).
- **The context** is what the game is like now, under your declared `context` schema. Set it when it
  changes or about once a second; it is kept and said when a session starts. One over 2 KiB is not
  taken (`Context` answers false), and the last one that fitted stands.
- **Quiet** says the game is in a menu, a cutscene or paused, and Astra does not speak on her own
  meanwhile. Set it every frame if that is easier: only a change is sent.
- **`GrantsChanged`** fires when a session starts and whenever the user flips a switch: stop at once
  what is no longer granted. **`Ended`** fires when Astra ends the session: stop her work and lift
  her orders. Link comes back on its own if Astra writes a new link file for the game (a new Play, or
  Astra started again while the game runs), and `GrantsChanged` then says the new session. After
  `replaced` (another connection took the session) it stays off for good.
- Hiding her (the toggle key, `General.Enabled`) does not close Link. Astra's switches decide it.
- What you hand `Link` never switches your integration off: a tool that throws answers `failed`, a
  `Link.OnFrame` handler that throws is switched off, and each is said once in the log with its
  stack.

#### Actions in the game (`danger = "game"`)

A tool your manifest declares `danger = "game"` acts in the player's own game when they ask: she
gathers, fights, picks up, hands over (AstraPlugins `link-v1.md` §5, "Actions in the game"). Astra
runs it without an approval card, but only in a turn the person started, only while the user switched
"She may act in the game" on, and only while your game says the player is alone in the world. Your
part:

- **Say whether the player is alone**, every frame if that is easier: `astra.Link.Alone(hostsTheWorld
  && nobodyElseIsIn)`. Astra takes the player as not alone at every new session until you say so.
- **Check before starting**: `astra.Link.Acts` (the switch is on) and your own "alone"; refuse with
  `LinkRefusal.NotAlone` while the player is not alone.
- **Answer at once.** Work that takes longer than a call (a walk to the trees) answers `started` and
  goes on in the game; how it goes is your context, or a later call's result.
- **Say when it ends**: declare the event `work_ended` and send it once when a job ends on its own
  or by your rules (`stopped` for the ends below), with a `reason` of `LinkClient.WorkEndReasons` and
  a `progress` count: `Link.Event("work_ended", new LinkData().Set("reason", "done").Set("progress",
  20))`. Astra may start a short turn of its own for it, so that she says how it went. Never send it
  for a job the person's own call ended (your stop tool, a new job in its place): that call's result
  already said so.
- **Stop all of it** when `astra.Link.StopWork` fires (the switch went off, Astra ended the session,
  the connection dropped or was closed), and on your own reasons: another player joined, the player
  died or left the world. A resume does not start it again.
- **Declare a stop tool**: a `low` tool with `stops = true` that ends all of this work. The catalogue
  refuses a manifest with `game` tools and no such tool.

#### What Astra already gives the game agent

While your game runs, the person's chat is in the game mode and Astra's **game agent** answers. It
is the same game companion Astra is in ANY game of the person's Games list, with an integration or
without one. Your integration adds to it and never replaces it. Build on what is there, the way a
plugin's page builds on Astra's UI kit instead of drawing its own controls:

| Astra already has | so your integration does not |
|---|---|
| Her persona (the person's own settings), and **the person's role and instructions for this game** ("you are my huskarl, call me jarl") with a "No spoilers" switch, on the game's row in Games | give her a name, a personality or a role in your skill |
| **The campaign's notes** (`campaign_note_save`, `campaign_notes_search`): kept per game on the person's machine, the newest in every prompt, shown and deleted on the game's row | ship a memory, a "what happened" save file or a "remember" tool |
| **A screenshot** when the person asks about their screen (`take_screenshot`, taken at once, with no question to the person) | describe the screen in your context, or add a screenshot tool |
| **The game's wiki**: your `-knowledge` falls back to it when you ship no knowledge base, after the person's Allow | scrape a wiki into your tools or your knowledge |
| **The handoff** (`ask_astra`) to the ordinary assistant for anything outside the game: a reminder, the browser, a file | add a tool that reaches the computer |
| **Built-in phrases and saved commands** ("next track"), answered before the model | add a music or an app tool |

Yours to add is what only your code can know or do:

- your **tools**: reading the game, acting in it (above);
- your **context** and **events**: the facts of the game now;
- your **skill** (`[integration.link] skill`, a Markdown file): what those facts mean and when to use
  each tool, in the game's terms. The person's role is read after it and wins where the two differ,
  and the notes are Astra's: the skill never says "remember" or "keep notes";
- an optional **knowledge base** (`knowledge`): your own guides to the game.

The person's profile and the notes belong to the game, not to your integration: they are the same
with it installed, uninstalled or replaced by another. The contract is AstraPlugins
`spec/games/link-v1.md` §5 ("The game agent") and `spec/games/manifest.md` §2.6 (`skill`).

### When your code throws

If one of your callbacks throws, or returns a player or a position that is not a finite number, the
foundation logs `the integration '<id>' failed (…) and is switched off; Astra goes on with her
defaults` and uses its defaults until a new `Register`. She keeps working; your integration does not.
Its Astra Link closes with it, for the rest of that Play: the link file's token was spent, so a new
`Register` gets no new session. Registering again while nothing has failed keeps the session.
`GameType` never throws, so most of your code cannot.

### A whole example

This compiles against SDK 0.6.1 with `GameDir` empty. The game's names (`PlayerController`,
`Local`, `inWater`…) are made up; use the ones step 4 found.

```csharp
using Astra.Sdk;
using BepInEx;
using UnityEngine;

namespace AstraMyGame
{
    [BepInPlugin(MyPluginInfo.PLUGIN_GUID, MyPluginInfo.PLUGIN_NAME, MyPluginInfo.PLUGIN_VERSION)]
    [BepInDependency(AstraSdk.Guid, AstraSdk.Dependency)]
    public sealed class Plugin : BaseUnityPlugin
    {
        void Awake()
        {
            var astra = AstraSdk.Register(MyPluginInfo.PLUGIN_GUID, "My Game");

            // Defaults: the player's own values in astra.unity-foundation.cfg still win.
            astra.Defaults.MatchPlayerHeight = 0.95f;   // 95% of the player's standing height
            astra.Defaults.TeleportDistance = 25f;

            astra.UsePlayer(_ => MyPlayer.Locate());
            astra.UseCamera(() => MyPlayer.Camera);
            astra.UseBrain(new ShoreBrain());

            bool wasDead = false;
            astra.OnFrame(f =>
            {
                f.Params.Set("swimming", MyPlayer.Swimming)
                        .Set("health", MyPlayer.Health);
                bool dead = MyPlayer.Dead;
                if (dead && !wasDead) f.Cues.Trigger("player_died");
                wasDead = dead;
            });

            Logger.LogInfo("Astra for My Game is ready");
        }
    }

    /// <summary>The game's local player, reached by NAME: no reference to the game's assemblies.</summary>
    static class MyPlayer
    {
        static readonly GameType PlayerType = GameType.Find("PlayerController");
        static readonly Member<bool> IsGrounded = PlayerType.Member<bool>("isGrounded");
        static readonly Member<bool> InWater = PlayerType.Member<bool>("inWater");
        static readonly Member<float> Hp = PlayerType.Member<float>("health");
        static readonly Member<Camera> Cam = PlayerType.Member<Camera>("playerCamera");

        static object Local => PlayerType.Static<object>("Local");

        public static PlayerInfo? Locate()
        {
            var p = Local as Component;
            if (p == null) return null;                // a menu, a loading screen: she waits
            return new PlayerInfo
            {
                Feet = p.transform.position,           // this game's pivot is at the feet
                Forward = p.transform.forward,
                Root = p.gameObject,
                Grounded = IsGrounded.Get(p),
                Height = 1.8f,                         // or measure it; 0 = "not standing now"
            };
        }

        public static Camera Camera => Cam.Get(Local);
        public static bool Swimming => InWater.Get(Local);
        public static float Health => Hp.Get(Local);
        public static bool Dead => Local != null && Health <= 0;
    }

    /// <summary>She waits on the shore while you swim; every other frame is the stock follower.</summary>
    sealed class ShoreBrain : IBrain
    {
        public void Step(FrameContext f)
        {
            if (f.Player is PlayerInfo p && MyPlayer.Swimming && f.Her.Placed)
            {
                f.Hold(p.Feet);       // stay put under gravity, turned toward you
                return;
            }
            f.Default.Step(f);        // walk beside you, through the game's colliders
        }
    }
}
```

## 6. Raw facts for her animations

`astra.OnFrame(Action<FrameContext>)` runs every frame, before the brain. Set what is TRUE now in
`f.Params`: `Set(name, bool)`, `Set(name, double)`, or `Unset(name)` to hand a parameter back to her
set's default. `Params` is cleared every frame, so set every fact every frame.

- **Facts, not decisions.** Send `climbing = true`, never `animation = "climb"`. Her animation set
  decides what a fact looks like, and players and pack authors can change that without your code. A
  pack author can build swimming or flying from your facts.
- **Names** are identifiers of at most 32 characters. The published integrations use snake_case:
  `climbing` (PEAK); `fear`, `inside`, `in_ship`, `crouching`, `ladder`, `underwater` (Lethal
  Company); `crouching`, `sprinting`, `in_bell`, `upside_down` (Content Warning).
- **`speed` and `airborne` are measured by the foundation** from her own motion (on a `Her.Carrier`,
  against it) and `Her.Airborne`. Do not send them.
- **Send facts no pack uses yet.** The engine remembers a parameter her set does not declare; when a
  pack that declares it becomes active, it starts from your last value. When the game lets her go,
  every parameter returns to its default.
- **List your parameters in your README**: name, type, meaning, units. That is what pack authors
  read.

**Declare every parameter you send**, where you register:

```csharp
using Astra.Bridge;   // ParamType — SDK 0.7.0 and newer

var astra = AstraSdk.Register("your-github-name.mygame", "My Game")
    .DeclareParam("climbing", ParamType.Bool)
    .DeclareParam("water_depth", ParamType.Float);
```

The foundation puts the list in its `hello` to the engine (`params`, [`PROTOCOL.md`](PROTOCOL.md)),
after the two it measures itself (`speed`, `airborne`, declared for you). Astra keeps it for your
integration id, so a player sees what your game sends before ever starting it, and can make her react
to it. Each connection's hello replaces the list Astra keeps, so **declare everything where you
register**: a parameter declared after the game first connected reaches Astra only when it next
connects, and the foundation warns about it in the log. `DeclareParam` throws an `ArgumentException`
for a name that is not an identifier of at most 32 characters, for `speed` or `airborne`, for a name
declared again with the other type, and past 62 of yours (the engine takes 64 in all, the
foundation's two included); declaring the same parameter twice does nothing. `ParamType` is `Bool` or `Float`, the two
types an animation set knows. `DeclareParam` is new in SDK 0.7.0: set `<AstraVersion>` to 0.7.0 or
newer once that release is out (step 9 says how); against 0.6.1 your README is the only
declaration.

**The engine tells you what went wrong.** A parameter her animation set does not declare, a `play`
cue naming a state it does not have, a cue for another set: the engine says so in a `warn` message,
and the foundation prints each one once, as a warning in `BepInEx/LogOutput.log`:

```
[Warning:     Astra] Astra warns: her animation set does not declare the parameter 'climbing' (kept: it takes effect once a set that declares it is active)
```

That warning is normal for a fact no pack uses yet. It tells you of a typo too: the parameter you
meant to send is spelled differently. (There is none for `speed` and `airborne`: the foundation sends
them in every game, and a set that does not use them is no news to you.)

## 7. Test it in the game

Two ways to get your build into the game. Both need the Astra app running: she switches from the
desktop into the game when it connects.

**With Astra's launcher.** Add the game once in Astra's Games tab with "Astra for any Unity game".
That creates the game's profile: `~/.local/share/astra/games/<steam appid>/` on Linux,
`%APPDATA%\astra\astra\data\games\<steam appid>\` on Windows. Copy your `AstraMyGame.dll` and
`astra-item.json` into `<profile>/BepInEx/plugins/AstraMyGame/`, then press Play in Astra. The
launcher checks that its own files are there and leaves yours alone; remove your folder yourself
when you are done.

**By hand.** Install BepInEx 5 and the foundation into the game folder as the
[README](../README.md#install) says (the foundation's `BepInEx/plugins/Astra/` is inside the
`astra-gi.zip` of every [foundation release](https://github.com/mihailinl/astra-bepinex/releases)),
and copy your files into `<game>/BepInEx/plugins/AstraMyGame/`. On Linux, set the Proton launch
option from the README.

Then read `BepInEx/LogOutput.log` (in the profile, or in the game folder for a hand install):

- your own `Logger.LogInfo` line: your plugin loaded;
- `integration 'your-github-name.mygame' for My Game is in charge`: the foundation took your registration;
- `connected to Astra on 127.0.0.1:25600`: the engine is there;
- `her: on screen (…), 3.1 m from '<camera>'; in 10 s drawn … times`: she is placed and drawn
  ([`CONTRIBUTING.md`](../CONTRIBUTING.md#reporting-a-game-that-does-not-work) explains the line);
- `the integration 'your-github-name.mygame' failed (…) and is switched off`: your code threw; the exception
  follows;
- a BepInEx error about a missing dependency: the foundation in the game is older than the SDK you
  compiled against.

To iterate: change the code, `dotnet build -c Release`, copy the DLL, restart the game (BepInEx loads
plugins once, at start). Try values in `astra.unity-foundation.cfg` first, then make the good ones
your `Defaults`; while you judge your defaults, keep those keys at the foundation's defaults in the
cfg, because a changed value there wins. `F8` hides and shows her. In a multiplayer game, test with a
second player: following YOUR player is the point.

## 8. Package it: `astra-gi.toml` and the zip

Astra installs one file from your release: `astra-gi.zip`, with an `astra-gi.toml` manifest at its
root. The manifest is data only: which game, which files go where, how to launch.
[`GAME-INTEGRATION-MANIFEST.md`](GAME-INTEGRATION-MANIFEST.md) is the full contract.

The template wrote `astra-gi.toml` from your options. Check:

- `[integration]`: `id`, `name`, `version`, `authors`, `license`, `repo`;
- `[target]`: `steam_appid`, `exe` (relative to the game folder: `--exe` set it, else `<game>.exe`),
  `platforms`. Keep `anti_cheat = "none"`: Astra refuses anything else.

Keep the two small tables under `[integration]` as they are; the Workshop's check refuses a
release without them:

- `[integration.loader] proxies = ["winhttp.dll"]` names the one DLL the game loads this integration
  through (Doorstop's proxy, placed beside the game's program by `[[game_files]]`);
- `[integration.capabilities] companion = ["presentation"]` says that `[[config_writes]]` hands the
  foundation the avatar bridge's `${bridge_token}`.

If your integration uses `Link` (§5), declare it in `[integration.link]`: its tools with their
`params` and `result` schemas and `danger`, its event words, its `context` schema, and its `skill`
and `knowledge` when it has them ([what they are for](#what-astra-already-gives-the-game-agent)). AstraPlugins
`spec/games/manifest.md` §2.6 is the contract and `spec/games/link-v1.md` §6 the schema profile.
Astra shows the declaration on the Workshop's sheet before anyone installs it, and grants nothing it
does not name. Without the table, `Link` stays off.

Keep `[[files]]`, `[[game_files]]`, `[launch]` and `[[config_writes]]` as they are. The `winhttp.dll`
digest is the one of the Doorstop proxy that BepInEx ships, and the zip carries that very file.

Lay out the zip:

```bash
bash tools/fetch.sh && dotnet build -c Release && bash tools/make-astra-gi.sh
```

`astra-gi.zip` is the foundation's own "Astra for any Unity game" zip of the release you build
against (BepInEx 5's `core`, `winhttp.dll` and `doorstop_config.ini`, shipped with Doorstop off so
Steam's own Play stays vanilla, the foundation in `BepInEx/plugins/Astra/` exactly as released, and
their licences), plus your plugin in `BepInEx/plugins/AstraMyGame/`, your `astra-gi.toml` in place of
the foundation's, and your `LICENSE`.

The foundation travels in your zip unchanged. Never copy its code into your plugin and never
modify its DLLs.

Check the zip with the launcher Astra uses (it needs Rust). `inspect` reads and validates the
manifest and the zip, and installs nothing:

```bash
git clone https://github.com/mihailinl/astra-game-launcher ../astra-game-launcher
cargo run --release --manifest-path ../astra-game-launcher/Cargo.toml --bin astra-game-launcher -- \
  inspect astra-gi.zip --sha256 $(sha256sum astra-gi.zip | cut -d' ' -f1)
```

## 9. Release it on GitHub

The template's `.github/workflows/release.yml` builds the zip in GitHub Actions from public inputs
only. On a pushed tag `v*` it:

1. checks that the tag, `<Version>` in the `.csproj`, `[integration].version` in `astra-gi.toml` and
   `version` in `astra-item.toml` all name the same version;
2. runs `tools/fetch.sh`: the SDK and the foundation's zip, each checked against its SHA-256;
3. restores in locked mode (your `packages.lock.json`) and builds with warnings as errors;
4. runs `tools/make-astra-gi.sh`;
5. attests the zip's build provenance (`actions/attest-build-provenance`: GitHub's signed statement
   that this workflow built this exact zip from this commit), then attaches `astra-gi.zip` to the
   tag's release. Astra's Workshop takes a community release only with an attestation. Anyone can
   check one: `gh attestation verify astra-gi.zip --repo <owner>/<repository> --signer-workflow
   <owner>/<repository>/.github/workflows/release.yml`.

The attestation must be signed by your own `release.yml`: do not rename or move the workflow, and
keep its attestation step (before the release step, its action pinned by commit) and its
permissions. A zip attached by hand has no attestation and is refused. An IL2CPP integration's
workflow packs a build you commit instead of compiling one: [step 11](#11-il2cpp-integrations).

To release:

1. Bump the version in three places: `<Version>` in the `.csproj`, `[integration].version` in
   `astra-gi.toml`, and `version` in `astra-item.toml`.
2. Commit, tag `vX.Y.Z`, push the tag. The workflow attaches `astra-gi.zip` to the release.
3. Keep it a normal release (the workflow makes one). Astra takes the newest release that is not a
   pre-release (a player can pin one with `…/releases/tag/<tag>`).

**A tag is final.** Astra records the zip's digest per tag and refuses a tag whose zip changed. To
fix anything, publish a new tag.

**A newer foundation for your players** is a new release of yours: set `<AstraVersion>` in the
`.csproj` to the foundation release, add that release's line (its two SHA-256 digests) to the table
in `tools/fetch.sh`, run `bash tools/fetch.sh` and `dotnet restore --force-evaluate` (it rewrites
`packages.lock.json`: commit it), build, test, and tag. Your code rarely needs a change: the SDK only
grows within a major version.

The four published integrations predate the template: their workflows download BepInEx on its own
and the foundation's zip beside it. The template takes BepInEx from the foundation's zip, which
carries BepInEx's official release unmodified, so there are two pins to bump instead of four.

Share your repository's address. There is no catalogue yet: Astra shows every integration as
**Experimental**, and does not review its code.

## 10. How Astra installs it

1. A player pastes `https://github.com/<you>/<repo>` into Astra's Games tab.
2. The launcher fetches your newest release and its `astra-gi.zip`. It records your repository's and
   owner's GitHub ids (a re-created or transferred repository is not the one the player trusted) and
   the zip's digest for that tag.
3. The player sees a consent sheet: among others, the files that go beside the game's exe and your
   licence.
4. The launcher extracts only the files your manifest names. BepInEx and the plugins go into the
   game's profile (Astra's own folder for that game); only `winhttp.dll` and `doorstop_config.ini`
   go beside the exe. One integration per game: yours replaces "Astra for any Unity game" there, after the player
   agrees.
5. At Play, Astra writes the port and token into `astra.unity-foundation.cfg`, makes sure her engine
   runs, and starts the game (through Steam, with Doorstop switched on by launch arguments).
6. An update installs without a new question unless `[target]`, `[[game_files]]`, `[launch]` or
   `[[config_writes]]` changed.

The launcher is open source: [astra-game-launcher](https://github.com/mihailinl/astra-game-launcher).

## 11. IL2CPP integrations

- `--runtime il2cpp` makes a BepInEx 6 plugin: `net6.0`, a `BasePlugin` with `Load()` instead of
  `Awake()`. Its `astra-gi.toml` installs BepInEx 6 and the .NET runtime it hosts plugins in
  (`dotnet/`), and `tools/fetch.sh` takes the foundation's IL2CPP zip (`astra-gi-il2cpp.zip`).
- It compiles against the interop assemblies BepInEx 6 generates from the game on its first start
  (`BepInEx/interop`). Set `GameDir` to the folder that holds `BepInEx/interop`: with Astra's
  launcher, the game's profile (`dotnet build -c Release -p:GameDir=<profile>`). Without it the
  build fails (no Unity types).
- Those assemblies are generated from the game's files, so no CI can build your plugin, and you
  must **never commit them** (the template's `.gitignore` keeps `interop/`, `BepInEx/` and the
  game's DLLs out). The release packs a build you commit instead:
  1. build on your machine: `dotnet build -c Release -p:GameDir=<profile>`. Every Release build
     leaves your plugin's DLL and `astra-item.json` in `prebuilt/`;
  2. commit, `prebuilt/` included (those two files, nothing else);
  3. tag `vX.Y.Z` and push the tag.

  The template's `.github/workflows/release.yml` for IL2CPP compiles nothing. It checks that the
  tag, the `.csproj`, `astra-gi.toml`, `astra-item.toml` and `prebuilt/astra-item.json` name one
  version and that `prebuilt/` holds only those two files, runs `tools/fetch.sh` and
  `tools/make-astra-gi.sh` (the same packer, reading `prebuilt/`), prints the zip's SHA-256,
  attests it and attaches it to the tag's release, as in [step 9](#9-release-it-on-github). The
  attestation says the zip was packed from the tagged commit; the DLL in it is the one you built
  and committed. No IL2CPP integration is published yet: open an issue on astra-bepinex if you
  plan one.
- Your own Unity API calls can be stripped from the game too. Run the audit on YOUR plugin:
  `check-game-members il2cpp <your plugin.dll> <profile>/BepInEx/interop`
  ([`CONTRIBUTING.md`](../CONTRIBUTING.md#il2cpp-games-the-stripping-audit)).
- `GameType` works the same way there.

## 12. Your own animations and the game's

**An animation pack for your game.** An integration can ship an animation pack (an `.astrapack`: a
zip of a pack, marked as yours, with an id, a version and your game in its `games` list). Your
`astra-gi.toml` places it with the destination `${astra_pack_inbox}`, which the launcher (0.5 and
newer) resolves to the player's pack inbox for your integration, from Astra 0.2.8:

```toml
[[files]]
from = "packs/your-moves.astrapack"
to   = "${astra_pack_inbox}/"
```

The engine imports it, uses it only while your game holds her, and keeps the player's own edits apart
from your pack, so your updates never overwrite them. Only `.astrapack` files go there, straight in the
folder, and each one's `animpack.toml` names `uid = "<your integration id>/<name>"`. An older Astra
refuses a manifest that names a placeholder it does not know, so state the version your release needs.

**Capturing the game's own animation (SDK 0.8.0).** Your game already animates its player climbing,
swimming, dancing. The foundation can sample that animation while one of your raw facts is true and
offer it to the player as her move for that fact:

```csharp
var astra = AstraSdk.Register("your-github-name.mygame", "My Game")
    .DeclareParam("climbing", ParamType.Bool);
astra.OnFrame(f => f.Params.Set("climbing", MyPlayer.Climbing));
// Humanoid Animator (it has an Avatar): Unity knows its bones.
astra.CaptureWhile("climbing", "climb", () => MyPlayer.Animator);
```

- **The foundation 0.8.0 or newer.** `CaptureWhile` is new in 0.8.0. Built against SDK 0.8.0, your
  `[BepInDependency(AstraSdk.Guid, AstraSdk.Dependency)]` asks for that foundation: beside an older
  one BepInEx does not load your plugin and says so in its log (never a `MissingMethodException`
  in your `Awake`). Name `AstraSdk.Dependency` there, never a version of your own.
- **The player switches it on, per integration, in Astra** (Parameters › Games, off by default).
  Only then does the engine name a capture inbox; without one the foundation records nothing at
  all. You cannot switch it on from your code. An Astra that lists `capture-live` tells a running
  game when the player flips the switch: off stops a take at once (nothing of it is kept), on starts
  capturing without a restart. With an older Astra the switch takes effect from the game's next
  start.
- While the parameter is true, the player's rig is sampled 30 times a second, from 0.3 s after it
  turned true: the game's way INTO the state (a jump at the wall, arms flung out) is not the state,
  and a flicker shorter than that is nothing at all (no take, no log line). When it has been false
  for 0.2 s, the take is written (a one-frame false mid-climb does not split it) as a `.vrma` (VRM Animation) into the inbox and offered to
  the engine (`clip_ready`, [`PROTOCOL.md`](PROTOCOL.md)). Astra files it in the player's own pack
  for your game ("My My Game moves") as `captured-climb`, which replaces nothing she plays, and asks
  the player: **[Use for climbing]**, **[Keep]** or **[Discard]**. Two captures may share a clip
  name; each take keeps its own file.
- **Bounds.** A take lasts 1.5 to 60 seconds after its lead-in (a shorter one is dropped, a longer
  one ends at 60), at most three takes are offered per game run, and the game's offers are at least
  600 ms apart whichever captures they come from. A take the engine refuses (`clip_refused`, printed
  once in the log) is removed from the inbox when the refusal reaches the game; one whose refusal
  never did (the game closed first) is removed when the game next finds the inbox, ten minutes on.
  A take too short to keep is said at most once in ten seconds.
- **What is captured.** Each humanoid bone's rotation against the rig's REST pose, turned into the
  VRM normalized pose (the same file a VRM animation tool writes), and where the hips are against the
  FEET (above the lowest foot, across from their midpoint). A take is measured in the character's
  frame as it was when the take began, so a root the game turns with the camera (PEAK's) does not
  put the player's mouse into the clip, and it is turned so the body faces front at its start. The
  clip plays in place: the character's travel through the world is the game's. A turn of the body
  within the take stays. Eyes and jaw are left out: her gaze and her mouth are her own.
- **The rest pose** is the bind pose of the skinned meshes under the Animator — the one that skins
  the most of the bones you named (a body, not a glove or a hat; a mesh that hangs from a bone
  last), with a warning in the log where two meshes disagree (PEAK's shorts and skirt are bound with
  the hips turned 90° from its body: an FBX axis conversion of their own; the bind data alone cannot
  say which is right, so check that the take stands upright) — and the arms and legs swung straight
  into a T-pose, so a rig bound in an A-pose does not raise her arms by its angle (the hands are not
  swung: the line to the fingers is not a hand's axis). Only the rest's rotations and the distances
  between bones are used, so it does not matter where the bind pose sat against the root. A humanoid
  Avatar's own T-pose is not used. The log says what it found: `capture: 45 bones of 'Scout' (named
  by the integration), rest from 'Body' (13 skinned meshes under it), rest hips 1.886 above the
  feet, straightened to a T-pose (most: rightUpperLeg by 4°)`.
- **A Generic rig** (an Animator with no Avatar: `isHuman` is false) has no humanoid bones Unity
  knows. Name them, by transform name under the Animator:

  ```csharp
  static readonly Dictionary<string, string> Bones = new Dictionary<string, string>
  {
      ["hips"] = "Hip", ["spine"] = "Mid", ["chest"] = "Torso", ["head"] = "Head",
      ["leftUpperArm"] = "Arm_L", ["leftLowerArm"] = "Elbow_L", ["leftHand"] = "Hand_L", // …
  };
  astra.CaptureWhile("climbing", "climb", () => MyPlayer.Animator, Bones);
  ```

  At least the hips, spine, head, both arms (upper, lower, hand) and both legs (upper, lower, foot);
  add the chest, neck, shoulders, toes and fingers the rig has. A game that animates
  one rig and skins a ragdoll COPY of it works too: a bone that is not skinned itself takes the bind
  pose of the skinned bone with its name.
- **A bone the game turns for its own reasons** — one that follows the camera, a recoil, a lean
  the player steers — is not the move. Leaving it out of the map is not enough: the capture reads
  world rotations, so its turn reaches every bone below it. Name it to hold it STILL:

  ```csharp
  astra.CaptureWhile("climbing", "climb", () => MyPlayer.Animator, Bones, still: new[] { "AimJoint" });
  ```

  "Still" means held at its BIND pose: each frame its turn away from it (against its parent) is
  taken back out of every captured bone below it — so if the game's own animation moves that bone as
  part of the move, that motion is taken out too, and after each take the log says how much was taken out:
  `capture: 'AimJoint' was held still in the take: up to 0° of its turn taken out of the 34 bones
  below it` (PEAK, climbing: its scouts do not aim AimJoint on a wall). A held bone is never one of
  the captured bones, so a captured bone the game ALSO turns with the camera keeps that turn (PEAK
  nods its scout's head with the look, about 12° up and down: it stays in the clip).
- **What cannot be captured.** An Animator with "Optimize Game Objects" on has no bone transforms
  (the log names the missing bones). An IL2CPP game whose build stripped a skinned mesh's bones or
  bind poses, or the Animator's humanoid bones, has no capture (the foundation goes on without it).
- **`CaptureWhile` throws** an `ArgumentException` for a parameter not declared as a bool, a
  parameter captured already, a clip name that is not 1–48 of `A-Z a-z 0-9 _ . -` (not starting with
  a dot), and a bone map with a name that is not a VRM humanoid bone or missing a required one.
- **Test it without reaching the state.** Start the game with `ASTRA_CAPTURE_TEST=5` in its
  environment: once capture is on and your Animator is there, the first capture records 5 seconds of
  the player whatever its parameter says, and the log also says whether anything moves the bones
  after the foundation reads them (a late IK of the game's). A test aid only; never set it for
  players.
- **Local only.** A captured clip is the game's animation: it never leaves the player's machine.
  Astra refuses to export a pack that holds one. Never put captured clips (or the game's animations
  any other way) in your repository or your zip.

### Things she can wear

**Needs Astra 0.2.9** (launcher 0.8.0). Your game can put things ON her while it plays: armour, a hat,
a backpack. You ship them as an **accessory pack**, and the game puts them on by id.

- **What to ship.** A folder `accessories/<pack>/` in your repository: an `accessories.toml` that lists
  the items (each names a bone and a model) and the `.glb` / `.vrm` files it names, nothing else. Pick
  a pack id that names your integration (`mc`, `peak`) and keep it. The format, the fitting to any body
  and an example are in [`INTEGRATION-PACKS.md`](INTEGRATION-PACKS.md).
- **The manifest.** One `[[files]]` entry places the folder at `<user root>/accessories/<pack>/`:

  ```toml
  [[files]]
  from = "accessories/mc/**"
  to   = "${astra_accessories}/mc/"
  ```

  A folder the player or another integration already owns is refused; uninstalling your integration
  removes yours. The catalogue entry needs `min_astra = "0.2.9"` (the placeholder is
  [specified here](https://github.com/mihailinl/AstraPlugins/blob/master/spec/games/manifest.md)).
- **In the game.** Over the bridge, once the hello reply's `caps` lists `wear`: `{"t":"wear","id":"mc/iron_helmet"}`
  puts an item on, `{"t":"unwear","id":"mc/iron_helmet"}` (or `"all":true`) takes it off, and
  `{"t":"outfit","name":"mc/iron_armor"}` replaces what you had on her with a named set from the pack.
  `wear` also takes a `tint` and an `at` nudge for one body. Refusals come back as `warn` messages
  (`accessory_unknown`, `accessory_cap`, `bone_missing`, `accessory_refused`). Details:
  [`PROTOCOL.md`](PROTOCOL.md), "Wearing things".
- **It all comes off when the game leaves.** What a game puts on her lives in memory for that session:
  gone when the game closes, crashes or loses its token, never saved, and never touching her own
  accessories. At most 16 items and 200 000 vertices at once.

## 13. Before you publish

- [ ] The game has no anti-cheat; `anti_cheat = "none"`.
- [ ] In multiplayer she follows YOUR player.
- [ ] Only raw facts as parameters, listed in your README.
- [ ] With `Link`: the skill is about your tools and the game's facts. No persona, role or
      "remember" in it, and no memory or screenshot tool of your own
      ([§5](#what-astra-already-gives-the-game-agent)).
- [ ] No game files and no decompiled code in your repository or your zip.
- [ ] `GameDir` empty: the release builds in CI from public inputs.
- [ ] `packages.lock.json` committed; `<AstraVersion>` names the foundation your zip bundles.
- [ ] The licences of everything bundled are in the zip (`tools/make-astra-gi.sh` puts them there).
- [ ] `LogOutput.log` shows `is in charge`, no `switched off`, and `GameType.Missing` is empty.
- [ ] `inspect` accepts the zip.
- [ ] The version bumped in three places, a new tag.
- [ ] Your README says how to install (paste the address into Astra's Games tab), what the
      integration changes, and its parameters.
