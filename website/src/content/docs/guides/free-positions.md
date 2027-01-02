---
title: "Free positions in saves and editors"
---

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

## Rectangular areas

A map can carry rectangular **warp**, **event** and **safe** areas in world units that need not match the
tile grid. Each area has a map-local identifier, a `WorldRect` and optionally a place name. An event area
names its trigger string, and a warp area names its target map, tile and facing.

- `MapEditorViewModel` exposes `Areas`, `AddArea` and `RemoveArea`; the canvas overlays every area as a
  translucent rectangle (blue for warps, orange for events, green for safe areas).
- The runtime `MapAreaSystem` runs after movement and before combat. It remembers the last area each
  entity was inside, so an area triggers once on entry and only again after the entity leaves.
- A warp area moves a player inside the zone at once or requests a zone transfer for another zone. An
  event or safe area emits `MapAreaEnteredEvent` with its identifier, kind and trigger for the event
  system.
- Map files store areas in `maps/*.json` and the compiled map section is version 3. A map with no areas
  writes no `areas` field, so old map files stay byte-for-byte the same.

## Event move routes

`EventRoutePlanner.RouteToPoint` starts a route to an exact world point, and `RouteToPlace` looks up a
named area on a map and routes to the centre of its rectangle. Both write the entity's `PathFollow`, so
players, NPCs and event routes share the same movement kernel. A route to a missing place returns false
without changing the entity.

## Placing objects through the tools

`crybits mcp` `place_npc` accepts optional `worldX` and `worldY` arguments beside the tile coordinates:

```json
{ "project": "game", "map": "<map-uuid>", "npc": "<npc-uuid>", "x": 3, "y": 3,
  "worldX": 864, "worldY": 1120 }
```

Give both world coordinates or neither. Omitting them keeps the tile center. Content validation and the
workspace edit accept the placement on its tile.

## Cost at 200 players

`MapAreaSystem` loops over the entities that carry a position and tests only the map's authored areas in
identifier order; a map with ten areas costs 2 000 rectangle tests for 200 players per tick, with no
allocation. The 200-player load matrix (areas not authored in the benchmark map) measured 5.09 ms p99 spread and 15.55 ms p99 clustered within the 150 ms and 500 ms budget ceilings.

## Current limits

A safe area currently raises an entry event; the player-versus-player rule that consumes it belongs to
the player fighting milestone.
