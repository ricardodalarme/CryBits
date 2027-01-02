---
title: "Bridges"
---

A bridge is walked over and under. It adds a raised floor over some tiles of a map, reached by
stairs.

## Make one

1. Paint the picture of the bridge on a fringe layer, such as **Fringe**, and the picture of the
   stairs on a ground layer, such as **Ground**.
2. Choose the **Attribute** tool. Check **Bridge** and click every tile of the deck.
3. Check **Stairs** and click the tiles where players climb up, at the ends of the deck.

While the attribute or any other tool is active, the map shows bridge tiles with two rails and
stairs with three steps.

| Mark | Meaning |
|---|---|
| Bridge | A walkway on the raised floor. The tile's **Blocked** mark and collision are about the ground below, so a bridge can cross a river. |
| Stairs | A way from the ground up to every bridge tile that touches it, and back down. |

The editor warns about stairs that touch no bridge tile and about a bridge no stairs touch.

With the AI tools, `paint_floor` marks a rectangle and `show_map` shows bridges as `=` and stairs
as `^`.

## What players get

- On the bridge, its edges hold them in. Under it, they pass beneath and the deck hides them; their
  name still shows.
- Stairs are closed from underneath.
- Melee, shots, spells and monsters do not reach between the two floors. Whoever stands on the
  stairs can be reached from both.
- Loot and dropped items lie on the floor where they fell. Events, shops, warps and map areas are
  on the ground.
- The floor is saved with the character. A warp or a respawn puts a character on the ground.

## Limits

- One raised floor.
- Monsters and other NPCs stay on the ground and do not climb stairs.
- Weather, lights and visual effects are not split by floor.

The sample village has a footbridge east of where new players start.
