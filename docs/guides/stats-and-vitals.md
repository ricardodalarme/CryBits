# Stats and vitals chosen by the game

A game does not have to keep the five fixed attributes. In **Definitions > Stats** a maker adds their own
stats, such as Luck or Stamina, and derived values such as maximum stamina.

## Defining a stat

Each stat has a stable lowercase key, a display name, an optional short name and icon, a minimum and
maximum, a starting value, whether players may spend points on it, and an optional formula.

- A base stat starts at its starting value and players raise it by spending points when it is spendable.
- A derived stat uses an integer formula over stat keys and `level`, for example
  `stamina * 2 + level`. Formulas have no loops, no division by zero and saturate at the integer bounds.
- The value is always clamped to the stat's minimum and maximum, so a build cannot pass a limit.
- The five built-in keys `strength`, `endurance`, `intelligence`, `agility` and `will` stay reserved for
  the engine's attributes; a game's own stats live beside them.

The sample game defines `luck`, `stamina` and the derived `max_stamina` with `stamina * 2 + level` in
`samples/StarterGame/definitions/stats.json`. The same definitions can be made and changed in the editor
and through the content tools (`list_definitions`, `add_definition`, `change_definition` with kind `stat`).

## What the player sees

The character window lists every defined stat with its current value and where the number comes from:
the starting value, the points spent and the gear bonus. A derived stat shows its formula. Spendable
stats can be clicked to stage a point; **Confirm** sends the staged points and **Undo** clears them before
anything is sent. The server decides whether the point is valid and rejects a request that has no point
or would pass the maximum.

Text lives in the game's localization files under the stat's name, short name and description keys, so
English and Portuguese both work.

## Editor and tools

The stats page shows a live example character at level 1, computed from the first class's base attributes
and the stat definitions, and lists the items and derived formulas that use the selected stat. Removing a
stat reports those uses in the status line. The MCP `find_uses` tool accepts a stat UUID or a stat key and
returns every referencing item modifier and derived formula.

## Saves

Old saves load unchanged. A save stores the allocated points by stat key, not by index. When a game
removes a stat, the spawner ignores the unknown key and reports it; when a stat is added later, old
characters simply start at its starting value.

## Current limits

Custom vital pools, their bars, regeneration and decay rules, percent modifiers and the written
base -> flat -> percent -> limit order are defined in content but not yet simulated or drawn. They need a
follow-up change before a game can rely on them.
