---
title: "Bosses"
---

A boss is an NPC with **Boss** turned on (`"boss": true`). What it does in a fight comes from its
behaviour rules, the same ones every NPC uses. The sample's cyclops is the example.

## What the Boss box does

- Players near it see its name, health and phase across the top of the screen while it is hurt.
- What it says is also shown large in the middle of the screen.
- Every player who hurt it, and their party members on the same map, finds loot of their own where it
  fell. Nobody else can take it. Each one's drops are rolled separately, with their own
  conditions.

## Phases

Each `healthBelow` value in its rules starts a new phase: rules at 66 and 33 make three phases.

| Rule | Does |
|---|---|
| `say` with `text` | Shouts a line. Give a long `cooldownSeconds` to shout it once a fight |
| `summon` with `npc` and `amount` | Calls helpers until that many are alive (at most 8) |
| `castSpell` with `spell` and `text` | Casts, and shouts `text` as a warning when the cast starts |
| `recover` when `calm` | Restores health and mana and forgets cooldowns once the fight is over |

A warned attack players can escape is a spell with `castTicks` (30 ticks are a second), a
`radiusTiles` around the boss and no range. Who walks out before the cast ends is not hit.

Helpers give no experience and no loot, so calling them again cannot be farmed. They leave when nobody
who calls their kind is fighting.

## Loot rules to know

- Each player gets a boss's loot **once per real day**, so killing it again, or re-forming the party for a
  fresh dungeon, pays nothing until tomorrow. The player is told so. Experience is still given. Turn on
  **Boss pays on every kill** (`"lootEveryKill": true`) to change that.

- A player must be on the boss's map when it falls. One who died and has not returned yet still counts.
- A party member who never hurt it, such as a healer, counts only while a party member who did is in
  the party.
- Everyone who hurt the boss is remembered (up to 16) until the fight resets: the boss walks home, or
  recovers with nobody left to fight.
- A day is used up only when you actually get something.
- Personal loot disappears like other ground items (five minutes) and is lost if the copy of the map
  closes first; see [private copies of maps](/guides/map-copies/).
- The stacks lie on one tile. Picking up takes your own, one stack at a time.

## Current limits

No arena door, enrage timer, shield, damage list, weekly loot limit, or stronger boss for more
players.
