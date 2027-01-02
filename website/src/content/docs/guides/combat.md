---
title: "Damage, hits and defence"
---

Every hit, from a sword, an effect or a damage-over-time status, goes through the same steps. Each step
is a number in **Rules** (or `combat` in `rules.json`), and a step at its "off" value changes nothing.

## The steps

| Step | Settings | Off |
|---|---|---|
| Miss | `enableAccuracy`, `baseHitChancePerMille` | `enableAccuracy: false` |
| Dodge (at most 50%) | `enableDodge`, `dodgePerAgilityPerMille` | `enableDodge: false` |
| Block | `enableBlock`, `blockChancePerMille`, `blockReductionPerMille` | `enableBlock: false` |
| Attack and defence | `baseDamage`, `defenseScale`, `armorPenetrationPerMille`, `damageFormula` | `defenseScale: 0` |
| Random spread | `randomSpreadPerMille` | `0` |
| From behind | `backAttackBonusPerMille` | `0` |
| Level difference (at most 30%) | `levelDifferenceScalePerMille` (only between characters with levels: NPCs have none) | `0` |
| Critical | `criticalChancePerMille`, `criticalMultiplierPerMille` | chance `0` |
| Resistance | resistances on classes, NPCs and items | none |
| Between players | `fairPlay.playerDamagePercent` | `100` |
| Shield | statuses with `shieldAmount` | none |
| Smallest damage | `minimumDamage` | |

Damage effects and damage-over-time never miss, dodge, block or crit, so they cannot start chains.

## Physical, magical and pure

A damage type has a `category`. `physical` uses strength against endurance, `magical` uses intelligence
against will, and `pure` ignores defence. A swing takes the type of the weapon. A damage formula reads
the stats itself, so category and penetration do not apply to it.

## Try a hit

The **Rules** screen has **Try a hit**. It runs the server's own steps with the attacker, target,
resistance and shield you type, and writes one line for each step. **Roll again** uses new dice.

## What players see

Numbers over characters say **Miss**, **Dodge**, **Block**, **Immune**, **Shield** or `+` for healing,
each with its own sound (`miss`, `block`, `shield`, `immune`, `heal` in the game's `audio` folder). **L**
opens the combat log, which can show all hits, only yours or only those on you, and can hide numbers
under a twentieth of the target's health.

## Cost at 200 players

A hit does integer math over at most twelve steps and reads the two characters' equipment and statuses.
The server sends the same damage message as before with one byte for the outcome and a number for the
shield. Step texts are built only in the editor.

## Current limits

Blocking is a passive chance: there is no held block button yet. Lifesteal, manasteal, cooldown
reduction, shorter control effects and experience bonus are not built.
