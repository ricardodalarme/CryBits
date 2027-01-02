---
title: "Status Effects"
---

Status effects let game makers build poisons, stuns, slows, haste buffs, shields, and stat modifiers without writing code.

## Authoring a status

Open **Definitions -> Statuses** in the CryBits Editor (or edit `definitions/statuses/statuses.json`).

| Field | Purpose |
|---|---|
| `key` | Stable lowercase key used by `apply_status`, `remove_status`, `has_status`, and character saves (e.g. `venom`, `swiftness`). |
| `polarity` | `positive` (buff; click on HUD to cancel), `negative` (debuff; respects Fair Play and resistance), or `neutral`. |
| `category` | Used for curing by kind (`poison`, `curse`, `magic`, `bleed`, `burn`, `control`, `blessing`) and diminishing returns. |
| `durationTicks` | Default duration in simulation ticks (20 ticks = 1 second). `0` lasts until explicitly removed. |
| `countsOffline` | When `true`, remaining time continues ticking down while the player is logged out. |
| `stacking` | `refresh`, `extend`, `stack` (up to `maxStacks`), `strongest`, `perCaster`, or `refuse`. |
| `restrictions` | Any combination of `cannotMove`, `cannotTurn`, `cannotAttack`, `cannotCast`, `cannotUseItems`, `cannotTalk`, `invisible`, `untargetable`, `invulnerable`. |
| `moveSpeedPercent` | Integer speed percentage modifier (e.g. `-40` for Slow, `+35` for Haste). |
| `shieldAmount` | Absorptive shield HP granted per stack before HP damage is taken. |
| `periodicIntervalTicks`, `periodicDamage`, `periodicHeal` | Periodic damage or healing per stack. |
| `resistStatKey`, `resistPerPointPerMille` | Deterministic resistance chance per point of a stat (capped at 75%). |
| `diminishingReturns` | Halves repeated control durations (`100% -> 50% -> 25% -> immune`) during a 15-second window. |
| `modifiers`, `statModifiers` | Attribute and custom stat modifiers scaled by stacks. |
| `onStartEffects`, `onEndEffects`, `onMaxStackEffects`, `onHitEffects`, `whenHitEffects` | Shared effects triggered on lifecycle or combat hooks. |

## Applying, curing, and checking statuses

- **`apply_status`** effect: names the status `key` and optional `durationTicks` override.
- **`remove_status`** effect: removes by exact `status` key or by `category` (e.g. an Antidote with `category: "poison"` removes only poison statuses).
- **`has_status`** condition: checks whether an entity has a status `key` (or `category`) with at least `minStacks` stacks.

## Player HUD

Active statuses appear automatically as icon rows with remaining seconds, stack counts, and tooltips on:
- **Player HUD** (`player.statuses`, below Vitals; own effects sorted first; click positive buffs to cancel).
- **Target Frame** (`target.statuses`, below the target health bar).
- **Party Roster** (inline status badges next to each party member's health).

Games that define no statuses show no status containers on screen.
