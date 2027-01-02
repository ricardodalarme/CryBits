---
title: "Stats and vitals chosen by the game"
---

A game does not have to keep the five fixed attributes. In **Definitions > Stats** a maker adds their own
stats, such as Luck or Stamina, and derived values such as maximum stamina or dodge. In **Definitions >
Vitals** they add pools such as Stamina or Hunger with their colour, maximum, starting amount, zero rule,
regeneration and decay.

## Defining a stat

Each stat has a stable lowercase key, a display name, an optional short name and icon, a minimum and
maximum, a starting value, whether players may spend points on it, and an optional formula.

- A base stat starts at its starting value and players raise it by spending points when it is spendable.
- A derived stat uses an integer formula over stat keys and `level`, for example
  `stamina * 2 + level`. Formulas have no loops, no division by zero and saturate at the integer bounds.
- The value is always clamped to the stat's minimum and maximum, so a build cannot pass a limit; a dodge
  stat with maximum 99 can never reach 100%.
- The five built-in keys `strength`, `endurance`, `intelligence`, `agility` and `will` stay reserved for
  the engine's attributes; a game's own stats live beside them.

## Flat and percent changes

Class, level, equipment, status effects, passives and variables can change a stat. Each change is either
flat or a percent in parts per thousand, and a class change can apply once per level above 1. Every
change is applied in one written order: **base**, then **flat**, then **percent**, then **limits**. A
maximum that drops lowers the current value; a maximum that grows does not heal the character on its own.

The content editor authors class modifiers and item modifiers with `percent` and `perLevel` flags. The
published class and item modifiers feed the same `StatPipeline` the simulation uses; status effects,
passives and variables pass their changes with their own `StatChangeSource`. The class and item tools
are available in the definition forms and in `definitions/<kind>/*.json`.

## Defining a vital

Each vital has a stable key, name, colour, maximum, starting amount, and what happens at zero: nothing,
die, or raise the event named by `zeroEventKey`. It has separate regeneration rules for combat, moving
and resting, and optional decay. Each rule sets a flat amount or a per-mille share of the maximum, and an
interval in ticks.

A character is in combat for five seconds after their last swing or the last damage they took.

The sample game defines Stamina with resting and moving regeneration. The server runs the rules in
`CustomVitalsSystem` after movement and combat, so the same tick number and content always produce the
same pools. A pool that reaches zero can kill the character or emit the internal `VitalZeroEvent` for the
event system.

## What the player sees

The default HUD lists every content-defined vital as a bar in the health panel, in the vital's colour, two to a row when there are several.
The list is the `VitalBars` container, bound with `ListName` `player.vitals`; the bars use the game's
`Controls/ProgressBar` and `Controls/Label` components. A maker who wants one vital somewhere else can
use these binding names on any widget:

- `vital.<key>.value` for a label such as `Stamina 100/100`;
- `vital.<key>.percent` for a progress bar fill from 0 to 100;
- `vital.<key>.visible` to hide the widget when the content no longer defines that vital.

The character window lists every defined stat with its value and where the number comes from: base,
spent points, flat, percent, gear, class and level. A derived stat shows its formula. Spendable stats can
be clicked to stage a point; **Confirm** sends the staged points and **Undo** clears them before anything
is sent. The server decides whether the point is valid and rejects a request that has no point or would
pass the maximum.

Text lives in the game's localization files under the stat's name, short name and description keys, and
every new HUD string has English and Portuguese entries.

## Editor and tools

The stats page shows a live example character at level 1, computed from the first class's base attributes
and the stat definitions, and lists the items and derived formulas that use the selected stat. Removing a
stat reports those uses in the status line. The MCP `find_uses` tool accepts a stat UUID or a stat key and
returns every referencing item modifier and derived formula.

## Saves and traffic

Old saves load unchanged. A save stores the allocated points and vital values by stable key, not by
index. When a game removes a stat or vital, the spawner ignores the unknown key and reports it; when one
is added later, old characters start at its starting value. Schema version 5 stores custom vital values.

## Cost at 200 players

The custom vital system scans at most 200 players and 14 vital definitions per tick with no allocations
in the steady state; the sample has one vital, so one tick is about 200 short loops. Stat derivation runs
on level-up, stat allocation, equipment changes and snapshot projection. The 200-player load matrix
measured 5.09 ms p99 (spread) and 15.55 ms p99 (all in one place), 1.13 MB and 6.19 MB allocated per tick,
and 938 and 8 461 snapshot bytes per player per tick, inside the 150 ms and 500 ms budget ceilings.
