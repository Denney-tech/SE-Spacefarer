# Spacefarer: working instructions

A Space Engineers 1 ModAPI mod plus optional plugins (`Plugin/`: Pulsar client, Magnetar server) for RPG-style
character progression and modular gear. Started 2026-12-10 as a separate mod from Hired Hands
(`~/Projects/SE-Mercenaries`), which will use its API for crew gear later.
Research: .claude/docs/research.md (engine levers, Workshop prior art, the modular-gear findings and decisions).
Plan: .claude/docs/plan.md (gear first; phases and the user's decisions).

## Layout
- `Data/Scripts/Spacefarer/Core/`: pure C# with **no game types** (rules, codecs, settings). The harness and both
  plugins compile these files unchanged, so keep them C# 6 and free of `Sandbox`/`VRage` references.
- `Data/Scripts/Spacefarer/Game/`: everything that touches the game.
- `Data/Scripts/Spacefarer/RichHud/`: Rich HUD Framework's client 1.3.0.0 (MIT), vendored unchanged as its author
  asks (mods compile to separate assemblies; Rich HUD Master, Workshop 1965654081, is the runtime dependency). Never
  edit it; update by copying a newer release over it (Hired Hands carries the same copy).
- `Data/Spacefarer/Gear.xml`: the gear catalogue (Spacefarer's own format, `Core/GearCatalogXml.cs`). The
  `Data/*_Spacefarer*.sbc` files are generated from it and `Core/BuffTables.cs` by `tools/gen`: edit those, rerun the
  generator, never edit the .sbc files. `Data/Spacefarer/Skins.xml` (the game's character skins) is generated too, from
  the game's Content; rerun the generator after a game update.
- `tools/armour/build.py`, `tools/bodies/build.py`: the art tools (Blender 4.5 with SEUT; usage in each docstring).
  Run them with SE Character Viewer's Python, which takes their shots. Output goes to their `out/` (not committed).
  MPFB runs with `--factory-startup`, SEUT runs without it (it needs the user's add-on settings); never save the
  user's Blender preferences.
- `Plugin/`: CometWorks server-plugin-template layout (`ClientPlugin`, `ServerPlugin`, `Shared`); read
  `Plugin/README.md`. Its descriptors list `Data/Scripts/Spacefarer/Core` as a source directory.

## Gates: run before handing over a change
```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File tools\preflight\Compile-ModScripts.ps1   # compile vs Bin64
dotnet build tools\mdk2\Spacefarer.Mdk.csproj -c Release --no-incremental                        # whitelist + lint
dotnet run -c Release --project tools\harness\Spacefarer.Harness.csproj                          # exit = failed checks
dotnet run -c Release --project tools\gen\Spacefarer.Gen.csproj -- --check                       # generated .sbc current
dotnet build Plugin\SpacefarerPlugin.sln -c Release                                              # when Plugin/ or Core changes
```
CA1016 (assembly version) on the MDK2 project is expected. When game-facing behaviour changes, also run the scenarios
inside the real dedicated server (no game may be running; a few minutes):
`pwsh -File tools\scenarios\Run-Scenarios.ps1 [-Only NAME] [-Keep]` (exit code = failed scenarios, 100 = run failed).
The game compiles the mod into its own assembly, so scenarios reach it by reflection (`tools/scenarios/ModHooks.cs`).

## Rules
- **The mod must work without the plugins** (user, 2026-12-10): it uses only the levers a mod has, still tracks every
  stat and upgrade, and labels the ones that need a plugin.
- **Multiplayer first:** anything the game predicts on the controlling client (movement, jetpack) changes on that
  client too, through the synced buff levels or the client plugin, never on the server alone.
- C# 6 only in `Data/Scripts` (the game's compiler); `#pragma warning` is banned by the whitelist.
- Indent with tabs (`.editorconfig`); Keen's lint wins, fix warnings only on touched code.
- Runtime checks only through SE Offline-Server scenarios (`~/Projects/SE-Offline-Server`); the user does all
  in-game testing. Pattern: Hired Hands' `tools/scenarios`.
- Never copy code from Workshop mods (Suit Up!, Custom Suits Mod and others state no licence); learn from them only.
- **Git:** work on a branch and open a pull request into `main`; the user merges. `main` is protected (PR required,
  no force pushes or deletion, admins included), so nothing can be pushed to it directly.
