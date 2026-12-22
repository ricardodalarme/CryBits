# ADR-078: Characters move freely

**Status:** accepted · 2026-12-22

Replaces ADR-040 and ADR-040a.

Characters move in any direction and stop anywhere. The tile grid stays for painting maps,
collision shapes and finding paths.

- **Whole numbers.** Positions stay integers, 1,024 units per tile. Directions come from an
  integer table, so diagonal movement is as fast as straight movement and every computer
  gets the same result.
- **Input.** Each tick has one input: a direction or none, and whether to run. The server
  uses at most one input per tick, so sending more does not make anyone faster.
- **Body.** A character collides with a small box at its feet. It moves on one axis, then
  the other, so it slides along walls. Near a corner it is nudged past.
- **Walls.** A tile can be blocked fully, in part, or from one side.
- **Characters do not block each other.** Players cannot trap others in a doorway, and
  prediction stays accurate. Doors, chests and other objects can block. NPCs spread out
  instead of standing on one spot.
- **Paths.** NPCs find a path on the grid, then walk straight between points they can reach.
- **Ranges** are distances and shapes, not tile counts.
- **Prediction** replays every input the server has not confirmed.

**Why.** The maintainer wants it, and it feels better with a gamepad and in action combat.

**Cost.**
- Movement, prediction, NPC movement, combat range, warps and spawns change together.
- A moving character changes position every tick, so more data is sent. E14-08 measures it.
- Fast objects must be checked in small steps so they cannot pass through walls.
- There is one movement model. A grid-style game is not a built-in option.

**Open.** Whether attacks look back in time to match what the attacker saw. E14-08 tests
how unfair it is without that, then decides.
