# Plan: Spacefarer, modular gear first (2026-12-10)

Research and the user's decisions: `.claude/docs/research.md`. This plan covers the first version (gear); experience
and skills are a later phase. Items marked **Open** wait on the user.

## Goal
Players and NPC bots equip separate gear parts, each with a level that can be upgraded. Each part changes stats
and looks. The game's own Steam skins are gear too. The mod works alone on the levers a mod has; the plugins add the
rest. Other mods (Hired Hands first) give gear to their bots through an API.

## Engine facts the plan rests on (details in research.md)
- **Stat levers.** The mod can change health, movement speed, welding and grinding speed and oxygen use (Survival
  Buff levels, synced), armour by damage type (damage handlers), carry (`MaxVolume`) and radiation (stats). The
  server plugin can change jetpack thrust and fuel, tank sizes and suit energy (component fields). For players,
  movement and jetpack beyond the buffs also need the client plugin, because the game predicts them on the
  player's machine.
- **Looks.** An asset-modifier set changes only the materials it lists: suit, helmet, gloves, boots. A mod defines
  its own sets in data. Bots wear any set through the NPC component (no ownership check, no removal). A player's
  sets are checked against Steam on every client, so for our own sets the mod draws them on each client itself
  (`Render.TextureChanges`) and syncs the choice. Attached models follow bones from a mod script on each client
  (Custom Suits Mod's pattern, through `MySkinnedEntity`).
- **Steam skins.** 50 character sets (194 pieces; 43 full sets with Suit, Helmet, Gloves and Boots, plus 172 tool
  skins). Each Steam item names its `asset_modifier_id`. A dedicated server can verify a player's signed Steam
  inventory data with a plugin (`MySteamInventoryServer.CheckItemData`, as vanilla does for armour skins); a mod
  cannot prove ownership.
- **Survival Buffs.** The tables are data, of any length; `Level` and `ProgressionTime` are settable from a mod and
  synced. The MaxHealth buff writes an absolute maximum.
- **Respawn** builds a fresh character: worn gear lives in the body's equipment inventory (below), and with
  `GearOnDeath` Keep in a record by identity until the next body appears.

## Design

### Slots and parts
- **Slots** (user, 2026-12-10): Helmet, Suit, Gloves, Boots (texture slots), Armour and Pack (attached models),
  plus tool skins as gear (welder, grinder, drill, rifle) with tool stats.
- **Pack items** (user, 2026-12-12): the one Pack slot takes jetpacks (thrust, type), storage backpacks (carry
  volume) and combined jetpack-and-storage items. With no jetpack worn the mod keeps the game's jetpack off
  (`IMyControllableEntity.EnabledThrusts`/`SwitchThrusts`, on the server and the controlling client) and the armour
  carries no thruster housings.
- **Parts:** each part is a physical item, one subtype per level (`SF_Helmet_Mk1` to `Mk5`), so the level is plain
  data and needs no per-item storage. A part definition (Spacefarer's own XML, read by Core) gives its slot, level,
  stats, look (asset-modifier set or model, bone, offset) and whether each stat needs a plugin.
- **Upgrades:** an assembler blueprint turns a part plus components into the next level.
- **Acquiring** (user, 2026-12-10): assembler crafting in the first version. Later: station stores, loot, and a
  gear fabricator block (an assembler that makes only gear). Parts new to the mod are free to craft or unlocked by
  the mod's own progression later; Steam-skin parts are acquired the same way as any other part.

### Stats
- `Core/GearStats` sums the worn parts into one stat sheet; `Core/Levers` turns it into lever values: buff levels,
  damage modifiers by type, carry volume, and the plugin-only values (jetpack, tanks, suit energy, movement).
- Tool-skin stats apply while that tool is in hand: welding and grinding through the buff levels (the mod), drill
  and rifle stats through the plugin.
- Each stat carries a flag for whether it needs a plugin; the gear screen labels those "no effect without the
  plugin" when the plugin isn't answering.
- **Buffs** (settled in phase 1): gear replaces the game's time-alive buffs. Spacefarer overrides the five vanilla
  buff definitions (subtype `Default`, generated from `Core/BuffTables.cs`) with longer tables and sets
  `ProgressionTime` to `int.MaxValue`, so the level comes only from gear. Level 0 is the game's own value, so a
  character nobody dresses is unchanged; each table rises from neutral and then falls below it, which gives
  penalties (heavy armour slows). Only the player containers carry buffs, so overriding affects nobody else.
- **Phase 1 findings** (SE Offline-Server scenarios, 2026-12-10, `tools/scenarios/BuffScenarios.cs`):
  - The override loads, no level moves by itself, setting a level applies the table's value at once, and levels
    are saved with the body. Levels a character earned under the game's own tables would mean something else in
    ours, so the server sets every character's levels from its gear as it enters the world (`Game/GearBuffs`;
    level 0 until phase 2 lets anyone wear gear).
  - **With the world option `EnableSurvivalBuffs` off,** a level change still applies, but a loaded or streamed-in
    body is not re-applied (`MySurvivalBuffBase.OnAddedToScene`): it shows the game's base values until the level
    changes. **Decision (user, 2026-12-10): require the option.** Gear's buff stats work only with Survival Buffs on;
    with it off the mod warns admins at load, and the gear screen labels those stats as having no effect. With the
    option on, the game also shows its "buffs lost" notice on death (cosmetic).
  - **Bots:** the game's NPC models carry no buffs, so for them the buff stats need the server plugin; health works
    through `SetMaxValue`, which holds. A player-model body under an NPC identity takes buff levels like a player's,
    so a mod that builds its own bot containers (Hired Hands) can add the five buffs to them.

### Steam skins as gear (decisions 2026-12-11, replacing the 2026-12-10 per-piece parts)
- **A skin is fixed per part** (user): a Helmet, Suit, Gloves or Boots part gets a skin, or none, when it is
  crafted and keeps it through upgrades. Level and skin are both in the item subtype (a mod can't store data on one
  item), so a line has one item per level and skin. Every skin the game has for the slot is offered (user); crafting
  them sits in its own assembler tab.
- **Drawing:** the mod on every client draws a worn part's skin from the game's own asset-modifier definition
  (`Render.TextureChanges`), re-applied when the game rebuilds the character's render object. Skins take the
  player's suit colour as in the base game (user). A part with no skin leaves the player's own wardrobe pick.
- **Bots** wear any skinned part they have; no check.
- **Players** may equip a skinned part only if they own the skin (user: the same proof the game uses):
  - **DLC sets** (from `DataPlatform/InventoryItems.json`, promo `owns:APP`: Warfare 1 Assault, Warfare 2 Shark,
    Automatons Robot, Scrap Race Scavenger, Economy Miner and Soldier, 2569770 Veteran, Halloween and PartyTux, and
    others): `MyAPIGateway.DLC.HasDLC(app, steamId)` on the server, the game's own DLC check. Works in single player
    (the local Steam DLC list) and on servers (the list each client sends at join).
  - **Other sets** (Unknown Signals drops and trades, Golden, Medieval): proven by Steam-signed data, which the game
    produces only when the player picks the skin in the medical room's wardrobe (sent to the server, re-sent at each
    spawn for worn skins). Every machine with Steam verifies it before drawing (`ApplyAssetModifierInternal`).
    - **Single player and listen hosts:** the host's own game verifies it; the mod there reads the sets the game
      applied. Verified without a plugin.
    - **Dedicated servers** relay the data unchecked. The server plugin verifies it with Steam's game-server
      inventory, as the game does for block skins (`MySessionComponentGameInventory`, `MySteamInventoryServer`), and
      binds it to the sender with `CheckResultSteamID`, which the game skips (phase 6). **Without the plugin,
      non-DLC skinned parts can't be equipped by players there** (user).
    - A verified skin is remembered for the identity for `SkinMemoryHours` (default 24 real hours); wearing it in
      the wardrobe again renews it. The gear screen shows when each lapses.
    - **Proof per equip with the client plugin** (user, 2026-12-11): a mod can't make the game sign data (Steam is
      `MyGameService`; `MyCharacter.RefreshAssetModifiers` isn't whitelisted and signs only skins worn from the
      wardrobe). The client plugin asks Steam for that skin's signed data on every equip and sends it with the
      request; the server plugin verifies it on dedicated servers, the host's client plugin on listen hosts and in
      single player. Without the client plugin, the wardrobe proof above applies.
  - A refused part stays unequipped. Each client rewrites the skinned parts' descriptions at load, so the inventory
    tooltip says why for that player (the game's own `GetRequiredDLCTooltip` wording for DLCs).
- **Later** (user, 2026-12-11): rarer skins only at higher tiers (a rare skin always the more valuable part), small
  level markers or recoloured glow on texture-slot parts, and a fair way to earn Steam items other than Unknown
  Signals.
- **Stats** (user, 2026-12-10): themed stats per set (Hazmat radiation, Frozen cold, Miner drilling, Soldier
  armour), a set bonus for wearing a full set, and a rarity bonus.
- **Cosmetic overrides** (user, 2026-12-10): sets with no theme to draw stats from (for example Tuxedo, Rainbow,
  PartyTux) are looks only, and can override how any worn part looks in its slot: Veteran stats with a Tuxedo look.
  Players need the override's skin verified as well.

### Equipment inventory (user, 2026-12-10)
- Worn gear lives in a dedicated **equipment inventory** on the body, next to its own; taking a part off puts it back
  in the body's own inventory. Players see both in the game's inventory screen and drag parts in to wear them.
- **Engine facts** (decompiled 1.211; `EquipmentInventoryResearch` scenario, 2026-12-10):
  - The mod builds it with the game's component factory (`MyComponentFactory`, from `MyObjectBuilder_InventoryAggregate`
    and `MyObjectBuilder_Inventory`; the inventory classes themselves aren't whitelisted). Adding the aggregate wraps
    the body's inventory, which stays inventory 0, so pickups, building and other mods' `GetInventory()` are unchanged.
  - The server makes a replicable for the new inventory; a client binds it by owner and index, so every client adds
    the same inventory to its copy of the body (multiplayer: the user checks in game).
  - Saved and reloaded with the body; a model change (the wardrobe) keeps it. Its id isn't kept, so it is known by
    index 1. Volume and item count are scaled by the world's inventory multiplier. Worn parts add no body mass.
  - The inventory can't filter items: the server moves anything that isn't a part, extra copies and the part a new
    one replaced back into the body's inventory.
  - **Death:** the game's `CharacterDied` event runs before it spawns its bags; with the aggregate, each non-empty
    inventory becomes its own bag at once (vanilla spawns one bag at death too).

### Death and respawn
- World setting `GearOnDeath`: `Drop` (worn parts go into the body's inventory) or `Keep` (they stay on the
  identity and are re-worn at respawn). Default `Drop` (user, 2026-12-10).
- **Drop:** the equipment inventory becomes its own bag beside the body's. **Keep:** on `CharacterDied` the server
  takes the parts out into a record by identity (world storage), and puts them into the next body's equipment
  inventory when it appears.

### Gear screen and controls
- A Rich HUD window (Rich HUD Master as a dependency, as in Hired Hands): slots, worn parts, the stat sheet with
  plugin labels, equip and unequip from the inventory. Chat commands as a fallback. Built in phase 2b (below).

### API for other mods
- ModAPI messages on a published channel: give a part to a character, equip it, read a character's stat sheet.
  Hired Hands uses it later to dress its crew.

### Offline rendering (SE Character Viewer)
- **Built in its own project** (user, 2026-12-11): `~/Projects/SE-Character-Viewer`, not `tools/viewer/`. SE
  Offline's `dump-character` gives the mesh, bones, materials, the skins on offer and clip poses computed with the
  game's `MyCharacterBone`. The page draws them with three.js and the game's material (adapted from SE Generator's),
  with suit colour, skins, the magnetic boots' light and a time slider. `python -m charview shot` takes PNGs; the
  project's CLAUDE.md lists the commands.
- **Still to add there, when this mod needs it:** Spacefarer mounted with `--mod` so its own asset modifiers show,
  attached parts on bones, and plugins loaded. A game-computed pose through an SE Offline-Server scenario only if
  the clips disagree with the game.
- Later, viewer only: SE Generator places crew models on grids from its crew complement.

## Phases
1. **Core and data** (done 2026-12-10): slots, part definitions, stat sums, levers, settings, `Data/Spacefarer/Gear.xml`
   and `tools/gen` (C#, compiling Core) for the buff, item and blueprint SBCs. Harness checks, and the research
   scenarios above. The asset-modifier SBCs move to phase 3, with the looks they describe.
2. **Wearing gear (mod),** two pull requests (user, 2026-12-10):
   - **2a:** the equipment inventory on players' bodies (server and clients), the server's rules for it, levers
     (buffs, armour through a damage handler, carry on every machine), tool stats while the tool is in hand,
     `GearOnDeath`, chat commands (`/sf gear`, `/sf wear`, `/sf remove`), the admin warning when Survival Buffs is off.
     Scenarios on SE Offline-Server.
   - **2a findings** (SE Offline-Server, 2026-12-10, `tools/scenarios/WearingScenarios.cs`): a player's body gets
     the inventory and an NPC's doesn't; levels and carry follow what is worn; swaps, non-gear and extra copies go
     back; armour scales damage by type exactly as Core computes; Drop leaves a gear bag, Keep re-dresses the next
     body. A body rebuilt from its save keeps its entity id, so the mod replaces the closed one it tracked.
   - **Untested until the user plays it:** multiplayer (a client binding the server's equipment inventory, dragging in
     the inventory screen, carry shown on the client), tool stats in hand (no tool parts exist yet), chat commands
     through a real player.
   - **2b:** the Rich HUD gear screen on the same server requests.
   - **2b built** (2026-12-11): Rich HUD client 1.3.0.0 vendored unchanged in `Data/Scripts/Spacefarer/RichHud/`
     (as in Hired Hands); Rich HUD Master (Workshop 1965654081) becomes a required mod when published. The window
     (`Game/GearWindow`, run by `Game/GearHud`) opens on a Rich HUD bind, default **Ctrl+Alt+I** (user), or on
     `/sf gear` (user: opens the window while Rich HUD runs, chat text otherwise). It lists each slot with Remove,
     the carried parts with Wear (`Core/GearScreenModel`, 8 a page), the body's stats, and a clicked part's own
     stats. Carried parts are read on the client from the body's synced inventory; worn parts and stats come from
     the server as a `Core/GearSheet` (protocol 2 adds a reply kind), because only the server has the world's
     settings and the body's buffs. The client asks again when its synced equipment inventory or the tool in hand
     changes, and after each button. Buttons send the same Wear and Remove commands as chat, by part id and slot.
   - **Untested until the user plays it:** everything drawn (scenarios run a dedicated server without a HUD), the
     key bind and `Binds.xml`, the screen coming back after a Rich HUD reset (it registers again), and the screen
     on a hosted game (server calls) and on a remote client (messages).
3. **Looks (mod),** decisions 2026-12-11 (user):
   - **3a, Armour and Pack:** the game's own meshes kit-bashed onto bones (ribcage, collarbones, upper arms, the back
     jetpack dummy, pelvis), gaining pieces at every level, drawn by the mod on every client from the synced
     equipment inventory and painted with the suit colour. Placement is set in `Gear.xml`; `tools/gen` writes the
     matrices for SE Character Viewer so pieces are reviewed in shots before the game.
   - **3b, skinned parts:** the Steam-skin rules above (fixed skin per part, drawing, equip checks, tooltips).
   - **3a built** (2026-12-11): `Piece` entries in `Gear.xml` (`Core/GearPiece`, the placement matrix worked out once
     in Core, so the mod and the viewer use the same numbers); `Game/GearLooks` on every client places plain unsynced
     entities each frame (`Draw`) at piece x bone (`MySkinnedEntity.BoneAbsoluteTransforms`) x body, with the suit
     colour, hidden for the local body in first person. Pieces come from the game's item meshes (tanks, power cell,
     Prototech thrusters and capacitor; steel and interior plates, metal grid, Prototech panels), placed by viewer
     shots. The scenarios check the game's XML reader keeps every piece.
   - **Untested until the user plays it:** everything drawn in game (placement against the game's own bone poses,
     colour, first-person hiding, other players' bodies, bodies streaming in and out, a body changing model in the
     wardrobe), and the frame cost with many bodies.
   - **3b built** (2026-12-11): `tools/gen` writes `Data/Spacefarer/Skins.xml` from the game's Steam item list (194
     pieces; DLCs from the promo bundles, research.md), and every Helmet, Suit, Gloves and Boots line gets a part per
     skin and level (`{Line}_{Set}_Mk{N}`, 970 parts; a skin changes no stats or costs yet). They sit in four tabs
     ("Skinned helmets" and so on) that `Game/AssemblerTabs` adds at load to every block with `EliteTools`, rebuilding
     its item filter so upgrades take skinned parts in. `Game/GearLooks` paints worn skins from the game's skin
     definitions at every scan (the game re-applies wardrobe skins on its own) and gives a slot back to the wardrobe's
     pick or the model's textures when the part comes off. `GearServer` checks a part as it is put on
     (`Core/SkinRules`: DLC through the game's `HasDLC`, base-game skins always, others proven), renews proofs each
     second from the skins the game applied from the wardrobe on single player and hosted games (`Core/SkinProofs`,
     `SkinProofs.xml`; they count only where they can be made), and says why a part went back. A worn part stays when its proof or DLC goes, but a body arriving in the world (a load, a rebuilt body) has its skinned parts held (no stats, not sent back) and checked once its player is online. Clients still draw held parts, since they don't know the server's check. Each client adds an
     ownership line to the skinned items' tooltips. Scenario `SkinnedParts` checks the catalogue, tabs and refusals on
     a dedicated server.
   - **Untested until the user plays it:** the painting (textures, colour, restoring the wardrobe pick, other players'
     bodies, the game re-applying skins), the tabs in the terminal, the tooltips, the wardrobe proof on single
     player and a hosted game, and the arrival check (a loaded or rebuilt body wearing skinned parts: held until its
     player joins, then owned parts worn and refused ones returned; the scenarios stand in for the join). The gear screen doesn't show when proofs lapse yet. Known gaps, all the game's own: on a
     hosted game every joined player counts as owning every DLC, and a client can send a skin id the host owns.
   - **3c, fitted armour** (user, 2026-12-12; next after 3b): 3a's game plates are placeholders, flat sheets that
     don't follow the suit. Fitted pieces replace them (breastplates, pauldrons, vambraces or gauntlets, greaves),
     rigid and one per bone, split at the joints. They're built from each base suit's own surface around the bone,
     pushed out, thickened and trimmed, then hand-detailed (ridges, rivets, trims). Models without generated pieces
     get the vanilla suit's pieces scaled in game by their measured bone lengths (shoulder width, limb lengths). 3a's
     attachment code stays; only the `Gear.xml` piece data changes. First test case (user, 2026-12-12): an armoured
     skeleton, the `Skeleton` character from Workshop 3819335522 (Skeleton Character, already rendered in SE
     Character Viewer), fitted in viewer shots; check the mod still works then.
   - **Thrusters in the armour** (user, 2026-12-12):
     - **Housings:** the breastplate, the pauldrons and the Pack carry thruster housings. The breastplate and Pack
       enclose the game's chest and back pods, with a vent at each of a pod's 5 flames.
     - **Types:** Ion (electric, strong in space, weak in atmosphere), Hydrogen, and a high-performance O2+H2 type
       that burns both. Each is a line with tiers that differ in thrust, fuel use and flame colour.
     - **The Pack sets the type** (fuel, flame colour); armour thrusters add thrust and nozzles in the Pack's type.
     - **Only with a jetpack** (user, 2026-12-12): the armour's housings appear only while a Pack item with a jetpack
       is worn. Without one, the breastplate and pauldrons are plain plates; on the vanilla astronaut the breastplate
       still covers the chest pod (a mod can't hide it) with a closed cover. Each such piece is built in both forms.
     - **Character skins** (user, 2026-12-12; character skins only, no block-armour skins or DLC block meshes): an
       armour part gets a character skin set at crafting and keeps it, as 3b's suit parts do, with the same
       ownership checks. Skins are textures only (an asset modifier lists texture swaps per material, no models),
       and their textures are mapped to the astronaut's UVs, so the generator makes each set's armour textures
       matching its style (colours, pattern, finish) from the set's own textures.
     - **Thrusters sit on the armour** (user, 2026-12-12): on a model whose jetpack dummies stand off the body (the
       skeleton), the units sit on the armour, not out at the dummies. Their nozzles go in each piece's
       `.nozzles.json` so the client plugin can move the flames there; until then such a model's flames show in
       front of its units.
     - **Without the plugin:** flames stay at the game's pods and the armour hides its own nozzles. The thruster
       stats are tracked and labelled as needing the plugin, like the jetpack stats now.
     - **With the client plugin:** the armour shows its nozzles with their own flames. The plugin may also hide the
       pods and the pods' flames, but only when the worn armour covers every vector.
   - **Order** (user, 2026-12-12): 3c ends as the fitting tool (`tools/armour`, its own pull request, no models
     shipped). Then **3d, bodies** (MakeHuman CC0 male and female in three builds, heads, base-layer textures, viewer
     sheets); **3e, layering** (Suit slot, skinned layers, Top and Bottoms, two-form helmets, gloves and boots,
     no-suit rules and the breathing mask, jetpacks gating the armour thrusters, Pack items, swappable heads, and the
     mod-only body-hiding scenario, moved from 3d on 2026-12-12); **3f, per-skin sets** (all 48 sets, every slot and
     tier). The plugin's hiding of covered parts and its body shapes come after.
   - **3d result (2026-12-13, `tools/bodies`):**
     - **Built:** 10 bodies: male and female, slim, average and heavy, with the default head, plus the african and
       asian heads on each average build. Each is a SE character model on Keen's own astronaut rig (Mod SDK FBX,
       identical for both sexes), MPFB's weights mapped onto SE's bones, SE's texture maps, exported with SEUT under
       `Models\Characters\Spacefarer` (SEUT re-imports a character's FBX correctly only below a `Characters`
       folder). Shots and sheets come from the viewer.
     - **Test mod only for now** (user, 2026-12-13): `tools/bodies/build.py` writes the models, textures and
       definitions (clones of the vanilla astronaut of each sex) to `tools/bodies/out/mod`, which is not committed.
       The bodies ship later; their textures (about 550 MB of DDS for 12 bodies, each with its own) need cutting down
       or sharing first.
     - **Picking a body needs no plugin:** the game's Character screen (`MyGuiScreenLoadInventory`, the wardrobe)
       lists every character definition that is `Public` and `UsableByPlayer` (both default to true).
     - **Heads are tool choices** (user, 2026-12-12): a skin, hair, brows, eye colour and race mix per head, baked into
       the body until 3e's swappable heads. In 3e players swap heads and hairstyles in the mod, and men get facial
       hair too (user, 2026-12-13); the asian female keeps bob01 (over one eye) until then.
     - **Base layer** (user, 2026-12-12): athletic by default (generated top and shorts; the female top black with
       grey trim), underwear as the variant (male: the generated shorts; female: MakeHuman CC0 top and panties). The
       fabric is paintable by the suit colour. **The skin stays skin** (user, 2026-12-13): nothing is painted on it;
       the garment meshes alone are the default covering, so the skin's paint mask is empty.
     - **Safe for work** (user, 2026-12-12): men and women always keep underwear when otherwise undressed. The base
       bodies keep their anatomy; nothing is smoothed on them. Only the garments are shaped, and a slight bump through
       a top is fine.
     - **SE's joints are the suit's** (tested 2026-12-13): the clips set every bone's position as well as its
       rotation (`MyCharacterBone.SetCompleteTransform`, applied each frame by `MyAnimationControllerComponent`). A
       test model with its left knee and below moved 5 cm down sampled the Idle clip with its knee on the vanilla spot
       (SE Offline's `dump-character`), so a model can't carry its own skeleton. A natural body sits around SE's pivots.
     - **Natural fit** (user, 2026-12-13; `fit_to_se`):
       - **One scale per body,** in girth as well as length, from its legs, spine and arms against SE's (about 0.98
         male, 1.10 female). Stretching each bone along its length alone had made the bodies long and thin, the
         female's fingers most of all (up to 50% longer than her own).
       - **Shoulders:** the body's own (`BODY_SHOULDERS`, 0 = natural); SE's are about 4 cm wider on the female, and
         its collarbones start 4 cm further out on both.
       - **Fingers and feet:** their own lengths, pointing where SE's (gloves, boots) do; the wrists stay on SE's
         joints, where tools are held.
       - **Barefoot height:** SE's ankles are at boot height, so the body drops until its soles touch the floor (about
         3 cm), shorter than the booted astronaut by the soles; the forearms and hands stay put. SE's foot points
         down to the boot's toe, so each foot is first turned heel down until heel and ball sit level (3.5 degrees
         female, under 1 male).
       - **Knees stay on SE's knee** (2026-12-13): the drop shortens the thigh and lengthens the shin instead. A lowered
         knee slid forward along the level thigh when seated while the shin's slid down, and the leg folded above the
         kneecap.
       - The viewer shows no tearing in crouching, sitting, walking, waving, ladders or pointing.
       - **Hands on controls:** the knuckles stay on SE's pivots (the palm 7 to 11% longer than the body's own), so
         curled fingers close on a control's grip as the glove does; the finger joints past them keep their lengths.
     - **The goal for every pose** (user, 2026-12-13): keep MakeHuman's natural look while the pose stays aligned with
       the world and the props the character uses. Positions shift with gear: a fully suited body comes close to the
       vanilla astronaut's suit, each layer in between keeps as much of the natural look as it can.
     - **Seats** (2026-12-13): `build.py --seats` draws each body in six seats beside the vanilla astronaut of its sex
       (control seat, captain's chair, standing helm, open fighter cockpit, passenger seat, desk). The viewer's
       `--seat` places it as the game does (SE Offline's `dump-seats`: the seat model's `character` dummy, the
       seat's clip for that character, the backpack hidden where the seat hides it). Hands close on the control seat's
       and helm's sticks; on the open fighter cockpit even the vanilla glove hovers over its stick (Keen's clip), and
       ours matches it.
     - **Seat contacts, measured** (`build.py --check-seats`, `seat_blender.py`: per region, the gap straight back or
       down to the seat, the floor or the body's own thighs, in cm, 10th percentile; 2026-12-13):
       - The vanilla suit sinks into every backrest (1 to 5 cm) and cushion (2 to 9 cm). Our upper backs touch the
         backrest in all chairs but the control seat (2 cm off, male) and the desk (6 to 9 cm; the suit is 4 cm off
         there too); the lumbar gap of 2 to 9 cm is a natural back's curve.
       - Cushions differ per seat, not per body: ours sink 2 to 6 cm in the captain's chair and the open cockpit but
         float 2 to 3 cm in the control seat and at the desk and 4 to 5 cm in the passenger seat. Keen placed the hips
         at a different height in each clip for the suit, so no mesh offset fits all.
       - The passenger seat's palms rest on the thighs; ours stay 2 to 4 cm above them, as the
         suit's thick thighs filled that gap. The captain's chair leaves our feet 2 to 3 cm above the floor.
       - No vanilla clip fits a thinner body better (the candidate sitting clips tried in the passenger seat, control
         seat and desk): each one that seats the hips loses the back or the hands.
     - **Next phase, poses with props** (notes, 2026-12-13), each checked against the vanilla astronaut:
       - **Our own seat clips first** (user, 2026-12-13): `MyCockpit` maps a seat's sit animation through the sitter's
         definition (`AnimationNameToSubtypeName`, the `AnimationMappings` in Characters.sbc), so each body, and later
         each gear layer, can sit in its own clip: Keen's with the hips lowered onto the cushion, the arms solved back
         onto the controls and the palms onto the lap, checked with `--check-seats`. Needs a character-animation
         pipeline (SEUT only animates block subparts; Keen's MwmBuilder builds clips from FBX, to research).
       - the other seats (the 60 `dump-seats` lists: industrial, buggy, rover, speeder, jump seats, couches,
         toilets, the lab desk) and the lying poses (beds, bunks, the cryo pod and the lab vat);
       - standing interactions: hand tools (welder, grinder, drill), weapons and their aim, carried items, ladders,
         the jetpack's flight poses, emotes and pointing, the medical room and the survival kit;
       - held-tool alignment: tools hang on SE's hand bone, so the palm and grip must meet them as the glove does.
     - **Next phase, gear layers** (notes, 2026-12-13): the fit becomes per layer of worn gear, not one setting.
       - **Boots** restore the booted height (no drop: SE's ankle is the boot's); barefoot keeps the drop. Built in
         3e as the Booted fit, the feet keeping their own length inside the boot.
       - **Suits** move the shoulders toward SE's (`BODY_SHOULDERS` toward 1) and the bulk toward the vanilla suit;
         a suit's mesh is fitted over the body as it stands in that layer.
       - **Gloves** restore SE's finger lengths, so a gloved hand grips as the vanilla glove does.
       - **The game's model is one mesh,** so each combination of layers that moves the body is its own fitted model
         (or the client plugin's cached models, see body shapes below); the layers the mod can swap without moving
         the body are drawn over it as now.
     - **Hair:** MakeHuman's blonde tint is a shader (litsphere) that SE lacks, so tinted hair comes out grey; heads use
       hair whose own texture has the colour.
   - **3e, layering** (plan approved 2026-12-13; stage A, the tool, on `phase3e-layers`):
     - **Mod first, plugin enhances** (user, 2026-12-13): the mod works as far as it can alone; with the plugins loaded
       they improve on it, never replace it. **Mod-only:** one model per body carries every layer as alpha-masked
       parts, both fits whole (user: "whole body for mod-only"). **Plugin:** swaps real models (meshes, bones,
       animations) per worn combination; the mod ships those separate meshes too, and the plugin's presence decides
       which models a character uses.
     - **The mod's lever** (decompiled 1.211): `Render.TextureChanges` (as `GearLooks.Paint` already sets). The DX11
       renderer keeps one `MyTextureChange` per material, laid over the model's own textures (only its non-null
       slots), and a new change for a material replaces its previous one whole; a material left out of the next
       dictionary keeps its last change (only a null dictionary clears all). So the mod sends one entry per layer
       material every time: skin slots and mask together, black to hide; a mask left null brings back the model's
       own. An alphamask counts only on `ALPHA_MASKED` techniques (`ALPHA_MASKED_SINGLE_SIDED` keeps back-face
       culling). Materials are keyed by name, textures and technique, so every body model uses the same names.
     - **Model layout** (`export_blender.py`, `OUT/NAME_layers.json`): materials `SF_<Layer>_<Fit>_<Part>`:
       `Body` (Neck, Torso, Arms, Hands, Legs, Feet), `Head<Look>` (Skin, Eyes, Brows, Lashes), `Hair` (by style),
       `Base` (Top, Shorts), `Suit` (Keen's astronaut mesh and visor glass on his own textures, his material names
       kept so the game's skins map onto them; fit Booted). Fits: Barefoot (the 3 cm drop) and Booted (`BODY_FIT`:
       no drop, the feet along SE's inside the boots). The barefoot body, own head, hair and base layer show by
       default; the rest carry a black mask, and the manifest names the mask that shows each. An other head is the
       other look's head region set on the body's neck (3 vertex rings blend it in), on the body's skin texture.
       About 50k vertices a body, 60k with a second head (`ALT_LOOKS`: male and female average).
     - **Sheets:** `build.py --layers` draws each body in the combinations the rules will produce, with the changes
       the mod would send (barefoot base; base with Keen's boots and gloves; suit; suit without helmet; other head),
       beside the vanilla astronaut on the suited rows.
     - **Keen's suit parts:** `Head` is the helmet shell with the visor glass (his game model merges them; the glass
       has its own bone for the helmet's animation), `Boots` only the shoe (the shaft is the suit's legs), the gloves
       end at a cuff. Plain (unsealed) boots and gloves are stage C.
     - **Hair under helmets** (user, 2026-12-13): nothing is hidden under a helmet. Each long hairstyle gets a short,
       cut variant of the same style that the mod shows silently while a helmet (and suit) is worn; short styles
       need none, and long beards get the same treatment. A helmet without a suit may clip less, by its design. The
       first sheets showed the ponytail out of the helmet's back where a seat hides the backpack.
     - **Neck under the helmet** (user, 2026-12-13: adjust the helmet rather than the body): Keen binds helmet and neck
       seal wholly to the head over no neck; ours bends with the neck bones, so with the head tipped back (ladder)
       the throat showed under the rim, in front of the collar. Now the helmet's lower rim follows our neck within
       8 cm of it (head-bound past 12 cm; `RIM_FULL`, `RIM_NONE`), leaving a sliver on the ladder's first frames;
       and the jaw follows the head (`JAW_BLEND`; MPFB's blend let the chin lag the head by 2 cm, now 0.6).
     - **Stages:** A, the tool (layout, sheets, `--check-layers`; the user judges the sheets before any in-game test).
       B, the mod shows layers: `Core/LayerRules.cs` (worn slots -> shown materials), `GearLooks` merges the masks
       into Paint's dictionary, the masks ship; the user tests in game (shadows, first person, other players, frame
       cost); plugin: hidden parts switched off (`UpdateModelProperties`). C, rules: Top and Bottoms slots, two-form
       helmets, gloves and boots, no suit keeps the helmet open (`SwitchHelmet`), the breathing mask (researched
       first), Pack items keeping the jetpack off (`SwitchThrusts`), scenarios. D, heads, hairstyles and men's facial
       hair (a CC0 source first), saved by identity, the skin's tone following the head. Pull requests: A alone (tool
       only), B and C together, D alone.
   - **Gear by skin and suit** (user, 2026-12-12; this widens 3c):
     - **A unique set per skin:** each of the 48 character skins gets its own meshes for every slot, shaped to its
       theme and to each item's purpose (stat themes and cosmetic sets alike), growing with the tier.
     - **Suit slot:** every other slot fits the body with or without a suit, on any body (the skeleton can wear a
       suit and a helmet whose glass visor shows the skull).
     - **Helmets have two forms:** a sealed space helmet over a suit, and its headwear form without one (a
       headlamp, themed headgear).
     - **No suit:** exposed (the helmet can't seal: the body breathes the surrounding air, and vacuum and cold hurt),
       but a jetpack and tanks can still be worn. Some helmets carry a breathing-mask trait: without a suit they let
       the body breathe in a thin atmosphere, and a mask shows on the face.
     - **Base body, the "Skyrim approach"** (user, 2026-12-12): our own anatomically correct, safe-for-work male and
       female bodies from MakeHuman's CC0 core assets (since 2020 the base mesh, targets and proxies are CC0; take
       assets only from MakeHuman's own library), rigged to SE's skeleton with the astronaut's weights, offered as
       Spacefarer's characters. All gear is drawn over them: rigid pieces per bone, bending items (suits, clothes) as
       skinned layers copying the body's bone poses. The standard suit starts from Keen's astronaut suit mesh without
       its head, so the 48 skins paint it as they do now.
       - **Covered body parts:** the body is split into regions; the client plugin hides what gear covers, as the game
         hides the backpack. Without it, gear sits just outside the body. A scenario tests whether the mod alone can
         hide the whole body and draw its regions itself (and whether flames and held tools survive that).
       - **Clothes** are gear worn under suits, armour and other gear, hidden when fully covered (as by the airtight
         suit).
       - **Base layer** (never uncovered): athletic wear by default; a full bodysuit and underwear-only are variants to
         choose from. The mesh carries no explicit anatomy and the base layer always covers it.
       - **Clothes slots:** Top and Bottoms. **Gloves and Boots** work like helmets: sealed space gloves and boots
         over a suit, ordinary gloves and footwear without one.
       - **Heads** (user, 2026-12-12): MakeHuman CC0 faces and hairstyles per sex; a head is its own skinned piece on
         the body's rig, chosen without the plugin and seen by everyone.
       - **SE models have no blend shapes** (the `.mwm` format holds vertices, bone weights, LODs and no morph
         targets). The renderer's only runtime-model hook (`MyRenderProxy.AddRuntimeModel`, unused by the game) takes
         positions, normals, tangents and UVs, no bone weights, so it can't make a skinned body.
       - **Body types** (user, 2026-12-12): slim, average and heavy per sex, each a character with all gear fitted to
         it. The builds differ mostly in muscle: heavy is bulky but healthy, never obese; on the female bodies the
         build also sets the bust size.
       - **Later, plugin body shapes:** the generator stores MakeHuman's targets as per-vertex offsets for the body
         and for each gear piece (re-fitted on the morphed body); the plugin blends them by the player's sliders,
         writes skinned `.mwm` files to a cache and loads them as that character's models; only slider values sync.
         First a test that a plugin can load a character model from a cache file at runtime. Viewers without the
         plugin see the nearest body type.
       - The No Suits mod's body (Workshop 2269671355) stays a test body only. Its author, who also made the Male and
         Female character variety packs (2198705862, 2189492499: whole character models with their own faces), asks
         for no re-uploads.
   - **3c research (2026-12-12):**
     - **Model pipeline:** Blender 4.5 + SEUT 1.2.1 + its MWMBuilder are installed; SOM-EM-Sensor builds models
       headless with them (`blender/build_block.py`, `tools/build.py`).
     - **Shapes:** a `dump-character` dump holds every vertex with its bone weights (`character.bin`, 16 floats a
       vertex, a flat triangle list grouped by material). Shells can come from any model the viewer loads, the
       skeleton included. The viewer draws a mod's `.mwm` by its full path.
     - **Pods:** they can't be hidden by a mod. The chest pod is part of the `Gear` material (with the harness) and
       the back pod of `Backpack` (with the tanks), both opaque.
     - **Hiding the backpack (plugin only):** `Backpack` is a material of the one character model (2,760 of ~23k
       triangles), not a separate model. `MyCharacter.EnableBag(false)` hides it, back pod included, through
       `MyRenderProxy.UpdateModelProperties(id, "Backpack", ...)`, as cryo chambers, cockpits with `BackpackEnabled`
       false and dead bodies do. Neither is on the mod whitelist. The game turns it back on in `Stand()` and
       re-applies it after sitting, and it is render-side, so the client plugin hides it on every client and again
       after those calls. The chest pod can't be hidden alone: `Gear` also holds the harness.
     - **Flames:** `MyRenderComponentCharacter.InitJetpackThrusts` places 5 flames at each `Jetpack/Thrusts/ThrustBone`
       (`FrontJetpackDummy_01`, `BackJetpackDummy_01`). They point along the dummy's Forward, Left, Right and
       Backward (each `SideFlameOffset`, 0.1 m out) and Up (`FrontFlameOffset`, 0.04 m out). On the vanilla model,
       Up points out of the body and the other four run along it (toward the head and the legs, left and right).
     - **Pod size:** each pod is an octagonal disc about 0.27 m across and 0.1 m thick, centred on its dummy.
     - **Other models:** every dumped model has both dummies: vanilla male and female, the skeleton, Synth,
       Helldiver and SEAF. So housings anchored on the dummies line up with the flames on each of them. The
       exception is the No Suits mod's `SE_astronautNoSuit` (Workshop 2269671355, no helmet or jetpack; the third
       test body, user 2026-12-12): its rig is vanilla minus the two dummies, so the generator places them from the
       vanilla dummy-to-parent offsets. Without dummies the game draws no flames on that body.
     - **No per-body jetpack for a mod:** fuel, thrust, power use, atmosphere effect and flame colours all come from
       the character definition (`MyCharacterJetpackComponent.Init`, `MyRenderComponentCharacter`), shared by every
       body using it. With no `FuelConverter/FuelId` the jetpack runs on electricity (the old ion jetpack).
4. **Offline rendering:** the viewer and `dump-character` are built (SE Character Viewer, 2026-12-11). Left for this
   mod: mounting Spacefarer and its plugins in the viewer, and render checks for each part, once phase 3 has parts.
5. **Steam skins as gear:** themed stats per set, set and rarity bonuses, cosmetic overrides (the parts themselves
   are phase 3b).
6. **Plugins:** server (jetpack, tanks and suit energy per character; skin ownership checks bound to the sender with `CheckResultSteamID`; removing an NPC set),
   client (movement and jetpack prediction; applying an owned skin from the gear screen). The handshake that turns
   the labels off. Thrusters (3c): each body's jetpack type, thrust and fuel (server), O2+H2 burning both gases,
   flame colours, flames at the armour's own nozzles, and hiding the pods and their flames when the armour covers
   every vector (client).
7. **API** for other mods, then Hired Hands' crew wearing gear (in Hired Hands, once Spacefarer reaches the
   milestone the user sets; its crew containers can carry the five buffs, see "Phase 1 findings").
8. **Later:** experience, skills and progression unlocks; durability; station stores, loot and the gear fabricator.

## Open and notes
- Art (user, 2026-12-10): the first parts come from the game's own meshes and skin textures, recoloured and
  recombined; a Blender export pipeline for new art is researched alongside. Fitted armour (3c) is the first new art.
- The decisions marked Open above.

## Verification
- Gates in CLAUDE.md for every change; SE Offline-Server scenarios for anything at runtime; render checks from
  SE Character Viewer; the user tests in game.
