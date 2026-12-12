# RPG-style crew and players (research, 2026-12-10)

The question (user, 2026-12-10): how far Space Engineers allows character progression and customization for crew and
for players, and how much work a full RPG would be. Game code: decompiled 1.211.017 (`~/.se-dev/game-code`). Workshop
survey: 2026-12-10, from item details only (the MCP returns no comments, so "working today" rests on update dates and
subscriber counts). The idea in the plan: `.claude/docs/crew-roles-plan.md`, "RPG-style crew".

## What the game already has

- **Survival Buffs** (1.207; world option `EnableSurvivalBuffs`, on by default, off in creative). Five component
  types on the player's character container (`EntityContainers.sbc:106-111`, `129-134`), defined in
  `EntityComponents.sbc:3974-4070`:
  - MaxHealth 100 to 150, Welding and Grinding speed ×1.0 to ×1.5, Movement speed ×1.0 to ×1.2, Oxygen use ×1.0 to
    ×0.5;
  - one level per 2,700 s alive (`ProgressionTime`), checked every 100 frames on the server
    (`MySurvivalBuffsProgression.UpdateAfterSimulation100`); progress stops while the player is offline; death resets
    everything.
  - **The tables are data.** `MaxLevel` is the length of the definition's `StatValuePerLevel` minus one
    (`MySurvivalBuffBase.cs:59-68`), so a mod can define its own buff subtypes with longer tables and other ranges,
    and attach them to its own character containers.
  - **Levels can be set from a mod script.** `IMySurvivalBuff.Level` is settable (ModAPI, `Sandbox.Common`), and so is
    `ProgressionTime`. The level is a `Sync<int>` from the server, and `ApplyBuff` runs on every machine when it
    changes (`MySurvivalBuffBase.cs:42,102,171`), so movement speed set this way is safe in multiplayer.
  - **The MaxHealth buff writes an absolute maximum** (`MyMaxHealthBuff.ApplyBuff`): on our 150 and 200 health suits
    the vanilla table would overwrite their health. Our containers carry no buffs today; an RPG layer would need its
    own tables per suit.
  - Only these five types exist. A new kind of buff is new C# (a component class in a plugin).
- **Research** (`MySessionComponentResearch`): block unlocks per identity, synced. `UnlockResearchDirect`,
  `LockResearch` and `CanUse` exist, but the class is not on the mod whitelist: plugin only.
- **Food effects:** consumables carry timed stat changes in data (`PhysicalItems_Food.sbc`). Already used by Survival.
- **Wardrobe:** the medical room lets players pick any character definition marked `UsableByPlayer` and `Public`,
  with a colour. Mods add characters in data.
- **Skins:** asset modifiers per body part. Steam-inventory gated for players (`MyAssetModifierComponent`), ungated
  for NPCs (`MyNpcAssetModifierComponent`, already used for crew looks; `.claude/docs/crew-skins-research.md`).
- **Nothing else:** no experience, levels, perks, classes, equipment slots or armour items. Reputation is per player
  and faction (ModAPI), and achievements are Steam's.

## Levers, by who can pull them

| Want | Mechanism | Data | Mod script | Plugin |
|---|---|---|---|---|
| Max health | buff table, or `MyEntityStat.SetMaxValue` (synced) | yes | yes | yes |
| Move speed up | Movement buff level; `MyCharacter.MovementSpeedMultiplier` | table | via buff level | field, but client prediction must match |
| Move speed down | `IMyCharacter.SetCharacterSpeedDebuff` (−1..0, only with hunger on) | | yes | yes |
| Weld and grind speed | Welding and Grinding buff levels | table | via buff level | yes |
| Oxygen use | Oxygen buff level | table | via buff level | yes |
| Damage resistance | `IMyCharacter.CharacterGeneralDamageModifier` (saved); `RegisterBeforeDamageHandler` by damage type and attacker | | yes | yes |
| Carry capacity | `MyInventory.MaxVolume` setter (client UI refresh unchecked) | | yes | yes |
| New stats (morale, stamina, skill points) | `Stats.sbc` plus a `MyStatLogic` script named in the stat component; server-run, synced, HUD bar by `GuiDef` or `IMyHudStat` | yes | yes | yes |
| Jetpack thrust and fuel, tank sizes, sprint, jump, crouch | definition only | new suit | no | `ChangeModelAndColor` to another suit, or Harmony per character |
| Drill speed and yield | item definition plus a world multiplier | new item | no | Harmony |
| Bot aim | `MyHumanoidBotDefinition.AdditionalAimErrorAngle` per bot definition | per tier | no | per bot |
| Block unlocks | research per identity | groups | no | yes |
| Model or outfit change | `MyCharacter.ChangeModelAndColor` keeps identity, position and stat ratios, and re-inits inventory from the saved builder | | no (not ModAPI, `MyCharacter` not whitelisted) | yes, for bots too (unchecked: whether `EntityId` stays) |
| Screens | mission screen, notifications, chat, terminal controls, Rich HUD (ours) | | yes | full `MyGuiScreen` |

What our crew do through the plugin's own actions has no engine limit at all: cooking time, growth and yield,
forage, haggling, trips per run, medkits, healing and morale are our code. Most crew "skills" are numbers we already
own, and the tiers already set them.

## Workshop prior art (2026-12-10)

- **Nobody does XP, levels, skill trees, classes or attribute points**, for players or for bots. Searches for RPG,
  perks and levels found launchers and old test worlds. SkillTree (3795190769, 2 subscribers, no description) is
  unproven.
- **Closest:** Scientific Progress (3665099597, 1.5k, 2026-08): gathering science unlocks blocks, player buffs and
  credits, with a Text HUD progress screen.
- **Suits as classes:** Sektan's suits (Worker 647256866 and others, 2021-22) and More engineer characters
  (2028943594, 10k, 2025-09): static stats chosen at the medical room.
- **Suit items:** Suit Up! (3347558402, 2.4k, 2025-04, beta, not multiplayer, clashes with AiEnabled); Space Suit
  Powerbank (3365172783, 12k, 2026-04); Character Shield (3549360097, 2025-09); Custom Suits Mod (3105594016, 11k,
  cosmetic parts).
- **Block tech trees:** Block Progression (2260878270), AQD Vanilla Tech Tree (2307652535), Vanilla Research Tree
  Reworked (3587393284), Progression Overhaul (3791431073). Blocks only.
- **Crew mods** (AiEnabled, Controllable Crew, Living Crews, Crew Enabled, MyCrew): roles at most, no growth.
- **Plugins:** PluginHub and MagnetarHub have only cosmetic and comfort character plugins.

## Hardest limits

1. Jetpack, tanks, sprint and jump are per definition. Per character they need a suit swap (plugin) or Harmony
   patches. Players run their movement on their own client, so a speed change outside the buff system needs the
   client plugin on every player's machine, not only Magnetar on the server.
2. The buff system is the only multiplayer-safe speed and tool-speed lever, and it needs `EnableSurvivalBuffs` on.
   It has five fixed kinds. To drive it from experience, the RPG sets `ProgressionTime` out of reach and sets
   `Level` itself; that replaces Keen's time-alive buffs for whoever takes part.
3. No equipment slots. Gear is what a character carries (tools, kits) plus the suit it wears. Armour is a damage
   modifier, not an item.
4. A mod gets no screens of its own; Rich HUD carries any skills or character screen.
5. Research unlocks are plugin only.

## How much work

- **A. Crew RPG on the levers above** (the plan's idea): starting stats, skills and affinities per hire, experience
  spent on skills, gear and suits, models within a kind. Skills drive our own action numbers, damage modifier,
  carry, health and buff tables per suit; outfits change through `ChangeModelAndColor` in the plugin. Large but
  contained: a new `Core` model (stats, skills, growth caps, costs) replacing tiers inside each role, record and
  assignment fields, the hire offer and crew screen, plugin actions reading skills, and suit-swap scenarios. Wages,
  experience and promotion (Phase 15) are the start. Roughly the size of two or three earlier phases.
- **B. Players on the same model (lite):** players earn experience from what the server sees (kills, welds and
  grinds through damage and build events, deliveries, contracts, survival time) and spend it on the buff levels,
  damage resistance, carry and research unlocks, with a Rich HUD character screen. Mod plus server plugin; needs
  Survival Buffs on; replaces Keen's time buffs for players who opt in. Large: new sources of experience, balance,
  multiplayer saving per Steam id, and a UI. About as big as A.
- **C. A full RPG:** equipment slots, per-character jetpack and suit stats, perks that change mechanics, classes,
  quests and dialogue. Needs Harmony patches across movement, jetpack, oxygen and tools, with the client plugin on
  every player's machine for movement, plus new UI. Very large and fragile across game updates; much of it fights
  the engine rather than using it.

## Modular gear (research, 2026-12-10)

The user's aim: equip modular gear (clothes, armour, helmet, boots, gloves or gauntlets, jetpack or backpack, and so
on) and upgrade each part. Suit Up! looked like a start, so it was read along with Custom Suits Mod (both downloaded
without subscribing; neither states a licence, and we copy no code).

### Suit Up! (3347558402): a dead end
- A suit is an item in the inventory: the first suit item found decides the character model. Three items (space
  suit, survival suit with one thruster, oxygen mask), eight character definitions (male and female of four suits),
  one 340-line script (`SuitUp.cs`).
- Every tick, for every player, it compares the model with the inventory. On a mismatch it rebuilds the character
  from a copy of its builder, closes the old one and puts the player in the new one. It forces helmet and lights
  off and limits jetpack axes by rewriting the movement input.
- It has no sync, no saved state and no API. Rebuilding the controlled character from a session component is why
  it breaks multiplayer; bots (AiEnabled's) have no suit item, so it would put them in its no-suit model (inferred).
- What it shows: a definition per combination does not scale to separate parts, and rebuilding characters breaks
  bots and multiplayer. The useful idea is the item as the state.

### Custom Suits Mod (3105594016): the right pattern for visuals
- Cosmetic parts only (54 parts, 16 models: hats, chest, hip and shoulder armour, glasses), picked in a Rich HUD menu
  (`/suit`), coloured one by one.
- Each part is a plain `MyEntity` (not synced, not saved) that a mod script moves every frame to
  `BoneAbsoluteTransforms[bone] × character matrix`, reaching the bones by casting to `MySkinnedEntity`
  (`CharacterPartsComponent.cs:111,237`). So bone-following works from a mod script, on every client, with no
  plugin. Parts hide in first person and reset when the model changes.
- Multiplayer: each client sends its part list to the server, which checks the ids, keeps them by identity and
  broadcasts them; joining clients ask. Choices are saved client-side. Other mods add parts with their own XML.
- Weak spots: purely cosmetic; keyed by owner identity, so every character an identity owns looks the same (a
  "replay" switch makes it per character); one ask-for-data message per character on spawn, bots included; no
  code API.

### What the engine gives a gear system
- **Visuals, three layers:**
  - **Texture sets per slot.** An asset modifier set lists only the materials it changes, by slot: suit (Arms,
    RightArm, Gear, Cloth, Emissive, Backpack), helmet (Head, Astronaut_head, Spacesuit_hood), gloves (LeftGlove,
    RightGlove), boots (Boots). Sets mix freely, and a mod defines its own in data with its own textures. Crew wear
    them through the ungated NPC component (already used). For players the Steam check runs on every client
    (`ApplyAssetModifierInternal`), so a server can't grant one; a mod script can set `Render.TextureChanges` on each
    client itself and sync the choice.
  - **Attached models on bones** (armour plates, packs, helmets over the head), as Custom Suits does: mod script on
    every client, one matrix per part per frame.
  - **A suit class** as a character definition, for what textures and plates can't change (silhouette, tanks,
    thrust). Crew switch with `ChangeModelAndColor` from the server plugin. For players that call must come from the
    controlling client, so a switch is the medical room's wardrobe or a client plugin. It rebuilds the character
    and gives it a new entity id.
- **Stats per part,** summed over what is worn and applied through the levers in the table above:
  - mod script: health, move speed, welding, grinding and oxygen use (buff levels with our own tables), armour by
    damage type (damage handlers), carry (`MaxVolume`), radiation immunity (a stat);
  - server plugin: jetpack thrust and fuel use (`MyCharacterJetpackComponent` fields), tank capacities
    (`MyCharacterOxygenComponent`), suit energy. Enough for crew, since the server moves bots;
  - players' jetpack and movement outside the buffs run on their own client: a client plugin on every player's
    machine, or a suit class from the wardrobe.
  - Jump is a fixed impulse (`JumpForce` is unused); fall damage and temperature are server-side.
- **Parts as items:** one item subtype per part and level (`Helmet_Mk1` to `Mk5`) is plain data, and upgrading is
  an assembler blueprint that takes the previous level plus components. Per-item data such as durability is not
  visible to mod scripts (`UniqueId` and `DurabilityHP` exist on the builder only): a plugin, or no durability.
  Equipping can be our own screen (Rich HUD) or using the item (`IMyPlayerCollection.ItemConsumed` fires for
  consumables).
- **Saving and respawn:** a new character after death has fresh components (no buffs, storage or skins); only the
  identity and its model name carry over. Worn gear belongs in a record keyed by identity, re-applied from the
  `PlayerSpawned` hook on the server, with each client redoing its own visuals. Whether worn gear drops on the
  corpse is a design choice.

### Extend or build
- **Suit Up!:** nothing to extend. Its approach is the one that doesn't scale, it has no API or licence, and it
  breaks multiplayer and bots. At most, recognise its items and keep it off our crew.
- **Custom Suits Mod:** its visual pattern is sound and multiplayer-aware, but it has no stats, no items, no API
  and no licence, so we can't build on its code. Coexisting is fine; matching its part XML format would let one set
  of models serve both.
- **Build our own:** slots, part items by level, stats summed onto the levers, visuals in the three layers, and a
  Rich HUD gear screen. Crew get everything with the server plugin we already ship. Players get everything except
  jetpack and movement beyond the buffs, which needs a client plugin or a wardrobe suit class.
- **The real cost is art:** every visible part is a model or texture set per level (Blender and the SE export
  tools), on top of the code.

### Decisions (user, 2026-12-10)
- **A separate RPG mod with its own plugins** (client and server), not part of Hired Hands. It offers an API, and
  Hired Hands crew wear its gear later: the Hired Hands side waits until the RPG mod exists.
- **Works without its plugins** on the safe levers (buffs, armour, carry, suit classes). It still tracks every stat
  and upgrade, and labels the ones that have no effect until the plugin is enabled.
- **Next:** set up the RPG mod and plugins, and plan them. Set up the same day: Spacefarer
  (`~/Projects/SE-Spacefarer`, private repo Denney-tech/SE-Spacefarer, MIT).
- **Plan decisions (user, 2026-12-10):**
  - **Gear first:** slots, part items with levels, stats on the levers, a gear screen. Experience and skills come in a
    later phase.
  - **Death:** a world setting decides whether worn gear drops on the body or stays with the player.
  - **Visuals:** texture sets and attached models both, from the start.
  - **Survival Buffs:** gear replaces the game's time-alive buffs.
  - **Steam skins are gear with RPG stats.** Bots can wear any skin once they have acquired its gear item in game,
    like any other gear. Players must acquire the gear item too, and can wear it only if they own the skin the usual
    way (DLC or Unknown Signals); the mod never unlocks a Steam skin. Gear new to the mod is free, or unlocked through
    the mod's own progression.
  - **Rendering characters offline:** render the character model as the game would, the way SE Generator renders
    grids from SE Offline's dumps, with the Spacefarer mod and plugin mounted for end-to-end tests. It pairs later
    with SE Generator's crew complement, which could place character models on grids (viewer only).

Unchecked, for a scenario before building: `ChangeModelAndColor` on a crew bot (id, inventory, tools), and whether
a client sees a changed `MaxVolume`. Buff levels on bot bodies and with the world option off were checked in
Spacefarer's phase 1 (plan.md, "Phase 1 findings").

## Steam skins as gear (research, 2026-12-10)
- **Vanilla flow:** the customization screen (`MyGuiScreenLoadInventory.UseItem`) sends Steam-signed check data
  (`MyGameService.GetItemsCheckData`) through `MyAssetModifierComponent.TryAddAssetModifier(byte[])`; the server
  relays it and every client verifies it (`CheckItemData`) before drawing. A dedicated server never applies skins and
  keeps the list empty for players. The choice is saved on the player's PC (`ActiveInventory.sbl`) and re-sent at
  every spawn; other clients ask the owner to resend (`RefreshAssetModifiers`, `SendSkinData`).
- **Mod script:** the asset-modifier components are reachable (`Sandbox.Game.EntityComponents`), and a client can read
  which sets the game applied to a character. `MyGameService` is not whitelisted: a mod can't query ownership or
  produce check data, so it can't prove ownership to the server. A client's report is spoofable.
- **Server plugin:** a dedicated server can verify the signed data (`MySteamInventoryServer.CheckItemData`), as
  vanilla does for block armour skins (`MySessionComponentGameInventory`, which caches only Armor and Block slots).
  Gaps: it doesn't check the blob's owner (replay), and crossplay data is unsigned.
- **Client plugin:** can read the real inventory and produce check data, so a gear screen can apply an owned skin.
- **Catalogue** (`Content/DataPlatform/InventoryItems.json`, `AssetModifiers.sbc`): 50 character sets, 194 pieces.
  43 full sets (Suit, Helmet, Gloves, Boots plus Rifle, Welder, Grinder, Drill skins); Assault, PartyTux, Scavenger,
  Tuxedo and VeteranMarkII without tools; Robot and Shark helmets only. Rarity by set: common 5, uncommon 10, unusual
  8, rare 10, exceptional 17. DLC sets (promo bundles `owns:APP` in that file, checked 2026-12-11; this corrects an
  earlier list that had Frozen, Disco and Glamour): Golden (Deluxe Edition 573160), Chef, Proper, Retro, Ghillie (Style
  Pack 1084680), Miner, Soldier (Economy 1135960), Scavenger (Scrap Race), Assault (Warfare 1), Shark (Warfare 2), Robot
  (Automatons), Veteran, Halloween ("Ghost") and PartyTux (Anniversary 2569770), Tuxedo (every owner of the game,
  244850); VeteranMarkII from an achievement; the rest from Unknown Signals drops or trading. Promos for apps that
  aren't SE DLCs (546010 Keen's own, 333950 Medieval Engineers) give nothing the game's DLC call can check.
- **The game's DLC check** (`MySessionComponentDLC.HasDLC`, ModAPI `HasDLC(appId, steamId)`): the local Steam DLC list
  for this machine's player; on a dedicated server Steam's licence check (`GameServer.UserHasLicenseForApp`), cached per
  client; on a hosted game it counts every joined player as owning every DLC (the game's own behaviour, so Spacefarer's
  too).
- **Bots:** `MyNpcAssetModifierComponent.TryAddAssetModifier` applies any set with no check, syncs and saves; it can't
  remove one (the list only grows).
- **Offline rendering** (same day): SE Offline dumps no characters yet, but `MyModel` has bones, four indices and
  weights per vertex, and animation clips. SE Generator's viewer (three.js, `generator/web/app.js` `gameMaterial`,
  `gameShader`; `textures.py`; `shot.py`) is the pattern to reproduce. Proposal and order in plan.md.
