---
name: verify
description: Check your own change before you open or merge a pull request - which checks fit which kind of change, what a pass looks like, and what only a run inside a game can show. Use after any edit in this repository or in a BepInEx game integration built on it, before calling the work done.
---

# Verify your change

Rules live in `CONTRIBUTING.md` and `docs/`; this file says which check answers which change and what a pass looks like. Take **every** section your diff touches.

- Read the last lines, not only the exit code: several scripts here exit 0 after skipping what they could not do. `SKIP`, `built WITHOUT` and `Skipped` are not passes.
- A filtered `dotnet test` passes only if it ran at least one test.
- A check you did not run is reported as **not run**, with the reason. "Should work" is not a result.
- Commands run from the repository root; the `.sh` scripts need bash (Git Bash on Windows).

## Without a game

### C# in `src/`
1. `dotnet build src/Astra.BepInEx5 -c Release`. Pass: `0 Error(s)`, no new warnings. Needs no Unity and no game.
2. `dotnet test tests/Astra.Bridge.Core.Tests`. Pass: `Failed: 0`. The end-to-end tests skip unless `ASTRA_ENGINE` names an engine binary; if you changed the link or capture, a skip there means not run.
3. The IL2CPP plugin and the SRP adapters are not covered by step 1. Build the one you touched: `src/Astra.BepInEx6.IL2CPP` with `-p:Il2CppInteropDir=<dir>`, `src/Astra.Urp17` or `src/Astra.Urp14` with `-p:UrpRefDir=<dir>`, `src/Astra.Hdrp` with `-p:HdrpRefDir=<dir>`. No reference assemblies: not run.
4. IL2CPP code: `dotnet run --project tools/check-game-members -- il2cpp <plugin.dll> <profile>/BepInEx/interop`. Pass: exit 0, or every `MISSING` row is explained as [the stripping audit](../../../CONTRIBUTING.md#il2cpp-games-the-stripping-audit) asks.

### Packs, chain loader, versions
1. `ASTRA_PACK_REQUIRE=all tools/pack.sh`, with the reference dirs its header lists. Pass: exit 0 and no `built WITHOUT` line. With fewer parts, name the missing ones.
2. After a version change, `tools/check-runner-version.sh` with each runner manifest: `runner/astra-gi.toml`, `runner/il2cpp/astra-gi.toml`. Pass: exit 0, nothing printed.
3. Chain loader: `tools/test-chain.sh`, and `tools/test-chain-il2cpp.sh` for IL2CPP. Pass: exit 0, `ok:` lines and no `FAIL:`. They need the built testbed and packs their headers name; missing means not run.

### Shader and bundles
1. A change to `unity/AstraShaders/Assets/Astra/AstraComposite.shader` needs the bundles of every engine line rebuilt: `tools/build-bundles.sh <Unity editor>`.
2. `python tools/check-bundles.py unity/AstraShaders/Assets/Astra/AstraComposite.shader unity/AstraShaders/Build/astra-*.bundle` (needs UnityPy). Pass: exit 0 and `every pass, every API` for each bundle.
3. Look at her in the testbed (`tools/build-testbed.sh`), with `-astraScene glass` for transparents. Pass, on the picture: her outline is clean, walls in front hide her, glass in front tints her, her colours match the scene's light. [RENDER-CASES](../../../docs/RENDER-CASES.md) lists the cases. It opens a window, so it needs a screen slot.

### Template (`templates/`)
`tools/check-template.sh` (needs network; CI runs it too, `.github/workflows/template.yml`). Pass: last line `check-template: OK`. Name any `SKIP:` line above it.

### Protocol and other documents
1. `tools/check-protocol-sync.sh`, with `ASTRA_ENGINE_DIR` at an engine checkout. Pass: an `OK:` line for `docs/PROTOCOL.md` and one for `docs/INTEGRATION-PACKS.md`. Their text is generated: edit the engine's page, then run it with `--write`.
2. Search the repository for every path, flag, test name and heading your text mentions. Pass: each is found.

### A game integration (a repository of its own)
Run from the integration's root, with a checkout of this repository beside it. A tool the integration does not have is not a failure: say it has none.
1. `tools/fetch.sh` where it exists, then `dotnet build -c Release -p:TreatWarningsAsErrors=true`. Pass: `0 Error(s)`. `dotnet test` on its test project, if it has one.
2. `python tools/check-link.py <AstraPlugins checkout>`: names on the link match the game's plugin. Pass: exit 0.
3. `dotnet run --project ../astra-bepinex/tools/check-game-members -- check "<Game>_Data/Managed" members.tsv`. Pass: exit 0, no `FAIL`; look at each `WARN`. It reads the game's files and does not start it. Repeat after a game update.
4. `tools/make-astra-gi.sh`, then `gi-probe check` on the zip, with the flags its `.github/workflows/release.yml` uses. Pass: exit 0 from both.
5. `tools/MockLink`, where it exists, stands in for Astra, but the game still has to run: that is the next section.

## Only inside a game

Drawing, light, input, following and game events are proved by a run, never by a build. Games start only in your turn: ask the `tg-relay` session for the screen slot and the profile, and tell it when you finish. No slot: report "not tried in a game".

Behaviour common to all games (anything in `src/` that an integration does not override) is tried in **every** game that has an integration, not in one. List each game with its result.

In `BepInEx/LogOutput.log` of the game's profile, a pass is:
- `connected to Astra on 127.0.0.1:<port>`;
- `integration '...' for ... is in charge`, and no `is switched off`;
- `her: on screen (...)` with a `drawn N times` that grows. [Reporting a game that does not work](../../../CONTRIBUTING.md#reporting-a-game-that-does-not-work) explains the other variants;
- no `Astra cannot be drawn in this game`, no exception that repeats.

Then the changed behaviour itself, in a screenshot or a short clip: [test it in the game](../../../docs/WRITE-AN-INTEGRATION.md) (section 7) says what to try.

## When a person has to look

- **Yes, once, after everything above is green**: her look, animation, size or place on screen, a new on-screen text or key, a trade-off between two behaviours. Bring the picture and one question.
- **No**: refactors, fixes proved by a test or a log line, documents, tools, versions of dependencies. Decide and write what you ran in the pull request.
