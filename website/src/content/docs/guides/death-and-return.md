---
title: "Death and return"
---

A game decides what dying costs and where a player comes back.

## The game's rule

Under **Rules > Death**, or the `death` group of `rules.json`:

| Setting | Meaning | Without it |
|---|---|---|
| `experiencePercent` | Share of the current level's experience lost, 0 to 100 | 0 |
| `respawnSeconds` | Wait before coming back, 0 to 3600 | 2 |
| `protectedBelowLevel` | Characters below this level lose nothing | 0 |

A character never drops below the start of its level.

## A map's rule

In the map editor, **Dying on this map** (the `death` object of a map file) changes two things for deaths on
that map:

```json
"death": {
  "experiencePercent": 5,
  "respawn": { "map": "<map id>", "position": { "x": 30, "y": 6 }, "facing": "down" }
}
```

Leave the percentage empty to follow the game's rule; `0` makes the map free. Without a respawn place the
player comes back at the class start.

The player is told what was lost and where they will wake up.

## Reviving a friend

Give an item (or any other action) the `revive` effect aimed at `AreaAllies`. It works on fallen players
within its radius and is only used up when someone is there to revive. A longer `respawnSeconds` gives
friends time to arrive.

In the sample, the wilds and the cave take 5%, the village takes nothing, players wait 10 seconds and the
general store sells the Phoenix Feather.
