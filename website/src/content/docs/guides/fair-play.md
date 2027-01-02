---
title: "Fair play"
---

Where players may hurt each other, and what protects them.

## For game makers

Pick a rule per map in the editor, under **Players fighting on this map** (`fightRule` in the map file):

| Rule | Meaning |
|---|---|
| `game` (default) | The game's `playersCanFight` rule applies |
| `safe` | Players cannot hurt each other |
| `free` | Everyone can attack, whatever the game's rule says |

A **Safe** map area does the same for one rectangle. The `fairPlay` group of `rules.json`
(the Rules screen of the editor) holds the rest. Leaving the group out gives the defaults.

| Field | Default | Meaning |
|---|---|---|
| `playersCanFight` | false | Player combat on `game` maps |
| `partyCanHurt` | false | Party members can hurt each other |
| `protectedBelowLevel` | 0 | No player combat below this level; 0 is off |
| `protectionSeconds` | 5 | Players cannot hit you after you log in, respawn or change zones |
| `combatSeconds` | 10 | How long a hit to or from a monster keeps you in combat; 0 turns it off |
| `playerCombatSeconds` | 10 | The same for hits between players |
| `lingerInCombat` | true | Leaving in combat keeps the character in the world until the fight ends |
| `tradeInCombat` | false | Allow trading in combat |
| `tradeReachTiles` | 5 | How many tiles apart players can be to start a trade; 0 is any distance |
| `equipInCombat` | false | Allow changing equipment in combat |
| `useItemsInCombat` | true | Allow consumables in combat |
| `teleportInCombat` | false | Allow items that teleport in combat |
| `regenInCombat` | true | Pools keep regenerating in combat |
| `maxLevelDifference` | 0 | Largest level gap for player combat; 0 allows any |
| `playerDamagePercent` | 100 | Share of damage that players deal to each other |
| `protectWhileBusy` | true | Players talking to an NPC or shopping cannot be hit, unless they are in a fight |
| `lootOwnerSeconds` | 30 | How long monster loot belongs to the killer (and their party); 0 is free for all |
| `dropOwnerSeconds` | 0 | How long a player-dropped item belongs to the dropper; 0 is free for all |
| `groundSeconds` | 300 | How long an item stays on the ground before it disappears |
| `maxGroundItems` | 500 | Maximum ground stacks per zone; whoever has the most stacks loses their cheapest oldest first |

Safety does not cover someone who recently attacked a player first: they can be hit, even in a safe
place or on a safe map, and no protection covers them. Whoever hits out of a safe place can be hit back.
Attacking a player also ends your own protection. Monsters ignore all of these rules.

Refused attacks say why. A player is told when they walk into danger and when they are safe again.

What a fight holds back is chosen by the fields above. Healing a player who is fighting puts you in
that fight, and death ends it. The HUD counts the fight down, or says "Danger zone" where players can
attack you. With `lingerInCombat`, closing the game or losing the connection leaves the character in
the world until combat ends, and reconnecting before then returns to the same fight.

Code that damages players (module effects and abilities) asks `FightRules.MayHurt` first.
