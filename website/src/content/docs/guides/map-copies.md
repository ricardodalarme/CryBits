---
title: "Private copies of maps: dungeons and houses"
---

A map can be private. Each party, or each player, then gets its own copy of it, with its own monsters
and its own items on the ground. In the sample, the Cyclops cave is one copy per party.

## Make one

In the editor, open the map, then set **Who shares this map** in the map's settings. In a map file it is
`"copy": { "kind": "party", "resetSeconds": 60 }`. With `crybits mcp` it is `set_map_copies`.

| Kind | Who meets there |
|---|---|
| `shared` (the start value) | Everyone |
| `party` | One party. A player without a party gets a copy alone |
| `player` | One player |

Warps into the map lead each player to their own copy. Limit who may enter with conditions on the warp.
A class cannot start on a copied map.

## How a copy lives

- It opens when the first player enters.
- It closes after it has been empty for `resetSeconds` (60 when left empty), or at once when its party
  breaks up. The next visit is a fresh copy, with all monsters back.
- Who leaves the party, or whose party breaks up, is sent outside the door and told why.
- A lost connection keeps the character inside for a while, so the player can come back to the same copy.
- Copies are not saved. After a server restart a player starts outside the door.
- At most `MaxMapCopies` copies are open (server option, 64). When all are in use, the warp refuses and
  says so.
- "Outside the door" is where the copy's own way back arrives, else the door of the warp that leads in.

## Rewards are not paid twice

A chest that remembers itself with a `self.` switch belongs to the player, not to the copy. **It stays
taken when a copy reopens**, so nobody can farm it by resetting the dungeon. Monsters and their loot do
come back in a new copy. Set the respawn time and the loot with that in mind.

## Current limits

- A switch with `world` scope is shared by all copies: a lever pulled in one party's cave opens the gate
  in every cave. Use `self.` switches for things that belong to one player. A switch that belongs to one
  copy is not built yet.
- No ready check, difficulty levels, time limit, tries or saved boss state.

## Cost at 200 players

A copy costs what one small map costs. 200 players alone in 200 copies would need `MaxMapCopies` raised
and has not been measured.
