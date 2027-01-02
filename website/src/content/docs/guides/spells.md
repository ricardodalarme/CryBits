---
title: "Spells"
---

A spell is content: it is authored in the editor's **Spells** tab, or in a `definitions/spells/*.json`
file with a `spells` array. No code is needed.

## What a spell has

| Field | Meaning |
|---|---|
| `key` | The stable name `learn_spell`, scripts and saves use |
| `target` | `self`, `enemy`, `ally` or `direction` |
| `rangeTiles`, `radiusTiles`, `maxTargets` | Reach and area; an enemy or ally spell with range 0 is centred on the caster |
| `manaCost`, `healthCost`, `costItem`, `costItemCount` | Taken when the spell goes off |
| `castTicks`, `cooldownTicks`, `cooldownGroup` | 30 ticks are one second |
| `moveWhileCasting`, `interruptedByDamage` | What cancels a cast |
| `learnAtLevel`, `classes` | Who learns it, and when it is learned unasked |
| `effects`, `casterEffects`, `conditions` | The same effects and conditions items and dialogues use |
| `projectileSpeed`, `projectilePierce`, `projectileHoming`, `projectileSprite` | A speed above 0 throws a projectile; 1024 units are one tile |
| `icon`, `castSound` | Assets |

A cancelled cast costs nothing and starts no cooldown. A helping spell cast with no one to help
selected lands on the caster.

## Teaching a spell

- `learnAtLevel`: players of that level learn it by themselves.
- An item or dialogue choice with the effect `{ "type": "learn_spell", "spell": "whirlwind" }`.

A character knows at most 32 spells.

## NPCs

List spell ids in an NPC's `spells`. In a fight it casts the first one that is ready and can reach.
Give it `maxMp` if the spells cost mana.

## Playing

`B` opens the spell book. Click a spell to choose it, click again to cast, or press a number to put
it on the hotbar. Keys 1 to 0 use the hotbar. Agents use the `cast` tool of `crybits mcp`.

The sample has four spells in `samples/StarterGame/definitions/spells/spells.json`: Firebolt and Mend at
level 1, Dash at level 2, and Whirlwind from a tome or the elder.
