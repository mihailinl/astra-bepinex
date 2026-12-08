# Integration packs: what a game integration ships for Astra

> This page is synced from the engine's integration-packs.md on 2026-12-08. The engine that implements
> it (astra-avatar-engine) keeps the source of truth; `tools/check-protocol-sync.sh` compares this copy
> with it whenever the engine is checked out beside this repository. The wire messages it names
> (`wear`, `unwear`, `outfit`) are in [`PROTOCOL.md`](PROTOCOL.md); a first guide is
> [Things she can wear](WRITE-AN-INTEGRATION.md#things-she-can-wear) in *Write a game integration*.

**An accessory pack needs Astra 0.2.9.** Ship it from an integration with an `astra-gi.toml`
`[[files]]` entry whose destination is the placeholder `${astra_accessories}`, for example
`from = "accessories/<pack>/**"`, `to = "${astra_accessories}/<pack>/"`. The launcher (0.8.0)
places the folder at `<user root>/accessories/<pack>/`, the "next to it" of §1 below, and removes it
again when the integration is uninstalled; it refuses a folder the player or another integration
already owns. Only `accessories.toml` and the `.glb` / `.vrm` files it names go in it. The release's
catalogue entry needs `min_astra = "0.2.9"`: an older Astra does not know the placeholder. (The
manifest side is in AstraPlugins' `spec/games/manifest.md`, §2.9.) Animation packs are not affected:
they work from Astra 0.2.8, with `${astra_pack_inbox}`.

<!-- Everything below is generated from the engine's integration-packs.md by tools/check-protocol-sync.sh --write: edit integration-packs.md, not this. -->


A game integration (a mod, a plugin) gives Astra two kinds of content besides its bridge code
([`PROTOCOL.md`](PROTOCOL.md)):

- an **animation pack** — the moves she plays in that game, switched on while the game holds her;
- an **accessory pack** — the things the game can put ON her while it plays (armour, a hat, a
  backpack), by id.

Both are plain folders of TOML plus the model and clip files they name. This page is the modder's
contract for both; every TOML and JSON sample on it is run through the engine's own readers by a
test in the engine, so what you copy from
here reads.

## 1. Where they live

```
<root>/animpacks/<pack>/animpack.toml        # the moves, and clips/… beside it
<root>/accessories/<pack>/accessories.toml   # the things to wear, and their .glb/.vrm files
```

`<root>` is either of the engine's two pack roots, found the same way for both kinds: the USER
root (the platform config dir's `pack/`, or `$ASTRA_USER_PACK` under Astra) and the CONTENT root
(the shipped pack beside the engine). The user root wins when both hold a pack of the same id. Astra's
launcher installs an integration's packs; for an animation pack it drops a `.astrapack` into
`<user root>/inbox/packs/<integration>/`, and puts the accessory
pack's folder at `<user root>/accessories/<pack>/`, next to it.

A **pack id** is its folder's name: `[a-z0-9._-]`, 1–64 characters, not starting with a dot. Pick
one that names your integration (`mc`, `peak`), and keep it: games address items as `<pack>/<item>`.

## 2. The animation pack for an integration

A **game pack** (`games = [...]`) switches on by itself while a game whose `hello.integration` it
names holds her, on every 3D character, and off again when the game lets her go. Its states and
`[[any]]` edges react to the parameters your game sends (`param`, `avatar.params`): raw facts, never
decisions.

```toml
[animpack]
name    = "Minecraft moves"
kind    = "vrm"
uid     = "astra.mc/moves"
version = "1.0.0"
games   = ["astra.mc"]

[parameters]
chopping = { type = "bool", default = false }
speed    = { type = "float", default = 0.0 }

[[clips]]
name = "chop"
file = "clips/chop.glb"
loop = true

[states.chop]
clip = "chop"
[[states.chop.transitions]]
when = ["!chopping"]
to   = "@default"

[[any]]
id   = "chop-on"
when = ["chopping"]
to   = "chop"
```

- `file` is `clips/<name>` (inside the pack's folder, no `..`) or a built-in clip
  (`builtin:nayu-anims/<name>`). `.vrma`, `.glb` and `.fbx` clips are read.
- Declare every parameter you send under `[parameters]` (and in your hello's `params`): an
  undeclared one is told back as `warn` `param_undeclared`.
- The whole vocabulary — states, variants, the three-part performance, transitions, `[[any]]` — is the engine's animation-pack and config-manifest documents.

## 3. The accessory pack — `accessories.toml`

```toml
schema = 1

[[items]]
id    = "iron_helmet"
file  = "iron_helmet.glb"
bone  = "head"
pos   = [0.0, 0.135, -0.01]
rot   = [0, 0, 0]
scale = 1.0
tint  = ["Metal"]

[[items]]
id    = "iron_chestplate"
file  = "iron_chestplate.glb"
bone  = "chest"
pos   = [0.0, 0.05, 0.0]

[[items]]
id    = "iron_boot_left"
file  = "iron_boot.glb"
bone  = "leftFoot"
pos   = [0.0, -0.03, 0.04]

[[items]]
id    = "iron_boot_right"
file  = "iron_boot.glb"
bone  = "rightFoot"
pos   = [0.0, -0.03, 0.04]

[[outfits]]
name  = "iron_armor"
items = ["iron_helmet", "iron_chestplate", "iron_boot_left", "iron_boot_right"]
```

| key | | |
|---|---|---|
| `schema` | required | `1`. A file without it is read as 1 (with a warning); a newer number is read as far as this engine understands it, with a warning — never refused. |
| `[[items]].id` | required | `[a-z0-9._-]`, 1–64. A game wears it as `<pack>/<id>`. |
| `file` | required | A `.glb` or `.vrm` INSIDE the pack's folder: relative, no `..`, no absolute path or drive, no backslash. Self-contained (a `.gltf` naming further files is not read; pictures EMBEDDED, never a `data:` URI). A symlink leading out of the folder is refused, and so is a pack folder that is a symlink out of `accessories/`. At most 16 MiB, 600 000 indices, 32 pictures and 16 777 216 picture pixels — counted before it is decoded. |
| `bone` | required | A VRM 1.0 humanoid bone name, camelCase: `head`, `neck`, `chest`, `upperChest`, `spine`, `hips`, `leftUpperLeg`, `leftLowerLeg`, `leftFoot`, `leftToes`, `leftUpperArm`, `leftHand`, … (`rightX` likewise). |
| `pos` | `[0,0,0]` | Where the CENTRE of the model's bounding box sits from the bone, in metres, in the bone's rest frame: +Y up, +Z her front, +X her left. The model's own origin is not used — the engine centres it on its bounding box. Within ±10 m per axis. |
| `rot` | `[0,0,0]` | Its turn, Euler XYZ, degrees. |
| `scale` | `1` | Its size, uniform, in (0, 100]. |
| `tint` | every material | The material names (`materials[].name` in the glTF) a game's `tint` recolours. `[]` = it cannot be tinted. |
| `[[outfits]].name` | required | `[a-z0-9._-]`, 1–64. Worn as `<pack>/<name>`. |
| `items` | `[]` | Item ids of THIS pack, put on in order. |

**The reader is lenient.** A bad row is dropped and a bad field reset to its default, each with one
warning line on the engine's stderr (`[accessories] …`); an unknown key is a warning; only a file
that is not TOML at all fails, and then the next root's copy of the pack is used if there is one. A
game is told what it could not wear (`warn` `accessory_unknown`).

**Model files.** Author them like any glTF prop: triangles, materials with a `name`, textures
EMBEDDED in the `.glb`. A material with the `VRMC_materials_mtoon` extension is drawn toon-shaded
like her (its shade colour, rim, outline); a plain PBR one is drawn with her Realistic shading. Every
item casts a shadow and rides its bone rigidly — no skinning: one item per rigid part (a boot per
foot, not one mesh for both).

## 4. Fit on any body

Author every item on the reference body, **`builtin:nayu`** (Astra's default character). On any other
VRM the engine fits it: for the item's bone it measures one segment of that body's rest pose, divides
by the same segment on Nayu, and multiplies the item's `pos` and `scale` by that ratio — so a helmet
sits on a tall model's larger head and on a chibi's much larger one alike.

| item's bone | segment (the first the body has) |
|---|---|
| `head`, `neck`, `jaw`, eyes | neck → head + head → left eye; neck → head; hips → head |
| `chest`, `upperChest`, `spine`, shoulders | hips → upperChest; hips → chest; hips → neck |
| `hips` | left upper leg → right upper leg (hip width); hips → chest |
| upper leg | upper leg → lower leg; lower leg → foot |
| lower leg | lower leg → foot; upper leg → lower leg |
| foot, toes | foot → toes; the foot's height above the ground; lower leg → foot |
| upper / lower arm | upper arm → lower arm; lower arm → hand |
| hand, fingers | hand → middle finger's first joint; lower arm → hand |

The ratio is clamped to 0.25–4. A rig scaled at its root (a centimetre export) is measured in
metres, so it is not shrunk twice. What the fit cannot know — a huge hairstyle, horns — a game
corrects per model with `wear`'s `at` ([`PROTOCOL.md`](PROTOCOL.md), "Wearing things"): added to the fitted
`pos` and `rot`, multiplied into `scale`.

## 5. Putting things on her

Over the bridge's WebSocket, by id, when the hello reply's `caps` lists `wear`:

```json
{"t":"wear","id":"mc/iron_helmet","tint":"#c0c0c0"}
{"t":"wear","id":"mc/iron_boot_left","at":{"pos":[0,0.005,0],"rot":[0,0,0],"scale":1.1}}
{"t":"outfit","name":"mc/iron_armor"}
{"t":"unwear","id":"mc/iron_helmet"}
{"t":"unwear","all":true}
```

What a game puts on her is its own layer: in memory only, gone when the game goes (a close, a
crash, a lost token), never saved, and never touching her own accessories or Astra's. At most 16
items and 200 000 vertices at once. The full contract — `tint`, `at`, the warnings — is
[`PROTOCOL.md`](PROTOCOL.md), "Wearing things".

Astra's daemon has the same verbs (`set_accessory`: `wear` / `unwear` / `outfit` / `clear` of
`<pack>/<item>`) on a layer of its own.
