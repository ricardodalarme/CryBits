# Free positions in saves and editors

Characters, spawn points and NPC placements are no longer tied to the centre of a tile. A save stores the
exact world position, and an object placed between two tiles spawns there in the game.

## Saves

`CharacterState` already stores a `WorldPosition`, and old saves keep loading at the same place. A
character saved on a tile center comes back on that center; a character saved between tiles comes back at
the same world point. The character state document migrates older schema versions without moving anyone.

## Placing objects in the editor

The map editor's **Snap** checkbox is on by default. With snap on, the NPC tool places an NPC on the tile
grid. Turn it off to place the NPC at the exact world point under the pointer; the placement keeps its
tile for the spawn mirror and stores the exact `WorldPosition` beside it.

The `NpcPlacement` model holds the tile, the optional exact world position and the respawn override. The
content compiler and `MapToolEdits` mirror the placement onto its tile so the runtime spawn lookup still
finds it, while the spawner starts the NPC at the exact world position when one is authored.

## Placing objects through the tools

`crybits mcp` `place_npc` accepts optional `worldX` and `worldY` arguments beside the tile coordinates:

```json
{ "project": "game", "map": "<map-uuid>", "npc": "<npc-uuid>", "x": 3, "y": 3,
  "worldX": 864, "worldY": 1120 }
```

Give both world coordinates or neither. Omitting them keeps the tile center. Content validation and the
workspace edit accept the placement on its tile.

## Current limits

Rectangle warp, event and safe areas, and event move routes to a point or place name are not built yet;
the map editor and runtime still use per-tile warps, triggers and spawns.
