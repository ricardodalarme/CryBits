---
title: "Rules, formulas, conditions, variables, and effects"
---

How game makers express combat math, gates, persistent state, and gameplay actions without writing C#.

## Formulas

Formulas are whole-number expressions evaluated deterministically on the server. There are no floats
and no loops; division truncates toward zero, and dividing by zero returns `0` with a warning flag.

### Syntax

- Operators: `+`, `-`, `*`, `/`, parentheses `(...)`, and comparisons (`==`, `!=`, `<`, `<=`, `>`, `>=` returning `1` or `0`).
- Functions: `min(a, b)`, `max(a, b)`, `clamp(v, lo, hi)`, `abs(x)`, `if(cond, a, b)`, `random(min, max)` (seeded, deterministic).
- Actor values: `level`, `hp`, `max_hp`, `mp`, `max_mp`, `strength`, `endurance`, `intelligence`, `agility`, `will`, `attack`, `defense`.
- Target values: prefix any actor value with `target.` (for example `target.defense` or `target.level`).
- Context values: `base` (in the combat damage formula), `party.size` (`1` when solo), `var.<key>` (character variable), and `world.<key>` (world variable).

### Editor tools

Open the **Rules** screen in the editor to edit `combat.damageFormula`:

- **Completions**: type a partial name and click a suggestion chip to insert built-in names or your game's defined `var.*` / `world.*` variables.
- **Live validation**: syntax errors and misspelled identifiers point at the exact character and word before you stage or save.
- **Test box & level curve**: adjust test level, strength, target endurance, and party size to see the live damage result and a graph from level 1 to `progression.maxLevel`.

## Conditions

One shared condition vocabulary works everywhere:

- **Items**: `useConditions` (checked before consuming).
- **Dialogues**: `nodes[i].conditions` and `choices[i].conditions`.
- **Maps**: `warps[i].conditions` (doors/warps) and `areas[i].conditions`.
- **Shops**: `entryConditions` (opening the shop) and `buyConditions` (buying items).
- **Quests**: `startConditions` (accepting the quest) and `completeConditions` (handing it in).
- **Effects**: `conditions` on any individual effect.

Built-in conditions include `level`, `class`, `stat`, `vital_percent`, `has_item`, `item_equipped`,
`free_bag_slots`, `quest_state`, `variable`, `map`, `party_size`, `chance`, `formula`, and nested
boolean groups (`all`, `any`, `none`). Every condition supports optional `failureMessage` and
`hidden` flags.

## Variables and switches

Define named variables in the editor under **Definitions -> Variables** (saved in `definitions/variables/variables.json`):

- **Type**: `switch` (on/off), `number` (64-bit integer with optional `minValue`/`maxValue`), or `text`.
- **Owner scope**: `character` (saved with each character across relogs and restarts), `world` (shared by all players and persisted in the database across server restarts), plus `account`, `party`, `guild`, `mapCopy`, and `event`.
- **Visibility**: hidden from clients by default (`clientVisible: false`) so internal flags never leak.

Use `set_variable` effects with `set`, `add`, `subtract`, `multiply`, `toggle`, or `random` to mutate
variables safely. World-scope updates run sequentially on the tick thread and flush off-tick to the
database on a schedule and on graceful shutdown.

## Effects

Effects are an open, ordered vocabulary shared by items, dialogue choices, and modules:

- **Built-in types**: `damage`, `heal`, `change_vital`, `drain`, `full_restore`, `revive`, `give_item`, `take_item`, `give_experience`, `give_stat_points`, `warp`, `set_variable`, `apply_status`, `remove_status`.
- **Options on every effect**: `target` (`Target`, `Self`, `AreaEnemies`, `AreaAllies`, `AreaAll`, `Party`), `areaRadiusTiles`, `chancePercent` (0..100), `amountFormula`, `conditions`, `delayTicks`, `repeatCount`, and `repeatIntervalTicks`.
- **Atomicity**: all item and currency moves in one action (such as a dialogue choice or consumable item) succeed together or roll back together.
- **Fair play**: harmful effects (`damage`, `drain`, negative HP/MP `change_vital`) obey `FightRules.MayHurt` and map/safe-area rules.
- **Delayed & repeating effects**: scheduled deterministically by simulation tick; pending pulses drop cleanly if the entity leaves the zone or disconnects.
