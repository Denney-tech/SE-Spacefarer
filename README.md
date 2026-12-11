# Spacefarer

A Space Engineers 1 mod, with optional client and server plugins, that adds RPG-style character progression and
modular gear: helmet, suit, armour, gloves, boots and pack as separate parts you equip and upgrade, each changing
your stats and your look.

Early development: gear can be crafted and worn, with a gear screen; looks and the plugins come later.

**Requires [Rich HUD Master](https://steamcommunity.com/sharedfiles/filedetails/?id=1965654081)** for the gear
screen. Without it, everything else works and the chat commands stand in for the screen.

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
  stats and mark those that need the plugins.
- **The game's Survival Buffs now come from gear.** Spacefarer replaces their tables, so nobody gains buffs from
  time alive any more; a character without gear keeps the game's base values.

## Wearing gear

- **Your equipment inventory** sits beside your own in the inventory screen. Drag a part into it to wear it, and back
  out to take it off. Putting in a second part for a slot swaps them: the old one goes back to your inventory, and so
  does anything that isn't gear. When your inventory is full, they drop beside you instead.
- **The gear screen** opens with **Ctrl+Alt+I** or `/sf gear`. It shows each slot with what you wear and a Remove
  button, the parts in your inventory with Wear, and your stats. Click a part to see its own stats. Change the key
  in Rich HUD's settings (F2); Escape or the key again closes the screen.
- **Chat commands** do the same: `/sf gear` opens the screen (or, without Rich HUD, shows what you wear and your
  stats), `/sf wear <part>` wears a part from your inventory (any unique part of its name), `/sf remove <slot or
  part>` takes one off, `/sf` lists them.
- **Tool parts** (welder, grinder, drill, weapon) count only while that tool is in your hands.
- **Worn gear weighs nothing** on your body; its stats are the cost.
- **The world's Survival Buffs option must be on** for health, movement, welding, grinding and oxygen stats. With it
  off, the gear screen and `/sf gear` mark them as having no effect, and admins are told when they spawn.

## World settings

`Settings.xml` in the mod's folder of the world's storage, written with the defaults on first load:

| Setting | Default | What it does |
| --- | --- | --- |
| `GearOnDeath` | `Drop` | `Drop`: worn gear drops in its own bag beside the body. `Keep`: it stays with the player and is worn again by the next body. |
| `SkinMemoryHours` | 24 | Real hours a verified Steam skin counts as owned without being verified again. |
| `ArmourCapPercent` | 75 | The most any armour stat can reduce damage. |

## Licence

MIT, see [LICENSE](LICENSE).
