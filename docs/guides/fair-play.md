# Fair play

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
| `combatSeconds` | 10 | How long a hit keeps both sides in combat; 0 turns combat off |
| `lootOwnerSeconds` | 30 | How long monster loot belongs to the killer (and their party); 0 is free for all |
| `dropOwnerSeconds` | 0 | How long a player-dropped item belongs to the dropper; 0 is free for all |
| `groundSeconds` | 300 | How long an item stays on the ground before it disappears |
| `maxGroundItems` | 500 | Maximum ground stacks per zone; the oldest cheap stacks go first |

Safety does not cover someone who recently attacked a player first: they can be hit back, even in a
safe place. Attacking a player also ends your own protection. Monsters ignore all of these rules.

Refused attacks say why. A player is told when they walk into danger and when they are safe again.

While in combat, a player cannot trade, change equipment or log out cleanly. Closing the game or losing
the connection leaves the character in the world until combat ends (and reconnecting before then returns
to the same fight).

Code that damages players (module effects and abilities) asks `FightRules.MayHurt` first.
