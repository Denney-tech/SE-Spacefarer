# Spacefarer

A Space Engineers 1 mod, with optional client and server plugins, that adds RPG-style character progression and
modular gear: helmet, suit, armour, gloves, boots and pack as separate parts you equip and upgrade, each changing
your stats and your look.

Early development: nothing is playable yet.

## Mod and plugins

- **The mod alone** works on the stats the game lets a mod change: health, movement and tool speed (through the
  game's Survival Buffs), oxygen use, armour by damage type and carrying capacity.
- **The plugins** turn on the rest: jetpack thrust and fuel, tank sizes and movement beyond the buffs. The game
  simulates these on each player's own machine, so a server needs the server plugin (Magnetar) and each player the
  client plugin (Pulsar) for them. Without the plugins those stats are still tracked, and marked as having no effect.

Hired Hands (crew for hire) will dress its crew in Spacefarer gear once this mod exists.

## Gear so far

- **Six starter lines,** Mk1 to Mk5: Field Helmet, Field Suit, Work Gloves, Field Boots, Plate Carrier and Cargo
  Pack, all in the Field kit set (bonuses at 2, 4 and 6 pieces). Mk1 and Mk2 are made in the Basic Assembler, every
  level in the Large Assembler; each level is made from the one below plus materials. Item descriptions list the
  stats and mark those that need the plugins. Wearing them comes next; for now they are items only.
- **The game's Survival Buffs now come from gear.** Spacefarer replaces their tables, so nobody gains buffs from
  time alive any more; a character without gear keeps the game's base values.

## World settings

`Settings.xml` in the mod's folder of the world's storage, written with the defaults on first load:

| Setting | Default | What it does |
| --- | --- | --- |
| `GearOnDeath` | `Drop` | `Drop`: worn gear goes into the body's inventory. `Keep`: it stays with the player. |
| `SkinMemoryHours` | 24 | Real hours a verified Steam skin counts as owned without being verified again. |
| `ArmourCapPercent` | 75 | The most any armour stat can reduce damage. |

## Licence

MIT, see [LICENSE](LICENSE).
